using System.Collections.Generic;
using System.Text;

namespace PD.QuetzInspector.Migration.CSharp
{
    /// <summary>A using directive at file or namespace level. Offsets are bytes; token indices point into CSharpSource.Tokens.</summary>
    internal sealed class UsingDirective
    {
        public const int FileScope = -1;
        public const int FileScopedNamespaceScope = -2;

        /// <summary>Offset of 'using', or of 'global' for a global using.</summary>
        public int Start { get; internal set; }

        /// <summary>Offset after the ';'.</summary>
        public int End { get; internal set; }

        public int NameStart { get; internal set; }

        public int NameEnd { get; internal set; }

        /// <summary>The dotted name with whitespace and comments dropped and without a leading 'global::'.</summary>
        public string Name { get; internal set; }

        public string Alias { get; internal set; }

        public bool IsStatic { get; internal set; }

        public bool IsGlobal { get; internal set; }

        public bool HasGlobalQualifier { get; internal set; }

        /// <summary>FileScope, FileScopedNamespaceScope, or the index of the namespace block that holds the directive.</summary>
        public int Scope { get; internal set; }

        public int Region { get; internal set; }

        public int Line { get; internal set; }

        public int FirstToken { get; internal set; }

        public int SemicolonToken { get; internal set; }

        public int NameFirstToken { get; internal set; }

        /// <summary>Exclusive.</summary>
        public int NameEndToken { get; internal set; }

        public bool IsPlain => Alias == null && !IsStatic;
    }

    /// <summary>Reads the using directives at file level and directly inside namespace blocks, in every preprocessor branch.</summary>
    internal static class UsingDirectiveReader
    {
        public static IReadOnlyList<UsingDirective> Read(CSharpSource source)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            List<UsingDirective> directives = new List<UsingDirective>();
            bool fileScopedNamespace = false;
            for (int i = 0; i < tokens.Count; i++)
            {
                CSharpToken token = tokens[i];
                if (token.Kind != CSharpTokenKind.Identifier || source.KindOfBlock(token.Block) != CSharpBlockKind.Namespace)
                {
                    continue;
                }

                if (token.Block < 0 && source.TextEquals(token, "namespace"))
                {
                    BlockHeaders.ReadDottedName(source, i + 1, tokens.Count, out int nameEnd);
                    if (source.IsPunctuation(nameEnd, ';'))
                    {
                        fileScopedNamespace = true;
                    }

                    continue;
                }

                if (!source.TextEquals(token, "using"))
                {
                    continue;
                }

                int scope = token.Block;
                if (scope < 0)
                {
                    scope = fileScopedNamespace ? UsingDirective.FileScopedNamespaceScope : UsingDirective.FileScope;
                }

                UsingDirective directive = ReadDirective(source, i, scope);
                if (directive != null)
                {
                    directives.Add(directive);
                    i = directive.SemicolonToken;
                }
            }

            return directives;
        }

        private static UsingDirective ReadDirective(CSharpSource source, int usingToken, int scope)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            int first = usingToken;
            bool isGlobal = source.IsIdentifier(usingToken - 1, "global") && tokens[usingToken - 1].Block == tokens[usingToken].Block;
            if (isGlobal)
            {
                first = usingToken - 1;
            }

            int j = usingToken + 1;
            bool isStatic = source.IsIdentifier(j, "static");
            if (isStatic)
            {
                j++;
            }

            string alias = null;
            if (j + 1 < tokens.Count && tokens[j].Kind == CSharpTokenKind.Identifier && source.IsPunctuation(j + 1, '='))
            {
                alias = source.IdentifierName(tokens[j]);
                j += 2;
            }

            int semicolon = j;
            while (semicolon < tokens.Count && !source.IsPunctuation(semicolon, ';'))
            {
                if (source.IsPunctuation(semicolon, '{') || source.IsPunctuation(semicolon, '}') || source.IsPunctuation(semicolon, '('))
                {
                    return null;
                }

                semicolon++;
            }

            if (semicolon >= tokens.Count || semicolon == j)
            {
                return null;
            }

            bool globalQualifier = source.IsIdentifier(j, "global") && source.IsPunctuation(j + 1, "::");
            StringBuilder name = new StringBuilder();
            for (int k = globalQualifier ? j + 2 : j; k < semicolon; k++)
            {
                CSharpToken part = tokens[k];
                name.Append(part.Kind == CSharpTokenKind.Identifier ? source.IdentifierName(part) : source.TextOf(part));
            }

            return new UsingDirective
            {
                Start = tokens[first].Start,
                End = tokens[semicolon].End,
                NameStart = tokens[j].Start,
                NameEnd = tokens[semicolon - 1].End,
                Name = name.ToString(),
                Alias = alias,
                IsStatic = isStatic,
                IsGlobal = isGlobal,
                HasGlobalQualifier = globalQualifier,
                Scope = scope,
                Region = tokens[first].Region,
                Line = tokens[first].Line,
                FirstToken = first,
                SemicolonToken = semicolon,
                NameFirstToken = j,
                NameEndToken = semicolon
            };
        }
    }
}