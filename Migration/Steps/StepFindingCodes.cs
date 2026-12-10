namespace PD.QuetzInspector.Migration.Steps
{
    /// <summary>The categories of the snapshot, removal, verify, cleanup and guard findings.</summary>
    internal static class StepCategories
    {
        public const string Snapshot = "snapshot";
        public const string Removal = "removal";
        public const string Verify = "verify";
        public const string Cleanup = "cleanup";
        public const string Guard = "guard";
        public const string Backup = "backup";
        public const string Rollback = "rollback";
        public const string GitStatus = "git-status";
    }

    /// <summary>Stable codes of the steps after the code transfer. Never renumber an existing code.</summary>
    internal static class StepFindingCodes
    {
        // Preconditions shared by the steps.
        public const string StepOrder = "QZ8001";
        public const string OdinAbsent = "QZ8002";
        public const string NeedsInteractiveEditor = "QZ8003";
        public const string StateNotSaved = "QZ8004";
        public const string Interrupted = "QZ8005";
        public const string JobFailed = "QZ8006";

        // Snapshot.
        public const string AuditFailed = "QZ8010";
        public const string OdinDumpFailed = "QZ8011";
        public const string OdinDumpSkipped = "QZ8012";
        public const string BridgeMissing = "QZ8013";

        // Backup and restore.
        public const string BackupFailed = "QZ8020";
        public const string RestoreFailed = "QZ8021";

        // Removal of Odin.
        public const string SirenixStillReferenced = "QZ8030";
        public const string DeleteFailed = "QZ8031";
        public const string DefinesLeft = "QZ8032";
        public const string OtherDirtyObjects = "QZ8033";
        public const string SettingsNotWritten = "QZ8034";
        public const string SirenixStillLoaded = "QZ8035";
        public const string SirenixReappeared = "QZ8036";
        public const string RemovalCompileFailed = "QZ8037";
        public const string NoCompilation = "QZ8038";

        // Verify.
        public const string AuditDiffers = "QZ8040";
        public const string GoldenMasterFailed = "QZ8041";
        public const string GoldenMasterSkipped = "QZ8042";
        public const string InspectAllFindings = "QZ8043";
        public const string UnexpectedChange = "QZ8044";
        public const string RenderingNoise = "QZ8045";
        public const string CodeLevelDiffers = "QZ8046";

        // Cleanup and guard.
        public const string TracesLeft = "QZ8050";
        public const string CleanupCompileFailed = "QZ8051";
        public const string GuardFailed = "QZ8052";
        public const string ReportFailed = "QZ8053";
    }
}