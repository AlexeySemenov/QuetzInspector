using System;
using System.Collections.Generic;
using System.Reflection;

namespace PD.QuetzInspector.Migration.Analysis
{
    /// <summary>A member of a Quetz editor type that code in another assembly can reach: public or protected.</summary>
    internal sealed class QuetzApiMember
    {
        public QuetzApiMember(string name, bool isStatic, bool isOverridable, string accessibility, Type resultType)
        {
            Name = name;
            IsStatic = isStatic;
            IsOverridable = isOverridable;
            Accessibility = accessibility;
            ResultType = resultType;
        }

        public string Name { get; }

        public bool IsStatic { get; }

        /// <summary>Virtual or abstract and not sealed.</summary>
        public bool IsOverridable { get; }

        /// <summary>"public" or "protected": the modifier an override in another assembly must use.</summary>
        public string Accessibility { get; }

        /// <summary>The field or property type, or the method's return type.</summary>
        public Type ResultType { get; }
    }

    /// <summary>The reachable members of one Quetz editor type, its base types included.</summary>
    internal sealed class QuetzApiType
    {
        private readonly Dictionary<string, List<QuetzApiMember>> members = new Dictionary<string, List<QuetzApiMember>>(StringComparer.Ordinal);

        public QuetzApiType(Type type)
        {
            Type = type;
            for (Type current = type; current != null; current = current.BaseType)
            {
                foreach (MemberInfo member in current.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static |
                                                                 BindingFlags.DeclaredOnly))
                {
                    AddMember(member);
                }
            }
        }

        public Type Type { get; }

        /// <summary>The type name with its arity, such as QuetzValueDrawer`1.</summary>
        public string Name => Type.Name;

        public bool HasMember(string name)
        {
            return members.ContainsKey(name);
        }

        public IReadOnlyList<QuetzApiMember> MembersNamed(string name)
        {
            return members.TryGetValue(name, out List<QuetzApiMember> found) ? found : (IReadOnlyList<QuetzApiMember>)Array.Empty<QuetzApiMember>();
        }

        /// <summary>The overridable member of that name nearest to the type, or null.</summary>
        public QuetzApiMember FindOverridable(string name)
        {
            foreach (QuetzApiMember member in MembersNamed(name))
            {
                if (member.IsOverridable)
                {
                    return member;
                }
            }

            return null;
        }

        /// <summary>The type a member access yields when every member of that name agrees on one; null otherwise.</summary>
        public Type ResultTypeOf(string name)
        {
            Type result = null;
            foreach (QuetzApiMember member in MembersNamed(name))
            {
                if (result != null && member.ResultType != result)
                {
                    return null;
                }

                result = member.ResultType;
            }

            return result;
        }

        private void AddMember(MemberInfo member)
        {
            switch (member)
            {
                case MethodInfo method when !method.IsSpecialName:
                    Add(method.Name, method.IsStatic, method, method.ReturnType);
                    break;
                case PropertyInfo property:
                    MethodInfo accessor = Reachable(property.GetGetMethod(true)) ? property.GetGetMethod(true) : property.GetSetMethod(true);
                    if (accessor != null)
                    {
                        Add(property.Name, accessor.IsStatic, accessor, property.PropertyType);
                    }

                    break;
                case FieldInfo field when field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly:
                    AddMember(new QuetzApiMember(field.Name, field.IsStatic, false, field.IsPublic ? "public" : "protected", field.FieldType));
                    break;
                case EventInfo eventInfo:
                    MethodInfo adder = eventInfo.GetAddMethod(true);
                    if (adder != null)
                    {
                        Add(eventInfo.Name, adder.IsStatic, adder, eventInfo.EventHandlerType);
                    }

                    break;
            }
        }

        private void Add(string name, bool isStatic, MethodInfo access, Type resultType)
        {
            if (!Reachable(access))
            {
                return;
            }

            bool overridable = access.IsVirtual && !access.IsFinal;
            AddMember(new QuetzApiMember(name, isStatic, overridable, access.IsPublic ? "public" : "protected", resultType));
        }

        private void AddMember(QuetzApiMember member)
        {
            if (!members.TryGetValue(member.Name, out List<QuetzApiMember> list))
            {
                list = new List<QuetzApiMember>();
                members.Add(member.Name, list);
            }

            list.Add(member);
        }

        private static bool Reachable(MethodInfo method)
        {
            return method != null && (method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly);
        }
    }

    /// <summary>The public editor types of the Quetz editor assembly by name, as reflection sees the installed package.</summary>
    internal sealed class QuetzEditorSurface
    {
        public const string EditorNamespace = "PD.QuetzInspector.Editor";

        private readonly Dictionary<string, QuetzApiType> types = new Dictionary<string, QuetzApiType>(StringComparer.Ordinal);

        public static QuetzEditorSurface Empty { get; } = new QuetzEditorSurface();

        public bool IsLoaded => types.Count > 0;

        public static QuetzEditorSurface Build(Assembly editorAssembly, List<MigrationFinding> findings)
        {
            QuetzEditorSurface surface = new QuetzEditorSurface();
            if (editorAssembly == null)
            {
                return surface;
            }

            try
            {
                foreach (Type type in editorAssembly.GetExportedTypes())
                {
                    if (type.Namespace == EditorNamespace && type.IsClass)
                    {
                        surface.types[type.Name] = new QuetzApiType(type);
                    }
                }
            }
            catch (Exception exception) when (exception is ReflectionTypeLoadException || exception is TypeLoadException || exception is NotSupportedException ||
                                              exception is System.IO.FileNotFoundException)
            {
                findings.Add(MigrationFinding.Error(MigrationFindingCodes.RewriteMapInvalid, MigrationCategories.EditorApi,
                    $"The types of {editorAssembly.GetName().Name} cannot be read, so editor code cannot be checked: {exception.Message}"));
            }

            return surface;
        }

        /// <summary>A type by its reflection name, with the arity for generic types: QuetzEditor, QuetzValueDrawer`1.</summary>
        public QuetzApiType Find(string name)
        {
            return name != null && types.TryGetValue(name, out QuetzApiType type) ? type : null;
        }

        /// <summary>The Quetz type a member access yields, when it is one of the surface's types.</summary>
        public QuetzApiType Find(Type type)
        {
            if (type == null || type.Namespace != EditorNamespace)
            {
                return null;
            }

            return Find(type.Name);
        }
    }
}