using System;
using System.Collections.Generic;
using System.Reflection;
using PD.QuetzInspector.Migration.CSharp;
using PD.QuetzInspector.Migration.Mapping;

namespace PD.QuetzInspector.Migration.Analysis
{
    /// <summary>
    /// Checks that every parent of a group path such as "Row/Column" is declared as a group in the same type: its own members,
    /// its partial declarations and its project base types. Ids come from every Odin or Quetz group attribute, including Odin's
    /// groups Quetz lacks, so a missing Quetz type is reported once and not again as a missing parent.
    /// </summary>
    internal sealed class GroupPathCheck
    {
        private static readonly string[] FallbackGroupNames =
        {
            "HorizontalGroup", "VerticalGroup", "BoxGroup", "ButtonGroup", "TitleGroup", "FoldoutGroup", "TabGroup", "ToggleGroup", "ShowIfGroup", "HideIfGroup",
            "ResponsiveButtonGroup"
        };

        // Engine and runtime base types that declare no groups; any other base outside project code makes a missing parent a warning.
        private static readonly HashSet<string> KnownExternalBases = new HashSet<string>(StringComparer.Ordinal)
        {
            "Object", "MonoBehaviour", "ScriptableObject", "Component", "Behaviour", "StateMachineBehaviour", "UIBehaviour", "ValueType", "Attribute",
            "PropertyAttribute", "EditorWindow", "Exception"
        };

        private readonly ProjectDeclarations declarations;
        private readonly AttributeCatalog catalog;
        private readonly OdinPublicNames odinNames;
        private readonly HashSet<string> groupNames = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, TypeGroups> cache = new Dictionary<string, TypeGroups>(StringComparer.Ordinal);

        public GroupPathCheck(ProjectDeclarations declarations, AttributeCatalog catalog, OdinPublicNames odinNames)
        {
            this.declarations = declarations;
            this.catalog = catalog;
            this.odinNames = odinNames;
            groupNames.UnionWith(FallbackGroupNames);
            foreach (AttributeShape shape in catalog.Shapes)
            {
                if (shape.IsGroup)
                {
                    groupNames.Add(shape.ShortName);
                }
            }

            foreach (OdinType type in odinNames.Types)
            {
                if (type.Namespace == RewriteMap.AttributesNamespace && type.Name.EndsWith("GroupAttribute", StringComparison.Ordinal))
                {
                    groupNames.Add(type.Name.Substring(0, type.Name.Length - "Attribute".Length));
                }
            }
        }

        public void Check(AnalysisFile file, IReadOnlyList<ResolvedAttribute> attributes, List<MigrationFinding> findings)
        {
            foreach (ResolvedAttribute attribute in attributes)
            {
                if (attribute.IsGuarded || attribute.Shape == null || !attribute.Shape.IsGroup || attribute.ContainingType == null ||
                    attribute.Section.Declaration == DeclarationKind.Type)
                {
                    continue;
                }

                List<GroupArgument> arguments = new List<GroupArgument>();
                for (int i = 0; i < attribute.Application.Arguments.Count; i++)
                {
                    AttributeArgument argument = attribute.Application.Arguments[i];
                    arguments.Add(new GroupArgument(argument.Kind, argument.Name, attribute.Values[i]));
                }

                List<string> ids = new List<string>();
                IdsOf(attribute.Shape.ShortName, arguments, ids, out bool _);
                foreach (string id in ids)
                {
                    CheckParents(file, attribute, id, findings);
                }
            }
        }

        private void CheckParents(AnalysisFile file, ResolvedAttribute attribute, string id, List<MigrationFinding> findings)
        {
            if (id.IndexOf('/') < 0)
            {
                return;
            }

            TypeGroups groups = GroupsOf(attribute.ContainingType);
            for (int slash = id.IndexOf('/'); slash >= 0; slash = id.IndexOf('/', slash + 1))
            {
                string parent = id.Substring(0, slash);
                if (groups.Ids.Contains(parent))
                {
                    continue;
                }

                AttributeApplication application = attribute.Application;
                string message = $"[{attribute.Shape.ShortName}(\"{id}\")] needs the parent group \"{parent}\", which no group attribute of " +
                                 $"{attribute.ContainingType.Name}, its partial declarations or its project base types declares.";
                if (groups.IsUncertain || file.Source.StructureUncertain)
                {
                    findings.Add(file.Warning(MigrationFindingCodes.GroupParentUnverified, MigrationCategories.Attribute,
                        message + " Some of its groups could not be read (a non-constant id or a base type outside project code), so the parent may exist.",
                        application.Line, application.Start));
                }
                else
                {
                    findings.Add(file.Error(MigrationFindingCodes.GroupParentMissing, MigrationCategories.Attribute, message, application.Line, application.Start));
                }
            }
        }

        private TypeGroups GroupsOf(TypeScope scope)
        {
            if (cache.TryGetValue(scope.FullName, out TypeGroups cached))
            {
                return cached;
            }

            TypeGroups groups = new TypeGroups();
            HashSet<string> visited = new HashSet<string>(StringComparer.Ordinal);
            foreach (DeclaredType type in DeclarationsOf(scope.Name, scope.FullName))
            {
                AddType(type, groups, visited);
                foreach (DeclaredType baseType in declarations.BaseTypesOf(type))
                {
                    foreach (DeclaredType part in DeclarationsOf(baseType.Name, baseType.FullName))
                    {
                        AddType(part, groups, visited);
                    }
                }
            }

            cache.Add(scope.FullName, groups);
            return groups;
        }

        private IEnumerable<DeclaredType> DeclarationsOf(string name, string fullName)
        {
            foreach (DeclaredType type in declarations.FindTypes(name))
            {
                if (type.FullName == fullName)
                {
                    yield return type;
                }
            }
        }

        private void AddType(DeclaredType type, TypeGroups groups, HashSet<string> visited)
        {
            if (!visited.Add(type.Path + "|" + type.Line))
            {
                return;
            }

            foreach (string baseName in type.BaseNames)
            {
                if (declarations.FindTypes(baseName).Count == 0 && !IsKnownExternal(baseName))
                {
                    groups.IsUncertain = true;
                }
            }

            AddAttributes(type, type.Attributes, groups);
            AddAttributes(type, type.MemberAttributes, groups);
        }

        private void AddAttributes(DeclaredType type, IReadOnlyList<DeclaredAttribute> attributes, TypeGroups groups)
        {
            foreach (DeclaredAttribute attribute in attributes)
            {
                bool ours = attribute.Qualifier.Length == 0 || attribute.Qualifier == RewriteMap.AttributesNamespace || attribute.Qualifier == RewriteMap.QuetzNamespace;
                if (attribute.IsOdinGuarded || !ours || !groupNames.Contains(attribute.ShortName))
                {
                    continue;
                }

                List<GroupArgument> arguments = new List<GroupArgument>();
                foreach (DeclaredArgument argument in attribute.Arguments)
                {
                    arguments.Add(new GroupArgument(argument.Kind, argument.Name, ConstantInference.Infer(argument.Value, declarations, type.Name)));
                }

                IdsOf(attribute.ShortName, arguments, groups.IdList, out bool unknown);
                groups.IsUncertain |= unknown;
            }
        }

        // The ids an application declares: for a Quetz group its path argument or the default id of the constructor it uses; for
        // an Odin group Quetz lacks, every constant string argument and the first two joined, so its subgroups count as parents.
        private void IdsOf(string shortName, List<GroupArgument> arguments, List<string> ids, out bool unknown)
        {
            unknown = false;
            List<ConstantValue> positional = new List<ConstantValue>();
            ConstantValue named = null;
            foreach (GroupArgument argument in arguments)
            {
                if (argument.Kind == AttributeArgumentKind.Positional)
                {
                    positional.Add(argument.Value);
                }
                else if (argument.Kind == AttributeArgumentKind.NamedParameter && (argument.Name == "group" || argument.Name == "groupId" || argument.Name == "title"))
                {
                    named = argument.Value;
                }
            }

            AttributeShape shape = catalog.Find(RewriteMap.QuetzNamespace, shortName);
            if (shape == null)
            {
                List<string> strings = new List<string>();
                foreach (ConstantValue value in positional)
                {
                    if (value.Kind == ConstantKind.String && value.HasValue)
                    {
                        strings.Add(value.StringValue);
                    }
                    else if (value.Kind == ConstantKind.Unknown || value.Kind == ConstantKind.String)
                    {
                        unknown = true;
                    }
                }

                ids.AddRange(strings);
                if (strings.Count >= 2)
                {
                    ids.Add(strings[0] + "/" + strings[1]);
                }

                return;
            }

            ConstantValue id = named ?? (positional.Count > 0 ? positional[0] : null);
            if (id != null && id.Kind == ConstantKind.String)
            {
                if (id.HasValue)
                {
                    ids.Add(id.StringValue);
                }
                else
                {
                    unknown = true;
                }

                return;
            }

            if (id != null && id.Kind == ConstantKind.Unknown)
            {
                unknown = true;
                return;
            }

            foreach (ConstructorInfo constructor in shape.Constructors)
            {
                string fallback = shape.DefaultGroupId(constructor);
                if (fallback != null)
                {
                    ids.Add(fallback);
                    return;
                }
            }
        }

        private bool IsKnownExternal(string name)
        {
            if (KnownExternalBases.Contains(name) || odinNames.FindTypes(name).Count > 0)
            {
                return true;
            }

            // Interfaces declare no groups; the 'I' prefix convention is the only syntactic hint.
            return name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1]);
        }

        private readonly struct GroupArgument
        {
            public GroupArgument(AttributeArgumentKind kind, string name, ConstantValue value)
            {
                Kind = kind;
                Name = name;
                Value = value;
            }

            public AttributeArgumentKind Kind { get; }

            public string Name { get; }

            public ConstantValue Value { get; }
        }

        private sealed class TypeGroups
        {
            private HashSet<string> ids;

            public List<string> IdList { get; } = new List<string>();

            /// <summary>Built on first use, once every id has been added.</summary>
            public HashSet<string> Ids => ids ??= new HashSet<string>(IdList, StringComparer.Ordinal);

            /// <summary>Some id could not be read, or a base type lies outside project code.</summary>
            public bool IsUncertain { get; set; }
        }
    }
}