using PD.QuetzInspector.Editor;
using PD.QuetzInspector.Migration.Context;
using PD.QuetzInspector.Migration.Mapping;
using PD.QuetzInspector.Migration.State;
using UnityEditor.Compilation;

namespace PD.QuetzInspector.Migration.Analysis
{
    /// <summary>Runs Analyze inside the editor: takes the context snapshot and reads the installed package and Odin's documentation. Main thread only.</summary>
    internal static class AnalysisRunner
    {
        public static AnalysisResult Run()
        {
            MigrationContext context = MigrationContextCapture.Capture();
            AnalysisInputs inputs = new AnalysisInputs
            {
                ProjectRoot = context.ProjectRoot,
                ProjectContext = context
            };

            string[] precompiled = CompilationPipeline.GetPrecompiledAssemblyPaths(CompilationPipeline.PrecompiledAssemblySources.UserAssembly);
            inputs.OdinNames = OdinPublicNames.Load(OdinPublicNames.Locate(context.ProjectRoot, precompiled), inputs.SetupFindings);
            inputs.Catalog = AttributeCatalog.Build(typeof(ShowIfAttribute).Assembly, typeof(QuetzEditor).Assembly, inputs.SetupFindings);
            inputs.EditorSurface = QuetzEditorSurface.Build(typeof(QuetzEditor).Assembly, inputs.SetupFindings);
            RewriteMap.Validate(inputs.SetupFindings);
            MigrationStateStore.TryLoad(context.ProjectRoot, out MigrationState state, inputs.SetupFindings);
            inputs.SavedState = state;
            return Analyzer.Run(inputs);
        }
    }
}