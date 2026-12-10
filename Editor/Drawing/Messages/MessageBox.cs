using PD.QuetzInspector.Editor.State.Messages;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Messages
{
    /// <summary>
    /// One message box (Decisions.md Q05): a GUILayout row with margins (3,3,2,2), or (0,0,2,2) in a HorizontalGroup column, holding an icon cell
    /// that keeps the minimum height and a word-wrapped text cell, so GUILayout's own word-wrap sizer gives the box the height of its text at
    /// the width this Layout lays it out with: the current width at a root row, the floored previous width inside a column.
    /// </summary>
    internal static class MessageBox
    {
        public static void Draw(MessageBuffer messages, int index)
        {
            Message message = messages[index];
            GUIContent content = messages.Content(index);
            GUIStyle text = MessageMetrics.TextStyle(message.Kind);
            float inset = MessageMetrics.TextInset(message.Kind);
            float minimum = MessageMetrics.MinimumHeight(message.Kind, message.Severity);
            using (HorizontalBlock box = HorizontalBlock.Begin(QuetzLayout.MessageRowStyle))
            {
                // A MinHeight option on the text cell would replace the measured height; the minimum is a sibling cell instead.
                GUILayoutUtility.GetRect(inset, inset, minimum, minimum, MessageMetrics.IconCell);
                Rect cell = GUILayoutUtility.GetRect(content, text);
                if (Event.current.type == EventType.Repaint)
                {
                    FractionalLayout.AddRow(Mathf.Max(minimum, cell.height));
                    MessageMetrics.Paint(QuetzLayout.Override(box.Rect), message, content);
                }
            }
        }
    }
}