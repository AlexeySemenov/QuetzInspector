using System;
using System.Collections.Generic;
using System.Text;

namespace PD.QuetzInspector.Migration.Traces
{
    /// <summary>One line of a byte buffer: Start to ContentEnd is the text, ContentEnd to End the terminator (LF or CRLF), empty on the last line.</summary>
    internal readonly struct LineSpan
    {
        public readonly int Start;
        public readonly int ContentEnd;
        public readonly int End;

        public LineSpan(int start, int contentEnd, int end)
        {
            Start = start;
            ContentEnd = contentEnd;
            End = end;
        }

        public bool HasTerminator => End > ContentEnd;
    }

    /// <summary>
    /// The trace patterns over bytes and strings, and line helpers for byte-exact edits. "Sirenix" matches in any case; "Odin" only
    /// case-sensitively and not right after an upper-case ASCII letter, so a word start or a camel-case hump ("BaseOdinEditor") counts
    /// but "encoding", "MethodInfo" and "Exploding" never do; "ODIN_" only where no ASCII letter precedes it.
    /// </summary>
    internal static class TraceText
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, false);
        private static readonly byte[] SirenixLower = Encoding.ASCII.GetBytes("sirenix");
        private static readonly byte[] OdinBytes = Encoding.ASCII.GetBytes("Odin");
        private static readonly byte[] OdinDefineBytes = Encoding.ASCII.GetBytes("ODIN_");

        public const int SirenixLength = 7;
        public const int OdinLength = 4;
        public const int OdinDefineLength = 5;

        public static bool IsAsciiLetter(int c)
        {
            return (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');
        }

        public static bool IsAsciiUpper(int c)
        {
            return c >= 'A' && c <= 'Z';
        }

        public static bool IsHex(byte b)
        {
            return (b >= '0' && b <= '9') || (b >= 'a' && b <= 'f') || (b >= 'A' && b <= 'F');
        }

        /// <summary>"sirenix" in any case at i, within [i, end).</summary>
        public static bool MatchesSirenix(byte[] bytes, int i, int end)
        {
            if (i + SirenixLength > end)
            {
                return false;
            }

            for (int k = 0; k < SirenixLength; k++)
            {
                int c = bytes[i + k];
                if (c >= 'A' && c <= 'Z')
                {
                    c += 32;
                }

                if (c != SirenixLower[k])
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>"Odin" at i, not right after an upper-case ASCII letter at or after start.</summary>
        public static bool MatchesOdin(byte[] bytes, int i, int start, int end)
        {
            return Matches(bytes, i, end, OdinBytes) && (i <= start || !IsAsciiUpper(bytes[i - 1]));
        }

        /// <summary>"ODIN_" at i, not right after an ASCII letter at or after start.</summary>
        public static bool MatchesOdinDefine(byte[] bytes, int i, int start, int end)
        {
            return Matches(bytes, i, end, OdinDefineBytes) && (i <= start || !IsAsciiLetter(bytes[i - 1]));
        }

        public static bool HasSirenix(string text)
        {
            return !string.IsNullOrEmpty(text) && text.IndexOf("sirenix", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool HasOdin(string text)
        {
            return IndexOfOdin(text, 0) >= 0;
        }

        public static bool HasOdinDefine(string text)
        {
            return IndexOfOdinDefine(text, 0) >= 0;
        }

        /// <summary>Any of the three word patterns.</summary>
        public static bool HasTrace(string text)
        {
            return HasSirenix(text) || HasOdin(text) || HasOdinDefine(text);
        }

        public static int IndexOfOdin(string text, int from)
        {
            if (string.IsNullOrEmpty(text))
            {
                return -1;
            }

            for (int i = text.IndexOf("Odin", from, StringComparison.Ordinal); i >= 0; i = text.IndexOf("Odin", i + 1, StringComparison.Ordinal))
            {
                if (i == 0 || !IsAsciiUpper(text[i - 1]))
                {
                    return i;
                }
            }

            return -1;
        }

        public static int IndexOfOdinDefine(string text, int from)
        {
            if (string.IsNullOrEmpty(text))
            {
                return -1;
            }

            for (int i = text.IndexOf("ODIN_", from, StringComparison.Ordinal); i >= 0; i = text.IndexOf("ODIN_", i + 1, StringComparison.Ordinal))
            {
                if (i == 0 || !IsAsciiLetter(text[i - 1]))
                {
                    return i;
                }
            }

            return -1;
        }

        public static bool HasUtf8Bom(byte[] bytes)
        {
            return bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        }

        /// <summary>The lines of a buffer; the BOM belongs to no line, so removing the first line keeps it. LF and CRLF end a line.</summary>
        public static List<LineSpan> SplitLines(byte[] bytes)
        {
            List<LineSpan> lines = new List<LineSpan>();
            int start = HasUtf8Bom(bytes) ? 3 : 0;
            int position = start;
            while (position < bytes.Length)
            {
                if (bytes[position] == (byte)'\n')
                {
                    int contentEnd = position > start && bytes[position - 1] == (byte)'\r' ? position - 1 : position;
                    lines.Add(new LineSpan(start, contentEnd, position + 1));
                    start = position + 1;
                }

                position++;
            }

            if (start < bytes.Length)
            {
                lines.Add(new LineSpan(start, bytes.Length, bytes.Length));
            }

            return lines;
        }

        /// <summary>The 1-based line of an offset.</summary>
        public static int LineOf(List<LineSpan> lines, int offset)
        {
            int low = 0;
            int high = lines.Count - 1;
            while (low < high)
            {
                int middle = (low + high + 1) >> 1;
                if (lines[middle].Start <= offset)
                {
                    low = middle;
                }
                else
                {
                    high = middle - 1;
                }
            }

            return low + 1;
        }

        public static string Decode(byte[] bytes, int start, int end)
        {
            return end > start ? Utf8.GetString(bytes, start, end - start) : string.Empty;
        }

        public static byte[] Encode(string text)
        {
            return Utf8.GetBytes(text ?? string.Empty);
        }

        /// <summary>The text of a line, trimmed and cut to a readable length.</summary>
        public static string Snippet(byte[] bytes, LineSpan line)
        {
            return Shorten(Decode(bytes, line.Start, line.ContentEnd).Trim());
        }

        public static string Shorten(string text)
        {
            const int Limit = 200;
            if (text == null)
            {
                return string.Empty;
            }

            return text.Length <= Limit ? text : text.Substring(0, Limit) + "...";
        }

        /// <summary>The offset of the first byte of the line that holds the offset.</summary>
        public static int LineStartOf(byte[] bytes, int offset)
        {
            int i = Math.Min(offset, bytes.Length);
            while (i > 0 && bytes[i - 1] != (byte)'\n')
            {
                i--;
            }

            return i == 0 && HasUtf8Bom(bytes) ? 3 : i;
        }

        /// <summary>The offset of the terminator (or the end) of the line that holds the offset.</summary>
        public static int LineContentEndOf(byte[] bytes, int offset)
        {
            int i = offset;
            while (i < bytes.Length && bytes[i] != (byte)'\n')
            {
                i++;
            }

            return i > offset && bytes[i - 1] == (byte)'\r' ? i - 1 : i;
        }

        /// <summary>1-based column, in characters, of an offset within its line.</summary>
        public static int ColumnOf(byte[] bytes, int lineStart, int offset)
        {
            int column = 1;
            for (int i = lineStart; i < offset; i++)
            {
                if ((bytes[i] & 0xC0) != 0x80)
                {
                    column++;
                }
            }

            return column;
        }

        private static bool Matches(byte[] bytes, int i, int end, byte[] needle)
        {
            if (i + needle.Length > end)
            {
                return false;
            }

            for (int k = 0; k < needle.Length; k++)
            {
                if (bytes[i + k] != needle[k])
                {
                    return false;
                }
            }

            return true;
        }
    }
}