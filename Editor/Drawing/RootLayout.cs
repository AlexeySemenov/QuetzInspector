using System;
using PD.QuetzInspector.Editor.Unity;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing
{
    /// <summary>
    /// The root list's group (Decisions.md, L1). A MonoBehaviour's root list, and every root list on 2022.3, sits inside one
    /// extra GUIStyle.none vertical group, so plain rows move 3 px in next to a zero-margin sibling; a ScriptableObject's root list on
    /// 6000.3 is drawn directly in the host's padded group, which absorbs the margins.
    /// </summary>
    internal readonly struct RootLayout : IDisposable
    {
        private readonly bool wrapped;

        private RootLayout(bool wrapped)
        {
            this.wrapped = wrapped;
        }

        public static RootLayout Begin(QuetzPropertyTree tree)
        {
            if (tree.WrapsRoot)
            {
                EditorGUILayout.BeginVertical(GUIStyle.none);
            }

            return new RootLayout(tree.WrapsRoot);
        }

        public void Dispose()
        {
            if (wrapped && !UnityInternals.GuiIsExiting)
            {
                EditorGUILayout.EndVertical();
            }
        }
    }
}