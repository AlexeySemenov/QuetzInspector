using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Diagnostics;
using PD.QuetzInspector.Editor.Drawing;
using PD.QuetzInspector.Editor.Drawing.InlineEditors;
using PD.QuetzInspector.Editor.Drawing.Lists;
using PD.QuetzInspector.Editor.Drawing.ManagedReferences;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Unity;
using PD.QuetzInspector.Editor.Values;
using PD.QuetzInspector.Editor.Values.ManagedReferences;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor
{
    /// <summary>The members of the inspected objects, as Quetz draws them.</summary>
    public sealed class QuetzPropertyTree : IDisposable
    {
        /// <summary>
        /// The longest array Unity compares and lists over several targets; its default is 64, and a string is an array of its UTF-8 bytes. Past
        /// the limit two different strings of one length read as equal, and a list as empty (Decisions.md, K39).
        /// </summary>
        private const int MultiEditArrayLimit = 4096;

        private readonly object[] weakTargets;
        private readonly Object[] targets;
        private List<QuetzProperty> rootProperties;
        private long lastFingerprint = long.MinValue;
        private bool undoPerformed;
        private bool rebuildPending;
        private bool resyncPending;
        private bool skipUntilLayout;
        private SerializedObject[] singleTargets;
        private int[] singleTargetStamps;
        private int layoutStamp;
        private int[] lastDirtyCounts;
        private NestedTreeCache nested;

        internal Action RepaintRequest;

        internal QuetzPropertyTree(SerializedObject serializedObject) : this(serializedObject, null, null)
        {
        }

        internal QuetzPropertyTree(SerializedObject serializedObject, ExpansionOverlay overlay) : this(serializedObject, overlay, null)
        {
        }

        /// <param name="host">The inline-editor node a nested tree is drawn for; null for an inspector's own tree.</param>
        internal QuetzPropertyTree(SerializedObject serializedObject, ExpansionOverlay overlay, InlineHost host)
        {
            UnitySerializedObject = serializedObject;
            Overlay = overlay;
            Host = host;
            targets = serializedObject.targetObjects;
            weakTargets = new object[targets.Length];
            for (int i = 0; i < targets.Length; i++)
            {
                weakTargets[i] = targets[i];
            }

            if (targets.Length > 1 && serializedObject.maxArraySizeForMultiEditing < MultiEditArrayLimit && TargetsAlive())
            {
                // Unity works out its mixed flags again only after both calls; until then they belong to other properties.
                serializedObject.maxArraySizeForMultiEditing = MultiEditArrayLimit;
                serializedObject.SetIsDifferentCacheDirty();
                serializedObject.Update();
            }

            RootType = targets.Length > 0 && targets[0] != null ? targets[0].GetType() : typeof(Object);
#if UNITY_6000_0_OR_NEWER
            // Decisions.md, L1 (root inset): on 6000.3 a ScriptableObject's root list sits directly in the host's padded group; a nested tree's
            // root is inline content in its host's list.
            WrapsRoot = host != null || !(targets.Length > 0 && targets[0] is ScriptableObject);
#else
            WrapsRoot = true;
#endif
            Changes = new ValueChangeTracker(this);
            Undo.undoRedoPerformed += OnUndoRedoPerformed;
        }

        public SerializedObject UnitySerializedObject { get; }

        public IReadOnlyList<object> WeakTargets => weakTargets;

        public IReadOnlyList<QuetzProperty> RootProperties
        {
            get
            {
                EnsureBuilt();
                return rootProperties;
            }
        }

        internal bool IsDisposed { get; private set; }

        internal Object[] Targets => targets;

        internal Type RootType { get; }

        /// <summary>Decisions.md, L1: the root list is wrapped in one extra GUIStyle.none vertical group (MonoBehaviour, or any target on 2022.3).</summary>
        internal bool WrapsRoot { get; }

        /// <summary>Non-null in dumps and InspectAll: expansion lives here instead of the persisted store.</summary>
        internal ExpansionOverlay Overlay { get; }

        /// <summary>The inline-editor node a nested tree is drawn for (Decisions.md, K30); null for an inspector's own tree.</summary>
        internal InlineHost Host { get; }

        /// <summary>The lists' page and search state, keyed by list path, for the tree's lifetime (Decisions.md, K34).</summary>
        internal ListUiState ListUi { get; } = new ListUiState();

        /// <summary>The nested trees of this tree's inline editors, created on first use and disposed with the tree.</summary>
        internal NestedTreeCache Nested => nested ?? (nested = new NestedTreeCache(this));

        /// <summary>The targets' managed references whose type no longer loads, refreshed when the dirty fingerprint moves.</summary>
        internal MissingTypes MissingTypes { get; } = new MissingTypes();

        /// <summary>The managed-reference slot that holds each object first in the current pass; a later one is an alias (Decisions.md, K29).</summary>
        internal ManagedReferenceAliases ManagedAliases { get; } = new ManagedReferenceAliases();

        /// <summary>
        /// This Layout follows an undo or redo: a list or managed reference that changed shape is rebuilt under A3 alone (Decisions.md, K26).
        /// </summary>
        internal bool LayoutFollowsUndo { get; private set; }

        /// <summary>
        /// A target's dirty count moved since the tree last agreed with its targets and is not zero: something outside Quetz wrote, and a shape
        /// change seen on this Layout counts as structural (Decisions.md, K26; a save resets the count, a reload or import leaves it).
        /// </summary>
        internal bool OutsideDirtied { get; private set; }

        /// <summary>m_Script, drawn disabled above the members and never recorded; null when the object has none.</summary>
        internal SerializedProperty ScriptProperty { get; private set; }

        /// <summary>OnValueChanged bookkeeping: changed nodes, the handlers they queue, the undo signatures (A3).</summary>
        internal ValueChangeTracker Changes { get; }

        /// <summary>Moves whenever nodes were built: a new root, or children built on first access.</summary>
        internal int StructureVersion { get; private set; }

        internal bool HasBuiltRoots => rootProperties != null;

        /// <summary>The fingerprint at the last point the tree and its targets agreed: after a Layout's update, an apply or a resync.</summary>
        internal long LastFingerprint => lastFingerprint;

        /// <summary>
        /// The node over the serialized property at <paramref name="propertyPath"/>, or null when the tree has none. Only the children on the way
        /// are built; with <paramref name="builtOnly"/> none are, and a node not built yet answers null.
        /// </summary>
        internal QuetzProperty Find(string propertyPath, bool builtOnly = false)
        {
            if (string.IsNullOrEmpty(propertyPath) || builtOnly && rootProperties == null)
            {
                return null;
            }

            return Find(RootProperties, GoldenMasterFormat.NormalizeUnityPath(propertyPath), builtOnly);
        }

        private static QuetzProperty Find(IReadOnlyList<QuetzProperty> nodes, string path, bool builtOnly)
        {
            for (int i = 0; i < nodes.Count; i++)
            {
                QuetzProperty node = nodes[i];
                if (node.Kind != PropertyKind.Group && (node.SerializedProperty == null || !path.StartsWith(node.UnityPath, StringComparison.Ordinal)))
                {
                    continue;
                }

                int length = node.Kind == PropertyKind.Group ? 0 : node.UnityPath.Length;
                if (length == path.Length)
                {
                    return node;
                }

                // A longer name that starts with this one is another member.
                if (length > 0 && path[length] != '.' && path[length] != '[' || builtOnly && !node.HasBuiltChildren)
                {
                    continue;
                }

                QuetzProperty found = Find(node.Children, path, builtOnly);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        /// <summary>True once after Undo.undoRedoPerformed, until the next Layout reads it (A3).</summary>
        internal bool ConsumeUndoPerformed()
        {
            bool value = undoPerformed;
            undoPerformed = false;
            return value;
        }

        internal void BumpStructureVersion()
        {
            StructureVersion++;
        }

        /// <summary>
        /// A drawer failed and ends the event with ExitGUI: Unity may run the event after it against the Layout that was cut short, so
        /// nothing is drawn until the next Layout (fewer GUILayout calls than Layout reserved is safe).
        /// </summary>
        internal void SkipUntilLayout()
        {
            skipUntilLayout = true;
        }

        /// <summary>Asks the next Layout to read the targets again and check the structure (after a button ran outside any draw).</summary>
        internal void MarkForResync()
        {
            resyncPending = true;
        }

        internal void Draw()
        {
            if (IsDisposed)
            {
                return;
            }

            ExitGuiObserver.Reset();
            bool dragged = Event.current.rawType == EventType.DragUpdated;
            DrawContext context = DrawContext.Enter(this);
            try
            {
                try
                {
                    DrawBody(context);
                }
                catch (Exception exception) when (ExitGuiObserver.Observe(exception))
                {
                    // Never reached: the filter only records whether an ExitGUIException is unwinding, for the scopes below.
                }
            }
            finally
            {
                if (!IsDisposed)
                {
                    ApplyIfModified();
                }

                DrawContext.Exit(context);
            }

            if (dragged && DrawContext.Current == null)
            {
                DragScroll.HandleUsed();
            }
        }

        private void DrawBody(DrawContext context)
        {
            if (!TargetsAlive())
            {
                return;
            }

            EventType eventType = Event.current.type;
            if (eventType == EventType.Layout)
            {
                skipUntilLayout = false;
                layoutStamp++;
                bool undo = ConsumeUndoPerformed();
                long fingerprint = Fingerprint();
                LayoutFollowsUndo = undo;
                OutsideDirtied = fingerprint != lastFingerprint && DirtiedSinceBaseline();
                if (undo || fingerprint != lastFingerprint)
                {
                    MissingTypes.Refresh(this, undo);
                }

                if (undo || resyncPending || fingerprint != lastFingerprint)
                {
                    // Written outside this SerializedObject (an undo, a button, anyone's SetDirty): read it again, and mark its mixed-value
                    // cache dirty first, which Update alone keeps.
                    UnitySerializedObject.SetIsDifferentCacheDirty();
                    UnitySerializedObject.Update();
                }
                else
                {
                    // Every Layout: play-mode scripts change fields without dirtying them. The return value is never a change signal.
                    UnitySerializedObject.UpdateIfRequiredOrScript();
                }

                lastFingerprint = fingerprint;
                TakeDirtyBaseline(false);
                if (resyncPending)
                {
                    resyncPending = false;
                    if (rootProperties != null && !StructureCheck.Holds(this))
                    {
                        rebuildPending = true;
                    }
                }

                if (rebuildPending)
                {
                    rebuildPending = false;
                    rootProperties = null;
                }

                EnsureBuilt();
                StateRefresher.Refresh(this);

                // Decisions.md, K30: nested trees no longer drawn are swept once per host Layout, also when no inline editor draws.
                nested?.NoteLayout(context);
                Changes.CheckUndo(undo);
                LayoutFollowsUndo = false;
                OutsideDirtied = false;
            }
            else if (rootProperties == null || rebuildPending || skipUntilLayout)
            {
                // Structure is decided on Layout only; draw from the next one (fewer GUILayout calls than Layout reserved is safe).
                RequestRepaint();
                return;
            }

            ScriptRow.Draw(this);
            context.FirstRootBlock = FirstRootBlock();
            int fractions = FractionalLayout.BeginTree();
            try
            {
                using (RootLayout.Begin(this))
                {
                    for (int i = 0; i < rootProperties.Count && !context.Aborted; i++)
                    {
                        PropertyDrawing.Draw(rootProperties[i], context);
                    }
                }
            }
            finally
            {
                FractionalLayout.EndTree(fractions);
            }
        }

        /// <summary>The first root node that takes a block this frame: a Header on it is 20 px high (Decisions.md, L3).</summary>
        private QuetzProperty FirstRootBlock()
        {
            for (int i = 0; i < rootProperties.Count; i++)
            {
                if (PropertyDrawing.IsDrawnAsBlock(rootProperties[i]))
                {
                    return rootProperties[i];
                }
            }

            return null;
        }

        /// <summary>
        /// Pending SerializedProperty writes are applied, the dirty fingerprint is taken again, and the nodes marked changed queue their
        /// OnValueChanged handlers, which run after the apply (A5).
        /// </summary>
        internal void ApplyIfModified()
        {
            if (IsDisposed || !TargetsAlive())
            {
                return;
            }

            if (UnitySerializedObject.hasModifiedProperties)
            {
                UnitySerializedObject.ApplyModifiedProperties();
                lastFingerprint = Fingerprint();
                TakeDirtyBaseline(true);
            }

            Changes.Flush();
        }

        /// <summary>Reads the targets again when their dirty counts moved since the tree last agreed with them (a drawer's in-place heal).</summary>
        internal void ResyncIfFingerprintMoved()
        {
            if (!IsDisposed && TargetsAlive() && Fingerprint() != lastFingerprint)
            {
                ResyncAfterExternalWrite();
            }
        }

        /// <summary>After a write outside the SerializedObject: read it again, take the fingerprint, check the structure (abort rule).</summary>
        internal void ResyncAfterExternalWrite()
        {
            if (IsDisposed || !TargetsAlive())
            {
                return;
            }

            // A write through another SerializedObject leaves this one's mixed-value cache stale across Update unless it is marked dirty.
            UnitySerializedObject.SetIsDifferentCacheDirty();
            UnitySerializedObject.Update();
            lastFingerprint = Fingerprint();
            TakeDirtyBaseline(true);
            if (rootProperties != null && !rebuildPending && !StructureCheck.Holds(this))
            {
                InvalidateStructure();
                DrawContext.Active?.StructureChanged();
                RequestRepaint();
            }
        }

        /// <summary>
        /// Whether the property's value differs between the targets. Unity's hasMultipleDifferentValues also says so for equal values in
        /// the members after a managed reference whose type differs between the targets (Odin, which compares values, records them as
        /// equal), so a mixed answer is checked against each target's own data.
        /// </summary>
        internal bool DiffersAcrossTargets(SerializedProperty property)
        {
            if (property == null || targets.Length < 2 || !property.hasMultipleDifferentValues)
            {
                return false;
            }

            SerializedProperty first = SingleTargetProperty(0, property.propertyPath);
            if (first == null)
            {
                return true;
            }

            for (int i = 1; i < targets.Length; i++)
            {
                SerializedProperty other = SingleTargetProperty(i, property.propertyPath);
                if (other == null || !SerializedProperty.DataEquals(first, other))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The property on a SerializedObject of target <paramref name="index"/> alone, read again once per Layout; null when that target
        /// was destroyed (the caller then keeps Unity's answer).
        /// </summary>
        private SerializedProperty SingleTargetProperty(int index, string path)
        {
            if (targets[index] == null)
            {
                return null;
            }

            if (singleTargets == null)
            {
                singleTargets = new SerializedObject[targets.Length];
                singleTargetStamps = new int[targets.Length];
            }

            SerializedObject single = singleTargets[index];
            if (single == null || single.targetObject != targets[index])
            {
                single?.Dispose();
                single = new SerializedObject(targets[index]);
                singleTargets[index] = single;
                singleTargetStamps[index] = layoutStamp;
            }
            else if (singleTargetStamps[index] != layoutStamp)
            {
                single.UpdateIfRequiredOrScript();
                singleTargetStamps[index] = layoutStamp;
            }

            return single.FindProperty(path);
        }

        /// <summary>The sum of the targets' dirty counts: it moves on every recorded change, ours or anyone else's.</summary>
        internal long Fingerprint()
        {
            long sum = 0;
            foreach (Object target in targets)
            {
                if (target != null)
                {
                    sum += EditorUtility.GetDirtyCount(target);
                }
            }

            return sum;
        }

        /// <summary>
        /// Each target's dirty count, taken whenever the fingerprint is: the baseline of <see cref="OutsideDirtied"/>. After this tree's own write
        /// (<paramref name="ownWrite"/>: an apply, a resync after a write, a handler run) the count is also acknowledged for every tree that shows
        /// the target; a count read on Layout ends an acknowledgement of another one, such as the count before a save (Decisions.md, K26).
        /// </summary>
        private void TakeDirtyBaseline(bool ownWrite)
        {
            if (lastDirtyCounts == null || lastDirtyCounts.Length != targets.Length)
            {
                lastDirtyCounts = new int[targets.Length];
            }

            for (int i = 0; i < targets.Length; i++)
            {
                int count = targets[i] != null ? EditorUtility.GetDirtyCount(targets[i]) : 0;
                lastDirtyCounts[i] = count;
                if (targets[i] == null)
                {
                    continue;
                }

                if (ownWrite)
                {
                    OutsideChanges.Acknowledge(targets[i], count);
                }
                else
                {
                    OutsideChanges.Observe(targets[i], count);
                }
            }
        }

        /// <summary>
        /// Whether a target's dirty count moved since the baseline and is not zero, to a count no tree acknowledged as its own write or as the end
        /// of the handlers it ran: an outside write, not a save, a reload or an import, and not another inspector's write.
        /// </summary>
        private bool DirtiedSinceBaseline()
        {
            if (lastDirtyCounts == null || lastDirtyCounts.Length != targets.Length)
            {
                return false;
            }

            for (int i = 0; i < targets.Length; i++)
            {
                int count = targets[i] != null ? EditorUtility.GetDirtyCount(targets[i]) : 0;
                if (count != lastDirtyCounts[i] && count > 0 && !OutsideChanges.IsAcknowledged(targets[i], count))
                {
                    return true;
                }
            }

            return false;
        }

        internal void RequestRepaint()
        {
            RepaintRequest?.Invoke();
        }

        /// <summary>Rebuilds the nodes on the next Layout (abort rule): the current event keeps drawing what its Layout reserved.</summary>
        internal void InvalidateStructure()
        {
            rebuildPending = true;
        }

        internal bool TargetsAlive()
        {
            if (targets.Length == 0)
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

        private void EnsureBuilt()
        {
            if (rootProperties != null)
            {
                return;
            }

            rootProperties = new List<QuetzProperty>();
            StructureVersion++;
            if (IsDisposed || !TargetsAlive())
            {
                return;
            }

            ScriptProperty = TreeBuilder.BuildRoot(this, rootProperties);
        }

        private void OnUndoRedoPerformed()
        {
            undoPerformed = true;
        }

        public void Dispose()
        {
            if (IsDisposed)
            {
                return;
            }

            IsDisposed = true;
            Undo.undoRedoPerformed -= OnUndoRedoPerformed;
            if (singleTargets != null)
            {
                foreach (SerializedObject single in singleTargets)
                {
                    single?.Dispose();
                }

                singleTargets = null;
            }

            nested?.Dispose();
            nested = null;
            rootProperties?.Clear();
            RepaintRequest = null;
        }
    }
}