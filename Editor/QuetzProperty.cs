using System;
using System.Collections.Generic;
using System.Reflection;
using PD.QuetzInspector.Editor.Drawing;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.State.Messages;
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

        /// <summary>The steps from the root object to this node's live parent; built on first use (PropertyPathWalker).</summary>
        internal NodePath ParentPath;

        internal bool ParentPathResolved;

        /// <summary>The compiled read of <see cref="ParentPath"/> with its indices bound (CompiledAccessors); built on first use, null when the path is.</summary>
        internal ExpressionReader<object> ParentReader;

        internal bool ParentReaderResolved;

        /// <summary>A LabelText given as "$member" or "@expression": evaluated on Layout (PropertyState); null for a literal label.</summary>
        internal StringSlot LabelSlot;

        /// <summary>A PropertyTooltip given as "$member" or "@expression": evaluated on Layout (PropertyState); null for a literal tooltip.</summary>
        internal StringSlot TooltipSlot;

        /// <summary>The "$"/"@" texts of the member's Title and SuffixLabel attributes, evaluated on Layout; null when all are literal.</summary>
        internal AttributeTexts Texts;

        /// <summary>A SuffixLabel beside the field (not an overlay): the field's row takes a right margin of 4 (BlockMargins).</summary>
        internal bool HasSuffix;

        /// <summary>The node's message sources (InfoBox, the validators, resolver faults), refilled into State.Messages on Layout; null when none.</summary>
        internal MessageSet MessageSources;

        /// <summary>MinValue/MaxValue on a numeric scalar or vector: the write sites clamp edits with it (Decisions.md, D1); null when none.</summary>
        internal ClampRule Clamp;

        /// <summary>
        /// AssetSelector draws the member (Decisions.md Q18): the recorder writes its label as hidden, as Odin records it, while the label is
        /// drawn.
        /// </summary>
        internal bool RecordsLabelHidden;

        /// <summary>The ValueDropdown getter of a member ValueDropdown draws (Q17); null otherwise.</summary>
        internal ValueSlot DropdownGetter;

        /// <summary>Why the last read of the ValueDropdown items failed, or null: a resolver fault, tier 0 of the node's messages.</summary>
        internal string DropdownFault;

        /// <summary>An element node's index in its list; -1 for any other node.</summary>
        internal int ElementIndex = -1;

        /// <summary>The list an element node belongs to (also its Parent); null for any other node.</summary>
        internal QuetzProperty ElementOf;

        /// <summary>A list node's settings and the size it was built with; null for any other kind.</summary>
        internal ListInfo List;

        /// <summary>A managed-reference node's runtime type and the reference it was built with; null for any other kind.</summary>
        internal ManagedInfo Managed;

        /// <summary>An inline-editor node's attribute and nested-tree state; null for any other kind.</summary>
        internal InlineInfo Inline;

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

        /// <summary>Whether the node is drawn in a list's row, at any depth, also through an inline editor.</summary>
        internal bool IsInRow()
        {
            for (QuetzProperty node = this; node != null; node = node.Parent ?? node.Tree.Host?.Node)
            {
                if (node.ElementOf != null)
                {
                    return true;
                }
            }

            return false;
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

        /// <summary>
        /// The node's structure changed (a list's size, a managed reference): its children are dropped and rebuilt on their next access, and a
        /// list or managed reference takes its new shape as its baseline on the next Layout without counting it as an outside change
        /// (ShapeCheck).
        /// </summary>
        internal void InvalidateChildren()
        {
            children = null;
            List?.ClearBaseline();
            Managed?.ClearBaseline();
            Tree.BumpStructureVersion();
        }
    }
}