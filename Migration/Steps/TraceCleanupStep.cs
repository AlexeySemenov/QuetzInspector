using System;
using System.Collections.Generic;
using System.IO;
using PD.QuetzInspector.Migration.Context;
using PD.QuetzInspector.Migration.Reports;
using PD.QuetzInspector.Migration.Rewrite;
using PD.QuetzInspector.Migration.State;
using PD.QuetzInspector.Migration.Traces;
using PD.QuetzInspector.Migration.Transfer;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Migration.Steps
{
    /// <summary>
    /// Step 6, after verify: removes what is left of Odin outside its install folders. The plan of <see cref="OdinTraceCleanup"/> is
    /// backed up and applied, the allow file .githooks/quetz-odin-traces.allow gets the default exceptions (third-party code, history
    /// records) and, on request, the documents a person accepts, and a rescan with that file must find nothing else. Mentions only a
    /// person can resolve stay errors until they are edited or accepted; running the step again then only rescans.
    /// </summary>
    internal static class TraceCleanupStep
    {
        public const string StepName = "cleanup";
        public const string ReportKind = "cleanup";

        public static readonly WriteGateSpec Gate = new WriteGateSpec("cleanup", state => state.cleanup, Settle);

        public static StepOutcome Run(string driver, bool acceptDocs, string reportOverride)
        {
            string root = MigrationContextCapture.ProjectRoot;
            List<MigrationFinding> problems = new List<MigrationFinding>();
            if (!MigrationStateStore.TryLoad(root, out MigrationState state, problems))
            {
                return StepOutcome.Refuse(StepName, "Cleanup refused: the migration state cannot be read.", problems);
            }

            if (WritePhases.IsPending(state.cleanup.phase))
            {
                problems.Add(MigrationFinding.Error(MigrationFindingCodes.PendingGate, StepCategories.Cleanup,
                    $"The cleanup {state.cleanup.runId} is still in phase \"{state.cleanup.phase}\"; let the editor reload or run the status step."));
                return StepOutcome.Refuse(StepName, "Cleanup refused: an earlier cleanup is not settled.", problems);
            }

            OdinPresence presence = OdinPresence.Read(root, problems);
            bool verified = state.verify.status == StepStatuses.Passed;
            if (presence.IsPresent || (!verified && state.snapshot.status == StepStatuses.Passed))
            {
                problems.Add(MigrationFinding.Error(StepFindingCodes.StepOrder, StepCategories.Cleanup,
                    presence.IsPresent
                        ? "Odin is still installed; remove it and verify first."
                        : $"Verify is \"{state.verify.status}\"; the cleanup runs after a green verify, so a lost reference is found before more files change."));
                return StepOutcome.Refuse(StepName, "Cleanup refused: verify is not green.", problems);
            }

            if (!OdinTraceScan.TryLocateRepository(root, out string repositoryRoot, out string prefix, out string error))
            {
                problems.Add(MigrationFinding.Error(MigrationFindingCodes.NotGitRepository, StepCategories.Cleanup, error));
                return StepOutcome.Refuse(StepName, "Cleanup refused: the project is not in a git work tree.", problems);
            }

            TraceAllowList.TryLoad(repositoryRoot, out TraceAllowList allow, problems);
            List<string> guids = state.snapshot.sirenixGuids;
            TraceCleanupPlan plan = OdinTraceCleanup.Plan(root, guids, allow);
            TraceAllowList allowAfter = plan.AllowAfter(allow);
            List<string> accepted = new List<string>();
            if (acceptDocs)
            {
                foreach (MigrationFinding finding in plan.Findings)
                {
                    if (finding.IsError && finding.code == TraceFindingCodes.MentionInDoc && !string.IsNullOrEmpty(finding.path) &&
                        allowAfter.Add(TraceAllowList.EscapeGlob(prefix + finding.path), $"document kept as it is, accepted by a person on {MigrationClock.Iso(DateTime.UtcNow).Substring(0, 10)}"))
                    {
                        accepted.Add(finding.path);
                    }
                }
            }

            bool allowChanges = !string.Equals(allowAfter.Format(), allow.Format(), StringComparison.Ordinal);
            string allowPath = ToProjectPath(prefix, TraceAllowList.RelativePath);
            if (!plan.HasWork && !allowChanges)
            {
                // Nothing to write: a run after a person edited the documents, or a project without traces. The rescan decides.
                CleanupRecord rescanned = state.cleanup;
                rescanned.findings.Clear();
                rescanned.findings.AddRange(plan.Findings.FindAll(finding => !finding.IsError));
                bool clean = OdinTraceCleanup.Gate(root, guids, allowAfter, rescanned.findings, out TraceScanResult scan);
                rescanned.hitsAfter = scan.UnallowedCount;
                if (rescanned.compileMessages.Count > 0 || EditorUtility.scriptCompilationFailed)
                {
                    clean = false;
                    rescanned.findings.Add(MigrationFinding.Error(StepFindingCodes.CleanupCompileFailed, StepCategories.Cleanup,
                        "The project does not compile after the cleanup; roll back."));
                }

                if (string.IsNullOrEmpty(rescanned.runId) && clean)
                {
                    rescanned.phase = WritePhases.NothingToDo;
                }
                else
                {
                    rescanned.phase = clean ? WritePhases.Passed : WritePhases.Failed;
                }

                StepOutcome rescan = Finish(root, state, GateDomain.Writing, reportOverride);
                if (clean)
                {
                    rescan.Verdict = StepVerdicts.NothingToDo;
                }

                return rescan;
            }

            string runId = BackupStore.NewRunId(root);
            string folder = FileSetBackup.FolderOf(runId, StepName);
            List<string> touched = plan.TouchedPaths();
            List<string> modified = new List<string>();
            foreach (PlannedFile file in plan.Edits)
            {
                modified.Add(file.Path);
            }

            List<string> created = new List<string>();
            if (allowChanges)
            {
                if (File.Exists(MigrationPaths.ToAbsolute(root, allowPath)))
                {
                    touched.Add(allowPath);
                    modified.Add(allowPath);
                }
                else
                {
                    created.Add(allowPath);
                }
            }

            if (!FileSetBackup.TryCreate(root, folder, StepName, runId, touched, modified, created, out FileSetManifest _, problems))
            {
                return StepOutcome.Refuse(StepName, "Cleanup refused: the backup failed, and nothing was written.", problems);
            }

            CleanupRecord record = new CleanupRecord
            {
                phase = WritePhases.Writing,
                runId = runId,
                backupFolder = folder,
                hitsBefore = plan.Scan?.hits.Count ?? 0,
                utc = MigrationClock.Iso(DateTime.UtcNow)
            };

            if (!string.IsNullOrEmpty(state.cleanup.backupFolder) && state.cleanup.phase != WritePhases.RolledBack)
            {
                record.previousBackups.AddRange(state.cleanup.previousBackups);
                record.previousBackups.Add(state.cleanup.backupFolder);
                record.writtenHashes.AddRange(state.cleanup.writtenHashes);
                record.deleted.AddRange(state.cleanup.deleted);
                record.edited.AddRange(state.cleanup.edited);
            }

            state.cleanup = record;
            if (!MigrationStateStore.Save(root, state, problems))
            {
                return StepOutcome.Refuse(StepName, "Cleanup refused: the migration state cannot be saved, and nothing was written.", problems);
            }

            bool useAssetDatabase = driver == CodeTransfer.WindowDriver && !Application.isBatchMode;
            TraceCleanupResult result = OdinTraceCleanup.Apply(plan, useAssetDatabase);
            record.findings.AddRange(plan.Findings.FindAll(finding => !(finding.IsError && accepted.Contains(finding.path))));
            record.findings.AddRange(result.Findings);
            AddUnique(record.deleted, result.Deleted);
            AddUnique(record.edited, result.Written);
            foreach (string path in result.Written)
            {
                if (TransferFiles.TryHash(root, path, out string written, out string _))
                {
                    record.writtenHashes.Add(written + " " + path);
                }
            }
            if (allowChanges)
            {
                if (allowAfter.TryWrite(repositoryRoot, out string writeError))
                {
                    AddUnique(record.edited, new List<string> { allowPath });
                }
                else
                {
                    record.findings.Add(MigrationFinding.Error(StepFindingCodes.GuardFailed, StepCategories.Cleanup, "The allow file cannot be written: " + writeError, allowPath));
                }
            }

            foreach (TraceAllowEntry entry in allowAfter.Entries)
            {
                record.exceptions.Add($"`{entry.glob}`: {entry.reason}");
            }

            foreach (string path in result.Written)
            {
                record.expectsCompile |= path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase) ||
                                         path.EndsWith(".rsp", StringComparison.OrdinalIgnoreCase);
            }

            record.writtenUtcTicks = DateTime.UtcNow.Ticks;
            record.phase = result.Succeeded ? WritePhases.AwaitingReload : WritePhases.Failed;
            MigrationStateStore.Save(root, state, problems);
            if (!result.Succeeded)
            {
                return Finish(root, state, GateDomain.Writing, reportOverride);
            }

            bool watch = useAssetDatabase;
            WriteGate.Arm(Gate, watch);
            if (!record.expectsCompile || !watch)
            {
                // Nothing to compile, or a command-line run that settles at once when no code changed and at the next start otherwise.
                if (!record.expectsCompile)
                {
                    WriteGate.Evaluate(root, state, Gate, Application.isBatchMode, reportOverride);
                    MigrationStateStore.TryLoad(root, out state, problems);
                    return Outcome(state);
                }

                return new StepOutcome(StepName)
                {
                    Verdict = StepVerdicts.Pending,
                    ExitCode = MigrationExitCodes.Pending,
                    Summary = $"Cleanup wrote {StepMarkdown.Plural(result.Written.Count, "file")} and deleted {StepMarkdown.Plural(result.Deleted.Count, "file")}; backup " +
                              $"{folder}. The next editor start compiles them; run the status step to settle."
                };
            }

            return new StepOutcome(StepName)
            {
                Verdict = StepVerdicts.Pending,
                ExitCode = MigrationExitCodes.Pending,
                Summary = $"Cleanup wrote {StepMarkdown.Plural(result.Written.Count, "file")} and deleted {StepMarkdown.Plural(result.Deleted.Count, "file")}; backup {folder}. " +
                          "The editor compiles now, and the rescan decides after it."
            };
        }

        private static GateProgress Settle(string projectRoot, MigrationState state, GateDomain domain, string reportOverride)
        {
            CleanupRecord record = state.cleanup;
            if (record.compileMessages.Count > 0 || EditorUtility.scriptCompilationFailed)
            {
                foreach (CompilerMessageRecord message in record.compileMessages)
                {
                    record.findings.Add(MigrationFinding.Error(StepFindingCodes.CleanupCompileFailed, StepCategories.Cleanup, message.message, message.file, message.line));
                }

                record.findings.Add(MigrationFinding.Error(StepFindingCodes.CleanupCompileFailed, StepCategories.Cleanup, "The project does not compile after the cleanup; roll back."));
            }

            if (OdinTraceScan.TryLocateRepository(projectRoot, out string repositoryRoot, out string _, out string _))
            {
                TraceAllowList.TryLoad(repositoryRoot, out TraceAllowList allow, record.findings);
                OdinTraceCleanup.Gate(projectRoot, state.snapshot.sirenixGuids, allow, record.findings, out TraceScanResult scan);
                record.hitsAfter = scan.UnallowedCount;
            }

            record.phase = record.findings.Exists(finding => finding.IsError) ? WritePhases.Failed : WritePhases.Passed;
            Finish(projectRoot, state, domain, reportOverride);
            return GateProgress.Settled;
        }

        private static StepOutcome Finish(string projectRoot, MigrationState state, GateDomain domain, string reportOverride)
        {
            CleanupRecord record = state.cleanup;
            record.utc = MigrationClock.Iso(DateTime.UtcNow);
            StepMarkdown md = new StepMarkdown();
            md.Heading(1, "Quetz migration: Odin trace cleanup");
            md.Bullet($"Verdict: **{record.phase}**");
            md.Bullet($"Run `{record.runId}`; backup `{record.backupFolder}`{(record.previousBackups.Count > 0 ? $" (earlier: {string.Join(", ", record.previousBackups)})" : string.Empty)}");
            md.Bullet($"Traces before: {StepMarkdown.Number(record.hitsBefore)}; outside the allow file after: {StepMarkdown.Number(record.hitsAfter)}");
            md.Blank();
            md.Heading(2, "Findings");
            md.Findings(record.findings);
            md.Lines("Deleted", record.deleted);
            md.Lines("Edited", record.edited);
            md.Lines("Allowed on purpose", record.exceptions);
            List<MigrationFinding> problems = new List<MigrationFinding>();
            MigrationSteps.TryReadTree(projectRoot, out string head, out string _);
            ReportPaths paths = MigrationReportWriter.WriteStep(projectRoot, ReportKind, Path.GetFileName(projectRoot), head, reportOverride,
                JsonUtility.ToJson(record, true), md.ToString(), problems);
            record.reportPath = paths.Json ?? string.Empty;
            record.findings.AddRange(problems);
            MigrationStateStore.Save(projectRoot, state, problems);
            bool passed = WritePhases.IsDone(record.phase);
            string line = $"[Quetz] Trace cleanup {record.phase}: {StepMarkdown.Plural(record.deleted.Count, "file")} deleted, {StepMarkdown.Plural(record.edited.Count, "file")} edited, " +
                          $"{StepMarkdown.Plural(record.hitsAfter, "trace")} left outside the allow file. Report: {paths.Display}";
            if (passed)
            {
                Debug.Log(line);
            }
            else
            {
                Debug.LogError(line);
            }

            return Outcome(state);
        }

        private static StepOutcome Outcome(MigrationState state)
        {
            CleanupRecord record = state.cleanup;
            bool passed = WritePhases.IsDone(record.phase);
            StepOutcome outcome = new StepOutcome(StepName)
            {
                Verdict = record.phase == WritePhases.NothingToDo ? StepVerdicts.NothingToDo : passed ? StepVerdicts.Passed : StepVerdicts.Failed,
                ExitCode = passed ? MigrationExitCodes.Passed : MigrationExitCodes.Failed,
                Report = new ReportPaths(string.IsNullOrEmpty(record.reportPath) ? null : record.reportPath, string.IsNullOrEmpty(record.reportPath) ? null : MigrationReportWriter.MarkdownOf(record.reportPath)),
                Summary = $"Trace cleanup {record.phase}: {StepMarkdown.Plural(record.deleted.Count, "file")} deleted, {StepMarkdown.Plural(record.edited.Count, "file")} edited, " +
                          $"{StepMarkdown.Plural(record.exceptions.Count, "allowed entry")}, {StepMarkdown.Plural(record.hitsAfter, "trace")} left. Report: {record.reportPath}"
            };

            outcome.Findings.AddRange(record.findings);
            return outcome;
        }

        private static string ToProjectPath(string prefix, string repositoryPath)
        {
            if (string.IsNullOrEmpty(prefix))
            {
                return repositoryPath;
            }

            int depth = prefix.TrimEnd('/').Split('/').Length;
            string up = string.Empty;
            for (int i = 0; i < depth; i++)
            {
                up += "../";
            }

            return up + repositoryPath;
        }

        private static void AddUnique(List<string> into, List<string> items)
        {
            foreach (string item in items)
            {
                if (!into.Contains(item))
                {
                    into.Add(item);
                }
            }
        }
    }
}