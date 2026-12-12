using System.Collections.Generic;
using System.Runtime.CompilerServices;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.Tree;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Tables
{
    /// <summary>
    /// A table's columns (Decisions.md, L26): one per child of the first row's element, titled with the child's label, or one untitled column
    /// for an element without members (a string, an object, a class with no serialized member), as Odin's header shows them; then the remove
    /// column while rows can be removed. Unity's header takes no empty set of columns, so a table always has one.
    /// The header is Unity's MultiColumnHeader over a MultiColumnHeaderState kept per list path for the tree's lifetime, beside the tree's
    /// other list state (Decisions.md, K34), so a rebuilt node finds its widths again. Widths can be dragged, are never saved, and are scaled
    /// every frame so the member columns fill the table beside the remove column.
    /// </summary>
    internal sealed class TableColumns
    {
        public const float HeaderHeight = 21f;
        public const float RemoveWidth = 22f;
        private const float MinimumWidth = 16f;

        private static readonly ConditionalWeakTable<ListUiState, Dictionary<string, TableColumns>> byTree =
            new ConditionalWeakTable<ListUiState, Dictionary<string, TableColumns>>();

        private readonly MultiColumnHeaderState state;
        private readonly TableHeader header;
        private readonly string[] titles;
        private readonly float[] lefts;
        private readonly float[] optionWidths;
        private readonly GUILayoutOption[][] options;

        private TableColumns(string[] titles, bool hasRemove)
        {
            this.titles = titles;
            HasRemove = hasRemove;
            int count = titles.Length;
            MultiColumnHeaderState.Column[] columns = new MultiColumnHeaderState.Column[count + (hasRemove ? 1 : 0)];
            for (int c = 0; c < count; c++)
            {
                columns[c] = NewColumn(titles[c], 100f, MinimumWidth, 1000000f);
            }

            if (hasRemove)
            {
                columns[count] = NewColumn(string.Empty, RemoveWidth, RemoveWidth, RemoveWidth);
            }

            state = new MultiColumnHeaderState(columns);
            header = new TableHeader(state) { height = HeaderHeight, canSort = false };
            lefts = new float[count + 1];
            optionWidths = new float[count];
            options = new GUILayoutOption[count][];
        }

        /// <summary>The number of member columns, the remove column not included.</summary>
        public int Count => titles.Length;

        public bool HasRemove { get; }

        /// <summary>Where member column <paramref name="column"/> starts, as of the last <see cref="Fit"/>; the remove column's at <see cref="Count"/>.</summary>
        public float Left(int column)
        {
            return lefts[column];
        }

        /// <summary>The width of member column <paramref name="column"/> as of the last <see cref="Fit"/>.</summary>
        public float Width(int column)
        {
            return lefts[column + 1] - lefts[column];
        }

        /// <summary>
        /// Layout only: the columns of <paramref name="list"/> for a first row <paramref name="first"/>, made again when the members or the
        /// remove column changed. A column's title is read from the first row once, when the columns are made.
        /// </summary>
        public static TableColumns For(QuetzProperty list, QuetzProperty first, bool hasRemove)
        {
            TableColumns current = list.List.Columns;
            if (current != null && current.Matches(first, hasRemove))
            {
                return current;
            }

            Dictionary<string, TableColumns> paths = byTree.GetOrCreateValue(list.Tree.ListUi);
            if (!paths.TryGetValue(list.Path, out current) || !current.Matches(first, hasRemove))
            {
                current = new TableColumns(TitlesOf(first), hasRemove);
                paths[list.Path] = current;
            }

            list.List.Columns = current;
            return current;
        }

        /// <summary>The cells a row draws for <paramref name="element"/>: its children for an element with members, the element itself otherwise.</summary>
        public static bool HasMembers(QuetzProperty element)
        {
            return element.Kind == PropertyKind.Composite;
        }

        /// <summary>Whether the first row gives the table member columns: a composite with at least one child; otherwise one untitled column.</summary>
        private static bool HasMemberColumns(QuetzProperty first)
        {
            return HasMembers(first) && first.Children.Count > 0;
        }

        /// <summary>
        /// Scales the member columns so they fill <paramref name="width"/> beside the remove column, keeping the proportions a drag left, and
        /// places them from <paramref name="x"/>.
        /// </summary>
        public void Fit(float x, float width)
        {
            MultiColumnHeaderState.Column[] columns = state.columns;
            int count = titles.Length;
            float available = Mathf.Max(0f, width - (HasRemove ? RemoveWidth : 0f));
            float sum = 0f;
            for (int c = 0; c < count; c++)
            {
                sum += columns[c].width;
            }

            float scale = sum > 0f ? available / sum : 0f;
            float left = x;
            for (int c = 0; c < count; c++)
            {
                lefts[c] = left;
                float columnWidth = sum > 0f ? columns[c].width * scale : available / count;
                columns[c].width = columnWidth;
                left += columnWidth;
            }

            lefts[count] = left;
        }

        /// <summary>The header row; Unity's header handles the drags that change the widths.</summary>
        public void DrawHeader(Rect rect)
        {
            header.OnGUI(rect, 0f);
        }

        /// <summary>The layout options of a member column's cell: no minimum, at most the column's width, new only when the width changed.</summary>
        public GUILayoutOption[] CellOptions(int column)
        {
            float width = Mathf.Max(0f, Mathf.Floor(Width(column)));
            GUILayoutOption[] cell = options[column];
            if (cell == null || !Mathf.Approximately(optionWidths[column], width))
            {
                cell = new GUILayoutOption[] { GUILayout.MinWidth(0f), GUILayout.MaxWidth(width) };
                options[column] = cell;
                optionWidths[column] = width;
            }

            return cell;
        }

        private bool Matches(QuetzProperty first, bool hasRemove)
        {
            if (hasRemove != HasRemove)
            {
                return false;
            }

            if (!HasMemberColumns(first))
            {
                return titles.Length == 1 && titles[0].Length == 0;
            }

            IReadOnlyList<QuetzProperty> members = first.Children;
            if (members.Count != titles.Length)
            {
                return false;
            }

            for (int c = 0; c < members.Count; c++)
            {
                if (!string.Equals(members[c].State.Label.text, titles[c], System.StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        private static string[] TitlesOf(QuetzProperty first)
        {
            if (!HasMemberColumns(first))
            {
                return new string[] { string.Empty };
            }

            IReadOnlyList<QuetzProperty> members = first.Children;
            string[] titles = new string[members.Count];
            for (int c = 0; c < titles.Length; c++)
            {
                titles[c] = members[c].State.Label.text ?? string.Empty;
            }

            return titles;
        }

        private static MultiColumnHeaderState.Column NewColumn(string title, float width, float minWidth, float maxWidth)
        {
            return new MultiColumnHeaderState.Column
            {
                headerContent = new GUIContent(title),
                headerTextAlignment = TextAlignment.Center,
                width = width,
                minWidth = minWidth,
                maxWidth = maxWidth,
                autoResize = false,
                canSort = false,
                allowToggleVisibility = false
            };
        }

        /// <summary>Unity's header without its context menu: the columns always fit the table, so its Resize to Fit and toggles have nothing to do.</summary>
        private sealed class TableHeader : MultiColumnHeader
        {
            public TableHeader(MultiColumnHeaderState state) : base(state)
            {
            }

            protected override void AddColumnHeaderContextMenuItems(GenericMenu menu)
            {
            }
        }
    }
}