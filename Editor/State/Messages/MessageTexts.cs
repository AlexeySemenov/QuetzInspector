using System;
using System.Globalization;
using System.Text;

namespace PD.QuetzInspector.Editor.State.Messages
{
    /// <summary>
    /// The one home of the validators' message texts (Decisions.md Q02, Q03, Q05) and of how numbers print in them: a bound prints as its
    /// double value with 15 significant digits (float.Epsilon reads 1.40129846432482E-45, 0.01f reads 0.00999999977648258), a value as its
    /// declared type prints itself (0.3f reads 0.3), both in the current culture, as Odin prints them.
    /// </summary>
    internal static class MessageTexts
    {
        public const string NotInRange = "Number is not in range.";
        public const string AtLeast = "\u2265";
        public const string AtMost = "\u2264";

        private static readonly string[] componentNames = { "x", "y", "z", "w" };
        private static readonly StringBuilder builder = new StringBuilder();

        public static string Required(string niceName)
        {
            return niceName + " is required";
        }

        /// <summary>ValidateInput's text when the validator gave none and the attribute has no default message (no period, as Odin's).</summary>
        public static string Invalid(string niceName)
        {
            return "Value is invalid for '" + niceName + "'";
        }

        public static string NotAnAsset(UnityEngine.Object value)
        {
            return value.GetType().Name + " " + value.name + " is not an asset.";
        }

        public static string Scalar(bool minimum, double bound, double value, Type valueType)
        {
            return "Value must be " + (minimum ? AtLeast : AtMost) + " " + Bound(bound) + ", but is " + Value(value, valueType) + ".";
        }

        /// <summary>One line per failing component in x y z w order, joined by a line break; <paramref name="failing"/> holds -1, 0 or 1 per component (min, none, max).</summary>
        public static string Vector(int[] failing, int count, double[] values, double minimum, double maximum, bool wholeNumbers)
        {
            builder.Length = 0;
            for (int i = 0; i < count; i++)
            {
                if (failing[i] == 0)
                {
                    continue;
                }

                if (builder.Length > 0)
                {
                    builder.Append('\n');
                }

                bool below = failing[i] < 0;
                builder.Append(componentNames[i]).Append(" must be ").Append(below ? AtLeast : AtMost).Append(' ').Append(Bound(below ? minimum : maximum))
                    .Append(", but is ").Append(wholeNumbers ? ((long)values[i]).ToString(CultureInfo.CurrentCulture) : ((float)values[i]).ToString(CultureInfo.CurrentCulture))
                    .Append('.');
            }

            return builder.ToString();
        }

        public static string Bound(double bound)
        {
            return bound.ToString("G15", CultureInfo.CurrentCulture);
        }

        /// <summary>A value as its declared numeric type prints it; any other type as a double.</summary>
        public static string Value(double value, Type valueType)
        {
            if (valueType == typeof(float))
            {
                return ((float)value).ToString(CultureInfo.CurrentCulture);
            }

            if (valueType == typeof(double))
            {
                return value.ToString(CultureInfo.CurrentCulture);
            }

            if (valueType == typeof(ulong))
            {
                return ((ulong)value).ToString(CultureInfo.CurrentCulture);
            }

            if (IsWhole(valueType))
            {
                return ((long)value).ToString(CultureInfo.CurrentCulture);
            }

            return value.ToString(CultureInfo.CurrentCulture);
        }

        public static bool IsWhole(Type type)
        {
            return type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte) || type == typeof(sbyte) || type == typeof(ushort) ||
                type == typeof(uint) || type == typeof(ulong);
        }
    }
}