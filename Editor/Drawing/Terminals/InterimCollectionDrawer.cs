using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// For now (Decisions.md, D12): a list, array, managed reference or InlineEditor member is drawn by Unity's property field with its
    /// children (Unity's reorderable list, managed-reference foldout or object field), inside Quetz's outer lanes. No Quetz children and
    /// no Quetz menu items; Phase 4 replaces it.
    /// </summary>
    internal static class InterimCollectionDrawer
    {
        public static void Draw(QuetzProperty node, GUIContent label)
        {
            UnityBridge.DrawField(node, label, true);
        }
    }
}