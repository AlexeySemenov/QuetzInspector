using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>
    /// The dirty state of every object in the files a target lives in, taken before drawing. Afterwards, an object whose
    /// dirty count moved is put back: assets are unloaded so they reload from disk, prefab and scene objects lose their dirty
    /// flag so nothing saves what the drawing changed.
    /// </summary>
    internal sealed class GoldenMasterDirtySnapshot
    {
        private readonly Dictionary<Object, int> counts = new Dictionary<Object, int>();

        public bool WasDirty { get; private set; }

        public static GoldenMasterDirtySnapshot Take(GoldenMasterTarget target, Object[] objects)
        {
            GoldenMasterDirtySnapshot snapshot = new GoldenMasterDirtySnapshot();
            foreach (Object item in objects)
            {
                snapshot.WasDirty |= item != null && EditorUtility.IsDirty(item);
                snapshot.Add(item);
            }

            if (target.Kind != GoldenMasterKinds.SceneComponent)
            {
                foreach (Object item in objects)
                {
                    string path = item != null ? AssetDatabase.GetAssetPath(item) : null;
                    if (!string.IsNullOrEmpty(path))
                    {
                        foreach (Object sibling in AssetDatabase.LoadAllAssetsAtPath(path))
                        {
                            snapshot.Add(sibling);
                        }
                    }
                }
            }

            return snapshot;
        }

        /// <summary>True when the dirty count of anything in the snapshot moved; nothing is put back.</summary>
        public bool HasChanges()
        {
            foreach (KeyValuePair<Object, int> pair in counts)
            {
                if (pair.Key != null && EditorUtility.GetDirtyCount(pair.Key) != pair.Value)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Puts back what moved; true when the drawing dirtied anything. With <paramref name="clearUndo"/> the undo steps the drawing recorded
        /// on a dirtied object are dropped first, so no later undo replays a heal onto the reloaded object.
        /// </summary>
        public bool RevertChanges(List<string> notes, bool clearUndo = false)
        {
            bool dirtied = false;
            foreach (KeyValuePair<Object, int> pair in counts)
            {
                Object item = pair.Key;
                if (item == null || EditorUtility.GetDirtyCount(item) == pair.Value)
                {
                    continue;
                }

                dirtied = true;
                if (clearUndo)
                {
                    Undo.ClearUndo(item);
                }

                if (EditorUtility.IsPersistent(item) && !(item is GameObject) && !(item is Component))
                {
                    notes.Add($"Drawing dirtied the asset '{item.name}'; it was unloaded to reload from disk.");
                    Resources.UnloadAsset(item);
                }
                else
                {
                    notes.Add($"Drawing dirtied '{item.name}' ({item.GetType().Name}); its dirty flag was cleared.");
                    EditorUtility.ClearDirty(item);
                }
            }

            return dirtied;
        }

        private void Add(Object item)
        {
            if (item != null && !counts.ContainsKey(item))
            {
                counts.Add(item, EditorUtility.GetDirtyCount(item));
            }
        }
    }
}