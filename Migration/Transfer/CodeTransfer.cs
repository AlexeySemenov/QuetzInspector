using System;
using System.Collections.Generic;
using System.Globalization;
using PD.QuetzInspector.Migration.Analysis;
using PD.QuetzInspector.Migration.Context;
using PD.QuetzInspector.Migration.Reports;
using PD.QuetzInspector.Migration.Rewrite;
using PD.QuetzInspector.Migration.State;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Migration.Transfer
{
    /// <summary>
    /// The code transfer: re-runs Analyze and, when it is green and plans exactly what the person confirmed, backs up the original
    /// bytes, verifies the backup, and writes the plan in place. The window writes inside one StartAssetEditing/StopAssetEditing
    /// block with an ImportAsset per file, so the editor compiles once, and arms the compile gate; the command line only writes, and
    /// the next editor start compiles. A failed write restores the files already written in the same block. Files are never
    /// created, moved or renamed, no .meta is written and no asset is saved. While the last transfer is verified but not committed,
    /// a new one is refused (<see cref="UncommittedTransfer"/>).
    /// </summary>
    internal static class CodeTransfer
    {
        public const string StepName = "code";
        public const string WindowDriver = "window";
        public const string CliDriver = "cli";

        /// <summary>Runs the transfer. An expected value that is null or empty is not compared.</summary>
        public static StepOutcome Run(string driver, string expectedPlanHash, string expectedHead, string expectedPorcelainHash, string reportOverride)
        {
            string root = MigrationContextCapture.ProjectRoot;
            List<MigrationFinding> problems = new List<MigrationFinding>();
            if (!MigrationStateStore.TryLoad(root, out MigrationState state, problems))
            {
                return StepOutcome.Refuse(StepName, "Code transfer refused: the migration state cannot be read.", problems);
            }

            if (CodeTransferPhases.BlocksAnalyze(state.code.phase))
            {
                problems.Add(MigrationFinding.Error(MigrationFindingCodes.PendingGate, MigrationCategories.Transfer,
                    $"The code transfer {state.code.runId} is in phase \"{state.code.phase}\"; settle it or roll it back first.", MigrationPaths.StateFile));
                return StepOutcome.Refuse(StepName, "Code transfer refused: an earlier transfer is not settled.", problems);
            }

            AnalysisResult analysis = AnalysisRunner.Run();
            if (!analysis.Passed)
            {
                foreach (MigrationFinding finding in analysis.findings)
                {
                    if (finding.IsError)
                    {
                        problems.Add(finding);
                    }
                }

                StepOutcome refused = StepOutcome.Refuse(StepName, $"Code transfer refused: Analyze found {Plural(analysis.errors, "error")}.", problems);
                refused.Analysis = analysis;
                return refused;
            }

            Expect(expectedPlanHash, analysis.planHash, "plan", problems);
            Expect(expectedHead, analysis.head, "HEAD", problems);
            Expect(expectedPorcelainHash, analysis.porcelainHash, "working tree", problems);
            if (problems.Count > 0)
            {
                StepOutcome refused = StepOutcome.Refuse(StepName, "Code transfer refused: the project changed since Analyze; run Analyze again.", problems);
                refused.Analysis = analysis;
                return refused;
            }

            CodeTransferPlan plan = analysis.Plan;
            if (plan.Files.Count == 0)
            {
                return new StepOutcome(StepName)
                {
                    Verdict = StepVerdicts.NothingToDo,
                    ExitCode = MigrationExitCodes.Passed,
                    Summary = "Code transfer: Analyze plans no edit; the code is already transferred.",
                    Analysis = analysis
                };
            }

            GitStatus status = GateSettlement.ReadStatus(root, out string _, problems);
            if (status == null)
            {
                return StepOutcome.Refuse(StepName, "Code transfer refused: git status cannot be read.", Promote(problems));
            }

            if (status.Hash != analysis.porcelainHash)
            {
                problems.Add(MigrationFinding.Error(MigrationFindingCodes.PlanChanged, MigrationCategories.Transfer,
                    "git status changed while Analyze ran; run it again."));
                return StepOutcome.Refuse(StepName, "Code transfer refused: the working tree changed.", problems);
            }

            // One record, one undo: a new transfer must not replace a verified one that only the wizard's rollback can still undo.
            List<string> uncommitted = UncommittedTransfer.Find(root, state.code, status);
            if (uncommitted.Count > 0)
            {
                problems.Add(UncommittedTransfer.Describe(state.code, uncommitted, MigrationCategories.Transfer));
                StepOutcome refused = StepOutcome.Refuse(StepName,
                    $"Code transfer refused: the code transfer {state.code.runId} is verified but not committed; commit it or roll it back first.", problems);
                refused.Analysis = analysis;
                return refused;
            }

            string runId = BackupStore.NewRunId(root);
            string folder = BackupStore.FolderOf(runId);
            if (!BackupStore.TryCreate(root, folder, CreateManifest(runId, analysis, plan, status.Hash), plan, problems))
            {
                return StepOutcome.Refuse(StepName, "Code transfer refused: the backup failed, and nothing was written.", problems);
            }

            CodeTransferRecord record = new CodeTransferRecord
            {
                phase = CodeTransferPhases.Writing,
                runId = runId,
                driver = driver,
                branch = analysis.branch,
                head = analysis.head,
                planHash = plan.PlanHash,
                porcelainBefore = status.Hash,
                backupFolder = folder,
                utc = MigrationClock.Iso(DateTime.UtcNow)
            };

            record.statusBefore.AddRange(status.Describe());
            foreach (PlannedFile file in plan.Files)
            {
                record.files.Add(TransferredFileRecord.From(file));
            }

            state.code = record;
            state.packageVersion = analysis.packageVersion;
            state.rewriteMapVersion = analysis.rewriteMapVersion;
            if (!MigrationStateStore.Save(root, state, problems))
            {
                return StepOutcome.Refuse(StepName, "Code transfer refused: the migration state cannot be saved, and nothing was written.", problems);
            }

            bool import = driver == WindowDriver && !Application.isBatchMode;
            bool recorded = Write(root, state, plan, import);
            return Finish(root, state, plan, import, recorded, reportOverride, analysis);
        }

        // False when state.json could not record how the write ended; the files and the in-memory record are still right.
        private static bool Write(string projectRoot, MigrationState state, CodeTransferPlan plan, bool import)
        {
            bool recorded;
            CodeTransferRecord record = state.code;
            List<PlannedFile> touched = new List<PlannedFile>();
            MigrationFinding failure = null;
            if (import)
            {
                AssetDatabase.StartAssetEditing();
            }

            try
            {
                foreach (PlannedFile file in plan.Files)
                {
                    ReplaceOutcome result = TransferFiles.TryReplace(projectRoot, file.Path, file.OriginalHash, file.NewBytes, file.NewHash, out bool attempted,
                        out string error);
                    if (attempted)
                    {
                        touched.Add(file);
                    }

                    if (result != ReplaceOutcome.Replaced)
                    {
                        failure = result == ReplaceOutcome.Changed
                            ? MigrationFinding.Error(MigrationFindingCodes.DiskChanged, MigrationCategories.Transfer,
                                $"The file was not written: {error}. It changed after Analyze planned it.", file.Path)
                            : MigrationFinding.Error(MigrationFindingCodes.WriteFailed, MigrationCategories.Transfer, $"The file could not be written: {error}.",
                                file.Path);
                        break;
                    }

                    if (import)
                    {
                        AssetDatabase.ImportAsset(file.Path, ImportAssetOptions.ForceUpdate);
                    }
                }

                record.writtenUtcTicks = DateTime.UtcNow.Ticks;
                if (failure == null)
                {
                    record.phase = CodeTransferPhases.AwaitingCompile;
                }
                else
                {
                    record.findings.Add(failure);
                    bool restored = Restore(projectRoot, touched, import, record.findings);
                    record.phase = restored ? CodeTransferPhases.WriteFailedRestored : CodeTransferPhases.Failed;
                    if (restored)
                    {
                        record.findings.Add(MigrationFinding.Warning(MigrationFindingCodes.WriteRestored, MigrationCategories.Transfer,
                            $"The write stopped at {failure.path}; the {Plural(touched.Count, "file")} written before it were restored from the backup, so " +
                            "the project holds its original code."));
                    }
                }

                List<MigrationFinding> problems = new List<MigrationFinding>();
                recorded = MigrationStateStore.Save(projectRoot, state, problems);
                if (!recorded)
                {
                    // state.json still says "writing"; the gate notices that every file holds its written bytes and goes on from there.
                    LogErrors(problems);
                    foreach (MigrationFinding problem in problems)
                    {
                        record.findings.Add(MigrationFinding.Warning(problem.code, problem.category,
                            "The end of the write could not be recorded at first: " + problem.message, problem.path));
                    }
                }

                if (failure == null)
                {
                    CompileGate.Arm(import);
                }
            }
            finally
            {
                if (import)
                {
                    // One import batch, so one script compilation; it runs once this call returns to the editor loop.
                    AssetDatabase.StopAssetEditing();
                }
            }

            return recorded;
        }

        // Puts the original bytes back into every file the failed write touched; false when any of them could not be restored.
        private static bool Restore(string projectRoot, List<PlannedFile> touched, bool import, List<MigrationFinding> findings)
        {
            bool restored = true;
            foreach (PlannedFile file in touched)
            {
                // A write that failed before it changed anything, such as on a read-only file, leaves nothing to restore.
                if (TransferFiles.TryHash(projectRoot, file.Path, out string current, out string _) && current == file.OriginalHash)
                {
                    continue;
                }

                ReplaceOutcome result = TransferFiles.TryReplace(projectRoot, file.Path, null, file.OriginalBytes, file.OriginalHash, out bool attempted,
                    out string error);
                if (result != ReplaceOutcome.Replaced)
                {
                    restored = false;
                    findings.Add(MigrationFinding.Error(MigrationFindingCodes.WriteFailed, MigrationCategories.Transfer,
                        $"The file could not be restored after the failed write: {error}. Roll back retries it from the backup.", file.Path));
                }

                if (import && attempted)
                {
                    AssetDatabase.ImportAsset(file.Path, ImportAssetOptions.ForceUpdate);
                }
            }

            return restored;
        }

        private static StepOutcome Finish(string projectRoot, MigrationState state, CodeTransferPlan plan, bool import, bool recorded, string reportOverride,
            AnalysisResult analysis)
        {
            CodeTransferRecord record = state.code;
            StepOutcome outcome = new StepOutcome(StepName) { Analysis = analysis };
            outcome.Findings.AddRange(record.findings);
            if (record.phase != CodeTransferPhases.AwaitingCompile)
            {
                outcome.Verdict = StepVerdicts.Failed;
                outcome.ExitCode = MigrationExitCodes.Failed;
                outcome.Report = GateSettlement.WriteCodeReport(projectRoot, state, "write failed", string.Empty, null, null, reportOverride, record.findings);
                SaveQuietly(projectRoot, state);
                outcome.Summary = record.phase == CodeTransferPhases.WriteFailedRestored
                    ? $"Code transfer failed while writing; the files written were restored. Report: {outcome.Report.Display}"
                    : $"Code transfer failed while writing, and some files could not be restored; roll back. Report: {outcome.Report.Display}";
                return outcome;
            }

            outcome.Verdict = StepVerdicts.Pending;
            outcome.ExitCode = MigrationExitCodes.Pending;
            string written = $"Code transfer wrote {Plural(plan.Files.Count, "file")} ({Plural(plan.EditCount, "edit")}); backup {record.backupFolder}.";
            if (import)
            {
                // Saved again only when the first save failed: the compilation inside StopAssetEditing has meanwhile recorded its
                // own progress in state.json, which an unconditional save of this record would overwrite.
                if (!recorded && !SaveQuietly(projectRoot, state))
                {
                    outcome.Summary = $"{written} state.json could not record that the write ended; the compile gate finds every file holding its " +
                                      "written bytes and decides once the editor has compiled them.";
                    return outcome;
                }

                outcome.Summary = $"{written} The editor compiles them now, and the compile gate decides.";
                return outcome;
            }

            outcome.Report = GateSettlement.WriteCodeReport(projectRoot, state, "pending", string.Empty, null, null, reportOverride, record.findings);
            SaveQuietly(projectRoot, state);
            outcome.Summary = $"{written} The next editor start compiles them; run the status step to settle the gate. Report: {outcome.Report.Display}";
            return outcome;
        }

        private static BackupManifest CreateManifest(string runId, AnalysisResult analysis, CodeTransferPlan plan, string porcelainBefore)
        {
            BackupManifest manifest = new BackupManifest
            {
                runId = runId,
                project = analysis.project,
                unity = analysis.unity,
                packageVersion = analysis.packageVersion,
                rewriteMapVersion = analysis.rewriteMapVersion,
                branch = analysis.branch,
                head = analysis.head,
                planHash = plan.PlanHash,
                porcelainBefore = porcelainBefore,
                createdUtc = MigrationClock.Iso(DateTime.UtcNow),
                analyzeWarnings = analysis.warnings,
                analyzeInfos = analysis.infos
            };

            manifest.editsPerRule.AddRange(analysis.editsPerRule);
            manifest.attributeCountsBefore.AddRange(analysis.attributeCounts);
            foreach (PlannedFile file in plan.Files)
            {
                BackupEntry entry = new BackupEntry
                {
                    path = file.Path,
                    originalHash = file.OriginalHash,
                    plannedHash = file.NewHash,
                    hasUtf8Bom = file.HasUtf8Bom,
                    endsWithLineTerminator = file.EndsWithLineTerminator,
                    originalTerminators = file.OriginalTerminators,
                    plannedTerminators = file.NewTerminators
                };

                foreach (ByteEdit edit in file.Edits)
                {
                    entry.edits.Add(new PlannedEditRecord { rule = edit.Rule, line = edit.Line, before = edit.Before, after = edit.After });
                }

                manifest.files.Add(entry);
            }

            return manifest;
        }

        private static void Expect(string expected, string actual, string what, List<MigrationFinding> problems)
        {
            if (string.IsNullOrEmpty(expected) || string.Equals(expected, actual, StringComparison.Ordinal))
            {
                return;
            }

            problems.Add(MigrationFinding.Error(MigrationFindingCodes.PlanChanged, MigrationCategories.Transfer,
                $"The {what} changed since Analyze: {TransferFiles.Short(expected)} then, {TransferFiles.Short(actual)} now."));
        }

        // A git failure is a warning while settling a gate, but a transfer that cannot read the status must not start.
        private static List<MigrationFinding> Promote(List<MigrationFinding> problems)
        {
            List<MigrationFinding> errors = new List<MigrationFinding>();
            foreach (MigrationFinding problem in problems)
            {
                errors.Add(MigrationFinding.Error(problem.code, problem.category, problem.message, problem.path, problem.line, problem.column, problem.snippet));
            }

            return errors;
        }

        private static bool SaveQuietly(string projectRoot, MigrationState state)
        {
            List<MigrationFinding> problems = new List<MigrationFinding>();
            bool saved = MigrationStateStore.Save(projectRoot, state, problems);
            LogErrors(problems);
            return saved;
        }

        private static void LogErrors(List<MigrationFinding> problems)
        {
            foreach (MigrationFinding problem in problems)
            {
                Debug.LogError("[Quetz] " + problem);
            }
        }

        private static string Plural(int count, string noun)
        {
            string number = count.ToString(CultureInfo.InvariantCulture);
            return count == 1 ? $"{number} {noun}" : $"{number} {noun}s";
        }
    }
}