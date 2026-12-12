using System.Collections.Generic;
using PD.QuetzInspector.Editor.Drawing.InlineEditors;
using PD.QuetzInspector.Editor.Drawing.Lanes;
using PD.QuetzInspector.Editor.Drawing.Lists;
using PD.QuetzInspector.Editor.Drawing.ManagedReferences;
using PD.QuetzInspector.Editor.Drawing.Tables;
using PD.QuetzInspector.Editor.Drawing.Terminals;
using PD.QuetzInspector.Editor.Tree;

namespace PD.QuetzInspector.Editor.Drawing
{
    /// <summary>
    /// The side margins a node gives the vertical list it is drawn in (Decisions.md, L1), as GUILayout propagates them through none-style groups:
    /// 3 for field-like rows, 0 for a button, a [Min] row, a Box or Title group, a Button group with its row or a list holding a decorator's or
    /// Title's zero-margin row, the smallest of the children for an open foldout, a VerticalGroup or a Button group without a visible button,
    /// and a right margin of 4 for a row beside its SuffixLabel. A list, a table, a managed reference and an inline editor take theirs from
    /// their drawers (Decisions.md, L27).
    /// Rows inside a HorizontalGroup column are drawn pinned and flush, so a group cannot read its columns' margins from GUILayout; this model
    /// gives it what a none-style row would pass outward (Odin's fixture dump: a group of plain columns is inset like a plain row, one behind
    /// an indent space has no left margin, and one whose last column holds a Title has no right margin).
    /// </summary>
    internal static class BlockMargins
    {
        public const int Field = 3;
        public const int Suffix = 4;

        /// <summary>
        /// The margins the node and its decorator rows give the list, at the indent level it is drawn with: the smallest of the rows' and the
        /// block's, where a Header's or Title's reservation and Unity's other decorators have none (the model is never asked about the first
        /// root block, which has no reservation).
        /// </summary>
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

        /// <summary>The margins of the node's own block; visible message boxes, field-like rows, cap each side at 3 (Decisions.md Q05), a suffix's 4 included.</summary>
        public static void Block(QuetzProperty node, int indentLevel, out int left, out int right)
        {
            OwnBlock(node, indentLevel, out left, out right);
            if (node.State.Visible && node.State.Messages.Count > 0)
            {
                left = left < Field ? left : Field;
                right = right < Field ? right : Field;
            }
        }

        private static void OwnBlock(QuetzProperty node, int indentLevel, out int left, out int right)
        {
            left = Field;
            right = Field;
            if (node.State.Fault != null)
            {
                return;
            }

            // A SuffixLabel beside the field gives the row the field takes a right margin of 4, on a zero-margin row too.
            int suffixRight = node.HasSuffix ? Suffix : 0;
            switch (node.Kind)
            {
                case PropertyKind.Method:
                    left = 0;
                    right = suffixRight;
                    return;
                case PropertyKind.UnityDrawn:
                    if (UnityBridge.IsMinRow(node))
                    {
                        left = 0;
                        right = suffixRight;
                    }
                    else if (node.HasSuffix)
                    {
                        right = Suffix;
                    }

                    return;
                case PropertyKind.Group:
                    if (node.Group is HorizontalGroupAttribute)
                    {
                        HorizontalGroup(node, indentLevel, out left, out right);
                    }
                    else if (node.Group is BoxGroupAttribute || node.Group is TitleGroupAttribute ||
                        node.Group is ButtonGroupAttribute && ButtonGroupDrawer.HasButtonRow(node))
                    {
                        left = 0;
                        right = 0;
                    }
                    else
                    {
                        Smallest(node.Children, indentLevel, out left, out right);
                    }

                    return;
                case PropertyKind.List:
                    if (node.List != null && node.List.Settings.IsTable)
                    {
                        TableListDrawer.Margins(node, indentLevel, out left, out right);
                    }
                    else
                    {
                        ListDrawer.Margins(node, indentLevel, out left, out right);
                    }

                    return;
                case PropertyKind.ManagedReference:
                    ManagedReferenceDrawer.Margins(node, indentLevel, out left, out right);
                    return;
                case PropertyKind.InlineEditor:
                    InlineEditorDrawer.Margins(node, indentLevel, out left, out right);
                    return;
                case PropertyKind.Composite:
                    if (node.IsInline)
                    {
                        if (!InlinePropertyDrawer.HasLabelColumn(node))
                        {
                            // The content is drawn at indent 0; its lists still count the reset levels (DrawContext.HeldIndent).
                            using (HeldIndentScope.Add(indentLevel))
                            {
                                Smallest(node.Children, 0, out left, out right);
                            }
                        }
                        else if (InlineHostFlushRight(node, indentLevel))
                        {
                            right = 0;
                        }

                        return;
                    }

                    if (node.HasSuffix)
                    {
                        right = Suffix;
                    }

                    if (node.State.Expanded)
                    {
                        Smallest(node.Children, indentLevel + 1, out int childLeft, out int childRight);
                        left = childLeft < left ? childLeft : left;
                        right = childRight < right ? childRight : right;
                    }

                    return;
                default:
                    if (node.HasSuffix)
                    {
                        right = Suffix;
                    }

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

        /// <summary>
        /// Whether an InlineProperty host with a label column ends without a right margin. On 2022.3 the host passes outward its content's
        /// right margin, as a none-style row whose last cell is the content does, so content whose rows have none (a Header or Title over its
        /// first member, a HorizontalGroup ending in such a column) leaves the host without one (Decisions.md, L29). On 6000.3 the host keeps
        /// the field margin.
        /// </summary>
        public static bool InlineHostFlushRight(QuetzProperty host, int indentLevel)
        {
#if UNITY_6000_0_OR_NEWER
            return false;
#else
            // A none-style vertical group's margin is the smallest of its rows'.
            IReadOnlyList<QuetzProperty> members = host.Children;
            using (HeldIndentScope.Add(indentLevel))
            {
                for (int i = 0; i < members.Count; i++)
                {
                    if (!PropertyDrawing.IsDrawnAsBlock(members[i]))
                    {
                        continue;
                    }

                    InList(members[i], 0, out _, out int right);
                    if (right == 0)
                    {
                        return true;
                    }
                }
            }

            return false;
#endif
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