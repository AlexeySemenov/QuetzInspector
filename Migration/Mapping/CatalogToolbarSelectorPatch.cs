using System.Collections.Generic;
using System.Text;
using PD.QuetzInspector.Migration.CSharp;

namespace PD.QuetzInspector.Migration.Mapping
{
    /// <summary>A place where the patch anchor matched: its first and last 1-based lines.</summary>
    internal readonly struct PatchMatch
    {
        public PatchMatch(int firstLine, int lastLine)
        {
            FirstLine = firstLine;
            LastLine = lastLine;
        }

        public int FirstLine { get; }

        public int LastLine { get; }
    }

    /// <summary>
    /// Replaces the selector popup of a catalog base class's "create config" toolbar button with Quetz's dropdown. The anchor is
    /// compared line by line on trimmed content, so indentation and line terminators may differ.
    /// </summary>
    internal static class CatalogToolbarSelectorPatch
    {
        public const string Name = "CatalogToolbarSelectorPatch";

        /// <summary>The identifier whose presence in a file requires exactly one anchor.</summary>
        public const string TriggerIdentifier = "GenericSelector";

        public const string Replacement =
            "QuetzEditorGUI.ShowDropdown<Type>(GUILayoutUtility.GetLastRect(), \"Create Config\", configTypes, GetConfigTypeDisplayName, AddEmbeddedConfig);";

        private static readonly string[] AnchorLines =
        {
            "GenericSelector<Type> selector = new GenericSelector<Type>(",
            "\"Create Config\",",
            "configTypes,",
            "false,",
            "GetConfigTypeDisplayName);",
            "",
            "selector.SelectionTree.Config.DrawSearchToolbar = true;",
            "selector.SelectionConfirmed += selection =>",
            "{",
            "Type selectedType = selection.FirstOrDefault();",
            "if (selectedType != null)",
            "{",
            "AddEmbeddedConfig(selectedType);",
            "}",
            "};",
            "selector.EnableSingleClickToSelect();",
            "selector.ShowInPopup();"
        };

        private static readonly byte[][] AnchorBytes = EncodeAnchor();

        public static IReadOnlyList<string> Anchor => AnchorLines;

        /// <summary>Every place the whole anchor matches; overlapping matches are impossible because the first line is unique in it.</summary>
        public static List<PatchMatch> FindMatches(CSharpSource source)
        {
            List<PatchMatch> matches = new List<PatchMatch>();
            int lastStart = source.LineCount - AnchorBytes.Length + 1;
            for (int line = 1; line <= lastStart; line++)
            {
                bool matched = true;
                for (int k = 0; k < AnchorBytes.Length; k++)
                {
                    if (!TrimmedLineEquals(source, line + k, AnchorBytes[k]))
                    {
                        matched = false;
                        break;
                    }
                }

                if (matched)
                {
                    matches.Add(new PatchMatch(line, line + AnchorBytes.Length - 1));
                }
            }

            return matches;
        }

        /// <summary>The leading whitespace of a line, as bytes.</summary>
        public static byte[] IndentationOf(CSharpSource source, int line)
        {
            int start = source.LineStart(line);
            int end = SkipWhitespace(source, start, source.LineContentEnd(line));
            byte[] indentation = new byte[end - start];
            System.Array.Copy(source.Bytes, start, indentation, 0, indentation.Length);
            return indentation;
        }

        private static bool TrimmedLineEquals(CSharpSource source, int line, byte[] expected)
        {
            int end = source.LineContentEnd(line);
            int start = SkipWhitespace(source, source.LineStart(line), end);
            while (end > start)
            {
                int whitespace = source.WhitespaceLengthBefore(end, start);
                if (whitespace == 0)
                {
                    break;
                }

                end -= whitespace;
            }

            if (end - start != expected.Length)
            {
                return false;
            }

            byte[] bytes = source.Bytes;
            for (int i = 0; i < expected.Length; i++)
            {
                if (bytes[start + i] != expected[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static int SkipWhitespace(CSharpSource source, int start, int end)
        {
            int i = start;
            while (i < end)
            {
                int whitespace = source.WhitespaceLength(i);
                if (whitespace == 0)
                {
                    break;
                }

                i += whitespace;
            }

            return i;
        }

        private static byte[][] EncodeAnchor()
        {
            byte[][] encoded = new byte[AnchorLines.Length][];
            for (int i = 0; i < AnchorLines.Length; i++)
            {
                encoded[i] = Encoding.ASCII.GetBytes(AnchorLines[i]);
            }

            return encoded;
        }
    }
}