using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using PD.QuetzInspector.Migration.Context;
using PD.QuetzInspector.Migration.Steps;
using UnityEngine;

namespace PD.QuetzInspector.Migration.State
{
    /// <summary>
    /// Loads and saves state.json. A save writes state.json.tmp first and then replaces the file, so a crash leaves either the old
    /// or the new state, never half of one.
    /// </summary>
    internal static class MigrationStateStore
    {
        private const string TemporarySuffix = ".tmp";

        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        // Up to 1.55 s in all before a save is reported as failed.
        private static readonly int[] RetryDelaysMilliseconds = { 50, 100, 200, 400, 800 };

        /// <summary>Raised after every successful save, with the state that was saved.</summary>
        public static event Action<MigrationState> Changed;

        public static string PathOf(string projectRoot)
        {
            return MigrationPaths.ToAbsolute(projectRoot, MigrationPaths.StateFile);
        }

        public static bool Exists(string projectRoot)
        {
            return File.Exists(PathOf(projectRoot));
        }

        /// <summary>
        /// The saved state, or a new one when none was saved yet. False, with an error finding and a new state, when the file
        /// exists but cannot be read or has another schema: a step must not run as if nothing were pending.
        /// </summary>
        public static bool TryLoad(string projectRoot, out MigrationState state, List<MigrationFinding> findings)
        {
            state = new MigrationState();
            string path = PathOf(projectRoot);
            if (!File.Exists(path))
            {
                return true;
            }

            MigrationState loaded;
            try
            {
                loaded = JsonUtility.FromJson<MigrationState>(File.ReadAllText(path, Utf8));
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException)
            {
                findings.Add(MigrationFinding.Error(MigrationFindingCodes.StateFileFailed, MigrationCategories.Transfer,
                    $"{MigrationPaths.StateFile} cannot be read ({exception.Message}). Fix or delete it once no transfer is pending.", MigrationPaths.StateFile));
                return false;
            }

            if (loaded == null || loaded.schema != MigrationState.CurrentSchema)
            {
                string schema = loaded == null ? "no content" : $"schema {loaded.schema.ToString(CultureInfo.InvariantCulture)}";
                findings.Add(MigrationFinding.Error(MigrationFindingCodes.StateFileFailed, MigrationCategories.Transfer,
                    $"{MigrationPaths.StateFile} has {schema}; this version reads schema {MigrationState.CurrentSchema.ToString(CultureInfo.InvariantCulture)}.",
                    MigrationPaths.StateFile));
                return false;
            }

            state = Repair(loaded);
            return true;
        }

        /// <summary>
        /// Writes the state atomically and raises Changed. A failed attempt is repeated a few times: on Windows the replace fails
        /// for a moment while another process, such as a virus scanner, still holds the file written just before, and an atomic
        /// save is safe to repeat. False, with one error finding for the last failure, when every attempt failed.
        /// </summary>
        public static bool Save(string projectRoot, MigrationState state, List<MigrationFinding> findings)
        {
            string path = PathOf(projectRoot);
            state.updatedUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            string json = JsonUtility.ToJson(state, true);
            string failure = TryWrite(path, json);
            for (int attempt = 0; failure != null && attempt < RetryDelaysMilliseconds.Length; attempt++)
            {
                Thread.Sleep(RetryDelaysMilliseconds[attempt]);
                failure = TryWrite(path, json);
            }

            if (failure != null)
            {
                findings.Add(MigrationFinding.Error(MigrationFindingCodes.StateFileFailed, MigrationCategories.Transfer,
                    $"{MigrationPaths.StateFile} cannot be written ({failure}).", MigrationPaths.StateFile));
                return false;
            }

            Changed?.Invoke(state);
            return true;
        }

        // One attempt: the reason it failed, or null.
        private static string TryWrite(string path, string json)
        {
            string temporary = path + TemporarySuffix;
            try
            {
                string folder = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                File.WriteAllText(temporary, json, Utf8);
                if (File.Exists(path))
                {
                    File.Replace(temporary, path, null);
                }
                else
                {
                    File.Move(temporary, path);
                }
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                return exception.Message;
            }

            return null;
        }

        // JsonUtility leaves a nested object null when its key is missing; the rest of the code expects every record to exist.
        private static MigrationState Repair(MigrationState state)
        {
            state.analyze ??= new AnalyzeRecord();
            state.code ??= new CodeTransferRecord();
            state.playerScripts ??= new PlayerScriptsRecord();
            state.code.files ??= new List<TransferredFileRecord>();
            state.code.compileMessages ??= new List<CompilerMessageRecord>();
            state.code.findings ??= new List<MigrationFinding>();
            state.code.statusBefore ??= new List<string>();
            state.code.phase ??= CodeTransferPhases.None;
            state.playerScripts.head ??= string.Empty;
            state.playerScripts.porcelainHash ??= string.Empty;
            state.playerScripts.codeRunId ??= string.Empty;
            state.playerScripts.codePhase ??= string.Empty;
            state.snapshot ??= new SnapshotRecord();
            state.removal ??= new RemovalRecord();
            state.verify ??= new VerifyRecord();
            state.cleanup ??= new CleanupRecord();
            state.guard ??= new GuardRecord();
            state.snapshot.status ??= StepStatuses.NotRun;
            state.snapshot.sirenixGuids ??= new List<string>();
            state.snapshot.odinInstallRoots ??= new List<string>();
            state.snapshot.findings ??= new List<MigrationFinding>();
            state.removal.phase ??= WritePhases.None;
            state.removal.statusBefore ??= new List<string>();
            state.removal.removedRoots ??= new List<string>();
            state.removal.definesBefore ??= new List<BuildTargetDefines>();
            state.removal.removedDefines ??= new List<string>();
            state.removal.compileMessages ??= new List<CompilerMessageRecord>();
            state.removal.findings ??= new List<MigrationFinding>();
            state.verify.status ??= StepStatuses.NotRun;
            state.verify.gitStatus ??= new List<string>();
            state.verify.unexpectedChanges ??= new List<string>();
            state.verify.findings ??= new List<MigrationFinding>();
            state.cleanup.phase ??= WritePhases.None;
            state.cleanup.deleted ??= new List<string>();
            state.cleanup.previousBackups ??= new List<string>();
            state.cleanup.writtenHashes ??= new List<string>();
            state.cleanup.edited ??= new List<string>();
            state.cleanup.exceptions ??= new List<string>();
            state.cleanup.compileMessages ??= new List<CompilerMessageRecord>();
            state.cleanup.findings ??= new List<MigrationFinding>();
            state.guard.status ??= StepStatuses.NotRun;
            state.guard.created ??= new List<string>();
            state.guard.findings ??= new List<MigrationFinding>();
            return state;
        }
    }
}