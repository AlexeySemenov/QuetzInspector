using System;
using System.Collections.Generic;
using System.Text;

namespace PD.QuetzInspector.Migration.Rewrite
{
    /// <summary>One file the code transfer would write: original and new bytes, their hashes, the edits and the layout facts.</summary>
    internal sealed class PlannedFile
    {
        public PlannedFile(string path, byte[] originalBytes, byte[] newBytes, IReadOnlyList<ByteEdit> edits)
        {
            Path = path;
            OriginalBytes = originalBytes;
            NewBytes = newBytes;
            Edits = edits;
            OriginalHash = SourceLayout.Sha256(originalBytes);
            NewHash = SourceLayout.Sha256(newBytes);
            HasUtf8Bom = SourceLayout.HasUtf8Bom(originalBytes);
            EndsWithLineTerminator = SourceLayout.EndsWithLineTerminator(originalBytes);
            OriginalTerminators = SourceLayout.CountTerminators(originalBytes);
            NewTerminators = SourceLayout.CountTerminators(newBytes);
        }

        /// <summary>Project-relative, forward slashes.</summary>
        public string Path { get; }

        public byte[] OriginalBytes { get; }

        public byte[] NewBytes { get; }

        public string OriginalHash { get; }

        public string NewHash { get; }

        public IReadOnlyList<ByteEdit> Edits { get; }

        public bool HasUtf8Bom { get; }

        public bool EndsWithLineTerminator { get; }

        public TerminatorCounts OriginalTerminators { get; }

        public TerminatorCounts NewTerminators { get; }

        public int CountOf(string rule)
        {
            int count = 0;
            foreach (ByteEdit edit in Edits)
            {
                if (edit.Rule == rule)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>The files a code transfer writes, ordered by path, with edit counts per rule and a hash over the plan.</summary>
    internal sealed class CodeTransferPlan
    {
        private readonly List<PlannedFile> files;
        private readonly Dictionary<string, int> editsPerRule = new Dictionary<string, int>(StringComparer.Ordinal);

        public CodeTransferPlan(IEnumerable<PlannedFile> plannedFiles)
        {
            files = new List<PlannedFile>(plannedFiles);
            files.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
            StringBuilder hashInput = new StringBuilder();
            foreach (PlannedFile file in files)
            {
                hashInput.Append(file.Path).Append('\n').Append(file.NewHash).Append('\n');
                foreach (ByteEdit edit in file.Edits)
                {
                    editsPerRule.TryGetValue(edit.Rule, out int count);
                    editsPerRule[edit.Rule] = count + 1;
                    EditCount++;
                }
            }

            PlanHash = SourceLayout.Sha256(hashInput.ToString());
        }

        public static CodeTransferPlan Empty { get; } = new CodeTransferPlan(Array.Empty<PlannedFile>());

        public IReadOnlyList<PlannedFile> Files => files;

        public int EditCount { get; }

        /// <summary>SHA-256 over every path and new-content hash, in path order.</summary>
        public string PlanHash { get; }

        public IReadOnlyDictionary<string, int> EditsPerRule => editsPerRule;

        public int CountOf(string rule)
        {
            return editsPerRule.TryGetValue(rule, out int count) ? count : 0;
        }

        public PlannedFile Find(string path)
        {
            foreach (PlannedFile file in files)
            {
                if (string.Equals(file.Path, path, MigrationPaths.PathComparison))
                {
                    return file;
                }
            }

            return null;
        }
    }
}