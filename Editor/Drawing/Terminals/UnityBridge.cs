using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Unity;
using PD.QuetzInspector.Editor.Values;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// Unity's own field for a node Unity draws (Decisions.md, K5): a property drawer with IMGUI, a type without a Quetz control, and the [Min]
    /// row (L4). The row's height is Unity's, without the decorators Quetz's lane draws when Unity can skip them (Spikes.md, R5); Quetz keeps the
    /// outer lanes (visibility, label, decorators).
    /// </summary>
    internal static class UnityBridge
    {
        private const float MinRowHeight = 20f;

        public static void Draw(QuetzProperty node, GUIContent label)
        {
            if (!DrawField(node, label, false))
            {
                return;
            }

            if (node.Clamp != null)
            {
                ClampPending(node, node.SerializedProperty);
            }

            ValueChangeTracker.MarkChanged(node);
        }

        /// <summary>
        /// Unity's field over the node's property, with its children when <paramref name="includeChildren"/>; true when an event other than Layout and Repaint changed the property's content. Marks nothing: the caller
        /// decides what the change is.
        /// </summary>
        public static bool DrawField(QuetzProperty node, GUIContent label, bool includeChildren)
        {
            SerializedProperty property = node.SerializedProperty;
            bool skip = SkipsDecorators(node);
            if (IsMinRow(node))
            {
                // Odin's [Min] block (Decisions.md, L4), 20 px with zero margins; the field sits in the 18 px band 1 px below its top.
                Rect block = QuetzLayout.FlushRow(MinRowHeight);
                Rect field = new Rect(block.x, block.y + 1f, block.width, QuetzLayout.LineHeight);
                return DrawTracked(field, property, label, includeChildren, skip);
            }

            float height = UnityInternals.GetHeight(property, label, includeChildren, skip);
            Rect row = QuetzLayout.FieldRow(height);
            return DrawTracked(row, property, label, includeChildren, skip);
        }

        /// <summary>
        /// Whether Unity's decorators are skipped for this node so the decorator lane draws them: the flag works (Spikes.md, R5) and the node
        /// has one drawer.
        /// </summary>
        public static bool SkipsDecorators(QuetzProperty node)
        {
            return UnityInternals.CanSkipDecorators && node.UnityDrawer.DrawerCount <= 1;
        }

        /// <summary>A member with Unity's [Min]: drawn as Odin's zero-margin [Min] row (Decisions.md, L4).</summary>
        public static bool IsMinRow(QuetzProperty node)
        {
            return node.Kind == PropertyKind.UnityDrawn && node.Member != null && node.Member.HasAttribute<MinAttribute>();
        }

        private static bool DrawTracked(Rect rect, SerializedProperty property, GUIContent label, bool includeChildren, bool skip)
        {
            // Layout and Repaint never edit; other events compare the content hash so a click that changes nothing is not a change.
            EventType type = Event.current.type;
            bool tracking = type != EventType.Layout && type != EventType.Repaint;
            uint before = tracking ? property.contentHash : 0u;
            EditorGUI.BeginChangeCheck();
            UnityInternals.DrawField(rect, property, label, includeChildren, skip);
            return EditorGUI.EndChangeCheck() && tracking && property.contentHash != before;
        }

        /// <summary>D1 on a numeric row Unity drew (a [Min] row with MinValue): the pending value is clamped before the tree applies it.</summary>
        private static void ClampPending(QuetzProperty node, SerializedProperty property)
        {
            switch (property.propertyType)
            {
                case SerializedPropertyType.Float:
                    if (node.ValueType == typeof(double))
                    {
                        double real = property.doubleValue;
                        double clampedReal = node.Clamp.Clamp(node, real);
                        if (!clampedReal.Equals(real))
                        {
                            property.doubleValue = clampedReal;
                        }
                    }
                    else
                    {
                        float single = property.floatValue;
                        float clampedSingle = node.Clamp.ClampFloat(node, single);
                        if (!clampedSingle.Equals(single))
                        {
                            property.floatValue = clampedSingle;
                        }
                    }

                    break;
                case SerializedPropertyType.Integer:
                    long whole = property.longValue;
                    long clampedWhole = node.Clamp.ClampWhole(node, whole);
                    if (clampedWhole != whole)
                    {
                        property.longValue = clampedWhole;
                    }

                    break;
            }
        }
    }
}