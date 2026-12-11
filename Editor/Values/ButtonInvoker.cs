using System.Reflection;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Utilities;
using UnityEditor;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Values
{
    /// <summary>
    /// A button click (Decisions.md, Q34, K2 and K8): the method runs after the event, from EditorApplication.delayCall, never inside a GUI
    /// pass. It runs once per target in target order on the target's live parent (a static method once); with DirtyOnClick (the default)
    /// the targets get one undo group named after the button and are set dirty before the calls, and prefab modifications are recorded
    /// after them. The run is a project callback (ProjectCallbackScope): the tree reads its targets again and takes their dirty counts as its
    /// baseline, so a list the button resized is rebuilt without running its handlers (Decisions.md, K26). A method that calls
    /// GUIUtility.ExitGUI (after a dialog, say) has no GUI event to end there: its call simply ends.
    /// </summary>
    internal static class ButtonInvoker
    {
        public static void Schedule(QuetzProperty node)
        {
            EditorApplication.delayCall += () => Invoke(node);
        }

        private static void Invoke(QuetzProperty node)
        {
            QuetzPropertyTree tree = node.Tree;
            if (tree.IsDisposed || !tree.TargetsAlive() || !(node.Member?.Member is MethodInfo method))
            {
                return;
            }

            tree.ApplyIfModified();
            using (ProjectCallbackScope.Enter(tree))
            {
                ButtonAttribute button = node.Member.GetAttribute<ButtonAttribute>();
                bool dirtyOnClick = button == null || button.DirtyOnClick;
                string label = ValueChangeTracker.UndoLabel(node);
                string context = TypeNames.Format(method.DeclaringType) + "." + method.Name;
                Object[] targets = tree.Targets;
                if (dirtyOnClick)
                {
                    Undo.IncrementCurrentGroup();
                    Undo.RecordObjects(targets, label);
                    foreach (Object target in targets)
                    {
                        EditorUtility.SetDirty(target);
                    }
                }

                if (method.IsStatic)
                {
                    InvokeGuard.TryRunOutsideGui(() => method.Invoke(null, null), context);
                }
                else
                {
                    for (int i = 0; i < targets.Length; i++)
                    {
                        int index = i;
                        InvokeGuard.TryRunOutsideGui(() => PropertyPathWalker.TryInvokeOnParent(node, index, parent => method.Invoke(parent, null)), context);
                    }
                }

                if (dirtyOnClick)
                {
                    foreach (Object target in targets)
                    {
                        if (target != null)
                        {
                            PrefabUtility.RecordPrefabInstancePropertyModifications(target);
                        }
                    }

                    Undo.SetCurrentGroupName(label);
                }
            }

            tree.MarkForResync();
            tree.RequestRepaint();
        }
    }
}