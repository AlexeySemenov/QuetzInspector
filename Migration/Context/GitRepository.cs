using System;
using System.Collections.Generic;
using System.Text;
using PD.QuetzInspector.Editor.Utilities;
using PD.QuetzInspector.Migration.Rewrite;

namespace PD.QuetzInspector.Migration.Context
{
    /// <summary>One entry of 'git status --porcelain=v1 -z': the two status letters and the paths, relative to the repository and to the project.</summary>
    internal sealed class GitStatusEntry
    {
        public GitStatusEntry(char indexStatus, char workTreeStatus, string repositoryPath, string originalRepositoryPath, string projectPath, string originalProjectPath)
        {
            IndexStatus = indexStatus;
            WorkTreeStatus = workTreeStatus;
            RepositoryPath = repositoryPath;
            OriginalRepositoryPath = originalRepositoryPath;
            ProjectPath = projectPath;
            OriginalProjectPath = originalProjectPath;
        }

        public char IndexStatus { get; }

        public char WorkTreeStatus { get; }

        /// <summary>Relative to the repository root.</summary>
        public string RepositoryPath { get; }

        /// <summary>The source of a rename or copy, or null.</summary>
        public string OriginalRepositoryPath { get; }

        /// <summary>Relative to the project root, or null for a path outside the project folder.</summary>
        public string ProjectPath { get; }

        public string OriginalProjectPath { get; }

        public bool IsUntracked => IndexStatus == '?';

        public bool IsIgnored => IndexStatus == '!';

        /// <summary>A change to a tracked file, staged or not.</summary>
        public bool IsTrackedChange => !IsUntracked && !IsIgnored;

        public string Code => new string(new[] { IndexStatus, WorkTreeStatus });

        public string DisplayPath => ProjectPath ?? RepositoryPath;

        public override string ToString()
        {
            return OriginalRepositoryPath != null ? $"{Code} {RepositoryPath} <- {OriginalRepositoryPath}" : $"{Code} {RepositoryPath}";
        }
    }

    /// <summary>The working-tree status: git's raw porcelain output, its hash and the parsed entries.</summary>
    internal sealed class GitStatus
    {
        public GitStatus(string raw, IReadOnlyList<GitStatusEntry> entries)
        {
            Raw = raw ?? string.Empty;
            Hash = SourceLayout.Sha256(Raw);
            Entries = entries;
        }

        public string Raw { get; }

        /// <summary>SHA-256 of the raw output; two equal hashes mean the same status.</summary>
        public string Hash { get; }

        public IReadOnlyList<GitStatusEntry> Entries { get; }

        public int UntrackedCount
        {
            get
            {
                int count = 0;
                foreach (GitStatusEntry entry in Entries)
                {
                    if (entry.IsUntracked)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        /// <summary>One "XY path" line per entry, for state and reports.</summary>
        public List<string> Describe()
        {
            List<string> lines = new List<string>(Entries.Count);
            foreach (GitStatusEntry entry in Entries)
            {
                lines.Add(entry.ToString());
            }

            return lines;
        }
    }

    /// <summary>What git says about the repository that holds the project; Error is empty when every command succeeded.</summary>
    internal sealed class GitSnapshot
    {
        public bool IsRepository { get; set; }

        public string Error { get; set; } = string.Empty;

        /// <summary>The project folder relative to the repository root, with a trailing slash, or empty.</summary>
        public string Prefix { get; set; } = string.Empty;

        public string Head { get; set; } = string.Empty;

        public string Branch { get; set; } = string.Empty;

        public bool IsDetachedHead { get; set; }

        public GitStatus Status { get; set; }

        /// <summary>
        /// The diff of Packages/manifest.json against HEAD, staged and unstaged changes together, ignoring whitespace; empty when
        /// it is unchanged.
        /// </summary>
        public string ManifestDiff { get; set; } = string.Empty;
    }

    /// <summary>
    /// Read-only git queries for the repository that holds a project, through GitRunner. Status runs with --no-optional-locks, so
    /// polling it never takes the index lock or rewrites the index.
    /// </summary>
    internal sealed class GitRepository
    {
        public const string ManifestPath = "Packages/manifest.json";
        public const string PackagesLockPath = "Packages/packages-lock.json";
        public const int QueryTimeoutMilliseconds = 10000;
        public const int StatusTimeoutMilliseconds = 60000;

        public GitRepository(string projectRoot)
        {
            ProjectRoot = MigrationPaths.Normalize(projectRoot);
        }

        public string ProjectRoot { get; }

        /// <summary>Every query at once; failures end up in the snapshot's Error, never as exceptions.</summary>
        public GitSnapshot Read()
        {
            GitSnapshot snapshot = new GitSnapshot();
            if (!TryGetPrefix(out string prefix, out string error))
            {
                snapshot.Error = error;
                return snapshot;
            }

            snapshot.IsRepository = true;
            snapshot.Prefix = prefix;
            List<string> errors = new List<string>();
            if (TryGetHead(out string head, out error))
            {
                snapshot.Head = head;
            }
            else
            {
                errors.Add(error);
            }

            if (TryGetBranch(out string branch, out bool detached, out error))
            {
                snapshot.Branch = branch;
                snapshot.IsDetachedHead = detached;
            }
            else
            {
                errors.Add(error);
            }

            if (TryGetStatus(prefix, out GitStatus status, out error))
            {
                snapshot.Status = status;
                foreach (GitStatusEntry entry in status.Entries)
                {
                    if (entry.IsTrackedChange && string.Equals(entry.ProjectPath, ManifestPath, MigrationPaths.PathComparison))
                    {
                        if (TryDiffAgainstHead(ManifestPath, out string diff, out error))
                        {
                            snapshot.ManifestDiff = diff;
                        }
                        else
                        {
                            errors.Add(error);
                        }
                    }
                }
            }
            else
            {
                errors.Add(error);
            }

            snapshot.Error = string.Join(" ", errors);
            return snapshot;
        }

        /// <summary>The project folder relative to the repository root; false when the project is not inside a git work tree.</summary>
        public bool TryGetPrefix(out string prefix, out string error)
        {
            GitResult result = Run("rev-parse --show-prefix", QueryTimeoutMilliseconds);
            prefix = result.Succeeded ? result.StandardOutput.Trim() : string.Empty;
            error = result.Succeeded ? string.Empty : Describe("rev-parse --show-prefix", result);
            return result.Succeeded;
        }

        public bool TryGetHead(out string head, out string error)
        {
            GitResult result = Run("rev-parse --verify HEAD", QueryTimeoutMilliseconds);
            head = result.Succeeded ? result.StandardOutput.Trim() : string.Empty;
            error = result.Succeeded ? string.Empty : Describe("rev-parse HEAD", result);
            return result.Succeeded;
        }

        /// <summary>The checked-out branch; detached is true, with an empty branch, when HEAD names no branch.</summary>
        public bool TryGetBranch(out string branch, out bool detached, out string error)
        {
            GitResult result = Run("symbolic-ref -q --short HEAD", QueryTimeoutMilliseconds);
            branch = string.Empty;
            detached = false;
            error = string.Empty;
            if (result.Succeeded)
            {
                branch = result.StandardOutput.Trim();
                return true;
            }

            // symbolic-ref -q exits with 1 and prints nothing when HEAD is detached.
            if (result.ExitCode == 1 && !result.TimedOut)
            {
                detached = true;
                return true;
            }

            error = Describe("symbolic-ref HEAD", result);
            return false;
        }

        public bool TryGetStatus(string prefix, out GitStatus status, out string error)
        {
            GitResult result = Run("--no-optional-locks status --porcelain=v1 -z --untracked-files=all", StatusTimeoutMilliseconds);
            if (!result.Succeeded)
            {
                status = null;
                error = Describe("status", result);
                return false;
            }

            status = new GitStatus(result.StandardOutput, ParsePorcelain(result.StandardOutput, prefix));
            error = string.Empty;
            return true;
        }

        /// <summary>
        /// The diff of one project path between HEAD and the working tree, so staged changes count too. Whitespace-only changes
        /// are ignored, and external diff drivers, text conversion and colour are off, so the output is always a plain unified diff.
        /// </summary>
        public bool TryDiffAgainstHead(string projectPath, out string diff, out string error)
        {
            GitResult result = Run($"--no-optional-locks diff --no-color --no-ext-diff --no-textconv --ignore-all-space HEAD -- \"{projectPath}\"",
                QueryTimeoutMilliseconds);
            diff = result.Succeeded ? result.StandardOutput : string.Empty;
            error = result.Succeeded ? string.Empty : Describe("diff", result);
            return result.Succeeded;
        }

        /// <summary>
        /// Parses NUL-separated porcelain v1 output. Paths are relative to the repository root; the prefix (the project folder
        /// inside the repository) maps them to project paths.
        /// </summary>
        public static List<GitStatusEntry> ParsePorcelain(string raw, string prefix)
        {
            List<GitStatusEntry> entries = new List<GitStatusEntry>();
            if (string.IsNullOrEmpty(raw))
            {
                return entries;
            }

            string[] records = raw.Split('\0');
            for (int i = 0; i < records.Length; i++)
            {
                string record = records[i];
                if (record.Length < 4 || record[2] != ' ')
                {
                    continue;
                }

                char x = record[0];
                char y = record[1];
                string path = record.Substring(3);
                string original = null;
                if ((x == 'R' || x == 'C' || y == 'R' || y == 'C') && i + 1 < records.Length)
                {
                    original = records[++i];
                }

                entries.Add(new GitStatusEntry(x, y, path, original, ToProjectPath(path, prefix), original != null ? ToProjectPath(original, prefix) : null));
            }

            return entries;
        }

        /// <summary>The number of added and removed lines of a unified diff, headers excluded.</summary>
        public static void CountDiffLines(string diff, out int added, out int removed)
        {
            ReadDiffLines(diff, out List<string> addedLines, out List<string> removedLines);
            added = addedLines.Count;
            removed = removedLines.Count;
        }

        /// <summary>The added and removed lines of a unified diff, without their '+' or '-' and line terminator; headers excluded.</summary>
        public static void ReadDiffLines(string diff, out List<string> added, out List<string> removed)
        {
            added = new List<string>();
            removed = new List<string>();
            if (string.IsNullOrEmpty(diff))
            {
                return;
            }

            bool inHunk = false;
            foreach (string raw in diff.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.StartsWith("diff ", StringComparison.Ordinal))
                {
                    inHunk = false;
                }
                else if (line.StartsWith("@@", StringComparison.Ordinal))
                {
                    inHunk = true;
                }
                else if (inHunk && line.StartsWith("+", StringComparison.Ordinal))
                {
                    added.Add(line.Substring(1));
                }
                else if (inHunk && line.StartsWith("-", StringComparison.Ordinal))
                {
                    removed.Add(line.Substring(1));
                }
            }
        }

        private static string ToProjectPath(string repositoryPath, string prefix)
        {
            if (string.IsNullOrEmpty(prefix))
            {
                return repositoryPath;
            }

            return repositoryPath.StartsWith(prefix, MigrationPaths.PathComparison) ? repositoryPath.Substring(prefix.Length) : null;
        }

        private GitResult Run(string arguments, int timeoutMilliseconds)
        {
            return GitRunner.Run(ProjectRoot, arguments, timeoutMilliseconds);
        }

        private static string Describe(string command, GitResult result)
        {
            StringBuilder message = new StringBuilder("git ").Append(command);
            message.Append(result.TimedOut ? " timed out" : $" exited with {result.ExitCode}");
            string detail = (result.StandardError ?? string.Empty).Trim();
            if (detail.Length > 0)
            {
                message.Append(": ").Append(detail);
            }

            return message.Append('.').ToString();
        }
    }
}