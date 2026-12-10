using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace PD.QuetzInspector.Migration.Audit
{
    /// <summary>How a reference's fileID can be checked against its target.</summary>
    internal enum AuditTargetKind
    {
        /// <summary>Checked by guid only: models, textures, audio, binary assets and other importers.</summary>
        Other,
        Folder,

        /// <summary>A .cs script: the MonoScript is fileID 11500000.</summary>
        Script,

        /// <summary>A .dll: the fileIDs of its MonoScripts, from the AssetDatabase.</summary>
        Plugin,

        /// <summary>A native asset; when it is text YAML, the anchors of its objects.</summary>
        Native,

        /// <summary>A prefab: its anchors, the objects of its nested prefabs and the prefab asset id 100100000.</summary>
        Prefab,

        /// <summary>A scene: the SceneAsset id 102900000.</summary>
        Scene
    }

    /// <summary>One asset of the index: the guid its .meta carries and what the fileID check needs to know about it.</summary>
    internal sealed class AuditAssetEntry
    {
        public AssetGuid Guid { get; set; }

        /// <summary>The project path, or Packages/&lt;name&gt;/... for a package outside the project.</summary>
        public string Path { get; set; } = string.Empty;

        public string AbsolutePath { get; set; } = string.Empty;

        public string AssetDatabasePath { get; set; } = string.Empty;

        public string Importer { get; set; } = string.Empty;

        public AuditTargetKind Kind { get; set; }

        public bool InProject { get; set; }

        public bool UnderRemovedRoot { get; set; }

        /// <summary>SHA-256 of the .meta, for project metas when hashing was asked for.</summary>
        public string MetaHash { get; set; } = string.Empty;

        /// <summary>Its scan result in the audit's file table; -1 while not scanned.</summary>
        public int YamlIndex { get; set; } = -1;
    }

    /// <summary>
    /// The guids of a project: every .meta under Assets/ and the embedded packages, and, when asked, under the registered packages
    /// outside the project. Metas are read in parallel; nothing here touches the editor.
    /// </summary>
    internal sealed class AuditAssetIndex
    {
        public const string MonoImporter = "MonoImporter";
        public const string PluginImporter = "PluginImporter";
        public const string NativeFormatImporter = "NativeFormatImporter";
        public const string PrefabImporter = "PrefabImporter";

        private const int PackageMetaPrefixLength = 2048;

        private static readonly byte[] GuidKey = AuditBytes.Ascii("guid: ");
        private static readonly byte[] FolderKey = AuditBytes.Ascii("folderAsset: yes");
        private static readonly byte[] ImporterSuffix = AuditBytes.Ascii("Importer:");

        private readonly Dictionary<AssetGuid, AuditAssetEntry> byGuid = new Dictionary<AssetGuid, AuditAssetEntry>();
        private readonly Dictionary<string, AuditAssetEntry> byPath = new Dictionary<string, AuditAssetEntry>(MigrationPaths.PathComparer);

        public List<AuditAssetEntry> ProjectEntries { get; } = new List<AuditAssetEntry>();

        public int PackageMetas { get; private set; }

        public int Count => byGuid.Count;

        public bool TryGet(AssetGuid guid, out AuditAssetEntry entry)
        {
            return byGuid.TryGetValue(guid, out entry);
        }

        public bool TryGetByPath(string projectPath, out AuditAssetEntry entry)
        {
            return byPath.TryGetValue(projectPath, out entry);
        }

        /// <summary>Indexes the project metas of a walk. Unreadable metas are error findings; duplicate guids are warnings, the first path wins.</summary>
        public static AuditAssetIndex Build(string projectRoot, AuditFileList list, IReadOnlyList<string> removedRoots, bool hashMetas, string readFailedCode,
            List<MigrationFinding> findings)
        {
            AuditAssetIndex index = new AuditAssetIndex();
            MetaRead[] reads = new MetaRead[list.Metas.Count];
            Parallel.For(0, reads.Length, ParallelismOptions(), () => hashMetas ? SHA256.Create() : null, (i, state, sha) =>
            {
                reads[i] = ReadMeta(MigrationPaths.ToAbsolute(projectRoot, list.Metas[i].Path), int.MaxValue, sha);
                return sha;
            }, sha => sha?.Dispose());

            for (int i = 0; i < reads.Length; i++)
            {
                string metaPath = list.Metas[i].Path;
                MetaRead read = reads[i];
                if (read.Error != null)
                {
                    findings.Add(MigrationFinding.Error(readFailedCode, AuditCategories.Files, $"The .meta cannot be read: {read.Error}", metaPath));
                    continue;
                }

                string assetPath = metaPath.Substring(0, metaPath.Length - AuditProjectFiles.MetaExtension.Length);
                AuditAssetEntry entry = new AuditAssetEntry
                {
                    Guid = read.Guid,
                    Path = assetPath,
                    AbsolutePath = MigrationPaths.ToAbsolute(projectRoot, assetPath),
                    AssetDatabasePath = list.AssetDatabasePath(assetPath),
                    Importer = read.Importer,
                    Kind = KindOf(assetPath, read.Importer, read.Folder),
                    InProject = true,
                    UnderRemovedRoot = AuditProjectFiles.IsUnderAny(assetPath, removedRoots),
                    MetaHash = read.Hash ?? string.Empty
                };

                index.ProjectEntries.Add(entry);
                index.byPath[assetPath] = entry;
                if (!read.HasGuid)
                {
                    findings.Add(MigrationFinding.Warning(readFailedCode, AuditCategories.Files, "The .meta carries no guid Unity can read.", metaPath));
                    continue;
                }

                if (index.byGuid.TryGetValue(read.Guid, out AuditAssetEntry first))
                {
                    findings.Add(MigrationFinding.Warning(AuditFindingCodes.DuplicateGuid, AuditCategories.Files,
                        $"The guid {read.Guid} is also carried by {first.Path}.meta; Unity keeps one of them and gives the other a new guid on import.", metaPath));
                    continue;
                }

                index.byGuid.Add(read.Guid, entry);
            }

            return index;
        }

        /// <summary>Adds the guids of packages outside the project; a guid the project already carries keeps the project's entry.</summary>
        public void AddPackages(IEnumerable<AuditPackageRoot> roots, string readFailedCode, List<MigrationFinding> findings)
        {
            foreach (AuditPackageRoot root in roots)
            {
                List<AuditFile> metas = AuditProjectFiles.ListPackageMetas(root.AbsoluteRoot, readFailedCode, findings);
                MetaRead[] reads = new MetaRead[metas.Count];
                Parallel.For(0, reads.Length, ParallelismOptions(), i => reads[i] = ReadMeta(metas[i].Path, PackageMetaPrefixLength, null));
                string prefix = MigrationPaths.Normalize(root.AbsoluteRoot).TrimEnd('/') + "/";
                for (int i = 0; i < reads.Length; i++)
                {
                    MetaRead read = reads[i];
                    if (read.Error != null || !read.HasGuid || byGuid.ContainsKey(read.Guid))
                    {
                        continue;
                    }

                    string absoluteAsset = metas[i].Path.Substring(0, metas[i].Path.Length - AuditProjectFiles.MetaExtension.Length);
                    string relative = absoluteAsset.Length > prefix.Length ? absoluteAsset.Substring(prefix.Length) : string.Empty;
                    string assetPath = relative.Length > 0 ? root.AssetPathPrefix + "/" + relative : root.AssetPathPrefix;
                    byGuid.Add(read.Guid, new AuditAssetEntry
                    {
                        Guid = read.Guid,
                        Path = assetPath,
                        AbsolutePath = absoluteAsset,
                        AssetDatabasePath = assetPath,
                        Importer = read.Importer,
                        Kind = KindOf(absoluteAsset, read.Importer, read.Folder),
                        InProject = false
                    });
                    PackageMetas++;
                }
            }
        }

        public static ParallelOptions ParallelismOptions()
        {
            return new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount) };
        }

        private static AuditTargetKind KindOf(string path, string importer, bool folder)
        {
            if (folder)
            {
                return AuditTargetKind.Folder;
            }

            // A prefab saved before Unity 2018.3 keeps NativeFormatImporter in its .meta; Unity imports it as a prefab all the same.
            if (path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            {
                return AuditTargetKind.Prefab;
            }

            switch (importer)
            {
                case MonoImporter:
                    return AuditTargetKind.Script;
                case PluginImporter:
                    return path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? AuditTargetKind.Plugin : AuditTargetKind.Other;
                case NativeFormatImporter:
                    return AuditTargetKind.Native;
                case PrefabImporter:
                    return AuditTargetKind.Prefab;
            }

            return path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase) ? AuditTargetKind.Scene : AuditTargetKind.Other;
        }

        // Reads a .meta, or its first bytes when only the guid and the importer are needed, and hashes the whole file when sha is set.
        private static MetaRead ReadMeta(string absolutePath, int maxLength, HashAlgorithm sha)
        {
            MetaRead read = new MetaRead();
            byte[] bytes;
            int length;
            try
            {
                if (maxLength == int.MaxValue)
                {
                    bytes = File.ReadAllBytes(absolutePath);
                    length = bytes.Length;
                }
                else
                {
                    bytes = new byte[maxLength];
                    using (FileStream stream = new FileStream(absolutePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096))
                    {
                        length = 0;
                        int count;
                        while (length < maxLength && (count = stream.Read(bytes, length, maxLength - length)) > 0)
                        {
                            length += count;
                        }
                    }
                }
            }
            catch (Exception exception) when (AuditProjectFiles.IsFileError(exception))
            {
                read.Error = exception.Message;
                return read;
            }

            if (sha != null)
            {
                read.Hash = AuditBytes.Hex(sha.ComputeHash(bytes, 0, length));
            }

            ParseMeta(bytes, length, read);
            return read;
        }

        private static void ParseMeta(byte[] bytes, int length, MetaRead read)
        {
            int at = 0;
            while (at < length)
            {
                int lineEnd = AuditBytes.IndexOf(bytes, (byte)'\n', at, length);
                if (lineEnd < 0)
                {
                    lineEnd = length;
                }

                int end = lineEnd > at && bytes[lineEnd - 1] == (byte)'\r' ? lineEnd - 1 : lineEnd;
                end = AuditBytes.TrimEnd(bytes, at, end);
                if (end > at && bytes[at] != (byte)' ')
                {
                    if (!read.HasGuid && AuditBytes.StartsWith(bytes, at, end, GuidKey))
                    {
                        read.HasGuid = AssetGuid.TryParse(bytes, at + GuidKey.Length, end, out AssetGuid guid);
                        read.Guid = guid;
                    }
                    else if (AuditBytes.StartsWith(bytes, at, end, FolderKey))
                    {
                        read.Folder = true;
                    }
                    else if (read.Importer.Length == 0 && AuditBytes.EndsWith(bytes, at, end, ImporterSuffix))
                    {
                        read.Importer = string.Intern(Encoding.ASCII.GetString(bytes, at, end - at - 1));
                    }
                }

                at = lineEnd + 1;
            }
        }

        private sealed class MetaRead
        {
            public string Error;
            public string Hash;
            public bool HasGuid;
            public AssetGuid Guid;
            public bool Folder;
            public string Importer = string.Empty;
        }
    }
}