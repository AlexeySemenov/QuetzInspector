using PD.QuetzInspector.Editor.Values;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// A [Button] or [ShowInInspector] method (Decisions.md, L10): one zero-margin row across the full width, 18 px (Small, the default), 31 px
    /// (Large) or ButtonHeight. A click schedules the method through ButtonInvoker, which runs it after the event.
    /// </summary>
    internal static class ButtonDrawer
    {
        public static void Draw(QuetzProperty node, GUIContent label)
        {
            Rect row = QuetzLayout.FlushRow(Height(node));
            if (GUI.Button(row, label))
            {
                ButtonInvoker.Schedule(node);
            }
        }

        public static float Height(QuetzProperty node)
        {
            ButtonAttribute button = node.Member?.GetAttribute<ButtonAttribute>();
            return button != null && button.ButtonHeight > 0 ? button.ButtonHeight : QuetzLayout.LineHeight;
        }
    }
}