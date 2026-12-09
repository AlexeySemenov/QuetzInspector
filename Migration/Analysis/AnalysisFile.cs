using System;
using System.Collections.Generic;
using PD.QuetzInspector.Migration.CSharp;
using PD.QuetzInspector.Migration.Mapping;

namespace PD.QuetzInspector.Migration.Analysis
{
    /// <summary>One lexed file with the facts every check shares: usings, imports, attribute sections and type scopes.</summary>
    internal sealed class AnalysisFile
    {
        private readonly HashSet<string> imports = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<string> importedSirenixNamespaces = new List<string>();
        private readonly List<string> lostByGuardedCode = new List<string>();
        private readonly List<string> guardedOnlySirenixNamespaces = new List<string>();
        private readonly Dictionary<int, TypeScope> typeByBlock = new Dictionary<int, TypeScope>();

        public AnalysisFile(CSharpSource source, IReadOnlyList<AttributeSection> sections, IReadOnlyList<TypeScope> types)
        {
            Source = source;
            Path = source.Path;
            IsThirdParty = MigrationPaths.IsThirdParty(source.Path);
            Sections = sections;
            Types = types;
            Usings = UsingDirectiveReader.Read(source);
            foreach (UsingDirective directive in Usings)
            {
                if (!directive.IsPlain || source.IsOdinGuarded(directive.Region) || !imports.Add(directive.Name))
                {
                    continue;
                }

                if (IsSirenixName(directive.Name))
                {
                    importedSirenixNamespaces.Add(directive.Name);
                }
            }

            HashSet<string> guardedImports = new HashSet<string>(StringComparer.Ordinal);
            foreach (UsingDirective directive in Usings)
            {
                if (!directive.IsPlain || !source.IsOdinGuarded(directive.Region))
                {
                    continue;
                }

                guardedImports.Add(directive.Name);
                if (!IsSirenixName(directive.Name))
                {
                    HasGuardedFallbackUsing = true;
                }
                else if (!imports.Contains(directive.Name) && !guardedOnlySirenixNamespaces.Contains(directive.Name))
                {
                    guardedOnlySirenixNamespaces.Add(directive.Name);
                }
            }

            foreach (string ns in importedSirenixNamespaces)
            {
                if (RewriteMap.FindNamespace(ns) != null && !guardedImports.Contains(ns))
                {
                    lostByGuardedCode.Add(ns);
                }
            }

            foreach (TypeScope type in types)
            {
                typeByBlock[type.Block] = type;
            }
        }

        public CSharpSource Source { get; }

        public string Path { get; }

        public bool IsThirdParty { get; }

        public IReadOnlyList<UsingDirective> Usings { get; }

        public IReadOnlyList<AttributeSection> Sections { get; }

        public IReadOnlyList<TypeScope> Types { get; }

        /// <summary>The Sirenix namespaces of plain using directives outside Odin-guarded branches, in source order.</summary>
        public IReadOnlyList<string> ImportedSirenixNamespaces => importedSirenixNamespaces;

        public bool ImportsSirenix => importedSirenixNamespaces.Count > 0;

        /// <summary>
        /// Sirenix namespaces that Odin-guarded code reaches only through unguarded usings the transfer rewrites: after the
        /// transfer, guarded code that names them binds to Quetz, because the transfer leaves that code itself as it is.
        /// </summary>
        public IReadOnlyList<string> NamespacesLostByGuardedCode => lostByGuardedCode;

        /// <summary>Sirenix namespaces imported only by using directives inside Odin-guarded branches.</summary>
        public IReadOnlyList<string> GuardedOnlySirenixNamespaces => guardedOnlySirenixNamespaces;

        /// <summary>An Odin-guarded branch also holds a using of another namespace, as an #if/#else pair with stand-in types does.</summary>
        public bool HasGuardedFallbackUsing { get; }

        public bool Imports(string ns)
        {
            return imports.Contains(ns);
        }

        public static bool IsSirenixName(string name)
        {
            return name != null && (name == RewriteMap.RootNamespace || name.StartsWith(RewriteMap.RootNamespace + ".", StringComparison.Ordinal));
        }

        /// <summary>The type whose body holds the block, walking out of method and accessor bodies; null at namespace level.</summary>
        public TypeScope TypeOfBlock(int block)
        {
            IReadOnlyList<CSharpBlock> blocks = Source.Blocks;
            for (int current = block; current >= 0; current = blocks[current].Parent)
            {
                if (typeByBlock.TryGetValue(current, out TypeScope type))
                {
                    return type;
                }
            }

            return null;
        }

        /// <summary>The type scope of the block itself, or null when the block is not a type body.</summary>
        public TypeScope TypeScopeAt(int block)
        {
            return typeByBlock.TryGetValue(block, out TypeScope type) ? type : null;
        }

        public bool IsInsideUsing(int offset)
        {
            foreach (UsingDirective directive in Usings)
            {
                if (offset >= directive.Start && offset < directive.End)
                {
                    return true;
                }

                if (directive.Start > offset)
                {
                    break;
                }
            }

            return false;
        }

        public bool IsGuarded(int region)
        {
            return Source.IsOdinGuarded(region);
        }

        /// <summary>The trimmed text of a 1-based line, for snippets.</summary>
        public string LineText(int line)
        {
            if (line <= 0 || line > Source.LineCount)
            {
                return string.Empty;
            }

            int start = Source.LineStart(line);
            return Source.Text(start, Source.LineContentEnd(line) - start).Trim();
        }

        public int ColumnOf(int offset)
        {
            return Source.ColumnOf(offset);
        }

        public MigrationFinding Error(string code, string category, string message, int line, int offset)
        {
            return MigrationFinding.Error(code, category, message, Path, line, offset >= 0 ? ColumnOf(offset) : 0, LineText(line));
        }

        public MigrationFinding Warning(string code, string category, string message, int line, int offset)
        {
            return MigrationFinding.Warning(code, category, message, Path, line, offset >= 0 ? ColumnOf(offset) : 0, LineText(line));
        }

        public MigrationFinding Info(string code, string category, string message, int line, int offset)
        {
            return MigrationFinding.Info(code, category, message, Path, line, offset >= 0 ? ColumnOf(offset) : 0, LineText(line));
        }
    }
}