using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using PD.QuetzInspector.Migration.Analysis;
using PD.QuetzInspector.Migration.Reports;
using PD.QuetzInspector.Migration.State;
using PD.QuetzInspector.Migration.Transfer;

namespace PD.QuetzInspector.Migration.Steps
{
    /// <summary>
    /// The migration report the project commits with the migration: every replacement with its file and line, the attribute counts
    /// before and after, what the removal and the cleanup did, the exceptions left, and the verdicts of the checks. It is written to
    /// Docs/quetz-migration.md, or docs/ when the project keeps its documents there.
    /// </summary>
    internal static class ProjectReport
    {
        public const string FileName = "quetz-migration.md";

        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        /// <summary>The project path the report goes to.</summary>
        public static string PathFor(string projectRoot)
        {
            // The folder's name as it is on disk: the file system may ignore case, but git and the allow file's globs do not.
            string[] folders = Array.Empty<string>();
            try
            {
                folders = Directory.GetDirectories(MigrationPaths.Normalize(projectRoot));
            }
            catch (Exception exception) when (TransferFiles.IsFileError(exception))
            {
                // An unreadable root gets the default folder; the write then reports the failure.
            }

            foreach (string preferred in new[] { "Docs", "Documentation" })
            {
                foreach (string folder in folders)
                {
                    string name = Path.GetFileName(folder);
                    if (string.Equals(name, preferred, StringComparison.OrdinalIgnoreCase))
                    {
                        return name + "/" + FileName;
                    }
                }
            }

            return "Docs/" + FileName;
        }

        public static string Render(string projectRoot, MigrationState state, AnalysisResult after)
        {
            StepMarkdown md = new StepMarkdown();
            md.Heading(1, "Migration from Odin Inspector to Quetz Inspector");
            md.Line($"Written by the migration wizard of Quetz Inspector {after.packageVersion} on {MigrationClock.Iso(DateTime.UtcNow)}, Unity {after.unity}, branch " +
                    $"`{state.snapshot.branch}` from `{TransferFiles.Short(state.snapshot.head)}`.");
            md.Blank();
            md.Heading(2, "Checks");
            md.Table(new[] { "Step", "Verdict", "Detail" }, new List<string[]>
            {
                new[] { "Snapshot before", state.snapshot.status, $"reference audit taken; Odin golden master {state.snapshot.odinDumpStatus}" },
                new[] { "Code transfer", state.code.phase, $"{StepMarkdown.Plural(state.code.files.Count, "file")} rewritten" },
                new[] { "Remove Odin", state.removal.phase, $"{string.Join(", ", state.removal.removedRoots)}; {string.Join(", ", state.removal.removedDefines)}" },
                new[] { "Reference audit", state.verify.auditEqual ? "equal" : "differs", state.verify.auditSummary },
                new[] { "Golden master", state.verify.goldenMasterStatus, "Quetz against Odin, " + VerifyStep.GoldenMasterScope(state.verify.goldenMasterPhase) },
                new[] { "Inspect All", state.verify.inspectAllStatus, "every activated object drawn; nothing dirtied, no console error" },
                new[] { "git status", state.verify.unexpectedChanges.Count == 0 ? "expected classes only" : "unexpected changes", StepMarkdown.Plural(state.verify.unexpectedChanges.Count, "unexpected change") },
                new[] { "Trace cleanup", state.cleanup.phase, $"{StepMarkdown.Plural(state.cleanup.deleted.Count, "file")} deleted, {StepMarkdown.Plural(state.cleanup.edited.Count, "file")} edited" }
            });

            md.Heading(2, "Attribute applications");
            List<string[]> counts = new List<string[]>();
            Dictionary<string, AttributeApplicationCount> afterCounts = new Dictionary<string, AttributeApplicationCount>(StringComparer.Ordinal);
            foreach (AttributeApplicationCount count in after.attributeCounts)
            {
                afterCounts[count.name] = count;
            }

            BackupManifest manifest = null;
            BackupStore.TryLoad(projectRoot, state.code.backupFolder, out manifest, new List<MigrationFinding>());
            if (manifest != null)
            {
                foreach (AttributeApplicationCount count in manifest.attributeCountsBefore)
                {
                    afterCounts.TryGetValue(count.name, out AttributeApplicationCount later);
                    counts.Add(new[] { count.name, StepMarkdown.Number(count.odin + count.quetz), StepMarkdown.Number(later == null ? 0 : later.odin + later.quetz) });
                }
            }

            md.Table(new[] { "Attribute", "Before", "After" }, counts);
            md.Heading(2, "Replacements");
            List<string[]> edits = new List<string[]>();
            if (manifest != null)
            {
                foreach (BackupEntry file in manifest.files)
                {
                    foreach (PlannedEditRecord edit in file.edits)
                    {
                        edits.Add(new[] { $"{file.path}:{StepMarkdown.Number(edit.line)}", edit.rule, Code(edit.before), Code(edit.after) });
                    }
                }
            }

            md.Table(new[] { "Where", "Rule", "Before", "After" }, edits);
            md.Heading(2, "Removed");
            md.Bullet($"Folders: {string.Join(", ", state.removal.removedRoots)} ({StepMarkdown.Plural(state.removal.removedFiles, "file")} with their .meta files)");
            md.Bullet($"Defines on every build target: {string.Join(", ", state.removal.removedDefines)}");
            foreach (string path in state.cleanup.deleted)
            {
                md.Bullet($"`{path}`");
            }

            md.Blank();
            md.Heading(2, "Edited by the trace cleanup");
            foreach (string path in state.cleanup.edited)
            {
                md.Bullet($"`{path}`");
            }

            md.Blank();
            md.Heading(2, "Odin mentions left on purpose");
            md.Line("Listed in `.githooks/quetz-odin-traces.allow`; the hook and the check accept them.");
            md.Blank();
            foreach (string exception in state.cleanup.exceptions)
            {
                md.Bullet(exception);
            }

            md.Blank();
            md.Heading(2, "After the commit");
            md.Bullet("Run `git config core.hooksPath .githooks` once per clone, so the pre-commit hook stops Odin code from coming back.");
            md.Bullet("A branch made before the migration first merges this line into itself, then runs the wizard; see the package's Documentation~/Migration.md.");
            return md.ToString();
        }

        public static bool TryWrite(string projectRoot, string projectPath, string text, List<MigrationFinding> findings)
        {
            try
            {
                string absolute = MigrationPaths.ToAbsolute(projectRoot, projectPath);
                Directory.CreateDirectory(Path.GetDirectoryName(absolute) ?? projectRoot);
                File.WriteAllText(absolute, text, Utf8);
                return true;
            }
            catch (Exception exception) when (TransferFiles.IsFileError(exception))
            {
                findings.Add(MigrationFinding.Error(StepFindingCodes.ReportFailed, StepCategories.Guard, "The migration report cannot be written: " + exception.Message,
                    projectPath));
                return false;
            }
        }

        private static string Code(string text)
        {
            return string.IsNullOrEmpty(text) ? string.Empty : "`" + text.Trim().Replace("`", "'") + "`";
        }
    }
}