using System;
using System.Collections.Generic;
using PD.QuetzInspector.Migration.CSharp;

namespace PD.QuetzInspector.Migration.Analysis
{
    /// <summary>Tells declarations from uses by the tokens around an identifier; a heuristic over tokens, not a parser.</summary>
    internal static class DeclaredNameReader
    {
        // Keywords that can precede an identifier without declaring it.
        private static readonly HashSet<string> NonDeclaringKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "return", "new", "throw", "await", "yield", "case", "goto", "else", "is", "as", "in", "out", "ref", "typeof", "sizeof", "nameof", "default", "using",
            "operator", "base", "this", "when", "not", "and", "or", "checked", "unchecked"
        };

        // An identifier that a declaration introduces: after a type (an identifier, '>', ']' or '?') and before '=', ';', ',', '(',
        // '{', '=>', ')' or 'in'; or a lambda parameter before '=>'.
        public static bool IsDeclaration(CSharpSource source, int index)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            if (source.IsPunctuation(index + 1, "=>"))
            {
                return true;
            }

            if (index == 0)
            {
                return false;
            }

            CSharpToken previous = tokens[index - 1];
            bool afterType = previous.Kind == CSharpTokenKind.Identifier
                ? !NonDeclaringKeywords.Contains(source.TextOf(previous)) && !IsMemberAccess(source, index - 1) || IsDottedTypeEnd(source, index - 1)
                : source.IsPunctuation(previous, '>') || source.IsPunctuation(previous, ']') || source.IsPunctuation(previous, '?');
            if (!afterType)
            {
                return false;
            }

            return source.IsPunctuation(index + 1, '=') || source.IsPunctuation(index + 1, ';') || source.IsPunctuation(index + 1, ',') ||
                   source.IsPunctuation(index + 1, '(') || source.IsPunctuation(index + 1, '{') || source.IsPunctuation(index + 1, ')') ||
                   source.IsIdentifier(index + 1, "in");
        }

        public static bool IsMemberAccess(CSharpSource source, int index)
        {
            return source.IsPunctuation(index - 1, '.') || source.IsPunctuation(index - 1, "::");
        }

        // The last identifier of a qualified type name such as Some.Type in 'Some.Type name'.
        private static bool IsDottedTypeEnd(CSharpSource source, int index)
        {
            return IsMemberAccess(source, index) && index + 1 < source.Tokens.Count && source.Tokens[index + 1].Kind == CSharpTokenKind.Identifier;
        }
    }

    /// <summary>
    /// The names each type's code declares (members, parameters, locals and lambda parameters), merged over its partial
    /// declarations by full name, so a check can tell the project's own names from inherited or imported ones.
    /// </summary>
    internal sealed class ProjectMemberNames
    {
        private static readonly HashSet<string> NoNames = new HashSet<string>(StringComparer.Ordinal);

        private readonly Dictionary<string, HashSet<string>> byType = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<string>> hierarchies = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        public void Add(CSharpSource source, IReadOnlyList<TypeScope> types)
        {
            if (types.Count == 0)
            {
                return;
            }

            Dictionary<int, TypeScope> typeByBlock = new Dictionary<int, TypeScope>();
            foreach (TypeScope type in types)
            {
                typeByBlock[type.Block] = type;
            }

            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            IReadOnlyList<CSharpBlock> blocks = source.Blocks;
            for (int i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].Kind != CSharpTokenKind.Identifier || !DeclaredNameReader.IsDeclaration(source, i))
                {
                    continue;
                }

                for (int block = tokens[i].Block; block >= 0; block = blocks[block].Parent)
                {
                    if (typeByBlock.TryGetValue(block, out TypeScope type))
                    {
                        if (!byType.TryGetValue(type.FullName, out HashSet<string> names))
                        {
                            names = new HashSet<string>(StringComparer.Ordinal);
                            byType.Add(type.FullName, names);
                        }

                        names.Add(source.IdentifierName(tokens[i]));
                        break;
                    }
                }
            }
        }

        /// <summary>The names every partial declaration of the type declares.</summary>
        public IReadOnlyCollection<string> NamesOf(string fullName)
        {
            return fullName != null && byType.TryGetValue(fullName, out HashSet<string> names) ? names : NoNames;
        }

        /// <summary>The names the type and its project base types declare. Valid once every source is added.</summary>
        public HashSet<string> NamesInHierarchy(string fullName, string simpleName, ProjectDeclarations declarations)
        {
            if (hierarchies.TryGetValue(fullName, out HashSet<string> cached))
            {
                return cached;
            }

            HashSet<string> names = new HashSet<string>(NamesOf(fullName), StringComparer.Ordinal);
            foreach (DeclaredType part in declarations.FindTypes(simpleName))
            {
                if (part.FullName != fullName)
                {
                    continue;
                }

                foreach (DeclaredType baseType in declarations.BaseTypesOf(part))
                {
                    names.UnionWith(NamesOf(baseType.FullName));
                }
            }

            hierarchies.Add(fullName, names);
            return names;
        }

        /// <summary>Whether the code of the type, its project base types or an enclosing type declares the name.</summary>
        public bool IsDeclaredFor(TypeScope scope, string name, ProjectDeclarations declarations)
        {
            for (TypeScope current = scope; current != null; current = current.ContainingType)
            {
                if (NamesInHierarchy(current.FullName, current.Name, declarations).Contains(name))
                {
                    return true;
                }
            }

            return false;
        }
    }
}