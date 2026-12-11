using System.Collections.Generic;
using System.Linq;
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
    // Catalog kind B. OnValidate keeps the array and the sub-assets in agreement: an empty slot left by '+' becomes a new entry, an entry
    // from another file or a duplicated row becomes a clone, an unreferenced sub-asset is destroyed, and the change is saved at once.
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Validated Catalog", fileName = "QuetzValidatedCatalog")]
    public sealed class QuetzValidatedCatalog : ScriptableObject
    {
        [SerializeField]
        [InlineEditor(InlineEditorObjectFieldModes.CompletelyHidden)]
        [ListDrawerSettings(ListElementLabelName = "Id", ShowPaging = false, DraggableItems = true, ShowFoldout = true)]
        private QuetzCatalogEntry[] entries = new QuetzCatalogEntry[0];

        public QuetzCatalogEntry[] Entries => entries;

#if UNITY_EDITOR
        private void OnValidate()
        {
            string path = AssetDatabase.GetAssetPath(this);
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            if (entries == null)
            {
                entries = new QuetzCatalogEntry[0];
                return;
            }

            bool changed = false;
            HashSet<QuetzCatalogEntry> subs = new HashSet<QuetzCatalogEntry>(AssetDatabase.LoadAllAssetsAtPath(path).OfType<QuetzCatalogEntry>());
            HashSet<QuetzCatalogEntry> seen = new HashSet<QuetzCatalogEntry>();
            for (int i = 0; i < entries.Length; i++)
            {
                QuetzCatalogEntry current = entries[i];
                if (current == null)
                {
                    QuetzCatalogEntry created = CreateInstance<QuetzCatalogEntry>();
                    created.Id = "Entry_" + (i + 1);
                    AssetDatabase.AddObjectToAsset(created, this);
                    entries[i] = created;
                    seen.Add(created);
                    changed = true;
                    continue;
                }

                if (AssetDatabase.GetAssetPath(current) != path || seen.Contains(current))
                {
                    QuetzCatalogEntry clone = Instantiate(current);
                    clone.Id = (string.IsNullOrEmpty(current.Id) ? current.name : current.Id) + "_Clone_" + entries.Length;
                    AssetDatabase.AddObjectToAsset(clone, this);
                    entries[i] = clone;
                    seen.Add(clone);
                    changed = true;
                    continue;
                }

                seen.Add(current);
            }

            foreach (QuetzCatalogEntry sub in subs)
            {
                if (!seen.Contains(sub))
                {
                    DestroyImmediate(sub, true);
                    changed = true;
                }
            }

            if (changed)
            {
                EditorUtility.SetDirty(this);
                AssetDatabase.SaveAssets();
            }
        }
#endif
    }
}