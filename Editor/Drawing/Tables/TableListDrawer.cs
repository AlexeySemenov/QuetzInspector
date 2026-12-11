using System.Collections.Generic;
using PD.QuetzInspector.Editor.Drawing.Lists;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Values.Lists;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Tables
{
    /// <summary>
    /// Draws a TableList node (Decisions.md, L26): the list's 22 px header (foldout, title, item count, '+'; no search field and no paging,
    /// as ShowPagingInTables is off), then, open, Unity's MultiColumnHeader of the element's members (21 px) and one GUILayout row per element
    /// shared by every target (a pair draws the smaller count, with no length-conflict row). A row's cells draw the element's children with
    /// their labels hidden, each pinned to its column, or the element itself when it has no members; a single-line row is 24 px (2 px above
    /// the cell, 4 below, as Odin's settled table), a taller cell makes its row taller; the last cell removes the row. Rows are not draggable,
    /// and the commands Duplicate, Delete, SoftDelete, Copy and Paste aimed at a row do nothing (Q15, RowCommands).
    /// Odin records no row or cell records, and neither does Quetz.
    /// </summary>
    internal static class TableListDrawer
    {
        private const ListHeaderParts HeaderParts = ListHeaderParts.Foldout | ListHeaderParts.Count | ListHeaderParts.TitleBar | ListHeaderParts.Add | ListHeaderParts.Flush;
        private const float RowHeight = 24f;
        private const float CellInset = 3f;
        private const float MaxRowWidth = 100000f;

        private static readonly Dictionary<int, GUIStyle> tableStyles = new Dictionary<int, GUIStyle>();

        /// <summary>A row: no margin, and 2 px of padding below a cell's own 2 px bottom margin.</summary>
        private static readonly GUIStyle rowStyle = new GUIStyle { margin = new RectOffset(0, 0, 0, 0), padding = new RectOffset(0, 0, 0, 2), stretchWidth = true };

        /// <summary>The remove cell: a field row's vertical margins, no side margins.</summary>
        private static readonly GUIStyle removeCell = new GUIStyle { margin = new RectOffset(0, 0, 2, 2), stretchWidth = false };

        private static readonly GUILayoutOption[] rowOptions = { GUILayout.MinHeight(RowHeight) };
        private static readonly GUIContent removeContent = new GUIContent("\u00D7");
        private static readonly Color darkBorder = new Color(0.133f, 0.133f, 0.133f, 1f);
        private static readonly Color lightBorder = new Color(0.6f, 0.6f, 0.6f, 1f);
        private static readonly Color divider = new Color(0f, 0f, 0f, 0.15f);

        private static GUIStyle removeStyle;

        public static void Draw(QuetzProperty list, GUIContent label)
        {
            ListInfo info = list.List;
            if (Event.current.type == EventType.Layout)
            {
                int open = OpenRows(list);
                info.TableRows = open > 0 ? Mathf.Min(open, list.Children.Count) : 0;
                if (info.RowControls.Length < info.TableRows * 2)
                {
                    info.RowControls = new int[info.TableRows * 2];
                }
            }

            Margins(list, EditorGUI.indentLevel, out int left, out int right);
            using (VerticalBlock.Begin(TableStyle(left, right)))
            {
                ListHeader.Draw(list, label, HeaderParts);
                DrawBody(list, info);
            }
        }

        /// <summary>
        /// Called once per Layout by the state walk, after the table's own state: the walk cannot reach a row's cells (an element is a closed
        /// composite), so the states of the rows drawn this frame and of their cells are refreshed here; the walk itself stops at the table.
        /// </summary>
        public static bool DrawsChildren(QuetzProperty list)
        {
            int rows = OpenRows(list);
            if (rows == 0)
            {
                return false;
            }

            IReadOnlyList<QuetzProperty> elements = list.Children;
            for (int i = 0; i < rows && i < elements.Count; i++)
            {
                QuetzProperty element = elements[i];
                StateRefresher.Refresh(element);
                if (!TableColumns.HasMembers(element) || StateRefresher.DrawsChildren(element))
                {
                    continue;
                }

                IReadOnlyList<QuetzProperty> cells = element.Children;
                for (int c = 0; c < cells.Count; c++)
                {
                    StateRefresher.Refresh(cells[c]);
                }
            }

            return false;
        }

        /// <summary>The side margins the table's block gives the vertical list it is drawn in (Decisions.md, L1, L27): a field row's.</summary>
        public static void Margins(QuetzProperty list, int indentLevel, out int left, out int right)
        {
            left = BlockMargins.Field;
            right = list.HasSuffix ? BlockMargins.Suffix : BlockMargins.Field;
        }

        /// <summary>The top margin the table's header starts with: a field row's.</summary>
        public static float LeadingTopMargin(QuetzProperty list)
        {
            return 2f;
        }

        /// <summary>The rows shown while the table is open: those every target has (Unity's size over several targets is the smallest).</summary>
        private static int OpenRows(QuetzProperty list)
        {
            return list.State.Expanded ? ListHeader.SharedRows(list) : 0;
        }

        private static void DrawBody(QuetzProperty list, ListInfo info)
        {
            int rows = info.TableRows;
            DrawContext context = DrawContext.Current;
            if (rows == 0 || context == null)
            {
                return;
            }

            IReadOnlyList<QuetzProperty> elements = list.Children;
            rows = Mathf.Min(rows, elements.Count);
            if (rows == 0)
            {
                return;
            }

            bool layout = Event.current.type == EventType.Layout;
            if (layout || info.Columns == null)
            {
                PropertyState state = list.State;
                info.Columns = TableColumns.For(list, elements[0], list.List.Settings.RemoveVisible(state.OwnEnabled && state.Editable));
            }

            TableColumns columns = info.Columns;
            Rect header = QuetzLayout.Override(GUILayoutUtility.GetRect(0f, MaxRowWidth, TableColumns.HeaderHeight, TableColumns.HeaderHeight, QuetzStyles.FlushRow));
            if (layout)
            {
                columns.Fit(0f, list.State.LastBlockWidth > 0f ? list.State.LastBlockWidth : QuetzLayout.FallbackBlockWidth);
            }
            else
            {
                columns.Fit(header.x, header.width);
            }

            columns.DrawHeader(header);
            if (Event.current.type == EventType.Repaint)
            {
                PaintSides(header);
            }

            for (int i = 0; i < rows && !context.Aborted; i++)
            {
                DrawRow(list, info, elements[i], i, i == rows - 1, columns, context);
            }
        }

        private static void DrawRow(QuetzProperty list, ListInfo info, QuetzProperty element, int row, bool last, TableColumns columns, DrawContext context)
        {
            bool repaint = Event.current.type == EventType.Repaint;
            using (HorizontalBlock block = HorizontalBlock.Begin(rowStyle, rowOptions))
            {
                Rect rect = QuetzLayout.Override(block.Rect);
                if (repaint)
                {
                    PaintRow(rect, row, last, columns);
                }

                // Q15: a row command aimed at the row does nothing, before any cell's property scope can act on it (RowCommands).
                int bounds = row * 2;
                bool stored = bounds + 1 < info.RowControls.Length;
                RowCommands.Before(stored ? info.RowControls[bounds] : 0, stored ? info.RowControls[bounds + 1] : 0);
                int firstControl = GUIUtility.GetControlID(FocusType.Passive);
                EventType beforeCells = Event.current.type;
                bool members = TableColumns.HasMembers(element);
                IReadOnlyList<QuetzProperty> cells = members ? element.Children : null;
                float tallestFraction = 0f;
                for (int c = 0; c < columns.Count && !context.Aborted; c++)
                {
                    QuetzProperty cell = !members ? element : c < cells.Count ? cells[c] : null;
                    int fractionFrame = repaint ? FractionalLayout.EnterColumn() : 0;
                    using (VerticalBlock.Begin(QuetzStyles.Column, columns.CellOptions(c)))
                    {
                        DrawCell(cell, columns.Left(c) + CellInset, columns.Width(c) - 2f * CellInset, context);
                    }

                    if (repaint)
                    {
                        tallestFraction = Mathf.Max(tallestFraction, FractionalLayout.ExitColumn(fractionFrame));
                    }
                }

                int lastControl = GUIUtility.GetControlID(FocusType.Passive);
                RowCommands.After(beforeCells, firstControl, lastControl);
                if (stored)
                {
                    info.RowControls[bounds] = firstControl;
                    info.RowControls[bounds + 1] = lastControl;
                }

                if (columns.HasRemove)
                {
                    DrawRemove(list, element, rect, columns);
                }

                if (repaint)
                {
                    // The row is as high as its tallest cell; a cell's message boxes carry the only fractions.
                    FractionalLayout.Add(tallestFraction);
                    if (members)
                    {
                        // The row's rect, without counting the element as drawn: Odin's recorder sees no drawn row in a table either, so
                        // neither dump looks inside one for a menu role.
                        element.State.LastDrawnRect = rect;
                    }
                }
            }
        }

        /// <summary>One cell, its label hidden, every row inside pinned to the cell (Odin draws no labels in a table).</summary>
        private static void DrawCell(QuetzProperty cell, float x, float width, DrawContext context)
        {
            if (cell == null)
            {
                return;
            }

            cell.State.LabelHidden = true;
            using (QuetzLayout.OverrideScope.Begin(x, Mathf.Max(0f, width)))
            using (IndentScope.Set(0))
            {
                PropertyDrawing.Draw(cell, context);
            }
        }

        /// <summary>The remove cell: reserved in the row, the button drawn at the remove column; a click removes this row from every target that has it.</summary>
        private static void DrawRemove(QuetzProperty list, QuetzProperty element, Rect row, TableColumns columns)
        {
            GUILayoutUtility.GetRect(TableColumns.RemoveWidth, TableColumns.RemoveWidth, QuetzLayout.LineHeight, QuetzLayout.LineHeight, removeCell);
            EnsureStyles();
            Rect button = new Rect(columns.Left(columns.Count), row.y + 2f, TableColumns.RemoveWidth, QuetzLayout.LineHeight);
            if (GUI.Button(button, removeContent, removeStyle))
            {
                ListOperations.Request(list, new ListOp(ListOpKind.Remove, element.ElementIndex));
            }
        }

        private static GUIStyle TableStyle(int left, int right)
        {
            int key = (left << 8) | right;
            if (!tableStyles.TryGetValue(key, out GUIStyle style))
            {
                style = new GUIStyle { margin = new RectOffset(left, right, 2, 2), padding = new RectOffset(0, 0, 0, 0), stretchWidth = true };
                tableStyles.Add(key, style);
            }

            return style;
        }

        private static void EnsureStyles()
        {
            if (removeStyle != null)
            {
                return;
            }

            removeStyle = new GUIStyle(EditorStyles.label)
            {
                alignment = TextAnchor.MiddleCenter,
                margin = new RectOffset(0, 0, 0, 0),
                padding = new RectOffset(0, 0, 0, 0)
            };
        }

        /// <summary>Repaint only: the row's shade (ListDefaults' zebra), the column dividers, the table's sides and, below the last row, its bottom.</summary>
        private static void PaintRow(Rect row, int index, bool last, TableColumns columns)
        {
            bool pro = EditorGUIUtility.isProSkin;
            Color shade;
            if (index % 2 == 0)
            {
                shade = pro ? ListDefaults.ZebraDarkSkinFirst : ListDefaults.ZebraLightSkinFirst;
            }
            else
            {
                shade = pro ? ListDefaults.ZebraDarkSkinSecond : ListDefaults.ZebraLightSkinSecond;
            }

            EditorGUI.DrawRect(row, shade);
            int count = columns.Count + (columns.HasRemove ? 1 : 0);
            for (int c = 1; c < count; c++)
            {
                EditorGUI.DrawRect(new Rect(columns.Left(c), row.y, 1f, row.height), divider);
            }

            PaintSides(row);
            if (last)
            {
                EditorGUI.DrawRect(new Rect(row.x, row.yMax - 1f, row.width, 1f), pro ? darkBorder : lightBorder);
            }
        }

        private static void PaintSides(Rect rect)
        {
            Color color = EditorGUIUtility.isProSkin ? darkBorder : lightBorder;
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, 1f, rect.height), color);
            EditorGUI.DrawRect(new Rect(rect.xMax - 1f, rect.y, 1f, rect.height), color);
        }
    }
}