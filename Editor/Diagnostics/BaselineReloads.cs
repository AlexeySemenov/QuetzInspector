using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>
    /// Measures domain reloads: it requests one with EditorUtility.RequestScriptReload, times it from the request to the first
    /// editor update after it, waits for the editor to settle and repeats. The run lives in SessionState, so it survives the
    /// reloads it causes. At the end it adds Unity's own "Domain Reload Profiling" breakdown from the editor log and writes the
    /// report. The check on every domain load is one SessionState read.
    /// </summary>
    [InitializeOnLoad]
    internal static class BaselineReloads
    {
        private const string Prefix = "PD.QuetzInspector.Baseline.Reloads.";
        private const string ActiveKey = Prefix + "Active";
        private const string PendingKey = Prefix + "Pending";
        private const string RemainingKey = Prefix + "Remaining";
        private const string RequestedKey = Prefix + "RequestedAt";
        private const string ReportKey = Prefix + "Report";
        private const string PathKey = Prefix + "Path";
        private const string QuitKey = Prefix + "Quit";
        private const string LogOffsetKey = Prefix + "LogOffset";
        private const double SettleSeconds = 2d;

        private static readonly Regex totalLine = new Regex(@"^Domain Reload Profiling: (\d+)ms\s*$", RegexOptions.CultureInvariant);
        private static readonly Regex stepLine = new Regex(@"^(\t+)(.+?) \((\d+)ms\)\s*$", RegexOptions.CultureInvariant);

        private static double resumeAt;

        static BaselineReloads()
        {
            if (AssetDatabase.IsAssetImportWorkerProcess() || !SessionState.GetBool(ActiveKey, false))
            {
                return;
            }

            if (SessionState.GetBool(PendingKey, false))
            {
                EditorApplication.update += AfterReload;
            }
            else
            {
                Wait();
            }
        }

        public static bool IsRunning => SessionState.GetBool(ActiveKey, false);

        public static bool Start(BaselineReport report, string path, int count, bool quitWhenDone)
        {
            if (IsRunning)
            {
                Debug.LogError("[Quetz] A domain-reload baseline is already running.");
                return false;
            }

            SessionState.SetBool(ActiveKey, true);
            SessionState.SetString(ReportKey, JsonUtility.ToJson(report));
            SessionState.SetString(PathKey, path);
            SessionState.SetBool(QuitKey, quitWhenDone);
            SessionState.SetInt(RemainingKey, Math.Max(1, count));
            SessionState.SetString(LogOffsetKey, LogLength().ToString(CultureInfo.InvariantCulture));
            Debug.Log($"[Quetz] Measuring {Math.Max(1, count)} domain reloads; the editor reloads its scripts until it is done.");
            Request();
            return true;
        }

        private static void Request()
        {
            SessionState.SetBool(PendingKey, true);
            SessionState.SetString(RequestedKey, EditorApplication.timeSinceStartup.ToString("R", CultureInfo.InvariantCulture));
            EditorUtility.RequestScriptReload();
        }

        private static void AfterReload()
        {
            EditorApplication.update -= AfterReload;
            double requested = double.Parse(SessionState.GetString(RequestedKey, "0"), CultureInfo.InvariantCulture);
            BaselineReport report = LoadReport();
            report.reloads.Add(new BaselineReload { measuredMs = Math.Round((EditorApplication.timeSinceStartup - requested) * 1000d, 1) });
            SessionState.SetString(ReportKey, JsonUtility.ToJson(report));
            SessionState.SetBool(PendingKey, false);
            SessionState.SetInt(RemainingKey, SessionState.GetInt(RemainingKey, 1) - 1);
            Wait();
        }

        private static void Wait()
        {
            resumeAt = EditorApplication.timeSinceStartup + SettleSeconds;
            EditorApplication.update += WaitThenContinue;
        }

        private static void WaitThenContinue()
        {
            if (EditorApplication.timeSinceStartup < resumeAt)
            {
                return;
            }

            EditorApplication.update -= WaitThenContinue;
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || GoldenMasterHost.IsRunning)
            {
                // Play mode, a compilation or another run would reload or load the domain in between and be timed with it.
                Finish(true);
            }
            else if (SessionState.GetInt(RemainingKey, 0) > 0)
            {
                Request();
            }
            else
            {
                Finish(false);
            }
        }

        private static void Finish(bool cancelled)
        {
            BaselineReport report = LoadReport();
            string path = SessionState.GetString(PathKey, string.Empty);
            bool quit = SessionState.GetBool(QuitKey, false);
            long offset = long.TryParse(SessionState.GetString(LogOffsetKey, "0"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed) ? parsed : 0L;
            foreach (string key in new[] { ActiveKey, PendingKey, RemainingKey, RequestedKey, ReportKey, PathKey, QuitKey, LogOffsetKey })
            {
                SessionState.EraseString(key);
                SessionState.EraseBool(key);
                SessionState.EraseInt(key);
            }

            AddUnityProfiling(report, offset);
            report.cancelled = cancelled;
            if (cancelled)
            {
                report.notes.Add("Play mode, a compilation or another run started between reloads; the run stopped there.");
            }

            bool written = BaselineOutput.Write(report, path);
            if (quit)
            {
                EditorApplication.Exit(written && !cancelled ? 0 : 1);
            }
        }

        /// <summary>Matches the last "Domain Reload Profiling" blocks the log gained during the run to the measured reloads, in order.</summary>
        private static void AddUnityProfiling(BaselineReport report, long offset)
        {
            List<BaselineReload> blocks = ReadProfiling(offset, report.notes);
            if (blocks.Count != report.reloads.Count)
            {
                report.notes.Add($"The editor log has {blocks.Count} Domain Reload Profiling blocks for {report.reloads.Count} measured reloads; the last ones were matched.");
            }

            int skip = Math.Max(0, blocks.Count - report.reloads.Count);
            int start = Math.Max(0, report.reloads.Count - blocks.Count);
            for (int i = start; i < report.reloads.Count; i++)
            {
                BaselineReload block = blocks[skip + i - start];
                report.reloads[i].unityTotalMs = block.unityTotalMs;
                report.reloads[i].unitySteps = block.unitySteps;
            }
        }

        private static List<BaselineReload> ReadProfiling(long offset, List<string> notes)
        {
            List<BaselineReload> blocks = new List<BaselineReload>();
            string path = Application.consoleLogPath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                notes.Add("The editor log was not found, so Unity's own reload timings are missing.");
                return blocks;
            }

            try
            {
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader reader = new StreamReader(stream))
                {
                    stream.Seek(Math.Min(offset, stream.Length), SeekOrigin.Begin);
                    BaselineReload current = null;
                    List<string> parents = new List<string>();
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        Match total = totalLine.Match(line);
                        if (total.Success)
                        {
                            current = new BaselineReload { unityTotalMs = double.Parse(total.Groups[1].Value, CultureInfo.InvariantCulture) };
                            blocks.Add(current);
                            parents.Clear();
                            continue;
                        }

                        Match step = current != null ? stepLine.Match(line) : Match.Empty;
                        if (!step.Success)
                        {
                            current = null;
                            continue;
                        }

                        int depth = step.Groups[1].Value.Length;
                        while (parents.Count >= depth)
                        {
                            parents.RemoveAt(parents.Count - 1);
                        }

                        parents.Add(step.Groups[2].Value);
                        current.unitySteps.Add(new GoldenMasterSetting { name = string.Join("/", parents), value = step.Groups[3].Value });
                    }
                }
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                notes.Add($"The editor log could not be read: {exception.Message}");
            }

            return blocks;
        }

        private static long LogLength()
        {
            string path = Application.consoleLogPath;
            try
            {
                return !string.IsNullOrEmpty(path) && File.Exists(path) ? new FileInfo(path).Length : 0L;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                // Without the length the whole log is read and the last blocks are matched.
                return 0L;
            }
        }

        private static BaselineReport LoadReport()
        {
            return JsonUtility.FromJson<BaselineReport>(SessionState.GetString(ReportKey, "{}")) ?? new BaselineReport();
        }
    }
}