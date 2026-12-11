using System.Collections.Generic;
using PD.QuetzInspector.Editor.Drawing.InlineEditors;
using PD.QuetzInspector.Editor.Drawing.Lanes;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.Tree;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing
{
    /// <summary>
    /// Draws one node in its own block: hidden nodes take no space but count as drawn, a group none of whose members is
    /// visible is not drawn at all (Decisions.md, K4), the decorator rows go above the block and the rest of the node's drawer chain draws inside it,
    /// and on Repaint the rect from the first decorator row to the end of the block (each edge at its rounded exact position, FractionalLayout),
    /// the draw count and GUI.enabled are stored for the recorder. A node that takes no space this frame (a null CompletelyHidden member on
    /// 6000.3) leaves a zero space instead of a block.
    /// </summary>
    internal static class PropertyDrawing
    {
        /// <summary>The gap GUILayout keeps between two blocks whose rows have field margins (2 above, 2 below).</summary>
        private const float BlockGap = 2f;

        public static void Draw(QuetzProperty node, DrawContext context)
        {
            PropertyState state = node.State;
            bool repaint = Event.current.type == EventType.Repaint;
            if (!state.Visible)
            {
                if (repaint)
                {
                    state.LastDrawnRect = default;
                    state.DrawCount++;
                }

                return;
            }

            if (node.Kind == PropertyKind.Group && !AnyMemberVisible(node))
            {
                return;
            }

            DrawerLink chain = state.Fault == null ? ChainOf(node) : null;
            DecoratorLane lane = chain as DecoratorLane;

            // An owner's SuffixLabel request is for its own row: the rows of this block never take it.
            using (QuetzLayout.SuffixScope.Suspend())
            using (new EnabledScope(state.OwnEnabled && state.Editable))
            {
                if (chain is TerminalLink && InlineEditorDrawer.TakesNoSpace(node))
                {
                    DrawZeroSpace(state, repaint);
                    return;
                }

                // Decorator rows sit in this list, before the block, and the recorded block covers them (DecoratorLane).
                Rect covered = default;
                bool hasCovered = lane != null && lane.DrawAbove(node, out covered);
                float start = 0f;
                int fractionFrame = repaint ? FractionalLayout.EnterBlock(out start) : 0;
                using (NodeBlock block = NodeBlock.Begin())
                {
                    if (repaint)
                    {
                        // Before the chain: a Unity-drawn list leaves GUI.enabled false behind it on Repaint.
                        state.GuiEnabled = GUI.enabled;
                    }

                    if (chain == null)
                    {
                        DrawFault(state.Fault);
                    }
                    else
                    {
                        DrawerLink inner = lane != null ? lane.Next : chain;
                        inner?.Draw(node, state.LabelHidden ? GUIContent.none : state.Label);
                    }

                    if (repaint)
                    {
                        Rect rect = QuetzLayout.Override(block.Rect);
                        float own = FractionalLayout.ExitBlock(fractionFrame);
                        state.LastDrawnRect = FractionalLayout.Recorded(hasCovered ? DecoratorLane.Union(covered, rect) : rect, rect, start, own);
                        state.DrawCount++;
                        if (!Mathf.Approximately(state.LastBlockWidth, rect.width))
                        {
                            // Groups and inline hosts lay out their columns from this width on the next Layout.
                            state.LastBlockWidth = rect.width;
                            if (DrawerChainFactory.UsesBlockWidth(node))
                            {
                                node.Tree.RequestRepaint();
                            }
                        }
                    }
                }
            }
        }

        /// <summary>The node's drawer chain, built on first use.</summary>
        public static DrawerLink ChainOf(QuetzProperty node)
        {
            if (node.Chain == null)
            {
                node.Chain = DrawerChainFactory.Build(node);
            }

            return node.Chain;
        }

        /// <summary>Draws the children of a node in order, each in its own block, until the tree aborts.</summary>
        public static void DrawChildren(QuetzProperty node, DrawContext context)
        {
            IReadOnlyList<QuetzProperty> children = node.Children;
            for (int i = 0; i < children.Count && !context.Aborted; i++)
            {
                Draw(children[i], context);
            }
        }

        /// <summary>A group is drawn only when one of its members, through subgroups, is visible (Decisions.md, K4).</summary>
        public static bool AnyMemberVisible(QuetzProperty group)
        {
            IReadOnlyList<QuetzProperty> members = group.Children;
            for (int i = 0; i < members.Count; i++)
            {
                if (IsDrawnAsBlock(members[i]))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Whether the node takes a block this frame: visible, and for a group, with a visible member.</summary>
        public static bool IsDrawnAsBlock(QuetzProperty node)
        {
            return node.Kind == PropertyKind.Group ? node.State.Visible && AnyMemberVisible(node) : node.State.Visible;
        }

        /// <summary>The first child of <paramref name="node"/> that takes a block this frame, or null.</summary>
        public static QuetzProperty FirstDrawnChild(QuetzProperty node)
        {
            IReadOnlyList<QuetzProperty> children = node.Children;
            for (int i = 0; i < children.Count; i++)
            {
                if (IsDrawnAsBlock(children[i]))
                {
                    return children[i];
                }
            }

            return null;
        }

        /// <summary>
        /// A zero GUILayout space, which Unity passes over for margins, so the blocks around it keep their gap; the empty rect is recorded where
        /// the next block starts, as Odin's dump has it.
        /// </summary>
        private static void DrawZeroSpace(PropertyState state, bool repaint)
        {
            GUILayout.Space(0f);
            if (repaint)
            {
                Rect space = GUILayoutUtility.GetLastRect();
                state.GuiEnabled = GUI.enabled;
                state.LastDrawnRect = new Rect(space.x, space.y + BlockGap, 0f, 0f);
                state.DrawCount++;
            }
        }

        private static void DrawFault(string fault)
        {
            Rect row = QuetzLayout.FieldRow(QuetzLayout.LineHeight);
            EditorGUI.HelpBox(row, fault, MessageType.Error);
        }
    }
}