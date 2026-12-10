using System;
using System.Collections.Generic;
using System.IO;
using PD.QuetzInspector.Migration.Analysis;
using PD.QuetzInspector.Migration.Context;
using PD.QuetzInspector.Migration.Reports;
using PD.QuetzInspector.Migration.State;
using PD.QuetzInspector.Migration.Traces;
using PD.QuetzInspector.Migration.Transfer;
using UnityEngine;

namespace PD.QuetzInspector.Migration.Steps
{
    /// <summary>
    /// Step 7: installs the package's pre-commit hook in .githooks/, writes the project's migration report, and runs the CI check with
    /// the trace scan, which must come back clean. The files it creates are listed in a backup manifest, so the rollback removes them.
    /// After it a person reviews the reports and makes one commit.
    /// </summary>
    internal static class GuardStep
    {
        public const string StepName = "guard";
        public const string ReportKind = "guard";

        public static StepOutcome Run(string reportOverride)
        {
            string root = MigrationContextCapture.ProjectRoot;
            List<MigrationFinding> problems = new List<MigrationFinding>();
            if (!MigrationStateStore.TryLoad(root, out MigrationState state, problems))
            {
                return StepOutcome.Refuse(StepName, "Guard refused: the migration state cannot be read.", problems);
            }

            if (!WritePhases.IsDone(state.cleanup.phase))
            {
                problems.Add(MigrationFinding.Error(StepFindingCodes.StepOrder, StepCategories.Guard,
                    $"The trace cleanup is \"{state.cleanup.phase}\"; the guard goes in once no trace is left outside the allow file."));
                return StepOutcome.Refuse(StepName, "Guard refused: the trace cleanup is not green.", problems);
            }

            if (!OdinTraceScan.TryLocateRepository(root, out string repositoryRoot, out string prefix, out string error))
            {
                problems.Add(MigrationFinding.Error(MigrationFindingCodes.NotGitRepository, StepCategories.Guard, error));
                return StepOutcome.Refuse(StepName, "Guard refused: the project is not in a git work tree.", problems);
            }

            // A guard run that failed is undone first, so the files it created stay listed in the one backup a rollback reads.
            if (state.guard.status != StepStatuses.Passed && state.guard.status != StepStatuses.RolledBack && !string.IsNullOrEmpty(state.guard.backupFolder))
            {
                if (!FileSetBackup.TryLoad(root, state.guard.backupFolder, out FileSetManifest failedRun, problems) ||
                    !FileSetBackup.Restore(root, state.guard.backupFolder, failedRun, new List<string>(), problems))
                {
                    return StepOutcome.Refuse(StepName, "Guard refused: the earlier, unfinished guard run could not be undone.", problems);
                }

                state.guard = new GuardRecord();
                MigrationStateStore.Save(root, state, problems);
            }

            string hookPath = Relative(prefix, GuardInstaller.HookRelativePath);
            bool hookExists = File.Exists(MigrationPaths.ToAbsolute(root, hookPath));
            bool hasRecord = state.snapshot.status == StepStatuses.Passed;
            string reportPath = ProjectReport.PathFor(root);
            bool reportExists = File.Exists(MigrationPaths.ToAbsolute(root, reportPath));
            // Installed already: by this run of the wizard, or by the commit a fresh clone checked out.
            if (hookExists && GuardInstaller.IsInstalled(repositoryRoot) && (state.guard.status == StepStatuses.Passed || !hasRecord))
            {
                return Check(root, state, StepVerdicts.NothingToDo, "Guard: nothing to do; the hook is installed.", reportOverride);
            }

            string runId = BackupStore.NewRunId(root);
            string folder = FileSetBackup.FolderOf(runId, StepName);
            List<string> created = new List<string>();
            List<string> modified = new List<string>();
            if (!hookExists)
            {
                created.Add(hookPath);
            }

            string attributesPath = Relative(prefix, AttributesFile);
            bool attributesNeeded = !HooksKeepLf(repositoryRoot);
            if (attributesNeeded)
            {
                if (File.Exists(MigrationPaths.ToAbsolute(root, attributesPath)))
                {
                    modified.Add(attributesPath);
                }
                else
                {
                    created.Add(attributesPath);
                }
            }

            string allowPath = Relative(prefix, TraceAllowList.RelativePath);
            if (hasRecord)
            {
                if (reportExists)
                {
                    modified.Add(reportPath);
                }
                else
                {
                    created.Add(reportPath);
                }

                // The report names what was removed, so the allow file lists it; the allow file is backed up for that.
                if (File.Exists(MigrationPaths.ToAbsolute(root, allowPath)))
                {
                    modified.Add(allowPath);
                }
                else
                {
                    created.Add(allowPath);
                }
            }

            if (!FileSetBackup.TryCreate(root, folder, StepName, runId, modified, modified, created, out FileSetManifest _, problems))
            {
                return StepOutcome.Refuse(StepName, "Guard refused: the backup failed, and nothing was written.", problems);
            }

            GuardRecord record = new GuardRecord { status = StepStatuses.Running, runId = runId, backupFolder = folder, utc = MigrationClock.Iso(DateTime.UtcNow) };
            state.guard = record;
            MigrationStateStore.Save(root, state, problems);
            // With core.autocrlf a checkout turns the hook's line endings into CRLF, which sh cannot run; .gitattributes keeps them LF.
            if (attributesNeeded)
            {
                if (AddLfAttribute(root, attributesPath, record.findings))
                {
                    record.created.Add(attributesPath);
                }
            }

            GuardInstallResult install = GuardInstaller.Install(root);
            record.findings.AddRange(install.Findings);
            record.hint = string.Join("; ", install.Commands);
            if (install.Succeeded)
            {
                record.created.Add(hookPath);
            }

            if (hasRecord)
            {
                AnalysisResult after = AnalysisRunner.Run();
                if (ProjectReport.TryWrite(root, reportPath, ProjectReport.Render(root, state, after), record.findings))
                {
                    record.created.Add(reportPath);
                    record.projectReportPath = reportPath;
                    TraceAllowList.TryLoad(repositoryRoot, out TraceAllowList allow, record.findings);
                    allow.Add(TraceAllowList.EscapeGlob(prefix + reportPath), "the migration report, which names what the migration removed");
                    if (!allow.TryWrite(repositoryRoot, out string writeError))
                    {
                        record.findings.Add(MigrationFinding.Error(StepFindingCodes.GuardFailed, StepCategories.Guard, "The allow file cannot be written: " + writeError,
                            allowPath));
                    }
                }
            }

            MigrationStateStore.Save(root, state, problems);
            return Check(root, state, null, null, reportOverride);
        }

        // The CI check with the trace scan, as the last gate; it decides the guard's status.
        private static StepOutcome Check(string root, MigrationState state, string verdict, string summary, string reportOverride)
        {
            GuardRecord record = state.guard;
            QuetzCheckResult check = QuetzCheck.Run(root, true, state.snapshot.sirenixGuids);
            if (verdict == null)
            {
                record.findings.AddRange(check.Findings);
                record.status = record.findings.Exists(finding => finding.IsError) || check.ExitCode != 0 ? StepStatuses.Failed : StepStatuses.Passed;
                record.utc = MigrationClock.Iso(DateTime.UtcNow);
                StepMarkdown md = new StepMarkdown();
                md.Heading(1, "Quetz migration: guard");
                md.Bullet($"Verdict: **{record.status}**");
                md.Bullet($"Created: {string.Join(", ", record.created)}");
                md.Bullet($"Check with the trace scan: {check.Summary}");
                md.Bullet($"A person runs, once per clone: {record.hint}");
                md.Blank();
                md.Heading(2, "Findings");
                md.Findings(record.findings);
                List<MigrationFinding> problems = new List<MigrationFinding>();
                MigrationSteps.TryReadTree(root, out string head, out string _);
                ReportPaths paths = MigrationReportWriter.WriteStep(root, ReportKind, Path.GetFileName(root), head, reportOverride, JsonUtility.ToJson(record, true),
                    md.ToString(), problems);
                record.reportPath = paths.Json ?? string.Empty;
                record.findings.AddRange(problems);
                MigrationStateStore.Save(root, state, problems);
                summary = $"Guard {record.status}: {string.Join(", ", record.created)}; check {check.Summary}. Then commit, and run: {record.hint}. Report: {paths.Display}";
            }

            bool passed = check.ExitCode == 0 && (verdict != null || record.status == StepStatuses.Passed);
            StepOutcome outcome = new StepOutcome(StepName)
            {
                Verdict = passed ? verdict ?? StepVerdicts.Passed : StepVerdicts.Failed,
                ExitCode = passed ? MigrationExitCodes.Passed : MigrationExitCodes.Failed,
                Summary = summary + (verdict != null ? $" Check: {check.Summary}" : string.Empty)
            };

            outcome.Findings.AddRange(verdict == null ? record.findings : check.Findings);
            return outcome;
        }

        private const string AttributesFile = ".gitattributes";
        private const string AttributesLine = ".githooks/* text eol=lf";

        private static bool HooksKeepLf(string repositoryRoot)
        {
            Editor.Utilities.GitResult attribute = Editor.Utilities.GitRunner.Run(repositoryRoot, "check-attr eol -- " + GuardInstaller.HookRelativePath,
                Editor.Utilities.GitRunner.DefaultTimeoutMilliseconds);
            return attribute.Succeeded && attribute.StandardOutput.TrimEnd().EndsWith(": lf", StringComparison.Ordinal);
        }

        // Appends the line in the file's own line endings, after a line terminator when the file lacks a final one.
        private static bool AddLfAttribute(string root, string attributesPath, List<MigrationFinding> findings)
        {
            string absolute = MigrationPaths.ToAbsolute(root, attributesPath);
            try
            {
                byte[] existing = File.Exists(absolute) ? File.ReadAllBytes(absolute) : Array.Empty<byte>();
                string text = new System.Text.UTF8Encoding(false).GetString(existing);
                string newline = text.Contains("\r\n") ? "\r\n" : "\n";
                string addition = (text.Length > 0 && !text.EndsWith("\n", StringComparison.Ordinal) ? newline : string.Empty) +
                                  "# The Quetz Inspector guard is a sh script: keep its line endings LF on every checkout." + newline + AttributesLine + newline;
                File.WriteAllBytes(absolute, Combine(existing, new System.Text.UTF8Encoding(false).GetBytes(addition)));
                return true;
            }
            catch (Exception exception) when (TransferFiles.IsFileError(exception))
            {
                findings.Add(MigrationFinding.Error(StepFindingCodes.GuardFailed, StepCategories.Guard, "The line-ending rule for the hook cannot be added: " +
                                                                                                         exception.Message, attributesPath));
                return false;
            }
        }

        private static byte[] Combine(byte[] first, byte[] second)
        {
            byte[] result = new byte[first.Length + second.Length];
            Buffer.BlockCopy(first, 0, result, 0, first.Length);
            Buffer.BlockCopy(second, 0, result, first.Length, second.Length);
            return result;
        }

        private static string Relative(string prefix, string repositoryPath)
        {
            if (string.IsNullOrEmpty(prefix))
            {
                return repositoryPath;
            }

            string up = string.Empty;
            foreach (string _ in prefix.TrimEnd('/').Split('/'))
            {
                up += "../";
            }

            return up + repositoryPath;
        }
    }

    /// <summary>
    /// The CI check, <c>-quetzStep check [-quetzOdinTraces]</c>: no Sirenix in project code outside the allow file, no Odin folder, no
    /// ODIN_* define on any target and no loaded Sirenix assembly; with the trace scan, no Odin trace anywhere in the git tree outside
    /// the allow file. Exit 0 clean, 1 findings.
    /// </summary>
    internal static class QuetzCheckStep
    {
        public const string StepName = "check";

        public static StepOutcome Run(bool odinTraces, string reportOverride)
        {
            string root = MigrationContextCapture.ProjectRoot;
            List<MigrationFinding> problems = new List<MigrationFinding>();
            MigrationStateStore.TryLoad(root, out MigrationState state, problems);
            QuetzCheckResult check = QuetzCheck.Run(root, odinTraces, state.snapshot.sirenixGuids);
            StepOutcome outcome = new StepOutcome(StepName)
            {
                Verdict = check.ExitCode == 0 ? StepVerdicts.Passed : StepVerdicts.Failed,
                ExitCode = check.ExitCode == 0 ? MigrationExitCodes.Passed : MigrationExitCodes.Failed,
                Summary = $"Check{(odinTraces ? " with the Odin trace scan" : string.Empty)}: {check.Summary}"
            };

            outcome.Findings.AddRange(check.Findings);
            return outcome;
        }
    }
}