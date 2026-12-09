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
                    Add(result, seen, target);
                }
            }

            Add(result, seen, NamedBuildTarget.Server);
            return result;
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