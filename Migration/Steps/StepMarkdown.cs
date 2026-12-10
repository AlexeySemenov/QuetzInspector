using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PD.QuetzInspector.Migration.Steps
{
    /// <summary>The Markdown of the reports of the steps after the code transfer; table cells are escaped and shortened.</summary>
    internal sealed class StepMarkdown
    {
        private const int MaxCellLength = 400;

        private readonly StringBuilder text = new StringBuilder();

        public StringBuilder Builder => text;

        public void Heading(int level, string title)
        {
            text.Append('#', level).Append(' ').Append(Escape(title)).Append('\n').Append('\n');
        }

        public void Line(string line)
        {
            text.Append(line).Append('\n');
        }

        public void Bullet(string line)
        {
            text.Append("- ").Append(line).Append('\n');
        }

        public void Blank()
        {
            text.Append('\n');
        }

        public void Table(string[] headers, List<string[]> rows)
        {
            if (rows.Count == 0)
            {
                Line("None.");
                Blank();
                return;
            }

            Row(headers);
            text.Append('|');
            for (int i = 0; i < headers.Length; i++)
            {
                text.Append(" --- |");
            }

            text.Append('\n');
            foreach (string[] row in rows)
            {
                Row(row);
            }

            Blank();
        }

        /// <summary>One row per finding that is not information, or "None.".</summary>
        public void Findings(IEnumerable<MigrationFinding> findings)
        {
            List<string[]> rows = new List<string[]>();
            foreach (MigrationFinding finding in findings)
            {
                rows.Add(new[] { finding.severity, finding.code, finding.Location, finding.message });
            }

            Table(new[] { "Severity", "Code", "Where", "Message" }, rows);
        }

        public void Lines(string title, IEnumerable<string> lines)
        {
            Heading(2, title);
            int count = 0;
            foreach (string line in lines)
            {
                Bullet("`" + line.Replace("`", "'") + "`");
                count++;
            }

            if (count == 0)
            {
                Line("None.");
            }

            Blank();
        }

        public static string Number(long value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        public static string Plural(long count, string noun)
        {
            return $"{Number(count)} {(count == 1 ? noun : noun + "s")}";
        }

        public override string ToString()
        {
            return text.ToString();
        }

        private void Row(string[] cells)
        {
            text.Append('|');
            foreach (string cell in cells)
            {
                text.Append(' ').Append(Escape(cell)).Append(" |");
            }

            text.Append('\n');
        }

        private static string Escape(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            string escaped = value.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Replace("|", "\\|");
            return escaped.Length > MaxCellLength ? escaped.Substring(0, MaxCellLength) + "..." : escaped;
        }
    }
}