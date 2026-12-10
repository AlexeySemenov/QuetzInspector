#if ODIN_INSPECTOR
using Sirenix.OdinInspector;
#else
using PD.QuetzInspector;
#endif
using UnityEngine;

namespace PD.QuetzParityFixtures
{
    // A type that uses an inspector feature but opts out of Quetz: Odin draws it, Quetz leaves it to Unity's inspector.
#if !ODIN_INSPECTOR
    [DisableQuetzInspector]
#endif
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Opted Out", fileName = "QuetzOptedOutFixture")]
    public sealed class QuetzOptedOutFixture : ScriptableObject
    {
        public bool show = true;
        [ShowIf(nameof(show))] public int shownByShow = 4;
    }
}