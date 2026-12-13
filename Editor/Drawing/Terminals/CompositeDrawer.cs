using PD.QuetzInspector.Editor.State;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// A generic class or struct drawn by Quetz as a foldout: an 18 px header row with Unity's property scope (prefab bold,
    /// Unity's menu, no Quetz items, Q33), clickable under ReadOnly and disabled conditions with the toggle alone forced on (Q35); open,
    /// the children one indent level deeper, each in its own block (Decisions.md, L2).
    /// </summary>
    internal static class CompositeDrawer
    {
        public static void Draw(QuetzProperty node, GUIContent label)
        {
            if (DrawFoldout(node, label))
            {
                DrawChildren(node);
            }
        }

        /// <summary>The header row; true when the node is open this frame.</summary>
        public static bool DrawFoldout(QuetzProperty node, GUIContent label)
        {
            Rect header = QuetzLayout.FieldRow(QuetzLayout.LineHeight);
            bool expanded = node.State.Expanded;
            bool next;
            bool hierarchy = EditorGUIUtility.hierarchyMode && !IsInRow(node);
            SerializedProperty property = node.SerializedProperty;
            if (property != null)
            {
                // The property scope sees the member's own GUI.enabled, so EndProperty builds Unity's read-only menu (Paste disabled, no
                // Apply or Revert) for a read-only header; only the toggle is forced on.
                using (PropertyScope scope = new PropertyScope(header, label, property))
                {
                    using (new ForceEnabledScope(true))
                    using (new HierarchyModeScope(hierarchy))
                    {
                        next = EditorGUI.Foldout(header, expanded, scope.Label, true);
                    }
                }
            }
            else
            {
                using (new ForceEnabledScope(true))
                using (new HierarchyModeScope(hierarchy))
                {
                    next = EditorGUI.Foldout(header, expanded, label, true);
                }
            }

            if (next != expanded)
            {
                PropertyState.SetExpanded(node, next);
            }

            return expanded;
        }

        public static void DrawChildren(QuetzProperty node)
        {
            DrawContext context = DrawContext.Current;
            if (context == null)
            {
                return;
            }

            using (IndentScope.Add(1))
            {
                PropertyDrawing.DrawChildren(node, context);
            }
        }

        /// <summary>
        /// Whether the node is drawn in a list's row, at any depth, also through an inline editor. There the arrow stands inside the header, as
        /// Odin's does: in Unity's hierarchy mode it would stand left of it, in the cell of the row's drag handle.
        /// </summary>
        private static bool IsInRow(QuetzProperty node)
        {
            for (QuetzProperty current = node; current != null; current = current.Parent ?? current.Tree.Host?.Node)
            {
                if (current.ElementOf != null)
                {
                    return true;
                }
            }

            return false;
        }
    }
}