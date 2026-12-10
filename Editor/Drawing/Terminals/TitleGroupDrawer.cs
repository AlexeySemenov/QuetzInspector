using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// A TitleGroup (Decisions.md, K4): its title is a decorator row drawn above the group's block (DecoratorLane, TitleRow), so the block holds
    /// only the members, with no indent and no bottom padding; the title row's 2 px bottom margin puts them 31 px below the group's top
    /// whether the first member's top margin is 2 or 0, and they keep the list's inset rule (Odin's fixture dump: 18/428 under a 6000.3
    /// ScriptableObject root, 21/422 in a MonoBehaviour's inset list).
    /// </summary>
    internal static class TitleGroupDrawer
    {
        public static void Draw(QuetzProperty group, GUIContent label)
        {
            DrawContext context = DrawContext.Current;
            if (context != null)
            {
                PropertyDrawing.DrawChildren(group, context);
            }
        }
    }
}