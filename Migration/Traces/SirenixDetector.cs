using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Migration.Traces
{
    /// <summary>
    /// After the migration, tells once per editor session when Odin came back: the guard is installed (.githooks/pre-commit with the
    /// guard's marker, at the project root or one level up) and a Sirenix assembly is loaded or ODIN_INSPECTOR is defined. Skipped in
    /// asset import workers, which run [InitializeOnLoad] with stale settings.
    /// </summary>
    [InitializeOnLoad]
    internal static class SirenixDetector
    {
        private const string SessionKey = "PD.QuetzInspector.Migration.SirenixDetector.Reported";

        static SirenixDetector()
        {
            if (AssetDatabase.IsAssetImportWorkerProcess() || SessionState.GetBool(SessionKey, false))
            {
                return;
            }

            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            if (string.IsNullOrEmpty(projectRoot) || !IsGuardInstalled(projectRoot))
            {
                return;
            }

            List<string> reasons = Detect();
            if (reasons.Count == 0)
            {
                return;
            }

            SessionState.SetBool(SessionKey, true);
            Debug.LogError(
                $"Odin Inspector is back in a project migrated to Quetz Inspector: {string.Join("; ", reasons)}. Delete Assets/Plugins/Sirenix and the " +
                "ODIN_ scripting defines, or move the change through Tools > Quetz > Migrate from Odin. The pre-commit guard in .githooks rejects " +
                "Sirenix in commits.");
        }

        /// <summary>What shows that Odin is present in this editor: loaded Sirenix assemblies and the ODIN_INSPECTOR define.</summary>
        public static List<string> Detect()
        {
            List<string> reasons = new List<string>();
            List<string> assemblies = QuetzCheck.LoadedSirenixAssemblies();
            if (assemblies.Count > 0)
            {
                reasons.Add($"loaded assemblies {string.Join(", ", assemblies)}");
            }

#if ODIN_INSPECTOR
            reasons.Add("ODIN_INSPECTOR is defined");
#endif
            return reasons;
        }

        private static bool IsGuardInstalled(string projectRoot)
        {
            if (GuardInstaller.IsInstalled(projectRoot))
            {
                return true;
            }

            string parent = Path.GetDirectoryName(projectRoot);
            return !string.IsNullOrEmpty(parent) && GuardInstaller.IsInstalled(parent);
        }
    }
}