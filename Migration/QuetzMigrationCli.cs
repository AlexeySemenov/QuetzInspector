using System;
using System.Globalization;
using System.Text;
using PD.QuetzInspector.Editor.Diagnostics;
using PD.QuetzInspector.Migration.Transfer;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Migration
{
    /// <summary>
    /// The batch-mode entry of the migration:
    /// <c>Unity -batchmode -projectPath &lt;p&gt; -executeMethod PD.QuetzInspector.Migration.QuetzMigrationCli.Run -quetzStep &lt;step&gt; [-quetzReport &lt;path&gt;]</c>.
    /// Steps: analyze, code (optionally pinned with -quetzPlanHash &lt;hash&gt;), status, rollback (conflicts restored only with
    /// -quetzForce) and player-scripts. Exit codes: 0 passed, 1 failed, 2 could not start, 3 pending.
    /// </summary>
    public static class QuetzMigrationCli
    {
        public const string StepArgument = "-quetzStep";
        public const string ReportArgument = "-quetzReport";
        public const string PlanHashArgument = "-quetzPlanHash";
        public const string ForceArgument = "-quetzForce";
        public const int ExitPassed = MigrationExitCodes.Passed;
        public const int ExitFailed = MigrationExitCodes.Failed;
        public const int ExitCouldNotStart = MigrationExitCodes.CouldNotStart;
        public const int ExitPending = MigrationExitCodes.Pending;

        private const string LogPrefix = "[Quetz] ";

        private static readonly string[] Steps =
        {
            MigrationSteps.AnalyzeStep, CodeTransfer.StepName, MigrationSteps.StatusStep, Rollback.StepName, PlayerScriptsCheck.StepName
        };

        public static void Run()
        {
            string step = GoldenMasterEnvironment.GetCommandLineValue(StepArgument);
            string report = GoldenMasterEnvironment.GetCommandLineValue(ReportArgument);
            int exitCode;
            try
            {
                StepOutcome outcome = RunStep(step, report);
                if (outcome == null)
                {
                    Debug.LogError($"{LogPrefix}Unknown or missing {StepArgument} \"{step}\". Available: {string.Join(", ", Steps)}.");
                    exitCode = ExitCouldNotStart;
                }
                else
                {
                    Print(outcome);
                    exitCode = outcome.ExitCode;
                }
            }
            catch (Exception exception)
            {
                // The process boundary of batch mode: whatever escapes a step must still end the editor with a code, not hang it.
                Debug.LogException(exception);
                exitCode = ExitCouldNotStart;
            }

            EditorApplication.Exit(exitCode);
        }

        private static StepOutcome RunStep(string step, string report)
        {
            switch (step)
            {
                case MigrationSteps.AnalyzeStep:
                    return MigrationSteps.Analyze(report);
                case CodeTransfer.StepName:
                    return CodeTransfer.Run(CodeTransfer.CliDriver, GoldenMasterEnvironment.GetCommandLineValue(PlanHashArgument), null, null, report);
                case MigrationSteps.StatusStep:
                    return MigrationSteps.Status(report);
                case Rollback.StepName:
                    return Rollback.Run(CodeTransfer.CliDriver, GoldenMasterEnvironment.HasCommandLineFlag(ForceArgument), report);
                case PlayerScriptsCheck.StepName:
                    return MigrationSteps.PlayerScripts(report);
                default:
                    return null;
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