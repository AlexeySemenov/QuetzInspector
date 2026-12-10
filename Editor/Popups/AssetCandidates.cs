using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Utilities;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Popups
{
    /// <summary>One asset an AssetSelector offers: the object, its file and its path in the list (a sub-asset's is "&lt;file&gt;/&lt;name&gt;").</summary>
    internal readonly struct AssetCandidate
    {
        public readonly Object Asset;
        public readonly string File;
        public readonly string Path;
        public readonly bool IsSubAsset;

        public AssetCandidate(Object asset, string file, string path, bool isSubAsset)
        {
            Asset = asset;
            File = file;
            Path = path;
            IsSubAsset = isSubAsset;
        }
    }

    /// <summary>
    /// The assets an AssetSelector offers for a field type (Decisions.md Q18), found only when its button is clicked and kept until the
    /// project changes. A component type: the prefabs whose dependencies include the script of the type or of a type derived from it,
    /// confirmed by loading only those (every prefab when the type has no script); the root's component is the candidate. Any other type: the
    /// assets FindAssets names for it, main assets and the sub-assets the project window shows, in file order, files sorted by path.
    /// </summary>
    internal static class AssetCandidates
    {
        private static readonly Dictionary<Type, AssetCandidate[]> cache = new Dictionary<Type, AssetCandidate[]>();
        private static bool subscribed;

        /// <summary>How many times candidates were searched for (not taken from the cache) in this domain.</summary>
        internal static int Searches { get; private set; }

        public static AssetCandidate[] For(Type type)
        {
            if (!subscribed)
            {
                subscribed = true;
                EditorApplication.projectChanged += Forget;
            }

            if (type == null || !typeof(Object).IsAssignableFrom(type))
            {
                return Array.Empty<AssetCandidate>();
            }

            if (cache.TryGetValue(type, out AssetCandidate[] found))
            {
                return found;
            }

            Searches++;
            List<AssetCandidate> list = new List<AssetCandidate>();
            try
            {
                if (typeof(Component).IsAssignableFrom(type))
                {
                    AddPrefabComponents(type, list);
                }
                else
                {
                    AddAssets(type, list);
                }
            }
            catch (Exception exception) when (!InvokeGuard.IsExitGui(exception))
            {
                // Loading assets runs importers and project code (OnEnable of a loaded asset): what was found so far is offered.
                InvokeGuard.LogOnce("asset-candidates:" + TypeNames.Format(type), "Finding the assets of " + TypeNames.Format(type) + " for AssetSelector failed: " +
                    InvokeGuard.Describe(exception));
            }

            found = list.ToArray();
            cache[type] = found;
            return found;
        }

        private static void Forget()
        {
            cache.Clear();
        }

        private static void AddAssets(Type type, List<AssetCandidate> list)
        {
            foreach (string file in SortedPaths(AssetDatabase.FindAssets("t:" + type.Name)))
            {
                if (AssetDatabase.IsValidFolder(file))
                {
                    continue;
                }

                Object main = AssetDatabase.LoadMainAssetAtPath(file);
                if (main != null && type.IsInstanceOfType(main))
                {
                    list.Add(new AssetCandidate(main, file, file, false));
                }

                foreach (Object sub in AssetDatabase.LoadAllAssetRepresentationsAtPath(file))
                {
                    if (sub != null && type.IsInstanceOfType(sub))
                    {
                        list.Add(new AssetCandidate(sub, file, file + "/" + sub.name, true));
                    }
                }
            }
        }

        private static void AddPrefabComponents(Type type, List<AssetCandidate> list)
        {
            HashSet<string> scripts = ScriptPaths(type);
            foreach (string file in SortedPaths(AssetDatabase.FindAssets("t:Prefab")))
            {
                if (scripts.Count > 0 && !ContainsAny(AssetDatabase.GetDependencies(file, true), scripts))
                {
                    continue;
                }

                if (AssetDatabase.LoadMainAssetAtPath(file) is GameObject root)
                {
                    Component component = root.GetComponent(type);
                    if (component != null)
                    {
                        list.Add(new AssetCandidate(component, file, file, false));
                    }
                }
            }
        }

        /// <summary>The script files of the type and of every type derived from it; empty for a type without a script (a built-in component).</summary>
        private static HashSet<string> ScriptPaths(Type type)
        {
            HashSet<string> paths = new HashSet<string>(StringComparer.Ordinal);
            AddScript(type, paths);
            foreach (Type derived in TypeCache.GetTypesDerivedFrom(type))
            {
                AddScript(derived, paths);
            }

            return paths;
        }

        private static void AddScript(Type type, HashSet<string> paths)
        {
            foreach (string guid in AssetDatabase.FindAssets(type.Name + " t:MonoScript"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (AssetDatabase.LoadMainAssetAtPath(path) is MonoScript script && script.GetClass() == type)
                {
                    paths.Add(path);
                }
            }
        }

        private static bool ContainsAny(string[] dependencies, HashSet<string> scripts)
        {
            foreach (string dependency in dependencies)
            {
                if (scripts.Contains(dependency))
                {
                    return true;
                }
            }

            return false;
        }

        private static List<string> SortedPaths(string[] guids)
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            List<string> paths = new List<string>(guids.Length);
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!string.IsNullOrEmpty(path) && seen.Add(path))
                {
                    paths.Add(path);
                }
            }

            paths.Sort(ComparePaths);
            return paths;
        }

        /// <summary>The project window's order: segment by segment, a folder before the files beside it, names ignoring case.</summary>
        private static int ComparePaths(string a, string b)
        {
            string[] left = a.Split('/');
            string[] right = b.Split('/');
            int shared = Math.Min(left.Length, right.Length);
            for (int i = 0; i < shared; i++)
            {
                bool leftFolder = i < left.Length - 1;
                bool rightFolder = i < right.Length - 1;
                if (leftFolder != rightFolder)
                {
                    return leftFolder ? -1 : 1;
                }

                int names = string.Compare(left[i], right[i], StringComparison.OrdinalIgnoreCase);
                if (names != 0)
                {
                    return names;
                }
            }

            return left.Length.CompareTo(right.Length);
        }
    }
}