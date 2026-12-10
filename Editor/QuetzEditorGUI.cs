using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Drawing;
using PD.QuetzInspector.Editor.Popups;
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
                return GUILayout.Button(GetIconContent(icon), EditorStyles.toolbarButton, GUILayout.Width(ToolbarButtonWidth));
            }
            finally
            {
                GUI.enabled = wasEnabled;
            }
        }

        /// <summary>
        /// Opens a searchable dropdown below <paramref name="activatorRect"/>, a GUI-space rect such as
        /// <c>GUILayoutUtility.GetLastRect()</c> right after the button that opened it. A '/' in an item name nests it.
        /// Call it inside a GUI event.
        /// </summary>
        public static void ShowDropdown<T>(Rect activatorRect, string title, IReadOnlyList<T> items, Func<T, string> getItemName, Action<T> onSelected)
        {
            QuetzDropdown.Show(activatorRect, title, items, getItemName, onSelected);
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