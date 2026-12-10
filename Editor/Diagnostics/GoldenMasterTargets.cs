using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using PD.QuetzInspector.Editor.Activation;
using PD.QuetzInspector.Editor.Utilities;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>One object (or pair of objects) a dump records, addressed by a key that survives reimports and migration.</summary>
    internal sealed class GoldenMasterTarget
    {
        public string Key;
        public string Kind;
        public Type Type;
        public string AssetPath;
        public long LocalId;
        public string ObjectPath;
        public int ComponentIndex;
        public GoldenMasterTarget First;
        public GoldenMasterTarget Second;
    }

    /// <summary>What a dump visits, in the order it visits it, plus the census of the types it leaves to Unity's inspector.</summary>
    internal sealed class GoldenMasterPlan
    {
        public readonly List<GoldenMasterTarget> AssetTargets = new List<GoldenMasterTarget>();
        public readonly List<string> ScenePaths = new List<string>();
        public readonly List<GoldenMasterTarget> Pairs = new List<GoldenMasterTarget>();
        public readonly List<GoldenMasterTarget> TypeDefaults = new List<GoldenMasterTarget>();
        public readonly List<GoldenMasterCensusRecord> Census = new List<GoldenMasterCensusRecord>();

        /// <summary>Per census type name, the first file (in path order) that holds an instance of it.</summary>
        public readonly Dictionary<string, string> CensusSamples = new Dictionary<string, string>();
    }

    /// <summary>Finds dump targets from the script GUIDs in the project's text-serialized files, loading only files that matter.</summary>
    internal static class GoldenMasterTargets
    {
        private const string ScriptTag = "m_Script: {fileID: 11500000, guid: ";
        private const string SourcePrefabTag = "m_SourcePrefab: {fileID: 100100000, guid: ";
        private const int GuidLength = 32;

        /// <param name="scanner">Decides which types the dump records.</param>
        /// <param name="isExcluded">Types neither recorded nor counted, such as the framework's own configs.</param>
        /// <param name="scope">Asset paths or folders to visit; null visits the whole project and its Build Settings scenes.</param>
        public static GoldenMasterPlan Build(InspectorFeatureScanner scanner, Func<Type, bool> isExcluded, IReadOnlyList<string> scope,
            bool includeTypeDefaults)
        {
            GoldenMasterPlan plan = new GoldenMasterPlan();
            Dictionary<string, Type> scripts = MapScripts();
            Dictionary<Type, CensusCount> counts = new Dictionary<Type, CensusCount>();
            List<string> files = CollectFiles(scope);
            HashSet<Type> neededTypes = new HashSet<Type>();
            Dictionary<string, FileScan> scans = new Dictionary<string, FileScan>();
            for (int i = 0; i < files.Count; i++)
            {
                string path = files[i];
                if (i % 50 == 0)
                {
                    GoldenMasterHost.ReportProgress($"Scanning {path}", 0.1f * i / Mathf.Max(1, files.Count));
                }

                FileScan scan = ScanFile(path, scripts, counts, scanner, isExcluded);
                scans[path] = scan;
                if (path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                {
                    plan.ScenePaths.Add(path);
                    continue;
                }

                foreach (Type type in scan.Types)
                {
                    if (scanner.IsNeeded(type, out _))
                    {
                        neededTypes.Add(type);
                    }
                }
            }

            // A prefab variant or a prefab nesting other prefabs keeps its inherited components' scripts in the source files,
            // so a prefab is dumped when it or any prefab it derives from holds a needed script.
            Dictionary<string, bool> prefabNeeds = new Dictionary<string, bool>();
            foreach (string path in files)
            {
                bool isPrefab = path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase);
                if ((isPrefab && PrefabNeedsDump(path, scans, prefabNeeds, scripts, scanner, isExcluded)) ||
                    (path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) && HasNeededType(scans[path], scanner)))
                {
                    AddFileTargets(path, scanner, isExcluded, plan.AssetTargets);
                }
            }

            if (scope == null)
            {
                plan.ScenePaths.Clear();
                foreach (EditorBuildSettingsScene scene in EditorBuildSettings.scenes)
                {
                    if (scene.enabled && !string.IsNullOrEmpty(scene.path))
                    {
                        plan.ScenePaths.Add(scene.path);
                    }
                }
            }

            plan.AssetTargets.Sort(CompareKeys);
            plan.ScenePaths.Sort(StringComparer.Ordinal);
            AddPairs(plan);
            if (includeTypeDefaults)
            {
                AddTypeDefaults(plan, scanner, isExcluded, neededTypes, scope == null);
            }

            AddCensus(plan, scanner, counts);
            return plan;
        }

        /// <summary>The dump targets inside an open scene, sorted by key.</summary>
        public static List<GoldenMasterTarget> CollectSceneTargets(Scene scene, InspectorFeatureScanner scanner, Func<Type, bool> isExcluded)
        {
            List<GoldenMasterTarget> targets = new List<GoldenMasterTarget>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                AddComponentTargets(root, "scene:" + scene.path, GoldenMasterKinds.SceneComponent, scene.path, scanner, isExcluded, targets);
            }

            targets.Sort(CompareKeys);
            return targets;
        }

        /// <summary>The live objects of a target, or null when they no longer resolve. Type defaults are created and must be destroyed.</summary>
        public static Object[] Resolve(GoldenMasterTarget target, Scene scene)
        {
            switch (target.Kind)
            {
                case GoldenMasterKinds.Asset:
                case GoldenMasterKinds.SubAsset:
                    return Single(FindAssetObject(target));
                case GoldenMasterKinds.PrefabComponent:
                    return Single(FindComponent(AssetDatabase.LoadAssetAtPath<GameObject>(target.AssetPath), target));
                case GoldenMasterKinds.SceneComponent:
                    return Single(FindSceneComponent(scene, target));
                case GoldenMasterKinds.Pair:
                    Object[] first = Resolve(target.First, scene);
                    Object[] second = Resolve(target.Second, scene);
                    return first != null && second != null ? new[] { first[0], second[0] } : null;
                case GoldenMasterKinds.TypeDefault:
                    return Single(CreateDefault(target.Type));
                default:
                    return null;
            }
        }

        public static void DestroyDefaults(GoldenMasterTarget target, Object[] objects)
        {
            if (target.Kind != GoldenMasterKinds.TypeDefault || objects == null)
            {
                return;
            }

            foreach (Object item in objects)
            {
                if (item is Component component && component != null)
                {
                    Object.DestroyImmediate(component.gameObject);
                }
                else if (item != null)
                {
                    Object.DestroyImmediate(item);
                }
            }
        }

        public static string ObjectPath(Transform transform)
        {
            List<string> segments = new List<string>();
            for (Transform current = transform; current != null; current = current.parent)
            {
                segments.Add(current.name + "#" + current.GetSiblingIndex());
            }

            segments.Reverse();
            return string.Join("/", segments);
        }

        private static Dictionary<string, Type> MapScripts()
        {
            Dictionary<string, Type> scripts = new Dictionary<string, Type>();
            foreach (string guid in AssetDatabase.FindAssets("t:MonoScript"))
            {
                MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(AssetDatabase.GUIDToAssetPath(guid));
                Type type = script != null ? script.GetClass() : null;
                if (InspectorFeatureScanner.IsInspectableHostType(type))
                {
                    scripts[guid] = type;
                }
            }

            return scripts;
        }

        private static List<string> CollectFiles(IReadOnlyList<string> scope)
        {
            List<string> files = new List<string>();
            foreach (string path in AssetDatabase.GetAllAssetPaths())
            {
                if (!path.StartsWith("Assets/", StringComparison.Ordinal) || !IsDumpableFile(path) || !IsInScope(path, scope))
                {
                    continue;
                }

                files.Add(path);
            }

            files.Sort(StringComparer.Ordinal);
            return files;
        }

        private static bool IsDumpableFile(string path)
        {
            return path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsInScope(string path, IReadOnlyList<string> scope)
        {
            if (scope == null)
            {
                return true;
            }

            foreach (string root in scope)
            {
                if (path == root || path.StartsWith(root.TrimEnd('/') + "/", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Reads the project script types and the source prefabs a text-serialized file refers to; counts feed the census.</summary>
        private static FileScan ScanFile(string path, Dictionary<string, Type> scripts, Dictionary<Type, CensusCount> counts,
            InspectorFeatureScanner scanner, Func<Type, bool> isExcluded)
        {
            FileScan scan = new FileScan();
            try
            {
                using (StreamReader reader = new StreamReader(path, Encoding.UTF8, true))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        string sourcePrefab = ReadGuid(line, SourcePrefabTag);
                        if (sourcePrefab != null)
                        {
                            scan.SourcePrefabs.Add(sourcePrefab);
                            continue;
                        }

                        string scriptGuid = ReadGuid(line, ScriptTag);
                        if (scriptGuid == null || !scripts.TryGetValue(scriptGuid, out Type type) || isExcluded(type) ||
                            !scanner.IsProjectCode(type.Assembly))
                        {
                            continue;
                        }

                        if (counts != null)
                        {
                            if (!counts.TryGetValue(type, out CensusCount count))
                            {
                                count = new CensusCount { FirstFile = path };
                                counts.Add(type, count);
                            }

                            count.Instances++;
                            if (!scan.Types.Contains(type))
                            {
                                count.Files++;
                            }
                        }

                        scan.Types.Add(type);
                    }
                }
            }
            catch (IOException exception)
            {
                Debug.LogWarning($"[Quetz] Cannot read '{path}': {exception.Message}");
            }

            return scan;
        }

        private static string ReadGuid(string line, string tag)
        {
            int index = line.IndexOf(tag, StringComparison.Ordinal);
            return index < 0 || line.Length < index + tag.Length + GuidLength ? null : line.Substring(index + tag.Length, GuidLength);
        }

        private static bool HasNeededType(FileScan scan, InspectorFeatureScanner scanner)
        {
            foreach (Type type in scan.Types)
            {
                if (scanner.IsNeeded(type, out _))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool PrefabNeedsDump(string path, Dictionary<string, FileScan> scans, Dictionary<string, bool> memo, Dictionary<string, Type> scripts,
            InspectorFeatureScanner scanner, Func<Type, bool> isExcluded)
        {
            if (memo.TryGetValue(path, out bool needed))
            {
                return needed;
            }

            // Marked false first so that a broken prefab cycle ends the walk.
            memo[path] = false;
            if (!scans.TryGetValue(path, out FileScan scan))
            {
                scan = ScanFile(path, scripts, null, scanner, isExcluded);
                scans[path] = scan;
            }

            needed = HasNeededType(scan, scanner);
            foreach (string sourceGuid in scan.SourcePrefabs)
            {
                if (needed)
                {
                    break;
                }

                string sourcePath = AssetDatabase.GUIDToAssetPath(sourceGuid);
                needed = !string.IsNullOrEmpty(sourcePath) && sourcePath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) &&
                    PrefabNeedsDump(sourcePath, scans, memo, scripts, scanner, isExcluded);
            }

            memo[path] = needed;
            return needed;
        }

        private static void AddFileTargets(string path, InspectorFeatureScanner scanner, Func<Type, bool> isExcluded, List<GoldenMasterTarget> targets)
        {
            string guid = AssetDatabase.AssetPathToGUID(path);
            if (path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            {
                GameObject root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (root != null)
                {
                    AddComponentTargets(root, guid, GoldenMasterKinds.PrefabComponent, path, scanner, isExcluded, targets);
                }

                return;
            }

            foreach (Object item in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (item == null || !IsRecorded(item.GetType(), scanner, isExcluded) ||
                    !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(item, out string _, out long localId))
                {
                    continue;
                }

                targets.Add(new GoldenMasterTarget
                {
                    Key = guid + ":" + localId,
                    Kind = AssetDatabase.IsMainAsset(item) ? GoldenMasterKinds.Asset : GoldenMasterKinds.SubAsset,
                    Type = item.GetType(),
                    AssetPath = path,
                    LocalId = localId
                });
            }
        }

        private static void AddComponentTargets(GameObject root, string keyPrefix, string kind, string assetPath, InspectorFeatureScanner scanner,
            Func<Type, bool> isExcluded, List<GoldenMasterTarget> targets)
        {
            foreach (Transform transform in root.GetComponentsInChildren<Transform>(true))
            {
                Component[] components = transform.GetComponents<Component>();
                for (int i = 0; i < components.Length; i++)
                {
                    Component component = components[i];
                    if (component == null || !IsRecorded(component.GetType(), scanner, isExcluded))
                    {
                        continue;
                    }

                    string objectPath = ObjectPath(transform);
                    targets.Add(new GoldenMasterTarget
                    {
                        Key = keyPrefix + ":" + objectPath + ":" + i,
                        Kind = kind,
                        Type = component.GetType(),
                        AssetPath = assetPath,
                        ObjectPath = objectPath,
                        ComponentIndex = i
                    });
                }
            }
        }

        private static bool IsRecorded(Type type, InspectorFeatureScanner scanner, Func<Type, bool> isExcluded)
        {
            return InspectorFeatureScanner.IsInspectableHostType(type) && !isExcluded(type) && scanner.IsNeeded(type, out _);
        }

        private static void AddPairs(GoldenMasterPlan plan)
        {
            Dictionary<Type, GoldenMasterTarget> firstOfType = new Dictionary<Type, GoldenMasterTarget>();
            HashSet<Type> paired = new HashSet<Type>();
            foreach (GoldenMasterTarget target in plan.AssetTargets)
            {
                if (paired.Contains(target.Type))
                {
                    continue;
                }

                if (!firstOfType.TryGetValue(target.Type, out GoldenMasterTarget first))
                {
                    firstOfType.Add(target.Type, target);
                    continue;
                }

                paired.Add(target.Type);
                plan.Pairs.Add(new GoldenMasterTarget
                {
                    Key = "pair:" + first.Key + "+" + target.Key,
                    Kind = GoldenMasterKinds.Pair,
                    Type = target.Type,
                    First = first,
                    Second = target
                });
            }

            plan.Pairs.Sort(CompareKeys);
        }

        private static void AddTypeDefaults(GoldenMasterPlan plan, InspectorFeatureScanner scanner, Func<Type, bool> isExcluded, HashSet<Type> neededTypes,
            bool allProjectTypes)
        {
            HashSet<Type> types = new HashSet<Type>(neededTypes);
            if (allProjectTypes)
            {
                foreach (Type type in TypeCache.GetTypesDerivedFrom<MonoBehaviour>())
                {
                    types.Add(type);
                }

                foreach (Type type in TypeCache.GetTypesDerivedFrom<ScriptableObject>())
                {
                    types.Add(type);
                }
            }

            foreach (Type type in types)
            {
                if (!IsRecorded(type, scanner, isExcluded) || !scanner.IsProjectCode(type.Assembly) || type.IsSubclassOf(typeof(UnityEditor.Editor)) ||
                    type.IsSubclassOf(typeof(EditorWindow)) || IsEditorSingleton(type))
                {
                    continue;
                }

                plan.TypeDefaults.Add(new GoldenMasterTarget { Key = "type:" + TypeNames.Format(type), Kind = GoldenMasterKinds.TypeDefault, Type = type });
            }

            plan.TypeDefaults.Sort(CompareKeys);
        }

        /// <summary>A ScriptableSingleton refuses a second instance and is never shown in an inspector, so it gets no default.</summary>
        private static bool IsEditorSingleton(Type type)
        {
            if (type.IsDefined(typeof(FilePathAttribute), true))
            {
                return true;
            }

            for (Type current = type.BaseType; current != null; current = current.BaseType)
            {
                if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(ScriptableSingleton<>))
                {
                    return true;
                }
            }

            return false;
        }

        private static void AddCensus(GoldenMasterPlan plan, InspectorFeatureScanner scanner, Dictionary<Type, CensusCount> counts)
        {
            foreach (KeyValuePair<Type, CensusCount> pair in counts)
            {
                if (scanner.IsNeeded(pair.Key, out _))
                {
                    continue;
                }

                plan.CensusSamples[TypeNames.Format(pair.Key)] = pair.Value.FirstFile;
                plan.Census.Add(new GoldenMasterCensusRecord
                {
                    type = TypeNames.Format(pair.Key),
                    editorType = EditorTypeResolver.ResolveForType(pair.Key),
                    instances = pair.Value.Instances,
                    files = pair.Value.Files,
                    nonObjectCollections = scanner.HasNonObjectCollections(pair.Key),
                    nestedInitializers = scanner.HasNestedInitializers(pair.Key)
                });
            }

            plan.Census.Sort((a, b) => string.CompareOrdinal(a.type, b.type));
        }

        private static Object FindAssetObject(GoldenMasterTarget target)
        {
            foreach (Object item in AssetDatabase.LoadAllAssetsAtPath(target.AssetPath))
            {
                if (item != null && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(item, out string _, out long localId) && localId == target.LocalId)
                {
                    return item;
                }
            }

            return null;
        }

        private static Component FindSceneComponent(Scene scene, GoldenMasterTarget target)
        {
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return null;
            }

            string rootSegment = target.ObjectPath.Split('/')[0];
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name + "#" + root.transform.GetSiblingIndex() == rootSegment)
                {
                    return FindComponent(root, target);
                }
            }

            return null;
        }

        private static Component FindComponent(GameObject root, GoldenMasterTarget target)
        {
            if (root == null)
            {
                return null;
            }

            string[] segments = target.ObjectPath.Split('/');
            Transform current = root.transform;
            if (segments[0] != current.name + "#" + current.GetSiblingIndex())
            {
                return null;
            }

            for (int i = 1; i < segments.Length && current != null; i++)
            {
                Transform next = null;
                foreach (Transform child in current)
                {
                    if (child.name + "#" + child.GetSiblingIndex() == segments[i])
                    {
                        next = child;
                        break;
                    }
                }

                current = next;
            }

            if (current == null)
            {
                return null;
            }

            Component[] components = current.GetComponents<Component>();
            return target.ComponentIndex < components.Length ? components[target.ComponentIndex] : null;
        }

        private static Object CreateDefault(Type type)
        {
            try
            {
                if (typeof(ScriptableObject).IsAssignableFrom(type))
                {
                    ScriptableObject instance = ScriptableObject.CreateInstance(type);
                    if (instance != null)
                    {
                        instance.hideFlags = HideFlags.HideAndDontSave;
                    }

                    return instance;
                }

                // Inactive, so [ExecuteAlways] components never run Awake, OnEnable or Update while they are drawn.
                GameObject host = new GameObject("Quetz Golden Master Default") { hideFlags = HideFlags.HideAndDontSave };
                host.SetActive(false);
                Component component = host.AddComponent(type);
                if (component == null)
                {
                    Object.DestroyImmediate(host);
                }

                return component;
            }
            catch (Exception exception)
            {
                // Project types may fail in their own Awake or OnEnable; such a type simply has no default entry.
                Debug.LogWarning($"[Quetz] Cannot create a default {TypeNames.Format(type)}: {exception.Message}");
                return null;
            }
        }

        private static Object[] Single(Object item)
        {
            return item != null ? new[] { item } : null;
        }

        private static int CompareKeys(GoldenMasterTarget a, GoldenMasterTarget b)
        {
            return string.CompareOrdinal(a.Key, b.Key);
        }

        private sealed class CensusCount
        {
            public int Instances;
            public int Files;
            public string FirstFile;
        }

        private sealed class FileScan
        {
            public readonly HashSet<Type> Types = new HashSet<Type>();
            public readonly List<string> SourcePrefabs = new List<string>();
        }
    }
}