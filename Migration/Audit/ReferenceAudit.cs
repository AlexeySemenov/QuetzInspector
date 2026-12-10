using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using PD.QuetzInspector.Migration.Reports;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace PD.QuetzInspector.Migration.Audit
{
    /// <summary>
    /// The reference audit: one snapshot before the migration and one after, compared by AuditCompare, prove that no reference was
    /// lost. A capture reads every .meta and every text YAML file of the project from disk and, when asked, loads the prefabs,
    /// ScriptableObject assets and scenes. It never saves, never reserializes and leaves the open scenes as it found them.
    /// </summary>
    internal static class ReferenceAudit
    {
        private const float TextShareWithObjects = 0.35f;
        private const string PackageCacheFolder = "Library/PackageCache";

        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        /// <summary>
        /// Takes a snapshot; main thread only, minutes on a large project. Null, with an error finding, when the editor is busy, a
        /// loaded scene has unsaved changes, or the person cancelled. Error findings beside a snapshot mean files could not be read,
        /// so the snapshot is incomplete; references into the removed roots are errors too, and the snapshot is complete then.
        /// The code section is left for the caller to fill.
        /// </summary>
        public static AuditSnapshot Capture(string projectRoot, AuditOptions options, List<MigrationFinding> findings)
        {
            Stopwatch watch = Stopwatch.StartNew();
            options ??= new AuditOptions();
            if (!CanStart(findings))
            {
                return null;
            }

            string root = MigrationPaths.Normalize(projectRoot).TrimEnd('/');
            List<string> removedRoots = AuditProjectFiles.NormalizeRoots(options.RemovedRoots);
            bool includeScenes = options.LoadObjects && options.IncludeScenes;
            AuditSnapshot snapshot = new AuditSnapshot
            {
                project = Path.GetFileName(root),
                unity = Application.unityVersion,
                loadObjects = options.LoadObjects,
                includeScenes = includeScenes
            };

            List<MigrationFinding> own = new List<MigrationFinding>();
            bool completed;
            using (AuditProgress progress = new AuditProgress(!Application.isBatchMode))
            {
                float textShare = options.LoadObjects ? TextShareWithObjects : 1f;
                completed = AuditTextCapture.Run(root, removedRoots, RegisteredPackageRoots(root, own), ListPluginScripts, AuditTypeResolver.FromAppDomain(), snapshot,
                                progress.Stage(0f, textShare, "Reading files"), own, out List<AuditObjectTarget> targets) &&
                            (!options.LoadObjects || ObjectAudit.Run(targets, includeScenes, snapshot.objects, progress.Stage(textShare, 1f, "Loading objects"), own));
            }

            if (!completed)
            {
                own.Add(MigrationFinding.Error(AuditFindingCodes.Cancelled, AuditCategories.Audit, "The reference audit was cancelled; no snapshot was taken."));
                findings.AddRange(own);
                return null;
            }

            snapshot.durationMilliseconds = watch.ElapsedMilliseconds;
            snapshot.generatedUtc = MigrationClock.Iso(DateTime.UtcNow);
            own.Add(MigrationFinding.Info(AuditFindingCodes.CaptureSummary, AuditCategories.Audit, Describe(snapshot)));
            snapshot.findings.AddRange(own);
            findings.AddRange(own);
            return snapshot;
        }

        /// <summary>Writes the snapshot as JSON, gzip-compressed when the path ends with .gz; atomically, through a temporary file.</summary>
        public static bool TrySave(string absolutePath, AuditSnapshot snapshot, List<MigrationFinding> findings)
        {
            bool compressed = absolutePath.EndsWith(".gz", StringComparison.OrdinalIgnoreCase);
            string temporary = absolutePath + ".tmp";
            try
            {
                string folder = Path.GetDirectoryName(absolutePath);
                if (!string.IsNullOrEmpty(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                string json = JsonUtility.ToJson(snapshot, !compressed);
                using (FileStream file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                using (Stream output = compressed ? new GZipStream(file, System.IO.Compression.CompressionLevel.Optimal) : (Stream)file)
                using (StreamWriter writer = new StreamWriter(output, Utf8))
                {
                    writer.Write(json);
                }

                if (File.Exists(absolutePath))
                {
                    File.Replace(temporary, absolutePath, null);
                }
                else
                {
                    File.Move(temporary, absolutePath);
                }
            }
            catch (Exception exception) when (AuditProjectFiles.IsFileError(exception))
            {
                findings.Add(MigrationFinding.Error(AuditFindingCodes.SaveFailed, AuditCategories.Audit,
                    $"The audit snapshot cannot be written to {MigrationPaths.Normalize(absolutePath)}: {exception.Message}"));
                return false;
            }

            return true;
        }

        /// <summary>Reads a snapshot written by TrySave, compressed or not; false, with an error finding, when it is missing, unreadable or of another schema.</summary>
        public static bool TryLoad(string absolutePath, out AuditSnapshot snapshot, List<MigrationFinding> findings)
        {
            snapshot = null;
            string display = MigrationPaths.Normalize(absolutePath);
            try
            {
                byte[] bytes = File.ReadAllBytes(absolutePath);
                string json;
                if (bytes.Length >= 2 && bytes[0] == 0x1F && bytes[1] == 0x8B)
                {
                    using (GZipStream input = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress))
                    using (StreamReader reader = new StreamReader(input, Utf8))
                    {
                        json = reader.ReadToEnd();
                    }
                }
                else
                {
                    json = Utf8.GetString(bytes);
                }

                snapshot = JsonUtility.FromJson<AuditSnapshot>(json);
            }
            catch (Exception exception) when (AuditProjectFiles.IsFileError(exception) || exception is InvalidDataException)
            {
                findings.Add(MigrationFinding.Error(AuditFindingCodes.LoadFailed, AuditCategories.Audit, $"The audit snapshot {display} cannot be read: {exception.Message}"));
                snapshot = null;
                return false;
            }

            if (snapshot == null || snapshot.schema != AuditSnapshot.CurrentSchema)
            {
                string schema = snapshot == null ? "no content" : $"schema {snapshot.schema.ToString(CultureInfo.InvariantCulture)}";
                findings.Add(MigrationFinding.Error(AuditFindingCodes.SchemaMismatch, AuditCategories.Audit,
                    $"The audit snapshot {display} has {schema}; this version reads schema {AuditSnapshot.CurrentSchema.ToString(CultureInfo.InvariantCulture)}. Capture it again."));
                snapshot = null;
                return false;
            }

            snapshot.Repair();
            return true;
        }

        /// <summary>One line for logs and the step's summary.</summary>
        public static string Describe(AuditSnapshot snapshot)
        {
            CultureInfo invariant = CultureInfo.InvariantCulture;
            AuditReferencesSection references = snapshot.references;
            AuditObjectsSection objects = snapshot.objects;
            string loaded = objects.captured
                ? string.Format(invariant, "{0} files loaded {1} ({2} missing scripts, {3} missing references, {4} missing types, {5} missing prefabs)",
                    objects.filesInspected, objects.scenesIncluded ? "with scenes" : "without scenes", objects.missingScripts, objects.missingReferences,
                    objects.missingTypes, objects.missingPrefabs)
                : "not loaded";
            return string.Format(invariant,
                "Reference audit: {0} .meta files; {1} YAML files ({2:0.0} MB) with {3} references, {4} unresolved, {5} into removed roots; {6} type names, {7} unresolved; objects {8}; {9:0.0} s.",
                snapshot.files.count, references.yamlFiles, references.yamlBytes / 1048576.0, references.references, references.unresolved.Count,
                references.intoRemovedRoots, snapshot.types.names.Count, snapshot.types.unresolved, loaded, snapshot.durationMilliseconds / 1000.0);
        }

        private static bool CanStart(List<MigrationFinding> findings)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                findings.Add(MigrationFinding.Error(AuditFindingCodes.EditorBusy, AuditCategories.Audit, "The reference audit does not run in play mode. Leave play mode first."));
                return false;
            }

            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                findings.Add(MigrationFinding.Error(AuditFindingCodes.EditorBusy, AuditCategories.Audit,
                    "The editor is compiling or importing. Run the reference audit once it is idle."));
                return false;
            }

            bool clean = true;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (scene.isDirty)
                {
                    clean = false;
                    findings.Add(MigrationFinding.Error(AuditFindingCodes.SceneDirty, AuditCategories.Audit,
                        $"The scene {(string.IsNullOrEmpty(scene.path) ? scene.name : scene.path)} has unsaved changes. Save or discard them first: the audit opens and closes scenes and never saves.",
                        scene.path ?? string.Empty));
                }
            }

            return clean;
        }

        // Every registered package outside the project's Packages/ folder; Library/PackageCache when the package list is unavailable.
        private static List<AuditPackageRoot> RegisteredPackageRoots(string root, List<MigrationFinding> findings)
        {
            List<AuditPackageRoot> roots = new List<AuditPackageRoot>();
            string embedded = MigrationPaths.ToAbsolute(root, AuditProjectFiles.PackagesRoot) + "/";
            try
            {
                foreach (PackageInfo package in PackageInfo.GetAllRegisteredPackages())
                {
                    if (package == null || package.source == PackageSource.Embedded || string.IsNullOrEmpty(package.resolvedPath))
                    {
                        continue;
                    }

                    string packageRoot = MigrationPaths.Normalize(package.resolvedPath).TrimEnd('/');
                    if (!(packageRoot + "/").StartsWith(embedded, MigrationPaths.PathComparison))
                    {
                        roots.Add(new AuditPackageRoot(packageRoot, AuditProjectFiles.PackagesRoot + "/" + package.name));
                    }
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException || exception is ArgumentException || exception is IOException)
            {
                findings.Add(MigrationFinding.Warning(AuditFindingCodes.PackageListFailed, AuditCategories.Files,
                    $"The registered packages cannot be listed ({exception.Message}); the guids of {PackageCacheFolder} are used instead."));
                roots.Clear();
            }

            return roots.Count > 0 ? roots : PackageCacheRoots(root);
        }

        /// <summary>The folders of Library/PackageCache as package roots, each named after its folder up to the '@'.</summary>
        internal static List<AuditPackageRoot> PackageCacheRoots(string root)
        {
            List<AuditPackageRoot> roots = new List<AuditPackageRoot>();
            foreach (string folder in AuditProjectFiles.PackageCacheFolders(root))
            {
                string name = Path.GetFileName(folder);
                int at = name.IndexOf('@');
                roots.Add(new AuditPackageRoot(folder, AuditProjectFiles.PackagesRoot + "/" + (at > 0 ? name.Substring(0, at) : name)));
            }

            return roots;
        }

        // The fileIDs of a .dll's MonoScripts; null, so the reference is checked by guid only, when Unity loads nothing from it.
        private static long[] ListPluginScripts(AuditAssetEntry entry)
        {
            Object[] objects;
            try
            {
                objects = AssetDatabase.LoadAllAssetsAtPath(entry.AssetDatabasePath);
            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException || exception is UnityException)
            {
                return null;
            }

            if (objects == null || objects.Length == 0)
            {
                return null;
            }

            List<long> ids = new List<long>();
            foreach (Object item in objects)
            {
                if (item is MonoScript script && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(script, out string _, out long id))
                {
                    ids.Add(id);
                }
            }

            return ids.ToArray();
        }
    }
}