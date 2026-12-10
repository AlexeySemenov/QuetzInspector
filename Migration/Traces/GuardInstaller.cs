using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using PD.QuetzInspector.Editor.Utilities;
using PD.QuetzInspector.Migration.Rewrite;
using PD.QuetzInspector.Migration.Transfer;

namespace PD.QuetzInspector.Migration.Traces
{
    /// <summary>How installing the guard ended, and the git commands a person still runs.</summary>
    internal sealed class GuardInstallResult
    {
        public bool Succeeded { get; set; }

        /// <summary>The hook was already there, byte for byte; nothing was written.</summary>
        public bool AlreadyInstalled { get; set; }

        public string RepositoryRoot { get; set; } = string.Empty;

        /// <summary>Absolute path of the installed hook.</summary>
        public string HookPath { get; set; } = string.Empty;

        /// <summary>The value of core.hooksPath, empty when unset.</summary>
        public string HooksPath { get; set; } = string.Empty;

        /// <summary>True when core.hooksPath already points at .githooks, so the hook runs.</summary>
        public bool HooksPathActive { get; set; }

        /// <summary>The commands a person runs once, in order; empty entries are left out.</summary>
        public List<string> Commands { get; } = new List<string>();

        public List<MigrationFinding> Findings { get; } = new List<MigrationFinding>();
    }

    /// <summary>
    /// Installs the package's pre-commit hook (Tools~/guard/pre-commit) as .githooks/pre-commit at the repository root, byte-exact with
    /// LF line endings. It never overwrites a different file and never runs git config: it returns the commands that activate the hook.
    /// </summary>
    internal static class GuardInstaller
    {
        public const string HookRelativePath = ".githooks/pre-commit";
        public const string HookSourceRelativePath = "Tools~/guard/pre-commit";
        public const string Marker = "quetz-odin-guard";
        public const string HooksPathCommand = "git config core.hooksPath .githooks";
        public const string ExecutableCommand = "git add --chmod=+x .githooks/pre-commit";

        /// <summary>The hook inside this package, found through the package that holds this assembly.</summary>
        public static bool TryLocateSource(out string absolutePath, out string error)
        {
            absolutePath = string.Empty;
            UnityEditor.PackageManager.PackageInfo package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(GuardInstaller).Assembly);
            if (package == null || string.IsNullOrEmpty(package.resolvedPath))
            {
                error = "the migration assembly does not belong to an installed package";
                return false;
            }

            absolutePath = MigrationPaths.Normalize(Path.Combine(package.resolvedPath, HookSourceRelativePath));
            if (!File.Exists(absolutePath))
            {
                error = $"the package has no {HookSourceRelativePath} ({absolutePath})";
                return false;
            }

            error = string.Empty;
            return true;
        }

        /// <summary>Installs the package's own hook into the repository that holds the project.</summary>
        public static GuardInstallResult Install(string projectRoot)
        {
            if (!TryLocateSource(out string source, out string error))
            {
                GuardInstallResult result = new GuardInstallResult();
                result.Findings.Add(MigrationFinding.Error(TraceFindingCodes.GuardSourceMissing, TraceCategories.Guard,
                    $"The guard cannot be installed: {error}.", HookSourceRelativePath));
                return result;
            }

            return Install(projectRoot, source);
        }

        /// <summary>Installs a given hook file; for the window, the command line and checks against another copy.</summary>
        public static GuardInstallResult Install(string projectRoot, string sourcePath)
        {
            GuardInstallResult result = new GuardInstallResult();
            if (!OdinTraceScan.TryLocateRepository(projectRoot, out string repositoryRoot, out string _, out string error))
            {
                result.Findings.Add(MigrationFinding.Error(TraceFindingCodes.GuardNotRepository, TraceCategories.Guard,
                    $"The project is not inside a git work tree, so there is nothing to guard: {error}"));
                return result;
            }

            result.RepositoryRoot = repositoryRoot;
            result.HookPath = MigrationPaths.ToAbsolute(repositoryRoot, HookRelativePath);
            if (!TransferFiles.TryRead(sourcePath, out byte[] sourceBytes, out error))
            {
                result.Findings.Add(MigrationFinding.Error(TraceFindingCodes.GuardSourceMissing, TraceCategories.Guard,
                    $"The package's hook cannot be read: {error}", sourcePath));
                return result;
            }

            // A checkout with core.autocrlf may hold the package's copy with CRLF; the installed hook is always LF.
            byte[] hook = ToLf(sourceBytes);
            if (File.Exists(result.HookPath))
            {
                if (!TransferFiles.TryRead(result.HookPath, out byte[] existing, out error))
                {
                    result.Findings.Add(MigrationFinding.Error(TraceFindingCodes.GuardWriteFailed, TraceCategories.Guard,
                        $"The existing hook cannot be read: {error}", HookRelativePath));
                    return result;
                }

                if (SourceLayout.Sha256(existing) != SourceLayout.Sha256(hook))
                {
                    bool ours = TraceText.Decode(existing, 0, existing.Length).IndexOf(Marker, StringComparison.Ordinal) >= 0;
                    string what = ours ? "another version of the Quetz guard, or an edited copy" : "a different pre-commit hook";
                    result.Findings.Add(MigrationFinding.Error(TraceFindingCodes.GuardForeignHook, TraceCategories.Guard,
                        $"{HookRelativePath} already holds {what}, which is never overwritten. Merge {sourcePath} into it by hand, or move it away and " +
                        "install again.", HookRelativePath));
                    return result;
                }

                result.AlreadyInstalled = true;
            }
            else if (!Write(repositoryRoot, hook, result))
            {
                return result;
            }

            MakeExecutable(result);
            ReadHooksPath(repositoryRoot, result);
            CheckLineEndings(repositoryRoot, result);
            result.Succeeded = true;
            result.Findings.Add(MigrationFinding.Info(TraceFindingCodes.GuardInstalled, TraceCategories.Guard,
                result.AlreadyInstalled ? "The guard was already installed." : "The guard is installed.", HookRelativePath));
            return result;
        }

        /// <summary>True when the repository's .githooks/pre-commit carries the guard's marker.</summary>
        public static bool IsInstalled(string repositoryRoot)
        {
            string path = MigrationPaths.ToAbsolute(repositoryRoot, HookRelativePath);
            return TransferFiles.TryRead(path, out byte[] bytes, out string _) &&
                   TraceText.Decode(bytes, 0, Math.Min(bytes.Length, 4096)).IndexOf(Marker, StringComparison.Ordinal) >= 0;
        }

        public static byte[] ToLf(byte[] bytes)
        {
            MemoryStream result = new MemoryStream(bytes.Length);
            for (int i = 0; i < bytes.Length; i++)
            {
                if (bytes[i] == (byte)'\r' && i + 1 < bytes.Length && bytes[i + 1] == (byte)'\n')
                {
                    continue;
                }

                result.WriteByte(bytes[i]);
            }

            return result.ToArray();
        }

        private static bool Write(string repositoryRoot, byte[] hook, GuardInstallResult result)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(result.HookPath));
            }
            catch (Exception exception) when (TransferFiles.IsFileError(exception))
            {
                result.Findings.Add(MigrationFinding.Error(TraceFindingCodes.GuardWriteFailed, TraceCategories.Guard,
                    $"The .githooks folder cannot be created: {exception.Message}", HookRelativePath));
                return false;
            }

            ReplaceOutcome outcome = TransferFiles.TryReplace(repositoryRoot, HookRelativePath, null, hook, SourceLayout.Sha256(hook), out bool _,
                out string error);
            if (outcome != ReplaceOutcome.Replaced)
            {
                result.Findings.Add(MigrationFinding.Error(TraceFindingCodes.GuardWriteFailed, TraceCategories.Guard, $"The hook could not be written: {error}",
                    HookRelativePath));
                return false;
            }

            return true;
        }

        // Git on macOS and Linux runs only an executable hook. The file mode in the work tree is set here; the one committed for every
        // other clone is what 'git add --chmod=+x' records, so that command is always listed.
        private static void MakeExecutable(GuardInstallResult result)
        {
            result.Commands.Add(ExecutableCommand);
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                return;
            }

            try
            {
                ProcessStartInfo info = new ProcessStartInfo("chmod", $"+x \"{result.HookPath}\"") { UseShellExecute = false, CreateNoWindow = true };
                using (Process process = Process.Start(info))
                {
                    if (process != null && process.WaitForExit(10000) && process.ExitCode == 0)
                    {
                        return;
                    }
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException || exception is System.ComponentModel.Win32Exception)
            {
                // A process boundary: no chmod on this system; reported below like a failed one.
            }

            result.Findings.Add(MigrationFinding.Warning(TraceFindingCodes.GuardModeFailed, TraceCategories.Guard,
                $"The hook could not be made executable; run: chmod +x {HookRelativePath}", HookRelativePath));
        }

        private static void ReadHooksPath(string repositoryRoot, GuardInstallResult result)
        {
            GitResult config = GitRunner.Run(repositoryRoot, "config --get core.hooksPath", GitRunner.DefaultTimeoutMilliseconds);
            result.HooksPath = config.Succeeded ? config.StandardOutput.Trim() : string.Empty;
            string normalized = MigrationPaths.Normalize(result.HooksPath).TrimEnd('/');
            result.HooksPathActive = normalized == ".githooks" ||
                                     string.Equals(normalized, MigrationPaths.ToAbsolute(repositoryRoot, ".githooks"), MigrationPaths.PathComparison);
            if (result.HooksPathActive)
            {
                return;
            }

            result.Commands.Insert(0, HooksPathCommand);
            if (result.HooksPath.Length > 0)
            {
                result.Findings.Add(MigrationFinding.Warning(TraceFindingCodes.GuardOtherHooksPath, TraceCategories.Guard,
                    $"core.hooksPath is '{result.HooksPath}', so the guard does not run until it points at .githooks: {HooksPathCommand}"));
            }
            else
            {
                result.Findings.Add(MigrationFinding.Info(TraceFindingCodes.GuardHooksPath, TraceCategories.Guard,
                    $"The guard runs once each clone sets: {HooksPathCommand}"));
            }

            GitResult hooks = GitRunner.Run(repositoryRoot, "rev-parse --git-path hooks/pre-commit", GitRunner.DefaultTimeoutMilliseconds);
            if (hooks.Succeeded)
            {
                string path = hooks.StandardOutput.Trim();
                string absolute = Path.IsPathRooted(path) ? path : Path.Combine(repositoryRoot, path);
                if (File.Exists(absolute))
                {
                    result.Findings.Add(MigrationFinding.Warning(TraceFindingCodes.GuardShadowedHook, TraceCategories.Guard,
                        $"{path} exists and stops running once core.hooksPath points at .githooks; merge it into {HookRelativePath} if it is still needed."));
                }
            }
        }

        // A checkout that converts the hook to CRLF breaks it in sh; an 'eol=lf' attribute keeps it LF in every clone.
        private static void CheckLineEndings(string repositoryRoot, GuardInstallResult result)
        {
            GitResult attribute = GitRunner.Run(repositoryRoot, $"check-attr eol -- {HookRelativePath}", GitRunner.DefaultTimeoutMilliseconds);
            if (attribute.Succeeded && attribute.StandardOutput.TrimEnd().EndsWith(": lf", StringComparison.Ordinal))
            {
                return;
            }

            result.Findings.Add(MigrationFinding.Info(TraceFindingCodes.GuardLineEndings, TraceCategories.Guard,
                "Add '.githooks/* text eol=lf' to .gitattributes, so no checkout turns the hook's line endings into CRLF, which sh cannot run.", ".gitattributes"));
        }
    }
}