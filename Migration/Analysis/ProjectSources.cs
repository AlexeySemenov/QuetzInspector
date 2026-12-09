using System;
using System.Collections.Generic;
using System.IO;

namespace PD.QuetzInspector.Migration.Analysis
{
    /// <summary>
    /// Where Odin is installed in a project: each folder that holds Odin's assemblies or their XML documentation (the nearest
    /// enclosing folder named Sirenix, else the folder above an Assemblies folder), and Assets/Plugins/Sirenix, Odin's default
    /// place, when it exists. Only these folders are left out of the scans: they hold the package being replaced, not code that
    /// uses it. Project code in any other folder named Sirenix is scanned, planned and post-scanned like the rest.
    /// </summary>
    internal sealed class OdinInstallRoots
    {
        public const string DefaultRoot = "Assets/Plugins/Sirenix";

        private const string InstallFolderName = "Sirenix";
        private const string AssembliesFolderName = "Assemblies";
        private const string FilePrefix = "Sirenix.";

        private readonly List<string> roots = new List<string>();

        private OdinInstallRoots()
        {
        }

        /// <summary>Project paths of the install folders, sorted ordinally.</summary>
        public IReadOnlyList<string> Roots => roots;

        /// <summary>A Sirenix assembly or its XML documentation, by file name.</summary>
        public static bool IsOdinFile(string fileName)
        {
            return fileName.StartsWith(FilePrefix, StringComparison.OrdinalIgnoreCase) &&
                   (fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The install folders of the Odin files found under Assets/ and Packages/, plus the default folder when it exists.</summary>
        public static OdinInstallRoots FromFiles(string projectRoot, IEnumerable<string> odinFilePaths)
        {
            OdinInstallRoots install = new OdinInstallRoots();
            if (Directory.Exists(MigrationPaths.ToAbsolute(projectRoot, DefaultRoot)))
            {
                install.Add(DefaultRoot);
            }

            foreach (string path in odinFilePaths)
            {
                string root = RootOf(path);
                if (root != null)
                {
                    install.Add(root);
                }
            }

            install.roots.Sort(StringComparer.Ordinal);
            return install;
        }

        /// <summary>Finds the install folders with a walk of its own, for callers that list the C# files some other way.</summary>
        public static OdinInstallRoots Locate(string projectRoot, List<MigrationFinding> findings)
        {
            List<string> odinFiles = new List<string>();
            ProjectSources.Walk(projectRoot, null, odinFiles, false, findings);
            return FromFiles(projectRoot, odinFiles);
        }

        public bool Contains(string projectPath)
        {
            string path = MigrationPaths.Normalize(projectPath);
            foreach (string root in roots)
            {
                if (path.Length > root.Length && path[root.Length] == '/' && path.StartsWith(root, MigrationPaths.PathComparison))
                {
                    return true;
                }
            }

            return false;
        }

        // The nearest enclosing folder named Sirenix, else the folder above the nearest Assemblies folder; never a top-level or
        // third-party root, which would hide far more than Odin.
        private static string RootOf(string projectPath)
        {
            string[] segments = MigrationPaths.Normalize(projectPath).Split('/');
            int last = -1;
            for (int i = segments.Length - 2; i >= 0 && last < 0; i--)
            {
                if (string.Equals(segments[i], InstallFolderName, StringComparison.OrdinalIgnoreCase))
                {
                    last = i;
                }
            }

            for (int i = segments.Length - 2; i >= 1 && last < 0; i--)
            {
                if (string.Equals(segments[i], AssembliesFolderName, StringComparison.OrdinalIgnoreCase))
                {
                    last = i - 1;
                }
            }

            if (last < 1)
            {
                return null;
            }

            string root = string.Join("/", segments, 0, last + 1);
            foreach (string thirdParty in MigrationPaths.ThirdPartyRoots)
            {
                if (string.Equals(root + "/", thirdParty, MigrationPaths.PathComparison))
                {
                    return null;
                }
            }

            return root;
        }

        private void Add(string root)
        {
            foreach (string existing in roots)
            {
                if (string.Equals(existing, root, MigrationPaths.PathComparison))
                {
                    return;
                }
            }

            roots.Add(root);
        }
    }

    /// <summary>
    /// The C# files of a project: every .cs under Assets/ and under the embedded packages in Packages/, skipping what Unity skips
    /// (names starting with '.', ending with '~', named cvs, or with a .tmp extension).
    /// </summary>
    internal static class ProjectSources
    {
        private static readonly string[] Roots = { "Assets", "Packages" };

        /// <summary>
        /// Project paths of the .cs files, sorted ordinally. A folder outside the third-party roots that cannot be listed is an
        /// error: its files would be missing from the plan and from the post-transfer scan.
        /// </summary>
        public static List<string> Enumerate(string projectRoot, List<MigrationFinding> findings)
        {
            return Enumerate(projectRoot, findings, out OdinInstallRoots _);
        }

        /// <summary>The .cs files, and from the same walk the folders Odin is installed in.</summary>
        public static List<string> Enumerate(string projectRoot, List<MigrationFinding> findings, out OdinInstallRoots install)
        {
            List<string> paths = new List<string>();
            List<string> odinFiles = new List<string>();
            Walk(projectRoot, new FileFilter(".cs", paths), odinFiles, true, findings);
            install = OdinInstallRoots.FromFiles(projectRoot, odinFiles);
            return paths;
        }

        /// <summary>
        /// Project paths of the files with the extension under Assets/ and Packages/, sorted ordinally. For report-only scans: a
        /// folder that cannot be listed is a warning.
        /// </summary>
        public static List<string> EnumerateFiles(string projectRoot, string extension, List<MigrationFinding> findings)
        {
            List<string> paths = new List<string>();
            Walk(projectRoot, new FileFilter(extension, paths), null, false, findings);
            return paths;
        }

        /// <summary>The bytes of a project file; null, with an error finding, when it cannot be read.</summary>
        public static byte[] Read(string projectRoot, string projectPath, List<MigrationFinding> findings)
        {
            try
            {
                return File.ReadAllBytes(MigrationPaths.ToAbsolute(projectRoot, projectPath));
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                findings.Add(MigrationFinding.Error(MigrationFindingCodes.ReadFailed, MigrationCategories.Source, $"The file cannot be read: {exception.Message}",
                    projectPath));
                return null;
            }
        }

        /// <summary>Whether Unity imports a file or folder of that name.</summary>
        public static bool IsVisibleToUnity(string name)
        {
            return name.Length > 0 && name[0] != '.' && name[name.Length - 1] != '~' && !string.Equals(name, "cvs", StringComparison.OrdinalIgnoreCase) &&
                   !name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase);
        }

        // Walks Assets/ and Packages/ once, collecting the filter's files and, when odinFiles is given, Odin's assemblies and docs.
        internal static void Walk(string projectRoot, FileFilter filter, List<string> odinFiles, bool listingFailureBlocks, List<MigrationFinding> findings)
        {
            foreach (string root in Roots)
            {
                string absolute = MigrationPaths.ToAbsolute(projectRoot, root);
                if (Directory.Exists(absolute))
                {
                    Walk(absolute, root, filter, odinFiles, listingFailureBlocks, findings);
                }
            }

            filter?.Paths.Sort(StringComparer.Ordinal);
            odinFiles?.Sort(StringComparer.Ordinal);
        }

        private static void Walk(string absoluteFolder, string projectFolder, FileFilter filter, List<string> odinFiles, bool listingFailureBlocks,
            List<MigrationFinding> findings)
        {
            string[] files;
            string[] folders;
            try
            {
                files = Directory.GetFiles(absoluteFolder);
                folders = Directory.GetDirectories(absoluteFolder);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                ReportListingFailure(projectFolder, exception, listingFailureBlocks, findings);
                return;
            }

            foreach (string file in files)
            {
                string name = Path.GetFileName(file);
                if (!IsVisibleToUnity(name))
                {
                    continue;
                }

                if (filter != null && name.EndsWith(filter.Extension, StringComparison.OrdinalIgnoreCase))
                {
                    filter.Paths.Add(projectFolder + "/" + name);
                }
                else if (odinFiles != null && OdinInstallRoots.IsOdinFile(name))
                {
                    odinFiles.Add(projectFolder + "/" + name);
                }
            }

            foreach (string folder in folders)
            {
                string name = Path.GetFileName(folder);
                if (IsVisibleToUnity(name))
                {
                    Walk(folder, projectFolder + "/" + name, filter, odinFiles, listingFailureBlocks, findings);
                }
            }
        }

        // A folder outside the third-party roots holds project code the plan and the post-scan must see, so when the scan feeds
        // them its listing failure is an error. Each folder is reported once, however many walks pass it.
        private static void ReportListingFailure(string projectFolder, Exception exception, bool listingFailureBlocks, List<MigrationFinding> findings)
        {
            bool blocks = listingFailureBlocks && !MigrationPaths.IsThirdParty(projectFolder + "/");
            foreach (MigrationFinding existing in findings)
            {
                if (existing.code == MigrationFindingCodes.ReadFailed && existing.path == projectFolder && (existing.IsError || !blocks))
                {
                    return;
                }
            }

            string message = $"The folder cannot be listed, so its files are not analyzed: {exception.Message}";
            findings.Add(blocks
                ? MigrationFinding.Error(MigrationFindingCodes.ReadFailed, MigrationCategories.Source,
                    message + " The code transfer and its post-scan need every project file; fix the folder's permissions first.", projectFolder)
                : MigrationFinding.Warning(MigrationFindingCodes.ReadFailed, MigrationCategories.Source, message, projectFolder));
        }

        internal sealed class FileFilter
        {
            public FileFilter(string extension, List<string> paths)
            {
                Extension = extension;
                Paths = paths;
            }

            public string Extension { get; }

            public List<string> Paths { get; }
        }
    }
}