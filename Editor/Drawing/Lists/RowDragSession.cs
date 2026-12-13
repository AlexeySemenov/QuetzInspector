using System;
using System.Linq;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Values.Lists;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace PD.QuetzInspector.Editor.Drawing.Lists
{
    /// <summary>
    /// The drag of a row that left its list (Decisions.md, K38), and the one insertion gap of every tree and window. The row travels as generic
    /// data of Unity's drag, with no paths and no objects, so nothing else in the editor takes it. Generic data outlives its drag: the row is
    /// taken out of it when the drag ends, and a drag that carries objects or paths is never a row's. Unity's public API cannot empty
    /// DragAndDrop.paths, so the paths an earlier drag left there when the row's began do not count. The gap belongs to the list that took the
    /// last drag event: another list, an element that holds no such list, the drop and the end of the drag take it away and repaint its tree.
    /// A drag event no list took goes back to the row's own list when it is close to it (ListDrag.HandleUnused), so the session knows where
    /// that list was drawn when the row left it.
    /// </summary>
    internal static class RowDragSession
    {
        private const string Title = "Move Element";
        private const string DataKey = "PD.QuetzInspector.DraggedRow";

        /// <summary>Starts Unity's drag. A started drag waits for a real mouse, so a scripted check replaces this.</summary>
        internal static Action<string> StartNative = DragAndDrop.StartDrag;

        private static string[] leftPaths = Array.Empty<string>();
        private static QuetzProperty gapList;
        private static VisualElement gapElement;
        private static VisualElement sourceElement;
        private static Vector2 sourceOffset;

        /// <summary>The row Unity's drag carries; null while no row is dragged.</summary>
        public static DraggedRow Row
        {
            get
            {
                DraggedRow row = DragAndDrop.GetGenericData(DataKey) as DraggedRow;
                return row != null && DragAndDrop.objectReferences.Length == 0 && Paths().SequenceEqual(leftPaths) ? row : null;
            }
        }

        /// <summary>A list under the mouse refused the row in the drag event that is handled now: the row's own list does not take it back then.</summary>
        public static bool Refused { get; set; }

        /// <summary>
        /// Notes where the row's list is drawn, in an event it gets: <paramref name="mouse"/> is the event's, in the list's own coordinates. Unknown in
        /// a first move of a reorder that came before any repaint: nothing watched yet.
        /// </summary>
        public static void NoteSource(Vector2 mouse)
        {
            sourceElement = DragScroll.Hovered;
            sourceOffset = sourceElement == null ? Vector2.zero : DragScroll.Mouse - sourceElement.worldBound.position - mouse;
        }

        /// <summary>Hands <paramref name="row"/> to Unity's drag; only in a MouseDown or MouseDrag event that is not used yet, with the hot control free.</summary>
        public static void Start(DraggedRow row)
        {
            HideGap();
            DragScroll.Stop();
            DragAndDrop.PrepareStartDrag();
            leftPaths = Paths();
            DragAndDrop.SetGenericData(DataKey, row);
            DragScroll.Watch();
            StartNative(Title);
        }

        /// <summary>The drag is over, dropped or not: no row, no gap, nothing watched.</summary>
        public static void End()
        {
            if (DragAndDrop.GetGenericData(DataKey) != null)
            {
                DragAndDrop.SetGenericData(DataKey, null);
            }

            HideGap();
            DragScroll.Stop();
            sourceElement = null;
        }

        /// <summary>
        /// A point of the panel of <paramref name="element"/> as the row's own list sees it; false when that list is drawn in another window, or
        /// the element it was drawn in is gone.
        /// </summary>
        public static bool TryToSource(VisualElement element, Vector2 panelPoint, out Vector2 point)
        {
            bool here = sourceElement?.panel != null && sourceElement.panel == element?.panel;
            point = here ? panelPoint - sourceElement.worldBound.position - sourceOffset : default;
            return here;
        }

        /// <summary>
        /// <paramref name="list"/> took the event: its gap is at <paramref name="index"/> (ListInfo.EndGap: at its end; -1: it shows none), and no other
        /// list shows one.
        /// </summary>
        public static void ShowGap(QuetzProperty list, int index)
        {
            if (gapList != list)
            {
                HideGap();
            }

            gapList = index >= 0 ? list : null;
            gapElement = DragScroll.Hovered;
            SetIndex(list, index);
        }

        /// <summary>Takes the gap away when <paramref name="list"/> shows it.</summary>
        public static void HideGap(QuetzProperty list)
        {
            if (gapList == list)
            {
                HideGap();
            }
        }

        /// <summary>
        /// A drag event goes to <paramref name="element"/>: the lists drawn in another element do not see it, so a gap there would stay behind.
        /// </summary>
        public static void HideGapOutside(VisualElement element)
        {
            if (gapElement != element)
            {
                HideGap();
            }
        }

        public static void HideGap()
        {
            QuetzProperty list = gapList;
            gapList = null;
            gapElement = null;
            if (list != null)
            {
                SetIndex(list, -1);
            }
        }

        private static string[] Paths()
        {
            return DragAndDrop.paths ?? Array.Empty<string>();
        }

        private static void SetIndex(QuetzProperty list, int index)
        {
            if (list.List.DropIndex != index)
            {
                list.List.DropIndex = index;
                list.Tree.RequestRepaint();
            }
        }
    }
}