using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PD.QuetzInspector.Migration.CSharp
{
    /// <summary>
    /// One forward scan over the bytes of a C# 9 file. Every C# punctuator is ASCII. Outside comments and literals, a non-ASCII
    /// character is whitespace or a line terminator when C# says so (CSharpCharacters) and part of a name otherwise. Both branches
    /// of every '#if' are lexed.
    /// </summary>
    internal sealed class CSharpLexer
    {
        private readonly CSharpSource source;
        private readonly byte[] bytes;
        private readonly int length;
        private readonly bool unicode;
        private readonly List<int> blockStack = new List<int>();
        private readonly List<RegionFrame> frames = new List<RegionFrame>();
        private int position;
        private int region;

        private CSharpLexer(CSharpSource source)
        {
            this.source = source;
            bytes = source.Bytes;
            length = bytes.Length;
            unicode = source.IsDecodedAsUtf8;
        }

        public static CSharpSource Lex(string path, byte[] bytes)
        {
            CSharpSource source = new CSharpSource(path, bytes ?? Array.Empty<byte>());
            if (source.Encoding != SourceEncoding.Utf8)
            {
                source.AddLexError(0, "the file is UTF-16 encoded; only UTF-8 files can be edited byte-exactly");
                return source;
            }

            new CSharpLexer(source).Run();
            return source;
        }

        private void Run()
        {
            position = source.ContentStart;
            bool atLineStart = true;
            while (position < length)
            {
                int terminator = CSharpCharacters.LineTerminatorLength(bytes, position, unicode);
                if (terminator > 0)
                {
                    position += terminator;
                    atLineStart = true;
                    continue;
                }

                int whitespace = CSharpCharacters.WhitespaceLength(bytes, position, unicode);
                if (whitespace > 0)
                {
                    position += whitespace;
                    continue;
                }

                if (atLineStart && bytes[position] == (byte)'#')
                {
                    ReadDirective();
                    continue;
                }

                atLineStart = false;
                ReadToken(false);
            }

            Finish();
        }

        private void ReadToken(bool nested)
        {
            int start = position;
            byte b = bytes[start];
            byte next = Peek(1);
            if (b == (byte)'/' && next == (byte)'/')
            {
                position = EndOfLine(start);
                AddComment(start, nested);
                return;
            }

            if (b == (byte)'/' && next == (byte)'*')
            {
                int close = IndexOf((byte)'*', (byte)'/', start + 2);
                if (close < 0)
                {
                    source.AddLexError(start, "unterminated comment");
                    position = length;
                }
                else
                {
                    position = close + 2;
                }

                AddComment(start, nested);
                return;
            }

            if (b == (byte)'"')
            {
                if (next == (byte)'"' && Peek(2) == (byte)'"')
                {
                    ReadRawString(start, start, nested);
                    return;
                }

                ReadQuoted(start, (byte)'"', "string literal");
                Emit(CSharpTokenKind.String, start, nested);
                return;
            }

            if (b == (byte)'@')
            {
                if (next == (byte)'"')
                {
                    ReadVerbatim(start + 1);
                    Emit(CSharpTokenKind.VerbatimString, start, nested);
                    return;
                }

                if (next == (byte)'$' && Peek(2) == (byte)'"')
                {
                    ReadInterpolated(start, start + 2, true, nested);
                    return;
                }

                position++;
                if (position < length && IsIdentifierStartAt(position))
                {
                    ReadIdentifierRest();
                    CheckName(start);
                    Emit(CSharpTokenKind.Identifier, start, nested);
                    return;
                }

                Emit(CSharpTokenKind.Punctuation, start, nested);
                return;
            }

            if (b == (byte)'$')
            {
                int quote = start + 1;
                while (quote < length && bytes[quote] == (byte)'$')
                {
                    quote++;
                }

                bool verbatim = quote < length && bytes[quote] == (byte)'@';
                if (verbatim)
                {
                    quote++;
                }

                if (quote < length && bytes[quote] == (byte)'"')
                {
                    if (quote + 2 < length && bytes[quote + 1] == (byte)'"' && bytes[quote + 2] == (byte)'"')
                    {
                        ReadRawString(start, quote, nested);
                        return;
                    }

                    ReadInterpolated(start, quote, verbatim, nested);
                    return;
                }

                position++;
                Emit(CSharpTokenKind.Punctuation, start, nested);
                return;
            }

            if (b == (byte)'\'')
            {
                ReadQuoted(start, (byte)'\'', "character literal");
                Emit(CSharpTokenKind.Char, start, nested);
                return;
            }

            if (IsIdentifierStartAt(start) || (b == (byte)'\\' && IsUnicodeEscape(start)))
            {
                ReadIdentifierRest();
                CheckName(start);
                Emit(CSharpTokenKind.Identifier, start, nested);
                return;
            }

            if (IsDigit(b) || (b == (byte)'.' && IsDigit(next)))
            {
                ReadNumber();
                Emit(CSharpTokenKind.Number, start, nested);
                return;
            }

            if ((b == (byte)':' && next == (byte)':') || (b == (byte)'=' && next == (byte)'>'))
            {
                position += 2;
                Emit(CSharpTokenKind.Punctuation, start, nested);
                return;
            }

            position++;
            Emit(CSharpTokenKind.Punctuation, start, nested);
        }

        // A regular string or a char literal: backslash escapes, no line break before the closing quote.
        private void ReadQuoted(int start, byte quote, string what)
        {
            position = start + 1;
            while (position < length)
            {
                byte c = bytes[position];
                if (c == (byte)'\\')
                {
                    position = Math.Min(length, position + 2);
                    continue;
                }

                if (c == quote)
                {
                    position++;
                    return;
                }

                if (CSharpCharacters.LineTerminatorLength(bytes, position, unicode) > 0)
                {
                    source.AddLexError(start, "newline in " + what);
                    return;
                }

                position++;
            }

            source.AddLexError(start, "unterminated " + what);
        }

        private void ReadVerbatim(int quote)
        {
            position = quote + 1;
            while (position < length)
            {
                if (bytes[position] == (byte)'"')
                {
                    if (Peek(1) == (byte)'"')
                    {
                        position += 2;
                        continue;
                    }

                    position++;
                    return;
                }

                position++;
            }

            source.AddLexError(quote, "unterminated verbatim string literal");
        }

        private void ReadRawString(int start, int quote, bool nested)
        {
            source.AddLexError(start, "raw string literal (C# 11)");
            int count = 0;
            while (quote + count < length && bytes[quote + count] == (byte)'"')
            {
                count++;
            }

            position = quote + count;
            while (position < length)
            {
                int run = 0;
                while (position + run < length && bytes[position + run] == (byte)'"')
                {
                    run++;
                }

                if (run >= count)
                {
                    position += run;
                    break;
                }

                position += Math.Max(1, run);
            }

            Emit(CSharpTokenKind.RawString, start, nested);
        }

        private void ReadInterpolated(int start, int quote, bool verbatim, bool nested)
        {
            int slot = Reserve(nested);
            position = quote + 1;
            bool closed = false;
            while (position < length)
            {
                byte c = bytes[position];
                if (c == (byte)'"')
                {
                    if (verbatim && Peek(1) == (byte)'"')
                    {
                        position += 2;
                        continue;
                    }

                    position++;
                    closed = true;
                    break;
                }

                if (!verbatim && c == (byte)'\\')
                {
                    position = Math.Min(length, position + 2);
                    continue;
                }

                if (!verbatim && CSharpCharacters.LineTerminatorLength(bytes, position, unicode) > 0)
                {
                    source.AddLexError(start, "newline in interpolated string");
                    break;
                }

                if (c == (byte)'{')
                {
                    if (Peek(1) == (byte)'{')
                    {
                        position += 2;
                        continue;
                    }

                    position++;
                    ReadHole(verbatim);
                    continue;
                }

                position += c == (byte)'}' && Peek(1) == (byte)'}' ? 2 : 1;
            }

            if (!closed && position >= length)
            {
                source.AddLexError(start, "unterminated interpolated string");
            }

            Fill(slot, CSharpTokenKind.InterpolatedString, start, nested);
        }

        // The code of an interpolation hole up to its closing brace, then an optional format clause.
        private void ReadHole(bool verbatim)
        {
            int depth = 0;
            while (position < length)
            {
                int terminator = CSharpCharacters.LineTerminatorLength(bytes, position, unicode);
                if (terminator > 0)
                {
                    if (!verbatim)
                    {
                        return;
                    }

                    position += terminator;
                    continue;
                }

                int whitespace = CSharpCharacters.WhitespaceLength(bytes, position, unicode);
                if (whitespace > 0)
                {
                    position += whitespace;
                    continue;
                }

                byte c = bytes[position];
                if (depth == 0 && c == (byte)'}')
                {
                    position++;
                    return;
                }

                if (depth == 0 && c == (byte)':' && Peek(1) != (byte)':')
                {
                    position++;
                    while (position < length && bytes[position] != (byte)'}')
                    {
                        if (!verbatim)
                        {
                            // The format clause of a regular string takes escape sequences, as its text does.
                            if (bytes[position] == (byte)'\\')
                            {
                                position = Math.Min(length, position + 2);
                                continue;
                            }

                            if (bytes[position] == (byte)'"' || CSharpCharacters.LineTerminatorLength(bytes, position, unicode) > 0)
                            {
                                return;
                            }
                        }

                        position++;
                    }

                    if (position < length)
                    {
                        position++;
                    }

                    return;
                }

                if (c == (byte)'(' || c == (byte)'[' || c == (byte)'{')
                {
                    depth++;
                }
                else if (c == (byte)')' || c == (byte)']' || c == (byte)'}')
                {
                    depth--;
                }

                ReadToken(true);
            }
        }

        private void ReadIdentifierRest()
        {
            while (position < length)
            {
                byte c = bytes[position];
                if (c < 0x80)
                {
                    if (IsAsciiIdentifierPart(c))
                    {
                        position++;
                    }
                    else if (c == (byte)'\\' && IsUnicodeEscape(position))
                    {
                        position += bytes[position + 1] == (byte)'u' ? 6 : 10;
                    }
                    else
                    {
                        return;
                    }

                    continue;
                }

                // U+FEFF is a formatting character, so it continues a name; any other Unicode space or line terminator ends it.
                if (!CSharpCharacters.IsByteOrderMark(bytes, position) && IsSeparatorAt(position))
                {
                    return;
                }

                position++;
            }
        }

        // The compiler decodes escapes in a name and drops its formatting characters; the rewrite compares names as written, so
        // such a name is a lex error rather than one that silently fails to match. So is any non-ASCII name in a file the
        // compiler reads in the system code page.
        private void CheckName(int start)
        {
            bool escaped = false;
            bool nonAscii = false;
            for (int i = start; i < position; i++)
            {
                if (bytes[i] == (byte)'\\')
                {
                    escaped = true;
                }
                else if (bytes[i] >= 0x80)
                {
                    nonAscii = true;
                }
            }

            if (!escaped && !nonAscii)
            {
                return;
            }

            if (nonAscii && !unicode)
            {
                source.AddLexError(start,
                    "a non-ASCII character outside comments and literals in a file that is not UTF-8; the compiler reads such a file in the system code page, so the code transfer cannot read its names. Save the file as UTF-8");
                return;
            }

            string spelled = source.Text(start, position - start);
            string name = ReadName(spelled, out int formatCharacter);
            if (escaped)
            {
                source.AddLexError(start,
                    $"the name '{spelled}' is written with a Unicode escape; the compiler reads it as '{name}', the code transfer compares names as written. Write '{name}'", name);
            }
            else if (formatCharacter != 0)
            {
                source.AddLexError(start,
                    $"the name '{name}' contains the invisible formatting character U+{formatCharacter:X4}, which the compiler ignores and the code transfer does not. Delete it", name);
            }
        }

        // A name as the compiler reads it: no leading '@', escapes decoded, formatting characters dropped.
        private static string ReadName(string spelled, out int formatCharacter)
        {
            StringBuilder decoded = new StringBuilder(spelled.Length);
            for (int i = spelled.Length > 0 && spelled[0] == '@' ? 1 : 0; i < spelled.Length; i++)
            {
                int digits = spelled[i] != '\\' || i + 1 >= spelled.Length ? 0 : spelled[i + 1] == 'u' ? 4 : spelled[i + 1] == 'U' ? 8 : 0;
                if (digits > 0 && i + 2 + digits <= spelled.Length &&
                    int.TryParse(spelled.Substring(i + 2, digits), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int code) && code >= 0 &&
                    code <= 0x10FFFF && (code < 0xD800 || code > 0xDFFF))
                {
                    decoded.Append(char.ConvertFromUtf32(code));
                    i += 1 + digits;
                    continue;
                }

                decoded.Append(spelled[i]);
            }

            formatCharacter = 0;
            string text = decoded.ToString();
            StringBuilder name = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                int length = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;
                if (CharUnicodeInfo.GetUnicodeCategory(text, i) == UnicodeCategory.Format)
                {
                    formatCharacter = formatCharacter != 0 ? formatCharacter : char.ConvertToUtf32(text, i);
                }
                else
                {
                    name.Append(text, i, length);
                }

                i += length - 1;
            }

            return name.ToString();
        }

        private void ReadNumber()
        {
            byte first = bytes[position];
            byte second = Peek(1);
            if (first == (byte)'0' && (second == (byte)'x' || second == (byte)'X'))
            {
                position += 2;
                while (position < length && (IsHexDigit(bytes[position]) || bytes[position] == (byte)'_'))
                {
                    position++;
                }

                ReadSuffix();
                return;
            }

            if (first == (byte)'0' && (second == (byte)'b' || second == (byte)'B'))
            {
                position += 2;
                while (position < length && (bytes[position] == (byte)'0' || bytes[position] == (byte)'1' || bytes[position] == (byte)'_'))
                {
                    position++;
                }

                ReadSuffix();
                return;
            }

            SkipDigits();
            if (position < length && bytes[position] == (byte)'.' && IsDigit(Peek(1)))
            {
                position++;
                SkipDigits();
            }

            if (position < length && (bytes[position] == (byte)'e' || bytes[position] == (byte)'E'))
            {
                int save = position;
                position++;
                if (position < length && (bytes[position] == (byte)'+' || bytes[position] == (byte)'-'))
                {
                    position++;
                }

                if (position < length && IsDigit(bytes[position]))
                {
                    SkipDigits();
                }
                else
                {
                    position = save;
                }
            }

            ReadSuffix();
        }

        private void SkipDigits()
        {
            while (position < length && (IsDigit(bytes[position]) || bytes[position] == (byte)'_'))
            {
                position++;
            }
        }

        private void ReadSuffix()
        {
            while (position < length)
            {
                byte c = (byte)(bytes[position] | 0x20);
                if (c == (byte)'u' || c == (byte)'l' || c == (byte)'f' || c == (byte)'d' || c == (byte)'m')
                {
                    position++;
                }
                else
                {
                    return;
                }
            }
        }

        private void ReadDirective()
        {
            int start = position;
            int end = EndOfLine(start);
            position = end;
            int nameStart = start + 1;
            while (nameStart < end)
            {
                int whitespace = CSharpCharacters.WhitespaceLength(bytes, nameStart, unicode);
                if (whitespace == 0)
                {
                    break;
                }

                nameStart += whitespace;
            }

            int nameEnd = nameStart;
            while (nameEnd < end && ((bytes[nameEnd] | 0x20) >= (byte)'a' && (bytes[nameEnd] | 0x20) <= (byte)'z'))
            {
                nameEnd++;
            }

            string name = source.Text(nameStart, nameEnd - nameStart);
            string argument = source.Text(nameEnd, end - nameEnd).Trim();
            CSharpDirectiveKind kind = KindOf(name);
            if (kind == CSharpDirectiveKind.If || kind == CSharpDirectiveKind.Elif)
            {
                int comment = argument.IndexOf("//", StringComparison.Ordinal);
                if (comment >= 0)
                {
                    argument = argument.Substring(0, comment).TrimEnd();
                }
            }

            switch (kind)
            {
                case CSharpDirectiveKind.If:
                    OpenGroup(argument, start);
                    break;
                case CSharpDirectiveKind.Elif:
                    NextBranch(PreprocessorBranchKind.Elif, argument, start);
                    break;
                case CSharpDirectiveKind.Else:
                    NextBranch(PreprocessorBranchKind.Else, string.Empty, start);
                    break;
                case CSharpDirectiveKind.Endif:
                    CloseGroup(start);
                    break;
            }

            source.DirectiveList.Add(new CSharpDirective(kind, start, end - start, source.LineOf(start), region, argument));
        }

        private void OpenGroup(string condition, int start)
        {
            int id = source.RegionList.Count + 1;
            source.RegionList.Add(new PreprocessorRegion(id, region, id, PreprocessorBranchKind.If, condition, start, source.LineOf(start), frames.Count + 1));
            frames.Add(new RegionFrame(id, region, blockStack.ToArray()));
            region = id;
        }

        private void NextBranch(PreprocessorBranchKind kind, string condition, int start)
        {
            if (frames.Count == 0)
            {
                source.AddLexError(start, "#" + (kind == PreprocessorBranchKind.Else ? "else" : "elif") + " without #if");
                source.AddStructureNote("unbalanced preprocessor directive at line " + source.LineOf(start));
                return;
            }

            RegionFrame frame = frames[frames.Count - 1];
            EndBranch(frame, start);
            int id = source.RegionList.Count + 1;
            source.RegionList.Add(new PreprocessorRegion(id, frame.ParentRegion, frame.GroupId, kind, condition, start, source.LineOf(start), frames.Count));
            blockStack.Clear();
            blockStack.AddRange(frame.SavedStack);
            region = id;
        }

        private void CloseGroup(int start)
        {
            if (frames.Count == 0)
            {
                source.AddLexError(start, "#endif without #if");
                source.AddStructureNote("unbalanced preprocessor directive at line " + source.LineOf(start));
                return;
            }

            RegionFrame frame = frames[frames.Count - 1];
            EndBranch(frame, start);
            if (frame.DepthsDiffer)
            {
                source.AddStructureNote("the branches of the #if at line " + source.GetRegion(frame.GroupId).Line + " end at different brace depths");
            }

            blockStack.Clear();
            blockStack.AddRange(frame.FirstBranchStack);
            frames.RemoveAt(frames.Count - 1);
            region = frame.ParentRegion;
        }

        private void EndBranch(RegionFrame frame, int start)
        {
            PreprocessorRegion branch = source.GetRegion(region);
            branch.End = start;
            branch.EndLine = source.LineOf(start);
            if (frame.FirstBranchStack == null)
            {
                frame.FirstBranchStack = blockStack.ToArray();
            }
            else if (frame.FirstBranchStack.Length != blockStack.Count)
            {
                frame.DepthsDiffer = true;
            }
        }

        private void Finish()
        {
            while (frames.Count > 0)
            {
                RegionFrame frame = frames[frames.Count - 1];
                PreprocessorRegion open = source.GetRegion(region);
                source.AddLexError(open.Start, "#if without #endif");
                source.AddStructureNote("the #if at line " + source.GetRegion(frame.GroupId).Line + " is never closed");
                open.End = length;
                open.EndLine = source.LineOf(length);
                frames.RemoveAt(frames.Count - 1);
                region = frame.ParentRegion;
            }

            if (blockStack.Count > 0)
            {
                source.AddStructureNote(blockStack.Count + " brace(s) never closed");
            }

            List<PreprocessorRegion> regions = source.RegionList;
            bool[] groupMentionsOdin = new bool[regions.Count + 1];
            foreach (PreprocessorRegion branch in regions)
            {
                if (branch.MentionsOdin)
                {
                    groupMentionsOdin[branch.GroupId] = true;
                }
            }

            foreach (PreprocessorRegion branch in regions)
            {
                branch.IsOdinGuarded = groupMentionsOdin[branch.GroupId] || (branch.ParentId != 0 && regions[branch.ParentId - 1].IsOdinGuarded);
            }
        }

        private void Emit(CSharpTokenKind kind, int start, bool nested)
        {
            int tokenLength = position - start;
            int line = source.LineOf(start);
            if (nested)
            {
                source.NestedTokenList.Add(new CSharpToken(kind, start, tokenLength, line, region, -1, true));
                return;
            }

            List<CSharpToken> tokens = source.TokenList;
            int block = blockStack.Count > 0 ? blockStack[blockStack.Count - 1] : -1;
            if (kind == CSharpTokenKind.Punctuation && tokenLength == 1)
            {
                byte b = bytes[start];
                if (b == (byte)'{')
                {
                    CSharpBlock opened = new CSharpBlock(source.BlockList.Count, block, tokens.Count, blockStack.Count + 1);
                    source.BlockList.Add(opened);
                    blockStack.Add(opened.Index);
                }
                else if (b == (byte)'}')
                {
                    if (blockStack.Count == 0)
                    {
                        source.AddStructureNote("unbalanced '}' at line " + line);
                    }
                    else
                    {
                        CSharpBlock closed = source.BlockList[blockStack[blockStack.Count - 1]];
                        blockStack.RemoveAt(blockStack.Count - 1);
                        closed.CloseToken = tokens.Count;
                        block = closed.Parent;
                    }
                }
            }

            tokens.Add(new CSharpToken(kind, start, tokenLength, line, region, block, false));
        }

        private int Reserve(bool nested)
        {
            List<CSharpToken> list = nested ? source.NestedTokenList : source.TokenList;
            list.Add(default);
            return list.Count - 1;
        }

        private void Fill(int slot, CSharpTokenKind kind, int start, bool nested)
        {
            int block = nested ? -1 : blockStack.Count > 0 ? blockStack[blockStack.Count - 1] : -1;
            CSharpToken token = new CSharpToken(kind, start, position - start, source.LineOf(start), region, block, nested);
            if (nested)
            {
                source.NestedTokenList[slot] = token;
            }
            else
            {
                source.TokenList[slot] = token;
            }
        }

        private void AddComment(int start, bool nested)
        {
            source.CommentList.Add(new CSharpToken(CSharpTokenKind.Comment, start, position - start, source.LineOf(start), region, -1, nested));
        }

        private byte Peek(int offset)
        {
            int index = position + offset;
            return index < length ? bytes[index] : (byte)0;
        }

        private int EndOfLine(int from)
        {
            int i = from;
            while (i < length && CSharpCharacters.LineTerminatorLength(bytes, i, unicode) == 0)
            {
                i++;
            }

            return i;
        }

        private int IndexOf(byte first, byte second, int from)
        {
            for (int i = from; i + 1 < length; i++)
            {
                if (bytes[i] == first && bytes[i + 1] == second)
                {
                    return i;
                }
            }

            return -1;
        }

        private bool IsUnicodeEscape(int at)
        {
            if (at + 1 >= length || bytes[at] != (byte)'\\')
            {
                return false;
            }

            int digits = bytes[at + 1] == (byte)'u' ? 4 : bytes[at + 1] == (byte)'U' ? 8 : 0;
            if (digits == 0 || at + 1 + digits >= length)
            {
                return false;
            }

            for (int i = 0; i < digits; i++)
            {
                if (!IsHexDigit(bytes[at + 2 + i]))
                {
                    return false;
                }
            }

            return true;
        }

        private static CSharpDirectiveKind KindOf(string name)
        {
            switch (name)
            {
                case "if":
                    return CSharpDirectiveKind.If;
                case "elif":
                    return CSharpDirectiveKind.Elif;
                case "else":
                    return CSharpDirectiveKind.Else;
                case "endif":
                    return CSharpDirectiveKind.Endif;
                case "region":
                    return CSharpDirectiveKind.Region;
                case "endregion":
                    return CSharpDirectiveKind.EndRegion;
                case "define":
                    return CSharpDirectiveKind.Define;
                case "undef":
                    return CSharpDirectiveKind.Undef;
                case "pragma":
                    return CSharpDirectiveKind.Pragma;
                case "nullable":
                    return CSharpDirectiveKind.Nullable;
                case "line":
                    return CSharpDirectiveKind.Line;
                case "error":
                    return CSharpDirectiveKind.Error;
                case "warning":
                    return CSharpDirectiveKind.Warning;
                default:
                    return CSharpDirectiveKind.Other;
            }
        }

        private static bool IsDigit(byte b)
        {
            return b >= (byte)'0' && b <= (byte)'9';
        }

        private static bool IsHexDigit(byte b)
        {
            return IsDigit(b) || ((b | 0x20) >= (byte)'a' && (b | 0x20) <= (byte)'f');
        }

        private bool IsIdentifierStartAt(int at)
        {
            byte b = bytes[at];
            if (b < 0x80)
            {
                return (b >= (byte)'a' && b <= (byte)'z') || (b >= (byte)'A' && b <= (byte)'Z') || b == (byte)'_';
            }

            return !IsSeparatorAt(at);
        }

        private bool IsSeparatorAt(int at)
        {
            return CSharpCharacters.WhitespaceLength(bytes, at, unicode) > 0 || CSharpCharacters.LineTerminatorLength(bytes, at, unicode) > 0;
        }

        private static bool IsAsciiIdentifierPart(byte b)
        {
            return (b >= (byte)'a' && b <= (byte)'z') || (b >= (byte)'A' && b <= (byte)'Z') || b == (byte)'_' || IsDigit(b);
        }

        private sealed class RegionFrame
        {
            public RegionFrame(int groupId, int parentRegion, int[] savedStack)
            {
                GroupId = groupId;
                ParentRegion = parentRegion;
                SavedStack = savedStack;
            }

            public int GroupId { get; }

            public int ParentRegion { get; }

            public int[] SavedStack { get; }

            public int[] FirstBranchStack { get; set; }

            public bool DepthsDiffer { get; set; }
        }
    }
}