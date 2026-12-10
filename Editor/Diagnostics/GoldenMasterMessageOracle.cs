using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>One expected message: where it belongs, its place in the node's drawn order and the recorded text.</summary>
    internal sealed class GoldenMasterMessageRow
    {
        public int Line;
        public string Entry;
        public string Pass;
        public string Path;
        public int Ordinal;
        public string Message;
        public int Hits;
        public Regex EntryPattern;
    }

    /// <summary>One record whose recorded messages differ from the oracle's rows (or that the rows name but the dump lacks).</summary>
    internal sealed class GoldenMasterMessageMismatch
    {
        public string Entry;
        public string Pass;
        public string Path;
        public string Expected;
        public string Actual;
    }

    /// <summary>What the message check found.</summary>
    internal sealed class GoldenMasterMessageResult
    {
        public int CoveredEntries;
        public int RecordsWithMessages;
        public int Rows;
        public readonly List<GoldenMasterMessageMismatch> Mismatches = new List<GoldenMasterMessageMismatch>();
        public readonly List<GoldenMasterMessageRow> StaleRows = new List<GoldenMasterMessageRow>();
    }

    /// <summary>
    /// The expected-text oracle of the messages a Quetz dump records (GoldenMaster.md, Messages): a UTF-8 TSV of <c>cover</c>
    /// lines naming the entries the check covers and rows <c>entry glob, pass (default|expanded|*), path, ordinal, kind, Severity, text,
    /// source</c>, with <c>#</c> comments and <c>\n</c> for a line break in a text. Globs match an entry's key or type as in the allowlist.
    /// For every covered entry, pass and record, the recorded messages must equal that record's rows in ordinal order; a record without rows
    /// must record none, and a row whose record is missing is a mismatch. A row no covered entry uses is stale. The Python gate oracle
    /// runs the same check.
    /// </summary>
    internal sealed class GoldenMasterMessageOracle
    {
        private static readonly string[] Passes = { "default", "expanded" };

        private readonly List<Regex> covers = new List<Regex>();
        private readonly List<GoldenMasterMessageRow> rows = new List<GoldenMasterMessageRow>();

        public readonly List<string> Errors = new List<string>();

        public static GoldenMasterMessageOracle Load(string path)
        {
            GoldenMasterMessageOracle oracle = new GoldenMasterMessageOracle();
            string[] lines;
            try
            {
                lines = File.ReadAllLines(path, Encoding.UTF8);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException ||
                exception is NotSupportedException)
            {
                oracle.Errors.Add($"cannot read {path}: {exception.Message}");
                return oracle;
            }

            for (int i = 0; i < lines.Length; i++)
            {
                oracle.Parse(lines[i], i + 1);
            }

            return oracle;
        }

        /// <summary>Checks the Quetz entries (all of them, whatever the compare's scope) in key order.</summary>
        public GoldenMasterMessageResult Check(IDictionary<string, GoldenMasterEntry> entries, IEnumerable<string> order)
        {
            GoldenMasterMessageResult result = new GoldenMasterMessageResult { Rows = rows.Count };
            List<string> covered = new List<string>();
            foreach (string key in order)
            {
                if (IsCovered(key, entries[key].type))
                {
                    covered.Add(key);
                }
            }

            covered.Sort(StringComparer.Ordinal);
            result.CoveredEntries = covered.Count;
            foreach (string key in covered)
            {
                GoldenMasterEntry entry = entries[key];
                CheckPass(result, key, entry.type, Passes[0], entry.properties);
                CheckPass(result, key, entry.type, Passes[1], entry.expanded);
            }

            result.Mismatches.Sort(CompareMismatches);
            foreach (GoldenMasterMessageRow row in rows)
            {
                if (row.Hits == 0)
                {
                    result.StaleRows.Add(row);
                }
            }

            return result;
        }

        /// <summary>A record's messages as one comparable line.</summary>
        public static string Join(IList<string> messages)
        {
            return messages == null || messages.Count == 0 ? "[]" : "[" + string.Join(" || ", messages) + "]";
        }

        private void CheckPass(GoldenMasterMessageResult result, string key, string type, string pass, List<GoldenMasterProperty> records)
        {
            Dictionary<string, List<GoldenMasterMessageRow>> expected = new Dictionary<string, List<GoldenMasterMessageRow>>(StringComparer.Ordinal);
            foreach (GoldenMasterMessageRow row in rows)
            {
                if ((row.Pass == "*" || row.Pass == pass) && (row.EntryPattern.IsMatch(key) || row.EntryPattern.IsMatch(type ?? string.Empty)))
                {
                    row.Hits++;
                    if (!expected.TryGetValue(row.Path, out List<GoldenMasterMessageRow> list))
                    {
                        list = new List<GoldenMasterMessageRow>();
                        expected.Add(row.Path, list);
                    }

                    list.Add(row);
                }
            }

            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            if (records != null)
            {
                foreach (GoldenMasterProperty record in records)
                {
                    string path = record.path ?? string.Empty;
                    if (!seen.Add(path))
                    {
                        continue;
                    }

                    string[] actual = record.messages ?? Array.Empty<string>();
                    if (actual.Length > 0)
                    {
                        result.RecordsWithMessages++;
                    }

                    List<string> wanted = Wanted(expected, path);
                    if (!Same(wanted, actual))
                    {
                        result.Mismatches.Add(new GoldenMasterMessageMismatch { Entry = key, Pass = pass, Path = path, Expected = Join(wanted), Actual = Join(actual) });
                    }
                }
            }

            List<string> missing = new List<string>();
            foreach (string path in expected.Keys)
            {
                if (!seen.Contains(path))
                {
                    missing.Add(path);
                }
            }

            missing.Sort(StringComparer.Ordinal);
            foreach (string path in missing)
            {
                result.Mismatches.Add(new GoldenMasterMessageMismatch { Entry = key, Pass = pass, Path = path, Expected = Join(Wanted(expected, path)), Actual = "record missing" });
            }
        }

        private static List<string> Wanted(Dictionary<string, List<GoldenMasterMessageRow>> expected, string path)
        {
            List<string> wanted = new List<string>();
            if (!expected.TryGetValue(path, out List<GoldenMasterMessageRow> list))
            {
                return wanted;
            }

            List<GoldenMasterMessageRow> sorted = new List<GoldenMasterMessageRow>(list);
            sorted.Sort((a, b) => a.Ordinal != b.Ordinal ? a.Ordinal.CompareTo(b.Ordinal) : a.Line.CompareTo(b.Line));
            foreach (GoldenMasterMessageRow row in sorted)
            {
                wanted.Add(row.Message);
            }

            return wanted;
        }

        private static bool Same(List<string> wanted, string[] actual)
        {
            if (wanted.Count != actual.Length)
            {
                return false;
            }

            for (int i = 0; i < actual.Length; i++)
            {
                if (!string.Equals(wanted[i], actual[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        private static int CompareMismatches(GoldenMasterMessageMismatch a, GoldenMasterMessageMismatch b)
        {
            int byEntry = string.CompareOrdinal(a.Entry, b.Entry);
            if (byEntry != 0)
            {
                return byEntry;
            }

            int byPass = string.CompareOrdinal(a.Pass, b.Pass);
            return byPass != 0 ? byPass : string.CompareOrdinal(a.Path, b.Path);
        }

        private bool IsCovered(string key, string type)
        {
            foreach (Regex cover in covers)
            {
                if (cover.IsMatch(key) || cover.IsMatch(type ?? string.Empty))
                {
                    return true;
                }
            }

            return false;
        }

        private void Parse(string raw, int number)
        {
            string line = raw.TrimEnd('\r', '\n');
            if (line.Trim().Length == 0 || line.TrimStart().StartsWith("#", StringComparison.Ordinal))
            {
                return;
            }

            string[] parts = line.Split('\t');
            string lineText = number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (parts[0] == "cover")
            {
                if (parts.Length < 2 || parts[1].Length == 0)
                {
                    Errors.Add($"line {lineText}: cover without an entry glob");
                    return;
                }

                covers.Add(GoldenMasterAllowlist.Glob(parts[1]));
                return;
            }

            if (parts.Length < 7 || !IsPass(parts[1]) || !int.TryParse(parts[3], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out int ordinal) || !IsKind(parts[4]) || !IsSeverity(parts[5]))
            {
                Errors.Add($"line {lineText}: bad row");
                return;
            }

            rows.Add(new GoldenMasterMessageRow
            {
                Line = number,
                Entry = parts[0],
                Pass = parts[1],
                Path = parts[2],
                Ordinal = ordinal,
                Message = parts[4] + "|" + parts[5] + "|" + Unescape(parts[6]),
                EntryPattern = GoldenMasterAllowlist.Glob(parts[0])
            });
        }

        private static bool IsPass(string pass)
        {
            return pass == "default" || pass == "expanded" || pass == "*";
        }

        private static bool IsKind(string kind)
        {
            return kind == "info" || kind == "validation" || kind == "fault";
        }

        private static bool IsSeverity(string severity)
        {
            return severity == "None" || severity == "Info" || severity == "Warning" || severity == "Error";
        }

        /// <summary><c>\n</c>, <c>\t</c> and <c>\\</c> to their characters; any other backslash stays.</summary>
        private static string Unescape(string text)
        {
            if (text.IndexOf('\\') < 0)
            {
                return text;
            }

            StringBuilder builder = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\\' && i + 1 < text.Length && (text[i + 1] == 'n' || text[i + 1] == 't' || text[i + 1] == '\\'))
                {
                    char next = text[++i];
                    builder.Append(next == 'n' ? '\n' : next == 't' ? '\t' : '\\');
                    continue;
                }

                builder.Append(c);
            }

            return builder.ToString();
        }
    }
}