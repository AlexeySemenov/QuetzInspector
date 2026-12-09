using System;
using System.Collections.Generic;
using System.Globalization;
using PD.QuetzInspector.Editor.Utilities;
using PD.QuetzInspector.Migration.Context;
using PD.QuetzInspector.Migration.Reports;
using PD.QuetzInspector.Migration.State;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Migration.Transfer
{
    /// <summary>One file of a rollback: what the rollback would do with it and why.</summary>
    internal sealed class RollbackItem
    {
        public RollbackItem(TransferredFileRecord file, BackupEntry entry, string action, string currentHash, bool missing)
        {
            File = file;
            Entry = entry;
            Action = action;
            CurrentHash = currentHash;
            Missing = missing;
        }

        public TransferredFileRecord File { get; }

        public BackupEntry Entry { get; }

        /// <summary>restore, skip or conflict.</summary>
        public string Action { get; }

        public string CurrentHash { get; }

        /// <summary>The file no longer exists; a rollback never creates it.</summary>
        public bool Missing { get; }
    }

    /// <summary>
    /// What a rollback would do: a file that still holds its written bytes is restored, one that already holds its original bytes is
    /// skipped, and any other is a conflict that is restored only on explicit confirmation. A HEAD that moved since the transfer
    /// needs the same confirmation, unless the commits since then change transferred files: then the transfer is committed, and
    /// only git can undo it.
    /// </summary>
    internal sealed class RollbackPlan
    {
        public List<RollbackItem> Items { get; } = new List<RollbackItem>();

        /// <summary>Errors no confirmation overrides: an unusable backup, or a transfer committed since.</summary>
        public List<MigrationFinding> Findings { get; } = new List<MigrationFinding>();

        public BackupManifest Manifest { get; set; }

        public string CurrentHead { get; set; } = string.Empty;

        public bool HeadMoved { get; set; }

        /// <summary>The commits since the transfer change its files, or git cannot tell whether they do.</summary>
        public bool CommittedSince { get; set; }

        public bool CanRun => Manifest != null && !Findings.Exists(finding => finding.IsError);

        /// <summary>The one line a refusal of <see cref="CanRun"/> logs.</summary>
        public string Refusal => CommittedSince
            ? "Rollback refused: the transfer is committed since; revert the commit with git instead."
            : "Rollback refused: the backup cannot be used.";

        public bool NeedsConfirmation => Count(Rollback.ConflictAction) > 0 || HeadMoved;

        public int Count(string action)
        {
            int count = 0;
            foreach (RollbackItem item in Items)
            {
                if (item.Action == action)
                {
                    count++;
                }
            }

            return count;
        }

        /// <summary>One finding per conflict, and one for a HEAD that moved, for a refusal or a confirmation dialog.</summary>
        public List<MigrationFinding> DescribeConfirmation()
        {
            List<MigrationFinding> findings = new List<MigrationFinding>();
            foreach (RollbackItem item in Items)
            {
                if (item.Action != Rollback.ConflictAction)
                {
                    continue;
                }

                findings.Add(MigrationFinding.Error(MigrationFindingCodes.RollbackConflict, MigrationCategories.Rollback,
                    item.Missing
                        ? "The file no longer exists. A rollback never creates files; restore it with git."
                        : $"The file holds neither the transferred nor the original bytes (SHA-256 {TransferFiles.Short(item.CurrentHash)}); restoring it " +
                          "discards the changes made since the transfer.",
                    item.File.path));
            }

            if (HeadMoved)
            {
                findings.Add(MigrationFinding.Error(MigrationFindingCodes.RollbackConflict, MigrationCategories.Rollback,
                    $"HEAD moved since the transfer ({TransferFiles.Short(Manifest?.head)} then, {TransferFiles.Short(CurrentHead)} now); if the transfer was " +
                    "committed, revert it with git instead."));
            }

            return findings;
        }
    }

    /// <summary>
    /// Restores the original bytes of a code transfer from its backup, inside one StartAssetEditing/StopAssetEditing block, and
    /// arms the compile gate in its rollback phases. It is verified when the scripts compile clean and git status equals the status
    /// before the transfer; the backup folder is then renamed to &lt;runId&gt;.rolledback. When only git status differs, in files the
    /// transfer never wrote, the phase is rolledBackStatusDiffers, and rolling back again checks once more.
    /// </summary>
    internal static class Rollback
    {
        public const string StepName = "rollback";
        public const string RestoreAction = "restore";
        public const string SkipAction = "skip";
        public const string ConflictAction = "conflict";

        /// <summary>
        /// Phases a rollback may start from; a running compilation also blocks it. From rolledBackStatusDiffers it only checks
        /// again, since every file already holds its original bytes.
        /// </summary>
        public static bool CanRollBack(string phase)
        {
            switch (phase)
            {
                case CodeTransferPhases.AwaitingCompile:
                case CodeTransferPhases.CompiledClean:
                case CodeTransferPhases.Unknown:
                case CodeTransferPhases.Verified:
                case CodeTransferPhases.Failed:
                case CodeTransferPhases.CompileFailed:
                case CodeTransferPhases.RollbackFailed:
                case CodeTransferPhases.RolledBackStatusDiffers:
                    return true;
                default:
                    return false;
            }
        }

        public static RollbackPlan Classify(string projectRoot, MigrationState state)
        {
            RollbackPlan plan = new RollbackPlan();
            CodeTransferRecord record = state.code;
            if (!BackupStore.TryLoad(projectRoot, record.backupFolder, out BackupManifest manifest, plan.Findings))
            {
                return plan;
            }

            plan.Manifest = manifest;
            GitRepository git = new GitRepository(projectRoot);
            if (git.TryGetHead(out string head, out string _))
            {
                plan.CurrentHead = head;
                plan.HeadMoved = !string.IsNullOrEmpty(record.head) && !string.Equals(head, record.head, StringComparison.Ordinal);
            }

            if (plan.HeadMoved)
            {
                CheckCommittedSince(git, record, head, plan);
            }

            foreach (TransferredFileRecord file in record.files)
            {
                BackupEntry entry = manifest.Find(file.path);
                if (entry == null || entry.originalHash != file.originalHash)
                {
                    plan.Findings.Add(MigrationFinding.Error(MigrationFindingCodes.RollbackFailed, MigrationCategories.Rollback,
                        $"The backup {record.backupFolder} does not hold this file's original bytes.", file.path));
                    continue;
                }

                if (!TransferFiles.TryHash(projectRoot, file.path, out string current, out string _))
                {
                    plan.Items.Add(new RollbackItem(file, entry, ConflictAction, string.Empty, true));
                    continue;
                }

                string action = current == file.writtenHash ? RestoreAction : current == file.originalHash ? SkipAction : ConflictAction;
                plan.Items.Add(new RollbackItem(file, entry, action, current, false));
            }

            return plan;
        }

        // When the commits since the transfer change any of its files, the transfer (or later work on those files) is committed:
        // restoring the originals would leave them modified against the new HEAD, a rollback that can never verify. git reverts
        // that, so the plan refuses, and no confirmation overrides it. A HEAD that moved without touching them stays confirmable.
        private static void CheckCommittedSince(GitRepository git, CodeTransferRecord record, string head, RollbackPlan plan)
        {
            string detail;
            if (!IsCommitId(record.head) || !IsCommitId(head))
            {
                detail = "a commit id is not readable";
            }
            else if (!git.TryGetPrefix(out string prefix, out detail))
            {
                detail = detail.TrimEnd('.');
            }
            else
            {
                string arguments = $"--no-optional-locks diff --no-renames --name-only -z {record.head} {head} --";
                GitResult result = GitRunner.Run(git.ProjectRoot, arguments, GitRepository.StatusTimeoutMilliseconds);
                if (result.Succeeded)
                {
                    HashSet<string> written = CompileMessages.PathsOf(record.files);
                    List<string> committed = new List<string>();
                    foreach (string repositoryPath in result.StandardOutput.Split('\0'))
                    {
                        string projectPath = ToProjectPath(repositoryPath, prefix);
                        if (projectPath != null && written.Contains(projectPath))
                        {
                            committed.Add(projectPath);
                        }
                    }

                    if (committed.Count == 0)
                    {
                        return;
                    }

                    committed.Sort(StringComparer.Ordinal);
                    plan.CommittedSince = true;
                    plan.Findings.Add(MigrationFinding.Error(MigrationFindingCodes.RollbackFailed, MigrationCategories.Rollback,
                        $"HEAD moved since the transfer ({TransferFiles.Short(record.head)} then, {TransferFiles.Short(head)} now), and the commits since change " +
                        $"{Plural(committed.Count, "transferred file")} ({string.Join(", ", committed.GetRange(0, Math.Min(5, committed.Count)))}" +
                        $"{(committed.Count > 5 ? ", ..." : string.Empty)}): the transfer is committed. Restoring the originals would leave them modified " +
                        "against HEAD, so the rollback refuses even when forced; revert the commit with git instead. " +
                        (CodeTransferPhases.BlocksAnalyze(record.phase)
                            ? $"To keep the committed code instead, delete {MigrationPaths.StateFile}: the record's phase \"{record.phase}\" blocks Analyze, " +
                              "and nothing but git can undo a committed transfer."
                            : "The record blocks nothing, and Analyze plans the files again once they hold the Odin code.")));
                    return;
                }

                detail = (result.StandardError ?? string.Empty).Trim();
            }

            plan.CommittedSince = true;
            plan.Findings.Add(MigrationFinding.Error(MigrationFindingCodes.RollbackFailed, MigrationCategories.Rollback,
                $"HEAD moved since the transfer ({TransferFiles.Short(record.head)} then, {TransferFiles.Short(head)} now), and git cannot tell whether the " +
                $"commits since change the transferred files ({detail}); restore them with git instead."));
        }

        private static string ToProjectPath(string repositoryPath, string prefix)
        {
            if (string.IsNullOrEmpty(repositoryPath))
            {
                return null;
            }

            if (string.IsNullOrEmpty(prefix))
            {
                return repositoryPath;
            }

            return repositoryPath.StartsWith(prefix, MigrationPaths.PathComparison) ? repositoryPath.Substring(prefix.Length) : null;
        }

        private static bool IsCommitId(string value)
        {
            if (string.IsNullOrEmpty(value) || (value.Length != 40 && value.Length != 64))
            {
                return false;
            }

            foreach (char c in value)
            {
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Rolls the last transfer back. Conflicts and a moved HEAD are restored over only with <paramref name="restoreConflicts"/>.</summary>
        public static StepOutcome Run(string driver, bool restoreConflicts, string reportOverride)
        {
            string root = MigrationContextCapture.ProjectRoot;
            List<MigrationFinding> problems = new List<MigrationFinding>();
            if (!MigrationStateStore.TryLoad(root, out MigrationState state, problems))
            {
                return StepOutcome.Refuse(StepName, "Rollback refused: the migration state cannot be read.", problems);
            }

            CodeTransferRecord record = state.code;
            if (CodeTransferPhases.IsPending(record.phase) && !CanRollBack(record.phase))
            {
                if (!Application.isBatchMode)
                {
                    problems.Add(MigrationFinding.Error(MigrationFindingCodes.RollbackFailed, MigrationCategories.Rollback,
                        $"The code transfer {record.runId} is in phase \"{record.phase}\": its compile gate has not settled yet. Wait for it, or press " +
                        "Check again, then roll back.", MigrationPaths.StateFile));
                    return StepOutcome.Refuse(StepName, "Rollback refused: the compile gate has not settled yet.", problems);
                }

                // A command-line run starts after the editor compiled the scripts, so it settles the gate first, as the status step
                // does: an editor closed while it compiled or wrote leaves such a phase, and the recovery must not depend on running
                // the status step before this one.
                CompileGate.Evaluate(root, state, true, null);
                if (!MigrationStateStore.TryLoad(root, out state, problems))
                {
                    return StepOutcome.Refuse(StepName, "Rollback refused: the migration state cannot be read.", problems);
                }

                record = state.code;
                if (CodeTransferPhases.IsPending(record.phase) && !CanRollBack(record.phase))
                {
                    problems.Add(MigrationFinding.Error(MigrationFindingCodes.RollbackFailed, MigrationCategories.Rollback,
                        $"The compile gate of the code transfer {record.runId} could not be settled; state.json still holds \"{record.phase}\". Run the " +
                        "status step to see why.", MigrationPaths.StateFile));
                    return StepOutcome.Refuse(StepName, "Rollback refused: the compile gate could not be settled.", problems);
                }
            }

            if (record.phase == CodeTransferPhases.RolledBack)
            {
                return new StepOutcome(StepName)
                {
                    Verdict = StepVerdicts.NothingToDo,
                    ExitCode = MigrationExitCodes.Passed,
                    Summary = $"Rollback: the code transfer {record.runId} is already rolled back."
                };
            }

            if (!CanRollBack(record.phase))
            {
                problems.Add(MigrationFinding.Error(MigrationFindingCodes.RollbackFailed, MigrationCategories.Rollback,
                    string.IsNullOrEmpty(record.phase)
                        ? "No code transfer is recorded."
                        : $"The code transfer {record.runId} is in phase \"{record.phase}\", which a rollback cannot start from.", MigrationPaths.StateFile));
                return StepOutcome.Refuse(StepName, "Rollback refused: nothing to roll back now.", problems);
            }

            if (!Application.isBatchMode && (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                problems.Add(MigrationFinding.Error(MigrationFindingCodes.EditorBusy, MigrationCategories.Rollback,
                    "The editor is compiling, importing or in play mode; wait until it is idle."));
                return StepOutcome.Refuse(StepName, "Rollback refused: the editor is busy.", problems);
            }

            RollbackPlan plan = Classify(root, state);
            if (!plan.CanRun)
            {
                return StepOutcome.Refuse(StepName, plan.Refusal, plan.Findings);
            }

            if (plan.NeedsConfirmation && !restoreConflicts)
            {
                return StepOutcome.Refuse(StepName,
                    $"Rollback refused: {Plural(plan.Count(ConflictAction), "conflict")}{(plan.HeadMoved ? " and a moved HEAD" : string.Empty)} need explicit " +
                    "confirmation.", plan.DescribeConfirmation());
            }

            Dictionary<string, byte[]> originals = new Dictionary<string, byte[]>(MigrationPaths.PathComparer);
            foreach (RollbackItem item in plan.Items)
            {
                if (item.Action == SkipAction || item.Missing)
                {
                    continue;
                }

                if (!BackupStore.TryReadOriginal(root, record.backupFolder, item.Entry, out byte[] bytes, problems))
                {
                    return StepOutcome.Refuse(StepName, "Rollback refused: a backup copy is damaged, and nothing was written.", problems);
                }

                originals.Add(item.File.path, bytes);
            }

            record.phase = CodeTransferPhases.RollingBack;
            record.driver = driver;
            record.findings.Clear();
            record.compileMessages.Clear();
            record.compileStartedUtcTicks = 0L;
            record.compileFinishedUtcTicks = 0L;
            record.compilationRequested = false;
            foreach (RollbackItem item in plan.Items)
            {
                // A check after an earlier rollback of this record finds the files it restored already original; the report keeps
                // what that rollback did with them.
                if (item.Action != SkipAction || string.IsNullOrEmpty(item.File.rollbackAction))
                {
                    item.File.rollbackAction = item.Action;
                }
            }

            foreach (MigrationFinding finding in plan.DescribeConfirmation())
            {
                record.findings.Add(MigrationFinding.Warning(finding.code, finding.category, "Restored on request: " + finding.message, finding.path));
            }

            if (!MigrationStateStore.Save(root, state, problems))
            {
                return StepOutcome.Refuse(StepName, "Rollback refused: the migration state cannot be saved, and nothing was written.", problems);
            }

            if (originals.Count == 0)
            {
                // Every file already holds its original bytes: nothing to write, so no compilation follows, and the editor's last
                // one decides, as at the gate: a rollback is verified only while the scripts compile.
                record.writtenUtcTicks = DateTime.UtcNow.Ticks;
                GateProgress progress = EditorUtility.scriptCompilationFailed
                    ? GateSettlement.SettleCompileFailed(root, state, true, GateDomain.Writing, reportOverride)
                    : GateSettlement.SettleRollback(root, state, GateDomain.Writing, reportOverride);
                if (progress != GateProgress.Settled)
                {
                    return StepOutcome.Refuse(StepName, "Rollback checked the files, but its verdict could not be saved to state.json.", record.findings);
                }

                return Outcome(state, MigrationReportWriter.MarkdownOf(record.reportPath));
            }

            bool import = driver == CodeTransfer.WindowDriver && !Application.isBatchMode;
            bool failed = Write(root, state, plan, originals, import);
            if (failed)
            {
                ReportPaths failedReport = GateSettlement.WriteRollbackReport(root, state, "failed", string.Empty, null, reportOverride);
                Save(root, state);
                StepOutcome outcome = Outcome(state, failedReport.Display);
                outcome.Summary = $"Rollback failed while writing: {Plural(CountErrors(record.findings), "error")}. Report: {failedReport.Display}";
                return outcome;
            }

            StepOutcome pending = new StepOutcome(StepName) { Verdict = StepVerdicts.Pending, ExitCode = MigrationExitCodes.Pending };
            pending.Findings.AddRange(record.findings);
            string restored = $"Rollback restored {Plural(originals.Count, "file")} from {record.backupFolder}.";
            if (import)
            {
                pending.Summary = $"{restored} The editor compiles them now, and the compile gate decides.";
                return pending;
            }

            pending.Report = GateSettlement.WriteRollbackReport(root, state, "pending", string.Empty, null, reportOverride);
            Save(root, state);
            pending.Summary = $"{restored} The next editor start compiles them; run the status step to settle the gate. Report: {pending.Report.Display}";
            return pending;
        }

        private static bool Write(string projectRoot, MigrationState state, RollbackPlan plan, Dictionary<string, byte[]> originals, bool import)
        {
            CodeTransferRecord record = state.code;
            bool failed = false;
            if (import)
            {
                AssetDatabase.StartAssetEditing();
            }

            try
            {
                foreach (RollbackItem item in plan.Items)
                {
                    if (!originals.TryGetValue(item.File.path, out byte[] bytes))
                    {
                        continue;
                    }

                    // A conflict was confirmed for the bytes seen then; a change since is still caught.
                    string expected = item.Action == RestoreAction ? item.File.writtenHash : item.CurrentHash;
                    ReplaceOutcome result = TransferFiles.TryReplace(projectRoot, item.File.path, expected, bytes, item.File.originalHash, out bool attempted,
                        out string error);
                    if (result != ReplaceOutcome.Replaced)
                    {
                        failed = true;
                        record.findings.Add(MigrationFinding.Error(MigrationFindingCodes.RollbackFailed, MigrationCategories.Rollback,
                            $"The file was not restored: {error}.", item.File.path));
                    }

                    if (import && attempted)
                    {
                        AssetDatabase.ImportAsset(item.File.path, ImportAssetOptions.ForceUpdate);
                    }
                }

                record.writtenUtcTicks = DateTime.UtcNow.Ticks;
                record.phase = failed ? CodeTransferPhases.RollbackFailed : CodeTransferPhases.RollbackAwaitingCompile;
                Save(projectRoot, state);
                if (!failed)
                {
                    CompileGate.Arm(import);
                }
            }
            finally
            {
                if (import)
                {
                    AssetDatabase.StopAssetEditing();
                }
            }

            return failed;
        }

        private static StepOutcome Outcome(MigrationState state, string reportPath)
        {
            CodeTransferRecord record = state.code;
            int exitCode = MigrationExitCodes.OfPhase(record.phase);
            string result;
            switch (record.phase)
            {
                case CodeTransferPhases.RolledBack:
                    result = "Rollback verified";
                    break;
                case CodeTransferPhases.RolledBackStatusDiffers:
                    result = "Rollback restored the originals, but git status differs from before the transfer, so it is not verified";
                    break;
                default:
                    result = "Rollback failed";
                    break;
            }

            StepOutcome outcome = new StepOutcome(StepName)
            {
                Verdict = record.phase == CodeTransferPhases.RolledBack ? StepVerdicts.Passed : StepVerdicts.Failed,
                ExitCode = exitCode,
                Report = new ReportPaths(record.reportPath, reportPath),
                Summary = $"{result}. Report: {reportPath}"
            };

            outcome.Findings.AddRange(record.findings);
            return outcome;
        }

        private static void Save(string projectRoot, MigrationState state)
        {
            List<MigrationFinding> problems = new List<MigrationFinding>();
            MigrationStateStore.Save(projectRoot, state, problems);
            foreach (MigrationFinding problem in problems)
            {
                Debug.LogError("[Quetz] " + problem);
            }
        }

        private static int CountErrors(List<MigrationFinding> findings)
        {
            int count = 0;
            foreach (MigrationFinding finding in findings)
            {
                if (finding.IsError)
                {
                    count++;
                }
            }

            return count;
        }

        private static string Plural(int count, string noun)
        {
            string number = count.ToString(CultureInfo.InvariantCulture);
            return count == 1 ? $"{number} {noun}" : $"{number} {noun}s";
        }
    }
}