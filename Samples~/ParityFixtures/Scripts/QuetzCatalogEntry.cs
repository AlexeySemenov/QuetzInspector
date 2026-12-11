#if ODIN_INSPECTOR
using Sirenix.OdinInspector;
#else
using PD.QuetzInspector;
#endif
#if UNITY_EDITOR
using UnityEditor;
#endif
using UnityEngine;

namespace PD.QuetzParityFixtures
{
    // A catalog entry kept as a sub-asset of its catalog: a hidden id edited through a delayed property whose setter renames the
    // sub-asset once per commit, a list label property, a bound value, a nested list and a managed-reference list.
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Catalog Entry", fileName = "QuetzCatalogEntry")]
    public class QuetzCatalogEntry : ScriptableObject
    {
        [HideInInspector] [SerializeField] private string id;
        [MinValue(0)] public int amount;
        public int[] values = new int[0];
        [SerializeReference] public QuetzManagedFixture.IRule[] restrictions = new QuetzManagedFixture.IRule[0];

        public string Id
        {
            get => id;
            set
            {
                if (id != value)
                {
                    id = value;
#if UNITY_EDITOR
                    name = value;
                    EditorUtility.SetDirty(this);
#endif
                }
            }
        }

#if UNITY_EDITOR
        [ShowInInspector]
        [PropertyOrder(-1)]
        [DelayedProperty]
        [LabelText("Id")]
        private string EditorId
        {
            get => id;
            set
            {
                if (id == value)
                {
                    return;
                }

                Undo.RecordObject(this, "Rename Entry");
                Id = value;
                QuetzBehaviourFixture.Calls.Add(name + ":EditorId");
                if (AssetDatabase.Contains(this))
                {
                    AssetDatabase.SaveAssetIfDirty(this);
                }
            }
        }

        public string EditorListLabel => (string.IsNullOrEmpty(id) ? "<missing id>" : id) + " - " + ObjectNames.NicifyVariableName(GetType().Name);
#endif
    }
}