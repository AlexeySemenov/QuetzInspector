using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Drawing;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Values.Lists
{
    /// <summary>
    /// The host nodes of the inline editors either list of a row transfer is drawn in (Decisions.md, K38). Inserting or deleting the row may change the
    /// index of the host row itself; its handlers must then run on the node that stands for it now, not on the one at its old index.
    /// </summary>
    internal sealed class RowHosts
    {
        private readonly Dictionary<QuetzProperty, string> paths = new Dictionary<QuetzProperty, string>();

        /// <summary>Notes the hosts of <paramref name="tree"/> up the chain, with their paths before the write.</summary>
        public void Note(QuetzPropertyTree tree)
        {
            for (InlineHost host = tree.Host; host != null && !host.HostTree.IsDisposed; host = host.HostTree.Host)
            {
                if (host.Node.SerializedProperty != null)
                {
                    paths[host.Node] = host.Node.SerializedProperty.propertyPath;
                }
            }
        }

        /// <summary>A write to <paramref name="targets"/> moves the hosts that live in them to where <paramref name="shift"/> says.</summary>
        public void Shift(Object[] targets, Func<string, string> shift)
        {
            foreach (QuetzProperty node in new List<QuetzProperty>(paths.Keys))
            {
                if (RowRelation.AreSame(node.Tree.Targets, targets))
                {
                    paths[node] = shift(paths[node]);
                }
            }
        }

        /// <summary>
        /// The row left <paramref name="tree"/>'s object, and the change was marked in <paramref name="marked"/>, another tree of that object: the inline
        /// editor the row was dragged out of still reports it to its host, unless that host's objects heard of it from the other tree.
        /// </summary>
        public void MarkOthers(QuetzPropertyTree tree, QuetzPropertyTree marked)
        {
            InlineHost host = tree.Host;
            if (host == null || host.HostTree.IsDisposed)
            {
                return;
            }

            for (InlineHost told = marked.Host; told != null; told = told.HostTree.Host)
            {
                if (RowRelation.AreSame(told.HostTree.Targets, host.HostTree.Targets))
                {
                    return;
                }
            }

            ValueChangeTracker.MarkChildChanged(Current(host.Node));
            host.HostTree.Changes.FlushWithHosts(Current);
        }

        /// <summary>The node that stands for <paramref name="node"/> after the write.</summary>
        public QuetzProperty Current(QuetzProperty node)
        {
            return (paths.TryGetValue(node, out string path) ? node.Tree.Find(path) : null) ?? node;
        }
    }
}