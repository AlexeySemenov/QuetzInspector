using System;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing
{
    /// <summary>
    /// The fractions of a pixel GUILayout carries down a list. A vertical group places each child at Round(exact y) with height Round(exact
    /// height) while the exact heights add up; a message box is the one Quetz row with a fractional height (its word-wrapped text: 12.11 px a
    /// line on 6000.3, 12 on 2022.3). Odin's golden master records a block from the rounded exact start of its first row to the rounded exact
    /// end of its last, so a block whose exact start carries a fraction can record a pixel more or less than GUILayout's group rect: a 50.21 px
    /// block starting .32 px past a whole pixel records 51 (Spikes.md, I6; Decisions.md, L11). This keeps, per open block, the exact start's
    /// offset from GUILayout's rounded start and the fractions of the rows inside, so the recorded rects follow Odin's rule. Repaint only.
    /// </summary>
    internal static class FractionalLayout
    {
        private static float[] origins = new float[16];
        private static float[] sums = new float[16];
        private static int depth;

        /// <summary>The exact start of a row drawn now, less GUILayout's rounded start of it, in the innermost open block or column.</summary>
        public static float Offset => origins[depth] + Excess(sums[depth]);

        /// <summary>A tree's root list starts on a whole pixel; returns the frame to restore in <see cref="EndTree"/>.</summary>
        public static int BeginTree()
        {
            int saved = depth;
            Push(0f);
            return saved;
        }

        public static void EndTree(int saved)
        {
            depth = saved;
        }

        /// <summary>A node's block opens in the current list: its start offset, and the frame its rows add to.</summary>
        public static int EnterBlock(out float start)
        {
            start = Offset;
            int saved = depth;
            Push(start);
            return saved;
        }

        /// <summary>The block closes: the fractions of its rows, which also add to the list it sits in.</summary>
        public static float ExitBlock(int saved)
        {
            float own = depth > saved ? sums[saved + 1] : 0f;
            depth = saved;
            sums[depth] += own;
            return own;
        }

        /// <summary>A HorizontalGroup column restarts from the row's whole-pixel top; its fractions do not add to the row (the tallest column's do).</summary>
        public static int EnterColumn()
        {
            int saved = depth;
            Push(Offset);
            return saved;
        }

        /// <summary>The column closes: its fractions, for the group to keep the tallest column's.</summary>
        public static float ExitColumn(int saved)
        {
            float own = depth > saved ? sums[saved + 1] : 0f;
            depth = saved;
            return own;
        }

        /// <summary>A row of <paramref name="exactHeight"/> in the current block (a message box).</summary>
        public static void AddRow(float exactHeight)
        {
            Add(exactHeight - Mathf.Floor(exactHeight));
        }

        public static void Add(float fraction)
        {
            sums[depth] += fraction;
        }

        /// <summary>
        /// The recorded rect of a block: <paramref name="covered"/> (the block, or its decorator rows and the block) from its rounded exact start to
        /// the rounded exact end of <paramref name="block"/>, whose rows carried <paramref name="own"/>.
        /// </summary>
        public static Rect Recorded(Rect covered, Rect block, float start, float own)
        {
            float y = Mathf.Round(covered.y + start);
            float yMax = Mathf.Round(block.y + start + block.height + Excess(own));
            return new Rect(covered.x, y, covered.width, yMax - y);
        }

        /// <summary>A rect GUILayout placed in the current block (a vector component), at its rounded exact start.</summary>
        public static Rect Placed(Rect rect)
        {
            float offset = Offset;
            if (offset == 0f)
            {
                return rect;
            }

            rect.y = Mathf.Round(rect.y + offset);
            return rect;
        }

        private static float Excess(float sum)
        {
            return sum - Mathf.Round(sum);
        }

        private static void Push(float origin)
        {
            depth++;
            if (depth == origins.Length)
            {
                Array.Resize(ref origins, origins.Length * 2);
                Array.Resize(ref sums, sums.Length * 2);
            }

            origins[depth] = origin;
            sums[depth] = 0f;
        }
    }
}