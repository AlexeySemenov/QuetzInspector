using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using PD.QuetzInspector.Migration.Analysis;

namespace PD.QuetzInspector.Migration.Audit
{
    /// <summary>
    /// Compares the snapshot taken before the migration with the one taken after it. Every level must be equal, apart from paths
    /// under the removed roots, which may vanish, and the ProjectSettings/ files, whose changes are listed as notes.
    /// </summary>
    internal static class AuditCompare
    {
        private const int MaxListedLocations = 10;

        /// <param name="expectedDataChanges">Project paths of YAML assets allowed to change, such as a documented repair; listed as notes.</param>
        public static AuditComparison Compare(AuditSnapshot before, AuditSnapshot after, ICollection<string> expectedDataChanges = null)
        {
            AuditComparison comparison = new AuditComparison();
            AuditLevelResult files = comparison.AddLevel(AuditLevels.Files, ".meta files");
            AuditLevelResult references = comparison.AddLevel(AuditLevels.References, "unresolved references");
            AuditLevelResult objects = comparison.AddLevel(AuditLevels.Objects, "files loaded");
            AuditLevelResult types = comparison.AddLevel(AuditLevels.Types, "type names");
            AuditLevelResult data = comparison.AddLevel(AuditLevels.Data, "YAML assets");
            AuditLevelResult code = comparison.AddLevel(AuditLevels.Code, "attribute applications");
            if (before == null || after == null)
            {
                foreach (AuditLevelResult level in comparison.levels)
                {
                    level.compared = false;
                }

                comparison.Add(null, AuditFindingCodes.SnapshotMissing, true, string.Empty, 0,
                    $"The {(before == null ? "before" : "after")} snapshot is missing, so nothing was compared.");
                return comparison;
            }

            before.Repair();
            after.Repair();
            comparison.beforeGeneratedUtc = before.generatedUtc;
            comparison.afterGeneratedUtc = after.generatedUtc;
            List<string> removed = AuditProjectFiles.NormalizeRoots(Concat(before.removedRoots, after.removedRoots));
            if (!SameRoots(before.removedRoots, after.removedRoots))
            {
                comparison.Add(null, AuditFindingCodes.OptionsDiffer, false, string.Empty, 0,
                    $"The snapshots name different removed roots (before: {Join(before.removedRoots)}; after: {Join(after.removedRoots)}); their union is used.");
            }

            CompareFiles(before, after, removed, files, comparison);
            CompareReferences(before, after, removed, references, comparison);
            CompareObjects(before, after, removed, objects, comparison);
            CompareTypes(before, after, types, comparison);
            CompareData(before, after, expectedDataChanges, data, comparison);
            CompareCode(before, after, code, comparison);
            comparison.SortByLevel();
            return comparison;
        }

        private static void CompareFiles(AuditSnapshot before, AuditSnapshot after, List<string> removed, AuditLevelResult level, AuditComparison comparison)
        {
            level.before = before.files.metas.Count;
            level.after = after.files.metas.Count;
            Dictionary<string, AuditMetaFile> remaining = new Dictionary<string, AuditMetaFile>(MigrationPaths.PathComparer);
            foreach (AuditMetaFile meta in after.files.metas)
            {
                remaining[meta.path] = meta;
            }

            foreach (AuditMetaFile meta in before.files.metas)
            {
                bool vanishes = IsUnderRemovedRoot(AssetPathOf(meta.path), removed);
                if (!remaining.TryGetValue(meta.path, out AuditMetaFile now))
                {
                    if (!vanishes)
                    {
                        comparison.Add(AuditLevels.Files, AuditFindingCodes.MetaMissing, true, meta.path, 0,
                            $"The .meta (guid {Dash(meta.guid)}) is gone; every reference to its asset is lost.");
                    }

                    continue;
                }

                remaining.Remove(meta.path);
                if (vanishes || string.Equals(meta.hash, now.hash, StringComparison.Ordinal))
                {
                    continue;
                }

                string guid = string.Equals(meta.guid, now.guid, StringComparison.Ordinal)
                    ? $"guid {Dash(meta.guid)} kept"
                    : $"guid changed from {Dash(meta.guid)} to {Dash(now.guid)}, so every reference to the asset is lost";
                comparison.Add(AuditLevels.Files, AuditFindingCodes.MetaChanged, true, meta.path, 0,
                    $"The .meta changed ({guid}); the migration never writes a .meta.");
            }

            foreach (AuditMetaFile meta in SortedValues(remaining))
            {
                if (!IsUnderRemovedRoot(AssetPathOf(meta.path), removed))
                {
                    comparison.Add(AuditLevels.Files, AuditFindingCodes.MetaAdded, true, meta.path, 0,
                        $"A .meta appeared (guid {Dash(meta.guid)}); the migration never creates an asset.");
                }
            }
        }

        private static void CompareReferences(AuditSnapshot before, AuditSnapshot after, List<string> removed, AuditLevelResult level,
            AuditComparison comparison)
        {
            level.before = before.references.unresolved.Count;
            level.after = after.references.unresolved.Count;
            ReportRemovedRootReferences(before, "before", level, comparison);
            ReportRemovedRootReferences(after, "after", level, comparison);

            HashSet<string> removedGuids = new HashSet<string>(StringComparer.Ordinal);
            foreach (AuditMetaFile meta in before.files.metas)
            {
                if (meta.guid.Length > 0 && IsUnderRemovedRoot(AssetPathOf(meta.path), removed))
                {
                    removedGuids.Add(meta.guid);
                }
            }

            Dictionary<string, AuditUnresolvedReference> remaining = new Dictionary<string, AuditUnresolvedReference>(MigrationPaths.PathComparer);
            foreach (AuditUnresolvedReference reference in before.references.unresolved)
            {
                remaining[KeyOf(reference)] = reference;
            }

            foreach (AuditUnresolvedReference reference in after.references.unresolved)
            {
                string key = KeyOf(reference);
                if (remaining.TryGetValue(key, out AuditUnresolvedReference was))
                {
                    remaining.Remove(key);
                    if (was.count != reference.count)
                    {
                        comparison.Add(AuditLevels.References, AuditFindingCodes.ReferenceNoLongerResolves, true, reference.source, reference.line,
                            string.Format(CultureInfo.InvariantCulture, "{0} occurs {1} time(s) instead of {2}.", Describe(reference), reference.count, was.count));
                    }

                    continue;
                }

                if (removedGuids.Contains(reference.guid))
                {
                    comparison.Add(AuditLevels.References, AuditFindingCodes.ReferenceIntoRemovedRootAfter, true, reference.source, reference.line,
                        $"{Describe(reference)} pointed into a removed root and is broken now.");
                }
                else
                {
                    comparison.Add(AuditLevels.References, AuditFindingCodes.ReferenceNoLongerResolves, true, reference.source, reference.line,
                        $"{Describe(reference)} resolved before and does not resolve now.");
                }
            }

            foreach (AuditUnresolvedReference reference in SortedValues(remaining))
            {
                comparison.Add(AuditLevels.References, AuditFindingCodes.ReferenceNowResolves, true, reference.source, reference.line,
                    $"{Describe(reference)} did not resolve before and resolves now; something besides the migration changed the project.");
            }
        }

        private static void ReportRemovedRootReferences(AuditSnapshot snapshot, string side, AuditLevelResult level, AuditComparison comparison)
        {
            foreach (AuditRemovedRootReference reference in snapshot.references.removedRootReferences)
            {
                comparison.Add(AuditLevels.References, AuditFindingCodes.ReferenceIntoRemovedRootCaptured, true, reference.source, reference.line,
                    string.Format(CultureInfo.InvariantCulture, "The {0} snapshot has a reference to {1} (guid {2}, fileID {3}) inside a removed root.", side,
                        reference.target, reference.guid, reference.fileID));
            }

            int unlisted = snapshot.references.intoRemovedRoots - CountOccurrences(snapshot.references.removedRootReferences);
            if (unlisted > 0)
            {
                comparison.Add(AuditLevels.References, AuditFindingCodes.ReferenceIntoRemovedRootCaptured, true, string.Empty, 0,
                    string.Format(CultureInfo.InvariantCulture, "The {0} snapshot has {1} more reference(s) into removed roots that it did not list.", side, unlisted));
            }
        }

        private static void CompareObjects(AuditSnapshot before, AuditSnapshot after, List<string> removed, AuditLevelResult level, AuditComparison comparison)
        {
            AuditObjectsSection was = before.objects;
            AuditObjectsSection now = after.objects;
            level.before = was.files.Count;
            level.after = now.files.Count;
            if (!was.captured && !now.captured)
            {
                level.compared = false;
                comparison.Add(AuditLevels.Objects, AuditFindingCodes.ObjectLevelSkipped, false, string.Empty, 0,
                    "Neither snapshot loaded objects, so missing scripts and references as Unity reports them were not compared.");
                return;
            }

            if (was.captured != now.captured || was.scenesIncluded != now.scenesIncluded)
            {
                level.compared = false;
                comparison.Add(AuditLevels.Objects, AuditFindingCodes.ObjectLevelMismatch, true, string.Empty, 0,
                    $"The snapshots loaded objects differently (before: {DescribeObjects(was)}; after: {DescribeObjects(now)}). Capture both with the same options.");
                return;
            }

            Dictionary<string, AuditObjectFile> remaining = new Dictionary<string, AuditObjectFile>(MigrationPaths.PathComparer);
            foreach (AuditObjectFile file in now.files)
            {
                remaining[file.path] = file;
            }

            foreach (AuditObjectFile file in was.files)
            {
                if (!remaining.TryGetValue(file.path, out AuditObjectFile current))
                {
                    if (!IsUnderRemovedRoot(file.path, removed))
                    {
                        comparison.Add(AuditLevels.Objects, AuditFindingCodes.ObjectFileMissing, true, file.path, 0, $"The {file.kind} was loaded before and not after.");
                    }

                    continue;
                }

                remaining.Remove(file.path);
                string changes = DescribeCounterChanges(file, current);
                if (changes.Length > 0)
                {
                    string details = current.details.Count > 0 ? " Now: " + string.Join("; ", current.details.GetRange(0, Math.Min(3, current.details.Count))) + "." : string.Empty;
                    comparison.Add(AuditLevels.Objects, AuditFindingCodes.ObjectCountersChanged, true, file.path, 0, $"Unity reports a different {file.kind}: {changes}.{details}");
                }
            }

            foreach (AuditObjectFile file in SortedValues(remaining))
            {
                if (!IsUnderRemovedRoot(file.path, removed))
                {
                    comparison.Add(AuditLevels.Objects, AuditFindingCodes.ObjectFileAdded, true, file.path, 0, $"The {file.kind} was loaded after and not before.");
                }
            }
        }

        private static void CompareTypes(AuditSnapshot before, AuditSnapshot after, AuditLevelResult level, AuditComparison comparison)
        {
            level.before = before.types.names.Count;
            level.after = after.types.names.Count;
            ReportSirenixTypes(before, after, comparison);
            Dictionary<string, AuditTypeName> remaining = new Dictionary<string, AuditTypeName>(StringComparer.Ordinal);
            foreach (AuditTypeName name in after.types.names)
            {
                remaining[name.kind + "\n" + name.name] = name;
            }

            foreach (AuditTypeName name in before.types.names)
            {
                string key = name.kind + "\n" + name.name;
                if (!remaining.TryGetValue(key, out AuditTypeName now))
                {
                    comparison.Add(AuditLevels.Types, AuditFindingCodes.TypeNameMissing, true, name.firstPath, name.firstLine,
                        $"The {name.kind} {name.name} is no longer in the YAML.");
                    continue;
                }

                remaining.Remove(key);
                if (name.resolved != now.resolved)
                {
                    comparison.Add(AuditLevels.Types, AuditFindingCodes.TypeResolutionChanged, true, now.firstPath, now.firstLine,
                        name.resolved
                            ? $"The {name.kind} {name.name} resolved before and does not resolve now; {now.count} value(s) lose their type."
                            : $"The {name.kind} {name.name} did not resolve before and resolves now.");
                }
            }

            foreach (AuditTypeName name in SortedValues(remaining))
            {
                comparison.Add(AuditLevels.Types, AuditFindingCodes.TypeNameAdded, true, name.firstPath, name.firstLine, $"The {name.kind} {name.name} is new in the YAML.");
            }
        }

        // One difference per type name that names Sirenix, saying which snapshots hold it.
        private static void ReportSirenixTypes(AuditSnapshot before, AuditSnapshot after, AuditComparison comparison)
        {
            HashSet<string> inAfter = new HashSet<string>(StringComparer.Ordinal);
            foreach (AuditTypeName name in after.types.names)
            {
                if (name.sirenix)
                {
                    inAfter.Add(name.kind + "\n" + name.name);
                }
            }

            foreach (AuditTypeName name in before.types.names)
            {
                if (name.sirenix)
                {
                    bool kept = inAfter.Remove(name.kind + "\n" + name.name);
                    comparison.Add(AuditLevels.Types, AuditFindingCodes.TypeNameSirenix, true, name.firstPath, name.firstLine,
                        $"The {name.kind} {name.name} names Sirenix ({name.count} value(s), {(kept ? "before and after" : "before")}); it cannot resolve once Odin is removed.");
                }
            }

            foreach (AuditTypeName name in after.types.names)
            {
                if (name.sirenix && inAfter.Contains(name.kind + "\n" + name.name))
                {
                    comparison.Add(AuditLevels.Types, AuditFindingCodes.TypeNameSirenix, true, name.firstPath, name.firstLine,
                        $"The {name.kind} {name.name} names Sirenix ({name.count} value(s), after only); it cannot resolve once Odin is removed.");
                }
            }
        }

        private static void CompareData(AuditSnapshot before, AuditSnapshot after, ICollection<string> expected, AuditLevelResult level, AuditComparison comparison)
        {
            level.before = before.data.files.Count;
            level.after = after.data.files.Count;
            HashSet<string> allowed = new HashSet<string>(MigrationPaths.PathComparer);
            if (expected != null)
            {
                foreach (string path in expected)
                {
                    allowed.Add(MigrationPaths.Normalize(path));
                }
            }

            CompareHashes(before.data.files, after.data.files, allowed, false, comparison);
            CompareHashes(before.data.settings, after.data.settings, allowed, true, comparison);
        }

        private static void CompareHashes(List<AuditDataFile> before, List<AuditDataFile> after, HashSet<string> allowed, bool settings, AuditComparison comparison)
        {
            Dictionary<string, AuditDataFile> remaining = new Dictionary<string, AuditDataFile>(MigrationPaths.PathComparer);
            foreach (AuditDataFile file in after)
            {
                remaining[file.path] = file;
            }

            foreach (AuditDataFile file in before)
            {
                if (!remaining.TryGetValue(file.path, out AuditDataFile now))
                {
                    AddDataDifference(settings, AuditFindingCodes.DataMissing, file.path, "The YAML file is gone.", comparison);
                    continue;
                }

                remaining.Remove(file.path);
                if (string.Equals(file.hash, now.hash, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!settings && allowed.Contains(file.path))
                {
                    comparison.Add(AuditLevels.Data, AuditFindingCodes.DataExpectedChange, false, file.path, 0, "The YAML file changed, as expected.");
                    continue;
                }

                AddDataDifference(settings, AuditFindingCodes.DataChanged, file.path,
                    string.Format(CultureInfo.InvariantCulture, "The YAML file changed ({0} to {1} bytes); the migration never writes an asset.", file.length, now.length),
                    comparison);
            }

            foreach (AuditDataFile file in SortedValues(remaining))
            {
                AddDataDifference(settings, AuditFindingCodes.DataAdded, file.path, "A YAML file appeared.", comparison);
            }
        }

        // A settings file changes on purpose when the defines are removed, and Unity rewrites some on its own: a note, not an error.
        private static void AddDataDifference(bool settings, string code, string path, string message, AuditComparison comparison)
        {
            if (settings)
            {
                comparison.Add(AuditLevels.Data, AuditFindingCodes.SettingsChanged, false, path, 0, message.Replace("; the migration never writes an asset", string.Empty));
                return;
            }

            comparison.Add(AuditLevels.Data, code, true, path, 0, message);
        }

        private static void CompareCode(AuditSnapshot before, AuditSnapshot after, AuditLevelResult level, AuditComparison comparison)
        {
            level.before = TotalApplications(before.code.attributes);
            level.after = TotalApplications(after.code.attributes);
            if (!before.code.captured || !after.code.captured)
            {
                level.compared = false;
                string missing = !before.code.captured && !after.code.captured ? "either snapshot" : before.code.captured ? "the after snapshot" : "the before snapshot";
                comparison.Add(AuditLevels.Code, AuditFindingCodes.CodeNotCaptured, true, string.Empty, 0, $"The code level was not filled in {missing}.");
                return;
            }

            SortedDictionary<string, int[]> counts = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
            foreach (AttributeApplicationCount count in before.code.attributes)
            {
                int[] values = CountsOf(counts, count.name);
                values[0] += count.odin;
                values[1] += count.quetz;
            }

            foreach (AttributeApplicationCount count in after.code.attributes)
            {
                int[] values = CountsOf(counts, count.name);
                values[2] += count.odin;
                values[3] += count.quetz;
            }

            foreach (KeyValuePair<string, int[]> pair in counts)
            {
                int[] values = pair.Value;
                if (values[0] + values[1] != values[2] + values[3])
                {
                    comparison.Add(AuditLevels.Code, AuditFindingCodes.CodeCountChanged, true, string.Empty, 0,
                        string.Format(CultureInfo.InvariantCulture, "[{0}] is applied {1} time(s) after (Odin {2}, Quetz {3}) instead of {4} before (Odin {5}, Quetz {6}).",
                            pair.Key, values[2] + values[3], values[2], values[3], values[0] + values[1], values[0], values[1]));
                }

                if (values[2] > 0)
                {
                    comparison.Add(AuditLevels.Code, AuditFindingCodes.CodeOdinLeft, true, string.Empty, 0,
                        string.Format(CultureInfo.InvariantCulture, "[{0}] is still applied as Odin's attribute {1} time(s).", pair.Key, values[2]));
                }
            }

            if (after.code.sirenixMentions > 0)
            {
                comparison.Add(AuditLevels.Code, AuditFindingCodes.CodeSirenixMentions, true, string.Empty, 0,
                    string.Format(CultureInfo.InvariantCulture, "Project code still mentions Sirenix {0} time(s){1}.", after.code.sirenixMentions,
                        Locations(after.code.sirenixMentionLocations)));
            }

            if (after.code.compileErrors > 0)
            {
                comparison.Add(AuditLevels.Code, AuditFindingCodes.CodeCompileErrors, true, string.Empty, 0,
                    string.Format(CultureInfo.InvariantCulture, "The project has {0} compile error(s){1}.", after.code.compileErrors, Locations(after.code.compileMessages)));
            }
        }

        private static int[] CountsOf(SortedDictionary<string, int[]> counts, string name)
        {
            string key = name ?? string.Empty;
            if (!counts.TryGetValue(key, out int[] values))
            {
                values = new int[4];
                counts.Add(key, values);
            }

            return values;
        }

        private static long TotalApplications(List<AttributeApplicationCount> counts)
        {
            long total = 0L;
            foreach (AttributeApplicationCount count in counts)
            {
                total += count.odin + count.quetz;
            }

            return total;
        }

        private static string Locations(List<string> locations)
        {
            if (locations.Count == 0)
            {
                return string.Empty;
            }

            int shown = Math.Min(MaxListedLocations, locations.Count);
            string list = string.Join("; ", locations.GetRange(0, shown));
            return locations.Count > shown ? $": {list}; ..." : $": {list}";
        }

        private static string DescribeCounterChanges(AuditObjectFile before, AuditObjectFile after)
        {
            StringBuilder changes = new StringBuilder();
            AppendChange(changes, "loaded", before.loaded ? 1 : 0, after.loaded ? 1 : 0);
            AppendChange(changes, "missing scripts", before.missingScripts, after.missingScripts);
            AppendChange(changes, "missing references", before.missingReferences, after.missingReferences);
            AppendChange(changes, "missing managed-reference types", before.missingTypes, after.missingTypes);
            AppendChange(changes, "missing prefabs", before.missingPrefabs, after.missingPrefabs);
            return changes.ToString();
        }

        private static void AppendChange(StringBuilder changes, string label, int before, int after)
        {
            if (before == after)
            {
                return;
            }

            if (changes.Length > 0)
            {
                changes.Append(", ");
            }

            changes.Append(label).Append(' ').Append(before.ToString(CultureInfo.InvariantCulture)).Append(" -> ").Append(after.ToString(CultureInfo.InvariantCulture));
        }

        private static string DescribeObjects(AuditObjectsSection section)
        {
            return !section.captured ? "not loaded" : section.scenesIncluded ? "with scenes" : "without scenes";
        }

        private static string Describe(AuditUnresolvedReference reference)
        {
            string target = reference.guid.Length > 0
                ? string.Format(CultureInfo.InvariantCulture, "{{fileID: {0}, guid: {1}}}", reference.fileID, reference.guid)
                : string.Format(CultureInfo.InvariantCulture, "{{fileID: {0}}}", reference.fileID);
            return $"The {reference.context} reference {target} ({reference.reason})";
        }

        private static string KeyOf(AuditUnresolvedReference reference)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0}\n{1}\n{2}\n{3}", reference.source, reference.guid, reference.fileID, reference.reason);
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

        private static string AssetPathOf(string metaPath)
        {
            return metaPath.EndsWith(AuditProjectFiles.MetaExtension, StringComparison.OrdinalIgnoreCase)
                ? metaPath.Substring(0, metaPath.Length - AuditProjectFiles.MetaExtension.Length)
                : metaPath;
        }

        private static bool IsUnderRemovedRoot(string path, List<string> removed)
        {
            return AuditProjectFiles.IsUnderAny(path, removed);
        }

        private static IEnumerable<string> Concat(List<string> first, List<string> second)
        {
            List<string> all = new List<string>(first);
            all.AddRange(second);
            return all;
        }

        private static bool SameRoots(List<string> first, List<string> second)
        {
            List<string> a = AuditProjectFiles.NormalizeRoots(first);
            List<string> b = AuditProjectFiles.NormalizeRoots(second);
            if (a.Count != b.Count)
            {
                return false;
            }

            for (int i = 0; i < a.Count; i++)
            {
                if (!string.Equals(a[i], b[i], MigrationPaths.PathComparison))
                {
                    return false;
                }
            }

            return true;
        }

        private static string Join(List<string> values)
        {
            return values.Count == 0 ? "none" : string.Join(", ", values);
        }

        private static string Dash(string value)
        {
            return string.IsNullOrEmpty(value) ? "-" : value;
        }

        private static List<T> SortedValues<T>(Dictionary<string, T> remaining)
        {
            List<string> keys = new List<string>(remaining.Keys);
            keys.Sort(StringComparer.Ordinal);
            List<T> values = new List<T>(keys.Count);
            foreach (string key in keys)
            {
                values.Add(remaining[key]);
            }

            return values;
        }
    }
}