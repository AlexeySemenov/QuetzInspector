# Quetz Inspector

An inspector extender for Unity. Its attributes follow the names and signatures of a subset of Odin Inspector's, so
code that uses that subset moves over by swapping `using Sirenix.OdinInspector;` for `using PD.QuetzInspector;`.

Status: **0.1.0, early.**

What works today:

- The runtime attribute surface (40 attributes and their support types). It is frozen in
  [`Documentation~/API.md`](Documentation~/API.md) and compiles on Unity 2022.3 and 6000.3 with C# 9.
- The fallback editors, and the inspector core behind them. Every activated type, one that uses a Quetz attribute or a
  project drawer ([Decisions.md, K1](Documentation~/Decisions.md#k1)), is drawn by Quetz's own property tree:
  - member order, groups, labels, visibility and enabled state, expansion;
  - leaves, vectors, `Rect`, composites, `[ShowInInspector]` members and buttons;
  - `HorizontalGroup`, `InlineProperty`, `ShowIf`, `HideIf`, `EnableIf`, `DisableIf`, `ReadOnly`, `OnValueChanged` and
    `DelayedProperty`;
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

  They are matched against Odin's golden masters of the parity fixtures and, outside collections, of three production
  projects ([`Documentation~/GoldenMaster.md`](Documentation~/GoldenMaster.md)); the departures are listed in
  [`Documentation~/Decisions.md`](Documentation~/Decisions.md#departures-from-odin).
- The Odin golden-master dumper, which records what Odin draws, and the Quetz side: a Quetz dump, a tolerant compare
  between the two, and **Inspect All**, which draws every activated object and reports anything drawing must not do
  ([`Documentation~/GoldenMaster.md`](Documentation~/GoldenMaster.md)).
- The Odin performance baseline and screenshot gallery, which record what Odin's drawing costs and looks like
  ([`Documentation~/Baseline.md`](Documentation~/Baseline.md)).
- The first two steps of the migration wizard, **Analyze** and **Code transfer**, with a backup, a rollback, a compile gate
  and an Android player-scripts check, in a window and on the command line
  ([`Documentation~/Migration.md`](Documentation~/Migration.md)).

What is not there yet:

- Phase 4: lists, arrays, managed references and `InlineEditor` members are still drawn by Unity's property field, with
  Quetz's visibility and label ([D12](Documentation~/Decisions.md#departures-from-odin)). Everything inside them waits
  for Quetz's own drawers: the attributes on their elements, the validators that apply per element, and a row of group
  columns inside list elements.
- Phase 5: the activation report window.
- Pixel parity with Odin, and the performance budgets.
- The rest of the migration wizard: the snapshot before the change, the removal of Odin, the before/after reference
  audit and the clean-up of Odin's traces.

## Install

Add the package by git URL, pinned to a tag:

```json
"com.pd.quetzinspector": "<git url>#v0.1.0"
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
| `Documentation~/` | — | The frozen API and design notes |

Opt out per type with `[DisableQuetzInspector]`, or globally with the scripting define `QUETZ_DISABLE_FALLBACK_EDITOR`.

## License and trademarks

MIT, see [LICENSE.md](LICENSE.md).

Odin Inspector is a product of Sirenix. Quetz Inspector is not affiliated with or endorsed by Sirenix and contains no
Sirenix code. It mirrors only the public names of the attributes a project uses, so existing code keeps compiling, and
its behaviour is written from observation. The `OdinBridge` assembly calls Odin's public API and compiles only in a
project that has its own Odin licence installed.
