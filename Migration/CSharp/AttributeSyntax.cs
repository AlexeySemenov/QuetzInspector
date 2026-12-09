using System.Collections.Generic;
using System.Text;

namespace PD.QuetzInspector.Migration.CSharp
{
    /// <summary>The syntactic kind of the declaration an attribute section applies to, after any explicit target.</summary>
    internal enum DeclarationKind : byte
    {
        Type,
        Method,
        Property,
        Field,
        Parameter,
        Event,
        Other
    }

    internal enum AttributeArgumentKind : byte
    {
        Positional,
        NamedParameter,
        NamedMember
    }

    /// <summary>One argument: positional, 'name:' for a constructor parameter, or 'Name =' for a field or property.</summary>
    internal sealed class AttributeArgument
    {
        public AttributeArgumentKind Kind { get; internal set; }

        /// <summary>The parameter or member name; null for a positional argument.</summary>
        public string Name { get; internal set; }

        /// <summary>-1 for a positional argument.</summary>
        public int NameToken { get; internal set; }

        public int FirstToken { get; internal set; }

        /// <summary>First token of the value.</summary>
        public int ValueStart { get; internal set; }

        /// <summary>Exclusive.</summary>
        public int ValueEnd { get; internal set; }

        /// <summary>The region of the argument's first token: an argument may sit inside an '#if' within the argument list.</summary>
        public int Region { get; internal set; }

        public int Start { get; internal set; }

        public int End { get; internal set; }

        public int Line { get; internal set; }

        public bool HasValue => ValueEnd > ValueStart;
    }

    /// <summary>One attribute inside a section, with its name as written and its arguments.</summary>
    internal sealed class AttributeApplication
    {
        private readonly List<AttributeArgument> arguments = new List<AttributeArgument>();

        public AttributeSection Section { get; internal set; }

        /// <summary>Position in the section.</summary>
        public int Index { get; internal set; }

        /// <summary>The name with whitespace and comments dropped, for example "Sirenix.OdinInspector.Button".</summary>
        public string Name { get; internal set; }

        /// <summary>The last identifier as written, for example "ButtonAttribute".</summary>
        public string LastIdentifier { get; internal set; }

        /// <summary>The last identifier without an "Attribute" suffix.</summary>
        public string ShortName { get; internal set; }

        /// <summary>The dotted qualifier without 'global::'; empty for an unqualified name.</summary>
        public string Qualifier { get; internal set; }

        public bool HasGlobalQualifier { get; internal set; }

        public int NameFirstToken { get; internal set; }

        /// <summary>Exclusive.</summary>
        public int NameEndToken { get; internal set; }

        public int NameStart { get; internal set; }

        public int NameEnd { get; internal set; }

        /// <summary>Token index of '(' or -1 without an argument list.</summary>
        public int ArgumentsOpen { get; internal set; }

        public int ArgumentsClose { get; internal set; }

        public IReadOnlyList<AttributeArgument> Arguments => arguments;

        /// <summary>Exclusive token index after the application.</summary>
        public int EndToken { get; internal set; }

        public int Start { get; internal set; }

        public int End { get; internal set; }

        public int Line { get; internal set; }

        public int Region { get; internal set; }

        public bool IsQualified => Qualifier.Length > 0;

        internal List<AttributeArgument> ArgumentList => arguments;
    }

    /// <summary>A '[' ... ']' attribute section and the declaration it applies to.</summary>
    internal sealed class AttributeSection
    {
        private readonly List<AttributeApplication> applications = new List<AttributeApplication>();

        public int OpenToken { get; internal set; }

        public int CloseToken { get; internal set; }

        public int Start { get; internal set; }

        public int End { get; internal set; }

        /// <summary>field, return, assembly and so on, or null.</summary>
        public string Target { get; internal set; }

        public IReadOnlyList<AttributeApplication> Applications => applications;

        public DeclarationKind Declaration { get; internal set; }

        /// <summary>class, struct, interface, enum, record, delegate or event when the declaration starts with one; otherwise null.</summary>
        public string DeclarationKeyword { get; internal set; }

        /// <summary>The first token after all sections of the declaration; sections of one declaration share it.</summary>
        public int DeclarationToken { get; internal set; }

        public int DeclarationNameToken { get; internal set; }

        public string DeclarationName { get; internal set; }

        public int Region { get; internal set; }

        public int Line { get; internal set; }

        /// <summary>The block the '[' lies in; for a member of a type, the type's block.</summary>
        public int Block { get; internal set; }

        internal List<AttributeApplication> ApplicationList => applications;
    }

    /// <summary>
    /// Reads attribute sections: a '[' after ';', '{', '}', ']', '(', ',' or '&lt;' (or at the start of the file) that holds names with
    /// optional argument lists and is followed by a declaration.
    /// </summary>
    internal static class AttributeReader
    {
        private static readonly HashSet<string> Modifiers = new HashSet<string>
        {
            "public", "private", "protected", "internal", "static", "readonly", "volatile", "virtual", "override", "abstract", "sealed", "extern",
            "unsafe", "new", "partial", "async", "ref", "out", "in", "params", "this", "fixed", "implicit", "explicit", "required"
        };

        public static IReadOnlyList<AttributeSection> Read(CSharpSource source)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            List<AttributeSection> sections = new List<AttributeSection>();
            for (int i = 0; i < tokens.Count; i++)
            {
                if (!source.IsPunctuation(tokens[i], '[') || !CanStartSection(source, i))
                {
                    continue;
                }

                AttributeSection section = ReadSection(source, i);
                if (section == null)
                {
                    continue;
                }

                sections.Add(section);
                i = section.CloseToken;
            }

            int runStart = 0;
            for (int s = 0; s < sections.Count; s++)
            {
                bool lastOfRun = s + 1 == sections.Count || sections[s + 1].OpenToken != sections[s].CloseToken + 1;
                if (!lastOfRun)
                {
                    continue;
                }

                ResolveDeclaration(source, sections, runStart, s);
                runStart = s + 1;
            }

            return sections;
        }

        private static bool CanStartSection(CSharpSource source, int open)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            if (open > 0)
            {
                CSharpToken previous = tokens[open - 1];
                if (previous.Kind != CSharpTokenKind.Punctuation || previous.Length != 1)
                {
                    return false;
                }

                byte p = source.Bytes[previous.Start];
                if (p != (byte)';' && p != (byte)'{' && p != (byte)'}' && p != (byte)']' && p != (byte)'(' && p != (byte)',' && p != (byte)'<')
                {
                    return false;
                }
            }

            return open + 1 < tokens.Count && tokens[open + 1].Kind == CSharpTokenKind.Identifier;
        }

        private static AttributeSection ReadSection(CSharpSource source, int open)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            int close = BlockHeaders.SkipBalanced(source, open, '[', ']') - 1;
            if (close >= tokens.Count || !source.IsPunctuation(close, ']'))
            {
                return null;
            }

            int after = close + 1;
            if (after < tokens.Count)
            {
                CSharpToken next = tokens[after];
                bool declarationFollows = next.Kind == CSharpTokenKind.Identifier || source.IsPunctuation(next, '[') || source.IsPunctuation(next, '(') ||
                                          source.IsPunctuation(next, '~');
                if (!declarationFollows)
                {
                    return null;
                }
            }

            AttributeSection section = new AttributeSection
            {
                OpenToken = open,
                CloseToken = close,
                Start = tokens[open].Start,
                End = tokens[close].End,
                Region = tokens[open].Region,
                Line = tokens[open].Line,
                Block = tokens[open].Block,
                DeclarationNameToken = -1
            };

            int i = open + 1;
            if (i + 1 < close && tokens[i].Kind == CSharpTokenKind.Identifier && source.IsPunctuation(i + 1, ':'))
            {
                section.Target = source.IdentifierName(tokens[i]);
                i += 2;
            }

            while (i < close)
            {
                AttributeApplication application = ReadApplication(source, section, i, close);
                if (application == null)
                {
                    return null;
                }

                section.ApplicationList.Add(application);
                i = application.EndToken;
                if (i < close && source.IsPunctuation(i, ','))
                {
                    i++;
                }
                else if (i < close)
                {
                    return null;
                }
            }

            return section.Applications.Count > 0 ? section : null;
        }

        private static AttributeApplication ReadApplication(CSharpSource source, AttributeSection section, int first, int close)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            bool globalQualifier = source.IsIdentifier(first, "global") && source.IsPunctuation(first + 1, "::");
            int nameFirst = globalQualifier ? first + 2 : first;
            StringBuilder qualifier = new StringBuilder();
            int i = nameFirst;
            int last = -1;
            while (i < close && tokens[i].Kind == CSharpTokenKind.Identifier)
            {
                if (last >= 0)
                {
                    qualifier.Append(qualifier.Length > 0 ? "." : string.Empty).Append(source.IdentifierName(tokens[last]));
                }

                last = i;
                i++;
                if (i < close && (source.IsPunctuation(i, '.') || source.IsPunctuation(i, "::")) && i + 1 < close && tokens[i + 1].Kind == CSharpTokenKind.Identifier)
                {
                    i++;
                    continue;
                }

                break;
            }

            if (last < 0)
            {
                return null;
            }

            string lastIdentifier = source.IdentifierName(tokens[last]);
            AttributeApplication application = new AttributeApplication
            {
                Section = section,
                Index = section.Applications.Count,
                Qualifier = qualifier.ToString(),
                HasGlobalQualifier = globalQualifier,
                LastIdentifier = lastIdentifier,
                ShortName = lastIdentifier.Length > "Attribute".Length && lastIdentifier.EndsWith("Attribute", System.StringComparison.Ordinal)
                    ? lastIdentifier.Substring(0, lastIdentifier.Length - "Attribute".Length)
                    : lastIdentifier,
                NameFirstToken = first,
                NameEndToken = last + 1,
                NameStart = tokens[first].Start,
                NameEnd = tokens[last].End,
                ArgumentsOpen = -1,
                ArgumentsClose = -1,
                Start = tokens[first].Start,
                Line = tokens[first].Line,
                Region = tokens[first].Region
            };
            application.Name = (application.Qualifier.Length > 0 ? application.Qualifier + "." : string.Empty) + lastIdentifier;

            int end = last + 1;
            if (end < close && source.IsPunctuation(end, '('))
            {
                int argumentsClose = BlockHeaders.SkipBalanced(source, end, '(', ')') - 1;
                if (argumentsClose >= close || !source.IsPunctuation(argumentsClose, ')'))
                {
                    return null;
                }

                application.ArgumentsOpen = end;
                application.ArgumentsClose = argumentsClose;
                ReadArguments(source, application, end + 1, argumentsClose);
                end = argumentsClose + 1;
            }

            application.EndToken = end;
            application.End = tokens[end - 1].End;
            return application;
        }

        private static void ReadArguments(CSharpSource source, AttributeApplication application, int first, int close)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            int start = first;
            int depth = 0;
            for (int i = first; i <= close; i++)
            {
                bool split = i == close;
                if (!split)
                {
                    CSharpToken token = tokens[i];
                    if (source.IsPunctuation(token, '(') || source.IsPunctuation(token, '[') || source.IsPunctuation(token, '{'))
                    {
                        depth++;
                    }
                    else if (source.IsPunctuation(token, ')') || source.IsPunctuation(token, ']') || source.IsPunctuation(token, '}'))
                    {
                        depth--;
                    }
                    else if (depth == 0 && source.IsPunctuation(token, ','))
                    {
                        split = true;
                    }
                    else if (depth == 0 && i > start && source.AreExclusiveRegions(tokens[i - 1].Region, token.Region))
                    {
                        AddArgument(source, application, start, i);
                        start = i;
                    }
                }

                if (!split)
                {
                    continue;
                }

                if (i > start)
                {
                    AddArgument(source, application, start, i);
                }

                start = i + 1;
            }
        }

        private static void AddArgument(CSharpSource source, AttributeApplication application, int first, int end)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            AttributeArgument argument = new AttributeArgument
            {
                Kind = AttributeArgumentKind.Positional,
                NameToken = -1,
                FirstToken = first,
                ValueStart = first,
                ValueEnd = end,
                Region = tokens[first].Region,
                Start = tokens[first].Start,
                End = tokens[end - 1].End,
                Line = tokens[first].Line
            };
            if (first + 1 < end && tokens[first].Kind == CSharpTokenKind.Identifier)
            {
                if (source.IsPunctuation(first + 1, ':'))
                {
                    argument.Kind = AttributeArgumentKind.NamedParameter;
                }
                else if (source.IsPunctuation(first + 1, '=') && !source.IsPunctuation(first + 2, '='))
                {
                    argument.Kind = AttributeArgumentKind.NamedMember;
                }

                if (argument.Kind != AttributeArgumentKind.Positional)
                {
                    argument.Name = source.IdentifierName(tokens[first]);
                    argument.NameToken = first;
                    argument.ValueStart = first + 2;
                }
            }

            application.ArgumentList.Add(argument);
        }

        private static void ResolveDeclaration(CSharpSource source, List<AttributeSection> sections, int first, int last)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            int declaration = sections[last].CloseToken + 1;
            DeclarationKind kind;
            string keyword = null;
            int nameToken = -1;
            int openOfRun = sections[first].OpenToken;
            if (IsInsideOpen(source, openOfRun, '(', ')'))
            {
                kind = DeclarationKind.Parameter;
                nameToken = LastIdentifierBefore(source, declaration, false);
            }
            else if (IsInsideOpen(source, openOfRun, '<', '>'))
            {
                kind = DeclarationKind.Other;
                nameToken = declaration < tokens.Count && tokens[declaration].Kind == CSharpTokenKind.Identifier ? declaration : -1;
            }
            else
            {
                kind = ClassifyMember(source, declaration, out keyword, out nameToken);
            }

            for (int s = first; s <= last; s++)
            {
                AttributeSection section = sections[s];
                section.DeclarationToken = declaration;
                section.DeclarationKeyword = keyword;
                section.DeclarationNameToken = nameToken;
                section.DeclarationName = nameToken >= 0 ? source.IdentifierName(tokens[nameToken]) : null;
                section.Declaration = KindForTarget(section.Target, kind);
            }
        }

        private static DeclarationKind KindForTarget(string target, DeclarationKind syntactic)
        {
            switch (target)
            {
                case null:
                    return syntactic;
                case "field":
                    return DeclarationKind.Field;
                case "property":
                    return DeclarationKind.Property;
                case "method":
                    return DeclarationKind.Method;
                case "param":
                    return DeclarationKind.Parameter;
                case "event":
                    return DeclarationKind.Event;
                case "type":
                    return DeclarationKind.Type;
                default:
                    return DeclarationKind.Other;
            }
        }

        // True when an unclosed open bracket precedes the index within the current statement.
        private static bool IsInsideOpen(CSharpSource source, int index, char open, char close)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            int depth = 0;
            for (int i = index - 1; i >= 0; i--)
            {
                CSharpToken token = tokens[i];
                if (source.IsPunctuation(token, ';') || source.IsPunctuation(token, '{') || source.IsPunctuation(token, '}'))
                {
                    return false;
                }

                if (source.IsPunctuation(token, close))
                {
                    depth++;
                }
                else if (source.IsPunctuation(token, open))
                {
                    if (depth == 0)
                    {
                        return true;
                    }

                    depth--;
                }
                else if (open == '<' && (source.IsPunctuation(token, '(') || source.IsPunctuation(token, '=')))
                {
                    return false;
                }
            }

            return false;
        }

        private static DeclarationKind ClassifyMember(CSharpSource source, int declaration, out string keyword, out int nameToken)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            keyword = null;
            nameToken = -1;
            int i = declaration;
            while (i < tokens.Count && tokens[i].Kind == CSharpTokenKind.Identifier && Modifiers.Contains(source.TextOf(tokens[i])))
            {
                i++;
            }

            if (i >= tokens.Count)
            {
                return DeclarationKind.Other;
            }

            CSharpToken token = tokens[i];
            if (token.Kind == CSharpTokenKind.Identifier)
            {
                string text = source.TextOf(token);
                switch (text)
                {
                    case "class":
                    case "struct":
                    case "interface":
                    case "enum":
                        keyword = text;
                        nameToken = i + 1 < tokens.Count && tokens[i + 1].Kind == CSharpTokenKind.Identifier ? i + 1 : -1;
                        return DeclarationKind.Type;
                    case "record":
                        if (i + 1 < tokens.Count && tokens[i + 1].Kind == CSharpTokenKind.Identifier)
                        {
                            keyword = text;
                            int name = source.IsIdentifier(i + 1, "struct") || source.IsIdentifier(i + 1, "class") ? i + 2 : i + 1;
                            nameToken = name < tokens.Count && tokens[name].Kind == CSharpTokenKind.Identifier ? name : -1;
                            return DeclarationKind.Type;
                        }

                        break;
                    case "delegate":
                        keyword = text;
                        nameToken = LastIdentifierBefore(source, i, true);
                        return DeclarationKind.Other;
                    case "event":
                        keyword = text;
                        nameToken = LastIdentifierBefore(source, i, true);
                        return DeclarationKind.Event;
                    case "const":
                        nameToken = LastIdentifierBefore(source, i, true);
                        return DeclarationKind.Field;
                    case "get":
                    case "set":
                    case "init":
                    case "add":
                    case "remove":
                        if (source.IsPunctuation(i + 1, ';') || source.IsPunctuation(i + 1, '{') || source.IsPunctuation(i + 1, "=>"))
                        {
                            return DeclarationKind.Method;
                        }

                        break;
                }
            }

            bool typeSeen = false;
            int lastIdentifier = -1;
            int angle = 0;
            while (i < tokens.Count)
            {
                token = tokens[i];
                if (token.Kind == CSharpTokenKind.Identifier)
                {
                    if (angle == 0)
                    {
                        lastIdentifier = i;
                    }

                    typeSeen = true;
                    i++;
                    continue;
                }

                if (source.IsPunctuation(token, '<'))
                {
                    angle++;
                }
                else if (source.IsPunctuation(token, '>'))
                {
                    angle--;
                }
                else if (angle == 0 && source.IsPunctuation(token, '('))
                {
                    if (!typeSeen)
                    {
                        i = BlockHeaders.SkipBalanced(source, i, '(', ')');
                        typeSeen = true;
                        continue;
                    }

                    nameToken = lastIdentifier;
                    return DeclarationKind.Method;
                }
                else if (angle == 0 && source.IsPunctuation(token, '['))
                {
                    i = BlockHeaders.SkipBalanced(source, i, '[', ']');
                    continue;
                }
                else if (angle == 0 && (source.IsPunctuation(token, '{') || source.IsPunctuation(i, "=>")))
                {
                    nameToken = lastIdentifier;
                    return DeclarationKind.Property;
                }
                else if (angle == 0 && (source.IsPunctuation(token, ';') || source.IsPunctuation(token, '=') || source.IsPunctuation(token, ',') ||
                                        source.IsPunctuation(token, '}')))
                {
                    nameToken = lastIdentifier;
                    return DeclarationKind.Field;
                }

                i++;
            }

            return DeclarationKind.Other;
        }

        // The last identifier at bracket depth 0 before the first ';', '=', '(', '{', '=>', ',' or ')' at that depth.
        private static int LastIdentifierBefore(CSharpSource source, int from, bool stopAtParenthesis)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            int last = -1;
            int depth = 0;
            for (int i = from; i < tokens.Count; i++)
            {
                CSharpToken token = tokens[i];
                if (token.Kind == CSharpTokenKind.Identifier)
                {
                    if (depth == 0)
                    {
                        last = i;
                    }

                    continue;
                }

                if (source.IsPunctuation(token, '<') || source.IsPunctuation(token, '['))
                {
                    depth++;
                    continue;
                }

                if (source.IsPunctuation(token, '>') || source.IsPunctuation(token, ']'))
                {
                    depth--;
                    continue;
                }

                if (depth == 0 && (source.IsPunctuation(token, ';') || source.IsPunctuation(token, '=') || source.IsPunctuation(token, '{') ||
                                   source.IsPunctuation(i, "=>") || source.IsPunctuation(token, ',') || source.IsPunctuation(token, ')') ||
                                   (stopAtParenthesis && source.IsPunctuation(token, '('))))
                {
                    break;
                }

                if (!stopAtParenthesis && source.IsPunctuation(token, '('))
                {
                    i = BlockHeaders.SkipBalanced(source, i, '(', ')') - 1;
                }
            }

            return last;
        }
    }
}