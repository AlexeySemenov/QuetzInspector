using System;
using System.Collections.Generic;
using PD.QuetzInspector.Migration.Mapping;
using PD.QuetzInspector.Migration.Rewrite;
using PD.QuetzInspector.Migration.Steps;

namespace PD.QuetzInspector.Migration.State
{
    /// <summary>The phases of a code transfer and of its rollback, as state.json stores them.</summary>
    internal static class CodeTransferPhases
    {
        public const string None = "";
        public const string Writing = "writing";
        public const string WriteFailedRestored = "writeFailedRestored";
        public const string AwaitingCompile = "awaitingCompile";
        public const string Compiling = "compiling";
        public const string CompiledClean = "compiledClean";
        public const string CompileFailed = "compileFailed";
        public const string Verified = "verified";
        public const string Failed = "failed";
        public const string Unknown = "unknown";
        public const string RollingBack = "rollingBack";
        public const string RollbackAwaitingCompile = "rollbackAwaitingCompile";
        public const string RollbackCompiling = "rollbackCompiling";
        public const string RollbackFailed = "rollbackFailed";
        public const string RolledBack = "rolledBack";

        /// <summary>
        /// Every file holds its original bytes again, but git status differs from before the transfer in files the transfer never
        /// wrote. Not verified; a later rollback checks again and turns it into rolledBack once the difference is gone.
        /// </summary>
        public const string RolledBackStatusDiffers = "rolledBackStatusDiffers";

        /// <summary>A write or a compile gate that has not been settled yet.</summary>
        public static bool IsPending(string phase)
        {
            switch (phase)
            {
                case Writing:
                case AwaitingCompile:
                case Compiling:
                case CompiledClean:
                case Unknown:
                case RollingBack:
                case RollbackAwaitingCompile:
                case RollbackCompiling:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>True when a new Analyze must wait: a gate is pending, or a failed transfer or rollback still needs a rollback.</summary>
        public static bool BlocksAnalyze(string phase)
        {
            return IsPending(phase) || phase == CompileFailed || phase == Failed || phase == RollbackFailed;
        }
    }

    /// <summary>The status strings of the analyze record.</summary>
    internal static class AnalyzeStatuses
    {
        public const string NotRun = "";
        public const string Passed = "passed";
        public const string Failed = "failed";
    }

    /// <summary>The contents of Library/QuetzInspector/Migration/state.json. Public fields, so JsonUtility reads and writes it.</summary>
    [Serializable]
    internal sealed class MigrationState
    {
        public const int CurrentSchema = 1;

        public int schema = CurrentSchema;
        public string packageVersion = string.Empty;
        public int rewriteMapVersion = RewriteMap.Version;

        /// <summary>A branch the person explicitly allowed the transfer on; empty when none was.</summary>
        public string allowedBranch = string.Empty;

        public AnalyzeRecord analyze = new AnalyzeRecord();
        public SnapshotRecord snapshot = new SnapshotRecord();
        public CodeTransferRecord code = new CodeTransferRecord();
        public RemovalRecord removal = new RemovalRecord();
        public VerifyRecord verify = new VerifyRecord();
        public CleanupRecord cleanup = new CleanupRecord();
        public GuardRecord guard = new GuardRecord();
        public PlayerScriptsRecord playerScripts = new PlayerScriptsRecord();
        public string updatedUtc = string.Empty;
    }

    /// <summary>The last Analyze run: what it saw and what it planned.</summary>
    [Serializable]
    internal sealed class AnalyzeRecord
    {
        public string status = AnalyzeStatuses.NotRun;
        public string project = string.Empty;
        public string branch = string.Empty;
        public string head = string.Empty;
        public string porcelainHash = string.Empty;
        public string planHash = string.Empty;
        public int filesScanned;
        public int filesPlanned;
        public int editsPlanned;
        public int errors;
        public int warnings;
        public int infos;
        public string reportPath = string.Empty;
        public string utc = string.Empty;
    }

    /// <summary>The code transfer in progress or last finished, with its backup, its written files and its compile gate.</summary>
    [Serializable]
    internal sealed class CodeTransferRecord
    {
        public string phase = CodeTransferPhases.None;

        /// <summary>yyyyMMddTHHmmssZ; also the backup folder name.</summary>
        public string runId = string.Empty;

        /// <summary>"window" or "cli": who drives the gate.</summary>
        public string driver = string.Empty;

        public string branch = string.Empty;
        public string head = string.Empty;
        public string planHash = string.Empty;

        /// <summary>The porcelain hash before the write; a verified rollback must find it again.</summary>
        public string porcelainBefore = string.Empty;

        public List<string> statusBefore = new List<string>();
        public string backupFolder = string.Empty;
        public long writtenUtcTicks = 0L;
        public long compileStartedUtcTicks = 0L;
        public long compileFinishedUtcTicks = 0L;

        /// <summary>Set once the gate has asked for a compilation itself because none started.</summary>
        public bool compilationRequested = false;

        public List<TransferredFileRecord> files = new List<TransferredFileRecord>();
        public List<CompilerMessageRecord> compileMessages = new List<CompilerMessageRecord>();
        public List<MigrationFinding> findings = new List<MigrationFinding>();
        public string reportPath = string.Empty;
        public string utc = string.Empty;
    }

    /// <summary>One file of a code transfer, with the hashes that decide what a rollback restores.</summary>
    [Serializable]
    internal sealed class TransferredFileRecord
    {
        public string path = string.Empty;
        public string originalHash = string.Empty;
        public string writtenHash = string.Empty;
        public bool hasUtf8Bom;
        public bool endsWithLineTerminator;

        /// <summary>restore, skip or conflict, once a rollback has classified the file.</summary>
        public string rollbackAction = string.Empty;

        /// <summary>The record of a planned file before it is written: the written hash is the planned one.</summary>
        public static TransferredFileRecord From(PlannedFile file)
        {
            return new TransferredFileRecord
            {
                path = file.Path,
                originalHash = file.OriginalHash,
                writtenHash = file.NewHash,
                hasUtf8Bom = file.HasUtf8Bom,
                endsWithLineTerminator = file.EndsWithLineTerminator
            };
        }
    }

    /// <summary>A compiler message collected while the gate waited, kept so it survives a domain reload or a restart.</summary>
    [Serializable]
    internal sealed class CompilerMessageRecord
    {
        public string assembly = string.Empty;
        public string file = string.Empty;
        public int line;
        public int column;
        public string type = string.Empty;
        public string message = string.Empty;

        public static CompilerMessageRecord Create(string assembly, string file, int line, int column, string type, string message)
        {
            return new CompilerMessageRecord
            {
                assembly = assembly ?? string.Empty,
                file = file ?? string.Empty,
                line = line,
                column = column,
                type = type ?? string.Empty,
                message = message ?? string.Empty
            };
        }
    }

    /// <summary>
    /// The last check of the player scripts, with what it compiled: HEAD, the working tree and the code transfer at the time, so a
    /// result that describes other code than the project now holds shows as stale.
    /// </summary>
    [Serializable]
    internal sealed class PlayerScriptsRecord
    {
        public string status = string.Empty;
        public int errors = 0;
        public string reportPath = string.Empty;
        public string utc = string.Empty;
        public string head = string.Empty;
        public string porcelainHash = string.Empty;
        public string codeRunId = string.Empty;
        public string codePhase = string.Empty;

        /// <summary>True when HEAD, the working tree and the code transfer are those the check compiled.</summary>
        public bool IsCurrent(string currentHead, string currentPorcelainHash, CodeTransferRecord code)
        {
            return string.Equals(head, currentHead, StringComparison.Ordinal) && string.Equals(porcelainHash, currentPorcelainHash, StringComparison.Ordinal) &&
                   string.Equals(codeRunId, code.runId, StringComparison.Ordinal) && string.Equals(codePhase, code.phase, StringComparison.Ordinal);
        }
    }
}