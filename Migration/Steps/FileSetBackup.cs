using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using PD.QuetzInspector.Migration.Reports;
using PD.QuetzInspector.Migration.Transfer;
using UnityEngine;

namespace PD.QuetzInspector.Migration.Steps
{
    /// <summary>One file a step deletes, modifies or creates, with the hash of its original bytes.</summary>
    [Serializable]
    internal sealed class FileSetEntry
    {
        public const string Deleted = "deleted";
        public const string Modified = "modified";
        public const string Created = "created";

        public string path = string.Empty;
        public string action = string.Empty;
        public string originalHash = string.Empty;
        public long size;
    }

    /// <summary>The manifest of a file-set backup: the step, the run and every entry.</summary>
    [Serializable]
    internal sealed class FileSetManifest
    {
        public const int CurrentSchema = 1;

        public int schema = CurrentSchema;
        public string step = string.Empty;
        public string runId = string.Empty;
        public string createdUtc = string.Empty;
        public List<FileSetEntry> entries = new List<FileSetEntry>();
    }

    /// <summary>
    /// The backup of the removal of Odin, the trace cleanup and the guard: the original bytes of every file a step deletes or
    /// modifies, copied to Library/QuetzInspector/Migration/backup/&lt;run&gt;-&lt;step&gt;/files/ and read back before the step writes, plus
    /// the list of the files it creates. A restore writes the originals back and deletes the created files, so a rollback before
    /// the commit leaves the tree as it was, byte for byte.
    /// </summary>
    internal static class FileSetBackup
    {
        public const string ManifestFileName = "manifest.json";
        public const string FilesFolderName = "files";

        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public static string FolderOf(string runId, string step)
        {
            return MigrationPaths.BackupFolder + "/" + runId + "-" + step;
        }

        /// <summary>
        /// Copies every existing file of <paramref name="deleteOrModify"/> (folders expand to every file below them, their .meta
        /// included when listed) and lists <paramref name="create"/>. False, with an error finding and nothing left behind, when any
        /// copy or its read-back fails.
        /// </summary>
        public static bool TryCreate(string projectRoot, string folder, string step, string runId, IEnumerable<string> deleteOrModify,
            IEnumerable<string> modified, IEnumerable<string> create, out FileSetManifest manifest, List<MigrationFinding> findings)
        {
            manifest = new FileSetManifest { step = step, runId = runId, createdUtc = MigrationClock.Iso(DateTime.UtcNow) };
            HashSet<string> modifiedSet = new HashSet<string>(modified ?? Array.Empty<string>(), MigrationPaths.PathComparer);
            HashSet<string> seen = new HashSet<string>(MigrationPaths.PathComparer);
            string absoluteFolder = MigrationPaths.ToAbsolute(projectRoot, folder);
            try
            {
                Directory.CreateDirectory(absoluteFolder);
                foreach (string path in Expand(projectRoot, deleteOrModify))
                {
                    if (!seen.Add(path))
                    {
                        continue;
                    }

                    string source = MigrationPaths.ToAbsolute(projectRoot, path);
                    byte[] bytes = File.ReadAllBytes(source);
                    string target = MigrationPaths.ToAbsolute(projectRoot, folder + "/" + FilesFolderName + "/" + path);
                    Directory.CreateDirectory(Path.GetDirectoryName(target) ?? absoluteFolder);
                    File.WriteAllBytes(target, bytes);
                    string hash = ByteHash(bytes);
                    if (ByteHash(File.ReadAllBytes(target)) != hash)
                    {
                        findings.Add(MigrationFinding.Error(StepFindingCodes.BackupFailed, StepCategories.Backup, "The backup copy does not read back equal.", path));
                        Delete(absoluteFolder);
                        manifest = null;
                        return false;
                    }

                    manifest.entries.Add(new FileSetEntry
                    {
                        path = path,
                        action = modifiedSet.Contains(path) ? FileSetEntry.Modified : FileSetEntry.Deleted,
                        originalHash = hash,
                        size = bytes.LongLength
                    });
                }

                foreach (string path in create ?? Array.Empty<string>())
                {
                    string normalized = MigrationPaths.Normalize(path);
                    if (seen.Add(normalized))
                    {
                        manifest.entries.Add(new FileSetEntry { path = normalized, action = FileSetEntry.Created });
                    }
                }

                File.WriteAllText(MigrationPaths.ToAbsolute(projectRoot, folder + "/" + ManifestFileName), JsonUtility.ToJson(manifest, true), Utf8);
                return true;
            }
            catch (Exception exception) when (TransferFiles.IsFileError(exception))
            {
                findings.Add(MigrationFinding.Error(StepFindingCodes.BackupFailed, StepCategories.Backup, "The backup failed: " + exception.Message, folder));
                Delete(absoluteFolder);
                manifest = null;
                return false;
            }
        }

        public static bool TryLoad(string projectRoot, string folder, out FileSetManifest manifest, List<MigrationFinding> findings)
        {
            manifest = null;
            string path = MigrationPaths.ToAbsolute(projectRoot, folder + "/" + ManifestFileName);
            try
            {
                manifest = JsonUtility.FromJson<FileSetManifest>(File.ReadAllText(path, Utf8));
            }
            catch (Exception exception) when (TransferFiles.IsFileError(exception) || exception is ArgumentException)
            {
                findings.Add(MigrationFinding.Error(StepFindingCodes.BackupFailed, StepCategories.Backup, "The backup manifest cannot be read: " + exception.Message,
                    folder));
                return false;
            }

            if (manifest == null || manifest.schema != FileSetManifest.CurrentSchema)
            {
                findings.Add(MigrationFinding.Error(StepFindingCodes.BackupFailed, StepCategories.Backup, "The backup manifest is empty or has another schema.", folder));
                manifest = null;
                return false;
            }

            manifest.entries ??= new List<FileSetEntry>();
            return true;
        }

        /// <summary>
        /// Writes every deleted or modified file back with its original bytes, checked against the recorded hash, and deletes every
        /// created file that still exists. Returns the project paths it wrote or deleted; false when any of them failed.
        /// </summary>
        public static bool Restore(string projectRoot, string folder, FileSetManifest manifest, List<string> touched, List<MigrationFinding> findings)
        {
            bool restored = true;
            foreach (FileSetEntry entry in manifest.entries)
            {
                string target = MigrationPaths.ToAbsolute(projectRoot, entry.path);
                try
                {
                    if (entry.action == FileSetEntry.Created)
                    {
                        if (File.Exists(target))
                        {
                            File.Delete(target);
                            touched.Add(entry.path);
                        }

                        continue;
                    }

                    if (File.Exists(target) && ByteHash(File.ReadAllBytes(target)) == entry.originalHash)
                    {
                        continue;
                    }

                    byte[] bytes = File.ReadAllBytes(MigrationPaths.ToAbsolute(projectRoot, folder + "/" + FilesFolderName + "/" + entry.path));
                    if (ByteHash(bytes) != entry.originalHash)
                    {
                        findings.Add(MigrationFinding.Error(StepFindingCodes.RestoreFailed, StepCategories.Rollback,
                            "The backup copy no longer matches the hash it was taken with; restore the file with git.", entry.path));
                        restored = false;
                        continue;
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(target) ?? projectRoot);
                    File.WriteAllBytes(target, bytes);
                    touched.Add(entry.path);
                }
                catch (Exception exception) when (TransferFiles.IsFileError(exception))
                {
                    findings.Add(MigrationFinding.Error(StepFindingCodes.RestoreFailed, StepCategories.Rollback, "The file could not be restored: " + exception.Message,
                        entry.path));
                    restored = false;
                }
            }

            RemoveEmptyCreatedFolders(projectRoot, manifest);
            return restored;
        }

        /// <summary>The created files of a manifest, for the git status classes.</summary>
        public static List<string> PathsOf(FileSetManifest manifest, string action)
        {
            List<string> paths = new List<string>();
            foreach (FileSetEntry entry in manifest.entries)
            {
                if (entry.action == action)
                {
                    paths.Add(entry.path);
                }
            }

            return paths;
        }

        /// <summary>The SHA-256 the rest of the wizard records, so a file's hash compares across backups.</summary>
        public static string ByteHash(byte[] bytes)
        {
            return Rewrite.SourceLayout.Sha256(bytes);
        }

        // Every file below each listed path, the path itself when it is a file; sorted, project-relative, forward slashes.
        private static List<string> Expand(string projectRoot, IEnumerable<string> paths)
        {
            List<string> files = new List<string>();
            foreach (string path in paths ?? Array.Empty<string>())
            {
                string normalized = MigrationPaths.Normalize(path).TrimEnd('/');
                string absolute = MigrationPaths.ToAbsolute(projectRoot, normalized);
                if (File.Exists(absolute))
                {
                    files.Add(normalized);
                }
                else if (Directory.Exists(absolute))
                {
                    foreach (string file in Directory.GetFiles(absolute, "*", SearchOption.AllDirectories))
                    {
                        if (MigrationPaths.TryGetProjectPath(projectRoot, file, out string projectPath))
                        {
                            files.Add(projectPath);
                        }
                    }
                }
            }

            files.Sort(StringComparer.Ordinal);
            return files;
        }

        // A created file's folder that the step created too, such as .githooks, goes with it once it is empty.
        private static void RemoveEmptyCreatedFolders(string projectRoot, FileSetManifest manifest)
        {
            foreach (FileSetEntry entry in manifest.entries)
            {
                if (entry.action != FileSetEntry.Created)
                {
                    continue;
                }

                string folder = Path.GetDirectoryName(MigrationPaths.ToAbsolute(projectRoot, entry.path));
                try
                {
                    if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder) && Directory.GetFileSystemEntries(folder).Length == 0 &&
                        MigrationPaths.TryGetProjectPath(projectRoot, folder, out string _))
                    {
                        Directory.Delete(folder);
                    }
                }
                catch (Exception exception) when (TransferFiles.IsFileError(exception))
                {
                    // An empty folder left behind is harmless; git does not track it.
                }
            }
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
                // A partial backup of a step that never wrote anything only takes space; the refusal is already reported.
            }
        }
    }
}