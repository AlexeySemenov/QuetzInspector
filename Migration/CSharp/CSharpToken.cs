namespace PD.QuetzInspector.Migration.CSharp
{
    internal enum CSharpTokenKind : byte
    {
        Identifier,
        Number,
        String,
        VerbatimString,
        InterpolatedString,
        Char,
        Punctuation,
        Comment,
        RawString
    }

    /// <summary>
    /// A byte range of a source file. Identifiers include keywords and a leading '@'. An interpolated string is one token over its
    /// whole literal; the code in its holes is lexed again into nested tokens.
    /// </summary>
    internal readonly struct CSharpToken
    {
        public readonly CSharpTokenKind Kind;
        public readonly int Start;
        public readonly int Length;
        public readonly int Line;
        public readonly int Region;
        public readonly int Block;
        public readonly bool IsNested;

        public CSharpToken(CSharpTokenKind kind, int start, int length, int line, int region, int block, bool isNested)
        {
            Kind = kind;
            Start = start;
            Length = length;
            Line = line;
            Region = region;
            Block = block;
            IsNested = isNested;
        }

        public int End => Start + Length;

        public bool IsStringLiteral => Kind == CSharpTokenKind.String || Kind == CSharpTokenKind.VerbatimString || Kind == CSharpTokenKind.InterpolatedString ||
                                       Kind == CSharpTokenKind.RawString;
    }

    internal readonly struct CSharpLexError
    {
        public readonly int Offset;
        public readonly int Line;
        public readonly string Message;

        /// <summary>For a name the compiler reads differently from its spelling: the name it reads. Null for any other error.</summary>
        public readonly string Name;

        public CSharpLexError(int offset, int line, string message, string name)
        {
            Offset = offset;
            Line = line;
            Message = message;
            Name = name;
        }
    }

    internal enum CSharpDirectiveKind : byte
    {
        If,
        Elif,
        Else,
        Endif,
        Region,
        EndRegion,
        Define,
        Undef,
        Pragma,
        Nullable,
        Line,
        Error,
        Warning,
        Other
    }

    /// <summary>A preprocessor line from '#' to the end of the line, terminator excluded.</summary>
    internal readonly struct CSharpDirective
    {
        public readonly CSharpDirectiveKind Kind;
        public readonly int Start;
        public readonly int Length;
        public readonly int Line;
        public readonly int Region;
        public readonly string Argument;

        public CSharpDirective(CSharpDirectiveKind kind, int start, int length, int line, int region, string argument)
        {
            Kind = kind;
            Start = start;
            Length = length;
            Line = line;
            Region = region;
            Argument = argument;
        }

        public int End => Start + Length;
    }

    /// <summary>
    /// A brace pair of top-level code. Brace depth is saved at '#if' and restored for every other branch, so a block opened in one
    /// branch is not closed by another. CloseToken is -1 for a block that was never closed in the branch the scan continued with.
    /// </summary>
    internal sealed class CSharpBlock
    {
        public CSharpBlock(int index, int parent, int openToken, int depth)
        {
            Index = index;
            Parent = parent;
            OpenToken = openToken;
            Depth = depth;
            CloseToken = -1;
        }

        public int Index { get; }

        public int Parent { get; }

        public int OpenToken { get; }

        public int Depth { get; }

        public int CloseToken { get; internal set; }
    }
}