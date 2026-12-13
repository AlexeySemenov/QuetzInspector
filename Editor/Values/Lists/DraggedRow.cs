using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Drawing;
using PD.QuetzInspector.Editor.Tree;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Values.Lists
{
    /// <summary>
    /// What a row drag carries from its list: stable while the source tree rebuilds its nodes (Decisions.md, K38). It holds the tree, the list's path
    /// and the index, and per target what one walk over the row found when it was taken (<see cref="RowFacts"/>); never a node. What it is to each
    /// list it is dragged over is worked out once per list and per change of that list's objects, so a drag event does not work it out again.
    /// </summary>
    internal sealed class DraggedRow
    {
        private readonly Dictionary<QuetzProperty, RowRelation> relations = new Dictionary<QuetzProperty, RowRelation>();

        private DraggedRow(QuetzProperty list, int index, RowFacts[] facts)
        {
            Tree = list.Tree;
            ListPath = list.SerializedProperty.propertyPath;
            Index = index;
            ElementType = list.List.ElementType;
            Facts = facts;
            StaysInList = MenuItems.IsProjectOwned(list);
            foreach (RowFacts found in facts)
            {
                StaysInList |= found.BelongsToTarget;
            }

            MissingBelow = RowFacts.AnyMissing(Tree, ListPath, index + 1);
        }

        /// <summary>The source tree.</summary>
        public QuetzPropertyTree Tree { get; }

        /// <summary>The source list's serialized property path.</summary>
        public string ListPath { get; }

        public int Index { get; }

        /// <summary>The source list's declared element type.</summary>
        public Type ElementType { get; }

        /// <summary>The row on each target, in the tree's order.</summary>
        public RowFacts[] Facts { get; }

        public RowSlot Slot => Facts[0].Slot;

        /// <summary>
        /// A drop elsewhere adds a copy and the list keeps its row: the project owns the list's structure (K28), or the row's object is a sub-asset in
        /// the file of the list's own object.
        /// </summary>
        public bool StaysInList { get; }

        /// <summary>A row below holds, or may hold, a reference of a missing type, whose data would go with its index (D18): this one can only be copied.</summary>
        public bool MissingBelow { get; }

        /// <summary>The row's property path, as it was taken.</summary>
        public string ElementPath => RowPaths.Element(ListPath, Index);

        /// <summary>Whether the source can still be read and written: its tree is not disposed and every target lives.</summary>
        public bool IsAlive => !Tree.IsDisposed && Tree.TargetsAlive();

        /// <summary>Row <paramref name="index"/> of <paramref name="list"/>; null when it does not exist or cannot leave its list.</summary>
        public static DraggedRow Take(QuetzProperty list, int index)
        {
            if (list?.List == null || list.SerializedProperty == null || list.Tree.IsDisposed || !list.Tree.TargetsAlive())
            {
                return null;
            }

            Object[] targets = list.Tree.Targets;
            string listPath = list.SerializedProperty.propertyPath;
            RowFacts[] facts = new RowFacts[targets.Length];
            for (int i = 0; i < targets.Length; i++)
            {
                facts[i] = RowFacts.Read(targets[i], listPath, index);

                // D18: the data of a missing type stays only in a reference that keeps its place, so such a row is not taken out of its list.
                if (facts[i] == null || facts[i].Slot != facts[0].Slot ||
                    list.Tree.MissingTypes.MayHoldMissing(i, targets[i], RowPaths.Element(listPath, index), facts[i].HoldsNullReference))
                {
                    return null;
                }
            }

            return new DraggedRow(list, index, facts);
        }

        /// <summary>Whether <paramref name="list"/> is the list the row came from, in this tree or another one (targets and path).</summary>
        public bool IsRowOf(QuetzProperty list)
        {
            return IsAlive && RowTransfer.IsOpenTo(list) && RelationTo(list).IsSource;
        }

        /// <summary>Whether the row's list lies in <paramref name="list"/>: in one of its rows, or in an inline editor drawn in one.</summary>
        public bool LiesIn(QuetzProperty list)
        {
            string outer = list.SerializedProperty?.propertyPath;
            QuetzPropertyTree tree = Tree;
            string path = ListPath;
            while (outer != null && path != null)
            {
                if (tree == list.Tree)
                {
                    return path.Length > outer.Length && path[outer.Length] == '.' && path.StartsWith(outer, StringComparison.Ordinal);
                }

                path = tree.Host?.Node.SerializedProperty?.propertyPath;
                tree = tree.Host?.HostTree;
            }

            return false;
        }

        /// <summary>Whether the row and its list's length are what they were when the row was taken, on every target.</summary>
        public bool IsUnchanged()
        {
            Object[] targets = Tree.Targets;
            for (int i = 0; i < targets.Length; i++)
            {
                if (!Facts[i].Matches(RowFacts.Read(targets[i], ListPath, Index)))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>What the row is to <paramref name="list"/>; worked out again once the list's objects changed.</summary>
        public RowRelation RelationTo(QuetzProperty list)
        {
            if (!relations.TryGetValue(list, out RowRelation relation) || relation.Fingerprint != list.Tree.LastFingerprint)
            {
                relation = RowRelation.Of(this, list);
                relations[list] = relation;
            }

            return relation;
        }
    }
}