using System;
using System.Collections.Generic;
using PD.QuetzInspector.Migration.CSharp;

namespace PD.QuetzInspector.Migration.Analysis
{
    /// <summary>
    /// Infers an attribute argument as ConstantInference does, except where a const is named through a type whose simple name
    /// several project types share. ConstantInference gives Unknown when those types declare the const differently, and a const
    /// initializer that names one stays Unknown; here the const is found the way the compiler finds it: in the scope's own type,
    /// its base and enclosing types, or a type the file's namespaces and using directives make visible. A lone name gets the
    /// value of that const. In a longer expression, or when the visible candidates still disagree, the value is Unknown, so the
    /// argument stays unchecked instead of checked against another const.
    /// </summary>
    internal static class ConstArgumentInference
    {
        private static readonly HashSet<string> OperandKeywords = new HashSet<string>(StringComparer.Ordinal) { "nameof", "typeof", "default", "sizeof" };

        /// <summary>
        /// containing is the type whose body holds the attribute section; nameScope is the type its simple names bind in (the
        /// declared type itself for a section on a type declaration). Either may be null at namespace level.
        /// </summary>
        public static ConstantValue Infer(AnalysisFile file, AttributeArgument argument, TypeScope containing, TypeScope nameScope, ProjectDeclarations declarations)
        {
            IReadOnlyList<ExpressionToken> tokens = ConstantInference.ToExpressionTokens(file.Source, argument.ValueStart, argument.ValueEnd);
            ConstantValue inferred = ConstantInference.Infer(tokens, declarations, containing?.Name);
            bool atRisk = false;
            foreach (NameReference reference in ReadReferences(tokens))
            {
                if (!IsAtRisk(reference, nameScope, declarations))
                {
                    continue;
                }

                if (reference.Start != 0 || reference.End != tokens.Count)
                {
                    return ConstantValue.Unknown;
                }

                atRisk = true;
            }

            if (!atRisk)
            {
                return inferred;
            }

            DeclaredConst resolved = Resolve(ReadReferences(tokens)[0], file, nameScope, declarations);
            return resolved != null ? ConstantInference.EvaluateConst(resolved, declarations, 0) : ConstantValue.Unknown;
        }

        // A name ConstantInference may bind to the wrong const: a project const of that name exists, and a type the lookup goes
        // through by simple name (the owner of a qualified name, or the scope and its enclosing types for a bare one) is ambiguous.
        private static bool IsAtRisk(NameReference reference, TypeScope nameScope, ProjectDeclarations declarations)
        {
            List<string> segments = reference.Segments;
            string member = segments[segments.Count - 1];
            if (declarations.FindConsts(member).Count == 0)
            {
                return false;
            }

            if (segments.Count == 1)
            {
                for (TypeScope current = nameScope; current != null; current = current.ContainingType)
                {
                    if (IsAmbiguous(current.Name, declarations))
                    {
                        return true;
                    }
                }

                return false;
            }

            string owner = segments[segments.Count - 2];
            if (ConstantInference.KindOfTypeName(owner) != ConstantKind.Unknown || ConstantInference.IsPackageEnum(owner) || declarations.IsEnum(owner))
            {
                return false;
            }

            return IsAmbiguous(owner, declarations);
        }

        private static bool IsAmbiguous(string simpleName, ProjectDeclarations declarations)
        {
            IReadOnlyList<DeclaredType> types = declarations.FindTypes(simpleName);
            for (int i = 1; i < types.Count; i++)
            {
                if (types[i].FullName != types[0].FullName)
                {
                    return true;
                }
            }

            return false;
        }

        private static DeclaredConst Resolve(NameReference reference, AnalysisFile file, TypeScope nameScope, ProjectDeclarations declarations)
        {
            List<string> segments = reference.Segments;
            string member = segments[segments.Count - 1];
            if (segments.Count == 1)
            {
                for (TypeScope current = nameScope; current != null; current = current.ContainingType)
                {
                    DeclaredConst found = FindConstIn(current.FullName, current.Name, member, declarations);
                    if (found != null)
                    {
                        return found;
                    }
                }

                return null;
            }

            string owner = segments[segments.Count - 2];
            HashSet<string> visible = VisibleFullNames(segments, file, nameScope);
            List<DeclaredConst> candidates = new List<DeclaredConst>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (DeclaredType type in declarations.FindTypes(owner))
            {
                if (!visible.Contains(type.FullName) || !seen.Add(type.FullName))
                {
                    continue;
                }

                DeclaredConst found = FindConstIn(type.FullName, type.Name, member, declarations);
                if (found != null)
                {
                    candidates.Add(found);
                }
            }

            if (candidates.Count == 0)
            {
                return null;
            }

            foreach (DeclaredConst other in candidates)
            {
                if (other.TypeText != candidates[0].TypeText || InitializerText(other) != InitializerText(candidates[0]))
                {
                    return null;
                }
            }

            return candidates[0];
        }

        // The full names a written type path can mean: as written, inside each enclosing namespace, after each using directive
        // (an alias replaces its name), and nested in the scope or an enclosing type.
        private static HashSet<string> VisibleFullNames(List<string> segments, AnalysisFile file, TypeScope nameScope)
        {
            string path = string.Join(".", segments.GetRange(0, segments.Count - 1));
            string rest = segments.Count > 2 ? "." + string.Join(".", segments.GetRange(1, segments.Count - 2)) : string.Empty;
            HashSet<string> visible = new HashSet<string>(StringComparer.Ordinal) { path };
            string ns = nameScope?.Namespace ?? string.Empty;
            while (ns.Length > 0)
            {
                visible.Add(ns + "." + path);
                int dot = ns.LastIndexOf('.');
                ns = dot >= 0 ? ns.Substring(0, dot) : string.Empty;
            }

            foreach (UsingDirective directive in file.Usings)
            {
                if (directive.IsStatic || string.IsNullOrEmpty(directive.Name))
                {
                    continue;
                }

                if (directive.Alias == null)
                {
                    visible.Add(directive.Name + "." + path);
                }
                else if (directive.Alias == segments[0])
                {
                    visible.Add(directive.Name + rest);
                }
            }

            for (TypeScope current = nameScope; current != null; current = current.ContainingType)
            {
                visible.Add(current.FullName + "." + path);
            }

            return visible;
        }

        // A const declared in any part of the type, then in its project base types.
        private static DeclaredConst FindConstIn(string fullName, string simpleName, string member, ProjectDeclarations declarations)
        {
            List<DeclaredType> parts = PartsOf(fullName, simpleName, declarations);
            foreach (DeclaredType part in parts)
            {
                DeclaredConst own = ConstOf(part, member);
                if (own != null)
                {
                    return own;
                }
            }

            foreach (DeclaredType part in parts)
            {
                foreach (DeclaredType baseType in declarations.BaseTypesOf(part))
                {
                    foreach (DeclaredType basePart in PartsOf(baseType.FullName, baseType.Name, declarations))
                    {
                        DeclaredConst inherited = ConstOf(basePart, member);
                        if (inherited != null)
                        {
                            return inherited;
                        }
                    }
                }
            }

            return null;
        }

        private static List<DeclaredType> PartsOf(string fullName, string simpleName, ProjectDeclarations declarations)
        {
            List<DeclaredType> parts = new List<DeclaredType>();
            foreach (DeclaredType type in declarations.FindTypes(simpleName))
            {
                if (type.FullName == fullName)
                {
                    parts.Add(type);
                }
            }

            return parts;
        }

        private static DeclaredConst ConstOf(DeclaredType type, string member)
        {
            foreach (DeclaredConst declared in type.Consts)
            {
                if (declared.Name == member)
                {
                    return declared;
                }
            }

            return null;
        }

        private static string InitializerText(DeclaredConst declared)
        {
            List<string> texts = new List<string>(declared.Initializer.Count);
            foreach (ExpressionToken token in declared.Initializer)
            {
                texts.Add(token.Text);
            }

            return string.Join(" ", texts);
        }

        // Dotted names in an expression, outside the operands of nameof, typeof, default and sizeof and other than method or
        // generic names, with 'global::' and '@' dropped.
        private static List<NameReference> ReadReferences(IReadOnlyList<ExpressionToken> tokens)
        {
            List<NameReference> references = new List<NameReference>();
            for (int i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].Kind != CSharpTokenKind.Identifier || (i > 0 && (tokens[i - 1].Is(".") || tokens[i - 1].Is("::"))))
                {
                    continue;
                }

                if (OperandKeywords.Contains(tokens[i].Text) && i + 1 < tokens.Count && tokens[i + 1].Is("("))
                {
                    i = SkipParentheses(tokens, i + 1);
                    continue;
                }

                List<string> segments = new List<string> { Unescape(tokens[i].Text) };
                int end = i + 1;
                while (end + 1 < tokens.Count && (tokens[end].Is(".") || tokens[end].Is("::")) && tokens[end + 1].Kind == CSharpTokenKind.Identifier)
                {
                    segments.Add(Unescape(tokens[end + 1].Text));
                    end += 2;
                }

                bool invoked = end < tokens.Count && (tokens[end].Is("(") || tokens[end].Is("<"));
                if (segments[0] == "global" && segments.Count > 1)
                {
                    segments.RemoveAt(0);
                }

                if (!invoked)
                {
                    references.Add(new NameReference(i, end, segments));
                }

                i = end - 1;
            }

            return references;
        }

        private static int SkipParentheses(IReadOnlyList<ExpressionToken> tokens, int open)
        {
            int depth = 0;
            for (int i = open; i < tokens.Count; i++)
            {
                if (tokens[i].Is("("))
                {
                    depth++;
                }
                else if (tokens[i].Is(")") && --depth == 0)
                {
                    return i;
                }
            }

            return tokens.Count - 1;
        }

        private static string Unescape(string identifier)
        {
            return identifier.Length > 1 && identifier[0] == '@' ? identifier.Substring(1) : identifier;
        }

        private sealed class NameReference
        {
            public NameReference(int start, int end, List<string> segments)
            {
                Start = start;
                End = end;
                Segments = segments;
            }

            public int Start { get; }

            /// <summary>Exclusive.</summary>
            public int End { get; }

            public List<string> Segments { get; }
        }
    }
}