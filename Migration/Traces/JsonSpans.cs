using System.Collections.Generic;
using System.Text;

namespace PD.QuetzInspector.Migration.Traces
{
    /// <summary>A value of a JSON array, or a member of a JSON object (key through value), as a byte range of the document.</summary>
    internal readonly struct JsonElement
    {
        public readonly int Start;
        public readonly int End;
        public readonly int ValueStart;
        public readonly int ValueEnd;

        /// <summary>The member's key, or null for an array value.</summary>
        public readonly string Key;

        public JsonElement(int start, int end, int valueStart, int valueEnd, string key)
        {
            Start = start;
            End = end;
            ValueStart = valueStart;
            ValueEnd = valueEnd;
            Key = key;
        }
    }

    /// <summary>A byte range to delete, with the text it held for reports.</summary>
    internal readonly struct JsonRemoval
    {
        public readonly int Start;
        public readonly int End;

        public JsonRemoval(int start, int end)
        {
            Start = start;
            End = end;
        }
    }

    /// <summary>
    /// Just enough JSON over bytes for byte-exact edits of asmdef, manifest and lock files: member lookup, element spans, and the
    /// ranges that remove elements while keeping the rest of the layout. Every structural character is ASCII, so UTF-8 content is
    /// skipped safely. A malformed document yields nothing rather than a guess.
    /// </summary>
    internal static class JsonSpans
    {
        /// <summary>The offset of the first '{' of the document, or -1.</summary>
        public static int RootObject(byte[] bytes)
        {
            int i = SkipWhitespace(bytes, TraceText.HasUtf8Bom(bytes) ? 3 : 0);
            return i < bytes.Length && bytes[i] == (byte)'{' ? i : -1;
        }

        /// <summary>The members or values of the object or array opening at containerStart; null when it is malformed.</summary>
        public static List<JsonElement> Elements(byte[] bytes, int containerStart)
        {
            if (containerStart < 0 || containerStart >= bytes.Length)
            {
                return null;
            }

            bool isObject = bytes[containerStart] == (byte)'{';
            if (!isObject && bytes[containerStart] != (byte)'[')
            {
                return null;
            }

            byte close = isObject ? (byte)'}' : (byte)']';
            List<JsonElement> elements = new List<JsonElement>();
            int i = SkipWhitespace(bytes, containerStart + 1);
            if (i < bytes.Length && bytes[i] == close)
            {
                return elements;
            }

            while (i < bytes.Length)
            {
                int start = i;
                string key = null;
                if (isObject)
                {
                    int keyEnd = SkipString(bytes, i);
                    if (keyEnd < 0)
                    {
                        return null;
                    }

                    key = ReadString(bytes, i, keyEnd);
                    i = SkipWhitespace(bytes, keyEnd);
                    if (i >= bytes.Length || bytes[i] != (byte)':')
                    {
                        return null;
                    }

                    i = SkipWhitespace(bytes, i + 1);
                }

                int valueStart = i;
                int valueEnd = SkipValue(bytes, i);
                if (valueEnd < 0)
                {
                    return null;
                }

                elements.Add(new JsonElement(start, valueEnd, valueStart, valueEnd, key));
                i = SkipWhitespace(bytes, valueEnd);
                if (i >= bytes.Length)
                {
                    return null;
                }

                if (bytes[i] == close)
                {
                    return elements;
                }

                if (bytes[i] != (byte)',')
                {
                    return null;
                }

                i = SkipWhitespace(bytes, i + 1);
            }

            return null;
        }

        /// <summary>The member of an object with that key, or false.</summary>
        public static bool TryFindMember(byte[] bytes, int objectStart, string key, out JsonElement member)
        {
            List<JsonElement> members = Elements(bytes, objectStart);
            if (members != null)
            {
                foreach (JsonElement candidate in members)
                {
                    if (candidate.Key == key)
                    {
                        member = candidate;
                        return true;
                    }
                }
            }

            member = default;
            return false;
        }

        /// <summary>The offset of the closing bracket of the container opening at containerStart, or -1.</summary>
        public static int ContainerEnd(byte[] bytes, int containerStart)
        {
            int end = SkipValue(bytes, containerStart);
            return end > 0 ? end - 1 : -1;
        }

        /// <summary>
        /// Ranges that remove the marked elements of one container. A run of removed elements followed by a kept one is cut up to that
        /// element, whole lines when the elements stand on lines of their own; a trailing run is cut from the end of the last kept element,
        /// taking its comma; when nothing is kept the container becomes empty brackets.
        /// </summary>
        public static List<JsonRemoval> Removals(byte[] bytes, int containerStart, List<JsonElement> elements, bool[] remove)
        {
            List<JsonRemoval> removals = new List<JsonRemoval>();
            int count = elements.Count;
            bool anyKept = false;
            bool anyRemoved = false;
            for (int k = 0; k < count; k++)
            {
                anyKept |= !remove[k];
                anyRemoved |= remove[k];
            }

            if (!anyRemoved)
            {
                return removals;
            }

            if (!anyKept)
            {
                removals.Add(new JsonRemoval(containerStart + 1, ContainerEnd(bytes, containerStart)));
                return removals;
            }

            int i = 0;
            while (i < count)
            {
                if (!remove[i])
                {
                    i++;
                    continue;
                }

                int j = i;
                while (j + 1 < count && remove[j + 1])
                {
                    j++;
                }

                if (j + 1 < count)
                {
                    removals.Add(new JsonRemoval(LeadingLineStart(bytes, elements[i].Start), LeadingLineStart(bytes, elements[j + 1].Start)));
                }
                else
                {
                    removals.Add(new JsonRemoval(elements[i - 1].End, elements[j].End));
                }

                i = j + 1;
            }

            return removals;
        }

        /// <summary>The string value at valueStart, or null when the value is not a string.</summary>
        public static string StringValue(byte[] bytes, JsonElement element)
        {
            if (element.ValueStart >= bytes.Length || bytes[element.ValueStart] != (byte)'"')
            {
                return null;
            }

            return ReadString(bytes, element.ValueStart, element.ValueEnd);
        }

        /// <summary>The string value of a member of the object that is this element's value, or null.</summary>
        public static string MemberString(byte[] bytes, JsonElement element, string key)
        {
            if (element.ValueStart >= bytes.Length || bytes[element.ValueStart] != (byte)'{')
            {
                return null;
            }

            return TryFindMember(bytes, element.ValueStart, key, out JsonElement member) ? StringValue(bytes, member) : null;
        }

        // The start of the element's line when only spaces and tabs precede it there, else the element's own start.
        private static int LeadingLineStart(byte[] bytes, int start)
        {
            int i = start;
            while (i > 0 && (bytes[i - 1] == (byte)' ' || bytes[i - 1] == (byte)'\t'))
            {
                i--;
            }

            return i == 0 || bytes[i - 1] == (byte)'\n' ? i : start;
        }

        private static int SkipWhitespace(byte[] bytes, int i)
        {
            while (i < bytes.Length && (bytes[i] == (byte)' ' || bytes[i] == (byte)'\t' || bytes[i] == (byte)'\r' || bytes[i] == (byte)'\n'))
            {
                i++;
            }

            return i;
        }

        // The offset after the value at i, or -1.
        private static int SkipValue(byte[] bytes, int i)
        {
            if (i >= bytes.Length)
            {
                return -1;
            }

            byte b = bytes[i];
            if (b == (byte)'"')
            {
                return SkipString(bytes, i);
            }

            if (b == (byte)'{' || b == (byte)'[')
            {
                int depth = 0;
                for (int k = i; k < bytes.Length; k++)
                {
                    byte c = bytes[k];
                    if (c == (byte)'"')
                    {
                        int end = SkipString(bytes, k);
                        if (end < 0)
                        {
                            return -1;
                        }

                        k = end - 1;
                    }
                    else if (c == (byte)'{' || c == (byte)'[')
                    {
                        depth++;
                    }
                    else if ((c == (byte)'}' || c == (byte)']') && --depth == 0)
                    {
                        return k + 1;
                    }
                }

                return -1;
            }

            int j = i;
            while (j < bytes.Length && bytes[j] != (byte)',' && bytes[j] != (byte)'}' && bytes[j] != (byte)']' && bytes[j] != (byte)' ' &&
                   bytes[j] != (byte)'\t' && bytes[j] != (byte)'\r' && bytes[j] != (byte)'\n')
            {
                j++;
            }

            return j > i ? j : -1;
        }

        // The offset after the closing quote of the string opening at i, or -1.
        private static int SkipString(byte[] bytes, int i)
        {
            if (i >= bytes.Length || bytes[i] != (byte)'"')
            {
                return -1;
            }

            for (int k = i + 1; k < bytes.Length; k++)
            {
                if (bytes[k] == (byte)'\\')
                {
                    k++;
                }
                else if (bytes[k] == (byte)'"')
                {
                    return k + 1;
                }
            }

            return -1;
        }

        // The text between the quotes, with the simple escapes undone; enough to compare names.
        private static string ReadString(byte[] bytes, int start, int end)
        {
            string raw = TraceText.Decode(bytes, start + 1, end - 1);
            if (raw.IndexOf('\\') < 0)
            {
                return raw;
            }

            StringBuilder text = new StringBuilder(raw.Length);
            for (int k = 0; k < raw.Length; k++)
            {
                char c = raw[k];
                if (c == '\\' && k + 1 < raw.Length)
                {
                    char next = raw[++k];
                    text.Append(next == 'n' ? '\n' : next == 't' ? '\t' : next == 'r' ? '\r' : next);
                }
                else
                {
                    text.Append(c);
                }
            }

            return text.ToString();
        }
    }
}