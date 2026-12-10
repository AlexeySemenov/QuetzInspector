using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>One difference between the two dumps: where it is, which field, both values, and the allowlist reason when one accepted it.</summary>
    internal sealed class GoldenMasterDifference
    {
        public string Pass;
        public string Path;
        public string Field;
        public string Odin;
        public string Quetz;
        public string Reason;

        public override string ToString()
        {
            string where = Pass == null ? string.Empty : $"{Pass} {Path} ";
            string reason = Reason == null ? string.Empty : $" [{Reason}]";
            return $"{where}{Field}: odin {Odin} | quetz {Quetz}{reason}";
        }
    }

    /// <summary>The outcome for one entry key present in both dumps.</summary>
    internal sealed class GoldenMasterEntryResult
    {
        public const string Exact = "exact";
        public const string ModelExact = "modelExact";
        public const string ModelOnly = "modelOnly";
        public const string Allowed = "allowed";
        public const string Failed = "failed";
        public const string OutOfGate = "outOfGate";

        public string Key;
        public string Type;
        public string Status;
        public readonly List<GoldenMasterDifference> Entry = new List<GoldenMasterDifference>();
        public readonly List<GoldenMasterDifference> Model = new List<GoldenMasterDifference>();
        public readonly List<GoldenMasterDifference> Geometry = new List<GoldenMasterDifference>();
        public readonly List<GoldenMasterDifference> AllowedDifferences = new List<GoldenMasterDifference>();

        /// <summary>Per pass, where the Phase 3 switch stopped the geometry comparison: "pass path field".</summary>
        public readonly List<string> PhaseThreeSwitch = new List<string>();

        /// <summary>Per pass, the first position where the two path sequences diverge.</summary>
        public readonly List<string> Divergence = new List<string>();

        public string FirstAbsoluteY;
    }

    /// <summary>
    /// What one Odin-vs-Quetz compare found, written as JSON for machines and Markdown for people. Field names follow the Python gate
    /// oracle's report, so the two can be checked against each other.
    /// </summary>
    internal sealed class GoldenMasterDiffReport
    {
        private const int DifferencesPerType = 20;
        private const int MessageMismatchesListed = 20;

        public string OdinPath;
        public string QuetzPath;
        public string Scope;
        public int Phase;
        public bool ModelOnlyMode;
        public string Verdict;
        public readonly List<string> Failures = new List<string>();
        public readonly List<string> HeaderMismatches = new List<string>();
        public GoldenMasterHeader OdinHeader;
        public GoldenMasterHeader QuetzHeader;
        public GoldenMasterFooter QuetzFooter;
        public int OdinEntryCount;
        public int QuetzEntryCount;
        public readonly List<string> MissingEntries = new List<string>();
        public readonly List<string> ExtraEntries = new List<string>();
        public readonly List<string> AllowedEntries = new List<string>();
        public int GateEntries;
        public int QuetzDirtied;
        public readonly List<string> OdinDirtied = new List<string>();
        public readonly SortedDictionary<string, int> Statuses = new SortedDictionary<string, int>(StringComparer.Ordinal);
        public readonly SortedDictionary<string, int> FieldCounts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        public readonly SortedDictionary<string, int> AllowedCounts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        public readonly SortedDictionary<string, int> RuleCounts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        public readonly List<string> CensusFailed = new List<string>();
        public readonly List<string> CensusReported = new List<string>();
        public readonly List<string> CensusAllowed = new List<string>();
        public readonly List<string> MenuFailures = new List<string>();
        public readonly List<string[]> Expectations = new List<string[]>();
        public readonly List<GoldenMasterAllowRule> StaleRules = new List<GoldenMasterAllowRule>();
        public readonly List<GoldenMasterAllowRule> AllowRules = new List<GoldenMasterAllowRule>();
        public readonly List<GoldenMasterEntryResult> Entries = new List<GoldenMasterEntryResult>();

        /// <summary>The message oracle's result; null when the compare ran without one.</summary>
        public GoldenMasterMessageResult Messages;

        public static void Count(IDictionary<string, int> counts, string name)
        {
            counts.TryGetValue(name, out int count);
            counts[name] = count + 1;
        }

        /// <summary>Writes &lt;stem&gt;.json and &lt;stem&gt;.md; false with the reason when a file cannot be written.</summary>
        public bool Write(string stem, out string error)
        {
            error = null;
            try
            {
                string folder = Path.GetDirectoryName(stem);
                if (!string.IsNullOrEmpty(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                File.WriteAllText(stem + ".json", ToJson(), new UTF8Encoding(false));
                File.WriteAllText(stem + ".md", ToMarkdown(), new UTF8Encoding(false));
                return true;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException ||
                exception is NotSupportedException)
            {
                error = exception.Message;
                return false;
            }
        }

        /// <summary>A few lines for the console.</summary>
        public string Summary()
        {
            StringBuilder text = new StringBuilder();
            text.Append($"Golden-master compare ({Scope}, phase {Number(Phase)}{(ModelOnlyMode ? ", model only" : string.Empty)}): {Verdict}\n");
            text.Append($"  entries: odin {Number(OdinEntryCount)}, quetz {Number(QuetzEntryCount)}, missing {Number(MissingEntries.Count)}, " +
                $"extra {Number(ExtraEntries.Count)}; gate entries {Number(GateEntries)}\n");
            text.Append($"  statuses: {Join(Statuses)}; quetz dirtied {Number(QuetzDirtied)}; odin dirtied (reported) {Number(OdinDirtied.Count)}\n");
            text.Append($"  differences per field: {Join(FieldCounts)}\n");
            text.Append($"  allowed per field: {Join(AllowedCounts)}; stale rules {Number(StaleRules.Count)}\n");
            text.Append($"  built-in rules: {Join(RuleCounts)}\n");
            text.Append($"  census failed {Number(CensusFailed.Count)}, reported {Number(CensusReported.Count)}, allowed {Number(CensusAllowed.Count)}; " +
                $"context menus failed {Number(MenuFailures.Count)}\n");
            if (Messages != null)
            {
                text.Append($"  messages: covered entries {Number(Messages.CoveredEntries)}, records with messages {Number(Messages.RecordsWithMessages)}, " +
                    $"rows {Number(Messages.Rows)}, mismatches {Number(Messages.Mismatches.Count)}, stale rows {Number(Messages.StaleRows.Count)}\n");
            }

            foreach (string failure in Failures)
            {
                text.Append("  FAILURE ").Append(failure).Append('\n');
            }

            return text.ToString();
        }

        private string ToJson()
        {
            GoldenMasterJsonWriter json = new GoldenMasterJsonWriter();
            json.BeginObject();
            json.Property("odin", OdinPath);
            json.Property("quetz", QuetzPath);
            json.Property("scope", Scope);
            json.Property("phase", Phase);
            json.Property("modelOnlyMode", ModelOnlyMode);
            json.Property("verdict", Verdict);
            json.Property("failures", Failures);
            json.Name("header");
            json.BeginObject();
            json.Property("mismatches", HeaderMismatches);
            WriteHeader(json, "odin", OdinHeader);
            WriteHeader(json, "quetz", QuetzHeader);
            json.EndObject();
            json.Name("entrySet");
            json.BeginObject();
            json.Property("odin", OdinEntryCount);
            json.Property("quetz", QuetzEntryCount);
            json.Property("missing", MissingEntries);
            json.Property("extra", ExtraEntries);
            json.Property("allowed", AllowedEntries);
            json.EndObject();
            json.Property("statuses", Statuses);
            json.Property("gateEntries", GateEntries);
            json.Property("quetzDirtied", QuetzDirtied);
            json.Property("odinDirtied", OdinDirtied);
            json.Property("fieldCounts", FieldCounts);
            json.Property("allowedCounts", AllowedCounts);
            json.Property("ruleCounts", RuleCounts);
            json.Name("census");
            json.BeginObject();
            json.Property("failed", CensusFailed);
            json.Property("reported", CensusReported);
            json.Property("allowed", CensusAllowed);
            json.EndObject();
            json.Property("contextMenus", MenuFailures);
            WriteMessages(json);
            json.Name("expectations");
            json.BeginArray();
            foreach (string[] expectation in Expectations)
            {
                json.Value(expectation);
            }

            json.EndArray();
            json.Name("allowRules");
            json.BeginArray();
            foreach (GoldenMasterAllowRule rule in AllowRules)
            {
                json.Value(new[] { Number(rule.Line), rule.Reason, rule.Entry, rule.Pass, rule.Path, rule.Field, Number(rule.Hits) });
            }

            json.EndArray();
            json.Name("staleRules");
            json.BeginArray();
            foreach (GoldenMasterAllowRule rule in StaleRules)
            {
                json.Value(new[] { Number(rule.Line), rule.Reason, rule.Entry });
            }

            json.EndArray();
            if (QuetzFooter != null)
            {
                json.Name("quetzFooter");
                json.BeginObject();
                json.Property("entries", QuetzFooter.entries);
                json.Property("census", QuetzFooter.census);
                json.Property("errors", QuetzFooter.errors);
                json.Property("dirtied", QuetzFooter.dirtied);
                json.Property("wasDirty", QuetzFooter.wasDirty);
                json.Property("unsettled", QuetzFooter.unsettled);
                json.Property("cancelled", QuetzFooter.cancelled);
                json.EndObject();
            }

            json.Name("entryStatuses");
            json.BeginObject();
            foreach (GoldenMasterEntryResult result in Entries)
            {
                json.Property(result.Key, result.Status);
            }

            json.EndObject();
            json.Name("entries");
            json.BeginArray();
            foreach (GoldenMasterEntryResult result in Entries)
            {
                if (result.Status == GoldenMasterEntryResult.Exact || result.Status == GoldenMasterEntryResult.ModelExact ||
                    result.Status == GoldenMasterEntryResult.OutOfGate)
                {
                    continue;
                }

                json.BeginObject();
                json.Property("key", result.Key);
                json.Property("type", result.Type);
                json.Property("status", result.Status);
                WriteDifferences(json, "entry", result.Entry);
                WriteDifferences(json, "model", result.Model);
                WriteDifferences(json, "geometry", result.Geometry);
                WriteDifferences(json, "allowed", result.AllowedDifferences);
                json.Property("p3", result.PhaseThreeSwitch);
                json.Property("divergence", result.Divergence);
                json.Property("firstAbsoluteY", result.FirstAbsoluteY);
                json.EndObject();
            }

            json.EndArray();
            json.EndObject();
            return json.ToString();
        }

        private string ToMarkdown()
        {
            StringBuilder text = new StringBuilder();
            text.Append($"# Golden-master compare ({Scope}, phase {Number(Phase)}): {Verdict}\n\n");
            text.Append($"- odin `{OdinPath}`\n- quetz `{QuetzPath}`\n");
            if (ModelOnlyMode)
            {
                text.Append("- model only: geometry was not compared\n");
            }

            text.Append($"- header mismatches: {(HeaderMismatches.Count == 0 ? "none" : string.Join("; ", HeaderMismatches))}\n");
            text.Append($"- odin {Describe(OdinHeader)}\n- quetz {Describe(QuetzHeader)}\n");
            text.Append($"- entries: odin {Number(OdinEntryCount)}, quetz {Number(QuetzEntryCount)}, missing {Number(MissingEntries.Count)}, " +
                $"extra {Number(ExtraEntries.Count)}, allowed missing/extra {Number(AllowedEntries.Count)}\n");
            text.Append($"- gate entries {Number(GateEntries)}; statuses {Join(Statuses)}\n");
            text.Append($"- quetz dirtied {Number(QuetzDirtied)}; odin dirtied (reported only) {Number(OdinDirtied.Count)}\n");
            text.Append($"- differences per field: {Join(FieldCounts)}\n");
            text.Append($"- allowed per field: {Join(AllowedCounts)}\n");
            text.Append($"- built-in rules: {Join(RuleCounts)}\n");
            if (QuetzFooter != null)
            {
                text.Append($"- quetz footer: {Number(QuetzFooter.entries)} entries, {Number(QuetzFooter.errors)} errors, {Number(QuetzFooter.dirtied)} dirtied, " +
                    $"{Number(QuetzFooter.unsettled)} unsettled{(QuetzFooter.cancelled ? ", cancelled" : string.Empty)}\n");
            }

            AppendList(text, "Failures", Failures);
            List<string> expectations = new List<string>();
            foreach (string[] expectation in Expectations)
            {
                expectations.Add(string.Join(" ", expectation));
            }

            AppendList(text, "Expectations", expectations);
            AppendList(text, "Missing entries", MissingEntries);
            AppendList(text, "Extra entries", ExtraEntries);
            AppendList(text, "Census failed", CensusFailed);
            AppendList(text, "Census reported", CensusReported);
            AppendList(text, "Census allowed", CensusAllowed);
            AppendList(text, "Context menus failed", MenuFailures);
            AppendMessages(text);
            List<string> rules = new List<string>();
            foreach (GoldenMasterAllowRule rule in AllowRules)
            {
                rules.Add($"line {Number(rule.Line)} {rule.Reason} `{rule.Entry}` {rule.Pass} `{rule.Path}` {rule.Field}: {Number(rule.Hits)} hit(s)" +
                    (rule.Hits == 0 ? " (stale)" : string.Empty));
            }

            AppendList(text, "Allowlist", rules);
            List<string> switches = new List<string>();
            foreach (GoldenMasterEntryResult result in Entries)
            {
                if (result.Status == GoldenMasterEntryResult.ModelOnly)
                {
                    switches.Add($"`{result.Key}` ({result.Type}): {string.Join("; ", result.PhaseThreeSwitch)}");
                }
            }

            AppendList(text, "Model-only entries and their Phase 3 switch", switches);
            AppendFailedEntries(text);
            return text.ToString();
        }

        private void AppendFailedEntries(StringBuilder text)
        {
            SortedDictionary<string, List<GoldenMasterEntryResult>> perType = new SortedDictionary<string, List<GoldenMasterEntryResult>>(StringComparer.Ordinal);
            foreach (GoldenMasterEntryResult result in Entries)
            {
                if (result.Status != GoldenMasterEntryResult.Failed && result.Status != GoldenMasterEntryResult.Allowed)
                {
                    continue;
                }

                if (!perType.TryGetValue(result.Type, out List<GoldenMasterEntryResult> list))
                {
                    list = new List<GoldenMasterEntryResult>();
                    perType.Add(result.Type, list);
                }

                list.Add(result);
            }

            text.Append("\n## Failed and allowed entries (first ").Append(Number(DifferencesPerType)).Append(" differences per type)\n");
            if (perType.Count == 0)
            {
                text.Append("\nNone.\n");
            }

            foreach (KeyValuePair<string, List<GoldenMasterEntryResult>> pair in perType)
            {
                GoldenMasterEntryResult first = pair.Value[0];
                text.Append($"\n### {pair.Key} ({Number(pair.Value.Count)} {first.Status}, e.g. `{first.Key}`)\n\n");
                int shown = 0;
                foreach (List<GoldenMasterDifference> list in new[] { first.Entry, first.Model, first.Geometry, first.AllowedDifferences })
                {
                    foreach (GoldenMasterDifference difference in list)
                    {
                        if (shown++ >= DifferencesPerType)
                        {
                            break;
                        }

                        text.Append("- ").Append(difference).Append('\n');
                    }
                }

                foreach (string divergence in first.Divergence)
                {
                    text.Append("- path order diverges: ").Append(divergence).Append('\n');
                }

                if (first.FirstAbsoluteY != null)
                {
                    text.Append("- first absolute y difference: ").Append(first.FirstAbsoluteY).Append('\n');
                }
            }
        }

        private void AppendMessages(StringBuilder text)
        {
            text.Append("\n## Messages\n\n");
            if (Messages == null)
            {
                text.Append("Not checked (no oracle).\n");
                return;
            }

            text.Append($"- covered entries {Number(Messages.CoveredEntries)}, records with messages {Number(Messages.RecordsWithMessages)}, rows " +
                $"{Number(Messages.Rows)}, mismatches {Number(Messages.Mismatches.Count)}, stale rows {Number(Messages.StaleRows.Count)}\n");
            for (int i = 0; i < Messages.Mismatches.Count && i < MessageMismatchesListed; i++)
            {
                GoldenMasterMessageMismatch mismatch = Messages.Mismatches[i];
                text.Append($"- mismatch `{mismatch.Entry}` {mismatch.Pass} `{mismatch.Path}`: expected {mismatch.Expected}, got {mismatch.Actual}\n");
            }

            foreach (GoldenMasterMessageRow row in Messages.StaleRows)
            {
                text.Append($"- stale row: line {Number(row.Line)} `{row.Entry}` {row.Pass} `{row.Path}` {Number(row.Ordinal)}\n");
            }
        }

        private void WriteMessages(GoldenMasterJsonWriter json)
        {
            json.Name("messages");
            if (Messages == null)
            {
                json.Null();
                return;
            }

            json.BeginObject();
            json.Property("coveredEntries", Messages.CoveredEntries);
            json.Property("recordsWithMessages", Messages.RecordsWithMessages);
            json.Property("rows", Messages.Rows);
            json.Property("mismatchCount", Messages.Mismatches.Count);
            json.Name("mismatches");
            json.BeginArray();
            foreach (GoldenMasterMessageMismatch mismatch in Messages.Mismatches)
            {
                json.Value(new[] { mismatch.Entry, mismatch.Pass, mismatch.Path, mismatch.Expected, mismatch.Actual });
            }

            json.EndArray();
            json.Name("mismatchKeys");
            json.BeginArray();
            foreach (GoldenMasterMessageMismatch mismatch in Messages.Mismatches)
            {
                json.Value(new[] { mismatch.Entry, mismatch.Pass, mismatch.Path });
            }

            json.EndArray();
            json.Name("staleRows");
            json.BeginArray();
            foreach (GoldenMasterMessageRow row in Messages.StaleRows)
            {
                json.Value(new[] { Number(row.Line), row.Entry, row.Pass, row.Path, Number(row.Ordinal) });
            }

            json.EndArray();
            json.EndObject();
        }

        private static void AppendList(StringBuilder text, string title, List<string> items)
        {
            text.Append("\n## ").Append(title).Append(" (").Append(Number(items.Count)).Append(")\n\n");
            if (items.Count == 0)
            {
                text.Append("None.\n");
                return;
            }

            foreach (string item in items)
            {
                text.Append("- ").Append(item).Append('\n');
            }
        }

        private static void WriteHeader(GoldenMasterJsonWriter json, string name, GoldenMasterHeader header)
        {
            json.Name(name);
            if (header == null)
            {
                json.Null();
                return;
            }

            json.BeginObject();
            json.Property("tool", header.tool);
            json.Property("toolVersion", header.toolVersion);
            json.Property("project", header.project);
            json.Property("branch", header.branch);
            json.Property("commit", header.commit);
            json.Property("workingTreeDirty", header.workingTreeDirty);
            json.Property("unity", header.unity);
            json.Property("scope", header.scope);
            json.EndObject();
        }

        private static void WriteDifferences(GoldenMasterJsonWriter json, string name, List<GoldenMasterDifference> differences)
        {
            json.Name(name);
            json.BeginArray();
            foreach (GoldenMasterDifference difference in differences)
            {
                json.Value(new[] { difference.Pass, difference.Path, difference.Field, difference.Odin, difference.Quetz, difference.Reason });
            }

            json.EndArray();
        }

        private static string Describe(GoldenMasterHeader header)
        {
            return header == null
                ? "(no header)"
                : $"{header.tool} {header.toolVersion}, {header.project} {header.branch} {header.commit}{(header.workingTreeDirty ? " (dirty)" : string.Empty)}";
        }

        private static string Join(SortedDictionary<string, int> counts)
        {
            if (counts.Count == 0)
            {
                return "none";
            }

            StringBuilder text = new StringBuilder();
            foreach (KeyValuePair<string, int> pair in counts)
            {
                if (text.Length > 0)
                {
                    text.Append(", ");
                }

                text.Append(pair.Key).Append(' ').Append(Number(pair.Value));
            }

            return text.ToString();
        }

        private static string Number(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>A minimal JSON writer: objects, arrays, strings, numbers and booleans, with commas placed for the caller.</summary>
    internal sealed class GoldenMasterJsonWriter
    {
        private readonly StringBuilder builder = new StringBuilder();
        private bool needsComma;

        public void BeginObject()
        {
            Separate();
            builder.Append('{');
            needsComma = false;
        }

        public void EndObject()
        {
            builder.Append('}');
            needsComma = true;
        }

        public void BeginArray()
        {
            Separate();
            builder.Append('[');
            needsComma = false;
        }

        public void EndArray()
        {
            builder.Append(']');
            needsComma = true;
        }

        public void Name(string name)
        {
            Separate();
            AppendString(name);
            builder.Append(':');
            needsComma = false;
        }

        public void Null()
        {
            Separate();
            builder.Append("null");
            needsComma = true;
        }

        public void Value(string value)
        {
            Separate();
            if (value == null)
            {
                builder.Append("null");
            }
            else
            {
                AppendString(value);
            }

            needsComma = true;
        }

        public void Value(IEnumerable<string> values)
        {
            BeginArray();
            foreach (string value in values)
            {
                Value(value);
            }

            EndArray();
        }

        public void Property(string name, string value)
        {
            Name(name);
            Value(value);
        }

        public void Property(string name, int value)
        {
            Name(name);
            builder.Append(value.ToString(CultureInfo.InvariantCulture));
            needsComma = true;
        }

        public void Property(string name, bool value)
        {
            Name(name);
            builder.Append(value ? "true" : "false");
            needsComma = true;
        }

        public void Property(string name, IEnumerable<string> values)
        {
            Name(name);
            Value(values);
        }

        public void Property(string name, SortedDictionary<string, int> counts)
        {
            Name(name);
            BeginObject();
            foreach (KeyValuePair<string, int> pair in counts)
            {
                Property(pair.Key, pair.Value);
            }

            EndObject();
        }

        public override string ToString()
        {
            return builder.ToString();
        }

        private void Separate()
        {
            if (needsComma)
            {
                builder.Append(',');
            }
        }

        private void AppendString(string value)
        {
            builder.Append('"');
            foreach (char c in value)
            {
                switch (c)
                {
                    case '"':
                        builder.Append("\\\"");
                        break;
                    case '\\':
                        builder.Append("\\\\");
                        break;
                    case '\n':
                        builder.Append("\\n");
                        break;
                    case '\r':
                        builder.Append("\\r");
                        break;
                    case '\t':
                        builder.Append("\\t");
                        break;
                    default:
                        if (c < ' ' || c > '~')
                        {
                            builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            builder.Append(c);
                        }

                        break;
                }
            }

            builder.Append('"');
        }
    }
}