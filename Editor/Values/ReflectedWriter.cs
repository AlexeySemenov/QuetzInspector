using PD.QuetzInspector.Editor.Drawing;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Utilities;
using UnityEditor;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Values
{
    /// <summary>
    /// Writes a [ShowInInspector] field or property Unity does not serialize. The write is queued: it runs after every pending
    /// SerializedProperty write was applied, in the same event, as Undo.RecordObjects on the targets, SetDirty on each, the setter per
    /// target through the live parent chain (a struct owner is written back), then RecordPrefabInstancePropertyModifications on each; so a
    /// setter that saves its own asset leaves it clean. The write then marks the member changed, so its OnValueChanged handlers queue
    /// behind the write that ran, and behind every other target's write of the same change.
    /// </summary>
    internal static class ReflectedWriter
    {
        /// <summary>Queues writing <paramref name="value"/> to target <paramref name="targetIndex"/>, or to every target when it is negative.</summary>
        public static void Enqueue(QuetzProperty node, int targetIndex, object value)
        {
            QuetzPropertyTree tree = node.Tree;
            Object[] all = tree.Targets;
            if (tree.IsDisposed || targetIndex >= all.Length)
            {
                return;
            }

            Object[] targets = targetIndex < 0 ? all : new[] { all[targetIndex] };
            string undoName = "Change " + ValueChangeTracker.UndoLabel(node);
            string key = "reflected-write:" + TypeNames.Format(tree.RootType) + "." + node.Path;
            DrawContext.Schedule(new PendingAction(tree, targets, undoName, () => Write(node, targetIndex, value, targets, undoName), key));
        }

        private static void Write(QuetzProperty node, int targetIndex, object value, Object[] targets, string undoName)
        {
            Undo.RecordObjects(targets, undoName);
            foreach (Object target in targets)
            {
                EditorUtility.SetDirty(target);
            }

            string context = "the setter of " + (node.Member?.Member?.DeclaringType != null ? TypeNames.Format(node.Member.Member.DeclaringType) + "." : string.Empty) +
                node.Name;
            try
            {
                if (node.Member != null && node.Member.IsStatic)
                {
                    InvokeGuard.TryRunReported(() => PropertyPathWalker.TrySetValue(node, 0, value), context);
                }
                else if (targetIndex >= 0)
                {
                    InvokeGuard.TryRunReported(() => PropertyPathWalker.TrySetValue(node, targetIndex, value), context);
                }
                else
                {
                    for (int i = 0; i < node.Tree.Targets.Length; i++)
                    {
                        int index = i;
                        InvokeGuard.TryRunReported(() => PropertyPathWalker.TrySetValue(node, index, value), context);
                    }
                }
            }
            finally
            {
                // Also when a setter ends the GUI event with ExitGUI: the targets were set dirty, so their prefab overrides are recorded,
                // and the member was written, so its handlers run (in the next event when this one ends).
                foreach (Object target in targets)
                {
                    if (target != null)
                    {
                        PrefabUtility.RecordPrefabInstancePropertyModifications(target);
                    }
                }

                ValueChangeTracker.MarkChanged(node);
            }
        }
    }
}