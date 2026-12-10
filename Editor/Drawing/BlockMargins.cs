using System.Collections.Generic;
using PD.QuetzInspector.Editor.Drawing.Lanes;
using PD.QuetzInspector.Editor.Drawing.Terminals;
using PD.QuetzInspector.Editor.Tree;

namespace PD.QuetzInspector.Editor.Drawing
{
    /// <summary>
    /// The side margins a node gives the vertical list it is drawn in (Decisions.md, L1), as GUILayout propagates them through none-style groups:
    /// 3 for field-like rows, 0 for a button, a [Min] row or a list holding a decorator's zero-margin row, the smallest of the children for
    /// an open foldout. Rows inside a HorizontalGroup column are drawn pinned and flush, so a group cannot read its columns' margins from
    /// GUILayout; this model gives it what a none-style row would pass outward (Odin's fixture dump: a group of plain columns is inset like
    /// a plain row, and one behind an indent space has no left margin).
    /// </summary>
    internal static class BlockMargins
    {
        public const int Field = 3;

        /// <summary>The margins the node and its decorator rows give the list, at the indent level it is drawn with.</summary>
        public static void InList(QuetzProperty node, int indentLevel, out int left, out int right)
        {
            if (PropertyDrawing.ChainOf(node) is DecoratorLane lane && lane.HasZeroMarginRow)
            {
                left = 0;
                right = 0;
                return;
            }

            Block(node, indentLevel, out left, out right);
        }

        /// <summary>The margins of the node's own block.</summary>
        public static void Block(QuetzProperty node, int indentLevel, out int left, out int right)
        {
            left = Field;
            right = Field;
            if (node.State.Fault != null)
            {
                return;
            }

            switch (node.Kind)
            {
                case PropertyKind.Method:
                    left = 0;
                    right = 0;
                    return;
                case PropertyKind.UnityDrawn:
                    if (UnityBridge.IsMinRow(node))
                    {
                        left = 0;
                        right = 0;
                    }

                    return;
                case PropertyKind.Group:
                    if (node.Group is HorizontalGroupAttribute)
                    {
                        HorizontalGroup(node, indentLevel, out left, out right);
                    }
                    else
                    {
                        Smallest(node.Children, indentLevel, out left, out right);
                    }

                    return;
                case PropertyKind.Composite:
                    if (node.IsInline)
                    {
                        if (!InlinePropertyDrawer.HasLabelColumn(node))
                        {
                            Smallest(node.Children, 0, out left, out right);
                        }

                        return;
                    }

                    if (node.State.Expanded)
                    {
                        Smallest(node.Children, indentLevel + 1, out int childLeft, out int childRight);
                        left = childLeft < left ? childLeft : left;
                        right = childRight < right ? childRight : right;
                    }

                    return;
                default:
                    return;
            }
        }

        /// <summary>
        /// A HorizontalGroup row passes outward its first column's left margin and its last column's right margin, as a none-style
        /// horizontal group does; an indent space in front of the columns makes the left margin 0. Columns draw at indent 0.
        /// </summary>
        public static void HorizontalGroup(QuetzProperty group, int indentLevel, out int left, out int right)
        {
            left = 0;
            right = 0;
            QuetzProperty first = null;
            QuetzProperty last = null;
            IReadOnlyList<QuetzProperty> members = group.Children;
            for (int i = 0; i < members.Count; i++)
            {
                if (PropertyDrawing.IsDrawnAsBlock(members[i]))
                {
                    first = first ?? members[i];
                    last = members[i];
                }
            }

            if (first == null)
            {
                return;
            }

            InList(first, 0, out int firstLeft, out _);
            InList(last, 0, out _, out int lastRight);
            left = indentLevel > 0 ? 0 : firstLeft;
            right = lastRight;
        }

        /// <summary>The component-wise minimum over the drawn nodes of a list; (0, 0) when nothing is drawn.</summary>
        private static void Smallest(IReadOnlyList<QuetzProperty> nodes, int indentLevel, out int left, out int right)
        {
            bool any = false;
            left = 0;
            right = 0;
            for (int i = 0; i < nodes.Count; i++)
            {
                if (!PropertyDrawing.IsDrawnAsBlock(nodes[i]))
                {
                    continue;
                }

                InList(nodes[i], indentLevel, out int nodeLeft, out int nodeRight);
                left = any && left < nodeLeft ? left : nodeLeft;
                right = any && right < nodeRight ? right : nodeRight;
                any = true;
            }
        }
    }
}