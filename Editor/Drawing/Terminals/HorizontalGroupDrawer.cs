using System.Collections.Generic;
using PD.QuetzInspector.Editor.Tree;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// A HorizontalGroup (Decisions.md, Q16, Q29 and L8): one row block, 2 + the tallest column + 2 high, with no top or bottom margin
    /// and the side margins a none-style row passes outward (<see cref="BlockMargins"/>), whose columns are the group's members and
    /// subgroups. A column whose members are all hidden is dropped. The region starts 15 px right per indent level; a Width of 0 is
    /// automatic, up to 1 a fraction of the region (no gap subtracted), above 1 pixels; columns sit 3 px apart and may overflow the
    /// region. GUILayout cannot produce these rects (it rounds and shrinks overflowing widths), so each column draws under an override with
    /// its computed x and width; GUILayout only lays out the heights, with MinWidth(0) and the previous Repaint's width so nothing feeds
    /// back into the block.
    /// </summary>
    internal static class HorizontalGroupDrawer
    {
        private const float ColumnGap = 3f;
        private const float IndentWidth = 15f;
        private const float ColumnLabelFloor = 60f;

        // One buffer set per nesting level: a group inside a column draws while its owner's buffers are still in use.
        private static ColumnBuffers[] pool = new ColumnBuffers[2];
        private static int depth;

        public static void Draw(QuetzProperty group, GUIContent label)
        {
            DrawContext context = DrawContext.Current;
            if (context == null)
            {
                return;
            }

            if (depth == pool.Length)
            {
                System.Array.Resize(ref pool, pool.Length * 2);
            }

            ColumnBuffers buffers = pool[depth] ?? (pool[depth] = new ColumnBuffers());
            depth++;
            try
            {
                DrawColumns(group, context, buffers);
            }
            finally
            {
                depth--;
            }
        }

        private static void DrawColumns(QuetzProperty group, DrawContext context, ColumnBuffers buffers)
        {
            List<QuetzProperty> visible = buffers.Columns;
            VisibleColumns(group, visible);
            int count = visible.Count;
            if (count == 0)
            {
                return;
            }

            buffers.Ensure(count);
            float shift = IndentWidth * EditorGUI.indentLevel;
            float layoutWidth = group.State.LastBlockWidth > 0f ? group.State.LastBlockWidth : QuetzLayout.FallbackBlockWidth;
            ComputeWidths(group, visible, Mathf.Max(0f, layoutWidth - shift), buffers.LayoutWidths);
            BlockMargins.HorizontalGroup(group, EditorGUI.indentLevel, out int left, out int right);
            using (HorizontalBlock row = HorizontalBlock.Begin(QuetzStyles.GroupRow(left, right)))
            {
                Rect region = QuetzLayout.Override(row.Rect);
                ComputeWidths(group, visible, Mathf.Max(0f, region.width - shift), buffers.DrawWidths);
                if (shift > 0f)
                {
                    GUILayout.Space(shift);
                }

                bool layout = Event.current.type == EventType.Layout;
                bool repaint = Event.current.type == EventType.Repaint;
                float tallestFraction = 0f;
                float x = region.x + shift;
                for (int c = 0; c < count && !context.Aborted; c++)
                {
                    if (c > 0)
                    {
                        GUILayout.Space(ColumnGap);
                    }

                    float width = layout ? buffers.LayoutWidths[c] : buffers.DrawWidths[c];
                    buffers.Options[1] = GUILayout.MaxWidth(Mathf.Max(0f, Mathf.Floor(buffers.LayoutWidths[c])));
                    int fractionFrame = repaint ? FractionalLayout.EnterColumn() : 0;
                    using (VerticalBlock.Begin(QuetzStyles.Column, buffers.Options))
                    using (QuetzLayout.OverrideScope.Begin(x, width))
                    using (IndentScope.Set(0))
                    using (new LabelWidthScope(ColumnLabelWidth(visible[c], width)))
                    {
                        PropertyDrawing.Draw(visible[c], context);
                    }

                    if (repaint)
                    {
                        tallestFraction = Mathf.Max(tallestFraction, FractionalLayout.ExitColumn(fractionFrame));
                    }

                    x += width + ColumnGap;
                }

                if (repaint)
                {
                    // The row is as high as its tallest column; a column's message boxes carry the only fractions.
                    FractionalLayout.Add(tallestFraction);
                }
            }
        }

        /// <summary>Q16: a labelled column gets max(0.45 * width - 40, 60); a column whose member hides its label keeps the current width.</summary>
        private static float ColumnLabelWidth(QuetzProperty column, float width)
        {
            if (column.Kind != PropertyKind.Group && column.State.LabelHidden)
            {
                return EditorGUIUtility.labelWidth;
            }

            return Mathf.Max(0.45f * width - 40f, ColumnLabelFloor);
        }

        private static void VisibleColumns(QuetzProperty group, List<QuetzProperty> output)
        {
            output.Clear();
            IReadOnlyList<QuetzProperty> members = group.Children;
            for (int i = 0; i < members.Count; i++)
            {
                if (PropertyDrawing.IsDrawnAsBlock(members[i]))
                {
                    output.Add(members[i]);
                }
            }
        }

        /// <summary>Decisions.md, L8: fixed columns first, the automatic ones share what is left after the gaps; widths are not rounded.</summary>
        private static void ComputeWidths(QuetzProperty group, List<QuetzProperty> visible, float region, float[] output)
        {
            int count = visible.Count;
            float fixedSum = 0f;
            int autoCount = 0;
            for (int c = 0; c < count; c++)
            {
                float spec = ColumnSpec(group, visible[c]);
                output[c] = spec;
                if (spec <= 0f)
                {
                    autoCount++;
                }
                else
                {
                    fixedSum += spec <= 1f ? spec * region : spec;
                }
            }

            float auto = autoCount > 0 ? Mathf.Max(0f, (region - fixedSum - ColumnGap * (count - 1)) / autoCount) : 0f;
            for (int c = 0; c < count; c++)
            {
                float spec = output[c];
                output[c] = spec <= 0f ? auto : spec <= 1f ? spec * region : spec;
            }
        }

        /// <summary>The Width of the HorizontalGroup attribute naming this group on the column's first member; its margins are ignored (D14).</summary>
        private static float ColumnSpec(QuetzProperty group, QuetzProperty column)
        {
            QuetzProperty member = column;
            while (member != null && member.Kind == PropertyKind.Group)
            {
                IReadOnlyList<QuetzProperty> children = member.Children;
                member = children.Count > 0 ? children[0] : null;
            }

            if (member == null)
            {
                return 0f;
            }

            string groupId = TreeBuilder.GroupId(group);
            IReadOnlyList<System.Attribute> attributes = member.Attributes;
            for (int i = 0; i < attributes.Count; i++)
            {
                if (attributes[i] is HorizontalGroupAttribute horizontal && horizontal.GroupID == groupId)
                {
                    return horizontal.Width;
                }
            }

            return 0f;
        }

        /// <summary>The reused per-draw storage of one nesting level.</summary>
        private sealed class ColumnBuffers
        {
            public readonly List<QuetzProperty> Columns = new List<QuetzProperty>();
            public readonly GUILayoutOption[] Options = { GUILayout.MinWidth(0f), null };
            public float[] LayoutWidths = new float[4];
            public float[] DrawWidths = new float[4];

            public void Ensure(int count)
            {
                if (LayoutWidths.Length < count)
                {
                    LayoutWidths = new float[count];
                    DrawWidths = new float[count];
                }
            }
        }
    }
}