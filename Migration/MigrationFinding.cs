using System;

namespace PD.QuetzInspector.Migration
{
    /// <summary>
    /// One result of a migration check: a stable code, a severity, a category and the project-relative place it applies to.
    /// Public fields so JsonUtility writes it into reports and state.
    /// </summary>
    [Serializable]
    internal sealed class MigrationFinding
    {
        public string code;
        public string severity;
        public string category;
        public string path;
        public int line;
        public int column;
        public string message;
        public string snippet;

        public bool IsError => severity == MigrationSeverity.Error;

        public bool IsWarning => severity == MigrationSeverity.Warning;

        public bool IsInfo => severity == MigrationSeverity.Info;

        /// <summary>path:line, or the path alone when the finding has no line.</summary>
        public string Location => line > 0 ? $"{path}:{line}" : path ?? string.Empty;

        public static MigrationFinding Error(string code, string category, string message, string path = "", int line = 0, int column = 0, string snippet = "")
        {
            return Create(MigrationSeverity.Error, code, category, message, path, line, column, snippet);
        }

        public static MigrationFinding Warning(string code, string category, string message, string path = "", int line = 0, int column = 0, string snippet = "")
        {
            return Create(MigrationSeverity.Warning, code, category, message, path, line, column, snippet);
        }

        public static MigrationFinding Info(string code, string category, string message, string path = "", int line = 0, int column = 0, string snippet = "")
        {
            return Create(MigrationSeverity.Info, code, category, message, path, line, column, snippet);
        }

        public override string ToString()
        {
            return $"{severity} {code} {Location}: {message}";
        }

        private static MigrationFinding Create(string severity, string code, string category, string message, string path, int line, int column, string snippet)
        {
            return new MigrationFinding
            {
                code = code,
                severity = severity,
                category = category,
                path = path ?? string.Empty,
                line = line,
                column = column,
                message = message ?? string.Empty,
                snippet = snippet ?? string.Empty
            };
        }
    }

    /// <summary>The severity strings a finding carries. Errors block the next step.</summary>
    internal static class MigrationSeverity
    {
        public const string Error = "error";
        public const string Warning = "warning";
        public const string Info = "info";
    }

    /// <summary>The category strings findings are grouped by in reports and the window.</summary>
    internal static class MigrationCategories
    {
        public const string Source = "source";
        public const string Rewrite = "rewrite";
        public const string Attribute = "attribute";
        public const string Sirenix = "sirenix";
        public const string EditorApi = "editor-api";
        public const string Defines = "defines";
        public const string ThirdParty = "third-party";
        public const string Context = "context";
        public const string Transfer = "transfer";
        public const string Compile = "compile";
        public const string Rollback = "rollback";
        public const string PlayerScripts = "player-scripts";
    }

    /// <summary>Stable finding codes, one per check, so runs can be diffed. Never renumber an existing code.</summary>
    internal static class MigrationFindingCodes
    {
        // Reading C# sources.
        public const string LexError = "QZ1001";
        public const string UnsupportedEncoding = "QZ1002";
        public const string StructureUncertain = "QZ1003";
        public const string ReadFailed = "QZ1004";

        // Planning the code rewrite.
        public const string OverlappingEdits = "QZ2001";
        public const string PatchAnchor = "QZ2002";
        public const string SelfCheckRelex = "QZ2003";
        public const string SelfCheckSirenixLeft = "QZ2004";
        public const string SelfCheckIdempotence = "QZ2005";
        public const string SelfCheckLayout = "QZ2006";
        public const string CommentInRewrittenName = "QZ2007";
        public const string CommentOnDeletedLine = "QZ2008";
        public const string GuardedCodeLeft = "QZ2009";

        // Attribute applications.
        public const string UnknownOdinAttribute = "QZ3001";
        public const string NoConstructor = "QZ3002";
        public const string AmbiguousConstructor = "QZ3003";
        public const string NoNamedMember = "QZ3004";
        public const string NamedMemberType = "QZ3005";
        public const string AttributeTarget = "QZ3006";
        public const string AllowMultiple = "QZ3007";
        public const string UncheckedArgument = "QZ3008";
        public const string ShadowingAttribute = "QZ3009";
        public const string ExpressionSyntax = "QZ3010";
        public const string DollarReference = "QZ3011";
        public const string MemberNameExpected = "QZ3012";
        public const string UncheckedString = "QZ3013";
        public const string GroupParentMissing = "QZ3014";
        public const string GroupParentUnverified = "QZ3015";

        // Sirenix names and the editor API.
        public const string UnmappedSirenixUsing = "QZ4001";
        public const string UnmappedSirenixName = "QZ4002";
        public const string UnmappedEditorType = "QZ4003";
        public const string UnmappedEditorMember = "QZ4004";
        public const string OdinNameElsewhere = "QZ4005";
        public const string SirenixInString = "QZ4006";
        public const string SirenixInComment = "QZ4007";
        public const string ThirdPartySirenixGuarded = "QZ4008";
        public const string ThirdPartySirenixUnguarded = "QZ4009";
        public const string OdinDocsMissing = "QZ4010";
        public const string RewriteMapInvalid = "QZ4011";

        // Defines and compiler configuration (reported only).
        public const string OdinDefine = "QZ5001";
        public const string CompilerResponseFile = "QZ5002";
        public const string AsmdefOdinDefine = "QZ5003";
        public const string BuildProfileOdinDefine = "QZ5004";

        // Project, editor and git context.
        public const string UnityVersionUnsupported = "QZ6001";
        public const string UnityPatchDiffers = "QZ6002";
        public const string EditorBusy = "QZ6003";
        public const string ScriptCompilationFailed = "QZ6004";
        public const string SerializationNotForceText = "QZ6005";
        public const string JobRunning = "QZ6006";
        public const string NotGitRepository = "QZ6007";
        public const string DetachedHead = "QZ6008";
        public const string PlannedFileModified = "QZ6009";
        public const string TrackedFileModified = "QZ6010";
        public const string UntrackedFiles = "QZ6011";
        public const string PackageSource = "QZ6012";
        public const string ManifestModified = "QZ6013";
        public const string GitFailed = "QZ6014";
        public const string PendingGate = "QZ6015";

        // Code transfer, compile gate, rollback and the player-scripts check.
        public const string PlanChanged = "QZ7001";
        public const string BackupFailed = "QZ7002";
        public const string DiskChanged = "QZ7003";
        public const string WriteFailed = "QZ7004";
        public const string WriteRestored = "QZ7005";
        public const string CompileFailed = "QZ7006";
        public const string CompileNotStarted = "QZ7007";
        public const string WrittenFileChanged = "QZ7008";
        public const string PostScanSirenixLeft = "QZ7009";
        public const string UnexpectedGitChange = "QZ7010";
        public const string RollbackConflict = "QZ7011";
        public const string RollbackFailed = "QZ7012";
        public const string PlayerScriptsError = "QZ7013";
        public const string StateFileFailed = "QZ7014";

        // Rewrite engine (C# lexer, rewrite map and file rewriter).
        public const string EditChangesDirective = "QZ2010";

        // Analysis and context checks.
        public const string OdinImportGuardedOnly = "QZ4012";
        public const string ManifestOtherChange = "QZ6016";

        // Transfer, gate, rollback, reports, window and command line.
        public const string PlayerScriptsWarning = "QZ7015";
    }
}