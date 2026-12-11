using UnityEditor;

namespace PD.QuetzParityFixtures.Editor
{
    // A project editor an inline editor must keep: it draws a heading, then Unity's default inspector.
    [CustomEditor(typeof(QuetzCustomEditorTarget))]
    public sealed class QuetzCustomEditorTargetEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            EditorGUILayout.LabelField("Custom Editor", EditorStyles.boldLabel);
            DrawDefaultInspector();
        }
    }
}