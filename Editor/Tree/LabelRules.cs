using System;
using System.Reflection;
using PD.QuetzInspector.Editor.Resolvers;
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

                LabelTextAttribute labelText = member.GetAttribute<LabelTextAttribute>();
                if (labelText != null && labelText.Text != null)
                {
                    if (labelText.Text.Length > 0 && (labelText.Text[0] == '$' || labelText.Text[0] == '@'))
                    {
                        InvokeGuard.LogOnce("label:" + OwnerName(member) + "." + member.Name,
                            $"{OwnerName(member)}.{member.Name}: LabelText(\"{labelText.Text}\") needs Phase 3's resolver; the member's name is shown.");
                    }
                    else
                    {
                        text = labelText.Text;
                    }
                }

                hidden = member.HasAttribute<HideLabelAttribute>();
                tooltip = Tooltip(member);
            }

            label.text = hidden ? string.Empty : text ?? string.Empty;
            label.tooltip = tooltip;
            label.image = null;
        }

        private static string Tooltip(MemberEntry member)
        {
            PropertyTooltipAttribute quetzTooltip = member.GetAttribute<PropertyTooltipAttribute>();
            if (quetzTooltip != null && !string.IsNullOrEmpty(quetzTooltip.Tooltip) && quetzTooltip.Tooltip[0] != '$' && quetzTooltip.Tooltip[0] != '@')
            {
                return quetzTooltip.Tooltip;
            }

            TooltipAttribute unityTooltip = member.GetAttribute<TooltipAttribute>();
            return unityTooltip != null ? unityTooltip.tooltip ?? string.Empty : string.Empty;
        }

        private static string OwnerName(MemberEntry member)
        {
            return member.Member != null ? TypeNames.Format(member.Member.DeclaringType) : "?";
        }
    }
}