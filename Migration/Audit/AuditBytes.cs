using System;
using System.Text;

namespace PD.QuetzInspector.Migration.Audit
{
    /// <summary>Byte-level helpers of the streaming scans: ASCII tokens, searches and number parsing without strings.</summary>
    internal static class AuditBytes
    {
        public static byte[] Ascii(string text)
        {
            return Encoding.ASCII.GetBytes(text);
        }

        public static bool StartsWith(byte[] bytes, int at, int end, byte[] token)
        {
            if (end - at < token.Length)
            {
                return false;
            }

            for (int i = 0; i < token.Length; i++)
            {
                if (bytes[at + i] != token[i])
                {
                    return false;
                }
            }

            return true;
        }

        public static bool EndsWith(byte[] bytes, int start, int end, byte[] token)
        {
            return end - start >= token.Length && StartsWith(bytes, end - token.Length, end, token);
        }

        public static int IndexOf(byte[] bytes, byte value, int start, int end)
        {
            return start >= end ? -1 : Array.IndexOf(bytes, value, start, end - start);
        }

        /// <summary>The first occurrence of the needle in [start, end), or -1.</summary>
        public static int IndexOf(byte[] bytes, int start, int end, byte[] needle)
        {
            byte first = needle[0];
            int last = end - needle.Length;
            int at = start;
            while (at <= last)
            {
                int found = Array.IndexOf(bytes, first, at, last - at + 1);
                if (found < 0)
                {
                    return -1;
                }

                if (StartsWith(bytes, found, end, needle))
                {
                    return found;
                }

                at = found + 1;
            }

            return -1;
        }

        public static int SkipSpaces(byte[] bytes, int at, int end)
        {
            while (at < end && bytes[at] == (byte)' ')
            {
                at++;
            }

            return at;
        }

        public static int TrimEnd(byte[] bytes, int start, int end)
        {
            while (end > start && (bytes[end - 1] == (byte)' ' || bytes[end - 1] == (byte)'\t'))
            {
                end--;
            }

            return end;
        }

        /// <summary>A signed decimal integer at <paramref name="at"/>; false when there is no digit or it overflows.</summary>
        public static bool TryParseLong(byte[] bytes, ref int at, int end, out long value)
        {
            value = 0L;
            int i = at;
            bool negative = false;
            if (i < end && bytes[i] == (byte)'-')
            {
                negative = true;
                i++;
            }

            int digitsStart = i;
            ulong magnitude = 0UL;
            while (i < end && bytes[i] >= (byte)'0' && bytes[i] <= (byte)'9')
            {
                magnitude = magnitude * 10UL + (ulong)(bytes[i] - '0');
                i++;
            }

            // Nineteen digits always fit in an unsigned 64-bit value; more cannot be a 64-bit fileID.
            if (i == digitsStart || i - digitsStart > 19)
            {
                return false;
            }

            if (negative)
            {
                if (magnitude > 9223372036854775808UL)
                {
                    return false;
                }

                value = magnitude == 9223372036854775808UL ? long.MinValue : -(long)magnitude;
            }
            else
            {
                if (magnitude > long.MaxValue)
                {
                    return false;
                }

                value = (long)magnitude;
            }

            at = i;
            return true;
        }

        public static bool TryParseInt(byte[] bytes, ref int at, int end, out int value)
        {
            value = 0;
            int i = at;
            if (!TryParseLong(bytes, ref i, end, out long parsed) || parsed < int.MinValue || parsed > int.MaxValue)
            {
                return false;
            }

            value = (int)parsed;
            at = i;
            return true;
        }

        public static string Hex(byte[] hash)
        {
            StringBuilder hex = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash)
            {
                hex.Append(HexDigit(b >> 4));
                hex.Append(HexDigit(b & 0xF));
            }

            return hex.ToString();
        }

        /// <summary>Whether the bytes start with "%YAML", after an optional UTF-8 byte order mark.</summary>
        public static bool IsYamlHeader(byte[] bytes, int length)
        {
            int at = length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            return length - at >= 5 && bytes[at] == (byte)'%' && bytes[at + 1] == (byte)'Y' && bytes[at + 2] == (byte)'A' && bytes[at + 3] == (byte)'M' &&
                   bytes[at + 4] == (byte)'L';
        }

        private static char HexDigit(int value)
        {
            return (char)(value < 10 ? '0' + value : 'a' + value - 10);
        }
    }
}