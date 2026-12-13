using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Values.Lists;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Drawing.Lists
{
    /// <summary>
    /// Drags on a list (Decisions.md, Q30, D3, D19, K28, K38). A mouse down on a row's handle takes the hot control: while the mouse stays in or
    /// close to the list's block, the insertion gap follows it (before a row in its upper half, after it in its lower half) and the mouse up moves
    /// the element there through ListOperations (a change of the list's children, K9), or copies it with Control; Escape, or another control taking
    /// the mouse, ends it with no change. Further out, at an edge of the visible view, or over a list inside the rows that takes the row, Unity's
    /// drag carries the row on (RowDragSession). Every list under the mouse, the innermost first, then asks what it would do with the row
    /// (RowTransfer); one that does not take it leaves the event to the list around it, and where no list is, the row's own list takes it back when
    /// it is near. Objects dragged in (Project assets, scene objects) are inserted at the gap over a row's left part; a row's own object field takes
    /// a drop onto it itself (it replaces the element). Objects the element type does not take are refused (a GameObject gives its component), so
    /// are scene objects where the element's own field refuses them (on an asset, or under AssetsOnly), and so are drops onto a list that is not
    /// editable, is filtering, or whose structure belongs to the project (K28). Rows and objects dropped on the header, or on a closed or empty
    /// list, go to the end (D3); the header of a row's own open list is above its first row. A foldout that opens under a resting mouse uses the
    /// drag events and sets no cursor: the drop is still the list's. A gap another control or list took the drag from is not painted.
    /// </summary>
    internal static class ListDrag
    {
        /// <summary>The reorder on the hot control. The list is its tree and path: its node may be built again meanwhile.</summary>
        private sealed class Reorder
        {
            public readonly QuetzPropertyTree Tree;
            public readonly string Path;
            public readonly int Index;
            public readonly int Control;
            public readonly Vector2 Start;

            /// <summary>The height of <see cref="Start"/> on the screen: the wheel moves the list under the mouse.</summary>
            public readonly float ScreenY;

            /// <summary>The mouse went <see cref="DragDistance"/> away from where it was pressed.</summary>
            public bool Moved;

            /// <summary>The row as the first MouseDrag found it; null when it cannot leave its list.</summary>
            public DraggedRow Row;

            public bool RowTaken;

            /// <summary>The gap the mouse is at; the one shown is lower for a copy aimed above the row (RowTransfer.GapFor).</summary>
            public int Gap;

            /// <summary>Control was held at the last MouseDrag, and the row can be copied.</summary>
            public bool Copies;

            /// <summary>The mouse is still this reorder's: no other control took it, and the list's inspector was not closed.</summary>
            public bool IsHeld => GUIUtility.hotControl == Control && !Tree.IsDisposed;

            public Reorder(QuetzProperty list, int index, int control, Vector2 start)
            {
                Tree = list.Tree;
                Path = list.Path;
                Index = index;
                Gap = index;
                Control = control;
                Start = start;
                ScreenY = GUIUtility.GUIToScreenPoint(start).y;
            }
        }

        private const float GapThickness = 2f;

        /// <summary>How far the mouse must go before a release with Control copies the row: less is a click.</summary>
        private const float DragDistance = 6f;

        /// <summary>
        /// How far outside its block the list keeps the reorder: half a header, so a mouse a little past the last row still means the end of this list
        /// while the list right below can be reached by the rest of its header.
        /// </summary>
        private const float KeepDistance = 11f;

        /// <summary>
        /// How far above or below its block the row's own list takes back a drag that is over no other list, and how far to the left a list at the
        /// window's left side keeps the reorder: its handles are there, and nothing else is.
        /// </summary>
        private const float ReturnDistance = 40f;

        private static readonly List<Object> accepted = new List<Object>();
        private static readonly Color gapColor = new Color(0.24f, 0.49f, 0.91f, 1f);

        /// <summary>The lists under the mouse that saw a MouseDrag of the reorder before its own list: those drawn inside the rows come first.</summary>
        private static readonly List<QuetzProperty> inner = new List<QuetzProperty>();

        private static Reorder reorder;

        /// <summary>A mouse down on a row's handle starts a reorder drag of that row.</summary>
        public static void HandleMouseDown(QuetzProperty list, int index, Rect handle, int controlId)
        {
            Event current = Event.current;
            if (current.GetTypeForControl(controlId) != EventType.MouseDown || current.button != 0 || !handle.Contains(current.mousePosition))
            {
                return;
            }

            // A reorder whose inspector went away never ended.
            DragScroll.Unfollow();
            GUIUtility.hotControl = controlId;
            GUIUtility.keyboardControl = 0;
            reorder = new Reorder(list, index, controlId, current.mousePosition);
            inner.Clear();
            RowDragSession.ShowGap(list, index);
            current.Use();
        }

        /// <summary>
        /// After the rows: the reorder in progress, a row or objects dragged over the list, and the insertion gap on Repaint.
        /// <paramref name="eventType"/> is the event's type before the list's header was drawn.
        /// </summary>
        public static void Handle(QuetzProperty list, EventType eventType)
        {
            Event current = Event.current;
            ListInfo info = list.List;
            bool reordering = reorder != null && reorder.Tree == list.Tree && string.Equals(reorder.Path, list.Path, StringComparison.Ordinal);
            if (reordering && !reorder.IsHeld)
            {
                EndReorder();
                reordering = false;
            }

            EventType type = current.type;
            if (type == EventType.Used && eventType == EventType.DragUpdated && DragAndDrop.visualMode == DragAndDropVisualMode.None)
            {
                // A foldout in the block used it; a list or a field that takes the drag, or refuses it for the others, sets the cursor.
                type = EventType.DragUpdated;
            }

            switch (type)
            {
                case EventType.MouseDrag:
                    if (reordering)
                    {
                        DragRow(list, info, current);
                    }
                    else if (reorder != null && reorder.IsHeld && info.BlockRect.Contains(current.mousePosition))
                    {
                        inner.Add(list);
                    }

                    return;
                case EventType.MouseUp:
                    if (reordering)
                    {
                        FinishReorder(list, info, current.control);
                        current.Use();
                    }

                    return;
                case EventType.KeyDown:
                case EventType.KeyUp:
                    if (reordering && type == EventType.KeyDown && current.keyCode == KeyCode.Escape)
                    {
                        EndReorder();
                        current.Use();
                    }
                    else if (reordering && info.DropIndex >= 0 && (current.keyCode == KeyCode.LeftControl || current.keyCode == KeyCode.RightControl))
                    {
                        // The event's own Control state may still be the one before the key.
                        ShowReorder(list, type == EventType.KeyDown);
                    }

                    return;
                case EventType.DragUpdated:
                case EventType.DragPerform:
                    DraggedRow row = RowDragSession.Row;
                    if (row != null)
                    {
                        HandleRow(list, info, current, row);
                    }
                    else
                    {
                        HandleObjects(list, info, current);
                    }

                    return;
                case EventType.DragExited:
                case EventType.Used:
                    // Used: while something is dragged, only drag events reach a list used. Another list or a row's own object field took this
                    // one, so the drop will not land in this list's gap; or it went back to the row's own list, which shows where.
                    if (!reordering && (type == EventType.DragExited || !DragScroll.Returns))
                    {
                        RowDragSession.HideGap(list);
                        NoteRefusal(list, info.BlockRect);
                    }

                    return;
                case EventType.Ignore:
                    // The list is disabled, or the mouse is outside the IMGUI scroll view that shows it.
                    if (current.rawType == EventType.DragUpdated)
                    {
                        RowDragSession.HideGap(list);
                    }

                    NoteRefusal(list, info.BlockRect);
                    return;
                case EventType.Repaint:
                    if (reordering)
                    {
                        // The first MouseDrag may already be far outside: the mouse is followed before it.
                        DragScroll.Follow();
                    }

                    if (info.DropIndex >= 0 && (reordering || RowDragSession.Row != null || DragAndDrop.objectReferences.Length > 0))
                    {
                        PaintGap(list, info);
                    }

                    if (reordering && reorder.Copies)
                    {
                        EditorGUIUtility.AddCursorRect(info.BlockRect, MouseCursor.ArrowPlus, reorder.Control);
                    }

                    return;
            }
        }

        /// <summary>
        /// A drag event over a list that takes no row (a table, a null or a disabled list, whose events Unity reports as Ignore), also one a foldout in
        /// it used: a row let go there goes nowhere, not back to its own list near by. A list around the row's own list does not count.
        /// </summary>
        public static void NoteRefusal(QuetzProperty list, Rect block)
        {
            Event current = Event.current;
            bool used = current.rawType == EventType.Used && DragAndDrop.visualMode == DragAndDropVisualMode.None;
            if (!used && current.rawType != EventType.DragUpdated && current.rawType != EventType.DragPerform || !block.Contains(current.mousePosition))
            {
                return;
            }

            DraggedRow row = RowDragSession.Row;
            RowDragSession.Refused |= row != null && !row.LiesIn(list);
        }

        /// <summary>
        /// A row's drag event that no list under the mouse took or refused: the row's own list takes it when the mouse is not far above or below it, at
        /// any x in the same panel. <paramref name="panelMouse"/> is in the panel of <paramref name="element"/>.
        /// </summary>
        public static bool HandleUnused(VisualElement element, Vector2 panelMouse, bool copy, bool drop)
        {
            DraggedRow row = RowDragSession.Row;
            if (row == null || RowDragSession.Refused || !row.IsAlive || !RowDragSession.TryToSource(element, panelMouse, out Vector2 mouse))
            {
                return false;
            }

            QuetzProperty list = row.Tree.Find(row.ListPath, true);
            RowLanding landing = RowTransfer.Judge(row, list, copy);
            if (landing == RowLanding.None || mouse.y < list.List.BlockRect.yMin - ReturnDistance || mouse.y > list.List.BlockRect.yMax + ReturnDistance)
            {
                return false;
            }

            TakeRow(list, list.List, row, landing, mouse.y, copy, drop);
            return true;
        }

        /// <summary>A MouseDrag of the reorder: the gap follows the mouse, or the row goes over to Unity's drag.</summary>
        private static void DragRow(QuetzProperty list, ListInfo info, Event current)
        {
            Vector2 mouse = current.mousePosition;
            DragScroll.Follow();
            RowDragSession.NoteSource(mouse);
            if (!reorder.RowTaken)
            {
                reorder.Row = DraggedRow.Take(list, reorder.Index);
                reorder.RowTaken = true;
            }

            reorder.Moved |= (mouse - reorder.Start).sqrMagnitude >= DragDistance * DragDistance;
            DraggedRow row = reorder.Row;
            bool near = IsNear(list, info.BlockRect, mouse);
            bool leaves = row != null && (!near || info.BlockRect.Contains(mouse) && InnerListTakes(row, current.control) ||
                reorder.Moved && DragScroll.LeavesView(GUIUtility.GUIToScreenPoint(mouse).y - reorder.ScreenY));
            inner.Clear();
            if (leaves)
            {
                EndReorder();
                RowDragSession.Start(row);
                current.Use();
                list.Tree.RequestRepaint();
                return;
            }

            current.Use();
            if (!near)
            {
                // The row cannot leave its list: let go out here, it stays where it was.
                RowDragSession.HideGap();
                return;
            }

            reorder.Gap = InsertionIndex(info, mouse.y);
            ShowReorder(list, current.control);
        }

        /// <summary>The gap and the cursor of the reorder, with Control held or not.</summary>
        private static void ShowReorder(QuetzProperty list, bool control)
        {
            DraggedRow row = reorder.Row;
            reorder.Copies = control && reorder.Moved && row != null && RowTransfer.Landing(row, list, true) == RowLanding.Copy;
            RowDragSession.ShowGap(list, RowTransfer.GapFor(row, list, reorder.Gap, reorder.Copies));
            list.Tree.RequestRepaint();
        }

        /// <summary>
        /// Whether the mouse of a reorder is in the list's block or so little outside that it still means this list. To the left of a list in another
        /// list's row are that row's handles.
        /// </summary>
        private static bool IsNear(QuetzProperty list, Rect block, Vector2 mouse)
        {
            float x = DragScroll.Hovered == null ? block.x : block.x + DragScroll.Mouse.x - mouse.x;
            float left = x < ReturnDistance && !list.IsInRow() ? ReturnDistance : KeepDistance;
            return new Rect(block.x - left, block.y - KeepDistance, block.width + left + KeepDistance, block.height + 2f * KeepDistance).Contains(mouse);
        }

        private static bool InnerListTakes(DraggedRow row, bool copy)
        {
            foreach (QuetzProperty list in inner)
            {
                if (RowTransfer.Landing(row, list, copy) != RowLanding.None)
                {
                    return true;
                }
            }

            return false;
        }

        private static void FinishReorder(QuetzProperty list, ListInfo info, bool copy)
        {
            Reorder done = reorder;
            bool shown = info.DropIndex >= 0;
            EndReorder();
            if (!shown)
            {
                return;
            }

            if (copy && done.Moved && done.Row != null && RowTransfer.Landing(done.Row, list, true) == RowLanding.Copy)
            {
                RowTransfer.Request(done.Row, list, done.Gap, true);
                return;
            }

            // The gap index counts the dragged row itself: removing it first shifts a later gap one up.
            int to = done.Gap > done.Index ? done.Gap - 1 : done.Gap;
            if (to != done.Index)
            {
                ListOperations.Request(list, new ListOp(ListOpKind.Move, done.Index, to));
            }
        }

        /// <summary>No reorder and no gap; the hot control is released unless another control took it.</summary>
        private static void EndReorder()
        {
            if (GUIUtility.hotControl == reorder.Control)
            {
                GUIUtility.hotControl = 0;
            }

            reorder = null;
            inner.Clear();
            DragScroll.Unfollow();
            RowDragSession.HideGap();
        }

        /// <summary>A dragged row over the list: the list takes it, or leaves the event as it is to the list around it.</summary>
        private static void HandleRow(QuetzProperty list, ListInfo info, Event current, DraggedRow row)
        {
            if (list.Tree == row.Tree && string.Equals(list.SerializedProperty?.propertyPath, row.ListPath, StringComparison.Ordinal))
            {
                RowDragSession.NoteSource(current.mousePosition);
            }

            if (!info.BlockRect.Contains(current.mousePosition))
            {
                RowDragSession.HideGap(list);
                return;
            }

            bool drop = current.type == EventType.DragPerform;
            RowLanding landing = RowTransfer.Landing(row, list, current.control);

            // A drop whose inspector closed since the last DragUpdated is still requested: the request says why nothing is written.
            if (landing == RowLanding.None && (!drop || row.IsAlive))
            {
                RowDragSession.HideGap(list);
                NoteRefusal(list, info.BlockRect);
                return;
            }

            TakeRow(list, info, row, landing, current.mousePosition.y, current.control, drop);
            current.Use();
        }

        /// <summary>The list takes the row at a vertical position: the cursor and the gap, or the drop.</summary>
        private static void TakeRow(QuetzProperty list, ListInfo info, DraggedRow row, RowLanding landing, float y, bool copy, bool drop)
        {
            // Over the header of the row's own open list the mouse is above its first row, as in the reorder.
            bool rows = info.RowCount > 0 && list.State.Expanded;
            int at = rows && row.IsRowOf(list) ? InsertionIndex(info, y) : DropIndexAt(list, info, y);
            at = RowTransfer.GapFor(row, list, at, copy);
            DragAndDrop.visualMode = landing == RowLanding.Copy ? DragAndDropVisualMode.Copy : DragAndDropVisualMode.Move;
            if (drop)
            {
                DragAndDrop.AcceptDrag();
                RowDragSession.End();
                RowTransfer.Request(row, list, at, copy);
                return;
            }

            DragScroll.Watch();
            RowDragSession.ShowGap(list, at < 0 ? ListInfo.EndGap : at);
        }

        private static void HandleObjects(QuetzProperty list, ListInfo info, Event current)
        {
            Vector2 mouse = current.mousePosition;
            if (!info.BlockRect.Contains(mouse) || DragAndDrop.objectReferences.Length == 0)
            {
                RowDragSession.HideGap(list);
                return;
            }

            if (!Accepts(list, info))
            {
                DragAndDrop.visualMode = DragAndDropVisualMode.Rejected;
                current.Use();
                return;
            }

            int at = DropIndexAt(list, info, mouse.y);
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            if (current.type == EventType.DragPerform)
            {
                DragAndDrop.AcceptDrag();
                RowDragSession.End();
                ListOperations.Request(list, new ListOp(ListOpKind.Drop, at, objects: accepted.ToArray()));
            }
            else
            {
                DragScroll.Watch();
                RowDragSession.ShowGap(list, at);
            }

            current.Use();
        }

        /// <summary>Where a drop at a vertical position lands: a gap between the rows, or -1 (the end) over the header, a closed or an empty list (D3).</summary>
        private static int DropIndexAt(QuetzProperty list, ListInfo info, float y)
        {
            return y < info.HeaderRect.yMax || info.RowCount == 0 || !list.State.Expanded ? -1 : InsertionIndex(info, y);
        }

        /// <summary>
        /// Whether a drop can land on the list: editable, not filtering, not project-owned, and some dragged object fits an element (a scene object
        /// only where the element's own field takes one).
        /// </summary>
        private static bool Accepts(QuetzProperty list, ListInfo info)
        {
            accepted.Clear();
            PropertyState state = list.State;
            if (!state.Editable || !state.OwnEnabled || info.Filtering || MenuItems.IsProjectOwned(list) || !GUI.enabled)
            {
                return false;
            }

            Type elementType = info.ElementType;
            if (elementType != null && !typeof(Object).IsAssignableFrom(elementType))
            {
                return false;
            }

            bool sceneObjects = ListWriter.AllowsSceneObjects(list);
            foreach (Object dragged in DragAndDrop.objectReferences)
            {
                Object fit = ListWriter.Accept(dragged, elementType, sceneObjects);
                if (fit != null)
                {
                    accepted.Add(fit);
                }
            }

            return accepted.Count > 0;
        }

        /// <summary>The gap a vertical position falls in: before a row in its upper half, after it in its lower half (element indices).</summary>
        private static int InsertionIndex(ListInfo info, float y)
        {
            int rows = Math.Min(info.RowCount, info.RowRects.Length);
            if (rows == 0)
            {
                return 0;
            }

            for (int r = 0; r < rows; r++)
            {
                Rect rect = info.RowRects[r];
                if (y < rect.y + rect.height * 0.5f)
                {
                    return info.Rows[r];
                }
            }

            return info.Rows[rows - 1] + 1;
        }

        private static void PaintGap(QuetzProperty list, ListInfo info)
        {
            int rows = Math.Min(info.RowCount, info.RowRects.Length);
            if (info.DropIndex == ListInfo.EndGap)
            {
                // The end may be on another page or in a closed list: a frame around the header says that this list takes the row.
                PaintFrame(info.HeaderRect);
                rows = list.State.Expanded && rows > 0 && info.Rows[rows - 1] == ListHeader.SharedRows(list) - 1 ? rows : 0;
            }

            if (rows == 0)
            {
                return;
            }

            float y = info.RowRects[rows - 1].yMax;
            float x = info.RowRects[0].x;
            float width = info.RowRects[0].width;
            for (int r = 0; r < rows; r++)
            {
                if (info.Rows[r] == info.DropIndex)
                {
                    y = info.RowRects[r].y;
                    break;
                }
            }

            EditorGUI.DrawRect(new Rect(x, y - GapThickness * 0.5f, width, GapThickness), gapColor);
        }

        private static void PaintFrame(Rect rect)
        {
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, GapThickness), gapColor);
            EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - GapThickness, rect.width, GapThickness), gapColor);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, GapThickness, rect.height), gapColor);
            EditorGUI.DrawRect(new Rect(rect.xMax - GapThickness, rect.y, GapThickness, rect.height), gapColor);
        }
    }
}