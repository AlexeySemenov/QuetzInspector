using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Drawing.Lists
{
    /// <summary>
    /// Watches the drag events of every editor window while a row, or objects over a list, are dragged (Decisions.md, K38). IMGUI gives a drag
    /// event only to the container under the mouse, so a list cannot see that the mouse went to another component: the gap it left there is taken
    /// away here, before the event reaches its target. A row's event that nothing used comes back here last, for the row's own list
    /// (ListDrag.HandleUnused); so does one that a foldout or a component's title bar used, since neither takes a row. A dragged row near the top
    /// or bottom edge of a ScrollView scrolls it; Unity does that only for dragged objects. Nothing tells the end of a drag that was cancelled
    /// outside every window: a press, or the mouse moving with no button down and no drag event for a while, ends it. The callbacks are removed
    /// at the end of the drag, those of closed windows too.
    /// </summary>
    internal static class DragScroll
    {
        private const float EdgeHeight = 24f;
        private const float SlowestSpeed = 200f;
        private const float FastestSpeed = 600f;
        private const float SmallestStep = 0.01f;
        private const double LongestStep = 0.1;
        private const double QuietTime = 1.0;

        private static readonly List<VisualElement> roots = new List<VisualElement>();
        private static readonly DragAndDrop.InspectorDropHandler onTitleBar = OnTitleBar;
        private static double lastDragTime;

        private static VisualElement followed;

        /// <summary>No list under the mouse took or refused the last DragUpdated, and the row's own list took it.</summary>
        public static bool Returns { get; private set; }

        /// <summary>The element the current event goes to, a drag event or a move of a reorder's mouse; null before the first one that was watched.</summary>
        public static VisualElement Hovered { get; private set; }

        /// <summary>Where the mouse is in the panel of <see cref="Hovered"/>.</summary>
        public static Vector2 Mouse { get; private set; }

        /// <summary>Watches every open window until <see cref="Stop"/>; again for windows opened since, when no drag event came for a while.</summary>
        public static void Watch()
        {
            double now = EditorApplication.timeSinceStartup;
            if (roots.Count > 0 && now - lastDragTime < QuietTime)
            {
                return;
            }

            Stop();
            lastDragTime = now;
            foreach (EditorWindow window in Resources.FindObjectsOfTypeAll<EditorWindow>())
            {
                // The panel's root, not the window's: OnGUI windows draw beside their own root, and docked windows share one panel.
                VisualElement root = window.rootVisualElement?.panel?.visualTree;
                if (root == null || roots.Contains(root))
                {
                    continue;
                }

                roots.Add(root);
                root.RegisterCallback<DragUpdatedEvent>(OnDragUpdated, TrickleDown.TrickleDown);
                root.RegisterCallback<DragPerformEvent>(OnDragPerform, TrickleDown.TrickleDown);
                root.RegisterCallback<PointerDownEvent>(OnPointerDown, TrickleDown.TrickleDown);
                root.RegisterCallback<PointerMoveEvent>(OnPointerMove, TrickleDown.TrickleDown);
                root.RegisterCallback<DragUpdatedEvent>(OnDragUpdatedUnused);
                root.RegisterCallback<DragPerformEvent>(OnDragPerformUnused);
            }

#if UNITY_6000_3_OR_NEWER
            DragAndDrop.AddDropHandlerV2(onTitleBar);
#else
            DragAndDrop.AddDropHandler(onTitleBar);
#endif
        }

        public static void Stop()
        {
            Hovered = null;
            Returns = false;
#if UNITY_6000_3_OR_NEWER
            DragAndDrop.RemoveDropHandlerV2(onTitleBar);
#else
            DragAndDrop.RemoveDropHandler(onTitleBar);
#endif
            foreach (VisualElement root in roots)
            {
                root.UnregisterCallback<DragUpdatedEvent>(OnDragUpdated, TrickleDown.TrickleDown);
                root.UnregisterCallback<DragPerformEvent>(OnDragPerform, TrickleDown.TrickleDown);
                root.UnregisterCallback<PointerDownEvent>(OnPointerDown, TrickleDown.TrickleDown);
                root.UnregisterCallback<PointerMoveEvent>(OnPointerMove, TrickleDown.TrickleDown);
                root.UnregisterCallback<DragUpdatedEvent>(OnDragUpdatedUnused);
                root.UnregisterCallback<DragPerformEvent>(OnDragPerformUnused);
            }

            roots.Clear();
        }

        /// <summary>
        /// Follows the mouse of a reorder, called in each of its Repaint and MouseDrag events: its moves go only to the element that captured the mouse,
        /// the IMGUI container of its inspector, which is found in the first of them and watched from the next one on.
        /// </summary>
        public static void Follow()
        {
            if (followed != null)
            {
                return;
            }

            foreach (EditorWindow window in Resources.FindObjectsOfTypeAll<EditorWindow>())
            {
                followed = window.rootVisualElement?.panel?.GetCapturingElement(PointerId.mousePointerId) as VisualElement;
                if (followed != null)
                {
                    followed.RegisterCallback<PointerMoveEvent>(OnFollowed, TrickleDown.TrickleDown);
                    return;
                }
            }
        }

        public static void Unfollow()
        {
            followed?.UnregisterCallback<PointerMoveEvent>(OnFollowed, TrickleDown.TrickleDown);
            followed = null;
            Hovered = null;
        }

        /// <summary>
        /// Whether the mouse of a reorder left its window or the visible part of its ScrollView, or went to an edge that view can scroll past: the
        /// reorder then goes over to the drag, which scrolls and reaches other windows. <paramref name="moved"/> is its way down since the press: a
        /// row picked up at an edge does not scroll the view while the mouse goes away from that edge. How far the mouse may be left of the window
        /// is ListDrag's to say: the handles are at that side.
        /// </summary>
        public static bool LeavesView(float moved)
        {
            if (Hovered?.panel == null)
            {
                return false;
            }

            Rect window = Hovered.panel.visualTree.worldBound;
            if (Mouse.y < window.yMin || Mouse.y > window.yMax || Mouse.x > window.xMax)
            {
                return true;
            }

            for (ScrollView view = Hovered.GetFirstAncestorOfType<ScrollView>(); view != null; view = view.GetFirstAncestorOfType<ScrollView>())
            {
                Rect bounds = view.contentViewport.worldBound;
                if (Mouse.y < bounds.yMin || Mouse.y > bounds.yMax || Edge(view, Mouse.y) * moved > 0f)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// After a tree was drawn in a DragUpdated: a foldout in it that used the event sets no cursor, as a list or a field that takes the drag does. For
        /// a row that is the same as nothing there.
        /// </summary>
        public static void HandleUsed()
        {
            if (Event.current.type == EventType.Used && DragAndDrop.visualMode == DragAndDropVisualMode.None)
            {
                Returns = ListDrag.HandleUnused(Hovered, Mouse, Event.current.control, false);
            }
        }

        private static void OnFollowed(PointerMoveEvent evt)
        {
            Hovered = followed;
            Mouse = evt.position;
        }

        private static void OnDragUpdated(DragUpdatedEvent evt)
        {
            double now = EditorApplication.timeSinceStartup;
            float elapsed = (float)System.Math.Min(now - lastDragTime, LongestStep);
            lastDragTime = now;
            Hovered = evt.target as VisualElement;
            Mouse = evt.mousePosition;
            if (Returns)
            {
                // The list that shows the gap is drawn in another element than the one the gap was shown over.
                RowDragSession.HideGap();
            }

            Returns = false;
            RowDragSession.Refused = false;
            RowDragSession.HideGapOutside(Hovered);
            if (RowDragSession.Row != null)
            {
                Scroll(elapsed);
            }
        }

        /// <summary>
        /// The drop: the list under the mouse still takes a row from the session, after this. One that goes back to the row's own list is done here, as
        /// its cursor promised: below the last component the Inspector uses the drop itself.
        /// </summary>
        private static void OnDragPerform(DragPerformEvent evt)
        {
            RowDragSession.HideGap();
            if (RowDragSession.Row == null)
            {
                Stop();
            }
            else if (Returns && ListDrag.HandleUnused(evt.target as VisualElement, evt.mousePosition, evt.ctrlKey, true))
            {
                evt.StopPropagation();
            }
        }

        /// <summary>No list, field or window used the event.</summary>
        private static void OnDragUpdatedUnused(DragUpdatedEvent evt)
        {
            Returns = ListDrag.HandleUnused(evt.target as VisualElement, evt.mousePosition, evt.ctrlKey, false);
            if (Returns)
            {
                evt.StopPropagation();
            }
        }

        /// <summary>
        /// A component's title bar uses every drag event, so none comes back from it, and asks here for the cursor. The drop itself was done before the
        /// title bar got it (<see cref="OnDragPerform"/>).
        /// </summary>
        private static DragAndDropVisualMode OnTitleBar(Object[] targets, bool perform)
        {
            Returns = !perform && ListDrag.HandleUnused(Hovered, Mouse, Event.current.control, false);
            return Returns ? DragAndDrop.visualMode : DragAndDropVisualMode.None;
        }

        private static void OnDragPerformUnused(DragPerformEvent evt)
        {
            RowDragSession.End();
        }

        private static void OnPointerDown(PointerDownEvent evt)
        {
            RowDragSession.End();
        }

        private static void OnPointerMove(PointerMoveEvent evt)
        {
            if (evt.pressedButtons == 0 && EditorApplication.timeSinceStartup - lastDragTime > QuietTime)
            {
                RowDragSession.End();
            }
        }

        /// <summary>Scrolls the innermost view around <see cref="Hovered"/> that has the mouse near an edge and can move that way.</summary>
        private static void Scroll(float elapsed)
        {
            ScrollView view = Hovered as ScrollView ?? Hovered?.GetFirstAncestorOfType<ScrollView>();
            while (view != null)
            {
                float edge = Edge(view, Mouse.y);
                if (!Mathf.Approximately(edge, 0f))
                {
                    Scroller scroller = view.verticalScroller;
                    float step = Mathf.Lerp(SlowestSpeed, FastestSpeed, Mathf.Abs(edge)) * elapsed * Mathf.Sign(edge);
                    scroller.value = Mathf.Clamp(scroller.value + step, scroller.lowValue, scroller.highValue);
                    return;
                }

                view = view.GetFirstAncestorOfType<ScrollView>();
            }
        }

        /// <summary>How deep <paramref name="mouse"/> is in the top (down to -1) or bottom (up to 1) edge of the view; 0 outside them, or when it cannot move that way.</summary>
        private static float Edge(ScrollView view, float mouse)
        {
            Rect bounds = view.contentViewport.worldBound;
            Scroller scroller = view.verticalScroller;
            float above = bounds.yMin + EdgeHeight - mouse;
            float below = mouse - bounds.yMax + EdgeHeight;
            if (above >= below)
            {
                return scroller.value > scroller.lowValue + SmallestStep ? -Mathf.Clamp01(above / EdgeHeight) : 0f;
            }

            return scroller.value < scroller.highValue - SmallestStep ? Mathf.Clamp01(below / EdgeHeight) : 0f;
        }
    }
}