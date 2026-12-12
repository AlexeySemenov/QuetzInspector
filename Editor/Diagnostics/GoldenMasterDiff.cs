using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using PD.QuetzInspector.Editor.Utilities;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>What a compare run reads and how strict it is.</summary>
    internal sealed class GoldenMasterDiffOptions
    {
        public const string ScopeGate = "gate";
        public const string ScopeFixtures = "fixtures";
        public const string ScopeAll = "all";
        public const int DefaultPhase = 6;

        public string OdinPath;
        public string QuetzPath;
        public string Scope = ScopeGate;
        public string AllowPath;
        public string ExpectPath;
        public string ReportStem;
        public bool ModelOnly;

        /// <summary>
        /// 6: as 4, and an allowlist may hold no P6 or FIX row, a QUETZ row cites a Decisions.md id, and <c>expanded</c> is compared on a
        /// collection record without child records too (GoldenMaster.md, Tolerant compare); 4: collections compared too, in every scope, with the
        /// collection counts and per-target fields; 3: every drawer compared, entries with a collection out of the gate scope and compared at
        /// depth 0 in the fixtures scope; 2: the Phase 2 switch and subtree exemptions. 6 is the default; 2 to 4 are kept for regression runs
        /// against their own numbers.
        /// </summary>
        public int Phase = DefaultPhase;

        /// <summary>The expected-text oracle of the recorded messages; none when null or empty.</summary>
        public string MessagesPath;

        /// <summary>
        /// Adds, after the allowlist's own rows, the rows GoldenMasterAllowGenerator derives from the two dumps (Q28, D13, D17, D18, D21,
        /// D25), so the allowlist holds only what a person decided.
        /// </summary>
        public bool GenerateAllow;

        /// <summary>Where the generated rows are written as an allowlist file; not written when null or empty.</summary>
        public string GeneratedAllowPath;

        /// <summary>True for a phase the compare knows: 2, 3, 4 or 6, written as one digit.</summary>
        public static bool IsPhase(string phase)
        {
            return phase == "2" || phase == "3" || phase == "4" || phase == "6";
        }
    }

    /// <summary>
    /// The tolerant Odin-vs-Quetz compare of two golden-master dumps (Documentation~/GoldenMaster.md): entries are matched by key, the
    /// model fields compared exactly (from phase 4 with the collection counts and per-target fields, and collections in every scope),
    /// geometry with relative y (in phase 2 mode, Phase 3 drawing switched to the model only), recorded
    /// messages checked against an optional oracle, and anything else accepted only through an allowlist with a reason. It runs inside the project whose dump it reads, because the census rule asks that
    /// project's domain and git where a type lives.
    /// </summary>
    internal static class GoldenMasterDiff
    {
        private const string MenuTitle = "Compare Odin and Quetz Dumps";

        [MenuItem("Tools/Quetz/Golden Master/Compare Odin and Quetz Dumps...")]
        private static void CompareFromMenu()
        {
            string folder = Path.Combine(GoldenMasterEnvironment.ProjectRoot, GoldenMasterEnvironment.OutputFolder);
            string odin = EditorUtility.OpenFilePanel("Odin dump", folder, "gz");
            if (string.IsNullOrEmpty(odin))
            {
                return;
            }

            string quetz = EditorUtility.OpenFilePanel("Quetz dump", Path.GetDirectoryName(odin), "gz");
            if (string.IsNullOrEmpty(quetz))
            {
                return;
            }

            GoldenMasterDiffOptions options = new GoldenMasterDiffOptions { OdinPath = odin, QuetzPath = quetz, Scope = GoldenMasterDiffOptions.ScopeAll };
            int code = Run(options, out string reportStem);
            if (code == 2)
            {
                EditorUtility.DisplayDialog(MenuTitle, "The compare could not start; the Console says why.", "OK");
                return;
            }

            EditorUtility.DisplayDialog(MenuTitle, $"{(code == 0 ? "PASS" : "FAIL")}. The report is {reportStem}.md (and .json).", "OK");
        }

        /// <summary>
        /// <c>Unity [-batchmode -nographics] -projectPath &lt;p&gt; -executeMethod PD.QuetzInspector.Editor.Diagnostics.GoldenMasterDiff.RunFromCommandLine
        /// -gmOdin &lt;file&gt; -gmQuetz &lt;file&gt; [-gmScope gate|fixtures|all] [-gmPhase 2|3|4|6] [-gmAllow &lt;tsv&gt;] [-gmExpect &lt;txt&gt;]
        /// [-gmMessages &lt;tsv&gt;] [-gmReport &lt;stem&gt;] [-gmModelOnly] [-gmGenerateAllow [-gmGeneratedAllowOut &lt;tsv&gt;]] [-gmQuit]</c>. Relative paths
        /// are taken from the project root. Exit codes with -gmQuit: 0 pass, 1 fail, 2 could not start.
        /// </summary>
        public static void RunFromCommandLine()
        {
            bool quit = GoldenMasterEnvironment.HasCommandLineFlag("-gmQuit");
            GoldenMasterDiffOptions options = new GoldenMasterDiffOptions
            {
                OdinPath = GoldenMasterEnvironment.GetCommandLineValue("-gmOdin"),
                QuetzPath = GoldenMasterEnvironment.GetCommandLineValue("-gmQuetz"),
                Scope = GoldenMasterEnvironment.GetCommandLineValue("-gmScope") ?? GoldenMasterDiffOptions.ScopeGate,
                AllowPath = GoldenMasterEnvironment.GetCommandLineValue("-gmAllow"),
                ExpectPath = GoldenMasterEnvironment.GetCommandLineValue("-gmExpect"),
                ReportStem = GoldenMasterEnvironment.GetCommandLineValue("-gmReport"),
                ModelOnly = GoldenMasterEnvironment.HasCommandLineFlag("-gmModelOnly"),
                MessagesPath = GoldenMasterEnvironment.GetCommandLineValue("-gmMessages"),
                GenerateAllow = GoldenMasterEnvironment.HasCommandLineFlag("-gmGenerateAllow"),
                GeneratedAllowPath = GoldenMasterEnvironment.GetCommandLineValue("-gmGeneratedAllowOut")
            };
            string phase = GoldenMasterEnvironment.GetCommandLineValue("-gmPhase");
            int code;
            if (phase != null && !GoldenMasterDiffOptions.IsPhase(phase))
            {
                Debug.LogError($"[Quetz] Unknown compare phase '{phase}'; use 2, 3, 4 or 6.");
                code = 2;
            }
            else
            {
                options.Phase = phase == null ? GoldenMasterDiffOptions.DefaultPhase : phase[0] - '0';
                code = Run(options, out _);
            }

            if (quit)
            {
                EditorApplication.Exit(code);
            }
        }

        /// <summary>Runs the compare and writes the report; 0 pass, 1 fail, 2 could not start (the reason is logged).</summary>
        public static int Run(GoldenMasterDiffOptions options, out string reportStem)
        {
            reportStem = null;
            if (string.IsNullOrEmpty(options.OdinPath) || string.IsNullOrEmpty(options.QuetzPath))
            {
                Debug.LogError("[Quetz] The compare needs -gmOdin <file> and -gmQuetz <file>.");
                return 2;
            }

            if (options.Scope != GoldenMasterDiffOptions.ScopeGate && options.Scope != GoldenMasterDiffOptions.ScopeFixtures &&
                options.Scope != GoldenMasterDiffOptions.ScopeAll)
            {
                Debug.LogError($"[Quetz] Unknown compare scope '{options.Scope}'; use gate, fixtures or all.");
                return 2;
            }

            string odinPath = GoldenMasterEnvironment.ResolveOutputPath(options.OdinPath);
            string quetzPath = GoldenMasterEnvironment.ResolveOutputPath(options.QuetzPath);
            GoldenMasterDump odin = GoldenMasterDump.Load(odinPath, out string odinError);
            GoldenMasterDump quetz = GoldenMasterDump.Load(quetzPath, out string quetzError);
            if (odin == null || quetz == null)
            {
                Debug.LogError($"[Quetz] The compare could not read the dumps: {odinError ?? quetzError}");
                return 2;
            }

            GoldenMasterAllowlist allowlist = GoldenMasterAllowlist.Load(string.IsNullOrEmpty(options.AllowPath) ? null : GoldenMasterEnvironment.ResolveOutputPath(options.AllowPath),
                options.Phase);
            if (allowlist.Errors.Count > 0)
            {
                Debug.LogError("[Quetz] The allowlist has errors: " + string.Join("; ", allowlist.Errors));
                return 2;
            }

            if (options.GenerateAllow && !AppendGeneratedRows(options, odin, quetz, allowlist))
            {
                return 2;
            }

            GoldenMasterMessageOracle oracle = null;
            if (!string.IsNullOrEmpty(options.MessagesPath))
            {
                oracle = GoldenMasterMessageOracle.Load(GoldenMasterEnvironment.ResolveOutputPath(options.MessagesPath));
                if (oracle.Errors.Count > 0)
                {
                    Debug.LogError("[Quetz] The message oracle has errors: " + string.Join("; ", oracle.Errors));
                    return 2;
                }
            }

            Expectations expectations = null;
            if (!string.IsNullOrEmpty(options.ExpectPath))
            {
                expectations = Expectations.Load(GoldenMasterEnvironment.ResolveOutputPath(options.ExpectPath), out string expectError);
                if (expectations == null)
                {
                    Debug.LogError($"[Quetz] The compare could not read the expect file: {expectError}");
                    return 2;
                }
            }

            GoldenMasterDiffReport report = new Comparison(odin, quetz, allowlist, oracle, options).Run(expectations);
            report.OdinPath = odinPath;
            report.QuetzPath = quetzPath;
            reportStem = string.IsNullOrEmpty(options.ReportStem)
                ? Path.Combine(GoldenMasterEnvironment.ProjectRoot, GoldenMasterEnvironment.OutputFolder, "diff-" + DumpStem(quetzPath)).Replace('\\', '/')
                : GoldenMasterEnvironment.ResolveOutputPath(options.ReportStem);
            if (!report.Write(reportStem, out string writeError))
            {
                Debug.LogError($"[Quetz] The compare could not write its report {reportStem}: {writeError}");
                return 2;
            }

            string message = $"[Quetz] {report.Summary()}  report: {reportStem}.md";
            if (report.Verdict == "PASS")
            {
                Debug.Log(message);
                return 0;
            }

            Debug.LogWarning(message);
            return 1;
        }

        // Adds GoldenMasterAllowGenerator's rows to the allowlist and writes them when asked; false (logged) when a row or the file fails.
        private static bool AppendGeneratedRows(GoldenMasterDiffOptions options, GoldenMasterDump odin, GoldenMasterDump quetz, GoldenMasterAllowlist allowlist)
        {
            List<string> rows = GoldenMasterAllowGenerator.Generate(odin.Header, odin.InOrder(), quetz.InOrder(), options.Scope);
            allowlist.Append(rows);
            if (allowlist.Errors.Count > 0)
            {
                Debug.LogError("[Quetz] The generated allow rows have errors: " + string.Join("; ", allowlist.Errors));
                return false;
            }

            if (string.IsNullOrEmpty(options.GeneratedAllowPath))
            {
                return true;
            }

            string path = GoldenMasterEnvironment.ResolveOutputPath(options.GeneratedAllowPath);
            StringBuilder text = new StringBuilder();
            text.Append("# Allow rows the compare generated from the reference dump and the Quetz dump (scope ").Append(options.Scope).Append("): ")
                .Append(rows.Count.ToString(CultureInfo.InvariantCulture)).Append(" rows. Regenerated on every compare; do not edit.\n");
            foreach (string row in rows)
            {
                text.Append(row).Append('\n');
            }

            try
            {
                string folder = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException ||
                exception is NotSupportedException)
            {
                Debug.LogError($"[Quetz] The compare could not write the generated allow rows {path}: {exception.Message}");
                return false;
            }

            return true;
        }

        private static string DumpStem(string path)
        {
            string name = Path.GetFileName(path);
            if (name.EndsWith(".jsonl.gz", StringComparison.OrdinalIgnoreCase))
            {
                return name.Substring(0, name.Length - ".jsonl.gz".Length);
            }

            return Path.GetFileNameWithoutExtension(name);
        }

        /// <summary>One dump read into memory: the header, entries by key in file order, census records by type, the footer.</summary>
        private sealed class GoldenMasterDump
        {
            public GoldenMasterHeader Header;
            public GoldenMasterFooter Footer;
            public readonly Dictionary<string, GoldenMasterEntry> Entries = new Dictionary<string, GoldenMasterEntry>(StringComparer.Ordinal);
            public readonly List<string> Order = new List<string>();
            public readonly Dictionary<string, GoldenMasterCensusRecord> Census = new Dictionary<string, GoldenMasterCensusRecord>(StringComparer.Ordinal);

            public static GoldenMasterDump Load(string path, out string error)
            {
                error = null;
                GoldenMasterDump dump = new GoldenMasterDump();
                try
                {
                    using (StreamReader reader = new StreamReader(new GZipStream(File.OpenRead(path), CompressionMode.Decompress), Encoding.UTF8))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            dump.Add(line);
                        }
                    }
                }
                catch (Exception exception) when (exception is IOException || exception is InvalidDataException || exception is UnauthorizedAccessException ||
                    exception is ArgumentException || exception is NotSupportedException)
                {
                    error = $"{path}: {exception.Message}";
                    return null;
                }

                if (dump.Header == null)
                {
                    error = $"{path}: no header record";
                    return null;
                }

                return dump;
            }

            /// <summary>The entries in file order (a repeated key once, at its first place, holding its last record).</summary>
            public List<GoldenMasterEntry> InOrder()
            {
                List<GoldenMasterEntry> entries = new List<GoldenMasterEntry>(Order.Count);
                foreach (string key in Order)
                {
                    entries.Add(Entries[key]);
                }

                return entries;
            }

            private void Add(string line)
            {
                switch (RecordKind(line))
                {
                    case "header":
                        Header = JsonUtility.FromJson<GoldenMasterHeader>(line);
                        break;
                    case "entry":
                        GoldenMasterEntry entry = JsonUtility.FromJson<GoldenMasterEntry>(line);
                        if (!Entries.ContainsKey(entry.key))
                        {
                            Order.Add(entry.key);
                        }

                        Entries[entry.key] = entry;
                        break;
                    case "census":
                        GoldenMasterCensusRecord record = JsonUtility.FromJson<GoldenMasterCensusRecord>(line);
                        Census[record.type] = record;
                        break;
                    case "footer":
                        Footer = JsonUtility.FromJson<GoldenMasterFooter>(line);
                        break;
                }
            }

            private static string RecordKind(string line)
            {
                const string Tag = "\"record\":\"";
                int start = line.IndexOf(Tag, StringComparison.Ordinal);
                if (start < 0)
                {
                    return null;
                }

                start += Tag.Length;
                int end = line.IndexOf('"', start);
                return end < 0 ? null : line.Substring(start, end - start);
            }
        }

        /// <summary>The <c>name value</c> lines of an expect file; <c>modelOnlyKey</c> repeats.</summary>
        private sealed class Expectations
        {
            public readonly List<KeyValuePair<string, string>> Values = new List<KeyValuePair<string, string>>();
            public readonly List<string> ModelOnlyKeys = new List<string>();

            public static Expectations Load(string path, out string error)
            {
                error = null;
                string[] lines;
                try
                {
                    lines = File.ReadAllLines(path, Encoding.UTF8);
                }
                catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException ||
                    exception is NotSupportedException)
                {
                    error = $"{path}: {exception.Message}";
                    return null;
                }

                Expectations expectations = new Expectations();
                foreach (string raw in lines)
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    int space = line.IndexOf(' ');
                    string name = space < 0 ? line : line.Substring(0, space);
                    string value = space < 0 ? string.Empty : line.Substring(space + 1).Trim();
                    if (name == "modelOnlyKey")
                    {
                        expectations.ModelOnlyKeys.Add(value);
                    }
                    else
                    {
                        expectations.Values.RemoveAll(pair => pair.Key == name);
                        expectations.Values.Add(new KeyValuePair<string, string>(name, value));
                    }
                }

                return expectations;
            }
        }

        /// <summary>One compare of two loaded dumps.</summary>
        private sealed class Comparison
        {
            private static readonly string[] Passes = { "default", "expanded" };

            private readonly GoldenMasterDump odin;
            private readonly GoldenMasterDump quetz;
            private readonly GoldenMasterAllowlist allowlist;
            private readonly GoldenMasterMessageOracle oracle;
            private readonly GoldenMasterDiffOptions options;
            private readonly GoldenMasterDiffReport report = new GoldenMasterDiffReport();
            private readonly List<string> modelOnlyKeys = new List<string>();
            private readonly GoldenMasterTypeIndex types = new GoldenMasterTypeIndex();

            public Comparison(GoldenMasterDump odin, GoldenMasterDump quetz, GoldenMasterAllowlist allowlist, GoldenMasterMessageOracle oracle,
                GoldenMasterDiffOptions options)
            {
                this.odin = odin;
                this.quetz = quetz;
                this.allowlist = allowlist;
                this.oracle = oracle;
                this.options = options;
            }

            public GoldenMasterDiffReport Run(Expectations expectations)
            {
                report.Scope = options.Scope;
                report.Phase = options.Phase;
                report.ModelOnlyMode = options.ModelOnly;
                report.OdinHeader = odin.Header;
                report.QuetzHeader = quetz.Header;
                report.QuetzFooter = quetz.Footer;
                CompareHeaders();
                CompareEntrySets(out List<string> shared);
                foreach (string key in shared)
                {
                    CompareEntry(key);
                }

                CheckFooter();
                CompareCensus();
                CompareMenus();
                CheckMessages();
                CheckExpectations(expectations);
                report.Statuses.TryGetValue(GoldenMasterEntryResult.Failed, out int failed);
                if (failed > 0)
                {
                    report.Failures.Add($"{Number(failed)} failed entries");
                }

                foreach (GoldenMasterAllowRule rule in allowlist.Rules)
                {
                    report.AllowRules.Add(rule);
                    if (rule.Hits == 0)
                    {
                        report.StaleRules.Add(rule);
                    }
                }

                report.Verdict = report.Failures.Count == 0 ? "PASS" : "FAIL";
                return report;
            }

            private void CompareHeaders()
            {
                AddHeaderMismatch("schema", Number(odin.Header.schema), Number(quetz.Header.schema));
                AddHeaderMismatch("inspectorWidth", odin.Header.inspectorWidth.ToString("R", CultureInfo.InvariantCulture),
                    quetz.Header.inspectorWidth.ToString("R", CultureInfo.InvariantCulture));
                AddHeaderMismatch("unity", odin.Header.unity ?? string.Empty, quetz.Header.unity ?? string.Empty);
                AddHeaderMismatch("scope", odin.Header.scope ?? string.Empty, quetz.Header.scope ?? string.Empty);
                if (report.HeaderMismatches.Count > 0)
                {
                    report.Failures.Add("header: " + string.Join("; ", report.HeaderMismatches));
                }
            }

            private void AddHeaderMismatch(string field, string odinValue, string quetzValue)
            {
                if (odinValue != quetzValue)
                {
                    report.HeaderMismatches.Add($"{field}: odin '{odinValue}' quetz '{quetzValue}'");
                }
            }

            private bool InScope(string type)
            {
                bool isFixture = GoldenMasterDiffRules.IsFixtureType(type);
                switch (options.Scope)
                {
                    case GoldenMasterDiffOptions.ScopeGate:
                        return !isFixture;
                    case GoldenMasterDiffOptions.ScopeFixtures:
                        return isFixture;
                    default:
                        return true;
                }
            }

            private void CompareEntrySets(out List<string> shared)
            {
                List<string> odinKeys = ScopedKeys(odin);
                List<string> quetzKeys = ScopedKeys(quetz);
                report.OdinEntryCount = odinKeys.Count;
                report.QuetzEntryCount = quetzKeys.Count;
                shared = new List<string>();
                foreach (string key in odinKeys)
                {
                    if (quetz.Entries.ContainsKey(key))
                    {
                        shared.Add(key);
                    }
                    else if (allowlist.Match(key, odin.Entries[key].type, null, string.Empty, "entry") == null)
                    {
                        report.MissingEntries.Add(key);
                    }
                    else
                    {
                        report.AllowedEntries.Add("missing " + key);
                    }
                }

                foreach (string key in quetzKeys)
                {
                    if (odin.Entries.ContainsKey(key))
                    {
                        continue;
                    }

                    if (allowlist.Match(key, quetz.Entries[key].type, null, string.Empty, "entry") == null)
                    {
                        report.ExtraEntries.Add(key);
                    }
                    else
                    {
                        report.AllowedEntries.Add("extra " + key);
                    }
                }

                if (report.MissingEntries.Count > 0 || report.ExtraEntries.Count > 0)
                {
                    report.Failures.Add($"entry set: {Number(report.MissingEntries.Count)} missing, {Number(report.ExtraEntries.Count)} extra");
                }
            }

            private List<string> ScopedKeys(GoldenMasterDump dump)
            {
                List<string> keys = new List<string>();
                foreach (string key in dump.Order)
                {
                    if (InScope(dump.Entries[key].type))
                    {
                        keys.Add(key);
                    }
                }

                keys.Sort(StringComparer.Ordinal);
                return keys;
            }

            private void CompareEntry(string key)
            {
                GoldenMasterEntry a = odin.Entries[key];
                GoldenMasterEntry b = quetz.Entries[key];
                GoldenMasterEntryResult result = new GoldenMasterEntryResult { Key = key, Type = a.type };
                CompareEntryField(result, a, "kind", a.kind, b.kind);
                CompareEntryField(result, a, "type", a.type, b.type);
                CompareEntryField(result, a, "targetCount", a.targetCount == 0 ? string.Empty : Number(a.targetCount),
                    b.targetCount == 0 ? string.Empty : Number(b.targetCount));
                CompareEntryField(result, a, "error", a.error, b.error);
                if (!GoldenMasterDiffRules.MapEditor(a.editorType, b.editorType, types.HostKindOf(a)))
                {
                    AddEntryDifference(result, a, "editorType", a.editorType, b.editorType);
                }
                else if (a.editorType == GoldenMasterDiffRules.OdinEditor)
                {
                    GoldenMasterDiffReport.Count(report.RuleCounts, GoldenMasterDiffRules.RuleEditorMapping);
                }

                if (b.dirtied)
                {
                    report.QuetzDirtied++;
                    GoldenMasterAllowRule rule = allowlist.Match(key, a.type, null, string.Empty, "dirtied");
                    GoldenMasterDifference difference = Difference(null, null, "dirtied", Bool(a.dirtied), "true");
                    if (rule == null || rule.Reason != "Q28")
                    {
                        result.Entry.Add(difference);
                    }
                    else
                    {
                        difference.Reason = rule.Reason;
                        result.AllowedDifferences.Add(difference);
                    }
                }

                if (b.wasDirty)
                {
                    result.Entry.Add(Difference(null, null, "wasDirty", Bool(a.wasDirty), "true"));
                }

                if (a.dirtied)
                {
                    report.OdinDirtied.Add(key);
                }

                bool inGate = true;
                bool depthZeroOnly = false;
                bool collectionsCompared = options.Phase >= 4;
                if (options.Scope == GoldenMasterDiffOptions.ScopeGate)
                {
                    inGate = string.IsNullOrEmpty(a.error) &&
                        (collectionsCompared || (!GoldenMasterDiffRules.HasCollection(a) && !GoldenMasterDiffRules.HasCollection(b)));
                }
                else if (options.Scope == GoldenMasterDiffOptions.ScopeFixtures)
                {
                    depthZeroOnly = !collectionsCompared && (GoldenMasterDiffRules.HasCollection(a) || GoldenMasterDiffRules.HasCollection(b));
                }

                if (inGate)
                {
                    report.GateEntries++;
                    new PassComparison(this, result, Passes[0], a.properties, b.properties, depthZeroOnly).Run();
                    new PassComparison(this, result, Passes[1], a.expanded, b.expanded, depthZeroOnly).Run();
                }

                result.Status = StatusOf(result, inGate);
                if (result.Status == GoldenMasterEntryResult.ModelOnly)
                {
                    modelOnlyKeys.Add(key);
                }

                GoldenMasterDiffReport.Count(report.Statuses, result.Status);
                report.Entries.Add(result);
            }

            private string StatusOf(GoldenMasterEntryResult result, bool inGate)
            {
                if (result.Entry.Count > 0 || result.Model.Count > 0 || result.Geometry.Count > 0)
                {
                    return GoldenMasterEntryResult.Failed;
                }

                if (!inGate)
                {
                    return GoldenMasterEntryResult.OutOfGate;
                }

                if (result.AllowedDifferences.Count > 0 && result.PhaseThreeSwitch.Count == 0)
                {
                    return GoldenMasterEntryResult.Allowed;
                }

                if (result.PhaseThreeSwitch.Count > 0)
                {
                    return GoldenMasterEntryResult.ModelOnly;
                }

                return options.ModelOnly ? GoldenMasterEntryResult.ModelExact : GoldenMasterEntryResult.Exact;
            }

            private void CompareEntryField(GoldenMasterEntryResult result, GoldenMasterEntry a, string field, string odinValue, string quetzValue)
            {
                if ((odinValue ?? string.Empty) != (quetzValue ?? string.Empty))
                {
                    AddEntryDifference(result, a, field, odinValue, quetzValue);
                }
            }

            private void AddEntryDifference(GoldenMasterEntryResult result, GoldenMasterEntry a, string field, string odinValue, string quetzValue)
            {
                GoldenMasterDifference difference = Difference(null, null, field, odinValue, quetzValue);
                GoldenMasterAllowRule rule = allowlist.Match(a.key, a.type, null, string.Empty, field);
                if (rule == null)
                {
                    result.Entry.Add(difference);
                    return;
                }

                difference.Reason = rule.Reason;
                result.AllowedDifferences.Add(difference);
            }

            private void CheckFooter()
            {
                List<string> problems = new List<string>();
                if (quetz.Footer == null)
                {
                    problems.Add("no footer");
                }
                else
                {
                    if (quetz.Footer.unsettled != 0)
                    {
                        problems.Add($"unsettled {Number(quetz.Footer.unsettled)}");
                    }

                    if (quetz.Footer.cancelled)
                    {
                        problems.Add("cancelled");
                    }
                }

                if (problems.Count > 0)
                {
                    report.Failures.Add("quetz footer: " + string.Join(", ", problems));
                }
            }

            private void CompareCensus()
            {
                HashSet<string> quetzEntryTypes = EntryTypes(quetz);
                HashSet<string> odinEntryTypes = EntryTypes(odin);
                List<string> odinCensus = new List<string>(odin.Census.Keys);
                odinCensus.Sort(StringComparer.Ordinal);
                foreach (string type in odinCensus)
                {
                    if (!InScope(type))
                    {
                        continue;
                    }

                    GoldenMasterCensusRecord record = odin.Census[type];
                    if (!quetz.Census.TryGetValue(type, out GoldenMasterCensusRecord other))
                    {
                        if (quetzEntryTypes.Contains(type))
                        {
                            continue;
                        }

                        if (types.IsUntrackedOrThirdParty(type, out string where))
                        {
                            report.CensusReported.Add($"missing in quetz census: {type} ({where})");
                        }
                        else
                        {
                            AddCensusFailure(type, $"missing in quetz census: {type} ({where})");
                        }

                        continue;
                    }

                    if (!GoldenMasterDiffRules.MapEditor(record.editorType, other.editorType, types.HostKindOfType(type, null)))
                    {
                        AddCensusFailure(type, $"census editorType: {type}: odin {record.editorType} quetz {other.editorType}");
                    }

                    if (record.instances != other.instances || record.files != other.files)
                    {
                        report.CensusReported.Add($"counts: {type}: odin {Number(record.instances)}/{Number(record.files)} quetz " +
                            $"{Number(other.instances)}/{Number(other.files)}");
                    }
                }

                List<string> quetzCensus = new List<string>(quetz.Census.Keys);
                quetzCensus.Sort(StringComparer.Ordinal);
                foreach (string type in quetzCensus)
                {
                    if (!InScope(type))
                    {
                        continue;
                    }

                    if (odinEntryTypes.Contains(type))
                    {
                        AddCensusFailure(type, $"odin entry type left to Unity by quetz: {type}");
                    }
                    else if (!odin.Census.ContainsKey(type))
                    {
                        report.CensusReported.Add($"only in quetz census: {type}");
                    }
                }

                if (report.CensusFailed.Count > 0)
                {
                    report.Failures.Add($"census: {Number(report.CensusFailed.Count)} failed");
                }
            }

            private void AddCensusFailure(string type, string finding)
            {
                GoldenMasterAllowRule rule = allowlist.Match(type, type, null, string.Empty, "census");
                if (rule == null)
                {
                    report.CensusFailed.Add(finding);
                }
                else
                {
                    report.CensusAllowed.Add($"{finding} [{rule.Reason}]");
                }
            }

            private static HashSet<string> EntryTypes(GoldenMasterDump dump)
            {
                HashSet<string> result = new HashSet<string>(StringComparer.Ordinal);
                foreach (GoldenMasterEntry entry in dump.Entries.Values)
                {
                    result.Add(entry.type);
                }

                return result;
            }

            private void CompareMenus()
            {
                Dictionary<string, string[]> odinMenus = Menus(odin);
                Dictionary<string, string[]> quetzMenus = Menus(quetz);
                HashSet<string> gateTypes = new HashSet<string>(StringComparer.Ordinal);
                foreach (GoldenMasterEntryResult result in report.Entries)
                {
                    if (result.Status != GoldenMasterEntryResult.OutOfGate)
                    {
                        gateTypes.Add(result.Type);
                    }
                }

                SortedSet<string> keys = new SortedSet<string>(odinMenus.Keys, StringComparer.Ordinal);
                keys.UnionWith(quetzMenus.Keys);
                foreach (string key in keys)
                {
                    string type = key.Substring(0, key.IndexOf('\n'));
                    string role = key.Substring(type.Length + 1);
                    if (options.Scope == GoldenMasterDiffOptions.ScopeGate && !gateTypes.Contains(type))
                    {
                        continue;
                    }

                    bool inOdin = odinMenus.TryGetValue(key, out string[] odinItems);
                    bool inQuetz = quetzMenus.TryGetValue(key, out string[] quetzItems);
                    if (!inOdin || !inQuetz)
                    {
                        report.MenuFailures.Add($"role in one dump only: {type} {role} (odin {Bool(inOdin)}, quetz {Bool(inQuetz)})");
                    }
                    else if (!SameItems(odinItems, quetzItems))
                    {
                        report.MenuFailures.Add($"items differ: {type} {role}: odin [{string.Join(", ", odinItems)}] quetz [{string.Join(", ", quetzItems)}]");
                    }
                }

                if (report.MenuFailures.Count > 0)
                {
                    report.Failures.Add($"context menus: {Number(report.MenuFailures.Count)} failed");
                }
            }

            private Dictionary<string, string[]> Menus(GoldenMasterDump dump)
            {
                Dictionary<string, string[]> menus = new Dictionary<string, string[]>(StringComparer.Ordinal);
                foreach (string key in dump.Order)
                {
                    GoldenMasterEntry entry = dump.Entries[key];
                    if (!InScope(entry.type) || entry.contextMenus == null)
                    {
                        continue;
                    }

                    foreach (GoldenMasterContextMenu menu in entry.contextMenus)
                    {
                        bool listRole = menu.role == GoldenMasterKinds.MenuListHeader || menu.role == GoldenMasterKinds.MenuListRow;
                        if (listRole && options.Phase < 4)
                        {
                            GoldenMasterDiffReport.Count(report.RuleCounts, GoldenMasterDiffRules.RuleListMenus);
                            continue;
                        }

                        string menuKey = entry.type + "\n" + menu.role;
                        if (menus.ContainsKey(menuKey))
                        {
                            continue;
                        }

                        string[] items = menu.items ?? Array.Empty<string>();
                        if (listRole && dump == odin)
                        {
                            items = GoldenMasterDiffRules.FilterOdinListMenu(menu.role, items, out int dropped);
                            for (int i = 0; i < dropped; i++)
                            {
                                GoldenMasterDiffReport.Count(report.RuleCounts, GoldenMasterDiffRules.RuleListMenuItems);
                            }
                        }

                        menus.Add(menuKey, items);
                    }
                }

                return menus;
            }

            private static bool SameItems(string[] a, string[] b)
            {
                if (a.Length != b.Length)
                {
                    return false;
                }

                for (int i = 0; i < a.Length; i++)
                {
                    if (a[i] != b[i])
                    {
                        return false;
                    }
                }

                return true;
            }

            private void CheckMessages()
            {
                if (oracle == null)
                {
                    return;
                }

                report.Messages = oracle.Check(quetz.Entries, quetz.Order);
                if (report.Messages.Mismatches.Count > 0)
                {
                    report.Failures.Add($"messages: {Number(report.Messages.Mismatches.Count)} mismatches");
                }
            }

            private void CheckExpectations(Expectations expectations)
            {
                if (expectations == null)
                {
                    return;
                }

                foreach (KeyValuePair<string, string> pair in expectations.Values)
                {
                    string actual = Actual(pair.Key);
                    if (options.ModelOnly && (pair.Key == "exact" || pair.Key == "modelOnly" || pair.Key == "allowed"))
                    {
                        report.Expectations.Add(new[] { pair.Key, pair.Value, actual ?? "None", "skipped (model only)" });
                        continue;
                    }

                    if (report.Messages == null && (pair.Key == "messageEntries" || pair.Key == "messageMismatches"))
                    {
                        report.Expectations.Add(new[] { pair.Key, pair.Value, "None", "skipped (no oracle)" });
                        continue;
                    }

                    bool holds = actual == pair.Value;
                    report.Expectations.Add(new[] { pair.Key, pair.Value, actual ?? "None", holds ? "ok" : "FAIL" });
                    if (!holds)
                    {
                        report.Failures.Add($"expect {pair.Key} {pair.Value}, got {actual ?? "None"}");
                    }
                }

                if (expectations.ModelOnlyKeys.Count == 0 || options.ModelOnly)
                {
                    return;
                }

                List<string> expectedNotGot = new List<string>(expectations.ModelOnlyKeys);
                expectedNotGot.RemoveAll(modelOnlyKeys.Contains);
                List<string> gotNotExpected = new List<string>(modelOnlyKeys);
                gotNotExpected.RemoveAll(expectations.ModelOnlyKeys.Contains);
                bool same = expectedNotGot.Count == 0 && gotNotExpected.Count == 0 && expectations.ModelOnlyKeys.Count == modelOnlyKeys.Count;
                report.Expectations.Add(new[] { "modelOnlyKey", Number(expectations.ModelOnlyKeys.Count), Number(modelOnlyKeys.Count), same ? "ok" : "FAIL" });
                if (!same)
                {
                    expectedNotGot.Sort(StringComparer.Ordinal);
                    gotNotExpected.Sort(StringComparer.Ordinal);
                    report.Failures.Add($"modelOnly keys differ: expected-not-got [{string.Join(", ", expectedNotGot)}] got-not-expected [{string.Join(", ", gotNotExpected)}]");
                }
            }

            private string Actual(string name)
            {
                switch (name)
                {
                    case "gateEntries":
                        return Number(report.GateEntries);
                    case "exact":
                        return Number(StatusCount(GoldenMasterEntryResult.Exact));
                    case "modelOnly":
                        return Number(StatusCount(GoldenMasterEntryResult.ModelOnly));
                    case "allowed":
                        return Number(StatusCount(GoldenMasterEntryResult.Allowed));
                    case "failed":
                        return Number(StatusCount(GoldenMasterEntryResult.Failed));
                    case "quetzDirtied":
                        return Number(report.QuetzDirtied);
                    case "messageEntries":
                        return report.Messages == null ? null : Number(report.Messages.CoveredEntries);
                    case "messageMismatches":
                        return report.Messages == null ? null : Number(report.Messages.Mismatches.Count);
                    default:
                        return null;
                }
            }

            private int StatusCount(string status)
            {
                report.Statuses.TryGetValue(status, out int count);
                return count;
            }

            private GoldenMasterDifference Record(GoldenMasterEntryResult result, List<GoldenMasterDifference> list, string pass, string path, string field,
                string odinValue, string quetzValue)
            {
                GoldenMasterDifference difference = Difference(pass, path, field, odinValue, quetzValue);
                GoldenMasterAllowRule rule = allowlist.Match(result.Key, result.Type, pass, path, field, odinValue, quetzValue);
                if (rule != null)
                {
                    difference.Reason = rule.Reason;
                    result.AllowedDifferences.Add(difference);
                    GoldenMasterDiffReport.Count(report.AllowedCounts, field);
                    return difference;
                }

                list.Add(difference);
                GoldenMasterDiffReport.Count(report.FieldCounts, field);
                return difference;
            }

            private static GoldenMasterDifference Difference(string pass, string path, string field, string odinValue, string quetzValue)
            {
                return new GoldenMasterDifference { Pass = pass, Path = path, Field = field, Odin = odinValue, Quetz = quetzValue };
            }

            private static string Number(int value)
            {
                return value.ToString(CultureInfo.InvariantCulture);
            }

            private static string Number(double value)
            {
                return value.ToString("0.###", CultureInfo.InvariantCulture);
            }

            private static string Bool(bool value)
            {
                return value ? "true" : "false";
            }

            /// <summary>One pass (default or expanded) of one entry, record by record in Odin's preorder.</summary>
            private sealed class PassComparison
            {
                private readonly Comparison owner;
                private readonly GoldenMasterEntryResult result;
                private readonly string pass;
                private readonly List<GoldenMasterProperty> odinRecords;
                private readonly List<GoldenMasterProperty> quetzRecords;
                private readonly bool depthZeroOnly;

                public PassComparison(Comparison owner, GoldenMasterEntryResult result, string pass, List<GoldenMasterProperty> odinRecords,
                    List<GoldenMasterProperty> quetzRecords, bool depthZeroOnly)
                {
                    this.owner = owner;
                    this.result = result;
                    this.pass = pass;
                    this.odinRecords = odinRecords ?? new List<GoldenMasterProperty>();
                    this.quetzRecords = quetzRecords ?? new List<GoldenMasterProperty>();
                    this.depthZeroOnly = depthZeroOnly;
                }

                public void Run()
                {
                    int[] odinParents = GoldenMasterDiffRules.Parents(odinRecords);
                    int[] quetzParents = GoldenMasterDiffRules.Parents(quetzRecords);
                    HashSet<int> odinExcluded = GoldenMasterDiffRules.PhaseThreeSubtreeOf(odinRecords, odinParents, owner.options.Phase);
                    HashSet<int> quetzExcluded = GoldenMasterDiffRules.PhaseThreeSubtreeOf(quetzRecords, quetzParents, owner.options.Phase);
                    HashSet<int> odinCollections = GoldenMasterDiffRules.CollectionSubtreeOf(odinRecords, odinParents);
                    HashSet<int> quetzCollections = GoldenMasterDiffRules.CollectionSubtreeOf(quetzRecords, quetzParents);
                    Dictionary<string, int> odinIndex = Index(odinRecords, odinCollections, out List<string> odinOrder);
                    Dictionary<string, int> quetzIndex = Index(quetzRecords, quetzCollections, out List<string> quetzOrder);

                    foreach (string path in odinOrder)
                    {
                        if (!quetzIndex.ContainsKey(path) && !odinExcluded.Contains(odinIndex[path]))
                        {
                            owner.Record(result, result.Model, pass, path, "missing", "present", "absent");
                        }
                    }

                    foreach (string path in quetzOrder)
                    {
                        if (!odinIndex.ContainsKey(path) && !quetzExcluded.Contains(quetzIndex[path]))
                        {
                            owner.Record(result, result.Model, pass, path, "extra", "absent", "present");
                        }
                    }

                    FindDivergence(odinCollections, quetzCollections, odinExcluded, quetzExcluded);
                    Dictionary<string, int> odinChildren = ChildCounts(odinRecords, odinParents);
                    Dictionary<string, int> quetzChildren = ChildCounts(quetzRecords, quetzParents);
                    double[] odinRelative = GoldenMasterDiffRules.RelativeY(odinRecords, odinParents);
                    double[] quetzRelative = GoldenMasterDiffRules.RelativeY(quetzRecords, quetzParents);
                    bool geometry = !owner.options.ModelOnly && !depthZeroOnly;
                    bool switched = false;
                    for (int i = 0; i < odinRecords.Count; i++)
                    {
                        GoldenMasterProperty a = odinRecords[i];
                        string path = a.path ?? string.Empty;
                        if (!odinIndex.ContainsKey(path) || !quetzIndex.TryGetValue(path, out int j))
                        {
                            continue;
                        }

                        GoldenMasterProperty b = quetzRecords[j];
                        CompareModel(a, b, path, odinChildren, quetzChildren);
                        if (!geometry || switched)
                        {
                            continue;
                        }

                        switched = CompareGeometry(a, b, path, odinRelative[i], quetzRelative[j], odinParents, i);
                    }
                }

                private Dictionary<string, int> Index(List<GoldenMasterProperty> records, HashSet<int> collections, out List<string> order)
                {
                    Dictionary<string, int> index = new Dictionary<string, int>(StringComparer.Ordinal);
                    order = new List<string>();
                    for (int i = 0; i < records.Count; i++)
                    {
                        if (!Selected(records, i, collections))
                        {
                            continue;
                        }

                        string path = records[i].path ?? string.Empty;
                        if (!index.ContainsKey(path))
                        {
                            order.Add(path);
                        }

                        index[path] = i;
                    }

                    return index;
                }

                private bool Selected(List<GoldenMasterProperty> records, int index, HashSet<int> collections)
                {
                    return !depthZeroOnly || (records[index].depth == 0 && !collections.Contains(index));
                }

                private void FindDivergence(HashSet<int> odinCollections, HashSet<int> quetzCollections, HashSet<int> odinExcluded, HashSet<int> quetzExcluded)
                {
                    List<string> odinPaths = Paths(odinRecords, odinCollections, odinExcluded);
                    List<string> quetzPaths = Paths(quetzRecords, quetzCollections, quetzExcluded);
                    int count = Math.Min(odinPaths.Count, quetzPaths.Count);
                    for (int i = 0; i < count; i++)
                    {
                        if (odinPaths[i] != quetzPaths[i])
                        {
                            result.Divergence.Add($"{pass} at {Number(i)}: odin {odinPaths[i]} quetz {quetzPaths[i]}");
                            return;
                        }
                    }

                    if (odinPaths.Count != quetzPaths.Count)
                    {
                        string odinPath = count < odinPaths.Count ? odinPaths[count] : "<end>";
                        string quetzPath = count < quetzPaths.Count ? quetzPaths[count] : "<end>";
                        result.Divergence.Add($"{pass} at {Number(count)}: odin {odinPath} quetz {quetzPath}");
                    }
                }

                private List<string> Paths(List<GoldenMasterProperty> records, HashSet<int> collections, HashSet<int> excluded)
                {
                    List<string> paths = new List<string>();
                    for (int i = 0; i < records.Count; i++)
                    {
                        if (Selected(records, i, collections) && !excluded.Contains(i))
                        {
                            paths.Add(records[i].path ?? string.Empty);
                        }
                    }

                    return paths;
                }

                private static Dictionary<string, int> ChildCounts(List<GoldenMasterProperty> records, int[] parents)
                {
                    Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.Ordinal);
                    foreach (int parent in parents)
                    {
                        if (parent >= 0)
                        {
                            GoldenMasterDiffReport.Count(counts, records[parent].path ?? string.Empty);
                        }
                    }

                    return counts;
                }

                private void CompareModel(GoldenMasterProperty a, GoldenMasterProperty b, string path, Dictionary<string, int> odinChildren,
                    Dictionary<string, int> quetzChildren)
                {
                    foreach (string field in GoldenMasterDiffRules.ModelFieldsFor(owner.options.Phase))
                    {
                        if (field == "expanded" && !odinChildren.ContainsKey(path) && !quetzChildren.ContainsKey(path))
                        {
                            // From phase 6 a collection's own expanded rule (Decisions.md, L23, L24) is compared without child records too;
                            // other records keep the skip: Odin's forced pass marks every Unity-drawn field open, a state nothing shows.
                            if (owner.options.Phase < 6 || !GoldenMasterDiffRules.IsCollectionKind(a.kind))
                            {
                                GoldenMasterDiffReport.Count(owner.report.RuleCounts, GoldenMasterDiffRules.RuleExpandedWithoutChildren);
                                continue;
                            }

                            GoldenMasterDiffReport.Count(owner.report.RuleCounts, GoldenMasterDiffRules.RuleExpandedComparedWithoutChildren);
                        }

                        if (field == "label" && a.kind == GoldenMasterKinds.Group)
                        {
                            GoldenMasterDiffReport.Count(owner.report.RuleCounts, GoldenMasterDiffRules.RuleGroupLabel);
                            continue;
                        }

                        string odinValue = GoldenMasterDiffRules.ModelValue(a, field);
                        string quetzValue = GoldenMasterDiffRules.ModelValue(b, field);
                        if (odinValue != quetzValue)
                        {
                            owner.Record(result, result.Model, pass, path, field, odinValue, quetzValue);
                        }
                    }

                    HashSet<string> odinAttributes = GoldenMasterDiffRules.AttributeSet(a, true);
                    HashSet<string> quetzAttributes = GoldenMasterDiffRules.AttributeSet(b, false);
                    if (GoldenMasterDiffRules.IsButtonGroupMethod(a))
                    {
                        GoldenMasterDiffReport.Count(owner.report.RuleCounts, GoldenMasterDiffRules.RuleButtonGroupShowInInspector);
                    }

                    if (!odinAttributes.SetEquals(quetzAttributes))
                    {
                        owner.Record(result, result.Model, pass, path, "attributes", Except(odinAttributes, quetzAttributes), Except(quetzAttributes, odinAttributes));
                    }
                }

                /// <summary>True when the Phase 3 switch stopped the geometry comparison of this pass.</summary>
                private bool CompareGeometry(GoldenMasterProperty a, GoldenMasterProperty b, string path, double odinRelative, double quetzRelative,
                    int[] odinParents, int index)
                {
                    if (!a.visible || !b.visible)
                    {
                        if (a.visible == b.visible && !(IsZero(a) && IsZero(b)))
                        {
                            owner.Record(result, result.Geometry, pass, path, "geometry", Rect(a), Rect(b));
                        }

                        return false;
                    }

                    List<GoldenMasterDifference> differences = new List<GoldenMasterDifference>();
                    AddIfDifferent(differences, path, "x", a.x, b.x);
                    AddIfDifferent(differences, path, "width", a.width, b.width);
                    AddIfDifferent(differences, path, "height", a.height, b.height);
                    if (Math.Abs(odinRelative - quetzRelative) > GoldenMasterDiffRules.Tolerance)
                    {
                        differences.Add(Difference(pass, path, "y", Number(odinRelative), Number(quetzRelative)));
                    }

                    double odinY = GoldenMasterDiffRules.Coordinate(a.y);
                    double quetzY = GoldenMasterDiffRules.Coordinate(b.y);
                    if (result.FirstAbsoluteY == null && Math.Abs(odinY - quetzY) > GoldenMasterDiffRules.Tolerance)
                    {
                        result.FirstAbsoluteY = $"{pass} {path}: odin {Number(odinY)} quetz {Number(quetzY)}";
                    }

                    if (differences.Count == 0)
                    {
                        return false;
                    }

                    if (GoldenMasterDiffRules.IsPhaseThree(odinRecords, odinParents, index, owner.options.Phase))
                    {
                        result.PhaseThreeSwitch.Add($"{pass} {path} {differences[0].Field}");
                        return true;
                    }

                    foreach (GoldenMasterDifference difference in differences)
                    {
                        owner.Record(result, result.Geometry, pass, path, difference.Field, difference.Odin, difference.Quetz);
                    }

                    return false;
                }

                private void AddIfDifferent(List<GoldenMasterDifference> differences, string path, string field, float odinValue, float quetzValue)
                {
                    double a = GoldenMasterDiffRules.Coordinate(odinValue);
                    double b = GoldenMasterDiffRules.Coordinate(quetzValue);
                    if (Math.Abs(a - b) > GoldenMasterDiffRules.Tolerance)
                    {
                        differences.Add(Difference(pass, path, field, Number(a), Number(b)));
                    }
                }

                private static bool IsZero(GoldenMasterProperty record)
                {
                    return record.x == 0f && record.y == 0f && record.width == 0f && record.height == 0f;
                }

                private static string Rect(GoldenMasterProperty record)
                {
                    return $"({Number(GoldenMasterDiffRules.Coordinate(record.x))}, {Number(GoldenMasterDiffRules.Coordinate(record.y))}, " +
                        $"{Number(GoldenMasterDiffRules.Coordinate(record.width))}, {Number(GoldenMasterDiffRules.Coordinate(record.height))})";
                }

                private static string Except(HashSet<string> a, HashSet<string> b)
                {
                    List<string> names = new List<string>();
                    foreach (string name in a)
                    {
                        if (!b.Contains(name))
                        {
                            names.Add(name);
                        }
                    }

                    names.Sort(StringComparer.Ordinal);
                    return "[" + string.Join(", ", names) + "]";
                }
            }
        }
    }
}