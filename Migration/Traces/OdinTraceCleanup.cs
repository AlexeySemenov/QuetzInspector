using System;
using System.Collections.Generic;
using System.IO;
using PD.QuetzInspector.Migration.Analysis;
using PD.QuetzInspector.Migration.Rewrite;
using PD.QuetzInspector.Migration.Transfer;

namespace PD.QuetzInspector.Migration.Traces
{
    /// <summary>
    /// Plans and applies the clean-up of Odin's traces after Odin is removed, then gates on a rescan. Deletes what is Odin's own: folders
    /// named Sirenix, "Odin Inspector" or "Odin Validator" under Assets/, Sirenix assemblies, '.asset' files whose every script is an Odin
    /// script, and orphaned '.meta' files of Odin assets. Edits configuration files and project comments byte-exactly. Proposes allow
    /// entries for third-party files and history records. Leaves everything else to a person, as errors.
    /// </summary>
    internal static class OdinTraceCleanup
    {
        private static readonly string[] OdinFolderNames = { "Sirenix", "Odin Inspector", "Odin Validator" };
        private static readonly string[] HistoryNames = { "WORKLOG", "DECISIONS", "CHANGELOG", "HISTORY", "PORTING_BACKLOG" };

        private const string ThirdPartyReason =
            "third-party: the migration never edits Assets/Plugins, Assets/ThirdParty, Assets/Packages, Assets/Samples or embedded packages";

        private const string HistoryReason = "history record: it describes the project before the migration";

        /// <summary>Scans the project and plans the clean-up; reads only.</summary>
        public static TraceCleanupPlan Plan(string projectRoot, ICollection<string> sirenixGuids, TraceAllowList allow)
        {
            TraceScanResult scan = OdinTraceScan.Run(projectRoot, sirenixGuids, allow);
            TraceCleanupPlan plan = new TraceCleanupPlan(projectRoot, scan);
            if (!scan.succeeded)
            {
                scan.ToFindings(plan.Findings);
                return plan;
            }

            foreach (string unreadable in scan.unreadable)
            {
                plan.Findings.Add(MigrationFinding.Error(TraceFindingCodes.ReadFailed, TraceCategories.Cleanup,
                    $"The file cannot be read, so it may hide traces: {unreadable}"));
            }

            HashSet<string> guids = OdinTraceScan.NormalizeGuids(sirenixGuids);
            Dictionary<string, List<TraceHit>> files = scan.ByFile(true);
            HashSet<string> handled = new HashSet<string>(MigrationPaths.PathComparer);
            PlanFolderDeletions(plan, files, handled);
            PlanFileDeletions(plan, files, guids, handled);

            List<string> paths = new List<string>(files.Keys);
            paths.Sort(StringComparer.Ordinal);
            foreach (string path in paths)
            {
                if (handled.Contains(path))
                {
                    continue;
                }

                List<TraceHit> hits = files[path];
                switch (hits[0].traceClass)
                {
                    case TraceClasses.ThirdParty:
                        AddException(plan, hits[0], ThirdPartyReason + DescribeKinds(hits));
                        break;
                    case TraceClasses.Doc:
                        if (IsHistoryRecord(path))
                        {
                            AddException(plan, hits[0], HistoryReason);
                        }
                        else
                        {
                            AddPersonFindings(plan, TraceFindingCodes.MentionInDoc, hits,
                                "The document still names Odin or Sirenix; reword it, or accept it into the allow file with a reason.");
                        }

                        break;
                    case TraceClasses.Config:
                        PlanConfig(plan, path, hits, guids);
                        break;
                    case TraceClasses.ProjectCode:
                        PlanCode(plan, path, hits, guids);
                        break;
                    case TraceClasses.YamlAsset:
                        AddPersonFindings(plan, TraceFindingCodes.MentionInAsset, hits,
                            "An asset still mentions Odin or references an Odin asset; the clean-up never edits assets. Fix it in the editor, or accept it.");
                        break;
                    case TraceClasses.ProjectSettings:
                        AddPersonFindings(plan, TraceFindingCodes.MentionInProjectSettings, hits,
                            "Project settings still mention Odin. ODIN_ defines go with the remove-odin step (every build target); anything else is edited " +
                            "in the editor's settings.");
                        break;
                    default:
                        AddPersonFindings(plan, TraceFindingCodes.MentionElsewhere, hits,
                            "The file still mentions Odin or Sirenix; edit it, or accept it into the allow file with a reason.");
                        break;
                }
            }

            plan.Edits.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
            plan.Deletions.Sort((a, b) => string.CompareOrdinal(a.path, b.path));
            foreach (TraceDeletion deletion in plan.Deletions)
            {
                plan.Findings.Add(MigrationFinding.Info(TraceFindingCodes.PlannedDeletion, TraceCategories.Cleanup,
                    $"Deletes the {(deletion.isFolder ? "folder" : "file")} with its .meta ({TraceScanResult.Plural(deletion.files.Count, "file")}): {deletion.reason}",
                    deletion.path));
            }

            foreach (TraceEditRecord record in plan.EditRecords())
            {
                string after = string.IsNullOrEmpty(record.after) ? "removed" : $"-> {record.after}";
                plan.Findings.Add(MigrationFinding.Info(TraceFindingCodes.PlannedEdit, TraceCategories.Cleanup, $"{record.rule}: {after}", record.path,
                    record.line, 0, record.before));
            }

            foreach (TraceAllowEntry entry in plan.DefaultExceptions)
            {
                plan.Findings.Add(MigrationFinding.Info(TraceFindingCodes.DefaultException, TraceCategories.Cleanup,
                    $"Kept, and proposed for the allow file: {entry.reason}", entry.glob));
            }

            return plan;
        }

        /// <summary>
        /// Writes the planned edits in place, then deletes. Each file must still hold the planned original bytes; a failed write restores
        /// the files written before it and deletes nothing. With useAssetDatabase (the editor, not batch mode) everything happens in one
        /// asset-editing batch: edited assets are imported and assets are deleted through AssetDatabase. The caller backs up
        /// <see cref="TraceCleanupPlan.TouchedPaths"/> first.
        /// </summary>
        public static TraceCleanupResult Apply(TraceCleanupPlan plan, bool useAssetDatabase)
        {
            TraceCleanupResult result = new TraceCleanupResult();
            string root = plan.ProjectRoot;
            List<PlannedFile> touched = new List<PlannedFile>();
            bool failed = false;
            if (useAssetDatabase)
            {
                TraceAssetDatabase.StartEditing();
            }

            try
            {
                foreach (PlannedFile file in plan.Edits)
                {
                    ReplaceOutcome outcome = TransferFiles.TryReplace(root, file.Path, file.OriginalHash, file.NewBytes, file.NewHash, out bool attempted,
                        out string error);
                    if (attempted)
                    {
                        touched.Add(file);
                    }

                    if (outcome != ReplaceOutcome.Replaced)
                    {
                        result.Findings.Add(outcome == ReplaceOutcome.Changed
                            ? MigrationFinding.Error(TraceFindingCodes.DiskChanged, TraceCategories.Cleanup,
                                $"The file was not written: {error}. Plan the clean-up again.", file.Path)
                            : MigrationFinding.Error(TraceFindingCodes.WriteFailed, TraceCategories.Cleanup, $"The file could not be written: {error}.",
                                file.Path));
                        failed = true;
                        break;
                    }

                    result.Written.Add(file.Path);
                    if (useAssetDatabase && IsUnityPath(file.Path))
                    {
                        TraceAssetDatabase.Import(file.Path);
                    }
                }

                if (failed)
                {
                    Restore(root, touched, useAssetDatabase, result);
                }
                else
                {
                    Delete(plan, useAssetDatabase, result);
                }
            }
            finally
            {
                if (useAssetDatabase)
                {
                    TraceAssetDatabase.StopEditing();
                }
            }

            if (!failed)
            {
                VerifyDeleted(plan, result);
            }

            result.ManifestChanged = result.Written.Contains("Packages/manifest.json");
            if (result.ManifestChanged)
            {
                result.Findings.Add(MigrationFinding.Info(TraceFindingCodes.ManifestChanged, TraceCategories.Cleanup,
                    "Packages/manifest.json changed; the Package Manager resolves it and rewrites the lock.", "Packages/manifest.json"));
            }

            result.Succeeded = true;
            foreach (MigrationFinding finding in result.Findings)
            {
                if (finding.IsError)
                {
                    result.Succeeded = false;
                }
            }

            return result;
        }

        /// <summary>The gate after Apply: a rescan with the allow list (the plan's default exceptions included) finds nothing else.</summary>
        public static bool Gate(string projectRoot, ICollection<string> sirenixGuids, TraceAllowList allow, List<MigrationFinding> findings,
            out TraceScanResult scan)
        {
            scan = OdinTraceScan.Run(projectRoot, sirenixGuids, allow);
            if (scan.IsClean)
            {
                findings.Add(MigrationFinding.Info(TraceFindingCodes.GatePassed, TraceCategories.Cleanup,
                    $"No Odin trace outside the allow file ({TraceScanResult.Plural(scan.filesRead, "file")} read, " +
                    $"{TraceScanResult.Plural(scan.hits.Count, "allowed trace")})."));
                return true;
            }

            scan.ToFindings(findings);
            if (scan.succeeded)
            {
                findings.Add(MigrationFinding.Error(TraceFindingCodes.GateTraceLeft, TraceCategories.Cleanup,
                    $"{TraceScanResult.Plural(scan.UnallowedCount, "trace")} left outside the allow file."));
            }

            return false;
        }

        /// <summary>A history record by name: WORKLOG, DECISIONS, CHANGELOG, HISTORY or PORTING_BACKLOG, any case, any extension.</summary>
        public static bool IsHistoryRecord(string path)
        {
            string name = OdinTraceScan.FileName(path);
            int dot = name.IndexOf('.');
            string stem = dot > 0 ? name.Substring(0, dot) : name;
            foreach (string history in HistoryNames)
            {
                if (string.Equals(stem, history, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The outermost folder on the path named Sirenix, "Odin Inspector" or "Odin Validator" (any case), or null.</summary>
        public static string OdinFolderOf(string path)
        {
            string[] segments = path.Split('/');
            for (int i = 0; i < segments.Length - 1; i++)
            {
                if (IsOdinFolderName(segments[i]))
                {
                    return string.Join("/", segments, 0, i + 1);
                }
            }

            return null;
        }

        public static bool IsOdinFolderName(string name)
        {
            foreach (string odin in OdinFolderNames)
            {
                if (string.Equals(name, odin, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        // Odin folders under Assets/, where Odin installs itself: outside the third-party roots or right inside one. A folder named like
        // Odin deeper inside a vendor's folder is the vendor's code and stays. Outside Odin's default folder, a folder that holds a .cs
        // naming neither Sirenix nor Odin may be project code under an unlucky name, so it is left for a person.
        private static void PlanFolderDeletions(TraceCleanupPlan plan, Dictionary<string, List<TraceHit>> files, HashSet<string> handled)
        {
            HashSet<string> contentHits = new HashSet<string>(MigrationPaths.PathComparer);
            foreach (TraceHit hit in plan.Scan.hits)
            {
                if (!hit.IsPathHit)
                {
                    contentHits.Add(hit.path);
                }
            }

            SortedSet<string> folders = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string path in files.Keys)
            {
                string folder = OdinFolderOf(path);
                if (folder != null && folder.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) && IsOdinInstallPlace(folder))
                {
                    folders.Add(folder);
                }
            }

            foreach (string folder in folders)
            {
                string unknownCode = null;
                if (!string.Equals(folder, OdinInstallRoots.DefaultRoot, StringComparison.OrdinalIgnoreCase))
                {
                    foreach (string file in plan.Scan.files)
                    {
                        if (IsInside(file, folder) && MigrationPaths.IsCSharpFile(file) && !contentHits.Contains(file))
                        {
                            unknownCode = file;
                            break;
                        }
                    }
                }

                if (unknownCode != null)
                {
                    plan.Findings.Add(MigrationFinding.Error(TraceFindingCodes.OdinFolderHoldsCode, TraceCategories.Cleanup,
                        $"The folder is named like Odin's, but {unknownCode} names neither Sirenix nor Odin, so it is not deleted. Delete the folder by " +
                        "hand if it is Odin's, or rename it.", folder));
                    foreach (string path in files.Keys)
                    {
                        if (IsInside(path, folder))
                        {
                            handled.Add(path);
                        }
                    }

                    continue;
                }

                TraceDeletion deletion = new TraceDeletion
                {
                    path = folder, isFolder = true, rule = TraceRules.OdinFolder, reason = "an Odin folder"
                };
                CollectFiles(plan.ProjectRoot, deletion, plan.Findings);
                plan.Deletions.Add(deletion);
                MarkHandled(deletion, files, handled);
            }
        }

        // Not in a third-party root, or directly inside one, as Assets/Plugins/Sirenix is.
        private static bool IsOdinInstallPlace(string folder)
        {
            if (!MigrationPaths.IsThirdParty(folder + "/"))
            {
                return true;
            }

            string parent = folder.Substring(0, folder.LastIndexOf('/') + 1);
            foreach (string root in MigrationPaths.ThirdPartyRoots)
            {
                if (string.Equals(parent, root, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        // Sirenix assemblies, assets whose every script is Odin's, and orphaned .meta files of Odin assets, all under Assets/.
        private static void PlanFileDeletions(TraceCleanupPlan plan, Dictionary<string, List<TraceHit>> files, HashSet<string> guids,
            HashSet<string> handled)
        {
            List<string> paths = new List<string>(files.Keys);
            paths.Sort(StringComparer.Ordinal);
            foreach (string path in paths)
            {
                if (handled.Contains(path) || !path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string name = OdinTraceScan.FileName(path);
                string rule = null;
                string reason = null;
                string target = path;
                if (OdinInstallRoots.IsOdinFile(name))
                {
                    rule = TraceRules.OdinAssembly;
                    reason = "a Sirenix assembly or its documentation";
                }
                else if (path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) && IsOrphanOdinMeta(plan.ProjectRoot, path, files[path]))
                {
                    rule = TraceRules.OrphanMeta;
                    reason = "the .meta of an Odin asset that is gone";
                }
                else if (path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) && guids.Count > 0 && AllScriptsAreOdin(plan.ProjectRoot, path, guids))
                {
                    rule = TraceRules.OdinAsset;
                    reason = "an asset whose every script is an Odin script";
                }

                if (rule == null)
                {
                    continue;
                }

                TraceDeletion deletion = new TraceDeletion { path = target, isFolder = false, rule = rule, reason = reason };
                CollectFiles(plan.ProjectRoot, deletion, plan.Findings);
                plan.Deletions.Add(deletion);
                MarkHandled(deletion, files, handled);
            }
        }

        // A .meta whose asset is gone, and which is Odin's by its own GUID or by a path that names Sirenix or Odin.
        private static bool IsOrphanOdinMeta(string projectRoot, string metaPath, List<TraceHit> hits)
        {
            string asset = MigrationPaths.ToAbsolute(projectRoot, metaPath.Substring(0, metaPath.Length - ".meta".Length));
            if (File.Exists(asset) || Directory.Exists(asset))
            {
                return false;
            }

            foreach (TraceHit hit in hits)
            {
                if (hit.IsPathHit || (hit.kind == TraceKinds.SirenixGuid && hit.snippet.StartsWith("guid:", StringComparison.Ordinal)))
                {
                    return true;
                }
            }

            return false;
        }

        // A text YAML asset with at least one 'm_Script' reference, every one of them to an Odin script.
        private static bool AllScriptsAreOdin(string projectRoot, string path, HashSet<string> guids)
        {
            if (!TransferFiles.TryRead(MigrationPaths.ToAbsolute(projectRoot, path), out byte[] bytes, out string _) || !OdinTraceScan.IsYaml(bytes))
            {
                return false;
            }

            int scripts = 0;
            foreach (string line in TraceText.Decode(bytes, 0, bytes.Length).Split('\n'))
            {
                int at = line.IndexOf("m_Script:", StringComparison.Ordinal);
                if (at < 0)
                {
                    continue;
                }

                int guidAt = line.IndexOf("guid:", at, StringComparison.Ordinal);
                if (guidAt < 0)
                {
                    return false;
                }

                string rest = line.Substring(guidAt + 5).TrimStart();
                string guid = rest.Length >= 32 ? rest.Substring(0, 32).ToLowerInvariant() : string.Empty;
                if (!guids.Contains(guid))
                {
                    return false;
                }

                scripts++;
            }

            return scripts > 0;
        }

        private static void PlanConfig(TraceCleanupPlan plan, string path, List<TraceHit> hits, HashSet<string> guids)
        {
            if (!TransferFiles.TryRead(MigrationPaths.ToAbsolute(plan.ProjectRoot, path), out byte[] bytes, out string error))
            {
                plan.Findings.Add(MigrationFinding.Error(TraceFindingCodes.ReadFailed, TraceCategories.Cleanup, $"The file cannot be read: {error}", path));
                return;
            }

            List<MigrationFinding> problems = new List<MigrationFinding>();
            List<ByteEdit> edits = TraceConfigEdits.Plan(path, bytes, guids, problems);
            plan.Findings.AddRange(problems);
            byte[] result = AddEdits(plan, path, bytes, edits);
            if (result == null)
            {
                return;
            }

            if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".asmref", StringComparison.OrdinalIgnoreCase))
            {
                int root = JsonSpans.RootObject(result);
                if (root < 0 || JsonSpans.Elements(result, root) == null)
                {
                    plan.Edits.RemoveAt(plan.Edits.Count - 1);
                    plan.Findings.Add(MigrationFinding.Error(TraceFindingCodes.RewriteSelfCheck, TraceCategories.Cleanup,
                        "The edited JSON would not parse, so the file is left as it is; edit it by hand.", path));
                    return;
                }
            }

            ReportResidue(plan, path, result, guids, hits, TraceFindingCodes.MentionInConfig,
                "The configuration file still mentions Odin where no clean-up rule applies; edit it by hand.");
        }

        private static void PlanCode(TraceCleanupPlan plan, string path, List<TraceHit> hits, HashSet<string> guids)
        {
            if (!TransferFiles.TryRead(MigrationPaths.ToAbsolute(plan.ProjectRoot, path), out byte[] bytes, out string error))
            {
                plan.Findings.Add(MigrationFinding.Error(TraceFindingCodes.ReadFailed, TraceCategories.Cleanup, $"The file cannot be read: {error}", path));
                return;
            }

            // The hits carry offsets into the scanned bytes; a file that changed since cannot be planned from them.
            List<TraceHit> fresh = new List<TraceHit>();
            OdinTraceScan.AddPathHits(path, fresh);
            OdinTraceScan.ScanBytes(bytes, guids, false, fresh);
            foreach (TraceHit hit in fresh)
            {
                hit.path = path;
                hit.repositoryPath = hits[0].repositoryPath;
                hit.traceClass = hits[0].traceClass;
            }

            List<ByteEdit> edits = TraceCommentRewrite.Plan(path, bytes, fresh, plan.Findings);
            AddEdits(plan, path, bytes, edits);
        }

        // Adds the file to the plan when it has edits; returns its new bytes, the original ones when there is nothing to edit, or null
        // when the edits overlap.
        private static byte[] AddEdits(TraceCleanupPlan plan, string path, byte[] bytes, List<ByteEdit> edits)
        {
            if (edits.Count == 0)
            {
                return bytes;
            }

            if (!ByteEditSet.TrySort(edits, out ByteEdit first, out ByteEdit second))
            {
                plan.Findings.Add(MigrationFinding.Error(TraceFindingCodes.RewriteSelfCheck, TraceCategories.Cleanup,
                    $"Two planned edits overlap (lines {first.Line} and {second.Line}), so the file is left as it is; edit it by hand.", path));
                return null;
            }

            byte[] result = ByteEditSet.Apply(bytes, edits);
            plan.Edits.Add(new PlannedFile(path, bytes, result, edits));
            return result;
        }

        // Rescans the planned bytes of a file: what is left is a person's.
        private static void ReportResidue(TraceCleanupPlan plan, string path, byte[] bytes, HashSet<string> guids, List<TraceHit> original, string code,
            string message)
        {
            List<TraceHit> left = new List<TraceHit>();
            OdinTraceScan.ScanBytes(bytes, guids, false, left);
            foreach (TraceHit hit in left)
            {
                hit.path = path;
                hit.repositoryPath = original[0].repositoryPath;
                hit.traceClass = original[0].traceClass;
            }

            AddPersonFindings(plan, code, left, message);
        }

        private static void AddPersonFindings(TraceCleanupPlan plan, string code, List<TraceHit> hits, string message)
        {
            const int Limit = 10;
            int shown = Math.Min(Limit, hits.Count);
            for (int i = 0; i < shown; i++)
            {
                TraceHit hit = hits[i];
                plan.Findings.Add(MigrationFinding.Error(code, TraceCategories.Cleanup, message, hit.path, hit.line, hit.column, hit.snippet));
            }

            if (hits.Count > shown)
            {
                plan.Findings.Add(MigrationFinding.Error(code, TraceCategories.Cleanup, $"{TraceScanResult.Plural(hits.Count - shown, "more trace")} in this file.",
                    hits[0].path));
            }
        }

        private static void AddException(TraceCleanupPlan plan, TraceHit hit, string reason)
        {
            plan.DefaultExceptions.Add(new TraceAllowEntry(TraceAllowList.EscapeGlob(hit.repositoryPath), reason, 0));
        }

        private static string DescribeKinds(List<TraceHit> hits)
        {
            bool define = false;
            foreach (TraceHit hit in hits)
            {
                define |= hit.kind == TraceKinds.OdinDefine;
            }

            return define ? "; its ODIN_ branches are dead code now" : string.Empty;
        }

        private static void CollectFiles(string projectRoot, TraceDeletion deletion, List<MigrationFinding> findings)
        {
            SortedSet<string> files = new SortedSet<string>(StringComparer.Ordinal);
            string absolute = MigrationPaths.ToAbsolute(projectRoot, deletion.path);
            try
            {
                if (deletion.isFolder && Directory.Exists(absolute))
                {
                    foreach (string file in Directory.GetFiles(absolute, "*", SearchOption.AllDirectories))
                    {
                        if (MigrationPaths.TryGetProjectPath(projectRoot, file, out string projectPath))
                        {
                            files.Add(projectPath);
                        }
                    }
                }
                else if (!deletion.isFolder && File.Exists(absolute))
                {
                    files.Add(deletion.path);
                }

                if (File.Exists(absolute + ".meta"))
                {
                    files.Add(deletion.MetaPath);
                }
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                findings.Add(MigrationFinding.Error(TraceFindingCodes.ReadFailed, TraceCategories.Cleanup,
                    $"The files to delete cannot be listed: {exception.Message}", deletion.path));
            }

            deletion.files.AddRange(files);
        }

        private static void MarkHandled(TraceDeletion deletion, Dictionary<string, List<TraceHit>> files, HashSet<string> handled)
        {
            handled.Add(deletion.path);
            handled.Add(deletion.MetaPath);
            foreach (string file in deletion.files)
            {
                handled.Add(file);
            }

            if (deletion.isFolder)
            {
                foreach (string path in files.Keys)
                {
                    if (IsInside(path, deletion.path))
                    {
                        handled.Add(path);
                    }
                }
            }
        }

        private static bool IsInside(string path, string folder)
        {
            return path.Length > folder.Length && path[folder.Length] == '/' && path.StartsWith(folder, MigrationPaths.PathComparison);
        }

        private static bool IsUnityPath(string path)
        {
            return path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ||
                   (path.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase) && !OdinTraceScan.IsManifestOrLock(path));
        }

        private static void Restore(string projectRoot, List<PlannedFile> touched, bool useAssetDatabase, TraceCleanupResult result)
        {
            bool restored = true;
            foreach (PlannedFile file in touched)
            {
                if (TransferFiles.TryHash(projectRoot, file.Path, out string current, out string _) && current == file.OriginalHash)
                {
                    continue;
                }

                ReplaceOutcome outcome = TransferFiles.TryReplace(projectRoot, file.Path, null, file.OriginalBytes, file.OriginalHash, out bool _,
                    out string error);
                if (outcome != ReplaceOutcome.Replaced)
                {
                    restored = false;
                    result.Findings.Add(MigrationFinding.Error(TraceFindingCodes.WriteFailed, TraceCategories.Cleanup,
                        $"The file could not be restored after the failed write: {error}. Restore it from the backup.", file.Path));
                    continue;
                }

                result.Written.Remove(file.Path);
                if (useAssetDatabase && IsUnityPath(file.Path))
                {
                    TraceAssetDatabase.Import(file.Path);
                }
            }

            if (restored)
            {
                result.Findings.Add(MigrationFinding.Warning(TraceFindingCodes.WriteRestored, TraceCategories.Cleanup,
                    $"The clean-up stopped at a failed write; the {TraceScanResult.Plural(touched.Count, "file")} written before it were restored and " +
                    "nothing was deleted."));
            }
        }

        // Through the asset database in the editor, so it forgets the assets at once. What it refuses, everything in batch mode, and
        // what is not an asset (an orphaned .meta) is deleted from disk.
        private static void Delete(TraceCleanupPlan plan, bool useAssetDatabase, TraceCleanupResult result)
        {
            List<TraceDeletion> fromDisk = new List<TraceDeletion>();
            Dictionary<string, TraceDeletion> assets = new Dictionary<string, TraceDeletion>(MigrationPaths.PathComparer);
            foreach (TraceDeletion deletion in plan.Deletions)
            {
                string absolute = MigrationPaths.ToAbsolute(plan.ProjectRoot, deletion.path);
                bool exists = deletion.isFolder ? Directory.Exists(absolute) : File.Exists(absolute);
                if (useAssetDatabase && exists && deletion.rule != TraceRules.OrphanMeta)
                {
                    assets[deletion.path] = deletion;
                }
                else
                {
                    fromDisk.Add(deletion);
                }
            }

            if (assets.Count > 0)
            {
                foreach (string refused in TraceAssetDatabase.Delete(new List<string>(assets.Keys)))
                {
                    if (assets.TryGetValue(refused, out TraceDeletion deletion))
                    {
                        fromDisk.Add(deletion);
                    }
                }
            }

            foreach (TraceDeletion deletion in fromDisk)
            {
                DeleteFromDisk(plan.ProjectRoot, deletion, result);
            }
        }

        private static void DeleteFromDisk(string projectRoot, TraceDeletion deletion, TraceCleanupResult result)
        {
            string absolute = MigrationPaths.ToAbsolute(projectRoot, deletion.path);
            try
            {
                if (deletion.isFolder && Directory.Exists(absolute))
                {
                    Directory.Delete(absolute, true);
                }
                else if (!deletion.isFolder && File.Exists(absolute))
                {
                    File.Delete(absolute);
                }

                if (deletion.rule != TraceRules.OrphanMeta && File.Exists(absolute + ".meta"))
                {
                    File.Delete(absolute + ".meta");
                }
            }
            catch (Exception exception) when (TransferFiles.IsFileError(exception))
            {
                result.Findings.Add(MigrationFinding.Error(TraceFindingCodes.DeleteFailed, TraceCategories.Cleanup,
                    $"The {(deletion.isFolder ? "folder" : "file")} could not be deleted: {exception.Message}", deletion.path));
            }
        }

        // Every file a deletion listed must be gone from disk.
        private static void VerifyDeleted(TraceCleanupPlan plan, TraceCleanupResult result)
        {
            foreach (TraceDeletion deletion in plan.Deletions)
            {
                bool gone = true;
                foreach (string file in deletion.files)
                {
                    if (File.Exists(MigrationPaths.ToAbsolute(plan.ProjectRoot, file)))
                    {
                        gone = false;
                    }
                    else
                    {
                        result.Deleted.Add(file);
                    }
                }

                if (!gone)
                {
                    result.Findings.Add(MigrationFinding.Error(TraceFindingCodes.DeleteFailed, TraceCategories.Cleanup,
                        "Some of its files are still on disk after the deletion.", deletion.path));
                }
            }
        }
    }
}