using System.Collections.Generic;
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
    // Catalog kind C. Hidden inline editors over two pages; '+' and the remove button run project functions that add or destroy the
    // sub-asset, write the array in C#, save and refresh, without recording undo.
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Custom Catalog", fileName = "QuetzCustomCatalog")]
    public sealed class QuetzCustomCatalog : ScriptableObject
    {
        [SerializeField]
        [InlineEditor(InlineEditorObjectFieldModes.CompletelyHidden)]
        [ListDrawerSettings(ListElementLabelName = "Id", DefaultExpandedState = true, CustomAddFunction = "AddEntry",
            CustomRemoveElementFunction = "RemoveEntry", NumberOfItemsPerPage = 10)]
        private QuetzCatalogEntry[] entries = new QuetzCatalogEntry[0];

        public QuetzCatalogEntry[] Entries => entries;

#if UNITY_EDITOR
        public void AddEntry()
        {
            QuetzBehaviourFixture.Calls.Add(name + ":AddEntry");
            QuetzCatalogEntry created = CreateInstance<QuetzCatalogEntry>();
            created.Id = "Entry_" + (entries.Length + 1);
            AssetDatabase.AddObjectToAsset(created, this);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            List<QuetzCatalogEntry> list = new List<QuetzCatalogEntry>(entries) { created };
            entries = list.ToArray();
            EditorUtility.SetDirty(this);
        }

        public void RemoveEntry(QuetzCatalogEntry entry)
        {
            QuetzBehaviourFixture.Calls.Add(name + ":RemoveEntry");
            List<QuetzCatalogEntry> list = new List<QuetzCatalogEntry>(entries);
            list.Remove(entry);
            entries = list.ToArray();
            if (entry != null)
            {
                AssetDatabase.RemoveObjectFromAsset(entry);
                DestroyImmediate(entry, true);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            EditorUtility.SetDirty(this);
        }
#endif
    }
}