using System;
using System.Collections.Generic;
using System.Reflection;
using PD.QuetzInspector.Editor.Activation;
using Sirenix.OdinInspector.Editor;
using UnityEditor;

namespace PD.QuetzInspector.OdinBridge
{
    /// <summary>
    /// The Odin side of the type walk: a type needs recording when it carries an Odin attribute, an attribute a project
    /// OdinAttributeDrawer targets, a value type a project OdinValueDrawer targets, or a [SerializeReference] field. It mirrors
    /// what Quetz will activate after migration, so both dumps visit the same objects.
    /// </summary>
    internal static class OdinFeatures
    {
        public static InspectorFeatureScanner CreateScanner()
        {
            HashSet<Type> drawerAttributeTypes = new HashSet<Type>();
            HashSet<Type> drawerValueTypes = new HashSet<Type>();
            foreach (Type drawer in TypeCache.GetTypesDerivedFrom<OdinDrawer>())
            {
                if (IsSirenix(drawer.Assembly))
                {
                    continue;
                }

                for (Type type = drawer.BaseType; type != null; type = type.BaseType)
                {
                    if (!type.IsGenericType)
                    {
                        continue;
                    }

                    Type definition = type.GetGenericTypeDefinition();
                    Type firstArgument = type.GetGenericArguments()[0];
                    if (definition == typeof(OdinValueDrawer<>))
                    {
                        drawerValueTypes.Add(firstArgument.ContainsGenericParameters && firstArgument.IsGenericType ? firstArgument.GetGenericTypeDefinition() : firstArgument);
                        break;
                    }

                    if (definition == typeof(OdinAttributeDrawer<>) || definition == typeof(OdinAttributeDrawer<,>))
                    {
                        drawerAttributeTypes.Add(firstArgument);
                        break;
                    }
                }
            }

            return new InspectorFeatureScanner(type => IsSirenix(type.Assembly) || drawerAttributeTypes.Contains(type), drawerValueTypes, true, _ => false);
        }

        /// <summary>Odin's own types, such as its config assets, are neither recorded nor counted.</summary>
        public static bool IsExcluded(Type type)
        {
            return IsSirenix(type.Assembly);
        }

        public static string Version => OdinInspectorVersion.Version;

        private static bool IsSirenix(Assembly assembly)
        {
            return assembly.GetName().Name.StartsWith("Sirenix.", StringComparison.Ordinal);
        }
    }
}