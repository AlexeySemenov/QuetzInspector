namespace PD.QuetzInspector.Migration.Audit
{
    /// <summary>Stable finding codes of the reference audit (QZ81xx) and the asset scan (QZ82xx). Never renumber an existing code.</summary>
    internal static class AuditFindingCodes
    {
        // Capturing a snapshot.
        public const string EditorBusy = "QZ8101";
        public const string SceneDirty = "QZ8102";
        public const string Cancelled = "QZ8103";
        public const string ReadFailed = "QZ8104";
        public const string DuplicateGuid = "QZ8105";
        public const string ObjectLoadFailed = "QZ8106";
        public const string SceneOpenFailed = "QZ8107";
        public const string SceneSetupRestoreFailed = "QZ8108";
        public const string ReferenceIntoRemovedRoot = "QZ8109";
        public const string PackageListFailed = "QZ8110";
        public const string CaptureSummary = "QZ8111";

        // Saving and loading a snapshot.
        public const string SaveFailed = "QZ8115";
        public const string LoadFailed = "QZ8116";
        public const string SchemaMismatch = "QZ8117";

        // Comparing two snapshots.
        public const string SnapshotMissing = "QZ8119";
        public const string MetaChanged = "QZ8120";
        public const string MetaMissing = "QZ8121";
        public const string MetaAdded = "QZ8122";
        public const string ReferenceNoLongerResolves = "QZ8130";
        public const string ReferenceNowResolves = "QZ8131";
        public const string ReferenceIntoRemovedRootAfter = "QZ8132";
        public const string ReferenceIntoRemovedRootCaptured = "QZ8133";
        public const string ObjectCountersChanged = "QZ8140";
        public const string ObjectFileMissing = "QZ8141";
        public const string ObjectFileAdded = "QZ8142";
        public const string ObjectLevelMismatch = "QZ8143";
        public const string ObjectLevelSkipped = "QZ8144";
        public const string TypeResolutionChanged = "QZ8150";
        public const string TypeNameMissing = "QZ8151";
        public const string TypeNameAdded = "QZ8152";
        public const string TypeNameSirenix = "QZ8153";
        public const string DataChanged = "QZ8160";
        public const string DataMissing = "QZ8161";
        public const string DataAdded = "QZ8162";
        public const string DataExpectedChange = "QZ8163";
        public const string SettingsChanged = "QZ8164";
        public const string CodeCountChanged = "QZ8170";
        public const string CodeOdinLeft = "QZ8171";
        public const string CodeSirenixMentions = "QZ8172";
        public const string CodeCompileErrors = "QZ8173";
        public const string CodeNotCaptured = "QZ8174";
        public const string OptionsDiffer = "QZ8180";
        public const string ComparisonSummary = "QZ8190";
        public const string DifferencesOmitted = "QZ8191";

        // The asset scan of Analyze.
        public const string SirenixGuidReference = "QZ8201";
        public const string SirenixManagedReferenceType = "QZ8202";
        public const string SirenixTypeReference = "QZ8203";
        public const string SirenixClassIdentifier = "QZ8204";
        public const string PackageCacheOdin = "QZ8205";
        public const string AssetReadFailed = "QZ8206";
        public const string AssetScanSummary = "QZ8207";
        public const string AssetFindingsOmitted = "QZ8208";
    }

    /// <summary>The categories audit and asset-scan findings are grouped by.</summary>
    internal static class AuditCategories
    {
        public const string Audit = "audit";
        public const string Files = "audit-files";
        public const string References = "audit-references";
        public const string Objects = "audit-objects";
        public const string Types = "audit-types";
        public const string Data = "audit-data";
        public const string Code = "audit-code";
        public const string Assets = "assets";
        public const string PackageCache = "package-cache";

        public static string OfLevel(string level)
        {
            switch (level)
            {
                case AuditLevels.Files:
                    return Files;
                case AuditLevels.References:
                    return References;
                case AuditLevels.Objects:
                    return Objects;
                case AuditLevels.Types:
                    return Types;
                case AuditLevels.Data:
                    return Data;
                case AuditLevels.Code:
                    return Code;
                default:
                    return Audit;
            }
        }
    }

    /// <summary>The six levels of the audit, in report order.</summary>
    internal static class AuditLevels
    {
        public const string Files = "files";
        public const string References = "references";
        public const string Objects = "objects";
        public const string Types = "types";
        public const string Data = "data";
        public const string Code = "code";

        public static readonly string[] All = { Files, References, Objects, Types, Data, Code };
    }

    /// <summary>Why a YAML reference does not resolve.</summary>
    internal static class AuditReasons
    {
        /// <summary>No .meta of the project, its embedded packages or its registered packages carries the guid.</summary>
        public const string MissingGuid = "missing-guid";

        /// <summary>A reference without a guid names a fileID that no object of the same file has.</summary>
        public const string MissingLocal = "missing-local";

        /// <summary>The guid resolves, but the target has no object with the fileID.</summary>
        public const string MissingObject = "missing-object";
    }

    /// <summary>The kinds of type names the types level records.</summary>
    internal static class AuditTypeKinds
    {
        /// <summary>A [SerializeReference] value's type, as "assembly namespace.class".</summary>
        public const string ManagedReference = "managed-reference";

        /// <summary>A Mace typeReference string: an assembly-qualified type name.</summary>
        public const string TypeReference = "type-reference";

        /// <summary>m_EditorClassIdentifier: "assembly::namespace.class".</summary>
        public const string ClassIdentifier = "class-identifier";
    }
}