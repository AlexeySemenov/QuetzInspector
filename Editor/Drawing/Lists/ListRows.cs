using System.Collections.Generic;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Values.Lists;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Lists
{
    /// <summary>What every row of one list draw shares, decided once per draw.</summary>
    internal readonly struct RowsLayout
    {
        /// <summary>The space left of the element: 15 px per indent level, then the handle cell (25) or its stub (7).</summary>
        public readonly float Lead;

        /// <summary>The space right of the element: the remove cell (20) or its stub (4).</summary>
        public readonly float Trail;

        /// <summary>The indent inset of the rows' chrome (15 px per indent level).</summary>
        public readonly float Inset;

        /// <summary>The handle cell is there (DraggableItems on an editable list; kept under a false EnableIf).</summary>
        public readonly bool HasHandle;

        /// <summary>The handles can start a drag this frame: not while filtering or while the lengths differ (Q32, Q34).</summary>
        public readonly bool Draggable;

        /// <summary>The remove cell is there (an editable list that does not hide it; kept under a false EnableIf).</summary>
        public readonly bool HasRemove;

        /// <summary>The label width of the element content, so labelled values line up with the list's own value column (Q16).</summary>
        public readonly float LabelWidth;

        /// <summary>Target 0's owner of the list, for the element callbacks; null without callbacks.</summary>
        public readonly object Owner;

        public RowsLayout(float lead, float trail, float inset, bool hasHandle, bool draggable, bool hasRemove, float labelWidth, object owner)
        {
            Lead = lead;
            Trail = trail;
            Inset = inset;
            HasHandle = hasHandle;
            Draggable = draggable;
            HasRemove = hasRemove;
            LabelWidth = labelWidth;
            Owner = owner;
        }
    }

    /// <summary>
    /// A list's rows (Decisions.md, L20, L21, L22). Each row is one horizontal group, laid out the same on every event: a zero-width lead cell
    /// whose right margin is the indent and the handle cell, the element block drawn by PropertyDrawing (with the project's
    /// OnBeginListElementGUI and OnEndListElementGUI around it), and a zero-width trail cell whose left margin is the remove cell. GUILayout
    /// spaces neighbours by the larger of their facing margins, so the element block starts exactly at the lead and ends at the trail whatever
    /// its own margins (they are smaller), and the element is 3 px below the row's top and above its bottom (the row's padding), in a row at
    /// least 25 px high: a slot of max(h, 19) + 6. Elements draw at indent 0 with the label width shrunk by the lead. The handle and the remove
    /// button are painted in their cells; the rows are striped by ListDefaults' zebra or the project's ElementColor. The commands Duplicate,
    /// Delete, SoftDelete, Copy and Paste aimed at a row do nothing (Q15, RowCommands). A length conflict ends the rows with a dashed row.
    /// </summary>
    internal static class ListRows
    {
        public const float HandleWidth = 25f;
        public const float NoHandleWidth = 7f;
        public const float RemoveWidth = 20f;
        public const float NoRemoveWidth = 4f;
        public const float IndentWidth = 15f;

        /// <summary>The lead cell's height: a row is never lower than 19 px plus its 6 px of padding.</summary>
        private const float MinElementHeight = 19f;

        private const float RowPadding = 3f;
        private const float ButtonWidth = 16f;

#if UNITY_6000_0_OR_NEWER
        private const float ConflictRowHeight = 19f;
#else
        private const float ConflictRowHeight = 18f;
#endif

        private static readonly GUIStyle rowStyle = new GUIStyle { margin = new RectOffset(0, 0, 0, 0), padding = new RectOffset(0, 0, (int)RowPadding, (int)RowPadding), stretchWidth = true };
        private static readonly Dictionary<int, GUIStyle> leadStyles = new Dictionary<int, GUIStyle>();
        private static readonly Dictionary<int, GUIStyle> trailStyles = new Dictionary<int, GUIStyle>();
        private static readonly GUIContent handleContent = new GUIContent("\u2261");
        private static readonly GUIContent removeContent = new GUIContent("\u00D7");
        private static readonly GUIContent conflictContent = new GUIContent("------");
        private static readonly int handleHint = "QuetzListHandle".GetHashCode();

        private static GUIStyle handleStyle;
        private static GUIStyle removeStyle;
        private static GUIStyle conflictStyle;
        private static bool stylesProSkin;

        /// <summary>The layout every row of <paramref name="list"/> shares in this draw, at the current indent level and label width.</summary>
        public static RowsLayout Layout(QuetzProperty list, int indentLevel)
        {
            ListInfo info = list.List;
            ListSettings settings = info.Settings;
            PropertyState state = list.State;
            bool hasHandle = settings.DraggableItems && !settings.IsTable && state.Editable;
            bool hasRemove = (settings.IsTable || !settings.HideRemoveButton) && state.Editable;
            float inset = indentLevel * IndentWidth;
            float lead = inset + (hasHandle ? HandleWidth : NoHandleWidth);
            float trail = hasRemove ? RemoveWidth : NoRemoveWidth;
            bool draggable = hasHandle && state.OwnEnabled && !info.Filtering && !state.IsMixed;
            float labelWidth = Mathf.Max(1f, EditorGUIUtility.labelWidth - lead);
            object owner = null;
            if (!string.IsNullOrEmpty(settings.OnBeginListElementGUI) || !string.IsNullOrEmpty(settings.OnEndListElementGUI))
            {
                PropertyPathWalker.TryGetParent(list, 0, out owner);
            }

            return new RowsLayout(lead, trail, inset, hasHandle, draggable, hasRemove, labelWidth, owner);
        }

        /// <summary>Draws row <paramref name="row"/> of the frame's rows (element <c>info.Rows[row]</c>).</summary>
        public static void Draw(QuetzProperty list, int row, in RowsLayout layout, DrawContext context)
        {
            ListInfo info = list.List;
            ListSettings settings = info.Settings;
            int index = info.Rows[row];
            QuetzProperty element = list.Children[index];
            EventType eventType = Event.current.type;
            using (HorizontalBlock block = HorizontalBlock.Begin(rowStyle))
            {
                Rect rect = block.Rect;
                if (eventType == EventType.Repaint)
                {
                    PaintRow(info, row, index, rect, layout.Inset);
                    if (row < info.RowRects.Length)
                    {
                        info.RowRects[row] = rect;
                    }
                }

                // Q15: before any property scope of the element can act on a row command; the bounds are the previous event's.
                int bounds = row * 2;
                bool stored = bounds + 1 < info.RowControls.Length;
                RowCommands.Before(stored ? info.RowControls[bounds] : 0, stored ? info.RowControls[bounds + 1] : 0);
                GUILayoutUtility.GetRect(0f, 0f, MinElementHeight, MinElementHeight, LeadStyle(layout.Lead));
                ListFunctions.RunElementCallback(layout.Owner, settings.OnBeginListElementGUI, index);
                int firstControl = GUIUtility.GetControlID(FocusType.Passive);
                EventType beforeElement = Event.current.type;
                DrawElement(element, rect, layout, context);
                int lastControl = GUIUtility.GetControlID(FocusType.Passive);
                RowCommands.After(beforeElement, firstControl, lastControl);
                if (stored)
                {
                    info.RowControls[bounds] = firstControl;
                    info.RowControls[bounds + 1] = lastControl;
                }

                ListFunctions.RunElementCallback(layout.Owner, settings.OnEndListElementGUI, index);
                GUILayoutUtility.GetRect(0f, 0f, 0f, 0f, TrailStyle(layout.Trail));

                // On every event, Layout included, so the controls after the list get the same ids in every event.
                DrawButtons(list, index, rect, layout);
            }
        }

        /// <summary>The dashed row after the shared rows of lists whose lengths differ (Q34): 19 px, 18 on Unity 2022.3 (Decisions.md, L20, L29).</summary>
        public static void DrawConflictRow(float inset)
        {
            EnsureStyles();
            Rect rect = GUILayoutUtility.GetRect(0f, 100000f, ConflictRowHeight, ConflictRowHeight, QuetzStyles.FlushRow);
            if (Event.current.type == EventType.Repaint)
            {
                Rect text = new Rect(rect.x + inset + HandleWidth, rect.y, Mathf.Max(0f, rect.width - inset - HandleWidth), rect.height);
                conflictStyle.Draw(text, conflictContent, false, false, false, false);
            }
        }

        /// <summary>
        /// The element in the row's middle cell. A list in a HorizontalGroup column or a table cell is pinned to it as a whole, so there the
        /// element is pinned to its own cell; it would cover the handle and the remove button otherwise.
        /// </summary>
        private static void DrawElement(QuetzProperty element, Rect row, in RowsLayout layout, DrawContext context)
        {
            // A PreviewField, MultiLineProperty or TextArea element is recorded with "<List label> [i]" but drawn without it, as Odin does.
            PropertyState state = element.State;
            bool labelOnly = !state.LabelHidden && ListLabels.RecordsLabelOnly(element);
            if (labelOnly)
            {
                state.LabelHidden = true;
            }

            try
            {
                using (QuetzLayout.OverrideScope.InnerPinIfPinned(row, layout.Lead, layout.Trail))
                using (HeldIndentScope.Clear())
                using (IndentScope.Set(0))
                using (new LabelWidthScope(layout.LabelWidth))
                {
                    PropertyDrawing.Draw(element, context);
                }
            }
            finally
            {
                if (labelOnly)
                {
                    state.LabelHidden = false;
                }
            }
        }

        /// <summary>The handle and the remove button in the row's cells; a remove request goes through ListOperations.</summary>
        private static void DrawButtons(QuetzProperty list, int index, Rect rect, in RowsLayout layout)
        {
            EnsureStyles();
            float middle = rect.y + rect.height * 0.5f;
            if (layout.HasHandle)
            {
                Rect handle = new Rect(rect.x + layout.Inset, rect.y, HandleWidth, rect.height);
                int id = GUIUtility.GetControlID(handleHint, FocusType.Passive, handle);
                if (Event.current.type == EventType.Repaint && layout.Draggable)
                {
                    handleStyle.Draw(new Rect(handle.x, middle - 9f, handle.width - 3f, 18f), handleContent, false, false, false, false);
                    EditorGUIUtility.AddCursorRect(handle, MouseCursor.Pan);
                }

                if (layout.Draggable && GUI.enabled)
                {
                    ListDrag.HandleMouseDown(list, index, handle, id);
                }
            }

            if (layout.HasRemove)
            {
                Rect remove = new Rect(rect.xMax - RemoveWidth + (RemoveWidth - ButtonWidth) * 0.5f, middle - 9f, ButtonWidth, 18f);
                if (GUI.Button(remove, removeContent, removeStyle))
                {
                    ListOperations.Request(list, new ListOp(ListOpKind.Remove, index));
                }
            }
        }

        /// <summary>Repaint: the row's stripe (or ElementColor, with its own alpha) from the indent inset to the right edge.</summary>
        private static void PaintRow(ListInfo info, int row, int index, Rect rect, float inset)
        {
            Rect stripe = new Rect(rect.x + inset, rect.y, Mathf.Max(0f, rect.width - inset), rect.height);
            if (info.HasRowColors && row < info.RowColors.Length)
            {
                EditorGUI.DrawRect(stripe, info.RowColors[row]);
                return;
            }

            EditorGUI.DrawRect(stripe, Zebra(index));
        }

        /// <summary>The zebra colour of element <paramref name="index"/>: the lighter shade on even rows (ListDefaults, Q12).</summary>
        public static Color Zebra(int index)
        {
            bool even = (index & 1) == 0;
            if (EditorGUIUtility.isProSkin)
            {
                return even ? ListDefaults.ZebraDarkSkinFirst : ListDefaults.ZebraDarkSkinSecond;
            }

            return even ? ListDefaults.ZebraLightSkinFirst : ListDefaults.ZebraLightSkinSecond;
        }

        /// <summary>Layout: each drawn row's ElementColor on target 0's owner of the list.</summary>
        public static void RefreshColors(QuetzProperty list)
        {
            ListInfo info = list.List;
            string name = info.Settings.ElementColor;
            info.HasRowColors = false;
            if (string.IsNullOrEmpty(name) || !PropertyPathWalker.TryGetParent(list, 0, out object owner) || owner == null)
            {
                return;
            }

            if (info.RowColors.Length < info.RowCount)
            {
                info.RowColors = new Color[info.Rows.Length];
            }

            for (int r = 0; r < info.RowCount; r++)
            {
                int index = info.Rows[r];
                if (!ListFunctions.TryElementColor(owner, name, index, Zebra(index), out Color color))
                {
                    return;
                }

                info.RowColors[r] = color;
            }

            info.HasRowColors = true;
        }

        /// <summary>The zero-width cell left of the element: its right margin is <paramref name="lead"/>.</summary>
        private static GUIStyle LeadStyle(float lead)
        {
            int key = Mathf.RoundToInt(lead);
            if (!leadStyles.TryGetValue(key, out GUIStyle style))
            {
                style = new GUIStyle { margin = new RectOffset(0, key, 0, 0), padding = new RectOffset(0, 0, 0, 0), stretchWidth = false };
                leadStyles.Add(key, style);
            }

            return style;
        }

        /// <summary>The zero-width cell right of the element: its left margin is <paramref name="trail"/>.</summary>
        private static GUIStyle TrailStyle(float trail)
        {
            int key = Mathf.RoundToInt(trail);
            if (!trailStyles.TryGetValue(key, out GUIStyle style))
            {
                style = new GUIStyle { margin = new RectOffset(key, 0, 0, 0), padding = new RectOffset(0, 0, 0, 0), stretchWidth = false };
                trailStyles.Add(key, style);
            }

            return style;
        }

        private static void EnsureStyles()
        {
            if (handleStyle != null && stylesProSkin == EditorGUIUtility.isProSkin)
            {
                return;
            }

            stylesProSkin = EditorGUIUtility.isProSkin;
            handleStyle = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleCenter, fontSize = 14, padding = new RectOffset(0, 0, 0, 0) };
            handleStyle.normal.textColor = EditorGUIUtility.isProSkin ? new Color(0.42f, 0.42f, 0.42f) : new Color(0.45f, 0.45f, 0.45f);
            removeStyle = new GUIStyle(EditorStyles.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 14,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0)
            };
            conflictStyle = new GUIStyle(EditorStyles.centeredGreyMiniLabel) { alignment = TextAnchor.MiddleLeft };
        }
    }
}