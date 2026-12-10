using System;
using System.Collections.Generic;
using System.Globalization;
using PD.QuetzInspector.Migration.Context;
using PD.QuetzInspector.Migration.Rewrite;
using PD.QuetzInspector.Migration.State;

namespace PD.QuetzInspector.Migration.Analysis
{
    /// <summary>
    /// The preconditions of a code transfer, read from the context snapshot: a supported Unity, an idle editor that compiles,
    /// Force Text, no dump or baseline running, a branch checked out, no uncommitted change to a file the plan rewrites, a
    /// manifest change that touches only the package's own line, no transfer whose gate is still open, and no verified transfer
    /// left uncommitted. Errors block the transfer.
    /// </summary>
    internal static class ContextChecks
    {
        private static readonly string[] SupportedLines = { "2022.3.", "6000.3." };
        private static readonly string[] TestedVersions = { "2022.3.62f2", "6000.3.20f1" };

        public static void Run(MigrationContext context, CodeTransferPlan plan, MigrationState state, List<MigrationFinding> findings)
        {
            CheckUnity(context, findings);
            CheckEditor(context, plan, findings);
            CheckGit(context, plan, findings);
            CheckPackage(context, findings);
            CheckState(context, plan, state, findings);
        }

        private static void CheckUnity(MigrationContext context, List<MigrationFinding> findings)
        {
            string version = context.UnityVersion ?? string.Empty;
            bool supported = false;
            foreach (string line in SupportedLines)
            {
                supported |= version.StartsWith(line, StringComparison.Ordinal);
            }

            if (!supported)
            {
                findings.Add(MigrationFinding.Error(MigrationFindingCodes.UnityVersionUnsupported, MigrationCategories.Context,
                    $"Unity {version} is not supported; the migration runs on the 2022.3 and 6000.3 lines."));
            }
            else if (Array.IndexOf(TestedVersions, version) < 0)
            {
                findings.Add(MigrationFinding.Warning(MigrationFindingCodes.UnityPatchDiffers, MigrationCategories.Context,
                    $"Unity {version} is on a supported line, but the migration was tested on {string.Join(" and ", TestedVersions)}."));
            }
        }

        private static void CheckEditor(MigrationContext context, CodeTransferPlan plan, List<MigrationFinding> findings)
        {
            if (context.IsPlaying)
            {
                findings.Add(MigrationFinding.Error(MigrationFindingCodes.EditorBusy, MigrationCategories.Context, "The editor is in play mode; leave it first."));
            }

            if (context.IsCompiling || context.IsUpdating)
            {
                findings.Add(MigrationFinding.Error(MigrationFindingCodes.EditorBusy, MigrationCategories.Context,
                    "The editor is compiling scripts or importing assets; wait until it finishes."));
            }

            if (context.ScriptCompilationFailed)
            {
                // A branch older than the migration merged into a migrated line brings Odin code back without Odin: it cannot compile until
                // the transfer rewrites it, and the compile gate then judges the result (Documentation~/Spikes.md, results 8-10).
                bool odinGone = context.SirenixAssemblies.Count == 0 && !context.OdinInspectorDefined;
                if (odinGone && plan != null && plan.Files.Count > 0)
                {
                    findings.Add(MigrationFinding.Warning(MigrationFindingCodes.ScriptCompilationFailed, MigrationCategories.Context,
                        "The project's scripts do not compile, and Odin is not installed: the Odin code planned for the transfer is the likely cause. The " +
                        "compile gate after the transfer decides whether the transfer fixed it."));
                }
                else
                {
                    findings.Add(MigrationFinding.Error(MigrationFindingCodes.ScriptCompilationFailed, MigrationCategories.Context,
                        "The project's scripts do not compile. Fix the compile errors first, so the compile gate can judge the transfer alone."));
                }
            }

            if (!context.IsForceText)
            {
                findings.Add(MigrationFinding.Error(MigrationFindingCodes.SerializationNotForceText, MigrationCategories.Context,
                    $"Asset serialization is {context.SerializationMode}; the migration requires Force Text (Project Settings > Editor > Asset Serialization)."));
            }

            if (context.GoldenMasterRunning || context.BaselineRunning)
            {
                findings.Add(MigrationFinding.Error(MigrationFindingCodes.JobRunning, MigrationCategories.Context,
                    "A golden-master dump or an inspector baseline is running; wait for it to finish."));
            }
        }

        private static void CheckGit(MigrationContext context, CodeTransferPlan plan, List<MigrationFinding> findings)
        {
            GitSnapshot git = context.Git ?? new GitSnapshot();
            if (!git.IsRepository)
            {
                findings.Add(MigrationFinding.Error(MigrationFindingCodes.NotGitRepository, MigrationCategories.Context,
                    $"The project is not inside a git work tree ({git.Error}). The migration relies on git to show and to undo its changes."));
                return;
            }

            if (!string.IsNullOrEmpty(git.Error))
            {
                findings.Add(MigrationFinding.Error(MigrationFindingCodes.GitFailed, MigrationCategories.Context, git.Error));
            }

            if (git.IsDetachedHead)
            {
                findings.Add(MigrationFinding.Error(MigrationFindingCodes.DetachedHead, MigrationCategories.Context,
                    $"HEAD is detached at {Short(git.Head)}; check out the branch the migration should land on first."));
            }

            if (git.Status == null)
            {
                return;
            }

            int untracked = 0;
            foreach (GitStatusEntry entry in git.Status.Entries)
            {
                if (entry.IsIgnored)
                {
                    continue;
                }

                bool planned = IsPlanned(plan, entry.ProjectPath) || IsPlanned(plan, entry.OriginalProjectPath);
                if (entry.IsUntracked)
                {
                    if (planned)
                    {
                        findings.Add(MigrationFinding.Error(MigrationFindingCodes.PlannedFileModified, MigrationCategories.Context,
                            "The file is untracked and the transfer would rewrite it; commit it first, so git can show and undo the change.", entry.DisplayPath));
                    }
                    else
                    {
                        untracked++;
                    }

                    continue;
                }

                if (planned)
                {
                    findings.Add(MigrationFinding.Error(MigrationFindingCodes.PlannedFileModified, MigrationCategories.Context,
                        $"The file has uncommitted changes ({entry.Code.Trim()}) and the transfer would rewrite it; commit or stash them first.", entry.DisplayPath));
                }
                else if (IsPackageFile(entry.ProjectPath))
                {
                    findings.Add(MigrationFinding.Info(MigrationFindingCodes.ManifestModified, MigrationCategories.Context,
                        $"The file has uncommitted changes ({entry.Code.Trim()}){DescribeManifestDiff(entry, git)}; installing the package leaves them, and the " +
                        "transfer allows them.", entry.DisplayPath));
                    if (string.Equals(entry.ProjectPath, GitRepository.ManifestPath, MigrationPaths.PathComparison))
                    {
                        CheckManifestDiff(context.PackageName, git.ManifestDiff, entry.DisplayPath, findings);
                    }
                }
                else
                {
                    findings.Add(MigrationFinding.Warning(MigrationFindingCodes.TrackedFileModified, MigrationCategories.Context,
                        $"The file has uncommitted changes ({entry.Code.Trim()}); the transfer does not touch it, but the changes mix into its diff.",
                        entry.DisplayPath));
                }
            }

            if (untracked > 0)
            {
                findings.Add(MigrationFinding.Info(MigrationFindingCodes.UntrackedFiles, MigrationCategories.Context,
                    $"{untracked.ToString(CultureInfo.InvariantCulture)} untracked file(s); the transfer does not touch them."));
            }
        }

        private static void CheckPackage(MigrationContext context, List<MigrationFinding> findings)
        {
            string source;
            switch (context.PackageSource)
            {
                case "git":
                    List<string> parts = new List<string>();
                    if (!string.IsNullOrEmpty(context.PackageGitRevision))
                    {
                        parts.Add("revision " + context.PackageGitRevision);
                    }

                    if (!string.IsNullOrEmpty(context.PackageGitHash))
                    {
                        parts.Add("commit " + Short(context.PackageGitHash));
                    }

                    source = parts.Count > 0 ? $"git ({string.Join(", ", parts)})" : "git";
                    break;
                case "local":
                    source = "a local folder";
                    break;
                case "embedded":
                    source = "an embedded package";
                    break;
                case null:
                case "":
                case "unknown":
                    source = "an unknown source";
                    break;
                default:
                    source = context.PackageSource;
                    break;
            }

            string version = string.IsNullOrEmpty(context.PackageVersion) ? string.Empty : " " + context.PackageVersion;
            findings.Add(MigrationFinding.Info(MigrationFindingCodes.PackageSource, MigrationCategories.Context, $"Quetz Inspector{version} comes from {source}."));
        }

        private static void CheckState(MigrationContext context, CodeTransferPlan plan, MigrationState state, List<MigrationFinding> findings)
        {
            if (state == null)
            {
                return;
            }

            if (CodeTransferPhases.BlocksAnalyze(state.code.phase))
            {
                findings.Add(MigrationFinding.Error(MigrationFindingCodes.PendingGate, MigrationCategories.Context,
                    $"The code transfer {state.code.runId} is in phase \"{state.code.phase}\"; settle its compile gate or roll it back before a new transfer.",
                    MigrationPaths.StateFile));
                return;
            }

            // As the code step: with nothing left to transfer, no new record would replace the uncommitted one.
            if (plan == null || plan.Files.Count == 0)
            {
                return;
            }

            List<string> uncommitted = UncommittedTransfer.Find(context.ProjectRoot, state.code, context.Git?.Status);
            if (uncommitted.Count > 0)
            {
                findings.Add(UncommittedTransfer.Describe(state.code, uncommitted, MigrationCategories.Context));
            }
        }

        private static bool IsPlanned(CodeTransferPlan plan, string projectPath)
        {
            return plan != null && projectPath != null && plan.Find(projectPath) != null;
        }

        private static bool IsPackageFile(string projectPath)
        {
            return string.Equals(projectPath, GitRepository.ManifestPath, MigrationPaths.PathComparison) ||
                   string.Equals(projectPath, GitRepository.PackagesLockPath, MigrationPaths.PathComparison);
        }

        /// <summary>
        /// The manifest may differ from HEAD only in the package's own dependency line: an added line, or a changed version, URL or
        /// git hash. A neighbour whose only change is a trailing comma, which appending an entry gives, is allowed with it. Any
        /// other changed line is an error naming it, because it would mix into the transfer's diff.
        /// </summary>
        internal static void CheckManifestDiff(string packageName, string diff, string path, List<MigrationFinding> findings)
        {
            if (string.IsNullOrEmpty(packageName))
            {
                findings.Add(MigrationFinding.Warning(MigrationFindingCodes.ManifestOtherChange, MigrationCategories.Context,
                    "The package's id could not be read, so the manifest change cannot be checked to touch only its line; check the diff by hand.", path));
                return;
            }

            GitRepository.ReadDiffLines(diff, out List<string> added, out List<string> removed);
            string key = "\"" + packageName + "\"";
            List<string> unpairedAdded = new List<string>();
            foreach (string line in added)
            {
                if (line.IndexOf(key, StringComparison.Ordinal) < 0)
                {
                    unpairedAdded.Add(line);
                }
            }

            List<string> other = new List<string>();
            foreach (string line in removed)
            {
                if (line.IndexOf(key, StringComparison.Ordinal) >= 0)
                {
                    continue;
                }

                int pair = unpairedAdded.FindIndex(candidate => WithoutTrailingComma(candidate) == WithoutTrailingComma(line));
                if (pair >= 0)
                {
                    unpairedAdded.RemoveAt(pair);
                }
                else
                {
                    other.Add("-" + line.Trim());
                }
            }

            foreach (string line in unpairedAdded)
            {
                other.Add("+" + line.Trim());
            }

            if (other.Count == 0)
            {
                return;
            }

            const int Shown = 5;
            string lines = string.Join("; ", other.GetRange(0, Math.Min(Shown, other.Count))) + (other.Count > Shown ? $"; and {other.Count - Shown} more" : string.Empty);
            findings.Add(MigrationFinding.Error(MigrationFindingCodes.ManifestOtherChange, MigrationCategories.Context,
                $"The manifest differs from HEAD in more than the {packageName} line: {lines}. Those changes would mix into the transfer's diff; commit or " +
                "revert them first, so only the package's own line stays uncommitted.", path));
        }

        private static string WithoutTrailingComma(string line)
        {
            string trimmed = line.Trim();
            return trimmed.EndsWith(",", StringComparison.Ordinal) ? trimmed.Substring(0, trimmed.Length - 1).TrimEnd() : trimmed;
        }

        private static string DescribeManifestDiff(GitStatusEntry entry, GitSnapshot git)
        {
            if (!string.Equals(entry.ProjectPath, GitRepository.ManifestPath, MigrationPaths.PathComparison) || string.IsNullOrEmpty(git.ManifestDiff))
            {
                return string.Empty;
            }

            GitRepository.CountDiffLines(git.ManifestDiff, out int added, out int removed);
            return $", {added.ToString(CultureInfo.InvariantCulture)} line(s) added and {removed.ToString(CultureInfo.InvariantCulture)} removed";
        }

        private static string Short(string hash)
        {
            return string.IsNullOrEmpty(hash) ? string.Empty : hash.Substring(0, Math.Min(10, hash.Length));
        }
    }
}