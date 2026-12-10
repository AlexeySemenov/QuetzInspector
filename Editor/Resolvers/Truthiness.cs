using System;

namespace PD.QuetzInspector.Editor.Resolvers
{
    /// <summary>When a condition member's value counts as true (Decisions.md Q04).</summary>
    internal static class Truthiness
    {
        public static bool IsTrue(object value, bool hasCompareValue, object compareValue)
        {
            if (value is bool flag)
            {
                // A bool ignores the compare value (Q04).
                return flag;
            }

            if (hasCompareValue)
            {
                return ValuesEqual(value, compareValue);
            }

            switch (value)
            {
                case null:
                    return false;
                case string text:
                    return text.Length > 0;
                case UnityEngine.Object unityObject:
                    return unityObject != null;
                default:
                    // An enum is always true, and so is any other non-null value.
                    return true;
            }
        }

        /// <summary>Equals; an enum against an integral compares as Int64.</summary>
        public static bool ValuesEqual(object value, object compareValue)
        {
            if (value == null || compareValue == null)
            {
                return value == null && compareValue == null;
            }

            if (value is UnityEngine.Object unityObject && compareValue is UnityEngine.Object other)
            {
                return unityObject == other;
            }

            if (value.GetType() == compareValue.GetType())
            {
                return value.Equals(compareValue);
            }

            if ((value is Enum || IsIntegral(value)) && (compareValue is Enum || IsIntegral(compareValue)))
            {
                return ToInt64(value) == ToInt64(compareValue);
            }

            return value.Equals(compareValue);
        }

        private static bool IsIntegral(object value)
        {
            return value is sbyte || value is byte || value is short || value is ushort || value is int || value is uint || value is long || value is ulong;
        }

        private static long ToInt64(object value)
        {
            if (value is ulong unsigned)
            {
                return unchecked((long)unsigned);
            }

            if (value is Enum)
            {
                Type underlying = Enum.GetUnderlyingType(value.GetType());
                return underlying == typeof(ulong) ? unchecked((long)Convert.ToUInt64(value, System.Globalization.CultureInfo.InvariantCulture))
                    : Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
            }

            return Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}