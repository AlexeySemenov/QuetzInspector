using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Diagnostics;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.State.Messages;
using PD.QuetzInspector.Editor.Values;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Tree
{
    /// <summary>
    /// Builds the root of a tree and, lazily, a node's children. The root is the iterator's visible siblings after m_Script,
    /// joined to their FieldInfos, plus the type's [ShowInInspector] members and buttons, sorted by Q01 and placed into groups.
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
                    BuildCompositeChildren(node, children);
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

        private static void BuildCompositeChildren(QuetzProperty node, List<QuetzProperty> children)
        {
            SerializedProperty parentProperty = node.SerializedProperty;
            if (parentProperty == null)
            {
                return;
            }

            TypeMembers members = node.ValueType != null ? TypeMembers.Get(node.ValueType) : null;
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