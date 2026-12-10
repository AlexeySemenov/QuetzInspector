using PD.QuetzInspector.Editor.Activation;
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

        public QuetzPropertyTree Tree
        {
            get
            {
                if (tree == null || tree.IsDisposed)
                {
                    tree = new QuetzPropertyTree(serializedObject) { RepaintRequest = Repaint };
                }

                return tree;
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