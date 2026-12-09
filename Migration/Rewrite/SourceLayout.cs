using System;
using System.Security.Cryptography;
using System.Text;
using PD.QuetzInspector.Migration.CSharp;

namespace PD.QuetzInspector.Migration.Rewrite
{
    /// <summary>How many line terminators of each kind a byte range holds.</summary>
    [Serializable]
    internal struct TerminatorCounts
    {
        public int lf;
        public int crLf;
        public int cr;

        public TerminatorCounts(int lf, int crLf, int cr)
        {
            this.lf = lf;
            this.crLf = crLf;
            this.cr = cr;
        }

        public int Total => lf + crLf + cr;

        public static TerminatorCounts operator +(TerminatorCounts a, TerminatorCounts b)
        {
            return new TerminatorCounts(a.lf + b.lf, a.crLf + b.crLf, a.cr + b.cr);
        }

        public static TerminatorCounts operator -(TerminatorCounts a, TerminatorCounts b)
        {
            return new TerminatorCounts(a.lf - b.lf, a.crLf - b.crLf, a.cr - b.cr);
        }

        public bool SameAs(TerminatorCounts other)
        {
            return lf == other.lf && crLf == other.crLf && cr == other.cr;
        }

        /// <summary>"LF" / "CRLF" / "CR" / "mixed" / "none".</summary>
        public string Describe()
        {
            int kinds = (lf > 0 ? 1 : 0) + (crLf > 0 ? 1 : 0) + (cr > 0 ? 1 : 0);
            if (kinds == 0)
            {
                return "none";
            }

            if (kinds > 1)
            {
                return $"mixed (LF {lf}, CRLF {crLf}, CR {cr})";
            }

            return lf > 0 ? "LF" : crLf > 0 ? "CRLF" : "CR";
        }

        public override string ToString()
        {
            return $"LF {lf}, CRLF {crLf}, CR {cr}";
        }
    }

    /// <summary>Byte facts of a file that a rewrite must keep: BOM, terminators and the final newline; and content hashes.</summary>
    internal static class SourceLayout
    {
        public static bool HasUtf8Bom(byte[] bytes)
        {
            return bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        }

        /// <summary>True when the last line ends with a terminator; U+0085, U+2028 and U+2029 count in a file read as UTF-8.</summary>
        public static bool EndsWithLineTerminator(byte[] bytes)
        {
            bool bom = HasUtf8Bom(bytes);
            bool unicode = bom || CSharpCharacters.IsWellFormedUtf8(bytes, 0);
            return CSharpCharacters.TerminatorBefore(bytes, bytes.Length, bom ? 3 : 0, unicode) != LineTerminator.None;
        }

        public static TerminatorCounts CountTerminators(byte[] bytes)
        {
            return CountTerminators(bytes, 0, bytes.Length);
        }

        /// <summary>Terminators wholly inside [start, end); a CR at end - 1 followed by an LF outside counts as a lone CR.</summary>
        public static TerminatorCounts CountTerminators(byte[] bytes, int start, int end)
        {
            int lf = 0;
            int crLf = 0;
            int cr = 0;
            for (int i = start; i < end; i++)
            {
                byte b = bytes[i];
                if (b == (byte)'\r')
                {
                    if (i + 1 < end && bytes[i + 1] == (byte)'\n')
                    {
                        crLf++;
                        i++;
                    }
                    else
                    {
                        cr++;
                    }
                }
                else if (b == (byte)'\n')
                {
                    lf++;
                }
            }

            return new TerminatorCounts(lf, crLf, cr);
        }

        /// <summary>True when the offset falls between the CR and the LF of a CRLF.</summary>
        public static bool SplitsCrLf(byte[] bytes, int offset)
        {
            return offset > 0 && offset < bytes.Length && bytes[offset - 1] == (byte)'\r' && bytes[offset] == (byte)'\n';
        }

        /// <summary>Lower-case hexadecimal SHA-256 of the bytes.</summary>
        public static string Sha256(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create())
            {
                return ToHex(sha.ComputeHash(bytes));
            }
        }

        public static string Sha256(string text)
        {
            return Sha256(Encoding.UTF8.GetBytes(text));
        }

        private static string ToHex(byte[] hash)
        {
            StringBuilder hex = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash)
            {
                hex.Append(b.ToString("x2"));
            }

            return hex.ToString();
        }
    }
}