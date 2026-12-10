using System;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Tree;

namespace PD.QuetzInspector.Editor.State
{
    /// <summary>
    /// The texts a member's Title and SuffixLabel attributes take as plain text, "$member" or "@expression": one StringSlot per resolved
    /// text, evaluated on Layout on the first target's parent (PropertyState). A fault keeps the last text and feeds tier 0 (Decisions.md, K3).
    /// Indices: the title of the k-th Title attribute is 2k, its subtitle 2k + 1, the SuffixLabel after every Title. Built only for a member
    /// with at least one resolved text.
    /// </summary>
    internal sealed class AttributeTexts
    {
        private readonly StringSlot[] slots;
        private readonly string[] texts;

        private AttributeTexts(StringSlot[] slots, string[] texts)
        {
            this.slots = slots;
            this.texts = texts;
        }

        public int Count => slots.Length;

        /// <summary>The slot of a resolved text, null for a literal one.</summary>
        public StringSlot Slot(int index)
        {
            return slots[index];
        }

        /// <summary>The text to draw: the literal, or the last evaluation of the slot (its declared text until the first one).</summary>
        public string Text(int index)
        {
            return index >= 0 && index < texts.Length ? texts[index] : null;
        }

        /// <summary>The index of the member's SuffixLabel text.</summary>
        public static int SuffixIndex(MemberEntry member)
        {
            return 2 * TitleCount(member);
        }

        /// <summary>Null when every Title and SuffixLabel text of the member is literal.</summary>
        public static AttributeTexts For(MemberEntry member)
        {
            if (member == null || member.Attributes == null || member.Member == null)
            {
                return null;
            }

            int titles = TitleCount(member);
            SuffixLabelAttribute suffix = member.GetAttribute<SuffixLabelAttribute>();
            int count = 2 * titles + (suffix != null ? 1 : 0);
            if (count == 0)
            {
                return null;
            }

            StringSlot[] slots = new StringSlot[count];
            string[] texts = new string[count];
            bool resolved = false;
            Type owner = member.Member.DeclaringType;
            int title = 0;
            foreach (Attribute attribute in member.Attributes)
            {
                if (attribute is TitleAttribute titleAttribute)
                {
                    resolved |= Add(slots, texts, 2 * title, titleAttribute.Title, owner, member.Name, "Title", "Title");
                    resolved |= Add(slots, texts, 2 * title + 1, titleAttribute.Subtitle, owner, member.Name, "Title", "Subtitle");
                    title++;
                }
            }

            if (suffix != null)
            {
                resolved |= Add(slots, texts, count - 1, suffix.Label, owner, member.Name, "SuffixLabel", "Label");
            }

            return resolved ? new AttributeTexts(slots, texts) : null;
        }

        /// <summary>Evaluates every resolved text on <paramref name="parent"/>; a fault keeps the text it had.</summary>
        public void Refresh(object parent)
        {
            for (int i = 0; i < slots.Length; i++)
            {
                StringSlot slot = slots[i];
                if (slot != null && slot.TryEvaluate(parent, out string text, out _))
                {
                    texts[i] = text;
                }
            }
        }

        private static int TitleCount(MemberEntry member)
        {
            int count = 0;
            if (member?.Attributes == null)
            {
                return 0;
            }

            foreach (Attribute attribute in member.Attributes)
            {
                if (attribute is TitleAttribute)
                {
                    count++;
                }
            }

            return count;
        }

        private static bool Add(StringSlot[] slots, string[] texts, int index, string declared, Type owner, string member, string attribute, string slot)
        {
            texts[index] = declared;
            if (!LabelRules.IsResolved(declared))
            {
                return false;
            }

            slots[index] = StringSlot.Create(declared, SlotKeys.Make(owner, member, attribute, slot, declared));
            return true;
        }
    }
}