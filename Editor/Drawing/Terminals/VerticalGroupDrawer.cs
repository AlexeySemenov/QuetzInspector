using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// A VerticalGroup (Decisions.md, K4): the members stacked in the group's block with no chrome and no indent; its margins are its members'.
    /// As a HorizontalGroup column it is the column (L8); standalone it is the same stack (no Odin data).
    /// </summary>
    internal static class VerticalGroupDrawer
    {
        public static void Draw(QuetzProperty node, GUIContent label)
        {
            DrawContext context = DrawContext.Current;
            if (context != null)
            {
                PropertyDrawing.DrawChildren(node, context);
            }
        }
    }
}