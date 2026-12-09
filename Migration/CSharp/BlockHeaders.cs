using System.Collections.Generic;
using System.Text;

namespace PD.QuetzInspector.Migration.CSharp
{
    internal enum CSharpBlockKind : byte
    {
        Namespace,
        Type,
        Other
    }

    /// <summary>What a brace block belongs to, read from the tokens between the previous ';', '{' or '}' and its '{'.</summary>
    internal sealed class BlockHeader
    {
        public BlockHeader(CSharpBlockKind kind, int headerStart, int keywordToken, int nameToken, string keyword, string name)
        {
            Kind = kind;
            HeaderStart = headerStart;
            KeywordToken = keywordToken;
            NameToken = nameToken;
            Keyword = keyword;
            Name = name;
        }

        public CSharpBlockKind Kind { get; }

        /// <summary>Token index of the first header token, attribute sections included.</summary>
        public int HeaderStart { get; }

        public int KeywordToken { get; }

        public int NameToken { get; }

        /// <summary>namespace, class, struct, interface, enum or record; null for other blocks.</summary>
        public string Keyword { get; }

        /// <summary>The type name, or the dotted namespace name.</summary>
        public string Name { get; }
    }

    /// <summary>Classifies brace blocks as namespace, type or other, and small token helpers the readers share.</summary>
    internal static class BlockHeaders
    {
        public static BlockHeader[] Read(CSharpSource source)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            IReadOnlyList<CSharpBlock> blocks = source.Blocks;
            BlockHeader[] headers = new BlockHeader[blocks.Count];
            for (int b = 0; b < blocks.Count; b++)
            {
                headers[b] = ReadHeader(source, tokens, blocks[b].OpenToken);
            }

            return headers;
        }

        /// <summary>The index after the matching close bracket of the bracket at index, or tokens.Count when it never closes.</summary>
        public static int SkipBalanced(CSharpSource source, int index, char open, char close)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            int depth = 0;
            for (int i = index; i < tokens.Count; i++)
            {
                if (source.IsPunctuation(tokens[i], open))
                {
                    depth++;
                }
                else if (source.IsPunctuation(tokens[i], close))
                {
                    depth--;
                    if (depth == 0)
                    {
                        return i + 1;
                    }
                }
            }

            return tokens.Count;
        }

        /// <summary>A dotted name read from identifier, '.' and '::' tokens starting at index; end is the first other token.</summary>
        public static string ReadDottedName(CSharpSource source, int index, int limit, out int end)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            StringBuilder name = new StringBuilder();
            int i = index;
            while (i < limit)
            {
                CSharpToken token = tokens[i];
                if (token.Kind == CSharpTokenKind.Identifier)
                {
                    name.Append(source.IdentifierName(token));
                }
                else if (source.IsPunctuation(token, '.') || source.IsPunctuation(i, "::"))
                {
                    name.Append(source.TextOf(token));
                }
                else
                {
                    break;
                }

                i++;
            }

            end = i;
            return name.ToString();
        }

        private static BlockHeader ReadHeader(CSharpSource source, IReadOnlyList<CSharpToken> tokens, int open)
        {
            int start = open;
            while (start > 0)
            {
                CSharpToken previous = tokens[start - 1];
                if (source.IsPunctuation(previous, ';') || source.IsPunctuation(previous, '{') || source.IsPunctuation(previous, '}'))
                {
                    break;
                }

                start--;
            }

            int i = start;
            while (i < open)
            {
                CSharpToken token = tokens[i];
                if (source.IsPunctuation(token, '[') && (i == start || source.IsPunctuation(tokens[i - 1], ']')))
                {
                    i = SkipBalanced(source, i, '[', ']');
                    continue;
                }

                if (source.IsPunctuation(token, '(') || source.IsPunctuation(token, '=') || source.IsPunctuation(i, "=>"))
                {
                    break;
                }

                if (token.Kind == CSharpTokenKind.Identifier)
                {
                    if (source.TextEquals(token, "namespace"))
                    {
                        string name = ReadDottedName(source, i + 1, open, out int _);
                        return new BlockHeader(CSharpBlockKind.Namespace, start, i, i + 1, "namespace", name);
                    }

                    if (source.TextEquals(token, "class") || source.TextEquals(token, "struct") || source.TextEquals(token, "interface") ||
                        source.TextEquals(token, "enum"))
                    {
                        return TypeHeader(source, tokens, start, i, open);
                    }

                    if (source.TextEquals(token, "record") && i + 1 < open && tokens[i + 1].Kind == CSharpTokenKind.Identifier)
                    {
                        return TypeHeader(source, tokens, start, i, open);
                    }

                    if (source.TextEquals(token, "delegate"))
                    {
                        break;
                    }
                }

                i++;
            }

            return new BlockHeader(CSharpBlockKind.Other, start, -1, -1, null, null);
        }

        private static BlockHeader TypeHeader(CSharpSource source, IReadOnlyList<CSharpToken> tokens, int start, int keyword, int open)
        {
            int nameToken = keyword + 1;
            if (source.IsIdentifier(keyword, "record") && nameToken < open && (source.IsIdentifier(nameToken, "struct") || source.IsIdentifier(nameToken, "class")))
            {
                nameToken++;
            }

            string name = nameToken < open && tokens[nameToken].Kind == CSharpTokenKind.Identifier ? source.IdentifierName(tokens[nameToken]) : string.Empty;
            return new BlockHeader(CSharpBlockKind.Type, start, keyword, nameToken < open ? nameToken : -1, source.TextOf(tokens[keyword]), name);
        }
    }
}