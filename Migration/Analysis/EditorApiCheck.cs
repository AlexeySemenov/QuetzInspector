using System;
using System.Collections.Generic;
using PD.QuetzInspector.Migration.CSharp;
using PD.QuetzInspector.Migration.Mapping;

namespace PD.QuetzInspector.Migration.Analysis
{
    /// <summary>
    /// Checks the code of types that derive from a mapped Odin editor type: overrides, base calls, inherited members used by name
    /// and member chains such as Property.Tree.WeakTargets must exist on the Quetz type they become. A name that is neither a Quetz
    /// member nor a documented Odin member is the project's own and is left alone. SirenixEditorGUI calls are checked in any file.
    /// </summary>
    internal sealed class EditorApiCheck
    {
        private const string OdinEditorNamespace = RewriteMap.OdinEditorNamespace;
        private const string SirenixEditorGuiName = "SirenixEditorGUI";
        private const string QuetzEditorGuiName = "QuetzEditorGUI";

        private static readonly Family[] Families =
        {
            new Family("OdinEditor", 0, "QuetzEditor"),
            new Family("OdinValueDrawer", 1, "QuetzValueDrawer`1"),
            new Family("OdinAttributeDrawer", 1, "QuetzAttributeDrawer`1"),
            new Family("OdinAttributeDrawer", 2, "QuetzAttributeDrawer`2")
        };

        // The Odin types whose documented members a Quetz type stands in for, by the Quetz type's reflection name.
        private static readonly Dictionary<string, string[]> OdinCounterparts = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            { "QuetzEditor", new[] { OdinEditorNamespace + ".OdinEditor" } },
            { "QuetzDrawer", new[] { OdinEditorNamespace + ".OdinDrawer" } },
            { "QuetzValueDrawer`1", new[] { OdinEditorNamespace + ".OdinValueDrawer`1", OdinEditorNamespace + ".OdinDrawer" } },
            { "QuetzAttributeDrawer`1", new[] { OdinEditorNamespace + ".OdinAttributeDrawer`1", OdinEditorNamespace + ".OdinDrawer" } },
            {
                "QuetzAttributeDrawer`2",
                new[] { OdinEditorNamespace + ".OdinAttributeDrawer`2", OdinEditorNamespace + ".OdinAttributeDrawer`1", OdinEditorNamespace + ".OdinDrawer" }
            },
            { "QuetzProperty", new[] { OdinEditorNamespace + ".InspectorProperty" } },
            { "QuetzPropertyTree", new[] { OdinEditorNamespace + ".PropertyTree", OdinEditorNamespace + ".PropertyTree`1" } },
            { "QuetzValueEntry", new[] { OdinEditorNamespace + ".IPropertyValueEntry", OdinEditorNamespace + ".PropertyValueEntry" } },
            {
                "QuetzValueEntry`1",
                new[]
                {
                    OdinEditorNamespace + ".IPropertyValueEntry`1", OdinEditorNamespace + ".IPropertyValueEntry", OdinEditorNamespace + ".PropertyValueEntry`1",
                    OdinEditorNamespace + ".PropertyValueEntry"
                }
            },
            { QuetzEditorGuiName, new[] { RewriteMap.UtilitiesEditorNamespace + "." + SirenixEditorGuiName } }
        };

        private readonly QuetzEditorSurface surface;
        private readonly OdinPublicNames odinNames;
        private readonly ProjectDeclarations declarations;
        private readonly ProjectMemberNames memberNames;
        private readonly Dictionary<string, Derivation> derivations = new Dictionary<string, Derivation>(StringComparer.Ordinal);

        public EditorApiCheck(QuetzEditorSurface surface, OdinPublicNames odinNames, ProjectDeclarations declarations, ProjectMemberNames memberNames)
        {
            this.surface = surface;
            this.odinNames = odinNames;
            this.declarations = declarations;
            this.memberNames = memberNames;
        }

        /// <summary>
        /// Finds every project class that derives from a mapped Odin editor type, directly or through project base classes, with
        /// the base lists of all its partial declarations merged. Returns the paths of the files that declare a part of such a
        /// class: they are checked even when they never mention Odin. keptFiles holds the files pass one kept; any other file
        /// mentions no Sirenix name, so none of its unqualified base names can be Odin's.
        /// </summary>
        public List<string> IndexDerivedTypes(IReadOnlyDictionary<string, AnalysisFile> keptFiles)
        {
            Dictionary<string, List<DeclaredType>> classes = new Dictionary<string, List<DeclaredType>>(StringComparer.Ordinal);
            foreach (DeclaredType type in declarations.Types)
            {
                // Third-party classes are never rewritten, so a project class deriving through one stays on Odin's base.
                if (type.Keyword != "class" || MigrationPaths.IsThirdParty(type.Path))
                {
                    continue;
                }

                if (!classes.TryGetValue(type.FullName, out List<DeclaredType> parts))
                {
                    parts = new List<DeclaredType>();
                    classes.Add(type.FullName, parts);
                }

                parts.Add(type);
            }

            derivations.Clear();
            HashSet<string> paths = new HashSet<string>(MigrationPaths.PathComparer);
            foreach (KeyValuePair<string, List<DeclaredType>> entry in classes)
            {
                if (Resolve(entry.Key, classes, keptFiles, new HashSet<string>(StringComparer.Ordinal)) == null)
                {
                    continue;
                }

                foreach (DeclaredType part in entry.Value)
                {
                    paths.Add(part.Path);
                }
            }

            List<string> sorted = new List<string>(paths);
            sorted.Sort(StringComparer.Ordinal);
            return sorted;
        }

        public void Check(AnalysisFile file, List<MigrationFinding> findings)
        {
            if (!surface.IsLoaded || file.IsThirdParty)
            {
                return;
            }

            foreach (TypeScope scope in file.Types)
            {
                if (derivations.TryGetValue(scope.FullName, out Derivation derivation) && derivation != null)
                {
                    CheckType(file, scope, derivation, findings);
                }
            }

            if (file.Imports(RewriteMap.UtilitiesEditorNamespace))
            {
                CheckEditorGuiCalls(file, findings);
            }
        }

        // How a class reaches a mapped Odin editor type: through a base list of one of its parts, or through project base classes.
        private Derivation Resolve(string fullName, Dictionary<string, List<DeclaredType>> classes, IReadOnlyDictionary<string, AnalysisFile> keptFiles,
            HashSet<string> resolving)
        {
            if (derivations.TryGetValue(fullName, out Derivation known))
            {
                return known;
            }

            if (!classes.TryGetValue(fullName, out List<DeclaredType> parts) || !resolving.Add(fullName))
            {
                return null;
            }

            Derivation result = null;
            foreach (DeclaredType part in parts)
            {
                bool importsOdinEditor = keptFiles.TryGetValue(part.Path, out AnalysisFile file) && file.Imports(OdinEditorNamespace);
                foreach (BaseTypeReference reference in part.BaseTypes)
                {
                    Family family = MatchFamily(reference, importsOdinEditor);
                    if (family != null && result == null)
                    {
                        result = new Derivation(family, new List<string>());
                    }
                }
            }

            foreach (DeclaredType part in parts)
            {
                foreach (BaseTypeReference reference in part.BaseTypes)
                {
                    foreach (DeclaredType candidate in declarations.FindTypes(reference.SimpleName))
                    {
                        if (result != null || candidate.FullName == fullName || !classes.ContainsKey(candidate.FullName))
                        {
                            continue;
                        }

                        Derivation inner = Resolve(candidate.FullName, classes, keptFiles, resolving);
                        if (inner != null)
                        {
                            List<string> chain = new List<string> { candidate.FullName };
                            chain.AddRange(inner.Chain);
                            result = new Derivation(inner.Family, chain);
                        }
                    }
                }
            }

            resolving.Remove(fullName);
            derivations[fullName] = result;
            return result;
        }

        private static Family MatchFamily(BaseTypeReference reference, bool importsOdinEditor)
        {
            bool qualifiedOk = reference.Qualifier.Length == 0 ? importsOdinEditor : reference.Qualifier == OdinEditorNamespace;
            if (!qualifiedOk)
            {
                return null;
            }

            foreach (Family family in Families)
            {
                if (family.OdinName == reference.SimpleName && family.Arity == reference.Arity)
                {
                    return family;
                }
            }

            return null;
        }

        // A class deriving through project base classes is checked like a direct one, except for the names those classes declare:
        // overrides of their members, base calls to them and inherited helpers of the project's own are left alone.
        private void CheckType(AnalysisFile file, TypeScope scope, Derivation derivation, List<MigrationFinding> findings)
        {
            QuetzApiType start = surface.Find(derivation.Family.QuetzName);
            if (start == null)
            {
                return;
            }

            IReadOnlyList<CSharpToken> tokens = file.Source.Tokens;
            CSharpBlock block = file.Source.Blocks[scope.Block];
            int first = block.OpenToken + 1;
            int end = block.CloseToken >= 0 ? block.CloseToken : tokens.Count;
            HashSet<string> inherited = new HashSet<string>(StringComparer.Ordinal);
            foreach (string baseClass in derivation.Chain)
            {
                inherited.UnionWith(memberNames.NamesOf(baseClass));
            }

            HashSet<string> declared = new HashSet<string>(memberNames.NamesOf(scope.FullName), StringComparer.Ordinal);
            declared.UnionWith(inherited);
            HashSet<string> odinMembers = OdinMembersOf(start.Name);
            for (int i = first; i < end; i++)
            {
                CSharpToken token = tokens[i];
                if (token.Kind != CSharpTokenKind.Identifier || file.IsGuarded(token.Region) || file.TypeOfBlock(token.Block) != scope ||
                    DeclaredNameReader.IsMemberAccess(file.Source, i))
                {
                    continue;
                }

                string name = file.Source.IdentifierName(token);
                if (name == "override")
                {
                    CheckOverride(file, scope, start, inherited, i, findings);
                    continue;
                }

                bool qualified = (name == "base" || name == "this") && file.Source.IsPunctuation(i + 1, '.') && i + 2 < end &&
                                 tokens[i + 2].Kind == CSharpTokenKind.Identifier;
                if (qualified && name == "base")
                {
                    if (!inherited.Contains(file.Source.IdentifierName(tokens[i + 2])))
                    {
                        CheckChain(file, start, i + 2, true, findings);
                    }

                    continue;
                }

                int member = qualified ? i + 2 : i;
                string memberName = file.Source.IdentifierName(tokens[member]);
                if (declared.Contains(memberName) || (!qualified && DeclaredNameReader.IsDeclaration(file.Source, i)))
                {
                    continue;
                }

                if (start.HasMember(memberName) || odinMembers.Contains(memberName))
                {
                    CheckChain(file, start, member, false, findings);
                }
            }
        }

        // Checks the member at index on the type, then follows '.' through members whose type is another Quetz editor type. A name
        // that is neither Quetz's nor documented Odin API is reported only further down a chain, or first when reportUnknownFirst.
        private void CheckChain(AnalysisFile file, QuetzApiType type, int index, bool reportUnknownFirst, List<MigrationFinding> findings)
        {
            IReadOnlyList<CSharpToken> tokens = file.Source.Tokens;
            QuetzApiType current = type;
            int i = index;
            while (current != null && i < tokens.Count && tokens[i].Kind == CSharpTokenKind.Identifier)
            {
                string name = file.Source.IdentifierName(tokens[i]);
                if (!current.HasMember(name))
                {
                    HashSet<string> odinMembers = OdinMembersOf(current.Name);
                    if (odinMembers.Contains(name))
                    {
                        findings.Add(file.Error(MigrationFindingCodes.UnmappedEditorMember, MigrationCategories.EditorApi,
                            $"{name} is Odin API ({DescribeOdin(current.Name)}) with no counterpart on Quetz's {Display(current.Name)}; replace it before the transfer.",
                            tokens[i].Line, tokens[i].Start));
                    }
                    else if (i != index || reportUnknownFirst)
                    {
                        findings.Add(file.Warning(MigrationFindingCodes.UnmappedEditorMember, MigrationCategories.EditorApi,
                            $"{name} is neither a member of Quetz's {Display(current.Name)} nor documented Odin API; if it is an extension method, check its " +
                            "declaration.", tokens[i].Line, tokens[i].Start));
                    }

                    return;
                }

                if (!file.Source.IsPunctuation(i + 1, '.') || i + 2 >= tokens.Count)
                {
                    return;
                }

                current = surface.Find(current.ResultTypeOf(name));
                i += 2;
            }
        }

        private void CheckOverride(AnalysisFile file, TypeScope scope, QuetzApiType start, HashSet<string> inherited, int overrideToken,
            List<MigrationFinding> findings)
        {
            IReadOnlyList<CSharpToken> tokens = file.Source.Tokens;
            int nameToken = OverriddenName(file.Source, overrideToken);
            if (nameToken < 0)
            {
                return;
            }

            string name = file.Source.IdentifierName(tokens[nameToken]);
            if (inherited.Contains(name))
            {
                return;
            }

            QuetzApiMember member = start.FindOverridable(name);
            if (member == null)
            {
                string reason = start.HasMember(name) ? "is not virtual" : "does not exist";
                findings.Add(file.Error(MigrationFindingCodes.UnmappedEditorMember, MigrationCategories.EditorApi,
                    $"{scope.Name} overrides {name}, which {reason} on Quetz's {Display(start.Name)}.", tokens[nameToken].Line, tokens[nameToken].Start));
                return;
            }

            string declared = DeclaredAccessibility(file.Source, overrideToken);
            if (declared != null && declared != member.Accessibility)
            {
                findings.Add(file.Error(MigrationFindingCodes.UnmappedEditorMember, MigrationCategories.EditorApi,
                    $"{scope.Name} overrides {name} as {declared}, and Quetz's {Display(start.Name)} declares it {member.Accessibility} (CS0507).",
                    tokens[nameToken].Line, tokens[nameToken].Start));
            }
        }

        private void CheckEditorGuiCalls(AnalysisFile file, List<MigrationFinding> findings)
        {
            QuetzApiType gui = surface.Find(QuetzEditorGuiName);
            if (gui == null)
            {
                return;
            }

            IReadOnlyList<CSharpToken> tokens = file.Source.Tokens;
            HashSet<string> odinMembers = OdinMembersOf(QuetzEditorGuiName);
            for (int i = 0; i + 2 < tokens.Count; i++)
            {
                CSharpToken token = tokens[i];
                if (!file.Source.IsIdentifier(token, SirenixEditorGuiName) || file.IsGuarded(token.Region) || DeclaredNameReader.IsMemberAccess(file.Source, i) ||
                    !file.Source.IsPunctuation(i + 1, '.') || tokens[i + 2].Kind != CSharpTokenKind.Identifier)
                {
                    continue;
                }

                string name = file.Source.IdentifierName(tokens[i + 2]);
                bool exists = false;
                foreach (QuetzApiMember member in gui.MembersNamed(name))
                {
                    exists |= member.IsStatic;
                }

                if (!exists)
                {
                    string reason = odinMembers.Contains(name) ? "is Odin API with no counterpart on" : "is not a static member of";
                    findings.Add(file.Error(MigrationFindingCodes.UnmappedEditorMember, MigrationCategories.EditorApi,
                        $"{SirenixEditorGuiName}.{name} {reason} Quetz's {QuetzEditorGuiName}; replace it before the transfer.", tokens[i + 2].Line,
                        tokens[i + 2].Start));
                }
            }
        }

        private HashSet<string> OdinMembersOf(string quetzName)
        {
            HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
            if (OdinCounterparts.TryGetValue(quetzName, out string[] odinTypes))
            {
                foreach (string odinType in odinTypes)
                {
                    OdinType type = odinNames.FindByFullName(odinType);
                    if (type != null)
                    {
                        names.UnionWith(type.Members);
                    }
                }
            }

            return names;
        }

        private static string DescribeOdin(string quetzName)
        {
            if (!OdinCounterparts.TryGetValue(quetzName, out string[] odinTypes) || odinTypes.Length == 0)
            {
                return "Odin";
            }

            string first = odinTypes[0];
            return Display(first.Substring(first.LastIndexOf('.') + 1));
        }

        private static string Display(string reflectionName)
        {
            return AttributeCatalog.StripArity(reflectionName);
        }

        // The member name of an override: the last identifier before '(', '{', '=>', ';' or '=' outside type arguments; -1 for an indexer.
        private static int OverriddenName(CSharpSource source, int overrideToken)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            int last = -1;
            int angle = 0;
            for (int i = overrideToken + 1; i < tokens.Count; i++)
            {
                if (source.IsPunctuation(i, '<'))
                {
                    angle++;
                }
                else if (source.IsPunctuation(i, '>'))
                {
                    angle--;
                }
                else if (angle == 0 && (source.IsPunctuation(i, '(') || source.IsPunctuation(i, '{') || source.IsPunctuation(i, "=>") || source.IsPunctuation(i, ';') ||
                                        source.IsPunctuation(i, '=') || source.IsPunctuation(i, '[')))
                {
                    break;
                }
                else if (angle == 0 && tokens[i].Kind == CSharpTokenKind.Identifier)
                {
                    last = i;
                }
            }

            return last >= 0 && !source.IsIdentifier(last, "this") ? last : -1;
        }

        // public or protected among the modifiers before 'override'; protected internal counts as protected across assemblies.
        private static string DeclaredAccessibility(CSharpSource source, int overrideToken)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            string accessibility = null;
            for (int i = overrideToken - 1; i >= 0 && tokens[i].Kind == CSharpTokenKind.Identifier; i--)
            {
                string modifier = source.TextOf(tokens[i]);
                if (modifier == "public")
                {
                    accessibility = "public";
                }
                else if (modifier == "protected" && accessibility == null)
                {
                    accessibility = "protected";
                }
                else if (modifier == "internal" || modifier == "private")
                {
                    accessibility ??= modifier;
                }
            }

            return accessibility;
        }

        private sealed class Derivation
        {
            public Derivation(Family family, List<string> chain)
            {
                Family = family;
                Chain = chain;
            }

            public Family Family { get; }

            /// <summary>The project base classes between the class and the Odin type, nearest first; empty for a direct derivation.</summary>
            public List<string> Chain { get; }
        }

        private sealed class Family
        {
            public Family(string odinName, int arity, string quetzName)
            {
                OdinName = odinName;
                Arity = arity;
                QuetzName = quetzName;
            }

            public string OdinName { get; }

            public int Arity { get; }

            public string QuetzName { get; }
        }
    }
}