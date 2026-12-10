using System;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Values;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// A string drawn as a text area: MultiLineProperty (Lines x 18 px, content-independent) and Odin's drawer for Unity's [TextArea]
    /// (<see cref="TextAreaLink"/>). The label sits in the label column of the first 18 px, the text area with word wrap fills the value column,
    /// or the whole row under HideLabel; a read-only member's area is disabled. Only a user change is written: a text with CRLF line breaks
    /// is never normalised by drawing it.
    /// </summary>
    internal static class MultiLineDrawer
    {
        private static GUIStyle wrapped;
        private static bool stylesForProSkin;

        /// <summary>
        /// The word-wrapping text area style every Quetz text area draws and measures with: a copy of the skin's text area, made again when the
        /// editor theme changes (it changes without a domain reload, and a copy keeps the textures and colours of the skin it was made under).
        /// </summary>
        public static GUIStyle WrappedStyle
        {
            get
            {
                if (wrapped == null || stylesForProSkin != EditorGUIUtility.isProSkin)
                {
                    stylesForProSkin = EditorGUIUtility.isProSkin;
                    wrapped = new GUIStyle(EditorStyles.textArea) { wordWrap = true };
                }

                return wrapped;
            }
        }

        /// <summary>MultiLineProperty: a row of Lines (default 3) x 18 px.</summary>
        public static void Draw(QuetzProperty node, GUIContent label)
        {
            MultiLinePropertyAttribute attribute = node.Member?.GetAttribute<MultiLinePropertyAttribute>();
            int lines = Mathf.Max(1, attribute != null ? attribute.Lines : 3);
            Rect row = QuetzLayout.FieldRow(QuetzLayout.LineHeight * lines);
            DrawText(node, row, label);
        }

        /// <summary>Whether the member is a string drawn as a MultiLineProperty.</summary>
        public static bool AppliesMultiLine(QuetzProperty node)
        {
            return node.ValueType == typeof(string) && node.Member != null && node.Member.HasAttribute<MultiLinePropertyAttribute>();
        }

        /// <summary>Whether the member is a string with Unity's [TextArea] drawn by Odin's TextArea drawer (K5).</summary>
        public static bool AppliesTextArea(QuetzProperty node)
        {
            return node.ValueType == typeof(string) && node.Member != null && node.Member.HasAttribute<TextAreaAttribute>();
        }

        /// <summary>The text of the first target (a mixed node shows Unity's dash), as the text area reads it.</summary>
        public static string CurrentText(QuetzProperty node)
        {
            if (node.Kind == PropertyKind.Reflected)
            {
                object[] values = node.State.ReflectedValues;
                return values != null && values.Length > 0 ? values[0] as string ?? string.Empty : string.Empty;
            }

            return node.SerializedProperty != null ? node.SerializedProperty.stringValue ?? string.Empty : string.Empty;
        }

        /// <summary>The label and the text area in <paramref name="row"/>; writes only a user change.</summary>
        public static void DrawText(QuetzProperty node, Rect row, GUIContent label)
        {
            bool labelled = label != null && label != GUIContent.none && !string.IsNullOrEmpty(label.text);
            SerializedProperty property = node.Kind == PropertyKind.Reflected ? null : node.SerializedProperty;
            if (property != null)
            {
                bool mixed = property.hasMultipleDifferentValues;
                using (PropertyScope scope = new PropertyScope(row, label, property))
                using (new MixedValueScope(mixed))
                {
                    Rect area = TextRect(row, labelled, scope.Label);
                    string current = property.stringValue;
                    string picked;
                    EditorGUI.BeginChangeCheck();
                    using (IndentScope.Set(0))
                    {
                        picked = EditorGUI.TextArea(area, current, WrappedStyle);
                    }

                    if (!EditorGUI.EndChangeCheck() || string.Equals(picked, current, StringComparison.Ordinal) && !mixed)
                    {
                        return;
                    }

                    property.stringValue = picked;
                    ValueChangeTracker.MarkChanged(node);
                }

                return;
            }

            string value = CurrentText(node);
            bool reflectedMixed = node.State.IsMixed;
            string edited;
            bool changed;
            using (new MixedValueScope(reflectedMixed))
            {
                Rect area = TextRect(row, labelled, label);
                EditorGUI.BeginChangeCheck();
                using (IndentScope.Set(0))
                {
                    edited = EditorGUI.TextArea(area, value, WrappedStyle);
                }

                changed = EditorGUI.EndChangeCheck();
            }

            if (changed && node.State.Editable && (reflectedMixed || !string.Equals(edited, value, StringComparison.Ordinal)))
            {
                ReflectedWriter.Enqueue(node, -1, edited);
            }
        }

        /// <summary>The label in the first line's label column and the value column below and beside it; the whole row without a label.</summary>
        private static Rect TextRect(Rect row, bool labelled, GUIContent label)
        {
            if (!labelled)
            {
                return EditorGUI.IndentedRect(row);
            }

            EditorGUI.PrefixLabel(new Rect(row.x, row.y, row.width, QuetzLayout.LineHeight), label);
            float x = QuetzLayout.ValueX(row);
            return new Rect(x, row.y, Mathf.Max(0f, row.xMax - x), row.height);
        }
    }

    /// <summary>
    /// Odin's drawer for Unity's [TextArea(min, max)] on a string (Decisions.md, K5): a row of 19 + 13 x clamp(L, min, max) px ([TextArea] is (3, 3),
    /// so 58), L the text's visual line count with the word-wrapping text area style at the value column's width of the previous Repaint
    /// (GUILayout has none during Layout); the fixture and game dumps record 58 for 2 and 3 lines and 45 for an empty TextArea(2, 4) on both
    /// versions. The count is measured again only when the text or the width changed.
    /// </summary>
    internal sealed class TextAreaLink : DrawerLink
    {
        private const float BaseHeight = 19f;
        private const float LineStep = 13f;

        private static readonly GUIContent measured = new GUIContent();
        private static float lineHeight;
        private static GUIStyle lineStyle;

        private readonly int minLines;
        private readonly int maxLines;
        private string lastText;
        private float lastWidth = -1f;
        private int lastLines = 1;

        private TextAreaLink(int minLines, int maxLines)
        {
            this.minLines = Mathf.Max(1, minLines);
            this.maxLines = Mathf.Max(this.minLines, maxLines);
        }

        /// <summary>The link for a string with Unity's [TextArea], or null.</summary>
        public static TextAreaLink Create(QuetzProperty node)
        {
            TextAreaAttribute attribute = node.Member?.GetAttribute<TextAreaAttribute>();
            return attribute == null ? null : new TextAreaLink(attribute.minLines, attribute.maxLines);
        }

        public override bool Draw(QuetzProperty node, GUIContent label)
        {
            bool labelled = label != null && label != GUIContent.none && !string.IsNullOrEmpty(label.text);
            float block = node.State.LastBlockWidth > 0f ? node.State.LastBlockWidth : QuetzLayout.FallbackBlockWidth;
            float width = Mathf.Max(1f, labelled ? block - QuetzLayout.ValueOffset : block);
            int lines = Mathf.Clamp(Lines(MultiLineDrawer.CurrentText(node), width), minLines, maxLines);
            Rect row = QuetzLayout.FieldRow(BaseHeight + LineStep * lines);
            MultiLineDrawer.DrawText(node, row, label);
            return true;
        }

        private int Lines(string text, float width)
        {
            if (width.Equals(lastWidth) && string.Equals(text, lastText, StringComparison.Ordinal))
            {
                return lastLines;
            }

            GUIStyle style = MultiLineDrawer.WrappedStyle;
            if (lineStyle != style || lineHeight <= 0f)
            {
                lineStyle = style;
                measured.text = "x";
                lineHeight = Mathf.Max(1f, style.CalcHeight(measured, 1000f) - style.padding.vertical);
            }

            measured.text = text;
            float height = style.CalcHeight(measured, width) - style.padding.vertical;
            measured.text = string.Empty;
            lastText = text;
            lastWidth = width;
            lastLines = Mathf.Max(1, Mathf.RoundToInt(height / lineHeight));
            return lastLines;
        }
    }
}