using System;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing
{
    /// <summary>
    /// The layout primitives every Quetz row is reserved with; the numbers they produce are Decisions.md, L1-L10. Three scoped states shape
    /// them: flush sides (in a HorizontalGroup column rows have no side margins), a stack of rect overrides, for the places GUILayout
    /// cannot produce Odin's rects (a HorizontalGroup column pins x and width to the column's computed rect, InlineProperty content
    /// maps its frame onto the value column so its own list keeps the inset rule), and a SuffixLabel's one-shot request on the next row.
    /// </summary>
    internal static class QuetzLayout
    {
        public const float LineHeight = 18f;
        public const float ComponentGap = 3f;
        private const float MaxRowWidth = 100000f;

        private static OverrideEntry[] overrides = new OverrideEntry[4];
        private static int overrideCount;
        private static int flushSides;
        private static SuffixRequest suffix;

        /// <summary>A field-like row with margins (3,3,2,2), or (0,0,2,2) with flush sides; the row a pending SuffixLabel shares.</summary>
        public static Rect FieldRow(float height)
        {
            if (suffix.Active && !suffix.Taken)
            {
                return SuffixedRow(height, flushSides > 0 ? QuetzStyles.FlushSidesRow : suffix.Overlay ? QuetzStyles.FieldRow : QuetzStyles.SuffixRow);
            }

            return Override(GUILayoutUtility.GetRect(0f, MaxRowWidth, height, height, flushSides > 0 ? QuetzStyles.FlushSidesRow : QuetzStyles.FieldRow));
        }

        /// <summary>A zero-margin row: a Header's reservation, other decorators, buttons, [Min] rows (a pending SuffixLabel's right margin on a [Min] row).</summary>
        public static Rect FlushRow(float height)
        {
            if (suffix.Active && !suffix.Taken)
            {
                return SuffixedRow(height, flushSides > 0 || suffix.Overlay ? QuetzStyles.FlushRow : QuetzStyles.MinSuffixRow);
            }

            return Override(GUILayoutUtility.GetRect(0f, MaxRowWidth, height, height, QuetzStyles.FlushRow));
        }

        /// <summary>A Title row (Decisions.md, Q27): margins (0,3,0,2), or (0,0,2,2) in a HorizontalGroup column.</summary>
        public static Rect TitleRow(float height)
        {
            return Override(GUILayoutUtility.GetRect(0f, MaxRowWidth, height, height, flushSides > 0 ? QuetzStyles.TitleRowFlush : QuetzStyles.TitleRow));
        }

        /// <summary>Whether a HorizontalGroup column's pin is active (rows are placed by the override, not by GUILayout).</summary>
        public static bool IsPinned
        {
            get
            {
                for (int i = 0; i < overrideCount; i++)
                {
                    if (overrides[i].Pin)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        /// <summary>
        /// The row a SuffixLabel asked for: taken with its style, remembered whole for the suffix's paint, and returned without the suffix's
        /// strip unless the suffix overlays the field. Computed inside the row, so a pinned column keeps it.
        /// </summary>
        private static Rect SuffixedRow(float height, GUIStyle style)
        {
            Rect row = Override(GUILayoutUtility.GetRect(0f, MaxRowWidth, height, height, style));
            suffix.Taken = true;
            suffix.Row = row;
            if (!suffix.Overlay)
            {
                row.width = Mathf.Max(0f, row.width - suffix.Width);
            }

            return row;
        }

        /// <summary>A message box row's group style: field margins (3,3,2,2), or (0,0,2,2) with flush sides.</summary>
        public static GUIStyle MessageRowStyle => flushSides > 0 ? QuetzStyles.MessageRowFlush : QuetzStyles.MessageRow;

        /// <summary>A Header's label row: 18 px with field side margins and a 2 px bottom margin, which meets the block's own top margin.</summary>
        public static Rect HeaderLabelRow()
        {
            return Override(GUILayoutUtility.GetRect(0f, MaxRowWidth, LineHeight, LineHeight, flushSides > 0 ? QuetzStyles.HeaderLabelRowFlush : QuetzStyles.HeaderLabelRow));
        }

        /// <summary>The label cell of an InlineProperty host: the label column's width, with the host's left margin (Decisions.md, L9).</summary>
        public static Rect InlineLabelCell(float width)
        {
            return GUILayoutUtility.GetRect(width, width, LineHeight, LineHeight, flushSides > 0 ? QuetzStyles.InlineLabelCellFlush : QuetzStyles.InlineLabelCell);
        }

        /// <summary>The zero-width end cell of an InlineProperty host, with the host's right margin; none when <paramref name="flushRight"/>.</summary>
        public static void InlineEndCell(bool flushRight = false)
        {
            GUILayoutUtility.GetRect(0f, 0f, 0f, 0f, flushSides > 0 || flushRight ? QuetzStyles.InlineEndCellFlush : QuetzStyles.InlineEndCell);
        }

        /// <summary>The rect under the active overrides, applied from the outermost: a pin sets x and width, a map shifts and widens them.</summary>
        public static Rect Override(Rect rect)
        {
            for (int i = 0; i < overrideCount; i++)
            {
                OverrideEntry entry = overrides[i];
                if (entry.Pin)
                {
                    rect.x = entry.X;
                    rect.width = entry.Width;
                }
                else
                {
                    rect.x += entry.X;
                    rect.width += entry.Width;
                }
            }

            return rect;
        }

        /// <summary>
        /// The label column's share of a row: labelWidth + 2 rounded half to even, 165 at 450 px on 6000.3 (labelWidth 163) and 164 on 2022.3
        /// (162.5). The value column starts at <see cref="ValueX"/> and is <see cref="ValueWidth"/> wide.
        /// </summary>
        public static float ValueOffset => Mathf.Round(EditorGUIUtility.labelWidth + 2f);

        /// <summary>
        /// Where a row's value column starts: row x + labelWidth + 2, rounded half to even. With a whole labelWidth (6000.3) that is row x +
        /// ValueOffset; on 2022.3 a row at 18 starts its values at 182 and a row inset to 21 at 186, as both 2022.3 golden masters record
        /// (a game project's plain rows, the fixture project's inset rows and InlineProperty content).
        /// </summary>
        public static float ValueX(Rect row)
        {
            return Mathf.Round(row.x + EditorGUIUtility.labelWidth + 2f);
        }

        /// <summary>
        /// The value column's width in a row: the row's width less labelWidth + 2, rounded half to even. With a whole labelWidth (6000.3) that
        /// is the width less <see cref="ValueOffset"/>; on 2022.3, where the label width ends in .5, Odin rounds the difference, not the offset:
        /// a 377 px list row with a 139.5 px label share keeps 238 (a game project's list rows and vector rows, the fixtures' InlineProperty
        /// elements and references, Decisions.md L6, L22, L24).
        /// </summary>
        public static float ValueWidth(Rect row)
        {
            return Mathf.Round(row.width - EditorGUIUtility.labelWidth - 2f);
        }

        /// <summary>
        /// Odin's per-component layout of a vector row (Decisions.md, L6): the value column split into <paramref name="count"/> equal fields with
        /// 3 px gaps, x and width rounded half to even.
        /// </summary>
        public static void SplitComponents(Rect row, int count, Rect[] output)
        {
            SplitComponents(row, count, output, true);
        }

        /// <summary>The same split over the value column, or over the whole row when it shows no label.</summary>
        public static void SplitComponents(Rect row, int count, Rect[] output, bool labelled)
        {
            float fieldX = labelled ? ValueX(row) : row.x;
            float fieldWidth = labelled ? ValueWidth(row) : row.width;
            float component = (fieldWidth - ComponentGap * (count - 1)) / count;
            for (int i = 0; i < count; i++)
            {
                output[i] = new Rect(Mathf.Round(fieldX + i * (component + ComponentGap)), row.y, Mathf.Round(component), LineHeight);
            }
        }

        /// <summary>The fallback width of a block before its first Repaint: the host's content width.</summary>
        public static float FallbackBlockWidth => Mathf.Max(0f, EditorGUIUtility.currentViewWidth - 22f);

        /// <summary>A HorizontalGroup column: every row and block inside takes the column's x and width, with flush sides.</summary>
        internal readonly struct OverrideScope : IDisposable
        {
            private readonly bool active;
            private readonly bool flush;

            private OverrideScope(bool flush)
            {
                active = true;
                this.flush = flush;
            }

            public static OverrideScope Begin(float x, float width)
            {
                Push(new OverrideEntry(true, x, width));
                flushSides++;
                return new OverrideScope(true);
            }

            /// <summary>
            /// Inside a pinned HorizontalGroup column, what is drawn in a styled group, an inline editor's box or a list's row would take the
            /// column's pin: it is pinned to the inner rect of that box instead (<paramref name="rect"/> less its side paddings). Outside a column
            /// GUILayout places it and nothing is pushed.
            /// </summary>
            public static OverrideScope InnerPinIfPinned(Rect rect, float left, float right)
            {
                if (!IsPinned)
                {
                    return default;
                }

                Push(new OverrideEntry(true, rect.x + left, Mathf.Max(0f, rect.width - left - right)));
                return new OverrideScope(false);
            }

            /// <summary>
            /// Maps a GUILayout frame onto a region: rects inside move by the frame's offset from the region and widen by the difference,
            /// so a list drawn in <paramref name="frame"/> is placed as if its origin were <paramref name="region"/> (InlineProperty content).
            /// </summary>
            public static OverrideScope Map(Rect frame, float regionX, float regionWidth)
            {
                Rect laid = Override(frame);
                Push(new OverrideEntry(false, regionX - laid.x, regionWidth - laid.width));
                return new OverrideScope(false);
            }

            public void Dispose()
            {
                if (!active)
                {
                    return;
                }

                if (overrideCount > 0)
                {
                    overrideCount--;
                }

                if (flush && flushSides > 0)
                {
                    flushSides--;
                }
            }

            private static void Push(OverrideEntry entry)
            {
                if (overrideCount == overrides.Length)
                {
                    Array.Resize(ref overrides, overrides.Length * 2);
                }

                overrides[overrideCount++] = entry;
            }
        }

        /// <summary>
        /// A SuffixLabel's request on the next row its field takes (Decisions.md, L16): the row's style with a right
        /// margin of 4 and a field rect without the suffix's strip, or, as an overlay, the plain row. One row only; a node's children never
        /// take their owner's request (PropertyDrawing suspends it for each block).
        /// </summary>
        internal readonly struct SuffixScope : IDisposable
        {
            private readonly SuffixRequest previous;
            private readonly bool active;

            private SuffixScope(SuffixRequest previous)
            {
                this.previous = previous;
                active = true;
            }

            /// <summary>Asks the next row for a suffix of <paramref name="width"/> (its text width + 2), beside the field or over it.</summary>
            public static SuffixScope Begin(float width, bool overlay)
            {
                SuffixRequest saved = suffix;
                suffix = new SuffixRequest(true, overlay, width);
                return new SuffixScope(saved);
            }

            /// <summary>No request reaches the rows drawn inside: a node's block, so a child never takes its owner's suffix.</summary>
            public static SuffixScope Suspend()
            {
                SuffixRequest saved = suffix;
                suffix = default;
                return new SuffixScope(saved);
            }

            /// <summary>The whole row the request took, before the suffix's strip was removed; false when no row took it.</summary>
            public static bool TakenRow(out Rect row)
            {
                row = suffix.Row;
                return suffix.Active && suffix.Taken;
            }

            public void Dispose()
            {
                if (active)
                {
                    suffix = previous;
                }
            }
        }

        /// <summary>The pending SuffixLabel request: its width and overlay flag, and the row that took it.</summary>
        private struct SuffixRequest
        {
            public readonly bool Active;
            public readonly bool Overlay;
            public readonly float Width;
            public bool Taken;
            public Rect Row;

            public SuffixRequest(bool active, bool overlay, float width)
            {
                Active = active;
                Overlay = overlay;
                Width = width;
                Taken = false;
                Row = default;
            }
        }

        private readonly struct OverrideEntry
        {
            public readonly bool Pin;
            public readonly float X;
            public readonly float Width;

            public OverrideEntry(bool pin, float x, float width)
            {
                Pin = pin;
                X = x;
                Width = width;
            }
        }
    }
}