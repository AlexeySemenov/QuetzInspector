using System;
using System.Collections.Generic;
using PD.QuetzInspector.Migration.Context;
using PD.QuetzInspector.Migration.State;

namespace PD.QuetzInspector.Migration.Steps
{
    /// <summary>The status strings of the snapshot, verify, cleanup and guard records.</summary>
    internal static class StepStatuses
    {
        public const string NotRun = "";
        public const string Running = "running";
        public const string Passed = "passed";
        public const string Failed = "failed";
        public const string NothingToDo = "nothingToDo";

        /// <summary>A long step that a domain reload, an editor restart or a cancel stopped; run it again.</summary>
        public const string Interrupted = "interrupted";

        public const string RolledBack = "rolledBack";

        public static bool IsDone(string status)
        {
            return status == Passed || status == NothingToDo;
        }
    }

    /// <summary>The phases of a step that writes the project and then waits for the editor: the removal of Odin and the trace cleanup.</summary>
    internal static class WritePhases
    {
        public const string None = "";
        public const string Writing = "writing";

        /// <summary>Written; waiting for the compilation and the domain that loads its result.</summary>
        public const string AwaitingReload = "awaitingReload";

        public const string Passed = "passed";
        public const string Failed = "failed";
        public const string NothingToDo = "nothingToDo";
        public const string RolledBack = "rolledBack";

        public static bool IsPending(string phase)
        {
            return phase == Writing || phase == AwaitingReload;
        }

        public static bool IsDone(string phase)
        {
            return phase == Passed || phase == NothingToDo;
        }
    }

    /// <summary>Step 2: the reference audit and the Odin golden master, both taken while Odin is installed.</summary>
    [Serializable]
    internal sealed class SnapshotRecord
    {
        public string status = StepStatuses.NotRun;
        public string branch = string.Empty;
        public string head = string.Empty;
        public string porcelainHash = string.Empty;
        public string auditPath = string.Empty;

        /// <summary>written, skipped or failed.</summary>
        public string odinDumpStatus = string.Empty;

        public string odinDumpPath = string.Empty;

        /// <summary>The guids of every .meta under Odin's installation, kept for the trace scan once the folder is gone.</summary>
        public List<string> sirenixGuids = new List<string>();

        public List<string> odinInstallRoots = new List<string>();
        public List<MigrationFinding> findings = new List<MigrationFinding>();
        public string reportPath = string.Empty;
        public string utc = string.Empty;
    }

    /// <summary>A record that a <see cref="WriteGate"/> settles: written in one domain, judged once the editor compiled and reloaded.</summary>
    internal interface IWriteGateRecord
    {
        string Phase { get; set; }

        long WrittenUtcTicks { get; }

        long CompileFinishedUtcTicks { get; set; }

        List<CompilerMessageRecord> CompileMessages { get; }

        /// <summary>The write changed code or Odin's assemblies, so the editor compiles and reloads before the verdict.</summary>
        bool ExpectsCompile { get; }
    }

    /// <summary>Step 4: Odin's folder and its defines removed in one editor call, with the backup that undoes it.</summary>
    [Serializable]
    internal sealed class RemovalRecord : IWriteGateRecord
    {
        public string phase = WritePhases.None;
        public string runId = string.Empty;
        public string backupFolder = string.Empty;
        public string head = string.Empty;
        public string porcelainBefore = string.Empty;
        public List<string> statusBefore = new List<string>();
        public List<string> removedRoots = new List<string>();
        public int removedFiles;
        public List<BuildTargetDefines> definesBefore = new List<BuildTargetDefines>();
        public List<string> removedDefines = new List<string>();
        public bool settingsSaved;
        public long writtenUtcTicks;
        public long compileFinishedUtcTicks;
        public List<CompilerMessageRecord> compileMessages = new List<CompilerMessageRecord>();
        public List<MigrationFinding> findings = new List<MigrationFinding>();
        public string reportPath = string.Empty;
        public string utc = string.Empty;

        string IWriteGateRecord.Phase
        {
            get => phase;
            set => phase = value;
        }

        long IWriteGateRecord.WrittenUtcTicks => writtenUtcTicks;

        long IWriteGateRecord.CompileFinishedUtcTicks
        {
            get => compileFinishedUtcTicks;
            set => compileFinishedUtcTicks = value;
        }

        List<CompilerMessageRecord> IWriteGateRecord.CompileMessages => compileMessages;

        bool IWriteGateRecord.ExpectsCompile => true;
    }

    /// <summary>Step 5: the audit after, its comparison, the Quetz golden master and its diff, Inspect All and the classes of git status.</summary>
    [Serializable]
    internal sealed class VerifyRecord
    {
        public string status = StepStatuses.NotRun;
        public string head = string.Empty;
        public string auditPath = string.Empty;
        public bool auditEqual;
        public string auditSummary = string.Empty;

        /// <summary>passed, failed, skipped (no Odin dump before) or "" while not run.</summary>
        public string goldenMasterStatus = string.Empty;

        /// <summary>The phase the compare ran at; 0 while it has not run.</summary>
        public int goldenMasterPhase;

        public string quetzDumpPath = string.Empty;
        public string diffReportPath = string.Empty;
        public string inspectAllStatus = string.Empty;
        public string inspectAllReportPath = string.Empty;
        public List<string> gitStatus = new List<string>();
        public List<string> unexpectedChanges = new List<string>();
        public List<MigrationFinding> findings = new List<MigrationFinding>();
        public string reportPath = string.Empty;
        public string utc = string.Empty;
    }

    /// <summary>Step 6: the Odin traces removed outside Odin's folder, with the exceptions that stay and the backup that undoes it.</summary>
    [Serializable]
    internal sealed class CleanupRecord : IWriteGateRecord
    {
        public string phase = WritePhases.None;
        public string runId = string.Empty;
        public string backupFolder = string.Empty;

        /// <summary>The backups of earlier cleanup runs of this migration, oldest first; a rollback restores them after the latest.</summary>
        public List<string> previousBackups = new List<string>();

        /// <summary>"hash path" of every file the cleanup runs edited, the latest run's hash last.</summary>
        public List<string> writtenHashes = new List<string>();

        public List<string> deleted = new List<string>();
        public List<string> edited = new List<string>();
        public List<string> exceptions = new List<string>();
        public int hitsBefore;
        public int hitsAfter;
        public bool expectsCompile;
        public long writtenUtcTicks;
        public long compileFinishedUtcTicks;
        public List<CompilerMessageRecord> compileMessages = new List<CompilerMessageRecord>();
        public List<MigrationFinding> findings = new List<MigrationFinding>();
        public string reportPath = string.Empty;
        public string utc = string.Empty;

        string IWriteGateRecord.Phase
        {
            get => phase;
            set => phase = value;
        }

        long IWriteGateRecord.WrittenUtcTicks => writtenUtcTicks;

        long IWriteGateRecord.CompileFinishedUtcTicks
        {
            get => compileFinishedUtcTicks;
            set => compileFinishedUtcTicks = value;
        }

        List<CompilerMessageRecord> IWriteGateRecord.CompileMessages => compileMessages;

        bool IWriteGateRecord.ExpectsCompile => expectsCompile;
    }

    /// <summary>Step 7: the pre-commit hook, the allow file and the project's migration report.</summary>
    [Serializable]
    internal sealed class GuardRecord
    {
        public string status = StepStatuses.NotRun;
        public string runId = string.Empty;
        public string backupFolder = string.Empty;
        public List<string> created = new List<string>();
        public string hint = string.Empty;
        public string projectReportPath = string.Empty;
        public List<MigrationFinding> findings = new List<MigrationFinding>();
        public string reportPath = string.Empty;
        public string utc = string.Empty;
    }
}