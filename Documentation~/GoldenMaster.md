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

This is the same walk Quetz's activation uses with Quetz attributes (`InspectorFeatureScanner`), so both dumps visit
the same objects ([Decisions.md, K1](Decisions.md#k1)).

Candidate files come from the `m_Script` GUIDs in the text-serialized `.asset`, `.prefab` and `.unity` files. A prefab is
also a candidate when a prefab it derives from holds a relevant script, transitively through `m_SourcePrefab`: prefab
variants and prefabs that nest other prefabs keep their inherited components' scripts in the source file.

Every project type that the walk does not select goes into the census, together with the editor Unity resolves for
it. A type with its own custom editor is not drawn by Odin today, so it can be told apart.

## Quetz side

The Quetz dump, the tolerant compare and Inspect All are part of the editor assembly (`PD.QuetzInspector.Editor`), so
they work once Odin is gone. Their menu entries are under **Tools ▸ Quetz**:

| Menu | Does |
|---|---|
| Golden Master ▸ Dump Quetz (Whole Project) | Draws every object the Odin dump would record, with Quetz, and writes the same records |
| Golden Master ▸ Dump Quetz (Selected Assets) | The same for the selected assets, prefabs, scenes or folders, without type defaults |
| Golden Master ▸ Compare Odin and Quetz Dumps... | The tolerant compare below, over every entry (scope `all`, phase 6, without an oracle), with a report |
| Inspect All | Draws every activated object and reports anything that drawing must not do |

### Quetz dump

```
Unity -projectPath <project> -executeMethod PD.QuetzInspector.Editor.Diagnostics.QuetzGoldenMasterDumper.RunFromCommandLine [-gmOut <file>] [-gmNoTypeDefaults] [-gmScope "<path>;<path>"] [-gmPage <n>] [-gmQuit]
```

`-gmPage` draws every paged list on page n, counted from 1 and clamped to the pages there are. Odin's dumper has no such
option, so a dump of a later page is checked against the rules of [Decisions.md, L20](Decisions.md#l20), not against an
Odin dump. The page stays set for later dumps of the same editor session: end such a run with `-gmQuit`.

`-gmScope` limits the dump to assets, prefabs, scenes or folders, as **Selected Assets** does. Everything else follows
the Odin dump: an interactive editor, the exit codes, the file name with the tool `quetz`, the targets, the host window
and its frames, the notes, refused saves, scenes, type defaults, the context-menu rule and the put-back of dirtied
objects. It differs in these ways:

- **A fresh tree per pass,** with an expansion overlay. Everything starts collapsed, and Quetz's own expansion store
  (`Library/QuetzInspector/Expansion.json`) is neither read nor written. The forced pass opens every drawn node that has
  children, vectors, `Rect`s, groups and `InlineProperty` hosts included, as Odin's does.
- **The put-back also clears the object's undo,** so the undo step of a heal goes with it.
- **The header.**
  - `tool` is `quetz`.
  - `toolVersion` is `<package version>+<commit>[-dirty]`. A git install gives its resolved commit. A local or
    embedded package runs git in its own folder, where `-dirty` counts tracked changes under that folder only. Any
    other install gives the plain version.
  - `settings` holds `Quetz.ShowScriptField`, `Quetz.ExpandFoldoutByDefault`, `Quetz.ExpansionPersistence`,
    `Quetz.FoldoutAnimation`, `Quetz.UnityInternalsDegraded` and `Quetz.CanSkipDecorators`.
- **Collections.** The forced pass opens lists, their first page only, managed references and tables, and never an
  inline editor, as Odin's does. A table's rows are drawn but neither recorded nor counted as drawn, as in Odin's
  records. An inline editor's members are drawn by a nested tree, which is not recorded: its height reaches the inline
  editor's record ([Decisions.md, L25](Decisions.md#l25)).
- **Unity's remembered foldouts.** A field that Unity draws keeps its `isExpanded` per script class in
  `Library/InspectorExpandedItems.asset`. Delete the file, with no editor open, before dumping either side.

### The recorder

`QuetzPropertyRecorder` turns a drawn tree into the Odin dump's records, with Odin's meaning, reading only what the
drawing stored:

- **Drawn.** A node counts as drawn once a Repaint drew it.
  - A member hidden by a condition counts as drawn: it is recorded with a zero rect, `visible` false and no children.
  - So does a group none of whose members is visible, at the root or in a stack of members; as a column of a
    `HorizontalGroup` neither is recorded.
  - The children of a node that was never drawn are not visited. The `x` and `y` of a `MinMaxSlider` member are never
    drawn, so never recorded, as in Odin.
- **Rects** follow Odin's rule for rows of fractional height: a block spans from the rounded exact start of its first
  row to the rounded exact end of its last ([Decisions.md, L11](Decisions.md#l11)). A `BoxGroup` records its box, a
  `TitleGroup` its title row and members, a `ButtonGroup` its row, and each grouped button its cell; a hidden grouped
  button records a zero rect.
- **Position.** `siblingIndex` counts every member of the parent, drawn or not. A group node sits at the depth of its
  owner's other children and counts as an ancestor of its members.
- **Labels.** `labelSource` is `drawn` for visible members and components, and `cached` for hidden members, groups and
  methods. A Unity-object member that `AssetSelector` draws records `label` `""` and `labelHidden` true while its
  label is drawn, as Odin records it ([Decisions.md, Q18](Decisions.md#q18)).
- **`enabled` and `guiEnabled`.**
  - `enabled` is Odin's flag: the member's own `EnableIf`, `DisableIf`, `DisableInPlayMode` and `DisableInEditorMode`
    only. Odin also writes true under `ReadOnly`, inside a disabled composite and on a get-only property, so the compare
    ignores it.
  - `guiEnabled`, which only Quetz writes, is `GUI.enabled` as the node starts drawing. The Odin bridge writes false.
- **`valueState`,** when several targets disagree:
  - `referenceValueConflict` for a Unity object, and for a managed reference whose runtime types differ;
  - `primitiveValueConflict` for a primitive, string, enum or struct (vectors included), and for an `AnimationCurve`
    or a `Gradient`;
  - `collectionLengthConflict` for lists of different lengths;
  - `none` for a class composite.

  Otherwise a null reference is `nullReference` (a string never is, nor an `AnimationCurve` or a `Gradient`, which
  Odin records as `none`; a Unity object is judged by its serialized property, not by the field's C# value, which can be
  stale after the dump reloaded a healed sub-asset), a managed reference that an earlier slot of the pass holds too is `reference`
  ([Decisions.md, K29](Decisions.md#k29)), and anything else `none`. Targets disagree when their own values differ
  ([Decisions.md, K15](Decisions.md#k15)). An empty array that another member shares is `none`: Odin's `reference` there
  is departure D17.
- **`prefabOverride`** is set on leaf-level records: leaves, the components of vectors and of `Rect` parts, and
  fields Unity draws that are not composites. On a list record it is the flag of the list's `Array.size`, so it marks a
  length changed from the prefab ([Spikes.md, SP6](Spikes.md#editor-facts-the-collections-rest-on)). On a
  managed-reference record it is the property's own flag, also true when only a member inside is overridden, and leaves
  inside a managed reference record Unity's flag too (departure D25). Other compound records write false. So do
  `LayerMask` and `Quaternion` leaves, which Odin never flags: it resolves them with child values it does not draw.
- **Elements.** An element's path ends in `[i]`; only the rows of page 1 are recorded. Its label and `labelHidden`
  follow [Decisions.md, L22](Decisions.md#l22), its messages name it `<List> [i]`, and its attributes include the
  list's Unity decorators, which it does not draw ([Decisions.md, K33](Decisions.md#k33)).
- **`expanded`** of lists, tables and managed references follows [Decisions.md, L23](Decisions.md#l23).
- **Context menus.** Three roles are recorded:
  - `composite`, with no items, because Quetz adds none to Unity's menu ([Decisions.md, Q33](Decisions.md#q33)). The
    candidate is the first drawn composite in the forced pass whose property is a generic one with visible children,
    and whose type is neither one of Unity's value types nor a collection. Odin resolves a collection type's children as
    entries, so it never picks one.
  - `listHeader` and `listRow`: the first drawn list header and the first drawn row per type, a table's header
    included, with the items Quetz adds: `Set Collection Size`, a separator and `Clear Collection` on a header,
    `Change Type` on a managed-reference row, each written ` (disabled)` where it is, also because a visible list was
    drawn with the GUI disabled. A row of a table gives no `listRow`, as in Odin's dumps. `Paste Element` is never written:
    it depends on the clipboard.
- `listCount`, `targetCounts`, `targetManagedTypes`, `managedType` and the `list*` fields are written for `list` and
  `managedRef` records as Odin writes them, the per-target ones read live from each target. A null list that Unity
  serializes is recorded with `listCount` 0, as Odin does; only a null `[SerializeReference]` list records −1. `value`
  is information only.
- `messages` holds the member's drawn messages ([Messages](#messages)).

### Messages

The dumps cannot show a message's text, so the Quetz recorder adds a field of its own, and the compare checks it
against a hand-kept oracle.

- **The `messages` field** is a string array on every record: one `<kind>|<Severity>|<text>` entry per message, in drawn
  order, for a drawn visible record, and `[]` otherwise. `kind` is `info` (an `InfoBox`), `validation` or `fault` (a text
  Quetz could not evaluate, [Decisions.md, K3](Decisions.md#k3)); `Severity` is `None`, `Info`, `Warning` or `Error`; the
  text is verbatim, with JSON's `\n` for a line break. The Odin bridge writes `[]`. The field is additive, so the schema
  stays 1, and the compare ignores it outside the oracle check.
- **The oracle** (`-gmMessages <tsv>`) is a UTF-8 TSV with `#` comments, made of `cover` lines and rows:

  ```
  cover<TAB><entry glob>
  <entry glob><TAB><default|expanded|*><TAB><path><TAB><ordinal><TAB><kind><TAB><Severity><TAB><text><TAB><source>
  ```

  Entry globs follow the allowlist's. A text writes `\n`, `\t` and `\\` for a line break, a tab and a backslash. `source`
  names where the text was read: a `Q` answer, `FIXTURE`, `ODIN (<picture>)`, or `D5` for Quetz's departure on a pair.
- **The check.** The covered entries are the Quetz entries a `cover` glob matches. For each covered entry, pass and
  record, the recorded messages must equal that record's rows in ordinal order, a pass `*` row counting for both passes.
  A record without rows must record none, and a row whose record is missing or not drawn is a mismatch. Mismatches are
  counted per entry, pass and path. A row that no covered entry and pass used is reported as stale.
- **Report.** A Messages section, in both the `.md` and the `.json`, gives the covered entries, the records with
  messages, the rows, the mismatches (the first 20 listed) and the stale rows.

### Tolerant compare

```
Unity [-batchmode -nographics] -projectPath <project> -executeMethod PD.QuetzInspector.Editor.Diagnostics.GoldenMasterDiff.RunFromCommandLine -gmOdin <file> -gmQuetz <file> [-gmScope gate|fixtures|all] [-gmPhase 2|3|4|6] [-gmAllow <tsv>] [-gmGenerateAllow [-gmGeneratedAllowOut <tsv>]] [-gmExpect <txt>] [-gmMessages <tsv>] [-gmReport <stem>] [-gmModelOnly] [-gmQuit]
```

It runs inside the project whose dumps it reads, because the census rule and the editor mapping look at that project's
types. Batch mode is fine. Paths are taken relative to the project root. The exit code is 0 for PASS, 1 for FAIL and 2
when the compare could not start. The report is `<stem>.md` for people and `<stem>.json` for machines, by default
`Library/QuetzInspector/GoldenMaster/diff-<Quetz file name>`. `-gmScope` defaults to `gate`, `-gmPhase` to 6, and
`-gmModelOnly` leaves geometry out. The migration wizard's verify step runs the same compare at phase 6
([Migration.md](Migration.md#verify-after)).

- **Inputs.** The allowlist, the oracle and the expect file are UTF-8 with or without a byte order mark; a byte that is
  not UTF-8 reads as U+FFFD. Every input is read before anything is compared. An input that cannot be read is exit 2,
  "could not start", never a FAIL: a missing or unreadable allowlist, oracle or expect file, and a dump that is
  truncated, corrupt, empty or without a header record, or that holds a line naming a record kind that does not parse as
  that record. A line that names no record kind is skipped. A report that cannot be written is exit 2 as well.

- **Header.** `schema`, `inspectorWidth`, `unity` and `scope` must be equal. `commit`, `branch` and
  `workingTreeDirty` are reported. `tool`, `toolVersion`, `settings`, `generatedUtc` and `project` are ignored.
- **Scopes.**
  - `gate`: Odin's entries outside the parity fixtures that have no error. They get the full comparison. Before phase 4
    the entries with a `list`, `managedRef` or `inlineEditor` record in either pass of either dump are left out.
  - `fixtures`: the parity fixtures, compared in full. Before phase 4 the entries with collections get only their
    depth-0 records outside collection subtrees, on the model.
  - `all`: every entry, compared in full. This is for diagnosis.
- **Entry set.** Every entry whose type passes the scope's type filter, entries with collections included, is matched
  by key. A missing or an extra entry is an activation failure unless allowlisted.
  - `kind`, `type`, `targetCount` and `error` must be equal.
  - `editorType`: Odin's `OdinEditor` matches the Quetz fallback editor for the type's base class, MonoBehaviour or
    ScriptableObject (by entry kind when the type is not in the project). Any other editor must be equal.
  - Quetz's `dirtied` must be false unless allowlisted, and its `wasDirty` false. Odin's `dirtied` is only reported.
  - Quetz's footer must show 0 `unsettled` and no `cancelled`.
- **Properties.** Each pass is matched by `path`; a missing or an extra record fails.
  - **Compared exactly:** `unityPath`, `kind`, `depth`, `siblingIndex`, `groupKind`, `groupId`, `valueType`,
    `managedType`, `label`, `labelHidden`, `visible`, `valueState`, `prefabOverride` and `expanded`; from phase 4 also
    `listCount`, `targetCounts` and `targetManagedTypes`.
  - **`attributes`** are compared as a set, restricted to the 44 attributes of the API and `Header`, `Space`, `Range`,
    `Min`, `TextArea`, `Multiline`, `Tooltip`, `ColorUsage`, `GradientUsage`, `Delayed` and `InspectorName`.
  - **Ignored:** `labelSource`, `value`, `enabled`, `guiEnabled`, the `list*` fields, `targetManagedTypes` and
    `targetCounts` before phase 4, and `messages`, which only the oracle checks ([Messages](#messages)).
- **Built-in rules,** each counted in the report:
  - the `editorType` mapping above;
  - `expanded` is not compared on a record with no child record in either dump; from phase 6 it is, on lists, tables and
    managed references ([Decisions.md, L23](Decisions.md#l23)). Other records keep the rule: Odin's forced pass marks every
    field that Unity draws open, a state nothing shows;
  - a group node's label is not compared;
  - `ShowInInspector` is dropped from Odin's attributes of a method record that carries `ButtonGroup`;
  - before phase 4 the list context-menu roles are skipped; from phase 4 on, Odin's list items that Quetz does not
    offer are dropped before the roles are compared (see Context menus below).
- **Geometry,** on records drawn in both dumps. A hidden record must have a zero rect in both.
  - `x`, `width`, `height` and the relative `y` must be equal at the recorded 0.01 px. They are compared as the
    two-decimal values the dumps hold.
  - The relative `y` is measured from the bottom of the previous visible drawn sibling under the same parent record, or
    from the parent's `y` when there is none. The first difference in absolute `y` per entry is reported as well.
- **Phases.** `-gmPhase 6`, the default, compares everything above, collections included. The others are for regression
  runs only. `-gmPhase 4`, the mode of the collections, skips `expanded` on every record without children and still
  accepts `P6` and `FIX` rows. `-gmPhase 3` is the mode of the attribute drawers and `-gmPhase 2` that of the inspector
  core. Phase 3 leaves the
  entries with collections out as the scopes above say, and does not compare the collection counts, the per-target
  fields or the list menus. Phase 2 also treats the attributes drawn since the attribute drawers as drawing that
  arrives later: `InfoBox`, `Required`, `ValidateInput`, `MinValue`, `MaxValue`, `MinMaxSlider`, `AssetsOnly`, `Title`,
  `TitleGroup`, `BoxGroup`, `VerticalGroup`, `ButtonGroup`, `EnumToggleButtons`, `ValueDropdown`, `AssetSelector`,
  `PreviewField`, `MultiLineProperty`, `SuffixLabel` and `LabelWidth`.
  - At the first geometry difference, in Odin's order, on a record that carries one of them or sits below one, or
    below a `Vertical`, `Box`, `Button` or `Title` group, geometry comparison stops for the rest of that pass. The entry
    is then `modelOnly`.
  - Records below `MinMaxSlider`, `EnumToggleButtons`, `ValueDropdown`, `AssetSelector`, `PreviewField` or
    `MultiLineProperty` are not checked for missing or extra records.
  - The model is always compared.

  From phase 3 on no attribute stops the geometry comparison and no subtree is exempt from missing and extra records.
- **Entry status.** `exact` (no difference), `modelOnly`, `allowed` (only allowlisted differences) or `failed`.
- **Allowlist** (`-gmAllow`). A UTF-8 TSV with `#` comments and one rule per line:
  `reason <TAB> entry glob <TAB> pass <TAB> path glob <TAB> field <TAB> note`.
  - `reason` names who owns the difference: `A1`–`A6` and `D1`–`D29` from [Decisions.md](Decisions.md), a `Q` id, or
    `QUETZ` for a deliberate difference that has no departure id. From phase 6 on the note of a `QUETZ` row must cite a
    `Decisions.md` id.
  - `P3`, `P4` and `P6` name drawing that a later phase delivers, and `FIX` a defect still to fix. Each is an error once
    that phase is compared: `P3` from phase 3, `P4` from phase 4, `P6` and `FIX` from phase 6. Nothing is left for them.
  - The entry glob matches a key or a type, the pass is `default`, `expanded` or `*`, and globs follow Python's
    `fnmatch`.
  - `field` is a compared field, `geometry` (x, y, width, height) or one of those four, `missing`, `extra`, `entry` (a missing or extra
    entry), `dirtied`, `census` (the entry glob names the type) or `*`.
  - An allowed difference is counted as allowed, not as a match. A rule that matched nothing is reported as stale.
- **Generated rows** (`-gmGenerateAllow`). The compare can write the rows that follow from the two dumps themselves, so
  that the allowlist holds only what a person decided. They are added to the `-gmAllow` rows and, with
  `-gmGeneratedAllowOut`, written to a file. Verify always generates them.

  | Row | Covers |
  |---|---|
  | `Q28` | `dirtied` of every entry that Odin's drawing dirtied too |
  | `D13` | the height of a field whose `Header` Odin draws twice, and of its ancestors |
  | `D17` | a list that Odin draws as a reference box: the box itself; the height, x and width of its ancestors; the y of the next sibling; below the root, the x and width of its siblings, of its ancestors' siblings and of their content |
  | `D18` | the height of a managed reference whose type is missing, and of its ancestors, only where Odin drew it null |
  | `D21` | x and width of a widened row and its content |
  | `D25` | an override flag that Quetz adds inside a managed reference of a prefab. A flag that Quetz lost still fails |
- **Expect file** (`-gmExpect`). Lines `name value`: `gateEntries` (the entries both dumps hold that the scope
  compares), `exact`, `modelOnly`, `allowed`, `failed`, `quetzDirtied`, `messageEntries` and `messageMismatches` (checked
  only with an oracle), and `modelOnlyKey <key>` as often as needed.
  The verdict is PASS when every expectation holds and there is no failed entry, no missing or extra entry outside the
  allowlist, no header mismatch, no failed census rule and, with an oracle, no message mismatch.
- **Census.** The census type sets are compared.
  - A type in Odin's census that Quetz neither has in its census nor draws is reported when it is not in the project,
    or when its script is untracked by git or lives under `Assets/Plugins/`, `Assets/ThirdParty/` or `Packages/`.
    Otherwise it fails, and so it does when git cannot say whether the script is tracked.
  - A type Odin recorded as entries that Quetz leaves in its census fails: an activation gap.
  - The census `editorType` uses the mapping above; instance and file counts are reported.
- **Context menus.** For each type and role the items must be equal; before phase 4 only the `composite` role is
  compared. A role found in one dump only fails. In Odin's `listHeader` and `listRow` items, matched without a trailing
  ` (disabled)`, these are dropped first: `Customize Type`, items starting with `Resolve type conflict`, `Open in new inspector` and the
  vector presets (D7, D20), `Paste Element`, whose presence is the state of the clipboard, and `Change Type` on a list
  header (D20).
  A separator left at an edge or next to another separator goes too. Quetz's items are compared as recorded.

### Inspect All

```
Unity -projectPath <project> -executeMethod PD.QuetzInspector.Editor.Diagnostics.QuetzInspectAll.RunFromCommandLine [-iaReport <stem>] [-iaHeals <tsv>] [-gmScope "<path>;<path>"] [-gmNoTypeDefaults] [-gmQuit]
```

It needs an interactive editor. The exit code is 0 when clean, 1 for findings or a cancelled run, and 2 when it could
not start. The report is `<stem>.md` and `<stem>.json`, by default
`Library/QuetzInspector/InspectAll/inspectall-<project>-<commit>`.

- **What it draws.** Every activated target the dump would draw, entries with collections and type defaults included.
  Each is drawn by a Quetz tree in the dump's two passes, in the dump's host, with the same put-back.
- **Editors.** It never creates a project editor, whose `OnEnable` may have side effects.
  - The editor Unity would pick is looked up, not created. A target with its own project editor is listed as such.
  - The package's own fallback editor is created once per activated type: its `CreateInspectorGUI` must return null,
    so the Inspector runs Quetz's drawing.
  - It is also created once per census type whose editor it is, on the first asset or prefab object of the type, or
    on a hidden default instance when the type is only found in scenes. There it must return a root.
- **Per target** it records the editor, the console errors, asserts and exceptions logged while the target draws (IMGUI
  layout errors included), dirtied objects and a dirtied scene, undo modifications, change events, refused saves, and
  whether both passes settled.
- **Every target logs its own failures.** Quetz logs a failure of project code once per key and session, so the run
  forgets the logged keys before each target, and remembers all of them when it ends.
- **After the run,** outside the save guard, it calls `AssetDatabase.SaveAssets()` and compares `git status` with the
  status taken before the run. It looks at tracked files under the project folder, also when the project sits in a
  subfolder of its repository, and compares their content, so a file already modified that changes again counts.
- **Findings:**
  - a wrong editor: Unity's default inspector, a failed lookup, or a fallback editor whose `CreateInspectorGUI` is
    wrong;
  - a pass that failed, timed out waiting for a repaint, or did not settle;
  - any console error, while a target draws or between targets;
  - a dirtied object that `-iaHeals` does not name, or a dirtied scene;
  - a failed census check;
  - a changed file, or a `git status` that failed;
  - a run that did not complete.
- **Information, not findings:**
  - a file that changed only in line endings;
  - a file whose dirty objects were all dirty before the run, or were first found dirty right after the run opened a
    scene and before any of its targets drew. A dynamic font atlas fills up as a scene's text renders.

  The report lists every object found dirty, by phase.
- **Expected heals** (`-iaHeals`): a TSV of `Q28 <TAB> key or type glob <TAB> note` lines, for project drawers that
  repair data while drawing ([Decisions.md, Q28](Decisions.md#q28)).

## Record format

Each file is gzip-compressed JSON Lines, and every line has a `record` field. The structures are in
`Editor/Diagnostics/GoldenMasterSchema.cs`.

| Record | Content |
|---|---|
| `header` | schema version; tool and its release (`OdinInspectorVersion.Version`, or the package version for `quetz`); project, branch, commit, `workingTreeDirty`; Unity version; inspector width; scope; `dirtyLoadedScenes`; `settings` (the drawer preferences in force); `generatedUtc` |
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
  - `guiEnabled` is `GUI.enabled` as the property starts drawing. Only the Quetz dump writes it; Odin's dumps hold
    false.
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

## Quetz against Odin (Unity 6000.3.20f1 and 2022.3.62f2, 2026-12-10)

The first production project was copied, Odin was removed from the copy, and the copy was dumped with Quetz in fresh
editors. Its frozen Odin dump was the reference, without the parity fixtures it also holds:

- **Entries.** 797 on both sides, none missing or extra. Each Quetz dump has 1 error, the type default that Odin could
  not create either, 0 dirtied and 0 unsettled.
- **The gate.** 521 entries have no collection in either dump: 512 compare exact and 9 compare on the model only. All
  9 stop at a message height, which Quetz does not draw yet. Nothing failed and the allowlist was empty. The C# compare
  and a second implementation of the same rules, kept outside the package, gave the same status for every entry.
- **Census.** Quetz's census holds 197 types. Odin's also lists 9 third-party scripts that the copy does not compile;
  they are reported.
- **Determinism.** Two Quetz dumps match line for line.
- **Inspect All** was clean: 797 targets, 0 dirtied, 0 console errors, 0 wrong editors and 0 changed files. 149
  targets have project editors, listed and not created. Of the census types, 174 got a fallback editor with a root and
  23 have their own editors. A font asset changed when a scene opened, which the report lists as information.

The parity fixtures were compared against a fresh Odin dump of the same fixtures, on each Unity version:

- 25 entries: 14 exact, 2 on the model only (a message height), and 9 allowed: the 3 heals of
  [Decisions.md, Q28](Decisions.md#q28), 4 entries whose `AssetSelector` member Odin draws without a label, and 2
  whose `[TextArea]` Odin draws with its own drawer. The last two kinds were `P3` rows, closed by the attribute drawers
  below.
- The `[DisableQuetzInspector]` fixture is missing in Quetz by design and is allowlisted with `QUETZ`.
- `guiEnabled` matched the expected GUI state on all 2,371 visible records.
- Inspect All found only the 3 expected heals.

## The attribute drawers against Odin (Unity 6000.3.20f1 and 2022.3.62f2, 2026-12-10)

With messages, validation, the attribute drawers and the remaining groups in place, every comparison ran in phase 3,
in the C# compare and in the second implementation kept outside the package, which agreed on every entry of every lane.
Fresh Quetz dumps of each lane matched the previous ones line for line.

- **First production project** (Odin removed, as above). The gate holds 521 entries: all 521 exact, none on the model
  only, none allowed, an empty allowlist and 0 dirtied. Inspect All was clean again, with the same counts.
- **Parity fixtures on 6000.3.** Four collection-free fixture types joined the fixtures: attributes, groups, a healing
  drawer over an `AssetSelector`, and edge cases where Quetz departs from Odin. Against a fresh Odin dump of the same
  fixtures, 41 entries: 34 exact, none on the model only, and 7 allowed: the 3 heals of
  [Decisions.md, Q28](Decisions.md#q28), and the 4 edge-case entries, whose rows name departures D5, D13, D14 and D16.
  No `P3` row is left. The oracle covers 14 entries and checks 460 records with messages against 263 rows: no mismatch
  and no stale row. `guiEnabled` matched on all 4,259 visible records, and Inspect All found only the 3 heals.
- **Parity fixtures on 2022.3**, a report: 34 exact and 7 allowed, the oracle without a mismatch. One allowlist row
  exists for 2022.3 only: there Odin applies the first column's `MarginLeft` as space, so its `HorizontalGroup` row
  passes no left margin out and sits at 18/425, while Quetz ignores the margins (D14) and insets the row to 21/422.
- **Two more production projects**, reports. In the second project above, 979 of 1291 entries are in the gate: 978
  exact and 1 failed, on the value state of an `AnimationCurve` field of a type default (Odin `none`, Quetz
  `nullReference`), which a later phase owns. In a fourth project, 73 of 129 entries are in the gate: 69 exact and 4
  allowed under D13.
- **Fix lists.** The differences of each report are grouped into classes by type, path with indices folded, field and
  the change from Odin to Quetz, and every class gets an owner: an accepted departure, the phase that draws what differs
  (collections, managed references and inline editors wait for Quetz's own drawers), or a defect to fix. Every class
  of every report had an owner, and none was a defect of the attribute drawers.

## Collections against Odin (Unity 6000.3.20f1 and 2022.3.62f2, 2026-12-11)

With lists, tables, managed references and inline editors drawn by Quetz, every comparison ran in phase 4, in the C#
compare and in the second implementation kept outside the package, which agreed on every lane. Two fresh Quetz dumps of
each lane matched line for line.

- **Parity fixtures.** New fixture types cover lists (every `ListDrawerSettings` option the production projects use,
  paging, lengths that differ, element callbacks, rows taller than 18 px, nested groups in elements), tables, managed
  references (nested, `InlineProperty`, `HideReferenceObjectPicker`, `Required`, types that differ, a missing type, an
  alias), inline editors in every mode, a prefab whose variant overrides members inside managed references, and the four
  kinds of catalog: one repaired by an `IncludeChildren` handler, one by `OnValidate`, one with a void custom add and a
  custom remove, and one with `Searchable`. Against fresh Odin dumps of the same fixtures, 113 entries on each version:
  91 exact and 22 allowed, the oracle without a mismatch on 17 entries, and `guiEnabled` right on all 7,621 visible
  records. The allowed rows name departures (D5, D8, D13, D14, D16, D17, D18, D25, and D21 on 2022.3), the 3 heals of
  [Decisions.md, Q28](Decisions.md#q28), `QUETZ` for the opted-out fixture and Odin's 18 px table rows
  ([Decisions.md, L26](Decisions.md#l26)), and `FIX` for residuals of one pixel.
- **First production project.** 796 entries in the gate, collections included: 763 exact and 33 allowed (D13, D17, one
  `P6` `BoundsInt` field and one `FIX` row), 0 dirtied.
- **Second project.** 1,291 entries: 1,271 exact and 20 allowed (A4, D13, D17, D21, `FIX`), 0 dirtied.
- **Fourth project.** 129 entries: 118 exact and 11 allowed (D13, D17, D21), 0 dirtied.
- **The 2022.3 project**, a report: 2,684 entries in the gate, 2,260 exact, 411 allowed and 13 failed, each failure in a
  class with an owner in its fix list: a value state that the dump's reload of healed sub-assets causes, and two
  production drawers whose Odin heights Quetz does not reproduce (a `PreviewField` taller in that project's Odin
  settings, and boxes Odin adds to a `[SerializeReference]` bool).
- **Allowlists.** The D17 rows name only empty list records that Odin draws as a reference box. An aliased managed
  reference is compared exactly, as `reference`.
- **Inspect All** was clean on the three 6000.3 projects and the fixtures: no handler, button or list function ran while
  drawing, and nothing was dirtied but the fixtures' heals.
- **Catalogs.** On every catalog of the four projects and the fixtures, scripted add, remove, rename, drag-in, Clear
  Collection, Set Collection Size and Unity's Duplicate and Delete each left no orphaned, shared or foreign sub-asset
  after its save, and every undo, redo, save and reimport after them ended as Odin's does
  ([Decisions.md, O5](Decisions.md#odin-observations-for-collections)), or as the departure that says otherwise.
- **Reference ids.** A scan of every asset after each run found no reference id used twice that was not there before.
  The prefab variants of a production project's `[SerializeReference]` component survived select, edit, undo, redo,
  save and reload, field and component revert, `+` and Change Type with new ids.
- **Speed.** On 6000.3 the largest catalogs of two projects took 66 to 71 ms for their first draw in a domain, 0.4 ms
  for a later first draw, under 0.2 ms per steady frame, and 6 to 12 ms per frame fully opened. On 2022.3, against Odin's baseline of the same project, Quetz's first draw took 0.14× to
  0.29× of Odin's time and a fully opened inspector 0.22× to 0.23×.

## The parity round against Odin (Unity 6000.3.20f1 and 2022.3.62f2, 2026-12-12)

Every comparison ran in phase 6, in the C# compare and in the second implementation kept outside the package, which agreed
on every lane. Two fresh Quetz dumps of each lane matched line for line. No allowlist holds a `P6` or `FIX` row.

| Lane | Entries | Exact | Allowed | Failed | Allowed under |
|---|---|---|---|---|---|
| Parity fixtures, 6000.3 | 126 | 103 | 23 | 0 | D5, D8, D13, D14, D16, D17, D18, D25, D26, Q28, `QUETZ` |
| Parity fixtures, 2022.3 | 126 | 101 | 25 | 0 | the same without D26, and D21 |
| First production project | 796 | 783 | 13 | 0 | D13, D17, D26 |
| Second project | 1,291 | 1,271 | 20 | 0 | A4, D13, D17, D21, D26, Q28 |
| Fourth project | 129 | 118 | 11 | 0 | D13, D17, D21 |
| The 2022.3 project | 2,684 | 2,268 | 416 | 0 | D13, D18, D21, D25, Q28, `QUETZ` |

- **New fixtures.** Thirteen entries cover `BoundsInt` and its family with a prefab variant, `[SerializeReference]` on a
  value type and on an `InlineProperty`, `PreviewField` in the rows of a struct list, and a pair of objects whose project
  editor edits one object only.
- **The 13 entries of the 2022.3 project that failed before.** Nine catalogs failed on the null state of their
  references, and no longer do, because the recorder reads it from the serialized property: seven are exact, and two keep
  only the row widths of departure D21. Two pairs differed in a string of more than
  64 bytes, which Unity compares by its length alone over several objects; the cause given here before, a repair by the
  project's own drawer, was wrong, and they match since [K39](Decisions.md#k39). Two configs differ by Odin Validator's
  boxes, under a `[SerializeReference]` bool and under broken references
  ([Decisions.md, O17, O18](Decisions.md#later-observations)).
- **The oracle** covers 17 entries of the fixtures, with no mismatch and no stale row; `guiEnabled` matched on all 8,152
  visible records of each version.
- **Generated rows.** With them and the rows a person decided, the compare passes on all six lanes; without any row 11
  entries of the fourth project fail. The migration wizard then ran end to end on a fresh clone of that project: verify
  passed with generated rows only.
- **Planted regressions.** Five dumps with a planted defect inside the records that D13, D18 and D25 rows name (a lost
  override flag, a lost type, a wrong x or width) fail the compare.
- **Catalogs, reference ids, Inspect All.** The scripted list operations passed on every catalog (1,069 checks on the
  fixtures of each version, 1,062, 2,122, 569 and 2,023 on the projects), the scan for shared reference ids found none
  that was not there before, and Inspect All was clean on 797, 1,291 and 129 objects of the 6000.3 projects. On the
  2022.3 project, 2,825 objects, it reported the 127 heals the project's drawers make and console errors that come from
  Unity's shaders and the project itself.

## The attributes that follow the editor's mode (Unity 6000.3.20f1 and 2022.3.62f2, 2026-12-24)

A dump is taken in edit mode, so the new fixture `QuetzPlayModeFixture` was compared twice.

- **Golden master.** Fresh dumps of the parity fixtures from both tools, 128 entries on each version: 103 exact and 25
  allowed on 6000.3, 101 and 27 on 2022.3, none failed. The fixture's asset and its type default are the two new entries,
  allowed for one field, the height of an opened table that Odin's dump records before Odin has measured its rows
  ([Decisions.md, L26](Decisions.md#l26)). Every other entry has the status it had before.
- **Both modes.** A script outside the package drew the fixture in one window in edit mode, in play mode, in play mode
  with a new inspector, and in edit mode again, under Odin and under Quetz on both versions, and compared the state, the
  vertical position and the height of every drawn member (of a table's cells the state only). Two things differ: the
  member that two attributes hide, one per mode (departure [D29](Decisions.md#departures-from-odin)), and the members
  with `DisableInEditorMode` in the inspector that stays open ([K40](Decisions.md#k40)).
- **Inspect All** was clean on the fixtures of 6000.3.
