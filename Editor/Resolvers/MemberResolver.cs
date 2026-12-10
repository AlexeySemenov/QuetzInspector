using System;
using System.Collections.Generic;
using System.Reflection;

namespace PD.QuetzInspector.Editor.Resolvers
{
    /// <summary>A member a condition or callback names: a field, a readable property or a parameterless method, static or instance.</summary>
    internal sealed class ResolvedMember
    {
        private readonly FieldInfo field;
        private readonly PropertyInfo property;
        private readonly MethodInfo method;

        public ResolvedMember(FieldInfo field, PropertyInfo property, MethodInfo method)
        {
            this.field = field;
            this.property = property;
            this.method = method;
        }

        public bool IsStatic => field != null ? field.IsStatic : property != null ? property.GetGetMethod(true).IsStatic : method.IsStatic;

        public FieldInfo Field => field;

        public PropertyInfo Property => property;

        public MethodInfo Method => method;

        /// <summary>The field, the property or the method.</summary>
        public MemberInfo Member => field ?? (MemberInfo)property ?? method;

        /// <summary>The value on <paramref name="instance"/> (null for a static member). Project code: call it inside InvokeGuard.</summary>
        public object Read(object instance)
        {
            object target = IsStatic ? null : instance;
            if (field != null)
            {
                return field.GetValue(target);
            }

            if (property != null)
            {
                return property.GetValue(target, null);
            }

            return method.Invoke(target, null);
        }
    }

    /// <summary>Finds condition and callback members by name on a type and its base types, any access, cached per (type, name).</summary>
    internal static class MemberResolver
    {
        private const BindingFlags Declared = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public |
            BindingFlags.NonPublic;

        private static readonly Dictionary<(Type, string), ResolvedMember> values = new Dictionary<(Type, string), ResolvedMember>();
        private static readonly Dictionary<(Type, string), ResolvedMember> actions = new Dictionary<(Type, string), ResolvedMember>();
        private static readonly Dictionary<(Type, string), MethodInfo[]> methods = new Dictionary<(Type, string), MethodInfo[]>();
        private static readonly Dictionary<Type, Type[]> searchOrders = new Dictionary<Type, Type[]>();

        /// <summary>A field, readable non-indexer property or parameterless non-void method named <paramref name="name"/>.</summary>
        public static bool TryFindValue(Type type, string name, out ResolvedMember member)
        {
            if (type == null || string.IsNullOrEmpty(name))
            {
                member = null;
                return false;
            }

            if (!values.TryGetValue((type, name), out member))
            {
                member = FindValue(type, name);
                values.Add((type, name), member);
            }

            return member != null;
        }

        /// <summary>A parameterless method of any return type named <paramref name="name"/> (OnValueChanged).</summary>
        public static bool TryFindAction(Type type, string name, out ResolvedMember member)
        {
            if (type == null || string.IsNullOrEmpty(name))
            {
                member = null;
                return false;
            }

            if (!actions.TryGetValue((type, name), out member))
            {
                member = FindMethod(type, name, false);
                actions.Add((type, name), member);
            }

            return member != null;
        }

        /// <summary>
        /// The non-generic methods named <paramref name="name"/> on the type and its base types (see <see cref="SearchOrder"/>), any access,
        /// static or instance, any parameters: the declaring type's own methods first, then each base type's (ValidateInput binds by shape,
        /// parameterless calls by name). An override appears once, at the level that declares it.
        /// </summary>
        public static MethodInfo[] FindMethods(Type type, string name)
        {
            if (type == null || string.IsNullOrEmpty(name))
            {
                return Array.Empty<MethodInfo>();
            }

            if (!methods.TryGetValue((type, name), out MethodInfo[] found))
            {
                List<MethodInfo> list = new List<MethodInfo>();
                foreach (Type current in SearchOrder(type))
                {
                    foreach (MethodInfo method in current.GetMethods(Declared))
                    {
                        if (method.Name == name && !method.ContainsGenericParameters && !IsOverriddenBelow(list, method))
                        {
                            list.Add(method);
                        }
                    }
                }

                found = list.ToArray();
                methods.Add((type, name), found);
            }

            return found;
        }

        /// <summary>
        /// The types whose declared members a lookup on <paramref name="type"/> searches, nearest first: the type and its base types; for an
        /// interface, which has no base type, the interface, the interfaces it extends with every interface before the ones it extends, and
        /// object (an expression step typed by an interface). The first match is then the most derived declaration, as in C#, where a member
        /// an interface hides with <c>new</c> stays hidden through every interface extending that one. Between two interfaces that do not
        /// extend each other, where C# would report a name both declare as ambiguous, the one extending more interfaces comes first, then the
        /// ordinal full name. Cached for the domain; reached at bind time only.
        /// </summary>
        public static Type[] SearchOrder(Type type)
        {
            if (!searchOrders.TryGetValue(type, out Type[] order))
            {
                List<Type> list = new List<Type>();
                if (type.IsInterface)
                {
                    list.Add(type);
                    // GetInterfaces has no inheritance order (Mono lists a base interface before the interface extending it, .NET after).
                    Type[] extended = type.GetInterfaces();
                    Array.Sort(extended, ExtendingFirst);
                    list.AddRange(extended);
                    list.Add(typeof(object));
                }
                else
                {
                    for (Type current = type; current != null; current = current.BaseType)
                    {
                        list.Add(current);
                    }
                }

                order = list.ToArray();
                searchOrders.Add(type, order);
            }

            return order;
        }

        /// <summary>
        /// An interface extends strictly more interfaces than any interface it extends, so more extended interfaces first puts every interface
        /// before the ones it extends; the ordinal full name orders the rest the same way on every runtime.
        /// </summary>
        private static int ExtendingFirst(Type a, Type b)
        {
            int byCount = b.GetInterfaces().Length.CompareTo(a.GetInterfaces().Length);
            if (byCount != 0)
            {
                return byCount;
            }

            int byName = string.CompareOrdinal(a.FullName, b.FullName);
            return byName != 0 ? byName : string.CompareOrdinal(a.AssemblyQualifiedName, b.AssemblyQualifiedName);
        }

        private static bool IsOverriddenBelow(List<MethodInfo> nearer, MethodInfo method)
        {
            MethodInfo definition = method.GetBaseDefinition();
            foreach (MethodInfo other in nearer)
            {
                if (other.GetBaseDefinition() == definition && other != method)
                {
                    return true;
                }
            }

            return false;
        }

        private static ResolvedMember FindValue(Type type, string name)
        {
            for (Type current = type; current != null; current = current.BaseType)
            {
                FieldInfo field = current.GetField(name, Declared);
                if (field != null)
                {
                    return new ResolvedMember(field, null, null);
                }

                foreach (PropertyInfo property in current.GetProperties(Declared))
                {
                    if (property.Name == name && property.GetIndexParameters().Length == 0 && property.GetGetMethod(true) != null)
                    {
                        return new ResolvedMember(null, property, null);
                    }
                }
            }

            return FindMethod(type, name, true);
        }

        private static ResolvedMember FindMethod(Type type, string name, bool requireValue)
        {
            for (Type current = type; current != null; current = current.BaseType)
            {
                foreach (MethodInfo method in current.GetMethods(Declared))
                {
                    if (method.Name == name && method.GetParameters().Length == 0 && !method.ContainsGenericParameters &&
                        (!requireValue || method.ReturnType != typeof(void)))
                    {
                        return new ResolvedMember(null, null, method);
                    }
                }
            }

            return null;
        }
    }
}