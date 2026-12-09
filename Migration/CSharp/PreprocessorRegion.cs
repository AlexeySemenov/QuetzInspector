namespace PD.QuetzInspector.Migration.CSharp
{
    internal enum PreprocessorBranchKind : byte
    {
        If,
        Elif,
        Else
    }

    /// <summary>
    /// One branch of an '#if' group: from its directive to the next branch directive or '#endif'. Ids start at 1; 0 means no
    /// region. Every branch of a group whose conditions mention ODIN_, and every branch nested in one, is Odin-guarded.
    /// </summary>
    internal sealed class PreprocessorRegion
    {
        public PreprocessorRegion(int id, int parentId, int groupId, PreprocessorBranchKind kind, string condition, int start, int line, int depth)
        {
            Id = id;
            ParentId = parentId;
            GroupId = groupId;
            Kind = kind;
            Condition = condition;
            Start = start;
            Line = line;
            Depth = depth;
            End = -1;
            EndLine = 0;
        }

        public int Id { get; }

        public int ParentId { get; }

        /// <summary>The id of the group's '#if' branch.</summary>
        public int GroupId { get; }

        public PreprocessorBranchKind Kind { get; }

        /// <summary>The condition after the directive keyword, trailing comment removed; empty for '#else'.</summary>
        public string Condition { get; }

        /// <summary>Offset of the branch's directive.</summary>
        public int Start { get; }

        public int Line { get; }

        /// <summary>1 for a top-level group.</summary>
        public int Depth { get; }

        /// <summary>Offset of the directive that ends the branch, or the file length when the group is never closed.</summary>
        public int End { get; internal set; }

        public int EndLine { get; internal set; }

        public bool MentionsOdin => Condition.Contains("ODIN_");

        public bool IsOdinGuarded { get; internal set; }
    }
}