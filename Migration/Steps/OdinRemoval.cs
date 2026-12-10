using System;
using System.Collections.Generic;
using System.IO;
using PD.QuetzInspector.Migration.Analysis;
using PD.QuetzInspector.Migration.Context;
using PD.QuetzInspector.Migration.Reports;
using PD.QuetzInspector.Migration.State;
using PD.QuetzInspector.Migration.Transfer;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Migration.Steps
{
    /// <summary>
    /// Step 4: removes Odin's install folders and every ODIN_* define on every build target in one editor call and one asset-editing
    /// batch, so Odin cannot put its defines back before the reload (Documentation~/Spikes.md, results 1-3 and 5). Player Settings are
    /// saved only when nothing else is dirty (result 6). The original files and Player Settings are backed up first. The verdict waits
    /// for the domain that loads without Odin: no Sirenix assembly loaded, no compile error, no define left, and anything Odin recreated
    /// from memory before the reload deleted again (result 4).
    /// </summary>
    internal static class OdinRemoval
    {
        public const string StepName = "remove-odin";
        public const string ReportKind = "remove-odin";

        public static readonly WriteGateSpec Gate = new WriteGateSpec("removal", state => state.removal, Settle);

        public static StepOutcome Run(string driver, bool withoutSnapshot, string reportOverride)
        {
            string root = MigrationContextCapture.ProjectRoot;
            List<MigrationFinding> problems = new List<MigrationFinding>();
            if (!MigrationStateStore.TryLoad(root, out MigrationState state, problems))
            {
                return StepOutcome.Refuse(StepName, "Removal refused: the migration state cannot be read.", problems);
            }

            if (WritePhases.IsPending(state.removal.phase))
            {
                problems.Add(MigrationFinding.Error(MigrationFindingCodes.PendingGate, StepCategories.Removal,
                    $"The removal {state.removal.runId} is still in phase \"{state.removal.phase}\"; let the editor reload or run the status step.", MigrationPaths.StateFile));
                return StepOutcome.Refuse(StepName, "Removal refused: an earlier removal is not settled.", problems);
            }

            // A removal that failed after it wrote is judged again, never started over: a new record would lose its backup, and with it
            // the only way to put Odin back.
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                problems.Add(MigrationFinding.Error(MigrationFindingCodes.EditorBusy, StepCategories.Removal, "Leave play mode and wait for compilation and imports."));
                return StepOutcome.Refuse(StepName, "Removal refused: the editor is busy.", problems);
            }

            if (state.removal.phase == WritePhases.Failed && !string.IsNullOrEmpty(state.removal.backupFolder))
            {
                return CheckAgain(root, state, reportOverride);
            }

            OdinPresence presence = OdinPresence.Read(root, problems);
            if (!presence.IsPresent)
            {
                if (!WritePhases.IsDone(state.removal.phase))
                {
                    state.removal = new RemovalRecord { phase = WritePhases.NothingToDo, utc = MigrationClock.Iso(DateTime.UtcNow) };
                    MigrationStateStore.Save(root, state, problems);
                }

                return new StepOutcome(StepName)
                {
                    Verdict = StepVerdicts.NothingToDo,
                    ExitCode = MigrationExitCodes.Passed,
                    Summary = "Remove Odin: nothing to do; no install folder, no Sirenix assembly and no ODIN_* define is left."
                };
            }

            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                problems.Add(MigrationFinding.Error(MigrationFindingCodes.EditorBusy, StepCategories.Removal, "Leave play mode and wait for compilation and imports."));
                return StepOutcome.Refuse(StepName, "Removal refused: the editor is busy.", problems);
            }

            if (CodeTransferPhases.BlocksAnalyze(state.code.phase))
            {
                problems.Add(MigrationFinding.Error(StepFindingCodes.StepOrder, StepCategories.Removal,
                    $"The code transfer is in phase \"{state.code.phase}\"; settle it or roll it back first."));
                return StepOutcome.Refuse(StepName, "Removal refused: the code transfer is not settled.", problems);
            }

            if (!withoutSnapshot && state.snapshot.status != StepStatuses.Passed)
            {
                problems.Add(MigrationFinding.Error(StepFindingCodes.StepOrder, StepCategories.Removal,
                    "No snapshot was taken before the code transfer, so the verify step would have nothing to compare with. Take the snapshot first " +
                    "(on a tree without the transfer), or pass -quetzNoSnapshot to remove Odin without one."));
                return StepOutcome.Refuse(StepName, "Removal refused: no snapshot before.", problems);
            }

            // Every mapped Odin form must be transferred and nothing may still point at Odin's files: the removal would break both.
            AnalysisResult analysis = AnalysisRunner.Run();
            if (!analysis.Passed || analysis.filesPlanned > 0)
            {
                foreach (MigrationFinding finding in analysis.findings)
                {
                    if (finding.IsError)
                    {
                        problems.Add(finding);
                    }
                }

                if (analysis.filesPlanned > 0)
                {
                    problems.Add(MigrationFinding.Error(StepFindingCodes.StepOrder, StepCategories.Removal,
                        $"Analyze still plans {StepMarkdown.Plural(analysis.filesPlanned, "file")} to rewrite; transfer the code first."));
                }

                StepOutcome refused = StepOutcome.Refuse(StepName, "Removal refused: Analyze is not green with nothing left to transfer.", problems);
                refused.Analysis = analysis;
                return refused;
            }

            List<MigrationFinding> references = new List<MigrationFinding>();
            AssetScanBridge.Run(root, references);
            foreach (MigrationFinding finding in references)
            {
                if (finding.IsError)
                {
                    problems.Add(MigrationFinding.Error(StepFindingCodes.SirenixStillReferenced, StepCategories.Removal, finding.message, finding.path, finding.line));
                }
            }

            if (problems.Exists(finding => finding.IsError))
            {
                return StepOutcome.Refuse(StepName, "Removal refused: assets still reference Odin.", problems);
            }

            // Player Settings may already be dirty: the editor marks them on load, and the verify step checks what their save changed.
            List<string> dirtyBefore = DirtyCensus.Find();
            if (!DirtyCensus.OnlyPlayerSettings(dirtyBefore))
            {
                problems.Add(MigrationFinding.Error(StepFindingCodes.OtherDirtyObjects, StepCategories.Removal,
                    "Objects under the project are dirty: " + string.Join(", ", dirtyBefore.GetRange(0, Math.Min(12, dirtyBefore.Count))) +
                    ". The removal saves Player Settings, and a save would write them too; save or revert them first."));
                return StepOutcome.Refuse(StepName, "Removal refused: unsaved changes.", problems);
            }

            GitStatus status = GateSettlement.ReadStatus(root, out string _, problems);
            if (status == null)
            {
                return StepOutcome.Refuse(StepName, "Removal refused: git status cannot be read.", problems);
            }

            MigrationSteps.TryReadTree(root, out string head, out string _);
            string runId = BackupStore.NewRunId(root);
            string folder = FileSetBackup.FolderOf(runId, StepName);
            List<string> deleted = new List<string>();
            foreach (string installRoot in presence.InstallRoots)
            {
                deleted.Add(installRoot);
                deleted.Add(installRoot + ".meta");
            }

            List<string> modified = new List<string> { DirtyCensus.ProjectSettingsPath };
            List<string> backedUp = new List<string>(deleted);
            backedUp.AddRange(modified);
            if (!FileSetBackup.TryCreate(root, folder, StepName, runId, backedUp, modified, null, out FileSetManifest manifest, problems))
            {
                return StepOutcome.Refuse(StepName, "Removal refused: the backup failed, and nothing was removed.", problems);
            }

            RemovalRecord record = new RemovalRecord
            {
                phase = WritePhases.Writing,
                runId = runId,
                backupFolder = folder,
                head = head,
                porcelainBefore = status.Hash,
                removedFiles = FileSetBackup.PathsOf(manifest, FileSetEntry.Deleted).Count,
                utc = MigrationClock.Iso(DateTime.UtcNow)
            };

            record.statusBefore.AddRange(status.Describe());
            record.removedRoots.AddRange(presence.InstallRoots);
            record.definesBefore.AddRange(BuildDefines.Collect());
            state.removal = record;
            if (!MigrationStateStore.Save(root, state, problems))
            {
                return StepOutcome.Refuse(StepName, "Removal refused: the migration state cannot be saved, and nothing was removed.", problems);
            }

            Remove(record);
            record.settingsSaved = DirtyCensus.TrySavePlayerSettings(record.findings, StepCategories.Removal);
            record.writtenUtcTicks = DateTime.UtcNow.Ticks;
            record.phase = WritePhases.AwaitingReload;
            bool watch = driver == CodeTransfer.WindowDriver && !Application.isBatchMode;
            List<MigrationFinding> saveProblems = new List<MigrationFinding>();
            MigrationStateStore.Save(root, state, saveProblems);
            WriteGate.Arm(Gate, watch);
            StepOutcome outcome = new StepOutcome(StepName)
            {
                Verdict = StepVerdicts.Pending,
                ExitCode = MigrationExitCodes.Pending,
                Summary = $"Removed {string.Join(", ", record.removedRoots)} ({StepMarkdown.Plural(record.removedFiles, "file")}) and " +
                          $"{StepMarkdown.Plural(record.removedDefines.Count, "define")} ({string.Join(", ", record.removedDefines)}); backup {folder}. " +
                          (watch ? "The editor compiles without Odin now, and the gate decides after the reload." : "The next editor start compiles without Odin; run the status step to settle.")
            };

            outcome.Findings.AddRange(saveProblems);
            outcome.Findings.AddRange(record.findings);
            return outcome;
        }

        private static StepOutcome CheckAgain(string root, MigrationState state, string reportOverride)
        {
            RemovalRecord record = state.removal;
            if (record.compileMessages.Count > 0 || EditorUtility.scriptCompilationFailed)
            {
                List<MigrationFinding> refusal = new List<MigrationFinding>
                {
                    MigrationFinding.Error(StepFindingCodes.RemovalCompileFailed, StepCategories.Removal,
                        "The project did not compile without Odin; roll the migration back, fix the code, and start again.")
                };

                return StepOutcome.Refuse(StepName, "Removal refused: the earlier removal failed to compile; roll back first.", refusal);
            }

            record.findings.Clear();
            record.phase = WritePhases.AwaitingReload;
            Settle(root, state, GateDomain.NewSession, reportOverride);
            bool passed = record.phase == WritePhases.Passed;
            StepOutcome outcome = new StepOutcome(StepName)
            {
                Verdict = passed ? StepVerdicts.Passed : StepVerdicts.Failed,
                ExitCode = passed ? MigrationExitCodes.Passed : MigrationExitCodes.Failed,
                Summary = $"Remove Odin, checked again: {record.phase}. Report: {record.reportPath}"
            };

            outcome.Findings.AddRange(record.findings);
            return outcome;
        }

        // The one call: the install folders and every ODIN_* define, inside one asset-editing batch.
        private static void Remove(RemovalRecord record)
        {
            SortedSet<string> removedDefines = new SortedSet<string>(StringComparer.Ordinal);
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string installRoot in record.removedRoots)
                {
                    if (!AssetDatabase.DeleteAsset(installRoot))
                    {
                        record.findings.Add(MigrationFinding.Error(StepFindingCodes.DeleteFailed, StepCategories.Removal,
                            "AssetDatabase.DeleteAsset refused the folder; roll back.", installRoot));
                    }
                }

                foreach (BuildTargetDefines target in record.definesBefore)
                {
                    List<string> kept = target.defines.FindAll(define => !OdinPresence.IsOdinDefine(define));
                    if (kept.Count == target.defines.Count)
                    {
                        continue;
                    }

                    foreach (string define in target.defines)
                    {
                        if (OdinPresence.IsOdinDefine(define))
                        {
                            removedDefines.Add(define);
                        }
                    }

                    if (!BuildDefines.TrySet(target.target, kept, out string error))
                    {
                        record.findings.Add(MigrationFinding.Error(StepFindingCodes.DefinesLeft, StepCategories.Removal,
                            $"The defines of {target.target} could not be written: {error}"));
                    }
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            record.removedDefines.AddRange(removedDefines);
        }

        private static GateProgress Settle(string projectRoot, MigrationState state, GateDomain domain, string reportOverride)
        {
            RemovalRecord record = state.removal;
            List<MigrationFinding> findings = record.findings;
            if (record.phase == WritePhases.Writing)
            {
                findings.Add(MigrationFinding.Error(StepFindingCodes.Interrupted, StepCategories.Removal,
                    "The removal was cut off before it recorded its end; roll back, then run it again."));
            }
            else if (record.compileMessages.Count > 0 || EditorUtility.scriptCompilationFailed)
            {
                foreach (CompilerMessageRecord message in record.compileMessages)
                {
                    findings.Add(MigrationFinding.Error(StepFindingCodes.RemovalCompileFailed, StepCategories.Removal, message.message, message.file, message.line));
                }

                findings.Add(MigrationFinding.Error(StepFindingCodes.RemovalCompileFailed, StepCategories.Removal,
                    "The project does not compile without Odin, so the editor kept the old domain and Odin is still in memory; roll back."));
            }
            else
            {
                CheckAfterReload(projectRoot, record, domain, findings);
            }

            bool passed = !findings.Exists(finding => finding.IsError);
            record.phase = passed ? WritePhases.Passed : WritePhases.Failed;
            record.utc = MigrationClock.Iso(DateTime.UtcNow);
            ReportPaths paths = WriteReport(projectRoot, record, domain, reportOverride, findings);
            record.reportPath = paths.Json ?? string.Empty;
            List<MigrationFinding> problems = new List<MigrationFinding>();
            if (!MigrationStateStore.Save(projectRoot, state, problems))
            {
                foreach (MigrationFinding problem in problems)
                {
                    Debug.LogError("[Quetz] " + problem);
                }

                return GateProgress.NeedsPerson;
            }

            string line = $"[Quetz] Remove Odin {(passed ? "passed" : "failed")}: {StepMarkdown.Plural(CountErrors(findings), "error")}. Report: {paths.Display}";
            if (passed)
            {
                Debug.Log(line);
            }
            else
            {
                Debug.LogError(line);
            }

            return GateProgress.Settled;
        }

        private static void CheckAfterReload(string projectRoot, RemovalRecord record, GateDomain domain, List<MigrationFinding> findings)
        {
            List<string> loaded = OdinPresence.LoadedSirenixAssemblies();
            if (loaded.Count > 0)
            {
                findings.Add(MigrationFinding.Error(StepFindingCodes.SirenixStillLoaded, StepCategories.Removal,
                    $"Sirenix assemblies are still loaded ({string.Join(", ", loaded)}) in {CompileGate.DescribeDomain(domain, Application.isBatchMode)}; the " +
                    "domain did not reload without them. Restart the editor and run Remove Odin again to check once more, or roll back."));
            }

            // Odin code that was still in memory before the reload can recreate its configs with their old guids.
            bool deletedAgain = false;
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string installRoot in record.removedRoots)
                {
                    string absolute = MigrationPaths.ToAbsolute(projectRoot, installRoot);
                    if (!Directory.Exists(absolute) && !File.Exists(absolute + ".meta"))
                    {
                        continue;
                    }

                    findings.Add(MigrationFinding.Warning(StepFindingCodes.SirenixReappeared, StepCategories.Removal,
                        "Files reappeared under the removed folder before the reload (Odin recreated its configs from memory); deleted again.", installRoot));
                    deletedAgain = true;
                    if (!AssetDatabase.DeleteAsset(installRoot) && (Directory.Exists(absolute) || File.Exists(absolute + ".meta")))
                    {
                        findings.Add(MigrationFinding.Error(StepFindingCodes.DeleteFailed, StepCategories.Removal, "The recreated files could not be deleted.", installRoot));
                    }
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            bool definesChanged = false;
            foreach (BuildTargetDefines target in BuildDefines.Collect())
            {
                List<string> kept = target.defines.FindAll(define => !OdinPresence.IsOdinDefine(define));
                if (kept.Count == target.defines.Count)
                {
                    continue;
                }

                definesChanged = true;
                findings.Add(MigrationFinding.Warning(StepFindingCodes.DefinesLeft, StepCategories.Removal,
                    $"{target.target} had ODIN_* defines again after the reload; removed them again."));
                if (!BuildDefines.TrySet(target.target, kept, out string error))
                {
                    findings.Add(MigrationFinding.Error(StepFindingCodes.DefinesLeft, StepCategories.Removal, $"The defines of {target.target} could not be written: {error}"));
                }
            }

            if (definesChanged || deletedAgain || !record.settingsSaved || SettingsFileHasOdin(projectRoot))
            {
                // A census that refused the save at write time is taken again; only this one's verdict counts.
                findings.RemoveAll(finding => finding.code == StepFindingCodes.OtherDirtyObjects);
                record.settingsSaved = DirtyCensus.TrySavePlayerSettings(findings, StepCategories.Removal);
            }

            if (SettingsFileHasOdin(projectRoot))
            {
                findings.Add(MigrationFinding.Error(StepFindingCodes.SettingsNotWritten, StepCategories.Removal,
                    "ProjectSettings.asset on disk still holds ODIN_* defines; save the project (File > Save Project) and run Remove Odin again to check once more.",
                    DirtyCensus.ProjectSettingsPath));
            }
        }

        private static bool SettingsFileHasOdin(string projectRoot)
        {
            try
            {
                return File.ReadAllText(MigrationPaths.ToAbsolute(projectRoot, DirtyCensus.ProjectSettingsPath)).IndexOf(OdinPresence.DefinePrefix, StringComparison.Ordinal) >= 0;
            }
            catch (Exception exception) when (TransferFiles.IsFileError(exception))
            {
                return false;
            }
        }

        private static ReportPaths WriteReport(string projectRoot, RemovalRecord record, GateDomain domain, string reportOverride, List<MigrationFinding> findings)
        {
            StepMarkdown md = new StepMarkdown();
            md.Heading(1, "Quetz migration: remove Odin");
            md.Bullet($"Verdict: **{record.phase}**, settled in {CompileGate.DescribeDomain(domain, Application.isBatchMode)}");
            md.Bullet($"Run `{record.runId}` at `{TransferFiles.Short(record.head)}`; backup `{record.backupFolder}`");
            md.Bullet($"Removed folders: {string.Join(", ", record.removedRoots)} ({StepMarkdown.Plural(record.removedFiles, "file")} with their .meta files)");
            md.Bullet($"Removed defines: {(record.removedDefines.Count == 0 ? "none" : string.Join(", ", record.removedDefines))}");
            md.Bullet($"Player Settings saved: {(record.settingsSaved ? "yes" : "no")}");
            md.Blank();
            md.Heading(2, "Defines before, per target");
            List<string[]> rows = new List<string[]>();
            foreach (BuildTargetDefines target in record.definesBefore)
            {
                rows.Add(new[] { target.target, string.Join(";", target.defines) });
            }

            md.Table(new[] { "Target", "Defines" }, rows);
            md.Heading(2, "Findings");
            md.Findings(findings);
            md.Lines("git status before", record.statusBefore);
            List<MigrationFinding> problems = new List<MigrationFinding>();
            ReportPaths paths = MigrationReportWriter.WriteStep(projectRoot, ReportKind, Path.GetFileName(projectRoot), record.head, reportOverride,
                JsonUtility.ToJson(record, true), md.ToString(), problems);
            findings.AddRange(problems);
            return paths;
        }

        private static int CountErrors(List<MigrationFinding> findings)
        {
            int count = 0;
            foreach (MigrationFinding finding in findings)
            {
                if (finding.IsError)
                {
                    count++;
                }
            }

            return count;
        }
    }
}