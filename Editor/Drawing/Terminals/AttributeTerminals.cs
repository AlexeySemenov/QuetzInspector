using PD.QuetzInspector.Editor.Tree;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// The attribute drawers that replace a node's structural terminal (lane 6): at most one per node, in this precedence: ValueDropdown,
    /// AssetSelector, PreviewField, EnumToggleButtons, MinMaxSlider, MultiLineProperty, Odin's TextArea for Unity's [TextArea]; a project value
    /// drawer still sits before it and its CallNextDrawer lands in it. Each works on a serialized leaf and on a [ShowInInspector] member.
    /// </summary>
    internal static class AttributeTerminals
    {
        private static readonly TerminalLink minMaxSlider = new TerminalLink(MinMaxSliderDrawer.Draw);
        private static readonly TerminalLink multiLine = new TerminalLink(MultiLineDrawer.Draw);

        /// <summary>
        /// The attribute terminal for <paramref name="node"/>, or null when its structural terminal draws it; ValueDropdown falls back to
        /// <paramref name="structural"/> while its getter faults.
        /// </summary>
        public static DrawerLink Pick(QuetzProperty node, DrawerLink structural)
        {
            if (node.Member == null)
            {
                return null;
            }

            if (NodeClassifier.DrawsValueDropdown(node))
            {
                return ValueDropdownLink.Create(node, structural);
            }

            if (NodeClassifier.DrawsAssetSelector(node))
            {
                return AssetSelectorLink.Create(node);
            }

            bool leaf = node.Kind == PropertyKind.Leaf || node.Kind == PropertyKind.Reflected;
            if (leaf && PreviewFieldDrawer.Applies(node))
            {
                return PreviewFieldDrawer.Create(node);
            }

            if (leaf && EnumToggleButtonsDrawer.Applies(node))
            {
                return EnumToggleButtonsDrawer.Create(node);
            }

            if ((node.Kind == PropertyKind.Vector || node.Kind == PropertyKind.Reflected) && (node.ValueType == typeof(Vector2) || node.ValueType == typeof(Vector2Int)) &&
                node.Member.HasAttribute<MinMaxSliderAttribute>())
            {
                return minMaxSlider;
            }

            if (leaf && MultiLineDrawer.AppliesMultiLine(node))
            {
                return multiLine;
            }

            if (leaf && MultiLineDrawer.AppliesTextArea(node))
            {
                return TextAreaLink.Create(node);
            }

            return null;
        }

        /// <summary>Whether the node's terminal lays out from its block width of the previous Repaint: EnumToggleButtons, Odin's TextArea.</summary>
        public static bool UsesBlockWidth(QuetzProperty node)
        {
            if (node.Member == null || node.Kind != PropertyKind.Leaf && node.Kind != PropertyKind.Reflected || NodeClassifier.DrawsValueDropdown(node) ||
                NodeClassifier.DrawsAssetSelector(node) || PreviewFieldDrawer.Applies(node))
            {
                return false;
            }

            return EnumToggleButtonsDrawer.Applies(node) || MultiLineDrawer.AppliesTextArea(node) && !MultiLineDrawer.AppliesMultiLine(node);
        }
    }
}