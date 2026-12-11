using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Unity;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Lanes
{
    /// <summary>
    /// Lane 1 (Decisions.md, L3): the member's Unity Header and Space attributes in declaration order with Odin's metrics, Unity's other IMGUI
    /// decorators, then the member's Title attributes (Q27: a Header stays above a Title in either order). Odin draws them in the list the
    /// node's block sits in, before the block, and records the node from the first decorator row to the end of its block; so does Quetz
    /// (<see cref="DrawAbove"/>). A Header is a zero-margin 8 px reservation (none on the first root block) and an 18 px label row with
    /// field side margins, whose bottom margin meets the block's top margin, so Header + field is 46 px (38 on the first root block). A Space
    /// is a GUILayout space: no margins of its own, no gap before it, 2 px after it. Another decorator is a zero-margin row of its height. A
    /// Title is the same reservation and a title row (TitleRow); a TitleGroup's title is drawn the same way above the group's block, so its
    /// members keep the list's inset rule. Where Unity draws the node's decorators (A6) the lane holds only the Titles. The block keeps its
    /// own margins: in a list that GUILayout insets, the content of a decorated block is inset too, while the reservation keeps the recorded
    /// block flush (Decisions.md, L1).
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
            List<Item> collected = Collect(node, unityDrawsDecorators);
            return collected == null ? null : new DecoratorLane(collected.ToArray());
        }

        /// <summary>Whether the node's block starts with a decorator row this frame (its chain begins with this lane).</summary>
        public static bool HasDecorators(QuetzProperty node)
        {
            if (node.Chain != null)
            {
                return node.Chain is DecoratorLane;
            }

            return Collect(node, DrawerChainFactory.UnityDrawsDecorators(node)) != null;
        }

        /// <summary>
        /// Whether one of the lane's rows takes part in GUILayout's margins with zero side margins (a Header's or Title's reservation, another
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
                    case ItemKind.Title:
                        if (!(i == 0 && firstRoot))
                        {
                            Include(ref covered, ref any, QuetzLayout.FlushRow(TitleRow.Reservation), repaint);
                        }

                        row = QuetzLayout.TitleRow(TitleRow.Height(item.HasSubtitle, item.HorizontalLine));
                        if (repaint)
                        {
                            TitleRow.Paint(row, ItemText(node, item.TextIndex, item.Text), ItemText(node, item.TextIndex < 0 ? -1 : item.TextIndex + 1, item.Subtitle), item.Bold,
                                item.HorizontalLine);
                        }

                        Include(ref covered, ref any, row, repaint);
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

        /// <summary>A Title's text: the node's evaluated "$"/"@" text when it has one, else the declared text.</summary>
        private static string ItemText(QuetzProperty node, int index, string declared)
        {
            return index >= 0 && node.Texts != null ? node.Texts.Text(index) ?? string.Empty : declared;
        }

        /// <summary>The lane's items: Header, Space and Unity's decorators in declaration order (none when Unity draws them), then the Titles.</summary>
        private static List<Item> Collect(QuetzProperty node, bool unityDrawsDecorators)
        {
            if (node.Kind == PropertyKind.Group)
            {
                if (!(node.Group is TitleGroupAttribute titleGroup))
                {
                    return null;
                }

                return new List<Item> { Item.Title(titleGroup.GroupName, null, true, true, -1) };
            }

            MemberEntry member = node.Member;
            if (member == null || member.Attributes == null)
            {
                return null;
            }

            List<Item> collected = null;
            List<Item> titles = null;

            // A list element keeps the list's Unity decorators on its entry for the record but draws none of them (Decisions.md, K33).
            bool element = node.ElementOf != null;
            List<DecoratorDrawer> unityDecorators = (unityDrawsDecorators || element) ? null : node.UnityDrawer.Decorators;
            bool[] used = unityDecorators != null ? new bool[unityDecorators.Count] : null;
            foreach (Attribute attribute in member.Attributes)
            {
                Item item;
                switch (attribute)
                {
                    case TitleAttribute title:
                        titles = titles ?? new List<Item>();
                        titles.Add(Item.Title(title.Title, title.Subtitle, title.Bold, title.HorizontalLine, 2 * titles.Count));
                        continue;
                    case HeaderAttribute header when !unityDrawsDecorators && !element:
                        item = new Item(ItemKind.Header, header.header, 0f, null);
                        break;
                    case SpaceAttribute space when !unityDrawsDecorators && !element:
                        item = new Item(ItemKind.Space, null, space.height, null);
                        break;
                    case PropertyAttribute _ when !unityDrawsDecorators && !element:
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

            if (titles != null)
            {
                collected = collected ?? new List<Item>();
                collected.AddRange(titles);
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
            Decorator,
            Title
        }

        private readonly struct Item
        {
            public readonly ItemKind Kind;
            public readonly string Text;
            public readonly float Fixed;
            public readonly DecoratorDrawer Decorator;
            public readonly string Subtitle;
            public readonly bool HasSubtitle;
            public readonly bool Bold;
            public readonly bool HorizontalLine;

            /// <summary>A Title's index in the node's AttributeTexts (its subtitle is the next one); -1 for a TitleGroup's literal title.</summary>
            public readonly int TextIndex;

            public Item(ItemKind kind, string text, float fixedHeight, DecoratorDrawer decorator)
                : this(kind, text, fixedHeight, decorator, null, false, false, -1)
            {
            }

            private Item(ItemKind kind, string text, float fixedHeight, DecoratorDrawer decorator, string subtitle, bool bold, bool horizontalLine,
                int textIndex)
            {
                Kind = kind;
                Text = text;
                Fixed = fixedHeight;
                Decorator = decorator;
                Subtitle = subtitle;
                HasSubtitle = !string.IsNullOrEmpty(subtitle);
                Bold = bold;
                HorizontalLine = horizontalLine;
                TextIndex = textIndex;
            }

            public static Item Title(string text, string subtitle, bool bold, bool horizontalLine, int textIndex)
            {
                return new Item(ItemKind.Title, text, 0f, null, subtitle, bold, horizontalLine, textIndex);
            }
        }
    }
}