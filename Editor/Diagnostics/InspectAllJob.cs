using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using PD.QuetzInspector.Editor.Activation;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Utilities;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>What InspectAll saw while drawing one target: the editor Unity would pick, console errors, writes and dirty state.</summary>
    internal sealed class InspectAllTarget
    {
        public string Key;
        public string Kind;
        public string Type;
        public string EditorType;
        public string EditorKind;
        public bool EditorWrong;
        public string Error;
        public string DrawFailure;
        public bool Settled = true;
        public bool Dirtied;
        public string Heal;
        public bool SceneDirtied;
        public int ConsoleErrors;
        public int Modifications;
        public int ChangeEvents;
        public int RefusedSaves;
        public string FallbackGui;
        public readonly List<string> Notes = new List<string>();
    }

    /// <summary>The fallback-editor check of one census type: which editor Unity would pick and, for a Quetz fallback, its UI Toolkit root.</summary>
    internal sealed class InspectAllCensusCheck
    {
        public string Type;
        public string Sample;
        public string EditorType;
        public string Outcome;
        public bool Failed;
    }

    /// <summary>The expected heals of an InspectAll run: <c>Q28 &lt;TAB&gt; key-or-type glob &lt;TAB&gt; note</c> per line, <c>#</c> comments.</summary>
    internal sealed class InspectAllHeals
    {
        private readonly List<KeyValuePair<Regex, string>> rules = new List<KeyValuePair<Regex, string>>();

        public readonly List<string> Errors = new List<string>();

        public static InspectAllHeals Load(string path)
        {
            InspectAllHeals heals = new InspectAllHeals();
            if (string.IsNullOrEmpty(path))
            {
                return heals;
            }

            string[] lines;
            try
            {
                lines = File.ReadAllLines(path, Encoding.UTF8);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException ||
                exception is NotSupportedException)
            {
                heals.Errors.Add($"cannot read {path}: {exception.Message}");
                return heals;
            }

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Trim().Length == 0 || line.TrimStart().StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                string[] parts = line.Split('\t');
                if (parts.Length < 2 || parts[0] != "Q28" || parts[1].Length == 0)
                {
                    heals.Errors.Add($"line {(i + 1).ToString(CultureInfo.InvariantCulture)}: expected 'Q28<TAB>key-or-type glob<TAB>note'");
                    continue;
                }

                heals.rules.Add(new KeyValuePair<Regex, string>(GoldenMasterAllowlist.Glob(parts[1]), parts[1]));
            }

            return heals;
        }

        /// <summary>The glob that names the target as an expected heal, or null.</summary>
        public string Match(string key, string type)
        {
            foreach (KeyValuePair<Regex, string> rule in rules)
            {
                if (rule.Key.IsMatch(key ?? string.Empty) || rule.Key.IsMatch(type ?? string.Empty))
                {
                    return rule.Value;
                }
            }

            return null;
        }
    }

    /// <summary>
    /// InspectAll, run frame by frame by <see cref="GoldenMasterHost"/>: every activated target of the golden-master plan, type
    /// defaults and collection entries included, is drawn by a Quetz tree in a default and a forced-expanded pass, exactly as the dump draws
    /// it, while the console, Undo's modification stream, object change events, refused saves and dirty counts are watched. It never
    /// creates a project editor: only the package's own fallback editors are created, once per activated type and once per census type,
    /// to check what their CreateInspectorGUI returns. Whatever the drawing dirtied is put back as the dump does.
    /// </summary>
    internal sealed class InspectAllJob
    {
        private const int UnloadInterval = 200;
        private const string BetweenTargets = "(between targets)";

        private readonly IReadOnlyList<string> scope;
        private readonly bool includeTypeDefaults;
        private readonly InspectAllHeals heals;
        private readonly List<InspectAllTarget> targets = new List<InspectAllTarget>();
        private readonly List<InspectAllCensusCheck> census = new List<InspectAllCensusCheck>();
        private readonly List<string> consoleMessages = new List<string>();
        private readonly HashSet<Type> checkedFallbacks = new HashSet<Type>();
        private const int SceneSettleFrames = 2;

        private readonly List<string> dirtyAssets = new List<string>();
        private readonly HashSet<string> seenDirty = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> dirtyBeforeRun = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> dirtiedByOpening = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> dirtiedOtherwise = new HashSet<string>(StringComparer.Ordinal);
        private readonly GoldenMasterTypeIndex types = new GoldenMasterTypeIndex();
        private readonly HashSet<string> loggedKeys = new HashSet<string>(StringComparer.Ordinal);
        private InspectorFeatureScanner scanner;
        private InspectAllTarget current;
        private int visited;
        private int total;

        public InspectAllJob(IReadOnlyList<string> scope, bool includeTypeDefaults, InspectAllHeals heals)
        {
            this.scope = scope;
            this.includeTypeDefaults = includeTypeDefaults;
            this.heals = heals;
        }

        public IReadOnlyList<InspectAllTarget> Targets => targets;

        public IReadOnlyList<InspectAllCensusCheck> Census => census;

        /// <summary>Console errors, asserts and exceptions, each prefixed with the target that was drawing.</summary>
        public IReadOnlyList<string> ConsoleMessages => consoleMessages;

        /// <summary>
        /// Persistent objects (assets, prefab contents) found dirty after a phase of the run that were not dirty when it started, as
        /// "phase: path (type)": what the closing save writes, so a changed file can be traced to a phase.
        /// </summary>
        public IReadOnlyList<string> DirtyAssets => dirtyAssets;

        /// <summary>
        /// Why a file may have changed without the drawing touching it: "dirty before the run" when every object of it that was dirty
        /// was already dirty when the run started, "opening a scene" when each was first found dirty right after the run opened a scene and
        /// before any target in it was drawn (a dynamic font atlas filling up as the scene's text renders); otherwise null.
        /// </summary>
        public string EnvironmentReason(string path)
        {
            if (dirtiedOtherwise.Contains(path))
            {
                return null;
            }

            if (dirtiedByOpening.Contains(path))
            {
                return "opening a scene";
            }

            return dirtyBeforeRun.Contains(path) ? "dirty before the run" : null;
        }

        /// <summary>Console errors logged while no target was drawing.</summary>
        public int UnattributedErrors { get; private set; }

        public bool Completed { get; private set; }

        public IEnumerator<GoldenMasterFrame> Run()
        {
            Application.logMessageReceived += OnLog;
            Undo.postprocessModifications += OnModifications;
            ObjectChangeEvents.changesPublished += OnChangesPublished;
            try
            {
                scanner = QuetzFeatures.CreateScanner();
                SweepDirty(null, false);
                GoldenMasterHost.ReportProgress("Collecting targets", 0f);
                yield return null;
                GoldenMasterPlan plan = GoldenMasterTargets.Build(scanner, QuetzFeatures.IsExcluded, scope, includeTypeDefaults);
                total = plan.AssetTargets.Count + plan.ScenePaths.Count + plan.Pairs.Count + plan.TypeDefaults.Count + plan.Census.Count;
                foreach (GoldenMasterTarget target in plan.AssetTargets)
                {
                    if (GoldenMasterHost.IsCancelRequested)
                    {
                        yield break;
                    }

                    foreach (GoldenMasterFrame frame in InspectTarget(target, default))
                    {
                        yield return frame;
                    }
                }

                SweepDirty("assets and prefabs", false);
                foreach (string scenePath in plan.ScenePaths)
                {
                    if (GoldenMasterHost.IsCancelRequested)
                    {
                        yield break;
                    }

                    foreach (GoldenMasterFrame frame in InspectScene(scenePath))
                    {
                        yield return frame;
                    }
                }

                SweepDirty("scenes", false);

                List<GoldenMasterTarget> rest = new List<GoldenMasterTarget>(plan.Pairs);
                rest.AddRange(plan.TypeDefaults);
                foreach (GoldenMasterTarget target in rest)
                {
                    if (GoldenMasterHost.IsCancelRequested)
                    {
                        yield break;
                    }

                    foreach (GoldenMasterFrame frame in InspectTarget(target, default))
                    {
                        yield return frame;
                    }
                }

                SweepDirty("pairs and type defaults", false);
                foreach (GoldenMasterCensusRecord record in plan.Census)
                {
                    if (GoldenMasterHost.IsCancelRequested)
                    {
                        yield break;
                    }

                    visited++;
                    GoldenMasterHost.ReportProgress("Census " + record.type, Progress());
                    plan.CensusSamples.TryGetValue(record.type, out string sample);
                    ForgetLoggedFaults();
                    CheckCensusType(record.type, sample);
                }

                SweepDirty("census", false);
                Completed = !GoldenMasterHost.IsCancelRequested;
            }
            finally
            {
                current = null;
                Application.logMessageReceived -= OnLog;
                Undo.postprocessModifications -= OnModifications;
                ObjectChangeEvents.changesPublished -= OnChangesPublished;

                // Afterwards the session stays quiet about every failure it has reported, before the run or during it.
                InvokeGuard.RememberLogged(loggedKeys);
            }
        }

        /// <summary>
        /// InvokeGuard logs a failure of project code (a getter, a condition, a user drawer) once per key per domain, and the console is how
        /// a run sees it. Forgetting the logged keys before each target makes every target log its own failures, whether this session,
        /// an earlier run or an earlier target of the same type logged them already.
        /// </summary>
        private void ForgetLoggedFaults()
        {
            InvokeGuard.ForgetLogged(loggedKeys);
        }

        /// <summary>
        /// Lists persistent objects that are dirty now and were not before; the first sweep (a null phase) only records what was dirty before
        /// the run. <paramref name="opening"/> marks a sweep taken right after opening a scene, before any of its targets was drawn.
        /// </summary>
        private void SweepDirty(string phase, bool opening)
        {
            foreach (Object item in Resources.FindObjectsOfTypeAll<Object>())
            {
                if (item == null || !EditorUtility.IsPersistent(item) || !EditorUtility.IsDirty(item))
                {
                    continue;
                }

                string path = AssetDatabase.GetAssetPath(item);
                string entry = $"{path} ({item.GetType().Name} '{item.name}')";
                if (!seenDirty.Add(entry))
                {
                    continue;
                }

                if (phase == null)
                {
                    dirtyBeforeRun.Add(path);
                    continue;
                }

                dirtyAssets.Add($"{phase}: {entry}");
                (opening ? dirtiedByOpening : dirtiedOtherwise).Add(path);
            }
        }

        private float Progress()
        {
            return total > 0 ? 0.1f + 0.9f * visited / total : 1f;
        }

        private IEnumerable<GoldenMasterFrame> InspectScene(string scenePath)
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
                if (opened)
                {
                    // Let the scene's own components render before any target is drawn, so what opening it dirties is told apart.
                    GoldenMasterFrame settle = new GoldenMasterFrame { Draw = () => { } };
                    for (int i = 0; i < SceneSettleFrames; i++)
                    {
                        yield return settle;
                    }

                    SweepDirty("opening " + scenePath, true);
                }

                foreach (GoldenMasterTarget target in GoldenMasterTargets.CollectSceneTargets(scene, scanner, QuetzFeatures.IsExcluded))
                {
                    if (GoldenMasterHost.IsCancelRequested)
                    {
                        yield break;
                    }

                    foreach (GoldenMasterFrame frame in InspectTarget(target, scene))
                    {
                        yield return frame;
                    }
                }
            }
            finally
            {
                if (opened)
                {
                    // Removing the scene discards whatever drawing changed in it.
                    EditorSceneManager.CloseScene(scene, !wasInHierarchy);
                }
                else if (scene.isDirty)
                {
                    Debug.LogWarning($"[Quetz] Inspect All marked the open scene '{scenePath}' dirty; revert it rather than saving it.");
                }
            }
        }

        private IEnumerable<GoldenMasterFrame> InspectTarget(GoldenMasterTarget target, Scene scene)
        {
            visited++;
            GoldenMasterHost.ReportProgress(target.Key, Progress());
            if (visited % UnloadInterval == 0)
            {
                EditorUtility.UnloadUnusedAssetsImmediate();
            }

            InspectAllTarget record = new InspectAllTarget { Key = target.Key, Kind = target.Kind, Type = TypeNames.Format(target.Type) };
            targets.Add(record);
            current = record;
            ForgetLoggedFaults();
            Object[] objects = GoldenMasterTargets.Resolve(target, scene);
            GoldenMasterDirtySnapshot snapshot = null;
            bool sceneWasDirty = scene.IsValid() && scene.isDirty;
            int refusedBefore = GoldenMasterSaveGuard.Refused;
            try
            {
                if (objects == null)
                {
                    record.Error = target.Kind == GoldenMasterKinds.TypeDefault ? "A default instance could not be created." : "The target no longer resolves.";
                    yield break;
                }

                CheckEditor(record, objects);
                snapshot = target.Kind == GoldenMasterKinds.TypeDefault ? null : GoldenMasterDirtySnapshot.Take(target, objects);
                foreach (bool expandAll in new[] { false, true })
                {
                    QuetzDrawPass pass = new QuetzDrawPass(objects, expandAll);
                    try
                    {
                        foreach (GoldenMasterFrame frame in pass.Run())
                        {
                            yield return frame;
                        }

                        RecordPass(record, pass);
                    }
                    finally
                    {
                        pass.Release();
                    }
                }
            }
            finally
            {
                if (snapshot != null)
                {
                    record.Dirtied = snapshot.RevertChanges(record.Notes, true);
                    if (record.Dirtied)
                    {
                        record.Heal = heals.Match(record.Key, record.Type);
                    }
                }

                if (scene.IsValid() && scene.isDirty && !sceneWasDirty)
                {
                    record.SceneDirtied = true;
                }

                record.RefusedSaves = GoldenMasterSaveGuard.Refused - refusedBefore;
                GoldenMasterTargets.DestroyDefaults(target, objects);
                current = null;
            }
        }

        private static void RecordPass(InspectAllTarget record, QuetzDrawPass pass)
        {
            if (pass.Error != null)
            {
                AddDrawFailure(record, $"{pass.PassName} pass: {pass.Error.GetType().Name}: {pass.Error.Message}");
            }
            else if (pass.Failure != null)
            {
                AddDrawFailure(record, $"{pass.PassName} pass: {pass.Failure}");
            }
            else if (pass.TimedOut)
            {
                // No frame completed a Repaint (a drawer that ends every event with ExitGUI, say): nothing was drawn, so nothing was checked.
                record.Settled = false;
                AddDrawFailure(record, $"{pass.PassName} pass: timed out waiting for a repaint");
            }
            else if (!pass.Settled && !GoldenMasterHost.IsCancelRequested)
            {
                record.Settled = false;
                record.Notes.Add($"The {pass.PassName} pass did not settle within {pass.MaxFrames.ToString(CultureInfo.InvariantCulture)} frames.");
            }
        }

        private static void AddDrawFailure(InspectAllTarget record, string failure)
        {
            record.DrawFailure = record.DrawFailure == null ? failure : record.DrawFailure + "; " + failure;
        }

        /// <summary>
        /// Names the editor Unity would pick. A Quetz editor (a fallback or a project QuetzEditor) is right, and a fallback is created once per
        /// type to check that its CreateInspectorGUI leaves the type to IMGUI; a project editor that is no QuetzEditor is listed and never
        /// created; Unity's default inspector or a failed lookup is wrong.
        /// </summary>
        private void CheckEditor(InspectAllTarget record, Object[] objects)
        {
            Type editorType = EditorTypeResolver.ResolveType(objects);
            record.EditorType = EditorTypeResolver.Resolve(objects);
            if (editorType == null)
            {
                record.EditorKind = "none";
                record.EditorWrong = true;
                return;
            }

            if (!typeof(QuetzEditor).IsAssignableFrom(editorType))
            {
                record.EditorKind = "project editor (not created)";
                return;
            }

            record.EditorKind = IsFallback(editorType) ? "Quetz fallback" : "project QuetzEditor (not created)";
            if (!IsFallback(editorType) || !checkedFallbacks.Add(objects[0].GetType()))
            {
                return;
            }

            bool? empty = FallbackGuiIsNull(objects[0], editorType, out string failure);
            record.FallbackGui = empty == null ? "failed: " + failure : empty.Value ? "null (IMGUI)" : "not null";
            if (empty != true)
            {
                record.EditorWrong = true;
            }
        }

        private void CheckCensusType(string typeName, string samplePath)
        {
            InspectAllCensusCheck check = new InspectAllCensusCheck { Type = typeName, Sample = samplePath };
            census.Add(check);
            Type type = types.Find(typeName);
            if (type == null)
            {
                check.Outcome = "type not in this domain";
                return;
            }

            GoldenMasterTarget defaultTarget = null;
            Object[] objects = null;
            Object sample = LoadSample(type, samplePath);
            if (sample == null)
            {
                defaultTarget = new GoldenMasterTarget { Key = "type:" + typeName, Kind = GoldenMasterKinds.TypeDefault, Type = type };
                objects = IsDefaultSafe(type) ? GoldenMasterTargets.Resolve(defaultTarget, default) : null;
                sample = objects != null ? objects[0] : null;
                check.Sample = sample != null ? "a default instance" : samplePath;
            }

            try
            {
                if (sample == null)
                {
                    check.Outcome = "no object to check (scene only, and no default instance)";
                    return;
                }

                Type editorType = EditorTypeResolver.ResolveType(new[] { sample });
                check.EditorType = editorType != null ? TypeNames.Format(editorType) : EditorTypeResolver.Default;
                if (editorType == null || !IsFallback(editorType))
                {
                    check.Outcome = editorType == null ? "Unity's default inspector (not created)" : "own editor (not created)";
                    return;
                }

                bool? empty = FallbackGuiIsNull(sample, editorType, out string failure);
                check.Failed = empty != false;
                check.Outcome = empty == null ? "fallback editor failed: " + failure : empty.Value ? "CreateInspectorGUI returned null" : "CreateInspectorGUI returned a root";
            }
            finally
            {
                if (objects != null)
                {
                    GoldenMasterTargets.DestroyDefaults(defaultTarget, objects);
                }
            }
        }

        private static Object LoadSample(Type type, string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            if (path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase))
            {
                foreach (Object item in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    if (item != null && item.GetType() == type)
                    {
                        return item;
                    }
                }
            }
            else if (path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            {
                GameObject root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (root != null)
                {
                    foreach (Component component in root.GetComponentsInChildren(type, true))
                    {
                        if (component != null && component.GetType() == type)
                        {
                            return component;
                        }
                    }
                }
            }

            return null;
        }

        /// <summary>Census types found only in scenes get a hidden default instance, as the dump's type defaults do, unless that would run editor singletons.</summary>
        private static bool IsDefaultSafe(Type type)
        {
            if (!InspectorFeatureScanner.IsInspectableHostType(type) || type.IsSubclassOf(typeof(UnityEditor.Editor)) || type.IsSubclassOf(typeof(EditorWindow)) ||
                type.IsDefined(typeof(FilePathAttribute), true))
            {
                return false;
            }

            for (Type current = type.BaseType; current != null; current = current.BaseType)
            {
                if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(ScriptableSingleton<>))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsFallback(Type editorType)
        {
            return editorType == typeof(Editors.QuetzMonoBehaviourFallbackEditor) || editorType == typeof(Editors.QuetzScriptableObjectFallbackEditor);
        }

        /// <summary>Creates the package's fallback editor on the object and asks for its UI Toolkit root; null when the editor could not be checked.</summary>
        private static bool? FallbackGuiIsNull(Object target, Type editorType, out string failure)
        {
            failure = null;
            UnityEditor.Editor editor = null;
            try
            {
                editor = UnityEditor.Editor.CreateEditor(target, editorType);
                if (editor == null)
                {
                    failure = "CreateEditor returned null";
                    return null;
                }

                VisualElement root = editor.CreateInspectorGUI();
                return root == null;
            }
            catch (Exception exception) when (!InvokeGuard.IsExitGui(exception))
            {
                // Filling Unity's default inspector reads the project's serialized data; a failure is the finding.
                failure = $"{exception.GetType().Name}: {exception.Message}";
                return null;
            }
            finally
            {
                if (editor != null)
                {
                    Object.DestroyImmediate(editor);
                }
            }
        }

        private void OnLog(string condition, string stackTrace, LogType type)
        {
            if (type != LogType.Error && type != LogType.Assert && type != LogType.Exception)
            {
                return;
            }

            string firstLine = condition ?? string.Empty;
            int newline = firstLine.IndexOf('\n');
            if (newline >= 0)
            {
                firstLine = firstLine.Substring(0, newline);
            }

            if (current != null)
            {
                current.ConsoleErrors++;
            }
            else
            {
                UnattributedErrors++;
            }

            consoleMessages.Add($"{(current != null ? current.Key : BetweenTargets)}: {type}: {firstLine}");
        }

        private UndoPropertyModification[] OnModifications(UndoPropertyModification[] modifications)
        {
            if (current != null && modifications != null)
            {
                current.Modifications += modifications.Length;
            }

            return modifications;
        }

        private void OnChangesPublished(ref ObjectChangeEventStream stream)
        {
            if (current != null)
            {
                current.ChangeEvents += stream.length;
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