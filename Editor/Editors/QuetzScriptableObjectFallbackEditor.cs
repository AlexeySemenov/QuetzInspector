using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace PD.QuetzInspector.Editor.Editors
{
    // Compiled out while Odin is installed, so the package can sit next to it without changing any inspector.
#if !ODIN_INSPECTOR && !QUETZ_DISABLE_FALLBACK_EDITOR
    [CustomEditor(typeof(ScriptableObject), true, isFallback = true)]
    [CanEditMultipleObjects]
#endif
    internal sealed class QuetzScriptableObjectFallbackEditor : QuetzEditor
    {
        private int leavesToUnity;

        protected override bool IsFallback => true;

        public override VisualElement CreateInspectorGUI()
        {
            return FallbackPairs.LeavesToUnity(this, ref leavesToUnity) ? FallbackPairs.DefaultInspector(this) : base.CreateInspectorGUI();
        }

        public override void OnInspectorGUI()
        {
            if (FallbackPairs.LeavesToUnity(this, ref leavesToUnity))
            {
                DrawDefaultInspector();
                return;
            }

            base.OnInspectorGUI();
        }
    }
}