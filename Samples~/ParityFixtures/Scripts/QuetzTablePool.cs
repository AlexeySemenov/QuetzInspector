#if ODIN_INSPECTOR
using Sirenix.OdinInspector;
#else
using PD.QuetzInspector;
#endif
using UnityEngine;

namespace PD.QuetzParityFixtures
{
    // A class-level InlineEditor target holding a table of a struct, referenced by a plain member of another object.
    [InlineEditor]
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Table Pool", fileName = "QuetzTablePool")]
    public sealed class QuetzTablePool : ScriptableObject
    {
        [TableList] public QuetzListFixture.SpawnValue[] spawns = new QuetzListFixture.SpawnValue[0];
    }
}