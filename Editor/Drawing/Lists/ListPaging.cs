using System;
using System.Collections.Generic;
using System.Globalization;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.Tree;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Lists
{
    /// <summary>
    /// The pages of a list (Decisions.md, Q12): the page size from ListSettings, all rows on one page when paging is off. While a Searchable
    /// query filters the list, the matching rows are paged. The page index lives in the tree's ListUiState (K34) and is clamped to the page
    /// count on Layout. The controls `\u25C4 [n] / m \u25BA` and the one-page toggle sit in the header; they are hidden while the list is
    /// collapsed or has one page. The toggle shows every row on one page, as Odin's does (`\u25B2`, the page controls disabled), and back
    /// (`\u25BC`); a page after the first is laid out as the first, with that page's rows.
    /// </summary>
    internal static class ListPaging
    {
        private const float ArrowWidth = 16f;
        private const float FieldWidth = 30f;
        private const float FieldHeight = 16f;

        private static readonly GUIContent previous = new GUIContent("\u25C4");
        private static readonly GUIContent next = new GUIContent("\u25BA");
        private static readonly GUIContent showAll = new GUIContent("\u25BC");
        private static readonly GUIContent showPages = new GUIContent("\u25B2");
        private static readonly GUIContent pagesContent = new GUIContent();
        private static readonly List<string> pageTexts = new List<string>();
        private static readonly GUILayoutOption[] arrowOptions = { GUILayout.Width(ArrowWidth) };
        private static readonly GUILayoutOption[] noOptions = new GUILayoutOption[0];

        private static GUIStyle arrowStyle;
        private static GUIStyle pagesStyle;
        private static GUIStyle fieldCell;
        private static bool stylesProSkin;

        /// <summary>Layout: the rows drawn this frame, the current page of the shared rows or of the rows a query matches.</summary>
        public static void Refresh(QuetzProperty list, int count)
        {
            ListInfo info = list.List;
            ListSettings settings = info.Settings;
            int shown = info.Filtering ? info.MatchCount : count;
            int size = settings.ShowPaging && settings.PageSize > 0 ? settings.PageSize : int.MaxValue;
            info.PageCount = size == int.MaxValue ? 1 : Math.Max(1, (shown + size - 1) / size);
            ListUiState ui = list.Tree.ListUi;
            int page = Mathf.Clamp(ui.Page(list.Path), 0, info.PageCount - 1);
            info.Page = page;
            if (ui.IsOnePage(list.Path))
            {
                // The one-page toggle: every row, the page controls kept as they were.
                size = int.MaxValue;
            }

            int first = size == int.MaxValue ? 0 : page * size;
            int end = size == int.MaxValue ? shown : Math.Min(shown, first + size);
            int rows = Math.Max(0, end - first);
            if (info.Rows.Length < rows)
            {
                info.Rows = new int[Math.Max(rows, info.Rows.Length * 2)];
            }

            int[] matches = info.Filtering ? info.SearchBlobs.Matches : null;
            for (int i = 0; i < rows; i++)
            {
                info.Rows[i] = matches != null ? matches[first + i] : first + i;
            }

            info.RowCount = rows;

            // Q34: the dashed row follows the shared rows of lengths that differ, on the page that shows the last of them (or with none shared).
            info.ShowConflictRow = list.State.IsMixed && !info.Filtering && end >= shown;
        }

        /// <summary>Whether the header shows the page controls: paging on, the list open, and more than one page.</summary>
        public static bool ShowsControls(QuetzProperty list, bool open)
        {
            ListInfo info = list.List;
            ListSettings settings = info.Settings;
            if (!settings.ShowPaging || settings.IsTable && !ListDefaults.ShowPagingInTables)
            {
                return false;
            }

            if (settings.HidePagingWhileCollapsed && !open)
            {
                return false;
            }

            return !(settings.HidePagingWhileOnlyOnePage && info.PageCount <= 1);
        }

        /// <summary>The page controls and the one-page toggle, in the header's row.</summary>
        public static void DrawControls(QuetzProperty list)
        {
            EnsureStyles();
            ListInfo info = list.List;
            int page = info.Page;
            ListUiState ui = list.Tree.ListUi;
            bool all = ui.IsOnePage(list.Path);
            using (new ForceEnabledScope(true))
            {
                using (new EnabledScope(!all))
                {
                    if (GUILayout.Button(previous, arrowStyle, arrowOptions) && page > 0)
                    {
                        SetPage(list, page - 1);
                    }

                    Rect cell = GUILayoutUtility.GetRect(FieldWidth, FieldWidth, ListHeader.Height, ListHeader.Height, fieldCell);
                    Rect field = new Rect(cell.x, cell.y + (ListHeader.Height - FieldHeight) * 0.5f, cell.width, FieldHeight);
                    int typed = EditorGUI.DelayedIntField(field, page + 1);
                    if (typed - 1 != page)
                    {
                        SetPage(list, Mathf.Clamp(typed - 1, 0, info.PageCount - 1));
                    }

                    pagesContent.text = PagesText(info.PageCount);
                    GUILayout.Label(pagesContent, pagesStyle, noOptions);
                    if (GUILayout.Button(next, arrowStyle, arrowOptions) && page < info.PageCount - 1)
                    {
                        SetPage(list, page + 1);
                    }
                }

                if (GUILayout.Button(all ? showPages : showAll, arrowStyle, arrowOptions))
                {
                    ui.SetOnePage(list.Path, !all);
                    list.Tree.RequestRepaint();
                }
            }
        }

        /// <summary>Turns a paged list to the page of element <paramref name="index"/>, so a row that landed there is seen.</summary>
        public static void ShowElement(QuetzProperty list, int index)
        {
            ListSettings settings = list.List.Settings;
            if (settings.ShowPaging && settings.PageSize > 0)
            {
                SetPage(list, index / settings.PageSize);
            }
        }

        private static void SetPage(QuetzProperty list, int page)
        {
            list.Tree.ListUi.SetPage(list.Path, page);
            list.Tree.RequestRepaint();
        }

        private static string PagesText(int pages)
        {
            while (pageTexts.Count <= pages)
            {
                pageTexts.Add("/ " + pageTexts.Count.ToString(CultureInfo.InvariantCulture));
            }

            return pageTexts[pages];
        }

        private static void EnsureStyles()
        {
            if (arrowStyle != null && stylesProSkin == EditorGUIUtility.isProSkin)
            {
                return;
            }

            stylesProSkin = EditorGUIUtility.isProSkin;
            arrowStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                margin = new RectOffset(0, 0, 0, 0),
                padding = new RectOffset(0, 0, 0, 0),
                fixedHeight = ListHeader.Height,
                stretchWidth = false
            };
            pagesStyle = new GUIStyle(EditorStyles.centeredGreyMiniLabel)
            {
                alignment = TextAnchor.MiddleLeft,
                margin = new RectOffset(2, 2, 0, 0),
                padding = new RectOffset(0, 0, 0, 0),
                fixedHeight = ListHeader.Height,
                stretchWidth = false
            };
            fieldCell = new GUIStyle { margin = new RectOffset(2, 0, 0, 0), stretchWidth = false };
        }
    }
}