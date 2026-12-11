#if ODIN_INSPECTOR
using Sirenix.OdinInspector;
#else
using PD.QuetzInspector;
#endif
using UnityEngine;

namespace PD.QuetzParityFixtures
{
    // An inline-editor target with an id, a bound value, a list, a member that inlines another target (a boxed editor inside an inlined
    // type: one asset points at itself, two point at each other), and a button as its last block.
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Inline Target", fileName = "QuetzInlineTarget")]
    public sealed class QuetzInlineTarget : ScriptableObject
    {
        public string Id;
        [MinValue(0)] public int amount;
        public QuetzListFixture.Step[] steps = new QuetzListFixture.Step[0];
        [InlineEditor] public QuetzInlineTarget next;

        [Button]
        private void Touch()
        {
            QuetzBehaviourFixture.Calls.Add(name + ":Touch");
        }
    }
}