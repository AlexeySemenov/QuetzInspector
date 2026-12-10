using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Unity;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Lanes
{
    /// <summary>
    /// Lane 1 (Decisions.md, L3): the member's Unity Header and Space attributes in declaration order with Odin's metrics, and Unity's other IMGUI
    /// decorators. Odin draws them in the list the node's block sits in, before the block, and records the node from the first decorator
    /// row to the end of its block; so does Quetz (<see cref="DrawAbove"/>). A Header is a zero-margin 8 px reservation (none on the first
    /// root block) and an 18 px label row with field side margins, whose bottom margin meets the block's top margin, so Header + field is
    /// 46 px (38 on the first root block). A Space is a GUILayout space: no margins of its own, no gap before it, 2 px after it. Another
    /// decorator is a zero-margin row of its height. The block keeps its own margins: in a list that GUILayout insets, the content of a
    /// decorated block is inset too, while the reservation keeps the recorded block flush (Decisions.md, L1).
    /// </summary>
    internal sealed class DecoratorLane : DrawerLink
    {
        private const float HeaderGap = 8f;

        private readonly Item[] items;
        private readonly GUIContent text = new GUIContent();

        private DecoratorLane(Item[] items)
        {
            this.items = items;
        }

        /// <summary>The lane for <paramref name="node"/>, or null when it has no decorator Quetz draws.</summary>
        public static DecoratorLane Create(QuetzProperty node, bool unityDrawsDecorators)
        {
            if (unityDrawsDecorators)
            {
                return null;
            }

            List<Item> collected = Collect(node);
            return collected == null ? null : new DecoratorLane(collected.ToArray());
        }

        /// <summary>Whether the node's block starts with a decorator row this frame (its chain begins with this lane).</summary>
        public static bool HasDecorators(QuetzProperty node)
        {
            if (node.Chain != null)
            {
                return node.Chain is DecoratorLane;
            }

            return !DrawerChainFactory.UnityDrawsDecorators(node) && Collect(node) != null;
        }

        /// <summary>
        /// Whether one of the lane's rows takes part in GUILayout's margins with zero side margins (a Header's reservation, another
        /// decorator's row), which makes the list it sits in flush; a Space does not take part.
        /// </summary>
        public bool HasZeroMarginRow
        {
            get
            {
                foreach (Item item in items)
                {
                    if (item.Kind != ItemKind.Space)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        /// <summary>Inside the block the lane draws nothing: its rows were drawn above the block by <see cref="DrawAbove"/>.</summary>
        public override bool Draw(QuetzProperty node, GUIContent label)
        {
            return Next == null || Next.Draw(node, label);
        }

        /// <summary>
        /// Draws the decorator rows in the current list, before the node's block. On Repaint, <paramref name="covered"/> is the extent of
        /// the rows (a Space contributes its x and height, not a width) and the result is true.
        /// </summary>
        public bool DrawAbove(QuetzProperty node, out Rect covered)
        {
            covered = default;
            bool repaint = Event.current.type == EventType.Repaint;
            bool any = false;
            DrawContext context = DrawContext.Current;
            bool firstRoot = context != null && context.FirstRootBlock == node;
            for (int i = 0; i < items.Length; i++)
            {
                Item item = items[i];
                Rect row;
                switch (item.Kind)
                {
                    case ItemKind.Header:
                        if (!(i == 0 && firstRoot))
                        {
                            Include(ref covered, ref any, QuetzLayout.FlushRow(HeaderGap), repaint);
                        }

                        row = QuetzLayout.HeaderLabelRow();
                        if (repaint)
                        {
                            text.text = item.Text;
                            GUI.Label(EditorGUI.IndentedRect(row), text, EditorStyles.boldLabel);
                        }

                        Include(ref covered, ref any, row, repaint);
                        break;
                    case ItemKind.Space:
                        GUILayout.Space(item.Fixed);
                        if (repaint)
                        {
                            Rect space = GUILayoutUtility.GetLastRect();
                            Rect placed = QuetzLayout.Override(space);
                            Include(ref covered, ref any, new Rect(placed.x, space.y, 0f, space.height), true);
                        }

                        break;
                    default:
                        float height = item.Decorator.GetHeight();
                        float reserved = i == items.Length - 1 && Next != null ? Mathf.Max(0f, height - DrawerChainFactory.LeadingTopMargin(node, true)) : height;
                        row = QuetzLayout.FlushRow(reserved);
                        item.Decorator.OnGUI(new Rect(row.x, row.y, row.width, height));
                        Include(ref covered, ref any, row, repaint);
                        break;
                }
            }

            return repaint && any;
        }

        /// <summary>The union of two rects, as the extent a recorded block covers.</summary>
        public static Rect Union(Rect a, Rect b)
        {
            float xMin = Mathf.Min(a.xMin, b.xMin);
            float yMin = Mathf.Min(a.yMin, b.yMin);
            return Rect.MinMaxRect(xMin, yMin, Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax));
        }

        private static void Include(ref Rect covered, ref bool any, Rect rect, bool repaint)
        {
            if (!repaint)
            {
                return;
            }

            covered = any ? Union(covered, rect) : rect;
            any = true;
        }

        private static List<Item> Collect(QuetzProperty node)
        {
            MemberEntry member = node.Member;
            if (member == null || member.Attributes == null)
            {
                return null;
            }

            List<Item> collected = null;
            List<DecoratorDrawer> unityDecorators = node.UnityDrawer.Decorators;
            bool[] used = unityDecorators != null ? new bool[unityDecorators.Count] : null;
            foreach (Attribute attribute in member.Attributes)
            {
                Item item;
                switch (attribute)
                {
                    case HeaderAttribute header:
                        item = new Item(ItemKind.Header, header.header, 0f, null);
                        break;
                    case SpaceAttribute space:
                        item = new Item(ItemKind.Space, null, space.height, null);
                        break;
                    case PropertyAttribute _:
                        DecoratorDrawer decorator = TakeDecorator(unityDecorators, used, attribute.GetType());
                        if (decorator == null || !UnityInternals.CanDecoratorDrawInImgui(decorator.GetType()))
                        {
                            continue;
                        }

                        item = new Item(ItemKind.Decorator, null, 0f, decorator);
                        break;
                    default:
                        continue;
                }

                collected = collected ?? new List<Item>();
                collected.Add(item);
            }

            return collected;
        }

        /// <summary>Unity's decorator for the next attribute of this type, in Unity's order (its handler builds them per attribute).</summary>
        private static DecoratorDrawer TakeDecorator(List<DecoratorDrawer> decorators, bool[] used, Type attributeType)
        {
            if (decorators == null)
            {
                return null;
            }

            for (int i = 0; i < decorators.Count; i++)
            {
                DecoratorDrawer decorator = decorators[i];
                if (!used[i] && decorator != null && decorator.attribute != null && decorator.attribute.GetType() == attributeType)
                {
                    used[i] = true;
                    return decorator;
                }
            }

            return null;
        }

        private enum ItemKind
        {
            Header,
            Space,
            Decorator
        }

        private readonly struct Item
        {
            public readonly ItemKind Kind;
            public readonly string Text;
            public readonly float Fixed;
            public readonly DecoratorDrawer Decorator;

            public Item(ItemKind kind, string text, float fixedHeight, DecoratorDrawer decorator)
            {
                Kind = kind;
                Text = text;
                Fixed = fixedHeight;
                Decorator = decorator;
            }
        }
    }
}