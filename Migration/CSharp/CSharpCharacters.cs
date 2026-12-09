namespace PD.QuetzInspector.Migration.CSharp
{
    /// <summary>
    /// C# whitespace and line terminators as bytes. Besides space, tab, vertical tab, form feed and U+001A, C# reads every Unicode
    /// space separator, U+00A0 and U+FEFF as whitespace, and U+0085, U+2028 and U+2029 as line terminators. Those non-ASCII
    /// characters count only in a file the compiler decodes as UTF-8 (pass unicode = true); it reads any other file in the system
    /// code page, where their UTF-8 bytes mean something else.
    /// </summary>
    internal static class CSharpCharacters
    {
        /// <summary>True when the bytes from the offset on are well-formed UTF-8, as a strict decoder accepts them.</summary>
        public static bool IsWellFormedUtf8(byte[] bytes, int start)
        {
            int i = start;
            while (i < bytes.Length)
            {
                byte b = bytes[i];
                if (b < 0x80)
                {
                    i++;
                    continue;
                }

                int count;
                byte low = 0x80;
                byte high = 0xBF;
                if (b >= 0xC2 && b <= 0xDF)
                {
                    count = 1;
                }
                else if (b >= 0xE0 && b <= 0xEF)
                {
                    count = 2;
                    low = b == 0xE0 ? (byte)0xA0 : (byte)0x80;
                    high = b == 0xED ? (byte)0x9F : (byte)0xBF;
                }
                else if (b >= 0xF0 && b <= 0xF4)
                {
                    count = 3;
                    low = b == 0xF0 ? (byte)0x90 : (byte)0x80;
                    high = b == 0xF4 ? (byte)0x8F : (byte)0xBF;
                }
                else
                {
                    return false;
                }

                if (i + count >= bytes.Length)
                {
                    return false;
                }

                if (bytes[i + 1] < low || bytes[i + 1] > high)
                {
                    return false;
                }

                for (int k = 2; k <= count; k++)
                {
                    if (bytes[i + k] < 0x80 || bytes[i + k] > 0xBF)
                    {
                        return false;
                    }
                }

                i += count + 1;
            }

            return true;
        }

        /// <summary>The byte length of the whitespace character at the offset, or 0.</summary>
        public static int WhitespaceLength(byte[] bytes, int offset, bool unicode)
        {
            byte b = bytes[offset];
            if (b < 0x80)
            {
                return b == (byte)' ' || b == (byte)'\t' || b == 0x0B || b == 0x0C || b == 0x1A ? 1 : 0;
            }

            if (!unicode)
            {
                return 0;
            }

            byte second = At(bytes, offset + 1);
            byte third = At(bytes, offset + 2);
            switch (b)
            {
                case 0xC2:
                    // U+00A0
                    return second == 0xA0 ? 2 : 0;
                case 0xE1:
                    // U+1680
                    return second == 0x9A && third == 0x80 ? 3 : 0;
                case 0xE2:
                    // U+2000 to U+200A, U+202F, U+205F
                    return (second == 0x80 && ((third >= 0x80 && third <= 0x8A) || third == 0xAF)) || (second == 0x81 && third == 0x9F) ? 3 : 0;
                case 0xE3:
                    // U+3000
                    return second == 0x80 && third == 0x80 ? 3 : 0;
                case 0xEF:
                    // U+FEFF
                    return second == 0xBB && third == 0xBF ? 3 : 0;
                default:
                    return 0;
            }
        }

        /// <summary>The byte length of the line terminator at the offset, or 0; a CRLF is one terminator of two bytes.</summary>
        public static int LineTerminatorLength(byte[] bytes, int offset, bool unicode)
        {
            byte b = bytes[offset];
            if (b == (byte)'\n')
            {
                return 1;
            }

            if (b == (byte)'\r')
            {
                return At(bytes, offset + 1) == (byte)'\n' ? 2 : 1;
            }

            if (!unicode)
            {
                return 0;
            }

            if (b == 0xC2)
            {
                // U+0085
                return At(bytes, offset + 1) == 0x85 ? 2 : 0;
            }

            if (b == 0xE2)
            {
                // U+2028, U+2029
                byte third = At(bytes, offset + 2);
                return At(bytes, offset + 1) == 0x80 && (third == 0xA8 || third == 0xA9) ? 3 : 0;
            }

            return 0;
        }

        /// <summary>The byte length of the whitespace character that ends at the offset and starts at or after floor, or 0.</summary>
        public static int WhitespaceLengthBefore(byte[] bytes, int offset, int floor, bool unicode)
        {
            for (int size = 1; size <= 3; size++)
            {
                if (offset - size >= floor && WhitespaceLength(bytes, offset - size, unicode) == size)
                {
                    return size;
                }
            }

            return 0;
        }

        /// <summary>The line terminator that ends at the offset and starts at or after floor; None when there is none.</summary>
        public static LineTerminator TerminatorBefore(byte[] bytes, int offset, int floor, bool unicode)
        {
            if (offset <= floor)
            {
                return LineTerminator.None;
            }

            byte last = bytes[offset - 1];
            if (last == (byte)'\n')
            {
                return offset - 2 >= floor && bytes[offset - 2] == (byte)'\r' ? LineTerminator.CrLf : LineTerminator.Lf;
            }

            if (last == (byte)'\r')
            {
                return LineTerminator.Cr;
            }

            if (!unicode)
            {
                return LineTerminator.None;
            }

            if (offset - 2 >= floor && bytes[offset - 2] == 0xC2 && last == 0x85)
            {
                return LineTerminator.NextLine;
            }

            if (offset - 3 >= floor && bytes[offset - 3] == 0xE2 && bytes[offset - 2] == 0x80)
            {
                if (last == 0xA8)
                {
                    return LineTerminator.LineSeparator;
                }

                if (last == 0xA9)
                {
                    return LineTerminator.ParagraphSeparator;
                }
            }

            return LineTerminator.None;
        }

        public static int LengthOf(LineTerminator terminator)
        {
            switch (terminator)
            {
                case LineTerminator.Lf:
                case LineTerminator.Cr:
                    return 1;
                case LineTerminator.CrLf:
                case LineTerminator.NextLine:
                    return 2;
                case LineTerminator.LineSeparator:
                case LineTerminator.ParagraphSeparator:
                    return 3;
                default:
                    return 0;
            }
        }

        /// <summary>The bytes of U+FEFF: whitespace between tokens, a formatting character inside a name.</summary>
        public static bool IsByteOrderMark(byte[] bytes, int offset)
        {
            return bytes[offset] == 0xEF && At(bytes, offset + 1) == 0xBB && At(bytes, offset + 2) == 0xBF;
        }

        private static byte At(byte[] bytes, int offset)
        {
            return offset < bytes.Length ? bytes[offset] : (byte)0;
        }
    }
}