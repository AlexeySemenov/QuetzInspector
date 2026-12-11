using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Drawing.InlineEditors;
using PD.QuetzInspector.Editor.Drawing.Lists;
using PD.QuetzInspector.Editor.Drawing.ManagedReferences;
using PD.QuetzInspector.Editor.Drawing.Tables;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.State.Messages;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Utilities;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.State
{
    /// <summary>
    /// What a node looks like this frame. <see cref="Refresh"/> runs on Layout only; every other event reuses it. Drawing and the
    /// golden-master recorder read the same instance.
    /// </summary>
    internal sealed class PropertyState
    {
        /// <summary>ShowIf/HideIf on the first target's live parent (Q04, Q34); an @ condition leaves it true (Decisions.md, K3).</summary>
        public bool Visible = true;

        /// <summary>The member's own EnableIf/DisableIf only: recorded as enabled (GoldenMaster.md, The recorder).</summary>
        public bool OwnEnabled = true;

        /// <summary>False under ReadOnly and for a get-only reflected member.</summary>
        public bool Editable = true;

        /// <summary>GUI.enabled while the node drew, set on Repaint: recorded as guiEnabled.</summary>
        public bool GuiEnabled;

        /// <summary>The drawing value, from the expansion store or the overlay, taken on Layout.</summary>
        public bool Expanded;

        /// <summary>The node shows a mixed value: for a list a length that differs between the targets, for a managed reference a runtime type (Q34).</summary>
        public bool IsMixed;

        /// <summary>The value differs between the targets anywhere inside it: a list's elements or a managed reference's members count (D5, K19).</summary>
        public bool ValuesDiffer;

        public readonly GUIContent Label = new GUIContent();

        public bool LabelHidden;

        /// <summary>Per target, reflected nodes only, read on Layout through InvokeGuard.</summary>
        public object[] ReflectedValues;

        /// <summary>A getter or resolver failure, drawn as an error box instead of the field.</summary>
        public string Fault;

        /// <summary>Repaint only: the node's whole block (decorators included); zero when hidden.</summary>
        public Rect LastDrawnRect;

        /// <summary>Incremented on Repaint, also for a hidden member (GoldenMaster.md, The recorder).</summary>
        public int DrawCount;

        /// <summary>The block width of the previous Repaint: GUILayout has no width during Layout, when a HorizontalGroup lays out its columns.</summary>
        public float LastBlockWidth;

        /// <summary>The node's messages of this frame (Decisions.md Q05), refilled on every Layout; nothing is cached across Layouts.</summary>
        public readonly MessageBuffer Messages = new MessageBuffer();

        private static readonly GuardedEquals guardedEquals = new GuardedEquals();

        // The node's root type and path never change, and Layout reads the store for every reachable node.
        private string expansionKey;
        private string equalsKey;

        public void Refresh(QuetzProperty node)
        {
            bool visible = true;
            bool ownEnabled = true;
            bool editable = true;
            if (node.Conditions != null)
            {
                node.Conditions.Evaluate(node, out visible, out ownEnabled);
                editable = !node.Conditions.ReadOnly;
            }

            if (node.Kind == PropertyKind.Reflected && node.Member != null && node.Member.IsGetOnly)
            {
                editable = false;
            }

            Visible = visible;
            OwnEnabled = ownEnabled;
            Editable = editable;
            if (node.Kind == PropertyKind.Reflected)
            {
                ReadReflectedValues(node);
            }

            IsMixed = ComputeMixed(node);
            ValuesDiffer = IsMixed || (IsCollection(node.Kind) && node.Tree.DiffersAcrossTargets(node.SerializedProperty));
            Expanded = ReadExpanded(node);
            if (node.LabelSlot != null || node.TooltipSlot != null)
            {
                RefreshLabel(node);
            }

            if (Visible && node.Texts != null)
            {
                // Title and SuffixLabel texts are drawn only on a visible member.
                PropertyPathWalker.TryGetParent(node, 0, out object parent);
                node.Texts.Refresh(parent);
            }

            Messages.Clear();
            if (Visible && Fault == null && node.MessageSources != null)
            {
                // Every source, every Layout, no cached result and no write (Decisions.md Q06). A getter fault draws its error box instead.
                node.MessageSources.Collect(node, Messages);
            }
        }

        /// <summary>A "$" or "@" LabelText or PropertyTooltip, on the first target's parent; a fault keeps the text the node had.</summary>
        private void RefreshLabel(QuetzProperty node)
        {
            PropertyPathWalker.TryGetParent(node, 0, out object parent);
            if (node.LabelSlot != null && !LabelHidden && node.LabelSlot.TryEvaluate(parent, out string text, out _) && !string.Equals(Label.text, text, StringComparison.Ordinal))
            {
                Label.text = text;
            }

            if (node.TooltipSlot != null && node.TooltipSlot.TryEvaluate(parent, out string tooltip, out _) && !string.Equals(Label.tooltip, tooltip, StringComparison.Ordinal))
            {
                Label.tooltip = tooltip;
            }
        }

        public static string ExpansionKey(QuetzProperty node)
        {
            PropertyState state = node.State;
            return state.expansionKey ?? (state.expansionKey = ExpansionStore.Key(node.Tree.RootType, node.Path));
        }

        public static bool ReadExpanded(QuetzProperty node)
        {
            if (node.Kind == PropertyKind.List && node.List != null && !node.List.Settings.ShowFoldout)
            {
                // A list without a foldout is always open.
                return true;
            }

            bool defaultOpen = DefaultOpen(node);
            ExpansionOverlay overlay = node.Tree.Overlay;
            return overlay != null ? overlay.IsOpen(node.Path, defaultOpen) : ExpansionStore.IsOpen(ExpansionKey(node), defaultOpen);
        }

        /// <summary>The node's state before anyone toggled it: a list's DefaultExpandedState, an InlineEditor's Expanded; collapsed otherwise.</summary>
        public static bool DefaultOpen(QuetzProperty node)
        {
            switch (node.Kind)
            {
                case PropertyKind.List:
                    return node.List != null && node.List.Settings.DefaultOpen;
                case PropertyKind.InlineEditor:
                    return node.Inline?.Attribute != null && node.Inline.Attribute.Expanded;
                default:
                    return false;
            }
        }

        /// <summary>A foldout click: the store (or overlay) changes now, <see cref="Expanded"/> follows on the next Layout.</summary>
        public static void SetExpanded(QuetzProperty node, bool expanded)
        {
            ExpansionOverlay overlay = node.Tree.Overlay;
            if (overlay != null)
            {
                overlay.SetOpen(node.Path, expanded);
            }
            else
            {
                ExpansionStore.SetOpen(ExpansionKey(node), expanded);
            }

            node.Tree.RequestRepaint();
        }

        private void ReadReflectedValues(QuetzProperty node)
        {
            int count = node.Tree.Targets.Length;
            if (ReflectedValues == null || ReflectedValues.Length != count)
            {
                ReflectedValues = new object[count];
            }

            Fault = null;
            for (int i = 0; i < count; i++)
            {
                if (!PropertyPathWalker.TryGetValue(node, i, out object value, out string fault))
                {
                    ReflectedValues[i] = null;
                    if (fault != null)
                    {
                        Fault = fault;
                    }

                    continue;
                }

                ReflectedValues[i] = value;
            }
        }

        private bool ComputeMixed(QuetzProperty node)
        {
            SerializedProperty property = node.SerializedProperty;
            if (node.Kind == PropertyKind.Reflected)
            {
                if (ReflectedValues == null || ReflectedValues.Length < 2)
                {
                    return false;
                }

                for (int i = 1; i < ReflectedValues.Length; i++)
                {
                    if (!SameValue(node, ReflectedValues[0], ReflectedValues[i]))
                    {
                        return true;
                    }
                }

                return false;
            }

            if (property == null || node.Kind == PropertyKind.Group || node.Kind == PropertyKind.Method || node.Tree.Targets.Length < 2)
            {
                return false;
            }

            switch (node.Kind)
            {
                case PropertyKind.RectPart:
                    return node.ComponentCount > 0 && AnyComponentMixed(node);
                case PropertyKind.List:
                    // Q34: a list is mixed when its length differs between the targets. Array.size's own flag also reads true for equal lengths
                    // whose elements differ, so the lengths are compared.
                    return property.hasMultipleDifferentValues && LengthsDiffer(node);
                case PropertyKind.ManagedReference:
                    // Q34: a managed reference is mixed when its runtime type differs between the targets.
                    return property.hasMultipleDifferentValues && TypesDiffer(node);
                case PropertyKind.Composite when node.ValueType != null && node.ValueType.IsValueType:
                    // Odin compares a struct by its Equals: equal data in different instances of its reference fields (arrays, classes) differ.
                    return node.Tree.DiffersAcrossTargets(property) || StructValuesDiffer(node);
                default:
                    return node.Tree.DiffersAcrossTargets(property);
            }
        }

        /// <summary>Whether a struct's boxed values differ between the targets by the struct's own Equals.</summary>
        private bool StructValuesDiffer(QuetzProperty node)
        {
            if (!PropertyPathWalker.TryGetValue(node, 0, out object first))
            {
                return false;
            }

            int count = node.Tree.Targets.Length;
            for (int i = 1; i < count; i++)
            {
                if (PropertyPathWalker.TryGetValue(node, i, out object other) && !SameValue(node, first, other))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsCollection(PropertyKind kind)
        {
            return kind == PropertyKind.List || kind == PropertyKind.ManagedReference || kind == PropertyKind.InlineEditor;
        }

        private static bool LengthsDiffer(QuetzProperty node)
        {
            int count = node.Tree.Targets.Length;
            int first = ListInfo.LiveCount(node, 0);
            for (int i = 1; i < count; i++)
            {
                if (ListInfo.LiveCount(node, i) != first)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Whether the runtime types of a managed reference's values differ between the targets (null counts as a type).</summary>
        private static bool TypesDiffer(QuetzProperty node)
        {
            int count = node.Tree.Targets.Length;
            PropertyPathWalker.TryGetValue(node, 0, out object first);
            Type firstType = first?.GetType();
            for (int i = 1; i < count; i++)
            {
                PropertyPathWalker.TryGetValue(node, i, out object other);
                if (other?.GetType() != firstType)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool AnyComponentMixed(QuetzProperty node)
        {
            List<QuetzProperty> children = node.BuiltChildren;
            if (children == null)
            {
                return false;
            }

            foreach (QuetzProperty child in children)
            {
                if (node.Tree.DiffersAcrossTargets(child.SerializedProperty))
                {
                    return true;
                }
            }

            return false;
        }

        private bool SameValue(QuetzProperty node, object a, object b)
        {
            if (ReferenceEquals(a, b))
            {
                return true;
            }

            if (a is Object || b is Object)
            {
                // Unity objects compare by reference, with Unity's null check.
                return a as Object == b as Object;
            }

            if (a == null || b == null)
            {
                return false;
            }

            Type type = a.GetType();
            if (type.IsPrimitive || type.IsEnum || a is string || a is decimal)
            {
                return a.Equals(b);
            }

            // The value's own Equals is project code: a comparison that throws reads as mixed.
            equalsKey = equalsKey ?? "equals:" + TypeNames.Format(node.Member?.Member?.DeclaringType) + "." + node.Name;
            return guardedEquals.TryCompare(a, b, equalsKey, out bool same) && same;
        }

        /// <summary>object.Equals inside InvokeGuard through a delegate made once, so a Layout allocates no closure.</summary>
        private sealed class GuardedEquals
        {
            private readonly Func<bool> call;
            private object left;
            private object right;

            public GuardedEquals()
            {
                call = Call;
            }

            public bool TryCompare(object a, object b, string key, out bool same)
            {
                left = a;
                right = b;
                bool succeeded = InvokeGuard.TryGet(call, key, out same);
                left = null;
                right = null;
                return succeeded;
            }

            private bool Call()
            {
                object a = left;
                object b = right;
                return Equals(a, b);
            }
        }
    }

    /// <summary>
    /// Refreshes the state of every node a draw can reach, on Layout: collapsed subtrees and children of hidden nodes are skipped, except that
    /// their built lists and managed references still follow a shape change (ShapeCheck).
    /// </summary>
    internal static class StateRefresher
    {
        public static void Refresh(QuetzPropertyTree tree)
        {
            IReadOnlyList<QuetzProperty> roots = tree.RootProperties;
            for (int i = 0; i < roots.Count; i++)
            {
                Refresh(roots[i]);
            }
        }

        public static void Refresh(QuetzProperty node)
        {
            ShapeCheck.Refresh(node);
            node.State.Refresh(node);
            if (!node.State.Visible || !DrawsChildren(node))
            {
                // Built nodes below stay built: a list or reference among them that changed shape drops its children now, before the undo
                // signatures read them (Decisions.md, K26).
                ShapeCheck.RefreshBuiltBelow(node);
                return;
            }

            IReadOnlyList<QuetzProperty> children = node.Children;
            for (int i = 0; i < children.Count; i++)
            {
                Refresh(children[i]);
            }
        }

        /// <summary>Whether a draw of this node can draw its children this frame.</summary>
        public static bool DrawsChildren(QuetzProperty node)
        {
            switch (node.Kind)
            {
                case PropertyKind.Vector:
                case PropertyKind.RectPart:
                case PropertyKind.Group:
                    return true;
                case PropertyKind.Composite:
                    return node.IsInline || node.State.Expanded;
                case PropertyKind.RectFoldout:
                    return node.State.Expanded;
                case PropertyKind.List:
                    return node.List != null && node.List.Settings.IsTable ? TableListDrawer.DrawsChildren(node) : ListDrawer.DrawsChildren(node);
                case PropertyKind.ManagedReference:
                    return ManagedReferenceDrawer.DrawsChildren(node);
                case PropertyKind.InlineEditor:
                    // An inline editor draws its own nested tree, never children of this one.
                    return InlineEditorDrawer.DrawsChildren(node);
                default:
                    return false;
            }
        }
    }
}