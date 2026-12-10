using System;
using System.Collections.Generic;
using System.Text;
using PD.QuetzInspector.Editor.Utilities;
using PD.QuetzInspector.Migration.Analysis;
using PD.QuetzInspector.Migration.Audit;
using PD.QuetzInspector.Migration.Mapping;
using UnityEditor;

namespace PD.QuetzInspector.Migration.Steps
{
    /// <summary>
    /// The reference audit as the snapshot and verify steps call it: the capture with the same options on both sides, Analyze's
    /// attribute counts and the Sirenix forms it still plans as the code level, and the comparison.
    /// </summary>
    internal static class AuditBridge
    {
        private const int MaxLocations = 50;

        /// <summary>Takes the audit, with Analyze's attribute counts as its code level, and saves it; false, with findings, when it failed.</summary>
        public static bool Capture(string projectRoot, List<string> removedRoots, AnalysisResult analysis, string absolutePath, List<MigrationFinding> findings,
            out string summary)
        {
            AuditOptions options = new AuditOptions { LoadObjects = true, IncludeScenes = true, RemovedRoots = new List<string>(removedRoots) };
            AuditSnapshot snapshot = ReferenceAudit.Capture(projectRoot, options, findings);
            if (snapshot == null)
            {
                summary = "not taken";
                return false;
            }

            snapshot.branch = analysis.branch;
            snapshot.head = analysis.head;
            FillCode(snapshot.code, analysis);
            summary = ReferenceAudit.Describe(snapshot);
            return ReferenceAudit.TrySave(absolutePath, snapshot, findings);
        }

        /// <summary>Compares two saved audits; true when they are equal. Differences go to the findings.</summary>
        public static bool Compare(string beforePath, string afterPath, List<MigrationFinding> findings, out string summary)
        {
            AuditComparison comparison = Load(beforePath, afterPath, findings);
            if (comparison == null)
            {
                summary = "not compared";
                return false;
            }

            DemoteIgnored(comparison);
            findings.AddRange(comparison.ToFindings());
            summary = comparison.Summary();
            return comparison.Equal;
        }

        public static void AppendComparison(string beforePath, string afterPath, StepMarkdown markdown)
        {
            AuditComparison comparison = Load(beforePath, afterPath, new List<MigrationFinding>());
            if (comparison != null)
            {
                DemoteIgnored(comparison);
                comparison.AppendMarkdown(markdown.Builder);
            }
        }

        private static AuditComparison Load(string beforePath, string afterPath, List<MigrationFinding> findings)
        {
            if (!ReferenceAudit.TryLoad(beforePath, out AuditSnapshot before, findings) || !ReferenceAudit.TryLoad(afterPath, out AuditSnapshot after, findings))
            {
                return null;
            }

            return AuditCompare.Compare(before, after);
        }

        private static bool IsRemovedByTransfer(string name)
        {
            foreach (RemovedAttributeRule rule in RewriteMap.RemovedAttributes)
            {
                if (string.Equals(rule.ShortName, name, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        // A file git ignores is generated, not the project's: a drawer that writes its own cache while it draws, for example. Its
        // differences become notes; they cannot lose a reference the repository holds.
        private static void DemoteIgnored(AuditComparison comparison)
        {
            List<AuditDifference> candidates = comparison.differences.FindAll(difference => difference.IsError && !string.IsNullOrEmpty(difference.path));
            if (candidates.Count == 0)
            {
                return;
            }

            StringBuilder arguments = new StringBuilder("check-ignore --");
            foreach (AuditDifference difference in candidates)
            {
                arguments.Append(" \"").Append(difference.path.Replace("\"", string.Empty)).Append('"');
            }

            GitResult result = GitRunner.Run(Context.MigrationContextCapture.ProjectRoot, arguments.ToString(), GitRunner.DefaultTimeoutMilliseconds);
            HashSet<string> ignored = new HashSet<string>(MigrationPaths.PathComparer);
            foreach (string line in (result.StandardOutput ?? string.Empty).Split('\n'))
            {
                string path = line.Trim();
                if (path.Length > 0)
                {
                    ignored.Add(path);
                }
            }

            foreach (AuditDifference difference in candidates)
            {
                if (!ignored.Contains(difference.path))
                {
                    continue;
                }

                difference.severity = MigrationSeverity.Info;
                difference.message += " The file is ignored by git: generated, not part of the project.";
                comparison.errors--;
                comparison.notes++;
                AuditLevelResult level = comparison.levels.Find(candidate => candidate.level == difference.level);
                if (level != null)
                {
                    level.errors--;
                    level.notes++;
                }
            }
        }

        // Every application by name, the mapped Sirenix forms a transfer would still rewrite, and the unmapped Sirenix names. An
        // attribute the rewrite map removes, such as [OdinDrawer], is left out: the transfer deletes it on purpose.
        private static void FillCode(AuditCodeSection code, AnalysisResult analysis)
        {
            code.captured = true;
            foreach (AttributeApplicationCount count in analysis.attributeCounts)
            {
                if (!IsRemovedByTransfer(count.name))
                {
                    code.attributes.Add(count);
                }
            }
            code.sirenixMentions = analysis.editsPlanned;
            if (analysis.Plan != null)
            {
                foreach (Rewrite.PlannedFile file in analysis.Plan.Files)
                {
                    if (code.sirenixMentionLocations.Count < MaxLocations)
                    {
                        code.sirenixMentionLocations.Add(file.Path);
                    }
                }
            }

            foreach (MigrationFinding finding in analysis.findings)
            {
                if (finding.code == MigrationFindingCodes.UnmappedSirenixUsing || finding.code == MigrationFindingCodes.UnmappedSirenixName ||
                    finding.code == MigrationFindingCodes.UnmappedEditorType)
                {
                    code.sirenixMentions++;
                    if (code.sirenixMentionLocations.Count < MaxLocations)
                    {
                        code.sirenixMentionLocations.Add(finding.Location);
                    }
                }
            }

            if (EditorUtility.scriptCompilationFailed)
            {
                code.compileErrors = 1;
                code.compileMessages.Add("The project's scripts do not compile (see the console).");
            }
        }
    }
}