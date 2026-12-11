using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Utilities;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Drawing.InlineEditors
{
    /// <summary>What the objects an inline editor's targets hold allow, read on Layout (Decisions.md, K30).</summary>
    internal enum InlineShape
    {
        /// <summary>Every target holds null.</summary>
        Null,

        /// <summary>Every target holds the same object, or objects of one type: one nested tree edits them.</summary>
        Value,

        /// <summary>Some targets hold null, or the objects differ in type: the object field only, mixed.</summary>
        Mixed,

        /// <summary>An object is already drawn by an enclosing tree, or the nesting is deeper than MaxDepth: the object field only.</summary>
        Guarded
    }

    /// <summary>
    /// Draws an inline-editor node (Decisions.md, Q21, K30, L25): the inlined objects' members in a nested Quetz tree, or in the editor Unity would
    /// pick for them when that is a project's or a package's own. Boxed: a box whose header holds a foldout, the label and the object field,
    /// collapsed by default. Foldout: a foldout row with the object field, the members indented below it. CompletelyHidden: the members only; a
    /// null list element gets an object-field row (D8), a null member draws nothing, as Odin's. Expanded = true starts open; ReadOnly stays
    /// expandable and greys the members (Q35, K16). No Script field and no header row of Unity's (Q21). Several targets share one nested tree
    /// when they hold one object or objects of one type; otherwise only the object field shows. Nested trees are made only when their members
    /// are drawn and are cached per host tree (NestedTreeCache). Past <see cref="MaxDepth"/> nested editors, or for an object an enclosing tree
    /// already draws, only the object field shows, logged once per node.
    /// </summary>
    internal static class InlineEditorDrawer
    {
        /// <summary>The nesting depth past which an inline editor draws its object field only.</summary>
        public const int MaxDepth = 8;

        public static void Draw(QuetzProperty node, GUIContent label)
        {
            InlineInfo info = node.Inline;
            if (Event.current.type == EventType.Layout)
            {
                Refresh(node);
                Acquire(node, info);
            }

            switch (info.Attribute.ObjectFieldMode)
            {
                case InlineEditorObjectFieldModes.Foldout:
                    DrawFoldoutMode(node, info, label);
                    return;
                case InlineEditorObjectFieldModes.CompletelyHidden:
                    DrawHiddenMode(node, info, label);
                    return;
                default:
                    DrawBoxedMode(node, info, label);
                    return;
            }
        }

        /// <summary>
        /// An inline editor draws its own nested tree, never children of the host tree. Called on every Layout's state walk for the visible nodes
        /// it reaches, before anything is drawn: the node reads its objects here, so its margins are known to the blocks drawn before it.
        /// </summary>
        public static bool DrawsChildren(QuetzProperty node)
        {
            Refresh(node);
            return false;
        }

        /// <summary>
        /// The side margins the inline editor's block gives the vertical list it is drawn in (Decisions.md, L1, L27): none for a box, and none
        /// while the members of a Foldout or CompletelyHidden editor are drawn (their closing row has none); a field row's otherwise.
        /// </summary>
        public static void Margins(QuetzProperty node, int indentLevel, out int left, out int right)
        {
            InlineInfo info = node.Inline;
            if (info.Attribute.ObjectFieldMode == InlineEditorObjectFieldModes.Boxed || info.ContentOpen)
            {
                left = 0;
                right = 0;
                return;
            }

            left = BlockMargins.Field;
            right = node.HasSuffix ? BlockMargins.Suffix : BlockMargins.Field;
        }

        /// <summary>The top margin the inline editor's first row starts with: none above a box or an empty block, a field row's otherwise.</summary>
        public static float LeadingTopMargin(QuetzProperty node)
        {
            InlineInfo info = node.Inline;
            return info.Attribute.ObjectFieldMode == InlineEditorObjectFieldModes.Boxed || DrawsNothing(node, info) ? 0f : 2f;
        }

        private static void DrawBoxedMode(QuetzProperty node, InlineInfo info, GUIContent label)
        {
            using (VerticalBlock box = VerticalBlock.Begin(InlineLayout.Box))
            {
                Rect boxRect = QuetzLayout.Override(box.Rect);
                if (Event.current.type == EventType.Repaint)
                {
                    InlineLayout.PaintBox(boxRect);
                }

                using (QuetzLayout.OverrideScope.InnerPinIfPinned(boxRect, InlineLayout.BoxInset, InlineLayout.BoxInset))
                {
                    Rect header = InlineLayout.HeaderRow();
                    Rect line = new Rect(header.x, header.y + (InlineLayout.HeaderHeight - QuetzLayout.LineHeight) * 0.5f, header.width, QuetzLayout.LineHeight);
                    ToggleOnHeader(node, info, line, boxRect, HeaderLabel(node, info, label));
                    if (info.ContentOpen)
                    {
                        info.Entry?.Draw();
                    }
                }
            }
        }

        private static void DrawFoldoutMode(QuetzProperty node, InlineInfo info, GUIContent label)
        {
            if (info.Shape != InlineShape.Value)
            {
                InlineLayout.ObjectRow(node, HeaderLabel(node, info, label));
                return;
            }

            Rect row = QuetzLayout.FieldRow(QuetzLayout.LineHeight);
            ToggleOnHeader(node, info, row, row, HeaderLabel(node, info, label));
            if (!info.ContentOpen)
            {
                return;
            }

            using (IndentScope.Add(1))
            {
                info.Entry?.Draw();
            }

            InlineLayout.EndRow();
        }

        private static void DrawHiddenMode(QuetzProperty node, InlineInfo info, GUIContent label)
        {
            if (!info.ContentOpen)
            {
                if (DrawsNothing(node, info))
                {
                    return;
                }

                // D8: a null element, which Odin draws a few pixels high, keeps a field to assign it.
                InlineLayout.ObjectRow(node, node.ElementOf != null ? GUIContent.none : label);
                return;
            }

            info.Entry?.Draw();
            InlineLayout.EndRow();
        }

        /// <summary>
        /// Whether the node leaves no block at all this frame: on 6000.3 a null CompletelyHidden member, where Odin draws nothing and the blocks
        /// around it keep their usual gap (PropertyDrawing leaves a zero space). On 2022.3 Odin leaves an empty full-width block there, 2 px
        /// below the block above it and 2 px above the next, which the node's own empty block gives. Read after Layout's state walk.
        /// </summary>
        public static bool TakesNoSpace(QuetzProperty node)
        {
#if UNITY_6000_0_OR_NEWER
            return node.Kind == PropertyKind.InlineEditor && DrawsNothing(node, node.Inline);
#else
            return false;
#endif
        }

        /// <summary>
        /// A CompletelyHidden member (not a list element) whose targets all hold null draws nothing, as Odin's; D8's object-field row is for
        /// list elements only.
        /// </summary>
        private static bool DrawsNothing(QuetzProperty node, InlineInfo info)
        {
            return info.Attribute.ObjectFieldMode == InlineEditorObjectFieldModes.CompletelyHidden && node.ElementOf == null && info.Shape == InlineShape.Null;
        }

        /// <summary>A header line with a foldout when the objects can be inlined; a click opens or closes the node from the next Layout.</summary>
        private static void ToggleOnHeader(QuetzProperty node, InlineInfo info, Rect line, Rect block, GUIContent label)
        {
            bool foldout = info.Shape == InlineShape.Value;
            bool expanded = node.State.Expanded;
            bool next = InlineLayout.Header(node, line, block, label, foldout, expanded);
            if (foldout && next != expanded)
            {
                PropertyState.SetExpanded(node, next);
            }
        }

        /// <summary>
        /// The label a header shows: the node's own for a member; for a list element the list's ListElementLabelName text, or none, as Odin's
        /// header shows it (the recorded label is the list's, Q11).
        /// </summary>
        private static GUIContent HeaderLabel(QuetzProperty node, InlineInfo info, GUIContent label)
        {
            if (node.ElementOf == null)
            {
                return label;
            }

            return info.HeaderLabel.text.Length > 0 ? info.HeaderLabel : GUIContent.none;
        }

        /// <summary>
        /// Layout only: reads the object each target holds (Unity's value for one target or equal targets, each target's own otherwise), what
        /// that set allows, and whether the members are drawn this frame.
        /// </summary>
        private static void Refresh(QuetzProperty node)
        {
            InlineInfo info = node.Inline;
            SerializedProperty property = node.SerializedProperty;
            Object[] targets = node.Tree.Targets;
            if (info.Objects == null || info.Objects.Length != targets.Length)
            {
                info.Objects = new Object[targets.Length];
            }

            if (property == null)
            {
                info.Shape = InlineShape.Null;
                info.ContentOpen = false;
                return;
            }

            if (targets.Length == 1 || !property.hasMultipleDifferentValues)
            {
                Object shared = property.objectReferenceValue;
                for (int i = 0; i < info.Objects.Length; i++)
                {
                    info.Objects[i] = shared;
                }
            }
            else
            {
                for (int i = 0; i < info.Objects.Length; i++)
                {
                    info.Objects[i] = PropertyPathWalker.TryGetValue(node, i, out object value) ? value as Object : null;
                }
            }

            info.Shape = ShapeOf(node, info.Objects);
            if (node.ElementOf != null && info.Attribute.ObjectFieldMode != InlineEditorObjectFieldModes.CompletelyHidden)
            {
                InlineLayout.RefreshHeaderLabel(node, info, info.Objects[0]);
            }

            bool hidden = info.Attribute.ObjectFieldMode == InlineEditorObjectFieldModes.CompletelyHidden;
            info.ContentOpen = info.Shape == InlineShape.Value && (hidden || node.State.Expanded);
        }

        private static InlineShape ShapeOf(QuetzProperty node, Object[] objects)
        {
            Object first = objects[0];
            bool anyNull = first == null;
            bool allNull = anyNull;
            bool oneType = true;
            for (int i = 1; i < objects.Length; i++)
            {
                bool isNull = objects[i] == null;
                anyNull |= isNull;
                allNull &= isNull;
                if (!isNull && first != null && objects[i].GetType() != first.GetType())
                {
                    oneType = false;
                }
            }

            if (allNull)
            {
                return InlineShape.Null;
            }

            if (anyNull || !oneType)
            {
                return InlineShape.Mixed;
            }

            return Guarded(node, objects) ? InlineShape.Guarded : InlineShape.Value;
        }

        /// <summary>
        /// Whether inlining the objects would recurse: one of them is a target of this tree or of a tree enclosing it (a cycle: an object that
        /// inlines itself, two that inline each other), or the nested tree would sit deeper than <see cref="MaxDepth"/>. Logged once per node.
        /// </summary>
        private static bool Guarded(QuetzProperty node, Object[] objects)
        {
            int depth = Depth(node.Tree) + 1;
            bool cycle = false;
            for (QuetzPropertyTree tree = node.Tree; tree != null && !cycle; tree = tree.Host?.HostTree)
            {
                Object[] drawn = tree.Targets;
                for (int i = 0; i < drawn.Length && !cycle; i++)
                {
                    for (int j = 0; j < objects.Length; j++)
                    {
                        if (ReferenceEquals(drawn[i], objects[j]))
                        {
                            cycle = true;
                            break;
                        }
                    }
                }
            }

            if (!cycle && depth <= MaxDepth)
            {
                return false;
            }

            InlineInfo info = node.Inline;
            if (!info.GuardLogged)
            {
                info.GuardLogged = true;
                string where = TypeNames.Format(node.Tree.RootType) + "." + node.Path;
                InvokeGuard.LogOnce("inline-guard:" + where + ":" + QuetzObjectKey.Of(objects[0]),
                    cycle
                        ? $"The inline editor {where} holds {objects[0].name}, which an enclosing inspector already draws; only its object field is shown."
                        : $"The inline editor {where} is nested deeper than {MaxDepth} inline editors; only its object field is shown.");
            }

            return true;
        }

        /// <summary>How many inline editors deep <paramref name="tree"/> is drawn: 0 for an inspector's own tree.</summary>
        private static int Depth(QuetzPropertyTree tree)
        {
            return tree.Host?.Depth ?? 0;
        }

        /// <summary>Layout only: the node's nested tree or editor while its members are drawn; the cache sweeps what is no longer drawn.</summary>
        private static void Acquire(QuetzProperty node, InlineInfo info)
        {
            NestedTreeCache cache = node.Tree.Nested;
            cache.NoteLayout(DrawContext.Current);
            if (!info.ContentOpen)
            {
                return;
            }

            info.Entry = cache.Acquire(node, info.Objects, Depth(node.Tree) + 1);
            if (info.Entry == null)
            {
                info.ContentOpen = false;
            }
        }
    }
}