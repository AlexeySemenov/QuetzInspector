using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Popups
{
    /// <summary>One row of a <see cref="SelectorPopup"/>: a pickable item, or a heading (a folder of a tree) when Item is negative.</summary>
    internal readonly struct SelectorRow
    {
        public readonly string Text;
        public readonly string SearchText;
        public readonly Texture Icon;
        public readonly int Indent;
        public readonly int Item;

        public SelectorRow(string text, string searchText, Texture icon, int indent, int item)
        {
            Text = text ?? string.Empty;
            SearchText = searchText ?? Text;
            Icon = icon;
            Indent = indent;
            Item = item;
        }
    }

    /// <summary>
    /// The list ValueDropdown and AssetSelector open below their field (Decisions.md Q17, Q18): as wide as the field, 23 px rows with thin
    /// separators, an optional search field, the current value highlighted, no None row. Headings indent a tree and cannot be picked; a search
    /// shows the matching items flat, by their search text. A pick closes the popup and is reported after the popup's own event, outside any
    /// GUI pass. Keys: up and down move, Return picks, Escape closes.
    /// </summary>
    internal sealed class SelectorPopup : PopupWindowContent
    {
        public const float RowHeight = 23f;
        private const float SearchHeight = 24f;
        private const float IndentWidth = 14f;
        private const float IconSize = 16f;
        private const float TextPadding = 4f;
        private const int MaxVisibleRows = 12;

        private static GUIStyle rowStyle;
        private static bool stylesForProSkin;

        private readonly SelectorRow[] rows;
        private readonly float width;
        private readonly bool hasSearch;
        private readonly Action<int> picked;
        private readonly List<int> shown = new List<int>();
        private readonly GUIContent content = new GUIContent();
        private SearchField searchField;
        private string query = string.Empty;
        private Vector2 scroll;
        private int highlightedRow;
        private int cursor;
        private bool scrollToCursor = true;

        private SelectorPopup(SelectorRow[] rows, float width, int highlightedItem, bool hasSearch, Action<int> picked)
        {
            this.rows = rows;
            this.width = width;
            this.hasSearch = hasSearch;
            this.picked = picked;
            highlightedRow = -1;
            for (int i = 0; i < rows.Length; i++)
            {
                if (rows[i].Item >= 0 && rows[i].Item == highlightedItem)
                {
                    highlightedRow = i;
                    break;
                }
            }

            Filter();
            cursor = Math.Max(0, shown.IndexOf(highlightedRow));
        }

        /// <summary>Opens the popup below <paramref name="activator"/> (GUI space); ends the GUI event (Unity's popups do).</summary>
        public static void Show(Rect activator, float width, SelectorRow[] rows, int highlightedItem, bool hasSearch, Action<int> picked)
        {
            PopupWindow.Show(activator, new SelectorPopup(rows, Mathf.Max(width, 120f), highlightedItem, hasSearch, picked));
        }

        public override Vector2 GetWindowSize()
        {
            int visible = Mathf.Clamp(shown.Count, 1, MaxVisibleRows);
            return new Vector2(width, visible * RowHeight + (hasSearch ? SearchHeight : 0f) + 2f);
        }

        public override void OnOpen()
        {
            editorWindow.wantsMouseMove = true;
            if (hasSearch)
            {
                searchField = new SearchField();
                searchField.SetFocus();
            }
        }

        public override void OnGUI(Rect rect)
        {
            Event current = Event.current;
            if (current.type == EventType.KeyDown && HandleKey(current))
            {
                return;
            }

            float top = rect.y + 1f;
            if (hasSearch)
            {
                Rect searchRect = new Rect(rect.x + 4f, top + 3f, rect.width - 8f, SearchHeight - 6f);
                string typed = searchField.OnGUI(searchRect, query);
                if (!string.Equals(typed, query, StringComparison.Ordinal))
                {
                    query = typed ?? string.Empty;
                    Filter();
                    cursor = 0;
                    scroll = Vector2.zero;
                }

                top += SearchHeight;
            }

            Rect listRect = new Rect(rect.x, top, rect.width, rect.yMax - top - 1f);
            Rect viewRect = new Rect(0f, 0f, listRect.width - (shown.Count * RowHeight > listRect.height ? 14f : 0f), shown.Count * RowHeight);
            if (scrollToCursor && current.type == EventType.Repaint)
            {
                scrollToCursor = false;
                float cursorTop = cursor * RowHeight;
                if (cursorTop < scroll.y || cursorTop + RowHeight > scroll.y + listRect.height)
                {
                    scroll.y = Mathf.Max(0f, cursorTop - listRect.height / 2f);
                }
            }

            int clicked = -1;
            scroll = GUI.BeginScrollView(listRect, scroll, viewRect);
            int first = Mathf.Max(0, Mathf.FloorToInt(scroll.y / RowHeight));
            int last = Mathf.Min(shown.Count - 1, Mathf.CeilToInt((scroll.y + listRect.height) / RowHeight));
            for (int i = first; i <= last; i++)
            {
                Rect rowRect = new Rect(0f, i * RowHeight, viewRect.width, RowHeight);
                if (DrawRow(rowRect, i, current))
                {
                    clicked = i;
                }
            }

            GUI.EndScrollView();
            if (shown.Count == 0 && current.type == EventType.Repaint)
            {
                content.text = query.Length > 0 ? "No match" : "Nothing to pick";
                EditorStyles.centeredGreyMiniLabel.Draw(new Rect(listRect.x, listRect.y, listRect.width, RowHeight), content, false, false, false, false);
            }

            if (current.type == EventType.MouseMove)
            {
                editorWindow.Repaint();
            }

            if (clicked >= 0)
            {
                Pick(clicked);
            }
        }

        private bool DrawRow(Rect rowRect, int index, Event current)
        {
            SelectorRow row = rows[shown[index]];
            bool searching = query.Length > 0;
            bool pickable = row.Item >= 0;
            if (current.type == EventType.Repaint)
            {
                bool hovered = pickable && rowRect.Contains(current.mousePosition);
                if (shown[index] == highlightedRow || index == cursor && pickable || hovered)
                {
                    float alpha = shown[index] == highlightedRow ? 0.35f : 0.18f;
                    EditorGUI.DrawRect(rowRect, new Color(0.24f, 0.49f, 0.91f, alpha));
                }

                EditorGUI.DrawRect(new Rect(rowRect.x, rowRect.yMax - 1f, rowRect.width, 1f), new Color(0f, 0f, 0f, EditorGUIUtility.isProSkin ? 0.25f : 0.1f));
                float x = rowRect.x + TextPadding + (searching ? 0f : row.Indent * IndentWidth);
                if (row.Icon != null)
                {
                    GUI.DrawTexture(new Rect(x, rowRect.y + (RowHeight - IconSize) / 2f, IconSize, IconSize), row.Icon, ScaleMode.ScaleToFit);
                    x += IconSize + 3f;
                }

                content.text = searching ? row.SearchText : row.Text;
                Rect textRect = new Rect(x, rowRect.y, Mathf.Max(0f, rowRect.xMax - x - TextPadding), RowHeight);
                RowStyle().Draw(textRect, content, false, false, false, false);
            }

            if (pickable && current.type == EventType.MouseDown && current.button == 0 && rowRect.Contains(current.mousePosition))
            {
                current.Use();
                return true;
            }

            return false;
        }

        private bool HandleKey(Event current)
        {
            switch (current.keyCode)
            {
                case KeyCode.Escape:
                    current.Use();
                    editorWindow.Close();
                    return true;
                case KeyCode.DownArrow:
                    MoveCursor(1);
                    current.Use();
                    return false;
                case KeyCode.UpArrow:
                    MoveCursor(-1);
                    current.Use();
                    return false;
                case KeyCode.Return:
                case KeyCode.KeypadEnter:
                    current.Use();
                    if (cursor >= 0 && cursor < shown.Count && rows[shown[cursor]].Item >= 0)
                    {
                        Pick(cursor);
                        return true;
                    }

                    return false;
                default:
                    return false;
            }
        }

        private void MoveCursor(int step)
        {
            for (int i = cursor + step; i >= 0 && i < shown.Count; i += step)
            {
                if (rows[shown[i]].Item >= 0)
                {
                    cursor = i;
                    scrollToCursor = true;
                    editorWindow.Repaint();
                    return;
                }
            }
        }

        private void Pick(int index)
        {
            int item = rows[shown[index]].Item;
            Action<int> callback = picked;
            editorWindow.Close();
            if (callback != null)
            {
                // Reported after this event, so the answer reaches the inspector outside the popup's GUI pass.
                EditorApplication.delayCall += () => callback(item);
            }
        }

        private void Filter()
        {
            shown.Clear();
            for (int i = 0; i < rows.Length; i++)
            {
                if (query.Length == 0)
                {
                    shown.Add(i);
                }
                else if (rows[i].Item >= 0 && rows[i].SearchText.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    shown.Add(i);
                }
            }
        }

        /// <summary>A row's text: a copy of the skin's label, made again when the editor theme changes.</summary>
        private static GUIStyle RowStyle()
        {
            if (rowStyle == null || stylesForProSkin != EditorGUIUtility.isProSkin)
            {
                stylesForProSkin = EditorGUIUtility.isProSkin;
                rowStyle = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
            }

            return rowStyle;
        }
    }
}