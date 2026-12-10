using System;
using System.Globalization;

namespace PD.QuetzInspector.Migration.Audit
{
    /// <summary>A Unity asset guid as two 64-bit halves of its 32 hex digits, so the scan compares and hashes guids without strings.</summary>
    internal readonly struct AssetGuid : IEquatable<AssetGuid>
    {
        public const int TextLength = 32;

        private const ulong BuiltinExtra = 0xe000000000000000UL;
        private const ulong BuiltinDefault = 0xf000000000000000UL;
        private const ulong BuiltinEditor = 0xd000000000000000UL;

        public AssetGuid(ulong high, ulong low)
        {
            High = high;
            Low = low;
        }

        public ulong High { get; }

        public ulong Low { get; }

        public bool IsZero => High == 0UL && Low == 0UL;

        /// <summary>The built-in resources: 0000000000000000e000..., f000... and d000....</summary>
        public bool IsBuiltin => High == 0UL && (Low == BuiltinExtra || Low == BuiltinDefault || Low == BuiltinEditor);

        public static bool TryParse(byte[] bytes, int offset, int end, out AssetGuid guid)
        {
            guid = default;
            if (offset < 0 || end - offset < TextLength)
            {
                return false;
            }

            if (!TryParseHalf(bytes, offset, out ulong high) || !TryParseHalf(bytes, offset + 16, out ulong low))
            {
                return false;
            }

            // A longer run of hex digits is not a guid.
            if (offset + TextLength < end && HexValue(bytes[offset + TextLength]) >= 0)
            {
                return false;
            }

            guid = new AssetGuid(high, low);
            return true;
        }

        public static bool TryParse(string text, out AssetGuid guid)
        {
            guid = default;
            if (text == null || text.Length != TextLength)
            {
                return false;
            }

            if (!ulong.TryParse(text.Substring(0, 16), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong high) ||
                !ulong.TryParse(text.Substring(16, 16), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong low))
            {
                return false;
            }

            guid = new AssetGuid(high, low);
            return true;
        }

        public bool Equals(AssetGuid other)
        {
            return High == other.High && Low == other.Low;
        }

        public override bool Equals(object obj)
        {
            return obj is AssetGuid other && Equals(other);
        }

        public override int GetHashCode()
        {
            ulong mixed = High ^ (Low * 0x9E3779B97F4A7C15UL);
            return (int)(mixed ^ (mixed >> 32));
        }

        /// <summary>The 32 lower-case hex digits Unity writes.</summary>
        public override string ToString()
        {
            return High.ToString("x16", CultureInfo.InvariantCulture) + Low.ToString("x16", CultureInfo.InvariantCulture);
        }

        private static bool TryParseHalf(byte[] bytes, int offset, out ulong value)
        {
            value = 0UL;
            for (int i = 0; i < 16; i++)
            {
                int digit = HexValue(bytes[offset + i]);
                if (digit < 0)
                {
                    return false;
                }

                value = (value << 4) | (uint)digit;
            }

            return true;
        }

        private static int HexValue(byte b)
        {
            if (b >= (byte)'0' && b <= (byte)'9')
            {
                return b - '0';
            }

            if (b >= (byte)'a' && b <= (byte)'f')
            {
                return b - 'a' + 10;
            }

            if (b >= (byte)'A' && b <= (byte)'F')
            {
                return b - 'A' + 10;
            }

            return -1;
        }
    }
}