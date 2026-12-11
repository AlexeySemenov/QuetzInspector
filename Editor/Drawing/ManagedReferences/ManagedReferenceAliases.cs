using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.ManagedReferences
{
    /// <summary>
    /// Which managed-reference slot of a tree holds each object first in the tree's current pass (Decisions.md, K29): a later slot whose target 0
    /// holds the same object (the same managedReferenceId) is an alias, which Odin draws as a reference box naming the first slot. The map is
    /// made again on every Layout of the tree, in the state walk's order, which is the draw order; outside a Layout the last pass answers.
    /// </summary>
    internal sealed class ManagedReferenceAliases
    {
        private readonly Dictionary<long, QuetzProperty> first = new Dictionary<long, QuetzProperty>();
        private DrawContext pass;

        /// <summary>
        /// The slot that held <paramref name="rid"/> earlier in this pass, or null when <paramref name="node"/> is the first (on Layout it is
        /// then recorded as the first).
        /// </summary>
        public QuetzProperty EarlierHolder(QuetzProperty node, long rid)
        {
            Event current = Event.current;
            DrawContext context = DrawContext.Current;
            bool layout = current != null && current.type == EventType.Layout && context != null && context.Tree == node.Tree;
            if (layout && !ReferenceEquals(context, pass))
            {
                pass = context;
                first.Clear();
            }

            if (first.TryGetValue(rid, out QuetzProperty holder))
            {
                return ReferenceEquals(holder, node) ? null : holder;
            }

            if (layout)
            {
                first.Add(rid, node);
            }

            return null;
        }

        /// <summary>A node path in Odin's form, as its reference box names it: an element step "[i]" reads ".$i" ("list.$1.children.$0").</summary>
        public static string OdinPath(string path)
        {
            StringBuilder builder = new StringBuilder(path.Length + 8);
            foreach (char c in path)
            {
                if (c == '[')
                {
                    builder.Append(".$");
                }
                else if (c != ']')
                {
                    builder.Append(c);
                }
            }

            return builder.ToString();
        }
    }
}