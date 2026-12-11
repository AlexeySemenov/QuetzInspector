using System;
using System.Collections.Generic;

namespace PD.QuetzInspector.Editor.State
{
    /// <summary>
    /// A tree's list interface state keyed by list path for the tree's lifetime, surviving node rebuilds (Decisions.md, K34): the page index,
    /// the search query, and the row a drag started from. Nothing is persisted: a new tree (another selection, a domain reload) starts on page 1
    /// with no query. A page past the end is clamped by the list drawer when it draws.
    /// </summary>
    internal sealed class ListUiState
    {
        private readonly Dictionary<string, int> pages = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> queries = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>The list a row drag started from (its path) and the row's index; null while no drag of this tree is in progress.</summary>
        public string DragPath { get; private set; }

        public int DragIndex { get; private set; } = -1;

        /// <summary>The zero-based page the list at <paramref name="path"/> shows.</summary>
        public int Page(string path)
        {
            return pages.TryGetValue(path, out int page) ? page : 0;
        }

        public void SetPage(string path, int page)
        {
            if (page <= 0)
            {
                pages.Remove(path);
                return;
            }

            pages[path] = page;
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