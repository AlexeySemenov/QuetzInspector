using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using PD.QuetzInspector.Migration.State;
using UnityEditor.Compilation;
using UnityEngine;

namespace PD.QuetzInspector.Migration.Transfer
{
    /// <summary>Turns compiler messages, from the compilation pipeline or from the log, into state records and findings.</summary>
    internal static class CompileMessages
    {
        public const string ErrorType = "error";

        private static readonly Regex CodePattern = new Regex(@"\b(CS\d{4})\b", RegexOptions.CultureInvariant);
        private static readonly Regex TextPattern = new Regex(@"(?:error|warning)\s+CS\d{4}\s*:\s*(?<text>.*)$", RegexOptions.CultureInvariant | RegexOptions.Singleline);

        private static readonly Regex LogLinePattern = new Regex(@"^(?<file>[^\r\n]+?)\((?<line>\d+),(?<column>\d+)\)\s*:\s*(?<kind>error|warning)\s+(?<code>CS\d{4})\s*:",
            RegexOptions.CultureInvariant);

        public const string WarningType = "warning";

        /// <summary>The error messages of one compiled assembly; warnings are dropped.</summary>
        public static List<CompilerMessageRecord> Errors(string assemblyPath, CompilerMessage[] messages)
        {
            return OfType(assemblyPath, messages, CompilerMessageType.Error, ErrorType);
        }

        /// <summary>The warning messages of one compiled assembly.</summary>
        public static List<CompilerMessageRecord> Warnings(string assemblyPath, CompilerMessage[] messages)
        {
            return OfType(assemblyPath, messages, CompilerMessageType.Warning, WarningType);
        }

        /// <summary>A log line in the compiler's "file(line,column): error CS0000: text" form; false for any other line.</summary>
        public static bool TryParseLogLine(string text, out CompilerMessageRecord record, out bool isError)
        {
            record = null;
            isError = false;
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            string firstLine = text.Split('\n')[0].TrimEnd('\r');
            Match match = LogLinePattern.Match(firstLine);
            if (!match.Success)
            {
                return false;
            }

            isError = match.Groups["kind"].Value == "error";
            int.TryParse(match.Groups["line"].Value, out int line);
            int.TryParse(match.Groups["column"].Value, out int column);
            record = CompilerMessageRecord.Create(string.Empty, MigrationPaths.Normalize(match.Groups["file"].Value), line, column,
                isError ? ErrorType : WarningType, firstLine);
            return true;
        }

        /// <summary>
        /// The compiler errors this editor process has written to its log, without repeats. For a compilation the gate could not
        /// watch: the one an editor runs at startup, before any of the package's code is loaded.
        /// </summary>
        public static List<CompilerMessageRecord> ReadLoggedErrors()
        {
            List<CompilerMessageRecord> errors = new List<CompilerMessageRecord>();
            string path = Application.consoleLogPath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return errors;
            }

            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader reader = new StreamReader(stream))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        // Build output can run into the message on the same line; such a line is read through its other copies.
                        if (line.IndexOf(": error CS", StringComparison.Ordinal) < 0 ||
                            !TryParseLogLine(line, out CompilerMessageRecord record, out bool isError) || !isError || record.file.IndexOf('*') >= 0 ||
                            !seen.Add(Key(record)))
                        {
                            continue;
                        }

                        record.assembly = "(editor log)";
                        errors.Add(record);
                    }
                }
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                // Without the log the gate keeps its general message; the errors are still in the Console.
            }

            return errors;
        }

        public static string Key(CompilerMessageRecord message)
        {
            return $"{message.file}|{message.line}|{message.column}|{Text(message.message)}";
        }

        /// <summary>An error finding for a compiler error, with a hint for the codes a migration typically causes.</summary>
        public static MigrationFinding ToFinding(string projectRoot, CompilerMessageRecord message, ICollection<string> rewrittenPaths, string code, string category)
        {
            string path = ToProjectPath(projectRoot, message.file);
            Match match = CodePattern.Match(message.message ?? string.Empty);
            string compilerCode = match.Success ? match.Groups[1].Value : string.Empty;
            bool rewritten = rewrittenPaths != null && rewrittenPaths.Contains(path);
            string text = (compilerCode.Length > 0 ? compilerCode + ": " : string.Empty) + Text(message.message) +
                          (rewritten ? " (in a file the transfer rewrote)" : string.Empty) + Hint(compilerCode);
            return MigrationFinding.Error(code, category, text, path, message.line, message.column);
        }

        /// <summary>A warning finding for a compiler warning: the file, line and column, the CS code and the message.</summary>
        public static MigrationFinding ToWarningFinding(string projectRoot, CompilerMessageRecord message, string code, string category)
        {
            Match match = CodePattern.Match(message.message ?? string.Empty);
            string compilerCode = match.Success ? match.Groups[1].Value + ": " : string.Empty;
            return MigrationFinding.Warning(code, category, compilerCode + Text(message.message), ToProjectPath(projectRoot, message.file), message.line, message.column);
        }

        private static List<CompilerMessageRecord> OfType(string assemblyPath, CompilerMessage[] messages, CompilerMessageType type, string recordType)
        {
            List<CompilerMessageRecord> records = new List<CompilerMessageRecord>();
            if (messages == null)
            {
                return records;
            }

            string assembly = string.IsNullOrEmpty(assemblyPath) ? string.Empty : Path.GetFileName(assemblyPath);
            foreach (CompilerMessage message in messages)
            {
                if (message.type == type)
                {
                    records.Add(CompilerMessageRecord.Create(assembly, MigrationPaths.Normalize(message.file), message.line, message.column, recordType, message.message));
                }
            }

            return records;
        }

        private static string Text(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return string.Empty;
            }

            Match match = TextPattern.Match(message);
            return (match.Success ? match.Groups["text"].Value : message).Trim();
        }

        private static string ToProjectPath(string projectRoot, string file)
        {
            string normalized = MigrationPaths.Normalize(file);
            if (Path.IsPathRooted(normalized) && MigrationPaths.TryGetProjectPath(projectRoot, normalized, out string projectPath))
            {
                return projectPath;
            }

            return normalized;
        }

        private static string Hint(string compilerCode)
        {
            switch (compilerCode)
            {
                case "CS0246":
                case "CS0234":
                    return " Hint: a type or namespace Quetz does not have, such as an Odin-only name Analyze did not see, or a using the rewrite map does " +
                           "not cover.";
                case "CS1729":
                case "CS7036":
                case "CS1739":
                case "CS1503":
                    return " Hint: an attribute constructor or argument Quetz does not have.";
                case "CS0617":
                case "CS0655":
                    return " Hint: a named argument Quetz does not have, or types differently.";
                case "CS0104":
                    return " Hint: an ambiguous name; the file imports a Sirenix namespace and a Quetz namespace.";
                case "CS0115":
                case "CS0506":
                case "CS0507":
                    return " Hint: an override of an Odin member that Quetz does not have, or does not make virtual.";
                default:
                    return string.Empty;
            }
        }

        public static HashSet<string> PathsOf(IEnumerable<TransferredFileRecord> files)
        {
            HashSet<string> paths = new HashSet<string>(MigrationPaths.PathComparer);
            foreach (TransferredFileRecord file in files)
            {
                paths.Add(file.path);
            }

            return paths;
        }
    }
}