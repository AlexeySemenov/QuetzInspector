# Quetz Inspector

An inspector extender for Unity. Its attributes follow the names and signatures of a subset of Odin Inspector's, so
code that uses that subset moves over by swapping `using Sirenix.OdinInspector;` for `using PD.QuetzInspector;`.

Status: **0.2.2, early.**

What works today:

- The runtime attribute surface (44 attributes and their support types). It is frozen in
  [`Documentation~/API.md`](Documentation~/API.md) and compiles on Unity 2022.3 and 6000.3 with C# 9.
- The fallback editors, and the inspector core behind them. Every activated type, one that uses a Quetz attribute or a
  project drawer ([Decisions.md, K1](Documentation~/Decisions.md#k1)), is drawn by Quetz's own property tree:
  - member order, groups, labels, visibility and enabled state, expansion;
  - leaves, vectors, `Rect`, composites, `[ShowInInspector]` members and buttons;
  - `HorizontalGroup`, `InlineProperty`, `ShowIf`, `HideIf`, `EnableIf`, `DisableIf`, `ReadOnly`, `OnValueChanged` and
    `DelayedProperty`;
  - `HideInPlayMode`, `HideInEditorMode`, `DisableInPlayMode` and `DisableInEditorMode`, which follow the editor's mode at
    once ([K40](Documentation~/Decisions.md#k40));
  - Unity's own drawers, `Header` and `Space`;
  - the editor API for project drawers;
  - undo, prefab overrides and several targets at once.

  Its layout reproduces Odin's golden masters ([`Documentation~/Decisions.md`](Documentation~/Decisions.md#inspector-core)).
- The attribute drawers, on top of the inspector core:
  - `@` expressions and `$` member texts in conditions, `LabelText`, `PropertyTooltip`, `InfoBox`, `Title`,
    `SuffixLabel`, `MinValue` and `MaxValue`, `ValidateInput`, `OnValueChanged` and `ValueDropdown`, compiled once; a
    text that cannot be evaluated shows an error box above a field that stays editable;
  - messages and validation: `InfoBox`, `Required`, `ValidateInput`, `MinValue` and `MaxValue`, `AssetsOnly` and
    `MinMaxSlider`'s range, with Odin's texts, order and heights;
  - clamping by `MinValue` and `MaxValue` when a value is edited, never while it is drawn;
  - `MinMaxSlider`, `ValueDropdown`, `AssetSelector`, `PreviewField`, `EnumToggleButtons`, `MultiLineProperty`, Odin's
    drawing of Unity's `[TextArea]`, `SuffixLabel`, `LabelWidth` and `Title`;
  - `VerticalGroup`, `BoxGroup`, `ButtonGroup` and `TitleGroup`, with nested group paths such as a row of columns.
- Collections, on top of both:
  - lists and arrays with the `ListDrawerSettings` options of the API: paging, item count, index and element labels, zebra rows
    and `ElementColor`, the title-bar host, custom add and remove functions, drag-reorder, rows dragged to other lists, other
    components and other Inspectors ([K38](Documentation~/Decisions.md#k38)), drops onto the list, a `Searchable` filter,
    copying an element from its row's menu, and the header menu with `Set Collection Size`, `Paste Element` and
    `Clear Collection`; one undo step per operation;
  - `TableList`, with a toggle that draws the table as a list;
  - `[SerializeReference]` fields: the polymorphic header, a searchable type picker, `Change Type`, copies that never
    share a reference id, a box for a type that no longer loads, and Odin's reference box for an aliased value;
  - `InlineEditor` in its Boxed, Foldout and CompletelyHidden modes, drawn by nested Quetz trees, or by the object's own
    custom editor;
  - the element rules: attributes and validators apply to elements and inside managed references, and group rows work
    inside elements;
  - several targets with lists of different lengths or references of different types.

  They are matched against Odin's golden masters of the parity fixtures and of four production projects, collections
  included ([`Documentation~/GoldenMaster.md`](Documentation~/GoldenMaster.md)); the departures are listed in
  [`Documentation~/Decisions.md`](Documentation~/Decisions.md#departures-from-odin).
- The Odin golden-master dumper, which records what Odin draws, and the Quetz side: a Quetz dump, a tolerant compare
  between the two, and **Inspect All**, which draws every activated object and reports anything drawing must not do
  ([`Documentation~/GoldenMaster.md`](Documentation~/GoldenMaster.md)).
- The performance baseline and screenshot gallery, for Odin and for Quetz, which record what drawing costs and looks like.
  On four production projects, three on 6000.3 and one on 2022.3, Quetz keeps every budget: no slower than 1.2 times Odin,
  fewer allocations, and no slower domain reload ([`Documentation~/Baseline.md`](Documentation~/Baseline.md)).
- The migration wizard, in a window and on the command line ([`Documentation~/Migration.md`](Documentation~/Migration.md)):
  Analyze, a snapshot before (a reference audit and Odin's golden master), the code transfer, the removal of Odin in one
  call, a verify after (the audit compared, Quetz's golden master against Odin's, Inspect All, the classes of `git
  status`), the clean-up of Odin's traces and a guard (a pre-commit hook, a CI check and a Sirenix detector). Every step
  backs up what it writes, one rollback undoes the whole migration before its commit, and the state survives domain
  reloads and editor restarts.
- The **Activation Report** window (**Tools ▸ Quetz ▸ Activation Report**): which types Quetz draws and why, the attributes
  that do nothing, and the members with a documented departure from Odin, with a Markdown export for
  [`Documentation~/DesignerChanges.md`](Documentation~/DesignerChanges.md).

What is not there yet:

- Pixel parity of the looks. Layout is compared with Odin's record by record; colours, icons and text placement are checked
  by eye only, and the light skin has not been compared with Odin's.

## Install

Add the package by git URL, pinned to a tag:

```json
"com.pd.quetzinspector": "<git url>#v0.2.2"
```

While Odin is installed (`ODIN_INSPECTOR` is defined), the package changes no inspector. Its fallback editors switch
on when Odin and its define are removed; they draw activated types with Quetz and every other type as Unity does.

## Layout

| Path | Assembly | Purpose |
|---|---|---|
| `Runtime/` | `PD.QuetzInspector` | Attributes and support types; all platforms, stripped from players by `[Conditional("UNITY_EDITOR")]` |
| `Editor/` | `PD.QuetzInspector.Editor` | Editors, drawers and IMGUI helpers; all platforms with `defineConstraints: UNITY_EDITOR`, because runtime files call it under `#if UNITY_EDITOR` |
| `Migration/` | `PD.QuetzInspector.Migration` | The migration wizard (see `Documentation~/Migration.md`); Editor only, references only this package's assemblies, so it runs while the project's own code does not compile |
| `OdinBridge/` | `PD.QuetzInspector.OdinBridge` | Odin golden-master dumper, drawer-settings survey, performance baseline and gallery; Editor only, compiled while `ODIN_INSPECTOR` is defined (see `Documentation~/GoldenMaster.md` and `Documentation~/Baseline.md`) |
| `Samples~/ParityFixtures` | — | One asset per supported form; compiles with Odin and with Quetz |
| `Tools~/guard/pre-commit` | — | The git pre-commit hook the wizard's guard step installs in a migrated project (POSIX sh) |
| `Documentation~/` | — | The frozen API and design notes |

Opt out per type with `[DisableQuetzInspector]`, or globally with the scripting define `QUETZ_DISABLE_FALLBACK_EDITOR`.

## License and trademarks

MIT, see [LICENSE.md](LICENSE.md).

Odin Inspector is a product of Sirenix. Quetz Inspector is not affiliated with or endorsed by Sirenix and contains no
Sirenix code. It mirrors only the public names of the attributes a project uses, so existing code keeps compiling, and
its behaviour is written from observation. The `OdinBridge` assembly calls Odin's public API and compiles only in a
project that has its own Odin licence installed.
