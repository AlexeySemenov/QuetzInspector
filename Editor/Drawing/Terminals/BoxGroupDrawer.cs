using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// A BoxGroup (Decisions.md, K4): a styled vertical group, so GUILayout puts each member at max(its margin, the padding), 4 px in on both
    /// sides whatever the member's own margins (a button too), 24 px under the header band (3 px with ShowLabel = false) and 3 px above the
    /// bottom; the box itself has no margin above and 2 px below (Odin's fixture dump: box 18/428, members 22/420). Inside a pinned
    /// HorizontalGroup column the members are pinned to the box's inner rect. The look is a person check.
    /// </summary>
    internal static class BoxGroupDrawer
    {
        private const float Inset = 4f;
        private const float HeaderHeight = 22f;
        private const float LabelIndent = 6f;

        private static readonly GUIContent title = new GUIContent();
        private static GUIStyle centeredLabel;
        private static bool stylesForProSkin;

        public static void Draw(QuetzProperty group, GUIContent label)
        {
            DrawContext context = DrawContext.Current;
            if (context == null)
            {
                return;
            }

            BoxGroupAttribute box = group.Group as BoxGroupAttribute;
            bool labelled = box == null || box.ShowLabel;
            using (VerticalBlock block = VerticalBlock.Begin(labelled ? QuetzStyles.BoxGroup : QuetzStyles.BoxGroupUnlabelled))
            {
                Rect rect = QuetzLayout.Override(block.Rect);
                if (Event.current.type == EventType.Repaint)
                {
                    Paint(rect, labelled ? box?.GroupName ?? group.State.Label.text : null, box != null && box.CenterLabel);
                }

                using (QuetzLayout.OverrideScope.InnerPinIfPinned(rect, Inset, Inset))
                {
                    PropertyDrawing.DrawChildren(group, context);
                }
            }
        }

        /// <summary>The box body and, when labelled, a header band with the group's name.</summary>
        private static void Paint(Rect rect, string name, bool centered)
        {
            EditorStyles.helpBox.Draw(rect, false, false, false, false);
            if (name == null)
            {
                return;
            }

            Rect header = new Rect(rect.x + 1f, rect.y + 1f, Mathf.Max(0f, rect.width - 2f), HeaderHeight - 2f);
            EditorGUI.DrawRect(header, EditorGUIUtility.isProSkin ? new Color(0f, 0f, 0f, 0.15f) : new Color(0f, 0f, 0f, 0.06f));
            title.text = name;
            Rect text = new Rect(header.x + LabelIndent, header.y, Mathf.Max(0f, header.width - 2f * LabelIndent), header.height);
            GUI.Label(text, title, centered ? CenteredLabel : EditorStyles.label);
            title.text = string.Empty;
        }

        /// <summary>A copy of the skin's label, centred, made again when the editor theme changes.</summary>
        private static GUIStyle CenteredLabel
        {
            get
            {
                if (centeredLabel == null || stylesForProSkin != EditorGUIUtility.isProSkin)
                {
                    stylesForProSkin = EditorGUIUtility.isProSkin;
                    centeredLabel = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleCenter };
                }

                return centeredLabel;
            }
        }
    }
}