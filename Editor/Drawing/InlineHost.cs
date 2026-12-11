using PD.QuetzInspector.Editor.State;

namespace PD.QuetzInspector.Editor.Drawing
{
    /// <summary>
    /// The node a nested tree is drawn for (an inline editor, Decisions.md, K30): the nested tree draws no Script row and lays out its root
    /// as inline content, reports each change it flushes to the host tree as a child change of <see cref="Node"/> (so the host's IncludeChildren
    /// handlers run, Q15), and keeps its expansion in the host's overlay under the host node's path when the host has one (dumps, Inspect All).
    /// </summary>
    internal sealed class InlineHost
    {
        public InlineHost(QuetzProperty node, int depth)
        {
            Node = node;
            Depth = depth;
            Overlay = node.Tree.Overlay?.Nested(node.Path);
        }

        /// <summary>The host tree's inline-editor node.</summary>
        public QuetzProperty Node { get; }

        /// <summary>How many inline editors deep the nested tree is: 1 below a root tree.</summary>
        public int Depth { get; }

        /// <summary>The nested tree's expansion: a view of the host's overlay, or null to use the persisted store.</summary>
        public ExpansionOverlay Overlay { get; }

        public QuetzPropertyTree HostTree => Node.Tree;
    }
}