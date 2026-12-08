# Golden master

The golden master records what the inspector draws for every object Quetz will take over. The Odin dump is taken
before migration and the Quetz dump after it, and the two are compared black-box. The Odin side uses only Odin's
public API, as documented in `Sirenix.OdinInspector.Editor.xml`.

## Odin dump (assembly `PD.QuetzInspector.OdinBridge`)

The assembly compiles only while `ODIN_INSPECTOR` is defined, so it disappears together with Odin.

Menu entries live under **Tools ▸ Quetz ▸ Golden Master**:

| Menu | Does |
|---|---|
| Dump Odin (Whole Project) | Dumps every relevant asset, sub-asset and prefab component, the components in every enabled Build Settings scene, multi-target pairs, and one default instance per relevant type |
| Dump Odin (Selected Assets) | Dumps only the selected assets, prefabs, scenes or folders, without type defaults. Use it for fixtures and quick checks |
| Dump Odin Drawer Settings | Writes every public `GeneralDrawerConfig`, `InspectorConfig` and `PersistentContextCache` value as this user sees it ([Decisions.md, Q12](Decisions.md#q12)). Each designer runs it once |
| Compare Two Dumps Exactly... | Determinism check: two dumps of one commit must match line for line, except the header timestamp |

### Command line

Use the command line for automation:

```
Unity -projectPath <project> -executeMethod PD.QuetzInspector.OdinBridge.OdinGoldenMasterDumper.RunFromCommandLine [-gmOut <file>] [-gmNoTypeDefaults] [-gmQuit]
```

It needs an interactive editor, not `-batchmode`, because rects come from real repaints. `-gmOut` is taken relative
to the project root.

With `-gmQuit`, the editor exits with one of these codes:

| Exit code | Meaning |
|---|---|
| 0 | The dump was written |
| 1 | The dump failed or was cancelled |
| 2 | The dump could not start |

### Output files

Dumps go to `Library/QuetzInspector/GoldenMaster/<tool>-<project>-<commit>[-dirty][-selection][-n].jsonl.gz`. That folder is
outside version control. An existing dump is never overwritten: a second dump of the same commit gets the next free
number.

### What a dump touches, and what it puts back

- **Starting.** A dump refuses to start while a loaded scene has unsaved changes, during play mode, compilation or an
  import, or while a baseline runs ([Baseline.md](Baseline.md)). A dump must not record unsaved edits.
- **While running.**
  - Assembly reloads and auto-refresh are held back.
  - Any of these cancels the dump, so that its cleanup still runs:
    - entering play mode;
    - a reload that still happens;
    - quitting the editor;
    - closing the dump window.
- **Odin settings.**
  - For the duration of the dump, Odin's persistent context caching and foldout animation are off.
  - Both are per-user values that every project on the machine shares. They are restored first, before the file is
    finished, whatever happens.
  - The values in force are recorded in the header, together with every other drawer preference that shapes a dump.
- **Scenes.**
  - Scenes the dump opened are closed without saving.
  - A Build Settings scene that sat unloaded in the Hierarchy is unloaded again rather than removed.
  - A scene that was already open is drawn in place. If drawing dirties it, a warning asks you to revert it.
- **Dirtied objects.** Drawing can mark objects dirty: a project value drawer that heals stale data on draw, for example.
  Every object in the target's file whose dirty count moves is put back:
  - an asset is unloaded, so it reloads from disk;
  - a prefab or scene object has its dirty flag cleared.

  The entry records `dirtied` and a note per object, and `wasDirty` when the target was already dirty before drawing.
- **Saving.** While a dump runs, its cleanup included, every asset and scene save is refused, whoever asks for it: a
  project drawer that saves what it healed, or Unity itself. Each refused file is named once in the editor log. The
  objects stay dirty, so the put-back above restores those in the target's file
  ([Spikes.md, M10](Spikes.md#baseline-measurement)). An object in another file stays dirty after the dump. Revert the
  files the log names before saving anything.
- **Forced expansion.** Whatever the forced pass opened is closed again before its tree is released, so expansion
  state that Odin shares between trees is left as it was.
- **Type defaults.** These are created hidden (`HideAndDontSave`). A component is added to an inactive GameObject, so
  `[ExecuteAlways]` code does not run. Each default is destroyed right after drawing. ScriptableSingletons and
  `[FilePath]` types are skipped.

### How a target is drawn

- **Host window.** Every pass uses a fresh `PropertyTree`. It is drawn in a utility window 450 px wide, inside
  `EditorStyles.inspectorDefaultMargins`. The inspector's default label width, hierarchy mode and wide mode are used, and
  `DrawMonoScriptObjectField` is set as `GeneralDrawerConfig` says.
- **Drawn in a container, as the Inspector draws.** The window draws in an `IMGUIContainer` in its own panel, not in
  `OnGUI`. Odin draws some Unity drawers as UI Toolkit elements beside its IMGUI: `[Min]`'s, and drawers that exist only
  in UI Toolkit. In a plain `OnGUI` there is no panel for those elements, and the layout of the whole object breaks: NaN
  positions on 6000.3, collapsed fields on 2022.3 ([Spikes.md, M8](Spikes.md#baseline-measurement)).
- **Frames.** One frame is one Layout and one Repaint, and nothing else is drawn until the dump has read the result. A
  pass repeats frames until a fingerprint of the rects and states, at the recorded precision, is equal on two
  consecutive frames.
  - The default pass stops after at most 6 frames.
  - The expanded pass opens every drawn property that has children, frame by frame, and stops after at most 24
    frames.
  - A pass that runs out of frames gets a note and counts in `footer.unsettled`.
  - A forced expansion that drew no child gets a note.
  - A frame that is not repainted within 30 seconds fails the pass with a timeout.
- **Inline editors** keep their default state in the expanded pass. Their content belongs to the edited object, which
  is dumped as its own entry. Catalog sub-assets are asset entries of their own, for example. The Quetz dumper
  follows the same rule.
- **Drawn properties.** A property counts as drawn once Odin reports a draw: `DrawCount` above zero or a non-empty
  `LastDrawnValueRect`. The children of a property that was never drawn are not visited.
- **Labels.**
  - Labels are recorded as drawn. A probe drawer sits just above the value drawers and below the attribute drawers,
    so it sees the label after `LabelText` and `HideLabel` have run (`labelSource = drawn`).
  - The probe joins drawer chains only while a dump runs. Where it never ran (groups, methods), the cached
    `InspectorProperty.Label` is recorded instead (`labelSource = cached`).
- **Context menus.** Captured from the expanded pass for these roles:
  - the first list header;
  - the first row of that list;
  - the first composite, a class or struct that is not one of Unity's value types.

  Each role is captured once per type, across the type's instances until all three are found. GenericMenu has no
  public item list, so the texts come from Unity's private `m_MenuItems`. An item without a callback is suffixed with
  "(disabled)", and a missing field reads `<unavailable>`. `Paste Element` is left out: Odin offers it only while the
  clipboard holds a compatible value ([Decisions.md, Q33](Decisions.md#q33)), so it would make a dump depend on what
  the person running it last copied. The Quetz dumper leaves it out too.
- **Editor type.** The editor Unity would use is read from Unity's internal `CustomEditorAttributes` lookups, without
  creating the editor, because project editors have side effects in `OnEnable`. When those lookups change, the field
  reads `<unknown>`.

### Which objects are recorded

A MonoBehaviour or ScriptableObject type is recorded when any of the following holds:

- the type, one of its members, or a type it serializes carries an Odin attribute;
- it carries an attribute that a project `OdinAttributeDrawer` targets;
- it holds a value type that a project `OdinValueDrawer` targets, open generics included;
- it holds a `[SerializeReference]` field in project code.

This is the same walk Quetz's activation will use with Quetz attributes (`InspectorFeatureScanner`), so both dumps
visit the same objects.

Candidate files come from the `m_Script` GUIDs in the text-serialized `.asset`, `.prefab` and `.unity` files. A prefab is
also a candidate when a prefab it derives from holds a relevant script, transitively through `m_SourcePrefab`: prefab
variants and prefabs that nest other prefabs keep their inherited components' scripts in the source file.

Every project type that the walk does not select goes into the census, together with the editor Unity resolves for
it. A type with its own custom editor is not drawn by Odin today, so it can be told apart.

## Record format

Each file is gzip-compressed JSON Lines, and every line has a `record` field. The structures are in
`Editor/Diagnostics/GoldenMasterSchema.cs`.

| Record | Content |
|---|---|
| `header` | schema version; tool and its release (`OdinInspectorVersion.Version`); project, branch, commit, `workingTreeDirty`; Unity version; inspector width; scope; `dirtyLoadedScenes`; `settings` (the drawer preferences in force); `generatedUtc` |
| `entry` | one target: `key`, `kind`, `type`, `targetCount`, `editorType`, `dirtied`, `wasDirty`, `error`, `notes`, `properties` (default pass), `expanded` (forced pass), `contextMenus` |
| `census` | a type left to Unity's default inspector: its resolved `editorType`, instance and file counts, `nonObjectCollections`, `nestedInitializers` |
| `footer` | counts of entries, errors, dirtied entries, entries that were already dirty, unsettled passes and census records; `cancelled` |

### Entry keys

| Kind | Key |
|---|---|
| `asset`, `subasset` | `<asset guid>:<local file id>` |
| `prefabComponent` | `<prefab guid>:<object path>:<component index>` |
| `sceneComponent` | `scene:<scene path>:<object path>:<component index>` |
| `pair` | `pair:<key a>+<key b>`: the first two recorded objects of one type, drawn as one multi-object tree |
| `typeDefault` | `type:<type name>` |

An object path is `Name#siblingIndex` per level, starting at the root. The component index counts all components on
the GameObject, including missing scripts.

### Property fields

- **Paths.**
  - `path` is the normalized member path: group segments are dropped, element indices are written as `[i]`, and
    methods end with `()`. A group node's own path is its owner's path plus `#<GroupID>`.
  - `unityPath` is Unity's property path, with `.Array.data[i]` written as `[i]`.
- **Kind and position.**
  - `kind` is one of `value`, `method`, `group`, `list`, `managedRef`, `inlineEditor`.
  - `depth` and `siblingIndex` give the position in the tree.
  - `groupKind` and `groupId` are set for a group node and for an immediate member of a group.
- **Label and state.**
  - `label`, `labelHidden` and `labelSource` describe the label.
  - `visible`, `enabled` and `expanded` give the property's state.
- **Value.**
  - `valueType` is the declared type. `managedType` is the concrete type of a managed reference, or `null`.
  - `valueState` is Odin's value state for multi-target trees, for example `collectionLengthConflict` or
    `referenceValueConflict`.
  - `targetManagedTypes` and `targetCounts` give per-target types and list counts when more than one target is drawn.
  - `value` is informational and is never compared.
- **Other fields.**
  - `attributes` lists the attributes by short name.
  - `x`, `y`, `width` and `height` are `LastDrawnValueRect`, rounded to 0.01 px.
  - `prefabOverride` marks a value or list length changed from the prefab.
  - `list*` are the derived list settings, from `ListDrawerSettings` or `TableList` and the drawer preferences. They are
    checked for consistency only.

## Determinism check (Phase 0 exit criterion)

1. Take two dumps of the same commit.
   - Taking both in one editor session is valid only when the first dump's `footer.dirtied` is 0. Otherwise the first
     dump's heals would show up in the second.
   - Even then, session-only preview fields can differ between runs. For a clean check, restart the editor without
     saving between the two dumps.
2. Run **Compare Two Dumps Exactly...** on the two files. It refuses to compare a file with itself.
3. Treat every difference other than the header timestamp as a defect, either in the dumper or in a project getter that
   is not deterministic.

## Observed in a live editor (Unity 6000.3.20f1, Odin 3.3.1.13, 2026-12-07)

The dumper was run in a production project of about 800 recorded objects, against the parity fixtures and against the
whole project:

- **Whole project.**
  - 805 entries in about a minute: 74 assets, 147 sub-assets, 246 prefab components, 208 scene components, 32 pairs and
    98 type defaults.
  - The census holds 206 types.
  - No pass failed to settle, and nothing timed out, even with the editor in the background.
- **Labels.**
  - The probe drawer runs after `LabelText` and `HideLabel`. In the fixtures, `[LabelText("Display Name")]` is recorded
    as drawn "Display Name", and a `[HideLabel]` member as drawn and hidden.
  - Where an attribute drawer ends the chain first, the label is derived. A `[ShowInInspector][DelayedProperty]
    [LabelText("Id")]` property is recorded as derived "Id".
  - Of the recorded labels, 86 % were drawn, 1.4 % derived and the rest cached; the cached ones carry no label attribute.
- **Expansion.** A `State.Expanded` write between frames takes effect: the expanded pass draws the children of
  collapsed composites. Members drawn by a single control, such as a MinMaxSlider `Vector2`, keep their children
  undrawn, and the forced-expansion note records it.
- **Paths.**
  - Root-level groups get `#<GroupID>`, for example `#Row`.
  - Nested groups nest by id: `#Params` holds `#Params/Left`.
  - A group inside a member continues that member's path: `inlineValue.#_DefaultHorizontalGroup`.
- **Prefab variants and pairs.**
  - Variants are dumped, overrides included. A vehicle variant whose own file holds none of the relevant scripts gives
    10 components, with their overrides flagged.
  - The fixture pair records `collectionLengthConflict` with per-target counts, and `referenceValueConflict` with
    per-target managed types.
- **Determinism.** Two fixture dumps in one session match line for line, and so do two consecutive whole-project dumps:
  1013 lines each, no difference. The very first dump of a session can still differ from later ones in session-only
  state. In the fixture, a non-serialized `[ShowInInspector]` string property read `''` in a freshly created object
  and `null` once it had been reloaded from disk. This is why the check compares later dumps, or runs in a fresh
  editor.
- **Leaving the project clean.**
  - After a dump, Odin's caching flag and foldout animation are back to their values.
  - The scenes it opened are closed, no hidden default object is left, and no persistent asset is dirty.
  - `git status` shows no change made by the dump, and no Odin config file on disk changed. `EnableCaching` is
    restored to its original value, `true` on that machine.
- **Side effects that remain.**
  - Opening Build Settings scenes additively runs their `[ExecuteAlways]` `Awake`, so an audio middleware can warn
    about a second manager while two scenes are open.
  - Drawing one config dirtied it. The dump records that and unloads the asset, so nothing is saved.

## A second project, from the command line (Unity 6000.3.20f1, Odin 3.3.1.13, 2026-12-08)

A second production project had no `Library` on this machine. It was imported once in batch mode for Android, then
dumped twice with `-executeMethod … RunFromCommandLine -gmQuit`, each time in a freshly started editor:

- **Whole project.** Each dump has 1291 entries and a census of 317 types, with 0 errors, 0 dirtied, 0 already dirty
  and 0 unsettled.
- **Determinism.** The two files match line for line, 1610 lines each. Only the header's `generatedUtc` differs.
- **Leaving the project clean.** Nothing the dump drew changed on disk. The editor session itself did:
  - A TextMesh Pro dynamic font asset lost its atlas data. The batch import alone did the same.
  - Two render textures and two settings files were saved again on exit with identical content. Only the line endings
    changed, and that happens in a working copy that checks text out with CRLF. The render textures appeared only in
    the sessions that opened the Build Settings scenes.

  Restoring these files from git returned the tree to the package change alone.

**Correction, same day.** These two dumps were taken while the host drew in `OnGUI`, and their geometry is wrong for
every object that holds a field Odin draws as a UI Toolkit element: Unity's `[Min]`, or a drawer that exists only in UI
Toolkit ([Spikes.md, M8](Spikes.md#baseline-measurement)). 573 entries had NaN for every `y` and height, and 123 more
were partly wrong. The project was dumped again with the host drawing in a container:

- No entry has a NaN rect.
- 696 entries changed, every one of them an object with such a field, in its own properties or in the inline content
  of its list elements. The other 595 entries are byte-identical.
- Two such dumps match line for line once `Paste Element` is left out of the context menus. In one of them it had
  appeared because of what was on the clipboard, which is why the dumper now leaves it out.

Only dumps taken with the container host count.

## A third project, on Unity 2022.3 (2022.3.62f2, Odin 3.3.1.13, 2026-12-08)

This is the first dump on the 2022.3 lane. The project's Odin had Odin Validator installed and Editor Only Mode on. It
was checked out as a git worktree in another folder and drive, imported once in batch mode for Android, then dumped
twice from the command line, each time in a freshly started editor:

- **Compile.** The package's runtime, editor and bridge assemblies compiled with no error and no warning.
- **Whole project.** Each dump has 2685 entries and a census of 566 types:
  - 1687 scene components, 458 prefab components, 220 sub-assets, 190 assets, 91 type defaults and 39 pairs;
  - 0 unsettled;
  - Odin drew 2627 entries. Project editors drew the rest.
- **Determinism.** The two files match line for line, 3253 lines each. Only the header's `generatedUtc` differs.
- **One error.** One type's default instance could not be created. The entry records that, and the dump goes on.
- **127 dirtied**, in both dumps alike: 102 sub-assets, 15 assets and 10 pairs.
  - The project has a value drawer that loads a resource reference while drawing, as in Decisions.md Q28.
  - Its calls show up in the editor log during the dump. Whether it caused all 127 is not checked.
  - The dump put every dirtied object back, and none of them changed on disk.
- **Project name.** The header's `project` is the folder name, so a worktree records its own folder's name. A
  comparison must use the same folder for both tools, or ignore the field.
- **Leaving the project clean.** Nothing the dump drew changed on disk. The editor session saved two render-pipeline
  assets and two settings files again on exit with identical content, and only their line endings changed. The batch
  import did the same to fifteen asset-group files. Restoring them from git left only the package change.

**Correction, same day.** The `OnGUI` host broke this project's layout too, with a different symptom from 6000.3: each
`[Min]` field had zero height, and the fields after it overlapped. The project was dumped again with the container host:

- 348 entries changed, every one of them an object with a `[Min]` field, in its own properties or in the inline
  content of its list elements.
- The other 2337 entries are byte-identical.
- Two such dumps match line for line.

Still to observe:

- the cost on the largest catalogs, timed per object;
- whether the progress bar's Cancel reaches the dump;
- why drawing dirties the first project's config and the third project's 127 objects. [Decisions.md, Q28](Decisions.md#q28)
  shows that a value drawer which rewrites its value while drawing dirties the owner on the first draw. Whether that
  is the cause here is not checked yet;
- the one project still to dump on 6000.3, once its editor is free.
