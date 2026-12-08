#if ODIN_INSPECTOR
using Sirenix.OdinInspector;
#else
using PD.QuetzInspector;
#endif
using UnityEngine;

namespace PD.QuetzParityFixtures
{
    // The base half of QuetzBehaviourFixture. Its field, property and button meet the derived type's members in one
    // tree (Decisions.md Q01).
    public abstract class QuetzBehaviourFixtureBase : ScriptableObject
    {
        public int baseField;

        [ShowInInspector]
        protected int BaseProperty => baseField;

        [Button]
        protected void BaseButton()
        {
            QuetzBehaviourFixture.Calls.Add(name + ":BaseButton");
        }
    }
}