using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>
    /// Keeps a dump or a baseline from writing to disk. While the host runs a job, its cleanup included, every asset and scene
    /// save is refused, whoever asks for it: a project drawer that heals its value and saves, a change callback the
    /// baseline's edit cycles set off, or Unity itself. On Unity 2022.3 and 6000.3 an empty answer here stops SaveAssets and
    /// SaveAssetIfDirty, and the asset stays dirty (Spikes.md, M10). The job's put-back restores what lives in the target's
    /// own file; anything else stays dirty after the job, and the log names it so it can be reverted.
    /// </summary>
    internal sealed class GoldenMasterSaveGuard : AssetModificationProcessor
    {
        private static readonly HashSet<string> reported = new HashSet<string>();

        /// <summary>How many save requests were refused since the running job started.</summary>
        public static int Refused { get; private set; }

        public static void Reset()
        {
            Refused = 0;
            reported.Clear();
        }

        private static string[] OnWillSaveAssets(string[] paths)
        {
            if (!GoldenMasterHost.IsRunning || paths.Length == 0)
            {
                return paths;
            }

            Refused++;
            foreach (string path in paths)
            {
                // Each file is named once per job; a drawer that saves on every draw would otherwise flood the log.
                if (reported.Add(path))
                {
                    Debug.LogWarning($"[Quetz] A dump or baseline is running, so '{path}' is not saved while it lasts. Later refusals of it are only counted.");
                }
            }

            return Array.Empty<string>();
        }
    }
}