using System;
#if ODIN_INSPECTOR
using Sirenix.OdinInspector;
#else
using PD.QuetzInspector;
#endif
using UnityEngine;

namespace PD.QuetzParityFixtures
{
    // Phase 6: SerializeReference on a bool, and an InlineProperty(LabelWidth = 100) managed reference to an interface holding a class
    // whose ScriptableObject auto-property is null (its type has PreviewField members), at the root and inside the elements of a
    // list of a class-level InlineProperty(LabelWidth = 100) group.
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Value Reference", fileName = "QuetzValueReferenceFixture")]
    public sealed class QuetzValueReferenceFixture : ScriptableObject
    {
        public interface IValueContent
        {
        }

        [Serializable]
        public class PreviewContent : IValueContent
        {
            [field: SerializeField] public QuetzPreviewAsset Preview { get; private set; }
        }

        [Serializable]
        public class CountContent : IValueContent
        {
            public int count;
        }

        [Serializable]
        public class ValueItem
        {
            [SerializeReference] public bool flag;

            [InlineProperty(LabelWidth = 100)] [SerializeReference]
            public IValueContent content;
        }

        [Serializable]
        [InlineProperty(LabelWidth = 100)]
        public class ValueGroup
        {
            [Required] public string id;
            public ValueItem[] items = new ValueItem[0];
        }

        [SerializeReference] public bool rootFlag;

        [InlineProperty(LabelWidth = 100)] [SerializeReference]
        public IValueContent rootContent;

        public int cooldown;
        public ValueGroup[] groups = new ValueGroup[0];
    }
}