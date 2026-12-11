using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Values.ManagedReferences
{
    /// <summary>
    /// The types a managed reference of a field type can hold (Decisions.md, Q37): the field type itself when it is concrete, then every type
    /// TypeCache derives from it; only classes and structs that are not abstract, not generic (open or closed), not UnityEngine.Object and
    /// have a parameterless constructor of any access. [Serializable] is not required. Ordinal by display name; computed when a type popup
    /// opens and cached per field type for the domain, never per frame.
    /// </summary>
    internal static class ManagedReferenceCandidates
    {
        private static readonly Dictionary<Type, Type[]> cache = new Dictionary<Type, Type[]>();

        public static IReadOnlyList<Type> For(Type fieldType)
        {
            if (fieldType == null)
            {
                return Array.Empty<Type>();
            }

            if (cache.TryGetValue(fieldType, out Type[] types))
            {
                return types;
            }

            List<Type> found = new List<Type>();
            if (IsCandidate(fieldType))
            {
                found.Add(fieldType);
            }

            foreach (Type type in TypeCache.GetTypesDerivedFrom(fieldType))
            {
                if (type != fieldType && IsCandidate(type))
                {
                    found.Add(type);
                }
            }

            found.Sort(CompareByDisplayName);
            types = found.ToArray();
            cache.Add(fieldType, types);
            return types;
        }

        /// <summary>The name a type is shown with (Q37): its name, with its declaring types for a nested type, no namespace.</summary>
        public static string DisplayName(Type type)
        {
            if (type == null)
            {
                return string.Empty;
            }

            string name = StripArity(type.Name);
            Type declaring = type.DeclaringType;
            while (declaring != null)
            {
                name = StripArity(declaring.Name) + "." + name;
                declaring = declaring.DeclaringType;
            }

            return name;
        }

        private static bool IsCandidate(Type type)
        {
            if (type.IsAbstract || type.IsInterface || type.IsGenericType || type.ContainsGenericParameters || type.IsPrimitive || type.IsEnum ||
                type.IsPointer || type.IsByRef || type.IsArray || typeof(Object).IsAssignableFrom(type) || typeof(Delegate).IsAssignableFrom(type))
            {
                return false;
            }

            if (!type.IsClass && !type.IsValueType)
            {
                return false;
            }

            // A struct always has a parameterless constructor; a class needs one of any access.
            return type.IsValueType || type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null) != null;
        }

        private static int CompareByDisplayName(Type a, Type b)
        {
            int byName = string.CompareOrdinal(DisplayName(a), DisplayName(b));
            return byName != 0 ? byName : string.CompareOrdinal(a.FullName, b.FullName);
        }

        private static string StripArity(string name)
        {
            int tick = name.IndexOf('`');
            return tick >= 0 ? name.Substring(0, tick) : name;
        }
    }
}