using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using PD.QuetzInspector.Migration.Context;
using PD.QuetzInspector.Migration.Reports;
using PD.QuetzInspector.Migration.State;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Player;
using UnityEditor.Compilation;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace PD.QuetzInspector.Migration.Transfer
{
    /// <summary>
    /// Compiles the player scripts for Android with PlayerBuildInterface.CompilePlayerScripts into
    /// Library/QuetzInspector/Migration/player-scripts/, the script-level stand-in for an Android build: no Gradle, no IL2CPP, no
    /// signing. Compiler errors and warnings are collected from the compilation pipeline and from the log, since the call itself
    /// only returns the assemblies it built, and each one is listed as a finding with its file, line and CS code.
    /// </summary>
    internal static class PlayerScriptsCheck
    {
        public const string StepName = "player-scripts";
        public const string TargetName = "Android";
        public const string PassedStatus = "passed";
        public const string FailedStatus = "failed";
        public const string UnavailableStatus = "unavailable";

        private static readonly object SyncRoot = new object();
        private static readonly List<CompilerMessageRecord> Collected = new List<CompilerMessageRecord>();
        private static readonly List<CompilerMessageRecord> CollectedWarnings = new List<CompilerMessageRecord>();
        private static readonly HashSet<string> Seen = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>True while the player scripts compile, so the compile gate ignores the compilation events it raises.</summary>
        public static bool IsRunning { get; private set; }

        public static PlayerScriptsReport Run(string projectRoot)
        {
            PlayerScriptsReport report = new PlayerScriptsReport
            {
                project = Path.GetFileName(MigrationPaths.Normalize(projectRoot).TrimEnd('/')),
                unity = Application.unityVersion,
                target = TargetName,
                outputFolder = MigrationPaths.PlayerScriptsFolder + "/" + TargetName.ToLowerInvariant(),
                generatedUtc = MigrationClock.Iso(DateTime.UtcNow)
            };

            GitRepository git = new GitRepository(projectRoot);
            git.TryGetHead(out string head, out string _);
            git.TryGetBranch(out string branch, out bool _, out string _);
            report.head = head ?? string.Empty;
            report.branch = branch ?? string.Empty;
            report.defines.AddRange(ReadDefines());
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
            {
                report.status = UnavailableStatus;
                report.findings.Add(MigrationFinding.Error(MigrationFindingCodes.PlayerScriptsError, MigrationCategories.PlayerScripts,
                    "Android Build Support is not installed for this editor, so the Android player scripts cannot be compiled."));
                report.errors = 1;
                return report;
            }

            string output = MigrationPaths.ToAbsolute(projectRoot, report.outputFolder);
            try
            {
                if (Directory.Exists(output))
                {
                    Directory.Delete(output, true);
                }

                Directory.CreateDirectory(output);
            }
            catch (Exception exception) when (TransferFiles.IsFileError(exception))
            {
                report.status = FailedStatus;
                report.findings.Add(MigrationFinding.Error(MigrationFindingCodes.PlayerScriptsError, MigrationCategories.PlayerScripts,
                    $"The output folder {report.outputFolder} cannot be prepared: {exception.Message}"));
                report.errors = 1;
                return report;
            }

            Compile(output, report);
            return report;
        }

        private static void Compile(string output, PlayerScriptsReport report)
        {
            lock (SyncRoot)
            {
                Collected.Clear();
                CollectedWarnings.Clear();
                Seen.Clear();
            }

            ScriptCompilationSettings settings = new ScriptCompilationSettings
            {
                target = BuildTarget.Android,
                group = BuildTargetGroup.Android,
                options = ScriptCompilationOptions.None
            };

            Stopwatch clock = Stopwatch.StartNew();
            ScriptCompilationResult result = default;
            string failure = null;
            IsRunning = true;
            CompilationPipeline.assemblyCompilationFinished += OnAssemblyCompiled;
            Application.logMessageReceivedThreaded += OnLogMessage;
            try
            {
                result = PlayerBuildInterface.CompilePlayerScripts(settings, output);
            }
            catch (Exception exception)
            {
                // The Unity API boundary: whatever the build pipeline throws becomes the check's error, not the caller's.
                failure = $"{exception.GetType().Name}: {exception.Message}";
            }
            finally
            {
                Application.logMessageReceivedThreaded -= OnLogMessage;
                CompilationPipeline.assemblyCompilationFinished -= OnAssemblyCompiled;
                IsRunning = false;
            }

            report.durationMilliseconds = clock.ElapsedMilliseconds;
            if (result.assemblies != null)
            {
                foreach (string assembly in result.assemblies)
                {
                    report.assemblies.Add(assembly);
                }

                report.assemblies.Sort(StringComparer.Ordinal);
            }

            List<CompilerMessageRecord> errors;
            List<CompilerMessageRecord> warnings;
            lock (SyncRoot)
            {
                errors = new List<CompilerMessageRecord>(Collected);
                warnings = new List<CompilerMessageRecord>(CollectedWarnings);
            }

            string projectRoot = MigrationContextCapture.ProjectRoot;
            foreach (CompilerMessageRecord error in errors)
            {
                report.findings.Add(CompileMessages.ToFinding(projectRoot, error, null, MigrationFindingCodes.PlayerScriptsError, MigrationCategories.PlayerScripts));
            }

            if (failure != null)
            {
                report.findings.Add(MigrationFinding.Error(MigrationFindingCodes.PlayerScriptsError, MigrationCategories.PlayerScripts,
                    $"CompilePlayerScripts failed: {failure}"));
            }

            if (report.assemblies.Count == 0 && report.findings.Count == 0)
            {
                report.findings.Add(MigrationFinding.Error(MigrationFindingCodes.PlayerScriptsError, MigrationCategories.PlayerScripts,
                    "CompilePlayerScripts built no assembly and reported no error; the editor log has the details."));
            }

            // Every warning is listed, not only counted, so the report shows where it comes from.
            foreach (CompilerMessageRecord warning in warnings)
            {
                report.findings.Add(CompileMessages.ToWarningFinding(projectRoot, warning, MigrationFindingCodes.PlayerScriptsWarning, MigrationCategories.PlayerScripts));
            }

            FindingCounts.Count(report.findings, out report.errors, out report.warnings, out int _);
            report.status = report.errors == 0 ? PassedStatus : FailedStatus;
        }

        private static void OnAssemblyCompiled(string assemblyPath, CompilerMessage[] messages)
        {
            if (messages == null)
            {
                return;
            }

            lock (SyncRoot)
            {
                foreach (CompilerMessageRecord error in CompileMessages.Errors(assemblyPath, messages))
                {
                    Add(error, true);
                }

                foreach (CompilerMessageRecord warning in CompileMessages.Warnings(assemblyPath, messages))
                {
                    Add(warning, false);
                }
            }
        }

        private static void OnLogMessage(string condition, string stackTrace, LogType type)
        {
            if ((type != LogType.Error && type != LogType.Warning) || !CompileMessages.TryParseLogLine(condition, out CompilerMessageRecord record, out bool isError))
            {
                return;
            }

            lock (SyncRoot)
            {
                Add(record, isError);
            }
        }

        // Callers hold the lock. The same message may arrive from the pipeline and from the log.
        private static void Add(CompilerMessageRecord message, bool isError)
        {
            if (Seen.Add((isError ? "error|" : "warning|") + CompileMessages.Key(message)))
            {
                (isError ? Collected : CollectedWarnings).Add(message);
            }
        }

        private static List<string> ReadDefines()
        {
            List<string> defines = new List<string>();
            string symbols = PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.Android);
            foreach (string define in symbols.Split(';'))
            {
                if (define.Trim().Length > 0)
                {
                    defines.Add(define.Trim());
                }
            }

            return defines;
        }
    }
}