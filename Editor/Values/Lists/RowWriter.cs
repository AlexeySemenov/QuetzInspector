using PD.QuetzInspector.Editor.Drawing;
using PD.QuetzInspector.Editor.Drawing.Lists;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Utilities;
using PD.QuetzInspector.Editor.Values.ManagedReferences;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Values.Lists
{
    /// <summary>
    /// One drop of a row on another list, or of a copy on its own (Decisions.md, K38), in one undo step. The new element is written and compared with
    /// the row before anything is applied, and applied before the row is deleted, so the row is never in neither list. Both lists in one object
    /// go through one SerializedObject per target and one apply (of a move OnValidate runs once and never sees the row twice); a moved row then
    /// keeps its managed references' instances. Between two objects the destination is applied and read back first; a destination that did not keep
    /// the row is taken back. Then both trees are read again and the handlers run, the destination's first (K9), on the nodes the lists have now.
    /// </summary>
    internal sealed class RowWriter
    {
        private readonly DraggedRow row;
        private readonly QuetzPropertyTree source;
        private readonly QuetzPropertyTree destination;
        private readonly string listPath;
        private readonly int gap;
        private readonly bool move;
        private readonly bool oneObject;
        private readonly RowHosts hosts = new RowHosts();

        // The lists' paths: the source's once the new element is in, then both after the row is deleted.
        private string sourceListPath;
        private string listPathAfter;
        private string sourceListPathAfter;
        private int undoGroup;

        /// <summary>The new element's index on the first target.</summary>
        private int landed;
        private bool touched;
        private bool inserted;
        private bool removed;
        private bool takenBack;

        private RowWriter(DraggedRow row, QuetzPropertyTree destination, string listPath, int gap, bool move)
        {
            this.row = row;
            this.destination = destination;
            this.listPath = listPath;
            this.gap = gap;
            this.move = move;
            source = row.Tree;
            oneObject = RowRelation.AreSame(source.Targets, destination.Targets);
            listPathAfter = listPath;
            sourceListPath = row.ListPath;
            sourceListPathAfter = row.ListPath;
        }

        /// <summary>The queued drop: everything is checked again, since an undo, an import or a handler may have run since the drag event.</summary>
        public static void Run(DraggedRow row, QuetzPropertyTree tree, string listPath, int gap, bool copy)
        {
            if (!row.IsAlive)
            {
                RowTransfer.Warn(row, "the inspector it was dragged from is gone, so nothing was written");
                return;
            }

            if (row.Tree != tree)
            {
                // Edits the source has not applied would be dropped when it is read again.
                row.Tree.ApplyIfModified();
            }

            QuetzProperty list = tree.Find(listPath);
            RowLanding landing = RowTransfer.Judge(row, list, copy);
            if (landing != RowLanding.Move && landing != RowLanding.Copy || HasNullList(list))
            {
                RowTransfer.Warn(row, "the list at " + TypeNames.Format(tree.RootType) + "." + listPath + " no longer takes it, so nothing was written");
                return;
            }

            if (!row.IsUnchanged())
            {
                RowTransfer.Warn(row, "the row changed while it was dragged, so nothing was written");
                return;
            }

            new RowWriter(row, tree, listPath, gap, landing == RowLanding.Move).Write();
        }

        /// <summary>A null [SerializeReference] list on any target: Unity would make a list of it.</summary>
        private static bool HasNullList(QuetzProperty list)
        {
            for (int i = 0; i < list.Tree.Targets.Length; i++)
            {
                if (ListInfo.LiveCount(list, i) < 0)
                {
                    return true;
                }
            }

            return false;
        }

        private void Write()
        {
            hosts.Note(destination);
            hosts.Note(source);
            Undo.IncrementCurrentGroup();
            undoGroup = Undo.GetCurrentGroup();
            string fault = null;
            try
            {
                fault = oneObject ? WriteInOneObject() : WriteAcross();
            }
            finally
            {
                if (inserted)
                {
                    Undo.CollapseUndoOperations(undoGroup);
                    Undo.SetCurrentGroupName(move ? RowTransfer.MoveName : RowTransfer.CopyName);
                }

                if (touched)
                {
                    Finish();
                }
            }

            if (fault != null)
            {
                RowTransfer.Warn(row, fault);
            }

            if (takenBack && DrawContext.Active != null && Event.current != null)
            {
                // Unity's undo empties the layout groups of the GUI event it runs in: the rest of the event would close groups that are gone.
                GUIUtility.ExitGUI();
            }
        }

        /// <summary>Every target is staged before any is applied. The reason when nothing was written, else null.</summary>
        private string WriteInOneObject()
        {
            Object[] targets = destination.Targets;
            Staged[] staged = new Staged[targets.Length];
            try
            {
                for (int i = 0; i < targets.Length; i++)
                {
                    staged[i] = new Staged(targets[i], row.Facts[i]);
                    if (!TryInsert(staged[i], staged[i].Owner, i == 0, out string fault) || move && !TryRemove(staged[i], i == 0, out fault))
                    {
                        return "nothing was written (" + fault + ")";
                    }
                }

                touched = true;
                foreach (Staged target in staged)
                {
                    target.Owner.ApplyModifiedProperties();
                }
            }
            finally
            {
                Dispose(staged);
            }

            foreach (Staged target in staged)
            {
                if (!Arrived(target))
                {
                    return TakeBack();
                }
            }

            inserted = true;
            removed = move;
            return null;
        }

        /// <summary>One object each: the destination is applied and read back before the source is touched.</summary>
        private string WriteAcross()
        {
            Staged to = new Staged(destination.Targets[0], row.Facts[0]);
            Staged from = new Staged(source.Targets[0], row.Facts[0]);
            try
            {
                if (!TryInsert(to, from.Owner, true, out string fault))
                {
                    return "nothing was written (" + fault + ")";
                }

                touched = true;
                to.Owner.ApplyModifiedProperties();
            }
            finally
            {
                Dispose(to, from);
            }

            if (!Arrived(to))
            {
                return TakeBack();
            }

            inserted = true;
            if (!move)
            {
                return null;
            }

            // The destination's OnValidate may have changed the source: a row that is no longer the one copied is not deleted.
            if (!source.TargetsAlive() || !row.IsUnchanged())
            {
                return "the row is now in both lists: it changed while it was moved";
            }

            from = new Staged(source.Targets[0], row.Facts[0]);
            try
            {
                if (!TryRemove(from, true, out string fault))
                {
                    return "the row is now in both lists (" + fault + ")";
                }

                from.Owner.ApplyModifiedProperties();
                removed = true;
            }
            finally
            {
                Dispose(from);
            }

            return null;
        }

        /// <summary>Stages the new element, copied from the row and compared with it; a list shorter than the gap gets it at its end.</summary>
        private bool TryInsert(Staged target, SerializedObject from, bool first, out string fault)
        {
            SerializedObject owner = target.Owner;
            SerializedProperty list = owner.FindProperty(listPath);
            if (list == null || !list.isArray)
            {
                fault = "no list at " + listPath;
                return false;
            }

            target.Size = list.arraySize;
            target.Filled = CountFilled(list);
            int at = gap < 0 || gap > target.Size ? target.Size : gap;
            string element = oneObject ? RowPaths.AfterInsert(owner, row.ElementPath, listPath, at) : row.ElementPath;
            if (first)
            {
                landed = at;
                sourceListPath = RowPaths.ListOf(element);
                hosts.Shift(destination.Targets, path => RowPaths.AfterInsert(owner, path, listPath, at));
            }
            else if (RowPaths.ListOf(element) != sourceListPath)
            {
                fault = "the objects share their references differently";
                return false;
            }

            list.InsertArrayElementAtIndex(at);
            return RowCopy.TryCopy(from, element, owner, RowPaths.Element(listPath, at), oneObject && move, out fault);
        }

        /// <summary>Stages the deletion of the row, where the insert left it.</summary>
        private bool TryRemove(Staged target, bool first, out string fault)
        {
            SerializedObject owner = target.Owner;
            string own = RowPaths.AfterDelete(owner, sourceListPath, sourceListPath, row.Index);
            string other = oneObject ? RowPaths.AfterDelete(owner, listPath, sourceListPath, row.Index) : listPath;
            if (first)
            {
                sourceListPathAfter = own;
                listPathAfter = other;
                hosts.Shift(source.Targets, path => RowPaths.AfterDelete(owner, path, sourceListPath, row.Index));
            }
            else if (own != sourceListPathAfter || other != listPathAfter)
            {
                fault = "the objects share their references differently";
                return false;
            }

            SerializedProperty list = owner.FindProperty(sourceListPath);
            int size = list != null && list.isArray ? list.arraySize : 0;
            if (row.Index < size)
            {
                ListWriter.Delete(list, row.Index);
            }

            fault = list != null && list.arraySize == size - 1 ? null : "the row could not be deleted";
            return fault == null;
        }

        /// <summary>
        /// Whether the applied list kept the new element: it is longer, and a row that is an object or an instance is not null there. OnValidate may sort,
        /// clamp or clone, so the element itself is not compared again.
        /// </summary>
        private bool Arrived(Staged target)
        {
            if (target.Target == null)
            {
                return false;
            }

            using (SerializedObject owner = new SerializedObject(target.Target))
            {
                SerializedProperty list = owner.FindProperty(listPathAfter);
                return list != null && list.isArray && list.arraySize > target.Size && (!target.Facts.HoldsInstance || CountFilled(list) > target.Filled);
            }
        }

        private string TakeBack()
        {
            Undo.CollapseUndoOperations(undoGroup);
            Undo.RevertAllDownToGroup(undoGroup);
            takenBack = true;
            listPathAfter = listPath;
            return "the list at " + TypeNames.Format(destination.RootType) + "." + listPath + " did not keep it, so the drop was taken back";
        }

        /// <summary>The elements of a list of objects or references that are not null.</summary>
        private static int CountFilled(SerializedProperty list)
        {
            int count = 0;
            for (int i = 0; i < list.arraySize; i++)
            {
                SerializedProperty element = list.GetArrayElementAtIndex(i);
                if (element.propertyType == SerializedPropertyType.ObjectReference)
                {
                    count += element.objectReferenceValue != null ? 1 : 0;
                }
                else if (element.propertyType == SerializedPropertyType.ManagedReference)
                {
                    count += element.managedReferenceId >= 0 ? 1 : 0;
                }
                else
                {
                    return 0;
                }
            }

            return count;
        }

        /// <summary>
        /// After an apply: both trees' nodes of both lists are dropped before either tree is read again (a tree would meet nodes of elements that are
        /// gone), then each tree is read once and the lists are marked: the destination, then the source. A row moved inside one object
        /// is marked in the destination's tree alone, so an ancestor of both lists runs its handler once; the hosts of the source's tree hear of it
        /// as well. A source drawn later in the same GUI event has fewer rows than its Layout reserved: it draws again from the next one.
        /// </summary>
        private void Finish()
        {
            bool readSource = source != destination && (oneObject || removed);
            if (inserted)
            {
                ShiftMissingTypes(destination);
            }

            Drop(destination);
            if (readSource)
            {
                if (inserted)
                {
                    ShiftMissingTypes(source);
                }

                Drop(source);
            }

            destination.ResyncAfterExternalWrite();
            if (readSource)
            {
                source.ResyncAfterExternalWrite();
                source.SkipUntilLayout();
            }

            if (inserted)
            {
                QuetzProperty list = Mark(destination, listPathAfter);
                if (list != null)
                {
                    ListPaging.ShowElement(list, landed);
                }
            }

            if (removed)
            {
                Mark(oneObject ? destination : source, sourceListPathAfter);
                if (oneObject && source != destination)
                {
                    hosts.MarkOthers(source, destination);
                }
            }

            destination.RequestRepaint();
            source.RequestRepaint();
        }

        /// <summary>The boxes of missing types go from every element the write moved (D18): what Unity keeps of them stays only where it was.</summary>
        private void ShiftMissingTypes(QuetzPropertyTree tree)
        {
            MissingTypes missing = tree.MissingTypes;
            if (gap >= 0 && RowRelation.AreSame(tree.Targets, destination.Targets))
            {
                missing.InsertElement(listPath, gap);
            }

            if (removed && RowRelation.AreSame(tree.Targets, source.Targets))
            {
                missing.RemoveElement(sourceListPath, row.Index);
            }
        }

        private void Drop(QuetzPropertyTree tree)
        {
            if (RowRelation.AreSame(tree.Targets, destination.Targets))
            {
                tree.Find(listPath, true)?.InvalidateChildren();
            }

            if (RowRelation.AreSame(tree.Targets, source.Targets))
            {
                tree.Find(row.ListPath, true)?.InvalidateChildren();
            }
        }

        private QuetzProperty Mark(QuetzPropertyTree tree, string path)
        {
            QuetzProperty list = tree.Find(path);
            if (list != null)
            {
                ValueChangeTracker.MarkStructural(list);
                tree.Changes.FlushWithHosts(hosts.Current);
            }

            return list;
        }

        private static void Dispose(params Staged[] staged)
        {
            foreach (Staged target in staged)
            {
                target?.Owner.Dispose();
            }
        }

        /// <summary>One target's own SerializedObject, the row that goes into it, and its destination list before the write.</summary>
        private sealed class Staged
        {
            public readonly Object Target;
            public readonly RowFacts Facts;
            public readonly SerializedObject Owner;
            public int Size;
            public int Filled;

            public Staged(Object target, RowFacts facts)
            {
                Target = target;
                Facts = facts;
                Owner = new SerializedObject(target);
            }
        }
    }
}