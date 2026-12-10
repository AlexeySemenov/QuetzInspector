using System;
using System.Collections.Generic;
using System.Reflection;
using PD.QuetzInspector.Editor.Activation;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Unity
{
    /// <summary>
    /// Unity's drawer choice rebuilt from public reflection only, for the degraded mode of <see cref="UnityInternals"/>: drawers come
    /// from [CustomPropertyDrawer] attributes read through CustomAttributeData, matched on the exact type, a generic definition, base
    /// types when useForChildren is set, and PropertyAttributes on the field. The instances it creates get their attribute and field
    /// through <see cref="UnityInternals.BindDecorator"/> and <see cref="UnityInternals.BindDrawer"/>, as Unity's handler sets them.
    /// </summary>
    internal static class PublicDrawerRegistry
    {
        private const BindingFlags DeclaredFields = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static Dictionary<Type, List<Registration>> registrations;

        /// <summary>The drawer and decorators Unity would use for the property, as far as public reflection can tell.</summary>
        public static UnityDrawerInfo Describe(SerializedProperty property)
        {
            if (!TryGetField(property, out FieldInfo field, out Type valueType))
            {
                return default;
            }

            bool isCollection = property.isArray && property.propertyType != SerializedPropertyType.String;
            bool isElement = property.propertyPath.EndsWith("]", StringComparison.Ordinal);
            List<DecoratorDrawer> decorators = null;
            PropertyDrawer drawer = null;
            bool attributeBound = false;
            int count = 0;
            foreach (PropertyAttribute attribute in SortedAttributes(field))
            {
                Type drawerType = FindDrawerType(attribute.GetType());
                if (drawerType == null)
                {
                    continue;
                }

                if (typeof(DecoratorDrawer).IsAssignableFrom(drawerType))
                {
                    if (!isElement && Create(drawerType) is DecoratorDrawer decorator && UnityInternals.BindDecorator(decorator, attribute))
                    {
                        decorators = decorators ?? new List<DecoratorDrawer>();
                        decorators.Add(decorator);
                    }
                }
                else if (typeof(PropertyDrawer).IsAssignableFrom(drawerType) && !isCollection)
                {
                    count++;
                    if (drawer == null)
                    {
                        drawer = Create(drawerType) as PropertyDrawer;
                        attributeBound = drawer != null;
                        if (drawer != null)
                        {
                            UnityInternals.BindDrawer(drawer, field, attribute);
                        }
                    }
                }
            }

            if (drawer == null && valueType != null)
            {
                Type drawerType = FindDrawerType(valueType);
                if (drawerType != null && typeof(PropertyDrawer).IsAssignableFrom(drawerType))
                {
                    drawer = Create(drawerType) as PropertyDrawer;
                    count = drawer != null ? 1 : 0;
                    if (drawer != null)
                    {
                        UnityInternals.BindDrawer(drawer, field, null);
                    }
                }
            }

            return new UnityDrawerInfo(drawer, drawer != null && UnityInternals.CanDrawInImgui(drawer.GetType()), attributeBound, count, decorators);
        }

        /// <summary>The registered drawer type for <paramref name="type"/>: exact, generic definition, then base types with useForChildren.</summary>
        public static Type FindDrawerType(Type type)
        {
            if (type == null)
            {
                return null;
            }

            EnsureBuilt();
            Type exact = First(type, false);
            if (exact != null)
            {
                return exact;
            }

            if (type.IsGenericType && !type.IsGenericTypeDefinition)
            {
                Type generic = First(type.GetGenericTypeDefinition(), false);
                if (generic != null)
                {
                    return generic;
                }
            }

            for (Type current = type.BaseType; current != null; current = current.BaseType)
            {
                Type inherited = First(current, true);
                if (inherited == null && current.IsGenericType && !current.IsGenericTypeDefinition)
                {
                    inherited = First(current.GetGenericTypeDefinition(), true);
                }

                if (inherited != null)
                {
                    return inherited;
                }
            }

            return null;
        }

        /// <summary>The managed field a property path resolves to from the target's type, and its declared type (element type for an element).</summary>
        public static bool TryGetField(SerializedProperty property, out FieldInfo field, out Type valueType)
        {
            field = null;
            valueType = null;
            UnityEngine.Object target = property.serializedObject.targetObject;
            if (target == null)
            {
                return false;
            }

            Type current = target.GetType();
            string[] segments = property.propertyPath.Split('.');
            for (int i = 0; i < segments.Length; i++)
            {
                string segment = segments[i];
                if (segment == "Array" && i + 1 < segments.Length && segments[i + 1].StartsWith("data[", StringComparison.Ordinal))
                {
                    current = ElementType(current);
                    if (current == null)
                    {
                        return false;
                    }

                    valueType = current;
                    i++;
                    continue;
                }

                FieldInfo found = FindField(current, segment);
                if (found == null)
                {
                    return false;
                }

                field = found;
                current = found.FieldType;
                valueType = current;
            }

            return field != null;
        }

        private static Type ElementType(Type type)
        {
            return InspectorFeatureScanner.GetCollectionElementType(type);
        }

        private static FieldInfo FindField(Type type, string name)
        {
            for (Type current = type; current != null && current != typeof(object); current = current.BaseType)
            {
                FieldInfo field = current.GetField(name, DeclaredFields);
                if (field != null)
                {
                    return field;
                }
            }

            return null;
        }

        private static List<PropertyAttribute> SortedAttributes(FieldInfo field)
        {
            List<PropertyAttribute> attributes = new List<PropertyAttribute>();
            object[] found;
            try
            {
                found = field.GetCustomAttributes(typeof(PropertyAttribute), true);
            }
            catch (Exception exception) when (exception is TypeLoadException || exception is CustomAttributeFormatException)
            {
                return attributes;
            }

            foreach (object item in found)
            {
                if (item is PropertyAttribute attribute)
                {
                    attributes.Add(attribute);
                }
            }

            // Stable: equal orders keep declaration order, as Unity's own sort does.
            List<PropertyAttribute> sorted = new List<PropertyAttribute>(attributes.Count);
            while (attributes.Count > 0)
            {
                int best = 0;
                for (int i = 1; i < attributes.Count; i++)
                {
                    if (attributes[i].order < attributes[best].order)
                    {
                        best = i;
                    }
                }

                sorted.Add(attributes[best]);
                attributes.RemoveAt(best);
            }

            return sorted;
        }

        private static Type First(Type target, bool requireChildren)
        {
            if (!registrations.TryGetValue(target, out List<Registration> list))
            {
                return null;
            }

            foreach (Registration registration in list)
            {
                if (!requireChildren || registration.UseForChildren)
                {
                    return registration.Drawer;
                }
            }

            return null;
        }

        private static object Create(Type drawerType)
        {
            try
            {
                return Activator.CreateInstance(drawerType, true);
            }
            catch (Exception exception) when (exception is MissingMethodException || exception is TargetInvocationException || exception is MemberAccessException ||
                exception is ArgumentException)
            {
                // A drawer Unity could not create either.
                return null;
            }
        }

        private static void EnsureBuilt()
        {
            if (registrations != null)
            {
                return;
            }

            registrations = new Dictionary<Type, List<Registration>>();
            List<Type> drawers = new List<Type>(TypeCache.GetTypesWithAttribute<CustomPropertyDrawer>());
            drawers.Sort((a, b) => string.CompareOrdinal(a.FullName, b.FullName));
            foreach (Type drawer in drawers)
            {
                if (drawer.IsAbstract || !typeof(GUIDrawer).IsAssignableFrom(drawer))
                {
                    continue;
                }

                IList<CustomAttributeData> attributes;
                try
                {
                    attributes = drawer.GetCustomAttributesData();
                }
                catch (Exception exception) when (exception is TypeLoadException || exception is CustomAttributeFormatException)
                {
                    continue;
                }

                foreach (CustomAttributeData data in attributes)
                {
                    if (data.AttributeType != typeof(CustomPropertyDrawer) || data.ConstructorArguments.Count == 0 ||
                        !(data.ConstructorArguments[0].Value is Type target))
                    {
                        continue;
                    }

                    bool useForChildren = data.ConstructorArguments.Count > 1 && data.ConstructorArguments[1].Value is bool flag && flag;
                    if (!registrations.TryGetValue(target, out List<Registration> list))
                    {
                        list = new List<Registration>();
                        registrations.Add(target, list);
                    }

                    list.Add(new Registration(drawer, useForChildren));
                }
            }
        }

        private readonly struct Registration
        {
            public readonly Type Drawer;
            public readonly bool UseForChildren;

            public Registration(Type drawer, bool useForChildren)
            {
                Drawer = drawer;
                UseForChildren = useForChildren;
            }
        }
    }
}