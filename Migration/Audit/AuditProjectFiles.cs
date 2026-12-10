using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using PD.QuetzInspector.Migration.Analysis;

namespace PD.QuetzInspector.Migration.Audit
{
    /// <summary>A file found by the walk: its path and size. Project files have project paths; package files have absolute ones.</summary>
    internal sealed class AuditFile
    {
        public AuditFile(string path, long length)
        {
            Path = path;
            Length = length;
        }

        public string Path { get; }

        public long Length { get; }
    }

    /// <summary>An embedded package: its folder under Packages/ and the name the AssetDatabase knows it by.</summary>
    internal sealed class AuditEmbeddedPackage
    {
        public AuditEmbeddedPackage(string folder, string name)
        {
            Folder = folder;
            Name = name;
        }

        /// <summary>Packages/&lt;folder&gt;, a project path.</summary>
        public string Folder { get; }

        public string Name { get; }
    }

    /// <summary>A package outside the project's own folders: its absolute root and its AssetDatabase prefix, Packages/&lt;name&gt;.</summary>
    internal sealed class AuditPackageRoot
    {
        public AuditPackageRoot(string absoluteRoot, string assetPathPrefix)
        {
            AbsoluteRoot = absoluteRoot;
            AssetPathPrefix = assetPathPrefix;
        }

        public string AbsoluteRoot { get; }

        public string AssetPathPrefix { get; }
    }

    /// <summary>What one walk of the project found, sorted ordinally by path.</summary>
    internal sealed class AuditFileList
    {
        /// <summary>The .meta files under Assets/ and the embedded packages.</summary>
        public List<AuditFile> Metas { get; } = new List<AuditFile>();

        /// <summary>Every other file under Assets/, the embedded packages and ProjectSettings/.</summary>
        public List<AuditFile> Files { get; } = new List<AuditFile>();

        public List<AuditEmbeddedPackage> Packages { get; } = new List<AuditEmbeddedPackage>();

        /// <summary>The path the AssetDatabase uses: Packages/&lt;name&gt;/... for a file of an embedded package, the project path otherwise.</summary>
        public string AssetDatabasePath(string projectPath)
        {
            foreach (AuditEmbeddedPackage package in Packages)
            {
                string prefix = package.Folder + "/";
                if (projectPath.StartsWith(prefix, MigrationPaths.PathComparison))
                {
                    return AuditProjectFiles.PackagesRoot + "/" + package.Name + "/" + projectPath.Substring(prefix.Length);
                }
            }

            return projectPath;
        }
    }

    /// <summary>
    /// Lists the files the audit and the asset scan read: Assets/ and the embedded packages under Unity's import rules (names starting
    /// with '.', ending with '~', named cvs or ending with .tmp are skipped), and every file of ProjectSettings/.
    /// </summary>
    internal static class AuditProjectFiles
    {
        public const string AssetsRoot = "Assets";
        public const string PackagesRoot = "Packages";
        public const string SettingsRoot = "ProjectSettings";
        public const string MetaExtension = ".meta";

        private const string PackageManifest = "package.json";

        public static AuditFileList List(string projectRoot, string readFailedCode, List<MigrationFinding> findings)
        {
            AuditFileList list = new AuditFileList();
            string assets = MigrationPaths.ToAbsolute(projectRoot, AssetsRoot);
            if (Directory.Exists(assets))
            {
                Walk(assets, AssetsRoot, true, list.Metas, list.Files, readFailedCode, findings);
            }

            string packages = MigrationPaths.ToAbsolute(projectRoot, PackagesRoot);
            if (TryListFolders(packages, PackagesRoot, readFailedCode, findings, out string[] packageFolders))
            {
                foreach (string folder in packageFolders)
                {
                    string name = Path.GetFileName(folder);
                    if (!ProjectSources.IsVisibleToUnity(name))
                    {
                        continue;
                    }

                    string projectFolder = PackagesRoot + "/" + name;
                    list.Packages.Add(new AuditEmbeddedPackage(projectFolder, ReadPackageName(folder) ?? name));
                    Walk(folder, projectFolder, true, list.Metas, list.Files, readFailedCode, findings);
                }
            }

            string settings = MigrationPaths.ToAbsolute(projectRoot, SettingsRoot);
            if (Directory.Exists(settings))
            {
                Walk(settings, SettingsRoot, false, null, list.Files, readFailedCode, findings);
            }

            list.Metas.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
            list.Files.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
            return list;
        }

        /// <summary>The .meta files under a package root outside the project, with absolute paths.</summary>
        public static List<AuditFile> ListPackageMetas(string absoluteRoot, string readFailedCode, List<MigrationFinding> findings)
        {
            List<AuditFile> metas = new List<AuditFile>();
            if (Directory.Exists(absoluteRoot))
            {
                Walk(absoluteRoot, MigrationPaths.Normalize(absoluteRoot), true, metas, null, readFailedCode, findings);
            }

            return metas;
        }

        /// <summary>Every file under a package root outside the project, with absolute paths, under Unity's import rules.</summary>
        public static List<AuditFile> ListPackageFiles(string absoluteRoot, string readFailedCode, List<MigrationFinding> findings)
        {
            List<AuditFile> files = new List<AuditFile>();
            if (Directory.Exists(absoluteRoot))
            {
                Walk(absoluteRoot, MigrationPaths.Normalize(absoluteRoot), true, null, files, readFailedCode, findings);
            }

            return files;
        }

        /// <summary>The folders of Library/PackageCache, absolute; empty when there is none.</summary>
        public static List<string> PackageCacheFolders(string projectRoot)
        {
            List<string> folders = new List<string>();
            string cache = MigrationPaths.ToAbsolute(projectRoot, "Library/PackageCache");
            try
            {
                if (Directory.Exists(cache))
                {
                    foreach (string folder in Directory.GetDirectories(cache))
                    {
                        folders.Add(MigrationPaths.Normalize(folder));
                    }
                }
            }
            catch (Exception exception) when (IsFileError(exception))
            {
                folders.Clear();
            }

            folders.Sort(StringComparer.Ordinal);
            return folders;
        }

        public static bool IsUnder(string path, string root)
        {
            return (path.Length > root.Length && path[root.Length] == '/' && path.StartsWith(root, MigrationPaths.PathComparison)) ||
                   string.Equals(path, root, MigrationPaths.PathComparison);
        }

        public static bool IsUnderAny(string path, IReadOnlyList<string> roots)
        {
            foreach (string root in roots)
            {
                if (IsUnder(path, root))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Project paths without a trailing slash, duplicates and empty entries dropped.</summary>
        public static List<string> NormalizeRoots(IEnumerable<string> roots)
        {
            List<string> normalized = new List<string>();
            if (roots == null)
            {
                return normalized;
            }

            foreach (string root in roots)
            {
                string path = MigrationPaths.Normalize(root).TrimEnd('/');
                if (path.Length == 0)
                {
                    continue;
                }

                bool known = false;
                foreach (string existing in normalized)
                {
                    known |= string.Equals(existing, path, MigrationPaths.PathComparison);
                }

                if (!known)
                {
                    normalized.Add(path);
                }
            }

            normalized.Sort(StringComparer.Ordinal);
            return normalized;
        }

        public static bool IsFileError(Exception exception)
        {
            return exception is IOException || exception is UnauthorizedAccessException || exception is NotSupportedException || exception is ArgumentException ||
                   exception is SecurityException;
        }

        private static void Walk(string absoluteFolder, string folderPath, bool unityRules, List<AuditFile> metas, List<AuditFile> files, string readFailedCode,
            List<MigrationFinding> findings)
        {
            FileInfo[] entries;
            DirectoryInfo[] folders;
            try
            {
                DirectoryInfo directory = new DirectoryInfo(absoluteFolder);
                entries = directory.GetFiles();
                folders = directory.GetDirectories();
            }
            catch (Exception exception) when (IsFileError(exception))
            {
                findings.Add(MigrationFinding.Error(readFailedCode, AuditCategories.Audit,
                    $"The folder cannot be listed, so its files are missing from the scan: {exception.Message}", folderPath));
                return;
            }

            foreach (FileInfo entry in entries)
            {
                string name = entry.Name;
                if (unityRules && !ProjectSources.IsVisibleToUnity(name))
                {
                    continue;
                }

                bool isMeta = name.EndsWith(MetaExtension, StringComparison.OrdinalIgnoreCase);
                List<AuditFile> target = isMeta ? metas : files;
                if (target != null)
                {
                    target.Add(new AuditFile(folderPath + "/" + name, SafeLength(entry)));
                }
            }

            foreach (DirectoryInfo folder in folders)
            {
                if (!unityRules || ProjectSources.IsVisibleToUnity(folder.Name))
                {
                    Walk(folder.FullName, folderPath + "/" + folder.Name, unityRules, metas, files, readFailedCode, findings);
                }
            }
        }

        private static long SafeLength(FileInfo entry)
        {
            try
            {
                return entry.Length;
            }
            catch (Exception exception) when (IsFileError(exception))
            {
                return 0L;
            }
        }

        private static bool TryListFolders(string absoluteFolder, string folderPath, string readFailedCode, List<MigrationFinding> findings, out string[] folders)
        {
            folders = Array.Empty<string>();
            try
            {
                if (!Directory.Exists(absoluteFolder))
                {
                    return false;
                }

                folders = Directory.GetDirectories(absoluteFolder);
                Array.Sort(folders, StringComparer.Ordinal);
                return true;
            }
            catch (Exception exception) when (IsFileError(exception))
            {
                findings.Add(MigrationFinding.Error(readFailedCode, AuditCategories.Audit,
                    $"The folder cannot be listed, so its packages are missing from the scan: {exception.Message}", folderPath));
                return false;
            }
        }

        // The top-level "name" of package.json, read without a JSON library; null when it is missing or unreadable.
        private static string ReadPackageName(string absoluteFolder)
        {
            string text;
            try
            {
                string path = Path.Combine(absoluteFolder, PackageManifest);
                if (!File.Exists(path))
                {
                    return null;
                }

                text = File.ReadAllText(path);
            }
            catch (Exception exception) when (IsFileError(exception))
            {
                return null;
            }

            int depth = 0;
            string lastString = null;
            bool expectValue = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '"')
                {
                    int end = i + 1;
                    while (end < text.Length && text[end] != '"')
                    {
                        end += text[end] == '\\' ? 2 : 1;
                    }

                    if (end >= text.Length)
                    {
                        return null;
                    }

                    string value = text.Substring(i + 1, end - i - 1);
                    if (expectValue)
                    {
                        return value;
                    }

                    lastString = value;
                    i = end;
                }
                else if (c == ':')
                {
                    expectValue = depth == 1 && lastString == "name";
                }
                else if (c == '{' || c == '[')
                {
                    depth++;
                    expectValue = false;
                }
                else if (c == '}' || c == ']')
                {
                    depth--;
                    expectValue = false;
                }
                else if (c == ',')
                {
                    lastString = null;
                    expectValue = false;
                }
            }

            return null;
        }
    }
}