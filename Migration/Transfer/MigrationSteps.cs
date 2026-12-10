using System.Collections.Generic;
using System.Globalization;
using System.Text;
using PD.QuetzInspector.Migration.Analysis;
using PD.QuetzInspector.Migration.Context;
using PD.QuetzInspector.Migration.Reports;
using PD.QuetzInspector.Migration.State;
using PD.QuetzInspector.Migration.Steps;

namespace PD.QuetzInspector.Migration.Transfer
{
    /// <summary>
    /// The steps the window and the command line share: Analyze with its report and record, settling a pending gate, and the
    /// player-scripts check. The code transfer and the rollback are <see cref="CodeTransfer"/> and <see cref="Rollback"/>.
    /// </summary>
    internal static class MigrationSteps
    {
        public const string AnalyzeStep = "analyze";
        public const string StatusStep = "status";

        /// <summary>Runs Analyze, writes its Markdown and JSON reports and records the run in state.json.</summary>
        public static StepOutcome Analyze(string reportOverride)
        {
            AnalysisResult result = AnalysisRunner.Run();
            string root = MigrationContextCapture.ProjectRoot;
            List<MigrationFinding> problems = new List<MigrationFinding>();

            // The assets: no YAML may point at Odin's files or name its types, or the removal would lose those references.
            List<MigrationFinding> assets = new List<MigrationFinding>();
            AssetScanBridge.Run(root, assets);
            MergeInto(result.findings, assets, ref result.errors, ref result.warnings, ref result.infos);
            ReportPaths paths = MigrationReportWriter.WriteAnalyze(root, result, reportOverride, problems);
            if (!paths.Written)
            {
                // A run whose report is lost fails: the record, the window's row and its findings say so, and why.
                MergeInto(result.findings, problems, ref result.errors, ref result.warnings, ref result.infos);
            }

            if (MigrationStateStore.TryLoad(root, out MigrationState state, problems))
            {
                state.analyze = result.ToRecord(paths.Json ?? string.Empty);
                state.packageVersion = result.packageVersion;
                MigrationStateStore.Save(root, state, problems);
            }

            bool passed = result.Passed && paths.Written;
            StepOutcome outcome = new StepOutcome(AnalyzeStep)
            {
                Verdict = passed ? StepVerdicts.Passed : StepVerdicts.Failed,
                ExitCode = passed ? MigrationExitCodes.Passed : MigrationExitCodes.Failed,
                Report = paths,
                Analysis = result,
                Summary = $"Analyze {(result.Passed ? "passed" : "failed")}: {Plural(result.errors, "error")}, {Plural(result.warnings, "warning")}, " +
                          $"{Number(result.infos)} info; {Plural(result.filesPlanned, "file")} to rewrite ({Plural(result.editsPlanned, "edit")}) of " +
                          $"{Number(result.filesScanned)} scanned in {Number(result.durationMilliseconds)} ms. Report: {paths.Display}"
            };

            outcome.Findings.AddRange(problems);
            outcome.Findings.AddRange(result.findings);
            return outcome;
        }

        /// <summary>
        /// Settles a pending gate as far as possible in a command-line run, which starts after the editor compiled the project's
        /// scripts, and describes the state.
        /// </summary>
        public static StepOutcome Status(string reportOverride)
        {
            string root = MigrationContextCapture.ProjectRoot;
            List<MigrationFinding> problems = new List<MigrationFinding>();
            if (!MigrationStateStore.TryLoad(root, out MigrationState state, problems))
            {
                StepOutcome unreadable = StepOutcome.Refuse(StatusStep, "Status: the migration state cannot be read.", problems);
                unreadable.ExitCode = MigrationExitCodes.CouldNotStart;
                return unreadable;
            }

            CompileGate.Evaluate(root, state, true, reportOverride);

            // The exit code follows what state.json holds, not what this run decided: a verdict that could not be saved is not settled.
            List<MigrationFinding> reloadProblems = new List<MigrationFinding>();
            string decided = state.code.phase;
            if (MigrationStateStore.TryLoad(root, out MigrationState saved, reloadProblems))
            {
                state = saved;
            }

            // The writes after the code transfer settle the same way: this run starts after the editor compiled without them.
            foreach (WriteGateSpec spec in new[] { OdinRemoval.Gate, TraceCleanupStep.Gate })
            {
                if (WritePhases.IsPending(spec.Record(state).Phase))
                {
                    WriteGate.Evaluate(root, state, spec, true, null);
                    if (MigrationStateStore.TryLoad(root, out MigrationState settled, reloadProblems))
                    {
                        state = settled;
                    }
                }
            }

            CodeTransferRecord record = state.code;
            int exitCode = Worst(MigrationExitCodes.OfPhase(record.phase), Worst(ExitOfWrite(state.removal.phase), ExitOfWrite(state.cleanup.phase)));
            if (record.phase != decided)
            {
                reloadProblems.Add(MigrationFinding.Error(MigrationFindingCodes.StateFileFailed, MigrationCategories.Transfer,
                    $"The gate decided \"{decided}\", but state.json still holds \"{record.phase}\"; run the status step again.", MigrationPaths.StateFile));
                exitCode = MigrationExitCodes.Failed;
            }

            bool treeRead = TryReadTree(root, out string head, out string porcelainHash);
            StepOutcome outcome = new StepOutcome(StatusStep)
            {
                ExitCode = exitCode,
                Verdict = exitCode == MigrationExitCodes.Passed ? StepVerdicts.Passed : exitCode == MigrationExitCodes.Pending ? StepVerdicts.Pending : StepVerdicts.Failed,
                Report = new ReportPaths(NullIfEmpty(record.reportPath), NullIfEmpty(MigrationReportWriter.MarkdownOf(record.reportPath))),
                Summary = Describe(state, treeRead ? head : null, porcelainHash)
            };

            outcome.Findings.AddRange(reloadProblems);
            outcome.Findings.AddRange(record.findings);
            return outcome;
        }

        /// <summary>
        /// Compiles the Android player scripts, writes the report and records the result in state.json, with the HEAD, working
        /// tree and code transfer it compiled, so a later change shows the result as stale.
        /// </summary>
        public static StepOutcome PlayerScripts(string reportOverride)
        {
            string root = MigrationContextCapture.ProjectRoot;
            TryReadTree(root, out string head, out string porcelainHash);
            PlayerScriptsReport report = PlayerScriptsCheck.Run(root);
            List<MigrationFinding> problems = new List<MigrationFinding>();
            ReportPaths paths = MigrationReportWriter.WritePlayerScripts(root, report, reportOverride, problems);
            if (!paths.Written)
            {
                // As for Analyze: a check whose report is lost fails, and the record and the window's findings say why.
                int infos = 0;
                MergeInto(report.findings, problems, ref report.errors, ref report.warnings, ref infos);
                if (report.status == PlayerScriptsCheck.PassedStatus)
                {
                    report.status = PlayerScriptsCheck.FailedStatus;
                }
            }

            if (MigrationStateStore.TryLoad(root, out MigrationState state, problems))
            {
                state.playerScripts = new PlayerScriptsRecord
                {
                    status = report.status,
                    errors = report.errors,
                    reportPath = paths.Json ?? string.Empty,
                    utc = report.generatedUtc,
                    head = head,
                    porcelainHash = porcelainHash,
                    codeRunId = state.code.runId,
                    codePhase = state.code.phase
                };

                MigrationStateStore.Save(root, state, problems);
            }

            bool passed = report.status == PlayerScriptsCheck.PassedStatus;
            StepOutcome outcome = new StepOutcome(PlayerScriptsCheck.StepName)
            {
                Verdict = passed ? StepVerdicts.Passed : report.status == PlayerScriptsCheck.UnavailableStatus ? StepVerdicts.Unavailable : StepVerdicts.Failed,
                ExitCode = passed ? MigrationExitCodes.Passed :
                    report.status == PlayerScriptsCheck.UnavailableStatus ? MigrationExitCodes.CouldNotStart : MigrationExitCodes.Failed,
                Report = paths,
                PlayerScripts = report,
                Summary = $"{PlayerScriptsCheck.TargetName} player scripts {report.status}: {Plural(report.errors, "error")}, {Plural(report.warnings, "warning")}, " +
                          $"{Plural(report.assemblies.Count, "assembly", "assemblies")} in {Number(report.durationMilliseconds)} ms. Report: {paths.Display}"
            };

            outcome.Findings.AddRange(problems);
            outcome.Findings.AddRange(report.findings);
            return outcome;
        }

        /// <summary>
        /// A multi-line description of the recorded steps, for the command line's status step. With the current HEAD and porcelain
        /// hash (a null HEAD when git cannot tell), a player-scripts result that compiled other code is marked stale.
        /// </summary>
        public static string Describe(MigrationState state, string currentHead, string currentPorcelainHash)
        {
            StringBuilder text = new StringBuilder();
            AnalyzeRecord analyze = state.analyze;
            text.Append("Analyze: ").Append(string.IsNullOrEmpty(analyze.status) ? "not run" : analyze.status);
            if (!string.IsNullOrEmpty(analyze.status))
            {
                text.Append($" at {Short(analyze.head)} ({Plural(analyze.errors, "error")}, {Plural(analyze.warnings, "warning")}, {Plural(analyze.filesPlanned, "file")} " +
                            $"planned, {analyze.utc}); report {analyze.reportPath}");
            }

            text.Append('\n');
            CodeTransferRecord code = state.code;
            text.Append("Code transfer: ").Append(string.IsNullOrEmpty(code.phase) ? "none" : code.phase);
            if (!string.IsNullOrEmpty(code.phase))
            {
                FindingCounts.Count(code.findings, out int errors, out int warnings, out int infos);
                text.Append($" (run {code.runId} from the {code.driver}, branch {code.branch} at {Short(code.head)}, {Plural(code.files.Count, "file")}, written " +
                            $"{MigrationClock.IsoFromTicks(code.writtenUtcTicks)}, compilation finished {Or(MigrationClock.IsoFromTicks(code.compileFinishedUtcTicks), "-")}, " +
                            $"{Plural(code.compileMessages.Count, "compiler error")}, {Plural(errors, "error")}, {Plural(warnings, "warning")}, {Number(infos)} info); " +
                            $"backup {code.backupFolder}; report {Or(code.reportPath, "-")}");
            }

            text.Append('\n');
            text.Append("Snapshot: ").Append(Or(state.snapshot.status, "not run"));
            if (!string.IsNullOrEmpty(state.snapshot.status))
            {
                text.Append($" at {Short(state.snapshot.head)} (Odin golden master {Or(state.snapshot.odinDumpStatus, "-")}); report {Or(state.snapshot.reportPath, "-")}");
            }

            text.Append('\n');
            text.Append("Remove Odin: ").Append(Or(state.removal.phase, "not run"));
            if (!string.IsNullOrEmpty(state.removal.runId))
            {
                text.Append($" (run {state.removal.runId}, {Plural(state.removal.removedFiles, "file")}, {Plural(state.removal.removedDefines.Count, "define")}); backup " +
                            $"{state.removal.backupFolder}; report {Or(state.removal.reportPath, "-")}");
            }

            text.Append('\n');
            text.Append("Verify: ").Append(Or(state.verify.status, "not run"));
            if (!string.IsNullOrEmpty(state.verify.status))
            {
                text.Append($" (audit {(state.verify.auditEqual ? "equal" : "differs")}, golden master {Or(state.verify.goldenMasterStatus, "-")}, Inspect All " +
                            $"{Or(state.verify.inspectAllStatus, "-")}, {Plural(state.verify.unexpectedChanges.Count, "unexpected change")}); report {Or(state.verify.reportPath, "-")}");
            }

            text.Append('\n');
            text.Append("Trace cleanup: ").Append(Or(state.cleanup.phase, "not run"));
            if (!string.IsNullOrEmpty(state.cleanup.runId))
            {
                text.Append($" ({Plural(state.cleanup.deleted.Count, "file")} deleted, {Plural(state.cleanup.edited.Count, "file")} edited, {Plural(state.cleanup.exceptions.Count, "exception")}); " +
                            $"report {Or(state.cleanup.reportPath, "-")}");
            }

            text.Append('\n');
            text.Append("Guard: ").Append(Or(state.guard.status, "not run"));
            if (!string.IsNullOrEmpty(state.guard.status))
            {
                text.Append($" ({string.Join(", ", state.guard.created)}); report {Or(state.guard.reportPath, "-")}");
            }

            text.Append('\n');
            PlayerScriptsRecord player = state.playerScripts;
            text.Append("Player scripts: ").Append(string.IsNullOrEmpty(player.status) ? "not run" : $"{player.status} ({Plural(player.errors, "error")}, {player.utc}); " +
                                                                                                   $"report {player.reportPath}");
            if (!string.IsNullOrEmpty(player.status) && currentHead != null && !player.IsCurrent(currentHead, currentPorcelainHash, code))
            {
                text.Append("; stale: HEAD, the working tree or the code transfer changed since, so run it again");
            }

            return text.ToString();
        }

        /// <summary>HEAD and the porcelain hash of the working tree; false, with empty values, when git cannot tell.</summary>
        public static bool TryReadTree(string projectRoot, out string head, out string porcelainHash)
        {
            GitRepository git = new GitRepository(projectRoot);
            porcelainHash = string.Empty;
            if (!git.TryGetHead(out head, out string _) || !git.TryGetPrefix(out string prefix, out string _) ||
                !git.TryGetStatus(prefix, out GitStatus status, out string _))
            {
                return false;
            }

            porcelainHash = status.Hash;
            return true;
        }

        // Adds a step's own problems, such as a report that could not be written, to the findings it reports and counts them.
        private static void MergeInto(List<MigrationFinding> findings, List<MigrationFinding> problems, ref int errors, ref int warnings, ref int infos)
        {
            FindingCounts.Count(problems, out int addedErrors, out int addedWarnings, out int addedInfos);
            findings.AddRange(problems);
            errors += addedErrors;
            warnings += addedWarnings;
            infos += addedInfos;
            problems.Clear();
        }

        private static int ExitOfWrite(string phase)
        {
            return WritePhases.IsPending(phase) ? MigrationExitCodes.Pending : phase == WritePhases.Failed ? MigrationExitCodes.Failed : MigrationExitCodes.Passed;
        }

        // Failed outranks pending, which outranks passed.
        private static int Worst(int a, int b)
        {
            int Rank(int code) => code == MigrationExitCodes.Failed ? 2 : code == MigrationExitCodes.Pending ? 1 : 0;
            return Rank(a) >= Rank(b) ? a : b;
        }

        private static string NullIfEmpty(string value)
        {
            return string.IsNullOrEmpty(value) ? null : value;
        }

        private static string Or(string value, string fallback)
        {
            return string.IsNullOrEmpty(value) ? fallback : value;
        }

        private static string Short(string hash)
        {
            return TransferFiles.Short(hash);
        }

        private static string Number(long value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private static string Plural(long count, string noun)
        {
            return Plural(count, noun, noun + "s");
        }

        private static string Plural(long count, string noun, string plural)
        {
            return $"{Number(count)} {(count == 1 ? noun : plural)}";
        }
    }
}