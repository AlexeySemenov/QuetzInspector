using System;
using System.Collections.Generic;
using System.Text;
using PD.QuetzInspector.Migration.CSharp;
using PD.QuetzInspector.Migration.Mapping;

namespace PD.QuetzInspector.Migration.Rewrite
{
    /// <summary>
    /// Plans the byte edits of one file: the catalog patch first, then the rewrite map (usings, qualified names, editor types,
    /// removed attributes) and the removal of usings the map made duplicate. Code inside Odin-guarded '#if' branches and under
    /// third-party roots is never touched. A planned file has passed every self-check.
    /// </summary>
    internal sealed class FileRewriter
    {
        private const string SirenixIdentifier = "Sirenix";

        private readonly CSharpSource source;
        private readonly List<MigrationFinding> findings;
        private readonly List<ByteEdit> edits = new List<ByteEdit>();
        private readonly List<LineDeletion> lineDeletions = new List<LineDeletion>();
        private readonly HashSet<string> imports = new HashSet<string>(StringComparer.Ordinal);
        private IReadOnlyList<UsingDirective> usings;
        private bool failed;

        private FileRewriter(CSharpSource source, List<MigrationFinding> findings)
        {
            this.source = source;
            this.findings = findings;
        }

        /// <summary>
        /// The planned file, or null when the file needs no edit or cannot be planned; in the second case an error finding says why.
        /// </summary>
        public static PlannedFile Plan(CSharpSource source, List<MigrationFinding> findings)
        {
            if (MigrationPaths.IsThirdParty(source.Path))
            {
                return null;
            }

            if (source.Encoding != SourceEncoding.Utf8)
            {
                Encoding encoding = source.Encoding == SourceEncoding.Utf16LittleEndian ? Encoding.Unicode : Encoding.BigEndianUnicode;
                if (encoding.GetString(source.Bytes).Contains(SirenixIdentifier))
                {
                    findings.Add(MigrationFinding.Error(MigrationFindingCodes.UnsupportedEncoding, MigrationCategories.Source,
                        "The file is UTF-16 encoded and mentions Sirenix; the code transfer only edits UTF-8 files. Re-save it as UTF-8 first.", source.Path));
                }

                return null;
            }

            List<MigrationFinding> local = new List<MigrationFinding>();
            FileRewriter rewriter = new FileRewriter(source, local);
            rewriter.Collect();
            bool needsEdits = rewriter.edits.Count > 0 || rewriter.failed;
            if (source.HasLexErrors && (needsEdits || ContainsAscii(source.Bytes, SirenixIdentifier) || MisspellsMappedName(source)))
            {
                foreach (CSharpLexError error in source.LexErrors)
                {
                    string branch = source.IsInsidePreprocessorBranch(error.Offset)
                        ? " It lies inside an #if branch: the code transfer reads every branch, including ones the compiler skips, so text there must lex as C#; make it a comment."
                        : string.Empty;
                    findings.Add(MigrationFinding.Error(MigrationFindingCodes.LexError, MigrationCategories.Source,
                        $"Lex error in a file that mentions Sirenix: {error.Message}. The file is not rewritten.{branch}", source.Path, error.Line,
                        source.ColumnOf(error.Offset), LineText(source, error.Line)));
                }

                return null;
            }

            findings.AddRange(local);
            if (rewriter.failed)
            {
                return null;
            }

            if (rewriter.edits.Count == 0)
            {
                int missed = CountMappedForms(source, out int missedLine);
                if (missed > 0)
                {
                    findings.Add(MigrationFinding.Error(MigrationFindingCodes.SelfCheckSirenixLeft, MigrationCategories.Rewrite,
                        $"{missed} mapped Sirenix reference(s) found, but no edit was planned for them.", source.Path, missedLine, 0, LineText(source, missedLine)));
                }

                return null;
            }

            List<ByteEdit> sorted = new List<ByteEdit>(rewriter.edits);
            if (!ByteEditSet.TrySort(sorted, out ByteEdit first, out ByteEdit second))
            {
                findings.Add(MigrationFinding.Error(MigrationFindingCodes.OverlappingEdits, MigrationCategories.Rewrite,
                    $"Two edits overlap ({first.Rule} at line {first.Line} and {second.Rule} at line {second.Line}); the file is not rewritten.", source.Path,
                    second.Line, 0, LineText(source, second.Line)));
                return null;
            }

            byte[] newBytes = ByteEditSet.Apply(source.Bytes, sorted);
            if (!SelfCheck(source, sorted, newBytes, findings))
            {
                return null;
            }

            return new PlannedFile(source.Path, source.Bytes, newBytes, sorted);
        }

        /// <summary>
        /// How many forms the rewrite map covers are present outside Odin-guarded branches: mapped plain usings, qualified mapped
        /// names, mapped editor type names in files that import their namespace or its Quetz target, removed attributes and the
        /// patch trigger. Zero after a correct rewrite.
        /// </summary>
        public static int CountMappedForms(CSharpSource source, out int firstLine)
        {
            firstLine = 0;
            int count = 0;
            IReadOnlyList<UsingDirective> directives = UsingDirectiveReader.Read(source);
            HashSet<string> imported = new HashSet<string>(StringComparer.Ordinal);
            foreach (UsingDirective directive in directives)
            {
                if (source.IsOdinGuarded(directive.Region) || !directive.IsPlain)
                {
                    continue;
                }

                imported.Add(directive.Name);
                if (RewriteMap.FindNamespace(directive.Name) != null)
                {
                    Note(ref count, ref firstLine, directive.Line);
                }
            }

            CountMappedNames(source, source.Tokens, directives, imported, false, ref count, ref firstLine);
            CountMappedNames(source, source.NestedTokens, directives, imported, true, ref count, ref firstLine);
            foreach (AttributeSection section in AttributeReader.Read(source))
            {
                foreach (AttributeApplication application in section.Applications)
                {
                    if (!source.IsOdinGuarded(application.Region) && IsRemovedAttribute(application, imported, true))
                    {
                        Note(ref count, ref firstLine, application.Line);
                    }
                }
            }

            return count;
        }

        private static void CountMappedNames(CSharpSource source, IReadOnlyList<CSharpToken> tokens, IReadOnlyList<UsingDirective> directives, HashSet<string> imported,
            bool nested, ref int count, ref int firstLine)
        {
            for (int i = 0; i < tokens.Count; i++)
            {
                CSharpToken token = tokens[i];
                if (token.Kind != CSharpTokenKind.Identifier || source.IsOdinGuarded(token.Region) || (!nested && IsInsideUsing(directives, token.Start)))
                {
                    continue;
                }

                string name = source.IdentifierName(token);
                if (name == CatalogToolbarSelectorPatch.TriggerIdentifier)
                {
                    Note(ref count, ref firstLine, token.Line);
                    continue;
                }

                if (IsQualifiedContinuation(source, tokens, i))
                {
                    continue;
                }

                if (name == SirenixIdentifier)
                {
                    List<int> segments = ReadSegments(source, tokens, i);
                    NamespaceRule rule = LongestRule(source, tokens, segments);
                    if (rule == null)
                    {
                        continue;
                    }

                    if (rule.Source == RewriteMap.AttributesNamespace ||
                        RewriteMap.FindType(rule.Source, source.IdentifierName(tokens[segments[rule.SourceSegments.Count]])) != null)
                    {
                        Note(ref count, ref firstLine, token.Line);
                    }

                    continue;
                }

                TypeRule typeRule = RewriteMap.FindTypeByName(name);
                if (typeRule != null && (imported.Contains(typeRule.SourceNamespace) || imported.Contains(typeRule.TargetNamespace)))
                {
                    Note(ref count, ref firstLine, token.Line);
                }
            }
        }

        private static void Note(ref int count, ref int firstLine, int line)
        {
            if (count == 0)
            {
                firstLine = line;
            }

            count++;
        }

        private void Collect()
        {
            usings = UsingDirectiveReader.Read(source);
            foreach (UsingDirective directive in usings)
            {
                if (directive.IsPlain && !source.IsOdinGuarded(directive.Region))
                {
                    imports.Add(directive.Name);
                }
            }

            PlanPatch();
            PlanUsings();
            PlanQualifiedNames(source.Tokens, false);
            PlanQualifiedNames(source.NestedTokens, true);
            PlanEditorTypes(source.Tokens, false);
            PlanEditorTypes(source.NestedTokens, true);
            PlanRemovedAttributes();
            FlushLineDeletions();
            ReportGuardedMentions();
        }

        private void PlanPatch()
        {
            bool triggered = false;
            foreach (CSharpToken token in source.Tokens)
            {
                if (IsUnguardedIdentifier(token, CatalogToolbarSelectorPatch.TriggerIdentifier))
                {
                    triggered = true;
                    break;
                }
            }

            foreach (CSharpToken token in source.NestedTokens)
            {
                if (IsUnguardedIdentifier(token, CatalogToolbarSelectorPatch.TriggerIdentifier))
                {
                    triggered = true;
                    break;
                }
            }

            if (!triggered)
            {
                return;
            }

            List<PatchMatch> matches = new List<PatchMatch>();
            foreach (PatchMatch match in CatalogToolbarSelectorPatch.FindMatches(source))
            {
                if (IsPatchableCode(match))
                {
                    matches.Add(match);
                }
            }

            if (matches.Count != 1)
            {
                failed = true;
                findings.Add(MigrationFinding.Error(MigrationFindingCodes.PatchAnchor, MigrationCategories.Rewrite,
                    $"The file uses {CatalogToolbarSelectorPatch.TriggerIdentifier}, and the code transfer replaces it only through the catalog toolbar selector patch, " +
                    $"whose anchor must match exactly once; it matches {matches.Count} time(s). Replace the selector by hand or align the code with the anchor.",
                    source.Path, matches.Count > 0 ? matches[0].FirstLine : FirstLineOf(CatalogToolbarSelectorPatch.TriggerIdentifier)));
                return;
            }

            PatchMatch only = matches[0];
            int start = source.LineStart(only.FirstLine);
            int contentEnd = source.LineContentEnd(only.LastLine);
            int end = source.LineEnd(only.LastLine);
            byte[] indentation = CatalogToolbarSelectorPatch.IndentationOf(source, only.FirstLine);
            byte[] text = Encoding.ASCII.GetBytes(CatalogToolbarSelectorPatch.Replacement);
            byte[] replacement = new byte[indentation.Length + text.Length + (end - contentEnd)];
            Array.Copy(indentation, 0, replacement, 0, indentation.Length);
            Array.Copy(text, 0, replacement, indentation.Length, text.Length);
            Array.Copy(source.Bytes, contentEnd, replacement, indentation.Length + text.Length, end - contentEnd);
            AddEdit(start, end - start, replacement, RewriteRules.Patch, only.FirstLine, source.Text(start, contentEnd - start),
                source.Text(start, indentation.Length) + CatalogToolbarSelectorPatch.Replacement);
        }

        // The first anchor line starts with the trigger as unguarded code, and no token of the anchor is Odin-guarded.
        private bool IsPatchableCode(PatchMatch match)
        {
            int start = source.LineStart(match.FirstLine);
            int end = source.LineContentEnd(match.LastLine);
            int first = FirstTokenAtOrAfter(start);
            if (first >= source.Tokens.Count || source.Tokens[first].Line != match.FirstLine ||
                !source.IsIdentifier(source.Tokens[first], CatalogToolbarSelectorPatch.TriggerIdentifier))
            {
                return false;
            }

            for (int i = first; i < source.Tokens.Count && source.Tokens[i].Start < end; i++)
            {
                if (source.IsOdinGuarded(source.Tokens[i].Region))
                {
                    return false;
                }
            }

            return true;
        }

        private void PlanUsings()
        {
            List<UsingEntry> entries = new List<UsingEntry>();
            foreach (UsingDirective directive in usings)
            {
                if (!directive.IsPlain || source.IsOdinGuarded(directive.Region))
                {
                    continue;
                }

                NamespaceRule rule = RewriteMap.FindNamespace(directive.Name);
                entries.Add(new UsingEntry(directive, rule != null ? rule.Target : directive.Name, rule != null, entries.Count, RegionDepth(directive.Region)));
            }

            List<UsingEntry> ordered = new List<UsingEntry>(entries);
            ordered.Sort((a, b) => a.Depth != b.Depth ? a.Depth.CompareTo(b.Depth) : a.Order.CompareTo(b.Order));

            // Directives the map leaves alone all stay, so a mapped using goes whether its target's directive is before or after it.
            List<UsingEntry> kept = new List<UsingEntry>();
            foreach (UsingEntry entry in ordered)
            {
                if (!entry.Mapped)
                {
                    kept.Add(entry);
                }
            }

            foreach (UsingEntry entry in ordered)
            {
                if (!entry.Mapped)
                {
                    continue;
                }

                bool duplicate = false;
                foreach (UsingEntry other in kept)
                {
                    if (other.Target == entry.Target && other.Directive.Scope == entry.Directive.Scope &&
                        source.IsSameOrAncestorRegion(other.Directive.Region, entry.Directive.Region))
                    {
                        duplicate = true;
                        break;
                    }
                }

                if (duplicate)
                {
                    entry.Delete = true;
                }
                else
                {
                    kept.Add(entry);
                }
            }

            // A directive inside an #if that a renamed using of the same scope now imports from an enclosing branch is redundant.
            foreach (UsingEntry entry in entries)
            {
                if (entry.Mapped)
                {
                    continue;
                }

                foreach (UsingEntry other in kept)
                {
                    if (other.Mapped && other.Target == entry.Target && other.Directive.Scope == entry.Directive.Scope &&
                        other.Directive.Region != entry.Directive.Region && source.IsSameOrAncestorRegion(other.Directive.Region, entry.Directive.Region))
                    {
                        entry.Delete = true;
                        break;
                    }
                }
            }

            foreach (UsingEntry entry in entries)
            {
                UsingDirective directive = entry.Directive;
                if (entry.Delete)
                {
                    DeleteSpan(directive.Start, directive.End, RewriteRules.UsingDuplicate, directive.Line);
                    continue;
                }

                if (!entry.Mapped)
                {
                    continue;
                }

                int start = directive.HasGlobalQualifier ? source.Tokens[directive.NameFirstToken + 2].Start : directive.NameStart;
                ReplaceName(start, directive.NameEnd, entry.Target, RewriteRules.Using, directive.Line);
            }
        }

        private void PlanQualifiedNames(IReadOnlyList<CSharpToken> tokens, bool nested)
        {
            for (int i = 0; i < tokens.Count; i++)
            {
                CSharpToken token = tokens[i];
                if (!IsUnguardedIdentifier(token, SirenixIdentifier) || (!nested && IsInsideUsing(usings, token.Start)) || IsQualifiedContinuation(source, tokens, i))
                {
                    continue;
                }

                List<int> segments = ReadSegments(source, tokens, i);
                NamespaceRule rule = LongestRule(source, tokens, segments);
                if (rule == null)
                {
                    continue;
                }

                int namespaceSegments = rule.SourceSegments.Count;
                if (rule.Source == RewriteMap.AttributesNamespace)
                {
                    ReplaceName(token.Start, tokens[segments[namespaceSegments - 1]].End, rule.Target, RewriteRules.QualifiedName, token.Line);
                    continue;
                }

                TypeRule typeRule = RewriteMap.FindType(rule.Source, source.IdentifierName(tokens[segments[namespaceSegments]]));
                if (typeRule != null)
                {
                    ReplaceName(token.Start, tokens[segments[namespaceSegments]].End, typeRule.TargetFullName, RewriteRules.QualifiedName, token.Line);
                }
            }
        }

        private void PlanEditorTypes(IReadOnlyList<CSharpToken> tokens, bool nested)
        {
            for (int i = 0; i < tokens.Count; i++)
            {
                CSharpToken token = tokens[i];
                if (token.Kind != CSharpTokenKind.Identifier || source.IsOdinGuarded(token.Region))
                {
                    continue;
                }

                TypeRule rule = RewriteMap.FindTypeByName(source.IdentifierName(token));
                if (rule == null || !imports.Contains(rule.SourceNamespace) || (!nested && IsInsideUsing(usings, token.Start)) ||
                    IsQualifiedContinuation(source, tokens, i))
                {
                    continue;
                }

                AddEdit(token.Start, token.Length, Encoding.ASCII.GetBytes(rule.TargetName), RewriteRules.EditorType, token.Line, source.TextOf(token), rule.TargetName);
            }
        }

        private void PlanRemovedAttributes()
        {
            foreach (AttributeSection section in AttributeReader.Read(source))
            {
                IReadOnlyList<AttributeApplication> applications = section.Applications;
                bool[] removed = new bool[applications.Count];
                int removedCount = 0;
                for (int a = 0; a < applications.Count; a++)
                {
                    if (!source.IsOdinGuarded(applications[a].Region) && IsRemovedAttribute(applications[a], imports, false))
                    {
                        removed[a] = true;
                        removedCount++;
                    }
                }

                if (removedCount == 0)
                {
                    continue;
                }

                if (removedCount == applications.Count)
                {
                    DeleteSpan(section.Start, section.End, RewriteRules.RemovedAttribute, section.Line);
                    continue;
                }

                for (int a = 0; a < applications.Count; a++)
                {
                    if (!removed[a])
                    {
                        continue;
                    }

                    int last = a;
                    while (last + 1 < applications.Count && removed[last + 1])
                    {
                        last++;
                    }

                    int start;
                    int end;
                    if (last + 1 < applications.Count)
                    {
                        start = applications[a].Start;
                        end = applications[last + 1].Start;
                    }
                    else
                    {
                        start = applications[a - 1].End;
                        end = applications[last].End;
                    }

                    if (source.ContainsComment(start, end))
                    {
                        findings.Add(MigrationFinding.Warning(MigrationFindingCodes.CommentInRewrittenName, MigrationCategories.Rewrite,
                            "A comment inside the removed attribute is removed with it.", source.Path, applications[a].Line, 0, LineText(source, applications[a].Line)));
                    }

                    AddEdit(start, end - start, Array.Empty<byte>(), RewriteRules.RemovedAttribute, applications[a].Line, source.Text(start, end - start), string.Empty);
                    a = last;
                }
            }
        }

        private static bool IsRemovedAttribute(AttributeApplication application, HashSet<string> imported, bool includeTargets)
        {
            RemovedAttributeRule rule = RewriteMap.FindRemovedAttribute(application.ShortName);
            if (rule == null)
            {
                return false;
            }

            if (application.Qualifier.Length > 0)
            {
                return application.Qualifier == rule.SourceNamespace;
            }

            return imported.Contains(rule.SourceNamespace) || (includeTargets && imported.Contains(RewriteMap.QuetzEditorNamespace));
        }

        private void ReportGuardedMentions()
        {
            int count = 0;
            int firstLine = 0;
            foreach (CSharpToken token in source.Tokens)
            {
                if (token.Kind == CSharpTokenKind.Identifier && source.IsOdinGuarded(token.Region) && source.IsIdentifier(token, SirenixIdentifier))
                {
                    firstLine = count == 0 ? token.Line : firstLine;
                    count++;
                }
            }

            if (count > 0)
            {
                findings.Add(MigrationFinding.Info(MigrationFindingCodes.GuardedCodeLeft, MigrationCategories.Rewrite,
                    $"{count} Sirenix reference(s) inside #if ODIN_* branches are left as they are.", source.Path, firstLine, 0, LineText(source, firstLine)));
            }
        }

        private void ReplaceName(int start, int end, string target, string rule, int line)
        {
            if (source.ContainsComment(start, end))
            {
                findings.Add(MigrationFinding.Warning(MigrationFindingCodes.CommentInRewrittenName, MigrationCategories.Rewrite,
                    "A comment inside a rewritten name is dropped by the rewrite.", source.Path, line, 0, LineText(source, line)));
            }

            AddEdit(start, end - start, Encoding.ASCII.GetBytes(target), rule, line, source.Text(start, end - start), target);
        }

        // Deletes a span; when nothing else is on its lines, deletes the lines instead.
        private void DeleteSpan(int start, int end, string rule, int line)
        {
            if (source.ContainsComment(start, end))
            {
                findings.Add(MigrationFinding.Warning(MigrationFindingCodes.CommentInRewrittenName, MigrationCategories.Rewrite,
                    "A comment inside the removed code is removed with it.", source.Path, line, 0, LineText(source, line)));
            }

            int firstLine = source.LineOf(start);
            int lastLine = source.LineOf(end - 1);
            int lineStart = source.LineStart(firstLine);
            int lineEnd = source.LineContentEnd(lastLine);
            if (IsBlank(lineStart, start) && IsBlank(end, lineEnd))
            {
                lineDeletions.Add(new LineDeletion(firstLine, lastLine, rule, source.Text(start, end - start)));
                return;
            }

            if (source.ContainsComment(end, lineEnd))
            {
                findings.Add(MigrationFinding.Warning(MigrationFindingCodes.CommentOnDeletedLine, MigrationCategories.Rewrite,
                    "Only the removed code is deleted; the comment after it on the same line stays.", source.Path, line, 0, LineText(source, line)));
            }

            int deleteStart = start;
            int deleteEnd = end;
            int afterBlanks = SkipBlanks(end, lineEnd);
            if (afterBlanks < lineEnd)
            {
                deleteEnd = afterBlanks;
            }
            else
            {
                while (deleteStart > lineStart)
                {
                    int whitespace = source.WhitespaceLengthBefore(deleteStart, lineStart);
                    if (whitespace == 0)
                    {
                        break;
                    }

                    deleteStart -= whitespace;
                }
            }

            AddEdit(deleteStart, deleteEnd - deleteStart, Array.Empty<byte>(), rule, line, source.Text(start, end - start), string.Empty);
        }

        // Each deleted line goes with its own terminator; a deleted last line without one takes the preceding terminator instead,
        // merged with the deleted lines right before it, so a file without a final newline keeps having none.
        private void FlushLineDeletions()
        {
            if (lineDeletions.Count == 0)
            {
                return;
            }

            lineDeletions.Sort((a, b) => a.FirstLine.CompareTo(b.FirstLine));
            int lastLine = source.LineCount;
            int trailing = lineDeletions.Count;
            LineDeletion final = lineDeletions[lineDeletions.Count - 1];
            if (final.LastLine == lastLine && source.TerminatorOf(lastLine) == LineTerminator.None)
            {
                trailing = lineDeletions.Count - 1;
                while (trailing > 0 && lineDeletions[trailing - 1].LastLine + 1 >= lineDeletions[trailing].FirstLine)
                {
                    trailing--;
                }
            }

            for (int d = 0; d < trailing; d++)
            {
                LineDeletion deletion = lineDeletions[d];
                int start = source.LineStart(deletion.FirstLine);
                int end = source.LineEnd(deletion.LastLine);
                AddEdit(start, end - start, Array.Empty<byte>(), deletion.Rule, deletion.FirstLine, deletion.Before, string.Empty);
            }

            if (trailing == lineDeletions.Count)
            {
                return;
            }

            LineDeletion firstOfRun = lineDeletions[trailing];
            int runStart = firstOfRun.FirstLine > 1 ? source.LineContentEnd(firstOfRun.FirstLine - 1) : source.LineStart(firstOfRun.FirstLine);
            StringBuilder before = new StringBuilder();
            for (int d = trailing; d < lineDeletions.Count; d++)
            {
                before.Append(before.Length > 0 ? "\n" : string.Empty).Append(lineDeletions[d].Before);
            }

            AddEdit(runStart, source.Length - runStart, Array.Empty<byte>(), firstOfRun.Rule, firstOfRun.FirstLine, before.ToString(), string.Empty);
        }

        // No rule removes or changes a preprocessor directive, so an edit over one refuses the file instead.
        private void AddEdit(int start, int length, byte[] replacement, string rule, int line, string before, string after)
        {
            foreach (CSharpDirective directive in source.Directives)
            {
                if (directive.Start >= start + length)
                {
                    break;
                }

                if (directive.End > start)
                {
                    failed = true;
                    findings.Add(MigrationFinding.Error(MigrationFindingCodes.EditChangesDirective, MigrationCategories.Rewrite,
                        $"The {rule} edit at line {line} spans the preprocessor directive '{DirectiveText(source, directive)}' at line {directive.Line} " +
                        "and would remove or change it; the file is not rewritten. Make this edit by hand.", source.Path, line, 0, LineText(source, line)));
                    return;
                }
            }

            edits.Add(new ByteEdit(start, length, replacement, rule, line, before, after));
        }

        private bool IsUnguardedIdentifier(in CSharpToken token, string name)
        {
            return token.Kind == CSharpTokenKind.Identifier && !source.IsOdinGuarded(token.Region) && source.IsIdentifier(token, name);
        }

        private int RegionDepth(int region)
        {
            PreprocessorRegion found = source.GetRegion(region);
            return found != null ? found.Depth : 0;
        }

        private int FirstTokenAtOrAfter(int offset)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            int low = 0;
            int high = tokens.Count;
            while (low < high)
            {
                int middle = (low + high) >> 1;
                if (tokens[middle].Start < offset)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }

            return low;
        }

        private int FirstLineOf(string identifier)
        {
            foreach (CSharpToken token in source.Tokens)
            {
                if (source.IsIdentifier(token, identifier))
                {
                    return token.Line;
                }
            }

            return 0;
        }

        private bool IsBlank(int start, int end)
        {
            return SkipBlanks(start, end) >= end;
        }

        private int SkipBlanks(int start, int end)
        {
            int i = start;
            while (i < end)
            {
                int whitespace = source.WhitespaceLength(i);
                if (whitespace == 0)
                {
                    break;
                }

                i += whitespace;
            }

            return i;
        }

        private static bool IsInsideUsing(IReadOnlyList<UsingDirective> directives, int offset)
        {
            foreach (UsingDirective directive in directives)
            {
                if (offset >= directive.Start && offset < directive.End)
                {
                    return true;
                }

                if (directive.Start > offset)
                {
                    break;
                }
            }

            return false;
        }

        // True when the token continues a qualified name: after '.', or after '::' other than 'global::'.
        private static bool IsQualifiedContinuation(CSharpSource source, IReadOnlyList<CSharpToken> tokens, int index)
        {
            if (index == 0)
            {
                return false;
            }

            CSharpToken previous = tokens[index - 1];
            if (source.IsPunctuation(previous, '.'))
            {
                return true;
            }

            if (previous.Kind == CSharpTokenKind.Punctuation && source.TextEquals(previous, "::"))
            {
                return index < 2 || !source.IsIdentifier(tokens[index - 2], "global");
            }

            return false;
        }

        // Indices of the identifiers of a dotted name starting at index.
        private static List<int> ReadSegments(CSharpSource source, IReadOnlyList<CSharpToken> tokens, int index)
        {
            List<int> segments = new List<int> { index };
            int i = index + 1;
            while (i + 1 < tokens.Count && source.IsPunctuation(tokens[i], '.') && tokens[i + 1].Kind == CSharpTokenKind.Identifier)
            {
                segments.Add(i + 1);
                i += 2;
            }

            return segments;
        }

        // The longest namespace rule the name starts with, when at least one segment follows it.
        private static NamespaceRule LongestRule(CSharpSource source, IReadOnlyList<CSharpToken> tokens, List<int> segments)
        {
            NamespaceRule best = null;
            foreach (NamespaceRule rule in RewriteMap.Namespaces)
            {
                IReadOnlyList<string> parts = rule.SourceSegments;
                if (segments.Count <= parts.Count || (best != null && best.SourceSegments.Count >= parts.Count))
                {
                    continue;
                }

                bool matches = true;
                for (int k = 0; k < parts.Count; k++)
                {
                    if (!source.IsIdentifier(tokens[segments[k]], parts[k]))
                    {
                        matches = false;
                        break;
                    }
                }

                if (matches)
                {
                    best = rule;
                }
            }

            return best;
        }

        private static bool SelfCheck(CSharpSource original, List<ByteEdit> sorted, byte[] newBytes, List<MigrationFinding> findings)
        {
            string path = original.Path;
            CSharpSource rewritten = CSharpLexer.Lex(path, newBytes);
            if (rewritten.HasLexErrors || (rewritten.StructureUncertain && !original.StructureUncertain))
            {
                string reason = rewritten.HasLexErrors ? rewritten.LexErrors[0].Message : rewritten.StructureNotes[0];
                findings.Add(MigrationFinding.Error(MigrationFindingCodes.SelfCheckRelex, MigrationCategories.Rewrite,
                    $"The rewritten file does not lex cleanly ({reason}); the file is not rewritten.", path));
                return false;
            }

            string directiveChange = CompareDirectives(original, rewritten);
            if (directiveChange != null)
            {
                findings.Add(MigrationFinding.Error(MigrationFindingCodes.EditChangesDirective, MigrationCategories.Rewrite,
                    $"The rewrite would change the file's preprocessor directives ({directiveChange}); the file is not rewritten.", path));
                return false;
            }

            int left = CountMappedForms(rewritten, out int leftLine);
            if (left > 0)
            {
                findings.Add(MigrationFinding.Error(MigrationFindingCodes.SelfCheckSirenixLeft, MigrationCategories.Rewrite,
                    $"{left} mapped Sirenix reference(s) would remain after the rewrite; the file is not rewritten.", path, leftLine, 0, LineText(rewritten, leftLine)));
                return false;
            }

            FileRewriter again = new FileRewriter(rewritten, new List<MigrationFinding>());
            again.Collect();
            if (again.edits.Count > 0 || again.failed)
            {
                findings.Add(MigrationFinding.Error(MigrationFindingCodes.SelfCheckIdempotence, MigrationCategories.Rewrite,
                    $"Planning the rewritten file again yields {again.edits.Count} more edit(s); the file is not rewritten.", path));
                return false;
            }

            string layoutProblem = CheckLayout(original.Bytes, sorted, newBytes);
            if (layoutProblem != null)
            {
                findings.Add(MigrationFinding.Error(MigrationFindingCodes.SelfCheckLayout, MigrationCategories.Rewrite,
                    $"The rewrite would change the file's layout outside its edits ({layoutProblem}); the file is not rewritten.", path));
                return false;
            }

            return true;
        }

        private static string CompareDirectives(CSharpSource original, CSharpSource rewritten)
        {
            IReadOnlyList<CSharpDirective> before = original.Directives;
            IReadOnlyList<CSharpDirective> after = rewritten.Directives;
            for (int i = 0; i < before.Count || i < after.Count; i++)
            {
                if (i >= before.Count)
                {
                    return $"'{DirectiveText(rewritten, after[i])}' appears at line {after[i].Line}";
                }

                if (i >= after.Count || before[i].Kind != after[i].Kind || before[i].Argument != after[i].Argument)
                {
                    return $"'{DirectiveText(original, before[i])}' at line {before[i].Line} is " +
                           (i >= after.Count ? "gone" : $"now '{DirectiveText(rewritten, after[i])}' at line {after[i].Line}");
                }
            }

            return null;
        }

        private static string DirectiveText(CSharpSource source, CSharpDirective directive)
        {
            return source.Text(directive.Start, directive.Length).Trim();
        }

        private static string CheckLayout(byte[] original, List<ByteEdit> sorted, byte[] newBytes)
        {
            if (SourceLayout.HasUtf8Bom(original) != SourceLayout.HasUtf8Bom(newBytes))
            {
                return "byte-order mark";
            }

            if (SourceLayout.EndsWithLineTerminator(original) != SourceLayout.EndsWithLineTerminator(newBytes))
            {
                return "final newline";
            }

            TerminatorCounts expected = SourceLayout.CountTerminators(original);
            foreach (ByteEdit edit in sorted)
            {
                if (SourceLayout.SplitsCrLf(original, edit.Start) || SourceLayout.SplitsCrLf(original, edit.End))
                {
                    return $"an edit at line {edit.Line} splits a CRLF";
                }

                expected = expected - SourceLayout.CountTerminators(original, edit.Start, edit.End) + SourceLayout.CountTerminators(edit.Replacement);
            }

            TerminatorCounts actual = SourceLayout.CountTerminators(newBytes);
            return actual.SameAs(expected) ? null : $"line terminators: expected {expected}, got {actual}";
        }

        // A name the compiler reads as a name of the map although its spelling differs (an escape or a formatting character).
        private static bool MisspellsMappedName(CSharpSource source)
        {
            foreach (CSharpLexError error in source.LexErrors)
            {
                string name = error.Name;
                if (name == null)
                {
                    continue;
                }

                string shortName = name.Length > "Attribute".Length && name.EndsWith("Attribute", StringComparison.Ordinal) ? name.Substring(0, name.Length - "Attribute".Length) : name;
                if (name == SirenixIdentifier || name == CatalogToolbarSelectorPatch.TriggerIdentifier || RewriteMap.FindTypeByName(name) != null ||
                    RewriteMap.FindRemovedAttribute(shortName) != null)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ContainsAscii(byte[] bytes, string ascii)
        {
            int last = bytes.Length - ascii.Length;
            for (int i = 0; i <= last; i++)
            {
                int k = 0;
                while (k < ascii.Length && bytes[i + k] == (byte)ascii[k])
                {
                    k++;
                }

                if (k == ascii.Length)
                {
                    return true;
                }
            }

            return false;
        }

        private static string LineText(CSharpSource source, int line)
        {
            if (line <= 0 || line > source.LineCount)
            {
                return string.Empty;
            }

            int start = source.LineStart(line);
            return source.Text(start, source.LineContentEnd(line) - start).Trim();
        }

        private sealed class UsingEntry
        {
            public UsingEntry(UsingDirective directive, string target, bool mapped, int order, int depth)
            {
                Directive = directive;
                Target = target;
                Mapped = mapped;
                Order = order;
                Depth = depth;
            }

            public UsingDirective Directive { get; }

            public string Target { get; }

            public bool Mapped { get; }

            public int Order { get; }

            public int Depth { get; }

            public bool Delete { get; set; }
        }

        private readonly struct LineDeletion
        {
            public LineDeletion(int firstLine, int lastLine, string rule, string before)
            {
                FirstLine = firstLine;
                LastLine = lastLine;
                Rule = rule;
                Before = before;
            }

            public int FirstLine { get; }

            public int LastLine { get; }

            public string Rule { get; }

            public string Before { get; }
        }
    }
}