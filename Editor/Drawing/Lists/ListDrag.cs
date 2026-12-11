using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Values.Lists;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Drawing.Lists
{
    /// <summary>
    /// Drags on a list (Decisions.md, Q30, D3, D19, K28). Reordering: a mouse down on a row's handle takes the hot control, the insertion gap
    /// follows the mouse (before a row in its upper half, after it in its lower half) and the mouse up moves the element there through
    /// ListOperations (a change of the list's children, K9). Objects dragged in (Project assets, scene objects): over a row's left part the gap
    /// opens and the drop inserts there; over the header the drop appends at the end, collapsed or not (D3); a row's own object field takes a
    /// drop onto it itself (it replaces the element). Objects the element type does not take are refused (a GameObject gives its component),
    /// so are scene objects where the element's own field refuses them (on an asset, or under AssetsOnly), and so are drops onto a list that is
    /// not editable, is filtering, or whose structure belongs to the project (K28). A gap another control or list took the drag from is not
    /// painted. Rows are never dragged between lists: the reorder drag lives on the hot control, not on DragAndDrop (D19).
    /// </summary>
    internal static class ListDrag
    {
        private const float GapThickness = 2f;

        private static readonly List<Object> accepted = new List<Object>();
        private static readonly Color gapColor = new Color(0.24f, 0.49f, 0.91f, 1f);

        /// <summary>A mouse down on a row's handle starts a reorder drag of that row.</summary>
        public static void HandleMouseDown(QuetzProperty list, int index, Rect handle, int controlId)
        {
            Event current = Event.current;
            if (current.GetTypeForControl(controlId) != EventType.MouseDown || current.button != 0 || !handle.Contains(current.mousePosition))
            {
                return;
            }

            GUIUtility.hotControl = controlId;
            GUIUtility.keyboardControl = 0;
            list.Tree.ListUi.BeginDrag(list.Path, index);
            list.List.DropIndex = index;
            current.Use();
        }

        /// <summary>After the rows: the reorder drag in progress, objects dragged over the list, and the insertion gap on Repaint.</summary>
        public static void Handle(QuetzProperty list)
        {
            Event current = Event.current;
            ListInfo info = list.List;
            ListUiState ui = list.Tree.ListUi;
            bool reordering = string.Equals(ui.DragPath, list.Path, StringComparison.Ordinal) && ui.DragIndex >= 0;
            switch (current.type)
            {
                case EventType.MouseDrag:
                    if (reordering && GUIUtility.hotControl != 0)
                    {
                        info.DropIndex = InsertionIndex(info, current.mousePosition.y);
                        current.Use();
                        list.Tree.RequestRepaint();
                    }

                    return;
                case EventType.MouseUp:
                    if (reordering)
                    {
                        FinishReorder(list, info, ui);
                        current.Use();
                    }

                    return;
                case EventType.DragUpdated:
                case EventType.DragPerform:
                    HandleObjects(list, info, current);
                    return;
                case EventType.DragExited:
                    if (!reordering && info.DropIndex >= 0)
                    {
                        info.DropIndex = -1;
                        list.Tree.RequestRepaint();
                    }

                    return;
                case EventType.Used:
                    // While objects are dragged, only drag events reach a list used: another list or a row's own object field took this one,
                    // so the drop will not land in this list's gap.
                    if (info.DropIndex >= 0 && string.IsNullOrEmpty(ui.DragPath))
                    {
                        info.DropIndex = -1;
                        list.Tree.RequestRepaint();
                    }

                    return;
                case EventType.Repaint:
                    if (info.DropIndex >= 0 && (reordering || DragAndDrop.objectReferences.Length > 0))
                    {
                        PaintGap(info);
                    }

                    return;
            }
        }

        private static void FinishReorder(QuetzProperty list, ListInfo info, ListUiState ui)
        {
            int from = ui.DragIndex;
            int at = info.DropIndex;
            ui.EndDrag();
            info.DropIndex = -1;
            if (GUIUtility.hotControl != 0)
            {
                GUIUtility.hotControl = 0;
            }

            if (at < 0)
            {
                return;
            }

            // The gap index counts the dragged row itself: removing it first shifts a later gap one up.
            int to = at > from ? at - 1 : at;
            if (to != from)
            {
                ListOperations.Request(list, new ListOp(ListOpKind.Move, from, to));
            }
        }

        private static void HandleObjects(QuetzProperty list, ListInfo info, Event current)
        {
            Vector2 mouse = current.mousePosition;
            if (!info.BlockRect.Contains(mouse) || DragAndDrop.objectReferences.Length == 0)
            {
                if (info.DropIndex >= 0 && string.IsNullOrEmpty(list.Tree.ListUi.DragPath))
                {
                    info.DropIndex = -1;
                    list.Tree.RequestRepaint();
                }

                return;
            }

            if (!Accepts(list, info))
            {
                DragAndDrop.visualMode = DragAndDropVisualMode.Rejected;
                current.Use();
                return;
            }

            bool overHeader = mouse.y < info.HeaderRect.yMax || info.RowCount == 0 || !list.State.Expanded;
            int at = overHeader ? -1 : InsertionIndex(info, mouse.y);
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            if (current.type == EventType.DragPerform)
            {
                DragAndDrop.AcceptDrag();
                info.DropIndex = -1;
                ListOperations.Request(list, new ListOp(ListOpKind.Drop, at, objects: accepted.ToArray()));
            }
            else if (info.DropIndex != (overHeader ? -1 : at))
            {
                info.DropIndex = overHeader ? -1 : at;
                list.Tree.RequestRepaint();
            }

            current.Use();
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

        private static void PaintGap(ListInfo info)
        {
            int rows = Math.Min(info.RowCount, info.RowRects.Length);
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
    }
}