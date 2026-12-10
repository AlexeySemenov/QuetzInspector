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

        public MethodInfo Method => method;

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