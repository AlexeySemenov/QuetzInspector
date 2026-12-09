using System;
using System.Collections.Generic;
using System.Globalization;
using PD.QuetzInspector.Migration.Context;
using PD.QuetzInspector.Migration.State;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace PD.QuetzInspector.Migration.Transfer
{
    /// <summary>Where the gate is evaluated, relative to the domain that wrote the files.</summary>
    internal enum GateDomain
    {
        /// <summary>The domain that wrote the files: its assemblies are still the ones from before the write.</summary>
        Writing,

        /// <summary>A later domain of the same editor session.</summary>
        NewDomain,

        /// <summary>Another editor session, which compiled the project's scripts before it loaded any domain.</summary>
        NewSession
    }

    /// <summary>What one evaluation of the gate decided.</summary>
    internal enum GateProgress
    {
        /// <summary>No gate is pending.</summary>
        Idle,

        /// <summary>Still waiting for a compilation or a domain reload.</summary>
        Waiting,

        /// <summary>The gate settled, green or red.</summary>
        Settled,

        /// <summary>No compilation came, even after one was requested; a person has to look.</summary>
        NeedsPerson
    }

    /// <summary>
    /// The compile gate of a code transfer and of its rollback. In the domain that wrote the files it records the compilation that
    /// follows (start, error messages, finish) in state.json as it happens, so the record survives the domain reload and a
    /// restart. It then waits on editor updates until the editor is idle and lets <see cref="Evaluate"/> decide: a transfer is
    /// verified only in a domain loaded after a clean compilation; a rollback as soon as its compilation is clean. When no
    /// compilation starts within 30 s of the write, it requests one; when none comes 30 s after that, the verdict is unknown
    /// until a person checks again.
    /// </summary>
    internal static class CompileGate
    {
        public const double CompileStartTimeoutSeconds = 30d;

        private const string Prefix = "PD.QuetzInspector.Migration.Gate.";
        private const string ArmedDomainKey = Prefix + "ArmedDomain";
        private const string WaitFromKey = Prefix + "WaitFrom";
        private const string RequestedAtKey = Prefix + "RequestedAt";
        private const double PollIntervalSeconds = 0.5d;

        private static readonly long TimeoutTicks = TimeSpan.FromSeconds(CompileStartTimeoutSeconds).Ticks;

        // A new value in every domain; SessionState keeps the value of the domain that wrote, for the length of the editor session.
        private static readonly string DomainToken = Guid.NewGuid().ToString("N");

        // Read on the main thread when the gate starts watching, so the compilation callbacks never call Application.dataPath.
        private static string watchedRoot;

        private static bool subscribed;
        private static bool polling;
        private static bool reloadRequested;
        private static double nextPoll;

        /// <summary>True while this domain watches a pending gate on editor updates.</summary>
        public static bool IsPolling => polling;

        /// <summary>
        /// Marks this domain as the one that wrote the files and starts the timeout. With <paramref name="watchEditor"/> it also
        /// records compilations and polls; the command line, which writes and exits, passes false.
        /// </summary>
        public static void Arm(bool watchEditor)
        {
            SessionState.SetString(ArmedDomainKey, DomainToken);
            SessionState.SetString(WaitFromKey, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
            SessionState.EraseString(RequestedAtKey);
            reloadRequested = false;
            if (watchEditor)
            {
                Subscribe();
                StartPolling();
            }
        }

        /// <summary>Watches a pending gate after a domain load; does nothing when none is pending. Main thread.</summary>
        public static void Resume()
        {
            string root = MigrationContextCapture.ProjectRoot;
            List<MigrationFinding> problems = new List<MigrationFinding>();
            if (!MigrationStateStore.TryLoad(root, out MigrationState state, problems))
            {
                LogProblems(problems);
                return;
            }

            if (!CodeTransferPhases.IsPending(state.code.phase))
            {
                return;
            }

            Subscribe();
            StartPolling();
        }

        /// <summary>
        /// For a gate that found no compilation: requests one now and waits another 30 s, settling at once if a compilation has
        /// meanwhile been seen.
        /// </summary>
        public static void CheckAgain()
        {
            string root = MigrationContextCapture.ProjectRoot;
            List<MigrationFinding> problems = new List<MigrationFinding>();
            if (!MigrationStateStore.TryLoad(root, out MigrationState state, problems))
            {
                LogProblems(problems);
                return;
            }

            if (!CodeTransferPhases.IsPending(state.code.phase))
            {
                return;
            }

            if (state.code.phase == CodeTransferPhases.Unknown)
            {
                state.code.phase = CodeTransferPhases.AwaitingCompile;
            }

            state.code.compilationRequested = false;
            MigrationStateStore.Save(root, state, problems);
            LogProblems(problems);
            SessionState.SetString(WaitFromKey, (DateTime.UtcNow.Ticks - TimeoutTicks).ToString(CultureInfo.InvariantCulture));
            SessionState.EraseString(RequestedAtKey);
            Subscribe();
            StartPolling();
        }

        /// <summary>
        /// Decides a pending gate as far as the editor allows now, and saves what changed. <paramref name="batch"/> is set by the
        /// command line, which runs after the startup compilation and never sees the editor compile.
        /// </summary>
        public static GateProgress Evaluate(string projectRoot, MigrationState state, bool batch, string reportOverride)
        {
            CodeTransferRecord record = state.code;
            if (!CodeTransferPhases.IsPending(record.phase))
            {
                return GateProgress.Idle;
            }

            if (!batch && (EditorApplication.isCompiling || EditorApplication.isUpdating || PlayerScriptsCheck.IsRunning))
            {
                return GateProgress.Waiting;
            }

            GateDomain domain = ClassifyDomain();
            GateProgress progress;
            switch (record.phase)
            {
                case CodeTransferPhases.Writing:
                case CodeTransferPhases.RollingBack:
                    // A write whose end state.json did not record, because the save failed or the editor stopped right after it, goes on
                    // to its compile gate when every file holds the bytes it was to write; only a write cut off halfway has failed.
                    bool rollback = record.phase == CodeTransferPhases.RollingBack;
                    progress = GateSettlement.ResumeCompletedWrite(projectRoot, state, rollback)
                        ? EvaluateCompilation(projectRoot, state, rollback, domain, reportOverride)
                        : GateSettlement.SettleInterrupted(projectRoot, state, rollback, domain, reportOverride);
                    break;
                case CodeTransferPhases.RollbackAwaitingCompile:
                case CodeTransferPhases.RollbackCompiling:
                    progress = EvaluateCompilation(projectRoot, state, true, domain, reportOverride);
                    break;
                default:
                    progress = EvaluateCompilation(projectRoot, state, false, domain, reportOverride);
                    break;
            }

            if (progress == GateProgress.Settled)
            {
                Disarm();
            }

            return progress;
        }

        /// <summary>Forgets the session marks and stops watching; called once a gate settles.</summary>
        public static void Disarm()
        {
            SessionState.EraseString(ArmedDomainKey);
            SessionState.EraseString(WaitFromKey);
            SessionState.EraseString(RequestedAtKey);
            StopPolling();
            Unsubscribe();
        }

        public static string DescribeDomain(GateDomain domain, bool batch)
        {
            if (batch)
            {
                return "a command-line run after the editor's startup compilation";
            }

            switch (domain)
            {
                case GateDomain.Writing:
                    return "the domain that wrote the files";
                case GateDomain.NewDomain:
                    return "a new domain loaded after the compilation";
                default:
                    return "a new editor session, after its startup compilation";
            }
        }

        private static GateProgress EvaluateCompilation(string projectRoot, MigrationState state, bool rollback, GateDomain domain, string reportOverride)
        {
            CodeTransferRecord record = state.code;
            bool finishedAfterWrite = record.compileFinishedUtcTicks > 0L && record.compileFinishedUtcTicks >= record.writtenUtcTicks;
            bool compiled = finishedAfterWrite || domain == GateDomain.NewSession ||
                            (domain == GateDomain.NewDomain && GateSettlement.AssembliesRebuiltAfterWrite(projectRoot, record));
            if (compiled)
            {
                if (record.compileMessages.Count > 0 || EditorUtility.scriptCompilationFailed)
                {
                    return GateSettlement.SettleCompileFailed(projectRoot, state, rollback, domain, reportOverride);
                }

                if (!rollback && domain == GateDomain.Writing)
                {
                    return WaitForReload(projectRoot, state);
                }

                return rollback
                    ? GateSettlement.SettleRollback(projectRoot, state, domain, reportOverride)
                    : GateSettlement.SettleTransfer(projectRoot, state, domain, reportOverride);
            }

            if (record.phase == CodeTransferPhases.Unknown)
            {
                return GateProgress.NeedsPerson;
            }

            long now = DateTime.UtcNow.Ticks;
            long waitFrom = Math.Max(record.writtenUtcTicks, ReadTicks(WaitFromKey, 0L));
            if (!record.compilationRequested)
            {
                if (now - waitFrom < TimeoutTicks)
                {
                    return GateProgress.Waiting;
                }

                record.compilationRequested = true;
                SessionState.SetString(RequestedAtKey, now.ToString(CultureInfo.InvariantCulture));
                Save(projectRoot, state);
                Debug.Log("[Quetz] No compilation started within 30 s of the write; requesting one.");
                CompilationPipeline.RequestScriptCompilation();
                return GateProgress.Waiting;
            }

            long requestedAt = ReadTicks(RequestedAtKey, waitFrom);
            if (now - requestedAt < TimeoutTicks)
            {
                return GateProgress.Waiting;
            }

            return GateSettlement.SettleNoCompilation(projectRoot, state, rollback);
        }

        // A clean compilation in the writing domain: the verdict waits for the domain that loads its assemblies.
        private static GateProgress WaitForReload(string projectRoot, MigrationState state)
        {
            CodeTransferRecord record = state.code;
            if (record.phase != CodeTransferPhases.CompiledClean)
            {
                record.phase = CodeTransferPhases.CompiledClean;
                Save(projectRoot, state);
            }

            long finished = record.compileFinishedUtcTicks > 0L ? record.compileFinishedUtcTicks : record.writtenUtcTicks;
            if (!reloadRequested && DateTime.UtcNow.Ticks - finished >= TimeoutTicks)
            {
                // A transfer changes the compiled code, so Unity reloads after it; this only covers a reload that never came.
                reloadRequested = true;
                Debug.Log("[Quetz] The scripts compiled 30 s ago and the domain has not reloaded; requesting a reload.");
                EditorUtility.RequestScriptReload();
            }

            return GateProgress.Waiting;
        }

        private static GateDomain ClassifyDomain()
        {
            string armed = SessionState.GetString(ArmedDomainKey, string.Empty);
            if (armed.Length == 0)
            {
                return GateDomain.NewSession;
            }

            return string.Equals(armed, DomainToken, StringComparison.Ordinal) ? GateDomain.Writing : GateDomain.NewDomain;
        }

        private static void Subscribe()
        {
            if (subscribed)
            {
                return;
            }

            subscribed = true;
            watchedRoot = MigrationContextCapture.ProjectRoot;
            CompilationPipeline.compilationStarted += OnCompilationStarted;
            CompilationPipeline.assemblyCompilationFinished += OnAssemblyCompilationFinished;
            CompilationPipeline.compilationFinished += OnCompilationFinished;
        }

        private static void Unsubscribe()
        {
            if (!subscribed)
            {
                return;
            }

            subscribed = false;
            CompilationPipeline.compilationStarted -= OnCompilationStarted;
            CompilationPipeline.assemblyCompilationFinished -= OnAssemblyCompilationFinished;
            CompilationPipeline.compilationFinished -= OnCompilationFinished;
        }

        private static void StartPolling()
        {
            if (polling)
            {
                return;
            }

            polling = true;
            nextPoll = 0d;
            EditorApplication.update += Poll;
        }

        private static void StopPolling()
        {
            if (!polling)
            {
                return;
            }

            polling = false;
            EditorApplication.update -= Poll;
        }

        private static void Poll()
        {
            double now = EditorApplication.timeSinceStartup;
            if (now < nextPoll)
            {
                return;
            }

            nextPoll = now + PollIntervalSeconds;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || PlayerScriptsCheck.IsRunning)
            {
                return;
            }

            string root = MigrationContextCapture.ProjectRoot;
            List<MigrationFinding> problems = new List<MigrationFinding>();
            if (!MigrationStateStore.TryLoad(root, out MigrationState state, problems))
            {
                LogProblems(problems);
                StopPolling();
                return;
            }

            GateProgress progress = Evaluate(root, state, false, null);
            if (progress == GateProgress.Idle || progress == GateProgress.NeedsPerson)
            {
                StopPolling();
            }
        }

        private static void OnCompilationStarted(object context)
        {
            if (PlayerScriptsCheck.IsRunning)
            {
                return;
            }

            ChangeRecord(record =>
            {
                string next = NextOnStart(record.phase);
                if (next == null)
                {
                    return false;
                }

                record.phase = next;
                record.compileStartedUtcTicks = DateTime.UtcNow.Ticks;
                record.compileFinishedUtcTicks = 0L;
                record.compileMessages.Clear();
                return true;
            });
        }

        private static void OnAssemblyCompilationFinished(string assemblyPath, CompilerMessage[] messages)
        {
            if (PlayerScriptsCheck.IsRunning)
            {
                return;
            }

            List<CompilerMessageRecord> errors = CompileMessages.Errors(assemblyPath, messages);
            if (errors.Count == 0)
            {
                return;
            }

            // Saved at once, so the errors survive an editor that is closed before the compilation ends.
            ChangeRecord(record =>
            {
                if (!IsCompiling(record.phase))
                {
                    return false;
                }

                record.compileMessages.AddRange(errors);
                return true;
            });
        }

        private static void OnCompilationFinished(object context)
        {
            if (PlayerScriptsCheck.IsRunning)
            {
                return;
            }

            ChangeRecord(record =>
            {
                if (!IsCompiling(record.phase))
                {
                    return false;
                }

                record.compileFinishedUtcTicks = DateTime.UtcNow.Ticks;
                if (record.phase == CodeTransferPhases.Compiling && record.compileMessages.Count == 0)
                {
                    record.phase = CodeTransferPhases.CompiledClean;
                }

                return true;
            });
        }

        // The phase a compilation start moves a pending gate to, or null when the gate does not wait for one.
        private static string NextOnStart(string phase)
        {
            switch (phase)
            {
                case CodeTransferPhases.AwaitingCompile:
                case CodeTransferPhases.Compiling:
                case CodeTransferPhases.CompiledClean:
                case CodeTransferPhases.Unknown:
                    return CodeTransferPhases.Compiling;
                case CodeTransferPhases.RollbackAwaitingCompile:
                case CodeTransferPhases.RollbackCompiling:
                    return CodeTransferPhases.RollbackCompiling;
                default:
                    return null;
            }
        }

        private static bool IsCompiling(string phase)
        {
            return phase == CodeTransferPhases.Compiling || phase == CodeTransferPhases.RollbackCompiling;
        }

        private static void ChangeRecord(Func<CodeTransferRecord, bool> change)
        {
            string root = watchedRoot;
            List<MigrationFinding> problems = new List<MigrationFinding>();
            if (!MigrationStateStore.TryLoad(root, out MigrationState state, problems))
            {
                LogProblems(problems);
                return;
            }

            if (change(state.code))
            {
                MigrationStateStore.Save(root, state, problems);
                LogProblems(problems);

                // The gate may have stopped polling to wait for a person (unknown, or a verdict it could not save); a compilation
                // that moves the record is evaluated without one, or a failed compilation, which reloads nothing, would sit at compiling.
                StartPolling();
            }
        }

        private static void Save(string projectRoot, MigrationState state)
        {
            List<MigrationFinding> problems = new List<MigrationFinding>();
            MigrationStateStore.Save(projectRoot, state, problems);
            LogProblems(problems);
        }

        private static long ReadTicks(string key, long fallback)
        {
            return long.TryParse(SessionState.GetString(key, string.Empty), NumberStyles.Integer, CultureInfo.InvariantCulture, out long ticks) ? ticks : fallback;
        }

        private static void LogProblems(List<MigrationFinding> problems)
        {
            foreach (MigrationFinding problem in problems)
            {
                Debug.LogError("[Quetz] " + problem);
            }
        }
    }
}