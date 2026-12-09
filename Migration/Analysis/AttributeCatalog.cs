using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

namespace PD.QuetzInspector.Migration.Analysis
{
    /// <summary>A Quetz attribute type as overload resolution and the usage checks see it: constructors, settable members and usage.</summary>
    internal sealed class AttributeShape
    {
        private static readonly string[] GroupIdParameterNames = { "group", "groupId", "title", "path" };

        private readonly List<ConstructorInfo> constructors;
        private readonly Dictionary<string, Type> namedMembers;
        private readonly Dictionary<ConstructorInfo, string> defaultGroupIds = new Dictionary<ConstructorInfo, string>();

        public AttributeShape(Type type, bool isGroup)
        {
            Type = type;
            ShortName = type.Name.EndsWith("Attribute", StringComparison.Ordinal) ? type.Name.Substring(0, type.Name.Length - "Attribute".Length) : type.Name;
            IsGroup = isGroup;
            constructors = new List<ConstructorInfo>(type.GetConstructors(BindingFlags.Public | BindingFlags.Instance));
            constructors.Sort((a, b) => a.GetParameters().Length.CompareTo(b.GetParameters().Length));
            namedMembers = ReadNamedMembers(type);
            AttributeUsageAttribute usage = type.GetCustomAttribute<AttributeUsageAttribute>(true);
            ValidOn = usage != null ? usage.ValidOn : AttributeTargets.All;
            AllowMultiple = usage != null && usage.AllowMultiple;
            if (isGroup)
            {
                foreach (ConstructorInfo constructor in constructors)
                {
                    if (GroupIdParameter(constructor) < 0)
                    {
                        defaultGroupIds[constructor] = CreateDefaultGroupId(type, constructor);
                    }
                }
            }
        }

        public Type Type { get; }

        public string Namespace => Type.Namespace ?? string.Empty;

        /// <summary>The type name without the Attribute suffix.</summary>
        public string ShortName { get; }

        public IReadOnlyList<ConstructorInfo> Constructors => constructors;

        /// <summary>Public instance fields that are neither readonly nor const, and properties with a public getter and setter.</summary>
        public IReadOnlyDictionary<string, Type> NamedMembers => namedMembers;

        public AttributeTargets ValidOn { get; }

        public bool AllowMultiple { get; }

        /// <summary>Derives from PropertyGroupAttribute: its first argument is a group path.</summary>
        public bool IsGroup { get; }

        /// <summary>The index of the parameter that takes the group path, or -1 when the constructor has none.</summary>
        public static int GroupIdParameter(ConstructorInfo constructor)
        {
            ParameterInfo[] parameters = constructor.GetParameters();
            return parameters.Length > 0 && parameters[0].ParameterType == typeof(string) && Array.IndexOf(GroupIdParameterNames, parameters[0].Name) >= 0 ? 0 : -1;
        }

        /// <summary>
        /// The group id a constructor uses when the application passes none: the id parameter's default value, or, for a
        /// constructor without an id parameter, the id the attribute sets itself. Null when it cannot be known.
        /// </summary>
        public string DefaultGroupId(ConstructorInfo constructor)
        {
            int index = GroupIdParameter(constructor);
            if (index >= 0)
            {
                ParameterInfo parameter = constructor.GetParameters()[index];
                return parameter.HasDefaultValue ? parameter.DefaultValue as string : null;
            }

            return defaultGroupIds.TryGetValue(constructor, out string id) ? id : null;
        }

        public string DescribeConstructors()
        {
            List<string> descriptions = new List<string>(constructors.Count);
            foreach (ConstructorInfo constructor in constructors)
            {
                descriptions.Add(Describe(constructor));
            }

            return descriptions.Count > 0 ? string.Join(", ", descriptions) : "no public constructor";
        }

        public string DescribeNamedMembers()
        {
            List<string> names = new List<string>(namedMembers.Keys);
            names.Sort(StringComparer.Ordinal);
            return names.Count > 0 ? string.Join(", ", names) : "none";
        }

        public string Describe(ConstructorInfo constructor)
        {
            StringBuilder text = new StringBuilder(ShortName).Append('(');
            ParameterInfo[] parameters = constructor.GetParameters();
            for (int i = 0; i < parameters.Length; i++)
            {
                text.Append(i > 0 ? ", " : string.Empty).Append(ImplicitConversions.Describe(parameters[i].ParameterType)).Append(' ').Append(parameters[i].Name);
                if (parameters[i].HasDefaultValue)
                {
                    text.Append(" = ").Append(DescribeDefault(parameters[i].DefaultValue));
                }
            }

            return text.Append(')').ToString();
        }

        private static string DescribeDefault(object value)
        {
            switch (value)
            {
                case null:
                    return "null";
                case string text:
                    return "\"" + text + "\"";
                case bool flag:
                    return flag ? "true" : "false";
                case IFormattable formattable:
                    return formattable.ToString(null, System.Globalization.CultureInfo.InvariantCulture);
                default:
                    return value.ToString();
            }
        }

        private static Dictionary<string, Type> ReadNamedMembers(Type type)
        {
            Dictionary<string, Type> members = new Dictionary<string, Type>(StringComparer.Ordinal);
            foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!field.IsInitOnly && !field.IsLiteral)
                {
                    members[field.Name] = field.FieldType;
                }
            }

            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.GetIndexParameters().Length == 0 && property.GetGetMethod() != null && property.GetSetMethod() != null)
                {
                    members[property.Name] = property.PropertyType;
                }
            }

            return members;
        }

        private static string CreateDefaultGroupId(Type type, ConstructorInfo constructor)
        {
            ParameterInfo[] parameters = constructor.GetParameters();
            object[] arguments = new object[parameters.Length];
            for (int i = 0; i < parameters.Length; i++)
            {
                if (!parameters[i].HasDefaultValue)
                {
                    return null;
                }

                arguments[i] = parameters[i].DefaultValue;
            }

            FieldInfo groupId = type.GetField("GroupID", BindingFlags.Public | BindingFlags.Instance);
            if (groupId == null || groupId.FieldType != typeof(string))
            {
                return null;
            }

            try
            {
                return groupId.GetValue(constructor.Invoke(arguments)) as string;
            }
            catch (Exception exception) when (exception is TargetInvocationException || exception is ArgumentException || exception is MemberAccessException)
            {
                // A reflection boundary: an attribute whose default constructor cannot run simply has no known default id.
                return null;
            }
        }
    }

    /// <summary>
    /// The Quetz attribute types and public type names, read by reflection from the package assemblies, so the check always
    /// matches the package that is installed.
    /// </summary>
    internal sealed class AttributeCatalog
    {
        public const string GroupBaseTypeName = "PropertyGroupAttribute";

        private readonly Dictionary<string, AttributeShape> shapes = new Dictionary<string, AttributeShape>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<Type>> publicTypes = new Dictionary<string, List<Type>>(StringComparer.Ordinal);

        public IReadOnlyCollection<AttributeShape> Shapes => shapes.Values;

        public int PublicTypeCount => publicTypes.Count;

        /// <summary>Reads the attribute types of the runtime assembly and the public types of both assemblies; the editor assembly may be null.</summary>
        public static AttributeCatalog Build(Assembly runtimeAssembly, Assembly editorAssembly, List<MigrationFinding> findings)
        {
            AttributeCatalog catalog = new AttributeCatalog();
            foreach (Assembly assembly in new[] { runtimeAssembly, editorAssembly })
            {
                if (assembly == null)
                {
                    continue;
                }

                Type[] types;
                try
                {
                    types = assembly.GetExportedTypes();
                }
                catch (Exception exception) when (exception is ReflectionTypeLoadException || exception is TypeLoadException || exception is NotSupportedException)
                {
                    findings.Add(MigrationFinding.Error(MigrationFindingCodes.RewriteMapInvalid, MigrationCategories.Attribute,
                        $"The types of {assembly.GetName().Name} cannot be read, so attribute usages cannot be checked: {exception.Message}"));
                    continue;
                }

                foreach (Type type in types)
                {
                    string key = Key(type.Namespace, StripArity(type.Name));
                    if (!catalog.publicTypes.TryGetValue(key, out List<Type> sameName))
                    {
                        sameName = new List<Type>();
                        catalog.publicTypes.Add(key, sameName);
                    }

                    sameName.Add(type);
                    if (!type.IsAbstract && typeof(Attribute).IsAssignableFrom(type))
                    {
                        AttributeShape shape = new AttributeShape(type, DerivesFromGroup(type));
                        catalog.shapes[Key(shape.Namespace, shape.ShortName)] = shape;
                    }
                }
            }

            return catalog;
        }

        /// <summary>The attribute of a namespace by its name without the Attribute suffix.</summary>
        public AttributeShape Find(string ns, string shortName)
        {
            return shapes.TryGetValue(Key(ns, shortName), out AttributeShape shape) ? shape : null;
        }

        /// <summary>A public type of that simple name in the namespace, of any generic arity.</summary>
        public bool TryGetPublicType(string ns, string name, out Type type)
        {
            type = publicTypes.TryGetValue(Key(ns, name), out List<Type> sameName) ? sameName[0] : null;
            return type != null;
        }

        /// <summary>The public type of that simple name and generic arity in the namespace; arity -1 accepts any.</summary>
        public bool TryGetPublicType(string ns, string name, int arity, out Type type)
        {
            type = null;
            if (!publicTypes.TryGetValue(Key(ns, name), out List<Type> sameName))
            {
                return false;
            }

            foreach (Type candidate in sameName)
            {
                if (arity < 0 || ArityOf(candidate) == arity)
                {
                    type = candidate;
                    return true;
                }
            }

            return false;
        }

        public bool HasPublicType(string ns, string name)
        {
            return publicTypes.ContainsKey(Key(ns, name));
        }

        /// <summary>The generic arities Quetz declares under that simple name, such as "X&lt;T&gt;", for messages.</summary>
        public string DescribePublicTypes(string ns, string name)
        {
            if (!publicTypes.TryGetValue(Key(ns, name), out List<Type> sameName))
            {
                return name;
            }

            List<string> forms = new List<string>();
            foreach (Type type in sameName)
            {
                int arity = ArityOf(type);
                Type[] parameters = type.GetGenericArguments();
                List<string> names = new List<string>();
                for (int i = parameters.Length - arity; i < parameters.Length; i++)
                {
                    names.Add(parameters[i].Name);
                }

                forms.Add(arity == 0 ? name : name + "<" + string.Join(", ", names) + ">");
            }

            return string.Join(" and ", forms);
        }

        /// <summary>The number of type parameters a type's own name declares: 1 for "X`1", 0 for a type without them.</summary>
        public static int ArityOf(Type type)
        {
            int tick = type.Name.IndexOf('`');
            return tick >= 0 && int.TryParse(type.Name.Substring(tick + 1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture,
                out int arity)
                ? arity
                : 0;
        }

        public static string StripArity(string name)
        {
            int tick = name.IndexOf('`');
            return tick >= 0 ? name.Substring(0, tick) : name;
        }

        private static string Key(string ns, string name)
        {
            return (ns ?? string.Empty) + "." + name;
        }

        private static bool DerivesFromGroup(Type type)
        {
            for (Type current = type.BaseType; current != null; current = current.BaseType)
            {
                if (current.Name == GroupBaseTypeName)
                {
                    return true;
                }
            }

            return false;
        }
    }
}