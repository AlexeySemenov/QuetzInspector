using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Activation;
using PD.QuetzInspector.Editor.Drawing;
using PD.QuetzInspector.Editor.Drawing.Lists;
using PD.QuetzInspector.Editor.Drawing.ManagedReferences;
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

        /// <summary>
        /// Opens every drawn node that has children (composites, vectors, Rects, Rect parts, groups, inline hosts, lists on their first page,
        /// tables and managed references), like Odin; never an inline editor, and never the rows of a table (Odin records none).
        /// </summary>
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
        /// The list header and row roles, with Quetz's own items (MenuItems, through PropertyMenuHook), and the composite role (Quetz owns no
        /// composite items, Q33): the first drawn list header and its first drawn row, and the first drawn composite, in preorder, once per type.
        /// </summary>
        public static void RecordContextMenus(QuetzPropertyTree tree, GoldenMasterEntry entry, HashSet<string> capturedRoles)
        {
            PropertyMenuHook.RecordListRoles(tree, entry, capturedRoles);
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
            if (children == null || !RecordsChildren(node))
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
            bool visible = PropertyDrawing.IsDrawnAsBlock(node);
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
                labelSource = isGroup || isMethod || !visible ? GoldenMasterKinds.LabelCached : GoldenMasterKinds.LabelDrawn,
                visible = visible,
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
                messages = visible ? state.Messages.RecordTexts() : Array.Empty<string>()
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
            record.prefabOverride = PrefabOverride(node);
            if (node.RecordKind == GoldenMasterKinds.ManagedReference)
            {
                record.managedType = ManagedTypeName(value);
            }

            if (node.RecordKind == GoldenMasterKinds.List)
            {
                DescribeList(node, value, record);
            }

            if (node.Tree.Targets.Length > 1 && (node.RecordKind == GoldenMasterKinds.ManagedReference || node.RecordKind == GoldenMasterKinds.List))
            {
                DescribeTargets(node, record);
            }

            return record;
        }

        /// <summary>
        /// The list fields as Odin records them: target 0's count (-1 for null), the settings-derived fields (ListSettings), and expanded per
        /// Decisions.md, L23: a list without a row shared by every target (empty, or a length conflict with an empty target) is recorded open
        /// when it was drawn, a null list, a hidden one and such a table closed.
        /// </summary>
        private static void DescribeList(QuetzProperty node, object value, GoldenMasterProperty record)
        {
            PropertyState state = node.State;
            int count = ListInfo.LiveCount(node, 0);
            if (count == 0 && value == null && !state.Visible)
            {
                // Odin shows a null list Unity serializes as the empty list it is once its drawer ran; a hidden one it records null.
                count = -1;
            }

            record.listCount = count;
            if (count >= 0 && record.valueState == "nullReference")
            {
                // A null list Unity serializes reads as the empty list Unity and Odin show.
                record.valueState = "none";
            }

            ListSettings settings = node.List?.Settings ?? ListSettings.For(node.Member);
            settings.Describe(state.OwnEnabled && state.Editable, record);
            int shared = count;
            for (int i = 1; i < node.Tree.Targets.Length && shared > 0; i++)
            {
                shared = Math.Min(shared, ListInfo.LiveCount(node, i));
            }

            if (count < 0)
            {
                record.expanded = false;
            }
            else if (shared == 0)
            {
                // An empty list is open once its drawer ran; one a ShowIf or HideIf kept from drawing Odin records closed, as a hidden
                // null list above.
                record.expanded = !settings.IsTable && state.Visible;
            }
        }

        /// <summary>Per target: a list's live count (-1 for null) or a managed reference's runtime type, as Odin's DescribeTargets.</summary>
        private static void DescribeTargets(QuetzProperty node, GoldenMasterProperty record)
        {
            int count = node.Tree.Targets.Length;
            bool managed = node.RecordKind == GoldenMasterKinds.ManagedReference;
            string[] types = managed ? new string[count] : null;
            int[] counts = managed ? null : new int[count];
            for (int i = 0; i < count; i++)
            {
                if (!PropertyPathWalker.TryGetValue(node, i, out object value))
                {
                    value = null;
                }

                if (managed)
                {
                    types[i] = ManagedTypeName(value);
                }
                else
                {
                    counts[i] = ListInfo.LiveCount(node, i);
                }
            }

            record.targetManagedTypes = types;
            record.targetCounts = counts;
        }

        private static string ManagedTypeName(object value)
        {
            return value != null ? TypeNames.Format(value.GetType()) : "null";
        }

        /// <summary>
        /// A leaf-level node's own override; a list's override of its length, Array.size (Odin's flag is "length changed from the prefab": the
        /// production project's 66 overridden lists are exactly those, an element edit alone is not, Spikes.md, SP6); a managed reference's
        /// Unity property flag, which is also true when only a member inside the reference is overridden (Odin flags only a new or retyped
        /// reference: departure D25). Leaves inside a managed reference record Unity's flag as well (D25). Other compound nodes record false.
        /// </summary>
        private static bool PrefabOverride(QuetzProperty node)
        {
            SerializedProperty property = node.SerializedProperty;
            if (property == null)
            {
                return false;
            }

            if (node.RecordKind == GoldenMasterKinds.List)
            {
                SerializedProperty size = node.List?.SizeProperty;
                return size != null && size.prefabOverride;
            }

            if (node.Kind == PropertyKind.ManagedReference)
            {
                return property.prefabOverride;
            }

            return IsLeafLevel(node) && property.prefabOverride;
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
                    // Q34: lengths that differ between the targets (PropertyState.IsMixed compares them).
                    return node.Kind == PropertyKind.List ? "collectionLengthConflict" : "none";
                }

                if (node.Kind == PropertyKind.ManagedReference)
                {
                    // Q34: types that differ between the targets.
                    return "referenceValueConflict";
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

            if (node.Kind == PropertyKind.ManagedReference && node.Managed != null && node.Managed.Shape == ManagedShape.Reference)
            {
                // An alias of a slot drawn earlier in the pass: Odin's reference box (Decisions.md, K29).
                return "reference";
            }

            // AnimationCurve and Gradient are Unity leaf values: Odin records none for them even while the C# field is null (a type
            // default's or a fresh managed reference's field), never nullReference.
            if (type != null && !type.IsValueType && type != typeof(string) && type != typeof(AnimationCurve) && type != typeof(Gradient))
            {
                if (IsNullReference(node, value))
                {
                    return "nullReference";
                }
            }

            return "none";
        }

        /// <summary>
        /// An object reference is null as its SerializedProperty reads it. The C# field can still hold the wrapper of an asset the dump
        /// unloaded to put back what an earlier target's drawing healed (Decisions.md Q28, GoldenMasterDirtySnapshot): that wrapper compares
        /// null while the reference resolves. Only a node without a SerializedProperty (a reflected member) reads its C# value.
        /// </summary>
        private static bool IsNullReference(QuetzProperty node, object value)
        {
            SerializedProperty property = node.SerializedProperty;
            if (property != null && property.propertyType == SerializedPropertyType.ObjectReference)
            {
                return property.objectReferenceValue == null;
            }

            return value == null || (value is Object unityObject && unityObject == null);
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

        /// <summary>A table and an inline editor record no children (Decisions.md, L25, L26): Odin records none for them.</summary>
        private static bool RecordsChildren(QuetzProperty node)
        {
            return node.Kind != PropertyKind.InlineEditor && !(node.Kind == PropertyKind.List && node.List != null && node.List.Settings.IsTable);
        }

        private static void ExpandDrawn(QuetzProperty node, ExpansionOverlay overlay, List<QuetzProperty> opened)
        {
            if (!IsDrawn(node) || node.Kind == PropertyKind.InlineEditor)
            {
                return;
            }

            IReadOnlyList<QuetzProperty> children = node.Children;
            if (children.Count > 0 && !node.State.Expanded && !overlay.IsOpen(node.Path, PropertyState.DefaultOpen(node)))
            {
                overlay.SetOpen(node.Path, true);
                opened.Add(node);
            }

            if (!RecordsChildren(node))
            {
                // A table opens as Odin's does (Decisions.md, L26); its rows draw no foldouts and are not recorded.
                return;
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
                if (children != null && RecordsChildren(node))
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