using System;
using System.Collections.Generic;
using System.Text;

namespace PD.QuetzInspector.Migration.CSharp
{
    /// <summary>A const field: its declared type as written and its initializer tokens, evaluated on demand.</summary>
    internal sealed class DeclaredConst
    {
        public DeclaredConst(string declaringType, string declaringTypeFullName, string name, string typeText, IReadOnlyList<ExpressionToken> initializer, string path,
            int line)
        {
            DeclaringType = declaringType;
            DeclaringTypeFullName = declaringTypeFullName;
            Name = name;
            TypeText = typeText;
            Initializer = initializer;
            Path = path;
            Line = line;
        }

        /// <summary>The simple name of the declaring type.</summary>
        public string DeclaringType { get; }

        public string DeclaringTypeFullName { get; }

        public string Name { get; }

        public string TypeText { get; }

        public IReadOnlyList<ExpressionToken> Initializer { get; }

        public string Path { get; }

        public int Line { get; }
    }

    internal sealed class DeclaredArgument
    {
        public DeclaredArgument(AttributeArgumentKind kind, string name, IReadOnlyList<ExpressionToken> value)
        {
            Kind = kind;
            Name = name;
            Value = value;
        }

        public AttributeArgumentKind Kind { get; }

        public string Name { get; }

        public IReadOnlyList<ExpressionToken> Value { get; }
    }

    /// <summary>An attribute application kept after its source is released: names, target, declaration and argument tokens.</summary>
    internal sealed class DeclaredAttribute
    {
        public DeclaredAttribute(AttributeApplication application, CSharpSource source)
        {
            AttributeSection section = application.Section;
            Name = application.Name;
            ShortName = application.ShortName;
            Qualifier = application.Qualifier;
            Target = section.Target;
            Declaration = section.Declaration;
            DeclarationName = section.DeclarationName;
            Line = application.Line;
            IsOdinGuarded = source.IsOdinGuarded(application.Region);
            List<DeclaredArgument> arguments = new List<DeclaredArgument>(application.Arguments.Count);
            foreach (AttributeArgument argument in application.Arguments)
            {
                arguments.Add(new DeclaredArgument(argument.Kind, argument.Name, ConstantInference.ToExpressionTokens(source, argument.ValueStart, argument.ValueEnd)));
            }

            Arguments = arguments;
        }

        public string Name { get; }

        public string ShortName { get; }

        public string Qualifier { get; }

        public string Target { get; }

        public DeclarationKind Declaration { get; }

        public string DeclarationName { get; }

        public int Line { get; }

        public bool IsOdinGuarded { get; }

        public IReadOnlyList<DeclaredArgument> Arguments { get; }
    }

    /// <summary>A type declaration of project code, with what other files need from it.</summary>
    internal sealed class DeclaredType
    {
        private readonly List<string> enumMembers = new List<string>();
        private readonly List<DeclaredConst> consts = new List<DeclaredConst>();
        private readonly List<DeclaredAttribute> attributes = new List<DeclaredAttribute>();
        private readonly List<DeclaredAttribute> memberAttributes = new List<DeclaredAttribute>();

        public DeclaredType(TypeScope scope, string path)
        {
            Name = scope.Name;
            Namespace = scope.Namespace;
            FullName = scope.FullName;
            Keyword = scope.Keyword;
            Path = path;
            Line = scope.Line;
            TypeParameterCount = scope.TypeParameterCount;
            IsPartial = scope.IsPartial;
            ContainingType = scope.ContainingTypes.Count > 0 ? scope.ContainingTypes[scope.ContainingTypes.Count - 1] : null;
            BaseTypes = scope.BaseTypes;
            List<string> baseNames = new List<string>(scope.BaseTypes.Count);
            foreach (BaseTypeReference baseType in scope.BaseTypes)
            {
                baseNames.Add(baseType.SimpleName);
            }

            BaseNames = baseNames;
        }

        public string Name { get; }

        public string Namespace { get; }

        public string FullName { get; }

        public string Keyword { get; }

        public string Path { get; }

        public int Line { get; }

        public int TypeParameterCount { get; }

        public bool IsPartial { get; }

        /// <summary>The simple name of the enclosing type, or null.</summary>
        public string ContainingType { get; }

        public IReadOnlyList<BaseTypeReference> BaseTypes { get; }

        public IReadOnlyList<string> BaseNames { get; }

        public bool IsEnum => Keyword == "enum";

        /// <summary>A class whose name ends in "Attribute" and that derives from a type whose name does too.</summary>
        public bool LooksLikeAttributeClass
        {
            get
            {
                if (Keyword != "class" || !Name.EndsWith("Attribute", StringComparison.Ordinal))
                {
                    return false;
                }

                foreach (string baseName in BaseNames)
                {
                    if (baseName.EndsWith("Attribute", StringComparison.Ordinal))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        public IReadOnlyList<string> EnumMembers => enumMembers;

        public IReadOnlyList<DeclaredConst> Consts => consts;

        /// <summary>Attributes on the type declaration.</summary>
        public IReadOnlyList<DeclaredAttribute> Attributes => attributes;

        /// <summary>Attributes on members declared directly in the type.</summary>
        public IReadOnlyList<DeclaredAttribute> MemberAttributes => memberAttributes;

        internal List<string> EnumMemberList => enumMembers;

        internal List<DeclaredConst> ConstList => consts;

        internal List<DeclaredAttribute> AttributeList => attributes;

        internal List<DeclaredAttribute> MemberAttributeList => memberAttributes;
    }

    /// <summary>
    /// An index over all project sources: types with their bases, enums with their members, consts with their declared types,
    /// and the attributes on types and members. Sources can be released after Add.
    /// </summary>
    internal sealed class ProjectDeclarations
    {
        private readonly List<DeclaredType> types = new List<DeclaredType>();
        private readonly Dictionary<string, List<DeclaredType>> typesByName = new Dictionary<string, List<DeclaredType>>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<DeclaredConst>> constsByName = new Dictionary<string, List<DeclaredConst>>(StringComparer.Ordinal);

        public IReadOnlyList<DeclaredType> Types => types;

        public int FileCount { get; private set; }

        public void Add(CSharpSource source)
        {
            IReadOnlyList<AttributeSection> sections = AttributeReader.Read(source);
            Add(source, TypeScopeReader.Read(source, sections));
        }

        public void Add(CSharpSource source, IReadOnlyList<TypeScope> scopes)
        {
            FileCount++;
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            foreach (TypeScope scope in scopes)
            {
                DeclaredType type = new DeclaredType(scope, source.Path);
                foreach (AttributeSection section in scope.Sections)
                {
                    foreach (AttributeApplication application in section.Applications)
                    {
                        type.AttributeList.Add(new DeclaredAttribute(application, source));
                    }
                }

                foreach (AttributeSection section in scope.MemberSections)
                {
                    foreach (AttributeApplication application in section.Applications)
                    {
                        type.MemberAttributeList.Add(new DeclaredAttribute(application, source));
                    }
                }

                CSharpBlock block = source.Blocks[scope.Block];
                int end = block.CloseToken >= 0 ? block.CloseToken : tokens.Count;
                if (type.IsEnum)
                {
                    ReadEnumMembers(source, block, end, type);
                }
                else
                {
                    ReadConsts(source, block, end, type);
                }

                types.Add(type);
                AddToIndex(typesByName, type.Name, type);
                foreach (DeclaredConst declared in type.Consts)
                {
                    AddToIndex(constsByName, declared.Name, declared);
                }
            }
        }

        public IReadOnlyList<DeclaredType> FindTypes(string simpleName)
        {
            return simpleName != null && typesByName.TryGetValue(simpleName, out List<DeclaredType> found) ? found : (IReadOnlyList<DeclaredType>)Array.Empty<DeclaredType>();
        }

        public bool IsEnum(string simpleName)
        {
            foreach (DeclaredType type in FindTypes(simpleName))
            {
                if (type.IsEnum)
                {
                    return true;
                }
            }

            return false;
        }

        public bool HasEnumMember(string enumName, string member)
        {
            foreach (DeclaredType type in FindTypes(enumName))
            {
                if (type.IsEnum && type.EnumMemberList.Contains(member))
                {
                    return true;
                }
            }

            return false;
        }

        public IReadOnlyList<DeclaredConst> FindConsts(string name)
        {
            return name != null && constsByName.TryGetValue(name, out List<DeclaredConst> found) ? found : (IReadOnlyList<DeclaredConst>)Array.Empty<DeclaredConst>();
        }

        /// <summary>
        /// A const named 'T.X': declared in a type named T or in one of its project base types. Null when none is, and when types
        /// of that simple name in different namespaces declare it differently, because the lookup cannot tell which one is meant.
        /// </summary>
        public DeclaredConst FindConst(string typeName, string name)
        {
            return FindConst(typeName, name, out bool _);
        }

        private DeclaredConst FindConst(string typeName, string name, out bool ambiguous)
        {
            ambiguous = false;
            HashSet<string> visited = new HashSet<string>(StringComparer.Ordinal);
            Queue<string> pending = new Queue<string>();
            pending.Enqueue(typeName);
            while (pending.Count > 0)
            {
                string current = pending.Dequeue();
                if (current == null || !visited.Add(current))
                {
                    continue;
                }

                DeclaredConst first = null;
                foreach (DeclaredConst declared in FindConsts(name))
                {
                    if (declared.DeclaringType != current)
                    {
                        continue;
                    }

                    if (first == null)
                    {
                        first = declared;
                    }
                    else if (!IsSameConst(first, declared))
                    {
                        ambiguous = true;
                        return null;
                    }
                }

                if (first != null)
                {
                    return first;
                }

                foreach (DeclaredType type in FindTypes(current))
                {
                    foreach (string baseName in type.BaseNames)
                    {
                        pending.Enqueue(baseName);
                    }
                }
            }

            return null;
        }

        // Two declarations give the same constant when their declared types and initializers read the same.
        private static bool IsSameConst(DeclaredConst a, DeclaredConst b)
        {
            if (a.TypeText != b.TypeText || a.Initializer.Count != b.Initializer.Count)
            {
                return false;
            }

            for (int i = 0; i < a.Initializer.Count; i++)
            {
                if (a.Initializer[i].Kind != b.Initializer[i].Kind || a.Initializer[i].Text != b.Initializer[i].Text)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// A bare const name used inside a type: the type itself, its project base types and enclosing types first, then the only
        /// const of that name in the project, or the first when every candidate has the same declared type. Null when the types
        /// on that path share their simple name with other types that declare the const differently.
        /// </summary>
        public DeclaredConst ResolveConst(string containingType, string name)
        {
            string current = containingType;
            HashSet<string> visited = new HashSet<string>(StringComparer.Ordinal);
            while (current != null && visited.Add(current))
            {
                DeclaredConst found = FindConst(current, name, out bool ambiguous);
                if (found != null || ambiguous)
                {
                    return found;
                }

                IReadOnlyList<DeclaredType> candidates = FindTypes(current);
                current = candidates.Count > 0 ? candidates[0].ContainingType : null;
            }

            IReadOnlyList<DeclaredConst> all = FindConsts(name);
            if (all.Count == 0)
            {
                return null;
            }

            foreach (DeclaredConst other in all)
            {
                if (other.TypeText != all[0].TypeText)
                {
                    return null;
                }
            }

            return all[0];
        }

        /// <summary>Project types named like the base types of a type, nearest first, without repeats.</summary>
        public IReadOnlyList<DeclaredType> BaseTypesOf(DeclaredType type)
        {
            List<DeclaredType> result = new List<DeclaredType>();
            HashSet<string> visited = new HashSet<string>(StringComparer.Ordinal) { type.FullName };
            Queue<DeclaredType> pending = new Queue<DeclaredType>();
            pending.Enqueue(type);
            while (pending.Count > 0)
            {
                DeclaredType current = pending.Dequeue();
                foreach (string baseName in current.BaseNames)
                {
                    foreach (DeclaredType candidate in FindTypes(baseName))
                    {
                        if (candidate.Keyword == "interface" || !visited.Add(candidate.FullName))
                        {
                            continue;
                        }

                        result.Add(candidate);
                        pending.Enqueue(candidate);
                    }
                }
            }

            return result;
        }

        private static void AddToIndex<T>(Dictionary<string, List<T>> index, string key, T value)
        {
            if (!index.TryGetValue(key, out List<T> list))
            {
                list = new List<T>();
                index.Add(key, list);
            }

            list.Add(value);
        }

        private static void ReadEnumMembers(CSharpSource source, CSharpBlock block, int end, DeclaredType type)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            bool expectMember = true;
            int depth = 0;
            for (int i = block.OpenToken + 1; i < end; i++)
            {
                CSharpToken token = tokens[i];
                if (token.Block != block.Index)
                {
                    continue;
                }

                if (expectMember && source.IsPunctuation(token, '['))
                {
                    i = BlockHeaders.SkipBalanced(source, i, '[', ']') - 1;
                    continue;
                }

                if (expectMember && token.Kind == CSharpTokenKind.Identifier)
                {
                    type.EnumMemberList.Add(source.IdentifierName(token));
                    expectMember = false;
                    continue;
                }

                if (source.IsPunctuation(token, '(') || source.IsPunctuation(token, '['))
                {
                    depth++;
                }
                else if (source.IsPunctuation(token, ')') || source.IsPunctuation(token, ']'))
                {
                    depth--;
                }
                else if (depth == 0 && source.IsPunctuation(token, ','))
                {
                    expectMember = true;
                }
            }
        }

        private static void ReadConsts(CSharpSource source, CSharpBlock block, int end, DeclaredType type)
        {
            IReadOnlyList<CSharpToken> tokens = source.Tokens;
            for (int i = block.OpenToken + 1; i < end; i++)
            {
                if (tokens[i].Block != block.Index || !source.IsIdentifier(tokens[i], "const"))
                {
                    continue;
                }

                int line = tokens[i].Line;
                int typeStart = i + 1;
                int nameToken = -1;
                int angle = 0;
                for (int k = typeStart; k < end; k++)
                {
                    if (source.IsPunctuation(k, '<'))
                    {
                        angle++;
                    }
                    else if (source.IsPunctuation(k, '>'))
                    {
                        angle--;
                    }
                    else if (angle == 0 && tokens[k].Kind == CSharpTokenKind.Identifier && source.IsPunctuation(k + 1, '='))
                    {
                        nameToken = k;
                        break;
                    }
                    else if (source.IsPunctuation(k, ';'))
                    {
                        break;
                    }
                }

                if (nameToken <= typeStart)
                {
                    continue;
                }

                string typeText = ExpressionText(source, typeStart, nameToken);
                int declarator = nameToken;
                while (declarator < end && tokens[declarator].Kind == CSharpTokenKind.Identifier && source.IsPunctuation(declarator + 1, '='))
                {
                    int valueStart = declarator + 2;
                    int valueEnd = valueStart;
                    int depth = 0;
                    while (valueEnd < end)
                    {
                        if (source.IsPunctuation(valueEnd, '(') || source.IsPunctuation(valueEnd, '[') || source.IsPunctuation(valueEnd, '{'))
                        {
                            depth++;
                        }
                        else if (source.IsPunctuation(valueEnd, ')') || source.IsPunctuation(valueEnd, ']') || source.IsPunctuation(valueEnd, '}'))
                        {
                            depth--;
                        }
                        else if (depth == 0 && (source.IsPunctuation(valueEnd, ',') || source.IsPunctuation(valueEnd, ';')))
                        {
                            break;
                        }

                        valueEnd++;
                    }

                    type.ConstList.Add(new DeclaredConst(type.Name, type.FullName, source.IdentifierName(tokens[declarator]), typeText,
                        ConstantInference.ToExpressionTokens(source, valueStart, valueEnd), source.Path, line));
                    if (valueEnd < end && source.IsPunctuation(valueEnd, ','))
                    {
                        declarator = valueEnd + 1;
                        continue;
                    }

                    i = valueEnd;
                    break;
                }
            }
        }

        private static string ExpressionText(CSharpSource source, int start, int end)
        {
            StringBuilder text = new StringBuilder();
            for (int i = start; i < end; i++)
            {
                CSharpToken token = source.Tokens[i];
                text.Append(token.Kind == CSharpTokenKind.Identifier ? source.IdentifierName(token) : source.TextOf(token));
            }

            return text.ToString();
        }
    }
}