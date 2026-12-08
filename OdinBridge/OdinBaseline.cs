using System.Collections.Generic;
using PD.QuetzInspector.Editor.Diagnostics;
using UnityEditor;

namespace PD.QuetzInspector.OdinBridge
{
    /// <summary>
    /// Entry points of Odin's performance baseline and screenshot gallery: what drawing with Odin costs today, measured the way
    /// Quetz will be measured after migration. Documentation~/Baseline.md explains when and where to run them.
    /// </summary>
    internal static class OdinBaseline
    {
        private const string Menu = "Tools/Quetz/Baseline/";

        [MenuItem(Menu + "Measure Odin (Selected Assets)")]
        private static void MeasureSelection()
        {
            Start(BaselineOptions.Reference, BaselineLauncher.SelectedPaths());
        }

        [MenuItem(Menu + "Sweep Odin (Whole Project)")]
        private static void SweepProject()
        {
            Start(BaselineOptions.Sweep, null);
        }

        [MenuItem(Menu + "Gallery of Odin (Selected Assets)")]
        private static void GallerySelection()
        {
            Start(BaselineOptions.Gallery, BaselineLauncher.SelectedPaths());
        }

        [MenuItem(Menu + "Gallery of Odin (One Object per Type)")]
        private static void GalleryProject()
        {
            Start(BaselineOptions.Gallery, null);
        }

        [MenuItem(Menu + "Measure Domain Reloads with Odin")]
        private static void MeasureReloads()
        {
            Start(BaselineOptions.Reloads, null);
        }

        /// <summary>
        /// <c>Unity -projectPath &lt;p&gt; -executeMethod PD.QuetzInspector.OdinBridge.OdinBaseline.RunFromCommandLine
        /// -qbMode reference|sweep|gallery|reloads [-qbTargets "a;b"] [-qbReloads n] [-qbGalleryLimit n] [-qbOut &lt;path&gt;] [-qbQuit]</c>.
        /// </summary>
        public static void RunFromCommandLine()
        {
            BaselineLauncher.RunFromCommandLine(new OdinBaselineTool());
        }

        private static void Start(string mode, IReadOnlyList<string> scope)
        {
            BaselineLauncher.Start(new OdinBaselineTool(), new BaselineOptions { Mode = mode, Scope = scope }, null, false);
        }
    }
}