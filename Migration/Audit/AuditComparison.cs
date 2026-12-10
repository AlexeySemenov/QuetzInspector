using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PD.QuetzInspector.Migration.Audit
{
    /// <summary>One level of a comparison: what it measures, the measure before and after, and how many differences it found.</summary>
    [Serializable]
    internal sealed class AuditLevelResult
    {
        public string level = string.Empty;
        public string measure = string.Empty;

        /// <summary>False when the level could not be compared, such as an objects level captured on one side only.</summary>
        public bool compared = true;

        public long before;
        public long after;
        public int errors;
        public int notes;

        /// <summary>Differences counted but not listed, beyond the per-level limit.</summary>
        public int omitted;
    }

    /// <summary>One difference between the snapshots. Errors fail the comparison; notes are expected changes, listed for people.</summary>
    [Serializable]
    internal sealed class AuditDifference
    {
        public string level = string.Empty;
        public string code = string.Empty;
        public string severity = string.Empty;
        public string path = string.Empty;
        public int line;
        public string message = string.Empty;

        public bool IsError => severity == MigrationSeverity.Error;
    }

    /// <summary>The result of AuditCompare.Compare: equal when no level found an error difference.</summary>
    [Serializable]
    internal sealed class AuditComparison
    {
        public const int MaxDifferencesPerLevel = 200;

        private const int MaxMarkdownDifferencesPerLevel = 50;
        private const string GlobalLevel = "audit";

        public int errors;
        public int notes;
        public string beforeGeneratedUtc = string.Empty;
        public string afterGeneratedUtc = string.Empty;
        public List<AuditLevelResult> levels = new List<AuditLevelResult>();
        public List<AuditDifference> differences = new List<AuditDifference>();

        public bool Equal => errors == 0;

        public AuditLevelResult Level(string level)
        {
            foreach (AuditLevelResult result in levels)
            {
                if (result.level == level)
                {
                    return result;
                }
            }

            return null;
        }

        /// <summary>One line: equal, or the error count per level.</summary>
        public string Summary()
        {
            if (Equal)
            {
                return notes == 0
                    ? "Reference audit: before and after are equal on every level."
                    : string.Format(CultureInfo.InvariantCulture, "Reference audit: before and after are equal; {0} expected change(s) are listed as notes.", notes);
            }

            StringBuilder perLevel = new StringBuilder();
            foreach (AuditLevelResult level in levels)
            {
                if (level.errors > 0)
                {
                    perLevel.Append(perLevel.Length == 0 ? string.Empty : ", ").Append(level.level).Append(' ').Append(level.errors.ToString(CultureInfo.InvariantCulture));
                }
            }

            return string.Format(CultureInfo.InvariantCulture, "Reference audit: {0} difference(s) between before and after ({1}).", errors,
                perLevel.Length > 0 ? perLevel.ToString() : GlobalLevel);
        }

        /// <summary>A summary finding, one finding per listed difference and one per level whose differences were cut off.</summary>
        public List<MigrationFinding> ToFindings()
        {
            List<MigrationFinding> findings = new List<MigrationFinding>
            {
                MigrationFinding.Info(AuditFindingCodes.ComparisonSummary, AuditCategories.Audit, Summary())
            };

            foreach (AuditDifference difference in differences)
            {
                string category = AuditCategories.OfLevel(difference.level);
                findings.Add(difference.IsError
                    ? MigrationFinding.Error(difference.code, category, difference.message, difference.path, difference.line)
                    : MigrationFinding.Info(difference.code, category, difference.message, difference.path, difference.line));
            }

            foreach (AuditLevelResult level in levels)
            {
                if (level.omitted > 0)
                {
                    findings.Add(MigrationFinding.Info(AuditFindingCodes.DifferencesOmitted, AuditCategories.OfLevel(level.level),
                        string.Format(CultureInfo.InvariantCulture, "{0} more difference(s) of the {1} level are counted but not listed.", level.omitted, level.level)));
                }
            }

            return findings;
        }

        /// <summary>Appends a "Reference audit" section: the level table, then the listed differences grouped by level.</summary>
        public void AppendMarkdown(StringBuilder markdown)
        {
            CultureInfo invariant = CultureInfo.InvariantCulture;
            markdown.AppendLine("## Reference audit");
            markdown.AppendLine();
            markdown.AppendLine(Equal ? "**Equal**: no reference was lost." : string.Format(invariant, "**Not equal**: {0} difference(s).", errors));
            if (beforeGeneratedUtc.Length > 0 || afterGeneratedUtc.Length > 0)
            {
                markdown.AppendLine();
                markdown.AppendLine(string.Format(invariant, "Before: {0}. After: {1}.", Dash(beforeGeneratedUtc), Dash(afterGeneratedUtc)));
            }

            markdown.AppendLine();
            markdown.AppendLine("| Level | Measure | Before | After | Errors | Notes |");
            markdown.AppendLine("|---|---|---:|---:|---:|---:|");
            foreach (AuditLevelResult level in levels)
            {
                markdown.AppendLine(string.Format(invariant, "| {0} | {1} | {2} | {3} | {4} | {5} |", level.level, Cell(level.measure),
                    level.compared ? level.before.ToString(invariant) : "-", level.compared ? level.after.ToString(invariant) : "-", level.errors, level.notes));
            }

            if (differences.Count == 0)
            {
                return;
            }

            markdown.AppendLine();
            markdown.AppendLine("### Differences");
            string current = null;
            int listed = 0;
            foreach (AuditDifference difference in differences)
            {
                if (difference.level != current)
                {
                    current = difference.level;
                    listed = 0;
                    markdown.AppendLine();
                    markdown.AppendLine("#### " + current);
                    markdown.AppendLine();
                }

                if (listed++ >= MaxMarkdownDifferencesPerLevel)
                {
                    if (listed == MaxMarkdownDifferencesPerLevel + 1)
                    {
                        markdown.AppendLine("- ... more in the JSON report.");
                    }

                    continue;
                }

                string location = difference.path.Length == 0 ? string.Empty
                    : difference.line > 0 ? string.Format(invariant, " `{0}:{1}`", difference.path, difference.line)
                    : string.Format(invariant, " `{0}`", difference.path);
                markdown.AppendLine(string.Format(invariant, "- `{0}` {1}{2}: {3}", difference.code, difference.severity, location, OneLine(difference.message)));
            }
        }

        internal AuditLevelResult AddLevel(string level, string measure)
        {
            AuditLevelResult result = new AuditLevelResult { level = level, measure = measure };
            levels.Add(result);
            return result;
        }

        internal void Add(string level, string code, bool error, string path, int line, string message)
        {
            AuditLevelResult result = Level(level);
            if (error)
            {
                errors++;
            }
            else
            {
                notes++;
            }

            if (result != null)
            {
                if (error)
                {
                    result.errors++;
                }
                else
                {
                    result.notes++;
                }

                if (result.errors + result.notes > MaxDifferencesPerLevel)
                {
                    result.omitted++;
                    return;
                }
            }

            differences.Add(new AuditDifference
            {
                level = result != null ? level : GlobalLevel,
                code = code,
                severity = error ? MigrationSeverity.Error : MigrationSeverity.Info,
                path = path ?? string.Empty,
                line = line,
                message = message ?? string.Empty
            });
        }

        /// <summary>Orders the listed differences by level, keeping each level's own order.</summary>
        internal void SortByLevel()
        {
            List<AuditDifference> sorted = new List<AuditDifference>(differences.Count);
            foreach (AuditDifference difference in differences)
            {
                if (difference.level == GlobalLevel)
                {
                    sorted.Add(difference);
                }
            }

            foreach (string level in AuditLevels.All)
            {
                foreach (AuditDifference difference in differences)
                {
                    if (difference.level == level)
                    {
                        sorted.Add(difference);
                    }
                }
            }

            differences = sorted;
        }

        private static string Dash(string value)
        {
            return string.IsNullOrEmpty(value) ? "-" : value;
        }

        private static string Cell(string value)
        {
            return OneLine(value).Replace("|", "\\|");
        }

        private static string OneLine(string value)
        {
            return (value ?? string.Empty).Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');
        }
    }
}