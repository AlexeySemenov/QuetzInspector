using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using PD.QuetzInspector.Migration.Context;
using PD.QuetzInspector.Migration.Rewrite;

namespace PD.QuetzInspector.Migration.State
{
    /// <summary>
    /// A verified code transfer that is not committed yet: git lists some of its files as changed while they still hold the bytes
    /// the transfer wrote. A new transfer would replace its record, and with it the only way the wizard can roll it back, so a new
    /// transfer waits until the person commits this one or rolls it back. Once committed, the files are clean in git and nothing
    /// waits; once rolled back, they hold their original bytes.
    /// </summary>
    internal static class UncommittedTransfer
    {
        private const int ListedFiles = 5;

        /// <summary>The files of a verified transfer that git lists as changed and that still hold their written bytes; empty when none do.</summary>
        public static List<string> Find(string projectRoot, CodeTransferRecord record, GitStatus status)
        {
            List<string> files = new List<string>();
            if (record == null || status == null || record.phase != CodeTransferPhases.Verified)
            {
                return files;
            }

            HashSet<string> changed = new HashSet<string>(MigrationPaths.PathComparer);
            foreach (GitStatusEntry entry in status.Entries)
            {
                if (entry.IsTrackedChange && entry.ProjectPath != null)
                {
                    changed.Add(entry.ProjectPath);
                }
            }

            foreach (TransferredFileRecord file in record.files)
            {
                if (changed.Contains(file.path) && HoldsWrittenBytes(projectRoot, file))
                {
                    files.Add(file.path);
                }
            }

            return files;
        }

        /// <summary>The error that refuses a new transfer while <paramref name="files"/> are not committed.</summary>
        public static MigrationFinding Describe(CodeTransferRecord record, List<string> files, string category)
        {
            string listed = string.Join(", ", files.GetRange(0, Math.Min(ListedFiles, files.Count)));
            string more = files.Count > ListedFiles ? $" and {(files.Count - ListedFiles).ToString(CultureInfo.InvariantCulture)} more" : string.Empty;
            return MigrationFinding.Error(MigrationFindingCodes.PendingGate, category,
                $"The code transfer {record.runId} is verified but not committed: git lists {files.Count.ToString(CultureInfo.InvariantCulture)} of its files " +
                $"as changed with the bytes it wrote ({listed}{more}). Commit it, or roll it back, before a new transfer; a new one would replace its " +
                "record and the wizard could no longer roll it back.", MigrationPaths.StateFile);
        }

        private static bool HoldsWrittenBytes(string projectRoot, TransferredFileRecord file)
        {
            try
            {
                string path = MigrationPaths.ToAbsolute(projectRoot, file.path);
                return File.Exists(path) && string.Equals(SourceLayout.Sha256(File.ReadAllBytes(path)), file.writtenHash, StringComparison.Ordinal);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException ||
                                              exception is NotSupportedException)
            {
                // A file that cannot be read cannot be shown to hold the transfer's bytes; rollback reports it as a conflict.
                return false;
            }
        }
    }
}