using System.Collections.Generic;
using PD.QuetzInspector.Migration.Analysis;
using PD.QuetzInspector.Migration.Reports;
using PD.QuetzInspector.Migration.State;

namespace PD.QuetzInspector.Migration.Transfer
{
    /// <summary>The process exit codes of the command line: 0 passed, 1 failed, 2 could not start, 3 pending.</summary>
    internal static class MigrationExitCodes
    {
        public const int Passed = 0;
        public const int Failed = 1;
        public const int CouldNotStart = 2;
        public const int Pending = 3;

        /// <summary>The exit code a code-transfer phase stands for.</summary>
        public static int OfPhase(string phase)
        {
            switch (phase)
            {
                case CodeTransferPhases.None:
                case CodeTransferPhases.Verified:
                case CodeTransferPhases.RolledBack:
                    return Passed;
                case CodeTransferPhases.CompileFailed:
                case CodeTransferPhases.Failed:
                case CodeTransferPhases.RollbackFailed:
                case CodeTransferPhases.WriteFailedRestored:
                case CodeTransferPhases.RolledBackStatusDiffers:
                    return Failed;
                default:
                    return CodeTransferPhases.IsPending(phase) ? Pending : Failed;
            }
        }
    }

    /// <summary>The verdict words a step reports.</summary>
    internal static class StepVerdicts
    {
        public const string Passed = "passed";
        public const string Failed = "failed";
        public const string Pending = "pending";
        public const string Refused = "refused";
        public const string NothingToDo = "nothing to do";
        public const string Unavailable = "unavailable";
    }

    /// <summary>What one step of the migration did, for the window and the command line alike.</summary>
    internal sealed class StepOutcome
    {
        public StepOutcome(string step)
        {
            Step = step;
        }

        public string Step { get; }

        public string Verdict { get; set; } = StepVerdicts.Failed;

        public int ExitCode { get; set; } = MigrationExitCodes.Failed;

        public ReportPaths Report { get; set; } = ReportPaths.None;

        /// <summary>The findings that explain the verdict: why a step was refused, or what it found.</summary>
        public List<MigrationFinding> Findings { get; } = new List<MigrationFinding>();

        /// <summary>The one line logged for the step, without the [Quetz] prefix.</summary>
        public string Summary { get; set; } = string.Empty;

        /// <summary>The Analyze result, with its plan, when the step ran Analyze.</summary>
        public AnalysisResult Analysis { get; set; }

        public PlayerScriptsReport PlayerScripts { get; set; }

        public static StepOutcome Refuse(string step, string summary, IEnumerable<MigrationFinding> findings)
        {
            StepOutcome outcome = new StepOutcome(step)
            {
                Verdict = StepVerdicts.Refused,
                ExitCode = MigrationExitCodes.Failed,
                Summary = summary
            };

            if (findings != null)
            {
                outcome.Findings.AddRange(findings);
            }

            return outcome;
        }
    }
}