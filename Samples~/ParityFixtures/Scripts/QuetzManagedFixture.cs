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
    // Phase 4 managed references: an array, nesting three deep, managed values inside list elements, a required and a picker-less
    // reference, a group and a bound message inside a managed value, aliasing inside the last element of an AddCopiesLastElement list,
    // a reference whose type differs between two assets, a null array, and types the selector must leave out or offer (a generic class,
    // a class without a parameterless constructor, a struct). A third asset of this type holds a reference whose class no longer exists.
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Managed", fileName = "QuetzManagedFixture")]
    public sealed class QuetzManagedFixture : ScriptableObject
    {
        public interface IRule
        {
        }

        [Serializable]
        public class AlwaysRule : IRule
        {
            public bool value = true;
        }

        [Serializable]
        public class CountRule : IRule
        {
            [MinValue("@minimum")] public int count;
            public int minimum = 1;
        }

        [Serializable]
        public class AllRule : IRule
        {
            [SerializeReference] public IRule[] children = new IRule[0];
        }

        [Serializable]
        public class WindowRule : IRule
        {
            public QuetzListFixture.Duration window = new QuetzListFixture.Duration();
        }

        [Serializable]
        public class AssetRule : IRule
        {
            public ScriptableObject asset;
            public List<int> values = new List<int>();
        }

        [Serializable]
        public class GenericRule<T> : IRule
        {
            public T value;
        }

        [Serializable]
        public struct StructRule : IRule
        {
            public int value;
        }

        [Serializable]
        public class ConstructedRule : IRule
        {
            public int value;

            public ConstructedRule(int value)
            {
                this.value = value;
            }
        }

        [Serializable]
        public class Reward
        {
            public string id;
            [SerializeReference, InlineProperty] public IRule condition;
        }

        [SerializeReference] public IRule[] ruleArray = new IRule[0];
        [SerializeReference] public IRule nested;
        [SerializeReference, Required] public IRule requiredRule;
        [SerializeReference, HideReferenceObjectPicker] public IRule hiddenPicker = new AlwaysRule();
        [SerializeReference] public IRule conflicting;
        public Reward[] rewards = new Reward[0];
        [SerializeReference, ListDrawerSettings(AddCopiesLastElement = true)] public List<IRule> sharedTail = new List<IRule>();
        [SerializeReference] public List<IRule> typesDiffer = new List<IRule>();
        [SerializeReference] public IRule[] nullRules;
        [SerializeReference] public IRule missing;
    }
}