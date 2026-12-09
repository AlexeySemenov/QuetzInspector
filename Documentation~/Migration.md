# Migrating a project from Odin

The migration wizard ships in the package (assembly `PD.QuetzInspector.Migration`, Editor only). It moves a project's code
from Odin Inspector to this package without touching any asset. This page describes what it does today: two of its steps,
**Analyze** and **Code transfer**, with a backup, a rollback, a compile gate and an Android player-scripts check.

The later steps are not built yet. They are the snapshot before the change, the removal of Odin, the before/after
reference audit and the clean-up of Odin's traces. Until they exist, a project keeps Odin installed after the code
transfer. Odin does not know this package's attributes, so on such a branch Odin draws those types without them. A
branch in that state is for compiling and building, not for editing data.

## Before the first step

- Work on a branch made for the migration, from a committed state. Apart from the package install
  (`Packages/manifest.json` and `Packages/packages-lock.json`), the working tree should be clean.
- Install the package by git URL, pinned to a tag or a commit:
  `"com.pd.quetzinspector": "<git url>#<rev>"`. Odin stays installed; while `ODIN_INSPECTOR` is defined the package changes
  no inspector.
- Close the project's files in the IDE, or let it reload them from disk afterwards: a buffer saved over a rewritten file is
  caught at the gate, but it costs a rollback.
- For the command line, close every editor on the project first: a batch-mode Unity refuses a project another editor has
  open.

## The window

**Tools ▸ Quetz ▸ Migrate from Odin**. A header names the project, branch, HEAD, Unity version, package version and source,
and whether Odin is present. Each step has a row with a colour: grey not run, yellow running, pending or stale, green
passed, red failed. The steps not built yet are shown disabled. The findings of the selected step are listed with filters
and a search field. Clicking a finding opens its file at the line.

- **Analyze ▸ Run** reads the project and plans the transfer. Nothing is written but its report.
- **Code transfer ▸ Transfer code…** is enabled only while Analyze is green and current. A dialog shows the files, the edits
  and the backup folder. The write happens after the dialog closes, never inside the window's GUI pass. The editor then
  compiles once and reloads, and the row turns green when the gate has verified the transfer.
- **Roll back…** restores the original bytes and verifies the result the same way.
- **Check Android player scripts** compiles the player scripts for Android.
- Everything is disabled in play mode, while the editor compiles, and while a golden-master dump or a baseline runs.
- The state lives in a file, so the colours come back after a domain reload or an editor restart. Keep the editor in front
  while a gate runs: an editor that is not the active application may stop its update loop once idle, and the gate then
  waits until it gets focus, restarts, or the `status` step settles it.

## The command line

```
Unity -batchmode -nographics -projectPath <project> -logFile <log>
      -executeMethod PD.QuetzInspector.Migration.QuetzMigrationCli.Run -quetzStep <step> [options]
```

| Step | Does | Exit code |
|---|---|---|
| `analyze` | Writes the analyze report and records the plan | 0 no error, 1 errors |
| `code` | Re-runs Analyze, backs up the originals, writes the planned files in place and records the gate as pending. The next editor start compiles them | 3 pending; 1 refused or failed; 0 nothing to do |
| `status` | Settles a pending gate and prints the state | 0 verified or rolled back, 1 failed, 3 still pending |
| `rollback` | Restores the originals from the backup and records the gate as pending | 3 pending, 1 refused, 0 already rolled back |
| `player-scripts` | Compiles the player scripts for Android | 0 passed, 1 errors, 2 Android support missing |

Exit code 2 means the step could not start. Unity itself exits with 1 before any step runs when the project does not
compile, unless `-ignorecompilererrors` is given.

Options:

- `-quetzPlanHash <hash>` makes `code` write only the plan that the analyze report showed.
- `-quetzForce` makes `rollback` restore files that changed since the transfer. Without it, they are conflicts and the
  step refuses.
- `-quetzReport <path>` writes the JSON report there, and the Markdown beside it.

## What the wizard writes

Everything goes under `Library/QuetzInspector/Migration/`:

| Path | Content |
|---|---|
| `state.json` | The steps' records, written atomically |
| `reports/<step>-<project>-<commit>-<stamp>.md` and `.json` | One report per run |
| `backup/<run>/files/…` and `backup/<run>/manifest.json` | The original bytes of every rewritten file, with hashes, layout facts and edits; renamed `<run>.rolledback` after a verified rollback |
| `player-scripts/android/` | The output of the Android check |

In the project it rewrites only the planned `.cs` files, in place. It never creates, moves or renames a file, never writes a
`.meta`, and never saves or reserializes an asset.

## Analyze

Analyze lexes every C# file of the project. Only Odin's own installation folder is skipped. Both branches of every `#if`
are read. It reports findings with a stable code (`QZ…`) and a severity. An error blocks the transfer.

- **Context.**
  - Unity 2022.3 or 6000.3.
  - The editor is idle.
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
- **Reports only.**
  - The `ODIN_*` defines of every build target.
  - `csc.rsp` files.
  - Assembly definitions whose constraints mention Odin.
  - Build profiles with `ODIN_*`.
  - Third-party code that uses Odin, with whether it sits behind `#if ODIN_*`.
  - Odin mentioned in comments.

Third-party folders are never rewritten: `Assets/Plugins/`, `Assets/ThirdParty/`, `Assets/Packages/`, `Assets/Samples/` and
embedded packages. Neither is code inside an `#if` whose condition names an `ODIN_*` symbol. Both are listed.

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

## Rollback

A rollback restores every file that still holds the written bytes. A file that changed since is a conflict, and the
rollback refuses it unless `-quetzForce` or the window's confirmation overrides it. A file is never recreated. A
transfer that was committed is not rolled back: revert the commit with git instead.

A rollback is green only when three things hold: every file has its original bytes again, the scripts compile, and
`git status` equals the status before the transfer, apart from the package's manifest and lock. A change in another file
leaves it yellow, with the entries named. Revert or commit them, then run the rollback again.

## When the transfer does not compile

The gate turns red and lists the compiler errors. In the open editor, **Roll back…** is enabled. An editor started on a
project that does not compile offers Safe Mode, where no package code runs, so use the command line:

```
… -quetzStep rollback -ignorecompilererrors     # restores the originals, exit 3
… -quetzStep status                             # compiles them and settles the rollback, exit 0
```

The tree was committed before the transfer, so `git checkout -- <files>` is a safe way back too.

## Known limits

- The checks are syntactic: names are matched as text. The compile gate is the authority, and the rollback is the remedy.
- A file that imports Sirenix both outside and inside an `#if ODIN_*` branch can end up with ambiguous names after the
  transfer (CS0104). The gate catches it as a compile error; Analyze does not warn about it yet.
- The window path is confirmed on Unity 6000.3. On 2022.3 the command line was run; the window there is still to be
  checked by a person.
- The Android check compiles the player scripts with the project's Android defines. It is not a build: there is no Gradle,
  IL2CPP or signing step.
