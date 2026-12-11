using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Utilities;
using PD.QuetzInspector.Editor.Values;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Drawing.InlineEditors
{
    /// <summary>
    /// The rows of an inline editor (Decisions.md, L25). Boxed: a styled box with no margin above and 2 px below whose 22 px header (foldout,
    /// label, object field) sits on top and whose members follow 2 px lower, 4 px in from each side and 3 px above the bottom, so a collapsed
    /// or null box is 25 px. Foldout: an 18 px field row with the foldout, the label and the object field. The members of an open Foldout and of
    /// CompletelyHidden end with a zero-height, zero-margin row, which keeps the last block's bottom margin inside the block and gives the
    /// block no side margins (Odin's fixture dumps on both versions). The look of the box and of the header is a person check.
    /// </summary>
    internal static class InlineLayout
    {
        public const float HeaderHeight = 22f;
        public const float BoxInset = 4f;
        private const float ArrowWidth = 14f;
        private const float MaxRowWidth = 100000f;

        /// <summary>The box: no margin above, 2 px below; members 4 px in from the sides and 3 px above the bottom.</summary>
        public static readonly GUIStyle Box = new GUIStyle { margin = new RectOffset(0, 0, 0, 2), padding = new RectOffset(4, 4, 0, 3), stretchWidth = true };

        /// <summary>The box's header row: 22 px, 2 px above the first member.</summary>
        private static readonly GUIStyle headerRow = new GUIStyle { margin = new RectOffset(0, 0, 0, 2), stretchWidth = true };

        private static readonly Dictionary<(Type, string), ExpressionReader<object>> labelReaders = new Dictionary<(Type, string), ExpressionReader<object>>();
        private static readonly GuardedLabel guardedLabel = new GuardedLabel();

        /// <summary>The box's header row, inside the box's padding.</summary>
        public static Rect HeaderRow()
        {
            return QuetzLayout.Override(GUILayoutUtility.GetRect(0f, MaxRowWidth, HeaderHeight, HeaderHeight, headerRow));
        }

        /// <summary>The zero-height, zero-margin row closing the members of an open Foldout or of CompletelyHidden.</summary>
        public static void EndRow()
        {
            GUILayoutUtility.GetRect(0f, MaxRowWidth, 0f, 0f, QuetzStyles.FlushRow);
        }

        /// <summary>Repaint only: the box body and, over its first 22 px, a slightly darker header band.</summary>
        public static void PaintBox(Rect box)
        {
            EditorStyles.helpBox.Draw(box, false, false, false, false);
            Rect band = new Rect(box.x + 1f, box.y + 1f, Mathf.Max(0f, box.width - 2f), HeaderHeight - 2f);
            EditorGUI.DrawRect(band, EditorGUIUtility.isProSkin ? new Color(0f, 0f, 0f, 0.15f) : new Color(0f, 0f, 0f, 0.06f));
        }

        /// <summary>
        /// One header line: an optional foldout (clickable under ReadOnly and disabled conditions, Q35), the label when there is one, and the
        /// object field in the value column of <paramref name="block"/> (across the line without a label), all in Unity's property scope.
        /// Returns the foldout's new state.
        /// </summary>
        public static bool Header(QuetzProperty node, Rect line, Rect block, GUIContent label, bool foldout, bool expanded)
        {
            SerializedProperty property = node.SerializedProperty;
            bool labelled = label != null && label != GUIContent.none && label.text.Length > 0;
            float fieldX = labelled ? Mathf.Max(line.x + ArrowWidth, QuetzLayout.ValueX(block)) : line.x + (foldout ? ArrowWidth : 0f);
            Rect field = new Rect(fieldX, line.y, Mathf.Max(0f, line.xMax - fieldX), QuetzLayout.LineHeight);
            Rect title = new Rect(line.x, line.y, Mathf.Max(0f, fieldX - line.x - 2f), QuetzLayout.LineHeight);
            bool next = expanded;
            using (PropertyScope scope = new PropertyScope(line, labelled ? label : GUIContent.none, property))
            {
                if (foldout)
                {
                    using (new HierarchyModeScope(false))
                    using (new ForceEnabledScope(true))
                    {
                        next = EditorGUI.Foldout(title, expanded, labelled ? scope.Label : GUIContent.none, true);
                    }
                }
                else if (labelled)
                {
                    EditorGUI.LabelField(title, scope.Label);
                }

                if (ObjectField(node, field))
                {
                    ValueChangeTracker.MarkChanged(node);
                }
            }

            return next;
        }

        /// <summary>
        /// A field row of the object alone, with its label: a null CompletelyHidden list element (D8), or one whose objects cannot be inlined (of
        /// different types, a cycle, too deep).
        /// </summary>
        public static void ObjectRow(QuetzProperty node, GUIContent label)
        {
            Rect row = QuetzLayout.FieldRow(QuetzLayout.LineHeight);
            bool labelled = label != null && label != GUIContent.none && label.text.Length > 0;
            using (PropertyScope scope = new PropertyScope(row, labelled ? label : GUIContent.none, node.SerializedProperty))
            {
                Rect field = labelled ? EditorGUI.PrefixLabel(row, scope.Label) : row;
                if (ObjectField(node, field))
                {
                    ValueChangeTracker.MarkChanged(node);
                }
            }
        }

        /// <summary>
        /// Unity's object field and selector for the declared type, without a label; AssetsOnly accepts no scene object. True when the user
        /// picked another object (or one object for mixed targets).
        /// </summary>
        private static bool ObjectField(QuetzProperty node, Rect field)
        {
            SerializedProperty property = node.SerializedProperty;
            Type declared = node.ValueType != null && typeof(Object).IsAssignableFrom(node.ValueType) ? node.ValueType : typeof(Object);
            Object before = property.objectReferenceValue;
            bool mixed = property.hasMultipleDifferentValues;
            if (node.Member != null && node.Member.HasAttribute<AssetsOnlyAttribute>())
            {
                using (new MixedValueScope(mixed))
                {
                    EditorGUI.BeginChangeCheck();
                    Object picked = EditorGUI.ObjectField(field, GUIContent.none, before, declared, false);
                    if (!EditorGUI.EndChangeCheck() || picked == before && !mixed)
                    {
                        return false;
                    }

                    property.objectReferenceValue = picked;
                    return true;
                }
            }

            EditorGUI.BeginChangeCheck();
            EditorGUI.ObjectField(field, property, declared, GUIContent.none);
            return EditorGUI.EndChangeCheck() && (mixed || property.objectReferenceValue != before);
        }

        /// <summary>
        /// Layout only: a list element's header label, the text of the list's ListElementLabelName member on target 0's object (as Odin's
        /// header shows it; the recorded label stays the list's own, Q11). Read again only when the object or its dirty count moved, so a
        /// computed label runs once per change. Empty without a label member.
        /// </summary>
        public static void RefreshHeaderLabel(QuetzProperty node, InlineInfo info, Object item)
        {
            string member = node.ElementOf?.List?.Settings.ListElementLabelName;
            if (string.IsNullOrEmpty(member) || item == null)
            {
                info.HeaderLabel.text = string.Empty;
                info.HeaderLabelSource = null;
                return;
            }

            int dirty = EditorUtility.GetDirtyCount(item);
            if (ReferenceEquals(info.HeaderLabelSource, item) && info.HeaderLabelDirtyCount == dirty)
            {
                return;
            }

            info.HeaderLabelSource = item;
            info.HeaderLabelDirtyCount = dirty;
            ExpressionReader<object> reader = LabelReader(item.GetType(), member);
            object value = null;
            if (reader != null && !guardedLabel.TryRead(reader, item, "inline-label:" + TypeNames.Format(item.GetType()) + "." + member, out value))
            {
                value = null;
            }

            info.HeaderLabel.text = value == null ? string.Empty : value as string ?? value.ToString();
        }

        /// <summary>The compiled read of <paramref name="member"/> on <paramref name="type"/>, made once; null when the type has no such value member.</summary>
        private static ExpressionReader<object> LabelReader(Type type, string member)
        {
            if (!labelReaders.TryGetValue((type, member), out ExpressionReader<object> reader))
            {
                reader = MemberResolver.TryFindValue(type, member, out ResolvedMember resolved) ? CompiledAccessors.MemberValue(resolved.Member) : null;
                labelReaders.Add((type, member), reader);
            }

            return reader;
        }

        /// <summary>A label member's getter is project code: read inside InvokeGuard through one delegate made once, so a read allocates no closure.</summary>
        private sealed class GuardedLabel
        {
            private readonly Func<object> call;
            private ExpressionReader<object> reader;
            private object owner;

            public GuardedLabel()
            {
                call = Call;
            }

            public bool TryRead(ExpressionReader<object> read, object target, string key, out object value)
            {
                reader = read;
                owner = target;
                bool succeeded = InvokeGuard.TryGet(call, key, out value);
                reader = null;
                owner = null;
                return succeeded;
            }

            private object Call()
            {
                return reader(owner, out object value) ? value : null;
            }
        }
    }
}