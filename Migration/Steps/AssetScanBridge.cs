using System;
using System.Collections.Generic;
using System.IO;
using PD.QuetzInspector.Migration.Analysis;
using PD.QuetzInspector.Migration.Audit;

namespace PD.QuetzInspector.Migration.Steps
{
    /// <summary>
    /// The asset scan as Analyze and the removal call it: the reference audit's YAML scan for Sirenix guids, types and type strings,
    /// plus the .meta files, which an importer can point at Odin's assets too (a script's default references or icon, a model's
    /// remapped materials) and which the YAML scan does not read.
    /// </summary>
    internal static class AssetScanBridge
    {
        private const int MaxFindings = 50;

        public static void Run(string projectRoot, List<MigrationFinding> findings)
        {
            AssetScan.Run(projectRoot, findings);
            ScanMetas(projectRoot, findings);
        }

        private static void ScanMetas(string projectRoot, List<MigrationFinding> findings)
        {
            List<string> roots = new List<string>(OdinInstallRoots.Locate(projectRoot, new List<MigrationFinding>()).Roots);
            string assets = MigrationPaths.ToAbsolute(projectRoot, "Assets");
            if (roots.Count == 0 || !Directory.Exists(assets))
            {
                return;
            }

            HashSet<string> guids = new HashSet<string>(OdinPresence.GuidsUnder(projectRoot, roots), StringComparer.Ordinal);
            if (guids.Count == 0)
            {
                return;
            }

            int reported = 0;
            foreach (string absolute in Directory.EnumerateFiles(assets, "*.meta", SearchOption.AllDirectories))
            {
                if (!MigrationPaths.TryGetProjectPath(projectRoot, absolute, out string path) || UnderAny(path, roots))
                {
                    continue;
                }

                string text;
                try
                {
                    text = File.ReadAllText(absolute);
                }
                catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
                {
                    findings.Add(MigrationFinding.Error(StepFindingCodes.SirenixStillReferenced, MigrationCategories.Sirenix,
                        "The .meta file cannot be read, so it was not checked for references to Odin's assets: " + exception.Message, path));
                    continue;
                }

                int line = 0;
                bool ownGuid = true;
                foreach (string row in text.Split('\n'))
                {
                    line++;
                    int at = row.IndexOf("guid: ", StringComparison.Ordinal);
                    if (at < 0)
                    {
                        continue;
                    }

                    // The file's own guid comes first, at the start of a line; every later guid is a reference.
                    if (ownGuid && at == 0)
                    {
                        ownGuid = false;
                        continue;
                    }

                    string guid = row.Substring(at + 6).Trim();
                    if (guid.Length >= 32 && guids.Contains(guid.Substring(0, 32)) && reported++ < MaxFindings)
                    {
                        findings.Add(MigrationFinding.Error(StepFindingCodes.SirenixStillReferenced, MigrationCategories.Sirenix,
                            "The .meta file points to an asset inside Odin's folder; the reference breaks when Odin is removed.", path, line));
                    }
                }
            }
        }

        private static bool UnderAny(string path, List<string> roots)
        {
            foreach (string root in roots)
            {
                if (string.Equals(path, root + ".meta", MigrationPaths.PathComparison) ||
                    (path.Length > root.Length && path[root.Length] == '/' && path.StartsWith(root, MigrationPaths.PathComparison)))
                {
                    return true;
                }
            }

            return false;
        }
    }
}