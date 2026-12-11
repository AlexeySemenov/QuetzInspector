using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Drawing;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Values;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.State.Messages
{
    /// <summary>
    /// The message sources of one node, built once from its attributes, each only where its rule applies (Decisions.md Q05, K19): InfoBox and
    /// ValidateInput on any node but an element (being [DontApplyToListElements], they stay on a list, a managed reference or an inline
    /// editor), Required on references (a list only when it is null), MinValue/MaxValue on numbers and vectors, AssetsOnly on Unity objects,
    /// MinMaxSlider on Vector2/Vector2Int, the element rules on elements and inside managed references through their element entries (K33).
    /// <see cref="Collect"/> refills the node's buffer on every Layout: faults first, then the InfoBoxes, then the validators, each tier in declaration order.
    /// </summary>
    internal sealed class MessageSet
    {
        private readonly MessageSource[] sources;
        private readonly TargetValues values;

        private MessageSet(MessageSource[] sources, TargetValues values)
        {
            this.sources = sources;
            this.values = values;
        }

        /// <summary>The node's sources, or null when it has none.</summary>
        public static MessageSet For(QuetzProperty node)
        {
            MemberEntry member = node.Member;
            if (member == null || member.Attributes == null || node.Kind == PropertyKind.Group)
            {
                return null;
            }

            List<MessageSource> found = null;
            if (node.Conditions != null && node.Conditions.SlotCount > 0 || node.LabelSlot != null || node.TooltipSlot != null || node.Texts != null ||
                node.DropdownGetter != null)
            {
                Add(ref found, new SlotFaultSource());
            }

            bool method = node.Kind == PropertyKind.Method;
            Type valueType = node.ValueType;
            Type owner = member.Member?.DeclaringType;
            // An element's texts name it as Odin does: "<List> [i]".
            string niceName = node.ElementOf != null ? (member.NiceName ?? node.ElementOf.Name) + " " + node.Name : member.NiceName ?? node.Name;
            bool boundsAdded = false;
            Attribute[] attributes = member.Attributes;
            for (int i = 0; i < attributes.Length; i++)
            {
                switch (attributes[i])
                {
                    case InfoBoxAttribute infoBox:
                        Add(ref found, new InfoBoxSource(infoBox, i, owner, member.Name));
                        break;
                    case ValidateInputAttribute validateInput when !method:
                        Add(ref found, new ValidateInputSource(validateInput, i, owner, member.Name, niceName));
                        break;
                    case RequiredAttribute _ when !method && RequiredSource.Applies(valueType):
                        Add(ref found, new RequiredSource(i, valueType, niceName));
                        break;
                    case MinValueAttribute _ when !boundsAdded && node.Clamp != null:
                    case MaxValueAttribute _ when !boundsAdded && node.Clamp != null:
                        boundsAdded = true;
                        Add(ref found, new BoundsSource(node.Clamp, valueType));
                        break;
                    case AssetsOnlyAttribute _ when !method && valueType != null && typeof(Object).IsAssignableFrom(valueType):
                        Add(ref found, new AssetsOnlySource(i));
                        break;
                    case MinMaxSliderAttribute slider when (valueType == typeof(Vector2) || valueType == typeof(Vector2Int)):
                        Add(ref found, new MinMaxRangeSource(slider, i));
                        break;
                }
            }

            return found == null ? null : new MessageSet(found.ToArray(), new TargetValues(node));
        }

        /// <summary>Every source, every Layout, no cached result and no write (Q06).</summary>
        public void Collect(QuetzProperty node, MessageBuffer messages)
        {
            for (int i = 0; i < sources.Length; i++)
            {
                sources[i].Collect(node, values, messages);
            }

            messages.SortByTierThenOrder();
        }

        private static void Add(ref List<MessageSource> found, MessageSource source)
        {
            found = found ?? new List<MessageSource>();
            found.Add(source);
        }
    }
}