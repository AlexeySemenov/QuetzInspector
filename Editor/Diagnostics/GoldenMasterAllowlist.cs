using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>One allowlist line: a difference the compare accepts, with the reason that owns it.</summary>
    internal sealed class GoldenMasterAllowRule
    {
        public int Line;
        public string Reason;
        public string Entry;
        public string Pass;
        public string Path;
        public string Field;
        public string Note;
        public int Hits;
        public Regex EntryPattern;
        public Regex PathPattern;
    }

    /// <summary>
    /// The compare's allowlist: a UTF-8 TSV with <c>reason, entry glob (key or type), pass (default|expanded|*), path glob, field,
    /// note</c> per line and <c>#</c> comments. Globs follow Python's fnmatch (case-sensitive, <c>*</c> also crosses dots), so the
    /// same file means the same thing to the C# compare and the Python gate oracle.
    /// </summary>
    internal sealed class GoldenMasterAllowlist
    {
        private static readonly Regex ReasonPattern = new Regex("^(A[1-6]|D([1-9]|1[0-9]|2[0-5])|Q[0-9]{2}|P3|P4|P6|QUETZ|FIX)$", RegexOptions.CultureInvariant);

        private int phase = GoldenMasterDiffOptions.DefaultPhase;

        public readonly List<GoldenMasterAllowRule> Rules = new List<GoldenMasterAllowRule>();
        public readonly List<string> Errors = new List<string>();

        /// <summary>
        /// An empty allowlist for a null or empty path; otherwise the parsed file, with every bad line in <see cref="Errors"/>. From phase 3 on
        /// a P3 row is an error, and from phase 4 on a P4 row: nothing is left for a later phase to draw.
        /// </summary>
        public static GoldenMasterAllowlist Load(string path, int phase)
        {
            GoldenMasterAllowlist allowlist = new GoldenMasterAllowlist { phase = phase };
            if (string.IsNullOrEmpty(path))
            {
                return allowlist;
            }

            string[] lines;
            try
            {
                lines = File.ReadAllLines(path, Encoding.UTF8);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException ||
                exception is NotSupportedException)
            {
                allowlist.Errors.Add($"cannot read {path}: {exception.Message}");
                return allowlist;
            }

            for (int i = 0; i < lines.Length; i++)
            {
                allowlist.Parse(lines[i], i + 1);
            }

            return allowlist;
        }

        /// <summary>The first rule that accepts the difference, its hit counted; null when none does. A null pass matches every rule's pass.</summary>
        public GoldenMasterAllowRule Match(string entryKey, string entryType, string passName, string path, string field)
        {
            foreach (GoldenMasterAllowRule rule in Rules)
            {
                if (!rule.EntryPattern.IsMatch(entryKey ?? string.Empty) && !rule.EntryPattern.IsMatch(entryType ?? string.Empty))
                {
                    continue;
                }

                if (passName != null && rule.Pass != "*" && rule.Pass != passName)
                {
                    continue;
                }

                if (!rule.PathPattern.IsMatch(path ?? string.Empty))
                {
                    continue;
                }

                if (rule.Field == "*" || rule.Field == field || (rule.Field == "geometry" && GoldenMasterDiffRules.IsGeometryField(field)))
                {
                    rule.Hits++;
                    return rule;
                }
            }

            return null;
        }

        /// <summary>Python's fnmatch.translate: <c>*</c>, <c>?</c>, <c>[seq]</c> and <c>[!seq]</c>, anchored at both ends.</summary>
        public static Regex Glob(string pattern)
        {
            StringBuilder builder = new StringBuilder("^");
            int i = 0;
            while (i < pattern.Length)
            {
                char c = pattern[i++];
                if (c == '*')
                {
                    builder.Append("[\\s\\S]*");
                }
                else if (c == '?')
                {
                    builder.Append("[\\s\\S]");
                }
                else if (c == '[')
                {
                    int j = i;
                    if (j < pattern.Length && pattern[j] == '!')
                    {
                        j++;
                    }

                    if (j < pattern.Length && pattern[j] == ']')
                    {
                        j++;
                    }

                    while (j < pattern.Length && pattern[j] != ']')
                    {
                        j++;
                    }

                    if (j >= pattern.Length)
                    {
                        builder.Append("\\[");
                        continue;
                    }

                    string set = pattern.Substring(i, j - i).Replace("\\", "\\\\");
                    i = j + 1;
                    if (set.Length > 0 && set[0] == '!')
                    {
                        set = "^" + set.Substring(1);
                    }
                    else if (set.Length > 0 && set[0] == '^')
                    {
                        set = "\\" + set;
                    }

                    builder.Append('[').Append(set).Append(']');
                }
                else
                {
                    builder.Append(Regex.Escape(c.ToString()));
                }
            }

            builder.Append('$');
            return new Regex(builder.ToString(), RegexOptions.CultureInvariant);
        }

        private void Parse(string raw, int number)
        {
            string line = raw.TrimEnd('\r', '\n');
            if (line.Trim().Length == 0 || line.TrimStart().StartsWith("#", StringComparison.Ordinal))
            {
                return;
            }

            string[] parts = line.Split('\t');
            string reason = Part(parts, 0);
            string field = Part(parts, 4);
            string lineText = number.ToString(CultureInfo.InvariantCulture);
            if (!ReasonPattern.IsMatch(reason))
            {
                Errors.Add($"line {lineText}: bad reason '{reason}'");
                return;
            }

            if (reason == "P3" && phase >= 3)
            {
                Errors.Add($"line {lineText}: no P3 rows from Phase 3 on");
                return;
            }

            if (reason == "P4" && phase >= 4)
            {
                Errors.Add($"line {lineText}: no P4 rows from Phase 4 on");
                return;
            }

            if (!GoldenMasterDiffRules.IsAllowField(field))
            {
                Errors.Add($"line {lineText}: bad field '{field}'");
                return;
            }

            string entry = Part(parts, 1).Length > 0 ? Part(parts, 1) : "*";
            string path = Part(parts, 3).Length > 0 ? Part(parts, 3) : "*";
            Rules.Add(new GoldenMasterAllowRule
            {
                Line = number,
                Reason = reason,
                Entry = entry,
                Pass = Part(parts, 2).Length > 0 ? Part(parts, 2) : "*",
                Path = path,
                Field = field,
                Note = Part(parts, 5),
                EntryPattern = Glob(entry),
                PathPattern = Glob(path)
            });
        }

        private static string Part(string[] parts, int index)
        {
            return index < parts.Length ? parts[index] : string.Empty;
        }
    }
}