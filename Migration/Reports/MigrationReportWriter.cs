using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using PD.QuetzInspector.Migration.Analysis;
using PD.QuetzInspector.Migration.Context;
using PD.QuetzInspector.Migration.Rewrite;
using PD.QuetzInspector.Migration.State;
using UnityEngine;

namespace PD.QuetzInspector.Migration.Reports
{
    /// <summary>Where one report was written: project-relative paths, or absolute ones for a report outside the project.</summary>
    internal sealed class ReportPaths
    {
        public ReportPaths(string json, string markdown)
        {
            Json = json;
            Markdown = markdown;
        }

        public static ReportPaths None { get; } = new ReportPaths(null, null);

        public string Json { get; }

        public string Markdown { get; }

        public bool Written => Json != null;

        /// <summary>The path to name in a log line: the Markdown when it was written.</summary>
        public string Display => Markdown ?? Json ?? "not written";
    }

    /// <summary>
    /// Writes the Markdown and JSON reports of the migration steps to Library/QuetzInspector/Migration/reports/, named
    /// &lt;kind&gt;-&lt;project&gt;-&lt;commit10&gt;-&lt;utc&gt;.md/.json. A report path given on the command line takes the JSON, and the Markdown
    /// goes beside it.
    /// </summary>
    internal static class MigrationReportWriter
    {
        public const string AnalyzeKind = "analyze";
        public const string CodeKind = "code";
        public const string RollbackKind = "rollback";
        public const string PlayerScriptsKind = "player-scripts";

        private const string JsonExtension = ".json";
        private const string MarkdownExtension = ".md";
        private const int MaxCellLength = 400;

        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        /// <summary>The Markdown beside a JSON report.</summary>
        public static string MarkdownOf(string jsonPath)
        {
            return string.IsNullOrEmpty(jsonPath) ? jsonPath : Path.ChangeExtension(jsonPath, MarkdownExtension).Replace('\\', '/');
        }

        /// <summary>Reads a JSON report back; false when it is missing or unreadable.</summary>
        public static bool TryLoad<T>(string projectRoot, string path, out T report) where T : class
        {
            report = null;
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            string absolute = Path.IsPathRooted(path) ? path : MigrationPaths.ToAbsolute(projectRoot, path);
            try
            {
                if (!File.Exists(absolute))
                {
                    return false;
                }

                report = JsonUtility.FromJson<T>(File.ReadAllText(absolute, Utf8));
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException)
            {
                report = null;
            }

            return report != null;
        }

        public static ReportPaths WriteAnalyze(string projectRoot, AnalysisResult result, string overridePath, List<MigrationFinding> problems)
        {
            string stamp = MigrationClock.Stamp(DateTime.UtcNow);
            return Write(projectRoot, AnalyzeKind, result.project, result.head, stamp, overridePath, JsonUtility.ToJson(result, true), RenderAnalyze(result), problems);
        }

        /// <summary>Named after the run id, so a later settlement of the same run replaces the report.</summary>
        public static ReportPaths WriteCode(string projectRoot, CodeTransferReport report, string overridePath, List<MigrationFinding> problems)
        {
            return Write(projectRoot, CodeKind, report.project, report.head, report.runId, overridePath, JsonUtility.ToJson(report, true), RenderCode(report),
                problems);
        }

        /// <summary>Named after the moment the rollback wrote the files, so its settlement replaces the report written then.</summary>
        public static ReportPaths WriteRollback(string projectRoot, RollbackReport report, string stamp, string overridePath, List<MigrationFinding> problems)
        {
            return Write(projectRoot, RollbackKind, report.project, report.head, stamp, overridePath, JsonUtility.ToJson(report, true), RenderRollback(report),
                problems);
        }

        public static ReportPaths WritePlayerScripts(string projectRoot, PlayerScriptsReport report, string overridePath, List<MigrationFinding> problems)
        {
            string stamp = MigrationClock.Stamp(DateTime.UtcNow);
            return Write(projectRoot, PlayerScriptsKind, report.project, report.head, stamp, overridePath, JsonUtility.ToJson(report, true),
                RenderPlayerScripts(report), problems);
        }

        /// <summary>The report of a step after the code transfer: its JSON and the Markdown it rendered itself, named like the others.</summary>
        public static ReportPaths WriteStep(string projectRoot, string kind, string project, string head, string overridePath, string json, string markdown,
            List<MigrationFinding> problems)
        {
            string stamp = MigrationClock.Stamp(DateTime.UtcNow);
            return Write(projectRoot, kind, project, head, stamp, overridePath, json, markdown, problems);
        }

        private static ReportPaths Write(string projectRoot, string kind, string project, string head, string stamp, string overridePath, string json,
            string markdown, List<MigrationFinding> problems)
        {
            string jsonPath = null;
            string markdownPath = null;
            try
            {
                // Inside the try: a path given on the command line with characters the file system refuses throws already here.
                ResolvePaths(projectRoot, kind, project, head, stamp, overridePath, out jsonPath, out markdownPath);
                string folder = Path.GetDirectoryName(jsonPath);
                if (!string.IsNullOrEmpty(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                folder = Path.GetDirectoryName(markdownPath);
                if (!string.IsNullOrEmpty(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                File.WriteAllText(jsonPath, json, Utf8);
                File.WriteAllText(markdownPath, markdown, Utf8);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is NotSupportedException ||
                                              exception is ArgumentException)
            {
                problems.Add(MigrationFinding.Error(MigrationFindingCodes.WriteFailed, MigrationCategories.Context,
                    $"The {kind} report cannot be written to {jsonPath ?? overridePath}: {exception.Message}"));
                return ReportPaths.None;
            }

            return new ReportPaths(ToDisplayPath(projectRoot, jsonPath), ToDisplayPath(projectRoot, markdownPath));
        }

        private static void ResolvePaths(string projectRoot, string kind, string project, string head, string stamp, string overridePath, out string jsonPath,
            out string markdownPath)
        {
            if (!string.IsNullOrEmpty(overridePath))
            {
                string resolved = MigrationPaths.Normalize(Path.IsPathRooted(overridePath) ? overridePath : Path.Combine(projectRoot, overridePath));
                if (string.Equals(Path.GetExtension(resolved), MarkdownExtension, StringComparison.OrdinalIgnoreCase))
                {
                    markdownPath = resolved;
                    jsonPath = Path.ChangeExtension(resolved, JsonExtension).Replace('\\', '/');
                }
                else
                {
                    jsonPath = resolved;
                    markdownPath = Path.ChangeExtension(resolved, MarkdownExtension).Replace('\\', '/');
                }

                return;
            }

            string commit = string.IsNullOrEmpty(head) ? "nogit" : head.Substring(0, Math.Min(10, head.Length));
            string name = $"{kind}-{SafeName(project)}-{commit}-{stamp}";
            jsonPath = MigrationPaths.ToAbsolute(projectRoot, $"{MigrationPaths.ReportsFolder}/{name}{JsonExtension}");
            markdownPath = MigrationPaths.ToAbsolute(projectRoot, $"{MigrationPaths.ReportsFolder}/{name}{MarkdownExtension}");
        }

        private static string ToDisplayPath(string projectRoot, string absolutePath)
        {
            return MigrationPaths.TryGetProjectPath(projectRoot, absolutePath, out string projectPath) ? projectPath : absolutePath;
        }

        private static string SafeName(string project)
        {
            if (string.IsNullOrEmpty(project))
            {
                return "project";
            }

            StringBuilder name = new StringBuilder(project.Length);
            foreach (char c in project)
            {
                name.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.' ? c : '_');
            }

            return name.ToString();
        }

        private static string RenderAnalyze(AnalysisResult result)
        {
            MarkdownText md = new MarkdownText();
            md.Heading(1, $"Analyze: {result.project}");
            md.Bullet($"Result: **{(result.Passed ? "passed" : "failed")}**, {Plural(result.errors, "error")}, {Plural(result.warnings, "warning")}, " +
                      $"{Number(result.infos)} info");
            string branch = result.detachedHead ? "detached HEAD" : $"branch `{result.branch}`";
            md.Bullet($"Project `{result.project}`, {branch} at `{result.head}`, working tree {(result.workingTreeDirty ? "dirty" : "clean")} " +
                      $"(porcelain `{Short(result.porcelainHash)}`)");
            md.Bullet($"Unity {result.unity}; Quetz Inspector {result.packageVersion} from {Or(result.packageSource, "an unknown source")}");
            md.Bullet($"Odin assemblies loaded: {YesNo(result.odinAssembliesLoaded)}; ODIN_INSPECTOR defined: {YesNo(result.odinInspectorDefined)}; " +
                      $"Odin documentation: {(result.odinDocs.Count > 0 ? string.Join(", ", result.odinDocs) : "none found")}");
            string installRoots = result.odinInstallRoots.Count > 0 ? string.Join(", ", result.odinInstallRoots) : "none found";
            md.Bullet($"Scanned {Plural(result.filesScanned, "file")} ({Number(result.thirdPartyFiles)} third-party, {Number(result.odinInstallFilesSkipped)} in " +
                      $"Odin's own folders skipped) in {Number(result.durationMilliseconds)} ms; {Plural(result.uncheckedArguments, "argument")} not checked");
            md.Bullet($"Odin's own folders: {installRoots}");
            md.Bullet($"Plan: {Plural(result.filesPlanned, "file")}, {Plural(result.editsPlanned, "edit")}, rewrite map version " +
                      $"{Number(result.rewriteMapVersion)}, plan hash `{result.planHash}`");
            md.Blank();
            WriteFindings(md, result.findings, null);
            md.Heading(2, "Plan");
            if (result.plannedFiles.Count == 0)
            {
                md.Line("Nothing to rewrite.");
                md.Blank();
            }
            else
            {
                List<string[]> rules = new List<string[]>();
                foreach (RuleCount rule in result.editsPerRule)
                {
                    rules.Add(new[] { rule.rule, Number(rule.count) });
                }

                md.Table(new[] { "Rule", "Edits" }, rules);
                List<string[]> files = new List<string[]>();
                List<string[]> edits = new List<string[]>();
                foreach (PlannedFileRecord file in result.plannedFiles)
                {
                    files.Add(new[]
                    {
                        file.path, Number(file.edits.Count), YesNo(file.hasUtf8Bom), YesNo(file.endsWithLineTerminator),
                        Terminators(file.lf, file.crLf, file.cr)
                    });
                    foreach (PlannedEditRecord edit in file.edits)
                    {
                        edits.Add(new[] { $"{file.path}:{Number(edit.line)}", edit.rule, Code(edit.before), Code(edit.after) });
                    }
                }

                md.Heading(3, "Files");
                md.Table(new[] { "File", "Edits", "BOM", "Final newline", "Line terminators" }, files);
                md.Heading(3, "Edits");
                md.Table(new[] { "Location", "Rule", "Before", "After" }, edits);
            }

            md.Heading(2, "Attribute applications");
            List<string[]> counts = new List<string[]>();
            foreach (AttributeApplicationCount count in result.attributeCounts)
            {
                counts.Add(new[] { count.name, Number(count.odin), Number(count.quetz) });
            }

            md.Line($"{Number(result.odinAttributeApplications)} through Odin, {Number(result.quetzAttributeApplications)} through Quetz.");
            md.Blank();
            md.Table(new[] { "Attribute", "Odin", "Quetz" }, counts);
            md.Heading(2, "Third-party code left untouched");
            WriteCategory(md, result.findings, MigrationCategories.ThirdParty, "No third-party file mentions Sirenix.");
            md.Heading(2, "Defines and build profiles");
            List<string[]> defines = new List<string[]>();
            foreach (BuildTargetDefines target in result.defines)
            {
                List<string> odin = new List<string>();
                foreach (string define in target.defines)
                {
                    if (define.StartsWith("ODIN_", StringComparison.Ordinal))
                    {
                        odin.Add(define);
                    }
                }

                defines.Add(new[] { target.target, odin.Count > 0 ? string.Join(";", odin) : "-", Number(target.defines.Count) });
            }

            md.Table(new[] { "Build target", "ODIN_ defines", "All defines" }, defines);
            WriteCategory(md, result.findings, MigrationCategories.Defines, "No define file mentions ODIN_.");
            return md.ToString();
        }

        private static string RenderCode(CodeTransferReport report)
        {
            MarkdownText md = new MarkdownText();
            md.Heading(1, $"Code transfer: {report.project} {report.runId}");
            md.Bullet($"Verdict: **{report.verdict}** (phase `{report.phase}`), {Plural(report.errors, "error")}, {Plural(report.warnings, "warning")}, " +
                      $"{Number(report.infos)} info");
            md.Bullet($"Branch `{report.branch}` at `{report.head}`; driven from the {Or(report.driver, "unknown driver")}; Unity {report.unity}; " +
                      $"Quetz Inspector {report.packageVersion}; rewrite map version {Number(report.rewriteMapVersion)}");
            md.Bullet($"{Plural(report.filesWritten, "file")} with {Plural(report.editsWritten, "edit")}; plan hash `{report.planHash}`; backup " +
                      $"`{report.backupFolder}`");
            md.Bullet($"Written {Or(report.writtenUtc, "-")}; compilation started {Or(report.compileStartedUtc, "-")}, finished " +
                      $"{Or(report.compileFinishedUtc, "-")}{(report.compilationRequested ? "; a compilation was requested after 30 s without one" : string.Empty)}");
            if (!string.IsNullOrEmpty(report.settledIn))
            {
                md.Bullet($"Settled in {report.settledIn}");
            }

            if (report.filesStillPlanned >= 0)
            {
                md.Bullet($"A fresh Analyze after the transfer still plans {Plural(report.filesStillPlanned, "file")}");
            }

            md.Blank();
            WriteFindings(md, report.findings, null);
            if (report.compileMessages.Count > 0)
            {
                md.Heading(2, "Compiler errors");
                List<string[]> messages = new List<string[]>();
                foreach (CompilerMessageRecord message in report.compileMessages)
                {
                    messages.Add(new[] { message.assembly, $"{message.file}:{Number(message.line)}", message.message });
                }

                md.Table(new[] { "Assembly", "Location", "Message" }, messages);
            }

            md.Heading(2, "Files");
            List<string[]> files = new List<string[]>();
            List<string[]> edits = new List<string[]>();
            foreach (TransferredFileReport file in report.files)
            {
                files.Add(new[]
                {
                    file.path, Number(file.edits.Count), file.matchesWritten ? "yes" : $"**no** (`{Short(file.currentHash)}`)",
                    $"{YesNo(file.bomBefore)} / {YesNo(file.bomAfter)}", $"{YesNo(file.finalNewlineBefore)} / {YesNo(file.finalNewlineAfter)}",
                    $"{file.terminatorsBefore} / {file.terminatorsAfter}", file.layoutKept ? "yes" : "**no**"
                });
                foreach (PlannedEditRecord edit in file.edits)
                {
                    edits.Add(new[] { $"{file.path}:{Number(edit.line)}", edit.rule, Code(edit.before), Code(edit.after) });
                }
            }

            md.Table(new[] { "File", "Edits", "Holds the written bytes", "BOM before / after", "Final newline before / after", "Terminators before / after", "Layout kept" },
                files);
            md.Heading(2, "Edits");
            List<string[]> rules = new List<string[]>();
            foreach (RuleCount rule in report.editsPerRule)
            {
                rules.Add(new[] { rule.rule, Number(rule.count) });
            }

            md.Table(new[] { "Rule", "Edits" }, rules);
            md.Table(new[] { "Location", "Rule", "Before", "After" }, edits);
            md.Heading(2, "Attribute applications before and after");
            md.Table(new[] { "Attribute", "Odin before", "Quetz before", "Odin after", "Quetz after" }, JoinCounts(report.attributeCountsBefore, report.attributeCountsAfter));
            if (report.assemblies.Count > 0)
            {
                md.Heading(2, "Assemblies holding written files");
                List<string[]> assemblies = new List<string[]>();
                foreach (AssemblyRebuildReport assembly in report.assemblies)
                {
                    assemblies.Add(new[] { assembly.assembly, assembly.outputPath, Or(assembly.lastWriteUtc, "missing"), YesNo(assembly.rebuiltAfterWrite) });
                }

                md.Table(new[] { "Assembly", "Output", "Last written", "Rebuilt after the write" }, assemblies);
            }

            WriteStatus(md, "git status before the transfer", report.gitStatusBefore);
            WriteStatus(md, "git status when the gate settled", report.gitStatusAfter);
            return md.ToString();
        }

        private static string RenderRollback(RollbackReport report)
        {
            MarkdownText md = new MarkdownText();
            md.Heading(1, $"Rollback: {report.project} {report.runId}");
            md.Bullet($"Verdict: **{report.verdict}** (phase `{report.phase}`), {Plural(report.errors, "error")}, {Plural(report.warnings, "warning")}, " +
                      $"{Number(report.infos)} info");
            md.Bullet($"Branch `{report.branch}`; HEAD at the transfer `{report.headAtTransfer}`, now `{report.head}`; driven from the " +
                      $"{Or(report.driver, "unknown driver")}; Unity {report.unity}");
            md.Bullet($"{Number(report.restored)} restored, {Number(report.skipped)} already original, {Plural(report.conflicts, "conflict")} restored on request; " +
                      $"backup `{report.backupFolder}`");
            md.Bullet($"Written {Or(report.writtenUtc, "-")}; compilation finished {Or(report.compileFinishedUtc, "-")}" +
                      (string.IsNullOrEmpty(report.settledIn) ? string.Empty : $"; settled in {report.settledIn}"));
            md.Bullet(report.statusMatchesBefore
                ? "git status equals the status before the transfer: the rollback leaves no diff."
                : $"git status differs from the status before the transfer (`{Short(report.porcelainBefore)}` before, `{Short(report.porcelainAfter)}` now).");
            md.Blank();
            WriteFindings(md, report.findings, null);
            if (report.compileMessages.Count > 0)
            {
                md.Heading(2, "Compiler errors");
                List<string[]> messages = new List<string[]>();
                foreach (CompilerMessageRecord message in report.compileMessages)
                {
                    messages.Add(new[] { message.assembly, $"{message.file}:{Number(message.line)}", message.message });
                }

                md.Table(new[] { "Assembly", "Location", "Message" }, messages);
            }

            md.Heading(2, "Files");
            List<string[]> files = new List<string[]>();
            foreach (RollbackFileReport file in report.files)
            {
                files.Add(new[] { file.path, file.action, file.matchesOriginal ? "yes" : $"**no** (`{Short(file.currentHash)}`)" });
            }

            md.Table(new[] { "File", "Action", "Holds the original bytes" }, files);
            WriteStatus(md, "git status before the transfer", report.gitStatusBefore);
            WriteStatus(md, "git status after the rollback", report.gitStatusAfter);
            return md.ToString();
        }

        private static string RenderPlayerScripts(PlayerScriptsReport report)
        {
            MarkdownText md = new MarkdownText();
            md.Heading(1, $"Player scripts for {report.target}: {report.project}");
            md.Bullet($"Result: **{report.status}**, {Plural(report.errors, "error")}, {Plural(report.warnings, "warning")}");
            md.Bullet($"Branch `{report.branch}` at `{report.head}`; Unity {report.unity}; {Number(report.durationMilliseconds)} ms");
            md.Bullet($"Output `{report.outputFolder}`");
            md.Bullet($"Defines: {(report.defines.Count > 0 ? string.Join(";", report.defines) : "none")}");
            md.Blank();
            WriteFindings(md, report.findings, null);
            md.Heading(2, "Assemblies compiled");
            if (report.assemblies.Count == 0)
            {
                md.Line("None.");
                md.Blank();
            }
            else
            {
                foreach (string assembly in report.assemblies)
                {
                    md.Bullet(assembly);
                }

                md.Blank();
            }

            return md.ToString();
        }

        private static void WriteFindings(MarkdownText md, List<MigrationFinding> findings, string category)
        {
            string[] severities = { MigrationSeverity.Error, MigrationSeverity.Warning, MigrationSeverity.Info };
            string[] titles = { "Errors", "Warnings", "Info" };
            for (int i = 0; i < severities.Length; i++)
            {
                List<string[]> rows = new List<string[]>();
                foreach (MigrationFinding finding in findings)
                {
                    if (finding.severity == severities[i] && (category == null || finding.category == category))
                    {
                        rows.Add(new[] { finding.code, finding.Location, finding.message });
                    }
                }

                md.Heading(2, $"{titles[i]} ({Number(rows.Count)})");
                if (rows.Count == 0)
                {
                    md.Line("None.");
                    md.Blank();
                }
                else
                {
                    md.Table(new[] { "Code", "Location", "Message" }, rows);
                }
            }
        }

        private static void WriteCategory(MarkdownText md, List<MigrationFinding> findings, string category, string none)
        {
            List<string[]> rows = new List<string[]>();
            foreach (MigrationFinding finding in findings)
            {
                if (finding.category == category)
                {
                    rows.Add(new[] { finding.severity, finding.code, finding.Location, finding.message });
                }
            }

            if (rows.Count == 0)
            {
                md.Line(none);
                md.Blank();
                return;
            }

            md.Table(new[] { "Severity", "Code", "Location", "Message" }, rows);
        }

        private static void WriteStatus(MarkdownText md, string title, List<string> lines)
        {
            md.Heading(2, title);
            if (lines.Count == 0)
            {
                md.Line("Clean.");
                md.Blank();
                return;
            }

            md.Line("```");
            foreach (string line in lines)
            {
                md.Line(line);
            }

            md.Line("```");
            md.Blank();
        }

        private static List<string[]> JoinCounts(List<AttributeApplicationCount> before, List<AttributeApplicationCount> after)
        {
            SortedDictionary<string, int[]> joined = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
            foreach (AttributeApplicationCount count in before)
            {
                Slot(joined, count.name)[0] += count.odin;
                Slot(joined, count.name)[1] += count.quetz;
            }

            foreach (AttributeApplicationCount count in after)
            {
                Slot(joined, count.name)[2] += count.odin;
                Slot(joined, count.name)[3] += count.quetz;
            }

            List<string[]> rows = new List<string[]>();
            foreach (KeyValuePair<string, int[]> pair in joined)
            {
                rows.Add(new[] { pair.Key, Number(pair.Value[0]), Number(pair.Value[1]), Number(pair.Value[2]), Number(pair.Value[3]) });
            }

            return rows;
        }

        private static int[] Slot(SortedDictionary<string, int[]> joined, string name)
        {
            if (!joined.TryGetValue(name, out int[] slot))
            {
                slot = new int[4];
                joined.Add(name, slot);
            }

            return slot;
        }

        private static string Terminators(int lf, int crLf, int cr)
        {
            return new TerminatorCounts(lf, crLf, cr).Describe();
        }

        private static string Code(string text)
        {
            return string.IsNullOrEmpty(text) ? "(nothing)" : "`" + text.Replace("`", "'") + "`";
        }

        private static string Number(long value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private static string Plural(long value, string noun)
        {
            return value == 1 ? $"{Number(value)} {noun}" : $"{Number(value)} {noun}s";
        }

        private static string YesNo(bool value)
        {
            return value ? "yes" : "no";
        }

        private static string Or(string value, string fallback)
        {
            return string.IsNullOrEmpty(value) ? fallback : value;
        }

        private static string Short(string hash)
        {
            return string.IsNullOrEmpty(hash) ? "-" : hash.Substring(0, Math.Min(10, hash.Length));
        }

        /// <summary>A small Markdown builder; table cells are escaped and shortened.</summary>
        private sealed class MarkdownText
        {
            private readonly StringBuilder text = new StringBuilder();

            public void Heading(int level, string title)
            {
                text.Append('#', level).Append(' ').Append(Escape(title)).Append('\n').Append('\n');
            }

            public void Line(string line)
            {
                text.Append(line).Append('\n');
            }

            public void Bullet(string line)
            {
                text.Append("- ").Append(line).Append('\n');
            }

            public void Blank()
            {
                text.Append('\n');
            }

            public void Table(string[] headers, List<string[]> rows)
            {
                if (rows.Count == 0)
                {
                    Line("None.");
                    Blank();
                    return;
                }

                Row(headers);
                text.Append('|');
                for (int i = 0; i < headers.Length; i++)
                {
                    text.Append(" --- |");
                }

                text.Append('\n');
                foreach (string[] row in rows)
                {
                    Row(row);
                }

                Blank();
            }

            public override string ToString()
            {
                return text.ToString();
            }

            private void Row(string[] cells)
            {
                text.Append('|');
                foreach (string cell in cells)
                {
                    text.Append(' ').Append(Escape(cell)).Append(" |");
                }

                text.Append('\n');
            }

            private static string Escape(string value)
            {
                if (string.IsNullOrEmpty(value))
                {
                    return string.Empty;
                }

                string escaped = value.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Replace("|", "\\|");
                return escaped.Length > MaxCellLength ? escaped.Substring(0, MaxCellLength) + "..." : escaped;
            }
        }
    }
}