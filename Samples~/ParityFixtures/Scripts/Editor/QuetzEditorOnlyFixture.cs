#if ODIN_INSPECTOR
using Sirenix.OdinInspector;
#else
using PD.QuetzInspector;
#endif
using UnityEngine;

namespace PD.QuetzParityFixtures.Editor
{
    // A ScriptableObject whose type lives in an Editor assembly, like an editor tool's settings asset (Decisions.md Q09).
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Editor Only", fileName = "QuetzEditorOnlyFixture")]
    public sealed class QuetzEditorOnlyFixture : ScriptableObject
    {
        [MinValue(0)] public int value = -1;
        [Required] public GameObject required;

        [Button]
        private void Run()
        {
            QuetzBehaviourFixture.Calls.Add(name + ":EditorOnlyRun");
        }
    }
}