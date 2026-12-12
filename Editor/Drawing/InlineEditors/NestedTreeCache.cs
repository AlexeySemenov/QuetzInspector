using System;
using System.Collections.Generic;
using System.Reflection;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Unity;
using PD.QuetzInspector.Editor.Utilities;
using PD.QuetzInspector.Editor.Values;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Drawing.InlineEditors
{
    /// <summary>
    /// The nested trees and cached editors one host tree's inline editors draw (Decisions.md, K30), one per inline-editor node and object set,
    /// created only when the node draws its members (visible, on its page, open), swept after <see cref="UnusedLayouts"/> host Layouts without a
    /// draw or once an object is destroyed, and all disposed with the host tree (dumps and Inspect All dispose theirs).
    /// </summary>
    internal sealed class NestedTreeCache : IDisposable
    {
        /// <summary>Host Layouts an entry may go undrawn before it is disposed.</summary>
        public const int UnusedLayouts = 60;

        private static int liveTrees;
        private static int liveEditors;

        private readonly List<NestedEntry> entries = new List<NestedEntry>();
        private long lastLayout = -1L;
        private int layoutCount;
        private bool disposed;

        public NestedTreeCache(QuetzPropertyTree host)
        {
            Host = host;
        }

        public QuetzPropertyTree Host { get; }

        /// <summary>Nested trees alive in the domain, for the harnesses: back to its baseline once every host tree is disposed.</summary>
        internal static int LiveTrees => liveTrees;

        /// <summary>Cached editors alive in the domain, for the harnesses.</summary>
        internal static int LiveEditors => liveEditors;

        /// <summary>Entries this cache holds.</summary>
        internal int Count => entries.Count;

        /// <summary>
        /// Called on Layout by every inline editor the host draws: the first call of a host Layout counts it and sweeps the entries unused for
        /// <see cref="UnusedLayouts"/> Layouts or holding a destroyed object; later calls of the same Layout do nothing.
        /// </summary>
        public void NoteLayout(DrawContext context)
        {
            if (disposed || context == null || context.Pass == lastLayout)
            {
                return;
            }

            lastLayout = context.Pass;
            layoutCount++;
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                NestedEntry entry = entries[i];
                if (layoutCount - entry.LastUsed > UnusedLayouts || !entry.ObjectsAlive())
                {
                    Remove(i);
                }
            }
        }

        /// <summary>
        /// The node's entry for <paramref name="objects"/> (one object per host target, every one non-null and of one type): the node's current
        /// entry when it still matches, else a new one; an entry this node or an earlier node at its path held for other objects is disposed.
        /// Null when the entry cannot be made (logged).
        /// </summary>
        public NestedEntry Acquire(QuetzProperty node, Object[] objects, int depth)
        {
            if (disposed)
            {
                return null;
            }

            NestedEntry current = node.Inline.Entry;
            if (current != null && !current.IsDisposed && current.Matches(node, objects))
            {
                current.LastUsed = layoutCount;
                return current;
            }

            for (int i = entries.Count - 1; i >= 0; i--)
            {
                // A node at this path is unique in the tree: an entry for it from before a rebuild, or for other objects, is stale.
                if (ReferenceEquals(entries[i].Node, node) || entries[i].Node.Path == node.Path)
                {
                    Remove(i);
                }
            }

            NestedEntry created = NestedEntry.Create(node, objects, depth);
            if (created == null)
            {
                return null;
            }

            created.LastUsed = layoutCount;
            entries.Add(created);
            return created;
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                Remove(i);
            }

            lastLayout = -1L;
        }

        private void Remove(int index)
        {
            NestedEntry entry = entries[index];
            entries.RemoveAt(index);
            entry.Dispose();
        }

        internal static void CountTree(int delta)
        {
            liveTrees += delta;
        }

        internal static void CountEditor(int delta)
        {
            liveEditors += delta;
        }
    }

    /// <summary>
    /// How an inlined object set is drawn: Quetz's nested tree, unless Unity would pick a project's or a package's own editor for it, which then
    /// draws through Editor.CreateCachedEditor (a QuetzEditor with the host as its inline host). An editor that only builds UI Toolkit
    /// content falls back to the nested tree (Decisions.md, K30).
    /// </summary>
    internal enum NestedKind
    {
        Tree,
        QuetzEditor,
        CustomEditor
    }

    /// <summary>
    /// One inline editor's members: a nested Quetz tree over its own SerializedObject of the inlined objects, or a cached editor. A project's
    /// IMGUI editor starts with the GUI state Odin hands an inlined editor and every piece of state it changes is restored after it. A custom
    /// editor that throws is logged once with its stack, ends the event so Unity resets its layout stacks, and draws an error box from then on.
    /// </summary>
    internal sealed class NestedEntry : IDisposable
    {
        private static readonly Dictionary<(Type, bool), NestedKind> kinds = new Dictionary<(Type, bool), NestedKind>();

        private readonly Object[] objects;
        private readonly SerializedObject serializedObject;
        private UnityEditor.Editor editor;
        private string fault;

        private NestedEntry(QuetzProperty node, Object[] objects, SerializedObject serializedObject, QuetzPropertyTree tree, UnityEditor.Editor editor)
        {
            Node = node;
            this.objects = objects;
            this.serializedObject = serializedObject;
            Tree = tree;
            this.editor = editor;
        }

        /// <summary>The host node the members are drawn for.</summary>
        public QuetzProperty Node { get; }

        /// <summary>The nested tree; null when an editor draws the members.</summary>
        public QuetzPropertyTree Tree { get; private set; }

        /// <summary>The host Layout count of the entry's last draw (NestedTreeCache).</summary>
        public int LastUsed { get; set; }

        public bool IsDisposed { get; private set; }

        /// <summary>
        /// A new entry for <paramref name="objects"/>, drawn by a nested tree or by the editor Unity would pick; null, logged once, when Unity
        /// cannot make a SerializedObject or an editor of them.
        /// </summary>
        public static NestedEntry Create(QuetzProperty node, Object[] objects, int depth)
        {
            Object[] own = Distinct(objects);
            NestedKind kind = KindFor(own[0], own.Length > 1);
            InlineHost host = new InlineHost(node, depth);
            if (kind != NestedKind.Tree)
            {
                UnityEditor.Editor created = null;
                try
                {
                    UnityEditor.Editor.CreateCachedEditor(own, null, ref created);
                }
                catch (Exception exception) when (!InvokeGuard.IsExitGui(exception))
                {
                    InvokeGuard.LogErrorOnce("inline-editor-create:" + TypeNames.Format(own[0].GetType()),
                        $"The editor of {TypeNames.Format(own[0].GetType())} could not be created for an inline editor: {InvokeGuard.Describe(exception)}");
                    DestroyEditor(created);
                    return null;
                }

                if (created == null)
                {
                    return null;
                }

                NestedTreeCache.CountEditor(1);
                if (created is QuetzEditor quetzEditor)
                {
                    quetzEditor.SetInlineHost(host);
                }

                return new NestedEntry(node, Copy(objects), null, null, created);
            }

            SerializedObject serialized = new SerializedObject(own);
            QuetzPropertyTree tree = new QuetzPropertyTree(serialized, host.Overlay, host) { RepaintRequest = node.Tree.RequestRepaint };
            NestedTreeCache.CountTree(1);
            return new NestedEntry(node, Copy(objects), serialized, tree, null);
        }

        /// <summary>Whether the entry was made for this node and these objects, target by target.</summary>
        public bool Matches(QuetzProperty node, Object[] current)
        {
            if (!ReferenceEquals(Node, node) || current.Length != objects.Length)
            {
                return false;
            }

            for (int i = 0; i < objects.Length; i++)
            {
                if (!ReferenceEquals(objects[i], current[i]))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Whether every inlined object still exists.</summary>
        public bool ObjectsAlive()
        {
            for (int i = 0; i < objects.Length; i++)
            {
                if (objects[i] == null)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Draws the members in the current layout group; a change inside an editor is a child change of the host node (Q15).</summary>
        public void Draw()
        {
            if (IsDisposed)
            {
                return;
            }

            if (Tree != null)
            {
                Tree.Draw();
                return;
            }

            if (editor == null)
            {
                return;
            }

            if (fault != null)
            {
                Rect row = QuetzLayout.FieldRow(QuetzLayout.LineHeight);
                EditorGUI.HelpBox(row, fault, MessageType.Error);
                return;
            }

            DrawEditor();
        }

        private void DrawEditor()
        {
            QuetzPropertyTree host = Node.Tree;

            // A QuetzEditor's own tree reports its changes to the host (InlineHost); another editor's are seen in the objects' dirty counts,
            // so a foldout it opens is not a change.
            bool reports = editor is QuetzEditor;
            long dirty = reports ? 0L : DirtySum();
            using (VerticalBlock block = VerticalBlock.Begin(GUIStyle.none))
            using (new EditorStateScope(reports ? NestedEditorStart.Host : StartFor(Node)))
            {
                try
                {
                    editor.OnInspectorGUI();
                }
                catch (Exception exception) when (!InvokeGuard.IsExitGui(exception))
                {
                    string type = TypeNames.Format(editor.GetType());
                    fault = type + " failed; see the console.";
                    InvokeGuard.LogErrorOnce("inline-editor:" + type, $"{type} failed while drawing the inline editor of {Node.Path}: {InvokeGuard.DescribeWithStack(exception)}");
                    host.SkipUntilLayout();
                    host.RequestRepaint();

                    // The editor may have left layout groups open: end the event so Unity resets its GUI stacks.
                    GUIUtility.ExitGUI();
                }

                if (!reports && DirtySum() != dirty)
                {
                    ValueChangeTracker.MarkChildChanged(Node);
                }
            }
        }

        /// <summary>
        /// The state a project's IMGUI editor starts with, as Odin hands it (Decisions.md, K30): a Foldout inline editor's, else a boxed one's
        /// (CompletelyHidden too). Its changes never leak into the host's next row.
        /// </summary>
        private static NestedEditorStart StartFor(QuetzProperty node)
        {
            return node.Inline != null && node.Inline.Attribute.ObjectFieldMode == InlineEditorObjectFieldModes.Foldout ? NestedEditorStart.Foldout : NestedEditorStart.Boxed;
        }

        private long DirtySum()
        {
            long sum = 0L;
            for (int i = 0; i < objects.Length; i++)
            {
                if (objects[i] != null)
                {
                    sum += EditorUtility.GetDirtyCount(objects[i]);
                }
            }

            return sum;
        }

        public void Dispose()
        {
            if (IsDisposed)
            {
                return;
            }

            IsDisposed = true;
            if (Tree != null)
            {
                Tree.Dispose();
                Tree = null;
                NestedTreeCache.CountTree(-1);
            }

            serializedObject?.Dispose();
            if (editor != null)
            {
                DestroyEditor(editor);
                editor = null;
                NestedTreeCache.CountEditor(-1);
            }
        }

        /// <summary>
        /// Whether a nested tree or an editor draws objects of this type: Unity's choice of editor, cached per type for the domain. No editor, a
        /// fallback editor (Quetz's own among them) or one that draws only UI Toolkit content gives the nested tree.
        /// </summary>
        private static NestedKind KindFor(Object target, bool multiEdit)
        {
            (Type, bool) key = (target.GetType(), multiEdit);
            if (kinds.TryGetValue(key, out NestedKind kind))
            {
                return kind;
            }

            kind = NestedKind.Tree;
            Type editorType = UnityInternals.FindCustomEditorType(target, multiEdit);
            if (editorType != null && !IsFallback(editorType))
            {
                if (typeof(QuetzEditor).IsAssignableFrom(editorType))
                {
                    kind = NestedKind.QuetzEditor;
                }
                else if (DrawsImgui(editorType))
                {
                    kind = NestedKind.CustomEditor;
                }
                else
                {
                    InvokeGuard.LogOnce("inline-editor-toolkit:" + TypeNames.Format(editorType),
                        $"{TypeNames.Format(editorType)} draws only UI Toolkit content; inline editors of {TypeNames.Format(key.Item1)} draw Quetz's own tree instead.");
                }
            }

            kinds.Add(key, kind);
            return kind;
        }

        private static bool IsFallback(Type editorType)
        {
            foreach (object attribute in editorType.GetCustomAttributes(typeof(CustomEditor), false))
            {
                if (attribute is CustomEditor custom && custom.isFallback)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Whether the editor overrides OnInspectorGUI, or builds no UI Toolkit content either (Unity's IMGUI default).</summary>
        private static bool DrawsImgui(Type editorType)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public;
            MethodInfo imgui = editorType.GetMethod(nameof(UnityEditor.Editor.OnInspectorGUI), flags, null, Type.EmptyTypes, null);
            MethodInfo toolkit = editorType.GetMethod(nameof(UnityEditor.Editor.CreateInspectorGUI), flags, null, Type.EmptyTypes, null);
            bool ownImgui = imgui != null && imgui.DeclaringType != typeof(UnityEditor.Editor);
            bool ownToolkit = toolkit != null && toolkit.DeclaringType != typeof(UnityEditor.Editor);
            return ownImgui || !ownToolkit;
        }

        /// <summary>The objects without repeats, in target order: every target holding one object edits it once.</summary>
        private static Object[] Distinct(Object[] objects)
        {
            int count = 0;
            Object[] own = new Object[objects.Length];
            for (int i = 0; i < objects.Length; i++)
            {
                if (Array.IndexOf(own, objects[i], 0, count) < 0)
                {
                    own[count++] = objects[i];
                }
            }

            if (count == own.Length)
            {
                return own;
            }

            Object[] trimmed = new Object[count];
            Array.Copy(own, trimmed, count);
            return trimmed;
        }

        private static Object[] Copy(Object[] objects)
        {
            Object[] copy = new Object[objects.Length];
            Array.Copy(objects, copy, objects.Length);
            return copy;
        }

        private static void DestroyEditor(UnityEditor.Editor target)
        {
            if (target != null)
            {
                Object.DestroyImmediate(target);
            }
        }
    }
}