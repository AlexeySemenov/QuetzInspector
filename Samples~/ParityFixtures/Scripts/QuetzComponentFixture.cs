using System;
#if ODIN_INSPECTOR
using Sirenix.OdinInspector;
#else
using PD.QuetzInspector;
#endif
using UnityEngine;

namespace PD.QuetzParityFixtures
{
    // A component fixture: the MonoBehaviour fallback editor, a prefab and its variant with overrides, conditions, pickers inside
    // a HorizontalGroup, an InlineProperty and a composite, a ShowInInspector setter and a button on instances. Callbacks append
    // "<object name>:<callback>" to QuetzBehaviourFixture.Calls.
    [AddComponentMenu("Quetz/Parity Fixtures/Component")]
    public sealed class QuetzComponentFixture : MonoBehaviour
    {
        public enum Kind
        {
            First,
            Second,
            Third
        }

        [Serializable]
        public struct PickerPair
        {
            [HorizontalGroup(0.6f), HideLabel] public Material material;
            [HorizontalGroup(0.4f), HideLabel] public Kind kind;
        }

        [Serializable]
        public class PickerHost
        {
            [HorizontalGroup] public Texture2D texture;
            [HorizontalGroup] public Kind kind;
        }

        [Header("First Member Header")] public float first;
        public int count;
        public bool toggle;
        [ShowIf(nameof(toggle))] public int shownByToggle;
        [HideIf(nameof(toggle))] public int hiddenByToggle;
        [EnableIf(nameof(toggle))] public float enabledByToggle;
        [ReadOnly] public string readOnlyText = "read only";
        public Vector3 offset;
        public Color tint = Color.white;
        public LayerMask mask = ~0;
        [HorizontalGroup("Pickers")] public GameObject pickedObject;
        [HorizontalGroup("Pickers")] public Kind pickedKind;
        [InlineProperty] public PickerPair inlinePair;
        public PickerHost pickerHost = new PickerHost();
        [OnValueChanged(nameof(OnWatchedChanged))] public int watched;
        [DelayedProperty, OnValueChanged(nameof(OnWatchedChanged))] public string delayedName;
        [Min(0f)] [SuffixLabel("s")] public float minSuffix = 1f;
        [SuffixLabel("m")] public float plainSuffix;
        [Title("Component Title")] public int titled;
        [BoxGroup("Component Box")] public int boxed;
        [TitleGroup("Component Titled")] public int titleGrouped;
        [InfoBox("Component message.")] public int informed;

        [ShowInInspector]
        public int Doubled
        {
            get => count * 2;
            set => count = value / 2;
        }

        [Button]
        private void Increment()
        {
            count++;
            QuetzBehaviourFixture.Calls.Add(name + ":Increment");
        }

        private void OnWatchedChanged()
        {
            QuetzBehaviourFixture.Calls.Add(name + ":OnWatchedChanged");
        }
    }
}