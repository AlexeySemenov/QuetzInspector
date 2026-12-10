using System;
using System.Collections.Generic;
using System.Globalization;

namespace PD.QuetzInspector.Migration.Audit
{
    /// <summary>The kinds of files the objects level loads.</summary>
    internal static class AuditObjectKinds
    {
        public const string Prefab = "prefab";
        public const string Scene = "scene";
        public const string Asset = "asset";
    }

    /// <summary>A file the objects level loads: its project path, its AssetDatabase path and its kind.</summary>
    internal sealed class AuditObjectTarget
    {
        public AuditObjectTarget(string path, string assetDatabasePath, string kind)
        {
            Path = path;
            AssetDatabasePath = assetDatabasePath;
            Kind = kind;
        }

        public string Path { get; }

        public string AssetDatabasePath { get; }

        public string Kind { get; }
    }

    /// <summary>
    /// The files, references, types and data levels of a capture, read from disk. Nothing here touches the editor: the registered
    /// packages and the plugin script lister come in as arguments, so the text levels run the same inside and outside Unity.
    /// </summary>
    internal static class AuditTextCapture
    {
        private const int MaxRemovedRootFindings = 50;

        /// <summary>
        /// Fills the four text levels of <paramref name="snapshot"/> and lists the files the objects level would load, prefabs and
        /// assets first, then scenes. False when <paramref name="progress"/> cancelled.
        /// </summary>
        public static bool Run(string root, IReadOnlyList<string> removedRoots, IEnumerable<AuditPackageRoot> packageRoots,
            Func<AuditAssetEntry, long[]> listPluginScripts, AuditTypeResolver typeResolver, AuditSnapshot snapshot, Func<float, string, bool> progress,
            List<MigrationFinding> findings, out List<AuditObjectTarget> targets)
        {
            targets = new List<AuditObjectTarget>();
            snapshot.removedRoots = AuditProjectFiles.NormalizeRoots(removedRoots);
            if (!Report(progress, 0f, "Listing files"))
            {
                return false;
            }

            AuditFileList list = AuditProjectFiles.List(root, AuditFindingCodes.ReadFailed, findings);
            if (!Report(progress, 0.02f, $"Reading {list.Metas.Count.ToString(CultureInfo.InvariantCulture)} .meta files"))
            {
                return false;
            }

            AuditAssetIndex index = AuditAssetIndex.Build(root, list, removedRoots, true, AuditFindingCodes.ReadFailed, findings);
            if (!Report(progress, 0.08f, "Reading the .meta files of the packages"))
            {
                return false;
            }

            index.AddPackages(packageRoots, AuditFindingCodes.ReadFailed, findings);
            FillFiles(snapshot.files, index);
            List<AuditFile> candidates = new List<AuditFile>(list.Files.Count);
            foreach (AuditFile file in list.Files)
            {
                if (!AuditProjectFiles.IsUnderAny(file.Path, removedRoots))
                {
                    candidates.Add(file);
                }
            }

            YamlFileResult[] scanned = YamlScanRunner.Run(root, candidates, true, Slice(progress, 0.12f, 0.9f, "Scanning YAML"));
            if (scanned == null)
            {
                return false;
            }

            List<YamlFileResult> yaml = new List<YamlFileResult>();
            List<AuditObjectTarget> scenes = new List<AuditObjectTarget>();
            foreach (YamlFileResult result in scanned)
            {
                if (result.Error != null)
                {
                    findings.Add(MigrationFinding.Error(AuditFindingCodes.ReadFailed, AuditCategories.References,
                        $"The file cannot be read, so the snapshot misses it: {result.Error}", result.Path));
                    continue;
                }

                if (result.IsYaml)
                {
                    if (index.TryGetByPath(result.Path, out AuditAssetEntry entry))
                    {
                        entry.YamlIndex = yaml.Count;
                    }

                    yaml.Add(result);
                }

                AddObjectTarget(result, list, targets, scenes);
            }

            targets.AddRange(scenes);
            if (!Report(progress, 0.92f, "Resolving references"))
            {
                return false;
            }

            int sourceCount = yaml.Count;
            using (AuditReferenceResolver resolver = new AuditReferenceResolver(index, yaml, listPluginScripts))
            {
                resolver.Resolve(sourceCount, snapshot.references);
            }

            ReportRemovedRootReferences(snapshot.references, findings);
            FillTypes(snapshot.types, yaml, sourceCount, typeResolver);
            FillData(snapshot.data, yaml, sourceCount);
            return Report(progress, 1f, "Text levels done");
        }

        /// <summary>A callback that reports its own 0..1 as the slice [from, to] of <paramref name="progress"/>; null when that is null.</summary>
        public static Func<float, string, bool> Slice(Func<float, string, bool> progress, float from, float to, string label)
        {
            if (progress == null)
            {
                return null;
            }

            return (fraction, info) =>
                progress(from + ((to - from) * Math.Max(0f, Math.Min(1f, fraction))), string.IsNullOrEmpty(info) ? label : label + ": " + info);
        }

        /// <summary>Merges the type names of the first <paramref name="count"/> files; resolves them when a resolver is given.</summary>
        public static void FillTypes(AuditTypesSection section, List<YamlFileResult> files, int count, AuditTypeResolver resolver)
        {
            Dictionary<(string, string), AuditTypeName> merged = new Dictionary<(string, string), AuditTypeName>();
            for (int i = 0; i < count; i++)
            {
                YamlFileResult file = files[i];
                foreach (YamlTypeOccurrence occurrence in file.Types)
                {
                    if (merged.TryGetValue((occurrence.Kind, occurrence.Name), out AuditTypeName name))
                    {
                        name.count += occurrence.Count;
                        continue;
                    }

                    name = new AuditTypeName
                    {
                        kind = occurrence.Kind,
                        name = occurrence.Name,
                        count = occurrence.Count,
                        firstPath = file.Path,
                        firstLine = occurrence.Line
                    };
                    merged.Add((occurrence.Kind, occurrence.Name), name);
                    section.names.Add(name);
                }
            }

            foreach (AuditTypeName name in section.names)
            {
                name.sirenix = AuditTypeResolver.NamesSirenix(name.name);
                name.resolved = resolver != null && resolver.Resolve(name.kind, name.name);
                if (!name.resolved)
                {
                    section.unresolved++;
                }

                switch (name.kind)
                {
                    case AuditTypeKinds.ManagedReference:
                        section.managedReferences += name.count;
                        break;
                    case AuditTypeKinds.TypeReference:
                        section.typeReferences += name.count;
                        break;
                    case AuditTypeKinds.ClassIdentifier:
                        section.classIdentifiers += name.count;
                        break;
                }
            }

            section.names.Sort((a, b) =>
            {
                int byKind = string.CompareOrdinal(a.kind, b.kind);
                return byKind != 0 ? byKind : string.CompareOrdinal(a.name, b.name);
            });
        }

        private static bool Report(Func<float, string, bool> progress, float fraction, string info)
        {
            return progress == null || progress(fraction, info);
        }

        private static void AddObjectTarget(YamlFileResult result, AuditFileList list, List<AuditObjectTarget> targets, List<AuditObjectTarget> scenes)
        {
            string path = result.Path;
            if (path.StartsWith(AuditProjectFiles.SettingsRoot + "/", StringComparison.Ordinal))
            {
                return;
            }

            if (path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
            {
                // A vendor's demo scene is checked by the text levels only: loading one can stall the editor (a lighting backend
                // switch was seen to), and the migration never touches third-party folders.
                if (!MigrationPaths.IsThirdParty(path))
                {
                    scenes.Add(new AuditObjectTarget(path, list.AssetDatabasePath(path), AuditObjectKinds.Scene));
                }
            }
            else if (path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            {
                targets.Add(new AuditObjectTarget(path, list.AssetDatabasePath(path), AuditObjectKinds.Prefab));
            }
            else if (result.IsYaml && result.HasMonoBehaviour)
            {
                targets.Add(new AuditObjectTarget(path, list.AssetDatabasePath(path), AuditObjectKinds.Asset));
            }
        }

        private static void ReportRemovedRootReferences(AuditReferencesSection section, List<MigrationFinding> findings)
        {
            int reported = 0;
            foreach (AuditRemovedRootReference reference in section.removedRootReferences)
            {
                if (reported++ == MaxRemovedRootFindings)
                {
                    break;
                }

                findings.Add(MigrationFinding.Error(AuditFindingCodes.ReferenceIntoRemovedRoot, AuditCategories.References,
                    string.Format(CultureInfo.InvariantCulture, "References {0} (guid {1}, fileID {2}, {3}x), which the migration deletes; the reference would break.",
                        reference.target, reference.guid, reference.fileID, reference.count), reference.source, reference.line));
            }

            if (section.removedRootReferences.Count > MaxRemovedRootFindings || section.intoRemovedRoots > CountOccurrences(section.removedRootReferences))
            {
                findings.Add(MigrationFinding.Error(AuditFindingCodes.ReferenceIntoRemovedRoot, AuditCategories.References,
                    string.Format(CultureInfo.InvariantCulture, "{0} references in all point into the removed roots; the findings list the first {1} distinct ones.",
                        section.intoRemovedRoots, Math.Min(MaxRemovedRootFindings, section.removedRootReferences.Count))));
            }
        }

        private static int CountOccurrences(List<AuditRemovedRootReference> references)
        {
            int count = 0;
            foreach (AuditRemovedRootReference reference in references)
            {
                count += reference.count;
            }

            return count;
        }

        private static void FillFiles(AuditFilesSection section, AuditAssetIndex index)
        {
            foreach (AuditAssetEntry entry in index.ProjectEntries)
            {
                section.metas.Add(new AuditMetaFile
                {
                    path = entry.Path + AuditProjectFiles.MetaExtension,
                    guid = entry.Guid.IsZero ? string.Empty : entry.Guid.ToString(),
                    hash = entry.MetaHash
                });
            }

            section.count = section.metas.Count;
            section.packageMetas = index.PackageMetas;
        }

        private static void FillData(AuditDataSection section, List<YamlFileResult> files, int count)
        {
            for (int i = 0; i < count; i++)
            {
                YamlFileResult file = files[i];
                AuditDataFile data = new AuditDataFile { path = file.Path, hash = file.Hash, length = file.Length };
                if (file.Path.StartsWith(AuditProjectFiles.SettingsRoot + "/", StringComparison.Ordinal))
                {
                    section.settings.Add(data);
                    continue;
                }

                section.files.Add(data);
                section.bytes += file.Length;
            }

            section.count = section.files.Count;
        }
    }
}