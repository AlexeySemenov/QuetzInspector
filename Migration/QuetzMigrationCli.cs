using System;
using System.Globalization;
using System.Text;
using PD.QuetzInspector.Editor.Diagnostics;
using PD.QuetzInspector.Migration.Steps;
using PD.QuetzInspector.Migration.Transfer;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Migration
{
    /// <summary>
    /// The command-line entry of the migration:
    /// <c>Unity [-batchmode] -projectPath &lt;p&gt; -executeMethod PD.QuetzInspector.Migration.QuetzMigrationCli.Run -quetzStep &lt;step&gt; [options]</c>.
    /// Steps: analyze, snapshot, code, remove-odin, verify, cleanup, guard, check, status, rollback and player-scripts; see
    /// Documentation~/Migration.md for their options. Exit codes: 0 passed or nothing to do, 1 failed, 2 could not start, 3 pending.
    /// Snapshot and verify draw inspectors, so they run in an interactive editor and exit when their drawing ends.
    /// </summary>
    public static class QuetzMigrationCli
    {
        public const string StepArgument = "-quetzStep";
        public const string ReportArgument = "-quetzReport";
        public const string PlanHashArgument = "-quetzPlanHash";
        public const string ForceArgument = "-quetzForce";
        public const string NoGoldenMasterArgument = "-quetzNoGoldenMaster";
        public const string NoSnapshotArgument = "-quetzNoSnapshot";
        public const string AllowArgument = "-quetzGmAllow";
        public const string HealsArgument = "-quetzHeals";
        public const string ConsoleAllowArgument = "-quetzConsoleAllow";
        public const string PhaseArgument = "-quetzGmPhase";
        public const string OdinTracesArgument = "-quetzOdinTraces";
        public const string AcceptDocsArgument = "-quetzAcceptDocs";
        public const int ExitPassed = MigrationExitCodes.Passed;
        public const int ExitFailed = MigrationExitCodes.Failed;
        public const int ExitCouldNotStart = MigrationExitCodes.CouldNotStart;
        public const int ExitPending = MigrationExitCodes.Pending;

        private const string LogPrefix = "[Quetz] ";

        private static readonly string[] Steps =
        {
            MigrationSteps.AnalyzeStep, SnapshotStep.StepName, CodeTransfer.StepName, OdinRemoval.StepName, VerifyStep.StepName, TraceCleanupStep.StepName,
            GuardStep.StepName, QuetzCheckStep.StepName, MigrationSteps.StatusStep, Rollback.StepName, PlayerScriptsCheck.StepName
        };

        public static void Run()
        {
            string step = GoldenMasterEnvironment.GetCommandLineValue(StepArgument);
            string report = GoldenMasterEnvironment.GetCommandLineValue(ReportArgument);
            try
            {
                bool known = Array.IndexOf(Steps, step) >= 0;
                if (!known)
                {
                    Debug.LogError($"{LogPrefix}Unknown or missing {StepArgument} \"{step}\". Available: {string.Join(", ", Steps)}.");
                    EditorApplication.Exit(ExitCouldNotStart);
                    return;
                }

                StepOutcome outcome = RunStep(step, report, Finish);
                if (outcome != null)
                {
                    Finish(outcome);
                }
            }
            catch (Exception exception)
            {
                // The process boundary of the command line: whatever escapes a step must still end the editor with a code, not hang it.
                Debug.LogException(exception);
                EditorApplication.Exit(ExitCouldNotStart);
            }
        }

        // Null when the step runs on and calls completed itself.
        private static StepOutcome RunStep(string step, string report, Action<StepOutcome> completed)
        {
            switch (step)
            {
                case MigrationSteps.AnalyzeStep:
                    return MigrationSteps.Analyze(report);
                case SnapshotStep.StepName:
                    return SnapshotStep.Run(GoldenMasterEnvironment.HasCommandLineFlag(NoGoldenMasterArgument), report, completed);
                case CodeTransfer.StepName:
                    return CodeTransfer.Run(CodeTransfer.CliDriver, GoldenMasterEnvironment.GetCommandLineValue(PlanHashArgument), null, null, report);
                case OdinRemoval.StepName:
                    return OdinRemoval.Run(CodeTransfer.CliDriver, GoldenMasterEnvironment.HasCommandLineFlag(NoSnapshotArgument), report);
                case VerifyStep.StepName:
                    return RunVerify(report, completed);
                case TraceCleanupStep.StepName:
                    return TraceCleanupStep.Run(CodeTransfer.CliDriver, GoldenMasterEnvironment.HasCommandLineFlag(AcceptDocsArgument), report);
                case GuardStep.StepName:
                    return GuardStep.Run(report);
                case QuetzCheckStep.StepName:
                    return QuetzCheckStep.Run(GoldenMasterEnvironment.HasCommandLineFlag(OdinTracesArgument), report);
                case MigrationSteps.StatusStep:
                    return MigrationSteps.Status(report);
                case Rollback.StepName:
                    return MigrationRollback.Run(CodeTransfer.CliDriver, GoldenMasterEnvironment.HasCommandLineFlag(ForceArgument), report);
                default:
                    return MigrationSteps.PlayerScripts(report);
            }
        }

        private static StepOutcome RunVerify(string report, Action<StepOutcome> completed)
        {
            VerifyOptions options = ReadVerifyOptions(report);
            if (options != null)
            {
                return VerifyStep.Run(options, completed);
            }

            StepOutcome refused = StepOutcome.Refuse(VerifyStep.StepName,
                $"Verify could not start: unknown {PhaseArgument} \"{GoldenMasterEnvironment.GetCommandLineValue(PhaseArgument)}\"; use 2, 3 or 4.", null);
            refused.ExitCode = ExitCouldNotStart;
            return refused;
        }

        // Null when -quetzGmPhase names no phase the compare knows; without it, the compare's own default.
        private static VerifyOptions ReadVerifyOptions(string report)
        {
            VerifyOptions options = new VerifyOptions
            {
                AllowPath = GoldenMasterEnvironment.GetCommandLineValue(AllowArgument),
                HealsPath = GoldenMasterEnvironment.GetCommandLineValue(HealsArgument),
                ConsoleAllowPath = GoldenMasterEnvironment.GetCommandLineValue(ConsoleAllowArgument),
                ReportOverride = report
            };

            string phase = GoldenMasterEnvironment.GetCommandLineValue(PhaseArgument);
            if (phase == null)
            {
                return options;
            }

            if (phase.Length != 1 || phase[0] < '2' || phase[0] > '4')
            {
                return null;
            }

            options.GoldenMasterPhase = phase[0] - '0';
            return options;
        }

        private static void Finish(StepOutcome outcome)
        {
            try
            {
                Print(outcome);
            }
            finally
            {
                EditorApplication.Exit(outcome.ExitCode);
            }
        }

        private static void Print(StepOutcome outcome)
        {
            StringBuilder summary = new StringBuilder();
            foreach (string line in outcome.Summary.Split('\n'))
            {
                summary.Append(LogPrefix).Append(line).Append('\n');
            }

            summary.Append(LogPrefix).Append($"Step {outcome.Step}: {outcome.Verdict} (exit {outcome.ExitCode.ToString(CultureInfo.InvariantCulture)}).");
            Debug.Log(summary.ToString());
            StringBuilder listing = new StringBuilder();
            foreach (MigrationFinding finding in outcome.Findings)
            {
                if (!finding.IsInfo)
                {
                    listing.Append(LogPrefix).Append(finding).Append('\n');
                }
            }

            if (listing.Length > 0)
            {
                Debug.Log(listing.ToString().TrimEnd('\n'));
            }
        }
    }
}