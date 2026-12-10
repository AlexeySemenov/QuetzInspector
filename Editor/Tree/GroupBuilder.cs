using System;
using System.Collections.Generic;
using UnityEditor;

namespace PD.QuetzInspector.Editor.Tree
{
    /// <summary>A member waiting to become a node: its entry and, for serialized members, its property.</summary>
    internal readonly struct MemberCandidate
    {
        public readonly MemberEntry Entry;
        public readonly SerializedProperty Property;

        public MemberCandidate(MemberEntry entry, SerializedProperty property)
        {
            Entry = entry;
            Property = property;
        }
    }

    /// <summary>
    /// Places sorted members into group nodes. A member goes into its deepest group path; a path segment no
    /// attribute declares is created with the kind of the first attribute that names it. A group sits where its first member sits,
    /// later members join it in sorted order, subgroups nest by path prefix. The group's attribute is the first that declared its id.
    /// </summary>
    internal static class GroupBuilder
    {
        public static void Arrange(QuetzPropertyTree tree, QuetzProperty owner, List<MemberCandidate> sorted, List<QuetzProperty> output, int depth,
            string ownerMemberPath, string ownerUnityPath)
        {
            List<Slot> top = new List<Slot>();
            Dictionary<string, GroupSlot> groups = new Dictionary<string, GroupSlot>(StringComparer.Ordinal);
            foreach (MemberCandidate candidate in sorted)
            {
                PropertyGroupAttribute deepest = DeepestGroup(candidate.Entry);
                if (deepest == null)
                {
                    top.Add(new Slot(candidate));
                    continue;
                }

                List<Slot> container = top;
                string[] segments = deepest.GroupID.Split('/');
                string prefix = null;
                for (int i = 0; i < segments.Length; i++)
                {
                    prefix = i == 0 ? segments[0] : prefix + "/" + segments[i];
                    PropertyGroupAttribute declaring = Declaring(candidate.Entry, prefix);
                    if (!groups.TryGetValue(prefix, out GroupSlot group))
                    {
                        group = new GroupSlot(prefix, declaring ?? deepest, declaring != null);
                        groups.Add(prefix, group);
                        container.Add(new Slot(group));
                    }
                    else if (!group.Declared && declaring != null)
                    {
                        group.Attribute = declaring;
                        group.Declared = true;
                    }

                    container = group.Items;
                }

                container.Add(new Slot(candidate));
            }

            CreateNodes(tree, owner, top, output, depth, ownerMemberPath, ownerUnityPath);
        }

        private static void CreateNodes(QuetzPropertyTree tree, QuetzProperty parent, List<Slot> slots, List<QuetzProperty> output, int depth,
            string ownerMemberPath, string ownerUnityPath)
        {
            for (int i = 0; i < slots.Count; i++)
            {
                Slot slot = slots[i];
                if (slot.Group == null)
                {
                    output.Add(TreeBuilder.CreateMemberNode(tree, parent, slot.Member, depth, i, ownerMemberPath));
                    continue;
                }

                QuetzProperty group = TreeBuilder.CreateGroupNode(tree, parent, slot.Group.Attribute, slot.Group.Id, depth, i, ownerMemberPath, ownerUnityPath);
                List<QuetzProperty> members = new List<QuetzProperty>(slot.Group.Items.Count);
                CreateNodes(tree, group, slot.Group.Items, members, depth + 1, ownerMemberPath, ownerUnityPath);
                group.AdoptChildren(members);
                output.Add(group);
            }
        }

        /// <summary>The member's group attribute with the most path segments; the first of equals.</summary>
        private static PropertyGroupAttribute DeepestGroup(MemberEntry entry)
        {
            PropertyGroupAttribute deepest = null;
            int deepestSegments = 0;
            foreach (Attribute attribute in entry.Attributes)
            {
                if (!(attribute is PropertyGroupAttribute group) || string.IsNullOrEmpty(group.GroupID))
                {
                    continue;
                }

                int segments = 1;
                foreach (char c in group.GroupID)
                {
                    segments += c == '/' ? 1 : 0;
                }

                if (segments > deepestSegments)
                {
                    deepest = group;
                    deepestSegments = segments;
                }
            }

            return deepest;
        }

        private static PropertyGroupAttribute Declaring(MemberEntry entry, string id)
        {
            foreach (Attribute attribute in entry.Attributes)
            {
                if (attribute is PropertyGroupAttribute group && group.GroupID == id)
                {
                    return group;
                }
            }

            return null;
        }

        private sealed class Slot
        {
            public readonly MemberCandidate Member;
            public readonly GroupSlot Group;

            public Slot(MemberCandidate member)
            {
                Member = member;
            }

            public Slot(GroupSlot group)
            {
                Group = group;
            }
        }

        private sealed class GroupSlot
        {
            public readonly string Id;
            public readonly List<Slot> Items = new List<Slot>();
            public PropertyGroupAttribute Attribute;
            public bool Declared;

            public GroupSlot(string id, PropertyGroupAttribute attribute, bool declared)
            {
                Id = id;
                Attribute = attribute;
                Declared = declared;
            }
        }
    }
}