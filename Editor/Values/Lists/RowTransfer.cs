using PD.QuetzInspector.Editor.Diagnostics;
using PD.QuetzInspector.Editor.Drawing;
using PD.QuetzInspector.Editor.Drawing.Lists;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Utilities;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Values.Lists
{
    /// <summary>What a dragged row does on a list: nothing, a move inside its own list, a move from another list, or a copy.</summary>
    internal enum RowLanding
    {
        None,
        Reorder,
        Move,
        Copy
    }

    /// <summary>
    /// Moves or copies a row from one list to another (Decisions.md, K38). <see cref="Landing"/> is asked on every drag event: a list takes a row of its
    /// own kind of slot and type while it is editable, not filtering, not a table, not null and its structure is its own (K28); never a list inside
    /// the row, a scene object where its own objects would lose it, or a sub-asset the list's catalog already holds, and no row may shift one whose
    /// reference has a missing type (D18). With several objects selected every object moves its own row, so the list has to show the same objects in
    /// the same order; between an object and the prefab it is made from, or a prefab its file holds, a row is only copied. <see cref="Request"/>
    /// queues the drop on the root draw; a row dropped on its own list is a reorder (ListOperations), any other drop is RowWriter's.
    /// </summary>
    internal static class RowTransfer
    {
        public const string MoveName = "Move Element";
        public const string CopyName = "Copy Element";

        /// <summary>What a drop of <paramref name="row"/> on <paramref name="list"/> would do; <paramref name="copy"/> while Control is held.</summary>
        public static RowLanding Landing(DraggedRow row, QuetzProperty list, bool copy)
        {
            return GUI.enabled ? Judge(row, list, copy) : RowLanding.None;
        }

        /// <summary>Queues the drop at <paramref name="gap"/> (an element index, -1 to append) on the root draw.</summary>
        public static void Request(DraggedRow row, QuetzProperty list, int gap, bool copy)
        {
            if (row == null || list == null)
            {
                return;
            }

            if (!row.IsAlive)
            {
                Warn(row, "the inspector it was dragged from is gone, so nothing was written");
                return;
            }

            RowLanding landing = Judge(row, list, copy);
            gap = GapFor(row, list, gap, copy);
            if (landing == RowLanding.Reorder)
            {
                Reorder(row, list, gap);
                return;
            }

            if (landing == RowLanding.None)
            {
                return;
            }

            QuetzPropertyTree tree = list.Tree;
            string path = list.SerializedProperty.propertyPath;
            string name = landing == RowLanding.Move ? MoveName : CopyName;
            string context = TypeNames.Format(tree.RootType) + "." + list.Path + ": " + name;
            DrawContext.Schedule(new PendingAction(tree, tree.Targets, name, () => InvokeGuard.TryRunReported(() => RowWriter.Run(row, tree, path, gap, copy), context), "row-transfer:" + context));
        }

        /// <summary>
        /// The gap a drop aimed at <paramref name="gap"/> goes to. A copy in the row's own list goes below the row, never above it: where an element is
        /// listed twice, the project's repairs (a catalog's sub-assets, stable ids) leave the first one its identity and renew the second.
        /// </summary>
        public static int GapFor(DraggedRow row, QuetzProperty list, int gap, bool copy)
        {
            return copy && gap >= 0 && gap <= row.Index && row.IsRowOf(list) ? row.Index + 1 : gap;
        }

        /// <summary><see cref="Landing"/> without the GUI state of the event, for the queued write.</summary>
        public static RowLanding Judge(DraggedRow row, QuetzProperty list, bool copy)
        {
            if (row == null || !row.IsAlive || !IsOpenTo(list))
            {
                return RowLanding.None;
            }

            ListInfo info = list.List;
            PropertyState state = list.State;
            if (info.IsNullReference || info.Filtering || info.Settings.IsTable || !info.Settings.DraggableItems || !state.Editable || !state.OwnEnabled)
            {
                return RowLanding.None;
            }

            RowRelation relation = row.RelationTo(list);
            bool owned = MenuItems.IsProjectOwned(list);
            if (relation.IsRefused || owned && (copy || !relation.IsSource))
            {
                return RowLanding.None;
            }

            if (relation.IsSource && !copy)
            {
                return RowLanding.Reorder;
            }

            if (relation.HoldsMissing || !relation.IsSource && !KeepsSceneObjects(row, list, relation.SameTargets))
            {
                return RowLanding.None;
            }

            if (copy || row.StaysInList)
            {
                return RowLanding.Copy;
            }

            return row.MissingBelow || relation.IsInherited ? RowLanding.None : RowLanding.Move;
        }

        /// <summary>Whether <paramref name="list"/> is a list whose tree can be written.</summary>
        public static bool IsOpenTo(QuetzProperty list)
        {
            return list?.List != null && list.SerializedProperty != null && !list.Tree.IsDisposed && list.Tree.TargetsAlive();
        }

        /// <summary>
        /// A drop that did nothing, or half of what was asked: said every time, since each one is a user's action. Unity's paths are written as the
        /// package writes them.
        /// </summary>
        public static void Warn(DraggedRow row, string reason)
        {
            Debug.LogWarning("[Quetz] " + TypeNames.Format(row.Tree.RootType) + "." + GoldenMasterFormat.NormalizeUnityPath(row.ElementPath + ": " + reason) + ".");
        }

        /// <summary>
        /// The list's own move, after the row was found unchanged. Another tree that shows the same list is the source: it applies its edits first and
        /// is read again afterwards.
        /// </summary>
        private static void Reorder(DraggedRow row, QuetzProperty list, int gap)
        {
            QuetzPropertyTree source = row.Tree;
            bool elsewhere = source != list.Tree;
            if (elsewhere)
            {
                source.ApplyIfModified();
            }

            if (!row.IsUnchanged())
            {
                Warn(row, "the row changed while it was dragged, so nothing was written");
                return;
            }

            int from = row.Index;
            int size = row.Facts[0].Size;
            int at = gap < 0 || gap > size ? size : gap;
            int to = at > from ? at - 1 : at;
            if (to == from)
            {
                return;
            }

            ListOperations.Request(list, new ListOp(ListOpKind.Move, from, to));
            ListPaging.ShowElement(list, to);
            if (elsewhere)
            {
                DrawContext.Schedule(new PendingAction(source, source.Targets, MoveName, () =>
                {
                    source.MissingTypes.MoveElement(row.ListPath, from, to);
                    source.RequestRepaint();
                }, "row-reorder:" + TypeNames.Format(source.RootType)));
            }
        }

        /// <summary>
        /// Whether the list's objects can keep the scene objects the row holds at any depth: an asset keeps none, an object in a scene those of its own
        /// scene, and a list of objects only what its own object field takes.
        /// </summary>
        private static bool KeepsSceneObjects(DraggedRow row, QuetzProperty list, bool sameTargets)
        {
            Object[] targets = list.Tree.Targets;
            for (int i = 0; i < targets.Length; i++)
            {
                RowFacts facts = row.Facts[i];
                if (!facts.HoldsSceneObject)
                {
                    continue;
                }

                if (EditorUtility.IsPersistent(targets[i]) || row.Slot == RowSlot.Object && !ListWriter.AllowsSceneObjects(list))
                {
                    return false;
                }

                if (!sameTargets && (facts.SeveralScenes || facts.Scene != RowFacts.SceneOf(targets[i])))
                {
                    return false;
                }
            }

            return true;
        }
    }
}