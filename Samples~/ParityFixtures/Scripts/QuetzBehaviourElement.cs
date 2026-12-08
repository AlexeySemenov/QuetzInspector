using System;
#if ODIN_INSPECTOR
using Sirenix.OdinInspector;
#else
using PD.QuetzInspector;
#endif
using UnityEngine;

namespace PD.QuetzParityFixtures
{
    public interface IQuetzBehaviourAsset
    {
    }

    // An object list element with an id, like a catalog entry: for inline-editor lists, element labels, searching
    // and '+' on object lists.
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Behaviour Element", fileName = "QuetzBehaviourElement")]
    public sealed class QuetzBehaviourElement : ScriptableObject, IQuetzBehaviourAsset
    {
        [Serializable]
        public class Child
        {
            public string note;
        }

        public string Id;
        [MinValue(0)] public int amount;
        public Child child = new Child();
    }
}