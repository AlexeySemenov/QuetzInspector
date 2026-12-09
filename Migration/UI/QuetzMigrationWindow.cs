using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using PD.QuetzInspector.Editor.Diagnostics;
using PD.QuetzInspector.Migration.Analysis;
using PD.QuetzInspector.Migration.Context;
using PD.QuetzInspector.Migration.Reports;
using PD.QuetzInspector.Migration.State;
using PD.QuetzInspector.Migration.Transfer;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Migration.UI
{
    /// <summary>
    /// The migration wizard: a header line, the seven steps with a status colour each (Analyze and Code transfer active in this
    /// phase), the Android player-scripts check, and the findings of the selected step. Every step runs from a delayed call, outside
    /// OnGUI, because a transfer imports and compiles synchronously. The colours come from state.json, so they survive domain
    /// reloads and restarts; the window is disabled during play mode, compilation, a golden-master dump or a baseline.
    /// </summary>
    internal sealed class QuetzMigrationWindow : EditorWindow
    {
        private const string MenuPath = "Tools/Quetz/Migrate from Odin";
        private const string DataNote = "Odin still draws these types and no longer sees the Quetz attributes; this branch is for compiling and builds, not for editing data.";
        private const double FocusRefreshSeconds = 5d;
        private const int AnalyzeTab = 0;
        private const int CodeTab = 1;
        private const int PlayerScriptsTab = 2;
        private const int MaxDialogLines = 12;

        private static readonly string[] Tabs = { "Analyze", "Code transfer", "Player scripts" };

        private static readonly string[] StepTitles =
        {
            "1 Analyze", "2 Snapshot before", "3 Code transfer", "4 Remove Odin", "5 Asset references", "6 Verify after", "7 Trace cleanup"
        };

        private static readonly Color Grey = new Color(0.5f, 0.5f, 0.5f);
        private static readonly Color Yellow = new Color(0.95f, 0.75f, 0.2f);
        private static readonly Color Green = new Color(0.3f, 0.75f, 0.35f);
        private static readonly Color Red = new Color(0.85f, 0.3f, 0.3f);

        // Static, so a step scheduled from one window instance stays known if the window is closed and opened again.
        private static string runningStep;
        private static AnalysisResult cachedAnalysis;
        private static string cachedAnalysisPath;
        private static PlayerScriptsReport cachedPlayerScripts;
        private static string cachedPlayerScriptsPath;
        private static StepOutcome lastRefusal;

        private readonly FindingsView findingsView = new FindingsView();
        private readonly List<MigrationFinding> stateProblems = new List<MigrationFinding>();

        [SerializeField] private int selectedTab;

        private MigrationContext context;
        private MigrationState state = new MigrationState();
        private double lastRefresh;
        private string lastBusy;
        private string lastPhase;

        // The files of a verified transfer that are not committed yet, read again when the record, git status or a refresh changes.
        private List<string> uncommittedFiles = new List<string>();
        private string uncommittedKey;

        [MenuItem(MenuPath)]
        private static void Open()
        {
            QuetzMigrationWindow window = GetWindow<QuetzMigrationWindow>();
            window.titleContent = new GUIContent("Quetz Migration");
            window.minSize = new Vector2(640f, 420f);
            window.Show();
        }

        private void OnEnable()
        {
            titleContent = new GUIContent("Quetz Migration");
            MigrationStateStore.Changed += OnStateChanged;
            Refresh(true);
        }

        private void OnDisable()
        {
            MigrationStateStore.Changed -= OnStateChanged;
        }

        private void OnFocus()
        {
            if (runningStep == null && EditorApplication.timeSinceStartup - lastRefresh > FocusRefreshSeconds)
            {
                Refresh(true);
            }
        }

        private void OnInspectorUpdate()
        {
            string busy = BusyReason();
            if (!string.Equals(busy, lastBusy, StringComparison.Ordinal) || !string.Equals(state.code.phase, lastPhase, StringComparison.Ordinal))
            {
                lastBusy = busy;
                lastPhase = state.code.phase;
                Repaint();
            }
        }

        private void OnStateChanged(MigrationState saved)
        {
            state = saved;
            Repaint();
        }

        private void Refresh(bool readGit)
        {
            string root = MigrationContextCapture.ProjectRoot;
            stateProblems.Clear();
            MigrationStateStore.TryLoad(root, out state, stateProblems);
            if (readGit || context == null)
            {
                context = MigrationContextCapture.Capture();
            }

            uncommittedKey = null;
            lastRefresh = EditorApplication.timeSinceStartup;
            Repaint();
        }

        private void OnGUI()
        {
            string root = MigrationContextCapture.ProjectRoot;
            DrawHeader();
            foreach (MigrationFinding problem in stateProblems)
            {
                EditorGUILayout.HelpBox(problem.message, MessageType.Error);
            }

            string busy = BusyReason();
            if (busy != null)
            {
                EditorGUILayout.HelpBox(busy, MessageType.Info);
            }

            using (new EditorGUI.DisabledScope(busy != null))
            {
                DrawAnalyzeRow(root);
                DrawPhase5Row(1);
                DrawCodeRow(root);
                for (int i = 3; i < StepTitles.Length; i++)
                {
                    DrawPhase5Row(i);
                }

                EditorGUILayout.Space(4f);
                DrawPlayerScriptsRow(root);
            }

            if (state.code.phase == CodeTransferPhases.Verified)
            {
                EditorGUILayout.HelpBox(DataNote, MessageType.Warning);
            }

            EditorGUILayout.Space(6f);
            selectedTab = GUILayout.Toolbar(selectedTab, Tabs);
            DrawFindings(root);
        }

        private void DrawHeader()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label(DescribeHeader(), EditorStyles.miniLabel);
            GUILayout.FlexibleSpace();
            using (new EditorGUI.DisabledScope(runningStep != null))
            {
                if (GUILayout.Button("Refresh", EditorStyles.toolbarButton, GUILayout.Width(60f)))
                {
                    Refresh(true);
                }
            }

            EditorGUILayout.EndHorizontal();
        }

        private string DescribeHeader()
        {
            if (context == null)
            {
                return string.Empty;
            }

            GitSnapshot git = context.Git ?? new GitSnapshot();
            string branch = !git.IsRepository ? "no git" : git.IsDetachedHead ? "detached HEAD" : git.Branch;
            string source = string.IsNullOrEmpty(context.PackageSource) ? string.Empty : $" ({context.PackageSource})";
            string odin = context.SirenixAssemblies.Count > 0 ? "Odin present" : "Odin absent";
            string quetz = $"Quetz {context.PackageVersion}{source}";
            return string.Join(" \u00b7 ", context.ProjectName, branch, Short(git.Head), $"Unity {context.UnityVersion}", quetz, odin);
        }

        private void DrawAnalyzeRow(string root)
        {
            AnalyzeRecord analyze = state.analyze;
            Color colour;
            string summary;
            if (runningStep == MigrationSteps.AnalyzeStep)
            {
                colour = Yellow;
                summary = "running...";
            }
            else if (string.IsNullOrEmpty(analyze.status))
            {
                colour = Grey;
                summary = "not run";
            }
            else if (analyze.status != AnalyzeStatuses.Passed)
            {
                colour = Red;
                summary = $"failed: {Plural(analyze.errors, "error")}, {Plural(analyze.warnings, "warning")}";
            }
            else if (!IsAnalyzeCurrent())
            {
                colour = Yellow;
                summary = $"passed, but HEAD or the working tree changed since; run it again ({Plural(analyze.filesPlanned, "file")} planned then)";
            }
            else
            {
                colour = Green;
                summary = $"passed: {Plural(analyze.warnings, "warning")}; {Plural(analyze.filesPlanned, "file")} and {Plural(analyze.editsPlanned, "edit")} planned";
            }

            BeginRow(StepTitles[0], colour, summary, true);
            if (GUILayout.Button("Run", GUILayout.Width(70f)))
            {
                selectedTab = AnalyzeTab;
                Schedule(MigrationSteps.AnalyzeStep, RunAnalyze);
            }

            DrawOpenReport(root, analyze.reportPath);
            EndRow();
        }

        private void DrawCodeRow(string root)
        {
            CodeTransferRecord code = state.code;
            List<string> uncommitted = UncommittedFiles(root);
            if (uncommitted.Count > 0 && state.analyze.filesPlanned > 0)
            {
                EditorGUILayout.HelpBox($"The code transfer {code.runId} is verified but not committed ({Plural(uncommitted.Count, "file")} still hold the bytes " +
                                        "it wrote). Commit it, or roll it back, before a new transfer: a new one would replace its record, and with it the " +
                                        "only way this window can roll it back.", MessageType.Info);
            }

            BeginRow(StepTitles[2], ColourOf(code.phase), DescribeCode(code), true);
            using (new EditorGUI.DisabledScope(!CanTransfer(root)))
            {
                if (GUILayout.Button("Transfer code...", GUILayout.Width(110f)))
                {
                    selectedTab = CodeTab;
                    ConfirmTransfer();
                }
            }

            using (new EditorGUI.DisabledScope(!Rollback.CanRollBack(code.phase)))
            {
                if (GUILayout.Button("Roll back...", GUILayout.Width(90f)))
                {
                    selectedTab = CodeTab;
                    ConfirmRollback(root);
                }
            }

            if (code.phase == CodeTransferPhases.Unknown || (CodeTransferPhases.IsPending(code.phase) && !CompileGate.IsPolling))
            {
                if (GUILayout.Button("Check again", GUILayout.Width(90f)))
                {
                    lastRefusal = null;
                    CompileGate.CheckAgain();
                }
            }

            DrawOpenReport(root, code.reportPath);
            EndRow();
        }

        private void DrawPlayerScriptsRow(string root)
        {
            PlayerScriptsRecord record = state.playerScripts;
            Color colour;
            string summary;
            if (runningStep == PlayerScriptsCheck.StepName)
            {
                colour = Yellow;
                summary = "compiling...";
            }
            else if (string.IsNullOrEmpty(record.status))
            {
                colour = Grey;
                summary = "not run";
            }
            else if (!IsPlayerScriptsCurrent(record))
            {
                // A result that compiled other code than the project holds now says nothing about it, whatever it found.
                colour = Yellow;
                summary = $"{record.status} then: {Plural(record.errors, "error")} ({record.utc}); HEAD, the working tree or the code transfer changed since, so " +
                          "run it again";
            }
            else
            {
                colour = record.status == PlayerScriptsCheck.PassedStatus ? Green : Red;
                summary = $"{record.status}: {Plural(record.errors, "error")} ({record.utc})";
            }

            BeginRow($"{PlayerScriptsCheck.TargetName} player scripts", colour, summary, true);
            using (new EditorGUI.DisabledScope(CodeTransferPhases.IsPending(state.code.phase)))
            {
                if (GUILayout.Button($"Check {PlayerScriptsCheck.TargetName} player scripts", GUILayout.Width(200f)))
                {
                    selectedTab = PlayerScriptsTab;
                    Schedule(PlayerScriptsCheck.StepName, RunPlayerScripts);
                }
            }

            DrawOpenReport(root, record.reportPath);
            EndRow();
        }

        private void DrawPhase5Row(int index)
        {
            using (new EditorGUI.DisabledScope(true))
            {
                BeginRow(StepTitles[index], Grey, "Phase 5", false);
                EndRow();
            }
        }

        private static void BeginRow(string title, Color colour, string summary, bool active)
        {
            EditorGUILayout.BeginHorizontal(GUILayout.Height(22f));
            GUILayout.Space(4f);
            Rect square = GUILayoutUtility.GetRect(12f, 12f, GUILayout.Width(12f), GUILayout.Height(12f));
            square.y += 4f;
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(square, active ? colour : Grey * 0.8f);
            }

            GUILayout.Space(4f);
            GUILayout.Label(title, active ? EditorStyles.boldLabel : EditorStyles.label, GUILayout.Width(150f));
            GUILayout.Label(new GUIContent(summary, summary), EditorStyles.label, GUILayout.MinWidth(80f));
            GUILayout.FlexibleSpace();
        }

        private static void EndRow()
        {
            EditorGUILayout.EndHorizontal();
        }

        private static void DrawOpenReport(string root, string jsonPath)
        {
            string markdown = MigrationReportWriter.MarkdownOf(jsonPath);
            string target = ExistingPath(root, markdown) ?? ExistingPath(root, jsonPath);
            using (new EditorGUI.DisabledScope(target == null))
            {
                if (GUILayout.Button("Open report", GUILayout.Width(90f)) && target != null)
                {
                    EditorUtility.OpenWithDefaultApp(target);
                }
            }
        }

        private void DrawFindings(string root)
        {
            IReadOnlyList<MigrationFinding> findings;
            switch (selectedTab)
            {
                case AnalyzeTab:
                    findings = LoadAnalysis(root)?.findings;
                    break;
                case CodeTab:
                    findings = CodeFindings(root);
                    break;
                default:
                    findings = LoadPlayerScripts(root)?.findings;
                    break;
            }

            float listTop = GUILayoutUtility.GetLastRect().yMax;
            findingsView.Draw(findings ?? Array.Empty<MigrationFinding>(), root, Mathf.Max(100f, position.height - listTop));
        }

        private IReadOnlyList<MigrationFinding> CodeFindings(string root)
        {
            if (lastRefusal != null)
            {
                EditorGUILayout.HelpBox(lastRefusal.Summary, MessageType.Error);
                return lastRefusal.Findings;
            }

            CodeTransferRecord code = state.code;
            if (code.compileMessages.Count == 0 || !CodeTransferPhases.IsPending(code.phase))
            {
                return code.findings;
            }

            // Errors of a compilation the gate has not settled yet, shown as they arrive.
            List<MigrationFinding> findings = new List<MigrationFinding>(code.findings);
            HashSet<string> written = CompileMessages.PathsOf(code.files);
            foreach (CompilerMessageRecord message in code.compileMessages)
            {
                findings.Add(CompileMessages.ToFinding(root, message, written, MigrationFindingCodes.CompileFailed, MigrationCategories.Compile));
            }

            return findings;
        }

        private AnalysisResult LoadAnalysis(string root)
        {
            string path = state.analyze.reportPath;
            if (string.IsNullOrEmpty(path))
            {
                // The run that just finished could not write its report; its result, with the reason, is still in memory.
                return cachedAnalysisPath == null ? cachedAnalysis : null;
            }

            if (cachedAnalysis == null || !string.Equals(cachedAnalysisPath, path, StringComparison.Ordinal))
            {
                cachedAnalysisPath = path;
                cachedAnalysis = MigrationReportWriter.TryLoad(root, path, out AnalysisResult loaded) ? loaded : null;
            }

            return cachedAnalysis;
        }

        private PlayerScriptsReport LoadPlayerScripts(string root)
        {
            string path = state.playerScripts.reportPath;
            if (string.IsNullOrEmpty(path))
            {
                return cachedPlayerScriptsPath == null ? cachedPlayerScripts : null;
            }

            if (cachedPlayerScripts == null || !string.Equals(cachedPlayerScriptsPath, path, StringComparison.Ordinal))
            {
                cachedPlayerScriptsPath = path;
                cachedPlayerScripts = MigrationReportWriter.TryLoad(root, path, out PlayerScriptsReport loaded) ? loaded : null;
            }

            return cachedPlayerScripts;
        }

        private bool IsAnalyzeCurrent()
        {
            GitSnapshot git = context?.Git;
            AnalyzeRecord analyze = state.analyze;
            return git != null && git.Status != null && string.Equals(git.Head, analyze.head, StringComparison.Ordinal) &&
                   string.Equals(git.Status.Hash, analyze.porcelainHash, StringComparison.Ordinal);
        }

        private bool IsPlayerScriptsCurrent(PlayerScriptsRecord record)
        {
            GitSnapshot git = context?.Git;
            if (git == null || !git.IsRepository || git.Status == null)
            {
                return true;
            }

            return record.IsCurrent(git.Head, git.Status.Hash, state.code);
        }

        private List<string> UncommittedFiles(string root)
        {
            GitStatus status = context?.Git?.Status;
            if (status == null || state.code.phase != CodeTransferPhases.Verified)
            {
                uncommittedFiles.Clear();
                uncommittedKey = null;
                return uncommittedFiles;
            }

            string key = $"{state.code.runId}|{status.Hash}";
            if (!string.Equals(key, uncommittedKey, StringComparison.Ordinal))
            {
                uncommittedKey = key;
                uncommittedFiles = UncommittedTransfer.Find(root, state.code, status);
            }

            return uncommittedFiles;
        }

        private bool CanTransfer(string root)
        {
            AnalyzeRecord analyze = state.analyze;
            return runningStep == null && analyze.status == AnalyzeStatuses.Passed && analyze.filesPlanned > 0 && IsAnalyzeCurrent() &&
                   !CodeTransferPhases.BlocksAnalyze(state.code.phase) && UncommittedFiles(root).Count == 0;
        }

        private void ConfirmTransfer()
        {
            AnalyzeRecord analyze = state.analyze;
            string message = $"Rewrite {Plural(analyze.filesPlanned, "file")} with {Plural(analyze.editsPlanned, "edit")}?\n\n" +
                             $"The original bytes are first backed up to {MigrationPaths.BackupFolder}/<UTC time>/ and read back. The files are then " +
                             "written in place and imported in one batch, Unity compiles once, and the compile gate decides the result. Roll back " +
                             "restores the originals.\n\n" +
                             $"Branch {analyze.branch} at {Short(analyze.head)}, plan {Short(analyze.planHash)}.";
            if (!EditorUtility.DisplayDialog("Transfer code", message, "Transfer", "Cancel"))
            {
                return;
            }

            string planHash = analyze.planHash;
            string head = analyze.head;
            string porcelain = analyze.porcelainHash;
            Schedule(CodeTransfer.StepName, () => Report(CodeTransfer.Run(CodeTransfer.WindowDriver, planHash, head, porcelain, null)));
        }

        private void ConfirmRollback(string root)
        {
            RollbackPlan plan = Rollback.Classify(root, state);
            if (!plan.CanRun)
            {
                // No confirmation overrides these: an unusable backup, or a transfer committed since, which git has to revert.
                MigrationFinding problem = plan.Findings.Find(finding => finding.IsError);
                EditorUtility.DisplayDialog("Roll back", $"{plan.Refusal}\n\n{problem?.message}", "OK");
                return;
            }

            string counts = $"{Plural(plan.Count(Rollback.RestoreAction), "file")} to restore, {plan.Count(Rollback.SkipAction)} already original";
            bool restoreConflicts = false;
            if (plan.NeedsConfirmation)
            {
                StringBuilder list = new StringBuilder();
                List<MigrationFinding> conflicts = plan.DescribeConfirmation();
                for (int i = 0; i < conflicts.Count && i < MaxDialogLines; i++)
                {
                    list.Append("\u2022 ").Append(string.IsNullOrEmpty(conflicts[i].path) ? string.Empty : conflicts[i].path + ": ").Append(conflicts[i].message).Append('\n');
                }

                if (conflicts.Count > MaxDialogLines)
                {
                    list.Append($"and {(conflicts.Count - MaxDialogLines).ToString(CultureInfo.InvariantCulture)} more\n");
                }

                string message = $"{counts}, and {Plural(plan.Count(Rollback.ConflictAction), "conflict")}:\n\n{list}\nRestore anyway writes the original bytes " +
                                 "over these files too and discards their changes. Files that no longer exist are never recreated.";
                if (!EditorUtility.DisplayDialog("Roll back: conflicts", message, "Restore anyway", "Cancel"))
                {
                    return;
                }

                restoreConflicts = true;
            }
            else if (plan.Count(Rollback.RestoreAction) == 0)
            {
                if (!EditorUtility.DisplayDialog("Roll back",
                        "Every file already holds its original bytes, so nothing is written. Check again that the scripts compile and that git status " +
                        "equals the status before the transfer?", "Check", "Cancel"))
                {
                    return;
                }
            }
            else if (!EditorUtility.DisplayDialog("Roll back",
                         $"{counts}. Restore the original bytes from {state.code.backupFolder}? Unity compiles once more, and the gate checks that git " +
                         "status equals the status before the transfer.", "Roll back", "Cancel"))
            {
                return;
            }

            Schedule(Rollback.StepName, () => Report(Rollback.Run(CodeTransfer.WindowDriver, restoreConflicts, null)));
        }

        private static void RunAnalyze()
        {
            StepOutcome outcome = MigrationSteps.Analyze(null);
            lastRefusal = null;
            cachedAnalysis = outcome.Analysis;
            cachedAnalysisPath = outcome.Report.Json;
            Report(outcome);
        }

        private static void RunPlayerScripts()
        {
            try
            {
                EditorUtility.DisplayProgressBar("Quetz migration", $"Compiling the player scripts for {PlayerScriptsCheck.TargetName}...", 0.5f);
                StepOutcome outcome = MigrationSteps.PlayerScripts(null);
                cachedPlayerScripts = outcome.PlayerScripts;
                cachedPlayerScriptsPath = outcome.Report.Json;
                Report(outcome);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        private static void Report(StepOutcome outcome)
        {
            bool isCodeStep = outcome.Step == CodeTransfer.StepName || outcome.Step == Rollback.StepName;
            if (isCodeStep)
            {
                lastRefusal = outcome.Verdict == StepVerdicts.Refused ? outcome : null;
            }

            string line = "[Quetz] " + outcome.Summary;
            switch (outcome.Verdict)
            {
                case StepVerdicts.Failed:
                case StepVerdicts.Refused:
                case StepVerdicts.Unavailable:
                    Debug.LogError(line);
                    break;
                default:
                    Debug.Log(line);
                    break;
            }
        }

        // Runs a step from a delayed call, outside any GUI pass; the transfer and the rollback import and compile synchronously.
        private static void Schedule(string step, Action action)
        {
            if (runningStep != null)
            {
                return;
            }

            runningStep = step;
            EditorApplication.delayCall += () =>
            {
                try
                {
                    action();
                }
                finally
                {
                    runningStep = null;
                    foreach (QuetzMigrationWindow window in Resources.FindObjectsOfTypeAll<QuetzMigrationWindow>())
                    {
                        window.Refresh(true);
                    }
                }
            };
        }

        private static string BusyReason()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return "The editor is in play mode; leave it to use the migration.";
            }

            if (EditorApplication.isCompiling)
            {
                return "The editor is compiling scripts.";
            }

            if (EditorApplication.isUpdating)
            {
                return "The editor is importing assets.";
            }

            if (GoldenMasterHost.IsRunning)
            {
                return "A golden-master dump is running.";
            }

            if (BaselineReloads.IsRunning)
            {
                return "An inspector baseline is running.";
            }

            return runningStep != null ? $"The {runningStep} step is running." : null;
        }

        private static string DescribeCode(CodeTransferRecord code)
        {
            int errors = 0;
            foreach (MigrationFinding finding in code.findings)
            {
                if (finding.IsError)
                {
                    errors++;
                }
            }

            switch (code.phase)
            {
                case CodeTransferPhases.None:
                    return runningStep == CodeTransfer.StepName ? "writing..." : "not run";
                case CodeTransferPhases.Writing:
                    return "writing...";
                case CodeTransferPhases.AwaitingCompile:
                    return code.compilationRequested ? "written; a compilation was requested, waiting for it" : "written; waiting for the compilation";
                case CodeTransferPhases.Compiling:
                    return "compiling...";
                case CodeTransferPhases.CompiledClean:
                    return "compiled clean; waiting for the domain reload";
                case CodeTransferPhases.Unknown:
                    return "unknown: no compilation came; check again or roll back";
                case CodeTransferPhases.Verified:
                    return $"verified: {Plural(code.files.Count, "file")} rewritten (run {code.runId})";
                case CodeTransferPhases.CompileFailed:
                    return $"failed to compile: {Plural(errors, "error")}; roll back";
                case CodeTransferPhases.Failed:
                    return $"failed: {Plural(errors, "error")}; roll back";
                case CodeTransferPhases.WriteFailedRestored:
                    return "the write failed; the originals were restored";
                case CodeTransferPhases.RollingBack:
                    return "rolling back...";
                case CodeTransferPhases.RollbackAwaitingCompile:
                case CodeTransferPhases.RollbackCompiling:
                    return "originals restored; waiting for the compilation";
                case CodeTransferPhases.RollbackFailed:
                    return $"rollback failed: {Plural(errors, "error")}";
                case CodeTransferPhases.RolledBack:
                    return $"rolled back (run {code.runId})";
                case CodeTransferPhases.RolledBackStatusDiffers:
                    return $"originals restored (run {code.runId}), but git status differs from before the transfer in files it never wrote; revert or " +
                           "commit them and roll back again to check";
                default:
                    return code.phase;
            }
        }

        private static Color ColourOf(string phase)
        {
            if (string.IsNullOrEmpty(phase))
            {
                return runningStep == CodeTransfer.StepName ? Yellow : Grey;
            }

            if (phase == CodeTransferPhases.Verified || phase == CodeTransferPhases.RolledBack)
            {
                return Green;
            }

            // Restored but not an empty diff: not a failure to roll back again, and not the verified rollback either.
            return CodeTransferPhases.IsPending(phase) || phase == CodeTransferPhases.RolledBackStatusDiffers ? Yellow : Red;
        }

        private static string ExistingPath(string root, string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            string absolute = Path.IsPathRooted(path) ? path : MigrationPaths.ToAbsolute(root, path);
            return File.Exists(absolute) ? absolute : null;
        }

        private static string Short(string hash)
        {
            return TransferFiles.Short(hash);
        }

        private static string Plural(int count, string noun)
        {
            string number = count.ToString(CultureInfo.InvariantCulture);
            return count == 1 ? $"{number} {noun}" : $"{number} {noun}s";
        }
    }
}