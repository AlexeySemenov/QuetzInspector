using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Activation;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Utilities;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>
    /// Turns a drawn Quetz tree into golden-master records with the same semantics as the Odin recorder, reading only the nodes and their
    /// <see cref="PropertyState"/>: nothing is recomputed for the dump. A node counts as drawn once a Repaint drew it (hidden members
    /// included); children of a node that was never drawn are not visited.
    /// </summary>
    internal static class QuetzPropertyRecorder
    {
        public static void Record(QuetzPropertyTree tree, List<GoldenMasterProperty> output)
        {
            IReadOnlyList<QuetzProperty> roots = tree.RootProperties;
            for (int i = 0; i < roots.Count; i++)
            {
                Record(roots[i], 0, i, output);
            }
        }

        /// <summary>Opens every drawn node that has children (composites, vectors, Rects, Rect parts, groups, inline hosts), like Odin.</summary>
        public static bool ExpandDrawn(QuetzPropertyTree tree, ExpansionOverlay overlay, List<QuetzProperty> opened)
        {
            int before = opened.Count;
            IReadOnlyList<QuetzProperty> roots = tree.RootProperties;
            for (int i = 0; i < roots.Count; i++)
            {
                ExpandDrawn(roots[i], overlay, opened);
            }

            return opened.Count > before;
        }

        /// <summary>Closes what the forced pass opened.</summary>
        public static void CloseOpened(ExpansionOverlay overlay, List<QuetzProperty> opened)
        {
            for (int i = opened.Count - 1; i >= 0; i--)
            {
                overlay?.SetOpen(opened[i].Path, false);
            }

            opened.Clear();
        }

        /// <summary>Nodes that are open and have children of which none was drawn: a forced expansion that had no effect.</summary>
        public static int CountOpenWithoutDrawnChildren(QuetzPropertyTree tree)
        {
            int count = 0;
            IReadOnlyList<QuetzProperty> roots = tree.RootProperties;
            for (int i = 0; i < roots.Count; i++)
            {
                count += CountOpenWithoutDrawnChildren(roots[i]);
            }

            return count;
        }

        /// <summary>A fingerprint, at the precision the dump records, of what was drawn and where; equal on two frames means settled.</summary>
        public static long Signature(QuetzPropertyTree tree)
        {
            long signature = 17;
            IReadOnlyList<QuetzProperty> roots = tree.RootProperties;
            for (int i = 0; i < roots.Count; i++)
            {
                signature = Signature(roots[i], signature);
            }

            return signature;
        }

        /// <summary>
        /// The composite role only (Quetz owns no composite items, Q33): the first drawn composite in preorder, once per type. The list roles
        /// are Phase 4's.
        /// </summary>
        public static void RecordContextMenus(QuetzPropertyTree tree, GoldenMasterEntry entry, HashSet<string> capturedRoles)
        {
            if (capturedRoles.Contains(GoldenMasterKinds.MenuComposite))
            {
                return;
            }

            QuetzProperty composite = FindFirstComposite(tree.RootProperties);
            if (composite == null)
            {
                return;
            }

            capturedRoles.Add(GoldenMasterKinds.MenuComposite);
            entry.contextMenus.Add(new GoldenMasterContextMenu { role = GoldenMasterKinds.MenuComposite, path = composite.Path, items = Array.Empty<string>() });
        }

        public static bool IsDrawn(QuetzProperty node)
        {
            return node.State.DrawCount > 0;
        }

        private static void Record(QuetzProperty node, int depth, int siblingIndex, List<GoldenMasterProperty> output)
        {
            if (!IsDrawn(node))
            {
                return;
            }

            output.Add(Describe(node, depth, siblingIndex));
            List<QuetzProperty> children = node.BuiltChildren;
            if (children == null)
            {
                return;
            }

            for (int i = 0; i < children.Count; i++)
            {
                Record(children[i], depth + 1, i, output);
            }
        }

        private static GoldenMasterProperty Describe(QuetzProperty node, int depth, int siblingIndex)
        {
            PropertyState state = node.State;
            bool isGroup = node.Kind == PropertyKind.Group;
            bool isMethod = node.Kind == PropertyKind.Method;
            Rect rect = state.LastDrawnRect;

            // AssetSelector: Odin records the label hidden while it draws it (Decisions.md Q18).
            bool labelHidden = state.LabelHidden || node.RecordsLabelHidden;
            GoldenMasterProperty record = new GoldenMasterProperty
            {
                path = node.Path,
                unityPath = node.UnityPath ?? string.Empty,
                kind = node.RecordKind,
                label = labelHidden ? string.Empty : state.Label.text,
                labelHidden = labelHidden,
                labelSource = isGroup || isMethod || !state.Visible ? GoldenMasterKinds.LabelCached : GoldenMasterKinds.LabelDrawn,
                visible = state.Visible,
                enabled = state.OwnEnabled,
                expanded = state.Expanded,
                depth = depth,
                siblingIndex = siblingIndex,
                valueType = isGroup || isMethod ? string.Empty : TypeNames.Format(node.ValueType),
                managedType = string.Empty,
                attributes = AttributeNames(node),
                x = GoldenMasterFormat.Round(rect.x),
                y = GoldenMasterFormat.Round(rect.y),
                width = GoldenMasterFormat.Round(rect.width),
                height = GoldenMasterFormat.Round(rect.height),
                guiEnabled = state.GuiEnabled,
                messages = state.Visible ? state.Messages.RecordTexts() : Array.Empty<string>()
            };

            QuetzProperty group = isGroup ? node : node.Parent != null && node.Parent.Kind == PropertyKind.Group ? node.Parent : null;
            if (group != null)
            {
                record.groupKind = GroupKind(group.Group);
                record.groupId = TreeBuilder.GroupId(group);
            }

            if (isGroup || isMethod)
            {
                record.valueState = string.Empty;
                return record;
            }

            object value = ReadValue(node, out string valueText);
            record.value = valueText;
            record.valueState = ValueState(node, value);
            record.prefabOverride = IsLeafLevel(node) && node.SerializedProperty.prefabOverride;
            if (node.RecordKind == GoldenMasterKinds.ManagedReference)
            {
                record.managedType = value != null ? TypeNames.Format(value.GetType()) : "null";
            }

            if (node.RecordKind == GoldenMasterKinds.List && node.SerializedProperty != null && node.SerializedProperty.isArray)
            {
                record.listCount = node.SerializedProperty.arraySize;
            }

            return record;
        }

        /// <summary>
        /// Only leaf-level nodes carry a prefab override flag; compound nodes record false, as Odin's dumps do (GoldenMaster.md, The
        /// recorder). Odin resolves a LayerMask and a Quaternion with child values it does not draw (its forced expansion opens them and
        /// draws no child), so it never flags them either (fixture prefab variant: an overridden mask records false).
        /// </summary>
        private static bool IsLeafLevel(QuetzProperty node)
        {
            SerializedProperty property = node.SerializedProperty;
            if (property == null)
            {
                return false;
            }

            if (node.IsComponent)
            {
                return true;
            }

            switch (node.Kind)
            {
                case PropertyKind.Leaf:
                    return property.propertyType != SerializedPropertyType.LayerMask && property.propertyType != SerializedPropertyType.Quaternion;
                case PropertyKind.UnityDefault:
                    return true;
                case PropertyKind.UnityDrawn:
                    return property.propertyType != SerializedPropertyType.Generic;
                default:
                    return false;
            }
        }

        private static string ValueState(QuetzProperty node, object value)
        {
            Type type = node.ValueType;
            if (node.Tree.Targets.Length > 1 && node.State.IsMixed)
            {
                if (node.RecordKind == GoldenMasterKinds.List)
                {
                    SerializedProperty size = node.SerializedProperty?.FindPropertyRelative("Array.size");
                    return size != null && size.hasMultipleDifferentValues ? "collectionLengthConflict" : "none";
                }

                if (type != null && typeof(Object).IsAssignableFrom(type))
                {
                    return "referenceValueConflict";
                }

                // A class composite (Generic, or a reflected class value) reports none, like Odin's; a Unity leaf class such as
                // AnimationCurve or Gradient is a primitive conflict.
                SerializedProperty property = node.SerializedProperty;
                bool composite = property != null ? property.propertyType == SerializedPropertyType.Generic : node.Kind == PropertyKind.Reflected;
                if (type != null && type.IsClass && type != typeof(string) && composite)
                {
                    return "none";
                }

                return "primitiveValueConflict";
            }

            if (type != null && !type.IsValueType && type != typeof(string))
            {
                if (value == null || (value is Object unityObject && unityObject == null))
                {
                    return "nullReference";
                }
            }

            return "none";
        }

        private static object ReadValue(QuetzProperty node, out string text)
        {
            object value;
            if (node.Kind == PropertyKind.Reflected)
            {
                object[] values = node.State.ReflectedValues;
                value = values != null && values.Length > 0 ? values[0] : null;
            }
            else if (!PropertyPathWalker.TryGetValue(node, 0, out value))
            {
                value = null;
            }

            text = GoldenMasterFormat.FormatValue(value);
            return value;
        }

        private static string[] AttributeNames(QuetzProperty node)
        {
            Attribute[] attributes = node.AttributeArray;
            string[] names = new string[attributes.Length];
            for (int i = 0; i < attributes.Length; i++)
            {
                names[i] = InspectorFeatureScanner.ShortAttributeName(attributes[i].GetType());
            }

            return names;
        }

        private static string GroupKind(PropertyGroupAttribute group)
        {
            if (group == null)
            {
                return null;
            }

            string name = InspectorFeatureScanner.ShortAttributeName(group.GetType());
            return name.EndsWith("Group", StringComparison.Ordinal) ? name.Substring(0, name.Length - "Group".Length) : name;
        }

        private static void ExpandDrawn(QuetzProperty node, ExpansionOverlay overlay, List<QuetzProperty> opened)
        {
            if (!IsDrawn(node))
            {
                return;
            }

            IReadOnlyList<QuetzProperty> children = node.Children;
            if (children.Count > 0 && !node.State.Expanded && !overlay.IsOpen(node.Path))
            {
                overlay.SetOpen(node.Path, true);
                opened.Add(node);
            }

            for (int i = 0; i < children.Count; i++)
            {
                ExpandDrawn(children[i], overlay, opened);
            }
        }

        private static int CountOpenWithoutDrawnChildren(QuetzProperty node)
        {
            if (!IsDrawn(node))
            {
                return 0;
            }

            List<QuetzProperty> children = node.BuiltChildren;
            if (children == null)
            {
                return 0;
            }

            bool anyChildDrawn = false;
            int count = 0;
            for (int i = 0; i < children.Count; i++)
            {
                anyChildDrawn |= IsDrawn(children[i]);
                count += CountOpenWithoutDrawnChildren(children[i]);
            }

            return count + (children.Count > 0 && node.State.Expanded && !anyChildDrawn ? 1 : 0);
        }

        private static long Signature(QuetzProperty node, long signature)
        {
            if (!IsDrawn(node))
            {
                return signature;
            }

            PropertyState state = node.State;
            Rect rect = state.LastDrawnRect;
            signature = signature * 31 + Fixed(rect.x);
            signature = signature * 31 + Fixed(rect.y);
            signature = signature * 31 + Fixed(rect.width);
            signature = signature * 31 + Fixed(rect.height);
            signature = signature * 31 + (state.Expanded ? 1 : 0) + (state.Visible ? 2 : 0) + (state.OwnEnabled ? 4 : 0);
            List<QuetzProperty> children = node.BuiltChildren;
            if (children != null)
            {
                for (int i = 0; i < children.Count; i++)
                {
                    signature = Signature(children[i], signature);
                }
            }

            return signature;
        }

        private static long Fixed(float value)
        {
            return (long)Math.Round(GoldenMasterFormat.Round(value) * 100d);
        }

        private static QuetzProperty FindFirstComposite(IReadOnlyList<QuetzProperty> nodes)
        {
            for (int i = 0; i < nodes.Count; i++)
            {
                QuetzProperty node = nodes[i];
                if (!IsDrawn(node))
                {
                    continue;
                }

                if (IsComposite(node))
                {
                    return node;
                }

                List<QuetzProperty> children = node.BuiltChildren;
                if (children != null)
                {
                    QuetzProperty found = FindFirstComposite(children);
                    if (found != null)
                    {
                        return found;
                    }
                }
            }

            return null;
        }

        /// <summary>A drawn value node over a Generic property with visible children whose type is not a UnityEngine value type.</summary>
        private static bool IsComposite(QuetzProperty node)
        {
            SerializedProperty property = node.SerializedProperty;
            Type type = node.ValueType;
            if (node.RecordKind != GoldenMasterKinds.Value || node.IsComponent || node.Kind == PropertyKind.RectPart || property == null || type == null ||
                property.propertyType != SerializedPropertyType.Generic || !property.hasVisibleChildren)
            {
                return false;
            }

            return !(type.IsValueType && type.Assembly.GetName().Name.StartsWith("UnityEngine", StringComparison.Ordinal)) && !IsCollectionType(type);
        }

        /// <summary>
        /// Odin resolves the children of a type that implements a collection interface as its entries, so such a type (a localized string
        /// that is also a dictionary) has no member children there and is never Odin's first composite.
        /// </summary>
        private static bool IsCollectionType(Type type)
        {
            if (typeof(System.Collections.ICollection).IsAssignableFrom(type))
            {
                return true;
            }

            foreach (Type contract in type.GetInterfaces())
            {
                if (contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(ICollection<>))
                {
                    return true;
                }
            }

            return false;
        }
    }
}