using System;
using System.Collections.Generic;

namespace PD.QuetzInspector.Editor.State
{
    /// <summary>
    /// A tree's list interface state keyed by list path for the tree's lifetime, surviving node rebuilds (Decisions.md, K34, K36): the page
    /// index, the lists showing all their rows on one page, the search query, the tables drawn as lists, and the row a drag started from. Nothing
    /// is persisted: a new tree (another selection, a domain reload) starts on page 1 (or <see cref="DefaultPage"/>) with no query, paged, and
    /// every table drawn as a table. A page past the end is clamped by the list drawer when it draws.
    /// </summary>
    internal sealed class ListUiState
    {
        private readonly Dictionary<string, int> pages = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> queries = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly HashSet<string> tablesAsLists = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> onePage = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>The list a row drag started from (its path) and the row's index; null while no drag of this tree is in progress.</summary>
        public string DragPath { get; private set; }

        public int DragIndex { get; private set; } = -1;

        /// <summary>
        /// The zero-based page a list shows until one is picked for it: 0, or a later page that a golden-master dump of later pages asks for (each
        /// list clamps it to its own page count).
        /// </summary>
        public int DefaultPage { get; set; }

        /// <summary>The zero-based page the list at <paramref name="path"/> shows.</summary>
        public int Page(string path)
        {
            return pages.TryGetValue(path, out int page) ? page : DefaultPage;
        }

        public void SetPage(string path, int page)
        {
            if (page == DefaultPage)
            {
                pages.Remove(path);
                return;
            }

            pages[path] = page;
        }

        /// <summary>Whether the list at <paramref name="path"/> shows all its rows on one page (its header's toggle next to the page controls).</summary>
        public bool IsOnePage(string path)
        {
            return onePage.Contains(path);
        }

        public void SetOnePage(string path, bool all)
        {
            if (all)
            {
                onePage.Add(path);
                return;
            }

            onePage.Remove(path);
        }

        /// <summary>Whether the table at <paramref name="path"/> is drawn as a list (its header's toggle, Decisions.md, K36).</summary>
        public bool IsTableAsList(string path)
        {
            return tablesAsLists.Contains(path);
        }

        public void SetTableAsList(string path, bool asList)
        {
            if (asList)
            {
                tablesAsLists.Add(path);
                return;
            }

            tablesAsLists.Remove(path);
        }

        /// <summary>The search query of a Searchable list; an empty string while it is not filtering.</summary>
        public string Search(string path)
        {
            return queries.TryGetValue(path, out string query) ? query : string.Empty;
        }

        public void SetSearch(string path, string query)
        {
            if (string.IsNullOrEmpty(query))
            {
                queries.Remove(path);
                return;
            }

            queries[path] = query;
        }

        public void BeginDrag(string path, int index)
        {
            DragPath = path;
            DragIndex = index;
        }

        public void EndDrag()
        {
            DragPath = null;
            DragIndex = -1;
        }
    }
}