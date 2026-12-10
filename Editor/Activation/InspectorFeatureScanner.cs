using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Object = UnityEngine.Object;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using PD.QuetzInspector.Editor.Utilities;

namespace PD.QuetzInspector.Editor.Activation
{
    /// <summary>
    /// Decides whether an inspector framework has to draw a MonoBehaviour or ScriptableObject type. It walks the type, its base
    /// types, its members and the types it serializes. One instance holds one feature set: Quetz attributes after migration,
    /// or Odin attributes when the golden master is taken before it.
    /// </summary>
    internal sealed class InspectorFeatureScanner
    {
        private const int MaxSerializationDepth = 10;

        private const BindingFlags DeclaredMembers = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public |
            BindingFlags.NonPublic;

        private static readonly string[] nonProjectAssemblyPrefixes =
        {
            "System", "mscorlib", "netstandard", "Microsoft.", "Mono.", "UnityEngine", "UnityEditor", "Unity.", "Sirenix.", "nunit.", "Bee.",
            "PD.QuetzInspector"
        };

        private readonly Func<Type, bool> isFeatureAttribute;
        private readonly HashSet<Type> drawerValueTypes;
        private readonly bool serializeReferenceActivates;
        private readonly Func<Type, bool> isOptedOut;
        private readonly Dictionary<Type, string> hostResults = new Dictionary<Type, string>();
        private readonly Dictionary<(Type, int), string> fieldTypeResults = new Dictionary<(Type, int), string>();
        private readonly HashSet<Type> inProgress = new HashSet<Type>();
        private readonly Dictionary<Assembly, bool> projectAssemblies = new Dictionary<Assembly, bool>();
        private int cycleHits;

        /// <param name="isFeatureAttribute">True for an attribute type that only the framework draws.</param>
        /// <param name="drawerValueTypes">Value types, open generic definitions included, that a framework value drawer targets.</param>
        /// <param name="serializeReferenceActivates">Whether a [SerializeReference] field in project code needs the framework.</param>
        /// <param name="isOptedOut">True for a host type that keeps Unity's default inspector whatever it declares.</param>
        public InspectorFeatureScanner(Func<Type, bool> isFeatureAttribute, IEnumerable<Type> drawerValueTypes, bool serializeReferenceActivates,
            Func<Type, bool> isOptedOut)
        {
            this.isFeatureAttribute = isFeatureAttribute;
            this.drawerValueTypes = new HashSet<Type>(drawerValueTypes);
            this.serializeReferenceActivates = serializeReferenceActivates;
            this.isOptedOut = isOptedOut;
        }

        /// <summary>Whether the MonoBehaviour or ScriptableObject <paramref name="hostType"/> needs the framework, and why.</summary>
        public bool IsNeeded(Type hostType, out string reason)
        {
            if (!hostResults.TryGetValue(hostType, out reason))
            {
                reason = EvaluateHost(hostType);
                hostResults.Add(hostType, reason);
            }

            return reason != null;
        }

        public bool IsProjectCode(Assembly assembly)
        {
            if (projectAssemblies.TryGetValue(assembly, out bool isProject))
            {
                return isProject;
            }

            isProject = !assembly.IsDynamic && !HasNonProjectName(assembly.GetName().Name);
            if (isProject)
            {
                try
                {
                    isProject = PackageInfo.FindForAssembly(assembly) == null;
                }
                catch (Exception)
                {
                    // Assemblies the package manager cannot map are not project code.
                    isProject = false;
                }
            }

            projectAssemblies.Add(assembly, isProject);
            return isProject;
        }

        public static bool IsUnitySerializedField(FieldInfo field)
        {
            if (field.IsStatic || field.IsInitOnly || field.IsLiteral || field.IsDefined(typeof(NonSerializedAttribute), false))
            {
                return false;
            }

            return field.IsPublic || field.IsDefined(typeof(SerializeField), false) || field.IsDefined(typeof(SerializeReference), false);
        }

        public static bool IsInspectableHostType(Type type)
        {
            return type != null && !type.IsAbstract && !type.ContainsGenericParameters &&
                (typeof(MonoBehaviour).IsAssignableFrom(type) || typeof(ScriptableObject).IsAssignableFrom(type));
        }

        /// <summary>Census flag: a serialized array or list whose elements are not Unity objects.</summary>
        public bool HasNonObjectCollections(Type hostType)
        {
            foreach (FieldInfo field in EnumerateSerializedFields(hostType))
            {
                Type element = GetCollectionElementType(field.FieldType);
                if (element != null && !typeof(Object).IsAssignableFrom(element))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Census flag: a serialized nested class whose fresh instance differs from its zeroed state, i.e. has field initializers.</summary>
        public bool HasNestedInitializers(Type hostType)
        {
            foreach (FieldInfo field in EnumerateSerializedFields(hostType))
            {
                Type type = GetCollectionElementType(field.FieldType) ?? field.FieldType;
                if (type.IsClass && !typeof(Object).IsAssignableFrom(type) && type != typeof(string) && IsProjectCode(type.Assembly) &&
                    HasInitializedFields(type))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasNonProjectName(string assemblyName)
        {
            foreach (string prefix in nonProjectAssemblyPrefixes)
            {
                if (assemblyName.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private string EvaluateHost(Type hostType)
        {
            if (isOptedOut(hostType))
            {
                return null;
            }

            for (Type type = hostType; IsBelowUnityBase(type); type = type.BaseType)
            {
                string attribute = FirstFeatureAttribute(type, false);
                if (attribute != null)
                {
                    return $"{TypeLabel(type)} carries [{attribute}]";
                }

                string memberReason = EvaluateDeclaredMembers(type, 1);
                if (memberReason != null)
                {
                    return memberReason;
                }
            }

            return null;
        }

        private string EvaluateDeclaredMembers(Type type, int depth)
        {
            MemberInfo[] members;
            try
            {
                members = type.GetMembers(DeclaredMembers);
            }
            catch (Exception)
            {
                // A type whose members cannot load cannot be drawn by anyone either.
                return null;
            }

            foreach (MemberInfo member in members)
            {
                if (!(member is FieldInfo) && !(member is PropertyInfo) && !(member is MethodInfo))
                {
                    continue;
                }

                string attribute = FirstFeatureAttribute(member, false);
                if (attribute != null)
                {
                    return $"{TypeLabel(type)}.{member.Name} carries [{attribute}]";
                }
            }

            foreach (MemberInfo member in members)
            {
                if (!(member is FieldInfo field) || !IsUnitySerializedField(field))
                {
                    continue;
                }

                if (serializeReferenceActivates && field.IsDefined(typeof(SerializeReference), false) && IsProjectCode(type.Assembly))
                {
                    return $"{TypeLabel(type)}.{field.Name} is [SerializeReference]";
                }

                string fieldReason = EvaluateFieldType(field.FieldType, depth);
                if (fieldReason != null)
                {
                    return $"{TypeLabel(type)}.{field.Name}: {fieldReason}";
                }
            }

            return null;
        }

        private string EvaluateFieldType(Type fieldType, int depth)
        {
            Type type = GetCollectionElementType(fieldType) ?? fieldType;
            if (depth > MaxSerializationDepth || type.IsPrimitive || type.IsEnum || type.IsPointer || type == typeof(string))
            {
                return null;
            }

            if (drawerValueTypes.Contains(type) || (type.IsGenericType && drawerValueTypes.Contains(type.GetGenericTypeDefinition())))
            {
                return $"{TypeLabel(type)} has a value drawer";
            }

            if (typeof(Object).IsAssignableFrom(type))
            {
                string classAttribute = FirstFeatureAttribute(type, true);
                return classAttribute != null ? $"{TypeLabel(type)} carries [{classAttribute}]" : null;
            }

            if (!IsProjectCode(type.Assembly))
            {
                return null;
            }

            // Unity stops serializing at a fixed depth, so a type reached deeper has fewer levels left: its answer is kept per depth, and
            // which host was checked first cannot change what a later one gets.
            if (fieldTypeResults.TryGetValue((type, depth), out string cached))
            {
                return cached;
            }

            if (!inProgress.Add(type))
            {
                cycleHits++;
                return null;
            }

            int cycleHitsBefore = cycleHits;
            string reason = null;
            try
            {
                for (Type level = type; level != null && level != typeof(object) && level != typeof(ValueType); level = level.BaseType)
                {
                    string attribute = FirstFeatureAttribute(level, false);
                    if (attribute != null)
                    {
                        reason = $"{TypeLabel(level)} carries [{attribute}]";
                        break;
                    }

                    reason = EvaluateDeclaredMembers(level, depth + 1);
                    if (reason != null)
                    {
                        break;
                    }
                }
            }
            finally
            {
                inProgress.Remove(type);
            }

            // A negative answer reached through a type still being evaluated may change once that type finishes.
            if (reason != null || cycleHits == cycleHitsBefore)
            {
                fieldTypeResults[(type, depth)] = reason;
            }

            return reason;
        }

        private string FirstFeatureAttribute(MemberInfo member, bool inherit)
        {
            object[] attributes;
            try
            {
                attributes = member.GetCustomAttributes(inherit);
            }
            catch (Exception)
            {
                // Attributes whose types fail to load are not features of any framework.
                return null;
            }

            foreach (object attribute in attributes)
            {
                Type attributeType = attribute.GetType();
                if (isFeatureAttribute(attributeType))
                {
                    return ShortAttributeName(attributeType);
                }
            }

            return null;
        }

        private IEnumerable<FieldInfo> EnumerateSerializedFields(Type hostType)
        {
            for (Type type = hostType; IsBelowUnityBase(type); type = type.BaseType)
            {
                foreach (FieldInfo field in type.GetFields(DeclaredMembers))
                {
                    if (IsUnitySerializedField(field))
                    {
                        yield return field;
                    }
                }
            }
        }

        private static bool HasInitializedFields(Type type)
        {
            object instance;
            try
            {
                instance = Activator.CreateInstance(type, true);
            }
            catch (Exception)
            {
                // Without a usable constructor Unity zeroes the fields too, so nothing is initialized.
                return false;
            }

            for (Type level = type; level != null && level != typeof(object); level = level.BaseType)
            {
                foreach (FieldInfo field in level.GetFields(DeclaredMembers))
                {
                    if (!IsUnitySerializedField(field))
                    {
                        continue;
                    }

                    object value = field.GetValue(instance);
                    object zero = field.FieldType.IsValueType ? Activator.CreateInstance(field.FieldType) : null;
                    if (!Equals(value, zero))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool IsBelowUnityBase(Type type)
        {
            return type != null && type != typeof(MonoBehaviour) && type != typeof(ScriptableObject) && type != typeof(Behaviour) &&
                type != typeof(Component) && type != typeof(Object) && type != typeof(object);
        }

        public static Type GetCollectionElementType(Type type)
        {
            if (type.IsArray)
            {
                return type.GetElementType();
            }

            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            {
                return type.GetGenericArguments()[0];
            }

            return null;
        }

        public static string ShortAttributeName(Type attributeType)
        {
            string name = attributeType.Name;
            return name.EndsWith("Attribute", StringComparison.Ordinal) ? name.Substring(0, name.Length - "Attribute".Length) : name;
        }

        private static string TypeLabel(Type type)
        {
            return TypeNames.Format(type);
        }
    }
}