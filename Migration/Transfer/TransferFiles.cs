using System;
using System.IO;
using System.Security;
using PD.QuetzInspector.Migration.Rewrite;

namespace PD.QuetzInspector.Migration.Transfer
{
    /// <summary>How one in-place replacement of a project file ended.</summary>
    internal enum ReplaceOutcome
    {
        /// <summary>The file holds the new bytes, read back and hashed.</summary>
        Replaced,

        /// <summary>The file did not hold the expected bytes, so it was left alone.</summary>
        Changed,

        /// <summary>Reading, writing or the read-back failed; the file may hold anything.</summary>
        Failed
    }

    /// <summary>
    /// Reads, hashes and replaces project files in place, never through a temporary file beside them: the transfer must not
    /// create, move or rename anything Unity would import. Every failure is returned, never thrown.
    /// </summary>
    internal static class TransferFiles
    {
        public static bool IsFileError(Exception exception)
        {
            return exception is IOException || exception is UnauthorizedAccessException || exception is NotSupportedException || exception is ArgumentException ||
                   exception is SecurityException;
        }

        /// <summary>The bytes of a file; false, with the reason, when it is missing or cannot be read.</summary>
        public static bool TryRead(string absolutePath, out byte[] bytes, out string error)
        {
            bytes = null;
            try
            {
                if (!File.Exists(absolutePath))
                {
                    error = "the file does not exist";
                    return false;
                }

                bytes = File.ReadAllBytes(absolutePath);
                error = string.Empty;
                return true;
            }
            catch (Exception exception) when (IsFileError(exception))
            {
                error = exception.Message;
                return false;
            }
        }

        /// <summary>The SHA-256 of a project file; false, with the reason, when it is missing or cannot be read.</summary>
        public static bool TryHash(string projectRoot, string projectPath, out string hash, out string error)
        {
            if (TryRead(MigrationPaths.ToAbsolute(projectRoot, projectPath), out byte[] bytes, out error))
            {
                hash = SourceLayout.Sha256(bytes);
                return true;
            }

            hash = string.Empty;
            return false;
        }

        /// <summary>
        /// Writes <paramref name="bytes"/> over a project file and reads them back. When <paramref name="expectedCurrentHash"/> is
        /// set, the file must hold it first. <paramref name="attempted"/> becomes true once the file may have changed, so a caller
        /// restores it together with the files written before it.
        /// </summary>
        public static ReplaceOutcome TryReplace(string projectRoot, string projectPath, string expectedCurrentHash, byte[] bytes, string expectedNewHash,
            out bool attempted, out string error)
        {
            attempted = false;
            string absolute = MigrationPaths.ToAbsolute(projectRoot, projectPath);
            try
            {
                if (expectedCurrentHash != null)
                {
                    if (!File.Exists(absolute))
                    {
                        error = "the file no longer exists";
                        return ReplaceOutcome.Changed;
                    }

                    string current = SourceLayout.Sha256(File.ReadAllBytes(absolute));
                    if (!string.Equals(current, expectedCurrentHash, StringComparison.Ordinal))
                    {
                        error = $"the file changed on disk (SHA-256 {Short(current)}, expected {Short(expectedCurrentHash)})";
                        return ReplaceOutcome.Changed;
                    }
                }

                attempted = true;
                File.WriteAllBytes(absolute, bytes);
                string written = SourceLayout.Sha256(File.ReadAllBytes(absolute));
                if (!string.Equals(written, expectedNewHash, StringComparison.Ordinal))
                {
                    error = $"the file reads back with SHA-256 {Short(written)} instead of {Short(expectedNewHash)}";
                    return ReplaceOutcome.Failed;
                }
            }
            catch (Exception exception) when (IsFileError(exception))
            {
                error = exception.Message;
                return ReplaceOutcome.Failed;
            }

            error = string.Empty;
            return ReplaceOutcome.Replaced;
        }

        public static string Short(string hash)
        {
            return string.IsNullOrEmpty(hash) ? "-" : hash.Substring(0, Math.Min(10, hash.Length));
        }
    }
}