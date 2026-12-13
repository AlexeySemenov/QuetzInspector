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
    /// Draws a TableList node (Decisions.md, L26): the list's 22 px header (foldout, title, item count, the toggle that draws the table as a list
    /// (K36), '+'; no search field and no paging, as ShowPagingInTables is off), then, open, Unity's MultiColumnHeader of the element's members
    /// (21 px) and one GUILayout row per element
    /// shared by every target (a pair draws the smaller count, with no length-conflict row). A row's cells draw the element's children with
    /// their labels hidden, each pinned to its column, or the element itself when it has no members; a single-line row is 24 px (2 px above
    /// the cell, 4 below, as Odin's settled table), a taller cell makes its row taller; the last cell removes the row. Rows are not draggable,
    /// and the commands Duplicate, Delete, SoftDelete, Copy and Paste aimed at a row do nothing (Q15, RowCommands).
    /// Odin records no row or cell records, and neither does Quetz. Drawn as a list, the table is the list drawer's, with the list form of its
    /// settings and a "Draw as table" button above its header; the form is the tree's (ListUiState) and lasts as long as the tree.
    /// </summary>
    internal static class TableListDrawer
    {
        private const ListHeaderParts HeaderParts = ListHeaderParts.Foldout | ListHeaderParts.Count | ListHeaderParts.TitleBar | ListHeaderParts.TableToggle |
            ListHeaderParts.Add | ListHeaderParts.Flush;

        private const float RowHeight = 24f;
        private const float CellInset = 3f;
        private const float MaxRowWidth = 100000f;
        private const float ToggleWidth = 22f;
        private const float TableButtonHeight = 19f;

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
        private static readonly Color darkGlyph = new Color(0.686f, 0.686f, 0.686f, 1f);
        private static readonly Color darkNumber = new Color(0.52f, 0.52f, 0.52f, 1f);
        private static readonly Color lightGlyph = new Color(0.2f, 0.2f, 0.2f, 1f);
        private static readonly Color lightNumber = new Color(0.4f, 0.4f, 0.4f, 1f);
        private static readonly GUILayoutOption[] toggleOptions = { GUILayout.Width(ToggleWidth), GUILayout.Height(ListHeader.Height) };
        private static readonly GUIContent tableButtonContent = new GUIContent("Draw as table");
        private static readonly GUIStyle[] buttonCells = new GUIStyle[2];

        private static GUIStyle removeStyle;
        private static GUIStyle toggleStyle;
        private static bool stylesProSkin;

        public static void Draw(QuetzProperty list, GUIContent label)
        {
            ListInfo info = list.List;
            if (info.IsTableAsList)
            {
                ListDrawer.Draw(list, label);
                return;
            }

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
            using (VerticalBlock block = VerticalBlock.Begin(TableStyle(left, right)))
            {
                ListHeader.Draw(list, label, HeaderParts);
                DrawBody(list, info);
                ListDrag.NoteRefusal(list, block.Rect);
            }
        }

        /// <summary>
        /// Called once per Layout by the state walk, after the table's own state: the walk cannot reach a row's cells (an element is a closed
        /// composite), so the states of the rows drawn this frame and of their cells are refreshed here; the walk itself stops at the table.
        /// </summary>
        public static bool DrawsChildren(QuetzProperty list)
        {
            if (SyncForm(list))
            {
                return ListDrawer.DrawsChildren(list);
            }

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

        /// <summary>
        /// Layout, before the table or the list drawer decides what it draws: brings a table to the form its tree asks for (Decisions.md, K36). On a
        /// change the node's drawers, columns and elements are built again, so the elements take the other form's labels and cells. True while
        /// the table is drawn as a list.
        /// </summary>
        public static bool SyncForm(QuetzProperty list)
        {
            ListInfo info = list.List;
            if (info == null || info.TableSettings == null)
            {
                return false;
            }

            bool asList = list.Tree.ListUi.IsTableAsList(list.Path);
            if (asList != info.IsTableAsList)
            {
                info.SetTableAsList(asList);
                info.Columns = null;
                info.TableRows = 0;
                list.Chain = null;
                list.InvalidateChildren();
            }

            return asList;
        }

        /// <summary>
        /// The header's toggle (Decisions.md, K36): a 22 px cell 2 px left of '+' (or of the header's end) with a numbered-list glyph; a click draws
        /// the table as a list. It stays clickable while the table is disabled, as a foldout does (D4).
        /// </summary>
        public static void DrawToggle(QuetzProperty list)
        {
            EnsureStyles();
            Rect cell = GUILayoutUtility.GetRect(ToggleWidth, ToggleWidth, ListHeader.Height, ListHeader.Height, toggleStyle, toggleOptions);
            using (new ForceEnabledScope(true))
            {
                if (GUI.Button(cell, GUIContent.none, toggleStyle))
                {
                    list.Tree.ListUi.SetTableAsList(list.Path, true);
                    list.Tree.RequestRepaint();
                }
            }

            if (Event.current.type == EventType.Repaint)
            {
                PaintGlyph(cell);
            }
        }

        /// <summary>
        /// Above the header of a table drawn as a list (Decisions.md, K36): Unity's button "Draw as table" across the header's box, 19 px with the
        /// header's side margins and 2 px above it, so the header starts 21 px below its top, as Odin's; a click draws the table as a table again.
        /// </summary>
        public static void DrawTableButton(QuetzProperty list)
        {
            int indent = HeldIndentScope.ListDepth(EditorGUI.indentLevel);
            float inset = indent * ListRows.IndentWidth;
            Rect cell = GUILayoutUtility.GetRect(0f, MaxRowWidth, TableButtonHeight, TableButtonHeight, ButtonCell(indent == 0));
            Rect button = new Rect(cell.x + inset, cell.y, Mathf.Max(0f, cell.width - inset), TableButtonHeight);
            using (new ForceEnabledScope(true))
            {
                if (GUI.Button(button, tableButtonContent))
                {
                    list.Tree.ListUi.SetTableAsList(list.Path, false);
                    list.Tree.RequestRepaint();
                }
            }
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

            // A row's own property menu (an element drawn whole in its cell) offers Quetz's Copy (PropertyMenuHook).
            using (PropertyMenuHook.Track(list, info.HeaderRect))
            {
                for (int i = 0; i < rows && !context.Aborted; i++)
                {
                    DrawRow(list, info, elements[i], i, i == rows - 1, columns, context);
                }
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

        /// <summary>The cell of the "Draw as table" button: the list header's side margins (L27), 2 px above, none below.</summary>
        private static GUIStyle ButtonCell(bool leftMargin)
        {
            int key = leftMargin ? 1 : 0;
            GUIStyle style = buttonCells[key];
            if (style == null)
            {
                style = new GUIStyle
                {
                    margin = new RectOffset(leftMargin ? BlockMargins.Field : 0, BlockMargins.Field, 2, 0),
                    padding = new RectOffset(0, 0, 0, 0),
                    stretchWidth = true
                };
                buttonCells[key] = style;
            }

            return style;
        }

        /// <summary>Repaint: the toggle's glyph, three numbered lines 3.5 px apart, as Odin's.</summary>
        private static void PaintGlyph(Rect cell)
        {
            bool pro = EditorGUIUtility.isProSkin;
            Color line = pro ? darkGlyph : lightGlyph;
            Color number = pro ? darkNumber : lightNumber;
            for (int i = 0; i < 3; i++)
            {
                float y = cell.y + 6f + 3.5f * i;
                EditorGUI.DrawRect(new Rect(cell.x + 6f, y - 1f, 2f, 3f), number);
                EditorGUI.DrawRect(new Rect(cell.x + 10f, y, 9f, 1f), line);
            }
        }

        private static void EnsureStyles()
        {
            if (removeStyle != null && stylesProSkin == EditorGUIUtility.isProSkin)
            {
                return;
            }

            stylesProSkin = EditorGUIUtility.isProSkin;
            removeStyle = new GUIStyle(EditorStyles.label)
            {
                alignment = TextAnchor.MiddleCenter,
                margin = new RectOffset(0, 0, 0, 0),
                padding = new RectOffset(0, 0, 0, 0)
            };
            toggleStyle = new GUIStyle(EditorStyles.toolbarButton) { margin = new RectOffset(0, 2, 0, 0), padding = new RectOffset(0, 0, 0, 0), fixedHeight = ListHeader.Height };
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