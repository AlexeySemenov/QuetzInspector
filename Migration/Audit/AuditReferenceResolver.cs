using System;
using System.Collections.Generic;

namespace PD.QuetzInspector.Migration.Audit
{
    /// <summary>
    /// Resolves the references a scan collected. A guid must belong to a .meta of the index; a fileID is checked where that is cheap:
    /// a .cs must be 11500000, a .dll one of its MonoScripts (when the caller can list them), a text YAML prefab or native asset one
    /// of its objects, including the objects its nested prefabs contribute, whose fileIDs Unity derives as
    /// (PrefabInstance fileID XOR source fileID) with the sign bit cleared. A prefab that nests a model or anything else whose objects
    /// are not text YAML cannot be checked completely, so a fileID missing from it counts as checked by guid only.
    /// </summary>
    internal sealed class AuditReferenceResolver : IDisposable
    {
        public const long ScriptFileId = 11500000L;
        public const long PrefabAssetFileId = 100100000L;
        public const long SceneAssetFileId = 102900000L;

        private const int MaxRemovedRootRecords = 1000;

        private readonly AuditAssetIndex index;
        private readonly List<YamlFileResult> files;
        private readonly Func<AuditAssetEntry, long[]> listPluginScripts;
        private readonly Dictionary<int, ObjectIds> validIds = new Dictionary<int, ObjectIds>();
        private readonly HashSet<int> expanding = new HashSet<int>();
        private readonly Dictionary<AssetGuid, long[]> pluginIds = new Dictionary<AssetGuid, long[]>();
        private YamlScanner lazyScanner;

        /// <param name="files">The YAML results of the scan; each entry of the index points into it through YamlIndex.</param>
        /// <param name="listPluginScripts">The fileIDs of a .dll's MonoScripts, or null to check plugins by guid only.</param>
        public AuditReferenceResolver(AuditAssetIndex index, List<YamlFileResult> files, Func<AuditAssetEntry, long[]> listPluginScripts)
        {
            this.index = index;
            this.files = files;
            this.listPluginScripts = listPluginScripts;
        }

        public static string ContextName(YamlReferenceContext context)
        {
            switch (context)
            {
                case YamlReferenceContext.ListItem:
                    return "list";
                case YamlReferenceContext.Script:
                    return "m_Script";
                case YamlReferenceContext.SourcePrefab:
                    return "m_SourcePrefab";
                case YamlReferenceContext.CorrespondingSource:
                    return "m_CorrespondingSourceObject";
                case YamlReferenceContext.ModificationTarget:
                    return "target";
                case YamlReferenceContext.ModificationValue:
                    return "objectReference";
                case YamlReferenceContext.AddedTarget:
                    return "targetCorrespondingSourceObject";
                default:
                    return "field";
            }
        }

        /// <summary>Fills the section from the first <paramref name="sourceCount"/> results, the files scanned as sources.</summary>
        public void Resolve(int sourceCount, AuditReferencesSection section)
        {
            for (int i = 0; i < sourceCount; i++)
            {
                YamlFileResult file = files[i];
                section.yamlFiles++;
                section.yamlBytes += file.Length;
                section.references += file.References;
                section.localReferences += file.LocalReferences;
                section.crossReferences += file.CrossReferenceCount;
                section.builtinReferences += file.BuiltinReferences;
                section.truncatedLines += file.TruncatedLines;
                foreach (YamlCrossReference reference in file.CrossReferences)
                {
                    Check(file, reference, section);
                }

                foreach (YamlLocalMiss miss in file.LocalMisses)
                {
                    if (IsNestedObject(i, miss.FileId) == false)
                    {
                        section.unresolved.Add(new AuditUnresolvedReference
                        {
                            source = file.Path,
                            line = miss.Line,
                            fileID = miss.FileId,
                            reason = AuditReasons.MissingLocal,
                            context = "field",
                            count = miss.Count
                        });
                    }
                }
            }

            section.unresolved.Sort(CompareUnresolved);
            section.removedRootReferences.Sort((a, b) =>
            {
                int bySource = string.CompareOrdinal(a.source, b.source);
                return bySource != 0 ? bySource : a.line.CompareTo(b.line);
            });
        }

        public void Dispose()
        {
            lazyScanner?.Dispose();
            lazyScanner = null;
        }

        private static int CompareUnresolved(AuditUnresolvedReference a, AuditUnresolvedReference b)
        {
            int result = string.CompareOrdinal(a.source, b.source);
            if (result == 0)
            {
                result = string.CompareOrdinal(a.guid, b.guid);
            }

            if (result == 0)
            {
                result = a.fileID.CompareTo(b.fileID);
            }

            return result != 0 ? result : string.CompareOrdinal(a.reason, b.reason);
        }

        private void Check(YamlFileResult file, YamlCrossReference reference, AuditReferencesSection section)
        {
            if (!index.TryGet(reference.Guid, out AuditAssetEntry entry))
            {
                AddUnresolved(file, reference, AuditReasons.MissingGuid, section);
                return;
            }

            if (entry.UnderRemovedRoot)
            {
                section.intoRemovedRoots += reference.Count;
                if (section.removedRootReferences.Count < MaxRemovedRootRecords)
                {
                    section.removedRootReferences.Add(new AuditRemovedRootReference
                    {
                        source = file.Path,
                        line = reference.Line,
                        guid = reference.Guid.ToString(),
                        fileID = reference.FileId,
                        target = entry.Path,
                        count = reference.Count
                    });
                }

                return;
            }

            bool? found = Contains(entry, reference.FileId);
            if (!found.HasValue)
            {
                section.guidOnly += reference.Count;
            }
            else if (found.Value)
            {
                section.fileIdChecked += reference.Count;
            }
            else
            {
                AddUnresolved(file, reference, AuditReasons.MissingObject, section);
            }
        }

        // Whether the target has an object with the fileID; null when that cannot be decided from its guid alone.
        private bool? Contains(AuditAssetEntry entry, long fileId)
        {
            switch (entry.Kind)
            {
                case AuditTargetKind.Script:
                    return fileId == ScriptFileId;
                case AuditTargetKind.Plugin:
                    long[] scripts = PluginScripts(entry);
                    return scripts == null ? (bool?)null : Array.BinarySearch(scripts, fileId) >= 0;
                case AuditTargetKind.Prefab:
                case AuditTargetKind.Native:
                    if (entry.Kind == AuditTargetKind.Prefab && fileId == PrefabAssetFileId)
                    {
                        return true;
                    }

                    ObjectIds ids = ValidIds(entry);
                    if (ids == null)
                    {
                        return null;
                    }

                    return Array.BinarySearch(ids.Ids, fileId) >= 0 ? true : ids.Complete ? false : (bool?)null;
                case AuditTargetKind.Scene:
                    return fileId == SceneAssetFileId ? true : (bool?)null;
                default:
                    return null;
            }
        }

        private void AddUnresolved(YamlFileResult file, YamlCrossReference reference, string reason, AuditReferencesSection section)
        {
            section.unresolved.Add(new AuditUnresolvedReference
            {
                source = file.Path,
                line = reference.Line,
                guid = reference.Guid.ToString(),
                fileID = reference.FileId,
                reason = reason,
                context = ContextName(reference.Context),
                count = reference.Count
            });
        }

        private long[] PluginScripts(AuditAssetEntry entry)
        {
            if (listPluginScripts == null)
            {
                return null;
            }

            if (!pluginIds.TryGetValue(entry.Guid, out long[] ids))
            {
                ids = listPluginScripts(entry);
                if (ids != null)
                {
                    Array.Sort(ids);
                }

                pluginIds.Add(entry.Guid, ids);
            }

            return ids;
        }

        // The objects of a text YAML prefab or native asset, nested prefab objects included; null when the target is not text YAML.
        private ObjectIds ValidIds(AuditAssetEntry entry)
        {
            int fileIndex = YamlIndexOf(entry);
            return fileIndex < 0 ? null : ValidIds(fileIndex);
        }

        private ObjectIds ValidIds(int fileIndex)
        {
            if (validIds.TryGetValue(fileIndex, out ObjectIds cached))
            {
                return cached;
            }

            YamlFileResult file = files[fileIndex];
            if (file.Anchors == null)
            {
                return null;
            }

            if (file.Instances.Length == 0)
            {
                cached = new ObjectIds(file.Anchors, true);
                validIds.Add(fileIndex, cached);
                return cached;
            }

            if (!expanding.Add(fileIndex))
            {
                return new ObjectIds(file.Anchors, false);
            }

            bool complete = true;
            List<long> all = new List<long>(file.Anchors);
            foreach (YamlPrefabInstance instance in file.Instances)
            {
                ObjectIds source = SourceIds(instance);
                if (source == null)
                {
                    complete = false;
                    continue;
                }

                complete &= source.Complete;
                foreach (long id in source.Ids)
                {
                    all.Add((instance.Anchor ^ id) & long.MaxValue);
                }
            }

            expanding.Remove(fileIndex);
            all.Sort();
            int unique = 0;
            for (int i = 0; i < all.Count; i++)
            {
                if (unique == 0 || all[unique - 1] != all[i])
                {
                    all[unique++] = all[i];
                }
            }

            long[] ids = new long[unique];
            all.CopyTo(0, ids, 0, unique);
            cached = new ObjectIds(ids, complete);
            validIds.Add(fileIndex, cached);
            return cached;
        }

        // The objects of the prefab an instance instantiates; null when it is missing, a model or otherwise not a text YAML prefab.
        private ObjectIds SourceIds(YamlPrefabInstance instance)
        {
            return index.TryGet(instance.Source, out AuditAssetEntry source) && source.Kind == AuditTargetKind.Prefab ? ValidIds(source) : null;
        }

        // Whether a local fileID that is no anchor names an object one of the file's nested prefabs contributes; null when a nested
        // prefab cannot be checked.
        private bool? IsNestedObject(int fileIndex, long fileId)
        {
            if (fileId < 0L)
            {
                return false;
            }

            bool complete = true;
            foreach (YamlPrefabInstance instance in files[fileIndex].Instances)
            {
                ObjectIds source = SourceIds(instance);
                if (source == null)
                {
                    complete = false;
                    continue;
                }

                complete &= source.Complete;
                long candidate = (instance.Anchor ^ fileId) & long.MaxValue;
                if (Array.BinarySearch(source.Ids, candidate) >= 0 || Array.BinarySearch(source.Ids, candidate | long.MinValue) >= 0)
                {
                    return true;
                }
            }

            return complete ? false : (bool?)null;
        }

        // The result index of a text YAML target. A package file outside the project is scanned the first time it is a target.
        private int YamlIndexOf(AuditAssetEntry entry)
        {
            if (entry.YamlIndex >= 0 || entry.InProject || entry.YamlIndex < -1)
            {
                return entry.YamlIndex >= 0 ? entry.YamlIndex : -1;
            }

            lazyScanner ??= new YamlScanner(false);
            YamlFileResult result = lazyScanner.Scan(entry.AbsolutePath, entry.Path, true);
            if (!result.IsYaml || result.Error != null)
            {
                entry.YamlIndex = -2;
                return -1;
            }

            files.Add(result);
            entry.YamlIndex = files.Count - 1;
            return entry.YamlIndex;
        }

        // The sorted fileIDs of one file; Complete is false when a nested prefab's objects could not be listed.
        private sealed class ObjectIds
        {
            public ObjectIds(long[] ids, bool complete)
            {
                Ids = ids;
                Complete = complete;
            }

            public long[] Ids { get; }

            public bool Complete { get; }
        }
    }
}