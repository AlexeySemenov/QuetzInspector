using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// Vertical, Box, Button and Title groups for now (Decisions.md, K4): the members stacked in the group's block with no chrome. Their geometry
    /// is Phase 3's.
    /// </summary>
    internal static class InterimGroupDrawer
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