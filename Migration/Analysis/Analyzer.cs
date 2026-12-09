using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using PD.QuetzInspector.Migration.Context;
using PD.QuetzInspector.Migration.CSharp;
using PD.QuetzInspector.Migration.Mapping;
using PD.QuetzInspector.Migration.Rewrite;
using PD.QuetzInspector.Migration.State;

namespace PD.QuetzInspector.Migration.Analysis
{
    /// <summary>What Analyze reads. Everything but the project root is optional, so the analysis also runs outside the editor.</summary>
    internal sealed class AnalysisInputs
    {
        public string ProjectRoot { get; set; }

        /// <summary>Project paths of the C# files to analyze; null to enumerate the project.</summary>
        public IReadOnlyList<string> SourcePaths { get; set; }

        public OdinPublicNames OdinNames { get; set; } = OdinPublicNames.Empty;

        public AttributeCatalog Catalog { get; set; }

        public QuetzEditorSurface EditorSurface { get; set; } = QuetzEditorSurface.Empty;

        /// <summary>The editor and git snapshot; without it the context checks and the Player Settings defines are skipped.</summary>
        public MigrationContext ProjectContext { get; set; }

        public MigrationState SavedState { get; set; }

        /// <summary>Findings of the steps that prepared the inputs, such as reading Odin's documentation; they join the result.</summary>
        public List<MigrationFinding> SetupFindings { get; } = new List<MigrationFinding>();
    }

    /// <summary>
    /// Runs every check of the Analyze step over a project's C# files and returns the findings with the code transfer plan. Two
    /// passes: the first lexes every file, indexes declarations and plans the rewrite; the second checks the files that mention
    /// Odin, Sirenix or Quetz against the package and the rewrite map.
    /// </summary>
    internal static class Analyzer
    {
        private static readonly byte[][] InterestingNames = { Lower("odin"), Lower("sirenix"), Lower("quetzinspector") };

        public static AnalysisResult Run(AnalysisInputs inputs)
        {
            Stopwatch clock = Stopwatch.StartNew();
            AnalysisResult result = new AnalysisResult();
            List<MigrationFinding> findings = new List<MigrationFinding>(inputs.SetupFindings);
            string root = MigrationPaths.Normalize(inputs.ProjectRoot);
            AttributeCatalog catalog = inputs.Catalog ?? AttributeCatalog.Build(null, null, findings);
            OdinPublicNames odinNames = inputs.OdinNames ?? OdinPublicNames.Empty;
            OdinInstallRoots install;
            IReadOnlyList<string> paths;
            if (inputs.SourcePaths != null)
            {
                paths = inputs.SourcePaths;
                install = OdinInstallRoots.Locate(root, findings);
            }
            else
            {
                paths = ProjectSources.Enumerate(root, findings, out install);
            }

            result.odinInstallRoots.AddRange(install.Roots);
            ProjectDeclarations declarations = new ProjectDeclarations();
            ProjectMemberNames memberNames = new ProjectMemberNames();
            List<PlannedFile> planned = new List<PlannedFile>();
            List<AnalysisFile> files = new List<AnalysisFile>();
            foreach (string path in paths)
            {
                if (install.Contains(path))
                {
                    result.odinInstallFilesSkipped++;
                    continue;
                }

                AnalysisFile file = ReadFile(root, path, declarations, memberNames, planned, result, findings);
                if (file != null)
                {
                    files.Add(file);
                }
            }

            CodeTransferPlan plan = new CodeTransferPlan(planned);
            Dictionary<string, AttributeApplicationCount> counts = new Dictionary<string, AttributeApplicationCount>(StringComparer.Ordinal);
            GroupPathCheck groupCheck = new GroupPathCheck(declarations, catalog, odinNames);
            SirenixMentionScan mentionScan = new SirenixMentionScan(catalog, odinNames, declarations, memberNames);
            EditorApiCheck editorApiCheck = new EditorApiCheck(inputs.EditorSurface ?? QuetzEditorSurface.Empty, odinNames, declarations, memberNames);
            AddDerivedEditorFiles(root, editorApiCheck, files, findings);
            foreach (AnalysisFile file in files)
            {
                CheckFile(file, catalog, odinNames, declarations, groupCheck, mentionScan, editorApiCheck, counts, result, findings);
            }

            ReportShadowingAttributes(declarations, catalog, odinNames, findings);
            DefineCheck.Run(root, install, inputs.ProjectContext, findings);
            if (inputs.ProjectContext != null)
            {
                ContextChecks.Run(inputs.ProjectContext, plan, inputs.SavedState, findings);
            }

            Fill(result, inputs.ProjectContext, root, odinNames, plan, counts, findings);
            result.durationMilliseconds = clock.ElapsedMilliseconds;
            return result;
        }

        // Pass one: lex, index the declarations, plan the rewrite. Returns the file when pass two has to look at it.
        private static AnalysisFile ReadFile(string root, string path, ProjectDeclarations declarations, ProjectMemberNames memberNames, List<PlannedFile> planned,
            AnalysisResult result, List<MigrationFinding> findings)
        {
            byte[] bytes = ProjectSources.Read(root, path, findings);
            if (bytes == null)
            {
                return null;
            }

            result.filesScanned++;
            bool thirdParty = MigrationPaths.IsThirdParty(path);
            if (thirdParty)
            {
                result.thirdPartyFiles++;
            }

            CSharpSource source = CSharpLexer.Lex(path, bytes);
            if (!thirdParty)
            {
                PlannedFile file = FileRewriter.Plan(source, findings);
                if (file != null)
                {
                    planned.Add(file);
                }
            }
            else
            {
                ReportUnreadThirdPartyFile(source, findings);
            }

            if (source.Encoding != SourceEncoding.Utf8)
            {
                return null;
            }

            IReadOnlyList<AttributeSection> sections = AttributeReader.Read(source);
            IReadOnlyList<TypeScope> types = TypeScopeReader.Read(source, sections);
            declarations.Add(source, types);
            memberNames.Add(source, types);
            return ContainsAnyFolded(bytes, InterestingNames) ? new AnalysisFile(source, sections, types) : null;
        }

        // The third-party scan reads tokens, so a file that does not lex is skipped; when it mentions Sirenix, the report says so.
        private static void ReportUnreadThirdPartyFile(CSharpSource source, List<MigrationFinding> findings)
        {
            if (!source.HasLexErrors)
            {
                return;
            }

            CSharpLexError first = source.LexErrors[0];
            bool mentionsSirenix = ContainsAnyFolded(source.Bytes, new[] { Lower("sirenix") });
            foreach (CSharpLexError error in source.LexErrors)
            {
                mentionsSirenix |= error.Name == "Sirenix";
            }

            if (mentionsSirenix)
            {
                findings.Add(MigrationFinding.Warning(MigrationFindingCodes.LexError, MigrationCategories.ThirdParty,
                    $"Third-party code mentions Sirenix but does not lex ({first.Message}), so it is not known whether its Sirenix uses sit inside #if ODIN_*; " +
                    "check it by hand. It is never rewritten.", source.Path, first.Line, source.ColumnOf(first.Offset)));
            }
        }

        // A class can reach OdinEditor through project base classes in files that never mention Odin; pass two reads those files
        // again, because the editor API check has to see them.
        private static void AddDerivedEditorFiles(string root, EditorApiCheck editorApiCheck, List<AnalysisFile> files, List<MigrationFinding> findings)
        {
            Dictionary<string, AnalysisFile> kept = new Dictionary<string, AnalysisFile>(MigrationPaths.PathComparer);
            foreach (AnalysisFile file in files)
            {
                kept[file.Path] = file;
            }

            bool added = false;
            foreach (string path in editorApiCheck.IndexDerivedTypes(kept))
            {
                if (kept.ContainsKey(path))
                {
                    continue;
                }

                byte[] bytes = ProjectSources.Read(root, path, findings);
                CSharpSource source = bytes != null ? CSharpLexer.Lex(path, bytes) : null;
                if (source == null || source.Encoding != SourceEncoding.Utf8)
                {
                    continue;
                }

                IReadOnlyList<AttributeSection> sections = AttributeReader.Read(source);
                files.Add(new AnalysisFile(source, sections, TypeScopeReader.Read(source, sections)));
                added = true;
            }

            if (added)
            {
                files.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
            }
        }

        // Pass two: one file against the package, the rewrite map and Odin's names.
        private static void CheckFile(AnalysisFile file, AttributeCatalog catalog, OdinPublicNames odinNames, ProjectDeclarations declarations,
            GroupPathCheck groupCheck, SirenixMentionScan mentionScan, EditorApiCheck editorApiCheck, Dictionary<string, AttributeApplicationCount> counts,
            AnalysisResult result, List<MigrationFinding> findings)
        {
            CSharpSource source = file.Source;
            if (source.HasLexErrors)
            {
                // FileRewriter, or ReadFile for third-party code, has reported it when the file mentions Sirenix; its tokens cannot be trusted.
                return;
            }

            if (file.IsThirdParty)
            {
                SirenixMentionScan.ScanThirdPartyFile(file, findings);
                return;
            }

            if (source.StructureUncertain && ContainsAnyFolded(source.Bytes, new[] { Lower("sirenix") }))
            {
                findings.Add(MigrationFinding.Warning(MigrationFindingCodes.StructureUncertain, MigrationCategories.Source,
                    $"Braces or #if groups do not balance ({source.StructureNotes[0]}), so using scopes and type scopes in this file may be read wrongly.", file.Path));
            }

            List<ResolvedAttribute> resolved = AttributeResolver.Resolve(file, catalog, odinNames, declarations, findings);
            foreach (ResolvedAttribute attribute in resolved)
            {
                // Guarded applications are checked only for what makes them compile; they are not counted as transferred.
                if (!attribute.IsGuarded)
                {
                    Count(counts, attribute);
                }

                if (attribute.Shape == null || attribute.IsRemoved)
                {
                    continue;
                }

                attribute.Binding = AttributeApplicationCheck.Check(file, attribute, findings);
                if (!attribute.IsGuarded)
                {
                    result.uncheckedArguments += attribute.Binding.UncheckedCount;
                    ResolvedStringCheck.Check(file, attribute, findings);
                }
            }

            AttributeApplicationCheck.CheckUsage(file, resolved, findings);
            groupCheck.Check(file, resolved, findings);
            mentionScan.ScanProjectFile(file, findings);
            editorApiCheck.Check(file, findings);
        }

        private static void Count(Dictionary<string, AttributeApplicationCount> counts, ResolvedAttribute attribute)
        {
            string name = attribute.Application.ShortName;
            if (!counts.TryGetValue(name, out AttributeApplicationCount count))
            {
                count = new AttributeApplicationCount { name = name };
                counts.Add(name, count);
            }

            if (attribute.Origin == AttributeOrigin.Odin)
            {
                count.odin++;
            }
            else
            {
                count.quetz++;
            }
        }

        // A project attribute class named like a Quetz or Odin attribute may capture applications meant for them.
        private static void ReportShadowingAttributes(ProjectDeclarations declarations, AttributeCatalog catalog, OdinPublicNames odinNames,
            List<MigrationFinding> findings)
        {
            foreach (DeclaredType type in declarations.Types)
            {
                if (MigrationPaths.IsThirdParty(type.Path) || type.Keyword != "class" || !type.Name.EndsWith("Attribute", StringComparison.Ordinal))
                {
                    continue;
                }

                string shortName = type.Name.Substring(0, type.Name.Length - "Attribute".Length);
                bool quetz = catalog.Find(RewriteMap.QuetzNamespace, shortName) != null;
                bool odin = odinNames.FindAttribute(RewriteMap.AttributesNamespace, shortName) != null;
                if (!quetz && !odin)
                {
                    continue;
                }

                findings.Add(MigrationFinding.Warning(MigrationFindingCodes.ShadowingAttribute, MigrationCategories.Attribute,
                    $"The project declares {type.FullName}, named like {(quetz ? "Quetz's" : "Odin's")} [{shortName}]. Where both are in scope an application may " +
                    "bind to the project's type, and Analyze checks it as the package's.", type.Path, type.Line));
            }
        }

        private static void Fill(AnalysisResult result, MigrationContext context, string root, OdinPublicNames odinNames, CodeTransferPlan plan,
            Dictionary<string, AttributeApplicationCount> counts, List<MigrationFinding> findings)
        {
            result.project = context?.ProjectName ?? System.IO.Path.GetFileName(root.TrimEnd('/'));
            result.rewriteMapVersion = RewriteMap.Version;
            result.odinDocs.AddRange(odinNames.SourceFiles);
            if (context != null)
            {
                result.unity = context.UnityVersion ?? string.Empty;
                result.packageVersion = context.PackageVersion ?? string.Empty;
                result.packageSource = context.PackageSource ?? string.Empty;
                result.odinAssembliesLoaded = context.SirenixAssemblies.Count > 0;
                result.odinInspectorDefined = context.OdinInspectorDefined;
                result.defines.AddRange(context.BuildTargetDefines);
                GitSnapshot git = context.Git ?? new GitSnapshot();
                result.branch = git.Branch;
                result.detachedHead = git.IsDetachedHead;
                result.head = git.Head;
                result.porcelainHash = git.Status?.Hash ?? string.Empty;
                result.workingTreeDirty = git.Status != null && git.Status.Entries.Count > 0;
            }

            result.Plan = plan;
            result.planHash = plan.PlanHash;
            result.filesPlanned = plan.Files.Count;
            result.editsPlanned = plan.EditCount;
            List<string> rules = new List<string>(plan.EditsPerRule.Keys);
            rules.Sort(StringComparer.Ordinal);
            foreach (string rule in rules)
            {
                result.editsPerRule.Add(new RuleCount { rule = rule, count = plan.CountOf(rule) });
            }

            foreach (PlannedFile file in plan.Files)
            {
                PlannedFileRecord record = new PlannedFileRecord
                {
                    path = file.Path,
                    originalHash = file.OriginalHash,
                    newHash = file.NewHash,
                    hasUtf8Bom = file.HasUtf8Bom,
                    endsWithLineTerminator = file.EndsWithLineTerminator,
                    lf = file.OriginalTerminators.lf,
                    crLf = file.OriginalTerminators.crLf,
                    cr = file.OriginalTerminators.cr
                };

                foreach (ByteEdit edit in file.Edits)
                {
                    record.edits.Add(new PlannedEditRecord { rule = edit.Rule, line = edit.Line, before = edit.Before, after = edit.After });
                }

                result.plannedFiles.Add(record);
            }

            List<string> names = new List<string>(counts.Keys);
            names.Sort(StringComparer.Ordinal);
            foreach (string name in names)
            {
                AttributeApplicationCount count = counts[name];
                result.attributeCounts.Add(count);
                result.odinAttributeApplications += count.odin;
                result.quetzAttributeApplications += count.quetz;
            }

            findings.Sort(CompareFindings);
            result.findings = findings;
            foreach (MigrationFinding finding in findings)
            {
                if (finding.IsError)
                {
                    result.errors++;
                }
                else if (finding.IsWarning)
                {
                    result.warnings++;
                }
                else
                {
                    result.infos++;
                }
            }

            result.generatedUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        }

        private static int CompareFindings(MigrationFinding a, MigrationFinding b)
        {
            int order = Rank(a.severity).CompareTo(Rank(b.severity));
            if (order == 0)
            {
                order = string.CompareOrdinal(a.path, b.path);
            }

            if (order == 0)
            {
                order = a.line.CompareTo(b.line);
            }

            if (order == 0)
            {
                order = a.column.CompareTo(b.column);
            }

            return order != 0 ? order : string.CompareOrdinal(a.code, b.code);
        }

        private static int Rank(string severity)
        {
            switch (severity)
            {
                case MigrationSeverity.Error:
                    return 0;
                case MigrationSeverity.Warning:
                    return 1;
                default:
                    return 2;
            }
        }

        private static byte[] Lower(string ascii)
        {
            byte[] bytes = new byte[ascii.Length];
            for (int i = 0; i < ascii.Length; i++)
            {
                bytes[i] = (byte)char.ToLowerInvariant(ascii[i]);
            }

            return bytes;
        }

        // An ASCII case-insensitive search for any of the lower-case needles.
        private static bool ContainsAnyFolded(byte[] bytes, byte[][] needles)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                byte b = bytes[i];
                byte folded = b >= (byte)'A' && b <= (byte)'Z' ? (byte)(b + 32) : b;
                foreach (byte[] needle in needles)
                {
                    if (folded != needle[0] || i + needle.Length > bytes.Length)
                    {
                        continue;
                    }

                    int k = 1;
                    while (k < needle.Length)
                    {
                        byte c = bytes[i + k];
                        if ((c >= (byte)'A' && c <= (byte)'Z' ? (byte)(c + 32) : c) != needle[k])
                        {
                            break;
                        }

                        k++;
                    }

                    if (k == needle.Length)
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }
}