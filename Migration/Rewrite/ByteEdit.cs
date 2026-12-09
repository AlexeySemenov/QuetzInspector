using System.Collections.Generic;
using System.IO;

namespace PD.QuetzInspector.Migration.Rewrite
{
    /// <summary>The rule names edits carry, so reports can count edits per rule.</summary>
    internal static class RewriteRules
    {
        public const string Using = "using";
        public const string UsingDuplicate = "using-duplicate";
        public const string QualifiedName = "qualified-name";
        public const string EditorType = "editor-type";
        public const string RemovedAttribute = "removed-attribute";
        public const string Patch = Mapping.CatalogToolbarSelectorPatch.Name;

        public static readonly string[] All = { Using, UsingDuplicate, QualifiedName, EditorType, RemovedAttribute, Patch };
    }

    /// <summary>Replaces Length bytes at Start of the original file with Replacement; Before and After are for reports.</summary>
    internal sealed class ByteEdit
    {
        public ByteEdit(int start, int length, byte[] replacement, string rule, int line, string before, string after)
        {
            Start = start;
            Length = length;
            Replacement = replacement;
            Rule = rule;
            Line = line;
            Before = before;
            After = after;
        }

        public int Start { get; }

        public int Length { get; }

        public int End => Start + Length;

        public byte[] Replacement { get; }

        public string Rule { get; }

        /// <summary>1-based line of Start in the original file.</summary>
        public int Line { get; }

        public string Before { get; }

        public string After { get; }
    }

    /// <summary>Orders, checks and applies the edits of one file.</summary>
    internal static class ByteEditSet
    {
        /// <summary>Sorts by start. False, with the first pair that overlaps, when two edits overlap; touching edits are fine.</summary>
        public static bool TrySort(List<ByteEdit> edits, out ByteEdit first, out ByteEdit second)
        {
            edits.Sort(CompareEdits);
            for (int i = 1; i < edits.Count; i++)
            {
                ByteEdit previous = edits[i - 1];
                ByteEdit current = edits[i];
                bool overlaps = current.Start < previous.End || (current.Start == previous.Start && previous.Length == 0 && current.Length == 0);
                if (overlaps)
                {
                    first = previous;
                    second = current;
                    return false;
                }
            }

            first = null;
            second = null;
            return true;
        }

        /// <summary>One pass over sorted, non-overlapping edits.</summary>
        public static byte[] Apply(byte[] original, IReadOnlyList<ByteEdit> sorted)
        {
            int extra = 0;
            foreach (ByteEdit edit in sorted)
            {
                extra += edit.Replacement.Length;
            }

            MemoryStream result = new MemoryStream(original.Length + extra);
            int position = 0;
            foreach (ByteEdit edit in sorted)
            {
                result.Write(original, position, edit.Start - position);
                result.Write(edit.Replacement, 0, edit.Replacement.Length);
                position = edit.End;
            }

            result.Write(original, position, original.Length - position);
            return result.ToArray();
        }

        private static int CompareEdits(ByteEdit a, ByteEdit b)
        {
            int byStart = a.Start.CompareTo(b.Start);
            return byStart != 0 ? byStart : a.Length.CompareTo(b.Length);
        }
    }
}