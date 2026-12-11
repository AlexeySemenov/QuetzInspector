using System;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Values.ManagedReferences;

namespace PD.QuetzInspector.Editor.Values
{
    /// <summary>
    /// A list's size or a managed reference changed without a Quetz write (Decisions.md, K26), seen by ShapeCheck on Layout. After an undo or
    /// redo only A3 applies. After a guarded project callback (ProjectCallbackScope) the node is rebuilt with no handler: the scope re-took the
    /// tree's dirty baseline. Otherwise, when a target's dirty count moved since the last Layout and is not zero (a save resets it, a reload or
    /// an import leaves it; Spikes.md, SP7), the change is structural: the node's own handlers and every ancestor's IncludeChildren handlers
    /// run, once per target; without such a move it is a reload or an import, and the node is only rebuilt. A list that grew this way has its
    /// copied managed references detached (K29).
    /// </summary>
    internal static class OutsideChanges
    {
        /// <param name="node">A list or managed reference whose children ShapeCheck just dropped.</param>
        /// <param name="grew">A list that is longer than it was built with.</param>
        public static void Report(QuetzProperty node, bool grew)
        {
            QuetzPropertyTree tree = node.Tree;
            if (tree.LayoutFollowsUndo || !tree.OutsideDirtied)
            {
                return;
            }

            if (grew && node.SerializedProperty != null)
            {
                ManagedReferenceCloner.DetachReferences(node.SerializedProperty);
            }

            ValueChangeTracker.MarkStructural(node);
        }
    }

    /// <summary>
    /// Wraps project code that may change a tree's structure itself (an OnTitleBarGUI body, a dropdown's confirm, a custom add or remove, a
    /// button): on exit the tree reads its targets again and takes their dirty counts as its baseline, so the next Layout rebuilds what changed
    /// without running handlers for it (Decisions.md, K26).
    /// </summary>
    internal readonly struct ProjectCallbackScope : IDisposable
    {
        private readonly QuetzPropertyTree tree;

        private ProjectCallbackScope(QuetzPropertyTree tree)
        {
            this.tree = tree;
        }

        public static ProjectCallbackScope Enter(QuetzPropertyTree tree)
        {
            return new ProjectCallbackScope(tree);
        }

        public void Dispose()
        {
            tree?.ResyncIfFingerprintMoved();
        }
    }
}