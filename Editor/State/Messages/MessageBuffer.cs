using UnityEngine;

namespace PD.QuetzInspector.Editor.State.Messages
{
    /// <summary>What a message box is: an InfoBox, a validator's result or a resolver fault. Recorded as info, validation, fault.</summary>
    internal enum MessageKind
    {
        Info,
        Validation,
        Fault
    }

    /// <summary>The drawn order of a node's messages (Decisions.md Q05): faults, then InfoBoxes, then validators.</summary>
    internal enum MessageTier
    {
        Fault = 0,
        InfoBox = 1,
        Validator = 2
    }

    /// <summary>One message of a node this frame.</summary>
    internal readonly struct Message
    {
        public readonly MessageKind Kind;
        public readonly MessageTier Tier;

        /// <summary>The attribute's declaration index on the member.</summary>
        public readonly int Order;

        public readonly InfoMessageType Severity;

        /// <summary>The same instance while its inputs do not change.</summary>
        public readonly string Text;

        public Message(MessageKind kind, MessageTier tier, int order, InfoMessageType severity, string text)
        {
            Kind = kind;
            Tier = tier;
            Order = order;
            Severity = severity;
            Text = text;
        }

        /// <summary>The golden-master form "kind|Severity|text" (GoldenMaster.md, Messages).</summary>
        public string RecordText()
        {
            return KindName(Kind) + "|" + SeverityName(Severity) + "|" + (Text ?? string.Empty);
        }

        private static string KindName(MessageKind kind)
        {
            switch (kind)
            {
                case MessageKind.Validation:
                    return "validation";
                case MessageKind.Fault:
                    return "fault";
                default:
                    return "info";
            }
        }

        private static string SeverityName(InfoMessageType severity)
        {
            switch (severity)
            {
                case InfoMessageType.None:
                    return "None";
                case InfoMessageType.Warning:
                    return "Warning";
                case InfoMessageType.Error:
                    return "Error";
                default:
                    return "Info";
            }
        }
    }

    /// <summary>
    /// A node's messages of this frame: refilled on Layout, read by drawing and the recorder until the next Layout. The arrays only grow,
    /// and each row's GUIContent keeps its text while the message text does not change, so a steady frame allocates nothing here.
    /// </summary>
    internal sealed class MessageBuffer
    {
        private Message[] items = new Message[2];
        private GUIContent[] contents = new GUIContent[2];

        public int Count { get; private set; }

        public Message this[int index] => items[index];

        /// <summary>The GUIContent of row <paramref name="index"/>, its text the message's.</summary>
        public GUIContent Content(int index)
        {
            GUIContent content = contents[index];
            if (content == null)
            {
                content = new GUIContent();
                contents[index] = content;
            }

            string text = items[index].Text ?? string.Empty;
            if (!ReferenceEquals(content.text, text) && content.text != text)
            {
                content.text = text;
            }

            return content;
        }

        public void Clear()
        {
            for (int i = 0; i < Count; i++)
            {
                items[i] = default;
            }

            Count = 0;
        }

        public void Add(in Message message)
        {
            if (Count == items.Length)
            {
                Message[] grownItems = new Message[items.Length * 2];
                System.Array.Copy(items, grownItems, Count);
                items = grownItems;
                GUIContent[] grownContents = new GUIContent[contents.Length * 2];
                System.Array.Copy(contents, grownContents, contents.Length);
                contents = grownContents;
            }

            items[Count++] = message;
        }

        /// <summary>Stable insertion sort by tier, then declaration order: a node has a handful of messages.</summary>
        public void SortByTierThenOrder()
        {
            for (int i = 1; i < Count; i++)
            {
                Message current = items[i];
                int j = i - 1;
                while (j >= 0 && Precedes(current, items[j]))
                {
                    items[j + 1] = items[j];
                    j--;
                }

                items[j + 1] = current;
            }
        }

        /// <summary>The recorder's form of every message in drawn order; an empty array when there is none.</summary>
        public string[] RecordTexts()
        {
            if (Count == 0)
            {
                return System.Array.Empty<string>();
            }

            string[] texts = new string[Count];
            for (int i = 0; i < Count; i++)
            {
                texts[i] = items[i].RecordText();
            }

            return texts;
        }

        private static bool Precedes(in Message a, in Message b)
        {
            return a.Tier < b.Tier || (a.Tier == b.Tier && a.Order < b.Order);
        }
    }
}