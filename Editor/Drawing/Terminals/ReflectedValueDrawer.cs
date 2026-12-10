using System;
using PD.QuetzInspector.Editor.Diagnostics;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Utilities;
using PD.QuetzInspector.Editor.Values;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// A [ShowInInspector] field or property Unity does not serialize (Decisions.md, K17), drawn by its declared type over the values read on
    /// Layout: int, long, float, double, bool, string, enum, Unity object, Color and Vector2/3/4 get an editable control (a get-only
    /// member draws disabled); any other type reads as a one-line label. An edit to a different value is written through
    /// ReflectedWriter (Decisions.md, K8) after the event's pending writes; the next Layout reads the member again. A vector is a vector
    /// row (L6) whose edited components are written, on targets holding different vectors into each target's own vector. DelayedProperty
    /// picks the delayed fields (D2).
    /// </summary>
    internal static class ReflectedValueDrawer
    {
        private const float ComponentLabelWidth = 13f;
        private static readonly GUIContent valueText = new GUIContent();
        private static readonly GuardedText guardedText = new GuardedText();
        private static readonly Rect[] componentRects = new Rect[4];
        private static readonly GUIContent componentLabel = new GUIContent();

        public static void Draw(QuetzProperty node, GUIContent label)
        {
            Rect row = QuetzLayout.FieldRow(QuetzLayout.LineHeight);
            object[] values = node.State.ReflectedValues;
            int components = VectorSize(node.ValueType);
            if (components > 0)
            {
                DrawVector(node, row, label, values, components);
                return;
            }

            object value = values != null && values.Length > 0 ? values[0] : null;
            bool mixed = node.State.IsMixed;
            object edited;
            bool changed;
            using (new MixedValueScope(mixed))
            {
                changed = DrawControl(row, node, label, value, out edited);
            }

            if (changed && node.State.Editable && node.Clamp != null)
            {
                edited = Clamped(node, edited);
            }

            if (!changed || !node.State.Editable || !mixed && Same(value, edited))
            {
                return;
            }

            ReflectedWriter.Enqueue(node, -1, edited);
        }

        /// <summary>
        /// A Vector2/3/4 as a vector row (Decisions.md, L6): the label, then one field per component with its mini label, each with its own
        /// change check and its own mixed state, so exactly the components the user edited are known. Each edited component is clamped (D1).
        /// Equal targets get one write of the whole vector when it changed; targets holding different vectors each get their own vector with
        /// the edited components replaced, as a serialized vector's components are written.
        /// </summary>
        private static void DrawVector(QuetzProperty node, Rect row, GUIContent label, object[] values, int count)
        {
            Vector4 drawn = AsVector4(values != null && values.Length > 0 ? values[0] : null);
            bool mixed = node.State.IsMixed;
            bool labelled = label != null && label != GUIContent.none && !string.IsNullOrEmpty(label.text);
            if (labelled)
            {
                EditorGUI.PrefixLabel(row, label);
            }

            QuetzLayout.SplitComponents(row, count, componentRects, labelled);
            Vector4 edited = drawn;
            int editedMask = 0;
            using (IndentScope.Set(0))
            using (new LabelWidthScope(ComponentLabelWidth))
            {
                for (int c = 0; c < count; c++)
                {
                    componentLabel.text = LabelRules.ComponentLabel(c);
                    using (new MixedValueScope(mixed && ComponentDiffers(values, c)))
                    {
                        EditorGUI.BeginChangeCheck();
                        float number = EditorGUI.FloatField(componentRects[c], componentLabel, drawn[c]);
                        if (EditorGUI.EndChangeCheck())
                        {
                            edited[c] = node.Clamp != null ? node.Clamp.ClampFloat(node, number) : number;
                            editedMask |= 1 << c;
                        }
                    }
                }
            }

            if (editedMask == 0 || !node.State.Editable || values == null)
            {
                return;
            }

            if (!mixed)
            {
                if (!edited.Equals(drawn))
                {
                    ReflectedWriter.Enqueue(node, -1, AsDeclared(edited, count));
                }

                return;
            }

            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] == null)
                {
                    continue;
                }

                Vector4 own = AsVector4(values[i]);
                Vector4 written = own;
                for (int c = 0; c < count; c++)
                {
                    if ((editedMask & (1 << c)) != 0)
                    {
                        written[c] = edited[c];
                    }
                }

                if (!written.Equals(own))
                {
                    ReflectedWriter.Enqueue(node, i, AsDeclared(written, count));
                }
            }
        }

        /// <summary>True when a target's component differs from the first target's, or a target's value could not be read.</summary>
        private static bool ComponentDiffers(object[] values, int component)
        {
            if (values == null || values.Length < 2)
            {
                return false;
            }

            float first = AsVector4(values[0])[component];
            for (int i = 1; i < values.Length; i++)
            {
                if (values[i] == null || !AsVector4(values[i])[component].Equals(first))
                {
                    return true;
                }
            }

            return values[0] == null;
        }

        private static int VectorSize(Type type)
        {
            return type == typeof(Vector2) ? 2 : type == typeof(Vector3) ? 3 : type == typeof(Vector4) ? 4 : 0;
        }

        private static object AsDeclared(Vector4 value, int count)
        {
            return count == 2 ? (object)(Vector2)value : count == 3 ? (Vector3)value : (object)value;
        }

        private static Vector4 AsVector4(object value)
        {
            switch (value)
            {
                case Vector2 v2:
                    return v2;
                case Vector3 v3:
                    return v3;
                case Vector4 v4:
                    return v4;
                default:
                    return default;
            }
        }

        /// <summary>D1 before the write: an edited scalar is clamped (a vector clamps its edited components in <see cref="DrawVector"/>).</summary>
        private static object Clamped(QuetzProperty node, object edited)
        {
            ClampRule clamp = node.Clamp;
            switch (edited)
            {
                case int whole:
                    return clamp.ClampInt(node, whole);
                case long wide:
                    return clamp.ClampWhole(node, wide);
                case float single:
                    return clamp.ClampFloat(node, single);
                case double real:
                    return clamp.Clamp(node, real);
                default:
                    return edited;
            }
        }

        private static bool Same(object a, object b)
        {
            if (a is Object || b is Object)
            {
                return a as Object == b as Object;
            }

            return Equals(a, b);
        }

        /// <summary>Draws the control for a declared type other than a vector; true and the new value when the user changed it.</summary>
        private static bool DrawControl(Rect row, QuetzProperty node, GUIContent label, object value, out object edited)
        {
            edited = null;
            Type type = node.ValueType;
            bool delayed = LeafControls.IsDelayed(node);
            EditorGUI.BeginChangeCheck();
            if (type == typeof(int))
            {
                int current = value is int number ? number : 0;
                edited = delayed ? EditorGUI.DelayedIntField(row, label, current) : EditorGUI.IntField(row, label, current);
            }
            else if (type == typeof(long))
            {
                long current = value is long number ? number : 0L;
                edited = delayed ? LeafControls.DelayedLongField(row, label, current) : EditorGUI.LongField(row, label, current);
            }
            else if (type == typeof(float))
            {
                float current = value is float number ? number : 0f;
                edited = delayed ? EditorGUI.DelayedFloatField(row, label, current) : EditorGUI.FloatField(row, label, current);
            }
            else if (type == typeof(double))
            {
                double current = value is double number ? number : 0d;
                edited = delayed ? EditorGUI.DelayedDoubleField(row, label, current) : EditorGUI.DoubleField(row, label, current);
            }
            else if (type == typeof(bool))
            {
                edited = EditorGUI.Toggle(row, label, value is bool flag && flag);
            }
            else if (type == typeof(string))
            {
                string current = value as string ?? string.Empty;
                edited = delayed ? EditorGUI.DelayedTextField(row, label, current) : EditorGUI.TextField(row, label, current);
            }
            else if (type != null && type.IsEnum && !type.IsDefined(typeof(FlagsAttribute), false))
            {
                Enum current = value as Enum ?? (Enum)Enum.ToObject(type, 0);
                edited = EditorGUI.EnumPopup(row, label, current);
            }
            else if (type != null && typeof(Object).IsAssignableFrom(type))
            {
                Object[] targets = node.Tree.Targets;
                bool sceneObjects = targets.Length > 0 && targets[0] != null && !EditorUtility.IsPersistent(targets[0]) &&
                    !(node.Member != null && node.Member.HasAttribute<AssetsOnlyAttribute>());
                edited = EditorGUI.ObjectField(row, label, value as Object, type, sceneObjects);
            }
            else if (type == typeof(Color))
            {
                edited = EditorGUI.ColorField(row, label, value is Color color ? color : default);
            }
            else
            {
                valueText.text = EditorGUI.showMixedValue ? "\u2014" : DisplayText(node, type, value);
                EditorGUI.LabelField(row, label, valueText);
                EditorGUI.EndChangeCheck();
                return false;
            }

            return EditorGUI.EndChangeCheck();
        }

        private static string DisplayText(QuetzProperty node, Type type, object value)
        {
            if (type != null && type.IsEnum && value != null)
            {
                return EnumControls.FlagsText(type, Convert.ToInt64(value));
            }

            if (value == null || value is string || value is Object)
            {
                return GoldenMasterFormat.FormatValue(value);
            }

            // The text of a formattable value or the count of a collection is project code: a throw shows the type name, logged once.
            return guardedText.TryFormat(value, node.Member.FormatKey, out string text) ? text : TypeNames.Format(value.GetType());
        }

        /// <summary>GoldenMasterFormat.FormatValue inside InvokeGuard through a delegate made once, so a draw allocates no closure.</summary>
        private sealed class GuardedText
        {
            private readonly Func<string> call;
            private object operand;

            public GuardedText()
            {
                call = Call;
            }

            public bool TryFormat(object value, string key, out string text)
            {
                operand = value;
                bool succeeded = InvokeGuard.TryGet(call, key, out text);
                operand = null;
                return succeeded;
            }

            private string Call()
            {
                object value = operand;
                return GoldenMasterFormat.FormatValue(value);
            }
        }
    }
}