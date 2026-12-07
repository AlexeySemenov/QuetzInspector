#if ODIN_INSPECTOR
using Sirenix.OdinInspector;
#else
using PD.QuetzInspector;
#endif
using UnityEngine;

namespace PD.QuetzParityFixtures
{
    // A class-level [InlineEditor] target for the inline-editor fields of QuetzFormsFixture.
    [InlineEditor]
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Inline Editor", fileName = "QuetzInlineEditorFixture")]
    public sealed class QuetzInlineEditorFixture : ScriptableObject
    {
        [MinValue(0)] public int value;
        [LabelText("Display Name")] public string title;
    }
}