using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using PD.QuetzInspector.Migration.Analysis;

namespace PD.QuetzInspector.Migration.Audit
{
    /// <summary>What the asset scan read and found, for the analyze report.</summary>
    [Serializable]
    internal sealed class AssetScanSummary
    {
        public int yamlFiles;
        public long yamlBytes;
        public long references;
        public int sirenixAssets;
        public List<string> sirenixFolders = new List<string>();
        public int sirenixReferences;
        public int sirenixTypeNames;
        public int packagesMentioningOdin;
        public long durationMilliseconds;
    }

    /// <summary>
    /// The asset part of Analyze, text only: nothing is loaded and nothing touches the editor, so it may run off the main thread. Every
    /// text YAML file of Assets/, the embedded packages and ProjectSettings/ is scanned for what would break when Odin is removed: a
    /// reference to an asset inside a folder named Sirenix (or Odin's install folder) from outside that folder, a [SerializeReference]
    /// type from a Sirenix namespace or assembly, and a Mace typeReference or m_EditorClassIdentifier naming Sirenix. Packages in
    /// Library/PackageCache whose code mentions ODIN_INSPECTOR or Sirenix are listed for information.
    /// </summary>
    internal static class AssetScan
    {
        public const string SirenixFolderName = "Sirenix";

        private const int MaxErrorFindings = 200;
        private const int MaxFilesPerPackage = 5;
        private const string OwnPackagePrefix = "com.pd.quetzinspector@";

        private static readonly string[] PackageCodeExtensions = { ".cs", ".asmdef", ".asmref", ".rsp", ".json", ".dll" };
        private static readonly byte[] OdinDefineNeedle = AuditBytes.Ascii("ODIN_INSPECTOR");
        private static readonly byte[] SirenixNeedle = AuditBytes.Ascii(SirenixFolderName);

        public static AssetScanSummary Run(string projectRoot, List<MigrationFinding> findings)
        {
            Stopwatch watch = Stopwatch.StartNew();
            AssetScanSummary summary = new AssetScanSummary();
            string root = MigrationPaths.Normalize(projectRoot).TrimEnd('/');
            AuditFileList list = AuditProjectFiles.List(root, AuditFindingCodes.AssetReadFailed, findings);
            List<string> sirenixRoots = SirenixRoots(root, list);
            summary.sirenixFolders.AddRange(sirenixRoots);
            AuditAssetIndex index = AuditAssetIndex.Build(root, list, sirenixRoots, false, AuditFindingCodes.AssetReadFailed, findings);
            foreach (AuditAssetEntry entry in index.ProjectEntries)
            {
                if (entry.UnderRemovedRoot)
                {
                    summary.sirenixAssets++;
                }
            }

            List<AuditFile> candidates = new List<AuditFile>(list.Files.Count);
            foreach (AuditFile file in list.Files)
            {
                if (!AuditProjectFiles.IsUnderAny(file.Path, sirenixRoots))
                {
                    candidates.Add(file);
                }
            }

            YamlFileResult[] scanned = YamlScanRunner.Run(root, candidates, false, null);
            List<YamlFileResult> yaml = new List<YamlFileResult>();
            int errors = 0;
            foreach (YamlFileResult result in scanned)
            {
                if (result.Error != null)
                {
                    findings.Add(MigrationFinding.Error(AuditFindingCodes.AssetReadFailed, AuditCategories.Assets,
                        $"The file cannot be read, so it was not checked for Sirenix references: {result.Error}", result.Path));
                    continue;
                }

                if (!result.IsYaml)
                {
                    continue;
                }

                yaml.Add(result);
                summary.yamlFiles++;
                summary.yamlBytes += result.Length;
                summary.references += result.References;
                foreach (YamlCrossReference reference in result.CrossReferences)
                {
                    if (!index.TryGet(reference.Guid, out AuditAssetEntry target) || !target.UnderRemovedRoot)
                    {
                        continue;
                    }

                    summary.sirenixReferences += reference.Count;
                    AddError(findings, ref errors, AuditFindingCodes.SirenixGuidReference, result.Path, reference.Line,
                        string.Format(CultureInfo.InvariantCulture,
                            "{0} {{fileID: {1}, guid: {2}}} points to {3} inside Odin's folder ({4}x); it breaks when Odin is removed.{5}",
                            AuditReferenceResolver.ContextName(reference.Context), reference.FileId, reference.Guid, target.Path, reference.Count,
                            reference.Context == YamlReferenceContext.Script ? " The object's script is Odin's: the asset belongs to Odin and goes with it." : string.Empty));
                }
            }

            AuditTypesSection types = new AuditTypesSection();
            AuditTextCapture.FillTypes(types, yaml, yaml.Count, null);
            foreach (AuditTypeName name in types.names)
            {
                if (!name.sirenix)
                {
                    continue;
                }

                summary.sirenixTypeNames++;
                AddError(findings, ref errors, CodeOf(name.kind), name.firstPath, name.firstLine,
                    string.Format(CultureInfo.InvariantCulture, "The {0} {1} names Sirenix ({2} value(s)); it cannot resolve once Odin is removed.", Describe(name.kind),
                        name.name, name.count));
            }

            if (errors > MaxErrorFindings)
            {
                findings.Add(MigrationFinding.Error(AuditFindingCodes.AssetFindingsOmitted, AuditCategories.Assets,
                    string.Format(CultureInfo.InvariantCulture, "{0} more asset finding(s) are not listed.", errors - MaxErrorFindings)));
            }

            summary.packagesMentioningOdin = ScanPackageCache(root, findings);
            summary.durationMilliseconds = watch.ElapsedMilliseconds;
            findings.Add(MigrationFinding.Info(AuditFindingCodes.AssetScanSummary, AuditCategories.Assets,
                string.Format(CultureInfo.InvariantCulture,
                    "Asset scan: {0} YAML files ({1:0.0} MB), {2} references; {3} assets in Odin's folders ({4}); {5} references and {6} type names point at Sirenix; {7:0.0} s.",
                    summary.yamlFiles, summary.yamlBytes / 1048576.0, summary.references, summary.sirenixAssets,
                    sirenixRoots.Count == 0 ? "none found" : string.Join(", ", sirenixRoots), summary.sirenixReferences, summary.sirenixTypeNames,
                    summary.durationMilliseconds / 1000.0)));
            return summary;
        }

        /// <summary>Every folder named Sirenix under Assets/ and the embedded packages, and the install folders of Odin's assemblies.</summary>
        public static List<string> SirenixRoots(string projectRoot, AuditFileList list)
        {
            List<string> odinFiles = new List<string>();
            List<string> roots = new List<string>();
            foreach (AuditFile meta in list.Metas)
            {
                string assetPath = meta.Path.Substring(0, meta.Path.Length - AuditProjectFiles.MetaExtension.Length);
                string name = assetPath.Substring(assetPath.LastIndexOf('/') + 1);
                if (string.Equals(name, SirenixFolderName, StringComparison.OrdinalIgnoreCase))
                {
                    roots.Add(assetPath);
                }
                else if (OdinInstallRoots.IsOdinFile(name))
                {
                    odinFiles.Add(assetPath);
                }
            }

            foreach (string install in OdinInstallRoots.FromFiles(projectRoot, odinFiles).Roots)
            {
                roots.Add(install);
            }

            return AuditProjectFiles.NormalizeRoots(roots);
        }

        private static void AddError(List<MigrationFinding> findings, ref int errors, string code, string path, int line, string message)
        {
            if (errors++ < MaxErrorFindings)
            {
                findings.Add(MigrationFinding.Error(code, AuditCategories.Assets, message, path, line));
            }
        }

        private static string CodeOf(string kind)
        {
            switch (kind)
            {
                case AuditTypeKinds.ManagedReference:
                    return AuditFindingCodes.SirenixManagedReferenceType;
                case AuditTypeKinds.TypeReference:
                    return AuditFindingCodes.SirenixTypeReference;
                default:
                    return AuditFindingCodes.SirenixClassIdentifier;
            }
        }

        private static string Describe(string kind)
        {
            switch (kind)
            {
                case AuditTypeKinds.ManagedReference:
                    return "[SerializeReference] type";
                case AuditTypeKinds.TypeReference:
                    return "typeReference";
                default:
                    return "m_EditorClassIdentifier";
            }
        }

        // One info finding per package of Library/PackageCache whose code mentions ODIN_INSPECTOR or Sirenix; the count of such packages.
        private static int ScanPackageCache(string projectRoot, List<MigrationFinding> findings)
        {
            int packages = 0;
            foreach (string folder in AuditProjectFiles.PackageCacheFolders(projectRoot))
            {
                string name = Path.GetFileName(folder);
                if (name.StartsWith(OwnPackagePrefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                List<AuditFile> files = new List<AuditFile>();
                foreach (AuditFile file in AuditProjectFiles.ListPackageFiles(folder, AuditFindingCodes.AssetReadFailed, new List<MigrationFinding>()))
                {
                    if (IsPackageCode(file.Path))
                    {
                        files.Add(file);
                    }
                }

                bool[] hits = new bool[files.Count];
                Parallel.For(0, files.Count, AuditAssetIndex.ParallelismOptions(), i => hits[i] = MentionsOdin(files[i].Path));
                List<string> matches = new List<string>();
                for (int i = 0; i < hits.Length; i++)
                {
                    if (hits[i])
                    {
                        matches.Add(files[i].Path.Substring(folder.Length + 1));
                    }
                }

                if (matches.Count == 0)
                {
                    continue;
                }

                packages++;
                string shown = string.Join(", ", matches.GetRange(0, Math.Min(MaxFilesPerPackage, matches.Count)));
                findings.Add(MigrationFinding.Info(AuditFindingCodes.PackageCacheOdin, AuditCategories.PackageCache,
                    string.Format(CultureInfo.InvariantCulture, "The package {0} mentions ODIN_INSPECTOR or Sirenix in {1} file(s): {2}{3}. Check that it works without Odin.",
                        name, matches.Count, shown, matches.Count > MaxFilesPerPackage ? ", ..." : string.Empty), "Library/PackageCache/" + name));
            }

            return packages;
        }

        private static bool IsPackageCode(string path)
        {
            foreach (string extension in PackageCodeExtensions)
            {
                if (path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool MentionsOdin(string absolutePath)
        {
            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(absolutePath);
            }
            catch (Exception exception) when (AuditProjectFiles.IsFileError(exception))
            {
                return false;
            }

            return AuditBytes.IndexOf(bytes, 0, bytes.Length, SirenixNeedle) >= 0 || AuditBytes.IndexOf(bytes, 0, bytes.Length, OdinDefineNeedle) >= 0;
        }
    }
}