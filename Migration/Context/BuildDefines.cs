using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEditor.Build;

namespace PD.QuetzInspector.Migration.Context
{
    /// <summary>
    /// The scripting defines Player Settings hold per build target: every non-obsolete BuildTargetGroup through
    /// NamedBuildTarget.FromBuildTargetGroup, plus the dedicated server, one entry per target name.
    /// </summary>
    internal static class BuildDefines
    {
        public static List<BuildTargetDefines> Collect()
        {
            List<BuildTargetDefines> result = new List<BuildTargetDefines>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (NamedBuildTarget target in Targets())
            {
                Add(result, seen, target);
            }

            return result;
        }

        /// <summary>Every target Collect reads: the non-obsolete groups through FromBuildTargetGroup, then the dedicated server.</summary>
        public static List<NamedBuildTarget> Targets()
        {
            List<NamedBuildTarget> targets = new List<NamedBuildTarget>();
            foreach (FieldInfo field in typeof(BuildTargetGroup).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (field.IsDefined(typeof(ObsoleteAttribute), false))
                {
                    continue;
                }

                BuildTargetGroup group = (BuildTargetGroup)field.GetValue(null);
                if (group == BuildTargetGroup.Unknown)
                {
                    continue;
                }

                if (TryGetTarget(group, out NamedBuildTarget target))
                {
                    targets.Add(target);
                }
            }

            targets.Add(NamedBuildTarget.Server);
            return targets;
        }

        /// <summary>
        /// Writes the defines of the target with this name; false, with the reason, when no target has the name or the editor
        /// refuses. Player Settings then hold the change in memory until the project is saved.
        /// </summary>
        public static bool TrySet(string targetName, IEnumerable<string> defines, out string error)
        {
            error = null;
            foreach (NamedBuildTarget target in Targets())
            {
                string name;
                try
                {
                    name = target.TargetName;
                }
                catch (Exception exception)
                {
                    // A Unity API boundary, as in Add: a target the editor cannot name is skipped.
                    error = exception.Message;
                    continue;
                }

                if (!string.Equals(name, targetName, StringComparison.Ordinal))
                {
                    continue;
                }

                try
                {
                    PlayerSettings.SetScriptingDefineSymbols(target, string.Join(";", defines));
                    return true;
                }
                catch (Exception exception)
                {
                    // A Unity API boundary: the editor refuses the target.
                    error = exception.Message;
                    return false;
                }
            }

            error ??= $"no build target is named {targetName}";
            return false;
        }

        private static bool TryGetTarget(BuildTargetGroup group, out NamedBuildTarget target)
        {
            try
            {
                target = NamedBuildTarget.FromBuildTargetGroup(group);
                return true;
            }
            catch (Exception)
            {
                // A Unity API boundary: some groups have no named target on some editor versions and the call throws; they are skipped.
                target = default;
                return false;
            }
        }

        private static void Add(List<BuildTargetDefines> result, HashSet<string> seen, NamedBuildTarget target)
        {
            string name;
            string symbols;
            try
            {
                name = target.TargetName;
                symbols = PlayerSettings.GetScriptingDefineSymbols(target);
            }
            catch (Exception)
            {
                // A Unity API boundary, as above: a target the editor cannot answer for is skipped.
                return;
            }

            if (string.IsNullOrEmpty(name) || !seen.Add(name))
            {
                return;
            }

            BuildTargetDefines entry = new BuildTargetDefines { target = name };
            foreach (string symbol in (symbols ?? string.Empty).Split(';'))
            {
                string trimmed = symbol.Trim();
                if (trimmed.Length > 0)
                {
                    entry.defines.Add(trimmed);
                }
            }

            result.Add(entry);
        }
    }
}