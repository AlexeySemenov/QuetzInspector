using PD.QuetzInspector.Migration.Context;
using PD.QuetzInspector.Migration.State;
using PD.QuetzInspector.Migration.Steps;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Migration.Transfer
{
    /// <summary>
    /// Picks up a pending compile gate on every domain load: after the reload a transfer's compilation causes, after an editor
    /// restart, or after a command-line transfer opened in the editor. The check on a domain load is one file-exists call.
    /// </summary>
    [InitializeOnLoad]
    internal static class MigrationResume
    {
        static MigrationResume()
        {
            // Import workers run [InitializeOnLoad] code too, with batch mode set and settings that can be stale.
            if (AssetDatabase.IsAssetImportWorkerProcess())
            {
                return;
            }

            // In batch mode only the migration's command line settles a gate, and its status step does that itself, synchronously,
            // before the editor exits; a build or any other batch run leaves the gate alone.
            if (Application.isBatchMode)
            {
                return;
            }

            if (!MigrationStateStore.Exists(MigrationContextCapture.ProjectRoot))
            {
                return;
            }

            EditorApplication.delayCall += CompileGate.Resume;
            EditorApplication.delayCall += WriteGate.Resume;
            EditorApplication.delayCall += MarkInterrupted;
        }

        // A snapshot or a verify draws across many frames and holds reloads back; one that was running when its domain went away has stopped.
        private static void MarkInterrupted()
        {
            string root = MigrationContextCapture.ProjectRoot;
            if (MigrationStateStore.TryLoad(root, out MigrationState state, new System.Collections.Generic.List<MigrationFinding>()))
            {
                SnapshotStep.MarkInterrupted(root, state);
                VerifyStep.MarkInterrupted(root, state);
            }
        }
    }
}