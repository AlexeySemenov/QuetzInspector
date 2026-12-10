using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing
{
    /// <summary>The layout styles whose margins produce the golden-master geometry (Decisions.md, L1).</summary>
    internal static class QuetzStyles
    {
        /// <summary>Every field-like row: margins (3,3,2,2), as Unity's own control styles.</summary>
        public static readonly GUIStyle FieldRow = new GUIStyle { margin = new RectOffset(3, 3, 2, 2), stretchWidth = true };

        /// <summary>A field-like row with no side margins: rows inside a HorizontalGroup column (pinned to the column's rect).</summary>
        public static readonly GUIStyle FlushSidesRow = new GUIStyle { margin = new RectOffset(0, 0, 2, 2), stretchWidth = true };

        /// <summary>A Header's reservation, other decorators, buttons and [Min] rows: zero margins.</summary>
        public static readonly GUIStyle FlushRow = new GUIStyle { margin = new RectOffset(0, 0, 0, 0), stretchWidth = true };

        /// <summary>A Header's label row: field side margins, no top margin, and a bottom margin that meets the block's top margin.</summary>
        public static readonly GUIStyle HeaderLabelRow = new GUIStyle { margin = new RectOffset(3, 3, 0, 2), stretchWidth = true };

        /// <summary>A Header's label row inside a HorizontalGroup column: no side margin.</summary>
        public static readonly GUIStyle HeaderLabelRowFlush = new GUIStyle { margin = new RectOffset(0, 0, 0, 2), stretchWidth = true };

        private static readonly GUIStyle[] groupRows =
        {
            GroupRowStyle(0, 0),
            GroupRowStyle(0, 3),
            GroupRowStyle(3, 0),
            GroupRowStyle(3, 3)
        };

        /// <summary>One HorizontalGroup column: zero margin and padding, laid out between MinWidth(0) and the column's computed width.</summary>
        public static readonly GUIStyle Column = new GUIStyle { margin = new RectOffset(0, 0, 0, 0), padding = new RectOffset(0, 0, 0, 0) };

        /// <summary>The label cell of an InlineProperty host: it carries the host's left margin and a field row's vertical margins.</summary>
        public static readonly GUIStyle InlineLabelCell = new GUIStyle { margin = new RectOffset(3, 0, 2, 2), stretchWidth = false };

        /// <summary>The label cell inside a HorizontalGroup column: no side margin.</summary>
        public static readonly GUIStyle InlineLabelCellFlush = new GUIStyle { margin = new RectOffset(0, 0, 2, 2), stretchWidth = false };

        /// <summary>The zero-width end cell of an InlineProperty host: it carries the host's right margin.</summary>
        public static readonly GUIStyle InlineEndCell = new GUIStyle { margin = new RectOffset(0, 3, 2, 2), stretchWidth = false };

        /// <summary>The end cell inside a HorizontalGroup column: no side margin.</summary>
        public static readonly GUIStyle InlineEndCellFlush = new GUIStyle { margin = new RectOffset(0, 0, 2, 2), stretchWidth = false };

        /// <summary>
        /// A HorizontalGroup row: zero padding and no top or bottom margin; its side margins are the ones GUILayout would pass outward from a
        /// none-style row, the first column's left (0 behind an indent space) and the last column's right, each 0 or 3.
        /// </summary>
        public static GUIStyle GroupRow(int left, int right)
        {
            return groupRows[(left > 0 ? 2 : 0) + (right > 0 ? 1 : 0)];
        }

        private static GUIStyle GroupRowStyle(int left, int right)
        {
            return new GUIStyle { margin = new RectOffset(left, right, 0, 0), padding = new RectOffset(0, 0, 0, 0), stretchWidth = true };
        }
    }
}