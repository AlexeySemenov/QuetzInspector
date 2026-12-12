using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>
    /// Starts a baseline run for a tool from a menu or the command line, with the same checks, header and output names the
    /// golden master uses. Documentation~/Baseline.md explains the modes.
    /// </summary>
    internal static class BaselineLauncher
    {
        public const string OutputFolder = "Library/QuetzInspector/Baseline";
        public const string GalleryFolder = "Library/QuetzInspector/Gallery";
        private const string HostTitle = "Quetz: inspector baseline";

        /// <summary>
        /// <c>Unity -projectPath &lt;p&gt; -executeMethod &lt;tool entry&gt; -qbMode reference|sweep|gallery|reloads [-qbTargets "a;b"]
        /// [-qbTyping &lt;asset path&gt;] [-qbIdle &lt;seconds&gt;] [-qbReloads n] [-qbGalleryLimit n] [-qbOut &lt;path&gt;] [-qbQuit]</c>. Needs an
        /// interactive editor, not -batchmode. A reference run measures the typing target after the named targets; a reference or sweep run
        /// waits the idle seconds, drawing nothing, before its first target (<paramref name="defaultIdleSeconds"/> without -qbIdle).
        /// Exit codes with -qbQuit: 0 written, 1 failed or cancelled, 2 could not start.
        /// </summary>
        public static void RunFromCommandLine(BaselineTool tool, float defaultIdleSeconds = 0f)
        {
            bool quit = GoldenMasterEnvironment.HasCommandLineFlag("-qbQuit");
            if (Application.isBatchMode)
            {
                Debug.LogError("[Quetz] The baseline needs an interactive editor; run Unity without -batchmode.");
                ExitIf(quit, 2);
                return;
            }

            BaselineOptions options = new BaselineOptions
            {
                Mode = GoldenMasterEnvironment.GetCommandLineValue("-qbMode") ?? BaselineOptions.Reference,
                Scope = SplitPaths(GoldenMasterEnvironment.GetCommandLineValue("-qbTargets"))
            };

            options.ReloadCount = ReadCount("-qbReloads", options.ReloadCount);
            options.GalleryLimit = ReadCount("-qbGalleryLimit", options.GalleryLimit);
            options.IdleSeconds = ReadSeconds("-qbIdle", defaultIdleSeconds);
            List<string> typing = SplitPaths(GoldenMasterEnvironment.GetCommandLineValue("-qbTyping"));
            options.TypingTarget = typing != null ? typing[0] : null;
            Start(tool, options, GoldenMasterEnvironment.GetCommandLineValue("-qbOut"), quit);
        }

        public static void Start(BaselineTool tool, BaselineOptions options, string outputPath, bool quitWhenDone)
        {
            if (!IsKnownMode(options.Mode))
            {
                Debug.LogError($"[Quetz] Unknown baseline mode '{options.Mode}'; use reference, sweep, gallery or reloads.");
                ExitIf(quitWhenDone, 2);
                return;
            }

            if (options.Mode == BaselineOptions.Reference && !string.IsNullOrEmpty(options.TypingTarget))
            {
                // The typing target is measured last, so it never takes the first target's fresh domain.
                List<string> named = options.Scope != null ? new List<string>(options.Scope) : new List<string>();
                if (!named.Contains(options.TypingTarget))
                {
                    named.Add(options.TypingTarget);
                }

                options.Scope = named;
            }

            if (options.Mode == BaselineOptions.Reference && (options.Scope == null || options.Scope.Count == 0))
            {
                Debug.LogError("[Quetz] A reference baseline needs targets: select assets, or pass -qbTargets \"Assets/a.asset;Assets/b.prefab\".");
                ExitIf(quitWhenDone, 2);
                return;
            }

            if (!GoldenMasterEnvironment.CanStartDump())
            {
                ExitIf(quitWhenDone, 2);
                return;
            }

            string scope = options.Scope == null ? "project" : string.Join(";", options.Scope);
            GoldenMasterHeader header = GoldenMasterEnvironment.CreateHeader(tool.Name, tool.Version, scope);
            BaselineReport report = CreateReport(header, options);
            bool gallery = options.Mode == BaselineOptions.Gallery;
            string stem = GoldenMasterEnvironment.OutputStem(header);
            string path = string.IsNullOrEmpty(outputPath)
                ? GoldenMasterEnvironment.UniqueOutputPath(gallery ? GalleryFolder : OutputFolder, gallery ? stem : $"{stem}-{options.Mode}", gallery ? string.Empty : ".json")
                : GoldenMasterEnvironment.ResolveOutputPath(outputPath);
            if (options.Mode == BaselineOptions.Reloads)
            {
                if (!BaselineReloads.Start(report, path, options.ReloadCount, quitWhenDone))
                {
                    ExitIf(quitWhenDone, 2);
                }

                return;
            }

            BaselineJob job = new BaselineJob(tool, report, options, path);
            if (!GoldenMasterHost.Run(HostTitle, job.Run(), succeeded => ExitIf(quitWhenDone, succeeded && job.Written ? 0 : 1)))
            {
                ExitIf(quitWhenDone, 2);
            }
        }

        /// <summary>The asset paths selected in the Project window, sorted, or null when nothing is selected.</summary>
        public static List<string> SelectedPaths()
        {
            List<string> paths = new List<string>();
            foreach (string guid in Selection.assetGUIDs)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!string.IsNullOrEmpty(path))
                {
                    paths.Add(path);
                }
            }

            paths.Sort(StringComparer.Ordinal);
            return paths.Count > 0 ? paths : null;
        }

        private static BaselineReport CreateReport(GoldenMasterHeader header, BaselineOptions options)
        {
            BaselineReport report = new BaselineReport
            {
                tool = header.tool,
                toolVersion = header.toolVersion,
                mode = options.Mode,
                project = header.project,
                branch = header.branch,
                commit = header.commit,
                workingTreeDirty = header.workingTreeDirty,
                unity = header.unity,
                inspectorWidth = header.inspectorWidth,
                scope = header.scope,
                generatedUtc = header.generatedUtc
            };

            options.Describe(report.parameters);
            BaselineMachine machine = report.machine;
            machine.cpu = SystemInfo.processorType;
            machine.cores = SystemInfo.processorCount;
            machine.memoryMb = SystemInfo.systemMemorySize;
            machine.gpu = SystemInfo.graphicsDeviceName;
            machine.os = SystemInfo.operatingSystem;
            machine.battery = SystemInfo.batteryStatus.ToString();
            machine.codeOptimization = CompilationPipeline.codeOptimization.ToString();
            machine.debuggerAttached = Debugger.IsAttached;
            machine.pixelsPerPoint = EditorGUIUtility.pixelsPerPoint;
            machine.stopwatchFrequency = Stopwatch.Frequency;
            machine.allocationCounter = "not used";
            return report;
        }

        private static bool IsKnownMode(string mode)
        {
            return mode == BaselineOptions.Reference || mode == BaselineOptions.Sweep || mode == BaselineOptions.Gallery || mode == BaselineOptions.Reloads;
        }

        private static List<string> SplitPaths(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return null;
            }

            List<string> paths = new List<string>();
            foreach (string part in value.Split(';'))
            {
                string path = part.Trim().Replace('\\', '/');
                if (path.Length > 0 && !paths.Contains(path))
                {
                    paths.Add(path);
                }
            }

            // The order is kept: a reference run measures its first target in a fresh domain.
            return paths.Count > 0 ? paths : null;
        }

        private static int ReadCount(string name, int fallback)
        {
            string value = GoldenMasterEnvironment.GetCommandLineValue(name);
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) && parsed > 0 ? parsed : fallback;
        }

        private static float ReadSeconds(string name, float fallback)
        {
            string value = GoldenMasterEnvironment.GetCommandLineValue(name);
            return float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) && parsed >= 0f && !float.IsInfinity(parsed)
                ? parsed
                : fallback;
        }

        private static void ExitIf(bool quit, int code)
        {
            if (quit)
            {
                EditorApplication.Exit(code);
            }
        }
    }
}