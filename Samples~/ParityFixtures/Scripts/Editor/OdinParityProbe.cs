#if ODIN_INSPECTOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Sirenix.OdinInspector.Editor;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzParityFixtures.Editor
{
    /// <summary>
    /// Draws targets with Odin the way the golden master does, 450 px wide inside the inspector margins, and acts on what
    /// it drew: clicks, keys, typed text, commands, drags, context-menu items and PNG captures. It answers the questions in
    /// Documentation~/Decisions.md from outside Odin. Points are window coordinates; a property rect from Odin becomes one by
    /// subtracting the scroll offset, which <see cref="WindowRect"/> does.
    /// </summary>
    public sealed class OdinParityProbe : EditorWindow
    {
        public const float InspectorWidth = 450f;
        private const float AreaHeight = 20000f;
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        [NonSerialized] private PropertyTree tree;
        [NonSerialized] private SerializedObject serializedObject;
        private float scroll;

        public PropertyTree Tree => tree;
        public float ScrollOffset => scroll;
        public float ContentHeight { get; private set; }
        public int RepaintCount { get; private set; }
        public string LastError { get; private set; }

        public static OdinParityProbe Current => Resources.FindObjectsOfTypeAll<OdinParityProbe>().FirstOrDefault();

        public static OdinParityProbe Open(UnityEngine.Object[] targets, float height)
        {
            OdinParityProbe probe = Current;
            if (probe == null)
            {
                probe = CreateInstance<OdinParityProbe>();
                probe.titleContent = new GUIContent("Odin Parity Probe");
                probe.ShowUtility();
            }

            probe.position = new Rect(80f, 80f, InspectorWidth, height);
            probe.SetTargets(targets);
            return probe;
        }

        public void SetTargets(UnityEngine.Object[] targets)
        {
            DisposeTree();
            serializedObject = new SerializedObject(targets);
            tree = PropertyTree.Create(serializedObject);
            tree.DrawMonoScriptObjectField = GeneralDrawerConfig.Instance.ShowMonoScriptInEditor;
            scroll = 0f;
            LastError = null;
            Repaint();
        }

        public InspectorProperty Find(string path)
        {
            return tree.GetPropertyAtPath(path) ?? tree.GetPropertyAtUnityPath(path);
        }

        public Rect WindowRect(string path)
        {
            Rect rect = Find(path).LastDrawnValueRect;
            rect.y -= scroll;
            return rect;
        }

        public void ScrollTo(float offset)
        {
            scroll = Mathf.Max(0f, offset);
            Repaint();
        }

        public void ScrollToProperty(string path, float margin)
        {
            ScrollTo(Find(path).LastDrawnValueRect.y - margin);
        }

        public bool Click(Vector2 point, int button, EventModifiers modifiers, int clickCount)
        {
            bool down = SendEvent(new Event { type = EventType.MouseDown, mousePosition = point, button = button, modifiers = modifiers, clickCount = clickCount });
            bool up = SendEvent(new Event { type = EventType.MouseUp, mousePosition = point, button = button, modifiers = modifiers, clickCount = clickCount });
            return down || up;
        }

        public bool Click(Vector2 point)
        {
            return Click(point, 0, EventModifiers.None, 1);
        }

        public bool ClickProperty(string path, float dx, float dy)
        {
            Rect rect = WindowRect(path);
            return Click(new Vector2(rect.x + dx, rect.y + dy));
        }

        public void Key(KeyCode key, EventModifiers modifiers)
        {
            SendEvent(new Event { type = EventType.KeyDown, keyCode = key, modifiers = modifiers });
            SendEvent(new Event { type = EventType.KeyUp, keyCode = key, modifiers = modifiers });
        }

        public void Type(string text)
        {
            foreach (char character in text)
            {
                SendEvent(new Event { type = EventType.KeyDown, character = character });
            }
        }

        public bool Command(string commandName)
        {
            bool validated = SendEvent(new Event { type = EventType.ValidateCommand, commandName = commandName });
            bool executed = SendEvent(new Event { type = EventType.ExecuteCommand, commandName = commandName });
            return validated || executed;
        }

        public DragAndDropVisualMode Drag(UnityEngine.Object[] objects, Vector2 point, bool perform, EventModifiers modifiers)
        {
            DragAndDrop.PrepareStartDrag();
            DragAndDrop.objectReferences = objects;
            DragAndDrop.paths = objects.Select(AssetDatabase.GetAssetPath).Where(path => !string.IsNullOrEmpty(path)).ToArray();
            SendEvent(new Event { type = EventType.DragUpdated, mousePosition = point, modifiers = modifiers });
            DragAndDropVisualMode mode = DragAndDrop.visualMode;
            if (perform)
            {
                SendEvent(new Event { type = EventType.DragPerform, mousePosition = point, modifiers = modifiers });
            }

            SendEvent(new Event { type = EventType.DragExited, mousePosition = point, modifiers = modifiers });
            DragAndDrop.PrepareStartDrag();
            return mode;
        }

        public string[] MenuItems(string path)
        {
            GenericMenu menu = new GenericMenu();
            Find(path).PopulateGenericMenu(menu);
            return ReadMenu(menu).Select(item => item.Text + (item.Run == null ? " (disabled)" : string.Empty)).ToArray();
        }

        public bool RunMenuItem(string path, string itemText)
        {
            GenericMenu menu = new GenericMenu();
            Find(path).PopulateGenericMenu(menu);
            ProbeMenuItem item = ReadMenu(menu).FirstOrDefault(candidate => candidate.Text == itemText && candidate.Run != null);
            if (item.Run == null)
            {
                return false;
            }

            item.Run();
            Repaint();
            return true;
        }

        public string Capture(string file)
        {
            return CaptureWindow(this, file);
        }

        // Captures any editor window, popups included, from its back buffer, so it does not need to be in front.
        public static string CaptureWindow(EditorWindow window, string file)
        {
            object view = typeof(EditorWindow).GetField("m_Parent", Members)?.GetValue(window);
            MethodInfo grab = view?.GetType().GetMethod("GrabPixels", Members);
            if (grab == null)
            {
                return "<GrabPixels unavailable>";
            }

            float scale = EditorGUIUtility.pixelsPerPoint;
            int width = Mathf.RoundToInt(window.position.width * scale);
            int height = Mathf.RoundToInt(window.position.height * scale);
            RenderTexture target = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32);
            Texture2D texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            RenderTexture active = RenderTexture.active;
            try
            {
                grab.Invoke(view, new object[] { target, new Rect(0f, 0f, width, height) });
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
                Color32[] pixels = texture.GetPixels32();
                Color32[] flipped = new Color32[pixels.Length];
                for (int row = 0; row < height; row++)
                {
                    Array.Copy(pixels, row * width, flipped, (height - 1 - row) * width, width);
                }

                texture.SetPixels32(flipped);
                texture.Apply();
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllBytes(file, texture.EncodeToPNG());
                return file;
            }
            finally
            {
                RenderTexture.active = active;
                DestroyImmediate(texture);
                target.Release();
                DestroyImmediate(target);
            }
        }

        public static string[] OpenWindows()
        {
            return Resources.FindObjectsOfTypeAll<EditorWindow>().Select(window => window.GetType().FullName + " | " + window.titleContent.text + " | " + window.position).ToArray();
        }

        public void CloseProbe()
        {
            DisposeTree();
            Close();
        }

        private void OnGUI()
        {
            if (tree == null)
            {
                return;
            }

            float labelWidth = EditorGUIUtility.labelWidth;
            bool hierarchyMode = EditorGUIUtility.hierarchyMode;
            bool wideMode = EditorGUIUtility.wideMode;
            EditorGUIUtility.labelWidth = 0f;
            EditorGUIUtility.hierarchyMode = true;
            EditorGUIUtility.wideMode = InspectorWidth > 330f;
            try
            {
                GUILayout.BeginArea(new Rect(0f, -scroll, InspectorWidth, AreaHeight));
                EditorGUILayout.BeginVertical(EditorStyles.inspectorDefaultMargins);
                tree.Draw(true);
                EditorGUILayout.EndVertical();
                if (Event.current.type == EventType.Repaint)
                {
                    ContentHeight = GUILayoutUtility.GetLastRect().yMax;
                    RepaintCount++;
                }

                GUILayout.EndArea();
            }
            catch (Exception exception) when (!(exception is ExitGUIException))
            {
                LastError = exception.ToString();
            }
            finally
            {
                EditorGUIUtility.labelWidth = labelWidth;
                EditorGUIUtility.hierarchyMode = hierarchyMode;
                EditorGUIUtility.wideMode = wideMode;
            }
        }

        private void OnDestroy()
        {
            DisposeTree();
        }

        private void DisposeTree()
        {
            tree?.Dispose();
            tree = null;
            serializedObject?.Dispose();
            serializedObject = null;
        }

        private static IEnumerable<ProbeMenuItem> ReadMenu(GenericMenu menu)
        {
            if (!(typeof(GenericMenu).GetField("m_MenuItems", Members)?.GetValue(menu) is IEnumerable items))
            {
                yield break;
            }

            foreach (object item in items)
            {
                Type itemType = item.GetType();
                if (itemType.GetField("separator", Members)?.GetValue(item) is bool separator && separator)
                {
                    yield return new ProbeMenuItem { Text = "---" };
                    continue;
                }

                string text = itemType.GetField("content", Members)?.GetValue(item) is GUIContent content ? content.text : "<unavailable>";
                GenericMenu.MenuFunction function = itemType.GetField("func", Members)?.GetValue(item) as GenericMenu.MenuFunction;
                GenericMenu.MenuFunction2 function2 = itemType.GetField("func2", Members)?.GetValue(item) as GenericMenu.MenuFunction2;
                object userData = itemType.GetField("userData", Members)?.GetValue(item);
                Action run = null;
                if (function != null)
                {
                    run = () => function();
                }
                else if (function2 != null)
                {
                    run = () => function2(userData);
                }

                yield return new ProbeMenuItem { Text = text, Run = run };
            }
        }

        private struct ProbeMenuItem
        {
            public string Text;
            public Action Run;
        }
    }
}
#endif