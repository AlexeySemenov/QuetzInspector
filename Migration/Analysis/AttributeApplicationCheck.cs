using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using PD.QuetzInspector.Migration.CSharp;

namespace PD.QuetzInspector.Migration.Analysis
{
    /// <summary>An argument and the parameter or member it binds to.</summary>
    internal sealed class BoundArgument
    {
        public BoundArgument(AttributeArgument argument, ConstantValue value, string target, Type targetType, bool isMember)
        {
            Argument = argument;
            Value = value;
            Target = target;
            TargetType = targetType;
            IsMember = isMember;
        }

        public AttributeArgument Argument { get; }

        public ConstantValue Value { get; }

        /// <summary>The constructor parameter or the field or property name.</summary>
        public string Target { get; }

        public Type TargetType { get; }

        public bool IsMember { get; }
    }

    /// <summary>The constructor an application binds to, if one does, and where each argument goes.</summary>
    internal sealed class BoundApplication
    {
        private readonly List<BoundArgument> arguments = new List<BoundArgument>();

        /// <summary>Null when no constructor applies.</summary>
        public ConstructorInfo Constructor { get; set; }

        /// <summary>Several constructors apply and none is better; Constructor is the first of them.</summary>
        public bool IsAmbiguous { get; set; }

        public IReadOnlyList<BoundArgument> Arguments => arguments;

        /// <summary>Arguments whose type Analyze cannot infer, accepted without a check.</summary>
        public int UncheckedCount { get; set; }

        internal List<BoundArgument> ArgumentList => arguments;
    }

    /// <summary>
    /// Checks one application against its Quetz attribute the way the compiler would: overload resolution over the public
    /// constructors (positional, 'name:' and defaulted arguments, params arrays), named members (CS0617), AttributeUsage targets
    /// and AllowMultiple (CS0579). Betterness is simplified; a tie the check cannot break is left to the compile gate.
    /// </summary>
    internal static class AttributeApplicationCheck
    {
        public static BoundApplication Check(AnalysisFile file, ResolvedAttribute attribute, List<MigrationFinding> findings)
        {
            AttributeApplication application = attribute.Application;
            AttributeShape shape = attribute.Shape;
            BoundApplication binding = new BoundApplication();
            List<int> positional = new List<int>();
            List<int> namedParameters = new List<int>();
            List<int> namedMembers = new List<int>();
            for (int i = 0; i < application.Arguments.Count; i++)
            {
                switch (application.Arguments[i].Kind)
                {
                    case AttributeArgumentKind.Positional:
                        positional.Add(i);
                        break;
                    case AttributeArgumentKind.NamedParameter:
                        namedParameters.Add(i);
                        break;
                    default:
                        namedMembers.Add(i);
                        break;
                }
            }

            foreach (ConstantValue value in attribute.Values)
            {
                if (value.Kind == ConstantKind.Unknown)
                {
                    binding.UncheckedCount++;
                }
            }

            if (HasExclusiveArguments(file, application, positional, namedParameters))
            {
                findings.Add(file.Info(MigrationFindingCodes.UncheckedArgument, MigrationCategories.Attribute,
                    $"[{shape.ShortName}] has constructor arguments in different #if branches; its constructor is left to the compile gate.", application.Line,
                    application.Start));
            }
            else
            {
                BindConstructor(file, attribute, positional, namedParameters, binding, findings);
            }

            foreach (int index in namedMembers)
            {
                CheckNamedMember(file, attribute, index, binding, findings);
            }

            return binding;
        }

        /// <summary>AttributeUsage targets and AllowMultiple over every application of a file that has a Quetz type.</summary>
        public static void CheckUsage(AnalysisFile file, IReadOnlyList<ResolvedAttribute> attributes, List<MigrationFinding> findings)
        {
            Dictionary<string, List<ResolvedAttribute>> byDeclaration = new Dictionary<string, List<ResolvedAttribute>>(StringComparer.Ordinal);
            foreach (ResolvedAttribute attribute in attributes)
            {
                AttributeShape shape = attribute.Shape;
                if (shape == null)
                {
                    continue;
                }

                AttributeTargets target = TargetOf(attribute);
                if (target != 0 && (shape.ValidOn & target) == 0)
                {
                    findings.Add(file.Error(MigrationFindingCodes.AttributeTarget, MigrationCategories.Attribute,
                        $"[{shape.ShortName}] is not valid on a {Describe(target)} in Quetz, which allows it on {shape.ValidOn}." + attribute.GuardNote,
                        attribute.Application.Line, attribute.Application.NameStart));
                }

                string key = attribute.Section.DeclarationToken.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + shape.Type.FullName;
                if (!byDeclaration.TryGetValue(key, out List<ResolvedAttribute> group))
                {
                    group = new List<ResolvedAttribute>();
                    byDeclaration.Add(key, group);
                }

                group.Add(attribute);
            }

            foreach (List<ResolvedAttribute> group in byDeclaration.Values)
            {
                if (group.Count < 2 || group[0].Shape.AllowMultiple)
                {
                    continue;
                }

                for (int i = 1; i < group.Count; i++)
                {
                    for (int k = 0; k < i; k++)
                    {
                        if (file.Source.AreExclusiveRegions(group[k].Application.Region, group[i].Application.Region))
                        {
                            continue;
                        }

                        AttributeApplication duplicate = group[i].Application;
                        findings.Add(file.Error(MigrationFindingCodes.AllowMultiple, MigrationCategories.Attribute,
                            $"[{group[i].Shape.ShortName}] appears more than once on one declaration, and Quetz does not allow multiple (CS0579)." +
                            group[i].GuardNote, duplicate.Line, duplicate.NameStart));
                        break;
                    }
                }
            }
        }

        private static void BindConstructor(AnalysisFile file, ResolvedAttribute attribute, List<int> positional, List<int> namedParameters, BoundApplication binding,
            List<MigrationFinding> findings)
        {
            AttributeShape shape = attribute.Shape;
            List<Candidate> applicable = new List<Candidate>();
            foreach (ConstructorInfo constructor in shape.Constructors)
            {
                Candidate candidate = Candidate.TryBind(constructor, attribute.Values, attribute.Application.Arguments, positional, namedParameters, false) ??
                                      Candidate.TryBind(constructor, attribute.Values, attribute.Application.Arguments, positional, namedParameters, true);
                if (candidate != null)
                {
                    applicable.Add(candidate);
                }
            }

            AttributeApplication application = attribute.Application;
            if (applicable.Count == 0)
            {
                findings.Add(file.Error(MigrationFindingCodes.NoConstructor, MigrationCategories.Attribute,
                    $"[{shape.ShortName}({DescribeArguments(attribute, positional, namedParameters)})] matches no Quetz constructor{DescribeEnumProblems(attribute, shape)}. " +
                    $"Quetz has {shape.DescribeConstructors()}." + attribute.GuardNote, application.Line, application.Start));
                return;
            }

            Candidate best = applicable.Count == 1 ? applicable[0] : PickBest(applicable);
            if (best == null)
            {
                binding.IsAmbiguous = true;
                best = applicable[0];
                List<string> tied = new List<string>();
                foreach (Candidate candidate in applicable)
                {
                    tied.Add(shape.Describe(candidate.Constructor));
                }

                bool unknown = binding.UncheckedCount > 0;
                string message = $"[{shape.ShortName}({DescribeArguments(attribute, positional, namedParameters)})] fits several Quetz constructors ({string.Join("; ", tied)})" +
                                 (unknown ? " because an argument's type cannot be inferred" : string.Empty) + "; the compile gate decides.";
                findings.Add(unknown
                    ? file.Info(MigrationFindingCodes.UncheckedArgument, MigrationCategories.Attribute, message, application.Line, application.Start)
                    : file.Warning(MigrationFindingCodes.AmbiguousConstructor, MigrationCategories.Attribute, message, application.Line, application.Start));
            }

            binding.Constructor = best.Constructor;
            for (int k = 0; k < best.ArgumentIndices.Count; k++)
            {
                int index = best.ArgumentIndices[k];
                binding.ArgumentList.Add(new BoundArgument(application.Arguments[index], attribute.Values[index], best.ParameterNames[k], best.TargetTypes[k], false));
            }
        }

        private static void CheckNamedMember(AnalysisFile file, ResolvedAttribute attribute, int index, BoundApplication binding, List<MigrationFinding> findings)
        {
            AttributeShape shape = attribute.Shape;
            AttributeArgument argument = attribute.Application.Arguments[index];
            ConstantValue value = attribute.Values[index];
            if (!shape.NamedMembers.TryGetValue(argument.Name, out Type memberType))
            {
                findings.Add(file.Error(MigrationFindingCodes.NoNamedMember, MigrationCategories.Attribute,
                    $"{shape.ShortName}.{argument.Name} does not exist in Quetz (see Documentation~/API.md); its settable members are {shape.DescribeNamedMembers()}." +
                    attribute.GuardNote, argument.Line, argument.Start));
                return;
            }

            if (ImplicitConversions.Classify(value, memberType) == ConversionKind.None)
            {
                string enumProblem = ImplicitConversions.DescribeEnumMemberProblem(value, memberType);
                findings.Add(file.Error(MigrationFindingCodes.NamedMemberType, MigrationCategories.Attribute,
                    $"{shape.ShortName}.{argument.Name} takes {ImplicitConversions.Describe(memberType)}, not {ImplicitConversions.Describe(value)}" +
                    (enumProblem != null ? "; " + enumProblem : string.Empty) + "." + attribute.GuardNote, argument.Line, argument.Start));
                return;
            }

            binding.ArgumentList.Add(new BoundArgument(argument, value, argument.Name, memberType, true));
        }

        // Positional or 'name:' arguments that lie in different branches of one #if group cannot all apply at once.
        private static bool HasExclusiveArguments(AnalysisFile file, AttributeApplication application, List<int> positional, List<int> namedParameters)
        {
            List<int> all = new List<int>(positional);
            all.AddRange(namedParameters);
            for (int i = 0; i < all.Count; i++)
            {
                for (int k = i + 1; k < all.Count; k++)
                {
                    if (file.Source.AreExclusiveRegions(application.Arguments[all[i]].Region, application.Arguments[all[k]].Region))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static Candidate PickBest(List<Candidate> applicable)
        {
            foreach (Candidate candidate in applicable)
            {
                bool beatsAll = true;
                foreach (Candidate other in applicable)
                {
                    if (other != candidate && Candidate.Compare(candidate, other) <= 0)
                    {
                        beatsAll = false;
                        break;
                    }
                }

                if (beatsAll)
                {
                    return candidate;
                }
            }

            return null;
        }

        private static AttributeTargets TargetOf(ResolvedAttribute attribute)
        {
            AttributeSection section = attribute.Section;
            switch (section.Declaration)
            {
                case DeclarationKind.Type:
                    switch (section.DeclarationKeyword)
                    {
                        case "class":
                            return AttributeTargets.Class;
                        case "struct":
                            return AttributeTargets.Struct;
                        case "enum":
                            return AttributeTargets.Enum;
                        case "interface":
                            return AttributeTargets.Interface;
                        default:
                            return AttributeTargets.Class | AttributeTargets.Struct;
                    }
                case DeclarationKind.Method:
                    return section.DeclarationName != null && section.DeclarationName == attribute.ContainingTypeName ? AttributeTargets.Constructor : AttributeTargets.Method;
                case DeclarationKind.Property:
                    return AttributeTargets.Property;
                case DeclarationKind.Field:
                    return AttributeTargets.Field;
                case DeclarationKind.Parameter:
                    return AttributeTargets.Parameter;
                case DeclarationKind.Event:
                    return AttributeTargets.Event;
                default:
                    return 0;
            }
        }

        private static string Describe(AttributeTargets target)
        {
            switch (target)
            {
                case AttributeTargets.Class | AttributeTargets.Struct:
                    return "type";
                default:
                    return target.ToString().ToLowerInvariant();
            }
        }

        private static string DescribeArguments(ResolvedAttribute attribute, List<int> positional, List<int> namedParameters)
        {
            StringBuilder text = new StringBuilder();
            foreach (int index in positional)
            {
                text.Append(text.Length > 0 ? ", " : string.Empty).Append(ImplicitConversions.Describe(attribute.Values[index]));
            }

            foreach (int index in namedParameters)
            {
                text.Append(text.Length > 0 ? ", " : string.Empty).Append(attribute.Application.Arguments[index].Name).Append(": ")
                    .Append(ImplicitConversions.Describe(attribute.Values[index]));
            }

            return text.ToString();
        }

        private static string DescribeEnumProblems(ResolvedAttribute attribute, AttributeShape shape)
        {
            StringBuilder problems = new StringBuilder();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (ConstantValue value in attribute.Values)
            {
                if (value.Kind != ConstantKind.Enum || value.EnumMember == null)
                {
                    continue;
                }

                foreach (ConstructorInfo constructor in shape.Constructors)
                {
                    foreach (ParameterInfo parameter in constructor.GetParameters())
                    {
                        string problem = ImplicitConversions.DescribeEnumMemberProblem(value, parameter.ParameterType);
                        if (problem != null && seen.Add(problem))
                        {
                            problems.Append("; ").Append(problem);
                        }
                    }
                }
            }

            return problems.ToString();
        }

        /// <summary>One constructor that takes the arguments, in its normal or its expanded (params) form.</summary>
        private sealed class Candidate
        {
            private Candidate(ConstructorInfo constructor, bool expanded)
            {
                Constructor = constructor;
                Expanded = expanded;
            }

            public ConstructorInfo Constructor { get; }

            public bool Expanded { get; }

            public bool UsesDefaults { get; private set; }

            public List<int> ArgumentIndices { get; } = new List<int>();

            public List<string> ParameterNames { get; } = new List<string>();

            public List<Type> TargetTypes { get; } = new List<Type>();

            public List<ConversionKind> Conversions { get; } = new List<ConversionKind>();

            public static Candidate TryBind(ConstructorInfo constructor, IReadOnlyList<ConstantValue> values, IReadOnlyList<AttributeArgument> arguments,
                List<int> positional, List<int> namedParameters, bool expanded)
            {
                ParameterInfo[] parameters = constructor.GetParameters();
                int count = parameters.Length;
                bool hasParamsArray = count > 0 && parameters[count - 1].ParameterType.IsArray && parameters[count - 1].IsDefined(typeof(ParamArrayAttribute), false);
                if (expanded && !hasParamsArray)
                {
                    return null;
                }

                Candidate candidate = new Candidate(constructor, expanded);
                bool[] assigned = new bool[count];
                int fixedCount = expanded ? count - 1 : count;

                // A positional argument takes the position it has among the constructor arguments, counting a 'name:' argument
                // before it (C# 7.2): 'Name = value' arguments come after all of them, so that is its index in the application.
                foreach (int index in positional)
                {
                    if (index < fixedCount)
                    {
                        candidate.Add(index, parameters[index].Name, parameters[index].ParameterType);
                        assigned[index] = true;
                    }
                    else if (expanded)
                    {
                        candidate.Add(index, parameters[count - 1].Name, parameters[count - 1].ParameterType.GetElementType());
                        assigned[count - 1] = true;
                    }
                    else
                    {
                        return null;
                    }
                }

                foreach (int index in namedParameters)
                {
                    int parameter = Array.FindIndex(parameters, p => p.Name == arguments[index].Name);
                    if (parameter < 0 || assigned[parameter] || (expanded && parameter == count - 1))
                    {
                        return null;
                    }

                    candidate.Add(index, parameters[parameter].Name, parameters[parameter].ParameterType);
                    assigned[parameter] = true;
                }

                for (int i = 0; i < count; i++)
                {
                    if (assigned[i] || (hasParamsArray && i == count - 1))
                    {
                        continue;
                    }

                    if (!parameters[i].IsOptional)
                    {
                        return null;
                    }

                    candidate.UsesDefaults = true;
                }

                for (int k = 0; k < candidate.ArgumentIndices.Count; k++)
                {
                    ConversionKind conversion = ImplicitConversions.Classify(values[candidate.ArgumentIndices[k]], candidate.TargetTypes[k]);
                    if (conversion == ConversionKind.None)
                    {
                        return null;
                    }

                    candidate.Conversions.Add(conversion);
                }

                return candidate;
            }

            /// <summary>Positive when a is better than b, negative when b is better, zero when neither is.</summary>
            public static int Compare(Candidate a, Candidate b)
            {
                bool aBetter = false;
                bool bBetter = false;
                for (int k = 0; k < a.ArgumentIndices.Count; k++)
                {
                    int other = b.ArgumentIndices.IndexOf(a.ArgumentIndices[k]);
                    if (other < 0 || a.TargetTypes[k] == b.TargetTypes[other])
                    {
                        continue;
                    }

                    if (a.Conversions[k] == ConversionKind.Unchecked || b.Conversions[other] == ConversionKind.Unchecked)
                    {
                        return 0;
                    }

                    int better = BetterConversion(a.TargetTypes[k], a.Conversions[k], b.TargetTypes[other], b.Conversions[other]);
                    aBetter |= better > 0;
                    bBetter |= better < 0;
                }

                if (aBetter != bBetter)
                {
                    return aBetter ? 1 : -1;
                }

                if (aBetter)
                {
                    return 0;
                }

                if (a.Expanded != b.Expanded)
                {
                    return a.Expanded ? -1 : 1;
                }

                if (a.UsesDefaults != b.UsesDefaults)
                {
                    return a.UsesDefaults ? -1 : 1;
                }

                return 0;
            }

            private static int BetterConversion(Type first, ConversionKind firstKind, Type second, ConversionKind secondKind)
            {
                if (firstKind == ConversionKind.Identity && secondKind != ConversionKind.Identity)
                {
                    return 1;
                }

                if (secondKind == ConversionKind.Identity && firstKind != ConversionKind.Identity)
                {
                    return -1;
                }

                bool firstToSecond = ImplicitConversions.TypeConverts(first, second);
                bool secondToFirst = ImplicitConversions.TypeConverts(second, first);
                if (firstToSecond != secondToFirst)
                {
                    return firstToSecond ? 1 : -1;
                }

                return 0;
            }

            private void Add(int argument, string parameter, Type type)
            {
                ArgumentIndices.Add(argument);
                ParameterNames.Add(parameter);
                TargetTypes.Add(type);
            }
        }
    }
}