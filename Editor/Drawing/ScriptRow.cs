using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing
{
    /// <summary>m_Script, drawn disabled above the members in one field row, outside the root list; never a node and never recorded.</summary>
    internal static class ScriptRow
    {
        public static void Draw(QuetzPropertyTree tree)
        {
            SerializedProperty script = tree.ScriptProperty;
            if (script == null)
            {
                return;
            }

            Rect row = QuetzLayout.FieldRow(QuetzLayout.LineHeight);
            using (new EnabledScope(false))
            {
                EditorGUI.PropertyField(row, script, true);
            }
        }
    }
}