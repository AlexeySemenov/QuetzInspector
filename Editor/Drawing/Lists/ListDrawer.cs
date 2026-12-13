using System.Collections.Generic;
using PD.QuetzInspector.Editor.Drawing.Tables;
using PD.QuetzInspector.Editor.Tree;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Lists
{
    /// <summary>
    /// Draws a list node (Decisions.md, L20-L23, L27): the 22 px header (ListHeader), then, while the list is open, a box of rows (ListRows): the
    /// current page, or the rows a Searchable query matches, and the dashed row of a length conflict. A list without a row shared by every
    /// target counts as open: it shows the dashed row alone when the lengths differ. A null [SerializeReference] list is one 18 px row. The
    /// header and the box have a field row's right margin and, at indent 0, its left margin; deeper they have none on the left, so the list's
    /// plain siblings are inset on the left (L27). The box has no margin above and 2 px below. Every decision a draw reads (the rows, the page, the filter, the forms and labels of the elements, their
    /// colours) is made on Layout by <see cref="DrawsChildren"/>, which the state walk calls before the elements' own states are refreshed. A table
    /// drawn as a list (Decisions.md, K36) is drawn here, below a "Draw as table" button; a click on a row outside its element's controls opens the
    /// element's own property menu (PropertyMenuHook), so a row whose element draws no property scope of its own can be copied too (K35).
    /// </summary>
    internal static class ListDrawer
    {
        private const float NullRowHeight = 18f;

        private static readonly GUIStyle[] bodyStyles = new GUIStyle[2];
        private static readonly GUIContent nullContent = new GUIContent("Null");

        public static void Draw(QuetzProperty list, GUIContent label)
        {
            ListInfo info = list.List;
            if (info.IsNullReference)
            {
                DrawNull(list, label);
                return;
            }

            EventType eventType = Event.current.type;
            if (info.IsTableAsList)
            {
                TableListDrawer.DrawTableButton(list);
            }

            int indent = HeldIndentScope.ListDepth(EditorGUI.indentLevel);
            bool body = BodyShown(list);
            Rect header = ListHeader.Draw(list, label, ListHeaderParts.All, body);
            Rect box = default;
            if (body)
            {
                box = DrawBody(list, indent);
            }

            if (Event.current.type == EventType.Repaint)
            {
                info.BlockRect = body ? Rect.MinMaxRect(header.xMin, header.yMin, header.xMax, box.yMax) : header;
            }

            ListDrag.Handle(list, eventType);
        }

        /// <summary>
        /// Layout, from the state walk: decides what the list draws this frame and whether its elements are drawn (their states are refreshed
        /// only then). Builds the elements of an open list, applies their forms and labels once per build, filters, pages and colours the rows.
        /// </summary>
        public static bool DrawsChildren(QuetzProperty list)
        {
            ListInfo info = list.List;
            if (info.TableSettings != null && !TableListDrawer.SyncForm(list))
            {
                return TableListDrawer.DrawsChildren(list);
            }

            info.RowCount = 0;
            info.ShowConflictRow = false;
            info.Filtering = false;
            info.MatchCount = 0;
            info.HasRowColors = false;
            info.IsNullReference = list.SerializedProperty != null && ListInfo.LiveCount(list, 0) < 0;
            if (list.SerializedProperty == null || info.IsNullReference || !IsOpen(list))
            {
                return false;
            }

            int shared = ListHeader.SharedRows(list);
            if (shared == 0)
            {
                info.PageCount = 1;
                info.Page = 0;
                info.ShowConflictRow = list.State.IsMixed;
                return false;
            }

            // The elements are built by Unity's size, which can exceed the rows every target has (ListHeader.SharedRows).
            IReadOnlyList<QuetzProperty> built = list.Children;
            List<QuetzProperty> children = list.BuiltChildren;
            int rows = System.Math.Min(shared, built.Count);
            ListLabels.Prepare(list, children);
            ListSearch.Refresh(list, children, rows);
            ListPaging.Refresh(list, rows);
            ListLabels.Refresh(list, built);
            ListRows.RefreshColors(list);
            if (info.RowRects.Length < info.RowCount)
            {
                info.RowRects = new Rect[info.Rows.Length];
            }

            if (info.RowControls.Length < info.RowCount * 2)
            {
                info.RowControls = new int[info.Rows.Length * 2];
            }

            return true;
        }

        /// <summary>
        /// Whether the list is open: its foldout state, or always without a foldout; a list without a row shared by every target counts as open
        /// (Odin's empty lists are drawn open, Q12).
        /// </summary>
        public static bool IsOpen(QuetzProperty list)
        {
            return list.State.Expanded || ListHeader.SharedRows(list) == 0;
        }

        /// <summary>
        /// The side margins the list's block gives the vertical list it is drawn in (Decisions.md, L27): 3 on the right, and on the left at
        /// indent 0; none on the left deeper, the levels an enclosing InlineProperty reset included (L21).
        /// </summary>
        public static void Margins(QuetzProperty list, int indentLevel, out int left, out int right)
        {
            if (list.List != null && list.List.IsNullReference)
            {
                left = BlockMargins.Field;
                right = BlockMargins.Field;
                return;
            }

            left = HeldIndentScope.ListDepth(indentLevel) > 0 ? 0 : BlockMargins.Field;
            right = BlockMargins.Field;
        }

        /// <summary>The top margin the list's header starts with.</summary>
        public static float LeadingTopMargin(QuetzProperty list)
        {
            return 2f;
        }

        /// <summary>Whether the rows' box is drawn this frame: the list is open and has rows to draw or the dashed row of a length conflict.</summary>
        private static bool BodyShown(QuetzProperty list)
        {
            ListInfo info = list.List;
            return IsOpen(list) && (info.RowCount > 0 || info.ShowConflictRow);
        }

        private static Rect DrawBody(QuetzProperty list, int indent)
        {
            ListInfo info = list.List;
            DrawContext context = DrawContext.Current;
            using (VerticalBlock box = VerticalBlock.Begin(BodyStyle(indent == 0)))
            {
                RowsLayout layout = ListRows.Layout(list, indent);
                using (PropertyMenuHook.Track(list, info.HeaderRect))
                {
                    for (int r = 0; r < info.RowCount && (context == null || !context.Aborted); r++)
                    {
                        ListRows.Draw(list, r, layout, context);
                        PropertyMenuHook.ShowRowMenu(list, r);
                    }
                }

                if (info.ShowConflictRow)
                {
                    ListRows.DrawConflictRow(layout.Inset);
                }

                Rect rect = box.Rect;
                if (Event.current.type == EventType.Repaint)
                {
                    PaintBorder(new Rect(rect.x + layout.Inset, rect.y, Mathf.Max(0f, rect.width - layout.Inset), rect.height));
                }

                return rect;
            }
        }

        /// <summary>A null [SerializeReference] list: an 18 px row with its label (Decisions.md, L20).</summary>
        private static void DrawNull(QuetzProperty list, GUIContent label)
        {
            Rect row = QuetzLayout.FieldRow(NullRowHeight);
            using (PropertyScope scope = new PropertyScope(row, label ?? GUIContent.none, list.SerializedProperty))
            {
                EditorGUI.LabelField(row, scope.Label, nullContent);
            }

            ListDrag.NoteRefusal(list, row);
        }

        /// <summary>The rows' box: the header's side margins (the right one, and the left one at indent 0), nothing above, 2 px below.</summary>
        private static GUIStyle BodyStyle(bool leftMargin)
        {
            int key = leftMargin ? 1 : 0;
            GUIStyle style = bodyStyles[key];
            if (style == null)
            {
                style = new GUIStyle
                {
                    margin = new RectOffset(leftMargin ? BlockMargins.Field : 0, BlockMargins.Field, 0, 2),
                    padding = new RectOffset(0, 0, 0, 0),
                    stretchWidth = true
                };
                bodyStyles[key] = style;
            }

            return style;
        }

        private static void PaintBorder(Rect rect)
        {
            Color color = ListHeader.BorderColor;
            EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 1f, rect.width, 1f), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, 1f, rect.height), color);
            EditorGUI.DrawRect(new Rect(rect.xMax - 1f, rect.y, 1f, rect.height), color);
        }
    }
}