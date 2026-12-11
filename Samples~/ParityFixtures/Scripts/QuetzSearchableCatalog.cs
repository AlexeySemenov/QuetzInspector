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
    // Catalog kind D, on a generic base: a searchable list of foldout inline editors without object pickers, one page of 40, entries of
    // the base type and of a derived type, project add and remove functions. The attributes sit inside UNITY_EDITOR.
    public abstract class QuetzSearchableCatalogBase<T> : ScriptableObject where T : QuetzCatalogEntry
    {
#if UNITY_EDITOR
        [Searchable]
        [HideReferenceObjectPicker]
        [InlineEditor(
            ObjectFieldMode = InlineEditorObjectFieldModes.Foldout,
            Expanded = false)]
        [ListDrawerSettings(
            ListElementLabelName = "Id",
            DefaultExpandedState = true,
            CustomAddFunction = "AddEntry",
            CustomRemoveElementFunction = "RemoveEntry",
            NumberOfItemsPerPage = 40)]
#endif
        public QuetzCatalogEntry[] Entries = new QuetzCatalogEntry[0];

        protected abstract string Kind { get; }

#if UNITY_EDITOR
        public void AddEntry()
        {
            QuetzBehaviourFixture.Calls.Add(name + ":AddEntry");
            T created = CreateInstance<T>();
            created.Id = Kind + "_" + (Entries.Length + 1);
            AssetDatabase.AddObjectToAsset(created, this);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            List<QuetzCatalogEntry> list = new List<QuetzCatalogEntry>(Entries) { created };
            Entries = list.ToArray();
            EditorUtility.SetDirty(this);
        }

        public void RemoveEntry(QuetzCatalogEntry entry)
        {
            QuetzBehaviourFixture.Calls.Add(name + ":RemoveEntry");
            List<QuetzCatalogEntry> list = new List<QuetzCatalogEntry>(Entries);
            list.Remove(entry);
            Entries = list.ToArray();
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

    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Searchable Catalog", fileName = "QuetzSearchableCatalog")]
    public sealed class QuetzSearchableCatalog : QuetzSearchableCatalogBase<QuetzSpecialCatalogEntry>
    {
        protected override string Kind => "Special";
    }
}