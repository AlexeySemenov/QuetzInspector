using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Drawing.ManagedReferences;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Utilities;
using PD.QuetzInspector.Editor.Values.ManagedReferences;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Popups
{
    /// <summary>
    /// Picks the type of a managed reference (Decisions.md, Q37): a flat, searchable popup of the candidate types with None first, below an
    /// activator rect. <see cref="Open"/> reports the pick (null for None) and nothing on Escape or close; <see cref="ChangeType"/> is the
    /// context menu's Change Type for a node: the picker opens below the node's type cell (its header row when the header draws none) and the
    /// pick is written on every target.
    /// </summary>
    internal static class TypePicker
    {
        /// <summary>Opens the candidates for <paramref name="node"/>'s field (an element's for a list) and calls <paramref name="onPicked"/> once on a pick; ends the GUI event.</summary>
        public static void Open(Rect activatorRect, QuetzProperty node, Action<Type> onPicked)
        {
            if (node == null || onPicked == null)
            {
                return;
            }

            Type fieldType = FieldType(node);
            if (fieldType == null)
            {
                InvokeGuard.LogOnce("type-picker:" + TypeNames.Format(node.Tree.RootType) + "." + node.Path,
                    $"{TypeNames.Format(node.Tree.RootType)}.{node.Path}: the declared type of the managed reference is not known; no type can be picked.");
                return;
            }

            IReadOnlyList<Type> candidates = ManagedReferenceCandidates.For(fieldType);
            bool reference = node.Kind == PropertyKind.ManagedReference && node.Managed != null;
            Type current = reference ? node.Managed.ValueType : null;
            bool noneIsCurrent = reference && node.Managed.Shape == ManagedShape.Null;
            TypePopup.Show(activatorRect, candidates, current, noneIsCurrent, onPicked);
        }

        /// <summary>
        /// The context menu's Change Type on <paramref name="node"/>: opens the picker below the node's type cell and writes the picked type on
        /// every target. Outside a GUI pass (a menu callback without one) the node's next Layout opens it.
        /// </summary>
        public static void ChangeType(QuetzProperty node)
        {
            ManagedInfo info = node?.Managed;
            if (info == null || node.Tree.IsDisposed)
            {
                return;
            }

            if (Event.current == null)
            {
                info.PickPending = true;
                node.Tree.RequestRepaint();
                return;
            }

            OpenAtTypeCell(node);
        }

        /// <summary>Opens the picker below the node's type cell, or its header row without one, as the last Repaint placed it; ends the GUI event.</summary>
        internal static void OpenAtTypeCell(QuetzProperty node)
        {
            ManagedInfo info = node.Managed;
            info.PickPending = false;
            Rect activator = GUIUtility.ScreenToGUIRect(info.TypeCellScreenRect);
            Open(activator, node, type => ManagedReferenceWriter.SetType(node, type));
        }

        /// <summary>The declared type a pick must fit: a list's element type, a reference's own declared type.</summary>
        private static Type FieldType(QuetzProperty node)
        {
            if (node.Kind == PropertyKind.List)
            {
                return node.List?.ElementType;
            }

            return node.ValueType;
        }
    }
}