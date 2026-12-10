using System;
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
    // A reference wrapper that stores a GUID and a path: a non-serialized, shown asset field picked with AssetSelector,
    // whose OnValueChanged handler writes the serialized GUID and path in place, and a project value drawer that refreshes the asset
    // from the GUID on every draw and repairs a stale path (QuetzHealedReferenceDrawer). Selecting an asset must survive the next
    // draws; an undo elsewhere must not run the handler (Decisions.md Q28, A3, A5).
    [Serializable]
    [InlineProperty(LabelWidth = 90)]
    public class QuetzHealedReference<T> where T : UnityEngine.Object
    {
#if UNITY_EDITOR
        [NonSerialized, ShowInInspector]
        [AssetSelector, OnValueChanged("UpdatePath")]
        [InfoBox("@errorMessage", InfoMessageType.Error, VisibleIf = "@!string.IsNullOrEmpty(errorMessage)")]
        private T asset;

        [NonSerialized] private string errorMessage;
#endif

        [SerializeField, HideInInspector] private string assetGuid = string.Empty;
        [SerializeField, ReadOnly] private string assetPath = string.Empty;

        public string AssetGuid => assetGuid;
        public string AssetPath => assetPath;

#if UNITY_EDITOR
        public T Asset => asset;

        // Returns true when it rewrote a serialized field: the drawer then marks the owners dirty, as a repairing drawer does.
        public bool Refresh()
        {
            string previousPath = assetPath;
            if (string.IsNullOrEmpty(assetGuid))
            {
                asset = null;
                errorMessage = null;
                return false;
            }

            string currentPath = AssetDatabase.GUIDToAssetPath(assetGuid);
            if (string.IsNullOrEmpty(currentPath))
            {
                asset = null;
                errorMessage = "Referenced asset could not be found.";
                return false;
            }

            if (asset == null || AssetDatabase.GetAssetPath(asset) != currentPath)
            {
                asset = AssetDatabase.LoadAssetAtPath<T>(currentPath);
            }

            errorMessage = asset == null ? "Referenced asset does not contain the expected type." : null;
            assetPath = currentPath;
            return previousPath != assetPath;
        }

        private void UpdatePath()
        {
            QuetzBehaviourFixture.Calls.Add("HealedReference:UpdatePath");
            if (asset == null)
            {
                assetGuid = string.Empty;
                assetPath = string.Empty;
                errorMessage = null;
                return;
            }

            assetPath = AssetDatabase.GetAssetPath(asset);
            assetGuid = AssetDatabase.AssetPathToGUID(assetPath);
            errorMessage = null;
        }
#endif
    }

    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Healed Reference", fileName = "QuetzHealedReferenceFixture")]
    public sealed class QuetzHealedReferenceFixture : ScriptableObject
    {
        // Authored unset, so no asset stores a folder path: a check sets a GUID and a path on an in-memory copy, picks an asset here and
        // repairs a stale path here.
        public QuetzHealedReference<ScriptableObject> healthy = new QuetzHealedReference<ScriptableObject>();

        // A GUID no asset has: the InfoBox shows "Referenced asset could not be found." and drawing writes nothing.
        public QuetzHealedReference<ScriptableObject> missing = new QuetzHealedReference<ScriptableObject>();

        [OnValueChanged(nameof(OnWatchedChanged), InvokeOnUndoRedo = true)] public int watched;

        private void OnWatchedChanged()
        {
            QuetzBehaviourFixture.Calls.Add(name + ":OnWatchedChanged");
        }
    }
}