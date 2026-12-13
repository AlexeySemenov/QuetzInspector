using System.Collections.Generic;
using PD.QuetzInspector.Editor.Drawing.Lists;
using PD.QuetzInspector.Editor.Resolvers;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Tree
{
    /// <summary>
    /// The list drawer's part of a list node (Decisions.md, K34): the rows drawn this frame (the current page, filtered by a Searchable query),
    /// the page count, whether the dashed row of a length conflict follows them, each drawn row's ElementColor, the element forms applied to the
    /// children last built, and the row rects of the last Repaint for drags. Everything a draw reads is decided on Layout, so the other events
    /// of a frame draw what Layout reserved.
    /// </summary>
    internal sealed partial class ListInfo
    {
        /// <summary>Target 0's list is a null [SerializeReference] list, as of the last Layout: drawn as one 18 px row.</summary>
        internal bool IsNullReference;

        /// <summary>The children the element forms and labels were applied to; the forms are applied again when the children are rebuilt.</summary>
        internal List<QuetzProperty> PreparedChildren;

        /// <summary>The element indices drawn this frame, <see cref="RowCount"/> of them; reused.</summary>
        internal int[] Rows = new int[0];

        internal int RowCount;

        /// <summary>The pages of the rows that can be shown (all shared rows, or the rows matching the query), at least 1.</summary>
        internal int PageCount = 1;

        /// <summary>The page drawn this frame, clamped into the page count.</summary>
        internal int Page;

        /// <summary>The rows a Searchable query matches, while <see cref="Filtering"/>.</summary>
        internal int MatchCount;

        internal bool Filtering;

        /// <summary>The dashed row of a length conflict follows the rows (Q34, Decisions.md L20).</summary>
        internal bool ShowConflictRow;

        /// <summary>Each drawn row's ElementColor, read on Layout, while <see cref="HasRowColors"/>.</summary>
        internal Color[] RowColors = new Color[0];

        internal bool HasRowColors;

        /// <summary>Each drawn row's rect on the last Repaint (drag insertion), and the header's.</summary>
        internal Rect[] RowRects = new Rect[0];

        internal Rect HeaderRect;

        /// <summary>
        /// Each drawn row's bounding control ids (two per row: before and after its element) on the last event, so the next event can tell a
        /// row command aimed at the row before the row's controls see it (Q15, RowCommands). Tables use it for their rows too.
        /// </summary>
        internal int[] RowControls = new int[0];

        /// <summary>The bounding control ids of the header's own fields (search, page, title bar, '+') on the last event, as a row's (Q15).</summary>
        internal int HeaderFirstControl;

        internal int HeaderLastControl;

        /// <summary>The whole list block (header and rows) on the last Repaint: where a drag can land.</summary>
        internal Rect BlockRect;

        /// <summary><see cref="DropIndex"/> of a row that lands at the end wherever it is over the list: its header, a closed or an empty list.</summary>
        internal const int EndGap = int.MaxValue;

        /// <summary>The insertion index a drag shows its gap at, or <see cref="EndGap"/>; -1 while nothing is dragged over the list.</summary>
        internal int DropIndex = -1;

        /// <summary>The search blobs of the elements and what they were built for (ListSearch).</summary>
        internal ListSearchBlobs SearchBlobs;

        /// <summary>The ListElementLabelName reader, bound on the element type when first used.</summary>
        internal ValueSlot LabelName;

        /// <summary>The log key of the label member's text conversion.</summary>
        internal string LabelNameKey;

        /// <summary>The "&lt;List label&gt; " prefix of the element labels "&lt;List label&gt; [i]", and the list label it was made from.</summary>
        internal string ElementLabelPrefix;

        internal string ElementLabelSource;
    }
}