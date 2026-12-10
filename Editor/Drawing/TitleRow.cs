using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing
{
    /// <summary>
    /// The title row of a Title attribute and of a TitleGroup (Decisions.md, Q27): an 8 px zero-margin reservation (none on the first root
    /// block), then a row 21 px high with its line (18 without it), 18 px more with a subtitle, margins (0,3,0,2) or (0,0,2,2) in a
    /// HorizontalGroup column; so a Title and a field are 49 px, 41 on the first root block, 51 in a column. The look is a person check.
    /// </summary>
    internal static class TitleRow
    {
        public const float Reservation = 8f;
        private const float LineRowHeight = 21f;
        private const float PlainRowHeight = 18f;
        private const float SubtitleHeight = 18f;
        private const float LineFromBottom = 4f;

        private static readonly GUIContent text = new GUIContent();
        private static GUIStyle subtitleStyle;
        private static bool stylesForProSkin;

        /// <summary>The row's height: 21 with its line, 18 without, plus 18 for a subtitle.</summary>
        public static float Height(bool hasSubtitle, bool horizontalLine)
        {
            return (horizontalLine ? LineRowHeight : PlainRowHeight) + (hasSubtitle ? SubtitleHeight : 0f);
        }

        /// <summary>Repaint only: the title (bold unless asked otherwise), the grey subtitle under it and the 1 px line across the row.</summary>
        public static void Paint(Rect row, string title, string subtitle, bool bold, bool horizontalLine)
        {
            Rect indented = EditorGUI.IndentedRect(row);
            text.text = title ?? string.Empty;
            GUI.Label(new Rect(indented.x, row.y + 1f, indented.width, PlainRowHeight), text, bold ? EditorStyles.boldLabel : EditorStyles.label);
            if (!string.IsNullOrEmpty(subtitle))
            {
                text.text = subtitle;
                GUI.Label(new Rect(indented.x, row.y + PlainRowHeight, indented.width, SubtitleHeight), text, SubtitleStyle);
            }

            text.text = string.Empty;
            if (horizontalLine)
            {
                Color color = EditorGUIUtility.isProSkin ? new Color(0.36f, 0.36f, 0.36f, 1f) : new Color(0.55f, 0.55f, 0.55f, 1f);
                EditorGUI.DrawRect(new Rect(indented.x, row.yMax - LineFromBottom, indented.width, 1f), color);
            }
        }

        /// <summary>A copy of the skin's mini label in that skin's grey, made again when the editor theme changes.</summary>
        private static GUIStyle SubtitleStyle
        {
            get
            {
                if (subtitleStyle == null || stylesForProSkin != EditorGUIUtility.isProSkin)
                {
                    stylesForProSkin = EditorGUIUtility.isProSkin;
                    subtitleStyle = new GUIStyle(EditorStyles.miniLabel);
                    subtitleStyle.normal.textColor = stylesForProSkin ? new Color(0.6f, 0.6f, 0.6f, 1f) : new Color(0.4f, 0.4f, 0.4f, 1f);
                }

                return subtitleStyle;
            }
        }
    }
}