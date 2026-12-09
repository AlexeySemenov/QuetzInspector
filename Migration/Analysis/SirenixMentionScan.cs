using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using PD.QuetzInspector.Migration.CSharp;
using PD.QuetzInspector.Migration.Mapping;
using PD.QuetzInspector.Migration.Rewrite;

namespace PD.QuetzInspector.Migration.Analysis
{
    /// <summary>A project file in which mapped Sirenix forms remain: the post-transfer scan's result.</summary>
    internal sealed class RemainingSirenixMention
    {
        public RemainingSirenixMention(string path, int count, int firstLine, string snippet)
        {
            Path = path;
            Count = count;
            FirstLine = firstLine;
            Snippet = snippet;
        }

        public string Path { get; }

        public int Count { get; }

        public int FirstLine { get; }

        public string Snippet { get; }
    }

    /// <summary>
    /// Finds every Sirenix and Odin mention the rewrite map leaves behind: using directives and qualified names outside the map,
    /// Odin types without a Quetz counterpart, Sirenix in strings and Odin in comments, and third-party code that uses Sirenix.
    /// Its post-transfer entry point scans all project code for mapped forms that should have been rewritten.
    /// </summary>
    internal sealed class SirenixMentionScan
    {
        private const string SirenixIdentifier = RewriteMap.RootNamespace;

        // A file without any of these never holds a form FileRewriter.CountMappedForms counts.
        private static readonly byte[][] MappedFormNeedles = Encode(SirenixIdentifier, "OdinEditor", "OdinValueDrawer", "OdinAttributeDrawer", "OdinDrawer",
            CatalogToolbarSelectorPatch.TriggerIdentifier);

        private readonly AttributeCatalog catalog;
        private readonly OdinPublicNames odinNames;
        private readonly ProjectDeclarations declarations;
        private readonly ProjectMemberNames memberNames;

        public SirenixMentionScan(AttributeCatalog catalog, OdinPublicNames odinNames, ProjectDeclarations declarations, ProjectMemberNames memberNames)
        {
            this.catalog = catalog;
            this.odinNames = odinNames;
            this.declarations = declarations;
            this.memberNames = memberNames;
        }

        /// <summary>
        /// Scans every project .cs outside third-party roots and Odin's install folders for mapped Sirenix forms outside
        /// Odin-guarded branches. Zero entries is what a complete code transfer leaves; the compile gate alone cannot show it while
        /// Odin is installed. A project folder that cannot be listed is an error finding, so a partial scan never passes.
        /// </summary>
        public static List<RemainingSirenixMention> FindRemainingMappedForms(string projectRoot, List<MigrationFinding> findings)
        {
            List<string> paths = ProjectSources.Enumerate(projectRoot, findings, out OdinInstallRoots odinInstall);
            return FindRemainingMappedForms(projectRoot, paths, odinInstall, findings);
        }

        public static List<RemainingSirenixMention> FindRemainingMappedForms(string projectRoot, IEnumerable<string> projectPaths, OdinInstallRoots odinInstall,
            List<MigrationFinding> findings)
        {
            List<RemainingSirenixMention> remaining = new List<RemainingSirenixMention>();
            foreach (string path in projectPaths)
            {
                if (MigrationPaths.IsThirdParty(path) || odinInstall.Contains(path))
                {
                    continue;
                }

                byte[] bytes = ProjectSources.Read(projectRoot, path, findings);
                if (bytes == null || !ContainsAny(bytes, MappedFormNeedles))
                {
                    continue;
                }

                CSharpSource source = CSharpLexer.Lex(path, bytes);
                int count = FileRewriter.CountMappedForms(source, out int line);
                if (count > 0)
                {
                    int start = source.LineStart(line);
                    remaining.Add(new RemainingSirenixMention(path, count, line, source.Text(start, source.LineContentEnd(line) - start).Trim()));
                }
            }

            return remaining;
        }

        /// <summary>One error per file with mapped forms left.</summary>
        public static List<MigrationFinding> ToFindings(IEnumerable<RemainingSirenixMention> remaining)
        {
            List<MigrationFinding> findings = new List<MigrationFinding>();
            foreach (RemainingSirenixMention mention in remaining)
            {
                findings.Add(MigrationFinding.Error(MigrationFindingCodes.PostScanSirenixLeft, MigrationCategories.Transfer,
                    $"{mention.Count.ToString(CultureInfo.InvariantCulture)} mapped Sirenix reference(s) remain outside #if ODIN_* branches; the code transfer is " +
                    "not complete while they do.", mention.Path, mention.FirstLine, 0, mention.Snippet));
            }

            return findings;
        }

        /// <summary>True when the text mentions Odin or Sirenix as a word: "Odin", "ODIN", a lower-case "odin" on its own, or "Sirenix".</summary>
        public static bool MentionsOdin(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            if (text.IndexOf(SirenixIdentifier, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            for (int i = text.IndexOf("odin", StringComparison.OrdinalIgnoreCase); i >= 0; i = text.IndexOf("odin", i + 1, StringComparison.OrdinalIgnoreCase))
            {
                if (i > 0 && char.IsLetterOrDigit(text[i - 1]))
                {
                    continue;
                }

                string word = text.Substring(i, 4);
                if (word == "Odin" || word == "ODIN" || (word == "odin" && (i + 4 >= text.Length || !char.IsLetter(text[i + 4]))))
                {
                    return true;
                }
            }

            return false;
        }

        public void ScanProjectFile(AnalysisFile file, List<MigrationFinding> findings)
        {
            if (file.IsThirdParty)
            {
                return;
            }

            List<Span> attributeNames = new List<Span>();
            List<Span> attributeSections = new List<Span>();
            foreach (AttributeSection section in file.Sections)
            {
                attributeSections.Add(new Span(section.Start, section.End));
                foreach (AttributeApplication application in section.Applications)
                {
                    attributeNames.Add(new Span(application.NameStart, application.NameEnd));
                }
            }

            ScanUsings(file, findings);
            ScanTokens(file, file.Source.Tokens, attributeNames, attributeSections, findings);
            ScanTokens(file, file.Source.NestedTokens, attributeNames, attributeSections, findings);
            ScanGuardedOnlyImports(file, attributeNames, findings);
            ScanStringsAndComments(file, findings);
        }

        /// <summary>Third-party code is never rewritten; its Sirenix references are listed, guarded by #if ODIN_* or not.</summary>
        public static void ScanThirdPartyFile(AnalysisFile file, List<MigrationFinding> findings)
        {
            if (!file.IsThirdParty)
            {
                return;
            }

            int guarded = 0;
            int unguarded = 0;
            int firstGuarded = 0;
            int firstUnguarded = 0;
            foreach (IReadOnlyList<CSharpToken> tokens in new[] { file.Source.Tokens, file.Source.NestedTokens })
            {
                foreach (CSharpToken token in tokens)
                {
                    if (!file.Source.IsIdentifier(token, SirenixIdentifier))
                    {
                        continue;
                    }

                    if (file.IsGuarded(token.Region))
                    {
                        firstGuarded = guarded++ == 0 ? token.Line : Math.Min(firstGuarded, token.Line);
                    }
                    else
                    {
                        firstUnguarded = unguarded++ == 0 ? token.Line : Math.Min(firstUnguarded, token.Line);
                    }
                }
            }

            if (unguarded > 0)
            {
                findings.Add(file.Warning(MigrationFindingCodes.ThirdPartySirenixUnguarded, MigrationCategories.ThirdParty,
                    $"Third-party code uses Sirenix outside #if ODIN_* ({unguarded.ToString(CultureInfo.InvariantCulture)} reference(s)). It is never rewritten: it " +
                    "keeps compiling while Odin is installed and breaks when Odin is removed.", firstUnguarded, -1));
            }
            else if (guarded > 0)
            {
                findings.Add(file.Info(MigrationFindingCodes.ThirdPartySirenixGuarded, MigrationCategories.ThirdParty,
                    $"Third-party code uses Sirenix only inside #if ODIN_* ({guarded.ToString(CultureInfo.InvariantCulture)} reference(s)); it is left as it is and " +
                    "switches to its other branch when the define goes.", firstGuarded, -1));
            }
        }

        private static void ScanUsings(AnalysisFile file, List<MigrationFinding> findings)
        {
            foreach (UsingDirective directive in file.Usings)
            {
                if (!AnalysisFile.IsSirenixName(directive.Name) || file.IsGuarded(directive.Region))
                {
                    continue;
                }

                string reason;
                if (directive.Alias != null)
                {
                    reason = $"The alias {directive.Alias} = {directive.Name} names Sirenix, and the rewrite map renames only plain using directives.";
                }
                else if (directive.IsStatic)
                {
                    reason = $"using static {directive.Name} names Sirenix, and the rewrite map renames only plain using directives.";
                }
                else if (RewriteMap.FindNamespace(directive.Name) == null)
                {
                    reason = $"using {directive.Name} is outside the rewrite map, which covers {DescribeMappedNamespaces()}.";
                }
                else
                {
                    continue;
                }

                findings.Add(file.Error(MigrationFindingCodes.UnmappedSirenixUsing, MigrationCategories.Sirenix,
                    reason + " Replace it by hand before the transfer.", directive.Line, directive.Start));
            }
        }

        private void ScanTokens(AnalysisFile file, IReadOnlyList<CSharpToken> tokens, List<Span> attributeNames, List<Span> attributeSections,
            List<MigrationFinding> findings)
        {
            CSharpSource source = file.Source;
            bool nested = tokens == source.NestedTokens;
            for (int i = 0; i < tokens.Count; i++)
            {
                CSharpToken token = tokens[i];
                if (token.Kind != CSharpTokenKind.Identifier || IsContinuation(source, tokens, i) || (!nested && file.IsInsideUsing(token.Start)) ||
                    Span.Contains(attributeNames, token.Start))
                {
                    continue;
                }

                string name = source.IdentifierName(token);
                if (file.IsGuarded(token.Region))
                {
                    // The transfer leaves guarded code as it is, but rewrites the unguarded usings it may bind through.
                    if (name != SirenixIdentifier && file.NamespacesLostByGuardedCode.Count > 0)
                    {
                        CheckOdinTypeName(file, tokens, i, name, Span.Contains(attributeSections, token.Start), true, findings);
                    }
                }
                else if (name == SirenixIdentifier)
                {
                    CheckQualifiedName(file, tokens, i, findings);
                }
                else if (file.ImportsSirenix)
                {
                    CheckOdinTypeName(file, tokens, i, name, Span.Contains(attributeSections, token.Start), false, findings);
                }
            }
        }

        // A Sirenix namespace imported only inside #if ODIN_* while unguarded code uses its names: the transfer rewrites neither,
        // so the file stays on Odin. One warning per file, at the first such use; an #if/#else pair with stand-in types is fine.
        private void ScanGuardedOnlyImports(AnalysisFile file, List<Span> attributeNames, List<MigrationFinding> findings)
        {
            if (file.GuardedOnlySirenixNamespaces.Count == 0 || file.HasGuardedFallbackUsing)
            {
                return;
            }

            int firstOffset = int.MaxValue;
            int firstLine = 0;
            string firstUse = null;
            string firstNamespace = null;
            foreach (AttributeSection section in file.Sections)
            {
                foreach (AttributeApplication application in section.Applications)
                {
                    if (application.Start >= firstOffset || application.IsQualified || file.IsGuarded(application.Region) || BindsUnguarded(file, application))
                    {
                        continue;
                    }

                    foreach (string ns in file.GuardedOnlySirenixNamespaces)
                    {
                        if (AttributeResolver.IsOdinAttribute(ns, application, catalog, odinNames))
                        {
                            firstOffset = application.Start;
                            firstLine = application.Line;
                            firstUse = "[" + application.ShortName + "]";
                            firstNamespace = ns;
                            break;
                        }
                    }
                }
            }

            CSharpSource source = file.Source;
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            for (int i = 0; i < tokens.Count && tokens[i].Start < firstOffset; i++)
            {
                CSharpToken token = tokens[i];
                if (token.Kind != CSharpTokenKind.Identifier || file.IsGuarded(token.Region) || IsContinuation(source, tokens, i) || file.IsInsideUsing(token.Start) ||
                    Span.Contains(attributeNames, token.Start) || !IsTypePosition(source, tokens, i) || IsBeforeMemberAccess(source, tokens, i))
                {
                    continue;
                }

                string name = source.IdentifierName(token);
                if (declarations.FindTypes(name).Count > 0)
                {
                    continue;
                }

                foreach (string ns in file.GuardedOnlySirenixNamespaces)
                {
                    TypeRule mapped = RewriteMap.FindType(ns, name);
                    if (mapped != null || odinNames.FindType(ns, name) != null)
                    {
                        firstOffset = token.Start;
                        firstLine = token.Line;
                        firstUse = name;
                        firstNamespace = ns;
                        break;
                    }
                }
            }

            if (firstUse != null)
            {
                findings.Add(file.Warning(MigrationFindingCodes.OdinImportGuardedOnly, MigrationCategories.Sirenix,
                    $"{firstUse} binds to Odin's {firstNamespace} only through a using inside an #if ODIN_* branch. The transfer rewrites neither, so this file " +
                    "stays on Odin: it compiles while ODIN_INSPECTOR is defined and breaks when Odin is removed. Move the using out of the #if, or guard the " +
                    "uses too.", firstLine, firstOffset));
            }
        }

        // Whether an unguarded using already resolves the application, to Odin or to Quetz.
        private bool BindsUnguarded(AnalysisFile file, AttributeApplication application)
        {
            foreach (string ns in file.ImportedSirenixNamespaces)
            {
                if (AttributeResolver.IsOdinAttribute(ns, application, catalog, odinNames))
                {
                    return true;
                }
            }

            return (file.Imports(RewriteMap.QuetzNamespace) && catalog.Find(RewriteMap.QuetzNamespace, application.ShortName) != null) ||
                   (file.Imports(RewriteMap.QuetzEditorNamespace) && catalog.Find(RewriteMap.QuetzEditorNamespace, application.ShortName) != null);
        }

        private void CheckQualifiedName(AnalysisFile file, IReadOnlyList<CSharpToken> tokens, int index, List<MigrationFinding> findings)
        {
            CSharpSource source = file.Source;
            List<string> segments = new List<string> { SirenixIdentifier };
            int i = index + 1;
            while (i + 1 < tokens.Count && source.IsPunctuation(tokens[i], '.') && tokens[i + 1].Kind == CSharpTokenKind.Identifier)
            {
                segments.Add(source.IdentifierName(tokens[i + 1]));
                i += 2;
            }

            NamespaceRule rule = null;
            foreach (NamespaceRule candidate in RewriteMap.Namespaces)
            {
                if (segments.Count > candidate.SourceSegments.Count && StartsWith(segments, candidate.SourceSegments) &&
                    (rule == null || candidate.SourceSegments.Count > rule.SourceSegments.Count))
                {
                    rule = candidate;
                }
            }

            string written = string.Join(".", segments);
            string reason;
            if (rule == null)
            {
                reason = $"{written} is outside the rewrite map, which covers {DescribeMappedNamespaces()}.";
            }
            else
            {
                string name = segments[rule.SourceSegments.Count];
                if (rule.Source == RewriteMap.AttributesNamespace)
                {
                    int arity = WrittenArity(source, tokens, index + 2 * rule.SourceSegments.Count);
                    if (catalog.TryGetPublicType(rule.Target, name, arity, out Type quetzType))
                    {
                        if (tokens != source.Tokens || !IsInTypeHeader(file, index) || IsDerivable(quetzType))
                        {
                            return;
                        }

                        reason = $"{rule.Source}.{name} becomes {rule.Target}.{name}, which a class cannot derive from: {DescribeUnderivable(quetzType)}.";
                    }
                    else if (catalog.HasPublicType(rule.Target, name))
                    {
                        reason = $"{rule.Source}.{Written(name, arity)} becomes {rule.Target}.{Written(name, arity)}, but Quetz has only " +
                                 $"{catalog.DescribePublicTypes(rule.Target, name)}.";
                    }
                    else
                    {
                        reason = $"{rule.Source}.{name} becomes {rule.Target}.{name}, which Quetz does not have.";
                    }
                }
                else
                {
                    if (RewriteMap.FindType(rule.Source, name) != null)
                    {
                        return;
                    }

                    reason = $"{rule.Source}.{name} is outside the rewrite map, which renames only {DescribeMappedTypes(rule.Source)} in {rule.Source}.";
                }
            }

            findings.Add(file.Error(MigrationFindingCodes.UnmappedSirenixName, MigrationCategories.Sirenix, reason + " Replace it by hand before the transfer.",
                tokens[index].Line, tokens[index].Start));
        }

        // An identifier in a file that imports Sirenix (or, guarded, one that loses a using the transfer rewrites): an Odin type
        // name must have a Quetz type of the same name and arity, derivable when it is derived from.
        private void CheckOdinTypeName(AnalysisFile file, IReadOnlyList<CSharpToken> tokens, int index, string name, bool insideAttributeSection, bool guarded,
            List<MigrationFinding> findings)
        {
            if (declarations.FindTypes(name).Count > 0)
            {
                return;
            }

            TypeRule mapped = RewriteMap.FindTypeByName(name);
            if (mapped != null)
            {
                if (guarded && Contains(file.NamespacesLostByGuardedCode, mapped.SourceNamespace))
                {
                    NamespaceRule mappedRule = RewriteMap.FindNamespace(mapped.SourceNamespace);
                    Report(file, tokens, index, name,
                        $"{name} ({mapped.SourceFullName}) sits inside an #if ODIN_* branch, where the transfer does not rename it to {mapped.TargetName}, yet " +
                        $"using {mapped.SourceNamespace} is rewritten to {mappedRule?.Target}, so it no longer resolves", false, findings);
                }

                return;
            }

            if (!guarded && name == CatalogToolbarSelectorPatch.TriggerIdentifier)
            {
                return;
            }

            foreach (string ns in guarded ? file.NamespacesLostByGuardedCode : file.ImportedSirenixNamespaces)
            {
                NamespaceRule rule = RewriteMap.FindNamespace(ns);
                OdinType odinType = rule != null ? odinNames.FindType(ns, name) : null;
                if (odinType == null)
                {
                    continue;
                }

                string subject = $"{name} ({ns}.{odinType.Name})";
                int arity = WrittenArity(file.Source, tokens, index);
                if (catalog.TryGetPublicType(rule.Target, name, arity, out Type quetzType))
                {
                    if (!insideAttributeSection)
                    {
                        CheckEnumMember(file, tokens, index, quetzType, findings);
                    }

                    if (tokens == file.Source.Tokens && IsInTypeHeader(file, index) && !IsDerivable(quetzType))
                    {
                        Report(file, tokens, index, name, $"{subject} becomes Quetz's {rule.Target}.{name}, which cannot be derived from: {DescribeUnderivable(quetzType)}",
                            guarded, findings);
                    }

                    return;
                }

                string problem = catalog.HasPublicType(rule.Target, name)
                    ? $"{subject} is written with {arity.ToString(CultureInfo.InvariantCulture)} type argument(s), and Quetz has only " +
                      catalog.DescribePublicTypes(rule.Target, name)
                    : $"{subject} has no Quetz counterpart in {rule.Target}";
                Report(file, tokens, index, name, problem, guarded, findings);
                return;
            }
        }

        // An error in a type-like position, where the use would not compile after the transfer; a warning elsewhere, or where the
        // name is also a member, parameter or local of the enclosing types, which a simple name before '.' binds to first.
        private void Report(AnalysisFile file, IReadOnlyList<CSharpToken> tokens, int index, string name, string problem, bool guarded,
            List<MigrationFinding> findings)
        {
            CSharpToken token = tokens[index];
            string guard = guarded
                ? " It sits inside an #if ODIN_* branch, which the transfer leaves as it is, but binds through a using the transfer rewrites."
                : string.Empty;
            if (!IsTypePosition(file.Source, tokens, index))
            {
                findings.Add(file.Warning(MigrationFindingCodes.OdinNameElsewhere, MigrationCategories.Sirenix,
                    $"{name} may refer to an Odin type: {problem}. Check what this use means.{guard}", token.Line, token.Start));
                return;
            }

            TypeScope scope = file.TypeOfBlock(token.Block);
            if (IsBeforeMemberAccess(file.Source, tokens, index) && scope != null && memberNames.IsDeclaredFor(scope, name, declarations))
            {
                findings.Add(file.Warning(MigrationFindingCodes.OdinNameElsewhere, MigrationCategories.Sirenix,
                    $"{name} is also declared in {scope.Name} or a type around it (a member, parameter or local), which this use most likely means. If it " +
                    $"means the Odin type instead: {problem}.{guard}", token.Line, token.Start));
                return;
            }

            findings.Add(file.Error(MigrationFindingCodes.UnmappedEditorType, MigrationCategories.EditorApi,
                $"{problem}; after the transfer it would not compile. Replace it before the transfer.{guard}", token.Line, token.Start));
        }

        private static void CheckEnumMember(AnalysisFile file, IReadOnlyList<CSharpToken> tokens, int index, Type quetzType, List<MigrationFinding> findings)
        {
            CSharpSource source = file.Source;
            if (!quetzType.IsEnum || index + 2 >= tokens.Count || !source.IsPunctuation(tokens[index + 1], '.') || tokens[index + 2].Kind != CSharpTokenKind.Identifier)
            {
                return;
            }

            string member = source.IdentifierName(tokens[index + 2]);
            string[] names = Enum.GetNames(quetzType);
            if (Array.IndexOf(names, member) < 0)
            {
                findings.Add(file.Error(MigrationFindingCodes.UnmappedEditorMember, MigrationCategories.EditorApi,
                    $"{quetzType.Name}.{member} is not a member of Quetz's {quetzType.Name} ({string.Join(", ", names)}).", tokens[index + 2].Line,
                    tokens[index + 2].Start));
            }
        }

        private static void ScanStringsAndComments(AnalysisFile file, List<MigrationFinding> findings)
        {
            CSharpSource source = file.Source;
            foreach (IReadOnlyList<CSharpToken> tokens in new[] { source.Tokens, source.NestedTokens })
            {
                foreach (CSharpToken token in tokens)
                {
                    if (token.IsStringLiteral && !file.IsGuarded(token.Region) && source.TextOf(token).IndexOf(SirenixIdentifier, StringComparison.Ordinal) >= 0)
                    {
                        findings.Add(file.Warning(MigrationFindingCodes.SirenixInString, MigrationCategories.Sirenix,
                            "A string mentions Sirenix; if it names a type or assembly by reflection, the transfer does not rewrite it.", token.Line, token.Start));
                    }
                }
            }

            foreach (CSharpToken comment in source.Comments)
            {
                string text = source.TextOf(comment);
                if (!MentionsOdin(text))
                {
                    continue;
                }

                int line = comment.Line;
                string[] lines = text.Split('\n');
                for (int k = 0; k < lines.Length; k++)
                {
                    if (MentionsOdin(lines[k]))
                    {
                        line = comment.Line + k;
                        break;
                    }
                }

                findings.Add(MigrationFinding.Info(MigrationFindingCodes.SirenixInComment, MigrationCategories.Sirenix,
                    "A comment mentions Odin or Sirenix; it is left for the later cleanup of migration traces.", file.Path, line, 0, file.LineText(line)));
            }
        }

        // A type-like position: after new, is, as, ':' or '<', inside typeof( or default(, or before an identifier, '<', '.' or '[]'.
        private static bool IsTypePosition(CSharpSource source, IReadOnlyList<CSharpToken> tokens, int index)
        {
            if (index > 0)
            {
                CSharpToken previous = tokens[index - 1];
                if (source.IsIdentifier(previous, "new") || source.IsIdentifier(previous, "is") || source.IsIdentifier(previous, "as") ||
                    source.IsPunctuation(previous, ':') || source.IsPunctuation(previous, '<'))
                {
                    return true;
                }

                if (source.IsPunctuation(previous, '(') && index > 1 && (source.IsIdentifier(tokens[index - 2], "typeof") || source.IsIdentifier(tokens[index - 2], "default")))
                {
                    return true;
                }
            }

            if (index + 1 >= tokens.Count)
            {
                return false;
            }

            CSharpToken next = tokens[index + 1];
            return next.Kind == CSharpTokenKind.Identifier || source.IsPunctuation(next, '<') || source.IsPunctuation(next, '.') ||
                   (source.IsPunctuation(next, '[') && index + 2 < tokens.Count && source.IsPunctuation(tokens[index + 2], ']'));
        }

        // A simple name right before '.', not after new, is, as, ':', '<', 'typeof(' or 'default(': member access binds it to a
        // member, parameter or local of that name before any type.
        private static bool IsBeforeMemberAccess(CSharpSource source, IReadOnlyList<CSharpToken> tokens, int index)
        {
            if (index + 1 >= tokens.Count || !source.IsPunctuation(tokens[index + 1], '.'))
            {
                return false;
            }

            if (index == 0)
            {
                return true;
            }

            CSharpToken previous = tokens[index - 1];
            return !source.IsIdentifier(previous, "new") && !source.IsIdentifier(previous, "is") && !source.IsIdentifier(previous, "as") &&
                   !source.IsPunctuation(previous, ':') && !source.IsPunctuation(previous, '<') && !source.IsPunctuation(previous, '(');
        }

        // The number of type arguments written after the name: 0 without '<', 1 plus the top-level commas of the list otherwise,
        // and -1 when what follows '<' is not a type argument list.
        private static int WrittenArity(CSharpSource source, IReadOnlyList<CSharpToken> tokens, int index)
        {
            if (index + 1 >= tokens.Count || !source.IsPunctuation(tokens[index + 1], '<'))
            {
                return 0;
            }

            int depth = 0;
            int commas = 0;
            for (int i = index + 1; i < tokens.Count; i++)
            {
                CSharpToken token = tokens[i];
                if (token.Kind != CSharpTokenKind.Punctuation)
                {
                    continue;
                }

                if (source.IsPunctuation(token, '<'))
                {
                    depth++;
                }
                else if (source.IsPunctuation(token, '>'))
                {
                    if (--depth == 0)
                    {
                        return commas + 1;
                    }
                }
                else if (source.IsPunctuation(token, ','))
                {
                    commas += depth == 1 ? 1 : 0;
                }
                else if (!source.IsPunctuation(token, '.') && !source.IsPunctuation(token, '[') && !source.IsPunctuation(token, ']') &&
                         !source.IsPunctuation(token, '?') && !source.IsPunctuation(token, '(') && !source.IsPunctuation(token, ')') &&
                         !source.TextEquals(token, "::"))
                {
                    return -1;
                }
            }

            return -1;
        }

        private static string Written(string name, int arity)
        {
            return arity > 0 ? name + "<" + new string(',', arity - 1) + ">" : name;
        }

        // In the header of a type declaration after its name, outside type argument lists: a base type or a constraint.
        private static bool IsInTypeHeader(AnalysisFile file, int index)
        {
            CSharpSource source = file.Source;
            foreach (TypeScope scope in file.Types)
            {
                int open = source.Blocks[scope.Block].OpenToken;
                if (index <= scope.NameToken || index >= open)
                {
                    continue;
                }

                int depth = 0;
                for (int i = scope.NameToken + 1; i < index; i++)
                {
                    if (source.IsPunctuation(i, '<'))
                    {
                        depth++;
                    }
                    else if (source.IsPunctuation(i, '>'))
                    {
                        depth--;
                    }
                }

                return depth == 0 && (source.IsPunctuation(index - 1, ':') || source.IsPunctuation(index - 1, ','));
            }

            return false;
        }

        // A class can derive from the type: an interface, or a class that is not sealed and has a constructor it can call.
        private static bool IsDerivable(Type type)
        {
            return type.IsInterface || DescribeUnderivable(type) == null;
        }

        private static string DescribeUnderivable(Type type)
        {
            if (type.IsInterface)
            {
                return null;
            }

            if (type.IsSealed)
            {
                return type.IsAbstract ? "it is static" : "it is sealed";
            }

            foreach (ConstructorInfo constructor in type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (constructor.IsPublic || constructor.IsFamily || constructor.IsFamilyOrAssembly)
                {
                    return null;
                }
            }

            return "it has no public or protected constructor";
        }

        private static bool Contains(IReadOnlyList<string> names, string name)
        {
            foreach (string candidate in names)
            {
                if (candidate == name)
                {
                    return true;
                }
            }

            return false;
        }

        // True after '.', or after '::' other than 'global::'.
        private static bool IsContinuation(CSharpSource source, IReadOnlyList<CSharpToken> tokens, int index)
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

            return previous.Kind == CSharpTokenKind.Punctuation && source.TextEquals(previous, "::") && (index < 2 || !source.IsIdentifier(tokens[index - 2], "global"));
        }

        private static bool StartsWith(List<string> segments, IReadOnlyList<string> prefix)
        {
            for (int k = 0; k < prefix.Count; k++)
            {
                if (segments[k] != prefix[k])
                {
                    return false;
                }
            }

            return true;
        }

        private static string DescribeMappedNamespaces()
        {
            List<string> names = new List<string>();
            foreach (NamespaceRule rule in RewriteMap.Namespaces)
            {
                names.Add(rule.Source);
            }

            return string.Join(", ", names);
        }

        private static string DescribeMappedTypes(string ns)
        {
            List<string> names = new List<string>();
            foreach (TypeRule rule in RewriteMap.EditorTypes)
            {
                if (rule.SourceNamespace == ns)
                {
                    names.Add(rule.SourceName);
                }
            }

            foreach (RemovedAttributeRule rule in RewriteMap.RemovedAttributes)
            {
                if (rule.SourceNamespace == ns)
                {
                    names.Add("[" + rule.ShortName + "]");
                }
            }

            return names.Count > 0 ? string.Join(", ", names) : "nothing";
        }

        private static bool ContainsAny(byte[] bytes, byte[][] needles)
        {
            foreach (byte[] needle in needles)
            {
                int last = bytes.Length - needle.Length;
                for (int i = 0; i <= last; i++)
                {
                    if (bytes[i] != needle[0])
                    {
                        continue;
                    }

                    int k = 1;
                    while (k < needle.Length && bytes[i + k] == needle[k])
                    {
                        k++;
                    }

                    if (k == needle.Length)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static byte[][] Encode(params string[] texts)
        {
            byte[][] encoded = new byte[texts.Length][];
            for (int i = 0; i < texts.Length; i++)
            {
                encoded[i] = Encoding.ASCII.GetBytes(texts[i]);
            }

            return encoded;
        }

        private readonly struct Span
        {
            private readonly int start;
            private readonly int end;

            public Span(int start, int end)
            {
                this.start = start;
                this.end = end;
            }

            public static bool Contains(List<Span> spans, int offset)
            {
                foreach (Span span in spans)
                {
                    if (offset >= span.start && offset < span.end)
                    {
                        return true;
                    }
                }

                return false;
            }
        }
    }
}