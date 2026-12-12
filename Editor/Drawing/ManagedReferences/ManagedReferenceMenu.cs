using PD.QuetzInspector.Editor.Popups;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.ManagedReferences
{
    /// <summary>
    /// Change Type in Unity's property menu of a managed reference's header (Decisions.md, Q33), as a member or as a list row: the header arms
    /// its node when a context click lands on it, and Unity's contextualPropertyMenu, which fires inside the header's property scope (Spikes.md,
    /// SP1), appends the item for the armed node only. Unity calls no hook for a header drawn with the GUI disabled (ReadOnly, a false
    /// EnableIf): that header shows its menu itself, with Change Type disabled (PropertyMenuHook.ShowDisabled).
    /// </summary>
    internal static class ManagedReferenceMenu
    {
        private static bool registered;
        private static QuetzProperty armed;

        /// <summary>Arms <paramref name="node"/> when this event is a context click on its header <paramref name="row"/>.</summary>
        public static void Arm(QuetzProperty node, Rect row)
        {
            Event current = Event.current;
            if (current.type != EventType.ContextClick || !row.Contains(current.mousePosition))
            {
                return;
            }

            if (!registered)
            {
                registered = true;
                EditorApplication.contextualPropertyMenu += OnPropertyMenu;
            }

            armed = node;
        }

        private static void OnPropertyMenu(GenericMenu menu, SerializedProperty property)
        {
            QuetzProperty node = armed;
            armed = null;
            if (node == null || node.Tree.IsDisposed || node.SerializedProperty == null || property == null ||
                property.serializedObject != node.Tree.UnitySerializedObject || property.propertyPath != node.SerializedProperty.propertyPath)
            {
                return;
            }

            MenuItems.AppendManagedReference(menu, node, () => TypePicker.ChangeType(node));
        }
    }
}