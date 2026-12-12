using System;
#if ODIN_INSPECTOR
using Sirenix.OdinInspector;
#else
using PD.QuetzInspector;
#endif
using UnityEngine;

namespace PD.QuetzParityFixtures
{
    // Phase 6: Unity's bound and hash structs (BoundsInt, Bounds, RectInt, Hash128) at the root and in a struct list element of a
    // component, on a prefab and a variant that overrides two components of the root BoundsInt.
    [AddComponentMenu("Quetz/Parity Fixtures/Bounds")]
    public sealed class QuetzBoundsFixture : MonoBehaviour
    {
        [Serializable]
        public struct Region
        {
            public string label;
            public BoundsInt cells;
            public Bounds volume;
            public RectInt area;
            public Hash128 hash;
        }

        [Tooltip("Cells of one block in the source grid: z along the strip, y up.")] public BoundsInt cells = new BoundsInt(0, 0, 0, 2, 3, 4);
        public Bounds volume = new Bounds(Vector3.zero, Vector3.one);
        public RectInt area = new RectInt(0, 0, 8, 4);
        public Hash128 hash;
        [MinValue(0.001f)] public float cellSize = 0.1f;
        public Region[] regions = new Region[0];
    }
}