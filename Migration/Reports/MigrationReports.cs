using System;
using System.Collections.Generic;
using System.Globalization;
using PD.QuetzInspector.Migration.Analysis;
using PD.QuetzInspector.Migration.State;

namespace PD.QuetzInspector.Migration.Reports
{
    /// <summary>The UTC formats every migration file uses: compact stamps in file names, ISO 8601 inside reports and state.</summary>
    internal static class MigrationClock
    {
        public static string Stamp(DateTime utc)
        {
            return utc.ToString("yyyyMMddTHHmmssZ", CultureInfo.InvariantCulture);
        }

        public static string Iso(DateTime utc)
        {
            return utc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        }

        /// <summary>The ISO text of UTC ticks; empty for zero.</summary>
        public static string IsoFromTicks(long ticks)
        {
            return ticks > 0L ? Iso(new DateTime(ticks, DateTimeKind.Utc)) : string.Empty;
        }

        public static string StampFromTicks(long ticks)
        {
            return ticks > 0L ? Stamp(new DateTime(ticks, DateTimeKind.Utc)) : Stamp(DateTime.UtcNow);
        }
    }

    /// <summary>One written file in a code transfer report: its hashes, its edits and the layout facts before and after.</summary>
    [Serializable]
    internal sealed class TransferredFileReport
    {
        public string path = string.Empty;
        public string originalHash = string.Empty;
        public string writtenHash = string.Empty;

        /// <summary>The hash on disk when the report was written; empty when the file could not be read.</summary>
        public string currentHash = string.Empty;

        public bool matchesWritten;
        public bool bomBefore;
        public bool bomAfter;
        public bool finalNewlineBefore;
        public bool finalNewlineAfter;
        public string terminatorsBefore = string.Empty;
        public string terminatorsAfter = string.Empty;

        /// <summary>BOM, final newline and the kinds of line terminators are the same before and after.</summary>
        public bool layoutKept;

        public List<PlannedEditRecord> edits = new List<PlannedEditRecord>();
    }

    /// <summary>A compiled assembly that holds written files, and whether its output was rebuilt after the write.</summary>
    [Serializable]
    internal sealed class AssemblyRebuildReport
    {
        public string assembly = string.Empty;
        public string outputPath = string.Empty;
        public string lastWriteUtc = string.Empty;
        public bool rebuiltAfterWrite;
    }

    /// <summary>The report of one code transfer, written when it is planned from the command line and again when its gate settles.</summary>
    [Serializable]
    internal sealed class CodeTransferReport
    {
        public const int CurrentSchema = 1;

        public int schema = CurrentSchema;
        public string project = string.Empty;
        public string unity = string.Empty;
        public string packageVersion = string.Empty;
        public int rewriteMapVersion;
        public string branch = string.Empty;
        public string head = string.Empty;
        public string runId = string.Empty;
        public string driver = string.Empty;
        public string phase = string.Empty;
        public string verdict = string.Empty;

        /// <summary>Where the gate settled: the writing domain, a new domain, a new editor session or a command-line run.</summary>
        public string settledIn = string.Empty;

        public string planHash = string.Empty;
        public string porcelainBefore = string.Empty;
        public string backupFolder = string.Empty;
        public string writtenUtc = string.Empty;
        public string compileStartedUtc = string.Empty;
        public string compileFinishedUtc = string.Empty;
        public bool compilationRequested;
        public int filesWritten;
        public int editsWritten;
        public int errors;
        public int warnings;
        public int infos;

        /// <summary>Files a fresh Analyze still plans after the transfer; -1 when it was not run.</summary>
        public int filesStillPlanned = -1;

        public List<RuleCount> editsPerRule = new List<RuleCount>();
        public List<AttributeApplicationCount> attributeCountsBefore = new List<AttributeApplicationCount>();
        public List<AttributeApplicationCount> attributeCountsAfter = new List<AttributeApplicationCount>();
        public List<TransferredFileReport> files = new List<TransferredFileReport>();
        public List<AssemblyRebuildReport> assemblies = new List<AssemblyRebuildReport>();
        public List<CompilerMessageRecord> compileMessages = new List<CompilerMessageRecord>();
        public List<string> gitStatusBefore = new List<string>();
        public List<string> gitStatusAfter = new List<string>();
        public List<MigrationFinding> findings = new List<MigrationFinding>();
        public string generatedUtc = string.Empty;
    }

    /// <summary>One file of a rollback: what the rollback decided for it and what the disk holds afterwards.</summary>
    [Serializable]
    internal sealed class RollbackFileReport
    {
        public string path = string.Empty;

        /// <summary>restore, skip or conflict.</summary>
        public string action = string.Empty;

        public string originalHash = string.Empty;
        public string writtenHash = string.Empty;
        public string currentHash = string.Empty;
        public bool matchesOriginal;
    }

    /// <summary>The report of one rollback, written when it is written from the command line and again when its gate settles.</summary>
    [Serializable]
    internal sealed class RollbackReport
    {
        public const int CurrentSchema = 1;

        public int schema = CurrentSchema;
        public string project = string.Empty;
        public string unity = string.Empty;
        public string branch = string.Empty;
        public string headAtTransfer = string.Empty;
        public string head = string.Empty;
        public string runId = string.Empty;
        public string driver = string.Empty;
        public string phase = string.Empty;
        public string verdict = string.Empty;
        public string settledIn = string.Empty;
        public string backupFolder = string.Empty;
        public string writtenUtc = string.Empty;
        public string compileFinishedUtc = string.Empty;
        public int restored;
        public int skipped;
        public int conflicts;
        public string porcelainBefore = string.Empty;
        public string porcelainAfter = string.Empty;

        /// <summary>git status equals the status before the transfer: the transfer and the rollback left no diff behind.</summary>
        public bool statusMatchesBefore;

        public List<string> gitStatusBefore = new List<string>();
        public List<string> gitStatusAfter = new List<string>();
        public List<RollbackFileReport> files = new List<RollbackFileReport>();
        public List<CompilerMessageRecord> compileMessages = new List<CompilerMessageRecord>();
        public List<MigrationFinding> findings = new List<MigrationFinding>();
        public int errors;
        public int warnings;
        public int infos;
        public string generatedUtc = string.Empty;
    }

    /// <summary>The report of one compile of the player scripts for a build target.</summary>
    [Serializable]
    internal sealed class PlayerScriptsReport
    {
        public const int CurrentSchema = 1;

        public int schema = CurrentSchema;
        public string project = string.Empty;
        public string unity = string.Empty;
        public string branch = string.Empty;
        public string head = string.Empty;
        public string target = string.Empty;
        public string status = string.Empty;
        public string outputFolder = string.Empty;
        public long durationMilliseconds;
        public List<string> defines = new List<string>();
        public List<string> assemblies = new List<string>();
        public int errors;
        public int warnings;
        public List<MigrationFinding> findings = new List<MigrationFinding>();
        public string generatedUtc = string.Empty;
    }

    /// <summary>Counts a findings list by severity.</summary>
    internal static class FindingCounts
    {
        public static void Count(IEnumerable<MigrationFinding> findings, out int errors, out int warnings, out int infos)
        {
            errors = 0;
            warnings = 0;
            infos = 0;
            if (findings == null)
            {
                return;
            }

            foreach (MigrationFinding finding in findings)
            {
                if (finding.IsError)
                {
                    errors++;
                }
                else if (finding.IsWarning)
                {
                    warnings++;
                }
                else
                {
                    infos++;
                }
            }
        }
    }
}