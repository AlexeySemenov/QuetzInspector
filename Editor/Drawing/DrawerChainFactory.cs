using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Drawing.InlineEditors;
using PD.QuetzInspector.Editor.Drawing.Lanes;
using PD.QuetzInspector.Editor.Drawing.Lists;
using PD.QuetzInspector.Editor.Drawing.ManagedReferences;
using PD.QuetzInspector.Editor.Drawing.Tables;
using PD.QuetzInspector.Editor.Drawing.Terminals;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Unity;

namespace PD.QuetzInspector.Editor.Drawing
{
    /// <summary>
    /// Builds a node's drawer chain, outside in: the decorator lane when the node has decorators or Titles Quetz draws (lane 1, above the
    /// block); LabelWidth (outermost inside the block); the message lane when the node has message sources (lane 2); one link per project
    /// attribute drawer, in the declaration order of the node's attributes (lane 3); SuffixLabel (lane 4); the project value drawer for the
    /// declared type (lane 5), whose CallNextDrawer lands in an attribute terminal (AttributeTerminals) or the structural terminal of the
    /// node's kind (lane 6). No empty links.
    /// </summary>
    internal static class DrawerChainFactory
    {
        private static readonly TerminalLink leaf = new TerminalLink(LeafControls.Draw);
        private static readonly TerminalLink vector = new TerminalLink(VectorRow.Draw);
        private static readonly TerminalLink rect = new TerminalLink(RectRows.Draw);
        private static readonly TerminalLink composite = new TerminalLink(CompositeDrawer.Draw);
        private static readonly TerminalLink inline = new TerminalLink(InlinePropertyDrawer.Draw);
        private static readonly TerminalLink unity = new TerminalLink(UnityBridge.Draw);
        private static readonly TerminalLink list = new TerminalLink(ListDrawer.Draw);
        private static readonly TerminalLink table = new TerminalLink(TableListDrawer.Draw);
        private static readonly TerminalLink managed = new TerminalLink(ManagedReferenceDrawer.Draw);
        private static readonly TerminalLink inlineEditor = new TerminalLink(InlineEditorDrawer.Draw);
        private static readonly TerminalLink reflected = new TerminalLink(ReflectedValueDrawer.Draw);
        private static readonly TerminalLink button = new TerminalLink(ButtonDrawer.Draw);
        private static readonly TerminalLink horizontal = new TerminalLink(HorizontalGroupDrawer.Draw);
        private static readonly TerminalLink vertical = new TerminalLink(VerticalGroupDrawer.Draw);
        private static readonly TerminalLink box = new TerminalLink(BoxGroupDrawer.Draw);
        private static readonly TerminalLink buttonGroup = new TerminalLink(ButtonGroupDrawer.Draw);
        private static readonly TerminalLink titleGroup = new TerminalLink(TitleGroupDrawer.Draw);

        public static DrawerLink Build(QuetzProperty node)
        {
            if (IsCollection(node.Kind) && node.SerializedProperty != null && !node.UnityDrawer.HasDrawer && !node.UnityDrawer.HasDecorators)
            {
                // Classification does not look up a collection node's drawers; Quetz draws its decorators like any other node's.
                node.UnityDrawer = UnityInternals.GetDrawerInfo(node.SerializedProperty);
            }

            DrawerLink structural = Terminal(node);
            DrawerLink head = AttributeTerminals.Pick(node, structural) ?? structural;
            List<UserDrawerLink> attributeDrawers = UserLanes(node, out UserDrawerLink valueDrawer);
            head = Prepend(valueDrawer, head);
            head = Prepend(SuffixLabelLink.Create(node), head);
            if (attributeDrawers != null)
            {
                for (int i = attributeDrawers.Count - 1; i >= 0; i--)
                {
                    head = Prepend(attributeDrawers[i], head);
                }

                foreach (UserDrawerLink link in attributeDrawers)
                {
                    link.Setup(node);
                }
            }

            valueDrawer?.Setup(node);
            head = Prepend(MessageLane.Create(node), head);
            head = Prepend(LabelWidthLink.Create(node), head);
            return Prepend(DecoratorLane.Create(node, UnityDrawsDecorators(node)), head);
        }

        /// <summary><paramref name="link"/> in front of <paramref name="head"/>, or <paramref name="head"/> when there is no link.</summary>
        private static DrawerLink Prepend(DrawerLink link, DrawerLink head)
        {
            if (link == null)
            {
                return head;
            }

            link.Next = head;
            return link;
        }

        /// <summary>
        /// Lanes 3 and 5: the project drawers that accept the node, attribute drawers in declaration order (null when there are none) and the
        /// value drawer for the declared type.
        /// </summary>
        private static List<UserDrawerLink> UserLanes(QuetzProperty node, out UserDrawerLink valueLink)
        {
            valueLink = null;
            if (node.Member == null || node.Kind == PropertyKind.Group || node.IsComponent || DrawerCatalog.Drawers.Count == 0)
            {
                return null;
            }

            List<UserDrawerLink> links = null;
            List<Type> added = null;
            Type valueType = node.Kind == PropertyKind.Method ? null : node.ValueType;
            foreach (Attribute attribute in node.AttributeArray)
            {
                foreach (Type drawerType in DrawerCatalog.FindAttributeDrawers(attribute.GetType(), valueType))
                {
                    added = added ?? new List<Type>();
                    if (added.Contains(drawerType))
                    {
                        continue;
                    }

                    added.Add(drawerType);
                    Add(ref links, UserDrawerLink.TryCreate(node, drawerType));
                }
            }

            if (valueType != null && node.Kind != PropertyKind.Method)
            {
                Type valueDrawer = DrawerCatalog.FindValueDrawer(valueType);
                if (valueDrawer != null)
                {
                    valueLink = UserDrawerLink.TryCreate(node, valueDrawer);
                }
            }

            return links;
        }

        private static void Add(ref List<UserDrawerLink> links, UserDrawerLink link)
        {
            if (link == null)
            {
                return;
            }

            links = links ?? new List<UserDrawerLink>();
            links.Add(link);
        }

        /// <summary>
        /// Whether Unity's own field draws the node's decorators (A6): a Unity-drawn node whose decorators cannot be skipped. Never on a list
        /// element (Decisions.md, K33).
        /// </summary>
        public static bool UnityDrawsDecorators(QuetzProperty node)
        {
            if (node.ElementOf != null)
            {
                return false;
            }

            switch (node.Kind)
            {
                case PropertyKind.UnityDrawn:
                case PropertyKind.UnityDefault:
                    return !UnityBridge.SkipsDecorators(node);
                default:
                    return false;
            }
        }

        private static bool IsCollection(PropertyKind kind)
        {
            return kind == PropertyKind.List || kind == PropertyKind.ManagedReference || kind == PropertyKind.InlineEditor;
        }

        /// <summary>
        /// A HorizontalGroup lays out its columns, EnumToggleButtons its rows and Odin's TextArea its line count from the block width of the
        /// previous Repaint (GUILayout has none during Layout).
        /// </summary>
        public static bool UsesBlockWidth(QuetzProperty node)
        {
            return node.Kind == PropertyKind.Group ? node.Group is HorizontalGroupAttribute : AttributeTerminals.UsesBlockWidth(node);
        }

        /// <summary>
        /// The top margin the node's first row starts with: 2 for field-like rows, attribute terminals' rows and message boxes, 0 for a node whose
        /// first reservation is zero-margin (a decorator or Title row, a button, a [Min] row, a Horizontal, Box or Title group, a Button group
        /// with its row, an inline host with a label); a VerticalGroup's (and a Button group's without a visible button) is its first member's.
        /// A decorator row of Unity's other decorators absorbs it, so the row and the block below it are as high as the decorator and the block.
        /// </summary>
        public static float LeadingTopMargin(QuetzProperty node, bool belowDecorators = false)
        {
            if (!belowDecorators && DecoratorLane.HasDecorators(node))
            {
                return 0f;
            }

            if (node.State.Messages.Count > 0)
            {
                // The first message box row has field margins (Decisions.md Q05).
                return 2f;
            }

            switch (node.Kind)
            {
                case PropertyKind.Method:
                    return 0f;
                case PropertyKind.Group:
                    if (node.Group is HorizontalGroupAttribute || node.Group is BoxGroupAttribute || node.Group is TitleGroupAttribute ||
                        node.Group is ButtonGroupAttribute && ButtonGroupDrawer.HasButtonRow(node))
                    {
                        return 0f;
                    }

                    QuetzProperty firstMember = PropertyDrawing.FirstDrawnChild(node);
                    return firstMember != null ? LeadingTopMargin(firstMember) : 0f;
                case PropertyKind.Composite:
                    if (!node.IsInline)
                    {
                        return 2f;
                    }

                    if (InlinePropertyDrawer.HasLabelColumn(node))
                    {
                        return 0f;
                    }

                    QuetzProperty firstChild = PropertyDrawing.FirstDrawnChild(node);
                    return firstChild != null ? LeadingTopMargin(firstChild) : 0f;
                case PropertyKind.UnityDrawn:
                    return UnityBridge.IsMinRow(node) ? 0f : 2f;
                case PropertyKind.List:
                    return node.List != null && node.List.Settings.IsTable ? TableListDrawer.LeadingTopMargin(node) : ListDrawer.LeadingTopMargin(node);
                case PropertyKind.ManagedReference:
                    return ManagedReferenceDrawer.LeadingTopMargin(node);
                case PropertyKind.InlineEditor:
                    return InlineEditorDrawer.LeadingTopMargin(node);
                default:
                    return 2f;
            }
        }

        private static DrawerLink Terminal(QuetzProperty node)
        {
            switch (node.Kind)
            {
                case PropertyKind.Leaf:
                    return leaf;
                case PropertyKind.Vector:
                case PropertyKind.RectPart:
                    return vector;
                case PropertyKind.RectFoldout:
                    return rect;
                case PropertyKind.Composite:
                    return node.IsInline ? inline : composite;
                case PropertyKind.UnityDrawn:
                case PropertyKind.UnityDefault:
                    return unity;
                case PropertyKind.List:
                    return node.List != null && node.List.Settings.IsTable ? table : list;
                case PropertyKind.ManagedReference:
                    return managed;
                case PropertyKind.InlineEditor:
                    return inlineEditor;
                case PropertyKind.Reflected:
                    return reflected;
                case PropertyKind.Method:
                    return button;
                case PropertyKind.Group:
                    switch (node.Group)
                    {
                        case HorizontalGroupAttribute _:
                            return horizontal;
                        case BoxGroupAttribute _:
                            return box;
                        case ButtonGroupAttribute _:
                            return buttonGroup;
                        case TitleGroupAttribute _:
                            return titleGroup;
                        default:
                            return vertical;
                    }
                default:
                    return unity;
            }
        }
    }
}