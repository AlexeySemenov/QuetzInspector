using System;
using System.Collections.Generic;
using System.Reflection;
using PD.QuetzInspector.Editor.Activation;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Utilities;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Tree
{
    /// <summary>
    /// The members of one runtime type that the tree joins to its serialized properties, cached per domain. Fields are found by their
    /// serialized name walking the type chain DeclaredOnly per level, so private base fields resolve (Q07). Buttons are parameterless
    /// methods found by MethodInfo, deduplicated by GetBaseDefinition so an override sits at its base declaration (Decisions.md, K2); a `new` member
    /// that hides a shown base member of the same name takes that member's place, so one name gives one node.
    /// </summary>
    internal sealed class TypeMembers
    {
        private const BindingFlags Declared = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public |
            BindingFlags.NonPublic;

        private static readonly Dictionary<Type, TypeMembers> cache = new Dictionary<Type, TypeMembers>();

        private readonly Dictionary<string, MemberEntry> serializedFields = new Dictionary<string, MemberEntry>(StringComparer.Ordinal);
        private readonly List<MemberEntry> reflected = new List<MemberEntry>();
        private readonly List<MemberEntry> buttons = new List<MemberEntry>();
        private readonly Dictionary<string, MemberEntry> reflectedByName = new Dictionary<string, MemberEntry>(StringComparer.Ordinal);
        private readonly Dictionary<string, MemberEntry> buttonsByName = new Dictionary<string, MemberEntry>(StringComparer.Ordinal);

        private TypeMembers(Type type)
        {
            Type = type;
            Build(type);
        }

        public Type Type { get; }

        /// <summary>[ShowInInspector] fields (the root skips those the iterator yields) and readable non-indexer [ShowInInspector] properties.</summary>
        public IReadOnlyList<MemberEntry> Reflected => reflected;

        /// <summary>Parameterless methods carrying ShowInInspectorAttribute (Button derives from it) or ButtonGroupAttribute.</summary>
        public IReadOnlyList<MemberEntry> Buttons => buttons;

        public static TypeMembers Get(Type type)
        {
            if (!cache.TryGetValue(type, out TypeMembers members))
            {
                members = new TypeMembers(type);
                cache.Add(type, members);
            }

            return members;
        }

        public bool TryGetSerializedField(string name, out MemberEntry entry)
        {
            return serializedFields.TryGetValue(name, out entry);
        }

        /// <summary>The entry for a native serialized child that has no managed field (RectOffset's m_Left and the like).</summary>
        public static MemberEntry CreateNative(string name, string displayName, Type valueType, int iteratorIndex)
        {
            return new MemberEntry
            {
                Member = null,
                Name = name,
                Category = MemberCategory.Field,
                InheritanceDepth = 0,
                DeclarationOrder = iteratorIndex,
                Order = 0f,
                Attributes = Array.Empty<Attribute>(),
                ValueType = valueType,
                IsUnitySerialized = true,
                NiceName = displayName
            };
        }

        /// <summary>Attributes in declaration order, then the declared value type's class-level attributes (inherit: true).</summary>
        public static Attribute[] CollectAttributes(MemberInfo member, Type valueType)
        {
            List<Attribute> attributes = new List<Attribute>();
            AddAttributes(attributes, member, false);
            if (valueType != null)
            {
                AddAttributes(attributes, valueType, true);
            }

            return attributes.ToArray();
        }

        /// <summary>A type's class-level attributes (inherit: true), as a member of that type gets them after its own.</summary>
        public static Attribute[] TypeAttributes(Type type)
        {
            List<Attribute> attributes = new List<Attribute>();
            AddAttributes(attributes, type, true);
            return attributes.ToArray();
        }

        private static void AddAttributes(List<Attribute> output, MemberInfo member, bool inherit)
        {
            object[] found;
            try
            {
                found = member.GetCustomAttributes(inherit);
            }
            catch (Exception exception) when (exception is TypeLoadException || exception is CustomAttributeFormatException || exception is InvalidOperationException)
            {
                // Attributes whose types fail to load are not drawn by anyone.
                return;
            }

            foreach (object item in found)
            {
                if (item is Attribute attribute)
                {
                    output.Add(attribute);
                }
            }
        }

        private void Build(Type type)
        {
            List<Type> chain = new List<Type>();
            for (Type current = type; IsBelowBase(current); current = current.BaseType)
            {
                chain.Add(current);
            }

            chain.Reverse();
            HashSet<MethodInfo> seenMethods = new HashSet<MethodInfo>();
            HashSet<MethodInfo> seenGetters = new HashSet<MethodInfo>();
            for (int depth = 0; depth < chain.Count; depth++)
            {
                Type level = chain[depth];
                AddFields(level, depth);
                AddProperties(level, depth, seenGetters);
                AddMethods(level, depth, seenMethods);
            }
        }

        private void AddFields(Type level, int depth)
        {
            FieldInfo[] fields;
            try
            {
                fields = level.GetFields(Declared);
            }
            catch (Exception exception) when (exception is TypeLoadException || exception is ReflectionTypeLoadException)
            {
                return;
            }

            foreach (FieldInfo field in fields)
            {
                bool serialized = InspectorFeatureScanner.IsUnitySerializedField(field);
                bool shown = field.IsDefined(typeof(ShowInInspectorAttribute), false);
                if (!serialized && !shown)
                {
                    continue;
                }

                MemberEntry entry = CreateEntry(field, field.FieldType, MemberCategory.Field, depth);
                entry.IsUnitySerialized = serialized;
                entry.IsStatic = field.IsStatic;
                entry.IsGetOnly = field.IsInitOnly || field.IsLiteral;
                if (serialized && !serializedFields.ContainsKey(field.Name))
                {
                    serializedFields.Add(field.Name, entry);
                }

                if (shown)
                {
                    AddShown(reflected, reflectedByName, entry);
                }
            }
        }

        private void AddProperties(Type level, int depth, HashSet<MethodInfo> seenGetters)
        {
            PropertyInfo[] properties;
            try
            {
                properties = level.GetProperties(Declared);
            }
            catch (Exception exception) when (exception is TypeLoadException || exception is ReflectionTypeLoadException)
            {
                return;
            }

            foreach (PropertyInfo property in properties)
            {
                if (!property.IsDefined(typeof(ShowInInspectorAttribute), false) || property.GetIndexParameters().Length > 0)
                {
                    continue;
                }

                MethodInfo getter = property.GetGetMethod(true);
                if (getter == null)
                {
                    continue;
                }

                if (!seenGetters.Add(getter.GetBaseDefinition()))
                {
                    continue;
                }

                MemberEntry entry = CreateEntry(property, property.PropertyType, MemberCategory.Property, depth);
                entry.IsStatic = getter.IsStatic;
                entry.IsGetOnly = property.GetSetMethod(true) == null;
                AddShown(reflected, reflectedByName, entry);
            }
        }

        private void AddMethods(Type level, int depth, HashSet<MethodInfo> seenMethods)
        {
            MethodInfo[] methods;
            try
            {
                methods = level.GetMethods(Declared);
            }
            catch (Exception exception) when (exception is TypeLoadException || exception is ReflectionTypeLoadException)
            {
                return;
            }

            foreach (MethodInfo method in methods)
            {
                if (method.IsSpecialName || (!method.IsDefined(typeof(ShowInInspectorAttribute), false) && !method.IsDefined(typeof(ButtonGroupAttribute), false)))
                {
                    continue;
                }

                if (method.GetParameters().Length > 0 || method.ContainsGenericParameters)
                {
                    InvokeGuard.LogOnce("button:" + TypeNames.Format(level) + "." + method.Name,
                        $"{TypeNames.Format(level)}.{method.Name} takes parameters; Quetz draws buttons for parameterless methods only.");
                    continue;
                }

                if (!seenMethods.Add(method.GetBaseDefinition()))
                {
                    continue;
                }

                MemberEntry entry = CreateEntry(method, null, MemberCategory.Method, depth);
                entry.IsStatic = method.IsStatic;
                AddShown(buttons, buttonsByName, entry);
            }
        }

        /// <summary>
        /// Adds a shown member, or lets it take the place of the shown base member it hides (Decisions.md, K2): the entry keeps the base declaration's
        /// depth, order and category and is bound to the derived member, whose attributes now apply. A private base member is not hidden in
        /// C#, so both stay.
        /// </summary>
        private static void AddShown(List<MemberEntry> entries, Dictionary<string, MemberEntry> byName, MemberEntry entry)
        {
            if (byName.TryGetValue(entry.Name, out MemberEntry hidden) && hidden.InheritanceDepth < entry.InheritanceDepth && !hidden.IsUnitySerialized &&
                !entry.IsUnitySerialized && IsVisibleToDerived(hidden.Member, entry.Member.DeclaringType))
            {
                hidden.Member = entry.Member;
                hidden.Attributes = entry.Attributes;
                hidden.ValueType = entry.ValueType;
                hidden.IsStatic = entry.IsStatic;
                hidden.IsGetOnly = entry.IsGetOnly;
                hidden.Order = entry.Order;
                hidden.NiceName = entry.NiceName;
                return;
            }

            byName[entry.Name] = entry;
            entries.Add(entry);
        }

        /// <summary>Whether a member declared on a base type can be hidden by a member of <paramref name="derived"/>: anything but private or another assembly's internal.</summary>
        private static bool IsVisibleToDerived(MemberInfo member, Type derived)
        {
            switch (member)
            {
                case MethodBase method:
                    return IsVisible(method.IsPublic, method.IsFamily, method.IsFamilyOrAssembly, method.IsAssembly || method.IsFamilyAndAssembly, method, derived);
                case FieldInfo field:
                    return IsVisible(field.IsPublic, field.IsFamily, field.IsFamilyOrAssembly, field.IsAssembly || field.IsFamilyAndAssembly, field, derived);
                case PropertyInfo property:
                    return IsVisibleToDerived(property.GetGetMethod(true), derived) || IsVisibleToDerived(property.GetSetMethod(true), derived);
                default:
                    return false;
            }
        }

        private static bool IsVisible(bool isPublic, bool isFamily, bool isFamilyOrAssembly, bool isAssembly, MemberInfo member, Type derived)
        {
            return isPublic || isFamily || isFamilyOrAssembly || (isAssembly && derived != null && member.DeclaringType?.Assembly == derived.Assembly);
        }

        private static MemberEntry CreateEntry(MemberInfo member, Type valueType, MemberCategory category, int depth)
        {
            Attribute[] attributes = CollectAttributes(member, valueType);
            MemberEntry entry = new MemberEntry
            {
                Member = member,
                Name = member.Name,
                Category = category,
                InheritanceDepth = depth,
                DeclarationOrder = member.MetadataToken,
                Attributes = attributes,
                ValueType = valueType,
                NiceName = LabelRules.Nicify(member.Name)
            };

            PropertyOrderAttribute order = MemberOrder(member);
            entry.Order = order != null ? order.Order : 0f;
            return entry;
        }

        private static PropertyOrderAttribute MemberOrder(MemberInfo member)
        {
            try
            {
                return (PropertyOrderAttribute)Attribute.GetCustomAttribute(member, typeof(PropertyOrderAttribute), false);
            }
            catch (Exception exception) when (exception is TypeLoadException || exception is CustomAttributeFormatException || exception is AmbiguousMatchException)
            {
                return null;
            }
        }

        /// <summary>Types whose members Quetz draws: everything below the Unity and .NET bases.</summary>
        public static bool IsBelowBase(Type type)
        {
            return type != null && type != typeof(object) && type != typeof(ValueType) && type != typeof(MonoBehaviour) && type != typeof(ScriptableObject) &&
                type != typeof(Behaviour) && type != typeof(Component) && type != typeof(Object);
        }
    }
}