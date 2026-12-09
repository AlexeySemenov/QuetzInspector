using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PD.QuetzInspector.Migration.CSharp
{
    internal enum ConstantKind : byte
    {
        Unknown,
        String,
        Bool,
        Null,
        Char,
        SByte,
        Byte,
        Short,
        UShort,
        Int,
        UInt,
        Long,
        ULong,
        Float,
        Double,
        Decimal,
        Enum,
        Type
    }

    /// <summary>A token reduced to its kind and text, so a constant expression can be kept after its source is gone.</summary>
    internal readonly struct ExpressionToken
    {
        public readonly CSharpTokenKind Kind;
        public readonly string Text;

        public ExpressionToken(CSharpTokenKind kind, string text)
        {
            Kind = kind;
            Text = text;
        }

        public bool Is(string text)
        {
            return Text == text && (Kind == CSharpTokenKind.Punctuation || Kind == CSharpTokenKind.Identifier);
        }
    }

    /// <summary>The inferred type, and the value when known, of an attribute argument.</summary>
    internal sealed class ConstantValue
    {
        public static readonly ConstantValue Unknown = new ConstantValue(ConstantKind.Unknown, null);

        public ConstantValue(ConstantKind kind, string enumType)
        {
            Kind = kind;
            EnumType = enumType;
        }

        public ConstantKind Kind { get; }

        /// <summary>The simple name of the enum type for ConstantKind.Enum.</summary>
        public string EnumType { get; }

        public bool HasValue { get; private set; }

        public string StringValue { get; private set; }

        /// <summary>The value of an integral constant or a char.</summary>
        public decimal IntegerValue { get; private set; }

        public double FloatingValue { get; private set; }

        public bool BoolValue { get; private set; }

        /// <summary>The enum member name of 'E.Member'.</summary>
        public string EnumMember { get; private set; }

        public bool IsNameof { get; private set; }

        /// <summary>A literal token, optionally with a unary minus.</summary>
        public bool IsLiteral { get; private set; }

        public bool IsIntegral => Kind >= ConstantKind.SByte && Kind <= ConstantKind.ULong;

        public bool IsNumeric => IsIntegral || Kind == ConstantKind.Char || Kind == ConstantKind.Float || Kind == ConstantKind.Double || Kind == ConstantKind.Decimal;

        /// <summary>An integral constant zero, which converts to any enum type.</summary>
        public bool IsZero => HasValue && IsIntegral && IntegerValue == 0m;

        public string Describe()
        {
            switch (Kind)
            {
                case ConstantKind.Enum:
                    return EnumMember != null ? EnumType + "." + EnumMember : EnumType;
                case ConstantKind.String:
                    return HasValue ? "string \"" + StringValue + "\"" : "string";
                case ConstantKind.Unknown:
                    return "an expression of unknown type";
                default:
                    return KindName(Kind);
            }
        }

        public static string KindName(ConstantKind kind)
        {
            switch (kind)
            {
                case ConstantKind.String:
                    return "string";
                case ConstantKind.Bool:
                    return "bool";
                case ConstantKind.Null:
                    return "null";
                case ConstantKind.Char:
                    return "char";
                case ConstantKind.SByte:
                    return "sbyte";
                case ConstantKind.Byte:
                    return "byte";
                case ConstantKind.Short:
                    return "short";
                case ConstantKind.UShort:
                    return "ushort";
                case ConstantKind.Int:
                    return "int";
                case ConstantKind.UInt:
                    return "uint";
                case ConstantKind.Long:
                    return "long";
                case ConstantKind.ULong:
                    return "ulong";
                case ConstantKind.Float:
                    return "float";
                case ConstantKind.Double:
                    return "double";
                case ConstantKind.Decimal:
                    return "decimal";
                case ConstantKind.Enum:
                    return "enum";
                case ConstantKind.Type:
                    return "System.Type";
                default:
                    return "unknown";
            }
        }

        internal static ConstantValue OfString(string value, bool isNameof, bool isLiteral)
        {
            return new ConstantValue(ConstantKind.String, null) { HasValue = value != null, StringValue = value, IsNameof = isNameof, IsLiteral = isLiteral };
        }

        internal static ConstantValue OfBool(bool? value, bool isLiteral)
        {
            return new ConstantValue(ConstantKind.Bool, null) { HasValue = value.HasValue, BoolValue = value ?? false, IsLiteral = isLiteral };
        }

        internal static ConstantValue OfInteger(ConstantKind kind, decimal? value, bool isLiteral)
        {
            return new ConstantValue(kind, null) { HasValue = value.HasValue, IntegerValue = value ?? 0m, FloatingValue = (double)(value ?? 0m), IsLiteral = isLiteral };
        }

        internal static ConstantValue OfFloating(ConstantKind kind, double? value, bool isLiteral)
        {
            return new ConstantValue(kind, null) { HasValue = value.HasValue, FloatingValue = value ?? 0d, IsLiteral = isLiteral };
        }

        internal static ConstantValue OfEnum(string enumType, string member)
        {
            return new ConstantValue(ConstantKind.Enum, enumType) { EnumMember = member };
        }

        internal static ConstantValue OfKind(ConstantKind kind)
        {
            return kind == ConstantKind.Unknown ? Unknown : new ConstantValue(kind, null);
        }
    }

    /// <summary>
    /// Infers the type of an attribute argument from its tokens: literals, unary and binary operators on constants, casts,
    /// typeof, nameof, primitive constants, package and project enum members, and project consts. Anything else is Unknown.
    /// </summary>
    internal static class ConstantInference
    {
        private static readonly HashSet<string> PackageEnums = new HashSet<string>(StringComparer.Ordinal)
        {
            "InfoMessageType",
            "ButtonSizes",
            "ObjectFieldAlignment",
            "InlineEditorModes",
            "InlineEditorObjectFieldModes",
            "TitleAlignments",
            "SdfIconType"
        };

        private const int MaxConstDepth = 8;

        private static readonly string[] TwoCharacterOperators = { "||", "&&", "==", "!=", "<=", ">=", "<<", ">>", "??", "?." };

        private static readonly HashSet<string> FloatConstantsOfMathf = new HashSet<string>(StringComparer.Ordinal)
        {
            "PI", "Infinity", "NegativeInfinity", "Deg2Rad", "Rad2Deg"
        };

        /// <summary>The enums of the runtime package that attribute arguments use.</summary>
        public static IReadOnlyCollection<string> PackageEnumNames => PackageEnums;

        public static bool IsPackageEnum(string name)
        {
            return name != null && PackageEnums.Contains(name);
        }

        public static ConstantValue Infer(CSharpSource source, AttributeArgument argument, ProjectDeclarations declarations, string containingType)
        {
            return Infer(source, argument.ValueStart, argument.ValueEnd, declarations, containingType);
        }

        public static ConstantValue Infer(CSharpSource source, int firstToken, int endToken, ProjectDeclarations declarations, string containingType)
        {
            return Infer(ToExpressionTokens(source, firstToken, endToken), declarations, containingType);
        }

        public static ConstantValue Infer(IReadOnlyList<ExpressionToken> tokens, ProjectDeclarations declarations, string containingType)
        {
            return Evaluate(tokens, declarations, containingType, 0);
        }

        /// <summary>The tokens of a range of CSharpSource.Tokens, with adjacent operator characters such as '|' '|' merged.</summary>
        public static IReadOnlyList<ExpressionToken> ToExpressionTokens(CSharpSource source, int firstToken, int endToken)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            List<ExpressionToken> result = new List<ExpressionToken>(Math.Max(0, endToken - firstToken));
            for (int i = firstToken; i < endToken && i < tokens.Count; i++)
            {
                CSharpToken token = tokens[i];
                string text = source.TextOf(token);
                if (token.Kind == CSharpTokenKind.Punctuation && token.Length == 1 && i + 1 < endToken)
                {
                    CSharpToken next = tokens[i + 1];
                    if (next.Kind == CSharpTokenKind.Punctuation && next.Length == 1 && next.Start == token.End)
                    {
                        string pair = text + source.TextOf(next);
                        if (Array.IndexOf(TwoCharacterOperators, pair) >= 0)
                        {
                            result.Add(new ExpressionToken(CSharpTokenKind.Punctuation, pair));
                            i++;
                            continue;
                        }
                    }
                }

                result.Add(new ExpressionToken(token.Kind, text));
            }

            return result;
        }

        /// <summary>The kind of a predefined type name: a keyword, a System type name, optionally "System."-qualified.</summary>
        public static ConstantKind KindOfTypeName(string typeName)
        {
            if (string.IsNullOrEmpty(typeName))
            {
                return ConstantKind.Unknown;
            }

            string name = typeName.StartsWith("global::", StringComparison.Ordinal) ? typeName.Substring(8) : typeName;
            if (name.StartsWith("System.", StringComparison.Ordinal))
            {
                name = name.Substring(7);
            }

            switch (name)
            {
                case "string":
                case "String":
                    return ConstantKind.String;
                case "bool":
                case "Boolean":
                    return ConstantKind.Bool;
                case "char":
                case "Char":
                    return ConstantKind.Char;
                case "sbyte":
                case "SByte":
                    return ConstantKind.SByte;
                case "byte":
                case "Byte":
                    return ConstantKind.Byte;
                case "short":
                case "Int16":
                    return ConstantKind.Short;
                case "ushort":
                case "UInt16":
                    return ConstantKind.UShort;
                case "int":
                case "Int32":
                    return ConstantKind.Int;
                case "uint":
                case "UInt32":
                    return ConstantKind.UInt;
                case "long":
                case "Int64":
                    return ConstantKind.Long;
                case "ulong":
                case "UInt64":
                    return ConstantKind.ULong;
                case "float":
                case "Single":
                    return ConstantKind.Float;
                case "double":
                case "Double":
                    return ConstantKind.Double;
                case "decimal":
                case "Decimal":
                    return ConstantKind.Decimal;
                case "Type":
                    return ConstantKind.Type;
                default:
                    return ConstantKind.Unknown;
            }
        }

        /// <summary>The value of a regular or verbatim string literal token, or null when it is not one.</summary>
        public static string DecodeStringLiteral(string literal)
        {
            if (string.IsNullOrEmpty(literal))
            {
                return null;
            }

            if (literal.Length >= 3 && literal[0] == '@' && literal[1] == '"' && literal[literal.Length - 1] == '"')
            {
                return literal.Substring(2, literal.Length - 3).Replace("\"\"", "\"");
            }

            if (literal.Length < 2 || literal[0] != '"' || literal[literal.Length - 1] != '"')
            {
                return null;
            }

            StringBuilder value = new StringBuilder(literal.Length);
            for (int i = 1; i < literal.Length - 1; i++)
            {
                char c = literal[i];
                if (c != '\\' || i + 1 >= literal.Length - 1)
                {
                    value.Append(c);
                    continue;
                }

                char e = literal[++i];
                switch (e)
                {
                    case 'n':
                        value.Append('\n');
                        break;
                    case 't':
                        value.Append('\t');
                        break;
                    case 'r':
                        value.Append('\r');
                        break;
                    case '0':
                        value.Append('\0');
                        break;
                    case 'a':
                        value.Append('\a');
                        break;
                    case 'b':
                        value.Append('\b');
                        break;
                    case 'f':
                        value.Append('\f');
                        break;
                    case 'v':
                        value.Append('\v');
                        break;
                    case 'u':
                    case 'U':
                    case 'x':
                        int digits = e == 'u' ? 4 : e == 'U' ? 8 : 0;
                        int start = i + 1;
                        int end = start;
                        while (end < literal.Length - 1 && (digits == 0 ? end - start < 4 : end - start < digits) && Uri.IsHexDigit(literal[end]))
                        {
                            end++;
                        }

                        if (end > start && int.TryParse(literal.Substring(start, end - start), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code) &&
                            code <= 0x10FFFF)
                        {
                            value.Append(char.ConvertFromUtf32(code >= 0xD800 && code <= 0xDFFF ? 0xFFFD : code));
                            i = end - 1;
                        }

                        break;
                    default:
                        value.Append(e);
                        break;
                }
            }

            return value.ToString();
        }

        internal static ConstantValue Evaluate(IReadOnlyList<ExpressionToken> tokens, ProjectDeclarations declarations, string containingType, int depth)
        {
            if (tokens == null || tokens.Count == 0)
            {
                return ConstantValue.Unknown;
            }

            Parser parser = new Parser(tokens, declarations, containingType, depth);
            ConstantValue value = parser.ParseExpression(0);
            return parser.AtEnd ? value : ConstantValue.Unknown;
        }

        internal static ConstantValue EvaluateConst(DeclaredConst declared, ProjectDeclarations declarations, int depth)
        {
            ConstantKind kind = KindOfTypeName(declared.TypeText);
            string enumType = null;
            if (kind == ConstantKind.Unknown || kind == ConstantKind.Type)
            {
                string simple = LastSegment(declared.TypeText);
                if (PackageEnums.Contains(simple) || (declarations != null && declarations.IsEnum(simple)))
                {
                    enumType = simple;
                    kind = ConstantKind.Enum;
                }
                else
                {
                    return ConstantValue.Unknown;
                }
            }

            ConstantValue initializer = depth < MaxConstDepth ? Evaluate(declared.Initializer, declarations, declared.DeclaringType, depth + 1) : ConstantValue.Unknown;
            return Convert(initializer, kind, enumType);
        }

        // An implicit or explicit constant conversion of a known value to a declared kind, keeping the value when it carries over.
        private static ConstantValue Convert(ConstantValue value, ConstantKind kind, string enumType)
        {
            if (kind == ConstantKind.Enum)
            {
                return value.Kind == ConstantKind.Enum ? ConstantValue.OfEnum(enumType, value.EnumMember) : ConstantValue.OfEnum(enumType, null);
            }

            if (kind == ConstantKind.String)
            {
                return value.Kind == ConstantKind.String ? ConstantValue.OfString(value.StringValue, value.IsNameof, false) : ConstantValue.OfString(null, false, false);
            }

            if (kind == ConstantKind.Bool)
            {
                return ConstantValue.OfBool(value.Kind == ConstantKind.Bool && value.HasValue ? value.BoolValue : (bool?)null, false);
            }

            if (IsIntegralKind(kind) || kind == ConstantKind.Char)
            {
                decimal? integer = value.HasValue && (value.IsIntegral || value.Kind == ConstantKind.Char) ? value.IntegerValue : (decimal?)null;
                if (value.HasValue && (value.Kind == ConstantKind.Float || value.Kind == ConstantKind.Double || value.Kind == ConstantKind.Decimal) &&
                    !double.IsNaN(value.FloatingValue) && !double.IsInfinity(value.FloatingValue) && Math.Abs(value.FloatingValue) < 1e28)
                {
                    integer = Math.Truncate((decimal)value.FloatingValue);
                }

                return ConstantValue.OfInteger(kind, integer, false);
            }

            if (kind == ConstantKind.Float || kind == ConstantKind.Double || kind == ConstantKind.Decimal)
            {
                double? floating = value.HasValue && value.IsNumeric ? value.FloatingValue : (double?)null;
                return ConstantValue.OfFloating(kind, floating, false);
            }

            return ConstantValue.OfKind(kind);
        }

        private static bool IsIntegralKind(ConstantKind kind)
        {
            return kind >= ConstantKind.SByte && kind <= ConstantKind.ULong;
        }

        private static string LastSegment(string dotted)
        {
            if (string.IsNullOrEmpty(dotted))
            {
                return string.Empty;
            }

            int generic = dotted.IndexOf('<');
            string name = generic >= 0 ? dotted.Substring(0, generic) : dotted;
            int dot = Math.Max(name.LastIndexOf('.'), name.LastIndexOf(':'));
            return dot >= 0 ? name.Substring(dot + 1) : name;
        }

        private static int Precedence(string op)
        {
            switch (op)
            {
                case "||":
                    return 1;
                case "&&":
                    return 2;
                case "|":
                    return 3;
                case "^":
                    return 4;
                case "&":
                    return 5;
                case "==":
                case "!=":
                    return 6;
                case "<":
                case ">":
                case "<=":
                case ">=":
                    return 7;
                case "<<":
                case ">>":
                    return 8;
                case "+":
                case "-":
                    return 9;
                case "*":
                case "/":
                case "%":
                    return 10;
                default:
                    return 0;
            }
        }

        private static ConstantKind Promote(ConstantKind a, ConstantKind b)
        {
            a = a == ConstantKind.Char ? ConstantKind.Int : a;
            b = b == ConstantKind.Char ? ConstantKind.Int : b;
            if (a == ConstantKind.Decimal || b == ConstantKind.Decimal)
            {
                bool otherFloating = a == ConstantKind.Float || a == ConstantKind.Double || b == ConstantKind.Float || b == ConstantKind.Double;
                return otherFloating ? ConstantKind.Unknown : ConstantKind.Decimal;
            }

            if (a == ConstantKind.Double || b == ConstantKind.Double)
            {
                return ConstantKind.Double;
            }

            if (a == ConstantKind.Float || b == ConstantKind.Float)
            {
                return ConstantKind.Float;
            }

            if (a == ConstantKind.ULong || b == ConstantKind.ULong)
            {
                return ConstantKind.ULong;
            }

            if (a == ConstantKind.Long || b == ConstantKind.Long)
            {
                return ConstantKind.Long;
            }

            if (a == ConstantKind.UInt || b == ConstantKind.UInt)
            {
                ConstantKind other = a == ConstantKind.UInt ? b : a;
                return other == ConstantKind.SByte || other == ConstantKind.Short || other == ConstantKind.Int ? ConstantKind.Long : ConstantKind.UInt;
            }

            return ConstantKind.Int;
        }

        private static ConstantValue ParseNumber(string text)
        {
            string digits = text.Replace("_", string.Empty);
            string lower = digits.ToLowerInvariant();
            bool hex = lower.StartsWith("0x", StringComparison.Ordinal);
            bool binary = lower.StartsWith("0b", StringComparison.Ordinal);
            int suffixStart = lower.Length;
            while (suffixStart > (hex || binary ? 2 : 0))
            {
                char c = lower[suffixStart - 1];
                bool suffix = c == 'u' || c == 'l' || (!hex && (c == 'f' || c == 'd' || c == 'm'));
                if (!suffix)
                {
                    break;
                }

                suffixStart--;
            }

            string suffixText = lower.Substring(suffixStart);
            string body = lower.Substring(0, suffixStart);
            bool floating = !hex && !binary && (body.Contains(".") || body.Contains("e") || suffixText == "f" || suffixText == "d" || suffixText == "m");
            if (floating)
            {
                ConstantKind kind = suffixText == "f" ? ConstantKind.Float : suffixText == "m" ? ConstantKind.Decimal : ConstantKind.Double;
                double? value = double.TryParse(body, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) ? parsed : (double?)null;
                return ConstantValue.OfFloating(kind, value, true);
            }

            ulong integer;
            bool ok;
            if (hex)
            {
                ok = ulong.TryParse(body.Substring(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out integer);
            }
            else if (binary)
            {
                integer = 0;
                ok = body.Length > 2 && body.Length <= 66;
                for (int i = 2; ok && i < body.Length; i++)
                {
                    integer = (integer << 1) | (body[i] == '1' ? 1UL : 0UL);
                }
            }
            else
            {
                ok = ulong.TryParse(body, NumberStyles.None, CultureInfo.InvariantCulture, out integer);
            }

            if (!ok)
            {
                return ConstantValue.Unknown;
            }

            bool unsigned = suffixText.Contains("u");
            bool isLong = suffixText.Contains("l");
            ConstantKind integral;
            if (unsigned && isLong)
            {
                integral = ConstantKind.ULong;
            }
            else if (unsigned)
            {
                integral = integer <= uint.MaxValue ? ConstantKind.UInt : ConstantKind.ULong;
            }
            else if (isLong)
            {
                integral = integer <= long.MaxValue ? ConstantKind.Long : ConstantKind.ULong;
            }
            else if (integer <= int.MaxValue)
            {
                integral = ConstantKind.Int;
            }
            else if (integer <= uint.MaxValue)
            {
                integral = ConstantKind.UInt;
            }
            else
            {
                integral = integer <= long.MaxValue ? ConstantKind.Long : ConstantKind.ULong;
            }

            return ConstantValue.OfInteger(integral, integer, true);
        }

        private sealed class Parser
        {
            private readonly IReadOnlyList<ExpressionToken> tokens;
            private readonly ProjectDeclarations declarations;
            private readonly string containingType;
            private readonly int depth;
            private int position;

            public Parser(IReadOnlyList<ExpressionToken> tokens, ProjectDeclarations declarations, string containingType, int depth)
            {
                this.tokens = tokens;
                this.declarations = declarations;
                this.containingType = containingType;
                this.depth = depth;
            }

            public bool AtEnd => position >= tokens.Count;

            public ConstantValue ParseExpression(int minimumPrecedence)
            {
                ConstantValue left = ParseUnary();
                while (!AtEnd)
                {
                    ExpressionToken token = tokens[position];
                    if (token.Kind != CSharpTokenKind.Punctuation)
                    {
                        break;
                    }

                    if (token.Text == "?" || token.Text == "??")
                    {
                        position = tokens.Count;
                        return ConstantValue.Unknown;
                    }

                    int precedence = Precedence(token.Text);
                    if (precedence == 0 || precedence <= minimumPrecedence)
                    {
                        break;
                    }

                    position++;
                    ConstantValue right = ParseExpression(precedence);
                    left = Combine(token.Text, left, right);
                }

                return left;
            }

            private ConstantValue ParseUnary()
            {
                if (AtEnd)
                {
                    return ConstantValue.Unknown;
                }

                ExpressionToken token = tokens[position];
                if (token.Kind == CSharpTokenKind.Punctuation)
                {
                    switch (token.Text)
                    {
                        case "-":
                            position++;
                            return Negate(ParseUnary());
                        case "+":
                            position++;
                            return UnaryPlus(ParseUnary());
                        case "!":
                            position++;
                            ConstantValue operand = ParseUnary();
                            return operand.Kind == ConstantKind.Bool ? ConstantValue.OfBool(operand.HasValue ? !operand.BoolValue : (bool?)null, false) : ConstantValue.Unknown;
                        case "~":
                            position++;
                            return Complement(ParseUnary());
                        case "(":
                            return ParseParenthesisOrCast();
                    }
                }

                return ParsePrimary();
            }

            private ConstantValue ParseParenthesisOrCast()
            {
                int close = FindClose(position);
                if (close < 0)
                {
                    position = tokens.Count;
                    return ConstantValue.Unknown;
                }

                string typeName = ReadTypeName(position + 1, close);
                if (typeName != null && close + 1 < tokens.Count && StartsOperand(tokens[close + 1], KindOfTypeName(typeName) != ConstantKind.Unknown))
                {
                    position = close + 1;
                    ConstantValue operand = ParseUnary();
                    return Cast(typeName, operand);
                }

                position++;
                ConstantValue inner = ParseExpression(0);
                if (AtEnd || !tokens[position].Is(")"))
                {
                    position = tokens.Count;
                    return ConstantValue.Unknown;
                }

                position++;
                return inner;
            }

            private ConstantValue ParsePrimary()
            {
                ExpressionToken token = tokens[position];
                switch (token.Kind)
                {
                    case CSharpTokenKind.Number:
                        position++;
                        return ParseNumber(token.Text);
                    case CSharpTokenKind.String:
                    case CSharpTokenKind.VerbatimString:
                        position++;
                        return ConstantValue.OfString(DecodeStringLiteral(token.Text), false, true);
                    case CSharpTokenKind.InterpolatedString:
                        position++;
                        return ConstantValue.OfString(null, false, false);
                    case CSharpTokenKind.Char:
                        position++;
                        string decoded = DecodeStringLiteral("\"" + token.Text.Substring(1, Math.Max(0, token.Text.Length - 2)) + "\"");
                        return ConstantValue.OfInteger(ConstantKind.Char, decoded != null && decoded.Length == 1 ? decoded[0] : (decimal?)null, true);
                    case CSharpTokenKind.Identifier:
                        return ParseName();
                    default:
                        position = tokens.Count;
                        return ConstantValue.Unknown;
                }
            }

            private ConstantValue ParseName()
            {
                string first = tokens[position].Text;
                switch (first)
                {
                    case "true":
                        position++;
                        return ConstantValue.OfBool(true, true);
                    case "false":
                        position++;
                        return ConstantValue.OfBool(false, true);
                    case "null":
                        position++;
                        return ConstantValue.OfKind(ConstantKind.Null);
                    case "typeof":
                        return SkipCall() ? ConstantValue.OfKind(ConstantKind.Type) : ConstantValue.Unknown;
                    case "sizeof":
                        return SkipCall() ? ConstantValue.OfInteger(ConstantKind.Int, null, false) : ConstantValue.Unknown;
                    case "nameof":
                        return ParseNameof();
                    case "default":
                        return ParseDefault();
                    case "checked":
                    case "unchecked":
                        if (position + 1 < tokens.Count && tokens[position + 1].Is("("))
                        {
                            position++;
                            return ParseParenthesisOrCast();
                        }

                        break;
                }

                List<string> segments = new List<string>();
                while (!AtEnd && tokens[position].Kind == CSharpTokenKind.Identifier)
                {
                    segments.Add(Unescape(tokens[position].Text));
                    position++;
                    if (!AtEnd && (tokens[position].Is(".") || tokens[position].Is("::")) && position + 1 < tokens.Count &&
                        tokens[position + 1].Kind == CSharpTokenKind.Identifier)
                    {
                        position++;
                        continue;
                    }

                    break;
                }

                if (!AtEnd && (tokens[position].Is("(") || tokens[position].Is("<") || tokens[position].Is("[")))
                {
                    position = tokens.Count;
                    return ConstantValue.Unknown;
                }

                if (segments.Count > 0 && segments[0] == "global")
                {
                    segments.RemoveAt(0);
                }

                return ResolveName(segments);
            }

            private ConstantValue ResolveName(List<string> segments)
            {
                if (segments.Count == 0)
                {
                    return ConstantValue.Unknown;
                }

                string member = segments[segments.Count - 1];
                if (segments.Count == 1)
                {
                    DeclaredConst bare = declarations?.ResolveConst(containingType, member);
                    return bare != null ? EvaluateConst(bare, declarations, depth) : ConstantValue.Unknown;
                }

                string owner = segments[segments.Count - 2];
                ConstantKind primitive = KindOfTypeName(owner);
                if (primitive != ConstantKind.Unknown && primitive != ConstantKind.Type && primitive != ConstantKind.String && primitive != ConstantKind.Bool)
                {
                    return PrimitiveConstant(primitive, member);
                }

                if (owner == "Mathf" && FloatConstantsOfMathf.Contains(member))
                {
                    return ConstantValue.OfFloating(ConstantKind.Float, null, false);
                }

                if (PackageEnums.Contains(owner) || (declarations != null && declarations.IsEnum(owner)))
                {
                    return ConstantValue.OfEnum(owner, member);
                }

                DeclaredConst qualified = declarations?.FindConst(owner, member);
                return qualified != null ? EvaluateConst(qualified, declarations, depth) : ConstantValue.Unknown;
            }

            private static ConstantValue PrimitiveConstant(ConstantKind kind, string member)
            {
                switch (member)
                {
                    case "MaxValue":
                    case "MinValue":
                        return IsIntegralKind(kind) || kind == ConstantKind.Char ? ConstantValue.OfInteger(kind, null, false) : ConstantValue.OfFloating(kind, null, false);
                    case "Epsilon":
                    case "NaN":
                    case "PositiveInfinity":
                    case "NegativeInfinity":
                        return kind == ConstantKind.Float || kind == ConstantKind.Double ? ConstantValue.OfFloating(kind, null, false) : ConstantValue.Unknown;
                    default:
                        return ConstantValue.Unknown;
                }
            }

            private ConstantValue ParseNameof()
            {
                int open = position + 1;
                if (open >= tokens.Count || !tokens[open].Is("("))
                {
                    position = tokens.Count;
                    return ConstantValue.Unknown;
                }

                int close = FindClose(open);
                if (close < 0)
                {
                    position = tokens.Count;
                    return ConstantValue.Unknown;
                }

                string last = null;
                int angle = 0;
                for (int i = open + 1; i < close; i++)
                {
                    if (tokens[i].Is("<"))
                    {
                        angle++;
                    }
                    else if (tokens[i].Is(">"))
                    {
                        angle--;
                    }
                    else if (angle == 0 && tokens[i].Kind == CSharpTokenKind.Identifier)
                    {
                        last = Unescape(tokens[i].Text);
                    }
                }

                position = close + 1;
                return ConstantValue.OfString(last, true, false);
            }

            private ConstantValue ParseDefault()
            {
                if (position + 1 < tokens.Count && tokens[position + 1].Is("("))
                {
                    int close = FindClose(position + 1);
                    if (close < 0)
                    {
                        position = tokens.Count;
                        return ConstantValue.Unknown;
                    }

                    string typeName = ReadTypeName(position + 2, close);
                    position = close + 1;
                    ConstantKind kind = KindOfTypeName(typeName);
                    if (IsIntegralKind(kind) || kind == ConstantKind.Char)
                    {
                        return ConstantValue.OfInteger(kind, 0m, false);
                    }

                    if (kind == ConstantKind.Float || kind == ConstantKind.Double || kind == ConstantKind.Decimal)
                    {
                        return ConstantValue.OfFloating(kind, 0d, false);
                    }

                    if (kind == ConstantKind.Bool)
                    {
                        return ConstantValue.OfBool(false, false);
                    }

                    string simple = LastSegment(typeName);
                    if (typeName != null && (PackageEnums.Contains(simple) || (declarations != null && declarations.IsEnum(simple))))
                    {
                        return ConstantValue.OfEnum(simple, null);
                    }

                    return kind == ConstantKind.String ? ConstantValue.OfKind(ConstantKind.Null) : ConstantValue.Unknown;
                }

                position++;
                return ConstantValue.Unknown;
            }

            private bool SkipCall()
            {
                int open = position + 1;
                int close = open < tokens.Count && tokens[open].Is("(") ? FindClose(open) : -1;
                if (close < 0)
                {
                    position = tokens.Count;
                    return false;
                }

                position = close + 1;
                return true;
            }

            private ConstantValue Cast(string typeName, ConstantValue operand)
            {
                ConstantKind kind = KindOfTypeName(typeName);
                string simple = LastSegment(typeName);
                if (kind == ConstantKind.Unknown || kind == ConstantKind.Type)
                {
                    if (PackageEnums.Contains(simple) || (declarations != null && declarations.IsEnum(simple)))
                    {
                        return ConstantValue.OfEnum(simple, operand.Kind == ConstantKind.Enum ? operand.EnumMember : null);
                    }

                    return ConstantValue.Unknown;
                }

                if (kind == ConstantKind.String || kind == ConstantKind.Bool)
                {
                    return operand.Kind == kind ? operand : ConstantValue.OfKind(kind);
                }

                return Convert(operand, kind, null);
            }

            private ConstantValue Combine(string op, ConstantValue left, ConstantValue right)
            {
                if (op == "+" && (left.Kind == ConstantKind.String || right.Kind == ConstantKind.String))
                {
                    bool bothStrings = (left.Kind == ConstantKind.String || left.Kind == ConstantKind.Null) &&
                                       (right.Kind == ConstantKind.String || right.Kind == ConstantKind.Null);
                    string text = bothStrings && left.HasValue && right.HasValue ? left.StringValue + right.StringValue : null;
                    return ConstantValue.OfString(text, false, false);
                }

                if (left.Kind == ConstantKind.Unknown || right.Kind == ConstantKind.Unknown)
                {
                    return ConstantValue.Unknown;
                }

                switch (op)
                {
                    case "==":
                    case "!=":
                    case "<":
                    case ">":
                    case "<=":
                    case ">=":
                        return ConstantValue.OfBool(null, false);
                    case "&&":
                    case "||":
                        if (left.Kind == ConstantKind.Bool && right.Kind == ConstantKind.Bool)
                        {
                            bool? both = left.HasValue && right.HasValue ? op == "&&" ? left.BoolValue && right.BoolValue : left.BoolValue || right.BoolValue : (bool?)null;
                            return ConstantValue.OfBool(both, false);
                        }

                        return ConstantValue.Unknown;
                    case "&":
                    case "|":
                    case "^":
                        if (left.Kind == ConstantKind.Bool && right.Kind == ConstantKind.Bool)
                        {
                            return ConstantValue.OfBool(null, false);
                        }

                        if (left.Kind == ConstantKind.Enum && right.Kind == ConstantKind.Enum && left.EnumType == right.EnumType)
                        {
                            return ConstantValue.OfEnum(left.EnumType, null);
                        }

                        return Arithmetic(op, left, right, true);
                    case "<<":
                    case ">>":
                        if (!(left.IsIntegral || left.Kind == ConstantKind.Char) || !(right.IsIntegral || right.Kind == ConstantKind.Char))
                        {
                            return ConstantValue.Unknown;
                        }

                        ConstantKind shifted = Promote(left.Kind, ConstantKind.Int);
                        decimal? shiftedValue = null;
                        if (left.HasValue && right.HasValue && right.IntegerValue >= 0 && right.IntegerValue < 64 && Math.Abs(left.IntegerValue) <= long.MaxValue)
                        {
                            long l = (long)left.IntegerValue;
                            int r = (int)right.IntegerValue;
                            shiftedValue = op == "<<" ? (decimal)(l << r) : l >> r;
                        }

                        return ConstantValue.OfInteger(shifted, shiftedValue, false);
                    default:
                        return Arithmetic(op, left, right, false);
                }
            }

            private static ConstantValue Arithmetic(string op, ConstantValue left, ConstantValue right, bool bitwise)
            {
                if (!left.IsNumeric || !right.IsNumeric)
                {
                    return ConstantValue.Unknown;
                }

                ConstantKind kind = Promote(left.Kind, right.Kind);
                if (kind == ConstantKind.Unknown || (bitwise && !IsIntegralKind(kind)))
                {
                    return ConstantValue.Unknown;
                }

                if (!IsIntegralKind(kind))
                {
                    double? floating = null;
                    if (left.HasValue && right.HasValue)
                    {
                        double a = left.FloatingValue;
                        double b = right.FloatingValue;
                        floating = op == "+" ? a + b : op == "-" ? a - b : op == "*" ? a * b : op == "/" ? a / b : a % b;
                    }

                    return ConstantValue.OfFloating(kind, floating, false);
                }

                decimal? value = null;
                if (left.HasValue && right.HasValue)
                {
                    decimal a = left.IntegerValue;
                    decimal b = right.IntegerValue;
                    bool fits = Math.Abs(a) <= long.MaxValue && Math.Abs(b) <= long.MaxValue;
                    switch (op)
                    {
                        case "+":
                            value = a + b;
                            break;
                        case "-":
                            value = a - b;
                            break;
                        case "*":
                            value = fits && Math.Abs(a) < 4294967296m && Math.Abs(b) < 4294967296m ? a * b : (decimal?)null;
                            break;
                        case "/":
                            value = b != 0m ? decimal.Truncate(a / b) : (decimal?)null;
                            break;
                        case "%":
                            value = b != 0m ? a % b : (decimal?)null;
                            break;
                        case "&":
                            value = fits ? (long)a & (long)b : (decimal?)null;
                            break;
                        case "|":
                            value = fits ? (long)a | (long)b : (decimal?)null;
                            break;
                        case "^":
                            value = fits ? (long)a ^ (long)b : (decimal?)null;
                            break;
                    }
                }

                return ConstantValue.OfInteger(kind, value, false);
            }

            private static ConstantValue Negate(ConstantValue operand)
            {
                if (operand.Kind == ConstantKind.Float || operand.Kind == ConstantKind.Double || operand.Kind == ConstantKind.Decimal)
                {
                    return ConstantValue.OfFloating(operand.Kind, operand.HasValue ? -operand.FloatingValue : (double?)null, operand.IsLiteral);
                }

                if (!operand.IsIntegral && operand.Kind != ConstantKind.Char)
                {
                    return ConstantValue.Unknown;
                }

                decimal? value = operand.HasValue ? -operand.IntegerValue : (decimal?)null;
                ConstantKind kind;
                if (operand.IsLiteral && operand.Kind == ConstantKind.UInt && operand.IntegerValue == 2147483648m)
                {
                    kind = ConstantKind.Int;
                }
                else if (operand.IsLiteral && operand.Kind == ConstantKind.ULong && operand.IntegerValue == 9223372036854775808m)
                {
                    kind = ConstantKind.Long;
                }
                else if (operand.Kind == ConstantKind.UInt)
                {
                    kind = ConstantKind.Long;
                }
                else if (operand.Kind == ConstantKind.ULong)
                {
                    return ConstantValue.Unknown;
                }
                else
                {
                    kind = Promote(operand.Kind, ConstantKind.Int);
                }

                return ConstantValue.OfInteger(kind, value, operand.IsLiteral);
            }

            private static ConstantValue UnaryPlus(ConstantValue operand)
            {
                if (operand.IsIntegral || operand.Kind == ConstantKind.Char)
                {
                    return ConstantValue.OfInteger(Promote(operand.Kind, ConstantKind.Int), operand.HasValue ? operand.IntegerValue : (decimal?)null, operand.IsLiteral);
                }

                return operand.IsNumeric ? operand : ConstantValue.Unknown;
            }

            private static ConstantValue Complement(ConstantValue operand)
            {
                if (operand.Kind == ConstantKind.Enum)
                {
                    return ConstantValue.OfEnum(operand.EnumType, null);
                }

                if (!operand.IsIntegral && operand.Kind != ConstantKind.Char)
                {
                    return ConstantValue.Unknown;
                }

                decimal? value = operand.HasValue && Math.Abs(operand.IntegerValue) <= long.MaxValue ? ~(long)operand.IntegerValue : (decimal?)null;
                return ConstantValue.OfInteger(Promote(operand.Kind, ConstantKind.Int), value, false);
            }

            private int FindClose(int open)
            {
                int nesting = 0;
                for (int i = open; i < tokens.Count; i++)
                {
                    if (tokens[i].Is("("))
                    {
                        nesting++;
                    }
                    else if (tokens[i].Is(")"))
                    {
                        nesting--;
                        if (nesting == 0)
                        {
                            return i;
                        }
                    }
                }

                return -1;
            }

            // A dotted type name filling the whole range, or null.
            private string ReadTypeName(int start, int end)
            {
                if (start >= end)
                {
                    return null;
                }

                StringBuilder name = new StringBuilder();
                bool expectIdentifier = true;
                for (int i = start; i < end; i++)
                {
                    ExpressionToken token = tokens[i];
                    if (expectIdentifier && token.Kind == CSharpTokenKind.Identifier)
                    {
                        name.Append(Unescape(token.Text));
                        expectIdentifier = false;
                    }
                    else if (!expectIdentifier && (token.Is(".") || token.Is("::")))
                    {
                        name.Append(token.Text);
                        expectIdentifier = true;
                    }
                    else
                    {
                        return null;
                    }
                }

                return expectIdentifier ? null : name.ToString();
            }

            private static bool StartsOperand(ExpressionToken token, bool predefinedType)
            {
                switch (token.Kind)
                {
                    case CSharpTokenKind.Identifier:
                    case CSharpTokenKind.Number:
                    case CSharpTokenKind.String:
                    case CSharpTokenKind.VerbatimString:
                    case CSharpTokenKind.InterpolatedString:
                    case CSharpTokenKind.Char:
                        return true;
                    case CSharpTokenKind.Punctuation:
                        return token.Text == "(" || token.Text == "!" || token.Text == "~" || (predefinedType && (token.Text == "-" || token.Text == "+"));
                    default:
                        return false;
                }
            }

            private static string Unescape(string identifier)
            {
                return identifier.Length > 1 && identifier[0] == '@' ? identifier.Substring(1) : identifier;
            }
        }
    }
}