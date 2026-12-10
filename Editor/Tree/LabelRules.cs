using System;
using System.Reflection;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.Utilities;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Tree
{
    /// <summary>How a node's label text, tooltip and hidden flag are derived.</summary>
    internal static class LabelRules
    {
        private const string BackingFieldSuffix = ">k__BackingField";
        private static readonly string[] componentLabels = { "X", "Y", "Z", "w" };

        /// <summary>"&lt;X&gt;k__BackingField" to "X"; any other name unchanged.</summary>
        public static string StripBackingField(string name)
        {
            if (name != null && name.Length > BackingFieldSuffix.Length + 1 && name[0] == '<' && name.EndsWith(BackingFieldSuffix, StringComparison.Ordinal))
            {
                return name.Substring(1, name.Length - BackingFieldSuffix.Length - 1);
            }

            return name;
        }

        public static string Nicify(string name)
        {
            return string.IsNullOrEmpty(name) ? string.Empty : ObjectNames.NicifyVariableName(StripBackingField(name));
        }

        /// <summary>The label of a vector component by index: X, Y, Z and a lower-case w, as Odin labels them (Decisions.md, L6).</summary>
        public static string ComponentLabel(int index)
        {
            return index >= 0 && index < componentLabels.Length ? componentLabels[index] : index.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>Fills <paramref name="label"/> for a member; <paramref name="hidden"/> is set by HideLabel.</summary>
        public static void ApplyMember(MemberEntry member, string fallbackText, GUIContent label, out bool hidden)
        {
            hidden = false;
            string text = member != null ? member.NiceName : fallbackText;
            string tooltip = string.Empty;
            if (member != null)
            {
                if (member.Member is MethodInfo)
                {
                    ButtonAttribute button = member.GetAttribute<ButtonAttribute>();
                    if (button != null && !string.IsNullOrEmpty(button.Name))
                    {
                        text = button.Name;
                    }
                }

                // A "$" or "@" LabelText keeps the member's name until the node's LabelSlot has been evaluated on Layout.
                LabelTextAttribute labelText = member.GetAttribute<LabelTextAttribute>();
                if (labelText != null && labelText.Text != null && !IsResolved(labelText.Text))
                {
                    text = labelText.Text;
                }

                hidden = member.HasAttribute<HideLabelAttribute>();
                tooltip = Tooltip(member);
            }

            label.text = hidden ? string.Empty : text ?? string.Empty;
            label.tooltip = tooltip;
            label.image = null;
        }

        /// <summary>
        /// The slots of a "$member" or "@expression" LabelText and PropertyTooltip, evaluated on the first target's parent on Layout
        /// (PropertyState); a literal text needs none.
        /// </summary>
        public static void CreateSlots(QuetzProperty node)
        {
            MemberEntry member = node.Member;
            if (member == null || member.Member == null)
            {
                return;
            }

            LabelTextAttribute labelText = member.GetAttribute<LabelTextAttribute>();
            if (labelText != null && IsResolved(labelText.Text))
            {
                node.LabelSlot = StringSlot.Create(labelText.Text, SlotKeys.Make(member.Member.DeclaringType, member.Name, "LabelText", "Text", labelText.Text));
            }

            PropertyTooltipAttribute tooltip = member.GetAttribute<PropertyTooltipAttribute>();
            if (tooltip != null && IsResolved(tooltip.Tooltip))
            {
                node.TooltipSlot = StringSlot.Create(tooltip.Tooltip, SlotKeys.Make(member.Member.DeclaringType, member.Name, "PropertyTooltip", "Tooltip", tooltip.Tooltip));
            }

            node.Texts = AttributeTexts.For(member);
            SuffixLabelAttribute suffix = member.GetAttribute<SuffixLabelAttribute>();
            node.HasSuffix = suffix != null && !suffix.Overlay;
        }

        /// <summary>A text resolved at edit time: "$member" or "@expression".</summary>
        public static bool IsResolved(string text)
        {
            return !string.IsNullOrEmpty(text) && (text[0] == '$' || text[0] == '@');
        }

        private static string Tooltip(MemberEntry member)
        {
            PropertyTooltipAttribute quetzTooltip = member.GetAttribute<PropertyTooltipAttribute>();
            if (quetzTooltip != null && !string.IsNullOrEmpty(quetzTooltip.Tooltip) && !IsResolved(quetzTooltip.Tooltip))
            {
                return quetzTooltip.Tooltip;
            }

            TooltipAttribute unityTooltip = member.GetAttribute<TooltipAttribute>();
            return unityTooltip != null ? unityTooltip.tooltip ?? string.Empty : string.Empty;
        }
    }
}