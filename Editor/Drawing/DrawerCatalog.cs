using System;
using System.Collections.Generic;
using System.Reflection;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Utilities;
using UnityEditor;

namespace PD.QuetzInspector.Editor.Drawing
{
    /// <summary>
    /// The project's QuetzDrawer subclasses, discovered once per domain: non-abstract, outside the package's assemblies, with a
    /// parameterless constructor, in full-name order. Activation reads the attribute and value types they target; the drawer chain asks
    /// which of them draw a node (Decisions.md, K13): a value drawer matches the declared type exactly after its open generic arguments are
    /// closed by unifying its QuetzValueDrawer&lt;X&gt; base with that type (a constraint failure is no match); an attribute drawer matches
    /// a node carrying its attribute type, and the two-argument form also the declared type.
    /// </summary>
    internal static class DrawerCatalog
    {
        private static List<Type> drawers;
        private static List<DrawerShape> shapes;
        private static HashSet<Type> targetAttributeTypes;
        private static HashSet<Type> targetValueTypes;
        private static readonly Dictionary<Type, Type> valueDrawers = new Dictionary<Type, Type>();
        private static readonly Dictionary<(Type, Type), Type[]> attributeDrawers = new Dictionary<(Type, Type), Type[]>();

        public static IReadOnlyList<Type> Drawers
        {
            get
            {
                EnsureBuilt();
                return drawers;
            }
        }

        /// <summary>Attribute types a QuetzAttributeDrawer&lt;A&gt; or &lt;A, T&gt; targets.</summary>
        public static IReadOnlyCollection<Type> TargetAttributeTypes
        {
            get
            {
                EnsureBuilt();
                return targetAttributeTypes;
            }
        }

        /// <summary>Value types a QuetzValueDrawer&lt;T&gt; targets; generic definitions for open drawers.</summary>
        public static IReadOnlyCollection<Type> TargetValueTypes
        {
            get
            {
                EnsureBuilt();
                return targetValueTypes;
            }
        }

        public static bool IsPackageAssembly(Assembly assembly)
        {
            return assembly.GetName().Name.StartsWith("PD.QuetzInspector", StringComparison.Ordinal);
        }

        /// <summary>The closed value drawer type for <paramref name="valueType"/>, or null. Two candidates: the first by full name wins.</summary>
        public static Type FindValueDrawer(Type valueType)
        {
            EnsureBuilt();
            if (valueType == null || shapes.Count == 0)
            {
                return null;
            }

            if (valueDrawers.TryGetValue(valueType, out Type found))
            {
                return found;
            }

            foreach (DrawerShape shape in shapes)
            {
                if (shape.Attribute != null || !TryClose(shape.Drawer, shape.Value, valueType, out Type closed))
                {
                    continue;
                }

                if (found == null)
                {
                    found = closed;
                    continue;
                }

                InvokeGuard.LogOnce("value-drawer:" + TypeNames.Format(valueType),
                    $"{TypeNames.Format(valueType)} has more than one value drawer; {TypeNames.Format(found)} draws it and {TypeNames.Format(closed)} is ignored.");
            }

            valueDrawers.Add(valueType, found);
            return found;
        }

        /// <summary>The closed attribute drawer types for one attribute type on a member of <paramref name="valueType"/>, in full-name order.</summary>
        public static Type[] FindAttributeDrawers(Type attributeType, Type valueType)
        {
            EnsureBuilt();
            if (attributeType == null || !targetAttributeTypes.Contains(attributeType))
            {
                return Type.EmptyTypes;
            }

            if (attributeDrawers.TryGetValue((attributeType, valueType), out Type[] found))
            {
                return found;
            }

            List<Type> matches = new List<Type>();
            foreach (DrawerShape shape in shapes)
            {
                if (shape.Attribute == null || shape.Attribute != attributeType)
                {
                    continue;
                }

                if (shape.Value == null)
                {
                    if (!shape.Drawer.ContainsGenericParameters)
                    {
                        matches.Add(shape.Drawer);
                    }

                    continue;
                }

                if (valueType != null && TryClose(shape.Drawer, shape.Value, valueType, out Type closed))
                {
                    matches.Add(closed);
                }
            }

            found = matches.Count == 0 ? Type.EmptyTypes : matches.ToArray();
            attributeDrawers.Add((attributeType, valueType), found);
            return found;
        }

        private static void EnsureBuilt()
        {
            if (drawers != null)
            {
                return;
            }

            drawers = new List<Type>();
            shapes = new List<DrawerShape>();
            targetAttributeTypes = new HashSet<Type>();
            targetValueTypes = new HashSet<Type>();
            foreach (Type drawer in TypeCache.GetTypesDerivedFrom<QuetzDrawer>())
            {
                if (drawer.IsAbstract || drawer.IsInterface || IsPackageAssembly(drawer.Assembly) || drawer.GetConstructor(Type.EmptyTypes) == null)
                {
                    continue;
                }

                drawers.Add(drawer);
            }

            drawers.Sort((a, b) => string.CompareOrdinal(a.FullName, b.FullName));
            foreach (Type drawer in drawers)
            {
                DrawerShape shape = Shape(drawer);
                if (shape == null)
                {
                    continue;
                }

                shapes.Add(shape);
                if (shape.Attribute != null)
                {
                    targetAttributeTypes.Add(shape.Attribute);
                }
                else
                {
                    Type value = shape.Value;
                    targetValueTypes.Add(value.ContainsGenericParameters && value.IsGenericType ? value.GetGenericTypeDefinition() : value);
                }
            }
        }

        /// <summary>What a drawer targets, read from its QuetzValueDrawer or QuetzAttributeDrawer base; null for a plain QuetzDrawer.</summary>
        private static DrawerShape Shape(Type drawer)
        {
            for (Type current = drawer.BaseType; current != null && current != typeof(QuetzDrawer); current = current.BaseType)
            {
                if (!current.IsGenericType)
                {
                    continue;
                }

                Type definition = current.GetGenericTypeDefinition();
                Type[] arguments = current.GetGenericArguments();
                if (definition == typeof(QuetzValueDrawer<>))
                {
                    return new DrawerShape(drawer, null, arguments[0]);
                }

                if (definition == typeof(QuetzAttributeDrawer<,>))
                {
                    return arguments[0].ContainsGenericParameters ? null : new DrawerShape(drawer, arguments[0], arguments[1]);
                }

                if (definition == typeof(QuetzAttributeDrawer<>))
                {
                    return arguments[0].ContainsGenericParameters ? null : new DrawerShape(drawer, arguments[0], null);
                }
            }

            return null;
        }

        /// <summary>Closes <paramref name="drawer"/> so that <paramref name="pattern"/> (its base's type argument) equals <paramref name="concrete"/>.</summary>
        private static bool TryClose(Type drawer, Type pattern, Type concrete, out Type closed)
        {
            closed = null;
            if (!drawer.ContainsGenericParameters)
            {
                if (pattern != concrete)
                {
                    return false;
                }

                closed = drawer;
                return true;
            }

            Type[] parameters = drawer.GetGenericArguments();
            Type[] bound = new Type[parameters.Length];
            if (!Unify(pattern, concrete, parameters, bound))
            {
                return false;
            }

            foreach (Type argument in bound)
            {
                if (argument == null)
                {
                    return false;
                }
            }

            try
            {
                closed = drawer.MakeGenericType(bound);
                return true;
            }
            catch (ArgumentException)
            {
                // A generic constraint the declared type does not meet: not a match.
                return false;
            }
        }

        private static bool Unify(Type pattern, Type concrete, Type[] parameters, Type[] bound)
        {
            if (pattern.IsGenericParameter)
            {
                int index = Array.IndexOf(parameters, pattern);
                if (index < 0)
                {
                    return false;
                }

                if (bound[index] == null)
                {
                    bound[index] = concrete;
                    return true;
                }

                return bound[index] == concrete;
            }

            if (!pattern.ContainsGenericParameters)
            {
                return pattern == concrete;
            }

            if (pattern.IsArray)
            {
                return concrete.IsArray && pattern.GetArrayRank() == concrete.GetArrayRank() && Unify(pattern.GetElementType(), concrete.GetElementType(), parameters, bound);
            }

            if (!pattern.IsGenericType || !concrete.IsGenericType || concrete.ContainsGenericParameters ||
                pattern.GetGenericTypeDefinition() != concrete.GetGenericTypeDefinition())
            {
                return false;
            }

            Type[] patternArguments = pattern.GetGenericArguments();
            Type[] concreteArguments = concrete.GetGenericArguments();
            for (int i = 0; i < patternArguments.Length; i++)
            {
                if (!Unify(patternArguments[i], concreteArguments[i], parameters, bound))
                {
                    return false;
                }
            }

            return true;
        }

        private sealed class DrawerShape
        {
            public readonly Type Drawer;

            /// <summary>The attribute type of an attribute drawer; null for a value drawer.</summary>
            public readonly Type Attribute;

            /// <summary>The value type pattern (may hold the drawer's generic parameters); null for a one-argument attribute drawer.</summary>
            public readonly Type Value;

            public DrawerShape(Type drawer, Type attribute, Type value)
            {
                Drawer = drawer;
                Attribute = attribute;
                Value = value;
            }
        }
    }
}