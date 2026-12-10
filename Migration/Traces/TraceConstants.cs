namespace PD.QuetzInspector.Migration.Traces
{
    /// <summary>Stable finding codes of the trace scan and clean-up (QZ90xx) and of the guard and the CI check (QZ91xx). Never renumber one.</summary>
    internal static class TraceFindingCodes
    {
        // Scan and allow file.
        public const string TraceFound = "QZ9001";
        public const string ListingFailed = "QZ9002";
        public const string ReadFailed = "QZ9003";
        public const string AllowLineInvalid = "QZ9004";
        public const string AllowFileFailed = "QZ9005";
        public const string TraceAllowed = "QZ9006";

        // Clean-up plan.
        public const string PlannedDeletion = "QZ9010";
        public const string PlannedEdit = "QZ9011";
        public const string CommentWording = "QZ9012";
        public const string DefaultException = "QZ9013";
        public const string OdinDirective = "QZ9020";
        public const string MentionInCode = "QZ9021";
        public const string MentionInDoc = "QZ9022";
        public const string MentionInAsset = "QZ9023";
        public const string MentionInProjectSettings = "QZ9024";
        public const string MentionInConfig = "QZ9025";
        public const string MentionElsewhere = "QZ9026";
        public const string OdinFolderHoldsCode = "QZ9027";
        public const string PositiveOdinConstraint = "QZ9029";
        public const string RewriteSelfCheck = "QZ9030";

        // Clean-up apply and gate.
        public const string DiskChanged = "QZ9040";
        public const string WriteFailed = "QZ9041";
        public const string DeleteFailed = "QZ9042";
        public const string WriteRestored = "QZ9043";
        public const string GateTraceLeft = "QZ9044";
        public const string GatePassed = "QZ9045";
        public const string ManifestChanged = "QZ9046";

        // Guard.
        public const string GuardNotRepository = "QZ9101";
        public const string GuardSourceMissing = "QZ9102";
        public const string GuardForeignHook = "QZ9103";
        public const string GuardWriteFailed = "QZ9104";
        public const string GuardInstalled = "QZ9105";
        public const string GuardHooksPath = "QZ9106";
        public const string GuardOtherHooksPath = "QZ9107";
        public const string GuardShadowedHook = "QZ9108";
        public const string GuardModeFailed = "QZ9109";
        public const string GuardLineEndings = "QZ9110";

        // CI check.
        public const string CheckSirenixInCode = "QZ9120";
        public const string CheckSirenixFolder = "QZ9121";
        public const string CheckOdinDefine = "QZ9122";
        public const string CheckSirenixAssembly = "QZ9123";
        public const string CheckClean = "QZ9124";
        public const string CheckSettingsUnreadable = "QZ9125";
    }

    /// <summary>The finding categories of this folder.</summary>
    internal static class TraceCategories
    {
        public const string Traces = "traces";
        public const string Cleanup = "trace-cleanup";
        public const string Guard = "guard";
        public const string Check = "check";
    }

    /// <summary>What a trace hit matched.</summary>
    internal static class TraceKinds
    {
        /// <summary>"Sirenix" in any case.</summary>
        public const string Sirenix = "sirenix";

        /// <summary>"Odin", case-sensitive, at the start of a word or a camel-case hump.</summary>
        public const string Odin = "odin";

        /// <summary>"ODIN_" at the start of a word.</summary>
        public const string OdinDefine = "odin-define";

        /// <summary>A known GUID of an Odin asset, as a run of exactly 32 hexadecimal digits.</summary>
        public const string SirenixGuid = "sirenix-guid";

        /// <summary>The path itself names Sirenix or Odin; line 0.</summary>
        public const string Path = "path";
    }

    /// <summary>Where a file with a trace sits, which decides what the clean-up may do with it.</summary>
    internal static class TraceClasses
    {
        public const string ThirdParty = "third-party";
        public const string ProjectCode = "project-code";
        public const string Config = "config";
        public const string ProjectSettings = "project-settings";
        public const string YamlAsset = "yaml-asset";
        public const string Doc = "doc";
        public const string Other = "other";
    }

    /// <summary>The rule names the clean-up's edits and deletions carry, for reports.</summary>
    internal static class TraceRules
    {
        public const string OdinFolder = "odin-folder";
        public const string OdinAsset = "odin-asset";
        public const string OdinAssembly = "odin-assembly-file";
        public const string OrphanMeta = "orphan-meta";
        public const string GitIgnoreLine = "gitignore-line";
        public const string ResponseFileDefine = "rsp-define";
        public const string AsmdefConstraint = "asmdef-define-constraint";
        public const string AsmdefVersionDefine = "asmdef-version-define";
        public const string AsmdefReference = "asmdef-reference";
        public const string PlatformDefines = "platform-defines";
        public const string ManifestDependency = "manifest-dependency";
        public const string LockDependency = "lock-dependency";
        public const string LinkXmlAssembly = "link-xml-assembly";
        public const string CommentParenthesized = "comment-(odin)";
        public const string CommentProduct = "comment-odin-inspector";
        public const string CommentName = "comment-odin";

        public static readonly string[] All =
        {
            OdinFolder, OdinAsset, OdinAssembly, OrphanMeta, GitIgnoreLine, ResponseFileDefine, AsmdefConstraint, AsmdefVersionDefine, AsmdefReference,
            PlatformDefines, ManifestDependency, LockDependency, LinkXmlAssembly, CommentParenthesized, CommentProduct, CommentName
        };
    }
}