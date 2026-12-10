using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Drawing.Lanes;
using PD.QuetzInspector.Editor.Drawing.Terminals;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Unity;

namespace PD.QuetzInspector.Editor.Drawing
{
    /// <summary>
    /// Builds a node's drawer chain, outside in: the decorator lane when the node has decorators Quetz draws; one link per
    /// project attribute drawer, in the declaration order of the node's attributes (lane 3); the project value drawer for the declared
    /// type (lane 5), whose CallNextDrawer lands in the structural terminal of the node's kind (lane 6). No empty links.
    /// </summary>
    internal static class DrawerChainFactory
    {
        private static readonly TerminalLink leaf = new TerminalLink(LeafControls.Draw);
        private static readonly TerminalLink vector = new TerminalLink(VectorRow.Draw);
        private static readonly TerminalLink rect = new TerminalLink(RectRows.Draw);
        private static readonly TerminalLink composite = new TerminalLink(CompositeDrawer.Draw);
        private static readonly TerminalLink inline = new TerminalLink(InlinePropertyDrawer.Draw);
        private static readonly TerminalLink unity = new TerminalLink(UnityBridge.Draw);
        private static readonly TerminalLink interim = new TerminalLink(InterimCollectionDrawer.Draw);
        private static readonly TerminalLink reflected = new TerminalLink(ReflectedValueDrawer.Draw);
        private static readonly TerminalLink button = new TerminalLink(ButtonDrawer.Draw);
        private static readonly TerminalLink horizontal = new TerminalLink(HorizontalGroupDrawer.Draw);
        private static readonly TerminalLink interimGroup = new TerminalLink(InterimGroupDrawer.Draw);

        public static DrawerLink Build(QuetzProperty node)
        {
            if (node.Kind == PropertyKind.Interim && node.SerializedProperty != null && !node.UnityDrawer.HasDrawer && !node.UnityDrawer.HasDecorators)
            {
                // Classification does not look up collections; their decorators are Unity's to draw or Quetz's to draw like any other.
                node.UnityDrawer = UnityInternals.GetDrawerInfo(node.SerializedProperty);
            }

            DrawerLink head = Terminal(node);
            List<UserDrawerLink> user = UserLanes(node);
            if (user != null)
            {
                for (int i = user.Count - 1; i >= 0; i--)
                {
                    user[i].Next = head;
                    head = user[i];
                }

                foreach (UserDrawerLink link in user)
                {
                    link.Setup(node);
                }
            }

            DecoratorLane decorators = DecoratorLane.Create(node, UnityDrawsDecorators(node));
            if (decorators == null)
            {
                return head;
            }

            decorators.Next = head;
            return decorators;
        }

        /// <summary>Lanes 3 and 5: the project drawers that accept the node, attribute drawers first; null when there are none.</summary>
        private static List<UserDrawerLink> UserLanes(QuetzProperty node)
        {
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
                    Add(ref links, UserDrawerLink.TryCreate(node, valueDrawer));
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

        /// <summary>Whether Unity's own field draws the node's decorators (A6): a Unity-drawn node whose decorators cannot be skipped.</summary>
        public static bool UnityDrawsDecorators(QuetzProperty node)
        {
            switch (node.Kind)
            {
                case PropertyKind.UnityDrawn:
                case PropertyKind.UnityDefault:
                case PropertyKind.Interim:
                    return !UnityBridge.SkipsDecorators(node);
                default:
                    return false;
            }
        }

        /// <summary>A HorizontalGroup lays out its columns from its block width of the previous Repaint (GUILayout has none during Layout).</summary>
        public static bool UsesBlockWidth(QuetzProperty node)
        {
            return node.Kind == PropertyKind.Group && node.Group is HorizontalGroupAttribute;
        }

        /// <summary>
        /// The top margin the node's first row starts with: 2 for field-like rows, 0 for a node whose first reservation is zero-margin (a
        /// decorator row, a button, a [Min] row, a group, an inline host with a label). A decorator row of Unity's other decorators absorbs
        /// it, so the row and the block below it are as high as the decorator and the block.
        /// </summary>
        public static float LeadingTopMargin(QuetzProperty node, bool belowDecorators = false)
        {
            if (!belowDecorators && DecoratorLane.HasDecorators(node))
            {
                return 0f;
            }

            switch (node.Kind)
            {
                case PropertyKind.Method:
                    return 0f;
                case PropertyKind.Group:
                    if (node.Group is HorizontalGroupAttribute)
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
                case PropertyKind.Interim:
                    return interim;
                case PropertyKind.Reflected:
                    return reflected;
                case PropertyKind.Method:
                    return button;
                case PropertyKind.Group:
                    return node.Group is HorizontalGroupAttribute ? horizontal : interimGroup;
                default:
                    return unity;
            }
        }
    }
}