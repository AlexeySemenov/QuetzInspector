# Performance baseline and gallery

The baseline records what drawing an inspector costs. The gallery records what it looks like. Both are taken with Odin
before migration and with Quetz after it, the same way, so the two can be compared:

- The baseline's numbers feed the performance budgets.
- The gallery's pictures are for people: designer sessions and side-by-side review.

Exact layout is the golden master's job ([GoldenMaster.md](GoldenMaster.md)).

The measuring code is shared: the scenarios, frames, statistics and output are the same for both inspectors. An
inspector plugs in through `BaselineTool`, which supplies four things:

- its per-user settings;
- the objects it draws;
- its default editor;
- a bare property tree that can be forced open.

## Odin side (assembly `PD.QuetzInspector.OdinBridge`)

The assembly compiles only while `ODIN_INSPECTOR` is defined. `OdinBaselineTool` reuses three things from the golden
master: its settings, its type walk and its forced expansion. A baseline and a dump of the same commit therefore see the
same objects in the same states.

Menu entries live under **Tools ▸ Quetz ▸ Baseline**:

| Menu | Mode | Does |
|---|---|---|
| Measure Odin (Selected Assets) | `reference` | Measures every scenario on the selected assets and prefabs |
| Sweep Odin (Whole Project) | `sweep` | Draws a fresh editor for every object Odin's default editor draws, and records its first frame and a few steady ones |
| Gallery of Odin (Selected Assets) | `gallery` | Pictures the selected assets and prefabs |
| Gallery of Odin (One Object per Type) | `gallery` | Pictures the first object of every type, in key order |
| Measure Domain Reloads with Odin | `reloads` | Reloads the scripts five times and times each reload |

### Command line

```
Unity -projectPath <project> -executeMethod PD.QuetzInspector.OdinBridge.OdinBaseline.RunFromCommandLine -qbMode <mode> [options] [-qbQuit]
```

| Option | Meaning |
|---|---|
| `-qbMode reference\|sweep\|gallery\|reloads` | What to run. Default `reference` |
| `-qbTargets "Assets/a.asset;Assets/b.prefab"` | The assets and prefabs to measure or picture. `reference` needs it; `gallery` without it pictures one object per type |
| `-qbReloads <n>` | How many domain reloads to time. Default 5 |
| `-qbGalleryLimit <n>` | At most this many objects in a gallery. Default no limit |
| `-qbOut <path>` | Output file, or folder for a gallery, relative to the project root |
| `-qbQuit` | Exit when done: 0 when the run finished and its output reached the disk, 1 when it failed, was cancelled or could not be written, 2 when it could not start |

It needs an interactive editor, not `-batchmode`: frames come from real repaints. Run each mode in its own fresh editor.
The first draw of each type in a domain carries the tool's one-time warm-up, and a fresh editor is the only way to
measure that again.

### Output files

Everything goes under `Library/QuetzInspector/`, outside version control, and nothing is ever overwritten. A second run
of the same commit gets the next free number.

| Mode | Output |
|---|---|
| `reference`, `sweep`, `reloads` | `Baseline/<tool>-<project>-<commit>[-dirty]-<mode>[-n].json`, with a Markdown summary of the same name |
| `gallery` | `Gallery/<tool>-<project>-<commit>[-dirty][-n]/`, holding one PNG per picture, `manifest.json` and `index.html` |

## What is measured

- **Host.** The golden master's utility window, 450 points wide, inside `EditorStyles.inspectorDefaultMargins`. It uses
  the inspector's label width, hierarchy mode and wide mode. A frame is one Layout and one Repaint. The frame is drawn in
  an `IMGUIContainer`, as the Inspector draws an editor. Odin draws some Unity drawers, such as `[Min]`'s, as UI Toolkit
  elements beside its IMGUI. In a plain `OnGUI` its layout of such an object breaks: NaN positions on 6000.3, collapsed
  fields on 2022.3 ([Spikes.md](Spikes.md#baseline-measurement), M8). Time spent drawing those elements is outside the
  measured passes.
- **Time.** The high-resolution stopwatch around each GUI pass of the inspector's own draw call:
  - `Editor.OnInspectorGUI` on the editor path;
  - the tree's draw on the tree path.

  The host's own work is outside the span.
- **Allocations.** The profiler counters "GC Allocated In Frame" and "GC Allocation In Frame Count", read before and
  after each pass. Their current values grow live within a frame and are exact on both Unity versions ([Spikes.md](Spikes.md#baseline-measurement)).
  `System.GC.GetAllocatedBytesForCurrentThread` always answers 0 in Unity's Mono. If a counter went backwards, the frame
  ended inside the span, and that span's allocations are dropped.
- **Passes counted.**
  - A frame's time and allocations are its last Layout before the Repaint plus the Repaint.
  - An edit cycle also counts its last Layout before the keystroke, the KeyDown itself, and the value change.
  - Extra Layouts that Unity sends for unrelated events are left out, so every frame measures the same passes.
  - A fresh editor's first frame is the exception: every Layout before its Repaint counts. The first Layout does the
    expensive setup, and an extra one must not replace it.
- **Statistics.** Each scenario reports `n`, min, median, 90th percentile, max and mean. The median and the 90th
  percentile are nearest-rank values, so each one is a sample that was actually measured.
- **Garbage collection.** A full collection runs before every measured block, never inside one.

### Reference scenarios

| Scenario | Path | What it is |
|---|---|---|
| `firstInDomain` | editor | The first of five trials. Each trial creates the editor Unity picks, draws one frame and destroys the editor. Only the run's first target meets a fresh domain, so only its trial includes the inspector's one-time warm-up. For a later target, the trial is that object's first draw after the earlier targets. Targets are measured in the order they are named, so name the heaviest first |
| `firstDraw` | editor | Trials two to five: what selecting the object costs once the inspector is warm. `createMs` is `Editor.CreateEditor` alone |
| `steady` | editor | One editor, 10 warm-up frames, then 60 measured frames |
| `steadyTree` | tree | The same on the bare property tree. Compared with `steady`, it shows what the editor around the tree costs |
| `expanded` | tree | The tree drawn frame by frame, with every drawn property that has children opened after each frame. This stops once nothing opens and the layout holds, or after 24 frames. Then come 10 warm-up and 60 measured frames. Inline editors keep their default state, as in the golden master |
| `edit` | editor | One editor, 10 warm-up frames, then 20 edit cycles. Each cycle sends a KeyDown that no control has focus for, which runs a Layout and the KeyDown. Then the target's first editable int or float field changes through the editor's `SerializedObject`. The field can sit at any depth, inside list elements and nested classes. Every field on its path must be declared in project code, so the inside of a Unity or package type is never edited: a localized string's key, or a vector's component. No field on the path may carry `OnValueChanged`. A path the walk cannot follow, such as one through a managed reference, is skipped too. The value alternates between its own and a different value its type can hold: plus one, or 0 or 1 where plus one changes nothing. A Layout and a Repaint follow. A cycle whose write changed nothing is left out, with a note. `editedProperty` names the field. A target that already had unsaved changes is not edited, because putting the edit back reloads it from disk |
| `editExpanded` | tree | The same cycles on the tree with every drawn foldout open: typing into a fully opened inspector. When the target has no such number of its own, the number is the first one of a sub-asset of the same file that the target refers to, such as a catalog element drawn inline. It changes through that sub-asset's own `SerializedObject`, as its inline editor would change it. `editedExpandedProperty` names it as `<sub-asset>/<path>` |

What an edit cycle measures:

- **The keystroke is an upper bound.** In real typing, the focused field consumes the KeyDown, and the controls after it
  see a used event.
- **The change bypasses the inspector's own apply path.** The value is written through a `SerializedObject`, so the
  next frame is what the inspector does with a changed value. Change callbacks the inspector would run after its own
  apply are not run. That is why a field on a path with `OnValueChanged` is never chosen: the cycle would leave the
  callback's cost out. One callback is still left out: editing a catalog element drawn inline fires the host list's
  `IncludeChildren` handler after Odin's own apply ([Decisions.md, Q15](Decisions.md#q15)), and `editExpanded` does not
  run it.

### Sweep

Every asset, sub-asset and prefab component that the tool draws gets one fresh editor, one frame and five steady
frames. The golden master's type walk picks these objects. Two kinds are left out, with `measured: false`:

- objects that a project editor draws, because creating that editor runs its `OnEnable`;
- scene objects.

`firstOfType` marks the first object of each type. Its first draw carries that type's warm-up, so the slowest-first-draw
table is read with that column.

### Gallery

Each target gets two pictures:

- **Default.** The editor Unity picks, as it opens.
- **Expanded.** The property tree with every drawn foldout open, as in the `expanded` scenario.

The expanded picture therefore never shows a project editor's own IMGUI.

How a picture is taken:

1. The content is drawn until its height holds for two frames.
2. It is then read back one window height at a time, with `ReadPixels` during the Repaint that drew it. The read runs in
   a second container that is drawn after everything else, so the UI Toolkit elements an inspector placed beside its
   IMGUI are in the picture. Such elements follow a change of scroll one repaint later, so each piece is drawn once at
   its scroll before the frame that reads it.
3. The pieces are stitched into one PNG at the editor's pixels-per-point. A picture taller than 16000 px is cut there
   and marked `truncated`.

`ReadPixels` reads the window's own back buffer, so windows that cover it on screen never get into the picture.
`InternalEditorUtility.ReadScreenPixel` copies the screen and would.

A run over the whole project pictures only objects that the tool's default editor draws. Name an asset with a project
editor to picture it.

### Domain reloads

`EditorUtility.RequestScriptReload`, repeated with a two-second pause between reloads. Each reload is timed from the
request to the first editor update after it, so it includes every `[InitializeOnLoad]`.

The run lives in `SessionState`, which survives the reloads it causes. At the end, it adds Unity's own breakdown from the
editor log for each reload:

- the "Domain Reload Profiling" total;
- every step, such as `FinalizeReload/SetupLoadedEditorAssemblies/ProcessInitializeOnLoadAttributes`.

The log blocks are matched to the reloads in order. A note says when the counts differ. This mode changes no tool setting.

The run stops, writes what it has and marks the report `cancelled` in three cases:
- play mode starts between reloads;
- a compilation starts between reloads;
- another run starts between reloads.

With `-qbQuit` it then exits with 1.

## What a run touches, and what it puts back

- **Starting.** A run refuses to start in four cases:
  - a loaded scene has unsaved changes;
  - the editor is in play mode, compiling or importing;
  - another run is in progress, a domain-reload run included;
  - `reference` was asked for without targets.

  Golden-master dumps refuse to start during any of these runs as well.
- **While running.** The run follows the golden master's host rules:
  - Assembly reloads and auto-refresh are held back.
  - Entering play mode, a reload, quitting or closing the window cancels the run.
  - The partial report is still written, marked `cancelled`.
- **Tool settings.** For Odin, persistent context caching and foldout animation are off while the run lasts, exactly as
  for a dump. They are restored first, whatever happens. The values in force before the run are recorded in `settings`.
- **Dirtied objects.** Objects are put back as the golden master does it:
  - an asset is unloaded so it reloads from disk;
  - a prefab or scene object has its dirty flag cleared.

  `dirtied` reports only what drawing marked dirty, checked before the edit scenario. A project drawer that repairs
  its value while drawing ([Q28](Decisions.md#q28)) shows up there.
- **The edit scenarios.** They write without undo and restore the original value exactly before their editor or tree is
  released: integers through `longValue`, 64-bit unsigned ones through `ulongValue`, floats and doubles in their own
  width. A sub-asset they edit lives in the target's file, so it is reverted with everything else. Nothing is saved to
  disk. A target with unsaved changes is not edited at all, and neither is a sub-asset with unsaved changes.
- **Saving.** While a run lasts, its cleanup included, every asset and scene save is refused, whoever asks for it
  ([Spikes.md](Spikes.md#baseline-measurement), M10). A change callback or a drawer that saves therefore cannot write
  the edit or a heal to disk. The report notes how many saves were refused, and the editor log names each file once.
  The put-back restores everything in the target's own file. An object in another file whose save was refused stays
  dirty after the run, and the next save would write it, so revert the files the log names. The domain-reload mode runs
  no host and refuses nothing.
- **Files.** Only the outputs above.

## Comparing two runs

Numbers compare only between runs on the same machine, in the same state. The report records what that state depends
on:

- CPU, cores and memory;
- GPU and OS;
- battery state;
- the editor's code optimization (Debug code is several times slower);
- whether a debugger is attached;
- pixels per point;
- Unity version;
- commit.

Two more conditions matter:

- Use a fresh editor per run.
- Leave the machine alone while it runs: frames are timed on the main thread, and anything else on it adds noise.

How the budgets read the report:

| Budget | Read from |
|---|---|
| First draw ≤ 1.2 × Odin and ≤ 300 ms | `firstDraw.frameMs.median` + `firstDraw.createMs.median` per reference target, and `firstInDomain` for the warm-up |
| Steady ≤ 1.2 × Odin and ≤ 10 ms | `steady.frameMs.median` |
| Fully expanded ≤ 60 ms | `expanded.frameMs.median` |
| Allocations ≤ Odin | `steady.frameBytes.median` and `frameAllocations.median` |
| Typing ≤ 16 ms | `edit.frameMs.median`, and `editExpanded.frameMs.median` for a fully opened inspector |
| Domain reload + 30 ms at most | `reloads[].measuredMs` median, Odin run against Quetz run of the same project |

`contentHeight` shows whether two runs drew the same amount. Comparing timings is meaningful only between scenarios of
similar height.

## Record format

The structures are in `Editor/Diagnostics/BaselineSchema.cs`.

| Record | Content |
|---|---|
| report | `schema`; tool and version; `mode`; project, branch, commit, `workingTreeDirty`; Unity; inspector width; scope; `generatedUtc`; `machine`; `parameters` (the sample sizes); `settings`; `targets`, `sweep`, `reloads` or `images` by mode; `notes`; `cancelled` |
| `targets[]` | `key` (the golden master's key), kind, type, asset path, `editorType`, `targetCount`, `editedProperty`, `editedExpandedProperty`, `dirtied`, `error`, `notes`, `scenarios[]` |
| `scenarios[]` | `name`, `path` (`editor` or `tree`), `samples`, `contentHeight`, and statistics for `createMs`, `layoutMs`, `repaintMs`, `eventMs`, `applyMs`, `frameMs`, `frameBytes`, `frameAllocations`; `error` |
| `sweep[]` | key, kind, type, `editorType`, `measured`, `firstOfType`, `createMs`, `firstMs`, `firstBytes`, `steadyMs` and `steadyBytes` (medians), `contentHeight`, `dirtied`, `error` |
| `reloads[]` | `measuredMs`, `unityTotalMs`, `unitySteps` (name and milliseconds) |
| `images[]` | key, kind, type, asset path, `editorType`, `state`, `path`, `file`, width and height in pixels, `contentHeight` in points, `truncated`, `error` |

## Validated

All four modes ran against Odin 3.3.1.13 on Unity 6000.3.20f1 and 2022.3.62f2. The test projects held the parity
fixtures and nothing else.

- The fixture assets on disk were unchanged afterwards.
- Only the fixture with a healing drawer reported `dirtied`.
- Domain reload blocks matched three out of three.
- A stitched 2753 px picture showed no seams.

A golden-master dump of the same project was identical before and after the host window gained the baseline's frame
options. In a 1066 px picture, a `[Min]` field that Odin draws as a UI Toolkit element sits in the second piece. It
landed in its place between its neighbours on both versions.

Then all four modes ran on two production projects, one on each Unity version, on their golden-master branches. Other
editors were open on the machine throughout, so the timings are a first look, not the numbers to compare Quetz with.

- **Sweep.** It measured 611 and 852 objects, with no error. Objects with a project editor were left out, as intended.
  - The slowest first draws were 264 ms and 197 ms, each for the first object of its type.
  - The slowest steady frames were 15.8 ms and 7.3 ms.
  - 114 objects of the 2022.3 project were dirtied by drawing. These are the healing drawer its golden master shows.
- **Reference.** It covered the heaviest configs and catalogs. Fully expanded, they cost Odin itself:
  - 83 ms per frame for a catalog of 108 elements, 7176 points tall;
  - 59 ms for a level catalog 13,849 points tall;
  - 43 ms for a projectile config 14,448 points tall.

  None of these assets has a number of its own, so the default `edit` measured nothing on them. `editExpanded` found
  a project number in a catalog element in four of them, and typing into the fully opened inspector cost Odin:
  - 112 ms per keystroke in the 13,849-point level catalog;
  - 78 ms in the 14,448-point projectile config;
  - 66 ms and 57 ms in two smaller catalogs.

  The other five assets hold no project number, even in their elements, and the scenario says so.
- **Gallery.** It produced 148 and 174 pictures. The tallest was 15,606 px, just under the 16,000 px cut.
- **Domain reloads.** A reload took about 3.0 s on both projects.

The first runs exposed the host problem behind M8: on the 6000.3 project, 119 swept objects had drawn nothing. After the
host moved into a container, the sweep found none.

Not yet validated:

- pixels per point other than 1;
- a picture taller than 16000 px;
- an edit cycle whose field sits on a path with `OnValueChanged`. Such fields are skipped, so a typing cost that
  includes a change callback is not measured yet.
