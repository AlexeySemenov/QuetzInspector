using System;
using System.Globalization;
using PD.QuetzInspector.Editor.Unity;
using PD.QuetzInspector.Editor.Values;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// One Quetz control over a serialized leaf in one 18 px field row: numbers, bool, string, enum, object, Color, LayerMask,
    /// curve, gradient and Quaternion. Every control sits in Unity's property scope (prefab bold, override bar, Unity's menu) and Unity's
    /// mixed look; a value is written only when the user changed it to something different or the targets were mixed, and never
    /// clamped on draw (Q02). DelayedProperty and Unity's [Delayed] pick the delayed variants (D2).
    /// </summary>
    internal static class LeafControls
    {
        private const float ComponentLabelWidth = 13f;
        private static readonly Rect[] eulerRects = new Rect[3];
        private static readonly GUIContent[] eulerLabels = { new GUIContent("X"), new GUIContent("Y"), new GUIContent("Z") };

        public static void Draw(QuetzProperty node, GUIContent label)
        {
            Rect row = QuetzLayout.FieldRow(QuetzLayout.LineHeight);
            if (DrawControl(node, row, node.SerializedProperty, label))
            {
                ValueChangeTracker.MarkChanged(node);
            }
        }

        private static bool DrawControl(QuetzProperty node, Rect row, SerializedProperty property, GUIContent label)
        {
            switch (property.propertyType)
            {
                case SerializedPropertyType.LayerMask:
                    return LayerMaskControl.Draw(row, node, property, label);
                case SerializedPropertyType.Enum:
                    return EnumControls.Draw(row, node, node.ValueType, property, label);
                case SerializedPropertyType.ObjectReference:
                    return DrawObject(row, node, property, label);
                case SerializedPropertyType.AnimationCurve:
                    return DrawCurve(row, property, label);
                case SerializedPropertyType.Quaternion:
                    return DrawQuaternion(row, node, property, label);
                case SerializedPropertyType.Integer:
                case SerializedPropertyType.Float:
                case SerializedPropertyType.String:
                    if (IsDelayed(node))
                    {
                        return DrawDelayed(row, node, property, label);
                    }

                    break;
            }

            using (PropertyScope scope = new PropertyScope(row, label, property))
            using (new MixedValueScope(property.hasMultipleDifferentValues))
            {
                switch (property.propertyType)
                {
                    case SerializedPropertyType.Integer:
                        return DrawInteger(row, node, property, scope.Label);
                    case SerializedPropertyType.Boolean:
                        return DrawBool(row, property, scope.Label);
                    case SerializedPropertyType.Float:
                        return DrawFloat(row, node, property, scope.Label);
                    case SerializedPropertyType.String:
                        return DrawString(row, node, property, scope.Label);
                    case SerializedPropertyType.Color:
                        return DrawColor(row, node, property, scope.Label);
                    case SerializedPropertyType.Gradient:
                        return DrawGradient(row, node, property, scope.Label);
                }
            }

            // Not a leaf type: Unity's field, without the decorators the lane drew.
            UnityInternals.DrawField(row, property, label, false, true);
            return false;
        }

        /// <summary>
        /// A delayed number or text field (D2: Enter or focus loss commits, Escape discards). Its label sits in Unity's property scope, the
        /// field after it: on Escape, Unity's text field writes the values the non-delayed text editor kept from the last number field it
        /// edited onto the property on top of the property stack, which for a delayed field is someone else's numbers.
        /// </summary>
        private static bool DrawDelayed(Rect row, QuetzProperty node, SerializedProperty property, GUIContent label)
        {
            Rect field;
            using (PropertyScope scope = new PropertyScope(row, label, property))
            {
                bool labelled = label != null && label != GUIContent.none && !string.IsNullOrEmpty(label.text);
                field = labelled ? EditorGUI.PrefixLabel(row, scope.Label) : EditorGUI.IndentedRect(row);
            }

            using (IndentScope.Set(0))
            using (new MixedValueScope(property.hasMultipleDifferentValues))
            {
                switch (property.propertyType)
                {
                    case SerializedPropertyType.Integer:
                        return DrawInteger(field, node, property, GUIContent.none);
                    case SerializedPropertyType.Float:
                        return DrawFloat(field, node, property, GUIContent.none);
                    default:
                        return DrawString(field, node, property, GUIContent.none);
                }
            }
        }

        /// <summary>Whether the member asks for the delayed variant: Quetz's DelayedProperty or Unity's [Delayed].</summary>
        public static bool IsDelayed(QuetzProperty node)
        {
            return node.Member != null && (node.Member.HasAttribute<DelayedPropertyAttribute>() || node.Member.HasAttribute<DelayedAttribute>());
        }

        private static bool DrawInteger(Rect row, QuetzProperty node, SerializedProperty property, GUIContent label)
        {
            Type type = node.ValueType;
            bool mixed = property.hasMultipleDifferentValues;
            if (type == typeof(long) || type == typeof(uint) || type == typeof(ulong))
            {
                long stored = property.longValue;
                EditorGUI.BeginChangeCheck();
                long value = IsDelayed(node) ? DelayedLongField(row, label, stored) : EditorGUI.LongField(row, label, stored);
                if (!EditorGUI.EndChangeCheck())
                {
                    return false;
                }

                if (node.Clamp != null)
                {
                    value = node.Clamp.ClampWhole(node, value);
                }

                if (type == typeof(uint))
                {
                    value = Math.Max(0L, Math.Min(uint.MaxValue, value));
                }
                else if (type == typeof(ulong))
                {
                    value = Math.Max(0L, value);
                }

                if (value == stored && !mixed)
                {
                    return false;
                }

                property.longValue = value;
                return true;
            }

            int current = property.intValue;
            EditorGUI.BeginChangeCheck();
            int picked = IsDelayed(node) ? EditorGUI.DelayedIntField(row, label, current) : EditorGUI.IntField(row, label, current);
            if (!EditorGUI.EndChangeCheck())
            {
                return false;
            }

            picked = ClampToType(type, picked);
            if (node.Clamp != null)
            {
                // D1: the edit is clamped every time it is written, before the unchanged test.
                picked = ClampToType(type, node.Clamp.ClampInt(node, picked));
            }

            if (picked == current && !mixed)
            {
                return false;
            }

            property.intValue = picked;
            return true;
        }

        /// <summary>
        /// Unity has no delayed long field: a delayed text field over the invariant digits, committed on Enter or focus loss like the
        /// other delayed fields (D2); text that is not a whole number leaves the value as it was.
        /// </summary>
        public static long DelayedLongField(Rect row, GUIContent label, long value)
        {
            string text = EditorGUI.DelayedTextField(row, label, value.ToString(CultureInfo.InvariantCulture));
            return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed) ? parsed : value;
        }

        /// <summary>An edited integer is kept inside its declared type's range.</summary>
        private static int ClampToType(Type type, int value)
        {
            if (type == typeof(byte))
            {
                return Mathf.Clamp(value, byte.MinValue, byte.MaxValue);
            }

            if (type == typeof(sbyte))
            {
                return Mathf.Clamp(value, sbyte.MinValue, sbyte.MaxValue);
            }

            if (type == typeof(short))
            {
                return Mathf.Clamp(value, short.MinValue, short.MaxValue);
            }

            if (type == typeof(ushort))
            {
                return Mathf.Clamp(value, ushort.MinValue, ushort.MaxValue);
            }

            return value;
        }

        private static bool DrawBool(Rect row, SerializedProperty property, GUIContent label)
        {
            bool current = property.boolValue;
            EditorGUI.BeginChangeCheck();
            bool picked = EditorGUI.Toggle(row, label, current);
            if (!EditorGUI.EndChangeCheck() || picked == current && !property.hasMultipleDifferentValues)
            {
                return false;
            }

            property.boolValue = picked;
            return true;
        }

        private static bool DrawFloat(Rect row, QuetzProperty node, SerializedProperty property, GUIContent label)
        {
            bool delayed = IsDelayed(node);
            bool mixed = property.hasMultipleDifferentValues;
            if (node.ValueType == typeof(double))
            {
                double stored = property.doubleValue;
                EditorGUI.BeginChangeCheck();
                double value = delayed ? EditorGUI.DelayedDoubleField(row, label, stored) : EditorGUI.DoubleField(row, label, stored);
                if (!EditorGUI.EndChangeCheck())
                {
                    return false;
                }

                if (node.Clamp != null)
                {
                    value = node.Clamp.Clamp(node, value);
                }

                if (value.Equals(stored) && !mixed)
                {
                    return false;
                }

                property.doubleValue = value;
                return true;
            }

            float current = property.floatValue;
            EditorGUI.BeginChangeCheck();
            float picked = delayed ? EditorGUI.DelayedFloatField(row, label, current) : EditorGUI.FloatField(row, label, current);
            if (!EditorGUI.EndChangeCheck())
            {
                return false;
            }

            if (node.Clamp != null)
            {
                picked = node.Clamp.ClampFloat(node, picked);
            }

            if (picked.Equals(current) && !mixed)
            {
                return false;
            }

            property.floatValue = picked;
            return true;
        }

        private static bool DrawString(Rect row, QuetzProperty node, SerializedProperty property, GUIContent label)
        {
            string current = property.stringValue;
            EditorGUI.BeginChangeCheck();
            string picked = IsDelayed(node) ? EditorGUI.DelayedTextField(row, label, current) : EditorGUI.TextField(row, label, current);
            if (!EditorGUI.EndChangeCheck() || string.Equals(picked, current, StringComparison.Ordinal) && !property.hasMultipleDifferentValues)
            {
                return false;
            }

            property.stringValue = picked;
            return true;
        }

        private static bool DrawColor(Rect row, QuetzProperty node, SerializedProperty property, GUIContent label)
        {
            ColorUsageAttribute usage = node.Member?.GetAttribute<ColorUsageAttribute>();
            bool showAlpha = usage == null || usage.showAlpha;
            bool hdr = usage != null && usage.hdr;
            Color current = property.colorValue;
            EditorGUI.BeginChangeCheck();
            Color picked = EditorGUI.ColorField(row, label, current, true, showAlpha, hdr);
            if (!EditorGUI.EndChangeCheck() || picked == current && !property.hasMultipleDifferentValues)
            {
                return false;
            }

            property.colorValue = picked;
            return true;
        }

        private static bool DrawGradient(Rect row, QuetzProperty node, SerializedProperty property, GUIContent label)
        {
            GradientUsageAttribute usage = node.Member?.GetAttribute<GradientUsageAttribute>();
            EditorGUI.BeginChangeCheck();
            Gradient picked = EditorGUI.GradientField(row, label, property.gradientValue, usage != null && usage.hdr);
            if (!EditorGUI.EndChangeCheck())
            {
                return false;
            }

            property.gradientValue = picked;
            return true;
        }

        /// <summary>
        /// A2: Unity's object field and selector for the declared type; scene objects follow Unity's rule for the target. AssetsOnly: the field
        /// accepts no scene object, inside the same property scope.
        /// </summary>
        private static bool DrawObject(Rect row, QuetzProperty node, SerializedProperty property, GUIContent label)
        {
            Type declared = node.ValueType != null && typeof(Object).IsAssignableFrom(node.ValueType) ? node.ValueType : typeof(Object);
            Object before = property.objectReferenceValue;
            bool mixed = property.hasMultipleDifferentValues;
            if (node.Member != null && node.Member.HasAttribute<AssetsOnlyAttribute>())
            {
                return DrawAssetOnly(row, property, declared, label, before, mixed);
            }

            EditorGUI.BeginChangeCheck();
            EditorGUI.ObjectField(row, property, declared, label);
            return EditorGUI.EndChangeCheck() && (mixed || property.objectReferenceValue != before);
        }

        private static bool DrawAssetOnly(Rect row, SerializedProperty property, Type declared, GUIContent label, Object before, bool mixed)
        {
            using (PropertyScope scope = new PropertyScope(row, label, property))
            using (new MixedValueScope(mixed))
            {
                EditorGUI.BeginChangeCheck();
                Object picked = EditorGUI.ObjectField(row, scope.Label, before, declared, false);
                if (!EditorGUI.EndChangeCheck() || picked == before && !mixed)
                {
                    return false;
                }

                property.objectReferenceValue = picked;
                return true;
            }
        }

        private static bool DrawCurve(Rect row, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginChangeCheck();
            using (new MixedValueScope(property.hasMultipleDifferentValues))
            {
                EditorGUI.CurveField(row, property, Color.green, default, label);
            }

            return EditorGUI.EndChangeCheck();
        }

        /// <summary>
        /// Q24, D7: one row of Euler angles laid out as three vector components, recomputed from the stored rotation on each draw. An edit
        /// writes, per target, that target's own angles with only the edited component replaced.
        /// </summary>
        private static bool DrawQuaternion(Rect row, QuetzProperty node, SerializedProperty property, GUIContent label)
        {
            using (PropertyScope scope = new PropertyScope(row, label, property))
            {
                EditorGUI.PrefixLabel(row, scope.Label);
            }

            QuetzLayout.SplitComponents(row, 3, eulerRects);
            Vector3 euler = property.quaternionValue.eulerAngles;
            int edited = -1;
            float editedValue = 0f;
            using (IndentScope.Set(0))
            using (new LabelWidthScope(ComponentLabelWidth))
            using (new MixedValueScope(property.hasMultipleDifferentValues))
            {
                for (int i = 0; i < 3; i++)
                {
                    EditorGUI.BeginChangeCheck();
                    float value = EditorGUI.FloatField(eulerRects[i], eulerLabels[i], euler[i]);
                    if (EditorGUI.EndChangeCheck())
                    {
                        edited = i;
                        editedValue = value;
                    }
                }
            }

            if (edited < 0)
            {
                return false;
            }

            QuetzPropertyTree tree = node.Tree;
            if (tree.Targets.Length == 1)
            {
                Vector3 angles = euler;
                angles[edited] = editedValue;
                property.quaternionValue = Quaternion.Euler(angles);
                return true;
            }

            tree.ApplyIfModified();
            foreach (Object target in tree.Targets)
            {
                using (SerializedObject single = new SerializedObject(target))
                {
                    SerializedProperty own = single.FindProperty(property.propertyPath);
                    if (own == null)
                    {
                        continue;
                    }

                    Vector3 angles = own.quaternionValue.eulerAngles;
                    angles[edited] = editedValue;
                    own.quaternionValue = Quaternion.Euler(angles);
                    single.ApplyModifiedProperties();
                }
            }

            tree.ResyncAfterExternalWrite();
            return true;
        }
    }
}