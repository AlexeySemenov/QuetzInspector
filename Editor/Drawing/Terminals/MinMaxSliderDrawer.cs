using System;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Values;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// MinMaxSlider on a Vector2 or Vector2Int (Decisions.md, Q03, D15): one 18 px row, the label in the label column, then a min field,
    /// Unity's range slider and a max field (ShowFields), or the slider alone. A typed min or max is clamped to the limits at every change,
    /// only against the limits, never against the other component, and only the edited component is written; the slider writes only the
    /// thumb it moved (dragging the bar moves both, D15), see <see cref="MovedThumbs"/>. With targets holding different values the edited
    /// component is written to every target and each keeps its other one. Drawing never writes: an out-of-range value draws as it is. The
    /// component nodes stay built and are never drawn, so they are not recorded.
    /// </summary>
    internal static class MinMaxSliderDrawer
    {
        private const float FieldWidth = 40f;
        private const float FieldGap = 3f;

        // Four float32 epsilons of the largest finite magnitude a thumb's arithmetic involves: above every rounding of it, far below a pixel.
        private const double RoundingNoise = 4.0 * 1.1920928955078125E-07;

        public static void Draw(QuetzProperty node, GUIContent label)
        {
            MinMaxSliderAttribute slider = node.GetAttribute<MinMaxSliderAttribute>();
            Rect row = QuetzLayout.FieldRow(QuetzLayout.LineHeight);
            if (slider == null)
            {
                return;
            }

            bool labelled = label != null && label != GUIContent.none && !string.IsNullOrEmpty(label.text);
            if (node.Kind == PropertyKind.Reflected)
            {
                DrawReflected(node, row, label, labelled, slider);
                return;
            }

            SerializedProperty property = node.SerializedProperty;
            SerializedProperty x = property.FindPropertyRelative("x");
            SerializedProperty y = property.FindPropertyRelative("y");
            if (x == null || y == null)
            {
                return;
            }

            bool whole = property.propertyType == SerializedPropertyType.Vector2Int;
            using (PropertyScope scope = new PropertyScope(row, label, property))
            {
                Rect value = labelled ? EditorGUI.PrefixLabel(row, scope.Label) : EditorGUI.IndentedRect(row);
                Split(value, slider.ShowFields, out Rect minField, out Rect bar, out Rect maxField);
                float low = whole ? x.intValue : x.floatValue;
                float high = whole ? y.intValue : y.floatValue;
                bool changed = false;
                using (IndentScope.Set(0))
                {
                    if (slider.ShowFields)
                    {
                        changed |= Field(minField, x, whole, slider);
                        changed |= Field(maxField, y, whole, slider);
                    }

                    using (new MixedValueScope(property.hasMultipleDifferentValues))
                    {
                        float movedLow = low;
                        float movedHigh = high;
                        EditorGUI.BeginChangeCheck();
                        EditorGUI.MinMaxSlider(bar, ref movedLow, ref movedHigh, slider.MinValue, slider.MaxValue);
                        if (EditorGUI.EndChangeCheck())
                        {
                            Moved(low, high, ref movedLow, movedHigh, slider, out bool lowMoved, out bool highMoved);
                            changed |= lowMoved && WriteMoved(x, low, movedLow, whole);
                            changed |= highMoved && WriteMoved(y, high, movedHigh, whole);
                        }
                    }
                }

                if (changed)
                {
                    ValueChangeTracker.MarkChanged(node);
                }
            }
        }

        /// <summary>
        /// Which thumbs a slider change moved. Unity's slider changes the min only on a min-thumb drag, a bar drag or a track click, and after
        /// any change it recomputes the max as min + (max - min) in float32, so the max can come back an ulp off when only the min thumb
        /// moved, or when nothing moved (a drag along the other axis, a thumb held at its limit). A thumb moved when it moved by more than that
        /// rounding; with the min moved, the max moved only when it moved by more than half as much, since a bar drag or a track click moves
        /// both by the same amount and a min-thumb drag moves the max by rounding alone. Each thumb has its own rounding: the min is the start
        /// plus the drag, pinned at a limit or at the max, so a huge or non-finite stored max never hides a min that moved. Only finite
        /// magnitudes count, a thumb that comes back non-finite did not move, and one that comes back finite from a non-finite value did.
        /// </summary>
        internal static void MovedThumbs(float low, float high, float movedLow, float movedHigh, float minLimit, float maxLimit, out bool lowMoved,
            out bool highMoved)
        {
            double lowScale = Math.Max(Magnitude(low), Math.Max(Magnitude(minLimit), Magnitude(maxLimit)));
            double highScale = Math.Max(lowScale, Magnitude(high));
            double lowStep = Math.Abs((double)movedLow - low);
            double highStep = Math.Abs((double)movedHigh - high);
            lowMoved = IsFinite(movedLow) && (!IsFinite(low) || lowStep > RoundingNoise * lowScale);
            highMoved = IsFinite(movedHigh) && (!IsFinite(high) || highStep > RoundingNoise * highScale) && (!lowMoved || highStep > 0.5 * lowStep);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        /// <summary>|value|, or 0 for an infinity or NaN.</summary>
        private static double Magnitude(float value)
        {
            return IsFinite(value) ? Math.Abs((double)value) : 0d;
        }

        /// <summary>
        /// <see cref="MovedThumbs"/> for a change of the slider; a min thumb pushed onto the max stops there, where the recomputed value can lie
        /// an ulp beyond the max that is kept.
        /// </summary>
        private static void Moved(float low, float high, ref float movedLow, float movedHigh, MinMaxSliderAttribute slider, out bool lowMoved, out bool highMoved)
        {
            MovedThumbs(low, high, movedLow, movedHigh, slider.MinValue, slider.MaxValue, out lowMoved, out highMoved);
            if (lowMoved && !highMoved && low <= high && movedLow > high)
            {
                movedLow = high;
            }
        }

        /// <summary>The value column split into a min field, the slider and a max field, or the slider alone (field widths: a person check).</summary>
        private static void Split(Rect value, bool showFields, out Rect minField, out Rect bar, out Rect maxField)
        {
            if (!showFields)
            {
                minField = default;
                maxField = default;
                bar = value;
                return;
            }

            float field = Mathf.Min(FieldWidth, Mathf.Max(0f, (value.width - 2f * FieldGap) / 3f));
            minField = new Rect(value.x, value.y, field, value.height);
            maxField = new Rect(value.xMax - field, value.y, field, value.height);
            bar = new Rect(minField.xMax + FieldGap, value.y, Mathf.Max(0f, maxField.x - FieldGap - minField.xMax - FieldGap), value.height);
        }

        /// <summary>A typed component, clamped to the limits only, written when it changed or the targets were mixed.</summary>
        private static bool Field(Rect rect, SerializedProperty component, bool whole, MinMaxSliderAttribute slider)
        {
            bool mixed = component.hasMultipleDifferentValues;
            using (new MixedValueScope(mixed))
            {
                EditorGUI.BeginChangeCheck();
                if (whole)
                {
                    int stored = component.intValue;
                    int typed = EditorGUI.IntField(rect, stored);
                    if (!EditorGUI.EndChangeCheck())
                    {
                        return false;
                    }

                    int clamped = Mathf.Clamp(typed, Mathf.CeilToInt(slider.MinValue), Mathf.FloorToInt(slider.MaxValue));
                    if (clamped == stored && !mixed)
                    {
                        return false;
                    }

                    component.intValue = clamped;
                    return true;
                }

                float current = component.floatValue;
                float number = EditorGUI.FloatField(rect, current);
                if (!EditorGUI.EndChangeCheck())
                {
                    return false;
                }

                float limited = Mathf.Clamp(number, slider.MinValue, slider.MaxValue);
                if (limited.Equals(current) && !mixed)
                {
                    return false;
                }

                component.floatValue = limited;
                return true;
            }
        }

        /// <summary>A thumb the slider moved, written to every target; a whole component only when its rounded value changed or the targets differ.</summary>
        private static bool WriteMoved(SerializedProperty component, float before, float after, bool whole)
        {
            bool mixed = component.hasMultipleDifferentValues;
            if (whole)
            {
                int rounded = Mathf.RoundToInt(after);
                if (rounded == Mathf.RoundToInt(before) && !mixed)
                {
                    return false;
                }

                component.intValue = rounded;
                return true;
            }

            if (after.Equals(before) && !mixed)
            {
                return false;
            }

            component.floatValue = after;
            return true;
        }

        /// <summary>
        /// A [ShowInInspector] Vector2 or Vector2Int: the same controls over the values read on Layout, written through ReflectedWriter: the whole
        /// vector when the targets agree, otherwise each target's own vector with only the edited component replaced.
        /// </summary>
        private static void DrawReflected(QuetzProperty node, Rect row, GUIContent label, bool labelled, MinMaxSliderAttribute slider)
        {
            object[] values = node.State.ReflectedValues;
            bool whole = node.ValueType == typeof(Vector2Int);
            Vector2 stored = AsVector(values != null && values.Length > 0 ? values[0] : null);
            Rect column = labelled ? EditorGUI.PrefixLabel(row, label) : EditorGUI.IndentedRect(row);
            Split(column, slider.ShowFields, out Rect minField, out Rect bar, out Rect maxField);
            Vector2 edited = stored;
            bool editedLow = false;
            bool editedHigh = false;
            using (IndentScope.Set(0))
            using (new MixedValueScope(node.State.IsMixed))
            {
                if (slider.ShowFields)
                {
                    EditorGUI.BeginChangeCheck();
                    float low = whole ? EditorGUI.IntField(minField, (int)stored.x) : EditorGUI.FloatField(minField, stored.x);
                    if (EditorGUI.EndChangeCheck())
                    {
                        edited.x = Mathf.Clamp(low, slider.MinValue, slider.MaxValue);
                        editedLow = true;
                    }

                    EditorGUI.BeginChangeCheck();
                    float high = whole ? EditorGUI.IntField(maxField, (int)stored.y) : EditorGUI.FloatField(maxField, stored.y);
                    if (EditorGUI.EndChangeCheck())
                    {
                        edited.y = Mathf.Clamp(high, slider.MinValue, slider.MaxValue);
                        editedHigh = true;
                    }
                }

                float movedLow = stored.x;
                float movedHigh = stored.y;
                EditorGUI.BeginChangeCheck();
                EditorGUI.MinMaxSlider(bar, ref movedLow, ref movedHigh, slider.MinValue, slider.MaxValue);
                if (EditorGUI.EndChangeCheck())
                {
                    Moved(stored.x, stored.y, ref movedLow, movedHigh, slider, out bool lowMoved, out bool highMoved);
                    if (lowMoved)
                    {
                        edited.x = movedLow;
                        editedLow = true;
                    }

                    if (highMoved)
                    {
                        edited.y = movedHigh;
                        editedHigh = true;
                    }
                }
            }

            if (!editedLow && !editedHigh || !node.State.Editable || values == null)
            {
                return;
            }

            if (!node.State.IsMixed)
            {
                object written = Written(stored, edited, editedLow, editedHigh, whole);
                if (!Equals(written, whole ? (object)Whole(stored) : stored))
                {
                    ReflectedWriter.Enqueue(node, -1, written);
                }

                return;
            }

            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] == null)
                {
                    continue;
                }

                Vector2 own = AsVector(values[i]);
                object written = Written(own, edited, editedLow, editedHigh, whole);
                if (!Equals(written, values[i]))
                {
                    ReflectedWriter.Enqueue(node, i, written);
                }
            }
        }

        /// <summary><paramref name="own"/> with the edited components replaced, as the member's type (whole components rounded).</summary>
        private static object Written(Vector2 own, Vector2 edited, bool editedLow, bool editedHigh, bool whole)
        {
            Vector2 result = new Vector2(editedLow ? edited.x : own.x, editedHigh ? edited.y : own.y);
            return whole ? (object)Whole(result) : result;
        }

        private static Vector2Int Whole(Vector2 value)
        {
            return new Vector2Int(Mathf.RoundToInt(value.x), Mathf.RoundToInt(value.y));
        }

        private static Vector2 AsVector(object value)
        {
            return value is Vector2 vector ? vector : value is Vector2Int integer ? (Vector2)integer : default;
        }
    }
}