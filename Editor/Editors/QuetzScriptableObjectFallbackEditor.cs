using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Editors
{
    // Compiled out while Odin is installed, so the package can sit next to it without changing any inspector.
#if !ODIN_INSPECTOR && !QUETZ_DISABLE_FALLBACK_EDITOR
    [CustomEditor(typeof(ScriptableObject), true, isFallback = true)]
    [CanEditMultipleObjects]
#endif
    internal sealed class QuetzScriptableObjectFallbackEditor : QuetzEditor
    {
        protected override bool IsFallback => true;
    }
}