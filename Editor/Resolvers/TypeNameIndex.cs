using System;
using System.Collections.Generic;
using System.Reflection;

namespace PD.QuetzInspector.Editor.Resolvers
{
    /// <summary>
    /// Finds a type by its full name in the loaded assemblies, for an @-expression that starts with a type (UnityEngine.Application.isPlaying).
    /// Hits and misses are cached for the domain; it is reached only while an expression binds, never per frame.
    /// </summary>
    internal static class TypeNameIndex
    {
        private static readonly Dictionary<string, Type> found = new Dictionary<string, Type>(StringComparer.Ordinal);

        public static Type Find(string fullName)
        {
            if (string.IsNullOrEmpty(fullName))
            {
                return null;
            }

            if (found.TryGetValue(fullName, out Type type))
            {
                return type;
            }

            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.IsDynamic)
                {
                    continue;
                }

                try
                {
                    type = assembly.GetType(fullName, false);
                }
                catch (Exception exception) when (exception is ArgumentException || exception is BadImageFormatException || exception is TypeLoadException ||
                    exception is System.IO.FileLoadException || exception is System.IO.FileNotFoundException)
                {
                    type = null;
                }

                if (type != null)
                {
                    break;
                }
            }

            found.Add(fullName, type);
            return type;
        }
    }
}