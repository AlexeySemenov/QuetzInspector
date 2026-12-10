using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Resolvers;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>One GUI frame a dump job asks for: <see cref="Draw"/> runs in the host's Layout and Repaint passes.</summary>
    internal sealed class GoldenMasterFrame
    {
        public Action Draw;
        public Exception Error;
        public bool TimedOut;

        /// <summary>How far the content is scrolled up, in points, so a picture taller than the window is read in pieces.</summary>
        public float ScrollY;

        /// <summary>
        /// An event delivered with SendEvent before the frame's Layout and Repaint. Unity runs a Layout and then the event before
        /// SendEvent returns, and <see cref="Draw"/> runs in both.
        /// </summary>
        public Event SendFirst;

        /// <summary>Runs in the GUI pass of <see cref="SendFirst"/>, after drawing it.</summary>
        public Action AfterEvent;

        /// <summary>
        /// Runs in the Repaint after everything the frame drew, including UI Toolkit elements an inspector placed beside its
        /// IMGUI, while the window's pixels are still current.
        /// </summary>
        public Action AfterRepaint;

        /// <summary>The height of the drawn content inside the inspector margins, set by the Repaint.</summary>
        public float ContentHeight;
    }

    /// <summary>
    /// A fixed-width utility window that drives a dump job. The job is advanced from EditorApplication.update, outside any GUI
    /// pass; when it yields a frame, the window draws it in one Layout and one Repaint inside the inspector's default margins,
    /// then the job resumes and reads the rects the Repaint produced. Both dumpers use it, so their geometry is comparable.
    /// The frame is drawn in an IMGUIContainer, as the Inspector draws an editor: an inspector may draw a field as a UI Toolkit
    /// element beside its IMGUI, and EditorWindow.OnGUI gives it no panel to put that element in (Spikes.md, M8). A second
    /// container, drawn last, reads the pixels.
    /// While a job runs, assembly reloads and auto-refresh are held back, and play mode, a reload or quitting the editor
    /// cancels the job so that its cleanup always runs.
    /// </summary>
    internal sealed class GoldenMasterHost : EditorWindow
    {
        public const float InspectorWidth = 450f;
        private const float WindowHeight = 640f;
        private const float AreaHeight = 100000f;
        private const double FrameTimeoutSeconds = 30d;

        private static GoldenMasterHost active;

        private IEnumerator<GoldenMasterFrame> job;
        private Action<bool> onFinished;
        private GoldenMasterFrame pending;
        private double pendingSince;
        private bool pendingLaidOut;
        private bool pendingRepainted;
        private bool pendingEventSent;
        private bool pendingEventDone;
        private bool pendingRead;
        private IMGUIContainer surface;
        private IMGUIContainer reader;
        private string progressInfo = string.Empty;
        private float progress;
        private bool cancelRequested;
        private bool locked;

        public static bool IsRunning => active != null;

        public static bool IsCancelRequested => active != null && active.cancelRequested;

        /// <summary>Starts <paramref name="dumpJob"/>; <paramref name="finished"/> receives false when it failed or was cancelled.</summary>
        public static bool Run(string title, IEnumerator<GoldenMasterFrame> dumpJob, Action<bool> finished)
        {
            if (active != null)
            {
                Debug.LogError("[Quetz] A golden-master dump is already running.");
                return false;
            }

            GoldenMasterHost window = CreateInstance<GoldenMasterHost>();
            window.titleContent = new GUIContent(title);
            window.job = dumpJob;
            window.onFinished = finished;
            window.minSize = new Vector2(InspectorWidth, WindowHeight);
            window.maxSize = new Vector2(InspectorWidth, WindowHeight);
            window.ShowUtility();
            window.position = new Rect(60f, 60f, InspectorWidth, WindowHeight);
            window.BuildPanel();
            GoldenMasterSaveGuard.Reset();
            active = window;
            window.Lock();
            return true;
        }

        /// <summary>Called by the running job between frames to update the progress bar.</summary>
        public static void ReportProgress(string info, float value)
        {
            if (active != null)
            {
                active.progressInfo = info;
                active.progress = value;
            }
        }

        private void BuildPanel()
        {
            surface = new IMGUIContainer(DrawFrame) { style = { flexGrow = 1f } };
            reader = new IMGUIContainer(ReadFrame) { style = { position = Position.Absolute, left = 0f, top = 0f, width = 1f, height = 1f } };
            rootVisualElement.Add(surface);
            rootVisualElement.Add(reader);
        }

        private void Lock()
        {
            locked = true;
            EditorApplication.LockReloadAssemblies();
            AssetDatabase.DisallowAutoRefresh();
            EditorApplication.update += Tick;
            AssemblyReloadEvents.beforeAssemblyReload += CancelNow;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            EditorApplication.quitting += CancelNow;
        }

        private void Unlock()
        {
            if (!locked)
            {
                return;
            }

            locked = false;
            EditorApplication.update -= Tick;
            AssemblyReloadEvents.beforeAssemblyReload -= CancelNow;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.quitting -= CancelNow;
            AssetDatabase.AllowAutoRefresh();
            EditorApplication.UnlockReloadAssemblies();
        }

        private void Tick()
        {
            if (EditorUtility.DisplayCancelableProgressBar(titleContent.text, progressInfo, progress))
            {
                cancelRequested = true;
            }

            if (pending != null)
            {
                if (!pendingRepainted || pendingRead)
                {
                    if (EditorApplication.timeSinceStartup - pendingSince < FrameTimeoutSeconds && !cancelRequested)
                    {
                        if (pendingRead)
                        {
                            // The repaint that drew this frame ended before the reader ran; draw it again so the read follows a draw.
                            pendingRepainted = false;
                            pendingLaidOut = false;
                            pendingRead = false;
                        }

                        DeliverPendingEvent();
                        RequestRepaint();
                        return;
                    }

                    pending.TimedOut = !cancelRequested;
                }

                pending = null;
            }

            bool hasNext;
            try
            {
                hasNext = job.MoveNext();
            }
            catch (Exception exception)
            {
                // The dump job is diagnostics code; a failure ends the dump but must not leave the host running.
                Debug.LogException(exception);
                Finish(false, true);
                return;
            }

            if (!hasNext)
            {
                Finish(!cancelRequested, true);
                return;
            }

            pending = job.Current;
            pendingSince = EditorApplication.timeSinceStartup;
            pendingLaidOut = false;
            pendingRepainted = false;
            pendingEventSent = false;
            pendingEventDone = false;
            pendingRead = false;
            if (pending != null)
            {
                DeliverPendingEvent();
                RequestRepaint();
            }
        }

        private void RequestRepaint()
        {
            // An inspector may have added elements to the panel; the reader must stay the last thing drawn.
            reader.BringToFront();
            surface.MarkDirtyRepaint();
            reader.MarkDirtyRepaint();
            Repaint();
        }

        private void DeliverPendingEvent()
        {
            if (pending == null || pending.SendFirst == null || pendingEventSent)
            {
                return;
            }

            pendingEventSent = true;
            SendEvent(pending.SendFirst);
        }

        private void DrawFrame()
        {
            EventType eventType = Event.current.type;
            if (pending == null || pendingRepainted)
            {
                return;
            }

            bool waitsForEvent = pending.SendFirst != null && !pendingEventDone;
            bool isSentEvent = waitsForEvent && pendingEventSent && eventType == pending.SendFirst.type;
            if (eventType != EventType.Layout && eventType != EventType.Repaint && !isSentEvent)
            {
                return;
            }

            if (eventType == EventType.Repaint && (!pendingLaidOut || waitsForEvent))
            {
                return;
            }

            float labelWidth = EditorGUIUtility.labelWidth;
            bool hierarchyMode = EditorGUIUtility.hierarchyMode;
            bool wideMode = EditorGUIUtility.wideMode;
            bool completed = false;
            Rect content = default;
            EditorGUIUtility.labelWidth = 0f;
            EditorGUIUtility.hierarchyMode = true;
            EditorGUIUtility.wideMode = InspectorWidth > 330f;
            try
            {
                GUILayout.BeginArea(new Rect(0f, -pending.ScrollY, InspectorWidth, AreaHeight));
                content = EditorGUILayout.BeginVertical(EditorStyles.inspectorDefaultMargins);
                pending.Draw();
                EditorGUILayout.EndVertical();
                GUILayout.EndArea();
                completed = true;
            }
            catch (Exception exception) when (!InvokeGuard.IsExitGui(exception))
            {
                // A drawer failure is recorded on the entry and the dump goes on with the next one.
                pending.Error = exception;
            }
            finally
            {
                EditorGUIUtility.labelWidth = labelWidth;
                EditorGUIUtility.hierarchyMode = hierarchyMode;
                EditorGUIUtility.wideMode = wideMode;
                if (isSentEvent)
                {
                    // The event is delivered once; the Repaint that ends the frame needs a Layout after it.
                    pendingEventDone = true;
                    pendingLaidOut = false;
                }
            }

            if (!completed)
            {
                if (pending.Error != null)
                {
                    // The drawer left layout groups open; end this event so Unity resets its GUI stacks.
                    pendingLaidOut = true;
                    pendingRepainted = true;
                    GUIUtility.ExitGUI();
                }

                return;
            }

            if (isSentEvent)
            {
                RunCallback(pending.AfterEvent);
            }
            else if (eventType == EventType.Layout)
            {
                pendingLaidOut = true;
            }
            else
            {
                pendingRepainted = true;
                pending.ContentHeight = content.yMax;
                pendingRead = pending.AfterRepaint != null;
            }
        }

        private void ReadFrame()
        {
            if (pending == null || !pendingRead || Event.current.type != EventType.Repaint)
            {
                return;
            }

            pendingRead = false;
            RunCallback(pending.AfterRepaint);
        }

        private void RunCallback(Action callback)
        {
            try
            {
                callback?.Invoke();
            }
            catch (Exception exception) when (!InvokeGuard.IsExitGui(exception))
            {
                // Job code that runs inside a GUI pass; its failure ends the frame like a drawer failure does.
                pending.Error = exception;
            }
        }

        private void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingEditMode)
            {
                Debug.LogWarning("[Quetz] Entering play mode cancelled the golden-master dump.");
                CancelNow();
            }
        }

        private void CancelNow()
        {
            if (active == this)
            {
                cancelRequested = true;
                Finish(false, false);
            }
        }

        private void Finish(bool succeeded, bool closeWindow)
        {
            Unlock();
            EditorUtility.ClearProgressBar();
            IEnumerator<GoldenMasterFrame> finishedJob = job;
            job = null;
            pending = null;
            Action<bool> callback = onFinished;
            onFinished = null;
            try
            {
                finishedJob?.Dispose();
            }
            catch (Exception exception)
            {
                // Disposing runs the job's cleanup; a failure there is reported, and the host still shuts down.
                Debug.LogException(exception);
                succeeded = false;
            }

            // Only now: the job's cleanup above runs project code, and the save guard keys on a running host.
            active = null;

            if (closeWindow)
            {
                Close();
            }

            callback?.Invoke(succeeded);
        }

        private void OnDisable()
        {
            CancelNow();
        }

        private void OnDestroy()
        {
            CancelNow();
        }
    }
}