using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using PD.QuetzInspector.Migration.Rewrite;
using PD.QuetzInspector.Migration.Transfer;

namespace PD.QuetzInspector.Migration.Traces
{
    /// <summary>One entry of the allow file: a glob over repository paths and why the files it matches may keep their Odin traces.</summary>
    [Serializable]
    internal sealed class TraceAllowEntry
    {
        public string glob;
        public string reason;

        /// <summary>1-based line in the file, 0 for an entry added in memory.</summary>
        public int line;

        public TraceAllowEntry()
        {
        }

        public TraceAllowEntry(string glob, string reason, int line)
        {
            this.glob = glob;
            this.reason = reason;
            this.line = line;
        }
    }

    /// <summary>
    /// The allow file <c>.githooks/quetz-odin-traces.allow</c> at the repository root, read by the trace scan, the CI check and the
    /// pre-commit hook: UTF-8, LF, '#' comments, one <c>&lt;glob&gt;TAB&lt;reason&gt;</c> per line. Globs are relative to the
    /// repository root and case-sensitive, as in a shell 'case': '*' matches any run of characters, '/' included, '?' one character,
    /// '[...]' a set; a glob ending with '/' covers everything below that folder. The lines are kept as read, so a rewrite only appends.
    /// </summary>
    internal sealed class TraceAllowList
    {
        public const string RelativePath = ".githooks/quetz-odin-traces.allow";

        private const string Header =
            "# Odin traces allowed in this repository. Read by .githooks/pre-commit and by the Quetz Inspector trace check.\n" +
            "# One entry per line: <path glob relative to the repository root><TAB><reason>.\n" +
            "# '*' matches any characters, '/' included; '?' one character; a glob ending with '/' covers its folder.\n";

        private readonly List<string> lines = new List<string>();
        private readonly List<TraceAllowEntry> entries = new List<TraceAllowEntry>();

        public IReadOnlyList<TraceAllowEntry> Entries => entries;

        /// <summary>False when the list was parsed from a file; a new list writes the header first.</summary>
        public bool IsNew { get; private set; } = true;

        public static TraceAllowList Empty()
        {
            return new TraceAllowList();
        }

        /// <summary>Parses the file's text; malformed lines are warnings and are kept as they are.</summary>
        public static TraceAllowList Parse(string text, List<MigrationFinding> findings)
        {
            TraceAllowList list = new TraceAllowList { IsNew = false };
            if (string.IsNullOrEmpty(text))
            {
                return list;
            }

            if (text[0] == (char)0xFEFF)
            {
                text = text.Substring(1);
            }

            string[] raw = text.Split('\n');
            int count = raw.Length;
            if (count > 0 && raw[count - 1].Length == 0)
            {
                count--;
            }

            for (int i = 0; i < count; i++)
            {
                string line = raw[i].TrimEnd('\r');
                list.lines.Add(line);
                if (line.Trim().Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                int tab = line.IndexOf('\t');
                string glob = (tab >= 0 ? line.Substring(0, tab) : line).Trim();
                string reason = tab >= 0 ? line.Substring(tab + 1).Trim() : string.Empty;
                if (glob.Length == 0)
                {
                    findings?.Add(MigrationFinding.Warning(TraceFindingCodes.AllowLineInvalid, TraceCategories.Traces,
                        "The allow line has no path glob before its tab and is ignored.", RelativePath, i + 1, 0, TraceText.Shorten(line)));
                    continue;
                }

                if (reason.Length == 0)
                {
                    findings?.Add(MigrationFinding.Warning(TraceFindingCodes.AllowLineInvalid, TraceCategories.Traces,
                        "The allow line gives no reason after a tab; the glob still applies.", RelativePath, i + 1, 0, TraceText.Shorten(line)));
                }

                list.entries.Add(new TraceAllowEntry(glob, reason, i + 1));
            }

            return list;
        }

        /// <summary>Reads the allow file of a repository; a missing file is an empty list. False, with an error, when it cannot be read.</summary>
        public static bool TryLoad(string repositoryRoot, out TraceAllowList list, List<MigrationFinding> findings)
        {
            string absolute = MigrationPaths.ToAbsolute(repositoryRoot, RelativePath);
            if (!File.Exists(absolute))
            {
                list = Empty();
                return true;
            }

            if (!TransferFiles.TryRead(absolute, out byte[] bytes, out string error))
            {
                findings?.Add(MigrationFinding.Error(TraceFindingCodes.AllowFileFailed, TraceCategories.Traces, $"The allow file cannot be read: {error}",
                    RelativePath));
                list = Empty();
                return false;
            }

            list = Parse(new UTF8Encoding(false, false).GetString(bytes), findings);
            return true;
        }

        /// <summary>Appends an entry; false when an entry with the same glob exists already.</summary>
        public bool Add(string glob, string reason)
        {
            string cleanGlob = (glob ?? string.Empty).Trim();
            if (cleanGlob.Length == 0 || Find(cleanGlob) != null)
            {
                return false;
            }

            // A tab or a line break would split the entry; the reason is free text otherwise.
            string cleanReason = (reason ?? string.Empty).Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
            lines.Add(cleanGlob + "\t" + cleanReason);
            entries.Add(new TraceAllowEntry(cleanGlob, cleanReason, 0));
            return true;
        }

        /// <summary>A copy with the entries of another list appended, for the gate after a clean-up.</summary>
        public TraceAllowList With(IEnumerable<TraceAllowEntry> more)
        {
            TraceAllowList copy = new TraceAllowList { IsNew = IsNew };
            copy.lines.AddRange(lines);
            copy.entries.AddRange(entries);
            if (more != null)
            {
                foreach (TraceAllowEntry entry in more)
                {
                    copy.Add(entry.glob, entry.reason);
                }
            }

            return copy;
        }

        public TraceAllowEntry Find(string glob)
        {
            foreach (TraceAllowEntry entry in entries)
            {
                if (string.Equals(entry.glob, glob, StringComparison.Ordinal))
                {
                    return entry;
                }
            }

            return null;
        }

        /// <summary>The first entry whose glob matches a path relative to the repository root, or null.</summary>
        public TraceAllowEntry Match(string repositoryPath)
        {
            string path = MigrationPaths.Normalize(repositoryPath);
            foreach (TraceAllowEntry entry in entries)
            {
                if (GlobMatches(entry.glob, path))
                {
                    return entry;
                }
            }

            return null;
        }

        /// <summary>The file's text: the header when the list is new, then every line, LF-terminated.</summary>
        public string Format()
        {
            StringBuilder text = new StringBuilder();
            if (IsNew)
            {
                text.Append(Header);
            }

            foreach (string line in lines)
            {
                text.Append(line).Append('\n');
            }

            return text.ToString();
        }

        public byte[] ToBytes()
        {
            return new UTF8Encoding(false).GetBytes(Format());
        }

        /// <summary>Writes the file in place and reads it back; the folder is created when missing.</summary>
        public bool TryWrite(string repositoryRoot, out string error)
        {
            byte[] bytes = ToBytes();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(MigrationPaths.ToAbsolute(repositoryRoot, RelativePath)));
            }
            catch (Exception exception) when (TransferFiles.IsFileError(exception))
            {
                error = exception.Message;
                return false;
            }

            ReplaceOutcome outcome = TransferFiles.TryReplace(repositoryRoot, RelativePath, null, bytes, SourceLayout.Sha256(bytes), out bool _, out error);
            if (outcome == ReplaceOutcome.Replaced)
            {
                IsNew = false;
                return true;
            }

            return false;
        }

        /// <summary>A glob that matches exactly this path: '*', '?' and '[' become one-character sets.</summary>
        public static string EscapeGlob(string path)
        {
            StringBuilder glob = new StringBuilder();
            foreach (char c in MigrationPaths.Normalize(path))
            {
                if (c == '*' || c == '?' || c == '[')
                {
                    glob.Append('[').Append(c).Append(']');
                }
                else
                {
                    glob.Append(c);
                }
            }

            return glob.ToString();
        }

        /// <summary>Shell 'case' matching: '*' any run (slashes too), '?' one character, '[set]' with '!' or '^' negation and ranges.</summary>
        public static bool GlobMatches(string glob, string path)
        {
            if (string.IsNullOrEmpty(glob) || path == null)
            {
                return false;
            }

            string pattern = glob.StartsWith("./", StringComparison.Ordinal) ? glob.Substring(2) : glob;
            if (pattern.EndsWith("/", StringComparison.Ordinal))
            {
                pattern += "*";
            }

            return Match(pattern, 0, path, 0);
        }

        private static bool Match(string pattern, int p, string text, int t)
        {
            int starP = -1;
            int starT = -1;
            while (t < text.Length)
            {
                if (p < pattern.Length && pattern[p] == '*')
                {
                    starP = p++;
                    starT = t;
                    continue;
                }

                if (p < pattern.Length && MatchOne(pattern, ref p, text[t]))
                {
                    t++;
                    continue;
                }

                if (starP < 0)
                {
                    return false;
                }

                p = starP + 1;
                t = ++starT;
            }

            while (p < pattern.Length && pattern[p] == '*')
            {
                p++;
            }

            return p == pattern.Length;
        }

        // Matches one pattern element at p against c; advances p past the element when it matches.
        private static bool MatchOne(string pattern, ref int p, char c)
        {
            char head = pattern[p];
            if (head == '?')
            {
                p++;
                return true;
            }

            if (head == '[')
            {
                int close = SetEnd(pattern, p);
                if (close > 0)
                {
                    bool matched = InSet(pattern, p + 1, close, c);
                    if (matched)
                    {
                        p = close + 1;
                    }

                    return matched;
                }
            }

            if (head == c)
            {
                p++;
                return true;
            }

            return false;
        }

        // The index of the ']' closing a set opened at open, or -1 when it is not a set.
        private static int SetEnd(string pattern, int open)
        {
            int i = open + 1;
            if (i < pattern.Length && (pattern[i] == '!' || pattern[i] == '^'))
            {
                i++;
            }

            if (i < pattern.Length && pattern[i] == ']')
            {
                i++;
            }

            while (i < pattern.Length && pattern[i] != ']')
            {
                i++;
            }

            return i < pattern.Length ? i : -1;
        }

        private static bool InSet(string pattern, int start, int close, char c)
        {
            bool negate = start < close && (pattern[start] == '!' || pattern[start] == '^');
            int i = negate ? start + 1 : start;
            bool found = false;
            bool first = true;
            while (i < close)
            {
                char low = pattern[i];
                if (!first && low == ']')
                {
                    break;
                }

                first = false;
                if (i + 2 < close && pattern[i + 1] == '-')
                {
                    if (c >= low && c <= pattern[i + 2])
                    {
                        found = true;
                    }

                    i += 3;
                    continue;
                }

                if (c == low)
                {
                    found = true;
                }

                i++;
            }

            return found != negate;
        }
    }
}