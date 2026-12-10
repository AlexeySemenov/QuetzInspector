using System.Collections.Generic;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Values;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// A vector row with Odin's per-component layout (Decisions.md, L6): the label in the label column, then one numeric field per
    /// component child node with a mini label (X, Y, Z, w). Each component writes only its own child property; each component node gets
    /// its rect, draw count and GUI.enabled on Repaint, without a block of its own. Rect parts (Position, Size) are Vector2 rows over two
    /// of the Rect's fields.
    /// </summary>
    internal static class VectorRow
    {
        private const float ComponentLabelWidth = 13f;
        private static readonly Rect[] componentRects = new Rect[4];
        private static readonly GUIContent componentLabel = new GUIContent();

        public static void Draw(QuetzProperty node, GUIContent label)
        {
            Rect row = QuetzLayout.FieldRow(QuetzLayout.LineHeight);
            bool labelled = label != null && label != GUIContent.none && !string.IsNullOrEmpty(label.text);
            SerializedProperty property = node.SerializedProperty;
            if (labelled)
            {
                using (PropertyScope scope = new PropertyScope(row, label, property))
                {
                    EditorGUI.PrefixLabel(row, scope.Label);
                }
            }

            IReadOnlyList<QuetzProperty> components = node.Children;
            int count = Mathf.Min(components.Count, componentRects.Length);
            QuetzLayout.SplitComponents(row, count, componentRects, labelled);
            bool repaint = Event.current.type == EventType.Repaint;
            QuetzProperty member = node.Kind == PropertyKind.RectPart && node.Parent != null ? node.Parent : node;
            using (IndentScope.Set(0))
            using (new LabelWidthScope(ComponentLabelWidth))
            {
                for (int i = 0; i < count; i++)
                {
                    QuetzProperty component = components[i];
                    Rect rect = componentRects[i];
                    componentLabel.text = component.State.Label.text;
                    if (DrawComponent(rect, member, component.SerializedProperty, component.ValueType == typeof(int)))
                    {
                        ValueChangeTracker.MarkChanged(member);
                    }

                    if (repaint)
                    {
                        component.State.LastDrawnRect = FractionalLayout.Placed(rect);
                        component.State.DrawCount++;
                        component.State.GuiEnabled = GUI.enabled;
                    }
                }
            }
        }

        /// <summary>One component field; true when it wrote a different value. MinValue/MaxValue clamp the edited component only (D1).</summary>
        private static bool DrawComponent(Rect rect, QuetzProperty member, SerializedProperty property, bool isInt)
        {
            ClampRule clamp = member.Clamp;
            bool mixed = property.hasMultipleDifferentValues;
            using (PropertyScope scope = new PropertyScope(rect, componentLabel, property))
            using (new MixedValueScope(mixed))
            {
                EditorGUI.BeginChangeCheck();
                if (isInt)
                {
                    int value = EditorGUI.IntField(rect, scope.Label, property.intValue);
                    if (!EditorGUI.EndChangeCheck())
                    {
                        return false;
                    }

                    if (clamp != null)
                    {
                        value = clamp.ClampInt(member, value);
                    }

                    if (mixed || value != property.intValue)
                    {
                        property.intValue = value;
                        return true;
                    }

                    return false;
                }

                float number = EditorGUI.FloatField(rect, scope.Label, property.floatValue);
                if (!EditorGUI.EndChangeCheck())
                {
                    return false;
                }

                if (clamp != null)
                {
                    number = clamp.ClampFloat(member, number);
                }

                if (mixed || !number.Equals(property.floatValue))
                {
                    property.floatValue = number;
                    return true;
                }

                return false;
            }
        }
    }
}