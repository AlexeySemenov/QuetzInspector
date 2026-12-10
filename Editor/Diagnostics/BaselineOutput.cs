using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>
    /// Writes a baseline: the report as JSON with a Markdown summary beside it, or a gallery folder with its pictures, a
    /// manifest and an index page.
    /// </summary>
    internal static class BaselineOutput
    {
        private const int SlowestCount = 20;

        /// <summary>Writes the report and its summary; false, after logging why, when they could not be written.</summary>
        public static bool Write(BaselineReport report, string path)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
                File.WriteAllText(path, JsonUtility.ToJson(report, true), new UTF8Encoding(false));
                string summary = Path.ChangeExtension(path, ".md");
                File.WriteAllText(summary, Summary(report), new UTF8Encoding(false));
                Debug.Log($"[Quetz] Baseline {(report.cancelled ? "cancelled" : "written")}: {path} ({report.targets.Count} targets, {report.sweep.Count} " +
                    $"sweep entries, {report.reloads.Count} reloads). Summary: {summary}");
                return true;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                Debug.LogError($"[Quetz] Cannot write the baseline '{path}': {exception.Message}");
                return false;
            }
        }

        /// <summary>Writes the gallery's manifest and index; false, after logging why, when they could not be written.</summary>
        public static bool WriteGallery(BaselineReport report, string folder)
        {
            try
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "manifest.json"), JsonUtility.ToJson(report, true), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(folder, "index.html"), Index(report), new UTF8Encoding(false));
                Debug.Log($"[Quetz] Gallery {(report.cancelled ? "cancelled" : "written")}: {folder}/index.html ({report.images.Count} pictures).");
                return true;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                Debug.LogError($"[Quetz] Cannot write the gallery '{folder}': {exception.Message}");
                return false;
            }
        }

        /// <summary>Saves one picture; returns why it could not be saved, or null.</summary>
        public static string SavePicture(BaselinePicture picture, string folder, string file)
        {
            try
            {
                Directory.CreateDirectory(folder);
                picture.Save(Path.Combine(folder, file));
                return null;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                return $"Cannot save '{file}': {exception.Message}";
            }
        }

        private static string Summary(BaselineReport report)
        {
            StringBuilder text = new StringBuilder();
            text.AppendLine($"# Inspector baseline: {report.tool} {report.toolVersion}, {report.mode}");
            text.AppendLine();
            text.AppendLine($"- Project `{report.project}`, branch `{report.branch}`, commit `{report.commit}`{(report.workingTreeDirty ? " (working tree dirty)" : string.Empty)}");
            text.AppendLine($"- Unity {report.unity}, inspector width {Number(report.inspectorWidth)} px, generated {report.generatedUtc}{(report.cancelled ? ", **cancelled**" : string.Empty)}");
            BaselineMachine machine = report.machine;
            text.AppendLine($"- {machine.cpu}, {machine.cores} cores, {machine.memoryMb} MB, {machine.os}; code optimization {machine.codeOptimization}, " +
                $"debugger {(machine.debuggerAttached ? "attached" : "not attached")}, battery {machine.battery}, {Number(machine.pixelsPerPoint)} px per point");
            text.AppendLine($"- Allocations: {machine.allocationCounter}");
            foreach (string note in report.notes)
            {
                text.AppendLine($"- Note: {note}");
            }

            if (report.targets.Count > 0)
            {
                text.AppendLine();
                text.AppendLine("## Reference targets");
                text.AppendLine();
                text.AppendLine("Milliseconds per frame (a Layout and a Repaint; an edit cycle adds a keystroke's Layout and KeyDown and the change), and managed allocations per frame. " +
                    "A first draw counts every frame until its layout held: Frames says how many at most, and Height starts with its first frame's height when that differed.");
                text.AppendLine();
                text.AppendLine("| Target | Scenario | Path | n | Frames | Median ms | p90 ms | Max ms | Create ms | KB per frame | Allocations | Height | Note |");
                text.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|");
                foreach (BaselineTarget target in report.targets)
                {
                    string name = $"`{target.assetPath}` {target.type}{(target.dirtied ? " (dirtied)" : string.Empty)}";
                    if (target.error != null)
                    {
                        text.AppendLine($"| {name} | | | | | | | | | | | | {Cell(target.error)} |");
                        continue;
                    }

                    foreach (BaselineScenario scenario in target.scenarios)
                    {
                        text.AppendLine($"| {name} | {scenario.name} | {scenario.path} | {scenario.samples} | {(scenario.settleFrames > 0 ? Number(scenario.settleFrames) : string.Empty)} | " +
                            $"{Number(scenario.frameMs.median)} | {Number(scenario.frameMs.p90)} | {Number(scenario.frameMs.max)} | " +
                            $"{(scenario.createMs.n > 0 ? Number(scenario.createMs.median) : string.Empty)} | {Number(scenario.frameBytes.median / 1024d)} | " +
                            $"{Number(scenario.frameAllocations.median)} | {Height(scenario.settleFrames, scenario.firstHeight, scenario.contentHeight)} | {Cell(scenario.error)} |");
                        name = string.Empty;
                    }
                }
            }

            if (report.sweep.Count > 0)
            {
                List<BaselineSweepEntry> measured = report.sweep.FindAll(entry => entry.measured && entry.error == null);
                text.AppendLine();
                text.AppendLine($"## Sweep: {measured.Count} measured of {report.sweep.Count}");
                List<BaselineSweepEntry> settling = measured.FindAll(entry => entry.firstFrames > 1);
                int unsettled = measured.FindAll(entry => entry.firstUnsettled).Count;
                text.AppendLine();
                text.AppendLine($"{settling.Count} first draws needed more than one frame; {unsettled} of them did not settle within " +
                    $"{report.parameters.maxFirstDrawFrames} frames, and all their frames were counted.");
                AppendSlowest(text, measured, "first draws", entry => entry.firstMs, true);
                AppendSlowest(text, measured, "steady frames", entry => entry.steadyMs, false);
                if (settling.Count > 0)
                {
                    AppendSlowest(text, settling, "first draws that needed more than one frame", entry => entry.firstMs, true);
                }
                List<BaselineSweepEntry> failed = report.sweep.FindAll(entry => entry.error != null);
                if (failed.Count > 0)
                {
                    text.AppendLine();
                    text.AppendLine($"{failed.Count} entries failed; the JSON has their errors.");
                }
            }

            if (report.reloads.Count > 0)
            {
                List<double> measured = new List<double>();
                List<double> unity = new List<double>();
                foreach (BaselineReload reload in report.reloads)
                {
                    measured.Add(reload.measuredMs);
                    if (reload.unityTotalMs > 0d)
                    {
                        unity.Add(reload.unityTotalMs);
                    }
                }

                BaselineStat measuredStat = BaselineStats.Of(measured);
                BaselineStat unityStat = BaselineStats.Of(unity);
                text.AppendLine();
                text.AppendLine($"## Domain reloads: {report.reloads.Count}");
                text.AppendLine();
                text.AppendLine($"- Request to first editor update: median {Number(measuredStat.median)} ms, min {Number(measuredStat.min)}, max {Number(measuredStat.max)}");
                text.AppendLine($"- Unity's Domain Reload Profiling total: median {Number(unityStat.median)} ms over {unityStat.n} reloads");
            }

            return text.ToString();
        }

        private static void AppendSlowest(StringBuilder text, List<BaselineSweepEntry> entries, string what, Func<BaselineSweepEntry, double> value, bool firstDraws)
        {
            List<BaselineSweepEntry> sorted = new List<BaselineSweepEntry>(entries);
            sorted.Sort((a, b) => value(b).CompareTo(value(a)));
            List<double> all = new List<double>();
            foreach (BaselineSweepEntry entry in entries)
            {
                all.Add(value(entry));
            }

            BaselineStat stat = BaselineStats.Of(all);
            text.AppendLine();
            text.AppendLine($"### Slowest {Math.Min(SlowestCount, sorted.Count)} {what} (median {Number(stat.median)} ms, p90 {Number(stat.p90)} ms)");
            text.AppendLine();
            text.AppendLine(firstDraws ? "| Key | Type | ms | KB | Frames | Height | First of its type |" : "| Key | Type | ms | KB | Height | First of its type |");
            text.AppendLine(firstDraws ? "|---|---|---|---|---|---|---|" : "|---|---|---|---|---|---|");
            for (int i = 0; i < sorted.Count && i < SlowestCount; i++)
            {
                BaselineSweepEntry entry = sorted[i];
                string first = entry.firstOfType ? "yes" : string.Empty;
                if (firstDraws)
                {
                    text.AppendLine($"| `{entry.key}` | {entry.type} | {Number(value(entry))} | {Number(entry.firstBytes / 1024d)} | {Number(entry.firstFrames)} | " +
                        $"{Height(entry.firstFrames, entry.firstHeight, entry.contentHeight)} | {first} |");
                }
                else
                {
                    text.AppendLine($"| `{entry.key}` | {entry.type} | {Number(value(entry))} | {Number(entry.steadyBytes / 1024d)} | {Number(entry.contentHeight)} | {first} |");
                }
            }
        }

        /// <summary>A content height, preceded by the first frame's height when a first draw needed more frames and started at another height.</summary>
        private static string Height(int frames, float firstHeight, float height)
        {
            return frames > 1 && !Mathf.Approximately(firstHeight, height) ? $"{Number(firstHeight)} \u2192 {Number(height)}" : Number(height);
        }

        private static string Index(BaselineReport report)
        {
            StringBuilder html = new StringBuilder();
            html.AppendLine("<!DOCTYPE html>");
            html.AppendLine("<html lang=\"en\"><head><meta charset=\"utf-8\">");
            html.AppendLine($"<title>{Html($"{report.tool} gallery: {report.project}")}</title>");
            html.AppendLine("<style>body{font:14px system-ui,sans-serif;background:#202020;color:#ddd;margin:24px}" +
                "table{border-collapse:collapse}td,th{border-top:1px solid #444;padding:8px;vertical-align:top;text-align:left}" +
                "img{display:block;max-width:none;border:1px solid #555}code{color:#9cf}.error{color:#f99}</style></head><body>");
            html.AppendLine($"<h1>{Html(report.tool)} {Html(report.toolVersion)}: {Html(report.project)}</h1>");
            html.AppendLine($"<p>Branch <code>{Html(report.branch)}</code>, commit <code>{Html(report.commit)}</code>{(report.workingTreeDirty ? " (working tree dirty)" : string.Empty)}, " +
                $"Unity {Html(report.unity)}, {Number(report.inspectorWidth)} pt wide at {Number(report.machine.pixelsPerPoint)} px per point, {Html(report.generatedUtc)}." +
                $"{(report.cancelled ? " <strong>Cancelled.</strong>" : string.Empty)}</p>");
            html.AppendLine("<p>Default: the editor Unity creates, as it opens. Expanded: the property tree with every drawn foldout open.</p>");
            html.AppendLine("<table><tr><th>Target</th><th>Default</th><th>Expanded</th></tr>");
            for (int i = 0; i + 1 < report.images.Count; i += 2)
            {
                BaselineImage first = report.images[i];
                BaselineImage second = report.images[i + 1];
                html.AppendLine($"<tr><td><code>{Html(first.type)}</code><br>{Html(first.assetPath)}<br><small>{Html(first.key)}<br>editor {Html(first.editorType)}</small></td>");
                html.AppendLine($"<td>{Cell(first)}</td><td>{Cell(second)}</td></tr>");
            }

            html.AppendLine("</table></body></html>");
            return html.ToString();
        }

        private static string Cell(BaselineImage image)
        {
            string picture = string.IsNullOrEmpty(image.file) || image.width == 0
                ? string.Empty
                : $"<a href=\"{Html(image.file)}\"><img loading=\"lazy\" src=\"{Html(image.file)}\" width=\"{image.width}\" height=\"{image.height}\" alt=\"{Html(image.state)}\"></a>";
            string truncated = image.truncated ? $"<p class=\"error\">Cut at {BaselinePicture.MaxHeight} px.</p>" : string.Empty;
            string error = image.error != null ? $"<p class=\"error\">{Html(image.error)}</p>" : string.Empty;
            return picture + truncated + error;
        }

        private static string Cell(string text)
        {
            return string.IsNullOrEmpty(text) ? string.Empty : text.Replace("|", "\\|").Replace("\n", " ");
        }

        private static string Html(string text)
        {
            return WebUtility.HtmlEncode(text ?? string.Empty);
        }

        private static string Number(double value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }
}