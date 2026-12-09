using System;
using System.Collections.Generic;

namespace PD.QuetzInspector.Migration.Context
{
    /// <summary>The scripting defines of one build target, as Player Settings store them.</summary>
    [Serializable]
    internal sealed class BuildTargetDefines
    {
        public string target;
        public List<string> defines = new List<string>();
    }

    /// <summary>
    /// A snapshot of the project, the editor and git, taken on the main thread before a step runs. Plain data: the checks read it
    /// without touching the editor, so they also run outside Unity.
    /// </summary>
    internal sealed class MigrationContext
    {
        private readonly List<string> sirenixAssemblies = new List<string>();
        private readonly List<BuildTargetDefines> buildTargetDefines = new List<BuildTargetDefines>();
        private readonly List<string> buildProfilePaths = new List<string>();

        public string ProjectRoot { get; set; }

        public string ProjectName { get; set; }

        public string UnityVersion { get; set; }

        public string PackageName { get; set; }

        public string PackageVersion { get; set; }

        /// <summary>git, local, embedded, registry, localtarball, builtin or unknown.</summary>
        public string PackageSource { get; set; }

        public string PackageId { get; set; }

        public string PackageGitRevision { get; set; }

        public string PackageGitHash { get; set; }

        public bool IsBatchMode { get; set; }

        public bool IsCompiling { get; set; }

        public bool IsUpdating { get; set; }

        public bool IsPlaying { get; set; }

        public bool ScriptCompilationFailed { get; set; }

        public string SerializationMode { get; set; }

        public bool IsForceText { get; set; }

        /// <summary>Names of the loaded assemblies whose name starts with "Sirenix.".</summary>
        public List<string> SirenixAssemblies => sirenixAssemblies;

        /// <summary>ODIN_INSPECTOR among the defines the editor compiles scripts with.</summary>
        public bool OdinInspectorDefined { get; set; }

        public bool GoldenMasterRunning { get; set; }

        public bool BaselineRunning { get; set; }

        public List<BuildTargetDefines> BuildTargetDefines => buildTargetDefines;

        /// <summary>Project paths of Build Profile assets the editor knows about.</summary>
        public List<string> BuildProfilePaths => buildProfilePaths;

        public GitSnapshot Git { get; set; } = new GitSnapshot();
    }
}