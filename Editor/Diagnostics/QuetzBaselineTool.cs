using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Activation;
using PD.QuetzInspector.Editor.Editors;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.Utilities;
using UnityEditor;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>
    /// Quetz's side of the baseline, the counterpart of the Odin bridge's tool: the shared job measures Quetz in the same scenarios, frames
    /// and statistics. It reuses the golden master's settings, type walk and forced expansion. Documentation~/Baseline.md explains the modes.
    /// </summary>
    internal sealed class QuetzBaselineTool : BaselineTool
    {
        /// <summary>
        /// The editors Quetz gives an activated object without an editor of its own: QuetzEditor and the two fallbacks that derive from it.
        /// </summary>
        private static readonly string[] defaultEditors =
        {
            TypeNames.Format(typeof(QuetzEditor)),
            TypeNames.Format(typeof(QuetzScriptableObjectFallbackEditor)),
            TypeNames.Format(typeof(QuetzMonoBehaviourFallbackEditor))
        };

        public override string Name => "quetz";

        public override string Version => QuetzFeatures.Version;

        public override InspectorFeatureScanner CreateScanner()
        {
            return QuetzFeatures.CreateScanner();
        }

        public override bool IsExcluded(Type type)
        {
            return QuetzFeatures.IsExcluded(type);
        }

        public override IDisposable ApplySettings(List<GoldenMasterSetting> described)
        {
            // The saved foldouts are Quetz's one per-user state, as persistent context is Odin's: an inspector opened for a measurement starts
            // at the defaults, like the tree over an overlay, whatever the user left open. The recorded settings say the same.
            described.AddRange(QuetzDumpJob.Settings());
            return ExpansionStore.Isolate();
        }

        public override bool IsDefaultEditor(string editorType)
        {
            return Array.IndexOf(defaultEditors, editorType) >= 0;
        }

        public override BaselineTree CreateTree(SerializedObject serializedObject)
        {
            return new QuetzBaselineTree(serializedObject);
        }

        /// <summary>A Quetz tree over an in-memory expansion overlay, as the golden master draws it, so opening it leaves the user's foldouts alone.</summary>
        private sealed class QuetzBaselineTree : BaselineTree
        {
            private readonly ExpansionOverlay overlay = new ExpansionOverlay();
            private readonly List<QuetzProperty> opened = new List<QuetzProperty>();
            private readonly QuetzPropertyTree tree;

            public QuetzBaselineTree(SerializedObject serializedObject)
            {
                tree = new QuetzPropertyTree(serializedObject, overlay);
            }

            public override void Draw()
            {
                tree.Draw();
            }

            public override bool ExpandDrawn()
            {
                return QuetzPropertyRecorder.ExpandDrawn(tree, overlay, opened);
            }

            public override long Signature()
            {
                return QuetzPropertyRecorder.Signature(tree);
            }

            public override void Dispose()
            {
                try
                {
                    QuetzPropertyRecorder.CloseOpened(overlay, opened);
                }
                finally
                {
                    tree.Dispose();
                }
            }
        }
    }

    /// <summary>
    /// Entry points of Quetz's performance baseline and screenshot gallery, measured the way Odin was measured before migration.
    /// Documentation~/Baseline.md explains when and where to run them.
    /// </summary>
    internal static class QuetzBaseline
    {
        /// <summary>
        /// Editor updates a run from the command line waits, drawing nothing, before its first target, so a startup transient of a freshly
        /// opened editor lands on no measured object.
        /// </summary>
        public const float CommandLineIdleSeconds = 5f;

        private const string Menu = "Tools/Quetz/Baseline/";

        [MenuItem(Menu + "Measure Quetz (Selected Assets)")]
        private static void MeasureSelection()
        {
            Start(BaselineOptions.Reference, BaselineLauncher.SelectedPaths());
        }

        [MenuItem(Menu + "Sweep Quetz (Whole Project)")]
        private static void SweepProject()
        {
            Start(BaselineOptions.Sweep, null);
        }

        [MenuItem(Menu + "Gallery of Quetz (Selected Assets)")]
        private static void GallerySelection()
        {
            Start(BaselineOptions.Gallery, BaselineLauncher.SelectedPaths());
        }

        [MenuItem(Menu + "Gallery of Quetz (One Object per Type)")]
        private static void GalleryProject()
        {
            Start(BaselineOptions.Gallery, null);
        }

        [MenuItem(Menu + "Measure Domain Reloads with Quetz")]
        private static void MeasureReloads()
        {
            Start(BaselineOptions.Reloads, null);
        }

        /// <summary>
        /// <c>Unity -projectPath &lt;p&gt; -executeMethod PD.QuetzInspector.Editor.Diagnostics.QuetzBaseline.RunFromCommandLine
        /// -qbMode reference|sweep|gallery|reloads [-qbTargets "a;b"] [-qbTyping &lt;asset path&gt;] [-qbIdle &lt;seconds&gt;] [-qbReloads n]
        /// [-qbGalleryLimit n] [-qbOut &lt;path&gt;] [-qbQuit]</c>. Idles <see cref="CommandLineIdleSeconds"/> unless -qbIdle says otherwise.
        /// </summary>
        public static void RunFromCommandLine()
        {
            BaselineLauncher.RunFromCommandLine(new QuetzBaselineTool(), CommandLineIdleSeconds);
        }

        private static void Start(string mode, IReadOnlyList<string> scope)
        {
            BaselineLauncher.Start(new QuetzBaselineTool(), new BaselineOptions { Mode = mode, Scope = scope }, null, false);
        }
    }
}