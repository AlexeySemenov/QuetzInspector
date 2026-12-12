using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Diagnostics;
using PD.QuetzInspector.Editor.Drawing;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.State.Messages;
using PD.QuetzInspector.Editor.Values;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Tree
{
    /// <summary>
    /// Builds the root of a tree and, lazily, a node's children. The root is the iterator's visible siblings after m_Script,
    /// joined to their FieldInfos, plus the type's [ShowInInspector] members and buttons, sorted by Q01 and placed into groups. A list's
    /// children are its elements, each on the list's shared element entry (ElementEntries); a managed reference's are the members of the
    /// runtime type of target 0's value.
    /// </summary>
    internal static class TreeBuilder
    {
        private const string ScriptPath = "m_Script";
        private static readonly string[] vectorComponents = { "x", "y", "z", "w" };
        private static readonly string[] positionComponents = { "x", "y" };
        private static readonly string[] sizeComponents = { "width", "height" };

        /// <summary>Fills <paramref name="roots"/> and returns m_Script's property (drawn by the Script row, never a node), or null.</summary>
        public static SerializedProperty BuildRoot(QuetzPropertyTree tree, List<QuetzProperty> roots)
        {
            SerializedObject serializedObject = tree.UnitySerializedObject;
            TypeMembers members = TypeMembers.Get(tree.RootType);
            List<MemberCandidate> candidates = new List<MemberCandidate>();
            HashSet<string> yielded = new HashSet<string>(StringComparer.Ordinal);
            SerializedProperty script = null;
            SerializedProperty iterator = serializedObject.GetIterator();
            bool enterChildren = true;
            int iteratorIndex = 0;
            while (iterator.NextVisible(enterChildren))
            {
                enterChildren = false;
                if (iteratorIndex == 0 && iterator.propertyPath == ScriptPath)
                {
                    script = iterator.Copy();
                    iteratorIndex++;
                    continue;
                }

                SerializedProperty property = iterator.Copy();
                yielded.Add(property.name);
                candidates.Add(new MemberCandidate(SerializedEntry(members, property, iteratorIndex), property));
                iteratorIndex++;
            }

            AddReflectedAndButtons(members, yielded, candidates);
            MemberOrdering.StableSort(candidates, candidate => candidate.Entry);
            GroupBuilder.Arrange(tree, null, candidates, roots, 0, string.Empty, string.Empty);
            return script;
        }

        /// <summary>The children of <paramref name="node"/>, built on first access of QuetzProperty.Children.</summary>
        public static void BuildChildren(QuetzProperty node, List<QuetzProperty> children)
        {
            switch (node.Kind)
            {
                case PropertyKind.Composite:
                    BuildCompositeChildren(node, node.ValueType, children);
                    break;
                case PropertyKind.List:
                    BuildElements(node, children);
                    break;
                case PropertyKind.ManagedReference:
                    BuildManagedChildren(node, children);
                    break;
                case PropertyKind.Vector:
                    BuildComponents(node, node.SerializedProperty, vectorComponents, node.ComponentCount, IsIntVector(node) ? typeof(int) : typeof(float), children);
                    break;
                case PropertyKind.RectFoldout:
                    children.Add(CreateRectPart(node, "position", "Position", 0));
                    children.Add(CreateRectPart(node, "size", "Size", 1));
                    break;
                case PropertyKind.RectPart:
                    BuildComponents(node, node.SerializedProperty, node.Name == "position" ? positionComponents : sizeComponents, 2, typeof(float), children);
                    break;
            }
        }

        public static QuetzProperty CreateMemberNode(QuetzPropertyTree tree, QuetzProperty parent, MemberCandidate candidate, int depth, int index,
            string ownerMemberPath)
        {
            MemberEntry entry = candidate.Entry;
            SerializedProperty property = candidate.Property;
            bool isMethod = entry.Category == MemberCategory.Method;
            string name = property != null ? property.name : entry.Name;
            string memberPath = Join(ownerMemberPath, name);
            QuetzProperty node = new QuetzProperty(tree, parent, name, isMethod ? memberPath + "()" : memberPath, index, entry.Attributes, property)
            {
                Member = entry,
                Depth = depth,
                ValueType = isMethod ? null : entry.ValueType,
                MemberPath = memberPath,
                UnityPath = property != null ? GoldenMasterFormat.NormalizeUnityPath(property.propertyPath) : memberPath
            };

            NodeClassifier.Classify(node);
            node.Conditions = ConditionSet.For(entry);
            LabelRules.ApplyMember(entry, property != null ? property.displayName : entry.NiceName, node.State.Label, out bool hidden);
            LabelRules.CreateSlots(node);
            node.State.LabelHidden = hidden;
            node.RecordsLabelHidden = NodeClassifier.DrawsAssetSelector(node);
            node.DropdownGetter = NodeClassifier.DropdownGetter(node);
            node.Clamp = ClampRule.For(node);
            node.MessageSources = MessageSet.For(node);
            return node;
        }

        /// <summary>
        /// Element <paramref name="index"/> of <paramref name="list"/> over <paramref name="element"/> (GetArrayElementAtIndex, build time only):
        /// named "[i]", on the list's element entry, classified like a member, its label hidden until the list drawer names it (Decisions.md,
        /// L22).
        /// </summary>
        public static QuetzProperty CreateElementNode(QuetzProperty list, int index, SerializedProperty element)
        {
            MemberEntry entry = ElementEntries.For(list.Member, list.ValueType);
            string name = "[" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]";
            QuetzProperty node = new QuetzProperty(list.Tree, list, name, list.Path + name, index, entry.Attributes, element)
            {
                Member = entry,
                Depth = list.Depth + 1,
                ValueType = entry.ValueType ?? NodeClassifier.NativeValueType(element),
                MemberPath = list.MemberPath + name,
                UnityPath = GoldenMasterFormat.NormalizeUnityPath(element.propertyPath),
                ElementIndex = index,
                ElementOf = list
            };

            NodeClassifier.Classify(node);
            node.Conditions = ConditionSet.For(entry);
            node.State.Label.text = string.Empty;
            node.State.LabelHidden = true;
            LabelRules.CreateSlots(node);
            node.RecordsLabelHidden = NodeClassifier.DrawsAssetSelector(node);
            node.DropdownGetter = NodeClassifier.DropdownGetter(node);
            node.Clamp = ClampRule.For(node);
            node.MessageSources = MessageSet.For(node);
            return node;
        }

        public static QuetzProperty CreateGroupNode(QuetzPropertyTree tree, QuetzProperty parent, PropertyGroupAttribute group, string groupId, int depth, int index,
            string ownerMemberPath, string ownerUnityPath)
        {
            QuetzProperty node = new QuetzProperty(tree, parent, "#" + groupId, GoldenMasterFormat.GroupPath(ownerMemberPath, groupId), index, new Attribute[] { group }, null)
            {
                Kind = PropertyKind.Group,
                RecordKind = GoldenMasterKinds.Group,
                Group = group,
                Depth = depth,
                MemberPath = ownerMemberPath,
                UnityPath = ownerUnityPath
            };

            int separator = groupId.LastIndexOf('/');
            node.State.Label.text = LabelRules.Nicify(separator >= 0 ? groupId.Substring(separator + 1) : groupId);
            return node;
        }

        /// <summary>The id of a group node: its path segment without the leading '#'.</summary>
        public static string GroupId(QuetzProperty group)
        {
            return group.Name.Length > 0 && group.Name[0] == '#' ? group.Name.Substring(1) : group.Name;
        }

        /// <summary>Whether <see cref="GroupId"/> of <paramref name="group"/> is <paramref name="id"/>, without making the id string (a draw asks it per column).</summary>
        public static bool HasGroupId(QuetzProperty group, string id)
        {
            if (id == null)
            {
                return false;
            }

            string name = group.Name;
            int start = name.Length > 0 && name[0] == '#' ? 1 : 0;
            return name.Length - start == id.Length && string.CompareOrdinal(name, start, id, 0, id.Length) == 0;
        }

        /// <summary>Every element of the list, by the smallest size over the targets; the elements' own children stay lazy.</summary>
        private static void BuildElements(QuetzProperty list, List<QuetzProperty> children)
        {
            SerializedProperty property = list.SerializedProperty;
            if (property == null)
            {
                return;
            }

            int count = property.arraySize;
            ListInfo info = list.List;
            if (info != null)
            {
                // The size the elements are built with is the one ShapeCheck compares against (Decisions.md, K26).
                info.BuiltCount = count;
                info.HasBaseline = true;
            }

            for (int i = 0; i < count; i++)
            {
                children.Add(CreateElementNode(list, i, property.GetArrayElementAtIndex(i)));
            }
        }

        /// <summary>The members of the runtime type of target 0's value, never of the declared type; none for a null reference.</summary>
        private static void BuildManagedChildren(QuetzProperty node, List<QuetzProperty> children)
        {
            ManagedInfo managed = node.Managed;
            PropertyPathWalker.TryGetValue(node, 0, out object value);
            Type runtimeType = value?.GetType();
            if (managed != null)
            {
                managed.RuntimeType = runtimeType;
                if (node.SerializedProperty != null)
                {
                    // The reference the members are built for is the one ShapeCheck compares against (Decisions.md, K26).
                    managed.BuiltRid = node.SerializedProperty.managedReferenceId;
                    managed.HasBaseline = true;
                }
            }

            if (runtimeType != null)
            {
                BuildCompositeChildren(node, runtimeType, children);
            }
        }

        private static void BuildCompositeChildren(QuetzProperty node, Type membersType, List<QuetzProperty> children)
        {
            SerializedProperty parentProperty = node.SerializedProperty;
            if (parentProperty == null)
            {
                return;
            }

            TypeMembers members = membersType != null ? TypeMembers.Get(membersType) : null;
            List<MemberCandidate> candidates = new List<MemberCandidate>();
            HashSet<string> yielded = new HashSet<string>(StringComparer.Ordinal);
            SerializedProperty iterator = parentProperty.Copy();
            SerializedProperty end = parentProperty.GetEndProperty();
            int iteratorIndex = 0;
            if (iterator.NextVisible(true))
            {
                do
                {
                    if (SerializedProperty.EqualContents(iterator, end))
                    {
                        break;
                    }

                    SerializedProperty property = iterator.Copy();
                    yielded.Add(property.name);
                    candidates.Add(new MemberCandidate(SerializedEntry(members, property, iteratorIndex), property));
                    iteratorIndex++;
                }
                while (iterator.NextVisible(false));
            }

            if (members != null)
            {
                AddReflectedAndButtons(members, yielded, candidates);
            }

            MemberOrdering.StableSort(candidates, candidate => candidate.Entry);
            GroupBuilder.Arrange(node.Tree, node, candidates, children, node.Depth + 1, node.MemberPath, node.UnityPath);
        }

        private static MemberEntry SerializedEntry(TypeMembers members, SerializedProperty property, int iteratorIndex)
        {
            if (members != null && members.TryGetSerializedField(property.name, out MemberEntry entry))
            {
                return entry;
            }

            return TypeMembers.CreateNative(property.name, property.displayName, NodeClassifier.NativeValueType(property), iteratorIndex);
        }

        private static void AddReflectedAndButtons(TypeMembers members, HashSet<string> yielded, List<MemberCandidate> candidates)
        {
            foreach (MemberEntry entry in members.Reflected)
            {
                if (!yielded.Contains(entry.Name))
                {
                    candidates.Add(new MemberCandidate(entry, null));
                }
            }

            foreach (MemberEntry entry in members.Buttons)
            {
                candidates.Add(new MemberCandidate(entry, null));
            }
        }

        private static QuetzProperty CreateRectPart(QuetzProperty rect, string name, string label, int index)
        {
            QuetzProperty part = new QuetzProperty(rect.Tree, rect, name, rect.Path + "." + name, index, Array.Empty<Attribute>(), rect.SerializedProperty)
            {
                Kind = PropertyKind.RectPart,
                RecordKind = GoldenMasterKinds.Value,
                Depth = rect.Depth + 1,
                ValueType = typeof(Vector2),
                ComponentCount = 2,
                MemberPath = rect.Path + "." + name,
                UnityPath = rect.UnityPath + "." + name
            };

            part.State.Label.text = label;
            return part;
        }

        private static void BuildComponents(QuetzProperty row, SerializedProperty owner, string[] names, int count, Type valueType, List<QuetzProperty> children)
        {
            if (owner == null)
            {
                return;
            }

            for (int i = 0; i < count && i < names.Length; i++)
            {
                SerializedProperty component = owner.FindPropertyRelative(names[i]);
                if (component == null)
                {
                    continue;
                }

                string name = vectorComponents[i];
                bool virtualPath = row.Kind == PropertyKind.RectPart;
                QuetzProperty node = new QuetzProperty(row.Tree, row, name, row.Path + "." + name, children.Count, Array.Empty<Attribute>(), component)
                {
                    Kind = PropertyKind.Leaf,
                    RecordKind = GoldenMasterKinds.Value,
                    Depth = row.Depth + 1,
                    ValueType = valueType,
                    IsComponent = true,
                    MemberPath = row.Path + "." + name,
                    UnityPath = virtualPath ? row.UnityPath + "." + name : GoldenMasterFormat.NormalizeUnityPath(component.propertyPath)
                };

                node.State.Label.text = LabelRules.ComponentLabel(i);
                children.Add(node);
            }
        }

        private static bool IsIntVector(QuetzProperty node)
        {
            SerializedPropertyType type = node.SerializedProperty.propertyType;
            return type == SerializedPropertyType.Vector2Int || type == SerializedPropertyType.Vector3Int;
        }

        private static string Join(string owner, string name)
        {
            return string.IsNullOrEmpty(owner) ? name : owner + "." + name;
        }
    }

    /// <summary>Whether every built node's property still resolves after a write outside the SerializedObject (the abort rule).</summary>
    internal static class StructureCheck
    {
        public static bool Holds(QuetzPropertyTree tree)
        {
            SerializedObject serializedObject = tree.UnitySerializedObject;
            foreach (QuetzProperty root in tree.RootProperties)
            {
                if (!Holds(serializedObject, root))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool Holds(SerializedObject serializedObject, QuetzProperty node)
        {
            SerializedProperty property = node.SerializedProperty;
            if (property != null && !node.IsComponent && node.Kind != PropertyKind.RectPart && serializedObject.FindProperty(property.propertyPath) == null)
            {
                return false;
            }

            List<QuetzProperty> children = node.BuiltChildren;
            if (children == null)
            {
                return true;
            }

            // A list that lost elements, or a managed reference that holds another object than its members were built for: Unity throws on any
            // use of the gone properties below them, so they are not asked (Decisions.md, K26).
            if (node.Kind == PropertyKind.List && property != null && property.isArray && property.arraySize < children.Count)
            {
                return false;
            }

            ManagedInfo managed = node.Managed;
            if (node.Kind == PropertyKind.ManagedReference && property != null && managed != null && managed.HasBaseline && property.managedReferenceId != managed.BuiltRid)
            {
                return false;
            }

            foreach (QuetzProperty child in children)
            {
                if (!Holds(serializedObject, child))
                {
                    return false;
                }
            }

            return true;
        }
    }
}