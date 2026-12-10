using System;
using System.Collections.Generic;
using System.IO;
using PD.QuetzInspector.Migration.Context;
using PD.QuetzInspector.Migration.State;
using PD.QuetzInspector.Migration.Transfer;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Migration.Steps
{
    /// <summary>What the rollback of the whole migration would do, decided before anything is written.</summary>
    internal sealed class MigrationRollbackPreview
    {
        public bool Guard { get; set; }

        public bool Cleanup { get; set; }

        public bool Removal { get; set; }

        public bool Code { get; set; }

        public FileSetManifest GuardManifest { get; set; }

        public FileSetManifest CleanupManifest { get; set; }

        public FileSetManifest RemovalManifest { get; set; }

        /// <summary>The manifests of earlier cleanup runs, oldest first.</summary>
        public List<KeyValuePair<string, FileSetManifest>> EarlierCleanups { get; } = new List<KeyValuePair<string, FileSetManifest>>();

        /// <summary>Errors no confirmation overrides: an unusable backup, a migration committed since.</summary>
        public List<MigrationFinding> Refusal { get; } = new List<MigrationFinding>();

        /// <summary>Conflicts and a moved HEAD, which a person may confirm.</summary>
        public List<MigrationFinding> Confirmations { get; } = new List<MigrationFinding>();

        public bool AnyLaterStep => Guard || Cleanup || Removal;
    }

    /// <summary>
    /// The rollback of the whole migration before its commit: the guard's files are deleted, the files the trace cleanup changed and
    /// the removed Odin folders are written back from their backups, the defines of every build target are set back, and the code
    /// transfer is rolled back by <see cref="Rollback"/>, all in one asset-editing batch, so the editor compiles once with Odin back.
    /// Every check runs before the first write: a rollback that would be refused writes nothing. The code rollback's gate then
    /// checks that git status equals the status before the transfer.
    /// </summary>
    internal static class MigrationRollback
    {
        public static MigrationRollbackPreview Preview(string root, MigrationState state)
        {
            MigrationRollbackPreview preview = new MigrationRollbackPreview
            {
                Guard = HasBackup(state.guard.backupFolder) && state.guard.status != StepStatuses.RolledBack && state.guard.status != StepStatuses.NotRun,
                Cleanup = HasBackup(state.cleanup.backupFolder) && (state.cleanup.phase == WritePhases.Passed || state.cleanup.phase == WritePhases.Failed),
                Removal = HasBackup(state.removal.backupFolder) && (state.removal.phase == WritePhases.Passed || state.removal.phase == WritePhases.Failed),
                Code = Rollback.CanRollBack(state.code.phase)
            };

            if (preview.Removal && FileSetBackup.TryLoad(root, state.removal.backupFolder, out FileSetManifest removal, preview.Refusal))
            {
                preview.RemovalManifest = removal;
            }

            if (preview.Cleanup && FileSetBackup.TryLoad(root, state.cleanup.backupFolder, out FileSetManifest cleanup, preview.Refusal))
            {
                preview.CleanupManifest = cleanup;
                foreach (string earlier in state.cleanup.previousBackups)
                {
                    if (FileSetBackup.TryLoad(root, earlier, out FileSetManifest manifest, preview.Refusal))
                    {
                        preview.EarlierCleanups.Add(new KeyValuePair<string, FileSetManifest>(earlier, manifest));
                    }
                }
            }

            if (preview.Guard && FileSetBackup.TryLoad(root, state.guard.backupFolder, out FileSetManifest guard, preview.Refusal))
            {
                preview.GuardManifest = guard;
            }

            if (preview.Code)
            {
                RollbackPlan plan = Rollback.Classify(root, state);
                if (!plan.CanRun)
                {
                    preview.Refusal.AddRange(plan.Findings.FindAll(finding => finding.IsError));
                    if (preview.Refusal.Count == 0)
                    {
                        preview.Refusal.Add(MigrationFinding.Error(MigrationFindingCodes.RollbackFailed, StepCategories.Rollback, plan.Refusal));
                    }
                }

                // Every copy the code rollback will read is read now, so it cannot refuse after the later steps were restored.
                foreach (RollbackItem item in plan.Items)
                {
                    if (item.Action != Rollback.SkipAction && !item.Missing && item.Entry != null)
                    {
                        BackupStore.TryReadOriginal(root, state.code.backupFolder, item.Entry, out byte[] _, preview.Refusal);
                    }
                }

                // A transferred file whose comments the cleanup rewrote gets the transferred bytes back from the cleanup's backup first.
                HashSet<string> restoredByCleanup = CleanupRestoresWritten(root, state, preview);
                foreach (MigrationFinding finding in plan.DescribeConfirmation())
                {
                    if (string.IsNullOrEmpty(finding.path) || !restoredByCleanup.Contains(finding.path))
                    {
                        preview.Confirmations.Add(finding);
                    }
                }
            }
            else if (preview.AnyLaterStep)
            {
                string head = state.removal.head;
                if (MigrationSteps.TryReadTree(root, out string current, out string _) && !string.IsNullOrEmpty(head) && !string.Equals(head, current, StringComparison.Ordinal))
                {
                    preview.Confirmations.Add(MigrationFinding.Error(MigrationFindingCodes.RollbackConflict, StepCategories.Rollback,
                        $"HEAD moved since the removal ({TransferFiles.Short(head)} then, {TransferFiles.Short(current)} now); if the migration was committed, revert it with " +
                        "git instead."));
                }
            }

            return preview;
        }

        public static StepOutcome Run(string driver, bool restoreConflicts, string reportOverride)
        {
            string root = MigrationContextCapture.ProjectRoot;
            List<MigrationFinding> problems = new List<MigrationFinding>();
            if (!MigrationStateStore.TryLoad(root, out MigrationState state, problems))
            {
                return StepOutcome.Refuse(Rollback.StepName, "Rollback refused: the migration state cannot be read.", problems);
            }

            if (WritePhases.IsPending(state.removal.phase) || WritePhases.IsPending(state.cleanup.phase))
            {
                if (Application.isBatchMode)
                {
                    WriteGate.Evaluate(root, state, OdinRemoval.Gate, true, null);
                    WriteGate.Evaluate(root, state, TraceCleanupStep.Gate, true, null);
                    MigrationStateStore.TryLoad(root, out state, problems);
                }
                else
                {
                    problems.Add(MigrationFinding.Error(MigrationFindingCodes.PendingGate, StepCategories.Rollback,
                        "The removal or the cleanup is waiting for the editor; let it reload first, then roll back."));
                    return StepOutcome.Refuse(Rollback.StepName, "Rollback refused: a gate has not settled yet.", problems);
                }
            }

            MigrationRollbackPreview preview = Preview(root, state);
            if (!preview.AnyLaterStep)
            {
                return Rollback.Run(driver, restoreConflicts, reportOverride);
            }

            if (preview.Refusal.Count > 0)
            {
                return StepOutcome.Refuse(Rollback.StepName, "Rollback refused before writing anything: a backup cannot be used, or the migration is committed since.",
                    preview.Refusal);
            }

            if (preview.Confirmations.Count > 0 && !restoreConflicts)
            {
                return StepOutcome.Refuse(Rollback.StepName,
                    $"Rollback refused before writing anything: {StepMarkdown.Plural(preview.Confirmations.Count, "conflict")} need explicit confirmation (-quetzForce).",
                    preview.Confirmations);
            }

            if (!Application.isBatchMode && (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                problems.Add(MigrationFinding.Error(MigrationFindingCodes.EditorBusy, StepCategories.Rollback, "The editor is compiling, importing or in play mode."));
                return StepOutcome.Refuse(Rollback.StepName, "Rollback refused: the editor is busy.", problems);
            }

            List<string> restored = new List<string>();
            List<MigrationFinding> findings = new List<MigrationFinding>();

            // Player Settings first, outside the batch: the defines go back through the API and are saved; the file then gets its
            // original bytes again from the backup, so a difference in line endings alone does not show in git status.
            if (preview.Removal)
            {
                // Warnings, not errors: the restored ProjectSettings.asset carries the defines, and the code rollback must still run.
                foreach (BuildTargetDefines target in state.removal.definesBefore)
                {
                    if (!BuildDefines.TrySet(target.target, target.defines, out string error))
                    {
                        findings.Add(MigrationFinding.Warning(StepFindingCodes.RestoreFailed, StepCategories.Rollback,
                            $"The defines of {target.target} could not be set back through the API ({error}); the restored ProjectSettings.asset holds them."));
                    }
                }

                List<MigrationFinding> census = new List<MigrationFinding>();
                if (!DirtyCensus.TrySavePlayerSettings(census, StepCategories.Rollback))
                {
                    foreach (MigrationFinding finding in census)
                    {
                        findings.Add(MigrationFinding.Warning(finding.code, finding.category, finding.message + " The file gets its original bytes from the backup.",
                            finding.path));
                    }
                }
            }

            bool import = driver == CodeTransfer.WindowDriver && !Application.isBatchMode;
            StepOutcome codeOutcome = null;
            AssetDatabase.StartAssetEditing();
            try
            {
                if (preview.Guard && FileSetBackup.Restore(root, state.guard.backupFolder, preview.GuardManifest, restored, findings))
                {
                    state.guard.status = StepStatuses.RolledBack;
                }

                if (preview.Cleanup && RestoreCleanup(root, state, preview.CleanupManifest, restored, findings))
                {
                    state.cleanup.phase = WritePhases.RolledBack;
                }

                if (preview.Removal && FileSetBackup.Restore(root, state.removal.backupFolder, preview.RemovalManifest, restored, findings))
                {
                    state.removal.phase = WritePhases.RolledBack;
                }

                if (import)
                {
                    foreach (string installRoot in state.removal.removedRoots)
                    {
                        if (Directory.Exists(MigrationPaths.ToAbsolute(root, installRoot)))
                        {
                            AssetDatabase.ImportAsset(installRoot, ImportAssetOptions.ImportRecursive | ImportAssetOptions.ForceUpdate);
                        }
                    }

                    foreach (string path in restored)
                    {
                        if (!UnderAny(path, state.removal.removedRoots) && File.Exists(MigrationPaths.ToAbsolute(root, path)) && path.StartsWith("Assets/", StringComparison.Ordinal))
                        {
                            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                        }
                    }
                }

                state.verify = new VerifyRecord();
                List<MigrationFinding> saveProblems = new List<MigrationFinding>();
                MigrationStateStore.Save(root, state, saveProblems);
                findings.AddRange(saveProblems);
                if (preview.Code && !findings.Exists(finding => finding.IsError))
                {
                    codeOutcome = Rollback.Run(driver, restoreConflicts, reportOverride);
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            bool failed = findings.Exists(finding => finding.IsError);
            StepOutcome outcome = codeOutcome ?? new StepOutcome(Rollback.StepName)
            {
                Verdict = failed ? StepVerdicts.Failed : StepVerdicts.Passed,
                ExitCode = failed ? MigrationExitCodes.Failed : MigrationExitCodes.Passed,
                Summary = failed ? "Some files could not be restored, and the code transfer was left as it is; fix what the findings name and roll back again." : string.Empty
            };

            string later = $"Rolled back {(preview.Guard ? "the guard, " : string.Empty)}{(preview.Cleanup ? "the trace cleanup, " : string.Empty)}" +
                           $"{(preview.Removal ? "the removal of Odin, " : string.Empty)}restoring {StepMarkdown.Plural(restored.Count, "file")}.";
            outcome.Summary = later + " " + outcome.Summary;
            outcome.Findings.InsertRange(0, findings);
            return outcome;
        }

        // The latest cleanup run first, then the earlier ones newest first; false when any of them could not be restored.
        private static bool RestoreCleanup(string root, MigrationState state, FileSetManifest latest, List<string> restored, List<MigrationFinding> findings)
        {
            bool restoredAll = FileSetBackup.Restore(root, state.cleanup.backupFolder, latest, restored, findings);
            for (int i = state.cleanup.previousBackups.Count - 1; i >= 0; i--)
            {
                string earlier = state.cleanup.previousBackups[i];
                restoredAll &= FileSetBackup.TryLoad(root, earlier, out FileSetManifest manifest, findings) && FileSetBackup.Restore(root, earlier, manifest, restored, findings);
            }

            return restoredAll;
        }

        // The transferred files that still hold the bytes a cleanup run wrote over the transferred ones: some cleanup backup holds the
        // transferred bytes, and nothing changed them since. A file edited after the cleanup stays a conflict.
        private static HashSet<string> CleanupRestoresWritten(string root, MigrationState state, MigrationRollbackPreview preview)
        {
            HashSet<string> paths = new HashSet<string>(MigrationPaths.PathComparer);
            if (preview.CleanupManifest == null)
            {
                return paths;
            }

            Dictionary<string, string> transferred = new Dictionary<string, string>(MigrationPaths.PathComparer);
            foreach (TransferredFileRecord file in state.code.files)
            {
                transferred[file.path] = file.writtenHash;
            }

            Dictionary<string, string> cleaned = new Dictionary<string, string>(MigrationPaths.PathComparer);
            foreach (string line in state.cleanup.writtenHashes)
            {
                int space = line.IndexOf(' ');
                if (space > 0)
                {
                    cleaned[line.Substring(space + 1)] = line.Substring(0, space);
                }
            }

            List<FileSetManifest> manifests = new List<FileSetManifest> { preview.CleanupManifest };
            foreach (KeyValuePair<string, FileSetManifest> earlier in preview.EarlierCleanups)
            {
                manifests.Add(earlier.Value);
            }

            foreach (FileSetManifest manifest in manifests)
            {
                foreach (FileSetEntry entry in manifest.entries)
                {
                    if (entry.action == FileSetEntry.Modified && transferred.TryGetValue(entry.path, out string hash) && hash == entry.originalHash &&
                        cleaned.TryGetValue(entry.path, out string written) && TransferFiles.TryHash(root, entry.path, out string current, out string _) && current == written)
                    {
                        paths.Add(entry.path);
                    }
                }
            }

            return paths;
        }

        private static bool HasBackup(string folder)
        {
            return !string.IsNullOrEmpty(folder);
        }

        private static bool UnderAny(string path, List<string> roots)
        {
            foreach (string root in roots)
            {
                if (path.StartsWith(root + "/", MigrationPaths.PathComparison) || string.Equals(path, root + ".meta", MigrationPaths.PathComparison))
                {
                    return true;
                }
            }

            return false;
        }
    }
}