using System;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Values;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// PreviewField (Decisions.md, Q19, A2): a field row of Height px (50 by default), whatever the alignment and value, with the label at the top
    /// left of its first 18 px and a square of the row's height that is Unity's own object field (its thumbnail, picker, drag and drop and
    /// ping) at the start of the value column (Left, the default) or the end of the row (Right); without a label the square starts the row.
    /// AssetsOnly refuses scene objects there too. While Unity loads asset previews, the inspector is asked to repaint at most ten times a
    /// second and fifty times per member.
    /// </summary>
    internal sealed class PreviewFieldDrawer : DrawerLink
    {
        private const float DefaultSize = 50f;
        private const int MaxRepaints = 50;
        private const double RepaintInterval = 0.1;

        private readonly float size;
        private readonly bool alignRight;
        private int repaints;
        private double lastRepaint;

        private PreviewFieldDrawer(PreviewFieldAttribute attribute)
        {
            size = attribute.Height > 0f ? attribute.Height : DefaultSize;
            alignRight = attribute.Alignment == ObjectFieldAlignment.Right;
        }

        /// <summary>The link for a Unity-object member with PreviewField, or null.</summary>
        public static PreviewFieldDrawer Create(QuetzProperty node)
        {
            PreviewFieldAttribute attribute = node.Member?.GetAttribute<PreviewFieldAttribute>();
            return attribute == null ? null : new PreviewFieldDrawer(attribute);
        }

        /// <summary>Whether the member is a Unity object drawn as a preview square.</summary>
        public static bool Applies(QuetzProperty node)
        {
            if (node.Member == null || !node.Member.HasAttribute<PreviewFieldAttribute>())
            {
                return false;
            }

            return node.Kind == PropertyKind.Reflected
                ? node.ValueType != null && typeof(Object).IsAssignableFrom(node.ValueType)
                : node.SerializedProperty != null && node.SerializedProperty.propertyType == SerializedPropertyType.ObjectReference;
        }

        public override bool Draw(QuetzProperty node, GUIContent label)
        {
            Rect row = QuetzLayout.FieldRow(size);
            bool labelled = label != null && label != GUIContent.none && !string.IsNullOrEmpty(label.text);
            Rect labelRow = new Rect(row.x, row.y, row.width, QuetzLayout.LineHeight);
            float left = labelled ? QuetzLayout.ValueX(row) : EditorGUI.IndentedRect(row).x;
            Rect square = alignRight ? new Rect(row.xMax - size, row.y, size, size) : new Rect(left, row.y, size, size);
            Type declared = node.ValueType != null && typeof(Object).IsAssignableFrom(node.ValueType) ? node.ValueType : typeof(Object);
            bool assetsOnly = node.Member != null && node.Member.HasAttribute<AssetsOnlyAttribute>();
            if (node.Kind == PropertyKind.Reflected)
            {
                DrawReflected(node, label, labelled, labelRow, square, declared, assetsOnly);
            }
            else
            {
                DrawSerialized(node, label, labelled, row, labelRow, square, declared, assetsOnly);
            }

            if (Event.current.type == EventType.Repaint && repaints < MaxRepaints && AssetPreview.IsLoadingAssetPreviews())
            {
                double now = EditorApplication.timeSinceStartup;
                if (now - lastRepaint >= RepaintInterval)
                {
                    lastRepaint = now;
                    repaints++;
                    node.Tree.RequestRepaint();
                }
            }

            return true;
        }

        private static void DrawSerialized(QuetzProperty node, GUIContent label, bool labelled, Rect row, Rect labelRow, Rect square, Type declared,
            bool assetsOnly)
        {
            SerializedProperty property = node.SerializedProperty;
            using (PropertyScope scope = new PropertyScope(row, label, property))
            {
                if (labelled)
                {
                    EditorGUI.PrefixLabel(labelRow, scope.Label);
                }
            }

            Object before = property.objectReferenceValue;
            bool mixed = property.hasMultipleDifferentValues;
            bool changed;
            using (IndentScope.Set(0))
            {
                if (assetsOnly)
                {
                    using (new PropertyScope(square, GUIContent.none, property))
                    using (new MixedValueScope(mixed))
                    {
                        EditorGUI.BeginChangeCheck();
                        Object picked = EditorGUI.ObjectField(square, GUIContent.none, before, declared, false);
                        changed = EditorGUI.EndChangeCheck() && (mixed || picked != before);
                        if (changed)
                        {
                            property.objectReferenceValue = picked;
                        }
                    }
                }
                else
                {
                    EditorGUI.BeginChangeCheck();
                    EditorGUI.ObjectField(square, property, declared, GUIContent.none);
                    changed = EditorGUI.EndChangeCheck() && (mixed || property.objectReferenceValue != before);
                }
            }

            if (changed)
            {
                ValueChangeTracker.MarkChanged(node);
            }
        }

        private static void DrawReflected(QuetzProperty node, GUIContent label, bool labelled, Rect labelRow, Rect square, Type declared, bool assetsOnly)
        {
            if (labelled)
            {
                EditorGUI.PrefixLabel(labelRow, label);
            }

            object[] values = node.State.ReflectedValues;
            Object value = values != null && values.Length > 0 ? values[0] as Object : null;
            Object[] targets = node.Tree.Targets;
            bool sceneObjects = !assetsOnly && targets.Length > 0 && targets[0] != null && !EditorUtility.IsPersistent(targets[0]);
            Object picked;
            bool changed;
            using (IndentScope.Set(0))
            using (new MixedValueScope(node.State.IsMixed))
            {
                EditorGUI.BeginChangeCheck();
                picked = EditorGUI.ObjectField(square, GUIContent.none, value, declared, sceneObjects);
                changed = EditorGUI.EndChangeCheck();
            }

            if (changed && node.State.Editable && (node.State.IsMixed || picked != value))
            {
                ReflectedWriter.Enqueue(node, -1, picked);
            }
        }
    }
}