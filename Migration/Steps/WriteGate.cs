using System;
using System.Collections.Generic;
using System.Globalization;
using PD.QuetzInspector.Migration.Context;
using PD.QuetzInspector.Migration.State;
using PD.QuetzInspector.Migration.Transfer;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace PD.QuetzInspector.Migration.Steps
{
    /// <summary>One step whose write the <see cref="WriteGate"/> settles.</summary>
    internal sealed class WriteGateSpec
    {
        public WriteGateSpec(string key, Func<MigrationState, IWriteGateRecord> record, Func<string, MigrationState, GateDomain, string, GateProgress> settle)
        {
            Key = key;
            Record = record;
            Settle = settle;
        }

        public string Key { get; }

        public Func<MigrationState, IWriteGateRecord> Record { get; }

        /// <summary>Decides the verdict, writes the report and saves the state: project root, state, domain, report override.</summary>
        public Func<string, MigrationState, GateDomain, string, GateProgress> Settle { get; }
    }

    /// <summary>
    /// The gate of the steps that write after the code transfer: the removal of Odin and the trace cleanup. In the domain that wrote
    /// it records the compilation that follows in state.json; the verdict waits for the domain that loads its result, or for the
    /// next editor session, so a removal is judged without Odin in memory. A write that changes no code settles at once. When no
    /// compilation starts within 30 s it requests one, and after another 60 s it settles, and the step decides.
    /// </summary>
    internal static class WriteGate
    {
        private const string Prefix = "PD.QuetzInspector.Migration.WriteGate.";
        private const double PollIntervalSeconds = 0.5d;

        private static readonly long StartTimeoutTicks = TimeSpan.FromSeconds(30d).Ticks;
        private static readonly long SettleTimeoutTicks = TimeSpan.FromSeconds(90d).Ticks;
        private static readonly string DomainToken = Guid.NewGuid().ToString("N");

        private static WriteGateSpec[] specs;
        private static string watchedRoot;
        private static bool subscribed;
        private static bool polling;
        private static double nextPoll;

        private static WriteGateSpec[] Specs => specs ??= new[] { OdinRemoval.Gate, TraceCleanupStep.Gate };

        public static bool IsPolling => polling;

        /// <summary>Marks this domain as the writer of <paramref name="spec"/>; with <paramref name="watchEditor"/> it records compilations and polls.</summary>
        public static void Arm(WriteGateSpec spec, bool watchEditor)
        {
            SessionState.SetString(Prefix + spec.Key + ".Armed", DomainToken);
            SessionState.EraseString(Prefix + spec.Key + ".Requested");
            if (watchEditor)
            {
                Subscribe();
                StartPolling();
            }
        }

        /// <summary>After a domain load: watches every pending write. Main thread.</summary>
        public static void Resume()
        {
            string root = MigrationContextCapture.ProjectRoot;
            List<MigrationFinding> problems = new List<MigrationFinding>();
            if (!MigrationStateStore.TryLoad(root, out MigrationState state, problems))
            {
                return;
            }

            foreach (WriteGateSpec spec in Specs)
            {
                if (WritePhases.IsPending(spec.Record(state).Phase))
                {
                    Subscribe();
                    StartPolling();
                    return;
                }
            }
        }

        /// <summary>Settles what the editor allows now. The command line passes batch, which runs after the startup compilation.</summary>
        public static GateProgress Evaluate(string projectRoot, MigrationState state, WriteGateSpec spec, bool batch, string reportOverride)
        {
            IWriteGateRecord record = spec.Record(state);
            if (!WritePhases.IsPending(record.Phase))
            {
                return GateProgress.Idle;
            }

            if (!batch && (EditorApplication.isCompiling || EditorApplication.isUpdating || PlayerScriptsCheck.IsRunning))
            {
                return GateProgress.Waiting;
            }

            GateDomain domain = batch ? GateDomain.NewSession : Classify(spec.Key);
            if (domain == GateDomain.Writing && record.Phase == WritePhases.AwaitingReload)
            {
                bool compiled = record.CompileFinishedUtcTicks > 0L && record.CompileFinishedUtcTicks >= record.WrittenUtcTicks;
                long now = DateTime.UtcNow.Ticks;
                if (record.ExpectsCompile && record.CompileMessages.Count == 0 && !EditorUtility.scriptCompilationFailed)
                {
                    if (!compiled)
                    {
                        if (now - record.WrittenUtcTicks < StartTimeoutTicks)
                        {
                            return GateProgress.Waiting;
                        }

                        if (SessionState.GetString(Prefix + spec.Key + ".Requested", string.Empty).Length == 0)
                        {
                            SessionState.SetString(Prefix + spec.Key + ".Requested", now.ToString(CultureInfo.InvariantCulture));
                            Debug.Log("[Quetz] No compilation started within 30 s of the write; requesting one.");
                            CompilationPipeline.RequestScriptCompilation();
                            return GateProgress.Waiting;
                        }

                        if (now - record.WrittenUtcTicks < SettleTimeoutTicks)
                        {
                            return GateProgress.Waiting;
                        }
                    }
                    else if (now - record.CompileFinishedUtcTicks < SettleTimeoutTicks)
                    {
                        // A clean compilation reloads the domain; the verdict waits for it, so it is taken without the old assemblies.
                        if (now - record.CompileFinishedUtcTicks > StartTimeoutTicks && SessionState.GetString(Prefix + spec.Key + ".Reload", string.Empty).Length == 0)
                        {
                            SessionState.SetString(Prefix + spec.Key + ".Reload", "1");
                            EditorUtility.RequestScriptReload();
                        }

                        return GateProgress.Waiting;
                    }
                }
            }

            GateProgress progress = spec.Settle(projectRoot, state, domain, reportOverride);
            if (progress == GateProgress.Settled)
            {
                SessionState.EraseString(Prefix + spec.Key + ".Armed");
                SessionState.EraseString(Prefix + spec.Key + ".Requested");
                SessionState.EraseString(Prefix + spec.Key + ".Reload");
            }

            return progress;
        }

        public static GateDomain Classify(string key)
        {
            string armed = SessionState.GetString(Prefix + key + ".Armed", string.Empty);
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
            CompilationPipeline.assemblyCompilationFinished += OnAssemblyCompilationFinished;
            CompilationPipeline.compilationFinished += OnCompilationFinished;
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
                StopPolling();
                return;
            }

            bool pending = false;
            foreach (WriteGateSpec spec in Specs)
            {
                GateProgress progress = Evaluate(root, state, spec, false, null);
                pending |= progress == GateProgress.Waiting;
                if (progress == GateProgress.Settled && !MigrationStateStore.TryLoad(root, out state, problems))
                {
                    break;
                }
            }

            if (!pending)
            {
                StopPolling();
            }
        }

        private static void OnAssemblyCompilationFinished(string assemblyPath, CompilerMessage[] messages)
        {
            if (PlayerScriptsCheck.IsRunning)
            {
                return;
            }

            List<CompilerMessageRecord> errors = CompileMessages.Errors(assemblyPath, messages);
            if (errors.Count > 0)
            {
                Change(record => record.CompileMessages.AddRange(errors));
            }
        }

        private static void OnCompilationFinished(object context)
        {
            if (PlayerScriptsCheck.IsRunning)
            {
                return;
            }

            long now = DateTime.UtcNow.Ticks;
            Change(record => record.CompileFinishedUtcTicks = now);
        }

        // Applies a change to every write still waiting for its compilation and saves at once, so it survives the reload.
        private static void Change(Action<IWriteGateRecord> change)
        {
            List<MigrationFinding> problems = new List<MigrationFinding>();
            if (!MigrationStateStore.TryLoad(watchedRoot, out MigrationState state, problems))
            {
                return;
            }

            bool changed = false;
            foreach (WriteGateSpec spec in Specs)
            {
                IWriteGateRecord record = spec.Record(state);
                if (record.Phase == WritePhases.AwaitingReload && Classify(spec.Key) == GateDomain.Writing)
                {
                    change(record);
                    changed = true;
                }
            }

            if (changed)
            {
                MigrationStateStore.Save(watchedRoot, state, problems);
                StartPolling();
            }
        }
    }
}