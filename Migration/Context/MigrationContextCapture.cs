using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using PD.QuetzInspector.Editor;
using PD.QuetzInspector.Editor.Diagnostics;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Migration.Context
{
    /// <summary>Takes the MigrationContext snapshot from the running editor. Main thread only.</summary>
    internal static class MigrationContextCapture
    {
        private const string OdinInspectorDefine = "ODIN_INSPECTOR";
        private const string SirenixAssemblyPrefix = "Sirenix.";

        /// <summary>The folder that holds Assets/, with forward slashes.</summary>
        public static string ProjectRoot => MigrationPaths.Normalize(Path.GetDirectoryName(Application.dataPath) ?? ".");

        public static MigrationContext Capture()
        {
            string root = ProjectRoot;
            MigrationContext context = new MigrationContext
            {
                ProjectRoot = root,
                ProjectName = Path.GetFileName(root),
                UnityVersion = Application.unityVersion,
                IsBatchMode = Application.isBatchMode,
                IsCompiling = EditorApplication.isCompiling,
                IsUpdating = EditorApplication.isUpdating,
                IsPlaying = EditorApplication.isPlayingOrWillChangePlaymode,
                ScriptCompilationFailed = EditorUtility.scriptCompilationFailed,
                SerializationMode = EditorSettings.serializationMode.ToString(),
                IsForceText = EditorSettings.serializationMode == SerializationMode.ForceText,
                OdinInspectorDefined = Array.IndexOf(EditorUserBuildSettings.activeScriptCompilationDefines, OdinInspectorDefine) >= 0,
                GoldenMasterRunning = GoldenMasterHost.IsRunning,
                BaselineRunning = BaselineReloads.IsRunning
            };

            ReadPackage(context);
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                string name = assembly.GetName().Name;
                if (name.StartsWith(SirenixAssemblyPrefix, StringComparison.Ordinal))
                {
                    context.SirenixAssemblies.Add(name);
                }
            }

            context.SirenixAssemblies.Sort(StringComparer.Ordinal);
            context.BuildTargetDefines.AddRange(BuildDefines.Collect());
            context.BuildProfilePaths.AddRange(FindBuildProfiles());
            context.Git = new GitRepository(root).Read();
            return context;
        }

        private static void ReadPackage(MigrationContext context)
        {
            UnityEditor.PackageManager.PackageInfo package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(QuetzEditor).Assembly);
            if (package == null)
            {
                context.PackageSource = "unknown";
                return;
            }

            context.PackageName = package.name;
            context.PackageVersion = package.version;
            context.PackageId = package.packageId;
            context.PackageSource = package.source.ToString().ToLowerInvariant();
            if (package.git != null)
            {
                context.PackageGitRevision = package.git.revision;
                context.PackageGitHash = package.git.hash;
            }
        }

        private static List<string> FindBuildProfiles()
        {
            List<string> paths = new List<string>();
#if UNITY_6000_0_OR_NEWER
            foreach (string guid in AssetDatabase.FindAssets("t:BuildProfile"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!string.IsNullOrEmpty(path))
                {
                    paths.Add(path);
                }
            }
#endif
            return paths;
        }
    }
}