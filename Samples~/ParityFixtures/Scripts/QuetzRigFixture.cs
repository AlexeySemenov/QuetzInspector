using System;
using System.Collections.Generic;
#if ODIN_INSPECTOR
using Sirenix.OdinInspector;
#else
using PD.QuetzInspector;
#endif
using UnityEngine;

namespace PD.QuetzParityFixtures
{
    // A rig component whose parts are managed references, for a prefab, a variant that overrides, adds and inherits parts, and a prefab
    // that nests an instance and overrides its managed references. Has no other Quetz attribute than PropertyOrder: activation comes from
    // SerializeReference.
    [AddComponentMenu("Quetz/Parity Fixtures/Rig")]
    public class QuetzRigFixture : MonoBehaviour
    {
        public interface IRigPart
        {
        }

        [Serializable]
        public class AnimatorPart : IRigPart
        {
            public Transform root;
            public float blend = 0.5f;
        }

        [Serializable]
        public class LeanPart : IRigPart
        {
            [HorizontalGroup, HideLabel] public float angle = 15f;
            [HorizontalGroup, HideLabel] public float speed = 2f;
        }

        [Serializable]
        public class LandingPart : IRigPart
        {
            public List<float> thresholds = new List<float> { 0.5f, 1f };
            [SerializeReference] public IRigPart followUp;
        }

        [Serializable]
        public class SpinPart : IRigPart
        {
            [MinValue(0)] public int turns = 1;
        }

        [Serializable]
        public class Effects
        {
            public GameObject trail;
            public float duration = 1f;
        }

        [SerializeField, PropertyOrder(999)] private Effects effects = new Effects();
        public Transform socket;
        [SerializeReference] protected IRigPart[] parts = new IRigPart[0];

        public Effects RigEffects => effects;
    }
}