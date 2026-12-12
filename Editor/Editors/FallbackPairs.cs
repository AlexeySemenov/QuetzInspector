using PD.QuetzInspector.Editor.Diagnostics;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace PD.QuetzInspector.Editor.Editors
{
    /// <summary>
    /// Several selected objects whose type has a single-object editor of its own: Unity picks a fallback editor for the selection only
    /// because it can edit several, and the fallback draws Unity's default inspector, as Unity does without it (Decisions.md, K37).
    /// </summary>
    internal static class FallbackPairs
    {
        /// <summary>Whether the editor leaves its objects to Unity's default inspector; decided once per editor, its targets never change.</summary>
        public static bool LeavesToUnity(UnityEditor.Editor editor, ref int decided)
        {
            if (decided == 0)
            {
                decided = EditorTypeResolver.LeavesPairToUnity(editor.targets) ? 1 : 2;
            }

            return decided == 1;
        }

        /// <summary>Unity's default inspector for the editor's objects, as Unity builds it for a selection no custom editor takes.</summary>
        public static VisualElement DefaultInspector(UnityEditor.Editor editor)
        {
            VisualElement root = new VisualElement();
            InspectorElement.FillDefaultInspector(root, editor.serializedObject, editor);
            return root;
        }
    }
}