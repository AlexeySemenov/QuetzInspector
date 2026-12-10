using System;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Popups
{
    /// <summary>
    /// A pick made in a popup (a selector or a menu), delivered to the view that opened it as a command event and taken by the node's
    /// terminal in that event, as Unity's own popups answer. The answer is keyed by the tree and the node path, which stay the same between
    /// events where control ids do not. The terminal writes it as a pending write of that event, inside the drawers' apply bracket, so a
    /// repairing drawer around the node sees an ordinary change. An answer the view does not take in that event is dropped.
    /// </summary>
    internal static class PopupAnswer
    {
        public const string CommandName = "QuetzPopupAnswer";

        private static QuetzPropertyTree pendingTree;
        private static string pendingPath;
        private static object pendingValue;
        private static bool pending;

        /// <summary>Sends <paramref name="value"/> for the node at <paramref name="nodePath"/> of <paramref name="tree"/> to <paramref name="window"/>.</summary>
        public static void Send(EditorWindow window, QuetzPropertyTree tree, string nodePath, object value)
        {
            if (window == null || tree == null || tree.IsDisposed || nodePath == null)
            {
                return;
            }

            pendingTree = tree;
            pendingPath = nodePath;
            pendingValue = value;
            pending = true;
            try
            {
                window.SendEvent(EditorGUIUtility.CommandEvent(CommandName));
            }
            finally
            {
                // The view handles the event before SendEvent returns.
                Clear();
            }
        }

        /// <summary>In the answer's command event for this node: takes the value, marks the GUI changed and uses the event.</summary>
        public static bool TryTake(QuetzProperty node, out object value)
        {
            value = null;
            Event current = Event.current;
            if (!pending || current == null || current.type != EventType.ExecuteCommand || current.commandName != CommandName || node == null ||
                node.Tree != pendingTree || !string.Equals(node.Path, pendingPath, StringComparison.Ordinal))
            {
                return false;
            }

            value = pendingValue;
            Clear();
            GUI.changed = true;
            current.Use();
            return true;
        }

        private static void Clear()
        {
            pending = false;
            pendingTree = null;
            pendingPath = null;
            pendingValue = null;
        }
    }
}