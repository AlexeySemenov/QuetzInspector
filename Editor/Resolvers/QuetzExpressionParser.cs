using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PD.QuetzInspector.Editor.Resolvers
{
    /// <summary>The shapes of the closed <c>@</c>-expression grammar.</summary>
    internal enum QuetzExpressionKind
    {
        /// <summary>A member or a dotted member path, such as <c>errorMessage</c> or <c>UnityEngine.Application.isPlaying</c>.</summary>
        MemberPath,

        /// <summary>A parameterless call of a method path, such as <c>GetValidationMessage()</c>.</summary>
        Call,

        /// <summary><c>!</c> applied to <see cref="QuetzExpressionSyntax.Operand"/>.</summary>
        Negation,

        /// <summary><c>string.IsNullOrEmpty(path)</c> over a member path.</summary>
        IsNullOrEmpty
    }

    /// <summary>A node of a parsed <c>@</c>-expression. Positions are offsets into the parsed text, whose first character is the <c>@</c>.</summary>
    internal sealed class QuetzExpressionSyntax
    {
        public QuetzExpressionSyntax(QuetzExpressionKind kind, int position, IReadOnlyList<string> path, QuetzExpressionSyntax operand)
        {
            Kind = kind;
            Position = position;
            Path = path;
            Operand = operand;
        }

        public QuetzExpressionKind Kind { get; }

        public int Position { get; }

        /// <summary>The member path, the called method's path or the argument of <c>string.IsNullOrEmpty</c>; empty for a negation.</summary>
        public IReadOnlyList<string> Path { get; }

        /// <summary>The negated expression of a <see cref="QuetzExpressionKind.Negation"/>; null for the other kinds.</summary>
        public QuetzExpressionSyntax Operand { get; }

        /// <summary>The expression without the leading <c>@</c> and without whitespace, such as <c>!string.IsNullOrEmpty(errorMessage)</c>.</summary>
        public override string ToString()
        {
            StringBuilder builder = new StringBuilder();
            QuetzExpressionSyntax node = this;
            while (node.Kind == QuetzExpressionKind.Negation)
            {
                builder.Append('!');
                node = node.Operand;
            }

            if (node.Kind == QuetzExpressionKind.IsNullOrEmpty)
            {
                builder.Append("string.IsNullOrEmpty(");
            }

            for (int i = 0; i < node.Path.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append('.');
                }

                builder.Append(node.Path[i]);
            }

            if (node.Kind == QuetzExpressionKind.Call)
            {
                builder.Append("()");
            }
            else if (node.Kind == QuetzExpressionKind.IsNullOrEmpty)
            {
                builder.Append(')');
            }

            return builder.ToString();
        }
    }

    /// <summary>The outcome of parsing an <c>@</c>-expression: the syntax tree, or an error and the offset in the text where it was found.</summary>
    internal readonly struct QuetzExpressionParseResult
    {
        public readonly QuetzExpressionSyntax Syntax;
        public readonly string Error;
        public readonly int ErrorPosition;

        public QuetzExpressionParseResult(QuetzExpressionSyntax syntax, string error, int errorPosition)
        {
            Syntax = syntax;
            Error = error;
            ErrorPosition = errorPosition;
        }

        public bool Succeeded => Syntax != null;
    }

    /// <summary>
    /// Parses the closed grammar of <c>@</c>-strings into a syntax tree. A string outside the grammar is a failed result with a
    /// message and a position, never an exception.
    /// <code>
    /// Expression    := '@' Unary
    /// Unary         := '!' Unary | Primary
    /// Primary       := IsNullOrEmpty | Path [ '(' ')' ]
    /// IsNullOrEmpty := 'string' '.' 'IsNullOrEmpty' '(' Path ')'
    /// Path          := Identifier ( '.' Identifier )*
    /// </code>
    /// Whitespace may separate any two tokens. An identifier is a C# identifier that is not a reserved keyword.
    /// </summary>
    internal static class QuetzExpressionParser
    {
        public const char Prefix = '@';

        private const string StringKeyword = "string";
        private const string IsNullOrEmptyName = "IsNullOrEmpty";
        private const string Shapes = "an @-expression is a member path, a parameterless call, '!' or string.IsNullOrEmpty(member)";

        private static readonly HashSet<string> Keywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue",
            "decimal", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern", "false", "finally",
            "fixed", "float", "for", "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock", "long",
            "namespace", "new", "null", "object", "operator", "out", "override", "params", "private", "protected", "public",
            "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc", "static", "string", "struct", "switch",
            "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual", "void",
            "volatile", "while"
        };

        public static bool IsExpression(string text)
        {
            return !string.IsNullOrEmpty(text) && text[0] == Prefix;
        }

        /// <summary>Whether the text is exactly one identifier of the grammar, as a <c>$</c>-string's member must be.</summary>
        public static bool IsIdentifier(string text)
        {
            if (string.IsNullOrEmpty(text) || !IsIdentifierStart(text[0]) || Keywords.Contains(text))
            {
                return false;
            }

            for (int i = 1; i < text.Length; i++)
            {
                if (!IsIdentifierPart(text[i]))
                {
                    return false;
                }
            }

            return true;
        }

        public static QuetzExpressionParseResult Parse(string text)
        {
            if (!IsExpression(text))
            {
                return new QuetzExpressionParseResult(null, "An @-expression starts with '@'.", 0);
            }

            return new Reader(text).ParseExpression();
        }

        private static bool IsIdentifierStart(char character)
        {
            if (character == '_')
            {
                return true;
            }

            switch (CharUnicodeInfo.GetUnicodeCategory(character))
            {
                case UnicodeCategory.UppercaseLetter:
                case UnicodeCategory.LowercaseLetter:
                case UnicodeCategory.TitlecaseLetter:
                case UnicodeCategory.ModifierLetter:
                case UnicodeCategory.OtherLetter:
                case UnicodeCategory.LetterNumber:
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsIdentifierPart(char character)
        {
            if (IsIdentifierStart(character))
            {
                return true;
            }

            switch (CharUnicodeInfo.GetUnicodeCategory(character))
            {
                case UnicodeCategory.DecimalDigitNumber:
                case UnicodeCategory.ConnectorPunctuation:
                case UnicodeCategory.NonSpacingMark:
                case UnicodeCategory.SpacingCombiningMark:
                    return true;
                default:
                    return false;
            }
        }

        private sealed class Reader
        {
            private readonly string text;
            private int position;
            private string error;
            private int errorPosition;

            public Reader(string text)
            {
                this.text = text;
                position = 1;
            }

            public QuetzExpressionParseResult ParseExpression()
            {
                // Negations are collected in a loop rather than by recursion, so a long run of '!' cannot exhaust the stack.
                List<int> negations = new List<int>();
                SkipWhitespace();
                while (Peek() == '!')
                {
                    negations.Add(position);
                    position++;
                    SkipWhitespace();
                }

                QuetzExpressionSyntax syntax = ParsePrimary();
                if (syntax != null)
                {
                    SkipWhitespace();
                    if (position < text.Length)
                    {
                        Fail($"Unexpected {Describe(position)}: {Shapes}.", position);
                        syntax = null;
                    }
                }

                if (syntax == null)
                {
                    return new QuetzExpressionParseResult(null, error, errorPosition);
                }

                for (int i = negations.Count - 1; i >= 0; i--)
                {
                    syntax = new QuetzExpressionSyntax(QuetzExpressionKind.Negation, negations[i], Array.Empty<string>(), syntax);
                }

                return new QuetzExpressionParseResult(syntax, null, -1);
            }

            private QuetzExpressionSyntax ParsePrimary()
            {
                int start = position;
                if (WordLength(start) == StringKeyword.Length && string.CompareOrdinal(text, start, StringKeyword, 0, StringKeyword.Length) == 0)
                {
                    return ParseIsNullOrEmpty(start);
                }

                string[] path = ParsePath();
                if (path == null)
                {
                    return null;
                }

                SkipWhitespace();
                if (Peek() != '(')
                {
                    return new QuetzExpressionSyntax(QuetzExpressionKind.MemberPath, start, path, null);
                }

                position++;
                SkipWhitespace();
                if (Peek() != ')')
                {
                    Fail($"Expected ')' but found {Describe(position)}: a call takes no arguments.", position);
                    return null;
                }

                position++;
                return new QuetzExpressionSyntax(QuetzExpressionKind.Call, start, path, null);
            }

            private QuetzExpressionSyntax ParseIsNullOrEmpty(int start)
            {
                position += StringKeyword.Length;
                SkipWhitespace();
                if (Peek() != '.')
                {
                    Fail($"Expected '.' after 'string' but found {Describe(position)}: only string.IsNullOrEmpty(member) is supported.", position);
                    return null;
                }

                position++;
                SkipWhitespace();
                int nameLength = WordLength(position);
                if (nameLength != IsNullOrEmptyName.Length || string.CompareOrdinal(text, position, IsNullOrEmptyName, 0, nameLength) != 0)
                {
                    Fail($"Expected 'IsNullOrEmpty' but found {Describe(position)}: only string.IsNullOrEmpty(member) is supported.", position);
                    return null;
                }

                position += nameLength;
                SkipWhitespace();
                if (Peek() != '(')
                {
                    Fail($"Expected '(' after string.IsNullOrEmpty but found {Describe(position)}.", position);
                    return null;
                }

                position++;
                string[] path = ParsePath();
                if (path == null)
                {
                    return null;
                }

                SkipWhitespace();
                if (Peek() != ')')
                {
                    Fail($"Expected ')' but found {Describe(position)}: string.IsNullOrEmpty takes one member path.", position);
                    return null;
                }

                position++;
                return new QuetzExpressionSyntax(QuetzExpressionKind.IsNullOrEmpty, start, path, null);
            }

            private string[] ParsePath()
            {
                List<string> path = new List<string>();
                while (true)
                {
                    SkipWhitespace();
                    int length = WordLength(position);
                    if (length == 0 || !IsIdentifierStart(text[position]))
                    {
                        Fail($"Expected a member name but found {Describe(position)}.", position);
                        return null;
                    }

                    string identifier = text.Substring(position, length);
                    if (Keywords.Contains(identifier))
                    {
                        Fail($"'{identifier}' is a C# keyword, not a member name.", position);
                        return null;
                    }

                    path.Add(identifier);
                    position += length;
                    int afterIdentifier = position;
                    SkipWhitespace();
                    if (Peek() != '.')
                    {
                        position = afterIdentifier;
                        return path.ToArray();
                    }

                    position++;
                }
            }

            private int WordLength(int start)
            {
                int end = start;
                while (end < text.Length && IsIdentifierPart(text[end]))
                {
                    end++;
                }

                return end - start;
            }

            private string Describe(int at)
            {
                if (at >= text.Length)
                {
                    return "the end of the expression";
                }

                int length = WordLength(at);
                return length > 0 ? $"'{text.Substring(at, length)}'" : $"'{text[at]}'";
            }

            private char Peek()
            {
                return position < text.Length ? text[position] : '\0';
            }

            private void SkipWhitespace()
            {
                while (position < text.Length && char.IsWhiteSpace(text[position]))
                {
                    position++;
                }
            }

            private void Fail(string message, int at)
            {
                error = message;
                errorPosition = at;
            }
        }
    }
}