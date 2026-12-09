using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace PD.QuetzInspector.Migration
{
    /// <summary>
    /// Where the migration keeps its files and how project paths are classified. Project paths are relative to the project root
    /// and use forward slashes; the root is always a parameter, so nothing here depends on the editor.
    /// </summary>
    internal static class MigrationPaths
    {
        public const string LibraryFolder = "Library/QuetzInspector/Migration";
        public const string StateFile = LibraryFolder + "/state.json";
        public const string BackupFolder = LibraryFolder + "/backup";
        public const string ReportsFolder = LibraryFolder + "/reports";
        public const string PlayerScriptsFolder = LibraryFolder + "/player-scripts";

        private static readonly string[] ThirdPartyRootPaths =
        {
            "Assets/Plugins/",
            "Assets/ThirdParty/",
            "Assets/Packages/",
            "Assets/Samples/",
            "Packages/"
        };

        /// <summary>Folders whose code the migration reports but never rewrites.</summary>
        public static IReadOnlyList<string> ThirdPartyRoots => ThirdPartyRootPaths;

        /// <summary>Path comparison of the file system: case-insensitive on Windows.</summary>
        public static StringComparison PathComparison { get; } =
            RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        public static StringComparer PathComparer { get; } =
            RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        /// <summary>Forward slashes, no leading "./".</summary>
        public static string Normalize(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }

            string normalized = path.Replace('\\', '/');
            while (normalized.StartsWith("./", StringComparison.Ordinal))
            {
                normalized = normalized.Substring(2);
            }

            return normalized;
        }

        public static bool IsThirdParty(string projectPath)
        {
            string normalized = Normalize(projectPath);
            foreach (string root in ThirdPartyRootPaths)
            {
                if (normalized.StartsWith(root, PathComparison))
                {
                    return true;
                }
            }

            return false;
        }

        public static bool IsCSharpFile(string projectPath)
        {
            return !string.IsNullOrEmpty(projectPath) && projectPath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The absolute path, with forward slashes, of a project-relative path.</summary>
        public static string ToAbsolute(string projectRoot, string projectPath)
        {
            return Normalize(Path.Combine(projectRoot, Normalize(projectPath)));
        }

        /// <summary>The project-relative path of an absolute path inside the project root; false for a path outside it.</summary>
        public static bool TryGetProjectPath(string projectRoot, string absolutePath, out string projectPath)
        {
            projectPath = null;
            if (string.IsNullOrEmpty(projectRoot) || string.IsNullOrEmpty(absolutePath))
            {
                return false;
            }

            string root = Normalize(projectRoot).TrimEnd('/') + "/";
            string full = Normalize(absolutePath);
            if (!full.StartsWith(root, PathComparison) || full.Length == root.Length)
            {
                return false;
            }

            projectPath = full.Substring(root.Length);
            return true;
        }
    }
}