using System;
using System.Collections.Generic;
using System.Text;
using PD.QuetzInspector.Migration.CSharp;
using PD.QuetzInspector.Migration.Rewrite;

namespace PD.QuetzInspector.Migration.Traces
{
    /// <summary>
    /// Project C# after the code transfer: "Odin" in a comment becomes "Quetz" through a phrase table ("(Odin)", "Odin Inspector", then
    /// "Odin" alone; each rule is named in the report), byte-exactly. Everything else is a person's decision and becomes an error: an
    /// '#if ODIN_*' directive, Sirenix or ODIN_ in a comment, and any trace in code or in a string. A rewritten comment that reads like
    /// history ("used to", "previously") is a warning, because the new wording may make it untrue.
    /// </summary>
    internal static class TraceCommentRewrite
    {
        private static readonly byte[] Quetz = Encoding.ASCII.GetBytes("Quetz");

        private static readonly string[] HistoryMarkers =
        {
            "used to", "previously", "formerly", "no longer", "originally", "back when", " was ", " were ", " had ", "replaced", "migrated"
        };

        /// <summary>The edits for one file; hits are the scan's unallowed hits of that file, with offsets into these bytes.</summary>
        public static List<ByteEdit> Plan(string path, byte[] bytes, List<TraceHit> hits, List<MigrationFinding> findings)
        {
            List<ByteEdit> edits = new List<ByteEdit>();
            CSharpSource source = CSharpLexer.Lex(path, bytes);
            if (source.Encoding != SourceEncoding.Utf8 || source.HasLexErrors)
            {
                string reason = source.LexErrors.Count > 0 ? source.LexErrors[0].Message : "the file is not UTF-8";
                foreach (TraceHit hit in hits)
                {
                    findings.Add(MigrationFinding.Error(TraceFindingCodes.MentionInCode, TraceCategories.Cleanup,
                        $"The file cannot be lexed ({reason}), so its comments are not rewritten; edit this mention by hand.", path, hit.line, hit.column,
                        hit.snippet));
                }

                return edits;
            }

            List<int> renames = new List<int>();
            foreach (TraceHit hit in hits)
            {
                if (hit.IsPathHit)
                {
                    findings.Add(MigrationFinding.Error(TraceFindingCodes.MentionInCode, TraceCategories.Cleanup,
                        "The file's path names Sirenix or Odin; rename or move it by hand (with its .meta).", path));
                    continue;
                }

                if (TryFind(source.Comments, hit.offset, out CSharpToken _))
                {
                    if (hit.kind == TraceKinds.Odin)
                    {
                        renames.Add(hit.offset);
                        continue;
                    }

                    findings.Add(MigrationFinding.Error(TraceFindingCodes.MentionInCode, TraceCategories.Cleanup,
                        $"A comment mentions {What(hit)}; reword it by hand.", path, hit.line, hit.column, hit.snippet));
                    continue;
                }

                if (InDirective(source.Directives, hit.offset))
                {
                    string message = hit.kind == TraceKinds.OdinDefine
                        ? "Project code still branches on an ODIN_ symbol, which is never defined again; keep the branch without Odin and delete the directive."
                        : $"A preprocessor line mentions {What(hit)}; edit it by hand.";
                    findings.Add(MigrationFinding.Error(hit.kind == TraceKinds.OdinDefine ? TraceFindingCodes.OdinDirective : TraceFindingCodes.MentionInCode,
                        TraceCategories.Cleanup, message, path, hit.line, hit.column, hit.snippet));
                    continue;
                }

                findings.Add(MigrationFinding.Error(TraceFindingCodes.MentionInCode, TraceCategories.Cleanup,
                    $"Code or a string mentions {What(hit)}; the clean-up rewrites comments only, so port or rename it by hand.", path, hit.line,
                    hit.column, hit.snippet));
            }

            if (renames.Count == 0)
            {
                return edits;
            }

            renames.Sort();
            List<ByteEdit> raw = new List<ByteEdit>();
            foreach (int offset in renames)
            {
                raw.Add(new ByteEdit(offset, TraceText.OdinLength, Quetz, RuleAt(bytes, offset), 0, string.Empty, string.Empty));
            }

            byte[] rewritten = ByteEditSet.Apply(bytes, raw);
            if (!SelfCheck(path, source, rewritten, out string problem))
            {
                findings.Add(MigrationFinding.Error(TraceFindingCodes.RewriteSelfCheck, TraceCategories.Cleanup,
                    $"The comment rewrite was dropped: {problem}. Edit the comments by hand.", path));
                return edits;
            }

            // Each edit is reported with its whole line before and after; renames never add or remove a line.
            List<LineSpan> oldLines = TraceText.SplitLines(bytes);
            List<LineSpan> newLines = TraceText.SplitLines(rewritten);
            foreach (ByteEdit edit in raw)
            {
                int line = TraceText.LineOf(oldLines, edit.Start);
                string before = TraceText.Snippet(bytes, oldLines[line - 1]);
                string after = line - 1 < newLines.Count ? TraceText.Snippet(rewritten, newLines[line - 1]) : string.Empty;
                edits.Add(new ByteEdit(edit.Start, edit.Length, edit.Replacement, edit.Rule, line, before, after));
                if (ReadsLikeHistory(bytes, oldLines, line - 1))
                {
                    findings.Add(MigrationFinding.Warning(TraceFindingCodes.CommentWording, TraceCategories.Cleanup,
                        "The rewritten comment reads like history; check that \"Quetz\" keeps it true, or reword it.", path, line, 0, after));
                }
            }

            return edits;
        }

        // "(Odin)" -> "(Quetz)", "Odin Inspector" -> "Quetz Inspector", "Odin" -> "Quetz": the same bytes change, the rule names the phrase.
        private static string RuleAt(byte[] bytes, int offset)
        {
            int after = offset + TraceText.OdinLength;
            if (offset > 0 && bytes[offset - 1] == (byte)'(' && after < bytes.Length && bytes[after] == (byte)')')
            {
                return TraceRules.CommentParenthesized;
            }

            const string Inspector = " Inspector";
            if (after + Inspector.Length <= bytes.Length && TraceText.Decode(bytes, after, after + Inspector.Length) == Inspector)
            {
                return TraceRules.CommentProduct;
            }

            return TraceRules.CommentName;
        }

        // The rewrite must lex cleanly into the same tokens, comments and directives, and leave no "Odin" in a comment.
        private static bool SelfCheck(string path, CSharpSource original, byte[] rewritten, out string problem)
        {
            CSharpSource result = CSharpLexer.Lex(path, rewritten);
            if (result.HasLexErrors)
            {
                problem = "the result does not lex: " + result.LexErrors[0].Message;
                return false;
            }

            if (result.Tokens.Count != original.Tokens.Count || result.Comments.Count != original.Comments.Count ||
                result.Directives.Count != original.Directives.Count)
            {
                problem = "the result lexes into different tokens";
                return false;
            }

            foreach (CSharpToken comment in result.Comments)
            {
                string text = TraceText.Decode(rewritten, comment.Start, comment.End);
                if (TraceText.HasOdin(text))
                {
                    problem = "a comment still names Odin";
                    return false;
                }
            }

            problem = string.Empty;
            return true;
        }

        private static bool ReadsLikeHistory(byte[] bytes, List<LineSpan> lines, int index)
        {
            for (int i = Math.Max(0, index - 1); i <= Math.Min(lines.Count - 1, index + 1); i++)
            {
                string text = " " + TraceText.Decode(bytes, lines[i].Start, lines[i].ContentEnd).ToLowerInvariant() + " ";
                foreach (string marker in HistoryMarkers)
                {
                    if (text.IndexOf(marker, StringComparison.Ordinal) >= 0)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool TryFind(IReadOnlyList<CSharpToken> tokens, int offset, out CSharpToken found)
        {
            foreach (CSharpToken token in tokens)
            {
                if (offset >= token.Start && offset < token.End)
                {
                    found = token;
                    return true;
                }
            }

            found = default;
            return false;
        }

        private static bool InDirective(IReadOnlyList<CSharpDirective> directives, int offset)
        {
            foreach (CSharpDirective directive in directives)
            {
                if (offset >= directive.Start && offset < directive.End)
                {
                    return true;
                }
            }

            return false;
        }

        private static string What(TraceHit hit)
        {
            switch (hit.kind)
            {
                case TraceKinds.Sirenix:
                    return "Sirenix";
                case TraceKinds.OdinDefine:
                    return "an ODIN_ symbol";
                case TraceKinds.SirenixGuid:
                    return "a GUID of an Odin asset";
                default:
                    return "Odin";
            }
        }
    }
}