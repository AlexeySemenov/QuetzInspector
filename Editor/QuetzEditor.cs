using PD.QuetzInspector.Editor.Activation;
using PD.QuetzInspector.Editor.Drawing;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace PD.QuetzInspector.Editor
{
    /// <summary>
    /// The base editor of every inspector Quetz draws. Project editors derive from it, call the base
    /// <see cref="OnInspectorGUI"/> to draw the members and add their own IMGUI below.
    /// </summary>
    public class QuetzEditor : UnityEditor.Editor
    {
        private QuetzPropertyTree tree;
        private InlineHost inlineHost;

        public QuetzPropertyTree Tree
        {
            get
            {
                if (tree == null || tree.IsDisposed)
                {
                    tree = inlineHost != null
                        ? new QuetzPropertyTree(serializedObject, inlineHost.Overlay, inlineHost) { RepaintRequest = inlineHost.HostTree.RequestRepaint }
                        : new QuetzPropertyTree(serializedObject) { RepaintRequest = Repaint };
                }

                return tree;
            }
        }

        /// <summary>
        /// Draws this editor's tree as the nested tree of an inline editor (Decisions.md, K30): no Script row, the host's expansion namespace,
        /// changes reported to the host. The current tree is rebuilt when the host changes.
        /// </summary>
        internal void SetInlineHost(InlineHost host)
        {
            if (inlineHost == host)
            {
                return;
            }

            inlineHost = host;
            if (tree != null)
            {
                tree.Dispose();
                tree = null;
            }
        }

        protected virtual bool IsFallback => false;

        protected virtual void OnEnable()
        {
        }

        protected virtual void OnDisable()
        {
            if (tree != null)
            {
                tree.Dispose();
                tree = null;
            }
        }

        public override VisualElement CreateInspectorGUI()
        {
            if (!IsFallback || IsActivated())
            {
                return null;
            }

            VisualElement root = new VisualElement();
            InspectorElement.FillDefaultInspector(root, serializedObject, this);
            return root;
        }

        public override void OnInspectorGUI()
        {
            if (IsFallback && !IsActivated())
            {
                DrawDefaultInspector();
                return;
            }

            DrawTree();
        }

        protected void DrawTree()
        {
            Tree.Draw();
        }

        private bool IsActivated()
        {
            return target != null && QuetzActivation.IsActivated(target.GetType());
        }
    }
}