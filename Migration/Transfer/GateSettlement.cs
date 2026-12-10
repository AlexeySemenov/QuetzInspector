using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using PD.QuetzInspector.Editor;
using PD.QuetzInspector.Migration.Analysis;
using PD.QuetzInspector.Migration.Context;
using PD.QuetzInspector.Migration.Reports;
using PD.QuetzInspector.Migration.Rewrite;
using PD.QuetzInspector.Migration.State;
using UnityEditor.Compilation;
using UnityEngine;

namespace PD.QuetzInspector.Migration.Transfer
{
    /// <summary>
    /// Settles a compile gate: checks what the transfer or the rollback left on disk and in git, sets the final phase, writes the
    /// report and logs one line. A transfer is verified only when every written file still holds its written bytes and a scan of
    /// all project code finds no mapped Sirenix reference outside #if ODIN_* branches and third-party folders: while Odin is
    /// installed a file the rewrite missed still compiles, so the compilation alone proves nothing.
    /// </summary>
    internal static class GateSettlement
    {
        private const string LogPrefix = "[Quetz] ";

        /// <summary>True when every compiled assembly that holds a written file was written after the files were.</summary>
        public static bool AssembliesRebuiltAfterWrite(string projectRoot, CodeTransferRecord record)
        {
            List<AssemblyRebuildReport> assemblies = ReadAssemblies(projectRoot, record);
            if (assemblies.Count == 0)
            {
                return false;
            }

            foreach (AssemblyRebuildReport assembly in assemblies)
            {
                if (!assembly.rebuiltAfterWrite)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>The editor assemblies that compile the written files, with the time their output was last written.</summary>
        public static List<AssemblyRebuildReport> ReadAssemblies(string projectRoot, CodeTransferRecord record)
        {
            Dictionary<string, string> outputs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (UnityEditor.Compilation.Assembly assembly in CompilationPipeline.GetAssemblies(AssembliesType.Editor))
            {
                outputs[assembly.name] = assembly.outputPath;
            }

            SortedDictionary<string, AssemblyRebuildReport> owners = new SortedDictionary<string, AssemblyRebuildReport>(StringComparer.Ordinal);
            foreach (TransferredFileRecord file in record.files)
            {
                string name = CompilationPipeline.GetAssemblyNameFromScriptPath(file.path);
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                if (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                {
                    name = name.Substring(0, name.Length - 4);
                }

                if (owners.ContainsKey(name) || !outputs.TryGetValue(name, out string output))
                {
                    continue;
                }

                AssemblyRebuildReport report = new AssemblyRebuildReport { assembly = name, outputPath = MigrationPaths.Normalize(output) };
                string absolute = Path.IsPathRooted(output) ? output : MigrationPaths.ToAbsolute(projectRoot, output);
                try
                {
                    if (File.Exists(absolute))
                    {
                        DateTime written = File.GetLastWriteTimeUtc(absolute);
                        report.lastWriteUtc = MigrationClock.Iso(written);
                        report.rebuiltAfterWrite = written.Ticks > record.writtenUtcTicks;
                    }
                }
                catch (Exception exception) when (TransferFiles.IsFileError(exception))
                {
                    report.lastWriteUtc = string.Empty;
                }

                owners.Add(name, report);
            }

            return new List<AssemblyRebuildReport>(owners.Values);
        }

        public static GateProgress SettleTransfer(string projectRoot, MigrationState state, GateDomain domain, string reportOverride)
        {
            CodeTransferRecord record = state.code;
            List<MigrationFinding> findings = new List<MigrationFinding>();
            int matching = CheckHashes(projectRoot, record, false, findings);
            List<MigrationFinding> scanProblems = new List<MigrationFinding>();
            List<RemainingSirenixMention> remaining = SirenixMentionScan.FindRemainingMappedForms(projectRoot, scanProblems);
            findings.AddRange(scanProblems);
            findings.AddRange(SirenixMentionScan.ToFindings(remaining));
            GitStatus after = ReadStatus(projectRoot, out string prefix, findings);
            if (after != null)
            {
                CompareTransferStatus(after, prefix, record, findings);
            }

            AnalysisResult afterAnalysis = AnalyzeWithoutContext(projectRoot);
            bool verified = Count(findings, MigrationSeverity.Error) == 0;
            record.phase = verified ? CodeTransferPhases.Verified : CodeTransferPhases.Failed;
            record.findings.AddRange(findings);
            string verdict = verified ? "verified" : "failed";
            ReportPaths paths = WriteCodeReport(projectRoot, state, verdict, CompileGate.DescribeDomain(domain, Application.isBatchMode), after, afterAnalysis,
                reportOverride, record.findings);
            return SaveAndLog(projectRoot, state, verified ? LogType.Log : LogType.Error,
                verified
                    ? $"Code transfer verified: the scripts compiled clean, {Plural(matching, "written file")} hold the written bytes, and no mapped " +
                      $"Sirenix reference is left outside #if ODIN_* branches and third-party folders. Report: {paths.Display}"
                    : $"Code transfer failed verification: {Plural(Count(findings, MigrationSeverity.Error), "error")}. Roll back restores the originals. " +
                      $"Report: {paths.Display}");
        }

        public static GateProgress SettleRollback(string projectRoot, MigrationState state, GateDomain domain, string reportOverride)
        {
            CodeTransferRecord record = state.code;
            List<MigrationFinding> findings = new List<MigrationFinding>();
            CheckHashes(projectRoot, record, true, findings);
            GitStatus after = ReadStatus(projectRoot, out string prefix, findings);
            bool statusMatches = after != null && CompareRollbackStatus(projectRoot, after, prefix, record, findings);
            bool restored = Count(findings, MigrationSeverity.Error) == 0;

            // Verified only when git status is back to what it was: a rollback that leaves other changes behind restored the code,
            // but it does not leave an empty diff, and it must not say so. It blocks nothing; rolling back again checks once more.
            bool verified = restored && statusMatches;
            record.phase = !restored ? CodeTransferPhases.RollbackFailed : verified ? CodeTransferPhases.RolledBack : CodeTransferPhases.RolledBackStatusDiffers;
            record.findings.AddRange(findings);

            // The verdict is saved before the backup folder is renamed, so a record that could not be saved still names a folder that exists.
            List<MigrationFinding> problems = new List<MigrationFinding>();
            if (!MigrationStateStore.Save(projectRoot, state, problems))
            {
                return SaveFailed(problems, "the rollback");
            }

            if (verified)
            {
                record.backupFolder = BackupStore.MarkRolledBack(projectRoot, record.backupFolder, record.findings);
            }

            string verdict = !restored ? "failed" : verified ? "rolled back" : "rolled back; git status differs";
            ReportPaths paths = WriteRollbackReport(projectRoot, state, verdict, CompileGate.DescribeDomain(domain, Application.isBatchMode), after, reportOverride);
            string line;
            if (!restored)
            {
                line = $"Rollback failed: {Plural(Count(findings, MigrationSeverity.Error), "error")}. Report: {paths.Display}";
            }
            else if (verified)
            {
                line = $"Rollback verified: every file holds its original bytes and git status equals the status before the transfer. Report: {paths.Display}";
            }
            else
            {
                string difference = after == null ? "could not be read" : "differs from before the transfer in files it never wrote";
                line = $"Rollback restored every file's original bytes, but git status {difference}, so it is not verified. Revert or commit those " +
                       $"changes and roll back again to check once more. Report: {paths.Display}";
            }

            SaveAndLog(projectRoot, state, !restored ? LogType.Error : verified ? LogType.Log : LogType.Warning, line);

            // The verdict is on disk already; a failure here only loses the report path and the folder's new name.
            return GateProgress.Settled;
        }

        public static GateProgress SettleCompileFailed(string projectRoot, MigrationState state, bool rollback, GateDomain domain, string reportOverride)
        {
            CodeTransferRecord record = state.code;
            List<MigrationFinding> findings = new List<MigrationFinding>();
            HashSet<string> written = CompileMessages.PathsOf(record.files);
            string code = rollback ? MigrationFindingCodes.RollbackFailed : MigrationFindingCodes.CompileFailed;
            if (record.compileMessages.Count == 0)
            {
                // The compilation ran before the gate could watch it, at the start of this editor process; its log has the errors.
                record.compileMessages.AddRange(CompileMessages.ReadLoggedErrors());
            }

            foreach (CompilerMessageRecord message in record.compileMessages)
            {
                findings.Add(CompileMessages.ToFinding(projectRoot, message, written, code, MigrationCategories.Compile));
            }

            if (findings.Count == 0)
            {
                findings.Add(MigrationFinding.Error(code, MigrationCategories.Compile,
                    "The editor reports failed script compilation, but the gate recorded no error message (the compilation ran before the gate could watch " +
                    "it); the Console lists the errors."));
            }

            record.phase = rollback ? CodeTransferPhases.RollbackFailed : CodeTransferPhases.CompileFailed;
            record.findings.AddRange(findings);
            string settledIn = CompileGate.DescribeDomain(domain, Application.isBatchMode);
            ReportPaths paths = rollback
                ? WriteRollbackReport(projectRoot, state, "failed to compile", settledIn, null, reportOverride)
                : WriteCodeReport(projectRoot, state, "failed to compile", settledIn, null, null, reportOverride, record.findings);
            return SaveAndLog(projectRoot, state, LogType.Error,
                rollback
                    ? $"Rollback restored the files, but the scripts do not compile: {Plural(findings.Count, "error")}. Report: {paths.Display}"
                    : $"Code transfer failed to compile: {Plural(findings.Count, "error")}. Roll back restores the originals. Report: {paths.Display}");
        }

        /// <summary>
        /// For a record still in writing or rollingBack: when every file holds the bytes the write was to leave (the written bytes,
        /// or the originals for a rollback), the write did end, and only state.json missed it. Moves the record on to the phase
        /// the write would have saved, dated by the files' last write, and saves it. False when the write was cut off halfway.
        /// </summary>
        public static bool ResumeCompletedWrite(string projectRoot, MigrationState state, bool rollback)
        {
            CodeTransferRecord record = state.code;
            if (record.files.Count == 0)
            {
                return false;
            }

            long lastWrite = 0L;
            foreach (TransferredFileRecord file in record.files)
            {
                string expected = rollback ? file.originalHash : file.writtenHash;
                if (!TransferFiles.TryHash(projectRoot, file.path, out string current, out string _) || current != expected)
                {
                    return false;
                }

                try
                {
                    lastWrite = Math.Max(lastWrite, File.GetLastWriteTimeUtc(MigrationPaths.ToAbsolute(projectRoot, file.path)).Ticks);
                }
                catch (Exception exception) when (TransferFiles.IsFileError(exception))
                {
                    lastWrite = Math.Max(lastWrite, DateTime.UtcNow.Ticks);
                }
            }

            // The compilation that counts is one after these files were written, not one recorded for an earlier write.
            record.writtenUtcTicks = lastWrite;
            record.compileStartedUtcTicks = 0L;
            record.compileFinishedUtcTicks = 0L;
            record.compileMessages.Clear();
            record.phase = rollback ? CodeTransferPhases.RollbackAwaitingCompile : CodeTransferPhases.AwaitingCompile;
            record.findings.Add(MigrationFinding.Warning(MigrationFindingCodes.StateFileFailed, rollback ? MigrationCategories.Rollback : MigrationCategories.Transfer,
                $"state.json did not record that the {(rollback ? "rollback" : "write")} ended, but every file holds its " +
                $"{(rollback ? "original" : "written")} bytes, so the compile gate goes on.", MigrationPaths.StateFile));

            // Saved now so the next evaluation starts from here; if this save fails too, the settlement saves the verdict later.
            List<MigrationFinding> problems = new List<MigrationFinding>();
            MigrationStateStore.Save(projectRoot, state, problems);
            foreach (MigrationFinding problem in problems)
            {
                Debug.LogWarning(LogPrefix + problem);
            }

            return true;
        }

        /// <summary>A write or a rollback that was cut off, found by a later domain or session.</summary>
        public static GateProgress SettleInterrupted(string projectRoot, MigrationState state, bool rollback, GateDomain domain, string reportOverride)
        {
            CodeTransferRecord record = state.code;
            MigrationFinding finding = rollback
                ? MigrationFinding.Error(MigrationFindingCodes.RollbackFailed, MigrationCategories.Rollback,
                    "The rollback was interrupted while it wrote the files. Roll back again: it restores the files that still hold the transferred bytes.")
                : MigrationFinding.Error(MigrationFindingCodes.WriteFailed, MigrationCategories.Transfer,
                    "The code transfer was interrupted while it wrote the files. Roll back restores the files already written.");
            record.phase = rollback ? CodeTransferPhases.RollbackFailed : CodeTransferPhases.Failed;
            record.findings.Add(finding);
            string settledIn = CompileGate.DescribeDomain(domain, Application.isBatchMode);
            ReportPaths paths = rollback
                ? WriteRollbackReport(projectRoot, state, "interrupted", settledIn, null, reportOverride)
                : WriteCodeReport(projectRoot, state, "interrupted", settledIn, null, null, reportOverride, record.findings);
            return SaveAndLog(projectRoot, state, LogType.Error, $"{finding.message} Report: {paths.Display}");
        }

        /// <summary>No compilation came, even after one was requested. The gate stays open for a person to check again.</summary>
        public static GateProgress SettleNoCompilation(string projectRoot, MigrationState state, bool rollback)
        {
            CodeTransferRecord record = state.code;
            MigrationFinding finding = MigrationFinding.Warning(MigrationFindingCodes.CompileNotStarted, MigrationCategories.Compile,
                $"No compilation started within {CompileGate.CompileStartTimeoutSeconds.ToString(CultureInfo.InvariantCulture)} s of the write, nor within " +
                $"{CompileGate.CompileStartTimeoutSeconds.ToString(CultureInfo.InvariantCulture)} s of requesting one, so the verdict is unknown. Check again " +
                "once the editor has compiled, or roll back.");
            if (!record.findings.Exists(existing => existing.code == MigrationFindingCodes.CompileNotStarted))
            {
                record.findings.Add(finding);
            }

            ReportPaths paths = ReportPaths.None;
            if (!rollback)
            {
                record.phase = CodeTransferPhases.Unknown;
                paths = WriteCodeReport(projectRoot, state, "unknown", string.Empty, null, null, null, record.findings);
            }

            SaveAndLog(projectRoot, state, LogType.Warning, $"{(rollback ? "Rollback" : "Code transfer")} gate: {finding.message} Report: {paths.Display}");
            return GateProgress.NeedsPerson;
        }

        /// <summary>The code report of the current record, pending or settled. Its findings are those given, usually the record's.</summary>
        public static ReportPaths WriteCodeReport(string projectRoot, MigrationState state, string verdict, string settledIn, GitStatus after,
            AnalysisResult afterAnalysis, string reportOverride, List<MigrationFinding> findings)
        {
            CodeTransferRecord record = state.code;
            List<MigrationFinding> problems = new List<MigrationFinding>();
            BackupStore.TryLoad(projectRoot, record.backupFolder, out BackupManifest manifest, problems);
            CodeTransferReport report = new CodeTransferReport
            {
                project = manifest?.project ?? ProjectName(projectRoot),
                unity = Application.unityVersion,
                packageVersion = string.IsNullOrEmpty(state.packageVersion) ? manifest?.packageVersion ?? string.Empty : state.packageVersion,
                rewriteMapVersion = manifest?.rewriteMapVersion ?? state.rewriteMapVersion,
                branch = record.branch,
                head = record.head,
                runId = record.runId,
                driver = record.driver,
                phase = record.phase,
                verdict = verdict,
                settledIn = settledIn ?? string.Empty,
                planHash = record.planHash,
                porcelainBefore = record.porcelainBefore,
                backupFolder = record.backupFolder,
                writtenUtc = MigrationClock.IsoFromTicks(record.writtenUtcTicks),
                compileStartedUtc = MigrationClock.IsoFromTicks(record.compileStartedUtcTicks),
                compileFinishedUtc = MigrationClock.IsoFromTicks(record.compileFinishedUtcTicks),
                compilationRequested = record.compilationRequested,
                filesWritten = record.files.Count,
                filesStillPlanned = afterAnalysis?.filesPlanned ?? -1,
                generatedUtc = MigrationClock.Iso(DateTime.UtcNow)
            };

            if (manifest != null)
            {
                report.editsPerRule.AddRange(manifest.editsPerRule);
                report.attributeCountsBefore.AddRange(manifest.attributeCountsBefore);
            }

            if (afterAnalysis != null)
            {
                report.attributeCountsAfter.AddRange(afterAnalysis.attributeCounts);
            }

            foreach (TransferredFileRecord file in record.files)
            {
                TransferredFileReport fileReport = DescribeFile(projectRoot, file, manifest?.Find(file.path));
                report.editsWritten += fileReport.edits.Count;
                report.files.Add(fileReport);
            }

            if (record.writtenUtcTicks > 0L)
            {
                report.assemblies.AddRange(ReadAssemblies(projectRoot, record));
            }

            report.compileMessages.AddRange(record.compileMessages);
            report.gitStatusBefore.AddRange(record.statusBefore);
            if (after != null)
            {
                report.gitStatusAfter.AddRange(after.Describe());
            }

            report.findings.AddRange(findings);
            report.findings.AddRange(problems);
            FindingCounts.Count(report.findings, out report.errors, out report.warnings, out report.infos);
            ReportPaths paths = MigrationReportWriter.WriteCode(projectRoot, report, reportOverride, problems);
            if (paths.Written)
            {
                record.reportPath = paths.Json;
            }

            LogProblems(problems, report.findings);
            return paths;
        }

        /// <summary>The rollback report of the current record, pending or settled; named after the moment the rollback wrote.</summary>
        public static ReportPaths WriteRollbackReport(string projectRoot, MigrationState state, string verdict, string settledIn, GitStatus after, string reportOverride)
        {
            CodeTransferRecord record = state.code;
            List<MigrationFinding> problems = new List<MigrationFinding>();
            GitRepository git = new GitRepository(projectRoot);
            git.TryGetHead(out string head, out string _);
            RollbackReport report = new RollbackReport
            {
                project = ProjectName(projectRoot),
                unity = Application.unityVersion,
                branch = record.branch,
                headAtTransfer = record.head,
                head = string.IsNullOrEmpty(head) ? record.head : head,
                runId = record.runId,
                driver = record.driver,
                phase = record.phase,
                verdict = verdict,
                settledIn = settledIn ?? string.Empty,
                backupFolder = record.backupFolder,
                writtenUtc = MigrationClock.IsoFromTicks(record.writtenUtcTicks),
                compileFinishedUtc = MigrationClock.IsoFromTicks(record.compileFinishedUtcTicks),
                porcelainBefore = record.porcelainBefore,
                porcelainAfter = after?.Hash ?? string.Empty,
                statusMatchesBefore = after != null && after.Hash == record.porcelainBefore,
                generatedUtc = MigrationClock.Iso(DateTime.UtcNow)
            };

            foreach (TransferredFileRecord file in record.files)
            {
                TransferFiles.TryHash(projectRoot, file.path, out string current, out string _);
                report.files.Add(new RollbackFileReport
                {
                    path = file.path,
                    action = file.rollbackAction,
                    originalHash = file.originalHash,
                    writtenHash = file.writtenHash,
                    currentHash = current,
                    matchesOriginal = current == file.originalHash
                });

                switch (file.rollbackAction)
                {
                    case Rollback.RestoreAction:
                        report.restored++;
                        break;
                    case Rollback.ConflictAction:
                        report.conflicts++;
                        break;
                    default:
                        report.skipped++;
                        break;
                }
            }

            report.gitStatusBefore.AddRange(record.statusBefore);
            if (after != null)
            {
                report.gitStatusAfter.AddRange(after.Describe());
            }

            report.compileMessages.AddRange(record.compileMessages);
            report.findings.AddRange(record.findings);
            report.findings.AddRange(problems);
            FindingCounts.Count(report.findings, out report.errors, out report.warnings, out report.infos);
            string stamp = MigrationClock.StampFromTicks(record.writtenUtcTicks);
            ReportPaths paths = MigrationReportWriter.WriteRollback(projectRoot, report, stamp, reportOverride, problems);
            if (paths.Written)
            {
                record.reportPath = paths.Json;
            }

            LogProblems(problems, report.findings);
            return paths;
        }

        /// <summary>git status of the repository that holds the project; null, with a warning, when git cannot tell.</summary>
        public static GitStatus ReadStatus(string projectRoot, out string prefix, List<MigrationFinding> findings)
        {
            GitRepository git = new GitRepository(projectRoot);
            if (git.TryGetPrefix(out prefix, out string error) && git.TryGetStatus(prefix, out GitStatus status, out error))
            {
                return status;
            }

            findings.Add(MigrationFinding.Warning(MigrationFindingCodes.GitFailed, MigrationCategories.Transfer,
                $"git status could not be read, so the changed files were not compared: {error}"));
            return null;
        }

        /// <summary>Analyze without the editor context: its attribute counts and remaining plan, for the report after a transfer.</summary>
        public static AnalysisResult AnalyzeWithoutContext(string projectRoot)
        {
            AnalysisInputs inputs = new AnalysisInputs { ProjectRoot = projectRoot };
            string[] precompiled = CompilationPipeline.GetPrecompiledAssemblyPaths(CompilationPipeline.PrecompiledAssemblySources.UserAssembly);
            inputs.OdinNames = OdinPublicNames.Load(OdinPublicNames.Locate(projectRoot, precompiled), inputs.SetupFindings);
            inputs.Catalog = AttributeCatalog.Build(typeof(ShowIfAttribute).Assembly, typeof(QuetzEditor).Assembly, inputs.SetupFindings);
            inputs.EditorSurface = QuetzEditorSurface.Build(typeof(QuetzEditor).Assembly, inputs.SetupFindings);
            return Analyzer.Run(inputs);
        }

        private static TransferredFileReport DescribeFile(string projectRoot, TransferredFileRecord file, BackupEntry entry)
        {
            TransferredFileReport report = new TransferredFileReport
            {
                path = file.path,
                originalHash = file.originalHash,
                writtenHash = file.writtenHash,
                bomBefore = file.hasUtf8Bom,
                finalNewlineBefore = file.endsWithLineTerminator,
                terminatorsBefore = entry != null ? entry.originalTerminators.Describe() : string.Empty
            };

            if (entry != null)
            {
                report.edits.AddRange(entry.edits);
            }

            if (TransferFiles.TryRead(MigrationPaths.ToAbsolute(projectRoot, file.path), out byte[] bytes, out string _))
            {
                TerminatorCounts terminators = SourceLayout.CountTerminators(bytes);
                report.currentHash = SourceLayout.Sha256(bytes);
                report.matchesWritten = report.currentHash == file.writtenHash;
                report.bomAfter = SourceLayout.HasUtf8Bom(bytes);
                report.finalNewlineAfter = SourceLayout.EndsWithLineTerminator(bytes);
                report.terminatorsAfter = terminators.Describe();
                report.layoutKept = report.bomBefore == report.bomAfter && report.finalNewlineBefore == report.finalNewlineAfter &&
                                    (entry == null || SameKinds(entry.originalTerminators, terminators));
            }

            return report;
        }

        private static bool SameKinds(TerminatorCounts before, TerminatorCounts after)
        {
            return before.lf > 0 == after.lf > 0 && before.crLf > 0 == after.crLf > 0 && before.cr > 0 == after.cr > 0;
        }

        // Transfer: every file must hold its written bytes. Rollback: every file must hold its original bytes again.
        private static int CheckHashes(string projectRoot, CodeTransferRecord record, bool rollback, List<MigrationFinding> findings)
        {
            int matching = 0;
            foreach (TransferredFileRecord file in record.files)
            {
                string expected = rollback ? file.originalHash : file.writtenHash;
                if (!TransferFiles.TryHash(projectRoot, file.path, out string current, out string error))
                {
                    findings.Add(rollback
                        ? MigrationFinding.Error(MigrationFindingCodes.RollbackFailed, MigrationCategories.Rollback, $"The file cannot be read: {error}.", file.path)
                        : MigrationFinding.Error(MigrationFindingCodes.WrittenFileChanged, MigrationCategories.Transfer, $"The file cannot be read: {error}.",
                            file.path));
                    continue;
                }

                if (current == expected)
                {
                    matching++;
                    continue;
                }

                findings.Add(rollback
                    ? MigrationFinding.Error(MigrationFindingCodes.RollbackFailed, MigrationCategories.Rollback,
                        $"The file does not hold its original bytes after the rollback (SHA-256 {TransferFiles.Short(current)}).", file.path)
                    : MigrationFinding.Error(MigrationFindingCodes.WrittenFileChanged, MigrationCategories.Transfer,
                        $"The file changed after the transfer wrote it (SHA-256 {TransferFiles.Short(current)}, written {TransferFiles.Short(file.writtenHash)}); " +
                        "an editor or an IDE buffer may have saved over it.", file.path));
            }

            return matching;
        }

        // After a transfer git should show the written files as modified, plus at most the package manifest and lock.
        private static void CompareTransferStatus(GitStatus after, string prefix, CodeTransferRecord record, List<MigrationFinding> findings)
        {
            HashSet<string> written = CompileMessages.PathsOf(record.files);
            HashSet<string> before = new HashSet<string>(record.statusBefore, StringComparer.Ordinal);
            HashSet<string> modified = new HashSet<string>(MigrationPaths.PathComparer);
            List<string> unexpected = new List<string>();
            foreach (GitStatusEntry entry in after.Entries)
            {
                if (entry.IsIgnored)
                {
                    continue;
                }

                if (entry.ProjectPath != null && written.Contains(entry.ProjectPath))
                {
                    if (entry.IsTrackedChange)
                    {
                        modified.Add(entry.ProjectPath);
                    }

                    continue;
                }

                if (!before.Contains(entry.ToString()) && !IsPackageFile(entry.ProjectPath))
                {
                    unexpected.Add(entry.ToString());
                }
            }

            HashSet<string> afterLines = new HashSet<string>(after.Describe(), StringComparer.Ordinal);
            foreach (string line in record.statusBefore)
            {
                string path = ToProjectPath(PathOfStatusLine(line), prefix);
                if (!afterLines.Contains(line) && (path == null || !written.Contains(path)) && !IsPackageFile(path))
                {
                    unexpected.Add($"{line} (before the transfer; changed since)");
                }
            }

            if (unexpected.Count > 0)
            {
                findings.Add(MigrationFinding.Warning(MigrationFindingCodes.UnexpectedGitChange, MigrationCategories.Transfer,
                    $"git status shows {Plural(unexpected.Count, "change")} the transfer did not make: {Join(unexpected)}"));
            }

            List<string> unchanged = new List<string>();
            foreach (string path in written)
            {
                if (!modified.Contains(path))
                {
                    unchanged.Add(path);
                }
            }

            if (unchanged.Count > 0)
            {
                unchanged.Sort(StringComparer.Ordinal);
                findings.Add(MigrationFinding.Warning(MigrationFindingCodes.UnexpectedGitChange, MigrationCategories.Transfer,
                    $"git shows no change to {Plural(unchanged.Count, "written file")}: {Join(unchanged)}"));
            }
        }

        // After a rollback git status should equal the status before the transfer. True when it does, apart from the package manifest
        // and lock, which installing or updating the package changes. A difference in a transferred file is an error; one in any other
        // file returns false, so the rollback is not verified.
        private static bool CompareRollbackStatus(string projectRoot, GitStatus after, string prefix, CodeTransferRecord record, List<MigrationFinding> findings)
        {
            if (after.Hash == record.porcelainBefore)
            {
                return true;
            }

            HashSet<string> written = CompileMessages.PathsOf(record.files);
            HashSet<string> before = new HashSet<string>(record.statusBefore, StringComparer.Ordinal);
            List<string> afterLines = after.Describe();
            HashSet<string> afterSet = new HashSet<string>(afterLines, StringComparer.Ordinal);
            List<string> ours = new List<string>();
            List<string> others = new List<string>();
            List<string> packages = new List<string>();
            List<string> lineEndings = new List<string>();
            GitRepository git = new GitRepository(projectRoot);
            foreach (string line in afterLines)
            {
                if (before.Contains(line))
                {
                    continue;
                }

                // A file the editor wrote back with other line endings shows as modified, yet git diff finds no change in it.
                string path = ToProjectPath(PathOfStatusLine(line), prefix);
                if (path != null && line.Length > 1 && (line[0] == 'M' || line[1] == 'M') && git.TryDiffAgainstHead(path, out string diff, out string _) &&
                    string.IsNullOrWhiteSpace(diff))
                {
                    lineEndings.Add(line);
                    continue;
                }

                Classify(line, "now", prefix, written, ours, others, packages);
            }

            foreach (string line in record.statusBefore)
            {
                if (!afterSet.Contains(line))
                {
                    Classify(line, "before the transfer", prefix, written, ours, others, packages);
                }
            }

            if (lineEndings.Count > 0)
            {
                findings.Add(MigrationFinding.Info(MigrationFindingCodes.UnexpectedGitChange, MigrationCategories.Rollback,
                    $"git status lists files the editor wrote back with other line endings or whitespace; git diff shows no change in them: {Join(lineEndings)}."));
            }

            if (ours.Count > 0)
            {
                findings.Add(MigrationFinding.Error(MigrationFindingCodes.RollbackFailed, MigrationCategories.Rollback,
                    $"git status of the transferred files differs from before the transfer: {Join(ours)}"));
            }

            if (others.Count > 0)
            {
                findings.Add(MigrationFinding.Warning(MigrationFindingCodes.UnexpectedGitChange, MigrationCategories.Rollback,
                    $"git status differs from before the transfer in files the transfer never wrote, so the rollback does not leave an empty diff: " +
                    $"{Join(others)}. Revert or commit these changes and roll back again to check once more."));
            }

            if (packages.Count > 0)
            {
                findings.Add(MigrationFinding.Warning(MigrationFindingCodes.UnexpectedGitChange, MigrationCategories.Rollback,
                    $"git status of the package manifest or lock differs from before the transfer: {Join(packages)}. A package install or update " +
                    "changes them, so the rollback is still verified."));
            }

            if (ours.Count == 0 && others.Count == 0 && packages.Count == 0 && lineEndings.Count == 0)
            {
                findings.Add(MigrationFinding.Warning(MigrationFindingCodes.UnexpectedGitChange, MigrationCategories.Rollback,
                    "git status lists the same entries as before the transfer, but in a different order or form."));
            }

            return others.Count == 0;
        }

        private static void Classify(string line, string when, string prefix, HashSet<string> written, List<string> ours, List<string> others,
            List<string> packages)
        {
            string path = ToProjectPath(PathOfStatusLine(line), prefix);
            string described = $"{line} ({when})";
            if (path != null && written.Contains(path))
            {
                ours.Add(described);
            }
            else if (IsPackageFile(path))
            {
                packages.Add(described);
            }
            else
            {
                others.Add(described);
            }
        }

        private static string PathOfStatusLine(string line)
        {
            if (string.IsNullOrEmpty(line) || line.Length < 4)
            {
                return null;
            }

            string path = line.Substring(3);
            int arrow = path.IndexOf(" <- ", StringComparison.Ordinal);
            return arrow >= 0 ? path.Substring(0, arrow) : path;
        }

        private static string ToProjectPath(string repositoryPath, string prefix)
        {
            if (repositoryPath == null)
            {
                return null;
            }

            if (string.IsNullOrEmpty(prefix))
            {
                return repositoryPath;
            }

            return repositoryPath.StartsWith(prefix, MigrationPaths.PathComparison) ? repositoryPath.Substring(prefix.Length) : null;
        }

        private static bool IsPackageFile(string projectPath)
        {
            return string.Equals(projectPath, GitRepository.ManifestPath, MigrationPaths.PathComparison) ||
                   string.Equals(projectPath, GitRepository.PackagesLockPath, MigrationPaths.PathComparison);
        }

        // Settled only once the verdict is on disk; otherwise the gate stays open, so a later evaluation settles it again.
        private static GateProgress SaveAndLog(string projectRoot, MigrationState state, LogType type, string line)
        {
            List<MigrationFinding> problems = new List<MigrationFinding>();
            if (!MigrationStateStore.Save(projectRoot, state, problems))
            {
                return SaveFailed(problems, "the gate");
            }

            Debug.unityLogger.Log(type, LogPrefix + line);
            return GateProgress.Settled;
        }

        private static GateProgress SaveFailed(List<MigrationFinding> problems, string what)
        {
            foreach (MigrationFinding problem in problems)
            {
                Debug.LogError(LogPrefix + problem);
            }

            Debug.LogError($"{LogPrefix}The verdict of {what} could not be saved, so state.json still shows it pending; check again once the file can be written.");
            return GateProgress.NeedsPerson;
        }

        private static void LogProblems(List<MigrationFinding> problems, List<MigrationFinding> into)
        {
            foreach (MigrationFinding problem in problems)
            {
                if (!into.Contains(problem))
                {
                    into.Add(problem);
                }

                Debug.LogWarning(LogPrefix + problem);
            }
        }

        private static string ProjectName(string projectRoot)
        {
            return Path.GetFileName(MigrationPaths.Normalize(projectRoot).TrimEnd('/'));
        }

        private static int Count(List<MigrationFinding> findings, string severity)
        {
            int count = 0;
            foreach (MigrationFinding finding in findings)
            {
                if (finding.severity == severity)
                {
                    count++;
                }
            }

            return count;
        }

        private static string Join(List<string> items)
        {
            const int shown = 20;
            if (items.Count <= shown)
            {
                return string.Join("; ", items);
            }

            return string.Join("; ", items.GetRange(0, shown)) + $"; and {(items.Count - shown).ToString(CultureInfo.InvariantCulture)} more";
        }

        private static string Plural(int count, string noun)
        {
            string number = count.ToString(CultureInfo.InvariantCulture);
            return count == 1 ? $"{number} {noun}" : $"{number} {noun}s";
        }
    }
}