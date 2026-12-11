using System.Collections.Generic;
using PD.QuetzInspector.Editor.Values;
using UnityEditor;

namespace PD.QuetzInspector.Editor.Tree
{
    /// <summary>
    /// On Layout, before a node's state refresh on the same walk: a list whose smallest size over the targets is no longer the size its children
    /// were built with, or a managed reference whose id on target 0 is no longer the one they were built for, drops its children and is
    /// handed to OutsideChanges (Decisions.md, K26), which decides whether the change runs handlers. The walk also checks the built nodes it
    /// does not visit (below a collapsed or hidden node), so no node whose property is gone stays built. The first check after Quetz's own
    /// write (InvalidateChildren) takes the shape as the baseline silently; building the children takes it too. Reads only cached properties;
    /// allocates nothing.
    /// </summary>
    internal static class ShapeCheck
    {
        /// <summary>
        /// The built nodes below <paramref name="node"/>, which the state walk skips (a collapsed or hidden ancestor): every list and managed
        /// reference among them is checked parent first, and nothing below one that dropped its children is visited. Unity throws on any use of
        /// a gone element's or member's property, and the undo signatures read the watched ones on every Layout (Decisions.md, K26, A3).
        /// </summary>
        public static void RefreshBuiltBelow(QuetzProperty node)
        {
            List<QuetzProperty> children = node.BuiltChildren;
            if (children == null)
            {
                return;
            }

            for (int i = 0; i < children.Count; i++)
            {
                QuetzProperty child = children[i];
                Refresh(child);
                RefreshBuiltBelow(child);
            }
        }

        public static void Refresh(QuetzProperty node)
        {
            switch (node.Kind)
            {
                case PropertyKind.List:
                    RefreshList(node);
                    break;
                case PropertyKind.ManagedReference:
                    RefreshManaged(node);
                    break;
            }
        }

        private static void RefreshList(QuetzProperty node)
        {
            ListInfo list = node.List;
            SerializedProperty property = node.SerializedProperty;
            if (list == null || property == null)
            {
                return;
            }

            // With several targets Unity reports the smallest size.
            int size = property.arraySize;
            if (!list.HasBaseline)
            {
                list.BuiltCount = size;
                list.HasBaseline = true;
                return;
            }

            if (size == list.BuiltCount)
            {
                return;
            }

            bool grew = size > list.BuiltCount;
            node.InvalidateChildren();
            list.BuiltCount = size;
            list.HasBaseline = true;
            OutsideChanges.Report(node, grew);
        }

        private static void RefreshManaged(QuetzProperty node)
        {
            ManagedInfo managed = node.Managed;
            SerializedProperty property = node.SerializedProperty;
            if (managed == null || property == null)
            {
                return;
            }

            long rid = property.managedReferenceId;
            if (!managed.HasBaseline)
            {
                managed.BuiltRid = rid;
                managed.HasBaseline = true;
                return;
            }

            if (rid == managed.BuiltRid)
            {
                return;
            }

            node.InvalidateChildren();
            managed.BuiltRid = rid;
            managed.HasBaseline = true;
            OutsideChanges.Report(node, false);
        }
    }
}