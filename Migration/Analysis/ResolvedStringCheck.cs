using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Migration.CSharp;

namespace PD.QuetzInspector.Migration.Analysis
{
    /// <summary>What an attribute string that the inspector resolves at edit time may hold.</summary>
    internal enum ResolvedStringKind : byte
    {
        /// <summary>A member name or an @-expression.</summary>
        Condition,

        /// <summary>A method or getter name, or an @-expression.</summary>
        Action,

        /// <summary>A member name of the element type only.</summary>
        ElementMember,

        /// <summary>An @-expression only.</summary>
        Expression,

        /// <summary>Literal text, a $member reference or an @-expression.</summary>
        Message
    }

    /// <summary>The constructor parameters and members of Quetz attributes whose strings are resolved, by attribute and name.</summary>
    internal static class ResolvedStringSlots
    {
        private static readonly Dictionary<string, ResolvedStringKind> Slots = Build();

        public static bool TryFind(string attribute, string target, out ResolvedStringKind kind)
        {
            return Slots.TryGetValue(attribute + "." + target, out kind);
        }

        private static Dictionary<string, ResolvedStringKind> Build()
        {
            Dictionary<string, ResolvedStringKind> slots = new Dictionary<string, ResolvedStringKind>(StringComparer.Ordinal);
            foreach (string attribute in new[] { "ShowIf", "HideIf", "EnableIf", "DisableIf" })
            {
                Add(slots, attribute, ResolvedStringKind.Condition, "condition", "Condition");
            }

            Add(slots, "InfoBox", ResolvedStringKind.Message, "message", "Message");
            Add(slots, "InfoBox", ResolvedStringKind.Condition, "visibleIfMemberName", "VisibleIf");
            Add(slots, "ValidateInput", ResolvedStringKind.Condition, "condition", "Condition");
            Add(slots, "ValidateInput", ResolvedStringKind.Message, "defaultMessage", "DefaultMessage");
            Add(slots, "OnValueChanged", ResolvedStringKind.Action, "action", "Action");
            Add(slots, "ValueDropdown", ResolvedStringKind.Action, "valuesGetter", "ValuesGetter");
            Add(slots, "ListDrawerSettings", ResolvedStringKind.Action, "CustomAddFunction", "CustomRemoveElementFunction", "OnTitleBarGUI", "ElementColor",
                "OnBeginListElementGUI", "OnEndListElementGUI");
            Add(slots, "ListDrawerSettings", ResolvedStringKind.ElementMember, "ListElementLabelName");
            Add(slots, "MinValue", ResolvedStringKind.Expression, "expression", "Expression");
            Add(slots, "MaxValue", ResolvedStringKind.Expression, "expression", "Expression");
            Add(slots, "LabelText", ResolvedStringKind.Message, "text", "Text");
            Add(slots, "Title", ResolvedStringKind.Message, "title", "Title", "subtitle", "Subtitle");
            Add(slots, "SuffixLabel", ResolvedStringKind.Message, "label", "Label");
            Add(slots, "Button", ResolvedStringKind.Message, "name", "Name");
            Add(slots, "PropertyTooltip", ResolvedStringKind.Message, "tooltip", "Tooltip");
            return slots;
        }

        private static void Add(Dictionary<string, ResolvedStringKind> slots, string attribute, ResolvedStringKind kind, params string[] targets)
        {
            foreach (string target in targets)
            {
                slots[attribute + "." + target] = kind;
            }
        }
    }

    /// <summary>
    /// Checks the strings that Quetz resolves at edit time: @-strings must parse with the closed grammar, $-strings name one
    /// member, and member-name slots hold an identifier. nameof always passes; a string whose value cannot be read is reported
    /// as unchecked. Whether the members exist is the resolver's concern, not this check's.
    /// </summary>
    internal static class ResolvedStringCheck
    {
        public static void Check(AnalysisFile file, ResolvedAttribute attribute, List<MigrationFinding> findings)
        {
            BoundApplication binding = attribute.Binding;
            if (binding == null || attribute.Shape == null)
            {
                return;
            }

            foreach (BoundArgument argument in binding.Arguments)
            {
                if (argument.TargetType == typeof(string) && ResolvedStringSlots.TryFind(attribute.Shape.ShortName, argument.Target, out ResolvedStringKind kind))
                {
                    CheckValue(file, attribute.Shape.ShortName, argument, kind, findings);
                }
            }
        }

        private static void CheckValue(AnalysisFile file, string attribute, BoundArgument argument, ResolvedStringKind kind, List<MigrationFinding> findings)
        {
            ConstantValue value = argument.Value;
            AttributeArgument syntax = argument.Argument;
            string slot = $"{attribute}.{argument.Target}";
            if (value.Kind == ConstantKind.Null || value.IsNameof)
            {
                return;
            }

            if (value.Kind != ConstantKind.String || !value.HasValue)
            {
                findings.Add(file.Warning(MigrationFindingCodes.UncheckedString, MigrationCategories.Attribute,
                    $"{slot} is not a string Analyze can read, so its member reference or @-expression is not checked.", syntax.Line, syntax.Start));
                return;
            }

            string text = value.StringValue;
            if (kind == ResolvedStringKind.ElementMember)
            {
                if (!QuetzExpressionParser.IsIdentifier(text))
                {
                    findings.Add(file.Error(MigrationFindingCodes.MemberNameExpected, MigrationCategories.Attribute,
                        $"{slot} names a member of the element, and \"{text}\" is not a member name.", syntax.Line, syntax.Start));
                }

                return;
            }

            if (QuetzExpressionParser.IsExpression(text))
            {
                QuetzExpressionParseResult parsed = QuetzExpressionParser.Parse(text);
                if (!parsed.Succeeded)
                {
                    findings.Add(MigrationFinding.Error(MigrationFindingCodes.ExpressionSyntax, MigrationCategories.Attribute,
                        $"{slot} \"{text}\" is outside the @-expression grammar at character {parsed.ErrorPosition + 1}: {parsed.Error}", file.Path, syntax.Line,
                        ColumnInLiteral(file, syntax, parsed.ErrorPosition), file.LineText(syntax.Line)));
                }

                return;
            }

            switch (kind)
            {
                case ResolvedStringKind.Expression:
                    findings.Add(file.Error(MigrationFindingCodes.ExpressionSyntax, MigrationCategories.Attribute,
                        $"{slot} takes an @-expression, and \"{text}\" does not start with '@'.", syntax.Line, syntax.Start));
                    return;
                case ResolvedStringKind.Message:
                    if (text.Length > 0 && text[0] == '$' && !QuetzExpressionParser.IsIdentifier(text.Substring(1)))
                    {
                        findings.Add(file.Error(MigrationFindingCodes.DollarReference, MigrationCategories.Attribute,
                            $"{slot} \"{text}\" is a $-reference, which must name exactly one member.", syntax.Line, syntax.Start));
                    }

                    return;
                default:
                    if (!QuetzExpressionParser.IsIdentifier(text))
                    {
                        findings.Add(file.Error(MigrationFindingCodes.MemberNameExpected, MigrationCategories.Attribute,
                            $"{slot} takes a member name or an @-expression, and \"{text}\" is neither.", syntax.Line, syntax.Start));
                    }

                    return;
            }
        }

        // The column of a character of the string's value, when the argument is one literal without escapes; otherwise the column
        // of the argument.
        private static int ColumnInLiteral(AnalysisFile file, AttributeArgument argument, int position)
        {
            IReadOnlyList<CSharpToken> tokens = file.Source.Tokens;
            int column = file.ColumnOf(argument.Start);
            if (argument.ValueEnd - argument.ValueStart != 1 || position < 0)
            {
                return column;
            }

            CSharpToken token = tokens[argument.ValueStart];
            string literal = file.Source.TextOf(token);
            if (token.Kind == CSharpTokenKind.String && literal.IndexOf('\\') < 0)
            {
                return file.ColumnOf(token.Start) + 1 + position;
            }

            if (token.Kind == CSharpTokenKind.VerbatimString && literal.IndexOf("\"\"", 2, StringComparison.Ordinal) < 0)
            {
                return file.ColumnOf(token.Start) + 2 + position;
            }

            return column;
        }
    }
}