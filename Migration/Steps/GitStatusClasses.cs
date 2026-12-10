using System;
using System.Collections.Generic;
using System.IO;
using PD.QuetzInspector.Migration.Context;
using PD.QuetzInspector.Migration.State;
using PD.QuetzInspector.Migration.Transfer;

namespace PD.QuetzInspector.Migration.Steps
{
    /// <summary>
    /// Sorts git status after the migration into the classes of files the wizard is allowed to change: the rewritten C# files, the
    /// package's manifest and lock, Player Settings, the removed Odin folders, the files the trace cleanup deleted or edited and the
    /// guard's files. Anything else is an unexpected change, and a changed .asset, .prefab, .unity or .meta among them is the red flag
    /// of a lost reference. Two kinds are told apart as noise the editor makes on its own: a change in line endings or whitespace
    /// only, and a dynamic TextMesh Pro font atlas that filled up while text rendered.
    /// </summary>
    internal static class GitStatusClasses
    {
        public const string Code = "rewritten code";
        public const string Package = "package manifest";
        public const string Settings = "player settings";
        public const string OdinRemoved = "odin removed";
        public const string Cleanup = "trace cleanup";
        public const string Guard = "guard";
        public const string LineEndings = "line endings only";
        public const string FontAtlas = "dynamic font atlas";
        public const string Unexpected = "unexpected";

        private static readonly string[] AssetExtensions = { ".asset", ".prefab", ".unity", ".meta", ".mat", ".controller", ".anim", ".playable", ".preset" };

        /// <summary>One "class: XY path" line per entry, and an error finding per unexpected one.</summary>
        public static List<string> Classify(string projectRoot, GitStatus status, MigrationState state, List<MigrationFinding> findings)
        {
            HashSet<string> code = new HashSet<string>(MigrationPaths.PathComparer);
            foreach (TransferredFileRecord file in state.code.files)
            {
                code.Add(file.path);
            }

            HashSet<string> cleanup = new HashSet<string>(state.cleanup.deleted, MigrationPaths.PathComparer);
            cleanup.UnionWith(state.cleanup.edited);
            HashSet<string> guard = new HashSet<string>(state.guard.created, MigrationPaths.PathComparer);
            GitRepository git = new GitRepository(projectRoot);
            List<string> lines = new List<string>();
            foreach (GitStatusEntry entry in status.Entries)
            {
                if (entry.IsIgnored)
                {
                    continue;
                }

                string path = entry.ProjectPath ?? entry.RepositoryPath;
                string kind = Kind(projectRoot, git, entry, path, code, cleanup, guard, state);
                lines.Add($"{kind}: {entry.Code} {path}");
                if (kind == Unexpected)
                {
                    bool asset = IsAssetFile(path);
                    findings.Add(MigrationFinding.Error(StepFindingCodes.UnexpectedChange, StepCategories.GitStatus,
                        asset
                            ? $"An asset or .meta file changed ({entry.Code.Trim()}); the wizard never writes assets, so this may be a lost reference. Find out what changed it."
                            : $"The file changed ({entry.Code.Trim()}) outside the classes of files the migration writes.",
                        path));
                }
                else if (kind == FontAtlas)
                {
                    findings.Add(MigrationFinding.Warning(StepFindingCodes.RenderingNoise, StepCategories.GitStatus,
                        "A dynamic TextMesh Pro font atlas filled up while text was drawn and was saved; this is not the migration. Revert it before the commit.",
                        path));
                }
                else if (kind == Settings)
                {
                    CheckSettingsDiff(git, path, findings);
                }
                else if (kind == LineEndings)
                {
                    findings.Add(MigrationFinding.Info(StepFindingCodes.RenderingNoise, StepCategories.GitStatus,
                        "The file differs only in line endings or whitespace, as the editor writes it; git diff shows nothing.", path));
                }
            }

            return lines;
        }

        private static string Kind(string projectRoot, GitRepository git, GitStatusEntry entry, string path, HashSet<string> code, HashSet<string> cleanup,
            HashSet<string> guard, MigrationState state)
        {
            if (path == null)
            {
                return Unexpected;
            }

            if (guard.Contains(path))
            {
                return Guard;
            }

            if (cleanup.Contains(path))
            {
                return Cleanup;
            }

            if (code.Contains(path) && !entry.IsUntracked)
            {
                return Code;
            }

            if (string.Equals(path, GitRepository.ManifestPath, MigrationPaths.PathComparison) ||
                string.Equals(path, GitRepository.PackagesLockPath, MigrationPaths.PathComparison))
            {
                return Package;
            }

            if (string.Equals(path, DirtyCensus.ProjectSettingsPath, MigrationPaths.PathComparison) && !entry.IsUntracked)
            {
                return Settings;
            }

            bool deleted = entry.WorkTreeStatus == 'D' || entry.IndexStatus == 'D';
            if (deleted && UnderRemovedRoot(path, state.removal.removedRoots))
            {
                return OdinRemoved;
            }

            if (!entry.IsUntracked && !deleted)
            {
                if (git.TryDiffAgainstHead(path, out string diff, out string _) && string.IsNullOrWhiteSpace(diff))
                {
                    return LineEndings;
                }

                if (IsDynamicFontAtlas(projectRoot, path))
                {
                    return FontAtlas;
                }
            }

            return Unexpected;
        }

        // Player Settings may change only in their define lines, and only by losing ODIN_* symbols: each removed line must come back with
        // the same target and the same other symbols in the same order.
        private static void CheckSettingsDiff(GitRepository git, string path, List<MigrationFinding> findings)
        {
            if (!git.TryDiffAgainstHead(path, out string diff, out string error))
            {
                findings.Add(MigrationFinding.Warning(StepFindingCodes.UnexpectedChange, StepCategories.GitStatus, "git diff of Player Settings failed: " + error, path));
                return;
            }

            GitRepository.ReadDiffLines(diff, out List<string> added, out List<string> removed);
            List<string> expected = new List<string>();
            foreach (string line in removed)
            {
                expected.Add(WithoutOdin(line));
            }

            List<string> other = new List<string>();
            foreach (string line in added)
            {
                int index = expected.IndexOf(line);
                if (index >= 0)
                {
                    expected.RemoveAt(index);
                }
                else
                {
                    other.Add("+" + line.Trim());
                }
            }

            foreach (string line in expected)
            {
                // A target left with no symbol at all may lose its line.
                if (!line.TrimEnd().EndsWith(":", StringComparison.Ordinal))
                {
                    other.Add("-" + line.Trim());
                }
            }

            if (other.Count > 0)
            {
                findings.Add(MigrationFinding.Error(StepFindingCodes.UnexpectedChange, StepCategories.GitStatus,
                    "Player Settings changed in more than their ODIN_* defines: " + string.Join("; ", other.GetRange(0, Math.Min(5, other.Count))) +
                    (other.Count > 5 ? $"; and {other.Count - 5} more" : string.Empty), path));
            }
        }

        // "    Standalone: A;ODIN_X;B" -> "    Standalone: A;B"; any other line comes back unchanged.
        private static string WithoutOdin(string line)
        {
            int colon = line.IndexOf(": ", StringComparison.Ordinal);
            if (colon < 0 || line.IndexOf(OdinPresence.DefinePrefix, StringComparison.Ordinal) < 0)
            {
                return line;
            }

            List<string> kept = new List<string>();
            foreach (string symbol in line.Substring(colon + 2).Split(';'))
            {
                if (!OdinPresence.IsOdinDefine(symbol.Trim()))
                {
                    kept.Add(symbol);
                }
            }

            return line.Substring(0, colon + 2) + string.Join(";", kept);
        }

        private static bool UnderRemovedRoot(string path, List<string> roots)
        {
            foreach (string root in roots)
            {
                if (string.Equals(path, root + ".meta", MigrationPaths.PathComparison) ||
                    (path.Length > root.Length && path[root.Length] == '/' && path.StartsWith(root, MigrationPaths.PathComparison)))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsAssetFile(string path)
        {
            foreach (string extension in AssetExtensions)
            {
                if (path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        // A TMP font asset in dynamic atlas mode: m_AtlasPopulationMode 1 in its YAML.
        private static bool IsDynamicFontAtlas(string projectRoot, string path)
        {
            if (!path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            try
            {
                foreach (string line in File.ReadLines(MigrationPaths.ToAbsolute(projectRoot, path)))
                {
                    if (line.TrimStart().StartsWith("m_AtlasPopulationMode:", StringComparison.Ordinal))
                    {
                        return line.Trim().EndsWith(" 1", StringComparison.Ordinal);
                    }
                }
            }
            catch (Exception exception) when (TransferFiles.IsFileError(exception))
            {
                // An unreadable file is not shown to be a font atlas; it stays unexpected.
            }

            return false;
        }
    }
}