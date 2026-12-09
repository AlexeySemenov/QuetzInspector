using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using PD.QuetzInspector.Migration.Analysis;
using PD.QuetzInspector.Migration.Reports;
using PD.QuetzInspector.Migration.Rewrite;
using UnityEngine;

namespace PD.QuetzInspector.Migration.Transfer
{
    /// <summary>One backed-up file: its original and planned hashes, its layout facts and the edits planned for it.</summary>
    [Serializable]
    internal sealed class BackupEntry
    {
        public string path = string.Empty;
        public string originalHash = string.Empty;
        public string plannedHash = string.Empty;
        public bool hasUtf8Bom;
        public bool endsWithLineTerminator;
        public TerminatorCounts originalTerminators;
        public TerminatorCounts plannedTerminators;
        public List<PlannedEditRecord> edits = new List<PlannedEditRecord>();
    }

    /// <summary>
    /// backup/&lt;runId&gt;/manifest.json: what one code transfer wrote, so its report and its rollback work in a later domain or
    /// editor session, when the plan itself is gone.
    /// </summary>
    [Serializable]
    internal sealed class BackupManifest
    {
        public const int CurrentSchema = 1;

        public int schema = CurrentSchema;
        public string runId = string.Empty;
        public string project = string.Empty;
        public string unity = string.Empty;
        public string packageVersion = string.Empty;
        public int rewriteMapVersion;
        public string branch = string.Empty;
        public string head = string.Empty;
        public string planHash = string.Empty;
        public string porcelainBefore = string.Empty;
        public string createdUtc = string.Empty;
        public int analyzeWarnings;
        public int analyzeInfos;
        public List<BackupEntry> files = new List<BackupEntry>();
        public List<RuleCount> editsPerRule = new List<RuleCount>();
        public List<AttributeApplicationCount> attributeCountsBefore = new List<AttributeApplicationCount>();

        public BackupEntry Find(string path)
        {
            foreach (BackupEntry entry in files)
            {
                if (string.Equals(entry.path, path, MigrationPaths.PathComparison))
                {
                    return entry;
                }
            }

            return null;
        }
    }

    /// <summary>
    /// The backup of a code transfer under Library/QuetzInspector/Migration/backup/&lt;runId&gt;/: the original bytes in files/&lt;path&gt;
    /// and manifest.json. A backup is verified by reading it back before anything is written to the project.
    /// </summary>
    internal static class BackupStore
    {
        public const string ManifestFileName = "manifest.json";
        public const string FilesFolderName = "files";
        public const string RolledBackSuffix = ".rolledback";

        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        /// <summary>A UTC stamp that names no existing backup folder, rolled back or not.</summary>
        public static string NewRunId(string projectRoot)
        {
            string stamp = MigrationClock.Stamp(DateTime.UtcNow);
            string runId = stamp;
            for (int number = 2; Exists(projectRoot, runId); number++)
            {
                runId = $"{stamp}-{number.ToString(CultureInfo.InvariantCulture)}";
            }

            return runId;
        }

        public static string FolderOf(string runId)
        {
            return $"{MigrationPaths.BackupFolder}/{runId}";
        }

        /// <summary>
        /// Writes the original bytes of every planned file and the manifest, then reads all of it back. False, with an error finding
        /// and nothing left behind, when any part fails.
        /// </summary>
        public static bool TryCreate(string projectRoot, string folder, BackupManifest manifest, CodeTransferPlan plan, List<MigrationFinding> findings)
        {
            string absoluteFolder = MigrationPaths.ToAbsolute(projectRoot, folder);
            try
            {
                if (Directory.Exists(absoluteFolder))
                {
                    findings.Add(Failure($"The backup folder {folder} already exists.", folder));
                    return false;
                }

                foreach (PlannedFile file in plan.Files)
                {
                    string target = FileOf(projectRoot, folder, file.Path);
                    Directory.CreateDirectory(Path.GetDirectoryName(target) ?? absoluteFolder);
                    File.WriteAllBytes(target, file.OriginalBytes);
                }

                File.WriteAllText(Path.Combine(absoluteFolder, ManifestFileName), JsonUtility.ToJson(manifest, true), Utf8);
            }
            catch (Exception exception) when (TransferFiles.IsFileError(exception))
            {
                findings.Add(Failure($"The backup cannot be written to {folder}: {exception.Message}", folder));
                Delete(absoluteFolder);
                return false;
            }

            if (!Verify(projectRoot, folder, plan, findings))
            {
                Delete(absoluteFolder);
                return false;
            }

            return true;
        }

        public static bool TryLoad(string projectRoot, string folder, out BackupManifest manifest, List<MigrationFinding> findings)
        {
            manifest = null;
            string path = MigrationPaths.ToAbsolute(projectRoot, $"{folder}/{ManifestFileName}");
            if (!TransferFiles.TryRead(path, out byte[] bytes, out string error))
            {
                findings.Add(Failure($"The backup manifest {folder}/{ManifestFileName} cannot be read: {error}.", folder));
                return false;
            }

            try
            {
                manifest = JsonUtility.FromJson<BackupManifest>(Utf8.GetString(bytes));
            }
            catch (ArgumentException exception)
            {
                findings.Add(Failure($"The backup manifest {folder}/{ManifestFileName} is not valid JSON: {exception.Message}", folder));
                return false;
            }

            if (manifest == null || manifest.schema != BackupManifest.CurrentSchema || manifest.files == null)
            {
                findings.Add(Failure($"The backup manifest {folder}/{ManifestFileName} has no content this version reads.", folder));
                manifest = null;
                return false;
            }

            manifest.editsPerRule ??= new List<RuleCount>();
            manifest.attributeCountsBefore ??= new List<AttributeApplicationCount>();
            foreach (BackupEntry entry in manifest.files)
            {
                entry.edits ??= new List<PlannedEditRecord>();
            }

            return true;
        }

        /// <summary>The original bytes of one entry, checked against the hash the manifest recorded.</summary>
        public static bool TryReadOriginal(string projectRoot, string folder, BackupEntry entry, out byte[] bytes, List<MigrationFinding> findings)
        {
            if (!TransferFiles.TryRead(FileOf(projectRoot, folder, entry.path), out bytes, out string error))
            {
                findings.Add(Failure($"The backup copy cannot be read: {error}.", entry.path));
                return false;
            }

            string hash = SourceLayout.Sha256(bytes);
            if (!string.Equals(hash, entry.originalHash, StringComparison.Ordinal))
            {
                findings.Add(Failure($"The backup copy has SHA-256 {TransferFiles.Short(hash)}, not the original {TransferFiles.Short(entry.originalHash)}.",
                    entry.path));
                bytes = null;
                return false;
            }

            return true;
        }

        /// <summary>Renames the folder to &lt;runId&gt;.rolledback and returns its new path; the old path, with a warning, when that fails.</summary>
        public static string MarkRolledBack(string projectRoot, string folder, List<MigrationFinding> findings)
        {
            if (string.IsNullOrEmpty(folder) || folder.EndsWith(RolledBackSuffix, StringComparison.Ordinal))
            {
                return folder;
            }

            string target = folder + RolledBackSuffix;
            for (int number = 2; Directory.Exists(MigrationPaths.ToAbsolute(projectRoot, target)); number++)
            {
                target = $"{folder}{RolledBackSuffix}-{number.ToString(CultureInfo.InvariantCulture)}";
            }

            try
            {
                Directory.Move(MigrationPaths.ToAbsolute(projectRoot, folder), MigrationPaths.ToAbsolute(projectRoot, target));
            }
            catch (Exception exception) when (TransferFiles.IsFileError(exception))
            {
                findings.Add(MigrationFinding.Warning(MigrationFindingCodes.BackupFailed, MigrationCategories.Rollback,
                    $"The backup folder could not be renamed to {target}: {exception.Message}", folder));
                return folder;
            }

            return target;
        }

        private static bool Verify(string projectRoot, string folder, CodeTransferPlan plan, List<MigrationFinding> findings)
        {
            foreach (PlannedFile file in plan.Files)
            {
                if (!TransferFiles.TryRead(FileOf(projectRoot, folder, file.Path), out byte[] copy, out string error))
                {
                    findings.Add(Failure($"The backup copy cannot be read back: {error}.", file.Path));
                    return false;
                }

                if (!string.Equals(SourceLayout.Sha256(copy), file.OriginalHash, StringComparison.Ordinal))
                {
                    findings.Add(Failure("The backup copy reads back with other bytes than the original.", file.Path));
                    return false;
                }
            }

            List<MigrationFinding> loadProblems = new List<MigrationFinding>();
            if (!TryLoad(projectRoot, folder, out BackupManifest manifest, loadProblems))
            {
                findings.AddRange(loadProblems);
                return false;
            }

            if (manifest.files.Count != plan.Files.Count)
            {
                findings.Add(Failure($"The backup manifest lists {manifest.files.Count.ToString(CultureInfo.InvariantCulture)} files for a plan of " +
                                     $"{plan.Files.Count.ToString(CultureInfo.InvariantCulture)}.", folder));
                return false;
            }

            foreach (PlannedFile file in plan.Files)
            {
                BackupEntry entry = manifest.Find(file.Path);
                if (entry == null || entry.originalHash != file.OriginalHash || entry.plannedHash != file.NewHash)
                {
                    findings.Add(Failure("The backup manifest does not record this file's hashes.", file.Path));
                    return false;
                }
            }

            return true;
        }

        private static string FileOf(string projectRoot, string folder, string projectPath)
        {
            return MigrationPaths.ToAbsolute(projectRoot, $"{folder}/{FilesFolderName}/{MigrationPaths.Normalize(projectPath)}");
        }

        private static bool Exists(string projectRoot, string runId)
        {
            string folder = MigrationPaths.ToAbsolute(projectRoot, FolderOf(runId));
            return Directory.Exists(folder) || Directory.Exists(folder + RolledBackSuffix);
        }

        private static void Delete(string absoluteFolder)
        {
            try
            {
                if (Directory.Exists(absoluteFolder))
                {
                    Directory.Delete(absoluteFolder, true);
                }
            }
            catch (Exception exception) when (TransferFiles.IsFileError(exception))
            {
                // A partial backup of a transfer that never wrote anything only takes space; the refusal is already reported.
            }
        }

        private static MigrationFinding Failure(string message, string path)
        {
            return MigrationFinding.Error(MigrationFindingCodes.BackupFailed, MigrationCategories.Transfer, message, path);
        }
    }
}