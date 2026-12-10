using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// A Rect as Odin draws it (Decisions.md, L7): a foldout like a composite's; open, a Position and a Size row, each a Vector2 row over two of
    /// the Rect's real fields; 58 px open.
    /// </summary>
    internal static class RectRows
    {
        public static void Draw(QuetzProperty node, GUIContent label)
        {
            if (CompositeDrawer.DrawFoldout(node, label))
            {
                CompositeDrawer.DrawChildren(node);
            }
        }
    }
}