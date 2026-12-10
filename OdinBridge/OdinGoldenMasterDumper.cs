using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Diagnostics;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.OdinBridge
{
    /// <summary>
    /// Entry points of the Odin golden master: what Odin draws today, captured through its public API so that the Quetz dump
    /// taken after migration can be compared with it. Documentation~/GoldenMaster.md explains when and where to run it.
    /// </summary>
    internal static class OdinGoldenMasterDumper
    {
        private const string Tool = "odin";
        private const string HostTitle = "Quetz: Odin golden master";

        [MenuItem("Tools/Quetz/Golden Master/Dump Odin (Whole Project)")]
        private static void DumpProject()
        {
            Start(null, true, null, false);
        }

        [MenuItem("Tools/Quetz/Golden Master/Dump Odin (Selected Assets)")]
        private static void DumpSelection()
        {
            List<string> scope = new List<string>();
            foreach (string guid in Selection.assetGUIDs)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!string.IsNullOrEmpty(path))
                {
                    scope.Add(path);
                }
            }

            if (scope.Count == 0)
            {
                Debug.LogError("[Quetz] Select assets, prefabs, scenes or folders in the Project window first.");
                return;
            }

            scope.Sort(System.StringComparer.Ordinal);

            Start(scope, false, null, false);
        }

        /// <summary>
        /// <c>Unity -projectPath &lt;p&gt; -executeMethod PD.QuetzInspector.OdinBridge.OdinGoldenMasterDumper.RunFromCommandLine
        /// [-gmOut &lt;file&gt;] [-gmNoTypeDefaults] [-gmQuit]</c>. Needs an interactive editor, not -batchmode, because rects come from
        /// real repaints. Exit codes with -gmQuit: 0 written, 1 failed or cancelled, 2 could not start.
        /// </summary>
        public static void RunFromCommandLine()
        {
            bool quit = GoldenMasterEnvironment.HasCommandLineFlag("-gmQuit");
            if (Application.isBatchMode)
            {
                Debug.LogError("[Quetz] The golden master needs an interactive editor; run Unity without -batchmode.");
                ExitIf(quit, 2);
                return;
            }

            bool includeTypeDefaults = !GoldenMasterEnvironment.HasCommandLineFlag("-gmNoTypeDefaults");
            Start(null, includeTypeDefaults, GoldenMasterEnvironment.GetCommandLineValue("-gmOut"), quit);
        }

        private static void Start(IReadOnlyList<string> scope, bool includeTypeDefaults, string outputPath, bool quitWhenDone)
        {
            if (!GoldenMasterEnvironment.CanStartDump())
            {
                ExitIf(quitWhenDone, 2);
                return;
            }

            GoldenMasterHeader header = GoldenMasterEnvironment.CreateHeader(Tool, OdinFeatures.Version, scope == null ? "project" : string.Join(";", scope));
            string path = string.IsNullOrEmpty(outputPath)
                ? GoldenMasterEnvironment.DefaultOutputPath(header, scope == null ? string.Empty : "-selection")
                : GoldenMasterEnvironment.ResolveOutputPath(outputPath);
            GoldenMasterWriter writer = GoldenMasterWriter.Open(path);
            if (writer == null)
            {
                ExitIf(quitWhenDone, 2);
                return;
            }

            OdinDumpJob job = new OdinDumpJob(header, writer, scope, includeTypeDefaults);
            bool started = GoldenMasterHost.Run(HostTitle, job.Run(), succeeded => ExitIf(quitWhenDone, succeeded ? 0 : 1));
            if (!started)
            {
                writer.Dispose();
                ExitIf(quitWhenDone, 2);
            }
        }

        private static Action<int> migrationCompleted;

        /// <summary>A whole-project dump for the migration; <paramref name="completed"/> gets the exit code the command line would give (0 written).</summary>
        internal static void StartForMigration(string outputPath, Action<int> completed)
        {
            migrationCompleted = completed;
            Start(null, true, outputPath, false);
        }

        private static void ExitIf(bool quit, int code)
        {
            Action<int> completed = migrationCompleted;
            migrationCompleted = null;
            completed?.Invoke(code);
            if (quit)
            {
                EditorApplication.Exit(code);
            }
        }
    }
}