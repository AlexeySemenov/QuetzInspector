using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using PD.QuetzInspector.Migration.Context;

namespace PD.QuetzInspector.Migration.Analysis
{
    /// <summary>
    /// Reports where ODIN_ defines are set or consumed outside code: Player Settings per build target, compiler response files,
    /// asmdef define constraints and version defines, and Build Profile assets. Report only: none of it blocks the code transfer.
    /// </summary>
    internal static class DefineCheck
    {
        public const string BuildProfilesFolder = "Assets/Settings/Build Profiles";
        public const string ProjectSettingsPath = "ProjectSettings/ProjectSettings.asset";
        private const string OdinPrefix = "ODIN_";

        /// <summary>Reports the defines; files inside Odin's install folders are Odin's own and are skipped.</summary>
        public static void Run(string projectRoot, OdinInstallRoots odinInstall, MigrationContext context, List<MigrationFinding> findings)
        {
            if (context != null)
            {
                ReportBuildTargets(context.BuildTargetDefines, findings);
            }

            ReportResponseFiles(projectRoot, odinInstall, findings);
            ReportAsmdefs(projectRoot, odinInstall, findings);
            ReportBuildProfiles(projectRoot, context?.BuildProfilePaths, findings);
        }

        private static void ReportBuildTargets(IReadOnlyList<BuildTargetDefines> targets, List<MigrationFinding> findings)
        {
            foreach (BuildTargetDefines target in targets)
            {
                List<string> odin = new List<string>();
                foreach (string define in target.defines)
                {
                    if (define.StartsWith(OdinPrefix, StringComparison.Ordinal))
                    {
                        odin.Add(define);
                    }
                }

                if (odin.Count > 0)
                {
                    findings.Add(MigrationFinding.Info(MigrationFindingCodes.OdinDefine, MigrationCategories.Defines,
                        $"{target.target} defines {string.Join(", ", odin)}; they go when Odin is removed, not during the code transfer.", ProjectSettingsPath));
                }
            }
        }

        private static void ReportResponseFiles(string projectRoot, OdinInstallRoots odinInstall, List<MigrationFinding> findings)
        {
            foreach (string path in ProjectSources.EnumerateFiles(projectRoot, ".rsp", findings))
            {
                if (odinInstall.Contains(path))
                {
                    continue;
                }

                string text = ReadText(projectRoot, path, findings);
                if (text == null)
                {
                    continue;
                }

                List<string> notable = new List<string>();
                foreach (string rawLine in text.Split('\n'))
                {
                    string line = rawLine.Trim();
                    if (line.IndexOf("ODIN", StringComparison.OrdinalIgnoreCase) >= 0 || line.IndexOf("langversion", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        notable.Add(line);
                    }
                }

                string detail = notable.Count > 0 ? "it sets " + string.Join(" ", notable) : "it sets no ODIN_ define and no language version";
                findings.Add(MigrationFinding.Info(MigrationFindingCodes.CompilerResponseFile, MigrationCategories.Defines, $"Compiler response file: {detail}.",
                    path));
            }
        }

        private static void ReportAsmdefs(string projectRoot, OdinInstallRoots odinInstall, List<MigrationFinding> findings)
        {
            foreach (string path in ProjectSources.EnumerateFiles(projectRoot, ".asmdef", findings))
            {
                if (odinInstall.Contains(path))
                {
                    continue;
                }

                string text = ReadText(projectRoot, path, findings);
                if (text == null)
                {
                    continue;
                }

                List<string> sections = new List<string>();
                foreach (string key in new[] { "defineConstraints", "versionDefines" })
                {
                    string section = JsonSection(text, key);
                    if (section != null && section.IndexOf("ODIN", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        sections.Add(key);
                    }
                }

                if (sections.Count == 0)
                {
                    continue;
                }

                string message = $"The assembly definition's {string.Join(" and ", sections)} mention ODIN; its code switches when the define goes.";
                findings.Add(MigrationPaths.IsThirdParty(path)
                    ? MigrationFinding.Info(MigrationFindingCodes.AsmdefOdinDefine, MigrationCategories.Defines, message, path)
                    : MigrationFinding.Warning(MigrationFindingCodes.AsmdefOdinDefine, MigrationCategories.Defines, message, path));
            }
        }

        private static void ReportBuildProfiles(string projectRoot, IReadOnlyList<string> knownProfiles, List<MigrationFinding> findings)
        {
            List<string> paths = new List<string>();
            HashSet<string> seen = new HashSet<string>(MigrationPaths.PathComparer);
            string folder = MigrationPaths.ToAbsolute(projectRoot, BuildProfilesFolder);
            if (Directory.Exists(folder))
            {
                try
                {
                    foreach (string file in Directory.GetFiles(folder, "*.asset", SearchOption.AllDirectories))
                    {
                        if (MigrationPaths.TryGetProjectPath(projectRoot, file, out string projectPath) && seen.Add(projectPath))
                        {
                            paths.Add(projectPath);
                        }
                    }
                }
                catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
                {
                    findings.Add(MigrationFinding.Warning(MigrationFindingCodes.ReadFailed, MigrationCategories.Defines,
                        $"The Build Profiles folder cannot be listed: {exception.Message}", BuildProfilesFolder));
                }
            }

            if (knownProfiles != null)
            {
                foreach (string profile in knownProfiles)
                {
                    string projectPath = MigrationPaths.Normalize(profile);
                    if (seen.Add(projectPath))
                    {
                        paths.Add(projectPath);
                    }
                }
            }

            paths.Sort(StringComparer.Ordinal);
            foreach (string path in paths)
            {
                string text = ReadText(projectRoot, path, findings);
                List<string> defines = text != null ? OdinDefinesIn(text) : new List<string>();
                if (defines.Count > 0)
                {
                    findings.Add(MigrationFinding.Warning(MigrationFindingCodes.BuildProfileOdinDefine, MigrationCategories.Defines,
                        $"The Build Profile defines {string.Join(", ", defines)}, which outlive Odin unless the profile is edited when Odin is removed.", path));
                }
            }
        }

        // The ODIN_ symbols in a text, each once, in order of appearance.
        private static List<string> OdinDefinesIn(string text)
        {
            List<string> defines = new List<string>();
            for (int i = text.IndexOf(OdinPrefix, StringComparison.Ordinal); i >= 0; i = text.IndexOf(OdinPrefix, i + 1, StringComparison.Ordinal))
            {
                if (i > 0 && (char.IsLetterOrDigit(text[i - 1]) || text[i - 1] == '_'))
                {
                    continue;
                }

                int end = i + OdinPrefix.Length;
                while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_'))
                {
                    end++;
                }

                string define = text.Substring(i, end - i);
                if (!defines.Contains(define))
                {
                    defines.Add(define);
                }
            }

            return defines;
        }

        // The text of the array after "key": in a JSON document, brackets balanced; null when the key is absent.
        private static string JsonSection(string text, string key)
        {
            int keyAt = text.IndexOf("\"" + key + "\"", StringComparison.Ordinal);
            if (keyAt < 0)
            {
                return null;
            }

            int open = text.IndexOf('[', keyAt);
            if (open < 0)
            {
                return null;
            }

            int depth = 0;
            bool inString = false;
            for (int i = open; i < text.Length; i++)
            {
                char c = text[i];
                if (inString)
                {
                    if (c == '\\')
                    {
                        i++;
                    }
                    else if (c == '"')
                    {
                        inString = false;
                    }

                    continue;
                }

                if (c == '"')
                {
                    inString = true;
                }
                else if (c == '[')
                {
                    depth++;
                }
                else if (c == ']' && --depth == 0)
                {
                    return text.Substring(open, i - open + 1);
                }
            }

            return text.Substring(open);
        }

        private static string ReadText(string projectRoot, string path, List<MigrationFinding> findings)
        {
            List<MigrationFinding> problems = new List<MigrationFinding>();
            byte[] bytes = ProjectSources.Read(projectRoot, path, problems);
            if (bytes == null)
            {
                foreach (MigrationFinding problem in problems)
                {
                    problem.severity = MigrationSeverity.Warning;
                    problem.category = MigrationCategories.Defines;
                    findings.Add(problem);
                }

                return null;
            }

            return new UTF8Encoding(false, false).GetString(bytes);
        }
    }
}