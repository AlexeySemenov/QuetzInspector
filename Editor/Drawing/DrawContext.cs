using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Resolvers;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Drawing
{
    /// <summary>A user call queued during a draw: it runs after every tree applied its pending writes, in the same event and undo group.</summary>
    internal readonly struct PendingAction
    {
        public readonly QuetzPropertyTree Owner;
        public readonly Object[] Targets;

        /// <summary>"Change &lt;label&gt;" or the button label.</summary>
        public readonly string UndoName;

        /// <summary>Performs the write order of Decisions.md, K8 itself: record undo, set dirty, invoke, record prefab modifications.</summary>
        public readonly Action Run;

        public readonly string LogKey;

        public PendingAction(QuetzPropertyTree owner, Object[] targets, string undoName, Action run, string logKey)
        {
            Owner = owner;
            Targets = targets;
            UndoName = undoName;
            Run = run;
            LogKey = logKey;
        }
    }

    /// <summary>
    /// One per tree draw, nested trees included. Queued actions run in the outermost Exit, after every tree's ApplyModifiedProperties, in the
    /// same GUI event and undo group; an action that runs may queue more, which join the same run. A structure change aborts the rest of the
    /// tree for that event (fewer GUILayout calls than Layout reserved is safe), rebuilds the nodes on the next Layout and asks for a repaint.
    /// Contexts are pooled, so a draw allocates nothing for its context: one that exited is reused by a later draw, and only
    /// <see cref="Pass"/> tells two draws apart.
    /// </summary>
    internal sealed class DrawContext
    {
        private static readonly Stack<DrawContext> stack = new Stack<DrawContext>();
        private static readonly Stack<DrawContext> pool = new Stack<DrawContext>();
        private static DrawContext running;
        private static long lastPass;

        private readonly List<PendingAction> queue = new List<PendingAction>();
        private readonly HashSet<(QuetzProperty, int)> claimedHandlers = new HashSet<(QuetzProperty, int)>();
        private DrawContext outer;
        private bool repaintRequested;

        public static DrawContext Current => stack.Count > 0 ? stack.Peek() : null;

        /// <summary>The context queued work joins: the innermost drawing one, or the outermost one while its queue runs; null otherwise.</summary>
        public static DrawContext Active => stack.Count > 0 ? stack.Peek() : running;

        public QuetzPropertyTree Tree { get; private set; }

        /// <summary>The draw this context serves, unique in the domain: a pooled context gets a new one each time it is entered.</summary>
        public long Pass { get; private set; }

        public bool Aborted { get; private set; }

        /// <summary>The first root node drawn as a block this event: a Header on it is 20 px instead of 28 (Decisions.md, L3).</summary>
        public QuetzProperty FirstRootBlock { get; set; }

        /// <summary>
        /// Indent levels an InlineProperty reset to 0 for its labels (Decisions.md, L9) that a list inside still counts: its rows' inset and its
        /// left margin follow the foldout-headed ancestors back to the nearest list element (L21, L27). A list element resets it.
        /// </summary>
        public int HeldIndent { get; set; }

        /// <summary>EditorGUIUtility.labelWidth when the tree started drawing: InlineProperty content restarts it (Q27).</summary>
        public float RootLabelWidth { get; private set; }

        private DrawContext Outermost
        {
            get
            {
                DrawContext outermost = this;
                while (outermost.outer != null)
                {
                    outermost = outermost.outer;
                }

                return outermost;
            }
        }

        public static DrawContext Enter(QuetzPropertyTree tree)
        {
            DrawContext context = pool.Count > 0 ? pool.Pop() : new DrawContext();
            context.Tree = tree;
            context.outer = Current;
            context.Pass = ++lastPass;
            context.Aborted = false;
            context.repaintRequested = false;
            context.FirstRootBlock = null;
            context.HeldIndent = 0;
            context.RootLabelWidth = UnityEditor.EditorGUIUtility.labelWidth;
            stack.Push(context);
            return context;
        }

        /// <summary>
        /// Always called from a finally. The outermost context runs the queue, then repaints if anything ran. A context goes back to the pool
        /// only when it left the top of the stack here, so a context still on the stack is never handed out twice.
        /// </summary>
        public static void Exit(DrawContext context)
        {
            bool popped = stack.Count > 0 && stack.Peek() == context;
            if (popped)
            {
                stack.Pop();
            }

            if (context.outer != null)
            {
                Release(context, popped);
                return;
            }

            try
            {
                context.RunQueue();
                if (context.repaintRequested)
                {
                    context.Tree.RequestRepaint();
                }
            }
            finally
            {
                Release(context, popped);
            }
        }

        /// <summary>Queues <paramref name="action"/> on the active context, or runs it now when no tree is drawing or running its queue.</summary>
        public static void Schedule(PendingAction action)
        {
            DrawContext active = Active;
            if (active != null)
            {
                active.Enqueue(action);
                return;
            }

            Run(action);
            action.Owner?.RequestRepaint();
        }

        /// <summary>Queues on the outermost context; actions may enqueue more while the queue runs.</summary>
        public void Enqueue(PendingAction action)
        {
            Outermost.queue.Add(action);
        }

        /// <summary>One action per OnValueChanged handler per event: true the first time the handler is claimed in this draw.</summary>
        public bool ClaimHandler(QuetzProperty node, int handlerIndex)
        {
            return Outermost.claimedHandlers.Add((node, handlerIndex));
        }

        /// <summary>
        /// The abort rule, after a tree marked its nodes for a rebuild on the next Layout: the rest of this draw is skipped (in a Layout
        /// event too, so no later event draws nodes whose properties stopped resolving) and a repaint is requested.
        /// </summary>
        public void StructureChanged()
        {
            Aborted = true;
            repaintRequested = true;
        }

        private static void Release(DrawContext context, bool popped)
        {
            if (!popped)
            {
                return;
            }

            context.Tree = null;
            context.outer = null;
            context.FirstRootBlock = null;
            context.queue.Clear();
            context.claimedHandlers.Clear();
            pool.Push(context);
        }

        private void RunQueue()
        {
            if (queue.Count == 0)
            {
                return;
            }

            DrawContext previous = running;
            running = this;
            try
            {
                RunFrom(0);
            }
            finally
            {
                running = previous;
                queue.Clear();
                claimedHandlers.Clear();
                repaintRequested = true;
            }
        }

        /// <summary>
        /// Runs the queue from <paramref name="start"/>, including actions queued meanwhile. An action whose project code ends the GUI event
        /// (ExitGUIException) does not drop the ones after it: they run in the finally while the exception unwinds, so every queued write
        /// and handler of the event still lands, in the same undo group.
        /// </summary>
        private void RunFrom(int start)
        {
            for (int i = start; i < queue.Count; i++)
            {
                bool finished = false;
                try
                {
                    Run(queue[i]);
                    finished = true;
                }
                finally
                {
                    if (!finished)
                    {
                        RunFrom(i + 1);
                    }
                }
            }
        }

        private static void Run(PendingAction action)
        {
            if (action.Owner == null || action.Owner.IsDisposed || !AllAlive(action.Targets))
            {
                return;
            }

            action.Owner.ApplyIfModified();
            try
            {
                InvokeGuard.TryRun(action.Run, action.LogKey ?? action.UndoName ?? "queued action");
            }
            finally
            {
                // Also when the action ended the GUI event: the tree reads what it wrote, and a handler that wrote through a value entry
                // marked a change whose handlers join this run.
                action.Owner.ResyncAfterExternalWrite();
                action.Owner.Changes.Flush();
            }
        }

        private static bool AllAlive(Object[] targets)
        {
            if (targets == null)
            {
                return false;
            }

            foreach (Object target in targets)
            {
                if (target == null)
                {
                    return false;
                }
            }

            return true;
        }
    }
}