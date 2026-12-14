using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Drawing;
using PD.QuetzInspector.Editor.Popups;
using PD.QuetzInspector.Editor.Values;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor
{
    /// <summary>IMGUI helpers that project code calls directly, such as list title-bar buttons.</summary>
    public static class QuetzEditorGUI
    {
        private const float ToolbarButtonWidth = 22f;
        private static readonly SkinIcon plusIcon = new SkinIcon("Toolbar Plus");
        private static readonly GUIContent plusContent = new GUIContent();

        // What GUILayoutUtility.GetLastRect answers while the current event is already used, as it is right after a clicked button.
        private static readonly Rect usedEventRect = new Rect(0f, 0f, 1f, 1f);

        // The toolbar button the current event clicked; null once another toolbar button is drawn.
        private static Rect? clickedButton;

        /// <summary>Draws a toolbar-style icon button in the current horizontal layout and returns true when clicked.</summary>
        public static bool ToolbarButton(SdfIconType icon, bool ignoreGUIEnabled)
        {
            bool wasEnabled = GUI.enabled;
            if (ignoreGUIEnabled)
            {
                GUI.enabled = true;
            }

            try
            {
                GUIContent content = GetIconContent(icon);
                Rect rect = GUILayoutUtility.GetRect(content, EditorStyles.toolbarButton, GUILayout.Width(ToolbarButtonWidth));
                bool clicked = GUI.Button(rect, content, EditorStyles.toolbarButton);
                clickedButton = clicked ? rect : (Rect?)null;
                return clicked;
            }
            finally
            {
                GUI.enabled = wasEnabled;
            }
        }

        /// <summary>
        /// Opens a searchable dropdown below <paramref name="activatorRect"/>, a GUI-space rect such as
        /// <c>GUILayoutUtility.GetLastRect()</c> right after the button that opened it: the click has used the event by then and Unity
        /// answers no rect, so the dropdown opens below the clicked toolbar button, or at the mouse after any other button. A '/' in an
        /// item name nests it. Call it inside a GUI event.
        /// </summary>
        public static void ShowDropdown<T>(Rect activatorRect, string title, IReadOnlyList<T> items, Func<T, string> getItemName, Action<T> onSelected)
        {
            // The confirm is project code that may add or remove list entries itself (a toolbar catalog): it runs inside the drawing tree's
            // project-callback scope, so the next Layout rebuilds the list without running its handlers (Decisions.md, K26).
            QuetzPropertyTree tree = DrawContext.Current?.Tree;
            Action<T> confirm = onSelected;
            if (tree != null && onSelected != null)
            {
                confirm = item =>
                {
                    using (ProjectCallbackScope.Enter(tree))
                    {
                        onSelected(item);
                    }
                };
            }

            QuetzDropdown.Show(ResolveActivator(activatorRect), title, items, getItemName, confirm);
        }

        private static Rect ResolveActivator(Rect activatorRect)
        {
            Event current = Event.current;
            if (current == null || current.type != EventType.Used || activatorRect != usedEventRect)
            {
                return activatorRect;
            }

            return clickedButton ?? new Rect(current.mousePosition, Vector2.zero);
        }

        private static GUIContent GetIconContent(SdfIconType icon)
        {
            switch (icon)
            {
                case SdfIconType.Plus:
                    // The current skin's icon, also after an editor-theme switch (IconContent would keep the first skin's).
                    plusContent.image = plusIcon.Image;
                    return plusContent;
                default:
                    return GUIContent.none;
            }
        }
    }
}