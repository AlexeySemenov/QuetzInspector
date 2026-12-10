using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Drawing;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Unity;
using PD.QuetzInspector.Editor.Values;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor
{
    /// <summary>The members of the inspected objects, as Quetz draws them.</summary>
    public sealed class QuetzPropertyTree : IDisposable
    {
        private readonly object[] weakTargets;
        private readonly Object[] targets;
        private List<QuetzProperty> rootProperties;
        private long lastFingerprint = long.MinValue;
        private bool undoPerformed;
        private bool rebuildPending;
        private bool resyncPending;
        private bool skipUntilLayout;
        private SerializedObject[] singleTargets;
        private int[] singleTargetStamps;
        private int layoutStamp;

        internal Action RepaintRequest;

        internal QuetzPropertyTree(SerializedObject serializedObject) : this(serializedObject, null)
        {
        }

        internal QuetzPropertyTree(SerializedObject serializedObject, ExpansionOverlay overlay)
        {
            UnitySerializedObject = serializedObject;
            Overlay = overlay;
            targets = serializedObject.targetObjects;
            weakTargets = new object[targets.Length];
            for (int i = 0; i < targets.Length; i++)
            {
                weakTargets[i] = targets[i];
            }

            RootType = targets.Length > 0 && targets[0] != null ? targets[0].GetType() : typeof(Object);
#if UNITY_6000_0_OR_NEWER
            // Decisions.md, L1 (root inset): on 6000.3 a ScriptableObject's root list sits directly in the host's padded group.
            WrapsRoot = !(targets.Length > 0 && targets[0] is ScriptableObject);
#else
            WrapsRoot = true;
#endif
            Changes = new ValueChangeTracker(this);
            Undo.undoRedoPerformed += OnUndoRedoPerformed;
        }

        public SerializedObject UnitySerializedObject { get; }

        public IReadOnlyList<object> WeakTargets => weakTargets;

        public IReadOnlyList<QuetzProperty> RootProperties
        {
            get
            {
                EnsureBuilt();
                return rootProperties;
            }
        }

        internal bool IsDisposed { get; private set; }

        internal Object[] Targets => targets;

        internal Type RootType { get; }

        /// <summary>Decisions.md, L1: the root list is wrapped in one extra GUIStyle.none vertical group (MonoBehaviour, or any target on 2022.3).</summary>
        internal bool WrapsRoot { get; }

        /// <summary>Non-null in dumps and InspectAll: expansion lives here instead of the persisted store.</summary>
        internal ExpansionOverlay Overlay { get; }

        /// <summary>m_Script, drawn disabled above the members and never recorded; null when the object has none.</summary>
        internal SerializedProperty ScriptProperty { get; private set; }

        /// <summary>OnValueChanged bookkeeping: changed nodes, the handlers they queue, the undo signatures (A3).</summary>
        internal ValueChangeTracker Changes { get; }

        /// <summary>Moves whenever nodes were built: a new root, or children built on first access.</summary>
        internal int StructureVersion { get; private set; }

        internal bool HasBuiltRoots => rootProperties != null;

        /// <summary>The fingerprint at the last point the tree and its targets agreed: after a Layout's update, an apply or a resync.</summary>
        internal long LastFingerprint => lastFingerprint;

        /// <summary>True once after Undo.undoRedoPerformed, until the next Layout reads it (A3).</summary>
        internal bool ConsumeUndoPerformed()
        {
            bool value = undoPerformed;
            undoPerformed = false;
            return value;
        }

        internal void BumpStructureVersion()
        {
            StructureVersion++;
        }

        /// <summary>
        /// A drawer failed and ends the event with ExitGUI: Unity may run the event after it against the Layout that was cut short, so
        /// nothing is drawn until the next Layout (fewer GUILayout calls than Layout reserved is safe).
        /// </summary>
        internal void SkipUntilLayout()
        {
            skipUntilLayout = true;
        }

        /// <summary>Asks the next Layout to read the targets again and check the structure (after a button ran outside any draw).</summary>
        internal void MarkForResync()
        {
            resyncPending = true;
        }

        internal void Draw()
        {
            if (IsDisposed)
            {
                return;
            }

            ExitGuiObserver.Reset();
            DrawContext context = DrawContext.Enter(this);
            try
            {
                try
                {
                    DrawBody(context);
                }
                catch (Exception exception) when (ExitGuiObserver.Observe(exception))
                {
                    // Never reached: the filter only records whether an ExitGUIException is unwinding, for the scopes below.
                }
            }
            finally
            {
                if (!IsDisposed)
                {
                    ApplyIfModified();
                }

                DrawContext.Exit(context);
            }
        }

        private void DrawBody(DrawContext context)
        {
            if (!TargetsAlive())
            {
                return;
            }

            EventType eventType = Event.current.type;
            if (eventType == EventType.Layout)
            {
                skipUntilLayout = false;
                layoutStamp++;
                bool undo = ConsumeUndoPerformed();
                long fingerprint = Fingerprint();
                if (undo || resyncPending || fingerprint != lastFingerprint)
                {
                    // Written outside this SerializedObject (an undo, a button, anyone's SetDirty): read it again, and mark its mixed-value
                    // cache dirty first, which Update alone keeps.
                    UnitySerializedObject.SetIsDifferentCacheDirty();
                    UnitySerializedObject.Update();
                }
                else
                {
                    // Every Layout: play-mode scripts change fields without dirtying them. The return value is never a change signal.
                    UnitySerializedObject.UpdateIfRequiredOrScript();
                }

                lastFingerprint = fingerprint;
                if (resyncPending)
                {
                    resyncPending = false;
                    if (rootProperties != null && !StructureCheck.Holds(this))
                    {
                        rebuildPending = true;
                    }
                }

                if (rebuildPending)
                {
                    rebuildPending = false;
                    rootProperties = null;
                }

                EnsureBuilt();
                StateRefresher.Refresh(this);
                Changes.CheckUndo(undo);
            }
            else if (rootProperties == null || rebuildPending || skipUntilLayout)
            {
                // Structure is decided on Layout only; draw from the next one (fewer GUILayout calls than Layout reserved is safe).
                RequestRepaint();
                return;
            }

            ScriptRow.Draw(this);
            context.FirstRootBlock = FirstRootBlock();
            int fractions = FractionalLayout.BeginTree();
            try
            {
                using (RootLayout.Begin(this))
                {
                    for (int i = 0; i < rootProperties.Count && !context.Aborted; i++)
                    {
                        PropertyDrawing.Draw(rootProperties[i], context);
                    }
                }
            }
            finally
            {
                FractionalLayout.EndTree(fractions);
            }
        }

        /// <summary>The first root node that takes a block this frame: a Header on it is 20 px high (Decisions.md, L3).</summary>
        private QuetzProperty FirstRootBlock()
        {
            for (int i = 0; i < rootProperties.Count; i++)
            {
                if (PropertyDrawing.IsDrawnAsBlock(rootProperties[i]))
                {
                    return rootProperties[i];
                }
            }

            return null;
        }

        /// <summary>
        /// Pending SerializedProperty writes are applied, the dirty fingerprint is taken again, and the nodes marked changed queue their
        /// OnValueChanged handlers, which run after the apply (A5).
        /// </summary>
        internal void ApplyIfModified()
        {
            if (IsDisposed || !TargetsAlive())
            {
                return;
            }

            if (UnitySerializedObject.hasModifiedProperties)
            {
                UnitySerializedObject.ApplyModifiedProperties();
                lastFingerprint = Fingerprint();
            }

            Changes.Flush();
        }

        /// <summary>Reads the targets again when their dirty counts moved since the tree last agreed with them (a drawer's in-place heal).</summary>
        internal void ResyncIfFingerprintMoved()
        {
            if (!IsDisposed && TargetsAlive() && Fingerprint() != lastFingerprint)
            {
                ResyncAfterExternalWrite();
            }
        }

        /// <summary>After a write outside the SerializedObject: read it again, take the fingerprint, check the structure (abort rule).</summary>
        internal void ResyncAfterExternalWrite()
        {
            if (IsDisposed || !TargetsAlive())
            {
                return;
            }

            // A write through another SerializedObject leaves this one's mixed-value cache stale across Update unless it is marked dirty.
            UnitySerializedObject.SetIsDifferentCacheDirty();
            UnitySerializedObject.Update();
            lastFingerprint = Fingerprint();
            if (rootProperties != null && !rebuildPending && !StructureCheck.Holds(this))
            {
                InvalidateStructure();
                DrawContext.Active?.StructureChanged();
                RequestRepaint();
            }
        }

        /// <summary>
        /// Whether the property's value differs between the targets. Unity's hasMultipleDifferentValues also says so for equal values in
        /// the members after a managed reference whose type differs between the targets (Odin, which compares values, records them as
        /// equal), so a mixed answer is checked against each target's own data.
        /// </summary>
        internal bool DiffersAcrossTargets(SerializedProperty property)
        {
            if (property == null || targets.Length < 2 || !property.hasMultipleDifferentValues)
            {
                return false;
            }

            SerializedProperty first = SingleTargetProperty(0, property.propertyPath);
            if (first == null)
            {
                return true;
            }

            for (int i = 1; i < targets.Length; i++)
            {
                SerializedProperty other = SingleTargetProperty(i, property.propertyPath);
                if (other == null || !SerializedProperty.DataEquals(first, other))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The property on a SerializedObject of target <paramref name="index"/> alone, read again once per Layout; null when that target
        /// was destroyed (the caller then keeps Unity's answer).
        /// </summary>
        private SerializedProperty SingleTargetProperty(int index, string path)
        {
            if (targets[index] == null)
            {
                return null;
            }

            if (singleTargets == null)
            {
                singleTargets = new SerializedObject[targets.Length];
                singleTargetStamps = new int[targets.Length];
            }

            SerializedObject single = singleTargets[index];
            if (single == null || single.targetObject != targets[index])
            {
                single?.Dispose();
                single = new SerializedObject(targets[index]);
                singleTargets[index] = single;
                singleTargetStamps[index] = layoutStamp;
            }
            else if (singleTargetStamps[index] != layoutStamp)
            {
                single.UpdateIfRequiredOrScript();
                singleTargetStamps[index] = layoutStamp;
            }

            return single.FindProperty(path);
        }

        /// <summary>The sum of the targets' dirty counts: it moves on every recorded change, ours or anyone else's.</summary>
        internal long Fingerprint()
        {
            long sum = 0;
            foreach (Object target in targets)
            {
                if (target != null)
                {
                    sum += EditorUtility.GetDirtyCount(target);
                }
            }

            return sum;
        }

        internal void RequestRepaint()
        {
            RepaintRequest?.Invoke();
        }

        /// <summary>Rebuilds the nodes on the next Layout (abort rule): the current event keeps drawing what its Layout reserved.</summary>
        internal void InvalidateStructure()
        {
            rebuildPending = true;
        }

        internal bool TargetsAlive()
        {
            if (targets.Length == 0)
            {
                return false;
            }

            foreach (Object target in targets)
            {
                if (target == null)
                {
                    return false;
                }
            }

            return true;
        }

        private void EnsureBuilt()
        {
            if (rootProperties != null)
            {
                return;
            }

            rootProperties = new List<QuetzProperty>();
            StructureVersion++;
            if (IsDisposed || !TargetsAlive())
            {
                return;
            }

            ScriptProperty = TreeBuilder.BuildRoot(this, rootProperties);
        }

        private void OnUndoRedoPerformed()
        {
            undoPerformed = true;
        }

        public void Dispose()
        {
            if (IsDisposed)
            {
                return;
            }

            IsDisposed = true;
            Undo.undoRedoPerformed -= OnUndoRedoPerformed;
            if (singleTargets != null)
            {
                foreach (SerializedObject single in singleTargets)
                {
                    single?.Dispose();
                }

                singleTargets = null;
            }

            rootProperties?.Clear();
            RepaintRequest = null;
        }
    }
}