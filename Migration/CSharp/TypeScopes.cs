using System.Collections.Generic;
using System.Text;

namespace PD.QuetzInspector.Migration.CSharp
{
    /// <summary>A type in a base list as written: its text, its simple name and its generic arity.</summary>
    internal sealed class BaseTypeReference
    {
        public BaseTypeReference(string text, string simpleName, string qualifier, int arity)
        {
            Text = text;
            SimpleName = simpleName;
            Qualifier = qualifier;
            Arity = arity;
        }

        /// <summary>For example "OdinValueDrawer&lt;List&lt;T&gt;&gt;".</summary>
        public string Text { get; }

        /// <summary>For example "OdinValueDrawer".</summary>
        public string SimpleName { get; }

        /// <summary>The dotted qualifier before the simple name without 'global::'; empty when unqualified.</summary>
        public string Qualifier { get; }

        public int Arity { get; }
    }

    /// <summary>A class, struct, interface, enum or record declaration with a body.</summary>
    internal sealed class TypeScope
    {
        private readonly List<string> containingTypes = new List<string>();
        private readonly List<BaseTypeReference> baseTypes = new List<BaseTypeReference>();
        private readonly List<AttributeSection> sections = new List<AttributeSection>();
        private readonly List<AttributeSection> memberSections = new List<AttributeSection>();

        public string Name { get; internal set; }

        public string Keyword { get; internal set; }

        /// <summary>Dotted namespace; empty for the global namespace.</summary>
        public string Namespace { get; internal set; }

        /// <summary>Enclosing types, outermost first.</summary>
        public IReadOnlyList<string> ContainingTypes => containingTypes;

        /// <summary>Namespace, enclosing types and name joined with '.'.</summary>
        public string FullName { get; internal set; }

        public int TypeParameterCount { get; internal set; }

        public IReadOnlyList<BaseTypeReference> BaseTypes => baseTypes;

        public bool IsPartial { get; internal set; }

        public int Block { get; internal set; }

        public int HeaderStart { get; internal set; }

        public int KeywordToken { get; internal set; }

        public int NameToken { get; internal set; }

        public int Region { get; internal set; }

        public int Line { get; internal set; }

        /// <summary>The scope of the enclosing type, or null.</summary>
        public TypeScope ContainingType { get; internal set; }

        /// <summary>Sections on the type declaration itself.</summary>
        public IReadOnlyList<AttributeSection> Sections => sections;

        /// <summary>Sections on members declared directly in the type's body.</summary>
        public IReadOnlyList<AttributeSection> MemberSections => memberSections;

        internal List<string> ContainingTypeList => containingTypes;

        internal List<BaseTypeReference> BaseTypeList => baseTypes;

        internal List<AttributeSection> SectionList => sections;

        internal List<AttributeSection> MemberSectionList => memberSections;
    }

    /// <summary>Reads the type declarations with a body, with their namespace, enclosing types, bases and attribute sections.</summary>
    internal static class TypeScopeReader
    {
        public static IReadOnlyList<TypeScope> Read(CSharpSource source)
        {
            return Read(source, AttributeReader.Read(source));
        }

        public static IReadOnlyList<TypeScope> Read(CSharpSource source, IReadOnlyList<AttributeSection> attributeSections)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            IReadOnlyList<CSharpBlock> blocks = source.Blocks;
            IReadOnlyList<BlockHeader> headers = source.GetBlockHeaders();
            string fileScopedNamespace = ReadFileScopedNamespace(source);
            TypeScope[] byBlock = new TypeScope[blocks.Count];
            List<TypeScope> scopes = new List<TypeScope>();
            for (int b = 0; b < blocks.Count; b++)
            {
                BlockHeader header = headers[b];
                if (header.Kind != CSharpBlockKind.Type)
                {
                    continue;
                }

                TypeScope scope = new TypeScope
                {
                    Name = header.Name,
                    Keyword = header.Keyword,
                    Block = b,
                    HeaderStart = header.HeaderStart,
                    KeywordToken = header.KeywordToken,
                    NameToken = header.NameToken,
                    Region = tokens[header.KeywordToken].Region,
                    Line = tokens[header.KeywordToken].Line
                };

                List<string> namespaces = new List<string>();
                for (int parent = blocks[b].Parent; parent >= 0; parent = blocks[parent].Parent)
                {
                    if (headers[parent].Kind == CSharpBlockKind.Type)
                    {
                        scope.ContainingTypeList.Insert(0, headers[parent].Name);
                        if (scope.ContainingType == null)
                        {
                            scope.ContainingType = byBlock[parent];
                        }
                    }
                    else if (headers[parent].Kind == CSharpBlockKind.Namespace)
                    {
                        namespaces.Insert(0, headers[parent].Name);
                    }
                }

                if (fileScopedNamespace.Length > 0)
                {
                    namespaces.Insert(0, fileScopedNamespace);
                }

                scope.Namespace = string.Join(".", namespaces);
                StringBuilder fullName = new StringBuilder(scope.Namespace);
                foreach (string containing in scope.ContainingTypes)
                {
                    fullName.Append(fullName.Length > 0 ? "." : string.Empty).Append(containing);
                }

                fullName.Append(fullName.Length > 0 ? "." : string.Empty).Append(scope.Name);
                scope.FullName = fullName.ToString();
                for (int i = header.HeaderStart; i < header.KeywordToken; i++)
                {
                    if (source.IsIdentifier(i, "partial"))
                    {
                        scope.IsPartial = true;
                    }
                }

                ReadTypeParametersAndBases(source, scope, blocks[b].OpenToken);
                byBlock[b] = scope;
                scopes.Add(scope);
            }

            foreach (AttributeSection section in attributeSections)
            {
                if (section.Block >= 0 && byBlock[section.Block] != null)
                {
                    byBlock[section.Block].MemberSectionList.Add(section);
                }

                if (section.Declaration == DeclarationKind.Type && section.DeclarationNameToken >= 0)
                {
                    foreach (TypeScope scope in scopes)
                    {
                        if (scope.NameToken == section.DeclarationNameToken)
                        {
                            scope.SectionList.Add(section);
                            break;
                        }
                    }
                }
            }

            return scopes;
        }

        private static string ReadFileScopedNamespace(CSharpSource source)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            for (int i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].Block < 0 && source.IsIdentifier(tokens[i], "namespace"))
                {
                    string name = BlockHeaders.ReadDottedName(source, i + 1, tokens.Count, out int end);
                    if (source.IsPunctuation(end, ';'))
                    {
                        return name;
                    }
                }
            }

            return string.Empty;
        }

        private static void ReadTypeParametersAndBases(CSharpSource source, TypeScope scope, int open)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            int i = scope.NameToken < 0 ? open : scope.NameToken + 1;
            if (i < open && source.IsPunctuation(i, '<'))
            {
                int end = SkipAngles(source, i, open);
                int count = 1;
                int depth = 0;
                for (int k = i + 1; k < end - 1; k++)
                {
                    if (source.IsPunctuation(k, '<'))
                    {
                        depth++;
                    }
                    else if (source.IsPunctuation(k, '>'))
                    {
                        depth--;
                    }
                    else if (depth == 0 && source.IsPunctuation(k, ','))
                    {
                        count++;
                    }
                }

                scope.TypeParameterCount = count;
                i = end;
            }

            if (i < open && source.IsPunctuation(i, '('))
            {
                i = BlockHeaders.SkipBalanced(source, i, '(', ')');
            }

            if (i >= open || !source.IsPunctuation(i, ':'))
            {
                return;
            }

            i++;
            int start = i;
            int angle = 0;
            for (; i <= open; i++)
            {
                bool end = i == open || (angle == 0 && source.IsIdentifier(i, "where"));
                if (!end && source.IsPunctuation(i, '<'))
                {
                    angle++;
                }
                else if (!end && source.IsPunctuation(i, '>'))
                {
                    angle--;
                }

                if (end || (angle == 0 && source.IsPunctuation(i, ',')))
                {
                    if (i > start)
                    {
                        scope.BaseTypeList.Add(ReadBaseType(source, start, i));
                    }

                    start = i + 1;
                    if (end)
                    {
                        return;
                    }
                }
            }
        }

        private static int SkipAngles(CSharpSource source, int index, int limit)
        {
            int depth = 0;
            for (int i = index; i < limit; i++)
            {
                if (source.IsPunctuation(i, '<'))
                {
                    depth++;
                }
                else if (source.IsPunctuation(i, '>'))
                {
                    depth--;
                    if (depth == 0)
                    {
                        return i + 1;
                    }
                }
            }

            return limit;
        }

        private static BaseTypeReference ReadBaseType(CSharpSource source, int start, int end)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            StringBuilder text = new StringBuilder();
            StringBuilder qualifier = new StringBuilder();
            string simpleName = string.Empty;
            int depth = 0;
            int arity = 0;
            int first = start;
            if (source.IsIdentifier(start, "global") && source.IsPunctuation(start + 1, "::"))
            {
                first = start + 2;
            }

            for (int i = start; i < end; i++)
            {
                CSharpToken token = tokens[i];
                text.Append(token.Kind == CSharpTokenKind.Identifier ? source.IdentifierName(token) : source.TextOf(token));
                if (i < first)
                {
                    continue;
                }

                if (source.IsPunctuation(token, '<'))
                {
                    depth++;
                    if (depth == 1)
                    {
                        arity = 1;
                    }
                }
                else if (source.IsPunctuation(token, '>'))
                {
                    depth--;
                }
                else if (depth == 1 && source.IsPunctuation(token, ','))
                {
                    arity++;
                }
                else if (depth == 0 && token.Kind == CSharpTokenKind.Identifier)
                {
                    if (simpleName.Length > 0)
                    {
                        qualifier.Append(qualifier.Length > 0 ? "." : string.Empty).Append(simpleName);
                    }

                    simpleName = source.IdentifierName(token);
                    arity = 0;
                }
            }

            return new BaseTypeReference(text.ToString(), simpleName, qualifier.ToString(), arity);
        }
    }
}