using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// A composite with [InlineProperty] on the member or its type (Decisions.md, L9): no foldout, the children always drawn, one indent level
    /// reset to 0. With a label, the label sits in the label column of the host's first line and the content takes the value column
    /// (QuetzLayout.ValueX of the host, host width - ValueOffset); with HideLabel the content is the host's own list. The
    /// content restarts the root label width from its own left edge, or uses InlineProperty.LabelWidth (Q27).
    /// </summary>
    internal static class InlinePropertyDrawer
    {
        public static void Draw(QuetzProperty node, GUIContent label)
        {
            DrawContext context = DrawContext.Current;
            if (context == null)
            {
                return;
            }

            InlinePropertyAttribute inline = node.GetAttribute<InlinePropertyAttribute>();
            float contentLabelWidth = inline != null && inline.LabelWidth > 0 ? inline.LabelWidth : context.RootLabelWidth;
            if (!HasLabelColumn(node))
            {
                using (IndentScope.Set(0))
                using (new LabelWidthScope(contentLabelWidth))
                {
                    PropertyDrawing.DrawChildren(node, context);
                }

                return;
            }

            // A none-style horizontal block: its top and bottom margins are the smallest of its cells', so the content's own first and
            // last rows decide them (content y = host y); the label and end cells carry the host's side margins.
            using (HorizontalBlock host = HorizontalBlock.Begin(GUIStyle.none))
            {
                float offset = QuetzLayout.ValueOffset;
                Rect hostRect = QuetzLayout.Override(host.Rect);
                Rect labelCell = QuetzLayout.InlineLabelCell(offset);
                labelCell.x = hostRect.x;
                SerializedProperty property = node.SerializedProperty;
                if (property != null)
                {
                    using (PropertyScope scope = new PropertyScope(labelCell, label, property))
                    {
                        EditorGUI.PrefixLabel(labelCell, scope.Label);
                    }
                }
                else
                {
                    EditorGUI.PrefixLabel(labelCell, label);
                }

                // The content's own list keeps the inset rule (Decisions.md, L1) from the value column: GUILayout spends the content's margins
                // as spacing after the label, so its frame is mapped back onto the value column (ValueX, host width - ValueOffset).
                using (VerticalBlock content = VerticalBlock.Begin(GUIStyle.none))
                using (QuetzLayout.OverrideScope.Map(content.Rect, QuetzLayout.ValueX(hostRect), Mathf.Max(0f, hostRect.width - offset)))
                using (IndentScope.Set(0))
                using (new LabelWidthScope(contentLabelWidth))
                {
                    PropertyDrawing.DrawChildren(node, context);
                }

                QuetzLayout.InlineEndCell();
            }
        }

        /// <summary>Whether the host shows its label in a label column (no HideLabel).</summary>
        public static bool HasLabelColumn(QuetzProperty node)
        {
            return !node.State.LabelHidden;
        }
    }
}