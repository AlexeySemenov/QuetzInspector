using System;
using PD.QuetzInspector.Editor.State;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Lanes
{
    /// <summary>
    /// Lane 4, SuffixLabel: the next row the field takes is shared with the suffix (QuetzLayout.SuffixScope). Beside the field, the row takes
    /// a right margin of 4 ((3,4,2,2); (0,4,0,0) on a Unity [Min] row; flush in a HorizontalGroup column), the field gets the row less the
    /// suffix's width + 2, and the suffix is painted right-aligned in that strip; as an overlay the row is unchanged and the suffix is
    /// painted grey over the right end of the value. Below any Header (Q05). The text may be "$member" or "@expression" (AttributeTexts).
    /// </summary>
    internal sealed class SuffixLabelLink : DrawerLink
    {
        private const float Gap = 2f;
        private const float OverlayInset = 4f;

        private static GUIStyle besideStyle;
        private static GUIStyle overlayStyle;
        private static bool stylesForProSkin;

        private readonly bool overlay;
        private readonly int textIndex;
        private readonly string declared;
        private readonly GUIContent content = new GUIContent();
        private float width;
        private GUIStyle measuredWith;

        private SuffixLabelLink(SuffixLabelAttribute attribute, int textIndex)
        {
            overlay = attribute.Overlay;
            declared = attribute.Label ?? string.Empty;
            this.textIndex = textIndex;
        }

        /// <summary>The link for a member with SuffixLabel, or null.</summary>
        public static SuffixLabelLink Create(QuetzProperty node)
        {
            SuffixLabelAttribute attribute = node.Member?.GetAttribute<SuffixLabelAttribute>();
            return attribute == null ? null : new SuffixLabelLink(attribute, AttributeTexts.SuffixIndex(node.Member));
        }

        public override bool Draw(QuetzProperty node, GUIContent label)
        {
            string text = node.Texts != null ? node.Texts.Text(textIndex) ?? string.Empty : declared;
            GUIStyle beside = BesideStyle;
            if (!string.Equals(content.text, text, StringComparison.Ordinal) || measuredWith != beside)
            {
                content.text = text;
                measuredWith = beside;
                width = beside.CalcSize(content).x + Gap;
            }

            bool drew;
            using (QuetzLayout.SuffixScope.Begin(width, overlay))
            {
                drew = Next == null || Next.Draw(node, label);
                if (Event.current.type == EventType.Repaint && QuetzLayout.SuffixScope.TakenRow(out Rect row))
                {
                    Paint(row);
                }
            }

            return drew;
        }

        /// <summary>The suffix in its strip beside the field, or grey over the right end of the value; on a [Min] row, in its 18 px band.</summary>
        private void Paint(Rect row)
        {
            float top = row.height > QuetzLayout.LineHeight && row.height < 2f * QuetzLayout.LineHeight ? Mathf.Floor((row.height - QuetzLayout.LineHeight) / 2f) : 0f;
            float height = Mathf.Min(row.height, QuetzLayout.LineHeight);
            if (overlay)
            {
                GUI.Label(new Rect(row.x, row.y + top, Mathf.Max(0f, row.width - OverlayInset), height), content, OverlayStyle);
                return;
            }

            GUI.Label(new Rect(row.xMax - width, row.y + top, width, height), content, BesideStyle);
        }

        private static GUIStyle BesideStyle
        {
            get
            {
                BuildStyles();
                return besideStyle;
            }
        }

        private static GUIStyle OverlayStyle
        {
            get
            {
                BuildStyles();
                return overlayStyle;
            }
        }

        /// <summary>Copies of the skin's label, and the overlay's grey for that skin, made again when the editor theme changes.</summary>
        private static void BuildStyles()
        {
            if (besideStyle != null && stylesForProSkin == EditorGUIUtility.isProSkin)
            {
                return;
            }

            stylesForProSkin = EditorGUIUtility.isProSkin;
            besideStyle = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleRight };
            overlayStyle = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleRight };
            overlayStyle.normal.textColor = stylesForProSkin ? new Color(0.55f, 0.55f, 0.55f, 1f) : new Color(0.45f, 0.45f, 0.45f, 1f);
        }
    }
}