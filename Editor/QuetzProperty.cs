using System;
using System.Collections.Generic;
using System.Reflection;
using PD.QuetzInspector.Editor.Drawing;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Unity;
using PD.QuetzInspector.Editor.Values;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor
{
    /// <summary>One member in a <see cref="QuetzPropertyTree"/>.</summary>
    public sealed class QuetzProperty
    {
        private readonly Attribute[] attributes;
        private List<QuetzProperty> children;
        private QuetzValueEntry valueEntry;
        private bool valueEntryCreated;
        private int index;

        internal PropertyKind Kind;
        internal MemberEntry Member;
        internal PropertyGroupAttribute Group;
        internal int Depth;
        internal Type ValueType;
        internal string UnityPath;
        internal string RecordKind;
        internal UnityDrawerInfo UnityDrawer;
        internal ConditionSet Conditions;

        /// <summary>The node's drawer chain (DrawerChainFactory), built on its first draw.</summary>
        internal DrawerLink Chain;

        internal readonly PropertyState State = new PropertyState();

        /// <summary>Composite drawn without a foldout ([InlineProperty] on the member or its type): children always drawn.</summary>
        internal bool IsInline;

        /// <summary>Vector rows and Rect parts: how many component children they have.</summary>
        internal int ComponentCount;

        /// <summary>A vector or Rect-part component: drawn and recorded by its row, never by PropertyDrawing.</summary>
        internal bool IsComponent;

        /// <summary>The path of the nearest member: a group node's owner path, the node's own path otherwise.</summary>
        internal string MemberPath;

        /// <summary>The fields from the root object to this node's live parent; built on first use (PropertyPathWalker).</summary>
        internal FieldInfo[] ParentChain;

        internal bool ParentChainResolved;

        internal QuetzProperty(QuetzPropertyTree tree, QuetzProperty parent, string name, string path, int index, Attribute[] attributes, SerializedProperty serializedProperty)
        {
            Tree = tree;
            Parent = parent;
            Name = name;
            Path = path;
            this.index = index;
            this.attributes = attributes ?? Array.Empty<Attribute>();
            SerializedProperty = serializedProperty;
        }

        public QuetzPropertyTree Tree { get; }

        public QuetzProperty Parent { get; }

        /// <summary>The child nodes, built on first access.</summary>
        public IReadOnlyList<QuetzProperty> Children
        {
            get
            {
                if (children == null)
                {
                    children = new List<QuetzProperty>();
                    TreeBuilder.BuildChildren(this, children);
                    Tree.BumpStructureVersion();
                }

                return children;
            }
        }

        public string Name { get; }

        public string Path { get; }

        public GUIContent Label
        {
            get => State.Label;
            internal set
            {
                State.Label.text = value?.text ?? string.Empty;
                State.Label.tooltip = value?.tooltip ?? string.Empty;
                State.Label.image = value?.image;
            }
        }

        public int Index => index;

        public QuetzValueEntry ValueEntry
        {
            get
            {
                if (!valueEntryCreated)
                {
                    valueEntryCreated = true;
                    valueEntry = ValueEntryFactory.Create(this);
                }

                return valueEntry;
            }
            internal set
            {
                valueEntryCreated = true;
                valueEntry = value;
            }
        }

        public IReadOnlyList<Attribute> Attributes => attributes;

        public SerializedProperty SerializedProperty { get; }

        internal bool HasBuiltChildren => children != null;

        /// <summary>The built children without building them: empty until <see cref="Children"/> was read.</summary>
        internal List<QuetzProperty> BuiltChildren => children;

        internal Attribute[] AttributeArray => attributes;

        public T GetAttribute<T>() where T : Attribute
        {
            foreach (Attribute attribute in attributes)
            {
                if (attribute is T typed)
                {
                    return typed;
                }
            }

            return null;
        }

        internal void SetIndex(int value)
        {
            index = value;
        }

        /// <summary>Children built together with their owner (a group's members).</summary>
        internal void AdoptChildren(List<QuetzProperty> built)
        {
            children = built;
        }

        /// <summary>Drops the built children so the next access rebuilds them (abort rule on Layout).</summary>
        internal void ResetChildren()
        {
            children = null;
        }
    }
}