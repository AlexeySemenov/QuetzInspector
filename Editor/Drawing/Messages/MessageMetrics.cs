using PD.QuetzInspector.Editor.State.Messages;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Messages
{
    /// <summary>
    /// The message boxes' measures, calibrated against Odin's dumps on 6000.3 and 2022.3 (Spikes.md, I5; Decisions.md, K20): the text is the
    /// editor's default font at size 10, word-wrapped, starting 25 px into an InfoBox and 31 px into a validation or fault box and ending
    /// 3 px before its right edge, with 3 px (InfoBox) or 6 px (validation) above and below it; an icon cell holds the minimum height (26
    /// Info and Error, 24 Warning, none for a None InfoBox, 32 for a validation or fault box). The same style serves both versions: one
    /// line is 12.11 px on 6000.3 and 12 on 2022.3, which GUILayout measures itself.
    /// </summary>
    internal static class MessageMetrics
    {
        public const float InfoInset = 25f;
        public const float ValidationInset = 31f;
        public const int RightInset = 3;
        private const int InfoPadding = 3;
        private const int ValidationPadding = 6;
        private const int FontSize = 10;
        private const float IconSize = 16f;
        private const float InfoIconX = 7f;
        private const float ValidationIconX = 13f;

        /// <summary>The icon cell: no margins, so the text cell's word-wrap width is the box's less the inset.</summary>
        public static readonly GUIStyle IconCell = new GUIStyle { margin = new RectOffset(0, 0, 0, 0), padding = new RectOffset(0, 0, 0, 0) };

        private static readonly GUIContent iconFallback = new GUIContent("!");
        private static readonly SkinIcon infoIcon = new SkinIcon("console.infoicon.sml");
        private static readonly SkinIcon warningIcon = new SkinIcon("console.warnicon.sml");
        private static readonly SkinIcon errorIcon = new SkinIcon("console.erroricon.sml");
        private static GUIStyle infoText;
        private static GUIStyle validationText;
        private static bool stylesForProSkin;

        public static float TextInset(MessageKind kind)
        {
            return kind == MessageKind.Info ? InfoInset : ValidationInset;
        }

        public static float MinimumHeight(MessageKind kind, InfoMessageType severity)
        {
            if (kind != MessageKind.Info)
            {
                return 32f;
            }

            switch (severity)
            {
                case InfoMessageType.None:
                    return 0f;
                case InfoMessageType.Warning:
                    return 24f;
                default:
                    return 26f;
            }
        }

        /// <summary>The word-wrapped text cell's style; GUILayout measures the text at the width the cell gets.</summary>
        public static GUIStyle TextStyle(MessageKind kind)
        {
            BuildForSkin();
            return kind == MessageKind.Info ? infoText : validationText;
        }

        /// <summary>
        /// One fill for every severity (Unity's help box), the 16 px icon 7 px (InfoBox) or 13 px (validation) into the box, none on a None
        /// InfoBox and Info's on a None validation (Q05), and the text; a validation or fault box is inset 1 px each side.
        /// </summary>
        public static void Paint(Rect box, Message message, GUIContent content)
        {
            bool info = message.Kind == MessageKind.Info;
            Rect painted = info ? box : new Rect(box.x + 1f, box.y, Mathf.Max(0f, box.width - 2f), box.height);
            EditorStyles.helpBox.Draw(painted, GUIContent.none, false, false, false, false);
            if (!(info && message.Severity == InfoMessageType.None))
            {
                Rect iconRect = new Rect(box.x + (info ? InfoIconX : ValidationIconX), box.y + Mathf.Floor((box.height - IconSize) * 0.5f), IconSize, IconSize);
                Texture icon = Icon(message.Severity);
                if (icon != null)
                {
                    GUI.DrawTexture(iconRect, icon, ScaleMode.ScaleToFit);
                }
                else
                {
                    GUI.Label(iconRect, iconFallback, EditorStyles.boldLabel);
                }
            }

            float inset = TextInset(message.Kind);
            Rect text = new Rect(box.x + inset, box.y, Mathf.Max(0f, box.width - inset), box.height);
            TextStyle(message.Kind).Draw(text, content, false, false, false, false);
        }

        private static GUIStyle Text(int vertical)
        {
            GUIStyle style = new GUIStyle
            {
                font = EditorStyles.helpBox.font,
                fontSize = FontSize,
                wordWrap = true,
                richText = false,
                alignment = TextAnchor.MiddleLeft,
                imagePosition = ImagePosition.TextOnly,
                clipping = TextClipping.Clip,
                stretchWidth = true,
                stretchHeight = false,
                margin = new RectOffset(0, 0, 0, 0),
                padding = new RectOffset(0, RightInset, vertical, vertical)
            };

            style.normal.textColor = EditorStyles.helpBox.normal.textColor;
            return style;
        }

        /// <summary>
        /// The text styles copy the skin's help box colour: they are made again when the editor theme changes, which happens without a domain
        /// reload. The icons follow the skin through <see cref="SkinIcon"/>.
        /// </summary>
        private static void BuildForSkin()
        {
            if (infoText != null && stylesForProSkin == EditorGUIUtility.isProSkin)
            {
                return;
            }

            stylesForProSkin = EditorGUIUtility.isProSkin;
            infoText = Text(InfoPadding);
            validationText = Text(ValidationPadding);
        }

        /// <summary>The severity's console icon in the current skin's variant.</summary>
        private static Texture Icon(InfoMessageType severity)
        {
            switch (severity)
            {
                case InfoMessageType.Warning:
                    return warningIcon.Image;
                case InfoMessageType.Error:
                    return errorIcon.Image;
                default:
                    return infoIcon.Image;
            }
        }
    }
}