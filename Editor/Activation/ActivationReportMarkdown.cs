using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Activation
{
    /// <summary>
    /// The report as Markdown for a project's DesignerChanges.md: a summary, the types Quetz does not draw, the inert Quetz attributes,
    /// the members under a departure from Odin, and the departures they name. Line endings are LF.
    /// </summary>
    internal static class ActivationReportMarkdown
    {
        public static string Build(ActivationReport report)
        {
            StringBuilder text = new StringBuilder();
            text.Append("## Quetz activation report\n\n");
            text.Append("Scanned on ").Append(report.ScannedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).Append(" with Quetz Inspector ")
                .Append(QuetzFeatures.Version).Append(" on Unity ").Append(Application.unityVersion).Append(".\n\n");
            if (report.OdinInstalled)
            {
                text.Append("Odin Inspector was installed, so Quetz drew nothing yet: the report shows what Quetz draws once the migration removes Odin.\n\n");
            }

            if (report.FallbackDisabled)
            {
                text.Append("`QUETZ_DISABLE_FALLBACK_EDITOR` was defined: Quetz draws only types whose editor derives from `QuetzEditor`.\n\n");
            }

            AppendSummary(text, report);
            AppendNotDrawn(text, report);
            AppendInert(text, report);
            AppendDepartures(text, report);
            AppendUnreadable(text, report);
            return text.ToString();
        }

        private static void AppendSummary(StringBuilder text, ActivationReport report)
        {
            text.Append("| | Count |\n|---|---|\n");
            Row(text, "MonoBehaviour and ScriptableObject types", Number(report.Types.Count));
            Row(text, "Activated", Number(report.Activated));
            Row(text, "Drawn by Quetz", Number(report.Drawn));
            Row(text, "Not drawn by Quetz", Number(report.Types.Count - report.Drawn));
            Row(text, "Members with inert Quetz attributes", Number(report.InertMembers));
            Row(text, "Members under a departure from Odin", Number(report.DepartureMembers));
            text.Append('\n');
        }

        private static void AppendNotDrawn(StringBuilder text, ActivationReport report)
        {
            text.Append("### Types Quetz does not draw\n\n");
            text.Append("They keep Unity's default inspector or their own editor.\n\n");
            bool any = false;
            foreach (ActivationReportType type in report.Types)
            {
                if (type.Drawn || type.Error != null)
                {
                    continue;
                }

                if (!any)
                {
                    text.Append("| Type | Script | Editor Unity picks | Why |\n|---|---|---|---|\n");
                    any = true;
                }

                Row(text, Code(type.Name), Code(type.ScriptPath), Cell(type.Editor), Cell(type.NotDrawnReason));
            }

            EndTable(text, any);
        }

        private static void AppendInert(StringBuilder text, ActivationReport report)
        {
            text.Append("### Inert Quetz attributes\n\n");
            text.Append("They sit on a type or a member that Quetz does not draw, so they change nothing.\n\n");
            bool any = false;
            foreach (ActivationReportType type in report.Types)
            {
                foreach (ActivationReportMember member in type.Members)
                {
                    if (!member.IsInert)
                    {
                        continue;
                    }

                    if (!any)
                    {
                        text.Append("| Type | Member | Attributes | Why |\n|---|---|---|---|\n");
                        any = true;
                    }

                    Row(text, Code(type.Name), Code(member.Path), Cell(member.Attributes), Cell(member.InertReason));
                }
            }

            EndTable(text, any);
        }

        private static void AppendDepartures(StringBuilder text, ActivationReport report)
        {
            text.Append("### Departures from Odin\n\n");
            text.Append("Members whose attributes Quetz draws differently from Odin.\n\n");
            HashSet<string> used = new HashSet<string>();
            bool any = false;
            foreach (ActivationReportType type in report.Types)
            {
                foreach (ActivationReportMember member in type.Members)
                {
                    if (!member.HasDepartures)
                    {
                        continue;
                    }

                    if (!any)
                    {
                        text.Append("| Type | Member | Attributes | Departures |\n|---|---|---|---|\n");
                        any = true;
                    }

                    foreach (ActivationDepartureHit hit in member.Hits)
                    {
                        used.Add(hit.Id);
                    }

                    Row(text, Code(type.Name), Code(member.Path), Cell(member.Attributes), Cell(member.DepartureText));
                }
            }

            EndTable(text, any);
            if (!any)
            {
                return;
            }

            text.Append("The departures, as Quetz Inspector's Decisions.md lists them:\n\n| Id | Quetz |\n|---|---|\n");
            foreach (KeyValuePair<string, string> entry in ActivationReportDepartures.Legend(used))
            {
                Row(text, entry.Key, Cell(entry.Value));
            }

            text.Append('\n');
        }

        private static void AppendUnreadable(StringBuilder text, ActivationReport report)
        {
            if (report.Unreadable == 0)
            {
                return;
            }

            text.Append("### Types the report could not read\n\n| Type | Error |\n|---|---|\n");
            foreach (ActivationReportType type in report.Types)
            {
                if (type.Error != null)
                {
                    Row(text, Code(type.Name), Cell(type.Error));
                }
            }

            text.Append('\n');
        }

        private static void EndTable(StringBuilder text, bool any)
        {
            text.Append(any ? "\n" : "None.\n\n");
        }

        private static void Row(StringBuilder text, params string[] cells)
        {
            text.Append('|');
            foreach (string cell in cells)
            {
                text.Append(' ').Append(cell).Append(" |");
            }

            text.Append('\n');
        }

        private static string Cell(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            return value.Replace("\r", " ").Replace("\n", " ").Replace("|", "\\|");
        }

        private static string Code(string value)
        {
            return string.IsNullOrEmpty(value) ? string.Empty : "`" + Cell(value).Replace("`", "'") + "`";
        }

        private static string Number(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}