using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using PD.QuetzInspector.Editor.Drawing;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Utilities;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Values
{
    /// <summary>
    /// OnValueChanged for one tree (Decisions.md, Q15 and K9). A terminal marks a node whose value it changed; when the tree applies its pending
    /// writes, every marked node queues its own handlers and every ancestor's IncludeChildren handlers, one action per handler per event,
    /// which runs after the apply in the same event (A5) and calls the handler once per target on its live parent, in target order, with
    /// the write order of K8 around it. A change below a node Unity draws whole (a list edited through one of its elements) counts as a
    /// child change: only IncludeChildren handlers run. A structural change of a list or managed reference (add, insert, remove, clear, set
    /// size, drop, custom add or remove, Change Type, or one made outside Quetz, K26) is the node's own change; a move stays a child change.
    /// A nested tree (an inline editor) also reports each flushed change to its host tree as a child change of the host node (Q15). After an
    /// undo or redo, a handler with InvokeOnUndoRedo runs only when its own member's value changed (A3).
    /// </summary>
    internal sealed class ValueChangeTracker
    {
        private static readonly Dictionary<MemberEntry, OnValueChangedAttribute[]> handlerCache = new Dictionary<MemberEntry, OnValueChangedAttribute[]>();
        private static readonly OnValueChangedAttribute[] noHandlers = new OnValueChangedAttribute[0];
        private static readonly GuardedHash guardedHash = new GuardedHash();
        private static readonly Dictionary<(MemberEntry, string), ActionSlot> actionSlots = new Dictionary<(MemberEntry, string), ActionSlot>();

        private readonly QuetzPropertyTree tree;
        private readonly List<Mark> marks = new List<Mark>();
        private readonly List<QuetzProperty> watched = new List<QuetzProperty>();
        private readonly Dictionary<QuetzProperty, long> signatures = new Dictionary<QuetzProperty, long>();
        private int watchedVersion = -1;
        private int batchDepth;

        public ValueChangeTracker(QuetzPropertyTree tree)
        {
            this.tree = tree;
        }

        /// <summary>A terminal wrote a value different from the stored one to <paramref name="node"/>.</summary>
        public static void MarkChanged(QuetzProperty node)
        {
            node?.Tree.Changes.Add(node, false);
        }

        /// <summary>Something below <paramref name="node"/> changed while Unity drew it whole: only IncludeChildren handlers run.</summary>
        public static void MarkChildChanged(QuetzProperty node)
        {
            node?.Tree.Changes.Add(node, true);
        }

        /// <summary>
        /// A list's or managed reference's structure changed (Decisions.md, K9, K26): the node's own handlers and every ancestor's IncludeChildren
        /// handlers run. A move is not structural: mark it with <see cref="MarkChildChanged"/>.
        /// </summary>
        public static void MarkStructural(QuetzProperty node)
        {
            node?.Tree.Changes.Add(node, false);
        }

        /// <summary>
        /// Holds the node's tree's changes back until the returned scope is disposed, then queues them once: a value set on every target
        /// (SmartValue) runs its handlers after the last target was written, once per handler, also outside a draw.
        /// </summary>
        public static BatchScope Batch(QuetzProperty node)
        {
            return new BatchScope(node?.Tree.Changes);
        }

        /// <summary>The OnValueChanged attributes of the node's member, in declaration order; cached per member.</summary>
        public static OnValueChangedAttribute[] Handlers(QuetzProperty node)
        {
            MemberEntry member = node.Member;
            if (member == null || node.Kind == PropertyKind.Group || node.Kind == PropertyKind.Method)
            {
                return noHandlers;
            }

            if (!handlerCache.TryGetValue(member, out OnValueChangedAttribute[] handlers))
            {
                List<OnValueChangedAttribute> found = null;
                foreach (Attribute attribute in member.Attributes)
                {
                    if (attribute is OnValueChangedAttribute handler)
                    {
                        found = found ?? new List<OnValueChangedAttribute>();
                        found.Add(handler);
                    }
                }

                handlers = found == null ? noHandlers : found.ToArray();
                handlerCache.Add(member, handlers);
            }

            return handlers;
        }

        /// <summary>Queues the handlers of every marked node and its ancestors; called after each apply of the tree.</summary>
        public void Flush()
        {
            InlineHost host = tree.Host;
            if (FlushMarks() && host != null && !host.HostTree.IsDisposed)
            {
                // Q15: an edit inside an inline editor is a child change of the host node; the host tree runs the handlers.
                host.HostTree.Changes.Add(host.Node, true);
            }
        }

        /// <summary>
        /// Flushes the tree, then each host tree up the chain, so a change inside an inline editor runs the hosts' handlers in the same queue.
        /// <paramref name="current"/> gives the node that now stands for a host node whose list changed in the same write.
        /// </summary>
        public void FlushWithHosts(Func<QuetzProperty, QuetzProperty> current)
        {
            ValueChangeTracker tracker = this;
            while (tracker.FlushMarks())
            {
                InlineHost host = tracker.tree.Host;
                if (host == null || host.HostTree.IsDisposed)
                {
                    return;
                }

                tracker = host.HostTree.Changes;
                tracker.Add(current(host.Node), true);
            }
        }

        /// <summary>False when nothing was marked or a batch holds the marks back.</summary>
        private bool FlushMarks()
        {
            if (marks.Count == 0 || batchDepth > 0)
            {
                return false;
            }

            // Handlers queued below may mark more (through a value entry). Outside a draw a handler runs at once and its own write flushes
            // again, so this pass walks a copy of the marks.
            Mark[] pending = marks.ToArray();
            marks.Clear();
            foreach (Mark mark in pending)
            {
                ScheduleFor(mark.Node, mark.ChildOnly);
            }

            return true;
        }

        /// <summary>Queues the handlers a change of <paramref name="node"/> runs: its own (all, or IncludeChildren only), then its ancestors' IncludeChildren ones.</summary>
        private void ScheduleFor(QuetzProperty node, bool childOnly)
        {
            if (tree.IsDisposed)
            {
                return;
            }

            ScheduleHandlers(node, childOnly, false);
            for (QuetzProperty ancestor = node.Parent; ancestor != null; ancestor = ancestor.Parent)
            {
                ScheduleHandlers(ancestor, true, false);
            }
        }

        /// <summary>
        /// On every Layout, after the state refresh: stores each watched node's value signature; after an undo or redo, first queues the
        /// InvokeOnUndoRedo handlers of the nodes whose signature moved (A3).
        /// </summary>
        public void CheckUndo(bool undoPerformed)
        {
            EnsureWatched();
            foreach (QuetzProperty node in watched)
            {
                long signature = Signature(node);
                if (undoPerformed && signatures.TryGetValue(node, out long stored) && stored != signature)
                {
                    ScheduleHandlers(node, false, true);
                }

                signatures[node] = signature;
            }
        }

        private void Add(QuetzProperty node, bool childOnly)
        {
            for (int i = 0; i < marks.Count; i++)
            {
                if (marks[i].Node == node)
                {
                    if (!childOnly && marks[i].ChildOnly)
                    {
                        marks[i] = new Mark(node, false);
                    }

                    return;
                }
            }

            marks.Add(new Mark(node, childOnly));
            if (DrawContext.Active == null)
            {
                // A write outside any draw (a value entry set from project code): its apply has already run. A batch defers this.
                Flush();
            }
        }

        private void EndBatch()
        {
            if (batchDepth == 0)
            {
                return;
            }

            batchDepth--;
            Flush();
        }

        private void ScheduleHandlers(QuetzProperty node, bool includeChildrenOnly, bool fromUndo)
        {
            OnValueChangedAttribute[] handlers = Handlers(node);
            for (int i = 0; i < handlers.Length; i++)
            {
                OnValueChangedAttribute handler = handlers[i];
                if (includeChildrenOnly && !handler.IncludeChildren || fromUndo && !handler.InvokeOnUndoRedo)
                {
                    continue;
                }

                DrawContext active = DrawContext.Active;
                if (active != null && !active.ClaimHandler(node, i))
                {
                    continue;
                }

                string undoName = "Change " + UndoLabel(node);
                string key = "on-value-changed:" + TypeNames.Format(tree.RootType) + "." + node.Path + ":" + handler.Action;
                DrawContext.Schedule(new PendingAction(tree, tree.Targets, undoName, () => Invoke(node, handler.Action, undoName, fromUndo), key));
            }
        }

        /// <summary>
        /// Runs one handler per target on the target's live parent (a static handler once). As K8 orders it, undo is recorded and the targets set dirty
        /// before the calls and prefab modifications recorded after them; after an undo no undo is recorded, so the redo stack survives.
        /// </summary>
        private void Invoke(QuetzProperty node, string action, string undoName, bool fromUndo)
        {
            string owner = node.Member?.Member?.DeclaringType != null ? TypeNames.Format(node.Member.Member.DeclaringType) : TypeNames.Format(tree.RootType);
            // The warnings' own key: a failure of the scheduled run logs its error under the action's key (Decisions.md K3).
            string key = "on-value-changed:" + owner + "." + node.Name + ":" + action + ":unbound";
            if (string.IsNullOrEmpty(action) || action[0] == '$')
            {
                InvokeGuard.LogOnce(key, $"{owner}.{node.Name}: the OnValueChanged action \"{action}\" is not a method name or an @-expression; it does not run.");
                return;
            }

            ActionSlot expression = action[0] == QuetzExpressionParser.Prefix ? ActionSlotFor(node, action) : null;

            Object[] targets = tree.Targets;
            if (!fromUndo)
            {
                Undo.RecordObjects(targets, undoName);
            }

            foreach (Object target in targets)
            {
                EditorUtility.SetDirty(target);
            }

            try
            {
                for (int i = 0; i < targets.Length; i++)
                {
                    if (!PropertyPathWalker.TryGetParent(node, i, out object parent))
                    {
                        continue;
                    }

                    if (expression != null)
                    {
                        // Per target on its live parent; a struct parent is written back up the chain (A5 order as for a method).
                        string context = $"{owner}.{node.Name} (OnValueChanged \"{action}\")";
                        PropertyPathWalker.TryInvokeOnParent(node, i, live => expression.TryInvokeReported(live, context, out _));
                        continue;
                    }

                    if (!MemberResolver.TryFindAction(parent.GetType(), action, out ResolvedMember member))
                    {
                        InvokeGuard.LogOnce(key, $"{owner}.{node.Name}: the OnValueChanged method \"{action}\" was not found.");
                        return;
                    }

                    if (member.IsStatic)
                    {
                        InvokeGuard.TryRunReported(() => member.Read(null), $"{owner}.{action} (OnValueChanged of {node.Name})");
                        break;
                    }

                    int index = i;
                    InvokeGuard.TryRunReported(() => PropertyPathWalker.TryInvokeOnParent(node, index, live => member.Read(live)),
                        $"{owner}.{action} (OnValueChanged of {node.Name})");
                }
            }
            finally
            {
                // Also when a handler ends the GUI event with ExitGUI: the targets were set dirty, so their prefab overrides are recorded.
                foreach (Object target in targets)
                {
                    if (target != null)
                    {
                        PrefabUtility.RecordPrefabInstancePropertyModifications(target);
                    }
                }
            }
        }

        /// <summary>The slot of an "@" OnValueChanged action, one per (member, text) for the domain.</summary>
        private static ActionSlot ActionSlotFor(QuetzProperty node, string action)
        {
            MemberEntry member = node.Member;
            if (member == null)
            {
                return ActionSlot.Create(action, "slot:?." + node.Name + ":OnValueChanged.Action:" + action);
            }

            if (!actionSlots.TryGetValue((member, action), out ActionSlot slot))
            {
                slot = ActionSlot.Create(action, SlotKeys.Make(member.Member?.DeclaringType, member.Name, "OnValueChanged", "Action", action));
                actionSlots.Add((member, action), slot);
            }

            return slot;
        }

        /// <summary>The label an undo step of the node is named after: the drawn label, else the member's nicified name.</summary>
        public static string UndoLabel(QuetzProperty node)
        {
            string text = node.State.Label.text;
            if (string.IsNullOrEmpty(text) || node.State.LabelHidden)
            {
                text = node.Member != null ? node.Member.NiceName : node.Name;
            }

            return text;
        }

        private void EnsureWatched()
        {
            if (watchedVersion == tree.StructureVersion)
            {
                return;
            }

            watchedVersion = tree.StructureVersion;
            watched.Clear();
            if (tree.HasBuiltRoots)
            {
                foreach (QuetzProperty root in tree.RootProperties)
                {
                    CollectWatched(root);
                }
            }

            List<QuetzProperty> stale = null;
            foreach (QuetzProperty node in signatures.Keys)
            {
                if (!watched.Contains(node))
                {
                    stale = stale ?? new List<QuetzProperty>();
                    stale.Add(node);
                }
            }

            if (stale != null)
            {
                foreach (QuetzProperty node in stale)
                {
                    signatures.Remove(node);
                }
            }
        }

        private void CollectWatched(QuetzProperty node)
        {
            foreach (OnValueChangedAttribute handler in Handlers(node))
            {
                if (handler.InvokeOnUndoRedo)
                {
                    watched.Add(node);
                    break;
                }
            }

            List<QuetzProperty> children = node.BuiltChildren;
            if (children == null)
            {
                return;
            }

            foreach (QuetzProperty child in children)
            {
                CollectWatched(child);
            }
        }

        /// <summary>The serialized content hash, or for a reflected member a hash of the values read on Layout.</summary>
        private static long Signature(QuetzProperty node)
        {
            if (node.Kind == PropertyKind.Reflected)
            {
                object[] values = node.State.ReflectedValues;
                long hash = 17;
                if (values != null)
                {
                    foreach (object value in values)
                    {
                        hash = hash * 31 + Hash(node, value);
                    }
                }

                return hash;
            }

            SerializedProperty property = node.SerializedProperty;
            return property != null ? property.contentHash : 0L;
        }

        /// <summary>
        /// A value's hash: a Unity object by reference, a primitive, enum, string or decimal directly; any other GetHashCode is project
        /// code and runs inside InvokeGuard (a throw hashes as 0 and is logged once).
        /// </summary>
        private static int Hash(QuetzProperty node, object value)
        {
            if (value == null)
            {
                return 0;
            }

            if (value is Object unityObject)
            {
                return unityObject == null ? 0 : RuntimeHelpers.GetHashCode(unityObject);
            }

            Type type = value.GetType();
            if (type.IsPrimitive || type.IsEnum || value is string || value is decimal)
            {
                return value.GetHashCode();
            }

            return guardedHash.TryHash(value, node.Member.HashKey, out int hash) ? hash : 0;
        }

        /// <summary>object.GetHashCode inside InvokeGuard through a delegate made once, so a Layout allocates no closure.</summary>
        private sealed class GuardedHash
        {
            private readonly Func<int> call;
            private object operand;

            public GuardedHash()
            {
                call = Call;
            }

            public bool TryHash(object value, string key, out int hash)
            {
                operand = value;
                bool succeeded = InvokeGuard.TryGet(call, key, out hash);
                operand = null;
                return succeeded;
            }

            private int Call()
            {
                object value = operand;
                return value.GetHashCode();
            }
        }

        /// <summary>A batch of changes of one tree: see <see cref="Batch"/>. A default-constructed scope holds nothing back.</summary>
        public readonly struct BatchScope : IDisposable
        {
            private readonly ValueChangeTracker tracker;

            public BatchScope(ValueChangeTracker tracker)
            {
                this.tracker = tracker;
                if (tracker != null)
                {
                    tracker.batchDepth++;
                }
            }

            public void Dispose()
            {
                tracker?.EndBatch();
            }
        }

        private readonly struct Mark
        {
            public readonly QuetzProperty Node;
            public readonly bool ChildOnly;

            public Mark(QuetzProperty node, bool childOnly)
            {
                Node = node;
                ChildOnly = childOnly;
            }
        }
    }
}