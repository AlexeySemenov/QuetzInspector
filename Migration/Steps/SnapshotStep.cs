using System;
using System.Collections.Generic;
using System.IO;
using PD.QuetzInspector.Editor.Diagnostics;
using PD.QuetzInspector.Migration.Analysis;
using PD.QuetzInspector.Migration.Context;
using PD.QuetzInspector.Migration.Reports;
using PD.QuetzInspector.Migration.State;
using PD.QuetzInspector.Migration.Transfer;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Migration.Steps
{
    /// <summary>
    /// Step 2, while Odin is still installed and before the code transfer: the reference audit of the project, with the attribute
    /// counts of Analyze as its code level, and Odin's golden master through the bridge assembly. Both go to
    /// Library/QuetzInspector/Migration/before/. The golden master needs an interactive editor; in batch mode it is skipped only when
    /// asked, and the verify step then reports that it compared none.
    /// </summary>
    internal static class SnapshotStep
    {
        public const string StepName = "snapshot";
        public const string ReportKind = "snapshot";
        public const string BeforeFolder = MigrationPaths.LibraryFolder + "/before";
        public const string AuditFile = BeforeFolder + "/audit.json.gz";
        public const string OdinDumpFile = BeforeFolder + "/odin-gm.jsonl.gz";
        public const string DumpWritten = "written";
        public const string DumpSkipped = "skipped";
        public const string DumpFailed = "failed";

        private static Action<StepOutcome> pendingCompletion;

        public static bool IsRunning => pendingCompletion != null;

        /// <summary>
        /// Runs the snapshot. Returns the outcome when it ended at once; null when the golden master is running, and
        /// <paramref name="completed"/> then receives the outcome when it ends.
        /// </summary>
        public static StepOutcome Run(bool withoutGoldenMaster, string reportOverride, Action<StepOutcome> completed)
        {
            string root = MigrationContextCapture.ProjectRoot;
            List<MigrationFinding> problems = new List<MigrationFinding>();
            if (IsRunning || VerifyStep.IsRunning)
            {
                problems.Add(MigrationFinding.Error(MigrationFindingCodes.JobRunning, StepCategories.Snapshot, "A snapshot or a verify is already running."));
                return StepOutcome.Refuse(StepName, "Snapshot refused: a step is running.", problems);
            }

            if (!MigrationStateStore.TryLoad(root, out MigrationState state, problems))
            {
                return StepOutcome.Refuse(StepName, "Snapshot refused: the migration state cannot be read.", problems);
            }

            OdinPresence presence = OdinPresence.Read(root, problems);
            if (presence.LoadedAssemblies.Count == 0 || presence.InstallRoots.Count == 0)
            {
                bool done = StepStatuses.IsDone(state.snapshot.status);
                return new StepOutcome(StepName)
                {
                    Verdict = StepVerdicts.NothingToDo,
                    ExitCode = MigrationExitCodes.Passed,
                    Summary = done
                        ? $"Snapshot: nothing to do; Odin is no longer installed, and the snapshot of {TransferFiles.Short(state.snapshot.head)} stays the one verify compares with."
                        : "Snapshot: nothing to do; Odin is not installed, so there is nothing to take a snapshot of."
                };
            }

            if (state.code.phase != CodeTransferPhases.None && state.code.phase != CodeTransferPhases.RolledBack)
            {
                problems.Add(MigrationFinding.Error(StepFindingCodes.StepOrder, StepCategories.Snapshot,
                    $"The code transfer {state.code.runId} is in phase \"{state.code.phase}\". The snapshot records what Odin draws and counts the attributes " +
                    "before the code moves; roll the transfer back first."));
                return StepOutcome.Refuse(StepName, "Snapshot refused: the code transfer already ran.", problems);
            }

            if (!Application.isBatchMode && !withoutGoldenMaster && !GoldenMasterEnvironment.CanStartDump())
            {
                problems.Add(MigrationFinding.Error(MigrationFindingCodes.EditorBusy, StepCategories.Snapshot,
                    "The golden master cannot start now (see the console): leave play mode, wait for imports, save or discard scene changes."));
                return StepOutcome.Refuse(StepName, "Snapshot refused: the editor is busy.", problems);
            }

            if (Application.isBatchMode && !withoutGoldenMaster)
            {
                problems.Add(MigrationFinding.Error(StepFindingCodes.NeedsInteractiveEditor, StepCategories.Snapshot,
                    "Odin's golden master needs an interactive editor. Run the step without -batchmode, or pass -quetzNoGoldenMaster to take the reference " +
                    "audit alone."));
                StepOutcome refused = StepOutcome.Refuse(StepName, "Snapshot refused: the golden master needs an interactive editor.", problems);
                refused.ExitCode = MigrationExitCodes.CouldNotStart;
                return refused;
            }

            AnalysisResult analysis = AnalysisRunner.Run();
            if (!analysis.Passed)
            {
                problems.AddRange(analysis.findings.FindAll(finding => finding.IsError));
                StepOutcome refused = StepOutcome.Refuse(StepName, "Snapshot refused: Analyze has errors; the migration cannot go on from this tree.", problems);
                refused.Analysis = analysis;
                return refused;
            }

            SnapshotRecord record = new SnapshotRecord
            {
                status = StepStatuses.Running,
                branch = analysis.branch,
                head = analysis.head,
                porcelainHash = analysis.porcelainHash,
                utc = MigrationClock.Iso(DateTime.UtcNow)
            };

            record.odinInstallRoots.AddRange(presence.InstallRoots);
            record.sirenixGuids.AddRange(OdinPresence.GuidsUnder(root, presence.InstallRoots));
            state.snapshot = record;
            if (!MigrationStateStore.Save(root, state, problems))
            {
                return StepOutcome.Refuse(StepName, "Snapshot refused: the migration state cannot be saved.", problems);
            }

            string auditPath = MigrationPaths.ToAbsolute(root, AuditFile);
            if (AuditBridge.Capture(root, presence.InstallRoots, analysis, auditPath, record.findings, out string auditSummary))
            {
                record.auditPath = AuditFile;
            }

            // Saved before the golden master starts: its completion reads the record back from state.json.
            MigrationStateStore.Save(root, state, record.findings);
            if (record.findings.Exists(finding => finding.IsError))
            {
                return Finish(root, state, auditSummary, reportOverride);
            }

            if (withoutGoldenMaster)
            {
                record.odinDumpStatus = DumpSkipped;
                record.findings.Add(MigrationFinding.Warning(StepFindingCodes.OdinDumpSkipped, StepCategories.Snapshot,
                    "Odin's golden master was skipped on request; the verify step will compare no drawing."));
                return Finish(root, state, auditSummary, reportOverride);
            }

            string dumpPath = MigrationPaths.ToAbsolute(root, OdinDumpFile);
            DeleteQuietly(dumpPath);
            pendingCompletion = completed ?? (outcome => { });
            Action<int> dumped = code =>
            {
                Action<StepOutcome> callback = pendingCompletion;
                pendingCompletion = null;
                StepOutcome outcome;
                try
                {
                    outcome = CompleteDump(root, code, auditSummary, reportOverride);
                }
                catch (Exception exception)
                {
                    // The boundary of a callback from the dump host: the step ends failed, and the window or the command line hears of it.
                    Debug.LogException(exception);
                    outcome = StepOutcome.Refuse(StepName, "Snapshot failed: " + exception.Message, null);
                }

                callback?.Invoke(outcome);
            };

            if (!OdinBridgeLauncher.TryStart(dumpPath, dumped, out string error))
            {
                pendingCompletion = null;
                record.odinDumpStatus = DumpFailed;
                record.findings.Add(MigrationFinding.Error(StepFindingCodes.BridgeMissing, StepCategories.Snapshot, "Odin's golden master cannot start: " + error));
                return Finish(root, state, auditSummary, reportOverride);
            }

            // The bridge may refuse synchronously and has then already completed.
            return null;
        }

        /// <summary>After a domain load: a snapshot that was running when the domain went away is marked interrupted.</summary>
        public static void MarkInterrupted(string projectRoot, MigrationState state)
        {
            if (state.snapshot.status != StepStatuses.Running || IsRunning)
            {
                return;
            }

            state.snapshot.status = StepStatuses.Interrupted;
            state.snapshot.findings.Add(MigrationFinding.Error(StepFindingCodes.Interrupted, StepCategories.Snapshot,
                "The snapshot was interrupted by a domain reload or an editor restart; run it again."));
            MigrationStateStore.Save(projectRoot, state, new List<MigrationFinding>());
        }

        private static StepOutcome CompleteDump(string root, int code, string auditSummary, string reportOverride)
        {
            List<MigrationFinding> problems = new List<MigrationFinding>();
            if (!MigrationStateStore.TryLoad(root, out MigrationState state, problems))
            {
                return StepOutcome.Refuse(StepName, "Snapshot failed: the migration state cannot be read after the golden master.", problems);
            }

            SnapshotRecord record = state.snapshot;
            if (code == 0)
            {
                record.odinDumpStatus = DumpWritten;
                record.odinDumpPath = OdinDumpFile;
            }
            else
            {
                record.odinDumpStatus = DumpFailed;
                record.findings.Add(MigrationFinding.Error(StepFindingCodes.OdinDumpFailed, StepCategories.Snapshot,
                    $"Odin's golden master failed or was cancelled (exit {code}); see the console, then run the snapshot again."));
            }

            return Finish(root, state, auditSummary, reportOverride);
        }

        private static StepOutcome Finish(string root, MigrationState state, string auditSummary, string reportOverride)
        {
            SnapshotRecord record = state.snapshot;
            bool passed = !record.findings.Exists(finding => finding.IsError);
            record.status = passed ? StepStatuses.Passed : StepStatuses.Failed;
            record.utc = MigrationClock.Iso(DateTime.UtcNow);
            StepMarkdown md = new StepMarkdown();
            md.Heading(1, "Quetz migration: snapshot before");
            md.Bullet($"Verdict: **{record.status}**");
            md.Bullet($"Branch `{record.branch}` at `{TransferFiles.Short(record.head)}`");
            md.Bullet($"Odin install folders: {string.Join(", ", record.odinInstallRoots)} ({StepMarkdown.Plural(record.sirenixGuids.Count, "guid")})");
            md.Bullet($"Reference audit: `{record.auditPath}`; {auditSummary}");
            md.Bullet($"Odin golden master: {record.odinDumpStatus} `{record.odinDumpPath}`");
            md.Blank();
            md.Heading(2, "Findings");
            md.Findings(record.findings);
            List<MigrationFinding> problems = new List<MigrationFinding>();
            ReportPaths paths = MigrationReportWriter.WriteStep(root, ReportKind, Path.GetFileName(root), record.head, reportOverride, JsonUtility.ToJson(record, true),
                md.ToString(), problems);
            record.reportPath = paths.Json ?? string.Empty;
            record.findings.AddRange(problems);
            MigrationStateStore.Save(root, state, problems);
            StepOutcome outcome = new StepOutcome(StepName)
            {
                Verdict = passed ? StepVerdicts.Passed : StepVerdicts.Failed,
                ExitCode = passed ? MigrationExitCodes.Passed : MigrationExitCodes.Failed,
                Report = paths,
                Summary = $"Snapshot {record.status}: audit {auditSummary}; Odin golden master {record.odinDumpStatus}. Report: {paths.Display}"
            };

            outcome.Findings.AddRange(record.findings);
            return outcome;
        }

        private static void DeleteQuietly(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception exception) when (TransferFiles.IsFileError(exception))
            {
                // The dump writer replaces the file anyway; a stale one that cannot be deleted is overwritten.
            }
        }
    }
}