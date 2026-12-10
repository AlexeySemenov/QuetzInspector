using System;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing
{
    /// <summary>One link of a node's chain. Built once per node by DrawerChainFactory; no empty links.</summary>
    internal abstract class DrawerLink
    {
        public DrawerLink Next;

        /// <summary>Draws the node from this link down; true when something drew.</summary>
        public abstract bool Draw(QuetzProperty node, GUIContent label);
    }

    /// <summary>The structural terminal of a chain (lane 6): one shared, stateless instance per terminal kind, always last.</summary>
    internal sealed class TerminalLink : DrawerLink
    {
        private readonly Action<QuetzProperty, GUIContent> draw;

        public TerminalLink(Action<QuetzProperty, GUIContent> draw)
        {
            this.draw = draw;
        }

        public override bool Draw(QuetzProperty node, GUIContent label)
        {
            draw(node, label);
            return true;
        }
    }
}