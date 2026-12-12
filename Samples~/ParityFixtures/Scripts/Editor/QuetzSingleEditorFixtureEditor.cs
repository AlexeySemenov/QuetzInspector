using UnityEditor;
using UnityEngine;

namespace PD.QuetzParityFixtures.Editor
{
    // A project editor without CanEditMultipleObjects: Unity's own drawing of the object, then a tall button.
    [CustomEditor(typeof(QuetzSingleEditorFixture))]
    public sealed class QuetzSingleEditorFixtureEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            base.OnInspectorGUI();
            if (GUILayout.Button("Count Entries", GUILayout.Height(40)))
            {
                QuetzSingleEditorFixture fixture = (QuetzSingleEditorFixture)target;
                Undo.RecordObject(fixture, "Count Entries");
                fixture.count = fixture.entries.Count;
                QuetzBehaviourFixture.Calls.Add(fixture.name + ":CountEntries");
            }
        }
    }
}