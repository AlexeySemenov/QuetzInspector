using System;
using System.Collections.Generic;
using System.Text;
using PD.QuetzInspector.Migration.Rewrite;

namespace PD.QuetzInspector.Migration.Traces
{
    /// <summary>A file or folder the clean-up deletes, with every file that goes with it (its '.meta' included) for the caller's backup.</summary>
    [Serializable]
    internal sealed class TraceDeletion
    {
        /// <summary>Project-relative path of the file or folder.</summary>
        public string path;

        public bool isFolder;
        public string rule;
        public string reason;

        /// <summary>Project-relative paths of every file on disk the deletion removes, the '.meta' files included; sorted.</summary>
        public List<string> files = new List<string>();

        /// <summary>The '.meta' beside the file or folder, which goes with it.</summary>
        public string MetaPath => path + ".meta";
    }

    /// <summary>One edit of a planned file, for reports and the window.</summary>
    [Serializable]
    internal sealed class TraceEditRecord
    {
        public string path;
        public string rule;
        public int line;
        public string before;
        public string after;
    }

    /// <summary>
    /// What the clean-up would do: deletions, byte-exact edits per file (with rules and lines), the default exceptions it proposes for
    /// the allow file, and findings: the planned work as info, wording to review as warnings, and what a person must decide as errors.
    /// Built by <see cref="OdinTraceCleanup.Plan"/>; nothing is written until <see cref="OdinTraceCleanup.Apply"/>.
    /// </summary>
    internal sealed class TraceCleanupPlan
    {
        public TraceCleanupPlan(string projectRoot, TraceScanResult scan)
        {
            ProjectRoot = MigrationPaths.Normalize(projectRoot);
            Scan = scan;
        }

        public string ProjectRoot { get; }

        /// <summary>The scan the plan was made from.</summary>
        public TraceScanResult Scan { get; }

        public List<TraceDeletion> Deletions { get; } = new List<TraceDeletion>();

        /// <summary>The files to rewrite in place, sorted by path; original and new bytes with their hashes.</summary>
        public List<PlannedFile> Edits { get; } = new List<PlannedFile>();

        /// <summary>Allow entries the plan proposes: third-party files and history records, each with its reason.</summary>
        public List<TraceAllowEntry> DefaultExceptions { get; } = new List<TraceAllowEntry>();

        public List<MigrationFinding> Findings { get; } = new List<MigrationFinding>();

        public bool HasWork => Deletions.Count > 0 || Edits.Count > 0;

        /// <summary>Traces remain that only a person can resolve: edit the files, or accept them into the allow file.</summary>
        public bool NeedsPerson
        {
            get
            {
                foreach (MigrationFinding finding in Findings)
                {
                    if (finding.IsError)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        public int EditCount
        {
            get
            {
                int count = 0;
                foreach (PlannedFile file in Edits)
                {
                    count += file.Edits.Count;
                }

                return count;
            }
        }

        /// <summary>True when the plan rewrites Packages/manifest.json, so the caller lets the Package Manager resolve afterwards.</summary>
        public bool ChangesManifest
        {
            get
            {
                foreach (PlannedFile file in Edits)
                {
                    if (string.Equals(file.Path, "Packages/manifest.json", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        /// <summary>Every project path Apply writes or deletes, sorted and unique: what the caller backs up first.</summary>
        public List<string> TouchedPaths()
        {
            SortedSet<string> paths = new SortedSet<string>(StringComparer.Ordinal);
            foreach (PlannedFile file in Edits)
            {
                paths.Add(file.Path);
            }

            foreach (TraceDeletion deletion in Deletions)
            {
                foreach (string file in deletion.files)
                {
                    paths.Add(file);
                }
            }

            return new List<string>(paths);
        }

        /// <summary>Every edit as a record: rule, line, the text before and after.</summary>
        public List<TraceEditRecord> EditRecords()
        {
            List<TraceEditRecord> records = new List<TraceEditRecord>();
            foreach (PlannedFile file in Edits)
            {
                foreach (ByteEdit edit in file.Edits)
                {
                    records.Add(new TraceEditRecord { path = file.Path, rule = edit.Rule, line = edit.Line, before = edit.Before, after = edit.After });
                }
            }

            return records;
        }

        /// <summary>The allow list the gate after Apply uses: the current one plus the default exceptions.</summary>
        public TraceAllowList AllowAfter(TraceAllowList current)
        {
            return (current ?? TraceAllowList.Empty()).With(DefaultExceptions);
        }

        /// <summary>SHA-256 over the deletions and the new bytes of every edit, so a caller can tell that a later plan is the same one.</summary>
        public string Hash()
        {
            StringBuilder input = new StringBuilder();
            foreach (TraceDeletion deletion in Deletions)
            {
                input.Append("delete ").Append(deletion.path).Append('\n');
            }

            foreach (PlannedFile file in Edits)
            {
                input.Append("edit ").Append(file.Path).Append(' ').Append(file.OriginalHash).Append(' ').Append(file.NewHash).Append('\n');
            }

            return SourceLayout.Sha256(input.ToString());
        }
    }

    /// <summary>How Apply ended. Written and Deleted list what changed on disk; Succeeded is false when anything failed.</summary>
    internal sealed class TraceCleanupResult
    {
        public bool Succeeded { get; set; }

        public List<string> Written { get; } = new List<string>();

        public List<string> Deleted { get; } = new List<string>();

        public bool ManifestChanged { get; set; }

        public List<MigrationFinding> Findings { get; } = new List<MigrationFinding>();
    }
}