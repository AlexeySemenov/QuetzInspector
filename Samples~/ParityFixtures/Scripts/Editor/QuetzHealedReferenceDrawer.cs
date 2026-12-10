#if ODIN_INSPECTOR
using Sirenix.OdinInspector.Editor;
#else
using PD.QuetzInspector.Editor;
#endif
using UnityEditor;
using UnityEngine;

namespace PD.QuetzParityFixtures.Editor
{
    // The open generic project drawer of a reference wrapper: it refreshes the shown asset from the serialized GUID before
    // the next drawer runs and marks the owners dirty when that rewrote a serialized field, or when a drawer below changed something.
#if ODIN_INSPECTOR
    public sealed class QuetzHealedReferenceDrawer<T> : OdinValueDrawer<QuetzHealedReference<T>> where T : Object
#else
    public sealed class QuetzHealedReferenceDrawer<T> : QuetzValueDrawer<QuetzHealedReference<T>> where T : Object
#endif
    {
        protected override void DrawPropertyLayout(GUIContent label)
        {
            if (ValueEntry.SmartValue?.Refresh() == true)
            {
                MarkDirty();
            }

            EditorGUI.BeginChangeCheck();
            CallNextDrawer(label);
            if (EditorGUI.EndChangeCheck())
            {
                MarkDirty();
            }
        }

        private void MarkDirty()
        {
            foreach (Object target in Property.Tree.UnitySerializedObject.targetObjects)
            {
                EditorUtility.SetDirty(target);
            }
        }
    }
}