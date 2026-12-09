using System;
using System.Collections.Generic;
using System.Text;

namespace PD.QuetzInspector.Migration.CSharp
{
    internal enum SourceEncoding : byte
    {
        Utf8,
        Utf16LittleEndian,
        Utf16BigEndian
    }

    internal enum LineTerminator : byte
    {
        None,
        Lf,
        CrLf,
        Cr,
        NextLine,
        LineSeparator,
        ParagraphSeparator
    }

    /// <summary>
    /// A C# file as bytes plus what the lexer found in it. Nothing is decoded except the spans asked for, so the BOM, line
    /// terminators, odd UTF-8 and a missing final newline survive any byte edit by construction.
    /// </summary>
    internal sealed class CSharpSource
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, false);

        private readonly int[] lineStarts;
        private readonly List<CSharpToken> tokens = new List<CSharpToken>();
        private readonly List<CSharpToken> nestedTokens = new List<CSharpToken>();
        private readonly List<CSharpToken> comments = new List<CSharpToken>();
        private readonly List<CSharpDirective> directives = new List<CSharpDirective>();
        private readonly List<PreprocessorRegion> regions = new List<PreprocessorRegion>();
        private readonly List<CSharpBlock> blocks = new List<CSharpBlock>();
        private readonly List<CSharpLexError> lexErrors = new List<CSharpLexError>();
        private readonly List<string> structureNotes = new List<string>();
        private BlockHeader[] blockHeaders;

        internal CSharpSource(string path, byte[] bytes)
        {
            Path = path ?? string.Empty;
            Bytes = bytes;
            HasUtf8Bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                Encoding = SourceEncoding.Utf16LittleEndian;
            }
            else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                Encoding = SourceEncoding.Utf16BigEndian;
            }
            else
            {
                Encoding = SourceEncoding.Utf8;
            }

            IsDecodedAsUtf8 = Encoding == SourceEncoding.Utf8 && (HasUtf8Bom || CSharpCharacters.IsWellFormedUtf8(bytes, 0));
            lineStarts = ComputeLineStarts(bytes, ContentStart, IsDecodedAsUtf8);
        }

        /// <summary>Lexes a file's bytes; the same as CSharpLexer.Lex.</summary>
        public static CSharpSource Lex(string projectPath, byte[] bytes)
        {
            return CSharpLexer.Lex(projectPath, bytes);
        }

        public string Path { get; }

        public byte[] Bytes { get; }

        public bool HasUtf8Bom { get; }

        public SourceEncoding Encoding { get; }

        /// <summary>
        /// True when the compiler decodes the file as UTF-8: it has a UTF-8 BOM or is well-formed UTF-8. It reads any other file in
        /// the system code page, so only here are the bytes of U+00A0, U+2028 and the like whitespace and line terminators.
        /// </summary>
        public bool IsDecodedAsUtf8 { get; }

        /// <summary>The offset of the first byte after the BOM.</summary>
        public int ContentStart => HasUtf8Bom ? 3 : 0;

        /// <summary>Top-level significant tokens in source order; comments, directives and interpolation holes are elsewhere.</summary>
        public IReadOnlyList<CSharpToken> Tokens => tokens;

        /// <summary>Tokens of interpolation holes, at any depth.</summary>
        public IReadOnlyList<CSharpToken> NestedTokens => nestedTokens;

        public IReadOnlyList<CSharpToken> Comments => comments;

        public IReadOnlyList<CSharpDirective> Directives => directives;

        /// <summary>Preprocessor branches; the region with id n is at index n - 1.</summary>
        public IReadOnlyList<PreprocessorRegion> Regions => regions;

        public IReadOnlyList<CSharpBlock> Blocks => blocks;

        public IReadOnlyList<CSharpLexError> LexErrors => lexErrors;

        public bool HasLexErrors => lexErrors.Count > 0;

        /// <summary>True when braces or '#if' groups do not balance, so scopes derived from braces may be wrong.</summary>
        public bool StructureUncertain => structureNotes.Count > 0;

        public IReadOnlyList<string> StructureNotes => structureNotes;

        public int Length => Bytes.Length;

        public int LineCount => lineStarts.Length;

        public bool EndsWithLineTerminator => CSharpCharacters.TerminatorBefore(Bytes, Bytes.Length, ContentStart, IsDecodedAsUtf8) != LineTerminator.None;

        /// <summary>The 1-based line of an offset.</summary>
        public int LineOf(int offset)
        {
            int low = 0;
            int high = lineStarts.Length - 1;
            while (low < high)
            {
                int middle = (low + high + 1) >> 1;
                if (lineStarts[middle] <= offset)
                {
                    low = middle;
                }
                else
                {
                    high = middle - 1;
                }
            }

            return low + 1;
        }

        /// <summary>The 1-based column of an offset, in characters, not counting the BOM.</summary>
        public int ColumnOf(int offset)
        {
            int start = LineStart(LineOf(offset));
            int column = 1;
            int end = Math.Min(offset, Bytes.Length);
            for (int i = start; i < end; i++)
            {
                if ((Bytes[i] & 0xC0) != 0x80)
                {
                    column++;
                }
            }

            return column;
        }

        /// <summary>The first byte of a 1-based line; line 1 starts after the BOM.</summary>
        public int LineStart(int line)
        {
            return lineStarts[Math.Max(0, Math.Min(line, lineStarts.Length) - 1)];
        }

        /// <summary>The offset of a line's terminator, or the file length for a last line without one.</summary>
        public int LineContentEnd(int line)
        {
            int end = LineEnd(line);
            return end - TerminatorLength(line);
        }

        /// <summary>The offset after a line's terminator.</summary>
        public int LineEnd(int line)
        {
            return line >= lineStarts.Length ? Bytes.Length : lineStarts[line];
        }

        public LineTerminator TerminatorOf(int line)
        {
            return CSharpCharacters.TerminatorBefore(Bytes, LineEnd(line), LineStart(line), IsDecodedAsUtf8);
        }

        public int TerminatorLength(int line)
        {
            return CSharpCharacters.LengthOf(TerminatorOf(line));
        }

        /// <summary>The byte length of the whitespace character at the offset, or 0.</summary>
        public int WhitespaceLength(int offset)
        {
            return CSharpCharacters.WhitespaceLength(Bytes, offset, IsDecodedAsUtf8);
        }

        /// <summary>The byte length of the whitespace character that ends at the offset and starts at or after floor, or 0.</summary>
        public int WhitespaceLengthBefore(int offset, int floor)
        {
            return CSharpCharacters.WhitespaceLengthBefore(Bytes, offset, floor, IsDecodedAsUtf8);
        }

        /// <summary>True when the offset lies inside an '#if' branch, after its directive.</summary>
        public bool IsInsidePreprocessorBranch(int offset)
        {
            foreach (PreprocessorRegion region in regions)
            {
                if (region.Start < offset && (region.End < 0 || offset < region.End))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>UTF-8 decode of a span.</summary>
        public string Text(int start, int length)
        {
            if (length <= 0)
            {
                return string.Empty;
            }

            return Utf8.GetString(Bytes, start, length);
        }

        public string TextOf(in CSharpToken token)
        {
            return Text(token.Start, token.Length);
        }

        public string TokenText(int index)
        {
            return TextOf(tokens[index]);
        }

        /// <summary>The identifier without a leading '@'.</summary>
        public string IdentifierName(in CSharpToken token)
        {
            return token.Length > 0 && Bytes[token.Start] == (byte)'@' ? Text(token.Start + 1, token.Length - 1) : TextOf(token);
        }

        /// <summary>Byte comparison of a token with ASCII text.</summary>
        public bool TextEquals(in CSharpToken token, string ascii)
        {
            if (token.Length != ascii.Length)
            {
                return false;
            }

            for (int i = 0; i < ascii.Length; i++)
            {
                if (Bytes[token.Start + i] != (byte)ascii[i])
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>An identifier token equal to the name, with or without a leading '@'.</summary>
        public bool IsIdentifier(in CSharpToken token, string name)
        {
            if (token.Kind != CSharpTokenKind.Identifier)
            {
                return false;
            }

            if (token.Length == name.Length)
            {
                return TextEquals(token, name);
            }

            return token.Length == name.Length + 1 && Bytes[token.Start] == (byte)'@' && SpanEquals(token.Start + 1, name);
        }

        public bool IsIdentifier(int index, string name)
        {
            return index >= 0 && index < tokens.Count && IsIdentifier(tokens[index], name);
        }

        public bool IsPunctuation(in CSharpToken token, char punctuation)
        {
            return token.Kind == CSharpTokenKind.Punctuation && token.Length == 1 && Bytes[token.Start] == (byte)punctuation;
        }

        public bool IsPunctuation(int index, char punctuation)
        {
            return index >= 0 && index < tokens.Count && IsPunctuation(tokens[index], punctuation);
        }

        public bool IsPunctuation(int index, string punctuation)
        {
            return index >= 0 && index < tokens.Count && tokens[index].Kind == CSharpTokenKind.Punctuation && TextEquals(tokens[index], punctuation);
        }

        public PreprocessorRegion GetRegion(int id)
        {
            return id > 0 && id <= regions.Count ? regions[id - 1] : null;
        }

        public bool IsOdinGuarded(int regionId)
        {
            PreprocessorRegion region = GetRegion(regionId);
            return region != null && region.IsOdinGuarded;
        }

        /// <summary>True when the region is the ancestor itself or lies inside it; region 0 (no region) encloses everything.</summary>
        public bool IsSameOrAncestorRegion(int ancestorId, int regionId)
        {
            if (ancestorId == 0)
            {
                return true;
            }

            int current = regionId;
            while (current != 0)
            {
                if (current == ancestorId)
                {
                    return true;
                }

                current = regions[current - 1].ParentId;
            }

            return false;
        }

        /// <summary>True when two regions are different branches of one '#if' group, or lie inside such branches.</summary>
        public bool AreExclusiveRegions(int first, int second)
        {
            for (int a = first; a != 0; a = regions[a - 1].ParentId)
            {
                for (int b = second; b != 0; b = regions[b - 1].ParentId)
                {
                    if (a != b && regions[a - 1].GroupId == regions[b - 1].GroupId)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>One header per block, read once and cached.</summary>
        public IReadOnlyList<BlockHeader> GetBlockHeaders()
        {
            return blockHeaders ??= BlockHeaders.Read(this);
        }

        /// <summary>The kind of the block a token lies directly in; tokens outside any block are at namespace level.</summary>
        public CSharpBlockKind KindOfBlock(int block)
        {
            return block < 0 ? CSharpBlockKind.Namespace : GetBlockHeaders()[block].Kind;
        }

        /// <summary>True when a comment overlaps the span.</summary>
        public bool ContainsComment(int start, int end)
        {
            foreach (CSharpToken comment in comments)
            {
                if (comment.Start < end && comment.End > start)
                {
                    return true;
                }

                if (comment.Start >= end)
                {
                    break;
                }
            }

            return false;
        }

        internal List<CSharpToken> TokenList => tokens;

        internal List<CSharpToken> NestedTokenList => nestedTokens;

        internal List<CSharpToken> CommentList => comments;

        internal List<CSharpDirective> DirectiveList => directives;

        internal List<PreprocessorRegion> RegionList => regions;

        internal List<CSharpBlock> BlockList => blocks;

        internal void AddLexError(int offset, string message, string name = null)
        {
            lexErrors.Add(new CSharpLexError(offset, LineOf(offset), message, name));
        }

        internal void AddStructureNote(string note)
        {
            structureNotes.Add(note);
        }

        private bool SpanEquals(int start, string ascii)
        {
            for (int i = 0; i < ascii.Length; i++)
            {
                if (Bytes[start + i] != (byte)ascii[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static int[] ComputeLineStarts(byte[] bytes, int contentStart, bool unicode)
        {
            List<int> starts = new List<int> { contentStart };
            int i = contentStart;
            while (i < bytes.Length)
            {
                int terminator = CSharpCharacters.LineTerminatorLength(bytes, i, unicode);
                if (terminator > 0)
                {
                    i += terminator;
                    starts.Add(i);
                }
                else
                {
                    i++;
                }
            }

            return starts.ToArray();
        }
    }
}