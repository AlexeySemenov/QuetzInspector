using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEditor;

namespace PD.QuetzInspector.Migration.Traces
{
    /// <summary>
    /// The clean-up's only calls into AssetDatabase, kept out of the file logic so a batch-mode apply never touches the editor's
    /// asset database at all.
    /// </summary>
    internal static class TraceAssetDatabase
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void StartEditing()
        {
            AssetDatabase.StartAssetEditing();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void StopEditing()
        {
            AssetDatabase.StopAssetEditing();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Import(string projectPath)
        {
            AssetDatabase.ImportAsset(projectPath, ImportAssetOptions.ForceUpdate);
        }

        /// <summary>Deletes the assets (a folder with its contents) and their '.meta' files; returns the paths it could not delete.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static List<string> Delete(List<string> projectPaths)
        {
            List<string> failed = new List<string>();
            AssetDatabase.DeleteAssets(projectPaths.ToArray(), failed);
            return failed;
        }
    }
}