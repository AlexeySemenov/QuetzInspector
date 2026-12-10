#if ODIN_INSPECTOR
using Sirenix.OdinInspector;
#else
using PD.QuetzInspector;
#endif
using UnityEngine;

namespace PD.QuetzParityFixtures
{
    // Unity's own field attributes and leaf types inside an activated type: Unity drawers through the bridge, Unity
    // decorators, [Min] rows, delayed fields and the leaves with a control of their own.
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Unity Attributes", fileName = "QuetzUnityAttributeFixture")]
    public sealed class QuetzUnityAttributeFixture : ScriptableObject
    {
        [MinValue(0)] public int activated = 1;
        [Range(0f, 1f)] public float ranged;
        [Range(0, 10)] public int rangedInt;
        [Min(0f)] public float atLeastZero;
        [Min(1)] public int atLeastOne;
        [TextArea] public string notes;
        [Tooltip("Hover text.")] public float tipped;
        [Delayed] public string delayedUnity;
        [Space(10)] public int spaced;
        [Header("Header Above Range")] [Range(0f, 1f)] public float headerRange;
        [Header("Header Above Unity Drawer")] public QuetzBehaviourFixture.UnityDrawn headerDrawn = new QuetzBehaviourFixture.UnityDrawn();
        [ColorUsage(false, true)] public Color hdr;
        public long big;
        public double precise;
        public Vector3Int cell;
        public Rect bounds2D;
        public RectOffset padding = new RectOffset();
        public AnimationCurve curve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
        public Gradient gradient = new Gradient();
    }
}