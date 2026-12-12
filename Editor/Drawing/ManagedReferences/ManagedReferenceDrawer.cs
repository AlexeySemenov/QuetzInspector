using System.Collections.Generic;
using PD.QuetzInspector.Editor.Drawing.Lists;
using PD.QuetzInspector.Editor.Drawing.Messages;
using PD.QuetzInspector.Editor.Popups;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.State.Messages;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Values.ManagedReferences;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.ManagedReferences
{
    /// <summary>What a managed reference holds, as of the last Layout.</summary>
    internal enum ManagedShape
    {
        /// <summary>Target 0 holds null (every target, or the targets would differ in type).</summary>
        Null,

        /// <summary>Target 0 holds a value, of one type on every target.</summary>
        Value,

        /// <summary>The runtime types differ between the targets (Q34).</summary>
        Conflict,

        /// <summary>Target 0's reference names a type that no longer loads (Decisions.md, D18).</summary>
        Missing,

        /// <summary>Target 0 holds the object a slot drawn earlier in the tree's pass holds: Odin's reference box (Decisions.md, K29).</summary>
        Reference
    }

    /// <summary>
    /// Draws a managed-reference node (Decisions.md, Q37, Q34, K29, L24). Its 18 px header row, under Unity's property scope (prefab bold, Unity's
    /// menu and Change Type), holds the label in the label column and the type cell in the value column: with a value a foldout, the class
    /// icon and "Type (FieldType)"; null "None (FieldType)" with no foldout; types differing between the targets a dash and "Conflict
    /// (FieldType)" with no foldout; a type that no longer loads "Missing (FieldType)" and a warning box below (D18, the data kept as is).
    /// Only the cell's arrow opens the type picker, never under HideReferenceObjectPicker, which also leaves the cell out of a value's header.
    /// Open, the members of target 0's runtime type are drawn one indent level deeper (L2), the foldout clickable when the node is disabled
    /// (D4, K16). InlineProperty: no foldout, the members always drawn in the value column below the header, 3 px below them (L24; none below a
    /// conflict). A list element hides its label (the type cell takes the row), and under HideReferenceObjectPicker draws its members flat,
    /// without a header. A slot that holds the object an earlier slot of the tree's pass holds (an alias) is Odin's reference box instead: 25 px,
    /// a closed foldout greyed out and "Reference to" the first slot's path; the object is drawn and edited at the first slot only (K29).
    /// </summary>
    internal static class ManagedReferenceDrawer
    {
        private const float ArrowWidth = 18f;
        private const float FoldoutWidth = 14f;
        private const float TrailerHeight = 1f;
        private const float ReferenceHeight = 25f;
        private const float ReferenceInset = 4f;
        private const float ReferenceTop = 2f;
        private const string ReferencePrefix = "Reference to ";

        private static readonly string conflictDash = ((char)0x2014).ToString();
        private static readonly SkinIcon classIcon = new SkinIcon("cs Script Icon");
        private static readonly Vector2 iconSize = new Vector2(14f, 14f);
        private static readonly Dictionary<System.Type, string> fieldNames = new Dictionary<System.Type, string>();

        private static GUIStyle typeStyle;
        private static bool typeStyleProSkin;

        public static void Draw(QuetzProperty node, GUIContent label)
        {
            ManagedInfo info = node.Managed;
            SerializedProperty property = node.SerializedProperty;
            DrawContext context = DrawContext.Current;
            if (info == null || property == null || context == null)
            {
                return;
            }

            if (Event.current.type == EventType.Layout)
            {
                Refresh(node);
                if (info.PickPending && node.Tree.Overlay == null)
                {
                    // A Change Type the context menu asked for outside a GUI pass.
                    TypePicker.OpenAtTypeCell(node);
                }
            }

            if (info.Shape == ManagedShape.Reference)
            {
                DrawReference(info, property);
                return;
            }

            if (info.Shape == ManagedShape.Value && IsFlat(node))
            {
                PropertyDrawing.DrawChildren(node, context);
                return;
            }

            bool inline = IsInline(node);
            Rect row = QuetzLayout.FieldRow(QuetzLayout.LineHeight);
            DrawHeader(node, info, property, row, label, inline);
            if (info.ContentOpen)
            {
                if (inline)
                {
                    DrawInlineContent(node, row, context);
                }
                else
                {
                    using (IndentScope.Add(1))
                    {
                        PropertyDrawing.DrawChildren(node, context);
                    }
                }
            }

            if (info.Shape == ManagedShape.Missing && node.MessageSources == null)
            {
                // Without a message lane the box goes below the header; a node with one shows it with its other messages.
                MessageBuffer messages = node.State.Messages;
                for (int i = 0; i < messages.Count; i++)
                {
                    MessageBox.Draw(messages, i);
                }
            }

            if (inline && info.Shape != ManagedShape.Conflict)
            {
                // 3 px below an inline reference's content (L24); a conflict's header stands alone.
                QuetzLayout.FieldRow(TrailerHeight);
            }
        }

        /// <summary>
        /// Whether a draw of the reference draws its member nodes this frame. Called on every Layout's state walk right after the node's state
        /// refresh, before anything is drawn: the reference reads what it holds here (<see cref="Refresh"/>).
        /// </summary>
        public static bool DrawsChildren(QuetzProperty node)
        {
            if (node.Managed == null || node.SerializedProperty == null)
            {
                return false;
            }

            if (Event.current == null || Event.current.type == EventType.Layout)
            {
                Refresh(node);
            }

            return node.Managed.ContentOpen;
        }

        /// <summary>
        /// The side margins the reference's block gives the vertical list it is drawn in (Decisions.md, L1, L24): a field row's, an open
        /// reference's smallest of its header's and its members' (one level deeper, or at level 0 in the value column), a flat element's members'.
        /// </summary>
        public static void Margins(QuetzProperty node, int indentLevel, out int left, out int right)
        {
            left = BlockMargins.Field;
            right = node.HasSuffix ? BlockMargins.Suffix : BlockMargins.Field;
            ManagedInfo info = node.Managed;
            if (info == null || !info.ContentOpen)
            {
                return;
            }

            if (IsFlat(node))
            {
                Smallest(node.Children, indentLevel, out left, out right);
                return;
            }

            Smallest(node.Children, IsInline(node) ? 0 : indentLevel + 1, out int childLeft, out int childRight);
            left = childLeft < left ? childLeft : left;
            right = childRight < right ? childRight : right;
        }

        /// <summary>The top margin the reference's first row starts with: the header's, or a flat element's first member's.</summary>
        public static float LeadingTopMargin(QuetzProperty node)
        {
            ManagedInfo info = node.Managed;
            if (info != null && info.Shape == ManagedShape.Value && IsFlat(node))
            {
                QuetzProperty first = PropertyDrawing.FirstDrawnChild(node);
                return first != null ? DrawerChainFactory.LeadingTopMargin(first) : 0f;
            }

            return 2f;
        }

        /// <summary>InlineProperty on the member: no foldout, the members in the value column (L24). A list element is never inline.</summary>
        public static bool IsInline(QuetzProperty node)
        {
            return node.ElementOf == null && node.Member != null && node.Member.HasAttribute<InlinePropertyAttribute>();
        }

        /// <summary>A list element under HideReferenceObjectPicker: its members drawn flat, no header (L22).</summary>
        public static bool IsFlat(QuetzProperty node)
        {
            return node.ElementOf != null && HidesPicker(node);
        }

        private static bool HidesPicker(QuetzProperty node)
        {
            return node.Member != null && node.Member.HasAttribute<HideReferenceObjectPickerAttribute>();
        }

        /// <summary>
        /// Layout only: what target 0's reference holds (its id read every Layout; its type and the header's text only when the id or the shape
        /// moved), whether the members are drawn, the record's label rule, and the missing type's message.
        /// </summary>
        private static void Refresh(QuetzProperty node)
        {
            ManagedInfo info = node.Managed;
            SerializedProperty property = node.SerializedProperty;
            if (info.PropertyPath == null)
            {
                info.PropertyPath = property.propertyPath;
            }

            long rid = property.managedReferenceId;
            ManagedShape shape;
            QuetzProperty earlier = null;
            if (node.State.IsMixed)
            {
                shape = ManagedShape.Conflict;
            }
            else if (rid < 0)
            {
                // A slot whose type no longer loads reads as null (Spikes.md, SP5); the asset's text names its type.
                info.MissingMessage = node.Tree.MissingTypes.MessageFor(0, info.PropertyPath);
                shape = info.MissingMessage != null ? ManagedShape.Missing : ManagedShape.Null;
            }
            else
            {
                // K29: the object an earlier slot of this pass holds is drawn there; this slot is Odin's reference box.
                earlier = node.Tree.ManagedAliases.EarlierHolder(node, rid);
                shape = earlier != null ? ManagedShape.Reference : ManagedShape.Value;
            }

            if (!ReferenceEquals(earlier, info.ReferenceOf))
            {
                info.ReferenceOf = earlier;
                info.ReferenceLabel.text = earlier != null ? ReferencePrefix + ManagedReferenceAliases.OdinPath(earlier.Path) : string.Empty;
            }

            if (shape != ManagedShape.Missing)
            {
                info.MissingMessage = null;
            }

            if (rid != info.HeaderRid || shape != info.HeaderShape)
            {
                MakeHeader(node, info, rid, shape);
            }

            info.Shape = shape;
            PropertyState state = node.State;
            bool inline = IsInline(node);
            info.ContentOpen = shape == ManagedShape.Value && (inline || IsFlat(node) || state.Expanded);
            if (shape != ManagedShape.Value)
            {
                // Drawn without a foldout, the reference reads closed, also when a forced expansion opened it (Decisions.md, L24).
                state.Expanded = false;
            }

            // Odin records the label of an open reference with a type picker as hidden while it draws it (L24); ReadOnly keeps it. A list
            // element is drawn without a label; Odin records "<List> [i]" while it is closed (null, a type conflict) and hides it when the
            // element is open or flat (L22).
            node.RecordsLabelHidden = shape == ManagedShape.Value && (IsFlat(node) || !HidesPicker(node) && state.Editable && (inline || state.Expanded));
            if (shape == ManagedShape.Missing && state.Visible)
            {
                AddMissingMessage(state.Messages, info.MissingMessage);
            }
        }

        /// <summary>The D18 box's message, once per Layout, after the node's own messages (which the state refresh just collected).</summary>
        private static void AddMissingMessage(MessageBuffer messages, string text)
        {
            for (int i = 0; i < messages.Count; i++)
            {
                if (ReferenceEquals(messages[i].Text, text))
                {
                    return;
                }
            }

            messages.Add(new Message(MessageKind.Fault, MessageTier.Fault, -1, InfoMessageType.Warning, text));
        }

        private static void MakeHeader(QuetzProperty node, ManagedInfo info, long rid, ManagedShape shape)
        {
            info.HeaderRid = rid;
            info.HeaderShape = shape;
            string field = FieldName(node.ValueType);
            info.ValueType = null;
            info.Header.image = null;
            switch (shape)
            {
                case ManagedShape.Value:
                case ManagedShape.Reference:
                    PropertyPathWalker.TryGetValue(node, 0, out object value);
                    info.ValueType = value?.GetType();
                    info.Header.text = ManagedReferenceCandidates.DisplayName(info.ValueType) + " (" + field + ")";
                    info.Header.image = classIcon.Image;
                    break;
                case ManagedShape.Conflict:
                    info.Header.text = conflictDash + " Conflict (" + field + ")";
                    break;
                case ManagedShape.Missing:
                    info.Header.text = "Missing (" + field + ")";
                    break;
                default:
                    info.Header.text = "None (" + field + ")";
                    break;
            }
        }

        private static string FieldName(System.Type fieldType)
        {
            if (fieldType == null)
            {
                return string.Empty;
            }

            if (!fieldNames.TryGetValue(fieldType, out string name))
            {
                name = ManagedReferenceCandidates.DisplayName(fieldType);
                fieldNames.Add(fieldType, name);
            }

            return name;
        }

        /// <summary>
        /// The header row: the label (a foldout over the label column with a value) and the type cell in the value column; without a label, a
        /// foldout cell and the type cell taking the row. HideReferenceObjectPicker leaves a value's type cell out (the foldout takes the row).
        /// </summary>
        private static void DrawHeader(QuetzProperty node, ManagedInfo info, SerializedProperty property, Rect row, GUIContent label, bool inline)
        {
            bool labelled = !node.State.LabelHidden && node.ElementOf == null;
            bool picker = !HidesPicker(node);
            bool foldout = info.Shape == ManagedShape.Value && !inline;
            bool typeCell = picker || info.Shape != ManagedShape.Value;
            Rect labelCell;
            Rect type;
            if (labelled)
            {
                float valueX = QuetzLayout.ValueX(row);
                labelCell = typeCell ? new Rect(row.x, row.y, valueX - row.x, row.height) : row;
                type = new Rect(valueX, row.y, Mathf.Max(0f, row.xMax - valueX), row.height);
            }
            else
            {
                labelCell = new Rect(row.x, row.y, foldout ? FoldoutWidth : 0f, row.height);
                type = new Rect(labelCell.xMax, row.y, Mathf.Max(0f, row.xMax - labelCell.xMax), row.height);
            }

            if (Event.current.type == EventType.Repaint)
            {
                // Where a Change Type from the context menu opens the picker (Q33): the type cell, or the header row when it draws none.
                info.TypeCellScreenRect = GUIUtility.GUIToScreenRect(typeCell && type.width > 0f ? type : row);
            }

            using (PropertyScope scope = new PropertyScope(row, labelled ? label : GUIContent.none, property))
            {
                ManagedReferenceMenu.Arm(node, row);
                GUIContent shown = labelled ? scope.Label : GUIContent.none;
                if (foldout)
                {
                    bool expanded = node.State.Expanded;
                    bool next;

                    // Clickable also when the node is disabled (D4, K16); an unlabelled header keeps its arrow inside its cell.
                    using (new ForceEnabledScope(true))
                    using (new HierarchyModeScope(labelled && EditorGUIUtility.hierarchyMode))
                    {
                        next = EditorGUI.Foldout(labelCell, expanded, shown, true);
                    }

                    if (next != expanded)
                    {
                        PropertyState.SetExpanded(node, next);
                    }
                }
                else if (labelled)
                {
                    EditorGUI.PrefixLabel(labelCell, shown);
                }

                if (typeCell && type.width > 0f)
                {
                    DrawTypeCell(node, info, type, picker && node.State.Editable);
                }

                // With the GUI disabled Unity calls no menu hook (Spikes.md, SP1): the header shows its menu itself, Change Type disabled (Q33).
                PropertyMenuHook.ShowDisabled(node, row);
            }
        }

        /// <summary>The type cell: icon and text in a popup field; a left click on its arrow opens the picker (Q37).</summary>
        private static void DrawTypeCell(QuetzProperty node, ManagedInfo info, Rect cell, bool pickable)
        {
            Event current = Event.current;
            if (current.type == EventType.Repaint)
            {
                Vector2 previous = EditorGUIUtility.GetIconSize();
                EditorGUIUtility.SetIconSize(iconSize);
                TypeStyle().Draw(cell, info.Header, false, false, false, false);
                EditorGUIUtility.SetIconSize(previous);
                return;
            }

            if (pickable && GUI.enabled && current.type == EventType.MouseDown && current.button == 0)
            {
                Rect arrow = new Rect(cell.xMax - ArrowWidth, cell.y, ArrowWidth, cell.height);
                if (arrow.Contains(current.mousePosition))
                {
                    current.Use();
                    TypePicker.Open(cell, node, type => ManagedReferenceWriter.SetType(node, type));
                }
            }
        }

        /// <summary>
        /// Odin's reference box for an alias (Decisions.md, K29): a 25 px box under Unity's property scope (prefab marks), and inside it, 4 px in
        /// and 2 px down, a closed foldout greyed out reading "Reference to" and the first slot's path. Nothing in it opens or edits.
        /// </summary>
        private static void DrawReference(ManagedInfo info, SerializedProperty property)
        {
            Rect box = QuetzLayout.FieldRow(ReferenceHeight);
            Rect line = new Rect(box.x + ReferenceInset, box.y + ReferenceTop, Mathf.Max(0f, box.width - 2f * ReferenceInset), QuetzLayout.LineHeight);
            using (new PropertyScope(box, GUIContent.none, property))
            {
                if (Event.current.type == EventType.Repaint)
                {
                    EditorStyles.helpBox.Draw(box, false, false, false, false);
                    info.TypeCellScreenRect = GUIUtility.GUIToScreenRect(box);
                }

                using (new EnabledScope(false))
                using (new HierarchyModeScope(false))
                {
                    EditorGUI.Foldout(line, false, info.ReferenceLabel, true);
                }
            }
        }

        /// <summary>The members of an InlineProperty reference in the value column below its header (L24), their labels measured from it (Q27).</summary>
        private static void DrawInlineContent(QuetzProperty node, Rect header, DrawContext context)
        {
            InlinePropertyAttribute inline = node.GetAttribute<InlinePropertyAttribute>();
            float labelWidth = inline != null && inline.LabelWidth > 0 ? inline.LabelWidth : context.RootLabelWidth;
            float valueX = QuetzLayout.ValueX(header);
            using (VerticalBlock content = VerticalBlock.Begin(GUIStyle.none))
            using (QuetzLayout.OverrideScope.Map(content.Rect, valueX, Mathf.Max(0f, QuetzLayout.ValueWidth(header))))
            using (IndentScope.Set(0))
            using (new LabelWidthScope(labelWidth))
            {
                PropertyDrawing.DrawChildren(node, context);
            }
        }

        /// <summary>The component-wise minimum of the drawn nodes' margins; a field row's when nothing is drawn.</summary>
        private static void Smallest(IReadOnlyList<QuetzProperty> nodes, int indentLevel, out int left, out int right)
        {
            bool any = false;
            left = BlockMargins.Field;
            right = BlockMargins.Field;
            for (int i = 0; i < nodes.Count; i++)
            {
                if (!PropertyDrawing.IsDrawnAsBlock(nodes[i]))
                {
                    continue;
                }

                BlockMargins.InList(nodes[i], indentLevel, out int nodeLeft, out int nodeRight);
                left = any && left < nodeLeft ? left : nodeLeft;
                right = any && right < nodeRight ? right : nodeRight;
                any = true;
            }
        }

        private static GUIStyle TypeStyle()
        {
            if (typeStyle == null || typeStyleProSkin != EditorGUIUtility.isProSkin)
            {
                typeStyleProSkin = EditorGUIUtility.isProSkin;
                typeStyle = new GUIStyle(EditorStyles.popup) { imagePosition = ImagePosition.ImageLeft, clipping = TextClipping.Clip };
            }

            return typeStyle;
        }
    }
}