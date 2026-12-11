using System;
using System.Collections.Generic;
using System.Linq;
#if ODIN_INSPECTOR
using Sirenix.OdinInspector;
#else
using PD.QuetzInspector;
#endif
#if UNITY_EDITOR
#if ODIN_INSPECTOR
using Sirenix.OdinInspector.Editor;
using Sirenix.Utilities.Editor;
#else
using PD.QuetzInspector.Editor;
#endif
using UnityEditor;
#endif
using UnityEngine;

namespace PD.QuetzParityFixtures
{
    // Catalog kind A. Entries are sub-assets. OnValueChanged with IncludeChildren, not on undo, repairs the file after every inspector
    // edit: an entry from another file or a duplicated row becomes a clone, an unreferenced sub-asset is destroyed. New entries come
    // from a title-bar toolbar only: with one creatable type its button adds at once, with two it opens a type dropdown. Adding one
    // there must not run the repair. A runtime file that calls the editor API under UNITY_EDITOR, as migrated project catalogs do.
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Watched Catalog", fileName = "QuetzWatchedCatalog")]
    public sealed class QuetzWatchedCatalog : ScriptableObject
    {
        [HideInInspector] [SerializeField] private bool singleType = false;

        [SerializeField]
        [InlineEditor(InlineEditorObjectFieldModes.CompletelyHidden)]
        [OnValueChanged("OnEntriesChanged", IncludeChildren = true, InvokeOnUndoRedo = false)]
        [ValidateInput(nameof(ValidateEntries), "Catalog entries cannot be empty. Remove the empty entry or use the + button.")]
        [ListDrawerSettings(ListElementLabelName = "EditorListLabel", ShowPaging = false, DraggableItems = true,
            ShowFoldout = true, HideAddButton = true, OnTitleBarGUI = "DrawToolbar")]
        private QuetzCatalogEntry[] entries = new QuetzCatalogEntry[0];

        public QuetzCatalogEntry[] Entries => entries;

        public bool SingleType => singleType;

        private static bool ValidateEntries(QuetzCatalogEntry[] value)
        {
            return value != null && value.All(entry => entry != null);
        }

#if UNITY_EDITOR
        private void OnEntriesChanged()
        {
            QuetzBehaviourFixture.Calls.Add(name + ":OnEntriesChanged");
            if (entries == null)
            {
                entries = new QuetzCatalogEntry[0];
            }

            string path = AssetDatabase.GetAssetPath(this);
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            bool changed = false;
            bool hasMissing = false;
            HashSet<QuetzCatalogEntry> subs = new HashSet<QuetzCatalogEntry>(AssetDatabase.LoadAllAssetsAtPath(path).OfType<QuetzCatalogEntry>());
            HashSet<QuetzCatalogEntry> seen = new HashSet<QuetzCatalogEntry>();
            for (int i = 0; i < entries.Length; i++)
            {
                QuetzCatalogEntry current = entries[i];
                if (current == null)
                {
                    hasMissing = true;
                    continue;
                }

                if (AssetDatabase.GetAssetPath(current) != path || seen.Contains(current))
                {
                    QuetzCatalogEntry clone = Instantiate(current);
                    string cloneId = (string.IsNullOrEmpty(current.Id) ? current.name : current.Id) + "_Clone_" + entries.Length;
                    clone.Id = cloneId;
                    AssetDatabase.AddObjectToAsset(clone, this);
                    entries[i] = clone;
                    seen.Add(clone);
                    changed = true;
                    continue;
                }

                seen.Add(current);
            }

            if (!hasMissing)
            {
                foreach (QuetzCatalogEntry sub in subs)
                {
                    if (!seen.Contains(sub))
                    {
                        DestroyImmediate(sub, true);
                        changed = true;
                    }
                }
            }

            if (changed)
            {
                EditorUtility.SetDirty(this);
                AssetDatabase.SaveAssetIfDirty(this);
            }
        }

        private void DrawToolbar()
        {
#if ODIN_INSPECTOR
            if (!SirenixEditorGUI.ToolbarButton(SdfIconType.Plus, false))
            {
                return;
            }
#else
            if (!QuetzEditorGUI.ToolbarButton(SdfIconType.Plus, false))
            {
                return;
            }
#endif

            if (singleType)
            {
                AddEntry(typeof(QuetzCatalogEntry));
                return;
            }

            Type[] types = { typeof(QuetzCatalogEntry), typeof(QuetzSpecialCatalogEntry) };
#if ODIN_INSPECTOR
            GenericSelector<Type> selector = new GenericSelector<Type>("Create Entry", types, false, GetTypeName);
            selector.SelectionTree.Config.DrawSearchToolbar = true;
            selector.SelectionConfirmed += selection =>
            {
                Type picked = selection.FirstOrDefault();
                if (picked != null)
                {
                    AddEntry(picked);
                }
            };
            selector.EnableSingleClickToSelect();
            selector.ShowInPopup();
#else
            QuetzEditorGUI.ShowDropdown<Type>(GUILayoutUtility.GetLastRect(), "Create Entry", types, GetTypeName, AddEntry);
#endif
        }

        private void AddEntry(Type type)
        {
            string actionName = "Create " + GetTypeName(type);
            Undo.RecordObject(this, actionName);
            QuetzCatalogEntry created = (QuetzCatalogEntry)CreateInstance(type);
            Array.Resize(ref entries, entries.Length + 1);
            entries[entries.Length - 1] = created;
            AssetDatabase.AddObjectToAsset(created, this);
            Undo.RegisterCreatedObjectUndo(created, actionName);
            created.Id = type.Name + "_" + entries.Length;
            EditorUtility.SetDirty(created);
            EditorUtility.SetDirty(this);
            AssetDatabase.SaveAssetIfDirty(this);
        }

        private static string GetTypeName(Type type)
        {
            return ObjectNames.NicifyVariableName(type.Name);
        }
#endif
    }
}