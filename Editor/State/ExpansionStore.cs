using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.State
{
    /// <summary>
    /// Which foldouts are open (Decisions.md Q31): keyed by the target type and the node path, indices included, shared across
    /// instances of a type, collapsed by default, kept across tree rebuilds and persisted per user in
    /// Library/QuetzInspector/Expansion.json. Only open keys are stored; closing removes the key.
    /// </summary>
    internal static class ExpansionStore
    {
        private const string FilePath = "Library/QuetzInspector/Expansion.json";

        private static HashSet<string> open;
        private static bool changed;
        private static bool hooked;

        public static string Key(Type rootType, string path)
        {
            return (rootType?.FullName ?? string.Empty) + ":" + path;
        }

        public static bool IsOpen(string key)
        {
            EnsureLoaded();
            return open.Contains(key);
        }

        public static void SetOpen(string key, bool isOpen)
        {
            EnsureLoaded();
            bool moved = isOpen ? open.Add(key) : open.Remove(key);
            changed |= moved;
        }

        private static void EnsureLoaded()
        {
            if (open != null)
            {
                return;
            }

            open = new HashSet<string>(StringComparer.Ordinal);
            if (!hooked)
            {
                hooked = true;
                AssemblyReloadEvents.beforeAssemblyReload += Save;
                EditorApplication.quitting += Save;
            }

            try
            {
                if (File.Exists(FilePath))
                {
                    StoredKeys stored = JsonUtility.FromJson<StoredKeys>(File.ReadAllText(FilePath));
                    if (stored?.open != null)
                    {
                        open.UnionWith(stored.open);
                    }
                }
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException)
            {
                // An unreadable file starts everything collapsed; the next save replaces it.
                Debug.LogWarning($"[Quetz] Cannot read {FilePath}: {exception.Message}");
            }
        }

        private static void Save()
        {
            if (!changed || open == null)
            {
                return;
            }

            changed = false;
            List<string> keys = new List<string>(open);
            keys.Sort(StringComparer.Ordinal);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath) ?? ".");
                File.WriteAllText(FilePath, JsonUtility.ToJson(new StoredKeys { open = keys }, true));
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException)
            {
                Debug.LogWarning($"[Quetz] Cannot write {FilePath}: {exception.Message}");
            }
        }

        [Serializable]
        private sealed class StoredKeys
        {
            public List<string> open = new List<string>();
        }
    }

    /// <summary>In-memory expansion used instead of the store by the dumper and InspectAll: starts collapsed, discarded with the tree.</summary>
    internal sealed class ExpansionOverlay
    {
        private readonly HashSet<string> open = new HashSet<string>(StringComparer.Ordinal);

        public bool IsOpen(string path)
        {
            return open.Contains(path);
        }

        public bool SetOpen(string path, bool isOpen)
        {
            return isOpen ? open.Add(path) : open.Remove(path);
        }

        public int Count => open.Count;
    }
}