using System;
using System.Collections.Generic;
using System.Reflection;
using PD.QuetzInspector.Editor.Activation;
using PD.QuetzInspector.Editor.Utilities;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>The fixed sample sizes of a run; they are recorded in the report so two runs can be checked for comparability.</summary>
    internal sealed class BaselineOptions
    {
        public const string Reference = "reference";
        public const string Sweep = "sweep";
        public const string Gallery = "gallery";
        public const string Reloads = "reloads";

        public string Mode;
        public IReadOnlyList<string> Scope;
        public int FirstDrawTrials = 5;
        public int MaxFirstDrawFrames = 6;
        public int WarmupFrames = 10;
        public int MeasuredFrames = 60;
        public int EditCycles = 20;
        public int MaxExpandFrames = 24;
        public int SweepFrames = 6;
        public int ReloadCount = 5;
        public int GalleryLimit;

        /// <summary>Seconds of editor updates a reference or sweep run waits, drawing nothing, before its first target.</summary>
        public float IdleSeconds;

        /// <summary>The asset whose edit scenario is the lane's typing measurement; a reference run measures it after the named targets.</summary>
        public string TypingTarget;

        public void Describe(BaselineParameters parameters)
        {
            parameters.firstDrawTrials = FirstDrawTrials;
            parameters.maxFirstDrawFrames = MaxFirstDrawFrames;
            parameters.warmupFrames = WarmupFrames;
            parameters.measuredFrames = MeasuredFrames;
            parameters.editCycles = EditCycles;
            parameters.maxExpandFrames = MaxExpandFrames;
            parameters.sweepFrames = SweepFrames;
            parameters.reloads = Mode == Reloads ? ReloadCount : 0;
        }
    }

    /// <summary>
    /// One performance baseline, run frame by frame by <see cref="GoldenMasterHost"/> in its 450 px window.
    /// <list type="bullet">
    /// <item>Reference mode measures named targets in every scenario: first draws of a fresh editor, steady frames of the
    /// editor Unity creates and of the bare property tree, steady frames with every foldout forced open, and edit cycles.</item>
    /// <item>Sweep mode gives every object the tool draws with its own default editor one fresh editor and a few frames.</item>
    /// </list>
    /// Whatever drawing or editing dirtied is put back as the golden master does it.
    /// </summary>
    internal sealed class BaselineJob
    {
        private const int UnloadInterval = 200;
        private const int MinSettleFrames = 2;
        private const int MaxPictureSettleFrames = 6;
        private const string EditKey = "1";

        private readonly BaselineTool tool;
        private readonly BaselineReport report;
        private readonly BaselineOptions options;
        private readonly string outputPath;
        private BaselineMeter meter;
        private InspectorFeatureScanner scanner;
        private readonly HashSet<Type> sweptTypes = new HashSet<Type>();
        private int visited;
        private int total;

        public BaselineJob(BaselineTool tool, BaselineReport report, BaselineOptions options, string outputPath)
        {
            this.tool = tool;
            this.report = report;
            this.options = options;
            this.outputPath = outputPath;
        }

        /// <summary>True once the report, or the gallery's manifest and index, reached the disk.</summary>
        public bool Written { get; private set; }

        public IEnumerator<GoldenMasterFrame> Run()
        {
            IDisposable settings = null;
            report.cancelled = true;
            try
            {
                settings = tool.ApplySettings(report.settings);
                meter = BaselineMeter.Start();
                report.machine.allocationCounter = meter.CountsAllocations ? BaselineMeter.CounterName : "unavailable";
                scanner = tool.CreateScanner();
                GoldenMasterHost.ReportProgress("Collecting targets", 0f);
                yield return null;
                GoldenMasterPlan plan = GoldenMasterTargets.Build(scanner, tool.IsExcluded, options.Scope, false);
                if (options.Mode == BaselineOptions.Gallery)
                {
                    List<GoldenMasterTarget> targets = options.Scope != null ? ReferenceTargets(plan, options.Scope, report.notes) : plan.AssetTargets;
                    total = options.Scope != null ? targets.Count : CountTypes(targets);
                    if (options.GalleryLimit > 0)
                    {
                        total = Math.Min(total, options.GalleryLimit);
                    }

                    HashSet<Type> pictured = new HashSet<Type>();
                    int pictures = 0;
                    foreach (GoldenMasterTarget target in targets)
                    {
                        if (GoldenMasterHost.IsCancelRequested || (options.GalleryLimit > 0 && pictures >= options.GalleryLimit))
                        {
                            break;
                        }

                        // A run over the whole project pictures the first instance of each type, in key order.
                        if (options.Scope == null && !pictured.Add(target.Type))
                        {
                            continue;
                        }

                        pictures++;

                        foreach (GoldenMasterFrame frame in PictureTarget(target, options.Scope == null))
                        {
                            yield return frame;
                        }
                    }
                }
                else if (options.Mode == BaselineOptions.Sweep)
                {
                    total = plan.AssetTargets.Count;
                    foreach (GoldenMasterFrame frame in Idle())
                    {
                        yield return frame;
                    }

                    foreach (GoldenMasterTarget target in plan.AssetTargets)
                    {
                        if (GoldenMasterHost.IsCancelRequested)
                        {
                            yield break;
                        }

                        foreach (GoldenMasterFrame frame in SweepTarget(target))
                        {
                            yield return frame;
                        }
                    }
                }
                else
                {
                    List<GoldenMasterTarget> targets = ReferenceTargets(plan, options.Scope, report.notes);
                    total = targets.Count;
                    if (!string.IsNullOrEmpty(options.TypingTarget))
                    {
                        report.notes.Add($"Typing target: '{options.TypingTarget}'; its edit scenario is the typing measurement.");
                    }

                    foreach (GoldenMasterFrame frame in Idle())
                    {
                        yield return frame;
                    }

                    foreach (GoldenMasterTarget target in targets)
                    {
                        if (GoldenMasterHost.IsCancelRequested)
                        {
                            yield break;
                        }

                        foreach (GoldenMasterFrame frame in MeasureTarget(target))
                        {
                            yield return frame;
                        }
                    }
                }

                report.cancelled = GoldenMasterHost.IsCancelRequested;
            }
            finally
            {
                // The per-user tool settings come back first, whatever happens to the file afterwards.
                try
                {
                    settings?.Dispose();
                }
                finally
                {
                    meter?.Dispose();
                    if (GoldenMasterSaveGuard.Refused > 0)
                    {
                        report.notes.Add($"{GoldenMasterSaveGuard.Refused} save request(s) were refused while the run lasted; the editor log names them.");
                    }

                    Written = options.Mode == BaselineOptions.Gallery ? BaselineOutput.WriteGallery(report, outputPath) : BaselineOutput.Write(report, outputPath);
                }
            }
        }

        /// <summary>
        /// The main object of every named asset, and the components of every named prefab, that the tool draws, in the order the
        /// paths were named: only the first target meets a fresh domain, so the person running it decides which one that is.
        /// </summary>
        public static List<GoldenMasterTarget> ReferenceTargets(GoldenMasterPlan plan, IReadOnlyList<string> scope, List<string> notes)
        {
            List<GoldenMasterTarget> targets = new List<GoldenMasterTarget>();
            HashSet<string> covered = new HashSet<string>();
            foreach (GoldenMasterTarget target in plan.AssetTargets)
            {
                if (target.Kind == GoldenMasterKinds.Asset || target.Kind == GoldenMasterKinds.PrefabComponent)
                {
                    targets.Add(target);
                    covered.Add(target.AssetPath);
                }
            }

            if (scope != null)
            {
                foreach (string path in scope)
                {
                    if (!covered.Contains(path) && !AssetDatabase.IsValidFolder(path))
                    {
                        notes.Add($"'{path}' has no main object or prefab component that the tool draws; it was not measured.");
                    }
                }

                targets.Sort((a, b) =>
                {
                    int order = ScopeIndex(a.AssetPath, scope).CompareTo(ScopeIndex(b.AssetPath, scope));
                    return order != 0 ? order : string.CompareOrdinal(a.Key, b.Key);
                });
            }

            return targets;
        }

        private static int ScopeIndex(string assetPath, IReadOnlyList<string> scope)
        {
            for (int i = 0; i < scope.Count; i++)
            {
                if (assetPath == scope[i] || (assetPath != null && assetPath.StartsWith(scope[i].TrimEnd('/') + "/", StringComparison.Ordinal)))
                {
                    return i;
                }
            }

            return int.MaxValue;
        }

        private IEnumerable<GoldenMasterFrame> MeasureTarget(GoldenMasterTarget target)
        {
            visited++;
            GoldenMasterHost.ReportProgress(target.AssetPath ?? target.Key, total > 0 ? 0.05f + 0.95f * visited / total : 1f);
            BaselineTarget result = new BaselineTarget { key = target.Key, kind = target.Kind, type = TypeNames.Format(target.Type), assetPath = target.AssetPath };
            Object[] objects = GoldenMasterTargets.Resolve(target, default);
            if (objects == null)
            {
                result.error = "The target no longer resolves.";
                report.targets.Add(result);
                yield break;
            }

            result.targetCount = objects.Length;
            result.editorType = EditorTypeResolver.Resolve(objects);
            GoldenMasterDirtySnapshot snapshot = GoldenMasterDirtySnapshot.Take(target, objects);
            bool? drawingDirtied = null;
            try
            {
                BaselineScenario firstInDomain = Scenario(result, BaselineScenarioNames.FirstInDomain, BaselineScenarioNames.EditorPath);
                BaselineScenario firstDraw = Scenario(result, BaselineScenarioNames.FirstDraw, BaselineScenarioNames.EditorPath);
                FrameLog firstLog = new FrameLog();
                FrameLog laterLog = new FrameLog();
                for (int trial = 0; trial < options.FirstDrawTrials && !GoldenMasterHost.IsCancelRequested; trial++)
                {
                    FrameLog log = trial == 0 ? firstLog : laterLog;
                    foreach (GoldenMasterFrame frame in FirstDraw(objects, log))
                    {
                        yield return frame;
                    }
                }

                firstLog.Summarize(firstInDomain);
                laterLog.Summarize(firstDraw);

                foreach (GoldenMasterFrame frame in SteadyEditor(objects, Scenario(result, BaselineScenarioNames.Steady, BaselineScenarioNames.EditorPath)))
                {
                    yield return frame;
                }

                foreach (GoldenMasterFrame frame in SteadyTree(objects, false, Scenario(result, BaselineScenarioNames.SteadyTree, BaselineScenarioNames.TreePath)))
                {
                    yield return frame;
                }

                foreach (GoldenMasterFrame frame in SteadyTree(objects, true, Scenario(result, BaselineScenarioNames.Expanded, BaselineScenarioNames.TreePath)))
                {
                    yield return frame;
                }

                // Editing goes last: the edited asset is unloaded afterwards, so the objects above no longer resolve after it.
                drawingDirtied = snapshot.HasChanges();
                BaselineScenario edit = Scenario(result, BaselineScenarioNames.Edit, BaselineScenarioNames.EditorPath);
                BaselineScenario editExpanded = Scenario(result, BaselineScenarioNames.EditExpanded, BaselineScenarioNames.TreePath);
                if (snapshot.WasDirty)
                {
                    // Putting an edit back reloads the asset from disk, which would also throw away the unsaved changes.
                    edit.error = editExpanded.error = "The target had unsaved changes; save or revert it to measure editing.";
                }
                else
                {
                    foreach (GoldenMasterFrame frame in Edit(objects, target.Type, result, edit))
                    {
                        yield return frame;
                    }

                    foreach (GoldenMasterFrame frame in EditExpanded(objects, target.Type, result, editExpanded))
                    {
                        yield return frame;
                    }
                }
            }
            finally
            {
                // The edit scenario changes the target on purpose; only what drawing alone dirtied is reported.
                List<string> reverted = new List<string>();
                bool moved = snapshot.RevertChanges(reverted);
                result.dirtied = drawingDirtied ?? moved;
                if (result.dirtied)
                {
                    result.notes.AddRange(reverted);
                }

                report.targets.Add(result);
            }
        }

        /// <summary>
        /// Editor updates with nothing drawn until <see cref="BaselineOptions.IdleSeconds"/> passed: a freshly opened editor's startup work
        /// settles before the first target instead of landing on it.
        /// </summary>
        private IEnumerable<GoldenMasterFrame> Idle()
        {
            if (options.IdleSeconds <= 0f)
            {
                yield break;
            }

            GoldenMasterHost.ReportProgress("Waiting for the editor to settle", 0.02f);
            double until = EditorApplication.timeSinceStartup + options.IdleSeconds;
            int updates = 0;
            while (EditorApplication.timeSinceStartup < until && !GoldenMasterHost.IsCancelRequested)
            {
                updates++;
                yield return null;
            }

            report.notes.Add($"Waited {options.IdleSeconds.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} s ({updates} editor updates) " +
                "before the first target, drawing nothing.");
        }

        private static BaselineScenario Scenario(BaselineTarget result, string name, string path)
        {
            BaselineScenario scenario = new BaselineScenario { name = name, path = path };
            result.scenarios.Add(scenario);
            return scenario;
        }

        /// <summary>One trial: create the editor Unity picks, draw it until its layout holds, destroy it.</summary>
        private IEnumerable<GoldenMasterFrame> FirstDraw(Object[] objects, FrameLog log)
        {
            Collect();
            UnityEditor.Editor editor = CreateEditor(objects, log);
            if (editor == null)
            {
                yield break;
            }

            try
            {
                foreach (GoldenMasterFrame frame in FirstFrames(editor.OnInspectorGUI, log, null))
                {
                    yield return frame;
                }
            }
            finally
            {
                Object.DestroyImmediate(editor);
            }
        }

        private IEnumerable<GoldenMasterFrame> SteadyEditor(Object[] objects, BaselineScenario scenario)
        {
            FrameLog log = new FrameLog();
            UnityEditor.Editor editor = CreateEditor(objects, log);
            if (editor == null)
            {
                log.Summarize(scenario);
                yield break;
            }

            try
            {
                foreach (GoldenMasterFrame frame in Frames(editor.OnInspectorGUI, options.WarmupFrames, null, log))
                {
                    yield return frame;
                }

                if (log.Error == null)
                {
                    Collect();
                    foreach (GoldenMasterFrame frame in Frames(editor.OnInspectorGUI, options.MeasuredFrames, log))
                    {
                        yield return frame;
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(editor);
                log.Summarize(scenario);
            }
        }

        /// <summary>The tool's tree drawn without an editor; with <paramref name="expand"/> every drawn foldout is opened first, frame by frame.</summary>
        private IEnumerable<GoldenMasterFrame> SteadyTree(Object[] objects, bool expand, BaselineScenario scenario)
        {
            FrameLog log = new FrameLog();
            SerializedObject serializedObject = new SerializedObject(objects);
            BaselineTree tree = CreateTree(serializedObject, log);
            if (tree == null)
            {
                serializedObject.Dispose();
                log.Summarize(scenario);
                yield break;
            }

            try
            {
                if (expand)
                {
                    foreach (GoldenMasterFrame frame in OpenAll(tree, log))
                    {
                        yield return frame;
                    }
                }

                if (log.Error == null)
                {
                    foreach (GoldenMasterFrame frame in Frames(tree.Draw, options.WarmupFrames, null, log))
                    {
                        yield return frame;
                    }

                    Collect();
                    foreach (GoldenMasterFrame frame in Frames(tree.Draw, options.MeasuredFrames, log))
                    {
                        yield return frame;
                    }
                }
            }
            finally
            {
                Release(tree, log);
                serializedObject.Dispose();
                log.Summarize(scenario);
            }
        }

        /// <summary>Draws the tree frame by frame, opening every drawn foldout after each frame, until nothing opens and the layout holds.</summary>
        private IEnumerable<GoldenMasterFrame> OpenAll(BaselineTree tree, FrameLog log)
        {
            long previous = 0L;
            bool settled = false;
            for (int i = 0; i < options.MaxExpandFrames && !settled && log.Error == null; i++)
            {
                foreach (GoldenMasterFrame frame in Frames(tree.Draw, 1, null, log))
                {
                    yield return frame;
                }

                settled = log.Error == null && Expand(tree, i + 1 >= MinSettleFrames, ref previous, log);
            }

            if (!settled && log.Error == null && !GoldenMasterHost.IsCancelRequested)
            {
                log.Note = $"The expansion did not settle within {options.MaxExpandFrames} frames.";
            }
        }

        /// <summary>
        /// Pictures a target whole: as its editor draws it by default, and as its tree draws it with every foldout open. A run
        /// over the whole project leaves objects with a project editor alone, as the sweep does.
        /// </summary>
        private IEnumerable<GoldenMasterFrame> PictureTarget(GoldenMasterTarget target, bool defaultEditorOnly)
        {
            visited++;
            GoldenMasterHost.ReportProgress(target.AssetPath ?? target.Key, total > 0 ? 0.05f + 0.95f * Math.Min(1f, (float)visited / total) : 1f);
            Object[] objects = GoldenMasterTargets.Resolve(target, default);
            string editorType = objects != null ? EditorTypeResolver.Resolve(objects) : EditorTypeResolver.Unknown;
            BaselineImage defaultImage = Image(target, editorType, BaselineScenarioNames.DefaultState, BaselineScenarioNames.EditorPath);
            BaselineImage expandedImage = Image(target, editorType, BaselineScenarioNames.ExpandedState, BaselineScenarioNames.TreePath);
            if (objects == null)
            {
                defaultImage.error = expandedImage.error = "The target no longer resolves.";
                yield break;
            }

            if (defaultEditorOnly && !tool.IsDefaultEditor(editorType))
            {
                defaultImage.error = expandedImage.error = "Drawn by a project editor; name the asset to picture it.";
                yield break;
            }

            GoldenMasterDirtySnapshot snapshot = GoldenMasterDirtySnapshot.Take(target, objects);
            try
            {
                FrameLog editorLog = new FrameLog();
                UnityEditor.Editor editor = CreateEditor(objects, editorLog);
                if (editor != null)
                {
                    try
                    {
                        foreach (GoldenMasterFrame frame in Picture(editor.OnInspectorGUI, defaultImage, editorLog))
                        {
                            yield return frame;
                        }
                    }
                    finally
                    {
                        Object.DestroyImmediate(editor);
                    }
                }

                defaultImage.error = editorLog.Error ?? defaultImage.error;
                FrameLog treeLog = new FrameLog();
                SerializedObject serializedObject = new SerializedObject(objects);
                BaselineTree tree = CreateTree(serializedObject, treeLog);
                try
                {
                    if (tree != null)
                    {
                        foreach (GoldenMasterFrame frame in OpenAll(tree, treeLog))
                        {
                            yield return frame;
                        }

                        if (treeLog.Error == null)
                        {
                            foreach (GoldenMasterFrame frame in Picture(tree.Draw, expandedImage, treeLog))
                            {
                                yield return frame;
                            }
                        }
                    }
                }
                finally
                {
                    if (tree != null)
                    {
                        Release(tree, treeLog);
                    }

                    serializedObject.Dispose();
                    expandedImage.error = treeLog.Error ?? treeLog.Note ?? expandedImage.error;
                }
            }
            finally
            {
                snapshot.RevertChanges(report.notes);
            }
        }

        private static int CountTypes(List<GoldenMasterTarget> targets)
        {
            HashSet<Type> types = new HashSet<Type>();
            foreach (GoldenMasterTarget target in targets)
            {
                types.Add(target.Type);
            }

            return types.Count;
        }

        private BaselineImage Image(GoldenMasterTarget target, string editorType, string state, string path)
        {
            BaselineImage image = new BaselineImage
            {
                key = target.Key,
                kind = target.Kind,
                type = TypeNames.Format(target.Type),
                assetPath = target.AssetPath,
                editorType = editorType,
                state = state,
                path = path
            };
            report.images.Add(image);
            return image;
        }

        /// <summary>Draws until the content height holds for two frames, then reads it back one window at a time into a PNG.</summary>
        private IEnumerable<GoldenMasterFrame> Picture(Action draw, BaselineImage image, FrameLog log)
        {
            float height = -1f;
            for (int i = 0; i < MaxPictureSettleFrames; i++)
            {
                GoldenMasterFrame frame = new GoldenMasterFrame { Draw = draw };
                yield return frame;
                if (!log.Accept(frame))
                {
                    yield break;
                }

                bool settled = Mathf.Approximately(frame.ContentHeight, height);
                height = frame.ContentHeight;
                if (settled)
                {
                    break;
                }
            }

            image.contentHeight = height;
            if (float.IsNaN(height) || float.IsInfinity(height))
            {
                log.Error = "The drawn content has no height: its layout produced NaN.";
                yield break;
            }

            using (BaselinePicture picture = new BaselinePicture(height))
            {
                while (picture.NeedsMore)
                {
                    // UI Toolkit elements an inspector places beside its IMGUI follow a new scroll one repaint later, so each
                    // piece is drawn once before it is read.
                    float scroll = picture.NextScroll;
                    GoldenMasterFrame place = new GoldenMasterFrame { Draw = draw, ScrollY = scroll };
                    yield return place;
                    if (!log.Accept(place))
                    {
                        yield break;
                    }

                    GoldenMasterFrame frame = new GoldenMasterFrame { Draw = draw, ScrollY = scroll, AfterRepaint = picture.ReadPiece };
                    yield return frame;
                    if (!log.Accept(frame))
                    {
                        yield break;
                    }
                }

                image.file = $"{visited.ToString("D4", System.Globalization.CultureInfo.InvariantCulture)}-{image.state}.png";
                image.width = picture.Width;
                image.height = picture.Height;
                image.truncated = picture.Truncated;
                log.Error = BaselineOutput.SavePicture(picture, outputPath, image.file);
            }
        }

        /// <summary>
        /// Edit cycles in the editor Unity picks, as it opens. The edited number is the target's own first editable int or float
        /// field at any depth, outside any path that carries a change callback.
        /// </summary>
        private IEnumerable<GoldenMasterFrame> Edit(Object[] objects, Type targetType, BaselineTarget result, BaselineScenario scenario)
        {
            FrameLog log = new FrameLog();
            UnityEditor.Editor editor = CreateEditor(objects, log);
            if (editor == null)
            {
                log.Summarize(scenario);
                yield break;
            }

            EditedNumber number = null;
            try
            {
                SerializedProperty property = FindEditableNumber(editor.serializedObject, targetType);
                if (property == null)
                {
                    log.Error = "No editable project int or float field in the target outside a path with OnValueChanged.";
                    yield break;
                }

                number = new EditedNumber(property);
                result.editedProperty = property.propertyPath;
                foreach (GoldenMasterFrame frame in EditCycles(editor.OnInspectorGUI, number, log))
                {
                    yield return frame;
                }
            }
            finally
            {
                number?.Restore();
                Object.DestroyImmediate(editor);
                log.Summarize(scenario);
            }
        }

        /// <summary>
        /// Edit cycles in the tool's tree with every drawn foldout open: typing into a fully opened inspector. The edited number
        /// is the target's own or, when it has none, the first one of a sub-asset of the same file that the target draws, changed
        /// through that sub-asset's own SerializedObject as its inline editor would change it.
        /// </summary>
        private IEnumerable<GoldenMasterFrame> EditExpanded(Object[] objects, Type targetType, BaselineTarget result, BaselineScenario scenario)
        {
            FrameLog log = new FrameLog();
            SerializedObject serializedObject = new SerializedObject(objects);
            BaselineTree tree = CreateTree(serializedObject, log);
            SerializedObject subAsset = null;
            EditedNumber number = null;
            try
            {
                if (tree == null)
                {
                    yield break;
                }

                foreach (GoldenMasterFrame frame in OpenAll(tree, log))
                {
                    yield return frame;
                }

                if (log.Error != null)
                {
                    yield break;
                }

                SerializedProperty property = FindEditableNumber(serializedObject, targetType);
                string label = property?.propertyPath;
                if (property == null && objects.Length == 1)
                {
                    subAsset = FindSubAssetNumber(serializedObject, objects[0], out property);
                    label = subAsset != null ? $"{subAsset.targetObject.name}/{property.propertyPath}" : null;
                }

                if (property == null)
                {
                    log.Error = "No editable project int or float field in the target or in a sub-asset it draws, outside a path with OnValueChanged.";
                    yield break;
                }

                number = new EditedNumber(property);
                result.editedExpandedProperty = label;
                foreach (GoldenMasterFrame frame in EditCycles(tree.Draw, number, log))
                {
                    yield return frame;
                }
            }
            finally
            {
                number?.Restore();
                if (tree != null)
                {
                    Release(tree, log);
                }

                serializedObject.Dispose();
                subAsset?.Dispose();
                log.Summarize(scenario);
            }
        }

        /// <summary>
        /// Warm-up frames, then edit cycles. Each cycle is what a keystroke costs: a Layout and a KeyDown that no control has focus
        /// for, the change of <paramref name="number"/>, then a Layout and a Repaint.
        /// </summary>
        private IEnumerable<GoldenMasterFrame> EditCycles(Action draw, EditedNumber number, FrameLog log)
        {
            foreach (GoldenMasterFrame frame in Frames(draw, options.WarmupFrames, null, log))
            {
                yield return frame;
            }

            Collect();
            for (int cycle = 0; cycle < options.EditCycles && log.Error == null && !GoldenMasterHost.IsCancelRequested; cycle++)
            {
                bool alternate = cycle % 2 == 0;
                bool changed = false;
                List<BaselineSample> passes = new List<BaselineSample>();
                BaselineSample apply = default;
                GoldenMasterFrame frame = new GoldenMasterFrame
                {
                    Draw = meter.Measured(draw, passes),
                    SendFirst = Event.KeyboardEvent(EditKey),
                    AfterEvent = () =>
                    {
                        BaselineMeter.Mark mark = meter.Begin();
                        changed = number.Write(alternate);
                        apply = meter.End(mark, EventType.Used);
                    }
                };

                yield return frame;
                if (!log.Accept(frame))
                {
                    break;
                }

                if (!changed)
                {
                    // The keystroke's pass ended early or the write changed nothing: this cycle timed no edit.
                    log.Note = "An edit cycle changed no value; it was left out.";
                    continue;
                }

                log.AddEdit(passes, apply, frame.ContentHeight);
            }
        }

        private IEnumerable<GoldenMasterFrame> SweepTarget(GoldenMasterTarget target)
        {
            visited++;
            GoldenMasterHost.ReportProgress(target.Key, total > 0 ? 0.05f + 0.95f * visited / total : 1f);
            if (visited % UnloadInterval == 0)
            {
                EditorUtility.UnloadUnusedAssetsImmediate();
            }

            BaselineSweepEntry entry = new BaselineSweepEntry { key = target.Key, kind = target.Kind, type = TypeNames.Format(target.Type) };
            Object[] objects = GoldenMasterTargets.Resolve(target, default);
            if (objects == null)
            {
                entry.error = "The target no longer resolves.";
                report.sweep.Add(entry);
                yield break;
            }

            entry.editorType = EditorTypeResolver.Resolve(objects);
            if (!tool.IsDefaultEditor(entry.editorType))
            {
                // A project editor runs its own OnEnable; the sweep leaves it to reference mode, where a person names it.
                report.sweep.Add(entry);
                yield break;
            }

            entry.measured = true;
            entry.firstOfType = sweptTypes.Add(target.Type);
            GoldenMasterDirtySnapshot snapshot = GoldenMasterDirtySnapshot.Take(target, objects);
            FrameLog first = new FrameLog();
            FrameLog steady = new FrameLog();
            UnityEditor.Editor editor = CreateEditor(objects, first);
            try
            {
                if (editor != null)
                {
                    foreach (GoldenMasterFrame frame in FirstFrames(editor.OnInspectorGUI, first, steady))
                    {
                        yield return frame;
                    }

                    if (first.Error == null)
                    {
                        // The frame that confirmed the first draw's layout is already the first steady one.
                        foreach (GoldenMasterFrame frame in Frames(editor.OnInspectorGUI, options.SweepFrames - 1 - steady.Samples, steady))
                        {
                            yield return frame;
                        }
                    }
                }
            }
            finally
            {
                if (editor != null)
                {
                    Object.DestroyImmediate(editor);
                }

                entry.createMs = first.CreateMilliseconds.Count > 0 ? first.CreateMilliseconds[0] : 0d;
                entry.firstMs = first.FrameMedian(false);
                entry.firstBytes = first.FrameMedian(true);
                entry.firstFrames = first.SettleFrames;
                entry.firstHeight = first.FirstHeight;
                entry.firstUnsettled = first.Unsettled;
                entry.steadyMs = steady.FrameMedian(false);
                entry.steadyBytes = steady.FrameMedian(true);
                entry.contentHeight = steady.Height > 0f ? steady.Height : first.Height;
                entry.error = first.Error ?? steady.Error;
                entry.dirtied = snapshot.RevertChanges(new List<string>());
                report.sweep.Add(entry);
            }
        }

        /// <summary>
        /// <paramref name="count"/> frames drawing <paramref name="draw"/>. Frames are recorded in <paramref name="log"/> when it is
        /// given; <paramref name="errors"/>, or the log itself, receives a frame's failure, which ends the run.
        /// </summary>
        private IEnumerable<GoldenMasterFrame> Frames(Action draw, int count, FrameLog log, FrameLog errors = null)
        {
            FrameLog failures = errors ?? log;
            for (int i = 0; i < count; i++)
            {
                List<BaselineSample> passes = new List<BaselineSample>();
                GoldenMasterFrame frame = new GoldenMasterFrame { Draw = log != null ? meter.Measured(draw, passes) : draw };
                yield return frame;
                if (failures != null ? !failures.Accept(frame) : frame.Error != null || frame.TimedOut || GoldenMasterHost.IsCancelRequested)
                {
                    yield break;
                }

                log?.AddFrame(passes, frame.ContentHeight);
            }
        }

        /// <summary>
        /// A fresh editor's first draw: frames until two in a row have the same content height, at most
        /// <see cref="BaselineOptions.MaxFirstDrawFrames"/>. The frames before the one that repeats the height are one sample in
        /// <paramref name="log"/>, with every Layout of each counted. The repeating frame only confirms the layout; it is recorded
        /// in <paramref name="confirmed"/> as a steady frame when one is given. On Unity 6000.3 the host's fixed-size container
        /// lays out a UI Toolkit element that an inspector creates during a frame only after that frame, so the first frame of an
        /// object drawing one can be laid out without it and draw almost nothing.
        /// </summary>
        private IEnumerable<GoldenMasterFrame> FirstFrames(Action draw, FrameLog log, FrameLog confirmed)
        {
            List<List<BaselineSample>> frames = new List<List<BaselineSample>>();
            float firstHeight = 0f;
            float previous = float.NaN;
            for (int i = 0; i < options.MaxFirstDrawFrames; i++)
            {
                List<BaselineSample> passes = new List<BaselineSample>();
                GoldenMasterFrame frame = new GoldenMasterFrame { Draw = meter.Measured(draw, passes) };
                yield return frame;
                if (!log.Accept(frame))
                {
                    yield break;
                }

                // Approximately is false for NaN and infinity, so a layout that produced no height never settles.
                if (i > 0 && Mathf.Approximately(frame.ContentHeight, previous))
                {
                    log.AddFirstDraw(frames, firstHeight, previous, true);
                    confirmed?.AddFrame(passes, frame.ContentHeight);
                    yield break;
                }

                if (i == 0)
                {
                    firstHeight = frame.ContentHeight;
                }

                frames.Add(passes);
                previous = frame.ContentHeight;
            }

            log.AddFirstDraw(frames, firstHeight, previous, false);
        }

        private UnityEditor.Editor CreateEditor(Object[] objects, FrameLog log)
        {
            BaselineMeter.Mark mark = meter.Begin();
            try
            {
                UnityEditor.Editor editor = UnityEditor.Editor.CreateEditor(objects);
                log.AddCreate(meter.End(mark, EventType.Ignore));
                if (editor == null)
                {
                    log.Error = "Unity created no editor.";
                }

                return editor;
            }
            catch (Exception exception)
            {
                // Editor creation runs the tool's and the project's OnEnable; a failure ends this scenario, not the run.
                log.Error = $"{exception.GetType().Name}: {exception.Message}";
                return null;
            }
        }

        private BaselineTree CreateTree(SerializedObject serializedObject, FrameLog log)
        {
            try
            {
                return tool.CreateTree(serializedObject);
            }
            catch (Exception exception)
            {
                // The tool cannot build a tree for this object; the scenario records why and the run goes on.
                log.Error = $"{exception.GetType().Name}: {exception.Message}";
                return null;
            }
        }

        private static bool Expand(BaselineTree tree, bool canSettle, ref long previous, FrameLog log)
        {
            try
            {
                bool opened = tree.ExpandDrawn();
                long signature = tree.Signature();
                bool settled = canSettle && !opened && signature == previous;
                previous = signature;
                return settled;
            }
            catch (Exception exception)
            {
                // The tool and project code run while properties are opened; a failure ends this scenario.
                log.Error = $"{exception.GetType().Name}: {exception.Message}";
                return false;
            }
        }

        private static void Release(BaselineTree tree, FrameLog log)
        {
            try
            {
                tree.Dispose();
            }
            catch (Exception exception)
            {
                // The tool owns the tree; a failure while releasing it is recorded and the run goes on.
                log.Note = $"Releasing the tree failed: {exception.GetType().Name}: {exception.Message}";
            }
        }

        private static void Collect()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        /// <summary>
        /// The first visible, editable int or float field at any depth whose path runs through project fields only and carries no
        /// change callback: what a designer types into, never the inside of a Unity or package type such as a localized string's
        /// key. A path the walk cannot follow, such as one through a managed reference, does not qualify.
        /// </summary>
        private SerializedProperty FindEditableNumber(SerializedObject serializedObject, Type rootType)
        {
            SerializedProperty iterator = serializedObject.GetIterator();
            while (iterator.NextVisible(true))
            {
                if (iterator.propertyPath == "m_Script" || !iterator.editable)
                {
                    continue;
                }

                if ((iterator.propertyType == SerializedPropertyType.Integer || iterator.propertyType == SerializedPropertyType.Float) &&
                    IsQuietPath(rootType, iterator.propertyPath))
                {
                    return iterator.Copy();
                }
            }

            return null;
        }

        /// <summary>
        /// The first sub-asset of the target's own file that the target refers to and that has a number to edit, with that
        /// number; the caller disposes the returned SerializedObject. The target's file is the one the put-back covers.
        /// </summary>
        private SerializedObject FindSubAssetNumber(SerializedObject target, Object owner, out SerializedProperty property)
        {
            property = null;
            string path = AssetDatabase.GetAssetPath(owner);
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            HashSet<Object> tried = new HashSet<Object>();
            SerializedProperty iterator = target.GetIterator();
            while (iterator.NextVisible(true))
            {
                Object reference = iterator.propertyType == SerializedPropertyType.ObjectReference ? iterator.objectReferenceValue : null;
                // A sub-asset with unsaved changes is left alone: putting the edit back reloads it from disk, which would lose them.
                if (reference == null || reference == owner || reference is GameObject || reference is Component || !tried.Add(reference) ||
                    AssetDatabase.GetAssetPath(reference) != path || EditorUtility.IsDirty(reference))
                {
                    continue;
                }

                SerializedObject candidate = new SerializedObject(reference);
                property = FindEditableNumber(candidate, reference.GetType());
                if (property != null)
                {
                    return candidate;
                }

                candidate.Dispose();
            }

            return null;
        }

        /// <summary>Follows a property path through the declared fields; refuses it when a field on it is not project code or has OnValueChanged.</summary>
        private bool IsQuietPath(Type rootType, string propertyPath)
        {
            Type current = rootType;
            string[] segments = propertyPath.Split('.');
            for (int i = 0; i < segments.Length; i++)
            {
                if (segments[i] == "Array" && i + 1 < segments.Length && segments[i + 1].StartsWith("data[", StringComparison.Ordinal))
                {
                    current = ElementType(current);
                    i++;
                    if (current == null)
                    {
                        return false;
                    }

                    continue;
                }

                FieldInfo field = FindField(current, segments[i]);
                if (field == null || !scanner.IsProjectCode(field.DeclaringType.Assembly) || HasChangeCallback(field))
                {
                    return false;
                }

                current = field.FieldType;
            }

            return true;
        }

        private static Type ElementType(Type collection)
        {
            if (collection.IsArray)
            {
                return collection.GetElementType();
            }

            return collection.IsGenericType && collection.GetGenericTypeDefinition() == typeof(List<>) ? collection.GetGenericArguments()[0] : null;
        }

        private static FieldInfo FindField(Type type, string name)
        {
            for (Type current = type; current != null && current != typeof(Object) && current != typeof(object); current = current.BaseType)
            {
                FieldInfo field = current.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (field != null)
                {
                    return field;
                }
            }

            return null;
        }

        private static bool HasChangeCallback(FieldInfo field)
        {
            object[] attributes;
            try
            {
                attributes = field.GetCustomAttributes(true);
            }
            catch (Exception exception) when (exception is TypeLoadException || exception is System.IO.FileNotFoundException ||
                exception is CustomAttributeFormatException)
            {
                // An attribute whose type fails to load could be a change callback; such a field is not edited.
                return true;
            }

            foreach (object attribute in attributes)
            {
                if (attribute.GetType().Name == "OnValueChangedAttribute")
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The edited field, its original value and a different value its type can hold. Integers stay in long and floats in
        /// their own width, so writing the original back restores it exactly.
        /// </summary>
        private sealed class EditedNumber
        {
            private readonly SerializedProperty property;
            private readonly bool integer;
            private readonly bool unsigned64;
            private readonly bool wide;
            private readonly long originalInteger;
            private readonly long alternateInteger;
            private readonly ulong originalUnsigned;
            private readonly ulong alternateUnsigned;
            private readonly double originalReal;
            private readonly double alternateReal;

            public EditedNumber(SerializedProperty property)
            {
                this.property = property;
                integer = property.propertyType == SerializedPropertyType.Integer;
                unsigned64 = integer && property.numericType == SerializedPropertyNumericType.UInt64;
                wide = property.numericType == SerializedPropertyNumericType.Double;
                if (unsigned64)
                {
                    // longValue cannot hold a ulong above long.MaxValue, so such a field reads and writes through ulongValue.
                    originalUnsigned = property.ulongValue;
                    alternateUnsigned = originalUnsigned == ulong.MaxValue ? 0UL : originalUnsigned + 1UL;
                    return;
                }

                if (integer)
                {
                    // Unity clamps a written value to the field's own type, so plus one at its maximum would change nothing.
                    originalInteger = property.longValue;
                    alternateInteger = originalInteger >= MaxOf(property.numericType) ? (originalInteger == 0L ? 1L : 0L) : originalInteger + 1L;
                    return;
                }

                originalReal = wide ? property.doubleValue : property.floatValue;
                alternateReal = wide ? originalReal + 1d : (float)originalReal + 1f;
                if (double.IsNaN(originalReal) || double.IsInfinity(originalReal) || alternateReal == originalReal)
                {
                    alternateReal = originalReal == 0d ? 1d : 0d;
                }
            }

            /// <summary>Writes the original value back while its object is still loaded.</summary>
            public void Restore()
            {
                if (property.serializedObject.targetObject != null)
                {
                    Write(false);
                }
            }

            /// <summary>Writes the alternate value or the original one; true when the target changed.</summary>
            public bool Write(bool alternate)
            {
                if (unsigned64)
                {
                    property.ulongValue = alternate ? alternateUnsigned : originalUnsigned;
                }
                else if (integer)
                {
                    property.longValue = alternate ? alternateInteger : originalInteger;
                }
                else if (wide)
                {
                    property.doubleValue = alternate ? alternateReal : originalReal;
                }
                else
                {
                    property.floatValue = (float)(alternate ? alternateReal : originalReal);
                }

                return property.serializedObject.ApplyModifiedPropertiesWithoutUndo();
            }

            private static long MaxOf(SerializedPropertyNumericType type)
            {
                switch (type)
                {
                    case SerializedPropertyNumericType.Int8:
                        return sbyte.MaxValue;
                    case SerializedPropertyNumericType.UInt8:
                        return byte.MaxValue;
                    case SerializedPropertyNumericType.Int16:
                        return short.MaxValue;
                    case SerializedPropertyNumericType.UInt16:
                        return ushort.MaxValue;
                    case SerializedPropertyNumericType.Int32:
                        return int.MaxValue;
                    case SerializedPropertyNumericType.UInt32:
                        return uint.MaxValue;
                    default:
                        return long.MaxValue;
                }
            }
        }

        /// <summary>The frames of one scenario and the reason it stopped early, if it did.</summary>
        private sealed class FrameLog
        {
            public readonly List<double> CreateMilliseconds = new List<double>();
            private readonly List<double> createBytes = new List<double>();
            private readonly List<double> layoutMs = new List<double>();
            private readonly List<double> repaintMs = new List<double>();
            private readonly List<double> eventMs = new List<double>();
            private readonly List<double> applyMs = new List<double>();
            private readonly List<double> frameMs = new List<double>();
            private readonly List<double> frameBytes = new List<double>();
            private readonly List<double> frameAllocations = new List<double>();

            private float lowestHeight = float.PositiveInfinity;
            private float highestHeight = float.NegativeInfinity;

            public string Error;
            public string Note;
            public float Height;

            /// <summary>First draws only: the content height of the last recorded first draw's first frame.</summary>
            public float FirstHeight;

            /// <summary>First draws only: the most frames one first draw summed before its layout held; 1 when the first frame was final.</summary>
            public int SettleFrames;

            /// <summary>First draws only: a first draw ran out of frames before two in a row had the same height.</summary>
            public bool Unsettled;

            public int Samples => frameMs.Count;

            public void AddCreate(BaselineSample sample)
            {
                CreateMilliseconds.Add(sample.Milliseconds);
                if (sample.AllocationsValid)
                {
                    createBytes.Add(sample.Bytes);
                }
            }

            /// <summary>False when the frame failed, timed out or the run was cancelled; the reason is kept.</summary>
            public bool Accept(GoldenMasterFrame frame)
            {
                if (frame.Error != null)
                {
                    Error = $"{frame.Error.GetType().Name}: {frame.Error.Message}";
                }
                else if (frame.TimedOut)
                {
                    Error = "A frame timed out waiting for a repaint.";
                }

                return Error == null && !GoldenMasterHost.IsCancelRequested;
            }

            /// <summary>Adds a frame's last Layout and its Repaint.</summary>
            public void AddFrame(List<BaselineSample> passes, float height)
            {
                Split(passes, out _, out _, out BaselineSample? layout, out BaselineSample? repaint);
                if (layout == null || repaint == null)
                {
                    return;
                }

                SetHeight(height);
                layoutMs.Add(layout.Value.Milliseconds);
                repaintMs.Add(repaint.Value.Milliseconds);
                frameMs.Add(layout.Value.Milliseconds + repaint.Value.Milliseconds);
                AddAllocations(layout.Value, repaint.Value, default, default, false);
            }

            /// <summary>
            /// Adds one first draw as one sample: every Layout before each frame's Repaint, and the Repaint, of every frame in
            /// <paramref name="frames"/>. A fresh editor's first Layout does the expensive setup, and a second one that Unity sends
            /// must not replace it.
            /// </summary>
            public void AddFirstDraw(List<List<BaselineSample>> frames, float firstHeight, float height, bool settled)
            {
                BaselineSample layout = new BaselineSample { Pass = EventType.Layout, AllocationsValid = true };
                BaselineSample repaint = new BaselineSample { Pass = EventType.Repaint, AllocationsValid = true };
                foreach (List<BaselineSample> passes in frames)
                {
                    Split(passes, out _, out _, out BaselineSample? lastLayout, out BaselineSample? paint);
                    if (lastLayout == null || paint == null)
                    {
                        return;
                    }

                    layout = Sum(layout, AllLayouts(passes));
                    repaint = Sum(repaint, paint.Value);
                }

                FirstHeight = firstHeight;
                SettleFrames = Math.Max(SettleFrames, frames.Count);
                if (!settled)
                {
                    Unsettled = true;
                    Note ??= $"A first draw did not settle within {frames.Count} frames; all of them were counted.";
                }

                SetHeight(height);
                layoutMs.Add(layout.Milliseconds);
                repaintMs.Add(repaint.Milliseconds);
                frameMs.Add(layout.Milliseconds + repaint.Milliseconds);
                AddAllocations(layout, repaint, default, default, false);
            }

            public void AddEdit(List<BaselineSample> passes, BaselineSample apply, float height)
            {
                Split(passes, out BaselineSample? preLayout, out BaselineSample? sent, out BaselineSample? layout, out BaselineSample? repaint);
                if (preLayout == null || sent == null || layout == null || repaint == null)
                {
                    Note = "An edit cycle did not run all of Layout, KeyDown, Layout and Repaint; it was left out.";
                    return;
                }

                SetHeight(height);
                double eventPass = preLayout.Value.Milliseconds + sent.Value.Milliseconds;
                eventMs.Add(eventPass);
                applyMs.Add(apply.Milliseconds);
                layoutMs.Add(layout.Value.Milliseconds);
                repaintMs.Add(repaint.Value.Milliseconds);
                frameMs.Add(eventPass + apply.Milliseconds + layout.Value.Milliseconds + repaint.Value.Milliseconds);
                BaselineSample events = new BaselineSample
                {
                    Bytes = preLayout.Value.Bytes + sent.Value.Bytes,
                    Allocations = preLayout.Value.Allocations + sent.Value.Allocations,
                    AllocationsValid = preLayout.Value.AllocationsValid && sent.Value.AllocationsValid
                };
                AddAllocations(layout.Value, repaint.Value, events, apply, true);
            }

            public double FrameMedian(bool bytes)
            {
                BaselineStat stat = BaselineStats.Of(bytes ? frameBytes : frameMs);
                return stat.median;
            }

            public void Summarize(BaselineScenario scenario)
            {
                // A layout that changes between measured frames means the samples did not all draw the same thing.
                if (lowestHeight <= highestHeight && !Mathf.Approximately(lowestHeight, highestHeight))
                {
                    string heights = $"The content height changed between measured frames, from {Points(lowestHeight)} to {Points(highestHeight)} points.";
                    Note = Note == null ? heights : $"{Note} {heights}";
                }

                scenario.samples = frameMs.Count;
                scenario.contentHeight = Height;
                scenario.settleFrames = SettleFrames;
                scenario.firstHeight = FirstHeight;
                scenario.createMs = BaselineStats.Of(CreateMilliseconds);
                scenario.layoutMs = BaselineStats.Of(layoutMs);
                scenario.repaintMs = BaselineStats.Of(repaintMs);
                scenario.eventMs = BaselineStats.Of(eventMs);
                scenario.applyMs = BaselineStats.Of(applyMs);
                scenario.frameMs = BaselineStats.Of(frameMs);
                scenario.frameBytes = BaselineStats.Of(frameBytes);
                scenario.frameAllocations = BaselineStats.Of(frameAllocations);
                scenario.error = Error ?? Note;
            }

            private void AddAllocations(BaselineSample layout, BaselineSample repaint, BaselineSample events, BaselineSample apply, bool edit)
            {
                bool valid = layout.AllocationsValid && repaint.AllocationsValid && (!edit || (events.AllocationsValid && apply.AllocationsValid));
                if (!valid)
                {
                    return;
                }

                frameBytes.Add(layout.Bytes + repaint.Bytes + events.Bytes + apply.Bytes);
                frameAllocations.Add(layout.Allocations + repaint.Allocations + events.Allocations + apply.Allocations);
            }

            private void SetHeight(float height)
            {
                Height = height;
                if (!float.IsNaN(height) && !float.IsInfinity(height))
                {
                    lowestHeight = Math.Min(lowestHeight, height);
                    highestHeight = Math.Max(highestHeight, height);
                }
            }

            private static string Points(float value)
            {
                return value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            }

            private static BaselineSample AllLayouts(List<BaselineSample> passes)
            {
                BaselineSample sum = new BaselineSample { Pass = EventType.Layout, AllocationsValid = true };
                foreach (BaselineSample pass in passes)
                {
                    if (pass.Pass == EventType.Repaint)
                    {
                        break;
                    }

                    if (pass.Pass == EventType.Layout)
                    {
                        sum = Sum(sum, pass);
                    }
                }

                return sum;
            }

            private static BaselineSample Sum(BaselineSample sum, BaselineSample pass)
            {
                sum.Milliseconds += pass.Milliseconds;
                sum.Bytes += pass.Bytes;
                sum.Allocations += pass.Allocations;
                sum.AllocationsValid &= pass.AllocationsValid;
                return sum;
            }

            /// <summary>
            /// Picks the passes of one frame: the last Layout before the sent event and the event itself, then the last Layout
            /// before the Repaint and the Repaint. Extra Layouts that Unity sends for other events, such as the mouse entering the
            /// window, are left out so every frame measures the same passes.
            /// </summary>
            private static void Split(List<BaselineSample> passes, out BaselineSample? preLayout, out BaselineSample? sent, out BaselineSample? layout,
                out BaselineSample? repaint)
            {
                preLayout = null;
                sent = null;
                layout = null;
                repaint = null;
                BaselineSample? lastLayout = null;
                foreach (BaselineSample pass in passes)
                {
                    if (pass.Pass == EventType.Layout)
                    {
                        lastLayout = pass;
                    }
                    else if (pass.Pass == EventType.Repaint)
                    {
                        layout = lastLayout;
                        repaint = pass;
                    }
                    else
                    {
                        preLayout = lastLayout;
                        sent = pass;
                        lastLayout = null;
                    }
                }
            }
        }
    }
}