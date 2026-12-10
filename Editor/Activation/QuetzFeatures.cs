using System;
using System.Collections.Generic;
using System.Reflection;
using PD.QuetzInspector.Editor.Drawing;
using PD.QuetzInspector.Editor.Utilities;
using UnityEditor.PackageManager;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace PD.QuetzInspector.Editor.Activation
{
    /// <summary>
    /// The Quetz feature set for <see cref="InspectorFeatureScanner"/>: the same walk the Odin dump used, with Quetz's attributes. A type
    /// is activated when it carries a package attribute, an attribute a project QuetzAttributeDrawer targets, a value type a project
    /// QuetzValueDrawer targets, or a [SerializeReference] field, unless it opts out with [DisableQuetzInspector].
    /// </summary>
    internal static class QuetzFeatures
    {
        private const string BaseVersion = "0.1.0";
        private const int GitTimeoutMilliseconds = 10000;
        private const int ShortHashLength = 7;

        private static readonly Dictionary<Assembly, bool> excludedAssemblies = new Dictionary<Assembly, bool>();
        private static string version;

        public static InspectorFeatureScanner CreateScanner()
        {
            Assembly runtime = typeof(ShowIfAttribute).Assembly;
            HashSet<Type> drawerAttributes = new HashSet<Type>(DrawerCatalog.TargetAttributeTypes);
            return new InspectorFeatureScanner(type => IsPackageFeature(type, runtime) || drawerAttributes.Contains(type), DrawerCatalog.TargetValueTypes, true,
                type => type.IsDefined(typeof(DisableQuetzInspectorAttribute), true));
        }

        /// <summary>The package's own types (assembly name starting with "PD.QuetzInspector") are never recorded or counted.</summary>
        public static bool IsExcluded(Type type)
        {
            // Assembly.GetName builds a new AssemblyName on every call; the answer is fixed per assembly and domain.
            Assembly assembly = type.Assembly;
            if (!excludedAssemblies.TryGetValue(assembly, out bool excluded))
            {
                excluded = DrawerCatalog.IsPackageAssembly(assembly);
                excludedAssemblies.Add(assembly, excluded);
            }

            return excluded;
        }

        /// <summary>
        /// "0.1.0+&lt;short commit&gt;[-dirty]" of the package source: the commit a git install was resolved to, or the git state of a local
        /// or embedded package folder; "0.1.0" otherwise.
        /// </summary>
        public static string Version
        {
            get
            {
                if (version == null)
                {
                    version = ReadVersion();
                }

                return version;
            }
        }

        private static bool IsPackageFeature(Type type, Assembly runtime)
        {
            return type.Assembly == runtime && typeof(Attribute).IsAssignableFrom(type) && type != typeof(DisableQuetzInspectorAttribute) &&
                type != typeof(DontApplyToListElementsAttribute);
        }

        private static string ReadVersion()
        {
            PackageInfo package;
            try
            {
                package = PackageInfo.FindForAssembly(typeof(QuetzFeatures).Assembly);
            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException)
            {
                package = null;
            }

            string baseVersion = string.IsNullOrEmpty(package?.version) ? BaseVersion : package.version;
            return package == null ? baseVersion : FormatVersion(baseVersion, package.source, package.git?.hash, package.resolvedPath);
        }

        /// <summary>
        /// A git install lives in the project's package cache, inside the project's own repository, so only the commit the package manager
        /// resolved names its source. A local or embedded package folder is the source itself: its repository's commit, dirty when a tracked
        /// file under the folder changed.
        /// </summary>
        internal static string FormatVersion(string baseVersion, PackageSource source, string gitHash, string resolvedPath)
        {
            switch (source)
            {
                case PackageSource.Git:
                    return string.IsNullOrEmpty(gitHash) ? baseVersion : $"{baseVersion}+{ShortHash(gitHash)}";
                case PackageSource.Local:
                case PackageSource.Embedded:
                    return string.IsNullOrEmpty(resolvedPath) ? baseVersion : ReadGitVersion(baseVersion, resolvedPath);
                default:
                    return baseVersion;
            }
        }

        private static string ReadGitVersion(string baseVersion, string root)
        {
            GitResult commit = GitRunner.Run(root, "rev-parse --short HEAD", GitTimeoutMilliseconds);
            string hash = commit.Succeeded ? commit.StandardOutput.Trim() : string.Empty;
            if (hash.Length == 0)
            {
                return baseVersion;
            }

            // The pathspec is relative to the package folder: changes elsewhere in an enclosing repository do not make the package dirty.
            GitResult status = GitRunner.Run(root, "status --porcelain --untracked-files=no -- .", GitTimeoutMilliseconds);
            bool dirty = status.Succeeded && !string.IsNullOrEmpty(status.StandardOutput.Trim());
            return $"{baseVersion}+{hash}{(dirty ? "-dirty" : string.Empty)}";
        }

        private static string ShortHash(string hash)
        {
            string trimmed = hash.Trim();
            return trimmed.Length > ShortHashLength ? trimmed.Substring(0, ShortHashLength) : trimmed;
        }
    }
}