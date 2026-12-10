using System;
using System.Collections.Generic;
using System.IO;
using PD.QuetzInspector.Editor.Utilities;

namespace PD.QuetzInspector.Migration.Traces
{
    /// <summary>One mention of Sirenix or Odin in a file of the project's git tree.</summary>
    [Serializable]
    internal sealed class TraceHit
    {
        /// <summary>Relative to the project root.</summary>
        public string path;

        /// <summary>Relative to the repository root; what the allow file and the hook match.</summary>
        public string repositoryPath;

        /// <summary>1-based; 0 for a hit on the path itself.</summary>
        public int line;

        public int column;

        /// <summary>Byte offset in the file; -1 for a hit on the path.</summary>
        public int offset;

        public string kind;
        public string traceClass;
        public string snippet;
        public bool allowed;
        public string allowGlob;
        public string allowReason;

        public bool IsPathHit => kind == TraceKinds.Path;
    }

    /// <summary>Which hits a scan looks for.</summary>
    internal enum TraceScanScope
    {
        /// <summary>Every pattern in every listed file, and the paths themselves.</summary>
        All,

        /// <summary>"Sirenix" in .cs files only: the CI check without the full trace scan.</summary>
        CSharpSirenix
    }

    /// <summary>The result of a trace scan; Succeeded is false when the files could not be listed, and then Hits is empty.</summary>
    [Serializable]
    internal sealed class TraceScanResult
    {
        public bool succeeded;
        public string error = string.Empty;
        public string projectRoot = string.Empty;
        public string repositoryRoot = string.Empty;

        /// <summary>The project folder relative to the repository root, with a trailing slash, or empty.</summary>
        public string prefix = string.Empty;

        public int filesListed;
        public int filesRead;
        public int binarySkipped;
        public List<TraceHit> hits = new List<TraceHit>();

        /// <summary>Project paths of files that could not be read, with the reason; they may hide traces, so the scan is not clean.</summary>
        public List<string> unreadable = new List<string>();

        /// <summary>Every listed project path that exists as a file; not serialized, a big tree has tens of thousands.</summary>
        [NonSerialized] public List<string> files = new List<string>();

        public int UnallowedCount
        {
            get
            {
                int count = 0;
                foreach (TraceHit hit in hits)
                {
                    if (!hit.allowed)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        /// <summary>The files were listed and read, and every hit is allowed.</summary>
        public bool IsClean => succeeded && unreadable.Count == 0 && UnallowedCount == 0;

        public List<TraceHit> UnallowedHits()
        {
            List<TraceHit> result = new List<TraceHit>();
            foreach (TraceHit hit in hits)
            {
                if (!hit.allowed)
                {
                    result.Add(hit);
                }
            }

            return result;
        }

        /// <summary>The hits grouped by project path, in scan order.</summary>
        public Dictionary<string, List<TraceHit>> ByFile(bool unallowedOnly)
        {
            Dictionary<string, List<TraceHit>> result = new Dictionary<string, List<TraceHit>>(MigrationPaths.PathComparer);
            foreach (TraceHit hit in hits)
            {
                if (unallowedOnly && hit.allowed)
                {
                    continue;
                }

                if (!result.TryGetValue(hit.path, out List<TraceHit> list))
                {
                    list = new List<TraceHit>();
                    result.Add(hit.path, list);
                }

                list.Add(hit);
            }

            return result;
        }

        /// <summary>
        /// An error per unallowed hit, at most perFileLimit per file plus one summary for the rest; the allowed files as one info each.
        /// A failed scan is one error.
        /// </summary>
        public void ToFindings(List<MigrationFinding> findings, int perFileLimit = 10)
        {
            if (!succeeded)
            {
                findings.Add(MigrationFinding.Error(TraceFindingCodes.ListingFailed, TraceCategories.Traces, $"The trace scan could not list the files: {error}"));
                return;
            }

            foreach (string entry in unreadable)
            {
                findings.Add(MigrationFinding.Error(TraceFindingCodes.ReadFailed, TraceCategories.Traces, $"The file cannot be read, so it may hide traces: {entry}"));
            }

            foreach (KeyValuePair<string, List<TraceHit>> file in ByFile(false))
            {
                List<TraceHit> fileHits = file.Value;
                if (fileHits[0].allowed)
                {
                    findings.Add(MigrationFinding.Info(TraceFindingCodes.TraceAllowed, TraceCategories.Traces,
                        $"{Plural(fileHits.Count, "trace")} allowed by '{fileHits[0].allowGlob}': {fileHits[0].allowReason}", file.Key, fileHits[0].line));
                    continue;
                }

                int shown = Math.Min(perFileLimit, fileHits.Count);
                for (int i = 0; i < shown; i++)
                {
                    TraceHit hit = fileHits[i];
                    findings.Add(MigrationFinding.Error(TraceFindingCodes.TraceFound, TraceCategories.Traces, Describe(hit), hit.path, hit.line, hit.column,
                        hit.snippet));
                }

                if (fileHits.Count > shown)
                {
                    findings.Add(MigrationFinding.Error(TraceFindingCodes.TraceFound, TraceCategories.Traces,
                        $"{Plural(fileHits.Count - shown, "more trace")} in this file ({fileHits[0].traceClass}).", file.Key));
                }
            }
        }

        public static string Describe(TraceHit hit)
        {
            string what;
            switch (hit.kind)
            {
                case TraceKinds.Sirenix:
                    what = "Sirenix is mentioned";
                    break;
                case TraceKinds.Odin:
                    what = "Odin is mentioned";
                    break;
                case TraceKinds.OdinDefine:
                    what = "An ODIN_ symbol is used";
                    break;
                case TraceKinds.SirenixGuid:
                    what = "A GUID of an Odin asset is referenced";
                    break;
                default:
                    what = "The path names Sirenix or Odin";
                    break;
            }

            return $"{what} ({hit.traceClass}).";
        }

        internal static string Plural(int count, string noun)
        {
            return count == 1 ? $"1 {noun}" : $"{count} {noun}s";
        }
    }

    /// <summary>
    /// Scans the git tree of a project folder for Odin traces: 'git ls-files --cached --others --exclude-standard', so tracked and
    /// untracked files but not ignored ones; deleted files and folders (submodules, nested repositories) are skipped. A file whose
    /// first 8000 bytes hold a NUL is binary, as git decides, and only its path is checked. Unity's generated folders, .claude/
    /// and the guard's own two files are never scanned. Read-only; it never throws.
    /// </summary>
    internal static class OdinTraceScan
    {
        public const string HookRelativePath = ".githooks/pre-commit";
        public const int BinarySniffLength = 8000;
        public const int ListTimeoutMilliseconds = 120000;

        private static readonly string[] SkippedFolders = { "Library/", "Temp/", "Logs/", "UserSettings/", "obj/", ".claude/", ".git/" };

        private static readonly string[] BinaryExtensions =
        {
            ".png", ".jpg", ".jpeg", ".tga", ".psd", ".tif", ".tiff", ".exr", ".hdr", ".bmp", ".gif", ".fbx", ".dll", ".so", ".dylib", ".a", ".aar",
            ".jar", ".wav", ".mp3", ".ogg", ".aif", ".aiff", ".ttf", ".otf", ".zip", ".7z", ".gz", ".tgz", ".pdf", ".mp4", ".mov", ".webm", ".bank",
            ".blend", ".max", ".ma", ".mb", ".cubemap", ".dds", ".ktx", ".astc", ".pvr", ".bytes"
        };

        /// <summary>Scans the whole tree; the allow list may be null, and so may the GUIDs (lower-case or not).</summary>
        public static TraceScanResult Run(string projectRoot, ICollection<string> sirenixGuids, TraceAllowList allow)
        {
            return Run(projectRoot, sirenixGuids, allow, TraceScanScope.All);
        }

        public static TraceScanResult Run(string projectRoot, ICollection<string> sirenixGuids, TraceAllowList allow, TraceScanScope scope)
        {
            TraceScanResult result = new TraceScanResult { projectRoot = MigrationPaths.Normalize(projectRoot) };
            if (!TryLocateRepository(projectRoot, out string repositoryRoot, out string prefix, out string error) ||
                !TryListFiles(projectRoot, out List<string> listed, out error))
            {
                result.error = error;
                return result;
            }

            result.succeeded = true;
            result.repositoryRoot = repositoryRoot;
            result.prefix = prefix;
            result.filesListed = listed.Count;
            HashSet<string> guids = NormalizeGuids(sirenixGuids);
            foreach (string path in listed)
            {
                string absolute = MigrationPaths.ToAbsolute(projectRoot, path);
                if (!File.Exists(absolute))
                {
                    continue;
                }

                result.files.Add(path);
                if (scope == TraceScanScope.CSharpSirenix && !MigrationPaths.IsCSharpFile(path))
                {
                    continue;
                }

                string repositoryPath = prefix + path;
                TraceAllowEntry entry = allow?.Match(repositoryPath);
                List<TraceHit> fileHits = new List<TraceHit>();
                if (scope == TraceScanScope.All)
                {
                    AddPathHits(path, fileHits);
                }

                byte[] bytes = null;
                if (!IsBinaryByExtension(path))
                {
                    if (!TryReadText(absolute, out bytes, out bool binary, out error))
                    {
                        if (entry == null)
                        {
                            result.unreadable.Add($"{path} ({error})");
                        }
                    }
                    else if (binary)
                    {
                        result.binarySkipped++;
                    }
                    else
                    {
                        result.filesRead++;
                        ScanBytes(bytes, scope == TraceScanScope.All ? guids : null, scope == TraceScanScope.CSharpSirenix, fileHits);
                    }
                }
                else
                {
                    result.binarySkipped++;
                }

                if (fileHits.Count == 0)
                {
                    continue;
                }

                string traceClass = Classify(path, bytes);
                foreach (TraceHit hit in fileHits)
                {
                    hit.path = path;
                    hit.repositoryPath = repositoryPath;
                    hit.traceClass = traceClass;
                    if (entry != null)
                    {
                        hit.allowed = true;
                        hit.allowGlob = entry.glob;
                        hit.allowReason = entry.reason;
                    }

                    result.hits.Add(hit);
                }
            }

            return result;
        }

        /// <summary>Every hit in a buffer, in order; guids may be null. Offsets, lines and columns refer to the buffer.</summary>
        public static void ScanBytes(byte[] bytes, HashSet<string> guids, bool sirenixOnly, List<TraceHit> hits)
        {
            int start = TraceText.HasUtf8Bom(bytes) ? 3 : 0;
            int line = 1;
            int lineStart = start;
            int hexStart = -1;
            bool checkGuids = guids != null && guids.Count > 0;
            int length = bytes.Length;
            for (int i = start; i <= length; i++)
            {
                byte b = i < length ? bytes[i] : (byte)0;
                if (checkGuids)
                {
                    if (i < length && TraceText.IsHex(b))
                    {
                        if (hexStart < 0)
                        {
                            hexStart = i;
                        }
                    }
                    else if (hexStart >= 0)
                    {
                        if (i - hexStart == 32 && guids.Contains(TraceText.Decode(bytes, hexStart, i).ToLowerInvariant()))
                        {
                            hits.Add(NewHit(bytes, TraceKinds.SirenixGuid, hexStart, line, lineStart));
                        }

                        hexStart = -1;
                    }
                }

                if (i == length)
                {
                    break;
                }

                if (b == (byte)'\n')
                {
                    line++;
                    lineStart = i + 1;
                    continue;
                }

                if ((b == (byte)'S' || b == (byte)'s') && TraceText.MatchesSirenix(bytes, i, length))
                {
                    hits.Add(NewHit(bytes, TraceKinds.Sirenix, i, line, lineStart));
                    i += TraceText.SirenixLength - 1;
                }
                else if (!sirenixOnly && b == (byte)'O')
                {
                    if (TraceText.MatchesOdin(bytes, i, start, length))
                    {
                        hits.Add(NewHit(bytes, TraceKinds.Odin, i, line, lineStart));
                        i += TraceText.OdinLength - 1;
                    }
                    else if (TraceText.MatchesOdinDefine(bytes, i, start, length))
                    {
                        hits.Add(NewHit(bytes, TraceKinds.OdinDefine, i, line, lineStart));
                        i += TraceText.OdinDefineLength - 1;
                    }
                }
            }
        }

        /// <summary>Hits on the path itself: a segment that names Sirenix in any case, or Odin as the content scan reads it.</summary>
        public static void AddPathHits(string path, List<TraceHit> hits)
        {
            if (TraceText.HasSirenix(path) || TraceText.HasOdin(path) || TraceText.HasOdinDefine(path))
            {
                hits.Add(new TraceHit { line = 0, column = 0, offset = -1, kind = TraceKinds.Path, snippet = path });
            }
        }

        /// <summary>
        /// The class of a file with traces: config by name first (the manifest and lock even inside Packages/), then the third-party
        /// roots, the other config files, project settings, C#, text YAML, documents outside Assets/, and anything else.
        /// </summary>
        public static string Classify(string projectPath, byte[] bytes)
        {
            string path = MigrationPaths.Normalize(projectPath);
            string name = FileName(path);
            if (IsManifestOrLock(path))
            {
                return TraceClasses.Config;
            }

            if (MigrationPaths.IsThirdParty(path))
            {
                return TraceClasses.ThirdParty;
            }

            if (IsConfigName(name))
            {
                return TraceClasses.Config;
            }

            if (path.StartsWith("ProjectSettings/", StringComparison.OrdinalIgnoreCase))
            {
                return TraceClasses.ProjectSettings;
            }

            if (MigrationPaths.IsCSharpFile(path))
            {
                return TraceClasses.ProjectCode;
            }

            if (bytes != null && IsYaml(bytes))
            {
                return TraceClasses.YamlAsset;
            }

            if (!path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) && !path.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase))
            {
                return TraceClasses.Doc;
            }

            return TraceClasses.Other;
        }

        public static bool IsManifestOrLock(string projectPath)
        {
            return string.Equals(projectPath, "Packages/manifest.json", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(projectPath, "Packages/packages-lock.json", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsConfigName(string fileName)
        {
            return string.Equals(fileName, ".gitignore", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(fileName, "link.xml", StringComparison.OrdinalIgnoreCase) ||
                   fileName.EndsWith(".rsp", StringComparison.OrdinalIgnoreCase) ||
                   fileName.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase) ||
                   fileName.EndsWith(".asmref", StringComparison.OrdinalIgnoreCase) || IsPlatformDefinesName(fileName);
        }

        public static bool IsPlatformDefinesName(string fileName)
        {
            return fileName.IndexOf("platform_defines", StringComparison.OrdinalIgnoreCase) >= 0 &&
                   fileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>A text Unity YAML file, by its header rather than its extension.</summary>
        public static bool IsYaml(byte[] bytes)
        {
            int start = TraceText.HasUtf8Bom(bytes) ? 3 : 0;
            return bytes.Length >= start + 5 && bytes[start] == (byte)'%' && bytes[start + 1] == (byte)'Y' && bytes[start + 2] == (byte)'A' &&
                   bytes[start + 3] == (byte)'M' && bytes[start + 4] == (byte)'L';
        }

        public static string FileName(string path)
        {
            int slash = path.LastIndexOf('/');
            return slash >= 0 ? path.Substring(slash + 1) : path;
        }

        /// <summary>The repository root (forward slashes) and the project folder inside it, with a trailing slash or empty.</summary>
        public static bool TryLocateRepository(string projectRoot, out string repositoryRoot, out string prefix, out string error)
        {
            repositoryRoot = string.Empty;
            prefix = string.Empty;
            GitResult top = GitRunner.Run(projectRoot, "rev-parse --show-toplevel", GitRunner.DefaultTimeoutMilliseconds);
            if (!top.Succeeded)
            {
                error = DescribeGit("rev-parse --show-toplevel", top);
                return false;
            }

            GitResult show = GitRunner.Run(projectRoot, "rev-parse --show-prefix", GitRunner.DefaultTimeoutMilliseconds);
            if (!show.Succeeded)
            {
                error = DescribeGit("rev-parse --show-prefix", show);
                return false;
            }

            repositoryRoot = MigrationPaths.Normalize(top.StandardOutput.Trim());
            prefix = MigrationPaths.Normalize(show.StandardOutput.Trim());
            error = string.Empty;
            return true;
        }

        /// <summary>Project paths of the tracked and untracked, not ignored, files under the project folder; sorted, without duplicates.</summary>
        public static bool TryListFiles(string projectRoot, out List<string> paths, out string error)
        {
            paths = new List<string>();
            GitResult result = GitRunner.Run(projectRoot, "-c core.quotepath=off ls-files -z --cached --others --exclude-standard", ListTimeoutMilliseconds);
            if (!result.Succeeded)
            {
                error = DescribeGit("ls-files", result);
                return false;
            }

            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string raw in result.StandardOutput.Split('\0'))
            {
                string path = MigrationPaths.Normalize(raw);
                if (path.Length == 0 || path.EndsWith("/", StringComparison.Ordinal) || IsSkipped(path) || !seen.Add(path))
                {
                    continue;
                }

                paths.Add(path);
            }

            paths.Sort(StringComparer.Ordinal);
            error = string.Empty;
            return true;
        }

        /// <summary>The guard's own files and the folders the scan never reads.</summary>
        public static bool IsSkipped(string projectPath)
        {
            if (string.Equals(projectPath, HookRelativePath, StringComparison.Ordinal) ||
                string.Equals(projectPath, TraceAllowList.RelativePath, StringComparison.Ordinal))
            {
                return true;
            }

            foreach (string folder in SkippedFolders)
            {
                if (projectPath.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The GUIDs of the '.meta' files under the given project folders (an Odin install, before it is deleted), lower-case. Only the
        /// 'guid:' line of each '.meta' is read.
        /// </summary>
        public static HashSet<string> CollectGuids(string projectRoot, IEnumerable<string> folders, List<MigrationFinding> findings)
        {
            HashSet<string> guids = new HashSet<string>(StringComparer.Ordinal);
            foreach (string folder in folders)
            {
                string absolute = MigrationPaths.ToAbsolute(projectRoot, folder);
                List<string> metas = new List<string>();
                try
                {
                    if (File.Exists(absolute + ".meta"))
                    {
                        metas.Add(absolute + ".meta");
                    }

                    if (Directory.Exists(absolute))
                    {
                        metas.AddRange(Directory.GetFiles(absolute, "*.meta", SearchOption.AllDirectories));
                    }
                }
                catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
                {
                    findings?.Add(MigrationFinding.Warning(TraceFindingCodes.ReadFailed, TraceCategories.Traces,
                        $"The folder cannot be listed for its GUIDs: {exception.Message}", folder));
                    continue;
                }

                foreach (string meta in metas)
                {
                    string guid = ReadMetaGuid(meta);
                    if (guid != null)
                    {
                        guids.Add(guid);
                    }
                }
            }

            return guids;
        }

        /// <summary>The value of the 'guid:' line of a '.meta' file, lower-case, or null.</summary>
        public static string ReadMetaGuid(string absoluteMetaPath)
        {
            try
            {
                foreach (string line in File.ReadLines(absoluteMetaPath))
                {
                    if (line.StartsWith("guid:", StringComparison.Ordinal))
                    {
                        string guid = line.Substring(5).Trim().ToLowerInvariant();
                        return guid.Length == 32 ? guid : null;
                    }
                }
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                return null;
            }

            return null;
        }

        public static HashSet<string> NormalizeGuids(ICollection<string> guids)
        {
            HashSet<string> result = new HashSet<string>(StringComparer.Ordinal);
            if (guids == null)
            {
                return result;
            }

            foreach (string guid in guids)
            {
                string trimmed = (guid ?? string.Empty).Trim().ToLowerInvariant();
                if (trimmed.Length == 32)
                {
                    result.Add(trimmed);
                }
            }

            return result;
        }

        public static bool IsBinaryByExtension(string path)
        {
            foreach (string extension in BinaryExtensions)
            {
                if (path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The whole file unless its first 8000 bytes hold a NUL; then binary is true and bytes holds only those.</summary>
        public static bool TryReadText(string absolutePath, out byte[] bytes, out bool binary, out string error)
        {
            bytes = null;
            binary = false;
            try
            {
                using (FileStream stream = new FileStream(absolutePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long length = stream.Length;
                    int head = (int)Math.Min(length, BinarySniffLength);
                    byte[] buffer = new byte[head];
                    int read = ReadFully(stream, buffer, 0, head);
                    if (Array.IndexOf(buffer, (byte)0, 0, read) >= 0)
                    {
                        binary = true;
                        bytes = buffer;
                        error = string.Empty;
                        return true;
                    }

                    if (length <= head)
                    {
                        bytes = read == buffer.Length ? buffer : Truncate(buffer, read);
                        error = string.Empty;
                        return true;
                    }

                    byte[] all = new byte[length];
                    Buffer.BlockCopy(buffer, 0, all, 0, read);
                    int total = read + ReadFully(stream, all, read, (int)length - read);
                    bytes = total == all.Length ? all : Truncate(all, total);
                    error = string.Empty;
                    return true;
                }
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is OverflowException ||
                                              exception is OutOfMemoryException)
            {
                error = exception.Message;
                return false;
            }
        }

        private static int ReadFully(Stream stream, byte[] buffer, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int read = stream.Read(buffer, offset + total, count - total);
                if (read <= 0)
                {
                    break;
                }

                total += read;
            }

            return total;
        }

        private static byte[] Truncate(byte[] buffer, int length)
        {
            byte[] result = new byte[length];
            Buffer.BlockCopy(buffer, 0, result, 0, length);
            return result;
        }

        private static TraceHit NewHit(byte[] bytes, string kind, int offset, int line, int lineStart)
        {
            int contentEnd = TraceText.LineContentEndOf(bytes, offset);
            return new TraceHit
            {
                line = line,
                column = TraceText.ColumnOf(bytes, lineStart, offset),
                offset = offset,
                kind = kind,
                snippet = TraceText.Shorten(TraceText.Decode(bytes, lineStart, contentEnd).Trim())
            };
        }

        internal static string DescribeGit(string command, GitResult result)
        {
            string detail = (result.StandardError ?? string.Empty).Trim();
            string ending = result.TimedOut ? "timed out" : $"exited with {result.ExitCode}";
            return detail.Length > 0 ? $"git {command} {ending}: {detail}" : $"git {command} {ending}.";
        }
    }
}