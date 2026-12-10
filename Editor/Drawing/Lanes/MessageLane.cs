using PD.QuetzInspector.Editor.Drawing.Messages;
using PD.QuetzInspector.Editor.State.Messages;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Lanes
{
    /// <summary>
    /// Lane 2 (Decisions.md Q05): the node's messages of this Layout inside its block, after the decorator rows and before the field, Unity-drawn
    /// rows included; resolver faults first, then InfoBoxes, then validators.
    /// </summary>
    internal sealed class MessageLane : DrawerLink
    {
        private static readonly MessageLane shared = new MessageLane();

        /// <summary>The lane for a node with message sources; null otherwise. The lane keeps no state of its own.</summary>
        public static MessageLane Create(QuetzProperty node)
        {
            return node.MessageSources != null ? new MessageLane() : null;
        }

        public override bool Draw(QuetzProperty node, GUIContent label)
        {
            MessageBuffer messages = node.State.Messages;
            for (int i = 0; i < messages.Count; i++)
            {
                MessageBox.Draw(messages, i);
            }

            return Next == null || Next.Draw(node, label);
        }
    }
}