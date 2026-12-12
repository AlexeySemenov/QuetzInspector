using System;
using System.Collections.Generic;
using System.Globalization;
using PD.QuetzInspector.Editor.Activation;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>
    /// Entry points of the Quetz golden master: what Quetz draws, in the same records as the Odin dump, so the two can be compared.
    /// Documentation~/GoldenMaster.md explains when and where to run it.
    /// </summary>
    internal static class QuetzGoldenMasterDumper
    {
        private const string Tool = "quetz";
        private const string HostTitle = "Quetz: golden master";

        [MenuItem("Tools/Quetz/Golden Master/Dump Quetz (Whole Project)")]
        private static void DumpProject()
        {
            Start(null, true, null, false);
        }

        [MenuItem("Tools/Quetz/Golden Master/Dump Quetz (Selected Assets)")]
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

            scope.Sort(StringComparer.Ordinal);
            Start(scope, false, null, false);
        }

        /// <summary>
        /// <c>Unity -projectPath &lt;p&gt; -executeMethod PD.QuetzInspector.Editor.Diagnostics.QuetzGoldenMasterDumper.RunFromCommandLine
        /// [-gmOut &lt;file&gt;] [-gmNoTypeDefaults] [-gmScope "&lt;asset path or folder&gt;;&lt;...&gt;"] [-gmPage &lt;n&gt;] [-gmQuit]</c>. Needs an
        /// interactive editor, not -batchmode, because rects come from real repaints. -gmPage draws every paged list on page n (1-based, clamped
        /// to each list's pages) instead of page 1. Exit codes with -gmQuit: 0 written, 1 failed or cancelled, 2 could not start.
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
            string page = GoldenMasterEnvironment.GetCommandLineValue("-gmPage");
            QuetzDrawPass.ListPage = int.TryParse(page, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) && number > 1 ? number - 1 : 0;
            Start(ParseScope(GoldenMasterEnvironment.GetCommandLineValue("-gmScope")), includeTypeDefaults, GoldenMasterEnvironment.GetCommandLineValue("-gmOut"), quit);
        }

        private static IReadOnlyList<string> ParseScope(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return null;
            }

            List<string> scope = new List<string>();
            foreach (string part in value.Split(';'))
            {
                string path = part.Trim().Replace('\\', '/').TrimEnd('/');
                if (path.Length > 0)
                {
                    scope.Add(path);
                }
            }

            scope.Sort(StringComparer.Ordinal);
            return scope.Count > 0 ? scope : null;
        }

        private static void Start(IReadOnlyList<string> scope, bool includeTypeDefaults, string outputPath, bool quitWhenDone)
        {
            if (!GoldenMasterEnvironment.CanStartDump())
            {
                ExitIf(quitWhenDone, 2);
                return;
            }

            GoldenMasterHeader header = GoldenMasterEnvironment.CreateHeader(Tool, QuetzFeatures.Version, scope == null ? "project" : string.Join(";", scope));
            string path = string.IsNullOrEmpty(outputPath)
                ? GoldenMasterEnvironment.DefaultOutputPath(header, scope == null ? string.Empty : "-selection")
                : GoldenMasterEnvironment.ResolveOutputPath(outputPath);
            GoldenMasterWriter writer = GoldenMasterWriter.Open(path);
            if (writer == null)
            {
                ExitIf(quitWhenDone, 2);
                return;
            }

            QuetzDumpJob job = new QuetzDumpJob(header, writer, scope, includeTypeDefaults);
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