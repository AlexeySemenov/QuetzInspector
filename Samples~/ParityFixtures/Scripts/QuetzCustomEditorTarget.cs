#if ODIN_INSPECTOR
using Sirenix.OdinInspector;
#else
using PD.QuetzInspector;
#endif
using UnityEngine;

namespace PD.QuetzParityFixtures
{
    // An inline-editor target whose type has its own custom editor (Editor/QuetzCustomEditorTargetEditor.cs).
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Custom Editor Target", fileName = "QuetzCustomEditorTarget")]
    public sealed class QuetzCustomEditorTarget : ScriptableObject
    {
        public int value;
        [MinValue(0)] public int bounded;
    }
}