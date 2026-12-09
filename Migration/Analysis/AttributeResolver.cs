using System;
using System.Collections.Generic;
using PD.QuetzInspector.Migration.CSharp;
using PD.QuetzInspector.Migration.Mapping;

namespace PD.QuetzInspector.Migration.Analysis
{
    internal enum AttributeOrigin : byte
    {
        /// <summary>Bound to Odin today: imported from or qualified with a Sirenix namespace.</summary>
        Odin,

        /// <summary>Already a Quetz attribute.</summary>
        Quetz
    }

    /// <summary>An attribute application that belongs to Odin or Quetz, with the Quetz type it is checked against and its argument values.</summary>
    internal sealed class ResolvedAttribute
    {
        public ResolvedAttribute(AttributeApplication application, AttributeOrigin origin, string sourceNamespace, string targetNamespace, AttributeShape shape,
            bool isRemoved, bool isGuarded, TypeScope containingType, IReadOnlyList<ConstantValue> values)
        {
            Application = application;
            Origin = origin;
            SourceNamespace = sourceNamespace;
            TargetNamespace = targetNamespace;
            Shape = shape;
            IsRemoved = isRemoved;
            IsGuarded = isGuarded;
            ContainingType = containingType;
            Values = values;
        }

        public AttributeApplication Application { get; }

        public AttributeSection Section => Application.Section;

        public AttributeOrigin Origin { get; }

        /// <summary>The namespace the name binds to today, such as Sirenix.OdinInspector.</summary>
        public string SourceNamespace { get; }

        /// <summary>The Quetz namespace it binds to after the transfer; null when the rewrite map does not cover the source namespace.</summary>
        public string TargetNamespace { get; }

        /// <summary>The Quetz attribute it is checked against; null when Quetz has none.</summary>
        public AttributeShape Shape { get; }

        /// <summary>An attribute the transfer deletes instead of renaming.</summary>
        public bool IsRemoved { get; }

        /// <summary>
        /// Inside an Odin-guarded branch, which the transfer leaves as it is, yet bound through an unguarded using the transfer
        /// rewrites: while ODIN_INSPECTOR is defined it compiles against Quetz after the transfer.
        /// </summary>
        public bool IsGuarded { get; }

        /// <summary>A sentence for findings on a guarded application, saying why guarded code is checked; empty otherwise.</summary>
        public string GuardNote => IsGuarded
            ? $" It sits inside an #if ODIN_* branch, which the transfer leaves as it is, but binds through using {SourceNamespace}, which the transfer " +
              $"rewrites to {TargetNamespace}; qualify it as {SourceNamespace}.{Application.ShortName} to keep it on Odin."
            : string.Empty;

        /// <summary>The type whose body holds the section; null at namespace level.</summary>
        public TypeScope ContainingType { get; }

        public string ContainingTypeName => ContainingType?.Name;

        /// <summary>The inferred value of each argument, in the order of Application.Arguments.</summary>
        public IReadOnlyList<ConstantValue> Values { get; }

        public BoundApplication Binding { get; set; }
    }

    /// <summary>
    /// Decides which attribute applications are Odin's: qualified with a Sirenix namespace, or named like an Odin attribute of a
    /// Sirenix namespace the file imports. An application inside an Odin-guarded branch stays Odin's after the transfer only
    /// when it does not bind through a using the transfer rewrites; one that does is resolved and checked like unguarded code.
    /// Third-party code is left out.
    /// </summary>
    internal static class AttributeResolver
    {
        public static List<ResolvedAttribute> Resolve(AnalysisFile file, AttributeCatalog catalog, OdinPublicNames odinNames, ProjectDeclarations declarations,
            List<MigrationFinding> findings)
        {
            List<ResolvedAttribute> resolved = new List<ResolvedAttribute>();
            if (file.IsThirdParty)
            {
                return resolved;
            }

            foreach (AttributeSection section in file.Sections)
            {
                foreach (AttributeApplication application in section.Applications)
                {
                    bool guarded = file.IsGuarded(application.Region);
                    if (guarded && (application.IsQualified || file.NamespacesLostByGuardedCode.Count == 0))
                    {
                        continue;
                    }

                    ResolvedAttribute attribute = Resolve(file, application, guarded, catalog, odinNames, declarations, findings);
                    if (attribute != null)
                    {
                        resolved.Add(attribute);
                    }
                }
            }

            return resolved;
        }

        /// <summary>
        /// Whether an unqualified application names an Odin attribute of the namespace: by Odin's documentation when it documents
        /// that namespace's attributes, otherwise by the attributes Quetz has and the ones the transfer removes.
        /// </summary>
        public static bool IsOdinAttribute(string ns, AttributeApplication application, AttributeCatalog catalog, OdinPublicNames odinNames)
        {
            if (odinNames.HasAttributesIn(ns))
            {
                return odinNames.FindAttribute(ns, application.LastIdentifier) != null;
            }

            if (ns == RewriteMap.AttributesNamespace && catalog.Find(RewriteMap.QuetzNamespace, application.ShortName) != null)
            {
                return true;
            }

            RemovedAttributeRule removed = RewriteMap.FindRemovedAttribute(application.ShortName);
            return removed != null && removed.SourceNamespace == ns;
        }

        private static ResolvedAttribute Resolve(AnalysisFile file, AttributeApplication application, bool guarded, AttributeCatalog catalog, OdinPublicNames odinNames,
            ProjectDeclarations declarations, List<MigrationFinding> findings)
        {
            AttributeOrigin origin = AttributeOrigin.Odin;
            string sourceNamespace = guarded
                ? FindNamespace(file.NamespacesLostByGuardedCode, application, catalog, odinNames)
                : FindNamespace(file, application, catalog, odinNames, out origin);
            if (sourceNamespace == null)
            {
                return null;
            }

            string targetNamespace = sourceNamespace;
            bool removed = false;
            if (origin == AttributeOrigin.Odin)
            {
                // The transfer removes [OdinDrawer] only outside guarded branches; a guarded one is checked as the name it becomes.
                RemovedAttributeRule removedRule = RewriteMap.FindRemovedAttribute(application.ShortName);
                removed = !guarded && removedRule != null && removedRule.SourceNamespace == sourceNamespace;
                NamespaceRule rule = RewriteMap.FindNamespace(sourceNamespace);
                targetNamespace = rule?.Target;
            }

            AttributeShape shape = targetNamespace != null && !removed ? catalog.Find(targetNamespace, application.ShortName) : null;
            TypeScope containing = file.TypeOfBlock(application.Section.Block);
            TypeScope nameScope = application.Section.Declaration == DeclarationKind.Type ? DeclaredTypeOf(file, application.Section) ?? containing : containing;
            List<ConstantValue> values = new List<ConstantValue>(application.Arguments.Count);
            foreach (AttributeArgument argument in application.Arguments)
            {
                values.Add(argument.HasValue ? ConstArgumentInference.Infer(file, argument, containing, nameScope, declarations) : ConstantValue.Unknown);
            }

            ResolvedAttribute attribute = new ResolvedAttribute(application, origin, sourceNamespace, targetNamespace, shape, removed, guarded, containing, values);
            ReportMissingType(file, attribute, findings);
            return attribute;
        }

        private static TypeScope DeclaredTypeOf(AnalysisFile file, AttributeSection section)
        {
            foreach (TypeScope type in file.Types)
            {
                foreach (AttributeSection own in type.Sections)
                {
                    if (own == section)
                    {
                        return type;
                    }
                }
            }

            return null;
        }

        // The first of the namespaces whose Odin attributes the application names, or null.
        private static string FindNamespace(IReadOnlyList<string> namespaces, AttributeApplication application, AttributeCatalog catalog, OdinPublicNames odinNames)
        {
            foreach (string ns in namespaces)
            {
                if (IsOdinAttribute(ns, application, catalog, odinNames))
                {
                    return ns;
                }
            }

            return null;
        }

        // The namespace an application binds to among Sirenix's and Quetz's, or null when it is neither's.
        private static string FindNamespace(AnalysisFile file, AttributeApplication application, AttributeCatalog catalog, OdinPublicNames odinNames,
            out AttributeOrigin origin)
        {
            origin = AttributeOrigin.Odin;
            if (application.IsQualified)
            {
                if (AnalysisFile.IsSirenixName(application.Qualifier))
                {
                    return application.Qualifier;
                }

                origin = AttributeOrigin.Quetz;
                return application.Qualifier == RewriteMap.QuetzNamespace || application.Qualifier == RewriteMap.QuetzEditorNamespace ? application.Qualifier : null;
            }

            string odinNamespace = FindNamespace(file.ImportedSirenixNamespaces, application, catalog, odinNames);
            if (odinNamespace != null)
            {
                return odinNamespace;
            }

            origin = AttributeOrigin.Quetz;
            foreach (string ns in new[] { RewriteMap.QuetzNamespace, RewriteMap.QuetzEditorNamespace })
            {
                if (file.Imports(ns) && catalog.Find(ns, application.ShortName) != null)
                {
                    return ns;
                }
            }

            return null;
        }

        private static void ReportMissingType(AnalysisFile file, ResolvedAttribute attribute, List<MigrationFinding> findings)
        {
            if (attribute.Shape != null || attribute.IsRemoved)
            {
                return;
            }

            AttributeApplication application = attribute.Application;
            string name = application.ShortName;
            if (attribute.TargetNamespace == null)
            {
                string message = $"[{name}] comes from {attribute.SourceNamespace}, which the rewrite map does not cover, and Quetz has no counterpart. " +
                                 "Remove it or replace it by hand before the transfer.";
                findings.Add(file.Error(application.IsQualified ? MigrationFindingCodes.UnmappedSirenixName : MigrationFindingCodes.UnknownOdinAttribute,
                    MigrationCategories.Attribute, message, application.Line, application.NameStart));
                return;
            }

            string origin = attribute.Origin == AttributeOrigin.Odin ? $"Odin's {attribute.SourceNamespace}.{name}Attribute" : $"{attribute.SourceNamespace}.{name}";
            findings.Add(file.Error(MigrationFindingCodes.UnknownOdinAttribute, MigrationCategories.Attribute,
                $"[{name}] has no Quetz type in {attribute.TargetNamespace} ({origin}); after the transfer it would not compile. Add the form to the package " +
                "(a deliberate change to Documentation~/API.md) or change the code first." + attribute.GuardNote, application.Line, application.NameStart));
        }
    }
}