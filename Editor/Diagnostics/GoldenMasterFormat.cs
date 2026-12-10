using System;
using System.Collections;
using System.Globalization;
using System.Text;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>The normalizations both dumpers apply, so Odin and Quetz records compare field by field.</summary>
    internal static class GoldenMasterFormat
    {
        private const int MaxValueLength = 64;
        private const float RectPrecision = 100f;
        private const string UnityArrayToken = ".Array.data[";

        /// <summary>
        /// Odin path to the shared form: group segments (#Name) are dropped, element segments ($3) become [3], and a method
        /// segment ends with ().
        /// </summary>
        public static string NormalizeOdinPath(string path, bool isMethod)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }

            StringBuilder builder = new StringBuilder(path.Length);
            string[] segments = path.Split('.');
            for (int i = 0; i < segments.Length; i++)
            {
                string segment = segments[i];
                if (segment.Length == 0 || segment[0] == '#')
                {
                    continue;
                }

                if (segment[0] == '$' && IsDigits(segment, 1))
                {
                    builder.Append('[').Append(segment, 1, segment.Length - 1).Append(']');
                    continue;
                }

                if (builder.Length > 0)
                {
                    builder.Append('.');
                }

                builder.Append(segment);
            }

            if (isMethod && !EndsWith(builder, "()"))
            {
                builder.Append("()");
            }

            return builder.ToString();
        }

        /// <summary>Unity property path to the shared form: a.Array.data[3].b becomes a[3].b.</summary>
        public static string NormalizeUnityPath(string path)
        {
            return string.IsNullOrEmpty(path) ? string.Empty : path.Replace(UnityArrayToken, "[");
        }

        /// <summary>The group's own node path: its parent's member path plus #GroupId.</summary>
        public static string GroupPath(string parentPath, string groupId)
        {
            return string.IsNullOrEmpty(parentPath) ? "#" + groupId : parentPath + ".#" + groupId;
        }

        public static float Round(float value)
        {
            return Mathf.Round(value * RectPrecision) / RectPrecision;
        }

        /// <summary>A short, culture-independent description of a value; informational only, never compared.</summary>
        public static string FormatValue(object value)
        {
            switch (value)
            {
                case null:
                    return "null";
                case Object unityObject:
                    return unityObject == null ? "None" : $"{unityObject.name} ({unityObject.GetType().Name})";
                case string text:
                    return Truncate(text);
                case IFormattable formattable:
                    return Truncate(formattable.ToString(null, CultureInfo.InvariantCulture));
                case ICollection collection:
                    return $"Count={collection.Count.ToString(CultureInfo.InvariantCulture)}";
                case bool flag:
                    return flag ? "true" : "false";
                default:
                    return Truncate(Utilities.TypeNames.Format(value.GetType()));
            }
        }

        private static string Truncate(string text)
        {
            return text.Length <= MaxValueLength ? text : text.Substring(0, MaxValueLength) + "\u2026";
        }

        private static bool IsDigits(string text, int start)
        {
            if (start >= text.Length)
            {
                return false;
            }

            for (int i = start; i < text.Length; i++)
            {
                if (!char.IsDigit(text[i]))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool EndsWith(StringBuilder builder, string suffix)
        {
            if (builder.Length < suffix.Length)
            {
                return false;
            }

            for (int i = 0; i < suffix.Length; i++)
            {
                if (builder[builder.Length - suffix.Length + i] != suffix[i])
                {
                    return false;
                }
            }

            return true;
        }
    }
}