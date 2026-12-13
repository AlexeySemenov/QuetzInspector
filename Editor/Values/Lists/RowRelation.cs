using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Drawing;
using PD.QuetzInspector.Editor.Tree;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Values.Lists
{
    /// <summary>
    /// What a dragged row is to one list (Decisions.md, K38): the part of the landing rules that reads objects and paths, kept until the list's objects
    /// change. What can change from one event to the next (settings, the filter, scenes) is asked by RowTransfer every time.
    /// </summary>
    internal sealed class RowRelation
    {
        private RowRelation(long fingerprint)
        {
            Fingerprint = fingerprint;
        }

        /// <summary>The list's tree's fingerprint this was worked out at.</summary>
        public long Fingerprint { get; }

        /// <summary>Both trees show the same objects in the same order: every object moves its own row.</summary>
        public bool SameTargets { get; private set; }

        /// <summary>The list the row came from, by this path or by another one that leads to the same data.</summary>
        public bool IsSource { get; private set; }

        /// <summary>
        /// The row cannot go there whatever the list's state: one object against several, the list lies inside the row, the element types do not fit,
        /// or the list already holds the sub-asset.
        /// </summary>
        public bool IsRefused { get; private set; }

        /// <summary>An element of the list holds, or may hold, a reference of a missing type: a row that goes in could move it, and its data would be lost (D18).</summary>
        public bool HoldsMissing { get; private set; }

        /// <summary>
        /// One of the two objects is made from the other (a prefab's instance or variant), or one is open in Prefab Mode and the other is of that
        /// prefab's file or made from it: what leaves the prefab would leave it too, and Unity would record the difference as overrides of its list,
        /// or write the open prefab over the other object. Or the prefab file of one is made with the prefab of the other. The row is then only copied.
        /// </summary>
        public bool IsInherited { get; private set; }

        public static RowRelation Of(DraggedRow row, QuetzProperty list)
        {
            QuetzPropertyTree tree = list.Tree;
            Object[] targets = tree.Targets;
            RowRelation relation = new RowRelation(tree.LastFingerprint) { SameTargets = AreSame(row.Tree.Targets, targets) };
            string listPath = list.SerializedProperty.propertyPath;
            if (relation.SameTargets)
            {
                relation.CompareLists(row, targets, listPath);
            }
            else if (targets.Length != 1 || row.Tree.Targets.Length != 1)
            {
                relation.IsRefused = true;
            }
            else
            {
                Object own = row.Tree.Targets[0];
                relation.IsInherited = IsMadeFrom(own, targets[0]) || IsMadeFrom(targets[0], own) || LoadsWith(own, targets[0]) || LoadsWith(targets[0], own);
            }

            relation.HoldsMissing = RowFacts.AnyMissing(tree, listPath, 0);
            relation.IsRefused |= IsHostedInRow(row, tree);
            if (!relation.IsSource && !relation.IsRefused)
            {
                relation.IsRefused = !Fits(row, list) || HoldsObject(row, targets, listPath);
            }

            return relation;
        }

        public static bool AreSame(Object[] one, Object[] other)
        {
            if (one.Length != other.Length)
            {
                return false;
            }

            for (int i = 0; i < one.Length; i++)
            {
                if (!ReferenceEquals(one[i], other[i]))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Whether <paramref name="made"/> takes its values from the prefab of <paramref name="source"/>, at any depth of variants. No object leads to
        /// one that is open in Prefab Mode: there the prefab's file is compared, so an object of that file counts too.
        /// </summary>
        private static bool IsMadeFrom(Object made, Object source)
        {
            PrefabStage stage = source is Component component ? PrefabStageUtility.GetPrefabStage(component.gameObject) : null;
            for (Object from = made; from != null; from = PrefabUtility.GetCorrespondingObjectFromSource(from))
            {
                if (ReferenceEquals(from, source) || stage != null && AssetDatabase.GetAssetPath(from) == stage.assetPath)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Whether <paramref name="outer"/> is in a prefab file made with the prefab of <paramref name="inner"/>, nested or as a variant's base: when the
        /// inner file is saved Unity loads the outer one again, and a row that was not saved there yet would be gone.
        /// </summary>
        private static bool LoadsWith(Object outer, Object inner)
        {
            if (!EditorUtility.IsPersistent(outer) || !(outer is Component holder) || !(inner is Component held))
            {
                return false;
            }

            PrefabStage stage = PrefabStageUtility.GetPrefabStage(held.gameObject);
            string path = stage != null ? stage.assetPath : AssetDatabase.GetAssetPath(held);
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            return IsMadeWith(holder.transform.root, path, new HashSet<Transform>());
        }

        /// <summary>
        /// Whether the prefab of <paramref name="root"/> is made with the prefab file at <paramref name="path"/>, at any depth. Every prefab it is made from
        /// is looked through as a whole: the outer one may have removed the objects that lead to the file, and is still loaded again with it.
        /// </summary>
        private static bool IsMadeWith(Transform root, string path, HashSet<Transform> seen)
        {
            if (!seen.Add(root))
            {
                return false;
            }

            foreach (Transform part in root.GetComponentsInChildren<Transform>(true))
            {
                Transform from = PrefabUtility.GetCorrespondingObjectFromSource(part);
                if (from != null && (AssetDatabase.GetAssetPath(from) == path || IsMadeWith(from.root, path, seen)))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The kind of slot the list's elements are, from its declaration: an empty list has no element to ask.</summary>
        private static RowSlot SlotOf(QuetzProperty list)
        {
            if (list.Member != null && list.Member.HasAttribute<SerializeReference>())
            {
                return RowSlot.Reference;
            }

            return typeof(Object).IsAssignableFrom(list.List.ElementType) ? RowSlot.Object : RowSlot.Value;
        }

        /// <summary>
        /// Whether the list's slots take the row as it is: values of the same type, an object or an instance of the element type on every target; for a
        /// row without one, element types of which one is a base of the other.
        /// </summary>
        private static bool Fits(DraggedRow row, QuetzProperty list)
        {
            Type from = row.ElementType;
            Type to = list.List.ElementType;
            if (from == null || to == null || SlotOf(list) != row.Slot)
            {
                return false;
            }

            if (row.Slot == RowSlot.Value)
            {
                return from == to;
            }

            foreach (RowFacts facts in row.Facts)
            {
                Type own = row.Slot == RowSlot.Reference ? facts.InstanceType : facts.Object != null ? facts.Object.GetType() : null;
                if (own != null ? !to.IsAssignableFrom(own) : !to.IsAssignableFrom(from) && !from.IsAssignableFrom(to))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Whether the row's object is a sub-asset in the file of the list's own object and the list already holds it: a catalog would clone the second
        /// one under a new id.
        /// </summary>
        private static bool HoldsObject(DraggedRow row, Object[] targets, string listPath)
        {
            for (int i = 0; i < targets.Length; i++)
            {
                RowFacts facts = row.Facts[i];
                if (facts.SubAssetPath == null || AssetDatabase.GetAssetPath(targets[i]) != facts.SubAssetPath)
                {
                    continue;
                }

                using (SerializedObject owner = new SerializedObject(targets[i]))
                {
                    SerializedProperty list = owner.FindProperty(listPath);
                    for (int k = 0; list != null && k < list.arraySize; k++)
                    {
                        if (ReferenceEquals(list.GetArrayElementAtIndex(k).objectReferenceValue, facts.Object))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        /// <summary>Whether the list's tree is an inline editor drawn inside the row, at any depth.</summary>
        private static bool IsHostedInRow(DraggedRow row, QuetzPropertyTree tree)
        {
            for (InlineHost host = tree.Host; host != null; host = host.HostTree.Host)
            {
                Object[] hosts = host.HostTree.Targets;
                for (int i = 0; i < hosts.Length; i++)
                {
                    int own = Array.IndexOf(row.Tree.Targets, hosts[i]);
                    if (own < 0 || hosts[i] == null || host.Node.SerializedProperty == null)
                    {
                        continue;
                    }

                    using (SerializedObject owner = new SerializedObject(hosts[i]))
                    {
                        if (RowPaths.IsInside(owner, host.Node.SerializedProperty.propertyPath, row.ListPath, row.Index, row.Facts[own].ReferenceIds))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        /// <summary>Whether the list is the row's own, or lies inside the row; refused when the answer differs between the objects.</summary>
        private void CompareLists(DraggedRow row, Object[] targets, string listPath)
        {
            for (int i = 0; i < targets.Length; i++)
            {
                using (SerializedObject owner = new SerializedObject(targets[i]))
                {
                    bool same = RowPaths.SameList(owner, row.ListPath, listPath);
                    IsRefused |= i > 0 && same != IsSource || !same && RowPaths.IsInside(owner, listPath, row.ListPath, row.Index, row.Facts[i].ReferenceIds);
                    IsSource = same;
                }
            }
        }
    }
}