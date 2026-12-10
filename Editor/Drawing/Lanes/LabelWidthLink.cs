using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Lanes
{
    /// <summary>
    /// LabelWidth: the member's label column, and so where its value column starts, for the member and everything drawn inside it. The
    /// outermost link inside the block; in a HorizontalGroup column it nests inside the column's own label width (Q16) and so replaces it.
    /// No recorded rect changes (Odin's dumps).
    /// </summary>
    internal sealed class LabelWidthLink : DrawerLink
    {
        private readonly float width;

        private LabelWidthLink(float width)
        {
            this.width = width;
        }

        /// <summary>The link for a member with LabelWidth, or null.</summary>
        public static LabelWidthLink Create(QuetzProperty node)
        {
            LabelWidthAttribute attribute = node.Member?.GetAttribute<LabelWidthAttribute>();
            return attribute != null && attribute.Width > 0f ? new LabelWidthLink(attribute.Width) : null;
        }

        public override bool Draw(QuetzProperty node, GUIContent label)
        {
            using (new LabelWidthScope(width))
            {
                return Next == null || Next.Draw(node, label);
            }
        }
    }
}