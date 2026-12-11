using System;
using PD.QuetzInspector.Editor.Values.Lists;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Lists
{
    /// <summary>
    /// Set Collection Size (Decisions.md, Q33): a small drop-down window below the list header with the size field, focused. Return or the
    /// button sets the size of every target's list through ListOperations (new slots get fresh defaults, a smaller size removes from the end);
    /// Escape or closing the window changes nothing. It opens from the context menu's callback, so it is placed by the header's screen rect.
    /// </summary>
    internal sealed class ListSizeWindow : EditorWindow
    {
        private const string FieldName = "QuetzListSize";
        private const float Width = 180f;
        private const float Height = 46f;

        private static readonly GUIContent sizeLabel = new GUIContent("Size");
        private static readonly GUIContent applyLabel = new GUIContent("Set");

        [NonSerialized]
        private QuetzProperty list;

        [NonSerialized]
        private int size;

        [NonSerialized]
        private bool focused;

        public static void Open(Rect headerScreenRect, QuetzProperty list)
        {
            if (list?.SerializedProperty == null || list.Tree.IsDisposed)
            {
                return;
            }

            ListSizeWindow window = CreateInstance<ListSizeWindow>();
            window.list = list;
            window.size = list.SerializedProperty.arraySize;
            window.ShowAsDropDown(headerScreenRect, new Vector2(Mathf.Max(Width, headerScreenRect.width * 0.5f), Height));
        }

        private void OnGUI()
        {
            if (list == null || list.Tree.IsDisposed)
            {
                Close();
                return;
            }

            Event current = Event.current;
            if (current.type == EventType.KeyDown && current.keyCode == KeyCode.Escape)
            {
                current.Use();
                Close();
                return;
            }

            bool submit = current.type == EventType.KeyDown && (current.keyCode == KeyCode.Return || current.keyCode == KeyCode.KeypadEnter);
            Rect area = new Rect(4f, 4f, position.width - 8f, position.height - 8f);
            Rect field = new Rect(area.x, area.y, area.width, EditorGUIUtility.singleLineHeight);
            using (new LabelWidthScope(40f))
            {
                GUI.SetNextControlName(FieldName);
                size = Math.Max(0, EditorGUI.IntField(field, sizeLabel, size));
            }

            if (!focused)
            {
                focused = true;
                EditorGUI.FocusTextInControl(FieldName);
            }

            Rect button = new Rect(area.xMax - 60f, field.yMax + 4f, 60f, EditorGUIUtility.singleLineHeight);
            if (GUI.Button(button, applyLabel) || submit)
            {
                QuetzProperty target = list;
                int value = size;
                current.Use();
                Close();
                ListOperations.Request(target, new ListOp(ListOpKind.SetSize, size: value));
            }
        }
    }
}