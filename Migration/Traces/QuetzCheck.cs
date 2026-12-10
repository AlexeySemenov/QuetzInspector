using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using PD.QuetzInspector.Migration.Analysis;
using PD.QuetzInspector.Migration.Transfer;

namespace PD.QuetzInspector.Migration.Traces
{
    /// <summary>The outcome of the CI check: findings, and the exit code the command line returns.</summary>
    internal sealed class QuetzCheckResult
    {
        public int ExitCode { get; set; }

        public string Summary { get; set; } = string.Empty;

        public List<MigrationFinding> Findings { get; } = new List<MigrationFinding>();

        /// <summary>The scan behind the result; the full trace scan with -quetzOdinTraces, else the scan of the C# files.</summary>
        public TraceScanResult Scan { get; set; }
    }

    /// <summary>
    /// The logic of '-quetzStep check [-quetzOdinTraces]' for CI on a migrated line: no Sirenix in any .cs outside the allow file, no
    /// Assets/Plugins/Sirenix, no ODIN_ define on any build target in ProjectSettings.asset, and no Sirenix assembly loaded. With
    /// -quetzOdinTraces, every trace in the git tree outside the allow file is a finding too. Exit code 0 clean, 1 findings.
    /// </summary>
    internal static class QuetzCheck
    {
        public const string OdinTracesArgument = "-quetzOdinTraces";
        public const int ExitClean = 0;
        public const int ExitFindings = 1;
        public const string ProjectSettingsPath = "ProjectSettings/ProjectSettings.asset";

        /// <summary>True when the command line asks for the full trace scan.</summary>
        public static bool WantsOdinTraces(string[] arguments)
        {
            if (arguments == null)
            {
                return false;
            }

            foreach (string argument in arguments)
            {
                if (string.Equals(argument, OdinTracesArgument, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Runs every check; the GUIDs of Odin's assets are optional and only used by the full trace scan.</summary>
        public static QuetzCheckResult Run(string projectRoot, bool odinTraces, ICollection<string> sirenixGuids)
        {
            QuetzCheckResult result = new QuetzCheckResult();
            List<MigrationFinding> findings = result.Findings;
            TraceAllowList allow = TraceAllowList.Empty();
            if (OdinTraceScan.TryLocateRepository(projectRoot, out string repositoryRoot, out string _, out string _))
            {
                TraceAllowList.TryLoad(repositoryRoot, out allow, findings);
            }

            TraceScanResult scan = OdinTraceScan.Run(projectRoot, sirenixGuids, allow, odinTraces ? TraceScanScope.All : TraceScanScope.CSharpSirenix);
            result.Scan = scan;
            if (odinTraces)
            {
                scan.ToFindings(findings);
            }
            else
            {
                ReportCSharp(scan, findings);
            }

            if (Directory.Exists(MigrationPaths.ToAbsolute(projectRoot, OdinInstallRoots.DefaultRoot)))
            {
                findings.Add(MigrationFinding.Error(TraceFindingCodes.CheckSirenixFolder, TraceCategories.Check,
                    "Odin's install folder is in the project.", OdinInstallRoots.DefaultRoot));
            }

            CheckDefines(projectRoot, findings);
            foreach (string assembly in LoadedSirenixAssemblies())
            {
                findings.Add(MigrationFinding.Error(TraceFindingCodes.CheckSirenixAssembly, TraceCategories.Check,
                    $"The editor has loaded the Sirenix assembly {assembly}."));
            }

            int errors = 0;
            foreach (MigrationFinding finding in findings)
            {
                if (finding.IsError)
                {
                    errors++;
                }
            }

            result.ExitCode = errors == 0 ? ExitClean : ExitFindings;
            string scope = odinTraces ? "the full trace scan" : "the C# scan";
            result.Summary = errors == 0
                ? $"Check passed: no Odin in the project ({scope}, {TraceScanResult.Plural(scan.filesRead, "file")} read)."
                : $"Check failed: {TraceScanResult.Plural(errors, "finding")} ({scope}).";
            if (errors == 0)
            {
                findings.Add(MigrationFinding.Info(TraceFindingCodes.CheckClean, TraceCategories.Check, result.Summary));
            }

            return result;
        }

        /// <summary>The names of the loaded assemblies whose name starts with "Sirenix.", sorted.</summary>
        public static List<string> LoadedSirenixAssemblies()
        {
            List<string> names = new List<string>();
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                string name = assembly.GetName().Name;
                if (name != null && name.StartsWith("Sirenix.", StringComparison.OrdinalIgnoreCase))
                {
                    names.Add(name);
                }
            }

            names.Sort(StringComparer.Ordinal);
            return names;
        }

        /// <summary>The ODIN_ symbols per build target in the scriptingDefineSymbols block of ProjectSettings.asset.</summary>
        public static Dictionary<string, List<string>> OdinDefinesPerTarget(string projectSettingsText)
        {
            Dictionary<string, List<string>> result = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            string[] lines = projectSettingsText.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].TrimEnd('\r');
                string trimmed = line.TrimStart();
                if (!trimmed.StartsWith("scriptingDefineSymbols:", StringComparison.Ordinal))
                {
                    continue;
                }

                int indent = line.Length - trimmed.Length;
                for (int j = i + 1; j < lines.Length; j++)
                {
                    string entry = lines[j].TrimEnd('\r');
                    string entryTrimmed = entry.TrimStart();
                    if (entryTrimmed.Length == 0 || entry.Length - entryTrimmed.Length <= indent)
                    {
                        break;
                    }

                    int colon = entryTrimmed.IndexOf(':');
                    if (colon <= 0)
                    {
                        continue;
                    }

                    string target = entryTrimmed.Substring(0, colon).Trim();
                    foreach (string symbol in entryTrimmed.Substring(colon + 1).Split(';'))
                    {
                        string clean = symbol.Trim();
                        if (TraceConfigEdits.IsOdinSymbol(clean))
                        {
                            if (!result.TryGetValue(target, out List<string> symbols))
                            {
                                symbols = new List<string>();
                                result.Add(target, symbols);
                            }

                            symbols.Add(clean);
                        }
                    }
                }
            }

            return result;
        }

        private static void ReportCSharp(TraceScanResult scan, List<MigrationFinding> findings)
        {
            if (!scan.succeeded)
            {
                scan.ToFindings(findings);
                return;
            }

            foreach (string unreadable in scan.unreadable)
            {
                findings.Add(MigrationFinding.Error(TraceFindingCodes.ReadFailed, TraceCategories.Check, $"The file cannot be read: {unreadable}"));
            }

            foreach (TraceHit hit in scan.hits)
            {
                if (!hit.allowed)
                {
                    findings.Add(MigrationFinding.Error(TraceFindingCodes.CheckSirenixInCode, TraceCategories.Check,
                        "C# mentions Sirenix outside the allow file.", hit.path, hit.line, hit.column, hit.snippet));
                }
            }
        }

        private static void CheckDefines(string projectRoot, List<MigrationFinding> findings)
        {
            string absolute = MigrationPaths.ToAbsolute(projectRoot, ProjectSettingsPath);
            if (!File.Exists(absolute))
            {
                return;
            }

            if (!TransferFiles.TryRead(absolute, out byte[] bytes, out string error))
            {
                findings.Add(MigrationFinding.Error(TraceFindingCodes.CheckSettingsUnreadable, TraceCategories.Check,
                    $"The project settings cannot be read: {error}", ProjectSettingsPath));
                return;
            }

            foreach (KeyValuePair<string, List<string>> target in OdinDefinesPerTarget(TraceText.Decode(bytes, 0, bytes.Length)))
            {
                findings.Add(MigrationFinding.Error(TraceFindingCodes.CheckOdinDefine, TraceCategories.Check,
                    $"The {target.Key} build target defines {string.Join(", ", target.Value)}.", ProjectSettingsPath));
            }
        }
    }
}