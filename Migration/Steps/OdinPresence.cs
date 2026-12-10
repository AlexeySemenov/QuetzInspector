using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using PD.QuetzInspector.Migration.Analysis;
using PD.QuetzInspector.Migration.Context;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Migration.Steps
{
    /// <summary>What of Odin a project still holds: its install folders, its loaded assemblies and its defines on any build target.</summary>
    internal sealed class OdinPresence
    {
        public const string DefinePrefix = "ODIN_";

        public List<string> InstallRoots { get; } = new List<string>();

        public List<string> LoadedAssemblies { get; } = new List<string>();

        /// <summary>target: ODIN_A;ODIN_B, one line per target that has any.</summary>
        public List<string> Defines { get; } = new List<string>();

        public bool IsPresent => InstallRoots.Count > 0 || LoadedAssemblies.Count > 0 || Defines.Count > 0;

        public static OdinPresence Read(string projectRoot, List<MigrationFinding> findings)
        {
            OdinPresence presence = new OdinPresence();
            presence.InstallRoots.AddRange(OdinInstallRoots.Locate(projectRoot, findings).Roots);
            presence.LoadedAssemblies.AddRange(LoadedSirenixAssemblies());
            foreach (BuildTargetDefines target in BuildDefines.Collect())
            {
                List<string> odin = target.defines.FindAll(IsOdinDefine);
                if (odin.Count > 0)
                {
                    presence.Defines.Add(target.target + ": " + string.Join(";", odin));
                }
            }

            return presence;
        }

        public static bool IsOdinDefine(string define)
        {
            return !string.IsNullOrEmpty(define) && define.StartsWith(DefinePrefix, StringComparison.Ordinal);
        }

        public static List<string> LoadedSirenixAssemblies()
        {
            List<string> names = new List<string>();
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                string name = assembly.GetName().Name;
                if (name.StartsWith("Sirenix.", StringComparison.Ordinal))
                {
                    names.Add(name);
                }
            }

            names.Sort(StringComparer.Ordinal);
            return names;
        }

        /// <summary>The guids of every .meta below the install roots, sorted, for the trace scan once the folders are gone.</summary>
        public static List<string> GuidsUnder(string projectRoot, IEnumerable<string> roots)
        {
            SortedSet<string> guids = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string root in roots)
            {
                string absolute = MigrationPaths.ToAbsolute(projectRoot, root);
                List<string> metas = new List<string>();
                if (File.Exists(absolute + ".meta"))
                {
                    metas.Add(absolute + ".meta");
                }

                if (Directory.Exists(absolute))
                {
                    metas.AddRange(Directory.GetFiles(absolute, "*.meta", SearchOption.AllDirectories));
                }

                foreach (string meta in metas)
                {
                    string guid = ReadGuid(meta);
                    if (guid != null)
                    {
                        guids.Add(guid);
                    }
                }
            }

            return new List<string>(guids);
        }

        private static string ReadGuid(string metaPath)
        {
            try
            {
                foreach (string line in File.ReadLines(metaPath))
                {
                    if (line.StartsWith("guid: ", StringComparison.Ordinal))
                    {
                        string guid = line.Substring(6).Trim();
                        return guid.Length == 32 ? guid : null;
                    }
                }
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                // An unreadable .meta adds no guid; the trace scan still matches the words.
            }

            return null;
        }
    }

    /// <summary>
    /// The dirty persistent objects under Assets/, Packages/ and ProjectSettings/: the census that decides whether the one save the
    /// wizard makes, of Player Settings, may run (Documentation~/Spikes.md, result 6).
    /// </summary>
    internal static class DirtyCensus
    {
        public const string ProjectSettingsPath = "ProjectSettings/ProjectSettings.asset";

        /// <summary>"path (Type)" per dirty object, sorted.</summary>
        public static List<string> Find()
        {
            List<string> dirty = new List<string>();
            foreach (Object item in Resources.FindObjectsOfTypeAll<Object>())
            {
                if (item == null || !EditorUtility.IsPersistent(item) || !EditorUtility.IsDirty(item))
                {
                    continue;
                }

                string path = AssetDatabase.GetAssetPath(item);
                if (string.IsNullOrEmpty(path) || !(path.StartsWith("Assets/", StringComparison.Ordinal) || IsWritablePackagePath(path) ||
                                                    path.StartsWith("ProjectSettings/", StringComparison.Ordinal)))
                {
                    continue;
                }

                // A save writes only what Unity serializes itself; an imported file such as a shader marked dirty is never written.
                if (!path.StartsWith("ProjectSettings/", StringComparison.Ordinal) && !AssetDatabase.IsNativeAsset(item))
                {
                    continue;
                }

                dirty.Add($"{path} ({item.GetType().Name})");
            }

            dirty.Sort(StringComparer.Ordinal);
            return dirty;
        }

        // A save writes only into packages the project may change: embedded ones and local folders. A registry, git or built-in
        // package is immutable, and its objects marked dirty in memory are never written.
        private static bool IsWritablePackagePath(string path)
        {
            if (!path.StartsWith("Packages/", StringComparison.Ordinal))
            {
                return false;
            }

            UnityEditor.PackageManager.PackageInfo info = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(path);
            return info == null || info.source == UnityEditor.PackageManager.PackageSource.Embedded || info.source == UnityEditor.PackageManager.PackageSource.Local;
        }

        /// <summary>True when every entry is the Player Settings object.</summary>
        public static bool OnlyPlayerSettings(List<string> dirty)
        {
            foreach (string entry in dirty)
            {
                if (!entry.StartsWith(ProjectSettingsPath + " (PlayerSettings)", StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Saves Player Settings when the census allows it: nothing else under the project's folders is dirty. False, with the
        /// list in an error finding, otherwise.
        /// </summary>
        public static bool TrySavePlayerSettings(List<MigrationFinding> findings, string category)
        {
            List<string> dirty = Find();
            if (dirty.Count == 0)
            {
                return true;
            }

            if (!OnlyPlayerSettings(dirty))
            {
                findings.Add(MigrationFinding.Error(StepFindingCodes.OtherDirtyObjects, category,
                    "Player Settings were not saved, because other objects are dirty too and a save would write them: " + string.Join(", ", Head(dirty, 12)) +
                    ". Save or revert them, then run the step again."));
                return false;
            }

            AssetDatabase.SaveAssets();
            return true;
        }

        private static List<string> Head(List<string> items, int count)
        {
            return items.Count <= count ? items : items.GetRange(0, count);
        }
    }
}