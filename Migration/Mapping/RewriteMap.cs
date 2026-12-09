using System;
using System.Collections.Generic;
using System.Reflection;

namespace PD.QuetzInspector.Migration.Mapping
{
    /// <summary>A Sirenix namespace and the Quetz namespace it becomes.</summary>
    internal sealed class NamespaceRule
    {
        public NamespaceRule(string source, string target)
        {
            Source = source;
            Target = target;
            SourceSegments = source.Split('.');
        }

        public string Source { get; }

        public string Target { get; }

        public IReadOnlyList<string> SourceSegments { get; }
    }

    /// <summary>A Sirenix type and the Quetz type it becomes; both namespaces are mapped by a NamespaceRule.</summary>
    internal sealed class TypeRule
    {
        public TypeRule(string sourceNamespace, string sourceName, string targetNamespace, string targetName)
        {
            SourceNamespace = sourceNamespace;
            SourceName = sourceName;
            TargetNamespace = targetNamespace;
            TargetName = targetName;
        }

        public string SourceNamespace { get; }

        public string SourceName { get; }

        public string TargetNamespace { get; }

        public string TargetName { get; }

        public string SourceFullName => SourceNamespace + "." + SourceName;

        public string TargetFullName => TargetNamespace + "." + TargetName;
    }

    /// <summary>An attribute that has no Quetz counterpart and is removed with its section or list element.</summary>
    internal sealed class RemovedAttributeRule
    {
        public RemovedAttributeRule(string sourceNamespace, string shortName)
        {
            SourceNamespace = sourceNamespace;
            ShortName = shortName;
        }

        public string SourceNamespace { get; }

        /// <summary>The name without the "Attribute" suffix.</summary>
        public string ShortName { get; }
    }

    /// <summary>
    /// What the code transfer renames, as data. Anything Sirenix outside this map is left in place and reported by Analyze.
    /// </summary>
    internal static class RewriteMap
    {
        public const int Version = 1;

        public const string RootNamespace = "Sirenix";
        public const string AttributesNamespace = "Sirenix.OdinInspector";
        public const string OdinEditorNamespace = "Sirenix.OdinInspector.Editor";
        public const string UtilitiesEditorNamespace = "Sirenix.Utilities.Editor";
        public const string QuetzNamespace = "PD.QuetzInspector";
        public const string QuetzEditorNamespace = "PD.QuetzInspector.Editor";

        private static readonly NamespaceRule[] NamespaceRules =
        {
            new NamespaceRule(AttributesNamespace, QuetzNamespace),
            new NamespaceRule(OdinEditorNamespace, QuetzEditorNamespace),
            new NamespaceRule(UtilitiesEditorNamespace, QuetzEditorNamespace)
        };

        private static readonly TypeRule[] TypeRules =
        {
            new TypeRule(OdinEditorNamespace, "OdinEditor", QuetzEditorNamespace, "QuetzEditor"),
            new TypeRule(OdinEditorNamespace, "OdinValueDrawer", QuetzEditorNamespace, "QuetzValueDrawer"),
            new TypeRule(OdinEditorNamespace, "OdinAttributeDrawer", QuetzEditorNamespace, "QuetzAttributeDrawer"),
            new TypeRule(UtilitiesEditorNamespace, "SirenixEditorGUI", QuetzEditorNamespace, "QuetzEditorGUI")
        };

        private static readonly RemovedAttributeRule[] RemovedAttributeRules =
        {
            new RemovedAttributeRule(OdinEditorNamespace, "OdinDrawer")
        };

        public static IReadOnlyList<NamespaceRule> Namespaces => NamespaceRules;

        public static IReadOnlyList<TypeRule> EditorTypes => TypeRules;

        public static IReadOnlyList<RemovedAttributeRule> RemovedAttributes => RemovedAttributeRules;

        public static NamespaceRule FindNamespace(string sourceNamespace)
        {
            foreach (NamespaceRule rule in NamespaceRules)
            {
                if (rule.Source == sourceNamespace)
                {
                    return rule;
                }
            }

            return null;
        }

        public static TypeRule FindType(string sourceNamespace, string sourceName)
        {
            foreach (TypeRule rule in TypeRules)
            {
                if (rule.SourceNamespace == sourceNamespace && rule.SourceName == sourceName)
                {
                    return rule;
                }
            }

            return null;
        }

        /// <summary>The rules for a type name written without a qualifier, whatever namespace imports it.</summary>
        public static TypeRule FindTypeByName(string sourceName)
        {
            foreach (TypeRule rule in TypeRules)
            {
                if (rule.SourceName == sourceName)
                {
                    return rule;
                }
            }

            return null;
        }

        /// <summary>The removal rule for an attribute name with or without the "Attribute" suffix.</summary>
        public static RemovedAttributeRule FindRemovedAttribute(string shortName)
        {
            foreach (RemovedAttributeRule rule in RemovedAttributeRules)
            {
                if (rule.ShortName == shortName)
                {
                    return rule;
                }
            }

            return null;
        }

        /// <summary>
        /// Checks by reflection over the loaded assemblies that every target namespace and type exists. Run inside the editor,
        /// where the package assemblies are loaded; adds an error finding per missing target.
        /// </summary>
        public static bool Validate(List<MigrationFinding> findings)
        {
            HashSet<string> namespaces = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> typeNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                string name = assembly.GetName().Name;
                if (name != QuetzNamespace && name != QuetzEditorNamespace)
                {
                    continue;
                }

                Type[] exported;
                try
                {
                    exported = assembly.GetExportedTypes();
                }
                catch (Exception exception)
                {
                    findings.Add(MigrationFinding.Error(MigrationFindingCodes.RewriteMapInvalid, MigrationCategories.Sirenix,
                        $"Could not read the types of {name}: {exception.Message}"));
                    return false;
                }

                foreach (Type type in exported)
                {
                    if (type.Namespace != null)
                    {
                        namespaces.Add(type.Namespace);
                    }

                    typeNames.Add(StripArity(type.FullName));
                }
            }

            bool valid = true;
            foreach (NamespaceRule rule in NamespaceRules)
            {
                if (!namespaces.Contains(rule.Target))
                {
                    valid = false;
                    findings.Add(MigrationFinding.Error(MigrationFindingCodes.RewriteMapInvalid, MigrationCategories.Sirenix,
                        $"The rewrite map's target namespace {rule.Target} (for {rule.Source}) has no public type in the loaded package."));
                }
            }

            foreach (TypeRule rule in TypeRules)
            {
                if (!typeNames.Contains(rule.TargetFullName))
                {
                    valid = false;
                    findings.Add(MigrationFinding.Error(MigrationFindingCodes.RewriteMapInvalid, MigrationCategories.Sirenix,
                        $"The rewrite map's target type {rule.TargetFullName} (for {rule.SourceFullName}) is not a public type of the loaded package."));
                }
            }

            return valid;
        }

        private static string StripArity(string fullName)
        {
            if (fullName == null)
            {
                return string.Empty;
            }

            int tick = fullName.IndexOf('`');
            return tick >= 0 ? fullName.Substring(0, tick) : fullName;
        }
    }
}