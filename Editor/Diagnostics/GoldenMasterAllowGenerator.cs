using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>
    /// The allow rows of the accepted departures that follow from the two dumps themselves (GoldenMaster.md, Tolerant compare), so a
    /// project's compare needs no hand-written rows for them: Q28 for every entry Odin's dump dirtied, D13, D17, D18, D21 and D25
    /// (Decisions.md, Departures from Odin). Each rule is the twin of a gate generator; both write the same rows for the same dumps.
    /// Rows are allowlist lines: reason, entry key, pass, path glob, field, note.
    /// </summary>
    internal static class GoldenMasterAllowGenerator
    {
        private const string DefaultPass = "default";
        private const string ExpandedPass = "expanded";
        private const string MissingTypeMessage = "fault|Warning|Missing type ";
        private const string NullManagedType = "null";
        private const string NullReferenceState = "nullReference";
        private const double WideRowTolerance = 0.5;
        private const string D25Note = "a managed reference in a prefab instance or variant: Quetz records Unity's own override flag of its members, " +
            "which its property scope shows (bold, Unity's Revert); Odin flags only a new or retyped reference";

        /// <summary>
        /// The rows for Odin's and Quetz's entries (each in dump order) in <paramref name="scope"/> (gate: no fixture type, fixtures: only
        /// fixture types, all), in the order Q28, D13, D17, D18, D21, D25.
        /// </summary>
        public static List<string> Generate(GoldenMasterHeader odinHeader, IList<GoldenMasterEntry> odinEntries, IList<GoldenMasterEntry> quetzEntries,
            string scope)
        {
            List<GoldenMasterEntry> odin = InScope(odinEntries, scope);
            List<string> lines = new List<string>();
            lines.AddRange(DirtiedRows(odinHeader, odin));
            lines.AddRange(HeaderRows(odin).Lines);
            lines.AddRange(ReferenceBoxRows(odin).Lines);
            lines.AddRange(MissingTypeRows(odin, MissingSlots(InScope(quetzEntries, scope))).Lines);
            lines.AddRange(WideRowRows(odin).Lines);
            lines.AddRange(PrefabOverrideRows(odin).Lines);
            return lines;
        }

        /// <summary>An fnmatch literal: '[', '*' and '?' become one-character sets (GoldenMasterAllowlist.Glob).</summary>
        public static string Escape(string text)
        {
            StringBuilder builder = new StringBuilder();
            foreach (char c in text ?? string.Empty)
            {
                if (c == '[' || c == '*' || c == '?')
                {
                    builder.Append('[').Append(c).Append(']');
                }
                else
                {
                    builder.Append(c);
                }
            }

            return builder.ToString();
        }

        // Q28: Quetz's dirtied flag counts as a heal only on an entry Odin's drawing dirtied too.
        private static List<string> DirtiedRows(GoldenMasterHeader header, List<GoldenMasterEntry> entries)
        {
            List<KeyValuePair<string, string>> dirtied = new List<KeyValuePair<string, string>>();
            foreach (GoldenMasterEntry entry in entries)
            {
                if (entry.dirtied)
                {
                    dirtied.Add(new KeyValuePair<string, string>(entry.key ?? string.Empty, entry.type ?? string.Empty));
                }
            }

            dirtied.Sort((a, b) =>
            {
                int byKey = string.CompareOrdinal(a.Key, b.Key);
                return byKey != 0 ? byKey : string.CompareOrdinal(a.Value, b.Value);
            });
            string tool = Capitalized(header?.tool);
            List<string> lines = new List<string>();
            foreach (KeyValuePair<string, string> item in dirtied)
            {
                string shortType = item.Value.Substring(item.Value.LastIndexOf('.') + 1);
                lines.Add($"Q28\t{Escape(item.Key)}\t*\t*\tdirtied\t{tool} dirtied this entry on draw ({shortType})");
            }

            return lines;
        }

        // D13: a Header above a Unity [Min] row (76 px) or an AnimationCurve (73 px) is drawn twice by Odin; the record and its ancestors are
        // taller, nothing else moves.
        private static Rows HeaderRows(List<GoldenMasterEntry> entries)
        {
            Rows rows = new Rows("D13");
            foreach (GoldenMasterEntry entry in entries)
            {
                foreach (KeyValuePair<string, List<GoldenMasterProperty>> pass in Passes(entry))
                {
                    List<GoldenMasterProperty> records = pass.Value;
                    int[] parents = GoldenMasterDiffRules.Parents(records);
                    for (int index = 0; index < records.Count; index++)
                    {
                        GoldenMasterProperty record = records[index];
                        if (!HasAttribute(record, "Header") || !record.visible)
                        {
                            continue;
                        }

                        double height = Math.Round((double)record.height, 2);
                        bool isMin = HasAttribute(record, "Min") && height == 76d;
                        bool isCurve = record.valueType == "UnityEngine.AnimationCurve" && height == 73d;
                        if (!isMin && !isCurve)
                        {
                            continue;
                        }

                        string note = (isMin ? "Header above a Unity [Min] row" : "Header above an AnimationCurve") + ": Odin draws the Header twice, Quetz once";
                        for (int current = index; current >= 0; current = parents[current])
                        {
                            rows.Add(entry.key, pass.Key, Escape(records[current].path), "height", note);
                        }
                    }
                }
            }

            return rows;
        }

        // D17: Odin's collapsed reference box for an empty array another member shares, and the pair box of a shared empty array.
        private static Rows ReferenceBoxRows(List<GoldenMasterEntry> entries)
        {
            Rows rows = new Rows("D17");
            foreach (GoldenMasterEntry entry in entries)
            {
                foreach (KeyValuePair<string, List<GoldenMasterProperty>> pass in Passes(entry))
                {
                    List<GoldenMasterProperty> records = pass.Value;
                    int[] parents = GoldenMasterDiffRules.Parents(records);
                    for (int index = 0; index < records.Count; index++)
                    {
                        GoldenMasterProperty record = records[index];
                        bool reference = record.valueState == "reference";
                        if (!(reference || record.valueState == "referencePathConflict") || record.kind != GoldenMasterKinds.List || record.listCount != 0)
                        {
                            continue;
                        }

                        string path = record.path;
                        string note = reference
                            ? $"Odin reference box ({record.kind} {record.valueType})"
                            : $"Odin referencePathConflict box ({record.kind} {record.valueType}): one target shares its empty array";
                        foreach (string field in new[] { "valueState", "expanded", "geometry" })
                        {
                            rows.Add(entry.key, pass.Key, Escape(path), field, note);
                        }

                        foreach (string glob in SubtreeGlobs(path))
                        {
                            rows.Add(entry.key, pass.Key, glob, "extra", note + ": its content, drawn by Quetz");
                        }

                        // The ancestors hold the box, and an open composite takes the smaller margin of its children (Decisions.md, L1).
                        for (int parent = parents[index]; parent >= 0; parent = parents[parent])
                        {
                            foreach (string field in new[] { "height", "x", "width" })
                            {
                                rows.Add(entry.key, pass.Key, Escape(records[parent].path), field, note + ": ancestor");
                            }
                        }

                        if (!reference)
                        {
                            continue;
                        }

                        // The box has no margins: the gap after it differs, and y is compared relative to the previous sibling's bottom.
                        for (int sibling = index + 1; sibling < records.Count; sibling++)
                        {
                            if (parents[sibling] == parents[index] && records[sibling].visible)
                            {
                                rows.Add(entry.key, pass.Key, Escape(records[sibling].path), "y", note + ": the next sibling (the box has no margins)");
                                break;
                            }
                        }

                        // Below the root, the box's zero margins change the region's smallest margins: its siblings move sideways (L1). The open
                        // composite around a drawn box takes the smaller margin, so its own siblings move too, up to the root members or to a
                        // list, whose rows are laid out one by one.
                        for (int inner = index; parents[inner] >= 0; inner = parents[inner])
                        {
                            if (inner != index && (!record.visible || records[parents[inner]].kind == GoldenMasterKinds.List))
                            {
                                break;
                            }

                            string sideways = inner == index ? ": sibling inset (L1 placement)" : ": sibling of an ancestor, inset (L1 placement)";
                            for (int sibling = 0; sibling < records.Count; sibling++)
                            {
                                if (sibling == inner || parents[sibling] != parents[inner])
                                {
                                    continue;
                                }

                                foreach (string field in new[] { "x", "width" })
                                {
                                    rows.Add(entry.key, pass.Key, Escape(records[sibling].path), field, note + sideways);
                                    foreach (string glob in SubtreeGlobs(records[sibling].path))
                                    {
                                        rows.Add(entry.key, pass.Key, glob, field, note + ": content of an inset sibling");
                                    }
                                }
                            }
                        }
                    }
                }
            }

            return rows;
        }

        // The (entry, path) of every managed reference whose type no longer loads, from the Quetz dump's D18 warning.
        private static HashSet<string> MissingSlots(List<GoldenMasterEntry> entries)
        {
            HashSet<string> slots = new HashSet<string>(StringComparer.Ordinal);
            foreach (GoldenMasterEntry entry in entries)
            {
                foreach (KeyValuePair<string, List<GoldenMasterProperty>> pass in Passes(entry))
                {
                    foreach (GoldenMasterProperty record in pass.Value)
                    {
                        if (record.kind == GoldenMasterKinds.ManagedReference && HasMissingTypeMessage(record))
                        {
                            slots.Add(SlotKey(entry.key, record.path));
                        }
                    }
                }
            }

            return slots;
        }

        // D18: Odin draws a managed reference whose type is missing as null, 18 px, so Quetz's box makes it and its ancestors taller. A slot
        // that Odin drew with a value held a type that loaded then and no longer does: a lost type, not this departure, so it gets no row.
        private static Rows MissingTypeRows(List<GoldenMasterEntry> entries, HashSet<string> slots)
        {
            Rows rows = new Rows("D18");
            foreach (GoldenMasterEntry entry in entries)
            {
                foreach (KeyValuePair<string, List<GoldenMasterProperty>> pass in Passes(entry))
                {
                    List<GoldenMasterProperty> records = pass.Value;
                    int[] parents = GoldenMasterDiffRules.Parents(records);
                    for (int index = 0; index < records.Count; index++)
                    {
                        GoldenMasterProperty record = records[index];
                        if (record.kind != GoldenMasterKinds.ManagedReference || !slots.Contains(SlotKey(entry.key, record.path)) ||
                            record.managedType != NullManagedType || record.valueState != NullReferenceState)
                        {
                            continue;
                        }

                        string note = $"missing managed type at {record.path} (Odin: {record.managedType}, {record.valueState})";
                        foreach (string field in new[] { "valueState", "managedType", "expanded", "height" })
                        {
                            rows.Add(entry.key, pass.Key, Escape(record.path), field, note);
                        }

                        foreach (string glob in SubtreeGlobs(record.path))
                        {
                            rows.Add(entry.key, pass.Key, glob, "extra", note + ": content");
                        }

                        for (int parent = parents[index]; parent >= 0; parent = parents[parent])
                        {
                            rows.Add(entry.key, pass.Key, Escape(records[parent].path), "height", note + ": ancestor height");
                        }
                    }
                }
            }

            return rows;
        }

        // D21: a list row (not a table) whose right edge passes the L21 model's right edge, which Odin widened to its content.
        private static Rows WideRowRows(List<GoldenMasterEntry> entries)
        {
            Rows rows = new Rows("D21");
            foreach (GoldenMasterEntry entry in entries)
            {
                foreach (KeyValuePair<string, List<GoldenMasterProperty>> pass in Passes(entry))
                {
                    List<GoldenMasterProperty> records = pass.Value;
                    int[] parents = GoldenMasterDiffRules.Parents(records);
                    for (int index = 0; index < records.Count; index++)
                    {
                        GoldenMasterProperty row = records[index];
                        int parent = parents[index];
                        if (parent < 0 || !row.visible)
                        {
                            continue;
                        }

                        GoldenMasterProperty owner = records[parent];
                        if (owner.kind != GoldenMasterKinds.List || !owner.visible || HasAttribute(owner, "TableList"))
                        {
                            continue;
                        }

                        double right = (double)owner.x + owner.width - (owner.listRemoveVisible ? 20d : 4d);
                        double over = (double)row.x + row.width - right;
                        if (over <= WideRowTolerance)
                        {
                            continue;
                        }

                        string note = $"row {over.ToString("G6", CultureInfo.InvariantCulture)} px past the L21 right edge";
                        foreach (string field in new[] { "x", "width" })
                        {
                            rows.Add(entry.key, pass.Key, Escape(row.path), field, note);
                            foreach (string glob in SubtreeGlobs(row.path))
                            {
                                rows.Add(entry.key, pass.Key, glob, field, note + ": descendant");
                            }
                        }
                    }
                }
            }

            return rows;
        }

        // D25: inside a managed reference of a component entry (a prefab instance or variant can override it), Unity's own override flag. The
        // compare applies these rows only where Quetz adds a flag (GoldenMasterAllowlist.Match).
        private static Rows PrefabOverrideRows(List<GoldenMasterEntry> entries)
        {
            Rows rows = new Rows("D25");
            foreach (GoldenMasterEntry entry in entries)
            {
                bool component = entry.kind == GoldenMasterKinds.PrefabComponent || entry.kind == GoldenMasterKinds.SceneComponent ||
                    (entry.kind == GoldenMasterKinds.Pair && (entry.key ?? string.Empty).IndexOf('#') >= 0);
                if (!component)
                {
                    continue;
                }

                foreach (KeyValuePair<string, List<GoldenMasterProperty>> pass in Passes(entry))
                {
                    foreach (GoldenMasterProperty record in pass.Value)
                    {
                        if (record.kind != GoldenMasterKinds.ManagedReference)
                        {
                            continue;
                        }

                        rows.Add(entry.key, pass.Key, Escape(record.path), "prefabOverride", D25Note);
                        foreach (string glob in SubtreeGlobs(record.path))
                        {
                            rows.Add(entry.key, pass.Key, glob, "prefabOverride", D25Note);
                        }
                    }
                }
            }

            return rows;
        }

        private static List<GoldenMasterEntry> InScope(IList<GoldenMasterEntry> entries, string scope)
        {
            List<GoldenMasterEntry> result = new List<GoldenMasterEntry>();
            if (entries == null)
            {
                return result;
            }

            foreach (GoldenMasterEntry entry in entries)
            {
                bool fixture = GoldenMasterDiffRules.IsFixtureType(entry.type);
                if ((scope == GoldenMasterDiffOptions.ScopeGate && fixture) || (scope == GoldenMasterDiffOptions.ScopeFixtures && !fixture))
                {
                    continue;
                }

                result.Add(entry);
            }

            return result;
        }

        private static IEnumerable<KeyValuePair<string, List<GoldenMasterProperty>>> Passes(GoldenMasterEntry entry)
        {
            yield return new KeyValuePair<string, List<GoldenMasterProperty>>(DefaultPass, entry.properties ?? new List<GoldenMasterProperty>());
            yield return new KeyValuePair<string, List<GoldenMasterProperty>>(ExpandedPass, entry.expanded ?? new List<GoldenMasterProperty>());
        }

        // Every descendant path of a record: members after a dot and elements after a bracket.
        private static string[] SubtreeGlobs(string path)
        {
            string escaped = Escape(path);
            return new[] { escaped + ".*", escaped + "[[]*" };
        }

        private static bool HasAttribute(GoldenMasterProperty record, string name)
        {
            return record.attributes != null && Array.IndexOf(record.attributes, name) >= 0;
        }

        private static bool HasMissingTypeMessage(GoldenMasterProperty record)
        {
            if (record.messages == null)
            {
                return false;
            }

            foreach (string message in record.messages)
            {
                if (message != null && message.StartsWith(MissingTypeMessage, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static string SlotKey(string entryKey, string path)
        {
            return (entryKey ?? string.Empty) + "\n" + (path ?? string.Empty);
        }

        private static string Capitalized(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            return char.ToUpperInvariant(text[0]) + text.Substring(1).ToLowerInvariant();
        }

        /// <summary>One reason's rows in insertion order, each (entry, pass, path glob, field) once.</summary>
        private sealed class Rows
        {
            private readonly string reason;
            private readonly HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);

            public readonly List<string> Lines = new List<string>();

            public Rows(string reason)
            {
                this.reason = reason;
            }

            public void Add(string entryKey, string passName, string pathGlob, string field, string note)
            {
                string key = $"{entryKey}\t{passName}\t{pathGlob}\t{field}";
                if (seen.Add(key))
                {
                    Lines.Add($"{reason}\t{Escape(entryKey)}\t{passName}\t{pathGlob}\t{field}\t{note}");
                }
            }
        }
    }
}