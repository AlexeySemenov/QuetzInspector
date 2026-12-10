using System;
using PD.QuetzInspector.Editor.Diagnostics;
using PD.QuetzInspector.Editor.Resolvers;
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
    /// ReflectedWriter (Decisions.md, K8) after the event's pending writes; the next Layout reads the member again. DelayedProperty picks the
    /// delayed fields (D2).
    /// </summary>
    internal static class ReflectedValueDrawer
    {
        private static readonly GUIContent valueText = new GUIContent();
        private static readonly GuardedText guardedText = new GuardedText();

        public static void Draw(QuetzProperty node, GUIContent label)
        {
            Rect row = QuetzLayout.FieldRow(QuetzLayout.LineHeight);
            object[] values = node.State.ReflectedValues;
            object value = values != null && values.Length > 0 ? values[0] : null;
            bool mixed = node.State.IsMixed;
            object edited;
            bool changed;
            using (new MixedValueScope(mixed))
            {
                changed = DrawControl(row, node, label, value, out edited);
            }

            if (changed && node.State.Editable && (mixed || !Same(value, edited)))
            {
                ReflectedWriter.Enqueue(node, -1, edited);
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

        /// <summary>Draws the control for the declared type; true and the new value when the user changed it.</summary>
        public static bool DrawControl(Rect row, QuetzProperty node, GUIContent label, object value, out object edited)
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
                bool sceneObjects = targets.Length > 0 && targets[0] != null && !EditorUtility.IsPersistent(targets[0]);
                edited = EditorGUI.ObjectField(row, label, value as Object, type, sceneObjects);
            }
            else if (type == typeof(Color))
            {
                edited = EditorGUI.ColorField(row, label, value is Color color ? color : default);
            }
            else if (type == typeof(Vector2) || type == typeof(Vector3) || type == typeof(Vector4))
            {
                // With wideMode off (an inspector under 330 px) Unity draws the components a line below the label, over the next row.
                using (new WideModeScope(true))
                {
                    edited = VectorField(row, label, type, value);
                }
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

        private static object VectorField(Rect row, GUIContent label, Type type, object value)
        {
            if (type == typeof(Vector2))
            {
                return EditorGUI.Vector2Field(row, label, value is Vector2 vector2 ? vector2 : default);
            }

            if (type == typeof(Vector3))
            {
                return EditorGUI.Vector3Field(row, label, value is Vector3 vector3 ? vector3 : default);
            }

            return EditorGUI.Vector4Field(row, label, value is Vector4 vector4 ? vector4 : default);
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