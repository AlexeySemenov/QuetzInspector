using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using PD.QuetzInspector.Editor.Activation;
using PD.QuetzInspector.Editor.Utilities;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>
    /// Inspect All: draws every activated object of the project with Quetz, as the golden master does, and reports anything
    /// that drawing must not do: console errors, dirtied objects other than expected heals, changed files after a save, a wrong editor
    /// choice, a fallback editor whose UI Toolkit root is wrong. Project editors are never created. Documentation~/GoldenMaster.md says
    /// when to run it.
    /// </summary>
    internal static class QuetzInspectAll
    {
        private const string HostTitle = "Quetz: Inspect All";
        private const string ReportFolder = "Library/QuetzInspector/InspectAll";
        private const int GitTimeoutMilliseconds = 30000;

        [MenuItem("Tools/Quetz/Inspect All")]
        private static void InspectFromMenu()
        {
            Start(null, true, null, null, false);
        }

        /// <summary>
        /// <c>Unity -projectPath &lt;p&gt; -executeMethod PD.QuetzInspector.Editor.Diagnostics.QuetzInspectAll.RunFromCommandLine [-iaReport &lt;stem&gt;]
        /// [-iaHeals &lt;tsv&gt;] [-gmScope "&lt;asset path or folder&gt;;&lt;...&gt;"] [-gmNoTypeDefaults] [-gmQuit]</c>. Needs an interactive editor. Exit
        /// codes with -gmQuit: 0 clean, 1 findings (or cancelled), 2 could not start.
        /// </summary>
        public static void RunFromCommandLine()
        {
            bool quit = GoldenMasterEnvironment.HasCommandLineFlag("-gmQuit");
            if (Application.isBatchMode)
            {
                Debug.LogError("[Quetz] Inspect All needs an interactive editor; run Unity without -batchmode.");
                ExitIf(quit, 2);
                return;
            }

            Start(ParseScope(GoldenMasterEnvironment.GetCommandLineValue("-gmScope")), !GoldenMasterEnvironment.HasCommandLineFlag("-gmNoTypeDefaults"),
                GoldenMasterEnvironment.GetCommandLineValue("-iaReport"), GoldenMasterEnvironment.GetCommandLineValue("-iaHeals"), quit);
        }

        private static IReadOnlyList<string> ParseScope(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return null;
            }

            List<string> scope = new List<string>();
            foreach (string part in value.Split(';'))
            {
                string path = part.Trim().Replace('\\', '/').TrimEnd('/');
                if (path.Length > 0)
                {
                    scope.Add(path);
                }
            }

            scope.Sort(StringComparer.Ordinal);
            return scope.Count > 0 ? scope : null;
        }

        private static void Start(IReadOnlyList<string> scope, bool includeTypeDefaults, string reportStem, string healsPath, bool quitWhenDone)
        {
            if (!GoldenMasterEnvironment.CanStartDump())
            {
                ExitIf(quitWhenDone, 2);
                return;
            }

            InspectAllHeals heals = InspectAllHeals.Load(string.IsNullOrEmpty(healsPath) ? null : GoldenMasterEnvironment.ResolveOutputPath(healsPath));
            if (heals.Errors.Count > 0)
            {
                Debug.LogError("[Quetz] The heals file has errors: " + string.Join("; ", heals.Errors));
                ExitIf(quitWhenDone, 2);
                return;
            }

            GoldenMasterHeader header = GoldenMasterEnvironment.CreateHeader("quetz-inspectall", QuetzFeatures.Version, scope == null ? "project" : string.Join(";", scope));
            string stem = string.IsNullOrEmpty(reportStem)
                ? DefaultStem(header)
                : GoldenMasterEnvironment.ResolveOutputPath(reportStem);
            GitSnapshot before = GitSnapshot.Take();
            InspectAllJob job = new InspectAllJob(scope, includeTypeDefaults, heals);
            bool started = GoldenMasterHost.Run(HostTitle, job.Run(), succeeded => Finish(job, header, before, stem, succeeded, quitWhenDone));
            if (!started)
            {
                ExitIf(quitWhenDone, 2);
            }
        }

        private static string DefaultStem(GoldenMasterHeader header)
        {
            string commit = string.IsNullOrEmpty(header.commit) ? "nogit" : header.commit.Substring(0, Math.Min(10, header.commit.Length));
            string path = GoldenMasterEnvironment.UniqueOutputPath(ReportFolder, $"inspectall-{header.project}-{commit}", ".md");
            return path.Substring(0, path.Length - ".md".Length);
        }

        private static void Finish(InspectAllJob job, GoldenMasterHeader header, GitSnapshot before, string stem, bool succeeded, bool quitWhenDone)
        {
            // Outside the host: the save guard no longer refuses, so anything the drawing left dirty reaches the disk and the git check.
            AssetDatabase.SaveAssets();
            GitSnapshot after = GitSnapshot.Take();
            InspectAllReport report = new InspectAllReport(job, header, succeeded && job.Completed);
            report.CompareFiles(before, after);
            report.Complete();
            if (!report.Write(stem, out string error))
            {
                Debug.LogError($"[Quetz] Inspect All could not write its report {stem}: {error}");
                ExitIf(quitWhenDone, 2);
                return;
            }

            string message = $"[Quetz] Inspect All: {report.Verdict}. {report.Summary()} Report: {stem}.md";
            if (report.Findings.Count == 0)
            {
                Debug.Log(message);
            }
            else
            {
                Debug.LogWarning(message);
            }

            ExitIf(quitWhenDone, report.Findings.Count == 0 ? 0 : 1);
        }

        private static Action<int> migrationCompleted;

        /// <summary>Inspect All over the whole project for the migration's verify step; <paramref name="completed"/> gets the exit code the command line would give.</summary>
        internal static void StartForMigration(string reportStem, string healsPath, Action<int> completed)
        {
            migrationCompleted = completed;
            Start(null, true, reportStem, healsPath, false);
        }

        private static void ExitIf(bool quit, int code)
        {
            Action<int> completed = migrationCompleted;
            migrationCompleted = null;
            completed?.Invoke(code);
            if (quit)
            {
                EditorApplication.Exit(code);
            }
        }

        /// <summary>
        /// <c>git status --porcelain=v1 --untracked-files=no</c> of the project with a content hash per listed file (raw and with CRLF folded
        /// to LF), so a file that was already modified and changed again is caught, and a change in line endings alone is told apart. Paths
        /// are relative to the project root, which need not be the top of the repository.
        /// </summary>
        private sealed class GitSnapshot
        {
            public readonly Dictionary<string, FileState> Files = new Dictionary<string, FileState>(StringComparer.Ordinal);

            public string Failure { get; private set; }

            public static GitSnapshot Take()
            {
                GitSnapshot snapshot = new GitSnapshot();
                string root = GoldenMasterEnvironment.ProjectRoot;

                // Porcelain paths start at the top of the repository whatever the working folder: the project's own prefix is cut off.
                GitResult prefix = GitRunner.Run(root, "rev-parse --show-prefix", GitTimeoutMilliseconds);
                if (!prefix.Succeeded)
                {
                    snapshot.Failure = Describe(prefix, "git rev-parse --show-prefix failed");
                    return snapshot;
                }

                string projectPrefix = prefix.StandardOutput.Trim();
                GitResult status = GitRunner.Run(root, "status --porcelain=v1 -z --untracked-files=no -- .", GitTimeoutMilliseconds);
                if (!status.Succeeded)
                {
                    snapshot.Failure = Describe(status, "git status failed");
                    return snapshot;
                }

                string[] parts = status.StandardOutput.Split('\0');
                for (int i = 0; i < parts.Length; i++)
                {
                    string part = parts[i];
                    if (part.Length < 4)
                    {
                        continue;
                    }

                    string code = part.Substring(0, 2);
                    string path = part.Substring(3);
                    if (code[0] == 'R' || code[0] == 'C')
                    {
                        i++;
                    }

                    if (!path.StartsWith(projectPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        snapshot.Failure = $"git status listed '{path}', which is not under the project folder '{projectPrefix}'";
                        return snapshot;
                    }

                    path = path.Substring(projectPrefix.Length);
                    snapshot.Files[path] = FileState.Read(code, path);
                }

                return snapshot;
            }

            private static string Describe(GitResult result, string fallback)
            {
                return string.IsNullOrEmpty(result.StandardError) ? fallback : result.StandardError.Trim();
            }
        }

        /// <summary>A listed file's status code and content hashes; null hashes for a deleted file.</summary>
        private sealed class FileState
        {
            public string Code;
            public string Raw;
            public string Folded;

            public static FileState Read(string code, string path)
            {
                FileState state = new FileState { Code = code };
                string full = Path.Combine(GoldenMasterEnvironment.ProjectRoot, path);
                try
                {
                    if (File.Exists(full))
                    {
                        byte[] bytes = File.ReadAllBytes(full);
                        state.Raw = Hash(bytes);
                        state.Folded = Hash(Fold(bytes));
                    }
                }
                catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
                {
                    state.Raw = "unreadable: " + exception.Message;
                }

                return state;
            }

            private static byte[] Fold(byte[] bytes)
            {
                List<byte> folded = new List<byte>(bytes.Length);
                for (int i = 0; i < bytes.Length; i++)
                {
                    if (bytes[i] == (byte)'\r' && i + 1 < bytes.Length && bytes[i + 1] == (byte)'\n')
                    {
                        continue;
                    }

                    folded.Add(bytes[i]);
                }

                return folded.ToArray();
            }

            private static string Hash(byte[] bytes)
            {
                using (SHA1 sha = SHA1.Create())
                {
                    return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", string.Empty);
                }
            }
        }

        /// <summary>The InspectAll report: findings, every target, the census checks and the file check, as JSON and Markdown.</summary>
        private sealed class InspectAllReport
        {
            private readonly InspectAllJob job;
            private readonly GoldenMasterHeader header;
            private readonly bool completed;
            private readonly List<string> changedFiles = new List<string>();
            private readonly List<string> lineEndingFiles = new List<string>();
            private readonly List<string> environmentFiles = new List<string>();

            public readonly List<string> Findings = new List<string>();

            public InspectAllReport(InspectAllJob job, GoldenMasterHeader header, bool completed)
            {
                this.job = job;
                this.header = header;
                this.completed = completed;
            }

            public string Verdict => Findings.Count == 0 ? "CLEAN" : "FINDINGS";

            public void CompareFiles(GitSnapshot before, GitSnapshot after)
            {
                if (before.Failure != null || after.Failure != null)
                {
                    Findings.Add("Changed files could not be checked: " + (before.Failure ?? after.Failure));
                    return;
                }

                SortedSet<string> paths = new SortedSet<string>(before.Files.Keys, StringComparer.Ordinal);
                paths.UnionWith(after.Files.Keys);
                foreach (string path in paths)
                {
                    before.Files.TryGetValue(path, out FileState was);
                    after.Files.TryGetValue(path, out FileState now);
                    if (was != null && now != null && was.Code == now.Code && was.Raw == now.Raw)
                    {
                        continue;
                    }

                    string environment = job.EnvironmentReason(path);
                    if (LineEndingsOnly(path, was, now))
                    {
                        lineEndingFiles.Add(path);
                    }
                    else if (environment != null)
                    {
                        environmentFiles.Add($"{path} ({environment})");
                    }
                    else
                    {
                        changedFiles.Add($"{path} ({(was == null ? "clean" : was.Code.Trim())} -> {(now == null ? "clean" : now.Code.Trim())})");
                    }
                }
            }

            private static bool LineEndingsOnly(string path, FileState was, FileState now)
            {
                if (was != null && now != null)
                {
                    return was.Folded != null && was.Folded == now.Folded;
                }

                if (was == null && now != null)
                {
                    // Clean before the run: compare with the index, ignoring a carriage return at the end of a line.
                    GitResult diff = GitRunner.Run(GoldenMasterEnvironment.ProjectRoot, $"diff --quiet --ignore-cr-at-eol -- \"{path}\"", GitTimeoutMilliseconds);
                    return diff.ExitCode == 0;
                }

                return false;
            }

            public void Complete()
            {
                if (!completed)
                {
                    Findings.Add("The run did not complete (cancelled, or the host stopped).");
                }

                foreach (InspectAllTarget target in job.Targets)
                {
                    if (target.EditorWrong)
                    {
                        Findings.Add($"{target.Key}: wrong editor {target.EditorType} ({target.EditorKind}{(target.FallbackGui != null ? ", fallback CreateInspectorGUI " + target.FallbackGui : string.Empty)})");
                    }

                    if (target.DrawFailure != null)
                    {
                        Findings.Add($"{target.Key}: drawing failed: {target.DrawFailure}");
                    }
                    else if (!target.Settled)
                    {
                        Findings.Add($"{target.Key}: a pass did not settle within its frames");
                    }

                    if (target.ConsoleErrors > 0)
                    {
                        Findings.Add($"{target.Key}: {Number(target.ConsoleErrors)} console error(s)");
                    }

                    if (target.Dirtied && target.Heal == null)
                    {
                        Findings.Add($"{target.Key}: drawing dirtied it ({target.Type})");
                    }

                    if (target.SceneDirtied)
                    {
                        Findings.Add($"{target.Key}: drawing marked its scene dirty");
                    }
                }

                if (job.UnattributedErrors > 0)
                {
                    Findings.Add($"{Number(job.UnattributedErrors)} console error(s) while no target was drawing");
                }

                foreach (InspectAllCensusCheck check in job.Census)
                {
                    if (check.Failed)
                    {
                        Findings.Add($"census {check.Type}: {check.Outcome}");
                    }
                }

                foreach (string file in changedFiles)
                {
                    Findings.Add("changed file: " + file);
                }
            }

            public string Summary()
            {
                Totals totals = Count();
                return $"{Number(job.Targets.Count)} targets ({Number(totals.Unresolved)} unresolved), {Number(totals.Dirtied)} dirtied ({Number(totals.Heals)} expected heals), " +
                    $"{Number(job.ConsoleMessages.Count)} console errors, {Number(totals.WrongEditors)} wrong editors, {Number(totals.ProjectEditors)} project editors " +
                    $"not created, {Number(job.Census.Count)} census types ({Number(totals.CensusChecked)} fallback editors checked, {Number(totals.CensusFailed)} failed), " +
                    $"{Number(changedFiles.Count)} changed files ({Number(lineEndingFiles.Count)} in line endings only, {Number(environmentFiles.Count)} not by the drawing), " +
                    $"{Number(totals.Modifications)} undo " +
                    $"modifications, {Number(totals.ChangeEvents)} change events, {Number(totals.RefusedSaves)} refused saves, {Number(totals.Unsettled)} unsettled.";
            }

            public bool Write(string stem, out string error)
            {
                error = null;
                try
                {
                    string folder = Path.GetDirectoryName(stem);
                    if (!string.IsNullOrEmpty(folder))
                    {
                        Directory.CreateDirectory(folder);
                    }

                    File.WriteAllText(stem + ".json", ToJson(), new UTF8Encoding(false));
                    File.WriteAllText(stem + ".md", ToMarkdown(), new UTF8Encoding(false));
                    return true;
                }
                catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException ||
                    exception is NotSupportedException)
                {
                    error = exception.Message;
                    return false;
                }
            }

            private Totals Count()
            {
                Totals totals = new Totals();
                foreach (InspectAllTarget target in job.Targets)
                {
                    totals.Unresolved += target.Error != null ? 1 : 0;
                    totals.Dirtied += target.Dirtied ? 1 : 0;
                    totals.Heals += target.Dirtied && target.Heal != null ? 1 : 0;
                    totals.WrongEditors += target.EditorWrong ? 1 : 0;
                    totals.ProjectEditors += target.EditorKind != null && target.EditorKind.EndsWith("(not created)", StringComparison.Ordinal) ? 1 : 0;
                    totals.Modifications += target.Modifications;
                    totals.ChangeEvents += target.ChangeEvents;
                    totals.RefusedSaves += target.RefusedSaves;
                    totals.Unsettled += target.Settled ? 0 : 1;
                }

                foreach (InspectAllCensusCheck check in job.Census)
                {
                    totals.CensusChecked += check.Outcome != null && check.Outcome.StartsWith("CreateInspectorGUI", StringComparison.Ordinal) ? 1 : 0;
                    totals.CensusFailed += check.Failed ? 1 : 0;
                }

                return totals;
            }

            private string ToJson()
            {
                Totals totals = Count();
                GoldenMasterJsonWriter json = new GoldenMasterJsonWriter();
                json.BeginObject();
                json.Property("tool", header.tool);
                json.Property("toolVersion", header.toolVersion);
                json.Property("project", header.project);
                json.Property("branch", header.branch);
                json.Property("commit", header.commit);
                json.Property("workingTreeDirty", header.workingTreeDirty);
                json.Property("unity", header.unity);
                json.Property("scope", header.scope);
                json.Property("generatedUtc", header.generatedUtc);
                json.Property("verdict", Verdict);
                json.Property("completed", completed);
                json.Property("findings", Findings);
                json.Name("totals");
                json.BeginObject();
                json.Property("targets", job.Targets.Count);
                json.Property("unresolved", totals.Unresolved);
                json.Property("dirtied", totals.Dirtied);
                json.Property("expectedHeals", totals.Heals);
                json.Property("consoleErrors", job.ConsoleMessages.Count);
                json.Property("wrongEditors", totals.WrongEditors);
                json.Property("projectEditorsNotCreated", totals.ProjectEditors);
                json.Property("censusTypes", job.Census.Count);
                json.Property("censusFallbacksChecked", totals.CensusChecked);
                json.Property("censusFailed", totals.CensusFailed);
                json.Property("changedFiles", changedFiles.Count);
                json.Property("lineEndingOnlyFiles", lineEndingFiles.Count);
                json.Property("environmentFiles", environmentFiles.Count);
                json.Property("undoModifications", totals.Modifications);
                json.Property("changeEvents", totals.ChangeEvents);
                json.Property("refusedSaves", totals.RefusedSaves);
                json.Property("unsettled", totals.Unsettled);
                json.EndObject();
                json.Property("consoleMessages", job.ConsoleMessages);
                json.Property("changedFiles", changedFiles);
                json.Property("lineEndingOnlyFiles", lineEndingFiles);
                json.Property("environmentFiles", environmentFiles);
                json.Property("dirtyAssets", job.DirtyAssets);
                json.Name("targets");
                json.BeginArray();
                foreach (InspectAllTarget target in job.Targets)
                {
                    json.BeginObject();
                    json.Property("key", target.Key);
                    json.Property("kind", target.Kind);
                    json.Property("type", target.Type);
                    json.Property("editorType", target.EditorType);
                    json.Property("editorKind", target.EditorKind);
                    json.Property("editorWrong", target.EditorWrong);
                    json.Property("fallbackGui", target.FallbackGui);
                    json.Property("error", target.Error);
                    json.Property("drawFailure", target.DrawFailure);
                    json.Property("settled", target.Settled);
                    json.Property("dirtied", target.Dirtied);
                    json.Property("heal", target.Heal);
                    json.Property("sceneDirtied", target.SceneDirtied);
                    json.Property("consoleErrors", target.ConsoleErrors);
                    json.Property("undoModifications", target.Modifications);
                    json.Property("changeEvents", target.ChangeEvents);
                    json.Property("refusedSaves", target.RefusedSaves);
                    json.Property("notes", target.Notes);
                    json.EndObject();
                }

                json.EndArray();
                json.Name("census");
                json.BeginArray();
                foreach (InspectAllCensusCheck check in job.Census)
                {
                    json.BeginObject();
                    json.Property("type", check.Type);
                    json.Property("sample", check.Sample);
                    json.Property("editorType", check.EditorType);
                    json.Property("outcome", check.Outcome);
                    json.Property("failed", check.Failed);
                    json.EndObject();
                }

                json.EndArray();
                json.EndObject();
                return json.ToString();
            }

            private string ToMarkdown()
            {
                StringBuilder text = new StringBuilder();
                text.Append($"# Inspect All: {Verdict}\n\n");
                text.Append($"- project {header.project}, {header.branch} {header.commit}{(header.workingTreeDirty ? " (dirty)" : string.Empty)}, Unity {header.unity}\n");
                text.Append($"- tool {header.toolVersion}, scope {header.scope}, {header.generatedUtc}\n");
                text.Append($"- {Summary()}\n");
                AppendList(text, "Findings", Findings);
                AppendList(text, "Console errors", new List<string>(job.ConsoleMessages));
                AppendList(text, "Changed files", changedFiles);
                AppendList(text, "Changed in line endings only (info)", lineEndingFiles);
                AppendList(text, "Changed without the drawing: dirty before the run, or by opening a scene (info)", environmentFiles);
                AppendList(text, "Persistent objects the run left dirty, by phase (what the closing save writes)", new List<string>(job.DirtyAssets));
                List<string> dirtied = new List<string>();
                List<string> editors = new List<string>();
                List<string> other = new List<string>();
                foreach (InspectAllTarget target in job.Targets)
                {
                    if (target.Dirtied)
                    {
                        dirtied.Add($"`{target.Key}` ({target.Type}){(target.Heal != null ? " expected heal: " + target.Heal : string.Empty)}");
                    }

                    if ((target.EditorKind != null && target.EditorKind != "Quetz fallback") || target.FallbackGui != null)
                    {
                        editors.Add($"`{target.Key}`: {target.EditorType} ({target.EditorKind}{(target.FallbackGui != null ? ", fallback CreateInspectorGUI " + target.FallbackGui : string.Empty)})");
                    }

                    if (target.Error != null || target.Notes.Count > 0 || target.Modifications > 0 || target.ChangeEvents > 0 || target.RefusedSaves > 0)
                    {
                        other.Add($"`{target.Key}`: {target.Error ?? string.Empty} {string.Join(" ", target.Notes)} modifications {Number(target.Modifications)}, " +
                            $"change events {Number(target.ChangeEvents)}, refused saves {Number(target.RefusedSaves)}");
                    }
                }

                AppendList(text, "Dirtied targets", dirtied);
                AppendList(text, "Editor choices other than a Quetz fallback, and fallback UI Toolkit checks", editors);
                AppendList(text, "Targets with notes or write signals", other);
                List<string> census = new List<string>();
                foreach (InspectAllCensusCheck check in job.Census)
                {
                    census.Add($"{check.Type}: {check.EditorType ?? "-"}: {check.Outcome} (sample {check.Sample ?? "-"})");
                }

                AppendList(text, "Census types", census);
                return text.ToString();
            }

            private static void AppendList(StringBuilder text, string title, List<string> items)
            {
                text.Append("\n## ").Append(title).Append(" (").Append(Number(items.Count)).Append(")\n\n");
                if (items.Count == 0)
                {
                    text.Append("None.\n");
                    return;
                }

                foreach (string item in items)
                {
                    text.Append("- ").Append(item).Append('\n');
                }
            }

            private static string Number(int value)
            {
                return value.ToString(CultureInfo.InvariantCulture);
            }

            private sealed class Totals
            {
                public int Unresolved;
                public int Dirtied;
                public int Heals;
                public int WrongEditors;
                public int ProjectEditors;
                public int Modifications;
                public int ChangeEvents;
                public int RefusedSaves;
                public int Unsettled;
                public int CensusChecked;
                public int CensusFailed;
            }
        }
    }
}