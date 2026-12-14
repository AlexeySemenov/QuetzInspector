# Spikes

Phase 0 tested three sets of assumptions before any code that rests on them was written: those behind the migration
wizard, the Unity internals the inspector core reads, and the measurements the performance baseline takes. The spikes ran on 2026-12-08, M11 on 2026-12-09, on Windows 11, under Unity
6000.3.20f1 and 2022.3.62f2. The attribute drawers added a fourth set on 2026-12-10, the editor facts they rest on, and
the collections a fifth on 2026-12-11; the parity round added a sixth on 2026-12-11 and 2026-12-12. Each result names the Unity versions it was seen on. Where only one version is
named, the other was not run.

## Migration

These runs used Odin Inspector 3.3.1.13. The Odin copy on 6000.3 had no Odin Validator. The copy on 2022.3 had Odin
Validator installed and Editor Only Mode on.

### How

- Each Unity version got its own throwaway project, holding:
  - a copy of a project's `Assets/Plugins/Sirenix` with its `.meta` files, plus the Unity packages Odin's modules need;
  - this package, exported from `main`;
  - a few scripts that use Odin: an attribute user, a custom `OdinEditor`, and a field under `#if ODIN_INSPECTOR`.
- A probe stood in for the wizard. It is an Editor asmdef in a local package, and like the wizard's, its references
  list names only this package's assemblies. `overrideReferences` is off, so it still compiles against every
  auto-referenced precompiled DLL, Sirenix's included, while those exist.
  - On every domain load it records what is loaded: `Assembly-CSharp`, the Quetz and Sirenix assemblies, Safe Mode,
    the compile state and the defines of every build target.
  - It takes commands from a file, so a running editor can be driven from outside.
- Interactive editors were started from the command line, driven through that file, then told to quit. Batch runs
  passed a single command with `-executeMethod`. One run never loaded the probe and was killed.
- Most runs started from a committed state of the project. A few started from the state the previous run left behind,
  or from a committed state with one file added. The run logs name the state.

### Results

| # | Question | Observed | 6000.3 | 2022.3 |
|---|---|---|---|---|
| 1 | Can a running editor delete `Assets/Plugins/Sirenix` while it has the DLLs loaded? | Yes. `AssetDatabase.DeleteAsset` on the folder returned true in about 0.1 s, and `Sirenix.meta` went with it. Windows did not lock the DLLs. | yes | yes |
| 2 | Does one reload after deleting the folder and the defines leave a clean domain? | Yes, provided the project code already compiles without Odin. One recompile ran with no errors. Afterwards no `Sirenix.*` assembly was loaded and no `ODIN_*` define was set. The package's runtime and editor assemblies stayed loaded, and the bridge assembly that needs `ODIN_INSPECTOR` dropped out. | yes | yes |
| 3 | Does Odin put its defines back? | On its first load, Odin added its symbols to Standalone, the active build target, and to no other target. No run had another target active. When the defines were removed and the DLLs kept, Odin added them back during the next domain load. The recompile this triggered loaded a domain with them about 5 s later. When the folder and the defines were removed in one call, no `ODIN_*` define came back in the following 25 s. | yes | first load; one call |
| 4 | Can Odin code still in memory recreate files after the folder is deleted? | Yes, in the window between the delete and the domain reload, and for as long as the reload is withheld. On 2022.3, Odin Validator recreated `Odin Validator/Editor/Config/GlobalValidationConfig.asset` and `Profiles/Main Profile.asset` with their old GUIDs before the reload, and the files survived a clean reload. On 6000.3 the project failed to compile and kept the old domain, and Odin recreated `Odin Inspector/Config/Editor/OdinModuleConfig.asset`. After a clean reload on 6000.3 nothing came back, but that copy had no Validator. On 2022.3, a second delete after the reload removed the recreated files, and they did not return in the following 30 s. | when the reload is withheld | before the reload |
| 5 | Can the defines be removed on every build target? | Yes. Each target's list kept its other symbols, in their order. The probe enumerated the non-obsolete `BuildTargetGroup` values through `NamedBuildTarget.FromBuildTargetGroup`, plus `NamedBuildTarget.Server`. That reached every target that had defines, with no exception. No run put defines on Server. The static `NamedBuildTarget` properties include `Stadia`, and on 6000.3 `PlayerSettings.GetScriptingDefineSymbols` throws `ArgumentException` for it. Removing every symbol that starts with `ODIN_` also covers `ODIN_INSPECTOR_EDITOR_ONLY` and `ODIN_VALIDATOR*`. | 4 targets | 3 targets |
| 6 | When do the new defines reach `ProjectSettings.asset` on disk? | On 6000.3, only when the project is saved or the editor quits. `AssetDatabase.SaveAssetIfDirty` on the `PlayerSettings` object did not write the file, but `AssetDatabase.SaveAssets` did. It was called while `PlayerSettings` was the only dirty object under `Assets/`, `Packages/` or `ProjectSettings/`, and it wrote no other file. On 2022.3 the file was rewritten about 0.1 s after the defines changed, still in the old domain, right after Odin Validator recreated its config. It was probably a save made by Validator. 2022.3 without Validator was not tested. | save needed | written before the reload, probably by Validator |
| 7 | Where else does `[InitializeOnLoad]` code run? | Also in asset import worker processes, with `Application.isBatchMode` true and settings that can be stale. | yes | not observed |
| 8 | What happens when the project fails to compile in a running editor? | The domain is not reloaded. The old domain, with the probe already loaded, kept running and took commands. A newer version of the probe compiled but was not loaded while other assemblies failed, which was seen once. Loading it in the same editor after the errors were fixed was not observed. | yes | not run |
| 9 | What happens when an editor opens a project that fails to compile? | Unity's documentation says the editor offers Safe Mode (Enter Safe Mode / Ignore / Quit), and that Safe Mode runs no code from the project or its packages. If so, the wizard cannot run there. Started with `-ignorecompilererrors`, an interactive editor compiled, logged nothing more, never loaded the probe and was still waiting 5 minutes later. That fits the dialog, which was not looked at. | stopped after compiling | not run |
| 10 | Does `-batchmode -executeMethod` work on a project that fails to compile? | Without `-ignorecompilererrors`, the editor exits with code 1 before the method runs. With it, the package's runtime and editor assemblies and the probe's assembly were loaded and the method ran. `Assembly-CSharp` was not loaded. The probe did not check other assemblies. On 6000.3 this was seen in two cases: a project whose Sirenix folder had been deleted while its code still used Odin, and a migrated project with a file from a branch older than the migration. On 2022.3 only the second case was run. | both cases | migrated case |
| 11 | Does the package compile on both versions? | Yes. The runtime, editor and bridge assemblies compiled with no error and no warning. | yes | yes |

### What the wizard does because of this

- **Removal step.**
  - In one editor call, it deletes `Assets/Plugins/Sirenix` and every `ODIN_*` define on every build target (results
    1–3, 5). The call is wrapped in one `StartAssetEditing`/`StopAssetEditing` pair, as the probe's was.
  - After the reload, it checks that no `Sirenix.*` assembly is loaded.
  - If anything has come back under `Assets/Plugins/Sirenix`, it deletes the folder again (result 4).
  - If the project does not compile at that point, it stops: Odin is then still in memory (results 4, 8).
- **Saving the settings.**
  - The wizard counts the dirty persistent objects under `Assets/`, `Packages/` and `ProjectSettings/`.
  - If `PlayerSettings` is the only one, it calls `AssetDatabase.SaveAssets` (result 6, 6000.3). Otherwise it stops and
    names the dirty objects.
  - Apart from this one save, the wizard never saves or reserializes assets.
- **Resuming after a reload.** The resume code returns at once in an asset import worker
  (`AssetDatabase.IsAssetImportWorkerProcess()`, result 7).
- **Projects that do not compile.** This happens when a branch older than the migration is merged.
  - In an editor that is already open, the wizard that is already loaded keeps running and takes commands (result 8,
    seen on 6000.3 only).
  - According to Unity's documentation, a cold start that enters Safe Mode cannot run it (result 9). Whether the
    dialog's Ignore button loads it is still open (below).
  - The way back is the command line with `-ignorecompilererrors` (result 10). There the wizard can run only the steps
    that do not need `Assembly-CSharp`. Analysis, the code rewrite and the trace scan are designed to be such steps; the
    spikes ran only the probe.
- **Build profiles (6000.3).** These points come from Unity's reference source and documentation and were not
  exercised here:
  - `PlayerSettings.SetScriptingDefineSymbols` also writes the active build profile's player settings override, if
    the profile has one.
  - A profile also has its own `scriptingDefines`.
  - No public API writes an inactive profile's override.

  The analysis step therefore lists every build profile asset that has an `ODIN_*` define, in its `scriptingDefines`
  or in its player settings override, and stops on one. Clearing such a define would mean saving the profile asset,
  and an inactive profile's override has no public writer. None of the projects this package targets has such a
  profile.

### Left for a person

- **The Safe Mode dialog.** Open a project that fails to compile, on Unity 6000.3 and on 2022.3, and try the buttons:
  - **Ignore:** is the wizard's menu there, and which assemblies are loaded: the last ones that compiled, or none?
  - **Enter Safe Mode:** confirm that the wizard's menu is absent.
- **Build profiles (6000.3).** Give an active and an inactive build profile `ODIN_*` defines. Check what
  `SetScriptingDefineSymbols` writes, and that the analysis step stops.
- **Gaps in the runs above:**
  - the live-session case on 2022.3 (result 8);
  - import workers on 2022.3 (result 7);
  - settings saving on 2022.3 without Odin Validator (result 6);
  - Odin Validator on 6000.3 (result 4).

## Unity internals the inspector core reads

The core decides per property whether Unity draws it, and whether that drawer can draw in IMGUI. It also relies on
Unity picking the package's fallback editors. These runs used the same two throwaway projects after Odin had been
removed, so the fallback editors were active. The probe got one more command, which reads the internals below by
reflection on test types with known drawers:

- an IMGUI drawer and a UI Toolkit-only drawer, each bound to a type;
- a drawer bound to one runtime type of a managed reference;
- fields with `Range`, `TextArea`, `Header`, `Space` and `Tooltip`;
- an array of a drawn type;
- a MonoBehaviour with a project editor.

It ran in batch mode.

### Results

| # | Question | Observed | 6000.3 | 2022.3 |
|---|---|---|---|---|
| R1 | How is the drawer for a type looked up? | Through the internal `ScriptAttributeUtility.GetDrawerTypeForType`, whose signature differs by version: `(Type propertyType, Type[] renderPipelineAssetTypes, bool isPropertyTypeAManagedReference)` on 6000.3 and `(Type propertyType, bool isPropertyTypeAManagedReference)` on 2022.3. Both versions gave the same answers for all 11 types tried. An attribute type returns its drawer (`RangeDrawer`, `TextAreaDrawer`) or decorator (`HeaderDrawer`, `SpaceDrawer`). `Tooltip`, `Vector3` and a plain composite return null. The managed-reference flag did not change any answer. `GetDrawerTypeForPropertyAndType(SerializedProperty, Type)` has the same signature on both. | yes | yes |
| R2 | Which drawer and decorators does Unity pick for a given property? | The internal `ScriptAttributeUtility.GetHandler(SerializedProperty)` returns a `PropertyHandler`, and its members have the same names on both versions: `hasPropertyDrawer`, `propertyDrawer`, `decoratorDrawers`, `skipDecoratorDrawers`, and the fields `m_PropertyDrawers` and `m_DecoratorDrawers`. It reported Unity's own choice in every case tried: the attribute drawer, the decorators (`Header` and `Range` together on one field), the type-bound drawers, an array element's drawer, and a managed reference's drawer for the runtime type it holds. A managed reference whose type has no drawer, and a null one, report none. | yes | yes |
| R3 | Can a drawer draw in IMGUI? | Public reflection tells: whether the drawer type overrides `PropertyDrawer.OnGUI`, `CreatePropertyGUI`, or both. Unity's `RangeDrawer` and `TextAreaDrawer` override both. The UI Toolkit-only test drawer overrides only `CreatePropertyGUI`. A package's localized-string drawer overrides only `OnGUI`. | yes | yes |
| R4 | Which editor does Unity create? | The package's fallback editor for a MonoBehaviour and for a ScriptableObject that have no editor of their own. The project's editor for a type that has one. The built-in `TransformInspector` for `Transform`. | yes | yes |
| R5 | Can Unity draw a field without its decorators? | Yes. Setting the handler's `skipDecoratorDrawers` around `EditorGUI.PropertyField` and `GetPropertyHeight` drops the decorators for a type-bound IMGUI drawer, an attribute drawer (`[Header][Range]`) and a field without a drawer: 55 px became 18, the drawer got the field's own y, and the decorators' `OnGUI` never ran. Unity caches the handler per property path, so the old value has to be put back. `OnGUISafe` does not stop a type-bound drawer that recurses into its own type. `HeaderDrawer.GetHeight()` is 27 and `SpaceDrawer` for 10 is 10. In a 450 px inspector the label width is 163 on 6000.3, which rounds it, and 162.5 on 2022.3. Asked later, in the Odin-free fixture projects of the inspector core. | yes | yes |

### What the core does because of this

- `Editor/Unity/UnityInternals.cs` is the one place that touches these internals.
- It asks `GetHandler(SerializedProperty)` for Unity's choice of drawer and decorators per property. That call has
  the same shape on both versions and already resolves attributes, array elements and managed references (R2).
- `GetDrawerTypeForType` is a secondary lookup by type alone, picked by its parameter count (R1).
- Before handing a property to Unity, it checks by public reflection that the drawer can draw in IMGUI (R3).
- When Unity's drawer is a field's only drawer, Unity draws the field without its decorators and the core draws them
  itself, with Odin's metrics (R5; [Decisions.md, K5](Decisions.md#k5)). The flag is set and put back around each call.
- If any member is missing, it logs once and falls back to drawing with Quetz's own drawers.
- The activation design stands: the fallback editors take only the types that have no other editor (R4).

## Baseline measurement

The baseline ([Baseline.md](Baseline.md)) times the inspector, counts its allocations and pictures it, all inside an
editor window. These runs used the same two throwaway projects. The probe got two more commands:

- One opens a 450-point utility window. It draws an editor and 120 labelled rows in it, reads the pixels back, sends it
  a key event, and times its GUI passes.
- The other makes known allocations inside the window's Repaint, on chosen frames, and reads every candidate counter
  around them.

Both ran in an interactive editor that was not in front.

### Results

| # | Question | Observed | 6000.3 | 2022.3 |
|---|---|---|---|---|
| M1 | Can a window read back what it drew? | Yes. `Texture2D.ReadPixels` over `Screen.width` × `Screen.height`, called during the window's own Repaint with `RenderTexture.active` null, returned the window's drawn content the right way up, at 1 px per point. The editor was not in front. `InternalEditorUtility.ReadScreenPixel` over the same rectangle returned another application's window that covered it. | yes | yes |
| M2 | Does content drawn at a scroll offset line up? | Yes. A frame drawn with its area moved up by 600 points showed the rows that start 600 points down. Later, 450 × 2753 px pictures stitched from such pieces had no seams. | yes | yes |
| M3 | Is `EditorWindow.SendEvent` synchronous? | Yes. Called from `EditorApplication.update` with a KeyDown, the window's `OnGUI` received a Layout and the KeyDown before `SendEvent` returned. It returned false. | yes | yes |
| M4 | Does `System.GC.GetAllocatedBytesForCurrentThread` count allocations? | No. It answered 0 around a 100,000-byte array and around a list of 1000 ints. | yes | yes |
| M5 | What does count them? | The profiler counters "GC Allocated In Frame" and "GC Allocation In Frame Count" (`ProfilerRecorder`, category Memory). They work without the Profiler window, and their `CurrentValue` grows live within a frame. Read around a span, they gave 286 bytes and 2 allocations for a 100-character string, 6944 bytes and 105 allocations for 100 `byte[16]`, and 4,194,336 bytes and 1 allocation for a 4 MB array. Both versions gave the same numbers. `Profiler.GetMonoUsedSizeLong` and `GC.GetTotalMemory` move only in 4 KB blocks and read 0 for small allocations. A collection inside the span makes them read low. The `GC.Alloc` marker recorders report time and count, not bytes. | yes | yes |
| M6 | How often does an unfocused window repaint when asked? | About every 1.5 ms on 6000.3 and every 2.4 ms on 2022.3, from one Repaint to the next. | yes | yes |
| M7 | Does the editor log carry Unity's reload breakdown? | Yes. Every domain reload writes a `Domain Reload Profiling: <n>ms` line, followed by tab-indented steps such as `ProcessInitializeOnLoadAttributes (<n>ms)`. The format is the same on both versions. | yes | yes |
| M8 | Does Odin draw in a window's `OnGUI` as it draws in the Inspector? | No. Take a ScriptableObject with a field carrying Unity's `[Min]`, drawn by its Odin editor under `EditorWindow.OnGUI`. On 6000.3 it came out empty: the content was 4 points tall, and its property tree's `y` positions were all NaN. On 2022.3 the `[Min]` field collapsed to zero height, so the content was 66 points instead of 86. This held with and without `BeginArea`, and with the inspector's GUI state left alone. Unity's own `PropertyField` drew the same object normally, and `[Range]` and Odin's `MinValue` were unaffected. Inside an `InspectorElement`, the container the Inspector uses, the same editor was 86 points tall on both versions, with the `[Min]` field drawn as a UI Toolkit element beside the IMGUI. Drawing inside an `IMGUIContainer` added to the window's `rootVisualElement` gave the same 86 points: Odin added its elements there, and they are drawn after the container's IMGUI. Golden masters of two real projects, re-taken in such a container, changed exactly the entries that hold a `[Min]` field, or a field whose drawer exists only in UI Toolkit. Every other entry was byte-identical. | yes | yes |
| M9 | Does `SendEvent` reach an `IMGUIContainer` in the window? | Yes. It arrived synchronously, as a Layout and the KeyDown before `SendEvent` returned, without the container having focus. On 2022.3 this was seen through the baseline's edit cycles: all 20 cycles ran. | yes | yes |
| M10 | Can the package keep assets from being saved while a job runs? | Yes. An `AssetModificationProcessor` whose `OnWillSaveAssets` returns no paths stopped `SaveAssetIfDirty` and `SaveAssets`. The file on disk stayed as it was, the asset stayed dirty, and unloading it brought the disk value back. Later, a test drawer that marks its object dirty and saves it on every draw tried 642 times during a baseline and 10 times during a dump. Every attempt was refused, and the file did not change. | yes | yes |
| M11 | Is a fresh editor's first frame complete in the container host? | Not on 6000.3 for an object that Odin draws a UI Toolkit element for. Three probes with `[Min]` fields drew a first frame 4 points tall in every first-draw trial, its Repaint about half the cost of the same class without `[Min]`, and the element's layout was NaN after the frame. From the second frame on they drew in full, 1066, 1082 and 86 points. Their twins without `[Min]`, and a `[Range]` probe, were full from the first frame. An `InspectorElement` and a container sized by its content also passed over the object once with the element unlaid, 4 points tall, but UI Toolkit laid the element out before their first Repaint, which drew in full. The host's container has a fixed size, so its layout pass does not measure the content, and the element is first laid out after the host's first frame. On 2022.3 every first frame was full in all three hosts: the element reported a height of 20 before its layout. | yes | yes |

### What the baseline does because of this

- **Host.** The golden master's host window draws each frame in an `IMGUIContainer` in its own panel, not in `OnGUI`,
  so an inspector that puts a field as a UI Toolkit element beside its IMGUI lays out as it does in the Inspector (M8).
  Dumps taken with the earlier `OnGUI` host had wrong geometry for every object holding such a field: on the 6000.3
  project, 573 of 1291 entries were all NaN and 123 more were partly wrong; on the 2022.3 project, 348 of 2685 had
  collapsed fields.
- **First draws.** A fresh editor is drawn until two frames in a row have the same content height, at most 6, and the
  frames before the repeating one are one sample (M11). A single frame would leave out, on 6000.3, the real first draw of
  every object with a UI Toolkit element. The sum can exceed the Inspector's cost by the first frame's nearly empty
  Repaint and one more Layout.
- **Pictures.** It reads each picture back with `ReadPixels` during the Repaint, never from the screen (M1). The read
  runs in a second container that is drawn after everything else, the inspector's UI Toolkit elements included. Content
  taller than the window is drawn moved up one window at a time and stitched (M2).
- **Edit cycles.** It sends the keystroke with `SendEvent` and draws the Layout and KeyDown that arrive before the call
  returns (M3, M9).
- **Allocations.** It counts them with the two profiler counters, read around each GUI pass (M4, M5). A counter that
  goes backwards means the frame ended inside the span, and that span's allocations are dropped.
- **Domain reloads.** It reads Unity's breakdown for each reload from the editor log (M7).
- **Saving.** While a dump or baseline runs, every asset and scene save is refused, and each refused file is named once
  in the editor log (M10). Drawing and the edit cycles can set off project code that saves; the put-back then still
  finds the old file on disk.

## Editor facts the attribute drawers rest on

The attribute drawers rest on facts about Unity's editor and its Mono runtime that no document states. They were read in
the Odin-free fixture projects of the inspector core, by scratch editor scripts that measured, drew or called what is
below, in batch mode or in an editor that was not in front. Where a fact came from Unity's own assemblies, it was read
from their IL, never from a decompiled source.

### Results

| # | Question | Observed | 6000.3 | 2022.3 |
|---|---|---|---|---|
| I1 | Can expressions be compiled with `System.Linq.Expressions` in the editor? | Yes. Readers for conditions, numbers, texts and member paths compiled and ran, and so did validator calls with `ref string` and `ref InfoMessageType?` parameters passed straight through. No body needed the reflection fallback, over every resolver check, the fixtures and three production projects. | yes | yes |
| I2 | Does `Delegate.DynamicInvoke` return by-ref results of a compiled lambda? | No. It copies the arguments of a closed compiled lambda, so `out` and `ref` results never reach the caller's array. Calling the delegate type's `Invoke` method returns them. | yes | yes |
| I3 | Does a compiled call through a struct field change the field? | Yes, when the field is used as `Expression.Field` of its owner: the compiler emits the field's address, so a call through it, also through a nested or a static struct field, changes the field in place. A readonly field is copied first, as in C#. | yes | yes |
| I4 | In what order does `Type.GetInterfaces()` list the interfaces an interface extends? | In no inheritance order. Unity's Mono lists a base interface before the interface that extends it: for `IHideTop : IHideMid : IHideBase` it answers `IHideBase, IHideMid`. .NET 8 answers the derived one first. | Mono, base first | Mono, base first |
| I5 | How tall is a line of message text? | With the editor's default font at size 10, word-wrapped, one line is 12.11 px on 6000.3 (two 24.21, three 36.31) and 12 px on 2022.3. The height does not depend on the glyphs. One style reproduced every Odin message height of both lanes' dumps. | 12.11 px | 12 px |
| I6 | Where does GUILayout put the children of a vertical group whose heights carry fractions? | Each child at the rounded exact y, with the rounded exact height, while the exact heights add up: a child whose exact y is 9381.53 is placed at 9382, and a column of 50.21 px blocks gives 50 px blocks. | yes | yes |
| I7 | How large are the editor styles the drawers use? | Every one is 12 pt: the button style with padding 6 + 6, the middle mini button 3 + 3, the label 1 + 1, and the text area (3, 3, 2, 1) with word wrap. A text-area line is 14.53 px on 6000.3 and 15 px on 2022.3. `CalcSize` answers fractional widths on 6000.3 and whole pixels on 2022.3. | yes | yes |
| I8 | How do popups and command events behave when an editor window is driven by script? | `EditorWindow.SendEvent` handles a command event before it returns. On 2022.3 a `PopupWindow` opened by a synthetic event closes again before the next editor tick. Unity's object selector takes the clicking view as its delegate only when a selector instance already exists before the synthetic click; on 2022.3 it never got one. | command yes | command yes, popup closes |
| I9 | When does Unity's min-max slider report a change, and what does it store? | Read from the IL of `EditorGUIExt.DoMinMaxSlider` on 6000.3: `GUI.changed` is set on every mouse drag of a thumb or of the bar, also without a horizontal move, and never on the mouse down. `EditorGUI.MinMaxSlider` then stores the max as min + (max − min) in float32, so it can move by a unit in the last place while only the min was dragged. Drags behaved the same on 2022.3. | yes | drags alike |
| I10 | Do cached styles and icons follow a switch of the editor theme? | Not by themselves. A theme switch reloads no domain, and a copy of an `EditorStyles` style keeps the skin it was made under. `EditorGUIUtility.IconContent(name)` keeps the texture it loaded first for the whole domain: its cache is cleared only by a language change. `EditorGUIUtility.FindTexture(name)` answers the current skin's variant (`cs Script Icon`, `console.*icon.sml`, `Toolbar Plus`). Setting the internal `EditorGUIUtility.skinIndex` writes the global `UserSkin` editor preference, so a check that flips it must put the preference back. | yes | yes |
| I11 | How do `SerializedProperty`'s integer setters store a value outside the field's range? | They saturate to the field's own type: `intValue = 300` into a byte stores 255, `longValue = -1` into a uint stores 0, `longValue = 5000000000` into an int stores `int.MaxValue`. `longValue` reads and writes every width exactly, except a `ulong` above `long.MaxValue`, which it reads as negative and `ulongValue` holds. A `uint`-backed enum reads 2^31 and up as negative through `intValue`, and an `intValue` write of a negative stores 0 there. A `char` field is `SerializedPropertyType.Character`. A finite double beyond float's range written into a float field stores infinity, and 1e-300 stores 0. A `long`- or `ulong`-backed enum field logs "Unsupported enum type" and is not serialized. | yes | yes |

### What the drawers do because of this

- **Expressions** are compiled once and called through delegates made once, so no per-frame path runs reflection (I1).
  The compiled delegates are called directly, never through `DynamicInvoke` (I2). A struct field on a path is emitted as a
  field access, so it changes in place as C# changes it (I3). An interface-typed step sorts the interfaces it extends
  itself instead of trusting `GetInterfaces()` (I4); [Decisions.md, K18](Decisions.md#k18).
- **Message boxes** use the one calibrated style on both versions and let GUILayout measure the text (I5,
  [Decisions.md, K20](Decisions.md#k20)). The recorder applies Odin's rounding of fractional blocks, which differs from
  GUILayout's by at most a pixel (I6, [Decisions.md, L11](Decisions.md#l11)).
- **Row metrics** of `ButtonGroup`, `EnumToggleButtons` and `[TextArea]` take the measured style sizes per version, so a
  `ButtonGroup`'s half-pixel split rounds half to even on 2022.3 (I7; [Decisions.md, L14](Decisions.md#l14),
  [L17](Decisions.md#l17), [L18](Decisions.md#l18)).
- **Popup picks** reach the inspector as a command event that is handled before `SendEvent` returns, so an answer no
  drawer takes in that event is dropped (I8, [Decisions.md, K23](Decisions.md#k23)). The object-selector route cannot be
  driven reliably by script; it is a person check.
- **`MinMaxSlider`** writes only a thumb that moved by more than float rounding
  (I9, [Decisions.md, Q03](Decisions.md#q03)).
- **Theme.** Cached styles are rebuilt when the skin differs from the one they were built under, and built-in icons load
  per skin through `FindTexture` (I10, [Decisions.md, K25](Decisions.md#k25)).
- **Writes of whole numbers and enums** check the range before any setter, because a setter saturates silently, and go
  through `longValue`, or `ulongValue` for a `ulong` (I11; [Decisions.md, Q20](Decisions.md#q20),
  [K23](Decisions.md#k23)).

### Left for a person

- A real switch of the editor theme in Preferences, with the drawers in view (I10).
- A pick in Unity's object selector, with the mouse, on both versions (I8).

## Editor facts the collections rest on

The list, managed-reference and inline-editor drawers rest on more facts about Unity's editor. They were read on
2026-12-11 in the Odin-free fixture projects, by scratch editor scripts on the collection fixtures, in batch mode or in an
editor that was not in front. SP1 to SP7 were asked before the drawers were written; the others turned up while they were
built. Where a fact came from Unity's own assemblies, it was read from their IL, never from a decompiled source.

### Results

| # | Question | Observed | 6000.3 | 2022.3 |
|---|---|---|---|---|
| SP1 | Does `EditorApplication.contextualPropertyMenu` fire for a header Quetz draws itself? | Yes, on a ContextClick inside `EditorGUI.BeginProperty` and `EndProperty` over the foldout header of a list, of a managed reference and of an element row. Items added there come at the end of the menu. Unity's own items: `Copy Property Path`, `Copy` and `Paste` on a list header, `Copy Property Path` on a managed reference, and `Duplicate Array Element` and `Delete Array Element` added on element rows. With the GUI disabled (`ReadOnly`, a false `EnableIf`) the hook is not called, so a managed reference then has no menu at all. `EditorGUI.FillPropertyContextMenu` exists and works only inside `OnGUI`; on 2022.3 its one overload takes a `VisualElement` | yes | yes |
| SP2 | Does one `DeleteArrayElementAtIndex` remove an element that holds an object? | Yes: a non-null material, a sub-asset ScriptableObject, a prefab GameObject and a managed-reference element each went with one call. Older Unity versions set an object element to null first | yes | yes |
| SP3 | Does Unity copy a managed reference when it copies an element? | No. `InsertArrayElementAtIndex` at the start or in the middle of a `[SerializeReference]` list makes the new slot share its neighbour's id, and the ids inside it; at the end, and a growth of `arraySize`, leave null slots. On a list of composites that hold references, an insert, a growth and `DuplicateCommand` all share; `DuplicateCommand` on a reference element shares too. `managedReferenceValue` and `boxedValue` return the live instance, so writing one back aliases it, and one new instance written into two slots keeps one id. `managedReferenceId` has a public setter on 6000.3 | yes | yes |
| SP4 | Can a composite element that holds `[SerializeReference]` fields be written whole through `boxedValue`? | Yes. The references get new ids, nulls land, and the other fields land too | yes | yes |
| SP5 | How does Unity report a managed reference whose type no longer loads? | `SerializationUtility.HasManagedReferencesWithMissingTypes` and `GetManagedReferencesWithMissingTypes` find it, but the slot reads id −2, an empty type name and null, and `EditorJsonUtility` writes −2 as well, so the slot cannot be matched by its id. The asset's text names it: a `rid:` line in the object's block | yes | yes |
| SP6 | What is the `prefabOverride` of a list in Odin's dumps? | The flag of its `Array.size`: in a production project's golden master the 66 overridden lists are exactly those whose length is overridden; 42 lists with only their elements overridden, which Unity's own flag marks, are false. A managed reference's record follows the property's own flag only for a new or retyped reference | yes | yes |
| SP7 | When does `EditorUtility.GetDirtyCount` move? | `DuplicateCommand` or `DeleteCommand` with Apply, and Unity's own Duplicate and Delete menu functions, add 1 (on 2022.3 the menu's Duplicate adds 2), and do not rebuild the Inspector's editors. Undo and redo add 1 to 3. A project write with `SetDirty` adds 1, without it 0. `SaveAssets` resets the count to 0, and a reimport after a save leaves it at 0 and keeps the object | yes | yes |
| SP8 | Does an `AdvancedDropdownItem.id` that the caller sets reach `ItemSelected`? | No. The items carry Unity's own ids, and a value set through `id` does not hold | yes | not run |
| SP9 | What does `SerializedProperty.arraySize` report for a `List<T>` over several targets of different lengths? | The smallest length. After a managed reference whose type differs between the targets, the first target's length | yes | yes |
| SP10 | How does Unity handle the Duplicate, Delete, SoftDelete, Copy and Paste commands for a property? | At the next `BeginProperty` or `EndProperty` of the property whose last control has keyboard focus, whatever `editingTextField` says: Delete and SoftDelete queue a `DeleteCommand` until the property stack empties, Duplicate calls `DuplicateCommand`, Copy and Paste go through the property clipboard. It uses the ValidateCommand without acting on it. The IL of these methods is the same on both versions | yes | yes |
| SP11 | How does GUILayout lay out nothing? | `GUILayout.Space(0)` is passed over for margins: 0 wide, at the previous block's bottom, and the next block keeps its 2 px gap. An empty vertical group with `GUIStyle.none` stretches to the full width, 0 high, and adds a margin gap | yes | not run |
| SP12 | What does a save write after Ctrl+Z brought back a reference to a sub-asset that was destroyed without Undo? | `{fileID: 0}`, not the old file id. Unity keeps the loaded object in memory, which still reads as a dangling reference until the asset reloads | yes | yes |
| SP13 | What does `Undo.GetCurrentGroupName()` return after an empty `Undo.IncrementCurrentGroup()`? | On 2022.3 the previous step's name; on 6000.3 the name of the last record | yes | yes |
| SP14 | How do synthetic events behave on list headers? | A synthetic `ContextClick` reads as `Ignore` outside a real click, so a menu cannot be driven by script. Unity's foldout uses the first `DragUpdated` over it to start its hover-to-open timer, so a single synthetic `DragUpdated` over a header's title reads visual mode None | yes | not run |
| SP15 | What does Unity report over several targets for an array longer than `SerializedObject.maxArraySizeForMultiEditing` (64 by default)? Read on 2026-12-14 | Only whether the lengths differ. With equal lengths `hasMultipleDifferentValues` is false whatever the arrays hold. When every target's array is past the limit, `arraySize` is 0 and no element is found. A string counts as an array of its UTF-8 bytes, and an `AnimationCurve` with more than 64 keys has the same gap. `stringValue` then skips a write that equals the first target's text. `DataEquals` and `contentHash` on one target each stay right. A raised limit takes effect after `SetIsDifferentCacheDirty` and `Update`; until then the mixed flags belong to other properties | yes | yes |

### What the collections do because of this

- **Menus** go through `contextualPropertyMenu` on the scope of the header or row (SP1). For a header drawn with the GUI
  disabled, Quetz builds the menu itself, with Unity's items and its own all disabled (PR1 below); the header is not drawn
  enabled for its menu, which would enable Paste ([Decisions.md, Q33](Decisions.md#q33)).
- **Remove** still repeats the delete until the size dropped, for versions that null an object element first (SP2;
  [Decisions.md, K27](Decisions.md#k27)).
- **Copies of managed references** are new instances made by walking the source by path, and every copy Unity makes is
  checked for shared ids (SP3, SP4; [Decisions.md, K29](Decisions.md#k29)). A composite element is written whole through
  `boxedValue`, with a child-by-child fallback.
- **Missing types** are placed by the asset's text (SP5; [Decisions.md, D18](Decisions.md#departures-from-odin)).
- **The recorder** writes a list's `prefabOverride` from its `Array.size` (SP6; [Decisions.md, L23](Decisions.md#l23)).
- **Changes from outside** count when a target's dirty count moved and is above 0, not only when it rose, so a change
  after a save is seen (SP7; [Decisions.md, K26](Decisions.md#k26)).
- **Dropdown picks** are mapped back to items by reference, then by a unique name, never by `id` (SP8).
- **Shared rows** take the smallest per-target length, read per target (SP9; [Decisions.md, K27](Decisions.md#k27)).
- **Long strings and lists** over several targets: the tree raises Unity's limit (SP15;
  [Decisions.md, K39](Decisions.md#k39)).
- **Row commands** are taken before a row's first control, so Unity's property handling never acts on a row
  (SP10; [Decisions.md, Q15](Decisions.md#q15)).
- **A null `CompletelyHidden` member** is a zero space on 6000.3 and an empty block on 2022.3, the shapes Odin records on
  each version (SP11; [Decisions.md, L25](Decisions.md#l25)).
- **Checks of undo** count `Undo.GetRecords`, not the group name (SP13). Menus, drags and the type popup are person checks
  (SP14).

### Left for a person

- SP8, SP11 and SP14 on 2022.3.
- A real right-click and a real drag on lists and managed references, on both versions (SP1, SP14).

## Editor facts the parity round rests on

The parity and performance round read these on 2026-12-11 and 2026-12-12, in the Odin-free fixture projects and on copies
of the production projects, by scratch editor scripts. What Odin does was observed in the same round and stands in
[Decisions.md](Decisions.md#later-observations), O9 to O18. Where a fact came from Unity's own assemblies, it was read from
their IL, never from a decompiled source.

### Results

| # | Question | Observed | 6000.3 | 2022.3 |
|---|---|---|---|---|
| PR1 | Can a property menu be built while the GUI is disabled? | Yes. `EditorGUI.FillPropertyContextMenu`, the builder `EndProperty` uses, reads `GUI.enabled` itself: it returns Unity's items with Copy and Paste disabled and calls no hook. It is internal, with a different overload on each version | yes | yes |
| PR2 | What does Unity keep of a managed reference whose type is missing? | Its data, as long as the slot keeps its index. Writing null to the slot changes nothing, because Unity already reads it as null. A move of the slot, and an insert, a remove or a move before it, make the next save write null there; an undo brings the data back. `ClearManagedReferenceWithMissingType` clears the slot, and undo does not bring it back | yes | the null write and the move only |
| PR3 | Which editor does Unity pick for several objects of a type whose project editor lacks `CanEditMultipleObjects`? | Not that one. Its lookup for several objects goes on to the fallback editors, so a fallback editor that can edit several objects gets the selection. With none, the result is Unity's default inspector | yes | yes |
| PR4 | Does `boxedValue` return a row of a closed generic class? | On 6000.3 yes. On 2022.3 Unity refuses the type with an error | yes | no |
| PR5 | May a serialized field be named `references`? | No. Unity writes an object's managed references under that key: it logs that the field is serialized twice, and a copy of the object loses the values | yes | not run |
| PR6 | What does a glyph that the editor's font lacks cost? | TextCore loads the fallback font faces that have it, once per domain. The triangles of the paging controls loaded two Windows faces and cost 33 to 38 ms in the first paged list drawn | yes | not run |
| PR7 | Does it cost anything that `EditorGUI.PropertyField` looks up the property's handler again? | Nothing measurable: 3.03 to 3.24 µs per field with the second lookup and 3.09 to 3.34 µs without it | yes | IL only |
| PR8 | In what order does Unity undo and redo an array write and the creation of a sub-asset made in one step? | Undo replays the records backwards. Redo writes the array before it creates the sub-asset again, so the array in memory holds a dead reference until the asset is loaded again; the saved file is right | yes | yes |

### What the package does because of this

- **The menu of a disabled header** is built with Unity's builder, found by reflection once. Without it Unity's own menu
  stays (PR1; [Decisions.md, Q33](Decisions.md#q33)).
- **The box of a missing type** goes away when its slot moves and stays when `None` is picked (PR2;
  [Decisions.md, K29](Decisions.md#k29)).
- **The fallback editors** draw Unity's default inspector for such a selection (PR3; [Decisions.md, K37](Decisions.md#k37)).
- **Copy on a row** leaves the clipboard empty, and logs why, when Unity cannot read the row (PR4;
  [Decisions.md, K35](Decisions.md#k35)).
- **The paging controls** still draw their arrows as text. The cost comes once per domain and no budget reads it (PR6;
  [Baseline.md](Baseline.md#quetz-against-odin-2026-12-12)).
- **Catalogs that create and destroy sub-assets** register new ones before they record the array (PR8;
  [Decisions.md, K27](Decisions.md#k27)).

A note for anyone who runs the tools on 2022.3: on the machine used here that editor sometimes fails to compile Unity's
built-in shaders at startup (`Couldn't open include file 'HLSLSupport.cginc'`) and then draws its windows magenta. Odin
and Quetz look the same then, and layout, values and dumps are not affected. Inspect All reports the messages as console
errors. Restart the editor when a picture is needed.

### Left for a person

- A real right-click on a disabled list header and on a disabled managed reference, on both versions (PR1).
