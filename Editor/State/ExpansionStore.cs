using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.State
{
    /// <summary>
    /// Which foldouts are open (Decisions.md Q31): keyed by the target type and the node path, indices included, shared across
    /// instances of a type, kept across tree rebuilds and persisted per user in Library/QuetzInspector/Expansion.json. A node is collapsed by
    /// default, so only its open key is stored; a node that starts open (a list with DefaultExpandedState, an InlineEditor with Expanded) keeps
    /// a closed key instead once the user closes it (Decisions.md, K34).
    /// </summary>
    internal static class ExpansionStore
    {
        private const string FilePath = "Library/QuetzInspector/Expansion.json";

        private static HashSet<string> open;
        private static HashSet<string> closed;
        private static bool changed;
        private static bool hooked;
        private static bool isolated;

        public static string Key(Type rootType, string path)
        {
            return (rootType?.FullName ?? string.Empty) + ":" + path;
        }

        public static bool IsOpen(string key)
        {
            return IsOpen(key, false);
        }

        /// <summary>Whether the node is open; <paramref name="defaultOpen"/> is its state before the user ever toggled it.</summary>
        public static bool IsOpen(string key, bool defaultOpen)
        {
            EnsureLoaded();
            return defaultOpen ? !closed.Contains(key) : open.Contains(key);
        }

        public static void SetOpen(string key, bool isOpen)
        {
            EnsureLoaded();
            bool moved = isOpen ? open.Add(key) | closed.Remove(key) : open.Remove(key) | closed.Add(key);
            changed |= moved;
        }

        /// <summary>
        /// Every node at its default and nothing saved until the result is disposed, which puts the user's foldouts back: a measurement draws
        /// inspectors through the store (Baseline.md, Tool settings). What the user toggled before is written first, so a domain reload in
        /// between loses nothing.
        /// </summary>
        public static IDisposable Isolate()
        {
            EnsureLoaded();
            Save();
            return new Isolation();
        }

        private static void EnsureLoaded()
        {
            if (open != null)
            {
                return;
            }

            open = new HashSet<string>(StringComparer.Ordinal);
            closed = new HashSet<string>(StringComparer.Ordinal);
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

                    if (stored?.closed != null)
                    {
                        closed.UnionWith(stored.closed);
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
            if (!changed || open == null || isolated)
            {
                return;
            }

            changed = false;
            List<string> keys = new List<string>(open);
            keys.Sort(StringComparer.Ordinal);
            List<string> closedKeys = new List<string>(closed);
            closedKeys.Sort(StringComparer.Ordinal);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath) ?? ".");
                File.WriteAllText(FilePath, JsonUtility.ToJson(new StoredKeys { open = keys, closed = closedKeys }, true));
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException)
            {
                Debug.LogWarning($"[Quetz] Cannot write {FilePath}: {exception.Message}");
            }
        }

        /// <summary>The store's empty in-memory state; disposing it twice is harmless.</summary>
        private sealed class Isolation : IDisposable
        {
            private readonly HashSet<string> userOpen = open;
            private readonly HashSet<string> userClosed = closed;
            private readonly bool wasIsolated = isolated;
            private bool restored;

            public Isolation()
            {
                open = new HashSet<string>(StringComparer.Ordinal);
                closed = new HashSet<string>(StringComparer.Ordinal);
                isolated = true;
            }

            public void Dispose()
            {
                if (restored)
                {
                    return;
                }

                restored = true;
                open = userOpen;
                closed = userClosed;
                isolated = wasIsolated;
                changed = false;
            }
        }

        [Serializable]
        private sealed class StoredKeys
        {
            public List<string> open = new List<string>();
            public List<string> closed = new List<string>();
        }
    }

    /// <summary>
    /// In-memory expansion used instead of the store by the dumper and InspectAll: starts at each node's default, discarded with the tree. A
    /// nested tree (an inline editor) gets a view of its host's overlay under the host node's path, so one dump pass opens and closes both;
    /// the view keeps each path's prefixed key, as PropertyState keeps a node's store key, so a draw builds no key string.
    /// </summary>
    internal sealed class ExpansionOverlay
    {
        private readonly HashSet<string> open;
        private readonly HashSet<string> closed;
        private readonly string prefix;
        private readonly Dictionary<string, string> keys;

        public ExpansionOverlay()
        {
            open = new HashSet<string>(StringComparer.Ordinal);
            closed = new HashSet<string>(StringComparer.Ordinal);
            prefix = string.Empty;
        }

        private ExpansionOverlay(ExpansionOverlay host, string hostPath)
        {
            open = host.open;
            closed = host.closed;
            prefix = host.prefix + hostPath + "/";
            keys = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        /// <summary>A view of this overlay for the nested tree of the node at <paramref name="hostPath"/>.</summary>
        public ExpansionOverlay Nested(string hostPath)
        {
            return new ExpansionOverlay(this, hostPath);
        }

        public bool IsOpen(string path)
        {
            return IsOpen(path, false);
        }

        public bool IsOpen(string path, bool defaultOpen)
        {
            string key = Key(path);
            return defaultOpen ? !closed.Contains(key) : open.Contains(key);
        }

        public bool SetOpen(string path, bool isOpen)
        {
            string key = Key(path);
            return isOpen ? open.Add(key) | closed.Remove(key) : open.Remove(key) | closed.Add(key);
        }

        public int Count => open.Count;

        private string Key(string path)
        {
            if (keys == null || path == null)
            {
                return prefix.Length == 0 ? path : prefix + path;
            }

            if (!keys.TryGetValue(path, out string key))
            {
                key = prefix + path;
                keys.Add(path, key);
            }

            return key;
        }
    }
}