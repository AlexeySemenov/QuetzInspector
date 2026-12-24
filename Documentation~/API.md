# Quetz Inspector — frozen API surface

Status: **frozen** on 2026-12-08 (Phase 0 sign-off). The surface is the union of every form found on the live
branches of the projects that are moving off Odin: five Unity projects on 2022.3 and 6000.3, about a hundred branches
with a commit in the 90 days before 2026-12-07. Code was read from git objects; no branch was checked out. The counts
in the last column are uses across those branches.

Amended on purpose on 2026-12-09: four forms on two working lines had arrived with fetches after the inventory read its
refs, and they would not have compiled. They are `TitleGroup`, `PropertyTooltip`, a parameterless `PreviewField`, and
the `ListDrawerSettings` members `OnBeginListElementGUI` and `OnEndListElementGUI`. Their signatures come from Odin's
public XML documentation; their counts cover those two working lines only.

Amended on purpose on 2026-12-24: `HideInPlayMode` had arrived on four branches of one project that has not moved yet, on
a `[ShowInInspector]` property. Its three counterparts, `HideInEditorMode`, `DisableInPlayMode` and `DisableInEditorMode`,
came with it, though no live branch uses them, because a project that hides a member in one mode soon needs the others.
Their constructors and `AllowMultiple` were checked by compiling uses against Odin, their other attributes come from its
public documentation, and their behaviour was observed ([Decisions.md, K40](Decisions.md#k40)). Odin's are not sealed;
these are, because no project derives from them.

Rules:

- Attribute names, constructor shapes and named arguments mirror Odin's public API, so a migrated file only
  swaps `using Sirenix.OdinInspector;` for `using PD.QuetzInspector;`.
- Only forms found on a live branch exist, but for the three play-mode attributes named above. Any other Odin overload
  or named argument fails to compile (CS1729, CS1739) instead of degrading silently. Adding one later is a deliberate
  change to this file.
- Every attribute derives from `System.Attribute` (never `UnityEngine.PropertyAttribute`) and carries
  `[Conditional("UNITY_EDITOR")]`, so applications are stripped from players while argument expressions still
  compile there. The support types carry no `[Conditional]`, because players execute them.
- The only name that does not exist in `Sirenix.OdinInspector` is `DisableQuetzInspectorAttribute`.

Notation: `AU(targets, AllowMultiple, Inherited)`; the default is `AU(All, false, true)`. `DAL` marks
`[DontApplyToListElements]`: on a list field the attribute applies to the list only, never to its elements.

## Attributes (44)

| # | Attribute | AU | Constructors | Fields and properties | Forms found |
|---|---|---|---|---|---|
| 1 | `MinValue` | default | `(double minValue)`, `(string expression)` | `MinValue`, `Expression` | float 1940, int 228, double 4, `"@Sibling"` 4, `float.Epsilon` 2, `field:` target |
| 2 | `MaxValue` | default | `(double maxValue)`, `(string expression)` | `MaxValue`, `Expression` | float 21, const 12, int 8, `"@Sibling"` 6 |
| 3 | `Required` | default | `()` | — | 97 |
| 4 | `ValidateInput` | `(All, true, true)`, DAL | `(string condition, string defaultMessage = null, InfoMessageType messageType = Error)` | `Condition`, `DefaultMessage`, `MessageType` | `(nameof, string)` 105, `(string, string)` 1 |
| 5 | `MinMaxSlider` | default | `(float minValue, float maxValue, bool showFields = false)` | `MinValue`, `MaxValue`, `ShowFields` | `(float, float, true)`, `(float, const, true)` |
| 6 | `AssetsOnly` | default | `()` | — | 14 |
| 7 | `AssetSelector` | default | `()` | `FlattenTreeView` | `()`, `(FlattenTreeView = true)` |
| 8 | `DelayedProperty` | default | `()` | — | 2 |
| 9 | `ShowIf` | `(All, true, true)`, DAL | `(string condition, bool animate = true)`, `(string condition, object optionalValue, bool animate = true)` | `Condition`, `Value`, `Animate` | name 107, name + enum value 20 |
| 10 | `HideIf` | `(All, true, true)`, DAL | as `ShowIf` | as `ShowIf` | name 13 |
| 11 | `EnableIf` | `(All, true, true)`, DAL | `(string condition)`, `(string condition, object optionalValue)` | `Condition`, `Value` | name 4, `"@UnityEngine.Application.isPlaying"` 1 |
| 12 | `DisableIf` | `(All, true, true)`, DAL | as `EnableIf` | as `EnableIf` | name 3 |
| 13 | `ReadOnly` | default | `()` | — | 26 (applies to a list and to its elements) |
| 14 | `OnValueChanged` | `(All, true, true)`, DAL | `(string action, bool includeChildren = false)` | `Action`, `IncludeChildren`, `InvokeOnUndoRedo = true` | name 19, `(name, true)` 2, `IncludeChildren`/`InvokeOnUndoRedo` named 2 |
| 15 | `InfoBox` | `(All, true, true)`, DAL | `(string message, InfoMessageType infoMessageType = Info, string visibleIfMemberName = null)` | `Message`, `InfoMessageType`, `VisibleIf` | `("$m", Error, nameof)` 33, `("@e", Error, VisibleIf = "@e")` 9, literal 17, `(literal, Warning, nameof)` 2 |
| 16 | `LabelText` | default, DAL | `(string text)` | `Text` | 78 |
| 17 | `HorizontalGroup` | `(All, true, true)` | `(float width = 0, int marginLeft = 0, int marginRight = 0, float order = 0)`, `(string group, float width = 0, int marginLeft = 0, int marginRight = 0, float order = 0)` | `Width`, `MarginLeft`, `MarginRight` (+ group fields) | `()` 36, `(float)` 6, `(string)` 1, `(string, Width = f)` 4 |
| 18 | `VerticalGroup` | `(All, true, true)` | `(string groupId, float order = 0)` | group fields | `("Row/Column")` 3, columns of a `HorizontalGroup` |
| 19 | `BoxGroup` | `(All, true, true)` | `(string group, bool showLabel = true, bool centerLabel = false, float order = 0)` | `ShowLabel`, `CenterLabel` | `(string)` 4 |
| 20 | `ButtonGroup` | `(Method, true, true)` | `(string group = "_DefaultGroup", float order = 0)` | group fields | `(string)` 2 |
| 21 | `Title` | `(All, true, true)`, DAL | `(string title, string subtitle = null, TitleAlignments titleAlignment = Left, bool horizontalLine = true, bool bold = true)` | `Title`, `Subtitle`, `TitleAlignment`, `HorizontalLine`, `Bold` | `(string)` 6 |
| 22 | `LabelWidth` | default, DAL | `(float width)` | `Width` | `(int)` 23 |
| 23 | `HideLabel` | default | `()` | — | 28 |
| 24 | `SuffixLabel` | `(All, true, false)` | `(string label, bool overlay = false)` | `Label`, `Overlay` | `(string, Overlay = bool)` 32 |
| 25 | `PropertyOrder` | default | `(float order)` | `Order` | `(int)` 38, 11 of them on `field:` targets |
| 26 | `InlineProperty` | `(All, false, false)` | `()` | `LabelWidth` | `()` 36, `(LabelWidth = n)` 10 |
| 27 | `MultiLineProperty` | default | `(int lines = 3)` | `Lines` | `(int)` 8 |
| 28 | `EnumToggleButtons` | default | `()` | — | 7 |
| 29 | `ListDrawerSettings` | default, DAL | `()` | see below | 51 |
| 30 | `TableList` | default | `()` | — | 9 |
| 31 | `Searchable` | default, DAL | `()` | — | 2 |
| 32 | `InlineEditor` | default | `(InlineEditorObjectFieldModes objectFieldMode)`, `(InlineEditorModes inlineEditorMode = GUIOnly, InlineEditorObjectFieldModes objectFieldMode = Boxed)` | `InlineEditorMode`, `ObjectFieldMode`, `Expanded` | `()` 12, `(CompletelyHidden)` 13, `(Expanded = b, ObjectFieldMode = m)` 2 |
| 33 | `PreviewField` | default | `()`, `(float height, ObjectFieldAlignment alignment)`, `(ObjectFieldAlignment alignment)` | `Height`, `Alignment` | `(Right)` 14, `(Left)` 2, `(Left, Height = 100)` 2, `(64, Left)` 1, `field: (64f, Left)` 1, `()` 1 |
| 34 | `ValueDropdown` | default | `(string valuesGetter)` | `ValuesGetter` | `(nameof)` 12 |
| 35 | `HideReferenceObjectPicker` | default | `()` | — | 4 |
| 36 | `DoNotDrawAsReference` | default | `()` | — | 5 (no-op marker) |
| 37 | `ShowInInspector` | default, not sealed | `()` | — | 47 |
| 38 | `Button` : `ShowInInspector` | `(Method, false, false)` | `()`, `(string name)`, `(string name, ButtonSizes buttonSize)` | `Name`, `ButtonHeight`, `DirtyOnClick = true` | `()` 22, `(string)` 41, `(nameof)` 1, `(string, Large)` 2 |
| 39 | `TitleGroup` : `PropertyGroup` | `(All, true, true)` | `(string title)` | group fields | `(string)` 1, the parent of a `HorizontalGroup("Title/Row")` path |
| 40 | `PropertyTooltip` | default, DAL | `(string tooltip)` | `Tooltip` | 1, on a `[ShowInInspector]` property |
| 41 | `HideInPlayMode` | default, DAL | `()` | — | 1, on a `[ShowInInspector]` property, on four branches |
| 42 | `HideInEditorMode` | default, DAL | `()` | — | none |
| 43 | `DisableInPlayMode` | default, DAL | `()` | — | none |
| 44 | `DisableInEditorMode` | default, DAL | `()` | — | none |

`ListDrawerSettings` members:

- Fields: `HideAddButton`, `HideRemoveButton`, `ListElementLabelName`, `CustomAddFunction`,
  `CustomRemoveElementFunction`, `OnTitleBarGUI`, `OnBeginListElementGUI`, `OnEndListElementGUI`, `ElementColor`,
  `AddCopiesLastElement`, `ShowFoldout = true`. The two element callbacks name a `void` method that takes the element's
  `int` index, called before and after each element; their one use sets them inside an `#if UNITY_EDITOR` in the
  argument list.
- Properties that distinguish "unset" from `false`, each with a read-only `…HasValue` flag: `ShowPaging`
  (`PagingHasValue`), `DraggableItems` (`DraggableHasValue`), `NumberOfItemsPerPage`
  (`NumberOfItemsPerPageHasValue`), `DefaultExpandedState` (`DefaultExpandedStateHasValue`), `ShowIndexLabels`
  (`ShowIndexLabelsHasValue`).

## Support types

| Type | Shape |
|---|---|
| `PropertyGroupAttribute` | abstract; fields `GroupID`, `GroupName` (last path segment), `Order`; protected `(string groupId, float order)` |
| `DontApplyToListElementsAttribute` | marker, `AU(Class)` |
| `DisableQuetzInspectorAttribute` | `AU(Class, false, true)`, `[Conditional("UNITY_EDITOR")]`; the per-type opt-out |
| `InfoMessageType` | `None, Info, Warning, Error` |
| `ButtonSizes` | `Small = 0, Large = 31` (pixel heights) |
| `ObjectFieldAlignment` | `Left = 0, Right = 2` |
| `InlineEditorModes` | `GUIOnly` |
| `InlineEditorObjectFieldModes` | `Boxed = 0, Foldout = 1, CompletelyHidden = 3` |
| `TitleAlignments` | `Left` |
| `SdfIconType` | `None, Plus` |
| `IValueDropdownItem` | `string GetText()`, `object GetValue()` |
| `ValueDropdownItem<T>` | struct; fields `Text`, `Value`; `(string text, T value)`; `ToString()` |
| `ValueDropdownList<T>` | `List<ValueDropdownItem<T>>` with `Add(string text, T value)` and `Add(T value)` |

## Strings resolved at edit time

Member references (`nameof(X)` or `"X"`) resolve on the declaring instance: fields, readable properties and
methods, static or instance, any access, walking base types.

`$`-strings (InfoBox messages), such as `$ValidationError`, are always a single member.

`@`-expressions form a closed grammar of the shapes found:

| Shape | Examples |
|---|---|
| member | `@MinAngle`, `@errorMessage` |
| parameterless call | `@GetValidationMessage()`, `@HasErrors()` |
| negated `string.IsNullOrEmpty(member)` | `@!string.IsNullOrEmpty(errorMessage)` |
| static member path | `@UnityEngine.Application.isPlaying` |

Anything else is a resolver error shown in the inspector, and the migration wizard reports it before migrating.

## Editor API

| Odin | Quetz (`PD.QuetzInspector.Editor`) | Used members |
|---|---|---|
| `OdinEditor` | `QuetzEditor` | `OnEnable`, `OnDisable`, `OnInspectorGUI` (base call first), `target`, `targets`, `Repaint` |
| `OdinValueDrawer<T>` | `QuetzValueDrawer<T>` | `Initialize`, `DrawPropertyLayout(GUIContent)`, `CallNextDrawer(GUIContent)`, `ValueEntry.SmartValue`, `Property.Tree.UnitySerializedObject` |
| `OdinAttributeDrawer<TAttribute, TValue>` | `QuetzAttributeDrawer<TAttribute, TValue>` | `DrawPropertyLayout`, `CallNextDrawer`, `ValueEntry.SmartValue`, `Property.Tree.WeakTargets` |
| `SirenixEditorGUI.ToolbarButton(SdfIconType, bool)` | `QuetzEditorGUI.ToolbarButton(SdfIconType, bool)` | — |
| `GenericSelector<Type>` | `QuetzEditorGUI.ShowDropdown<T>(Rect, string, IReadOnlyList<T>, Func<T, string>, Action<T>)` | applied by an exact patch to the one call site |
| `[OdinDrawer]` | removed | — |

Users are about a dozen project files:
- custom editors that derive from `OdinEditor`, call the base `OnInspectorGUI` and add IMGUI or Scene-view handles;
- an open generic value drawer over a project wrapper type `Reference<T>`;
- one attribute drawer for an `int` attribute;
- a catalog's list title-bar toolbar.

Third-party code behind `#if ODIN_INSPECTOR` (for example BlackBox and AYellowpaper SerializedCollections) switches to
its non-Odin branch when the define goes; the migration wizard lists it separately because projects do not edit
third-party folders.
