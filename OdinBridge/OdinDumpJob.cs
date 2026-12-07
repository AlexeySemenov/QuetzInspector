using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Activation;
using PD.QuetzInspector.Editor.Diagnostics;
using PD.QuetzInspector.Editor.Utilities;
using Sirenix.OdinInspector.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.OdinBridge
{
    /// <summary>
    /// One Odin golden-master dump, run frame by frame by <see cref="GoldenMasterHost"/>. Every target is drawn twice in a fresh
    /// PropertyTree: once as it opens by default and once with every drawn foldout forced open, each until its layout settles.
    /// Whatever the drawing marked dirty is put back afterwards: assets are unloaded so they reload from disk, prefab objects
    /// lose their dirty flag, and scenes the dump opened are closed without saving.
    /// </summary>
    internal sealed class OdinDumpJob
    {
        private const int MinFrames = 2;
        private const int MaxDefaultFrames = 6;
        private const int MaxExpandedFrames = 24;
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

        public OdinDumpJob(GoldenMasterHeader header, GoldenMasterWriter writer, IReadOnlyList<string> scope, bool includeTypeDefaults)
        {
            this.header = header;
            this.writer = writer;
            this.scope = scope;
            this.includeTypeDefaults = includeTypeDefaults;
        }

        public IEnumerator<GoldenMasterFrame> Run()
        {
            OdinDumpSettings settings = OdinDumpSettings.Apply();
            OdinLabelProbe.Activate();
            footer.cancelled = true;
            try
            {
                header.settings = settings.Describe();
                writer.Write(header);
                scanner = OdinFeatures.CreateScanner();
                GoldenMasterHost.ReportProgress("Collecting targets", 0f);
                yield return null;
                GoldenMasterPlan plan = GoldenMasterTargets.Build(scanner, OdinFeatures.IsExcluded, scope, includeTypeDefaults);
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
                // The per-user Odin settings come back first, whatever happens to the file afterwards.
                try
                {
                    OdinLabelProbe.Deactivate();
                    settings.Restore();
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
                        Debug.Log($"[Quetz] Odin golden master {(footer.cancelled ? "cancelled" : "written")}: {writer.Path} " +
                            $"({footer.entries} entries, {footer.errors} errors, {footer.dirtied} dirtied, {footer.wasDirty} already dirty, " +
                            $"{footer.unsettled} unsettled, {footer.census} census types).");
                    }
                }
            }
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
                foreach (GoldenMasterTarget target in GoldenMasterTargets.CollectSceneTargets(scene, scanner, OdinFeatures.IsExcluded))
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
            DirtySnapshot snapshot = null;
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
                    snapshot = target.Kind == GoldenMasterKinds.TypeDefault ? null : DirtySnapshot.Take(target, objects);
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
                    entry.dirtied = snapshot.RevertChanges(entry.notes);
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
            SerializedObject serializedObject = new SerializedObject(objects);
            PropertyTree tree = CreateTree(serializedObject, entry);
            if (tree == null)
            {
                serializedObject.Dispose();
                yield break;
            }

            string passName = expandAll ? "expanded" : "default";
            List<InspectorProperty> opened = new List<InspectorProperty>();
            GoldenMasterFrame frame = new GoldenMasterFrame { Draw = () => tree.Draw(false) };
            try
            {
                OdinLabelProbe.Observe(tree);
                long previousSignature = 0;
                bool settled = false;
                int maxFrames = expandAll ? MaxExpandedFrames : MaxDefaultFrames;
                for (int i = 0; i < maxFrames && !settled; i++)
                {
                    yield return frame;
                    if (frame.Error != null || frame.TimedOut || GoldenMasterHost.IsCancelRequested)
                    {
                        break;
                    }

                    bool lastFrame = i + 1 >= maxFrames;
                    if (!AfterFrame(tree, expandAll && !lastFrame, opened, ref previousSignature, i + 1 >= MinFrames, entry, out settled))
                    {
                        break;
                    }
                }

                if (frame.Error != null)
                {
                    entry.error = $"{frame.Error.GetType().Name}: {frame.Error.Message}";
                }
                else if (frame.TimedOut)
                {
                    entry.error = $"The {passName} pass timed out waiting for a repaint.";
                }
                else if (!settled && !GoldenMasterHost.IsCancelRequested && entry.error == null)
                {
                    footer.unsettled++;
                    entry.notes.Add($"The {passName} pass did not settle within {maxFrames} frames.");
                }

                Collect(tree, output, expandAll, menuRolesToCapture, entry);
            }
            finally
            {
                CloseQuietly(tree, opened, entry);
                serializedObject.Dispose();
            }
        }

        /// <summary>Post-frame work outside the GUI pass; false ends the pass after recording why on the entry.</summary>
        private static bool AfterFrame(PropertyTree tree, bool expand, List<InspectorProperty> opened, ref long previousSignature, bool canSettle,
            GoldenMasterEntry entry, out bool settled)
        {
            settled = false;
            try
            {
                bool expanded = expand && OdinPropertyRecorder.ExpandDrawn(tree, opened);
                long signature = OdinPropertyRecorder.Signature(tree);
                settled = canSettle && !expanded && signature == previousSignature;
                previousSignature = signature;
                return true;
            }
            catch (Exception exception)
            {
                // Odin and project code run while children and states are read; a failure ends this pass, not the dump.
                entry.error = $"{exception.GetType().Name}: {exception.Message}";
                return false;
            }
        }

        private static void Collect(PropertyTree tree, List<GoldenMasterProperty> output, bool expandAll, HashSet<string> menuRolesToCapture,
            GoldenMasterEntry entry)
        {
            try
            {
                OdinPropertyRecorder.Record(tree, output);
                if (expandAll)
                {
                    int noEffect = OdinPropertyRecorder.CountOpenWithoutDrawnChildren(tree);
                    if (noEffect > 0)
                    {
                        entry.notes.Add($"{noEffect} forced expansion(s) drew no child.");
                    }
                }

                if (menuRolesToCapture != null)
                {
                    OdinPropertyRecorder.RecordContextMenus(tree, entry, menuRolesToCapture);
                }
            }
            catch (Exception exception)
            {
                // Recording reads Odin and project state; a failure leaves the entry with what was read so far.
                entry.error = $"{exception.GetType().Name}: {exception.Message}";
            }
        }

        private static void CloseQuietly(PropertyTree tree, List<InspectorProperty> opened, GoldenMasterEntry entry)
        {
            try
            {
                OdinPropertyRecorder.CloseOpened(opened);
                (tree as IDisposable)?.Dispose();
            }
            catch (Exception exception)
            {
                // Odin owns the tree; a failure while releasing it is recorded and the dump goes on.
                entry.notes.Add($"Releasing the tree failed: {exception.GetType().Name}: {exception.Message}");
            }
        }

        private static PropertyTree CreateTree(SerializedObject serializedObject, GoldenMasterEntry entry)
        {
            try
            {
                PropertyTree tree = PropertyTree.Create(serializedObject);
                tree.DrawMonoScriptObjectField = GeneralDrawerConfig.Instance.ShowMonoScriptInEditor;
                tree.UpdateTree();
                return tree;
            }
            catch (Exception exception)
            {
                // Odin cannot build a tree for this object; the entry records why and the dump goes on.
                entry.error = $"{exception.GetType().Name}: {exception.Message}";
                return null;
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
            catch (Exception exception)
            {
                Debug.LogWarning($"[Quetz] Cannot open the scene '{scenePath}': {exception.Message}");
                return default;
            }
        }

        /// <summary>
        /// The dirty state of every object in the files a target lives in, taken before drawing. Afterwards, an object whose
        /// dirty count moved is put back: assets are unloaded so they reload from disk, prefab and scene objects lose their dirty
        /// flag so nothing saves what the drawing changed.
        /// </summary>
        private sealed class DirtySnapshot
        {
            private readonly Dictionary<Object, int> counts = new Dictionary<Object, int>();

            public bool WasDirty { get; private set; }

            public static DirtySnapshot Take(GoldenMasterTarget target, Object[] objects)
            {
                DirtySnapshot snapshot = new DirtySnapshot();
                foreach (Object item in objects)
                {
                    snapshot.WasDirty |= item != null && EditorUtility.IsDirty(item);
                    snapshot.Add(item);
                }

                if (target.Kind != GoldenMasterKinds.SceneComponent)
                {
                    foreach (Object item in objects)
                    {
                        string path = item != null ? AssetDatabase.GetAssetPath(item) : null;
                        if (!string.IsNullOrEmpty(path))
                        {
                            foreach (Object sibling in AssetDatabase.LoadAllAssetsAtPath(path))
                            {
                                snapshot.Add(sibling);
                            }
                        }
                    }
                }

                return snapshot;
            }

            /// <summary>Puts back what moved; true when the drawing dirtied anything.</summary>
            public bool RevertChanges(List<string> notes)
            {
                bool dirtied = false;
                foreach (KeyValuePair<Object, int> pair in counts)
                {
                    Object item = pair.Key;
                    if (item == null || EditorUtility.GetDirtyCount(item) == pair.Value)
                    {
                        continue;
                    }

                    dirtied = true;
                    if (EditorUtility.IsPersistent(item) && !(item is GameObject) && !(item is Component))
                    {
                        notes.Add($"Drawing dirtied the asset '{item.name}'; it was unloaded to reload from disk.");
                        Resources.UnloadAsset(item);
                    }
                    else
                    {
                        notes.Add($"Drawing dirtied '{item.name}' ({item.GetType().Name}); its dirty flag was cleared.");
                        EditorUtility.ClearDirty(item);
                    }
                }

                return dirtied;
            }

            private void Add(Object item)
            {
                if (item != null && !counts.ContainsKey(item))
                {
                    counts.Add(item, EditorUtility.GetDirtyCount(item));
                }
            }
        }
    }
}