using System;
using System.Collections.Generic;
using System.Text;
using PD.QuetzInspector.Migration.Rewrite;

namespace PD.QuetzInspector.Migration.Traces
{
    /// <summary>
    /// Plans the byte-exact edits that take Odin out of configuration files: '.gitignore' rules, '-define:ODIN_*' in response files,
    /// ODIN_ tokens of a platform-defines list, Sirenix assemblies in link.xml, Odin entries of asmdef files, and Sirenix packages in the
    /// manifest and the lock. Every other byte stays as it is; whatever a rule cannot remove is left for the rescan to report.
    /// </summary>
    internal static class TraceConfigEdits
    {
        private static readonly string[] DefinePrefixes = { "-define:", "/define:", "-d:", "/d:" };

        /// <summary>The edits for one config file, chosen by its name; empty when the file type has no rule.</summary>
        public static List<ByteEdit> Plan(string projectPath, byte[] bytes, HashSet<string> guids, List<MigrationFinding> findings)
        {
            List<ByteEdit> edits = new List<ByteEdit>();
            string name = OdinTraceScan.FileName(projectPath);
            if (string.Equals(projectPath, "Packages/manifest.json", StringComparison.OrdinalIgnoreCase))
            {
                PackageDependencies(bytes, TraceRules.ManifestDependency, edits);
            }
            else if (string.Equals(projectPath, "Packages/packages-lock.json", StringComparison.OrdinalIgnoreCase))
            {
                PackageDependencies(bytes, TraceRules.LockDependency, edits);
            }
            else if (string.Equals(name, ".gitignore", StringComparison.OrdinalIgnoreCase))
            {
                GitIgnore(bytes, edits);
            }
            else if (name.EndsWith(".rsp", StringComparison.OrdinalIgnoreCase))
            {
                ResponseFile(bytes, edits);
            }
            else if (OdinTraceScan.IsPlatformDefinesName(name))
            {
                PlatformDefines(bytes, edits);
            }
            else if (string.Equals(name, "link.xml", StringComparison.OrdinalIgnoreCase))
            {
                LinkXml(bytes, edits);
            }
            else if (name.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".asmref", StringComparison.OrdinalIgnoreCase))
            {
                AssemblyDefinition(projectPath, bytes, guids, edits, findings);
            }

            return edits;
        }

        /// <summary>Every line that names Sirenix or Odin, or an ODIN_ symbol, goes; a comment line above such rules usually names Odin too.</summary>
        public static void GitIgnore(byte[] bytes, List<ByteEdit> edits)
        {
            List<LineSpan> lines = TraceText.SplitLines(bytes);
            List<int> remove = new List<int>();
            for (int i = 0; i < lines.Count; i++)
            {
                if (TraceText.HasTrace(TraceText.Decode(bytes, lines[i].Start, lines[i].ContentEnd)))
                {
                    remove.Add(i);
                }
            }

            RemoveLines(bytes, lines, remove, TraceRules.GitIgnoreLine, edits);
        }

        /// <summary>
        /// A '-define:' (or '/define:', '-d:', '/d:') line loses its ODIN_ symbols, and goes when none is left. A line holding more than
        /// one option is left for a person.
        /// </summary>
        public static void ResponseFile(byte[] bytes, List<ByteEdit> edits)
        {
            List<LineSpan> lines = TraceText.SplitLines(bytes);
            List<int> remove = new List<int>();
            for (int i = 0; i < lines.Count; i++)
            {
                string text = TraceText.Decode(bytes, lines[i].Start, lines[i].ContentEnd);
                if (!TraceText.HasOdinDefine(text))
                {
                    continue;
                }

                string trimmed = text.Trim();
                string prefix = null;
                foreach (string candidate in DefinePrefixes)
                {
                    if (trimmed.StartsWith(candidate, StringComparison.OrdinalIgnoreCase))
                    {
                        prefix = trimmed.Substring(0, candidate.Length);
                        break;
                    }
                }

                if (prefix == null || trimmed.IndexOf(' ') >= 0 || trimmed.IndexOf('\t') >= 0)
                {
                    continue;
                }

                string value = trimmed.Substring(prefix.Length);
                char separator = value.IndexOf(',') >= 0 && value.IndexOf(';') < 0 ? ',' : ';';
                List<string> kept = new List<string>();
                foreach (string symbol in value.Split(';', ','))
                {
                    if (symbol.Trim().Length > 0 && !IsOdinSymbol(symbol.Trim()))
                    {
                        kept.Add(symbol.Trim());
                    }
                }

                if (kept.Count == 0)
                {
                    remove.Add(i);
                    continue;
                }

                int leading = text.Length - text.TrimStart().Length;
                int trailing = text.Length - text.TrimEnd().Length;
                string replaced = text.Substring(0, leading) + prefix + string.Join(separator.ToString(), kept) + text.Substring(text.Length - trailing);
                AddLineReplacement(bytes, lines[i], i + 1, replaced, TraceRules.ResponseFileDefine, edits);
            }

            RemoveLines(bytes, lines, remove, TraceRules.ResponseFileDefine, edits);
        }

        /// <summary>
        /// A ';'-separated defines list that a build tool generated from Player Settings ("*platform_defines*.txt") loses every ODIN_
        /// token; the other tokens keep their order.
        /// </summary>
        public static void PlatformDefines(byte[] bytes, List<ByteEdit> edits)
        {
            List<LineSpan> lines = TraceText.SplitLines(bytes);
            for (int i = 0; i < lines.Count; i++)
            {
                string text = TraceText.Decode(bytes, lines[i].Start, lines[i].ContentEnd);
                if (!TraceText.HasOdinDefine(text))
                {
                    continue;
                }

                List<string> kept = new List<string>();
                foreach (string token in text.Split(';'))
                {
                    if (!IsOdinSymbol(token.Trim()))
                    {
                        kept.Add(token);
                    }
                }

                AddLineReplacement(bytes, lines[i], i + 1, string.Join(";", kept), TraceRules.PlatformDefines, edits);
            }
        }

        /// <summary>An '&lt;assembly&gt;' element that names Sirenix goes: a self-closing line, or the lines up to its '&lt;/assembly&gt;'.</summary>
        public static void LinkXml(byte[] bytes, List<ByteEdit> edits)
        {
            List<LineSpan> lines = TraceText.SplitLines(bytes);
            List<int> remove = new List<int>();
            for (int i = 0; i < lines.Count; i++)
            {
                string text = TraceText.Decode(bytes, lines[i].Start, lines[i].ContentEnd).Trim();
                if (!TraceText.HasSirenix(text) || !text.StartsWith("<assembly", StringComparison.Ordinal))
                {
                    continue;
                }

                if (text.EndsWith("/>", StringComparison.Ordinal))
                {
                    remove.Add(i);
                    continue;
                }

                for (int j = i; j < lines.Count; j++)
                {
                    if (TraceText.Decode(bytes, lines[j].Start, lines[j].ContentEnd).IndexOf("</assembly>", StringComparison.Ordinal) >= 0)
                    {
                        for (int k = i; k <= j; k++)
                        {
                            remove.Add(k);
                        }

                        i = j;
                        break;
                    }
                }
            }

            RemoveLines(bytes, lines, remove, TraceRules.LinkXmlAssembly, edits);
        }

        /// <summary>
        /// In an asmdef or asmref: references and precompiled references that name Sirenix or a GUID of an Odin asset, version defines
        /// that define an ODIN_ symbol or follow a Sirenix package, and define constraints of the form "!ODIN_X", which always hold now.
        /// A constraint that requires an ODIN_ symbol is an error: the assembly never compiles without Odin, and dropping the constraint
        /// would compile code written for Odin.
        /// </summary>
        public static void AssemblyDefinition(string projectPath, byte[] bytes, HashSet<string> guids, List<ByteEdit> edits, List<MigrationFinding> findings)
        {
            int root = JsonSpans.RootObject(bytes);
            if (root < 0)
            {
                return;
            }

            string[] keys = { "references", "precompiledReferences", "defineConstraints", "versionDefines" };
            foreach (string key in keys)
            {
                if (!JsonSpans.TryFindMember(bytes, root, key, out JsonElement member) || bytes[member.ValueStart] != (byte)'[')
                {
                    continue;
                }

                List<JsonElement> elements = JsonSpans.Elements(bytes, member.ValueStart);
                if (elements == null)
                {
                    continue;
                }

                bool[] remove = new bool[elements.Count];
                for (int i = 0; i < elements.Count; i++)
                {
                    remove[i] = ShouldRemove(key, bytes, elements[i], guids, projectPath, findings);
                }

                string rule = key == "defineConstraints" ? TraceRules.AsmdefConstraint :
                    key == "versionDefines" ? TraceRules.AsmdefVersionDefine : TraceRules.AsmdefReference;
                AddRemovals(bytes, JsonSpans.Removals(bytes, member.ValueStart, elements, remove), rule, edits);
            }
        }

        /// <summary>Members of the top-level "dependencies" object whose package name contains "sirenix".</summary>
        public static void PackageDependencies(byte[] bytes, string rule, List<ByteEdit> edits)
        {
            int root = JsonSpans.RootObject(bytes);
            if (root < 0 || !JsonSpans.TryFindMember(bytes, root, "dependencies", out JsonElement dependencies) ||
                bytes[dependencies.ValueStart] != (byte)'{')
            {
                return;
            }

            List<JsonElement> members = JsonSpans.Elements(bytes, dependencies.ValueStart);
            if (members == null)
            {
                return;
            }

            bool[] remove = new bool[members.Count];
            for (int i = 0; i < members.Count; i++)
            {
                remove[i] = TraceText.HasSirenix(members[i].Key);
            }

            AddRemovals(bytes, JsonSpans.Removals(bytes, dependencies.ValueStart, members, remove), rule, edits);
        }

        /// <summary>An ODIN_ symbol on its own: "ODIN_" and then letters, digits and underscores only.</summary>
        public static bool IsOdinSymbol(string token)
        {
            if (token == null || !token.StartsWith("ODIN_", StringComparison.Ordinal))
            {
                return false;
            }

            foreach (char c in token)
            {
                if (!TraceText.IsAsciiLetter(c) && !char.IsDigit(c) && c != '_')
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Removes whole lines, given by ascending index. Consecutive lines become one edit. A run that ends with a last line without a
        /// terminator also takes the terminator before it, so a file without a final newline keeps having none.
        /// </summary>
        public static void RemoveLines(byte[] bytes, List<LineSpan> lines, List<int> indices, string rule, List<ByteEdit> edits)
        {
            int k = 0;
            while (k < indices.Count)
            {
                int first = indices[k];
                int last = first;
                while (k + 1 < indices.Count && indices[k + 1] == last + 1)
                {
                    last = indices[++k];
                }

                k++;
                int start = lines[first].Start;
                int end = lines[last].End;
                if (!lines[last].HasTerminator && first > 0)
                {
                    start = lines[first - 1].ContentEnd;
                }

                string before = TraceText.Snippet(bytes, lines[first]);
                if (last > first)
                {
                    before += $" (and {last - first} more line{(last - first == 1 ? string.Empty : "s")})";
                }

                edits.Add(new ByteEdit(start, end - start, Array.Empty<byte>(), rule, first + 1, before, string.Empty));
            }
        }

        private static bool ShouldRemove(string key, byte[] bytes, JsonElement element, HashSet<string> guids, string projectPath,
            List<MigrationFinding> findings)
        {
            if (key == "versionDefines")
            {
                string define = JsonSpans.MemberString(bytes, element, "define");
                string package = JsonSpans.MemberString(bytes, element, "name");
                return (define != null && TraceText.HasOdinDefine(define)) || TraceText.HasSirenix(package);
            }

            string value = JsonSpans.StringValue(bytes, element);
            if (value == null)
            {
                return false;
            }

            if (key == "defineConstraints")
            {
                string constraint = value.Trim();
                if (constraint.StartsWith("!", StringComparison.Ordinal) && IsOdinSymbol(constraint.Substring(1).Trim()))
                {
                    return true;
                }

                if (TraceText.HasOdinDefine(constraint))
                {
                    findings.Add(MigrationFinding.Error(TraceFindingCodes.PositiveOdinConstraint, TraceCategories.Cleanup,
                        $"The define constraint \"{constraint}\" needs an ODIN_ symbol, so the assembly no longer compiles. Delete the assembly, or " +
                        "port its code and drop the constraint.", projectPath, LineOf(bytes, element.Start), 0, constraint));
                }

                return false;
            }

            if (TraceText.HasSirenix(value))
            {
                return true;
            }

            return value.StartsWith("GUID:", StringComparison.OrdinalIgnoreCase) && guids != null &&
                   guids.Contains(value.Substring(5).Trim().ToLowerInvariant());
        }

        private static void AddRemovals(byte[] bytes, List<JsonRemoval> removals, string rule, List<ByteEdit> edits)
        {
            foreach (JsonRemoval removal in removals)
            {
                // Reported from the first removed element on, past the comma and line break a trailing removal starts with.
                int first = removal.Start;
                while (first < removal.End && (bytes[first] == (byte)',' || char.IsWhiteSpace((char)bytes[first])))
                {
                    first++;
                }

                string removed = Collapse(TraceText.Decode(bytes, first, removal.End));
                edits.Add(new ByteEdit(removal.Start, removal.End - removal.Start, Array.Empty<byte>(), rule, LineOf(bytes, first),
                    TraceText.Shorten(removed), string.Empty));
            }
        }

        // Replaces a line's text, unless its bytes do not survive a UTF-8 round trip, which an edit through a string would alter.
        private static void AddLineReplacement(byte[] bytes, LineSpan line, int number, string text, string rule, List<ByteEdit> edits)
        {
            string before = TraceText.Decode(bytes, line.Start, line.ContentEnd);
            byte[] original = new byte[line.ContentEnd - line.Start];
            Buffer.BlockCopy(bytes, line.Start, original, 0, original.Length);
            if (!Same(TraceText.Encode(before), original) || string.Equals(before, text, StringComparison.Ordinal))
            {
                return;
            }

            edits.Add(new ByteEdit(line.Start, line.ContentEnd - line.Start, TraceText.Encode(text), rule, number, TraceText.Shorten(before.Trim()),
                TraceText.Shorten(text.Trim())));
        }

        private static bool Same(byte[] a, byte[] b)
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

        private static int LineOf(byte[] bytes, int offset)
        {
            int line = 1;
            for (int i = 0; i < offset && i < bytes.Length; i++)
            {
                if (bytes[i] == (byte)'\n')
                {
                    line++;
                }
            }

            return line;
        }

        private static string Collapse(string text)
        {
            StringBuilder result = new StringBuilder(text.Length);
            bool space = false;
            foreach (char c in text)
            {
                if (char.IsWhiteSpace(c))
                {
                    space = result.Length > 0;
                    continue;
                }

                if (space)
                {
                    result.Append(' ');
                    space = false;
                }

                result.Append(c);
            }

            return result.ToString();
        }
    }
}