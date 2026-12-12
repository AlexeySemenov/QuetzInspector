using System;
using System.Collections.Generic;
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

namespace PD.QuetzInspector.Migration.Steps
{
    /// <summary>Options of the verify step.</summary>
    internal sealed class VerifyOptions
    {
        /// <summary>
        /// The project's golden-master allowlist, the rows a person decided; default Library/QuetzInspector/Migration/gm-allow.tsv when it
        /// exists. The compare adds the rows it generates from the two dumps (after/gm-allow-generated.tsv).
        /// </summary>
        public string AllowPath;

        /// <summary>The expected heals for Inspect All; default Library/QuetzInspector/Migration/heals.tsv when it exists.</summary>
        public string HealsPath;

        /// <summary>
        /// Console errors of the machine or the project that the migration does not cause, one substring per line (# comments); default
        /// Library/QuetzInspector/Migration/console-allow.txt when it exists.
        /// </summary>
        public string ConsoleAllowPath;

        /// <summary>
        /// The compare's phase: by default the compare's own (GoldenMasterDiffOptions.DefaultPhase, 6), which gates lists, managed references
        /// and inline editors too and refuses P6 and FIX allowlist rows; 4 keeps those rows; 2 and 3 are the earlier phases' modes, which
        /// leave entries with collections out of the gate.
        /// </summary>
        public int GoldenMasterPhase = GoldenMasterDiffOptions.DefaultPhase;

        public string ReportOverride;
    }

    /// <summary>
    /// Step 5, once Odin is gone: the reference audit again and its comparison with the snapshot, the code level from a fresh
    /// Analyze, the Quetz golden master and its tolerant diff against Odin's (scope gate, the phase given), Inspect All, and the
    /// classes of git status. The drawing checks need an interactive editor; a batch run does the rest and reports them as not run.
    /// </summary>
    internal static class VerifyStep
    {
        public const string StepName = "verify";
        public const string ReportKind = "verify";
        public const string AfterFolder = MigrationPaths.LibraryFolder + "/after";
        public const string AuditFile = AfterFolder + "/audit.json.gz";
        public const string QuetzDumpFile = AfterFolder + "/quetz-gm.jsonl.gz";
        public const string DiffStem = AfterFolder + "/gm-diff";
        public const string GeneratedAllowFile = AfterFolder + "/gm-allow-generated.tsv";
        public const string InspectAllStem = AfterFolder + "/inspectall";
        public const string DefaultAllowFile = MigrationPaths.LibraryFolder + "/gm-allow.tsv";
        public const string DefaultHealsFile = MigrationPaths.LibraryFolder + "/heals.tsv";
        public const string DefaultConsoleAllowFile = MigrationPaths.LibraryFolder + "/console-allow.txt";
        public const string Passed = "passed";
        public const string Failed = "failed";
        public const string Skipped = "skipped";

        private static Action<StepOutcome> pendingCompletion;

        public static bool IsRunning => pendingCompletion != null;

        /// <summary>What the golden-master compare covers at <paramref name="phase"/>, as the reports say it; 0 when it did not run.</summary>
        public static string GoldenMasterScope(int phase)
        {
            if (phase <= 0)
            {
                return "scope gate";
            }

            string entries = phase >= 4
                ? "every entry, lists, managed references and inline editors included"
                : "entries without lists, managed references or inline editors";
            return $"phase {StepMarkdown.Number(phase)}, scope gate: {entries}";
        }

        /// <summary>Returns the outcome when it ended at once; null while a drawing check runs, and <paramref name="completed"/> then gets it.</summary>
        public static StepOutcome Run(VerifyOptions options, Action<StepOutcome> completed)
        {
            string root = MigrationContextCapture.ProjectRoot;
            List<MigrationFinding> problems = new List<MigrationFinding>();
            if (IsRunning || SnapshotStep.IsRunning)
            {
                problems.Add(MigrationFinding.Error(MigrationFindingCodes.JobRunning, StepCategories.Verify, "A snapshot or a verify is already running."));
                return StepOutcome.Refuse(StepName, "Verify refused: a step is running.", problems);
            }

            if (!MigrationStateStore.TryLoad(root, out MigrationState state, problems))
            {
                return StepOutcome.Refuse(StepName, "Verify refused: the migration state cannot be read.", problems);
            }

            OdinPresence presence = OdinPresence.Read(root, problems);
            if (state.snapshot.status != StepStatuses.Passed)
            {
                if (!presence.IsPresent)
                {
                    return new StepOutcome(StepName)
                    {
                        Verdict = StepVerdicts.NothingToDo,
                        ExitCode = MigrationExitCodes.Passed,
                        Summary = "Verify: nothing to do; Odin is not installed and no snapshot was taken here, so there is nothing to compare."
                    };
                }

                problems.Add(MigrationFinding.Error(StepFindingCodes.StepOrder, StepCategories.Verify, "No snapshot before; take it first, while Odin is installed."));
                return StepOutcome.Refuse(StepName, "Verify refused: no snapshot.", problems);
            }

            // A re-run after the migration was committed: Odin is gone, verify passed on the tree before the commit, HEAD moved on.
            MigrationSteps.TryReadTree(root, out string currentHead, out string _);
            if (!presence.IsPresent && state.verify.status == StepStatuses.Passed && !string.IsNullOrEmpty(currentHead) &&
                !string.Equals(currentHead, state.verify.head, StringComparison.Ordinal))
            {
                return new StepOutcome(StepName)
                {
                    Verdict = StepVerdicts.NothingToDo,
                    ExitCode = MigrationExitCodes.Passed,
                    Summary = $"Verify: nothing to do; the migration verified at {TransferFiles.Short(state.verify.head)} is committed since."
                };
            }

            if (presence.IsPresent || state.removal.phase != WritePhases.Passed)
            {
                problems.Add(MigrationFinding.Error(StepFindingCodes.StepOrder, StepCategories.Verify,
                    $"Odin must be removed and the removal settled first (removal phase \"{state.removal.phase}\", Odin {(presence.IsPresent ? "still present" : "absent")})."));
                return StepOutcome.Refuse(StepName, "Verify refused: Odin is not removed yet.", problems);
            }

            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorUtility.scriptCompilationFailed)
            {
                problems.Add(MigrationFinding.Error(MigrationFindingCodes.EditorBusy, StepCategories.Verify,
                    "The editor is compiling, importing, or the scripts do not compile; verify needs a clean, idle editor."));
                return StepOutcome.Refuse(StepName, "Verify refused: the editor is busy or the scripts do not compile.", problems);
            }

            bool draw = !Application.isBatchMode;
            if (draw && !GoldenMasterEnvironment.CanStartDump())
            {
                problems.Add(MigrationFinding.Error(MigrationFindingCodes.EditorBusy, StepCategories.Verify,
                    "The drawing checks cannot start now (see the console): leave play mode, wait for imports, save or discard scene changes."));
                return StepOutcome.Refuse(StepName, "Verify refused: the editor is busy.", problems);
            }

            MigrationSteps.TryReadTree(root, out string head, out string _);
            VerifyRecord record = new VerifyRecord { status = StepStatuses.Running, head = head, utc = MigrationClock.Iso(DateTime.UtcNow) };
            state.verify = record;
            MigrationStateStore.Save(root, state, problems);

            AnalysisResult analysis = AnalysisRunner.Run();
            string auditPath = MigrationPaths.ToAbsolute(root, AuditFile);
            if (AuditBridge.Capture(root, state.snapshot.odinInstallRoots, analysis, auditPath, record.findings, out string _))
            {
                record.auditPath = AuditFile;
                record.auditEqual = AuditBridge.Compare(MigrationPaths.ToAbsolute(root, state.snapshot.auditPath), auditPath, record.findings, out string summary);
                record.auditSummary = summary;
            }

            if (!record.auditEqual && !record.findings.Exists(finding => finding.IsError))
            {
                record.findings.Add(MigrationFinding.Error(StepFindingCodes.AuditDiffers, StepCategories.Verify,
                    "The reference audit after the migration could not be taken or compared with the snapshot; see the findings above."));
            }

            MigrationStateStore.Save(root, state, problems);
            if (!draw)
            {
                record.goldenMasterStatus = Skipped;
                record.inspectAllStatus = Skipped;
                record.findings.Add(MigrationFinding.Warning(StepFindingCodes.NeedsInteractiveEditor, StepCategories.Verify,
                    "The golden master and Inspect All need an interactive editor and were not run; run verify without -batchmode to check the drawing."));
                return Finish(root, state, options);
            }

            pendingCompletion = completed ?? (outcome => { });
            StartGoldenMaster(root, state, options);
            return null;
        }

        /// <summary>After a domain load: a verify that was running when the domain went away is marked interrupted.</summary>
        public static void MarkInterrupted(string projectRoot, MigrationState state)
        {
            if (state.verify.status != StepStatuses.Running || IsRunning)
            {
                return;
            }

            state.verify.status = StepStatuses.Interrupted;
            state.verify.findings.Add(MigrationFinding.Error(StepFindingCodes.Interrupted, StepCategories.Verify,
                "Verify was interrupted by a domain reload or an editor restart; run it again."));
            MigrationStateStore.Save(projectRoot, state, new List<MigrationFinding>());
        }

        private static void StartGoldenMaster(string root, MigrationState state, VerifyOptions options)
        {
            if (state.snapshot.odinDumpStatus != SnapshotStep.DumpWritten)
            {
                state.verify.goldenMasterStatus = Skipped;
                state.verify.findings.Add(MigrationFinding.Warning(StepFindingCodes.GoldenMasterSkipped, StepCategories.Verify,
                    "The snapshot holds no Odin golden master, so no drawing was compared."));
                MigrationStateStore.Save(root, state, new List<MigrationFinding>());
                StartInspectAll(root, options);
                return;
            }

            string dumpPath = MigrationPaths.ToAbsolute(root, QuetzDumpFile);
            QuetzGoldenMasterDumper.StartForMigration(dumpPath, code => Guarded(() => OnQuetzDumped(root, options, code)));
        }

        private static void OnQuetzDumped(string root, VerifyOptions options, int code)
        {
            List<MigrationFinding> problems = new List<MigrationFinding>();
            if (!MigrationStateStore.TryLoad(root, out MigrationState state, problems))
            {
                Complete(StepOutcome.Refuse(StepName, "Verify failed: the migration state cannot be read.", problems));
                return;
            }

            VerifyRecord record = state.verify;
            if (code != 0)
            {
                record.goldenMasterStatus = Failed;
                record.findings.Add(MigrationFinding.Error(StepFindingCodes.GoldenMasterFailed, StepCategories.Verify,
                    $"The Quetz golden master failed or was cancelled (exit {code}); see the console."));
            }
            else
            {
                record.quetzDumpPath = QuetzDumpFile;
                Compare(root, state, options);
            }

            MigrationStateStore.Save(root, state, problems);
            StartInspectAll(root, options);
        }

        private static void Compare(string root, MigrationState state, VerifyOptions options)
        {
            VerifyRecord record = state.verify;
            string allow = options.AllowPath;
            if (string.IsNullOrEmpty(allow) && File.Exists(MigrationPaths.ToAbsolute(root, DefaultAllowFile)))
            {
                allow = DefaultAllowFile;
            }

            // The rows of the departures the dumps themselves show (Q28, D13, D17, D18, D21, D25) are generated beside the project's own
            // allowlist, so gm-allow.tsv holds only what a person decided.
            GoldenMasterDiffOptions diff = new GoldenMasterDiffOptions
            {
                OdinPath = MigrationPaths.ToAbsolute(root, state.snapshot.odinDumpPath),
                QuetzPath = MigrationPaths.ToAbsolute(root, QuetzDumpFile),
                Scope = GoldenMasterDiffOptions.ScopeGate,
                AllowPath = string.IsNullOrEmpty(allow) ? null : MigrationPaths.ToAbsolute(root, allow),
                GenerateAllow = true,
                GeneratedAllowPath = MigrationPaths.ToAbsolute(root, GeneratedAllowFile),
                ReportStem = MigrationPaths.ToAbsolute(root, DiffStem)
            };

            diff.Phase = options.GoldenMasterPhase;
            record.goldenMasterPhase = options.GoldenMasterPhase;
            int exit = GoldenMasterDiff.Run(diff, out string stem);
            record.diffReportPath = string.IsNullOrEmpty(stem) ? string.Empty : DiffStem + ".md";
            record.goldenMasterStatus = exit == 0 ? Passed : Failed;
            if (exit != 0)
            {
                record.findings.Add(MigrationFinding.Error(StepFindingCodes.GoldenMasterFailed, StepCategories.Verify,
                    $"The golden master of Quetz differs from Odin's (compare exit {exit}, phase {options.GoldenMasterPhase}, scope gate); see {record.diffReportPath}." +
                    (string.IsNullOrEmpty(allow) ? string.Empty : $" Allowlist: {allow}.")));
            }
        }

        private static void StartInspectAll(string root, VerifyOptions options)
        {
            string heals = options.HealsPath;
            if (string.IsNullOrEmpty(heals) && File.Exists(MigrationPaths.ToAbsolute(root, DefaultHealsFile)))
            {
                heals = DefaultHealsFile;
            }

            QuetzInspectAll.StartForMigration(MigrationPaths.ToAbsolute(root, InspectAllStem), string.IsNullOrEmpty(heals) ? null : MigrationPaths.ToAbsolute(root, heals),
                code => Guarded(() => OnInspected(root, options, code)));
        }

        private static void OnInspected(string root, VerifyOptions options, int code)
        {
            List<MigrationFinding> problems = new List<MigrationFinding>();
            if (!MigrationStateStore.TryLoad(root, out MigrationState state, problems))
            {
                Complete(StepOutcome.Refuse(StepName, "Verify failed: the migration state cannot be read.", problems));
                return;
            }

            VerifyRecord record = state.verify;
            record.inspectAllReportPath = InspectAllStem + ".md";
            record.inspectAllStatus = code == 0 ? Passed : Failed;
            if (code == 1 && OnlyKnownConsoleErrors(root, options, out int known))
            {
                record.inspectAllStatus = Passed;
                record.findings.Add(MigrationFinding.Warning(StepFindingCodes.InspectAllFindings, StepCategories.Verify,
                    $"Inspect All found nothing but {StepMarkdown.Plural(known, "console error")} the console allow file lists as the machine's or the project's own; " +
                    $"see {record.inspectAllReportPath}."));
            }
            else if (code != 0)
            {
                record.findings.Add(MigrationFinding.Error(StepFindingCodes.InspectAllFindings, StepCategories.Verify,
                    $"Inspect All reported findings or did not complete (exit {code}); see {record.inspectAllReportPath}."));
            }

            Complete(Finish(root, state, options));
        }

        // The boundary of a callback from the drawing host: whatever escapes ends the step failed, so the caller always hears of it.
        private static void Guarded(Action action)
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                Complete(StepOutcome.Refuse(StepName, "Verify failed: " + exception.Message, null));
            }
        }

        // True when every finding of Inspect All is a count of console errors and every console error contains a listed substring.
        private static bool OnlyKnownConsoleErrors(string root, VerifyOptions options, out int known)
        {
            known = 0;
            string allowPath = options.ConsoleAllowPath;
            if (string.IsNullOrEmpty(allowPath) && File.Exists(MigrationPaths.ToAbsolute(root, DefaultConsoleAllowFile)))
            {
                allowPath = DefaultConsoleAllowFile;
            }

            if (string.IsNullOrEmpty(allowPath))
            {
                return false;
            }

            List<string> patterns = new List<string>();
            string json;
            try
            {
                foreach (string line in File.ReadAllLines(MigrationPaths.ToAbsolute(root, allowPath)))
                {
                    string pattern = line.Trim();
                    if (pattern.Length > 0 && !pattern.StartsWith("#", StringComparison.Ordinal))
                    {
                        patterns.Add(pattern);
                    }
                }

                json = File.ReadAllText(MigrationPaths.ToAbsolute(root, InspectAllStem + ".json"));
            }
            catch (Exception exception) when (TransferFiles.IsFileError(exception))
            {
                return false;
            }

            // The report is written by hand, not by JsonUtility; only its completion flag and two string arrays are read here.
            List<string> findings = ReadStringArray(json, "findings");
            List<string> consoleMessages = ReadStringArray(json, "consoleMessages");
            if (json.IndexOf("\"completed\":true", StringComparison.Ordinal) < 0 || patterns.Count == 0 || findings == null || consoleMessages == null)
            {
                return false;
            }

            foreach (string finding in findings)
            {
                if (finding.IndexOf(" console error(s)", StringComparison.Ordinal) < 0)
                {
                    return false;
                }
            }

            foreach (string message in consoleMessages)
            {
                if (!patterns.Exists(pattern => message.IndexOf(pattern, StringComparison.Ordinal) >= 0))
                {
                    return false;
                }
            }

            known = consoleMessages.Count;
            return true;
        }

        // The strings of the top-level array "name"; null when it is missing or malformed. JSON escapes are decoded.
        private static List<string> ReadStringArray(string json, string name)
        {
            string key = "\"" + name + "\":[";
            int at = json.IndexOf(key, StringComparison.Ordinal);
            if (at < 0)
            {
                return null;
            }

            List<string> values = new List<string>();
            int i = at + key.Length;
            while (i < json.Length)
            {
                char c = json[i];
                if (c == ']')
                {
                    return values;
                }

                if (c == ',' || char.IsWhiteSpace(c))
                {
                    i++;
                    continue;
                }

                if (c != '"')
                {
                    return null;
                }

                StringBuilder value = new StringBuilder();
                i++;
                while (i < json.Length && json[i] != '"')
                {
                    if (json[i] == '\\' && i + 1 < json.Length)
                    {
                        i++;
                        char escaped = json[i];
                        if (escaped == 'u' && i + 4 < json.Length &&
                            int.TryParse(json.Substring(i + 1, 4), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out int code))
                        {
                            value.Append((char)code);
                            i += 4;
                        }
                        else
                        {
                            value.Append(escaped == 'n' ? '\n' : escaped == 't' ? '\t' : escaped == 'r' ? '\r' : escaped);
                        }
                    }
                    else
                    {
                        value.Append(json[i]);
                    }

                    i++;
                }

                values.Add(value.ToString());
                i++;
            }

            return null;
        }

        private static void Complete(StepOutcome outcome)
        {
            Action<StepOutcome> callback = pendingCompletion;
            pendingCompletion = null;
            callback?.Invoke(outcome);
        }

        private static StepOutcome Finish(string root, MigrationState state, VerifyOptions options)
        {
            VerifyRecord record = state.verify;
            List<MigrationFinding> problems = new List<MigrationFinding>();
            GitStatus status = GateSettlement.ReadStatus(root, out string _, problems);
            record.findings.AddRange(problems);
            if (status != null)
            {
                record.gitStatus = GitStatusClasses.Classify(root, status, state, record.findings);
                record.unexpectedChanges = record.gitStatus.FindAll(line => line.StartsWith(GitStatusClasses.Unexpected + ":", StringComparison.Ordinal));
            }

            bool passed = !record.findings.Exists(finding => finding.IsError);
            record.status = passed ? StepStatuses.Passed : StepStatuses.Failed;
            record.utc = MigrationClock.Iso(DateTime.UtcNow);
            ReportPaths paths = WriteReport(root, state, options, problems);
            record.reportPath = paths.Json ?? string.Empty;
            MigrationStateStore.Save(root, state, problems);
            StepOutcome outcome = new StepOutcome(StepName)
            {
                Verdict = passed ? StepVerdicts.Passed : StepVerdicts.Failed,
                ExitCode = passed ? MigrationExitCodes.Passed : MigrationExitCodes.Failed,
                Report = paths,
                Summary = $"Verify {record.status}: audit {(record.auditEqual ? "equal" : "DIFFERS")} ({record.auditSummary}); golden master " +
                          $"{record.goldenMasterStatus}; Inspect All {record.inspectAllStatus}; {StepMarkdown.Plural(record.unexpectedChanges.Count, "unexpected change")} " +
                          $"in git status. Report: {paths.Display}"
            };

            outcome.Findings.AddRange(problems);
            outcome.Findings.AddRange(record.findings);
            return outcome;
        }

        private static ReportPaths WriteReport(string root, MigrationState state, VerifyOptions options, List<MigrationFinding> problems)
        {
            VerifyRecord record = state.verify;
            StepMarkdown md = new StepMarkdown();
            md.Heading(1, "Quetz migration: verify after");
            md.Bullet($"Verdict: **{record.status}** at `{TransferFiles.Short(record.head)}`");
            md.Bullet($"Reference audit: **{(record.auditEqual ? "equal" : "differs")}** ({record.auditSummary}); before `{state.snapshot.auditPath}`, after `{record.auditPath}`");
            md.Bullet($"Golden master: {record.goldenMasterStatus} ({GoldenMasterScope(record.goldenMasterPhase)}); diff `{record.diffReportPath}`" +
                (string.IsNullOrEmpty(record.diffReportPath) ? string.Empty : $"; generated allow rows `{GeneratedAllowFile}`"));
            md.Bullet($"Inspect All: {record.inspectAllStatus}; report `{record.inspectAllReportPath}`");
            md.Bullet($"Unexpected changes in git status: {StepMarkdown.Number(record.unexpectedChanges.Count)}");
            md.Blank();
            md.Heading(2, "Findings");
            md.Findings(record.findings);
            AuditBridge.AppendComparison(MigrationPaths.ToAbsolute(root, state.snapshot.auditPath), MigrationPaths.ToAbsolute(root, record.auditPath), md);
            md.Lines("git status, by class", record.gitStatus);
            return MigrationReportWriter.WriteStep(root, ReportKind, Path.GetFileName(root), record.head, options.ReportOverride, JsonUtility.ToJson(record, true),
                md.ToString(), problems);
        }
    }
}