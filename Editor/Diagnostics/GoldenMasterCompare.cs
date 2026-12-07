using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>
    /// The Phase 0 determinism check: two dumps of the same commit must match line for line, apart from the header's
    /// timestamp. The behavioural diff between an Odin and a Quetz dump is a separate tool.
    /// </summary>
    internal static class GoldenMasterCompare
    {
        private const int MaxReportedDifferences = 50;

        [MenuItem("Tools/Quetz/Golden Master/Compare Two Dumps Exactly...")]
        private static void CompareFromMenu()
        {
            string folder = Path.Combine(GoldenMasterEnvironment.ProjectRoot, GoldenMasterEnvironment.OutputFolder);
            string first = EditorUtility.OpenFilePanel("First dump", folder, "gz");
            if (string.IsNullOrEmpty(first))
            {
                return;
            }

            string second = EditorUtility.OpenFilePanel("Second dump", Path.GetDirectoryName(first), "gz");
            if (string.IsNullOrEmpty(second))
            {
                return;
            }

            if (string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase))
            {
                Debug.LogError("[Quetz] Pick two different dump files; a file always matches itself.");
                return;
            }

            string report = CompareExactly(first, second, out int differences);
            if (differences == 0)
            {
                Debug.Log($"[Quetz] The dumps match: {first} and {second}.");
            }
            else
            {
                Debug.LogError($"[Quetz] {differences} line(s) differ between {first} and {second}:\n{report}");
            }
        }

        public static string CompareExactly(string firstPath, string secondPath, out int differences)
        {
            differences = 0;
            StringBuilder report = new StringBuilder();
            try
            {
                using (StreamReader first = OpenReader(firstPath))
                using (StreamReader second = OpenReader(secondPath))
                {
                    int lineNumber = 0;
                    while (true)
                    {
                        string a = first.ReadLine();
                        string b = second.ReadLine();
                        if (a == null && b == null)
                        {
                            break;
                        }

                        lineNumber++;
                        if (lineNumber == 1)
                        {
                            a = WithoutTimestamp(a);
                            b = WithoutTimestamp(b);
                        }

                        if (a == b)
                        {
                            continue;
                        }

                        differences++;
                        if (differences <= MaxReportedDifferences)
                        {
                            report.AppendLine($"line {lineNumber}: {Describe(a)} | {Describe(b)}");
                        }
                    }
                }
            }
            catch (Exception exception) when (exception is IOException || exception is InvalidDataException || exception is UnauthorizedAccessException)
            {
                differences = -1;
                return $"Cannot read the dumps: {exception.Message}";
            }

            return report.ToString();
        }

        private static StreamReader OpenReader(string path)
        {
            return new StreamReader(new GZipStream(File.OpenRead(path), CompressionMode.Decompress), Encoding.UTF8);
        }

        private static string WithoutTimestamp(string headerLine)
        {
            if (headerLine == null)
            {
                return null;
            }

            GoldenMasterHeader header = JsonUtility.FromJson<GoldenMasterHeader>(headerLine);
            header.generatedUtc = null;
            return JsonUtility.ToJson(header);
        }

        private static string Describe(string line)
        {
            if (line == null)
            {
                return "<missing>";
            }

            GoldenMasterEntry entry = line.Contains("\"record\":\"entry\"") ? JsonUtility.FromJson<GoldenMasterEntry>(line) : null;
            return entry != null ? $"entry {entry.key}" : line.Substring(0, Math.Min(line.Length, 160));
        }
    }
}