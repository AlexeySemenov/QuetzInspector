# Migrating a project from Odin

The migration wizard ships in the package (assembly `PD.QuetzInspector.Migration`, Editor only). It moves a project from Odin
Inspector to this package so that no reference is lost: every step backs up what it writes, a gate stands between every two
steps, and a reference audit taken before the change must equal the one taken after it.

The wizard references only this package's assemblies, so it compiles and runs even when the project's own code does not.

## The steps

| # | Step | Odin | What it does | Gate |
|---|---|---|---|---|
| 1 | Analyze | installed | Reads the code and the assets, plans the transfer | No error |
| 2 | Snapshot before | installed | Reference audit and Odin's golden master | Both taken |
| 3 | Code transfer | installed | Rewrites the C# files that use Odin | Compiles; no mapped Odin form left |
| 4 | Remove Odin | removed here | Deletes Odin's folder and every `ODIN_*` define, in one call | Compiles; no Sirenix assembly, define or file left |
| 5 | Verify after | gone | Audit again and compared; Quetz's golden master against Odin's; Inspect All; `git status` | Audit equal; drawing equal; nothing dirtied; only expected file classes |
| 6 | Trace cleanup | gone | Removes Odin's traces outside its folder | No trace outside the allow file |
| 7 | Guard | gone | Pre-commit hook, allow file, the project's migration report | The CI check with the trace scan is clean |

After step 7 a person reviews the reports and makes one commit. Until then **Roll back** undoes the whole migration.

## Before the first step

- Work on a branch made for the migration, from a committed state. Apart from the package install
  (`Packages/manifest.json` and `Packages/packages-lock.json`), the working tree should be clean. Committing the install first
  keeps the migration's diff to what the wizard writes.
- Install the package by git URL, pinned to a tag or a commit: `"com.pd.quetzinspector": "<git url>#<rev>"`. Odin stays
  installed; while `ODIN_INSPECTOR` is defined the package changes no inspector.
- Assets must be serialized as Force Text.
- Close the project's files in the IDE, or let it reload them from disk afterwards: a buffer saved over a rewritten file is
  caught at the gate, but it costs a rollback.
- For the command line, close every editor on the project first: a Unity started on a project another editor has open
  refuses it.
- Optional: choose the plain types that should keep lists drawn by this package. A type without any attribute gets Unity's
  inspector after the migration, and a row of Unity's lists cannot be dragged to another list, which Odin allowed
  ([Decisions.md, K38](Decisions.md#k38)). Where people do move rows between the lists of such a type, put Odin's
  `[ListDrawerSettings]`, without arguments, on one of those lists (`[field: ListDrawerSettings]` on an auto-property)
  and commit it before **Take snapshot**. The transfer rewrites it like any other attribute, and the snapshot and the
  verification then compare the type with what Odin drew.
- Look for types that Odin was told not to draw: the entries of `drawingConfig` in Odin's `InspectorConfig.asset` with an empty
  `EditorTypeName`. They get Unity's inspector today, and the choice goes with Odin's folder. Where this package would draw such
  a type after the migration and should not, put `[PD.QuetzInspector.DisableQuetzInspector]` on it and commit it before
  **Take snapshot**. The name is written in full because the file still imports Odin's namespace.
- Optional, per project, in `Library/QuetzInspector/Migration/`: `gm-allow.tsv`, the golden-master allowlist of known and
  accepted drawing differences ([GoldenMaster.md](GoldenMaster.md#tolerant-compare)), and `heals.tsv`, the drawers that repair
  data while drawing ([GoldenMaster.md](GoldenMaster.md#inspect-all)), and `console-allow.txt`, one substring per line, of
  console errors the machine or the project makes without the migration (a shader compiler that cannot find its includes, a
  type deleted long ago). The command line takes other paths with `-quetzGmAllow`, `-quetzHeals` and `-quetzConsoleAllow`.

## The window

**Tools ▸ Quetz ▸ Migrate from Odin**. A header names the project, branch, HEAD, Unity version, package version and source,
and whether Odin is present. Each step has a row: grey not run, yellow running or waiting for the editor, green passed or
nothing to do, red failed. A row's button is enabled only when the step before it is green. The findings of every step are
listed in tabs, with filters and a search field; clicking a finding opens its file at the line.

- **Analyze ▸ Run** reads the project and plans the transfer.
- **Take snapshot** audits the references and dumps what Odin draws, in a host window. Keep the editor in front.
- **Transfer code...**, **Remove Odin...** and **Clean up...** ask first, back up, write, and wait for the compilation and the
  domain reload; the row turns green when the gate has decided.
- **Verify** audits again, dumps and compares what Quetz draws, and draws every activated object once more.
- **Install guard** writes the hook and the migration report and runs the check.
- **Roll back...** (**Roll back all...** once Odin is removed) restores the whole migration, see [Rollback](#rollback).
- **Check again** asks a gate that found no compilation to look again.
- Everything is disabled in play mode, while the editor compiles, and while a golden-master dump or a baseline runs.

The state lives in `Library/QuetzInspector/Migration/state.json`, so the colours come back after a domain reload or an editor
restart; see [Resuming](#resuming-after-a-reload-or-a-restart).

## Analyze

Analyze lexes every C# file of the project. Only Odin's own installation folder is skipped. Both branches of every `#if`
are read. It reports findings with a stable code (`QZ…`) and a severity. An error blocks the transfer.

- **Context.**
  - Unity 2022.3 or 6000.3.
  - The editor is idle, and the scripts compile. When Odin is no longer installed and the plan is not empty, as after a merge of
    a branch older than the migration, a failed compilation is a warning: the transfer is expected to fix it, and its gate
    decides.
  - Assets are serialized as text.
  - No dump or baseline is running.
  - HEAD is not detached.
  - A file the plan would rewrite has no uncommitted change.
  - `Packages/manifest.json` differs from HEAD only in the package's own line.
  - The last transfer is not pending, failed, or verified but uncommitted.
- **Attribute applications.**
  - Every application of an Odin attribute is matched against this package's attribute types: constructor overloads with
    C# conversions, named arguments, `AttributeUsage` and `AllowMultiple`.
  - An Odin attribute with no counterpart here is an error.
  - So is a form the frozen API ([API.md](API.md)) does not have.
- **Strings resolved at edit time.**
  - `@`-expressions must fit the closed grammar in API.md.
  - `$`-strings must be one member name.
- **Groups.** Every parent of a group path such as `"Title/Row"` must exist in the same type.
- **Editor API.**
  - Types deriving from Odin's editor types, also through a project base class, may use only the members that the
    package's editor API has.
  - A Sirenix name or namespace outside the rewrite map is an error.
- **Assets** (a text scan of every YAML file outside Odin's folders, no asset is loaded):
  - a reference `{fileID, guid}` to an asset inside a folder named Sirenix or Odin's install folder is an error;
  - so is a managed-reference type, a Mace `typeReference` string or an `m_EditorClassIdentifier` that names Sirenix;
  - packages in `Library/PackageCache` whose code mentions `ODIN_INSPECTOR` or Sirenix are listed, as information.
- **Reports only.**
  - The `ODIN_*` defines of every build target.
  - `csc.rsp` files.
  - Assembly definitions whose constraints mention Odin.
  - Build profiles with `ODIN_*`.
  - Third-party code that uses Odin, with whether it sits behind `#if ODIN_*`.
  - Odin mentioned in comments.

Third-party folders are never rewritten: `Assets/Plugins/`, `Assets/ThirdParty/`, `Assets/Packages/`, `Assets/Samples/` and
embedded packages. Neither is code inside an `#if` whose condition names an `ODIN_*` symbol. Both are listed.

## Snapshot before

Taken while Odin is installed and before the code transfer: the transfer changes what Odin sees. It refuses once a transfer
ran (roll it back first) and reports nothing to do when Odin is not installed.

- **The reference audit** of the whole project ([The reference audit](#the-reference-audit)), with the attribute counts of a
  fresh Analyze as its code level, goes to `Library/QuetzInspector/Migration/before/audit.json.gz`.
- **Odin's golden master** through the bridge assembly, which compiles only while Odin is installed and is reached by name:
  every activated object drawn by Odin, with the dump's put-back ([GoldenMaster.md](GoldenMaster.md)), goes to
  `before/odin-gm.jsonl.gz`. It needs an interactive editor. In batch mode the step refuses unless `-quetzNoGoldenMaster` is
  given; verify then reports that it compared no drawing.
- The guids of every `.meta` under Odin's folders are kept in the state, for the trace scan once the folders are gone.

## Code transfer

The rewrite map:

| Odin | This package |
|---|---|
| `using Sirenix.OdinInspector;` | `using PD.QuetzInspector;` |
| `using Sirenix.OdinInspector.Editor;`, `using Sirenix.Utilities.Editor;` | `using PD.QuetzInspector.Editor;` (a duplicate in the same scope is dropped) |
| `Sirenix.OdinInspector.X` in code | `PD.QuetzInspector.X` |
| `OdinEditor`, `OdinValueDrawer`, `OdinAttributeDrawer`, `SirenixEditorGUI` | `QuetzEditor`, `QuetzValueDrawer`, `QuetzAttributeDrawer`, `QuetzEditorGUI` |
| `[OdinDrawer]` | removed |
| A catalog toolbar's `GenericSelector<Type>` block | one `QuetzEditorGUI.ShowDropdown<Type>(…)` call, matched on its exact code |

- **Byte-exact edits.** Files are edited as bytes, never decoded and re-encoded, so a BOM, the line endings (LF, CRLF, CR or
  mixed) and the presence or absence of a final newline survive.
- **Self-checks.** Every planned file must pass them before anything is written:
  - it lexes cleanly;
  - no mapped Odin form is left;
  - planning it again yields no edit;
  - the layout outside the edits is unchanged;
  - no preprocessor directive was touched.
- **The write.** The originals are copied to the backup and read back first. All files are then written inside one
  asset-editing batch, so the project compiles once. Each write is checked against the disk before and after it.
- **The gate.** A transfer is **verified** only when all of these hold:
  - the scripts compiled with no error;
  - every written file still holds the bytes the wizard wrote;
  - a scan of all project code finds no mapped Odin form left outside `#if ODIN_*` branches and third-party folders.

  The scan is needed because a missed rewrite still compiles while Odin is installed. The report also compares
  `git status` with the status before the transfer.

A transfer that has nothing to rewrite reports nothing to do.

## Remove Odin

Requires the snapshot (`-quetzNoSnapshot` skips that requirement), a settled transfer, a fresh Analyze with nothing left to
transfer, and an asset scan with no reference to Odin's files. Nothing but Player Settings may be dirty, because the step saves
them.

- **The backup.** Every file under Odin's install folders, their `.meta` files and `ProjectSettings/ProjectSettings.asset` are
  copied to `backup/<run>-remove-odin/` and read back.
- **One call.** Inside one asset-editing batch the folders are deleted with `AssetDatabase.DeleteAsset` and every `ODIN_*`
  define is removed from every build target: the non-obsolete `BuildTargetGroup` values through
  `NamedBuildTarget.FromBuildTargetGroup`, plus the dedicated server. Odin, still loaded, has no domain load left in which to
  put its defines back ([Spikes.md](Spikes.md#migration), results 1–3 and 5). Each target keeps its other symbols, in order.
- **The one save.** The dirty persistent objects under `Assets/`, writable packages and `ProjectSettings/` are counted. When
  Player Settings are the only one, `AssetDatabase.SaveAssets` writes them (result 6); otherwise the step stops and names them.
- **The gate**, in the domain that loads after the compilation, or at the next editor start:
  - the scripts compiled; otherwise the old domain, with Odin, is still loaded, and the step fails: roll back;
  - no `Sirenix.*` assembly is loaded;
  - anything that reappeared under the removed folders is deleted again: Odin code still in memory can recreate its configs with
    their old guids before the reload (result 4);
  - no target has an `ODIN_*` define, and `ProjectSettings.asset` on disk holds none.

  Running the step again after it failed checks the same things once more, for example after the project was saved; it never
  starts a new removal over the old one, whose backup is the way back.

## Verify after

Requires a removal that passed and a clean, idle editor.

- **The reference audit** is taken again with the same options and compared with the snapshot, level by level.
- **The code level** comes from a fresh Analyze: every attribute keeps its number of applications, and no Sirenix form is left.
- **The golden master.** Quetz's dump of the same objects is compared with Odin's by the tolerant compare, scope `gate`
  (every entry, lists, managed references and inline editors included) and phase 6 by default.
  - Where Quetz departs from Odin by design the records differ. Verify writes the allow rows that follow from the two
    dumps by itself, to `after/gm-allow-generated.tsv`: a `Header` that Odin draws twice (D13 in Decisions.md), an empty
    array whose instance another member shares (D17), a managed reference whose type no longer loads (D18), a list row
    whose content is wider than the inspector (D21), a member overridden inside a managed reference of a prefab (D25), and
    the entries that Odin's drawing dirtied too (Q28).
  - The project's own `gm-allow.tsv` holds only what a person decided: any other departure, such as A4, and `QUETZ` rows,
    whose note must cite a Decisions.md id ([GoldenMaster.md](GoldenMaster.md#tolerant-compare)). Most projects need few
    rows or none.
  - In a project with Odin Validator installed, Odin's dump also holds Validator's own boxes: under a
    `[SerializeReference]` value type, and under a reference that no longer resolves. Quetz draws none, so those records
    need `QUETZ` rows ([Decisions.md, Q02](Decisions.md#q02)).
  - `-quetzGmPhase 4`, `3` or `2` selects an earlier phase's mode. 4 still accepts `P6` and `FIX` rows; 3 and 2 leave the
    entries with collections out.
- **Inspect All** draws every activated object in both passes: no object dirtied apart from the listed heals, no console
  error, the right editor ([GoldenMaster.md](GoldenMaster.md#inspect-all)). When its only findings are console errors that
  `console-allow.txt` lists, verify passes with a warning that counts them.
- **The classes of `git status`.** Every changed file must belong to one:

  | Class | Files |
  |---|---|
  | rewritten code | the C# files of the code transfer |
  | package manifest | `Packages/manifest.json`, `Packages/packages-lock.json` |
  | player settings | `ProjectSettings/ProjectSettings.asset`, and only in its define lines, only by losing `ODIN_*` symbols |
  | odin removed | the deleted files under the removed folders |
  | trace cleanup | the files the cleanup deleted or edited |
  | guard | `.githooks/` files, the line added to `.gitattributes` and the migration report |

  Two kinds of change are told apart as the editor's own: a file whose `git diff` is empty because only line endings or
  whitespace changed (information), and a dynamic TextMesh Pro font atlas that filled up while text was drawn (a warning: revert
  it before the commit). Anything else is an error; a changed `.asset`, `.prefab`, `.unity` or `.meta` among them is the red
  flag of a lost reference.

The golden master and Inspect All need an interactive editor. A batch run does the rest and reports them as not run.

## Trace cleanup

Requires a green verify. Odin must leave no trace: not in files, defines, code, configuration, manifests or documents.

- **The scan** reads every file of the project's git tree, tracked and untracked but not ignored, binaries skipped. It finds
  `Sirenix` in any case, `Odin` and `ODIN_` at the start of a word (so "encoding" or "MethodInfo" never count), paths that name
  them, and the guids of Odin's assets kept by the snapshot.
- **Removed automatically,** after a backup of every file it touches:
  - folders named Sirenix, `Odin Inspector` or `Odin Validator` under `Assets/`, `Sirenix.*` DLLs and XML files, assets whose
    every script is Odin's, and orphan Odin `.meta` files;
  - `Sirenix` and `Odin` lines of `.gitignore`, `-define:ODIN_*` in `csc.rsp`, `ODIN_*` in asmdef `defineConstraints` and
    `versionDefines`, `ODIN_*` tokens of a generated `*platform_defines*.txt`, Odin packages in the manifest and the lock, Sirenix
    assemblies in `link.xml`;
  - in comments of project code: `(Odin)` becomes `(Quetz)`, `Odin Inspector` becomes `Quetz Inspector`, and `Odin` becomes
    `Quetz`. Every rewrite is listed; one that reads like history gets a warning to review its wording.
- **Default exceptions,** written to the allow file with their reason:
  - third-party code (`Assets/Plugins/`, `Assets/ThirdParty/`, `Assets/Packages/`, `Assets/Samples/`, embedded packages), which
    the projects' rules forbid editing, for example code behind `#if ODIN_INSPECTOR`;
  - history records named WORKLOG, DECISIONS, CHANGELOG, HISTORY or PORTING_BACKLOG.
- **Left for a person,** as errors: other documents (`AGENTS.md`, a README, design notes), mentions in assets or Player
  Settings, `#if ODIN_*` in project code, Sirenix in project code or strings, and a positive `ODIN_` asmdef constraint. Edit them,
  or accept documents as they are with `-quetzAcceptDocs` (each accepted file goes into the allow file with the date), then run
  the step again: with nothing to write it only rescans.
- **The gate** is a rescan with the allow file: no hit outside it. A cleanup that edited code waits for the compilation first.

The allow file is `.githooks/quetz-odin-traces.allow` at the repository root: UTF-8, LF, `#` comments, one
`<path glob>\t<reason>` per line. `*` matches any characters, `/` included; a glob ending with `/` covers its folder.

## Guard

Requires a green cleanup.

- **The hook.** `Tools~/guard/pre-commit` is copied to `.githooks/pre-commit` at the repository root, LF, never over a
  different hook. It is active only for projects whose staged `Packages/manifest.json` lists `com.pd.quetzinspector`, so
  branches still on Odin commit as before. It rejects staged added lines that mention Sirenix or an `ODIN_` symbol and staged
  new files whose path names Sirenix or Odin's folders, outside the allow file. `git commit --no-verify` bypasses it for one
  commit. Each clone runs `git config core.hooksPath .githooks` once; the step prints the command, and
  `git add --chmod=+x .githooks/pre-commit` for systems that need the executable bit. When git would not keep the hook's line
  endings LF on checkout (`core.autocrlf` on Windows turns them into CRLF, which `sh` cannot run), the step adds
  `.githooks/* text eol=lf` to `.gitattributes`, creating the file when there is none. A merge without conflicts
  runs `pre-merge-commit`, not this hook: a `.githooks/pre-merge-commit` containing `exec "$(dirname "$0")/pre-commit"` guards
  those merges too, and the CI check catches them in any case.
- **The detector.** Once the guard is installed, an `[InitializeOnLoad]` class logs one error per editor session when a
  `Sirenix.*` assembly is loaded or `ODIN_INSPECTOR` is defined.
- **The migration report** `Docs/quetz-migration.md` (or `docs/`, when the project keeps its documents there): every
  replacement with its file and line, the attribute counts before and after, what was removed and edited, the exceptions, and
  the verdicts of the checks. It is added to the allow file, since it names what was removed.
- **The gate** is the CI check with the trace scan.

Then a person reviews the reports, reverts a dynamic font atlas the drawing may have saved, and commits everything in one
commit. [DesignerChanges.md](DesignerChanges.md) is the template of the note for the team.

## The reference audit

The audit is taken the same way before and after, and every level must be equal. Paths under Odin's removed folders may vanish.

| Level | Measures | Equal means |
|---|---|---|
| Files | SHA-256 and guid of every `.meta` under `Assets/` and the embedded packages | No `.meta` changed, appeared or vanished |
| References | Every `{fileID, guid}` in every text YAML file under `Assets/`, the embedded packages and `ProjectSettings/`, resolved | The same set of unresolved references; none into Odin's folders |
| Objects | Per prefab, scene and ScriptableObject asset, loaded: missing scripts, missing object references, managed references with missing types | The same counts per file |
| Types | Managed-reference types, Mace `typeReference` strings, `m_EditorClassIdentifier` values, resolved against the loaded assemblies | The same strings resolve; none names Sirenix |
| Data | SHA-256 of every text YAML asset | No asset changed; `ProjectSettings/` changes are notes |
| Code | Attribute applications by name, Sirenix forms left, compile errors | The same count per attribute; no Sirenix form; no error |

- A reference's guid is resolved against the `.meta` files of the project, its embedded packages and `Library/PackageCache`, and
  Unity's built-in guids. Its fileID is checked for C# scripts (`11500000`), scripts in DLLs (through the asset database), text
  YAML assets, prefabs and native assets, including objects of nested prefabs. Models, textures, binary assets and folders are
  checked by guid only. Plain `guid:` fields outside a `{fileID, guid}` reference are not checked.
- The objects level loads prefabs, ScriptableObject assets and scenes in batches, unloading between them, and restores the
  scene setup. It never saves. Scene-level settings objects and binary `.asset` files are not loaded, and neither are scenes in
  third-party folders: a vendor's demo scene is checked by the text levels only, since loading one was seen to stall the editor
  and the migration never touches those folders. A loaded scene with unsaved changes stops the audit.
- Type names resolve against the assemblies loaded at capture time.
- Every reference that was already unresolved before the migration stays listed: the audit compares, it does not repair.

## Rollback

Before the commit, **Roll back** (window) or `-quetzStep rollback` (command line) undoes the whole migration:

- the guard's files are deleted, the allow file and the report restored;
- the files the cleanup deleted or edited are written back from their backups, latest run first;
- the removed Odin folders and `ProjectSettings.asset` are written back, and every target's defines are set back through the
  API;
- the code transfer is rolled back from its backup;

all in one asset-editing batch, so the editor compiles once, with Odin back. Every check runs before the first write: every
backup is read, the code's backup copies included, and a migration committed since or a conflict refuses the rollback with
nothing written. A transferred file whose comments the cleanup rewrote is not a conflict while it still holds the cleanup's
bytes. The code rollback's gate then checks that the scripts compile and that `git status` equals the status before the
transfer; a file the editor only wrote back with other line endings, which `git diff` does not show, is listed and accepted. A file that changed since the transfer is a
conflict, restored only with `-quetzForce` or the window's confirmation. A committed migration is not rolled back by the
wizard: revert the commit with git instead.

## Resuming after a reload or a restart

- The steps that write (code transfer, removal, cleanup, rollback) record their phase in `state.json` before and after the
  write, and their gates watch the compilation. After a domain reload or an editor restart the gate picks up where it was: a
  write that was cut off is judged from the bytes on disk, a compilation from its recorded messages.
- A snapshot or a verify that a reload or a restart stopped is marked interrupted; run it again.
- The resume code returns at once in asset import workers, which run `[InitializeOnLoad]` code with stale settings
  ([Spikes.md](Spikes.md#migration), result 7), and in batch mode, where the `status` step settles a gate.

## The command line

```
Unity [-batchmode -nographics] -projectPath <project> -logFile <log>
      -executeMethod PD.QuetzInspector.Migration.QuetzMigrationCli.Run -quetzStep <step> [options]
```

| Step | Does | Exit code |
|---|---|---|
| `analyze` | Writes the analyze report and records the plan | 0 no error, 1 errors |
| `snapshot` | Reference audit and Odin's golden master. Interactive editor; batch only with `-quetzNoGoldenMaster` | 0 taken or nothing to do, 1 failed, 2 needs an interactive editor |
| `code` | Re-runs Analyze, backs up, writes the planned files; the next start compiles them | 3 pending, 1 refused or failed, 0 nothing to do |
| `remove-odin` | Backs up and removes Odin's folders and defines; the next start compiles without Odin | 3 pending, 1 refused or failed, 0 nothing to do |
| `verify` | Audit and compare, golden master and Inspect All (interactive), `git status` classes | 0 passed, 1 failed |
| `cleanup` | Backs up and removes Odin's traces, writes the allow file, rescans | 0 passed or nothing to do, 1 failed, 3 pending |
| `guard` | Installs the hook, writes the migration report, runs the check | 0 passed or nothing to do, 1 failed |
| `check` | The CI check; with `-quetzOdinTraces` the full trace scan | 0 clean, 1 findings |
| `status` | Settles every pending gate and prints the state | 0 settled, 1 failed, 3 still pending |
| `rollback` | Restores the whole migration from its backups | 3 pending, 1 refused, 0 already rolled back |
| `player-scripts` | Compiles the player scripts for Android | 0 passed, 1 errors, 2 Android support missing |

Exit code 2 means the step could not start. Unity itself exits with 1 before any step runs when the project does not
compile, unless `-ignorecompilererrors` is given. The steps that recompile are separate runs: the compilation at the start of
the next run is their gate, and `status` settles it.

Options:

- `-quetzReport <path>` writes the JSON report there, and the Markdown beside it.
- `-quetzPlanHash <hash>` makes `code` write only the plan that the analyze report showed.
- `-quetzForce` makes `rollback` restore files that changed since the transfer.
- `-quetzNoGoldenMaster` lets `snapshot` take the audit alone.
- `-quetzNoSnapshot` lets `remove-odin` run without a snapshot.
- `-quetzGmAllow <tsv>`, `-quetzHeals <tsv>`, `-quetzConsoleAllow <txt>`, `-quetzGmPhase <2|3|4|6>` configure `verify`; the
  phase is 6 when none is given, and any other value stops it before it starts (exit 2).
- `-quetzAcceptDocs` makes `cleanup` accept the documents that mention Odin as they are.
- `-quetzOdinTraces` makes `check` run the full trace scan.

A whole migration from the command line:

```
analyze → snapshot (interactive) → code → status → remove-odin → status → verify (interactive) → cleanup [→ status] → guard
```

## What the wizard writes

Under `Library/QuetzInspector/Migration/`:

| Path | Content |
|---|---|
| `state.json` | The steps' records, written atomically |
| `reports/<step>-<project>-<commit>-<stamp>.md` and `.json` | One report per run |
| `before/audit.json.gz`, `before/odin-gm.jsonl.gz` | The snapshot |
| `after/audit.json.gz`, `after/quetz-gm.jsonl.gz`, `after/gm-diff.md`, `after/inspectall.md` | Verify's captures and reports |
| `backup/<run>/` | The code transfer's original bytes, renamed `<run>.rolledback` after a verified rollback |
| `backup/<run>-<step>/` | The removal's, the cleanup's and the guard's files, with a manifest of what each deleted, modified or created |
| `player-scripts/android/` | The output of the Android check |

In the project it writes only:

- the planned `.cs` files, in place;
- Odin's folders and defines, removed, and Player Settings saved once;
- the files the cleanup removes or edits;
- `.githooks/pre-commit`, `.githooks/quetz-odin-traces.allow`, a line in `.gitattributes` and `Docs/quetz-migration.md`.

It never moves or renames a file, never writes a `.meta`, never saves or reserializes an asset, and never commits.

## Branches older than the migration

A branch that still uses Odin first merges the migrated line into itself, then runs the wizard there, then merges back. When an
Odin branch is merged into a migrated line anyway, its Odin code comes back without Odin:

- In an editor already open, the loaded wizard keeps working ([Spikes.md](Spikes.md#migration), result 8). Run Analyze and the
  code transfer: they plan only the lines that still use Odin.
- A cold start offers Safe Mode, where no package code runs. Use the command line with `-ignorecompilererrors` instead
  (results 9 and 10):

  ```
  … -quetzStep analyze -ignorecompilererrors
  … -quetzStep code -ignorecompilererrors       # exit 3
  … -quetzStep status                           # compiles the transfer and settles it, exit 0
  … -quetzStep check -quetzOdinTraces           # exit 0
  ```

  Analyze then accepts that the project does not compile, because Odin is gone and the plan is not empty; the compile gate
  after the transfer decides.
- The hook rejects a commit that still adds Sirenix, and the CI check rejects the branch.

## The CI check

`-quetzStep check` needs no state and runs in batch mode. Give it `-ignorecompilererrors`: a branch that brings Odin code back
does not compile, and without the flag Unity exits with 1 before the check runs, so the CI job fails without naming the cause.
It checks: no Sirenix in project code outside
the allow file, no Odin folder, no `ODIN_*` define on any target (read from `ProjectSettings.asset`), no loaded Sirenix assembly.
With `-quetzOdinTraces` it runs the full trace scan as well. Without the snapshot's guid list (a fresh clone) the scan matches
the words and paths, not Odin's guids.

## Known limits

- Some projects hold a TextMesh Pro font asset with a dynamic atlas that Unity itself rewrites in every editor session, with or
  without the wizard. `git status` then lists it after any step; verify names it as the editor's noise, and the rollback's
  comparison with the status before the transfer accepts it when it was already there. Revert it with `git checkout` before the
  commit.

- Analyze's checks are syntactic: names are matched as text. The compile gate is the authority, and the rollback is the remedy.
- A file that imports Sirenix both outside and inside an `#if ODIN_*` branch can end up with ambiguous names after the transfer
  (CS0104). The gate catches it as a compile error; Analyze does not warn about it yet.
- `#if ODIN_*` branches in project code are reported for a person, not removed.
- The window's dialogs and its long steps are checked on Unity 6000.3 through the command line; the window itself on both
  versions is a check for a person.
- The Android check compiles the player scripts with the project's Android defines. It is not a build: there is no Gradle,
  IL2CPP or signing step.

## Checks left for a person

- The window on 6000.3 and 2022.3: every row, its dialogs, **Roll back all...** and **Check again**; a snapshot and a verify
  started from the window.
- The Safe Mode dialog's **Ignore** button on a project that does not compile ([Spikes.md](Spikes.md#left-for-a-person)).
- The **Activation Report** window: filters, search, the export, cancelling its progress bar, with and without Odin.
- One real Android development build per project before its real migration: it needs the keystore passwords.
