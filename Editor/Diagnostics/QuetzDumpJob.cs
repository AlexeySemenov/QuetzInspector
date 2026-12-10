using System;
using System.Collections.Generic;
using System.Globalization;
using PD.QuetzInspector.Editor.Activation;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Unity;
using PD.QuetzInspector.Editor.Utilities;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>
    /// One Quetz golden-master dump, run frame by frame by <see cref="GoldenMasterHost"/>; it mirrors the Odin dump job line for line.
    /// Every target is drawn twice in a fresh tree: once as it opens by default and once with every drawn foldout forced open, each
    /// until its layout settles. Whatever the drawing marked dirty is put back afterwards, its undo steps dropped first.
    /// </summary>
    internal sealed class QuetzDumpJob
    {
        private const int UnloadInterval = 200;
        private const int MenuRoleCount = 3;

        private readonly GoldenMasterHeader header;
        private readonly GoldenMasterWriter writer;
        private readonly IReadOnlyList<string> scope;
        private readonly bool includeTypeDefaults;
        private readonly Dictionary<Type, HashSet<string>> menuRoles = new Dictionary<Type, HashSet<string>>();
        private readonly GoldenMasterFooter footer = new GoldenMasterFooter();
        private InspectorFeatureScanner scanner;
        private int visited;
        private int total;

        public QuetzDumpJob(GoldenMasterHeader header, GoldenMasterWriter writer, IReadOnlyList<string> scope, bool includeTypeDefaults)
        {
            this.header = header;
            this.writer = writer;
            this.scope = scope;
            this.includeTypeDefaults = includeTypeDefaults;
        }

        public static List<GoldenMasterSetting> Settings()
        {
            return new List<GoldenMasterSetting>
            {
                Setting("Quetz.ShowScriptField", "true"),
                Setting("Quetz.ExpandFoldoutByDefault", "false"),
                Setting("Quetz.ExpansionPersistence", "overlay"),
                Setting("Quetz.FoldoutAnimation", "none"),
                Setting("Quetz.UnityInternalsDegraded", UnityInternals.IsDegraded ? "true" : "false"),
                Setting("Quetz.CanSkipDecorators", UnityInternals.CanSkipDecorators ? "true" : "false")
            };
        }

        public IEnumerator<GoldenMasterFrame> Run()
        {
            footer.cancelled = true;
            try
            {
                header.settings = Settings();
                writer.Write(header);
                scanner = QuetzFeatures.CreateScanner();
                GoldenMasterHost.ReportProgress("Collecting targets", 0f);
                yield return null;
                GoldenMasterPlan plan = GoldenMasterTargets.Build(scanner, QuetzFeatures.IsExcluded, scope, includeTypeDefaults);
                total = plan.AssetTargets.Count + plan.ScenePaths.Count + plan.Pairs.Count + plan.TypeDefaults.Count;

                foreach (GoldenMasterTarget target in plan.AssetTargets)
                {
                    if (GoldenMasterHost.IsCancelRequested)
                    {
                        yield break;
                    }

                    foreach (GoldenMasterFrame frame in DumpTarget(target, default))
                    {
                        yield return frame;
                    }
                }

                foreach (string scenePath in plan.ScenePaths)
                {
                    if (GoldenMasterHost.IsCancelRequested)
                    {
                        yield break;
                    }

                    foreach (GoldenMasterFrame frame in DumpScene(scenePath))
                    {
                        yield return frame;
                    }
                }

                List<GoldenMasterTarget> rest = new List<GoldenMasterTarget>(plan.Pairs);
                rest.AddRange(plan.TypeDefaults);
                foreach (GoldenMasterTarget target in rest)
                {
                    if (GoldenMasterHost.IsCancelRequested)
                    {
                        yield break;
                    }

                    foreach (GoldenMasterFrame frame in DumpTarget(target, default))
                    {
                        yield return frame;
                    }
                }

                foreach (GoldenMasterCensusRecord record in plan.Census)
                {
                    writer.Write(record);
                }

                footer.census = plan.Census.Count;
                footer.cancelled = GoldenMasterHost.IsCancelRequested;
            }
            finally
            {
                try
                {
                    writer.Write(footer);
                }
                finally
                {
                    writer.Dispose();
                    Debug.Log($"[Quetz] Quetz golden master {(footer.cancelled ? "cancelled" : "written")}: {writer.Path} " +
                        $"({footer.entries.ToString(CultureInfo.InvariantCulture)} entries, {footer.errors.ToString(CultureInfo.InvariantCulture)} errors, " +
                        $"{footer.dirtied.ToString(CultureInfo.InvariantCulture)} dirtied, {footer.wasDirty.ToString(CultureInfo.InvariantCulture)} already dirty, " +
                        $"{footer.unsettled.ToString(CultureInfo.InvariantCulture)} unsettled, {footer.census.ToString(CultureInfo.InvariantCulture)} census types).");
                }
            }
        }

        private static GoldenMasterSetting Setting(string name, string value)
        {
            return new GoldenMasterSetting { name = name, value = value };
        }

        private IEnumerable<GoldenMasterFrame> DumpScene(string scenePath)
        {
            visited++;
            bool wasInHierarchy = IsInHierarchy(scenePath, out Scene scene);
            bool opened = false;
            if (!wasInHierarchy || !scene.isLoaded)
            {
                scene = OpenScene(scenePath);
                opened = scene.IsValid();
            }

            if (!scene.IsValid() || !scene.isLoaded)
            {
                yield break;
            }

            try
            {
                foreach (GoldenMasterTarget target in GoldenMasterTargets.CollectSceneTargets(scene, scanner, QuetzFeatures.IsExcluded))
                {
                    if (GoldenMasterHost.IsCancelRequested)
                    {
                        yield break;
                    }

                    foreach (GoldenMasterFrame frame in DumpTarget(target, scene))
                    {
                        yield return frame;
                    }
                }
            }
            finally
            {
                if (opened)
                {
                    // A scene that was in the Hierarchy unloaded goes back to unloaded; one the dump added is removed.
                    EditorSceneManager.CloseScene(scene, !wasInHierarchy);
                }
                else if (scene.isDirty)
                {
                    Debug.LogWarning($"[Quetz] Drawing the open scene '{scenePath}' marked it dirty; revert it rather than saving it.");
                }
            }
        }

        private IEnumerable<GoldenMasterFrame> DumpTarget(GoldenMasterTarget target, Scene scene)
        {
            visited++;
            GoldenMasterHost.ReportProgress(target.Key, total > 0 ? 0.1f + 0.9f * visited / total : 1f);
            if (visited % UnloadInterval == 0)
            {
                EditorUtility.UnloadUnusedAssetsImmediate();
            }

            GoldenMasterEntry entry = new GoldenMasterEntry { key = target.Key, kind = target.Kind, type = TypeNames.Format(target.Type) };
            Object[] objects = GoldenMasterTargets.Resolve(target, scene);
            GoldenMasterDirtySnapshot snapshot = null;
            try
            {
                if (objects == null)
                {
                    entry.error = target.Kind == GoldenMasterKinds.TypeDefault ? "A default instance could not be created." : "The target no longer resolves.";
                }
                else
                {
                    entry.targetCount = objects.Length;
                    entry.editorType = EditorTypeResolver.Resolve(objects);
                    // A freshly created default is always dirty, and nothing it dirties outlives it.
                    snapshot = target.Kind == GoldenMasterKinds.TypeDefault ? null : GoldenMasterDirtySnapshot.Take(target, objects);
                    entry.wasDirty = snapshot != null && snapshot.WasDirty;
                    HashSet<string> roles = MenuRolesFor(target);
                    foreach (GoldenMasterFrame frame in DrawPass(objects, false, entry.properties, entry, null))
                    {
                        yield return frame;
                    }

                    foreach (GoldenMasterFrame frame in DrawPass(objects, true, entry.expanded, entry, roles))
                    {
                        yield return frame;
                    }
                }
            }
            finally
            {
                if (snapshot != null)
                {
                    entry.dirtied = snapshot.RevertChanges(entry.notes, true);
                }

                GoldenMasterTargets.DestroyDefaults(target, objects);
                footer.entries++;
                footer.errors += entry.error != null ? 1 : 0;
                footer.dirtied += entry.dirtied ? 1 : 0;
                footer.wasDirty += entry.wasDirty ? 1 : 0;
                writer.Write(entry);
            }
        }

        private HashSet<string> MenuRolesFor(GoldenMasterTarget target)
        {
            if (target.Kind == GoldenMasterKinds.Pair || target.Kind == GoldenMasterKinds.TypeDefault)
            {
                return null;
            }

            if (!menuRoles.TryGetValue(target.Type, out HashSet<string> roles))
            {
                roles = new HashSet<string>();
                menuRoles.Add(target.Type, roles);
            }

            return roles.Count < MenuRoleCount ? roles : null;
        }

        private IEnumerable<GoldenMasterFrame> DrawPass(Object[] objects, bool expandAll, List<GoldenMasterProperty> output, GoldenMasterEntry entry,
            HashSet<string> menuRolesToCapture)
        {
            QuetzDrawPass pass = new QuetzDrawPass(objects, expandAll);
            try
            {
                foreach (GoldenMasterFrame frame in pass.Run())
                {
                    yield return frame;
                }

                if (pass.Error != null)
                {
                    entry.error = $"{pass.Error.GetType().Name}: {pass.Error.Message}";
                }
                else if (pass.TimedOut)
                {
                    entry.error = $"The {pass.PassName} pass timed out waiting for a repaint.";
                }
                else if (pass.Failure != null)
                {
                    entry.error = pass.Failure;
                }
                else if (!pass.Settled && !GoldenMasterHost.IsCancelRequested && entry.error == null)
                {
                    footer.unsettled++;
                    entry.notes.Add($"The {pass.PassName} pass did not settle within {pass.MaxFrames.ToString(CultureInfo.InvariantCulture)} frames.");
                }

                Collect(pass, output, expandAll, menuRolesToCapture, entry);
            }
            finally
            {
                pass.Release();
            }
        }

        private static void Collect(QuetzDrawPass pass, List<GoldenMasterProperty> output, bool expandAll, HashSet<string> menuRolesToCapture,
            GoldenMasterEntry entry)
        {
            if (pass.Tree == null)
            {
                return;
            }

            try
            {
                QuetzPropertyRecorder.Record(pass.Tree, output);
                if (expandAll)
                {
                    int noEffect = QuetzPropertyRecorder.CountOpenWithoutDrawnChildren(pass.Tree);
                    if (noEffect > 0)
                    {
                        entry.notes.Add($"{noEffect.ToString(CultureInfo.InvariantCulture)} forced expansion(s) drew no child.");
                    }
                }

                if (menuRolesToCapture != null)
                {
                    QuetzPropertyRecorder.RecordContextMenus(pass.Tree, entry, menuRolesToCapture);
                }
            }
            catch (Exception exception) when (!InvokeGuard.IsExitGui(exception))
            {
                // Recording reads project values; a failure leaves the entry with what was read so far.
                entry.error = InvokeGuard.Describe(exception);
            }
        }

        private static bool IsInHierarchy(string scenePath, out Scene scene)
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene candidate = SceneManager.GetSceneAt(i);
                if (candidate.path == scenePath)
                {
                    scene = candidate;
                    return true;
                }
            }

            scene = default;
            return false;
        }

        private static Scene OpenScene(string scenePath)
        {
            try
            {
                return EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException)
            {
                Debug.LogWarning($"[Quetz] Cannot open the scene '{scenePath}': {exception.Message}");
                return default;
            }
        }
    }
}