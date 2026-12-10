using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace PD.QuetzInspector.Migration.Audit
{
    /// <summary>
    /// Resolves the type names the types level records against the loaded assemblies, matched by simple name so a version or key in
    /// the YAML does not matter. Read-only reflection; failures resolve to false.
    /// </summary>
    internal sealed class AuditTypeResolver
    {
        private const string SirenixWord = "Sirenix";
        private const string ClassIdentifierSeparator = "::";
        private const string DllSuffix = ".dll";

        private readonly Dictionary<string, Assembly> assemblies = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
        private readonly List<Assembly> ordered = new List<Assembly>();
        private readonly Dictionary<string, Type> unqualified = new Dictionary<string, Type>(StringComparer.Ordinal);

        public AuditTypeResolver(IEnumerable<Assembly> loaded)
        {
            foreach (Assembly assembly in loaded)
            {
                string name = assembly.GetName().Name;
                if (!string.IsNullOrEmpty(name) && !assemblies.ContainsKey(name))
                {
                    assemblies.Add(name, assembly);
                    ordered.Add(assembly);
                }
            }
        }

        public static AuditTypeResolver FromAppDomain()
        {
            return new AuditTypeResolver(AppDomain.CurrentDomain.GetAssemblies());
        }

        /// <summary>Whether the name mentions Sirenix as a word: an assembly, a namespace or a type starting with it.</summary>
        public static bool NamesSirenix(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }

            int at = name.IndexOf(SirenixWord, StringComparison.Ordinal);
            while (at >= 0)
            {
                if (at == 0 || !IsIdentifierCharacter(name[at - 1]))
                {
                    return true;
                }

                at = name.IndexOf(SirenixWord, at + 1, StringComparison.Ordinal);
            }

            return false;
        }

        public bool Resolve(string kind, string name)
        {
            switch (kind)
            {
                case AuditTypeKinds.ManagedReference:
                    int space = name.IndexOf(' ');
                    return space > 0 && Find(name.Substring(0, space), name.Substring(space + 1).Replace('/', '+')) != null;
                case AuditTypeKinds.ClassIdentifier:
                    int separator = name.IndexOf(ClassIdentifierSeparator, StringComparison.Ordinal);
                    if (separator <= 0)
                    {
                        return false;
                    }

                    string assembly = name.Substring(0, separator);
                    if (assembly.EndsWith(DllSuffix, StringComparison.OrdinalIgnoreCase))
                    {
                        assembly = assembly.Substring(0, assembly.Length - DllSuffix.Length);
                    }

                    return Find(assembly, name.Substring(separator + ClassIdentifierSeparator.Length).Replace('/', '+')) != null;
                case AuditTypeKinds.TypeReference:
                    return FindQualified(name) != null;
                default:
                    return false;
            }
        }

        private static bool IsIdentifierCharacter(char c)
        {
            return char.IsLetterOrDigit(c) || c == '_';
        }

        private static bool IsReflectionFailure(Exception exception)
        {
            return exception is ArgumentException || exception is TypeLoadException || exception is IOException || exception is BadImageFormatException ||
                   exception is TargetInvocationException || exception is NotSupportedException;
        }

        private Type Find(string assemblyName, string typeName)
        {
            if (!assemblies.TryGetValue(assemblyName, out Assembly assembly))
            {
                return null;
            }

            try
            {
                return assembly.GetType(typeName, false);
            }
            catch (Exception exception) when (IsReflectionFailure(exception))
            {
                return null;
            }
        }

        private Type FindQualified(string name)
        {
            try
            {
                return Type.GetType(name, ResolveAssembly, ResolveType, false);
            }
            catch (Exception exception) when (IsReflectionFailure(exception))
            {
                return null;
            }
        }

        private Assembly ResolveAssembly(AssemblyName name)
        {
            return name.Name != null && assemblies.TryGetValue(name.Name, out Assembly assembly) ? assembly : null;
        }

        // A name without an assembly is looked up in every loaded assembly, as Mace's own resolution would find it.
        private Type ResolveType(Assembly assembly, string name, bool ignoreCase)
        {
            if (assembly != null)
            {
                return assembly.GetType(name, false, ignoreCase);
            }

            if (unqualified.TryGetValue(name, out Type cached))
            {
                return cached;
            }

            Type found = null;
            foreach (Assembly candidate in ordered)
            {
                found = candidate.GetType(name, false, ignoreCase);
                if (found != null)
                {
                    break;
                }
            }

            unqualified[name] = found;
            return found;
        }
    }
}