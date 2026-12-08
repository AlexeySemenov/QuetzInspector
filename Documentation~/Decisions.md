# Decisions

Odin Inspector behaviour that Quetz has to match or deliberately depart from. Every answer is observed from outside, in a
running editor with Odin installed, never taken from Odin's code. An answer says what was seen, how it was seen, and
what Quetz does about it.

Reference environment: Unity 6000.3.20f1, Odin Inspector 3.3.1.13 without Odin Validator, Windows, dark skin, inspector
450 px wide. The Unity 2022.3 lane is still to be observed; an answer that depends on the Unity version says so.

Status: **open** (not observed yet), **answered**, **partial** (answered except for the part a person has to check, listed
under [Checks left for a person](#checks-left-for-a-person)), **deferred** (with the reason and the default Quetz follows
until it is answered).

Where Quetz does not copy Odin, the answer names a departure, listed under [Departures from Odin](#departures-from-odin).
A departure is **proposed** until it is signed off; the tables there say which ones are accepted.

## How the answers were observed

Observed on 2026-12-08 in one editor.

- **Fixtures** come from `Samples~/ParityFixtures`. `QuetzBehaviourFixture` has a block of members for each question,
  commented with the question id. A second asset of the same type serves multi-selection. Separate fixtures cover a
  drawer that exists only for UI Toolkit and a ScriptableObject type from an Editor assembly. Callbacks and validators
  record which object called them and in what order.
- **The probe.** Most answers come from `OdinParityProbe`, a 450 px window that draws an Odin `PropertyTree` the way the
  golden-master dump does. It sends synthetic mouse, keyboard, command and drag events, runs context-menu items through
  Odin's public `PopulateGenericMenu`, and captures the window as PNG. Questions about Unity's own Inspector window used
  a separate locked Inspector window.
- **Safety.** Values were changed only on in-memory copies, and on-disk assets stayed clean. No native menu was opened
  and play mode was not entered.
- **Review.** For each group of questions, one agent observed and a second agent repeated the observation
  independently. Where the second run contradicted the first, the answer below takes the second run's corrected
  wording.
- **Persisted expansion state.** Odin remembers expansion state per type and member path (Q31). A list or foldout that
  is open on the first draw may therefore be open because an earlier run expanded it, not by default.

## Questions

| Id | Question | Status |
|---|---|---|
| [Q01](#q01) | Member order when fields, `[ShowInInspector]` properties and buttons are mixed, including a `[Button]` declared in a base class next to fields declared in a derived class, and `PropertyOrder` ties. | answered |
| [Q02](#q02) | Do `MinValue` and `MaxValue` clamp only on edit, or also on draw? Which bound wins when coupled `@` bounds cross? | answered |
| [Q03](#q03) | `MinMaxSlider`: are typed out-of-range values clamped, or only reported? | answered |
| [Q04](#q04) | `ShowIf` and `HideIf` truthiness for non-bool results (enum, string, object); is the optional value ignored for bool members? | answered |
| [Q05](#q05) | Message placement relative to the property and to `Header`, `Title` and `Space`, on plain and drawer-backed leaves; message order; exact texts (`Required`, `MinValue`/`MaxValue` including `Vector4`, `AssetsOnly`, the `ValidateInput` default); severity colours; the `SuffixLabel` overlay position when a `Header` is present. | answered |
| [Q06](#q06) | `ValidateInput`: is a first parameter not named `value` bound? Is the condition evaluated for the first target only, or per target? | answered |
| [Q07](#q07) | Is `HideIf` on an auto-property, applied to the property and not to its backing field, inert? | answered |
| [Q08](#q08) | Is `UnityEngine.InspectorName` on a field honoured? | answered |
| [Q09](#q09) | Does Odin draw ScriptableObjects whose type lives in an Editor assembly? | answered |
| [Q10](#q10) | What does member-level `[InlineProperty]` on an array field do to its elements? | answered |
| [Q11](#q11) | List element labels: is an `InlineEditor(CompletelyHidden)` element with `ListElementLabelName` drawn as a foldout header or flat? Are complex elements without a label drawn flat? | answered |
| [Q12](#q12) | List chrome and defaults as the drawer preferences set them, on the reference machine and every designer machine: paging and page size, item count, draggable, index labels, open by default, paging hidden while collapsed or with one page, foldout hidden while empty, the expand-all button, paging in tables, zebra row colours for both skins, the foldout animation, the quaternion draw mode. | partial |
| [Q13](#q13) | What `+` adds for each element kind: primitive, enum, string, struct, class with initializers, class without a parameterless constructor, Unity object, `InlineEditor(CompletelyHidden)` Unity object, managed reference. For managed references: is a type picker shown, and what does cancelling it do? | answered |
| [Q14](#q14) | Is a `CustomAddFunction` that returns the element called once or once per target? Does `AddCopiesLastElement` on a `[SerializeReference]` list make a deep copy with a new instance? | answered |
| [Q15](#q15) | When does `OnValueChanged` fire: on context-menu Revert, Paste, Duplicate and Delete and their shortcuts; on undo with `InvokeOnUndoRedo`, only when the value changed or on every undo; with `IncludeChildren` on drag-reorder and remove; for edits inside an inline sub-asset editor, does the host list's handler run? | partial |
| [Q16](#q16) | `HorizontalGroup` automatic label width and gap, where the row starts under indentation, and `LabelWidth` inside indented lists. | answered |
| [Q17](#q17) | `ValueDropdown` item text for plain values (a `Sprite`, a `System.Type`), and the item count above which search appears. | answered |
| [Q18](#q18) | `AssetSelector` on an interface-typed field with `FlattenTreeView`, and on a Unity object field inside list rows: dropdown layout, folder tree, list size and search. | answered |
| [Q19](#q19) | `PreviewField` default height, how materials preview, and the look under Odin's object field. | answered |
| [Q20](#q20) | `EnumToggleButtons` on a `[Flags]` enum with a composite value, and `InspectorName` on enum members. | answered |
| [Q21](#q21) | Inline editors: is the script field shown? Is there a header? | answered |
| [Q22](#q22) | Do `[ShowInInspector]` values on a component refresh live in play mode? | deferred |
| [Q23](#q23) | Do managed-reference instances of types without `[Serializable]` keep their field values? | answered |
| [Q24](#q24) | How is a `Quaternion` field drawn: as Euler angles or as xyzw? | answered |
| [Q25](#q25) | When does `DelayedProperty` commit: on Enter, on focus loss, or both? | answered |
| [Q26](#q26) | How is a field drawn whose type has only a UI Toolkit property drawer (for example Cinemachine 3 `NoiseSettings`)? | answered |
| [Q27](#q27) | `Title` spacing; `Title` and `Header` order when both are on one member; a `Header` inside an `InlineProperty` host. | answered |
| [Q28](#q28) | When a project value drawer writes its value while drawing, is the owner marked dirty on a plain view, and when? | answered |
| [Q29](#q29) | Is a hidden member's `Header` suppressed in every context, including group columns and composites? | answered |
| [Q30](#q30) | Dragging Project assets onto lists: the header versus rows, the insert position, modifiers, and drags between lists. | partial |
| [Q31](#q31) | Expansion state: does it survive an editor restart? Is it shared between instances of one type, and are element indices part of the key? | partial |
| [Q32](#q32) | `Searchable` matching: by id or `ListElementLabelName`, by object name, by child field values, and inside inline editors. | answered |
| [Q33](#q33) | Context-menu entries on a list header, a list row and a composite header. | partial |
| [Q34](#q34) | Multi-selection: mixed list sizes, mixed managed-reference types, `ShowIf` disagreement between targets, buttons. | answered |
| [Q35](#q35) | Are foldouts (composite, managed reference, inline editor, list) clickable under `ReadOnly`, `DisableIf` or a false `EnableIf`? | answered |
| [Q36](#q36) | The object field and the object selector (`useNewObjectSelector = 1`); are some types (`Sprite`, `Texture`) drawn as square previews by default? | answered |
| [Q37](#q37) | The type selector and the polymorphic field header: ordering, naming, the None item, and whether the base type is offered (`showBaseType = 1`). | answered |

## Answers

### Q01

**Member order.** Answered.

- **Observed.**
  - Odin builds the root list in three blocks by member kind: fields first, then `[ShowInInspector]` properties, then
    `[Button]` methods. A non-serialized `[ShowInInspector]` field counts as a field.
  - Within each block, base-class members come before derived-class members, each in declaration order. So
    `BaseProperty` follows every derived field but precedes `DerivedProperty`.
  - A stable sort by `PropertyOrder` (default 0) is applied last. Members with equal order keep the block order, so the
    three `PropertyOrder(1)` members end up last as `tieField`, `TieProperty`, `TieButton`, although they were declared
    apart.
  - A group takes the position of its first member. The Script field stays above everything, including
    `PropertyOrder(-1)` members.
  - Consecutive buttons are 18 px apart; fields are 20 px apart.
- **Method.** The root children of the tree and their drawn rects, in the behaviour fixture and the forms fixture.
- **Quetz.** `MemberOrdering.Compare` uses these keys, in order:
  1. `PropertyOrder`;
  2. member kind: field, property, method;
  3. inheritance depth, base first;
  4. declaration order.

  This corrects the planned key order, which put inheritance depth before member kind. A group sits where its first
  member sits.
- **Left.**
  - Order ties between a base member and a derived member.
  - Members that hide or override a base member.
  - Static `[ShowInInspector]` members.
  - `PropertyOrder` on a group.

### Q02

**`MinValue` and `MaxValue`.** Answered.

**Observed.**

- **Drawing never clamps.** Out-of-range values stay as they are through hundreds of repaints, in the probe and in
  Unity's Inspector window. Odin only reports them, for example `Value must be ≥ 0, but is -5.`
- **Editing clamps at every GUI change** (each keystroke or drag step), not at commit, with a quirk: for a scalar, the
  clamp is skipped whenever the clamped result equals the value stored before that change. So out-of-range input is
  kept while the field holds the bound.
  - Typing `-201` into `belowMin` (`MinValue(0)`, holding 0) gives, keystroke by keystroke: `-` → 0, `-2` → −2 kept,
    `-20` → 0, `-201` → −201 kept.
  - Dragging by the label alternates between the bound and the dragged value, so the end value depends on the number
    of steps.
- **Vectors behave differently.** Odin clamps the vector as it was stored before the edit, then applies the edited
  component unclamped. The edited component may leave the range while untouched invalid components snap to the bound:
  (−1, 2, −3, 4) → w `-` → (0, 2, 0, 4) → w `-5` → (0, 2, 0, −5) → x `7` → (7, 2, 0, 0).
- **Crossed coupled bounds** (`MinValue("@lowBound")` = 5 over `MaxValue("@highBound")` = 1). `MaxValue` applies
  outside `MinValue`, each with the same skip rule, so the result depends on history:
  3 → `0` → 1; 1 → `3` → 5; 5 → `0` → 0.
  - One message is shown at a time: the `MinValue` message when both bounds fail (`Value must be ≥ 5, but is 3.`), the
    `MaxValue` message otherwise (`Value must be ≤ 1, but is 5.`).
- **With several targets,** one value is written to all of them.

**Method.** Repeated typing, label drags and repaints on in-memory copies; the drawer chain read through Odin's public
API.

**Quetz.**

- Never clamp on draw, as planned.
- On a user edit of a scalar, clamp the new value to the bound every time.
- On a vector, clamp only the edited component and leave the others as they are.
- Crossed bounds: clamp to the minimum, then to the maximum, so the maximum wins. When both fail, draw only the
  `MinValue` message, as Odin does.
- These rules are departure [D1](#departures-from-odin).

**Left.**

- Whether declaration order decides which bound wins: the fixture only declares `MinValue` before `MaxValue`.
- Behaviour with Odin Validator installed.
- The Unity 2022.3 lane.

### Q03

**`MinMaxSlider`.** Answered.

- **Observed.**
  - Drawing does not clamp: (−0.5, 1.5) is drawn as is, with the slider spanning the bar and
    `Number is not in range.` above it.
  - A value typed into the min or max field is clamped to the slider limits at every keystroke. The clamp always
    applies, even when the value already sits at a limit; this differs from `MinValue`.
  - Only the edited component is clamped, and only against the limits, not against the other component. Typing `5`
    into min gives 1, and a max of 0.2 below a min of 0.4 is kept.
  - The message stays until both components are in range.
  - Dragging moves one thumb inside the limits and leaves the other value alone. A click left of the centre moves the
    min thumb; a click right of it moves the max thumb.
- **Method.** Typing and slider drags in the probe; drawing checked in the Inspector window too.
- **Quetz.** The same.
- **Left.** Typing a min above the max was not examined.

### Q04

**`ShowIf` and `HideIf` truthiness.** Answered.

- **Observed.** Without a compare value:
  - a bool counts as its own value;
  - a string counts as true when it is neither null nor empty, and `" "` is true;
  - a Unity object follows Unity's null check, so a destroyed object counts as false;
  - an enum is always true, whatever its value;
  - any other value is true when not null.

  For a bool member the optional compare value is ignored: `ShowIf(nameof(flag), false)` shows the member when `flag`
  is true. With several targets the first target decides ([Q34](#q34)).
- **Method.** Condition values set through the tree on an in-memory copy; visibility read after the next repaint.
- **Quetz.** The same; this matches the plan.
- **Left.**
  - Int, float, struct and collection condition members.
  - Compare values on enum, string and object conditions.
  - Method or expression conditions that return a non-bool value.

### Q05

**Messages.** Answered.

**Observed.**

- **Order, top down:**
  1. decorators: `Header`, `Title`, `Space`;
  2. every `InfoBox`;
  3. validation messages: `Required`, `ValidateInput`, `MinValue`/`MaxValue`, `AssetsOnly`;
  4. the field row.

  An `InfoBox` declared after `Required` is still drawn above it. A leaf drawn by a Unity `PropertyDrawer` follows the
  same order. A 2 px gap separates each box from the next box and from the field.
- **Validation box.**
  - 32 px tall, 36 px for two lines, inset 1 px on each side.
  - A 16 px icon sits 12 px inside the border; the text starts 31 px in.
- **InfoBox.**
  - Spans the full row.
  - Info and Error boxes are 26 px tall, Warning 24 px, `None` 18 px with no icon.
  - The icon sits 6 px inside the border; the text starts 25 px in.
- **Look.**
  - Message text is 10 pt, and the box fill is the same for every severity.
  - Only the icon shows severity: a red octagon for Error, a yellow triangle for Warning, a white circle with `i` for
    Info.
  - A `ValidateInput` with severity `None` shows the Info icon; an `InfoBox` with `None` shows no icon.
- **Texts, verbatim:**
  - `<Nice Name> is required`;
  - `Value must be ≥ 0, but is -5.` and `Value must be ≤ 10, but is 20.`. The value is printed as stored, for example
    `-2.25`;
  - for a vector, one box with a line per failing component, such as `x must be ≥ 0, but is -1.`;
  - `<TypeName> <object name> is not an asset.`, for example `GameObject QuetzProbeObject is not an asset.`;
  - the `ValidateInput` default, `Value is invalid for '<Nice Name>'`, without a period;
  - `Number is not in range.` for `MinMaxSlider`.
- **SuffixLabel.** The overlay suffix stays inside the field row, right-aligned, below any `Header`.

**Method.** Rects read through Odin's public API, pixel scans of captures, and text crops, on one target and two.

**Quetz.**

- Draw in this order, with these sizes and texts.
- `InfoBox`es come in declaration order, then validation messages in declaration order. Declaration order between
  validator kinds is not confirmed yet (see Left).
- Messages stay outside a Unity drawer's row, as planned.
- One exception: on a field with both a Unity decorator and a Unity attribute drawer, Unity draws the decorator inside
  its own row, so Quetz's messages end up above that `Header`, accepted departure A6.

**Left.**

- Light-skin colours.
- How long messages wrap.
- Message order when `MinValue` is declared before `ValidateInput`.
- A field with a `Header`, a Unity attribute drawer such as `Range`, and a message. Only a drawer bound to a type was
  observed.
- Measurements in the Inspector window rather than the probe.
- The Unity 2022.3 lane.

### Q06

**`ValidateInput` binding and targets.** Answered.

- **Observed.**
  - A one-parameter method is bound whatever its parameter is called (`IsPositiveResources(int resources)`). It runs on
    every validation pass, which means every repaint.
  - With several targets, the condition runs only for the first target in selection order, and the other targets'
    methods are never called. The message depends on the selection order, and the field shows the mixed-value dash
    either way.
- **Method.** Typing on one target; two-target trees in both orders, with each validator call recorded.
- **Quetz.**
  - Bind the first parameter by position.
  - Validate every target and show the message of the first target that fails, departure
    [D5](#departures-from-odin).
- **Left.** `Required` and `MinValue` with disagreeing targets.

### Q07

**Property-targeted attributes on an auto-property.** Answered.

- **Observed.** Yes, it is inert.
  - The tree holds only the backing field `<AutoHidden>k__BackingField`, labelled `Auto Hidden`, and it is drawn whatever
    `flag` says.
  - The `HideIf` on the property is not among the backing field's attributes.
  - Attributes written with the `field:` target do apply: `[field: PropertyOrder(-1)]` moves the member, and
    `[field: PreviewField(64f, ...)]` draws it 64 px tall.
- **Method.** The backing field's attributes and visibility, with `flag` true and false.
- **Quetz.** Read attributes only from the backing field. Label it by stripping `<X>k__BackingField` to `X` and
  nicifying the result. The activation report lists property-targeted Quetz attributes on auto-properties as inert.
- **Left.** `[field: HideIf(...)]`, and an auto-property that also carries `[ShowInInspector]`.

### Q08

**`InspectorName` on a field.** Answered.

- **Observed.** No. The label is the nicified field name, `Inspector Named`, not `Renamed Field`. The attribute is
  present on the property but has no effect. For enum members see [Q20](#q20).
- **Method.** The drawn label, the tree label and the attribute list, on one target and two.
- **Quetz.** Ignore `InspectorName` on fields and members.
- **Left.** `InspectorName` on a `[ShowInInspector]` property, and combined with `LabelText`.

### Q09

**ScriptableObjects from an Editor assembly.** Answered.

- **Observed.** Yes, exactly like a runtime type.
  - Unity creates Odin's editor for a type compiled into `Assembly-CSharp-Editor`.
  - `MinValue` and `Required` show their messages.
  - The `[Button]` is drawn full width and runs once per click, both in the Inspector window and in the probe.
- **Method.** `Editor.CreateEditor` and a locked Inspector window, on the asset and on an in-memory copy.
- **Quetz.** Activation does not filter on the assembly. Types from Editor assemblies are drawn like any other.
- **Left.** The Unity 2022.3 lane.

### Q10

**Member-level `[InlineProperty]` on an array.** Answered.

- **Observed.**
  - The attribute reaches every element, and the list keeps its own foldout header.
  - Each element is drawn flat: its fields sit directly in the row between the drag handle and the remove button,
    with no foldout and no label.
  - Odin already draws unlabelled complex elements this way, so the result is pixel-identical to the same list without
    the attribute.
- **Method.** Element attributes and rects, and a pixel comparison with equal values.
- **Quetz.** Pass the attribute down to the elements. Unlabelled complex elements are drawn flat in any case.
- **Left.** Whether the attribute removes a foldout that would otherwise appear, for example together with
  `ListElementLabelName`.

### Q11

**List element labels.** Answered.

- **Observed.**
  - **`InlineEditor(CompletelyHidden)` with `ListElementLabelName`.** Each element is drawn flat as the embedded editor
    body (`Id`, `Amount`, a collapsed `Child` foldout), in 60 px rows at a 66 px pitch. The label name has no visible
    effect, with or without `Searchable`.
  - **Complex and struct elements without a label name.** Also flat, with their child labels in the row, in 38 px rows
    at a 44 px pitch.
  - **Ordinary composite elements with `ListElementLabelName`.** Each element is a collapsed foldout titled with the
    label member's value (`apple`, `pear`), in 18 px rows at a 25 px pitch.
- **Method.** Rects and captures of each list, expanded.
- **Quetz.** The same.
- **Left.** An inline editor in a mode other than `CompletelyHidden` combined with `ListElementLabelName`.

### Q12

**List chrome and defaults.** Partial: one machine only.

**Observed.** Drawer preferences on this machine, read through the survey and live:

- `NumberOfItemsPrPage` 15, `ShowItemCount` true, `ShowIndexLabels` false, `OpenListsByDefault` false;
- `HidePagingWhileCollapsed` true, `HidePagingWhileOnlyOnePage` true, `HideFoldoutWhileEmpty` true,
  `ShowExpandButton` true, `ShowPagingInTables` false;
- `ExpandFoldoutByDefault` false;
- zebra colours: even 0.235 and odd 0.200 on the dark skin, even 0.839 and odd 0.788 on the light one;
- `GUIFoldoutAnimationDuration` 0.13 s, `QuaternionDrawMode` Eulers.

There is no global paging switch or draggable setting.

What the list chrome looks like:

- **Header.** 22 px tall, with a non-bold label, the count in grey (`N items`, also `1 items`) and a separate `+` cell.
  An empty list reads `Empty` and has no foldout.
- **Rows.** Every row has a `≡` drag handle and a `×` remove button. Zebra striping starts with the lighter even
  colour, and no index labels are drawn.
- **Paging.** Paging appears from 16 items as `◄ [1] / 2 ►`, next to an expand-all `▼`/`▲` toggle. It is hidden while
  the list is collapsed and with 15 or fewer items.
- **`+` on a collapsed list** leaves the list collapsed.

**Method.** The drawer-settings survey (`Tools/Quetz/Golden Master/Dump Odin Drawer Settings`), a live read of the same
public settings, and captures.

**Quetz.** These values are the `ListDefaults`. Foldout animation is not copied (accepted departure A1).

**Left.**

- Running the survey on the reference machine and on every designer machine.
- The light skin.
- Paging in tables.
- Whether empty lists start expanded: every empty list reported expanded, but that state may have been remembered from
  earlier runs ([Q31](#q31)).

### Q13

**What `+` adds.** Answered.

- **Observed.** `+` adds a fresh default every time. It never copies the last element, even after that element was
  edited.

  | Element kind | `+` adds |
  |---|---|
  | `int` | 0 |
  | enum | the first member |
  | string | `""`, not null |
  | struct | `default`: `Pair(0, 0)` |
  | class with initializers | a new instance with its initializers kept: 5, `preset`, `[1, 2]` |
  | class without a parameterless constructor | a non-null instance with value 0 |
  | Unity object | null, without opening a picker |
  | `InlineEditor(CompletelyHidden)` Unity object | null; the element is drawn only about 6 px high |

  For a `[SerializeReference]` list, `+` adds nothing at first and opens Odin's type selector instead.
  - The selector sits directly under the list header and is as wide as the list.
  - It offers `None` and the same types as [Q37](#q37).
  - Clicking a type selects it; a mouse down is enough. A new instance with its initializers (`Circle`, radius 1, a new
    reference id) is added just after the click. `None` adds a null element.
  - Escape, or the popup closing before anything was clicked, adds nothing.
- **Method.** `+` on every list of an in-memory copy, with the values read back; the selector captured inside the same
  call.
- **Quetz.**
  - The same values.
  - The same picker for `[SerializeReference]` lists, adding only on confirm.
  - A null element in a `CompletelyHidden` list gets a visible object-field row, departure [D8](#departures-from-odin).
- **Left.**
  - A real mouse click in the selector.
  - Whether the class without a parameterless constructor is constructed or left uninitialized (fixture gap).

### Q14

**Custom add and copies.** Answered.

- **Observed.**
  - **`CustomAddFunction` returning the element.** Called once per target, but every call runs on the first selected
    target's instance: `CopyA` twice for [A, B], `CopyB` twice for [B, A]. Each target still receives its own instance.
    With one target the function runs once.
  - **`AddCopiesLastElement` on a `[SerializeReference]` list.** Each target appends a deep copy of its own last element:
    a new instance with a new reference id, and new nested objects. Existing elements keep their identity, and a
    collapsed list stays collapsed.
- **Method.** Two in-memory targets in both orders, with the calls recorded and the identity of every element checked.
- **Quetz.**
  - Copies go through `ManagedReferenceCloner` per target, as planned.
  - The add function runs once on each target's own instance, departure [D9](#departures-from-odin).
- **Left.**
  - A void `CustomAddFunction` that adds the element itself.
  - A last element that shares a sub-reference with another element.

### Q15

**When `OnValueChanged` fires.** Partial.

**Observed.**

- **Timing.** The handler runs after the change is applied, on the next draw, once per committed value change.
  - For a non-delayed field that means every keystroke that changes the value. Keystrokes that leave the value as it
    was add nothing, and so does Enter.
  - A text paste fires once.
- **Structural changes.** `×`, `Clear Collection` and `Paste Element` fire both the `IncludeChildren` handler and the
  shallow one.
- **Child edits.** Editing a child field fires only the `IncludeChildren` handler. Editing a field inside an element's
  `InlineEditor` fires the host list's `IncludeChildren` handler.
- **Undo and redo.**
  - With `InvokeOnUndoRedo = true`, the default, every such handler of the drawn objects fires on every undo and redo.
    This holds even when the undo touched another object, even for collapsed lists, and whether or not the handler's own
    value changed.
  - With `false`, the handler never fires on undo or redo.
- **Several targets.** Each handler runs once per target.
- **Context menus and shortcuts.**
  - The menus populated by Odin have no Copy, Reset, Revert, Duplicate or Delete items.
  - A list header gains `Paste Element` only while Odin's clipboard holds a compatible element.
  - The `Duplicate`, `Delete`, `SoftDelete`, `Copy` and `Paste` commands and their shortcuts do nothing on list rows.

**Method.** Typing, row removal, menu items run through `PopulateGenericMenu`, and undo or redo of the copy's own group
and of an unrelated object, with every handler call recorded.

**Quetz.**

- Fire after `ApplyModifiedProperties`, in the same event, accepted departure A5.
- Fire once per committed change.
- Fire on structural changes for shallow and `IncludeChildren` handlers alike, and on child edits only for
  `IncludeChildren`, counting edits inside an element's inline editor as child edits.
- `InvokeOnUndoRedo` fires only when the handler's own value changed, accepted departure A3.

**Left.**

- Context-menu Revert on a prefab instance.
- Drag-reorder of rows.
- A shallow handler on a struct-valued member when one of the struct's fields is edited.
- The real right-click menu.
- A shallow handler on a list edited through its elements' inline editors.

### Q16

**`HorizontalGroup` layout.** Answered.

- **Observed.**
  - **Columns.** 3 px between columns, and a 22 px row: 2 px of padding above and below the 18 px fields.
  - **Label width.** Each labelled column gets its own label width, `max(0.45 × column width − 40, 60)`, whatever its
    label's length. At 450 px every column gets 60 px and long labels are clipped. At 520, 600 and 800 px the widths
    are 67.8, 85.8 and 130.8.
  - **Fractional widths** are taken of the whole row with no gap subtracted. `HorizontalGroup(0.5f)` therefore
    overflows by 3 px, while `Width = 0.3` gives 128.4 px and the other column takes the rest.
  - **Under a composite foldout** the row starts 15 px right of the composite's rect and runs to the right edge.
  - **In list elements,** default labels shrink so that fields line up with the root field column.
    `LabelWidth(40)` is measured from the element's own left edge, so the field starts at left + 40 + 2.
  - **The probe** draws composite foldouts 3 px further right than the Inspector window does.
- **Method.** Rects and field borders in the probe and in the Inspector window at 450, 520, 600 and 800 px.
- **Quetz.** The same rules.
- **Left.**
  - Whether the floor is exactly 60: no column fell where `0.45w − 40` lies between 52 and 67.
  - `LabelWidth` on a group member.
  - Nested horizontal groups.
  - The Unity 2022.3 lane.

### Q17

**`ValueDropdown`.** Answered.

- **Observed.**
  - **Opening.** Clicking anywhere on the value column, arrow included, opens a popup directly under the field. The
    label does nothing.
  - **Popup.** As wide as the value column, with 23 px rows and thin separators. There is no `None` item, and the
    current value is highlighted.
  - **Item text and icons.**
    - Plain values show their `ToString()`.
    - A `Sprite` reads `<name> (UnityEngine.Sprite)` with a 16 px thumbnail.
    - A `System.Type` reads `QuetzBehaviourFixture.Circle`: the declaring type and the name, without the namespace,
      with the script icon.
  - **Search.** An auto-focused search field appears from 10 items: 9 have none, 10 have one.
  - **Closed field.**
    - It shows the same text without an icon for objects; a null object reads `null`.
    - A null `Type` reads `Null` with the script icon.
    - With several targets it reads `—`, and the popup highlights the last target's value.
- **Method.** Popups opened, captured and closed inside one call, with item counts from 1 to 40.
- **Quetz.** The same.
- **Left.** The popup's final height after Odin's auto-sizing.

### Q18

**`AssetSelector`.** Answered.

- **Observed.**
  - **Opening.** The field gets a small `⋮` button at the left of its value column. It opens a popup as wide as the
    value rect, button included.
  - **Popup.** It always has a search field, even with three items, and no `None` item.
  - **With `FlattenTreeView`.** A flat list of full paths. Sub-assets read `<asset path>/<sub-asset name>`, in the order
    `AssetDatabase.LoadAllAssetsAtPath` returns them, which is neither file order nor alphabetical.
  - **Without it.** A fully expanded folder tree under the roots `Assets` and `Packages`, with sub-assets (`.fbx`
    materials included) nested under their main asset. Folders have no icon; most leaves show a thumbnail.
  - **On an interface-typed field,** the dropdown arrow on the right opens the polymorphic type selector instead. That
    selector has search, `None` and `Find Unity Object ▸ <type>`. Clicking the field body opens nothing.
- **Method.** Popups opened, captured and closed inside one call; the selection tree read through Odin's public API.
- **Quetz.** The same, with `⋮` as a separate button before the object field.
- **Left.** The popup's final height, and scrolling a tree of about 1000 leaves.

### Q19

**`PreviewField`.** Answered.

- **Observed.**
  - **Size.** The row is 50 px tall, which is `SquareUnityObjectFieldHeight`. The label sits at the top left.
  - **With `ObjectFieldAlignment.Left`,** the value column holds only a 50 × 50 square at its start, with no name and no
    picker button.
  - **Content.** Empty, the square is a dark grey rounded box. A sprite fills it with the image, a material shows its
    lit sphere preview, and a prefab shows its rendered preview.
  - **With several targets** the square shows a centred `—`.
- **Method.** Rects, a pixel scan of the empty square, and captures with assets assigned to a copy.
- **Quetz.** The same, drawn from `AssetPreview`.
- **Left.**
  - Hover, click and drag on the square.
  - The default `Right` alignment.
  - An explicit height.

### Q20

**`EnumToggleButtons` and enum names.** Answered.

**Observed.**

- **Layout.** One button per named value, composites and `None` included, honouring `InspectorName`. At this width
  they wrap into rows of three: `None`, `A (renamed)`, `B` / `C`, `AB`, `All`.
- **Pressed state.** A button is pressed when all its bits are set; `None` is pressed only at 0.
- **Clicks.** A click clears the button's bits when all of them are set and ORs them in otherwise; `None` sets 0.
- **Closed flags popup.**
  - An exact named value reads as its name (`AB`, `All`, `None`).
  - Any other value joins the names of the set members: 5 reads `A (renamed), C`.
  - Unnamed bits are dropped: 9 reads `A (renamed)`, and 8 alone reads empty.
- **Plain enum popup.** It reads `Alpha (renamed)` for a member with `InspectorName`.
- **With several targets,** the buttons show the first target's value with no mixed state, while the popups read `—`.

**Method.** Click sequences on the toggles of an in-memory copy, with the values read back.

**Quetz.** The same, except that mixed toggles show Unity's mixed state, departure [D10](#departures-from-odin).

**Left.**

- The open enum popups, because they may be native menus.
- Row wrapping at other widths.

### Q21

**Inline editors.** Answered.

- **Observed.** No inline editor draws the inlined object's Script field, although the root object shows its own. By
  default there is no Unity-style header either.
  - **Boxed mode** (the default) draws a box. Its top row holds a foldout, the member label and the object field. The
    box opens with a short animation and starts collapsed.
  - **Foldout mode** draws no box: a foldout label with the object field, then the members indented.
  - **CompletelyHidden mode** draws the members only.
  - **Expansion.** `Expanded = true` starts the editor expanded, and a `ReadOnly` inline editor can still be expanded.
  - **Inlined members** keep their own attributes, such as `LabelText` and `ReadOnly` greying.
- **Method.** Captures of every mode on copies whose inlined objects were also copied.
- **Quetz.** The same, without the opening animation (accepted departure A1).
- **Left.**
  - `InlineEditor(DrawHeader = true)`.
  - The full-editor and preview modes.
  - An inlined type that has its own custom editor.

### Q22

**Live values in play mode.** Deferred: it needs play mode, and no fixture is a component with a runtime-changing
`[ShowInInspector]` member.

- **Default until answered.** Quetz repaints at Unity's normal Inspector rate, on events and on Unity's own play-mode
  repaints, without a repaint loop of its own. Odin's editor reports `RequiresConstantRepaint() == false` in edit mode.

### Q23

**Managed references of non-`[Serializable]` types.** Answered.

- **Observed.** Yes. In Unity 6000.3 the field values of such an instance are kept on disk, through
  `EditorJsonUtility`, through `Instantiate` and through `SerializedProperty`, whether the values were edited in the
  inspector or assigned in code. Odin draws the instance like any other managed reference, and its fields can be
  edited.
- **Method.** Edits through the probe, JSON round trips, `Instantiate`, and the YAML on disk (read only).
- **Quetz.** Treat these instances like `[Serializable]` ones, as planned.
- **Left.** The Unity 2022.3 lane.

### Q24

**`Quaternion`.** Answered.

- **Observed.** Drawn as Euler angles, `X 9.999999  Y 20  Z 30` with no W, because `QuaternionDrawMode` is Eulers.
  - The angles are recomputed from the stored quaternion on each draw, in Unity's 0..360 range, so float drift shows: a
    rotation authored as (10.5, −20, 370) reads 10.5, 340, 10.00001.
  - The context menu offers `Euler`, `Angle axis`, `Raw`, then `Zero`, then the presets Right, Left, Up, Down, Forward
    and Back.
- **Method.** Draws of two rotations and the populated context menu. The menu items were not run, because they may
  change an Odin preference.
- **Quetz.** Euler angles computed the same way. The draw-mode switch and the presets are not carried over, departure
  [D7](#departures-from-odin).
- **Left.** Nothing for Quetz. Whether the menu's mode items change the global setting or one property is moot, because
  D7 drops them.

### Q25

**`DelayedProperty`.** Answered.

**Observed.**

- **What commits.** Only Enter commits: a key-down with `KeyCode.Return`. `OnValueChanged` then runs once, by the next
  repaint. A key-down carrying only `\n` ends editing without committing.
- **Pending state.** While editing, the field and its label are painted yellow and show the pending text; the stored
  value is unchanged.
- **Leaving the field** does not commit and fires no callback. This holds for clicking another field, pressing Tab, or
  focusing another editor window.
  - Usually the yellow pending text stays, and a later click back into the field commits it at once, with one
    callback.
  - In two sequences where another window had taken focus, the pending text was dropped instead.
- **Escape** discards the pending text without a callback.

**Method.** Typing, Enter, Tab, clicks elsewhere and focus changes, with each callback recorded.

**Quetz.** Commit on Enter and on focus loss, one callback per commit; Escape discards. This is departure
[D2](#departures-from-odin).

**Left.** A comparison with Unity's own `[Delayed]` on focus loss (fixture gap).

### Q26

**A field whose type has only a UI Toolkit drawer.** Answered.

- **Observed.** It depends on the host.
  - **A plain IMGUI host** (a `PropertyTree` drawn in an editor window):
    - every rect of the whole tree becomes NaN and nothing is drawn, not even the Script field;
    - the window repaints continuously and no error is logged;
    - hiding that one property restores the layout.
  - **Unity's Inspector window:** Odin reserves a 20 px row in its IMGUI layout, between the neighbouring rows. It
    places the drawer's UI Toolkit element over that row, in a separate layer next to the IMGUI container.
    - The element shows the drawer's own label, not the member label, and uses a 120 px label column.
    - The element is bound: edits write to the object.
- **Method.** The same in-memory copy in the probe and in a locked Inspector window; the Inspector's visual tree read
  through UI Toolkit. The fixture field's type is a plain `[Serializable]` class, so a Unity object field with such a
  drawer was not observed.
- **Quetz.**
  - A Unity object field whose type has only a UI Toolkit drawer is drawn as an object field, accepted departure A4.
  - Any other type is drawn by Quetz's own drawers, departure [D6](#departures-from-odin).
  - In no host may one property break the layout of the rest.
- **Left.**
  - The real `NoiseSettings` case, in a project that uses Cinemachine 3.
  - Such a drawer nested inside a composite or a list.
  - The Unity 2022.3 lane.

### Q27

**`Title` and `Header`.** Answered.

- **Observed.**
  - **Order.** When one member has both attributes, the `Header` is drawn above the `Title` in either declaration order.
  - **Header block.** 28 px tall, with bold 12 pt text whose cap top sits 12 px down.
  - **Title block.** 31 px tall: bold text at the row's left edge with its cap top at +12, then a 1 px line across the
    whole row at +25, then 5 px of clear space.
  - **Subtitle.** It adds 18 px of grey 10 pt text, which moves the line to +43.
  - **Inside an `InlineProperty` host,** an inner `Header` is drawn in the field column, level with the host label.
    The inner members restart the full root label width from the content's left edge.
- **Method.** Pixel measurements in the probe, repeated in the Inspector window at 800 px.
- **Quetz.** The same.
- **Left.**
  - `Title` with `HorizontalLine = false`, `Bold = false` or an alignment.
  - `Title` on groups.

### Q28

**A value drawer that writes while drawing.** Answered.

- **Observed.** Yes, the owner is marked dirty during the first draw after the view opens, not when the view is
  created.
  - This happens in the probe and in Unity's Inspector window alike. On disk the asset's dirty count goes from 0 to 2
    once and then stays, because the repaired value is not rewritten.
  - Each first draw also adds one undo record. Its label is not stable: sometimes `Change <member> on <object>`, other
    times `Record Modification`, or whatever name the current undo group already had.
- **Method.** `QuetzHealedDrawer` replaces `\` with `/`. The on-disk asset was drawn in both hosts, and each change was
  discarded right away (`Undo.ClearUndo` plus `Resources.UnloadAsset`). The file stayed byte-identical.
- **Quetz.** A drawer's write during drawing is an ordinary change. It is applied once, through the normal path: set
  dirty and record one undo step with a stable label. Viewing such an asset dirties it. The inspect-all check lists
  this as an expected repair, as planned.
- **Left.**
  - Whether saving right after viewing persists the repaired value.
  - A tree drawn without undo (`Draw(false)`).

### Q29

**Headers of hidden members.** Answered.

- **Observed.** Yes. A member hidden by `HideIf` loses its `Header`, and no space is reserved for it. This holds at the
  root, inside an expanded composite and in a group column.
  - A horizontal group whose column has only hidden members drops that column, and the remaining column takes the full
    width.
  - With several targets the first target decides.
- **Method.** Rects and captures in both condition states, on one target and two in both orders.
- **Quetz.** Decorators share the member's visibility everywhere, and a column whose members are all hidden is dropped.
- **Left.**
  - List elements, inline hosts and other group kinds.
  - `ShowIf`.
  - `Title` on a hidden member.

### Q30

**Dragging assets onto lists.** Partial.

**Observed.**

- **Empty list.** Dropping anywhere on its header shows the Copy cursor and appends.
- **Non-empty list.** The header behaves differently over its title and over its right part.

  | Where | Cursor | Expanded list | Collapsed list |
  |---|---|---|---|
  | Over the title (x up to about 175 px at 450 px) | None | A synthetic drop still appends every object at the end, in drag order | Not checked |
  | Over the right part | Copy | The insertion gap opens above row 0, and the drop inserts there | A drop does not expand the list. It inserts at the row count from the last time the rows were drawn, so a second drop lands before the first |

  Holding a drag over the title of a collapsed list for about a second expands it.
- **Rows.**
  - Dropping on a row's object field highlights it and replaces the element.
  - Hovering a row's handle or left margin opens an insertion gap: before the row in its upper half, after it in its
    lower half. The drop inserts where the gap is at drop time.
- **Modifiers.** Ctrl and Alt change nothing.
- **Wrong type.** An object of the wrong type is refused: None over the handle and the header, Rejected over the object
  field.

**Method.** Synthetic drag events with hidden scene objects, on an in-memory copy.

**Quetz.**

- Rows: insert or replace as Odin does, with the gap showing where the drop lands.
- Wrong types are refused.
- A drop on the header of a non-empty list always appends at the end with the Copy cursor, whether the list is collapsed
  or expanded. This is departure [D3](#departures-from-odin).

**Left.**

- A real-mouse drop on the header of a non-empty list.
- Drags between lists.

### Q31

**Expansion state.** Partial.

- **Observed.**
  - **Key.** Odin keeps expansion state keyed by member path, element index included. The state is shared between
    instances of the same type: a foldout opened on one copy is open on a new copy.
  - **Reordering.** When elements are reordered, the state stays with the index, not with the element.
  - **Lifetime.** The state survives disposing the tree and building a new one.
  - **Odin's cache** is enabled and set to write to a file, capped at 1 MB.
- **Method.** Foldouts clicked on one copy and read on fresh copies; elements reordered in code.
- **Quetz.**
  - Key the state by the target type plus the property path, indices included, shared across instances.
  - Keep it across tree rebuilds and persist it per user under `Library/`.
  - Default to collapsed.
- **Left.**
  - Survival across an editor restart.
  - Whether Odin's own drag-reorder moves the state with the element.
  - Whether two types with the same member path share the state.

### Q32

**`Searchable`.** Answered.

**Observed.**

- **The search field** sits in the list header, between the title and the item count.
- **Matching is fuzzy:** a query matches as a subsequence, so `ape` matches `apple`.
- **Case.** A lowercase query letter matches either case. An uppercase query letter matches only at the start of a
  word: `Apple` and `Plum` match, while `APPLE`, `PLUM`, `pLum` and `Lum` do not.
- **What is searched:**
  - child field values, recursively, numbers included;
  - property names: `Child` matches every row;
  - other text, probably the type name: `Pear` matches both rows.
- **Unity-object elements** drawn as hidden inline editors match by object name only, not by the `ListElementLabelName`
  value and not by fields inside the inline editor.
- **While filtering:**
  - the count reads `N / M Items`;
  - `+` and the drag handles disappear;
  - matching rows stay collapsed;
  - a list with no match loses its foldout.

**Method.** Queries typed into the search field of three lists, on an in-memory copy with renamed element objects.

**Quetz.** The same matching and chrome.

**Left.** A non-hidden inline editor inside a searchable list.

### Q33

**Context-menu entries.** Partial.

**Observed.** These are the items Odin's public `PopulateGenericMenu` supplies; whether the real right-click menu adds
more is left for a person.

| Property | Items |
|---|---|
| List header | `Set Collection Size`, a separator, `Clear Collection`. `Clear Collection` is disabled while the list is empty |
| `ReadOnly` list header | The separator and a disabled `Clear Collection` |
| `DisableIf` list header | Both items, enabled |
| List header, Odin's clipboard holds a compatible element | `Paste Element` is added |
| Row of primitive, struct or plain class elements | Nothing |
| Composite header | Nothing |
| Managed reference, including a list element | `Change Type`, `Customize Type`. `Change Type` is disabled under `ReadOnly` |
| `[SerializeReference]` list header | `Change Type` and `Customize Type` (disabled) first, then the collection items |
| Unity object reference field or element, inline editor or not | `Open in new inspector`, disabled while the reference is null |
| Managed reference whose type differs between two targets | `Resolve type conflict with.../<target> (<type>)` is added for each target |

**Method.** `probe.MenuItems` on every list, row, composite and reference of the fixture, on one target and two.

**Quetz.**

- List headers offer `Set Collection Size`, `Clear Collection` and `Paste Element`, under the same conditions as Odin.
- Managed references offer `Change Type`.
- Rows and composites get only Unity's own property menu, through `BeginProperty`.
- `Customize Type`, `Resolve type conflict` and `Open in new inspector` are not carried over, departure
  [D7](#departures-from-odin).

**Left.** The real right-click menu on a list header, a row, a composite and an object field: whether Odin or Unity adds
Copy, Paste, Revert or Duplicate, and whether a right-click on a row reaches the row or the list.

### Q34

**Multi-selection.** Answered.

- **Observed.** With two targets:
  - **Primitives.** Conflicting values show Unity's mixed look: a dash in a toggle, `—` in int, float, string and enum
    fields.
  - **Lists of different lengths.**
    - The header reads `min / max items`, for example `1 / 3 items`.
    - Only the shared rows are drawn, followed by a dashed `------` row; a shared row whose values differ shows `—`.
    - `+` appends a default to the end of each target's own list.
  - **Managed references.** One whose type differs between the targets reads `— Conflict (<declared type>)` with no
    foldout. The same type with different values draws normally.
  - **Conditions.** `ShowIf` and `ValidateInput` are evaluated on the first target only; the other targets' validators
    are never called.
  - **Buttons.** A `[Button]` runs once per target, in target order.
- **Method.** Two in-memory targets in both orders, with fixture values and a second value set.
- **Quetz.**
  - The same look, append and button order.
  - `ShowIf`, `HideIf` and `EnableIf` follow the first target.
  - Validation runs on every target, departure [D5](#departures-from-odin).
- **Left.**
  - Changing the type of a conflicting managed reference.
  - Removing and dragging rows in lists of different lengths.

### Q35

**Foldouts in disabled members.** Answered.

- **Observed.** Every foldout that opened also closed on a second click.
  - **Under `ReadOnly`,** all four kinds stay clickable: composite, managed reference, inline editor and list. Their
    children are greyed.
  - **Under `DisableIf(true)`,** the composite and the list are clickable.
  - **Under a false `EnableIf`,** the composite is clickable but the managed reference is not.
    - Clicks on its arrow or label do nothing.
    - If it was expanded when it became disabled, it stays expanded with greyed children and cannot be collapsed.
- **Method.** Clicks on each foldout, with the expanded state read before and after.
- **Quetz.** Foldouts stay clickable under every disabled state, departure [D4](#departures-from-odin).
- **Left.** Whether the locked foldout comes from `EnableIf` or from any disabled managed reference.

### Q36

**Object field and object selector.** Answered.

- **Observed.**
  - **Size.** Plain `GameObject`, `Sprite`, `Texture2D`, `Material` and ScriptableObject fields are single 18 px rows.
    None gets a square preview by default.
  - **Odin's field** is a rounded field with an icon and text, followed by a pencil button and a picker button.
  - **The picker** opens Unity's own object selector, even with `useNewObjectSelector` on.
  - **Mixed values** read `— Conflict (<Type>)`.
- **Method.** Captures of each field kind, and the picker opened and closed inside one call.
- **Quetz.** Unity's standard object field and object selector, accepted departure A2.
- **Left.**
  - The pencil button.
  - The picker on scene objects.

### Q37

**Type selector and polymorphic header.** Answered.

- **Observed.**
  - **Header.**
    - Empty: `None (<FieldType>)` with a dropdown arrow and no foldout.
    - With a value: a collapsed foldout, a class icon and `<ValueType> (<FieldType>)`.
    - Type names read `DeclaringType.Name`, without the namespace.
    - Only the arrow opens the picker.
  - **Picker.**
    - A focused search field, shown even for one item, and a `None` row on top.
    - Below it, a flat, alphabetical list of types.
    - The list holds concrete, non-generic types with a parameterless constructor, the field's own type included when
      it is concrete.
    - `[Serializable]` is not required. Abstract types, open generics and types without a parameterless constructor are
      left out.
    - A plain interface field of a Unity object type also offers `Find Unity Object ▸ <type>`.
- **Method.** Headers captured at 450 and 1000 px; pickers opened, captured and closed inside one call; a type picked
  with a click.
- **Quetz.** The same, which matches the planned type filter.
- **Left.**
  - The picker's toolbar buttons.
  - Categories mode.
  - Closed generic subtypes.
  - Types in other namespaces or assemblies.

## Departures from Odin

**Accepted with the plan**, before the observations:

| Id | Quetz | Odin | Answer |
|---|---|---|---|
| A1 | No show/hide or foldout animation | Animates foldouts for 0.13 s | [Q12](#q12), [Q21](#q21) |
| A2 | Unity's standard object field and object selector | Its own field with pencil and picker buttons, and `— Conflict (<Type>)` for mixed values | [Q36](#q36) |
| A3 | `InvokeOnUndoRedo` handlers fire only when their own value changed | Every such handler fires on every undo and redo, even for an unrelated object | [Q15](#q15) |
| A4 | A Unity object field whose type has only a UI Toolkit drawer is an object field | Not observed for a Unity object field (Q26, Left). A non-object type is hosted over a reserved row in the Inspector window and breaks a plain IMGUI host, see D6 | [Q26](#q26) |
| A5 | `OnValueChanged` runs in the same GUI event, right after `ApplyModifiedProperties` | Runs on the next draw | [Q15](#q15) |
| A6 | On a field with both a Unity decorator and a Unity attribute drawer, Quetz's messages are drawn above the `Header` that Unity draws | Not observed for an attribute drawer; on a leaf with a type-bound Unity drawer, decorators stay above messages | [Q05](#q05) |

**Accepted on 2026-12-08**, proposed from the answers above:

| Id | Quetz | Odin | Answer |
|---|---|---|---|
| D1 | An edited scalar is clamped to its bound every time; an edited vector has only the edited component clamped | Skips the clamp when the result equals the previous value; clamps the untouched vector components and not the edited one | [Q02](#q02) |
| D2 | `DelayedProperty` commits on Enter and on focus loss | Commits on Enter only; pending text survives focus loss and is usually committed by a later click, but is sometimes dropped | [Q25](#q25) |
| D3 | A drop on a non-empty list's header appends at the end with the Copy cursor, expanded or collapsed | Over the title: the None cursor, yet a synthetic drop on an expanded list appends (collapsed not checked). Over the right part: inserts at row 0, or at a stale index on a collapsed list | [Q30](#q30) |
| D4 | A managed-reference foldout stays clickable under a false `EnableIf` | Locks it in its current state | [Q35](#q35) |
| D5 | Validation runs on every target and shows the first failing target's message | Runs `ValidateInput` on the first target only; `Required` and `MinValue` with disagreeing targets not observed yet | [Q06](#q06), [Q34](#q34) |
| D6 | A non-object type with only a UI Toolkit drawer is drawn by Quetz's own drawers | Hosts the UI Toolkit element in the Inspector window; breaks a plain IMGUI host | [Q26](#q26) |
| D7 | Not carried over: the quaternion draw-mode switch and presets, `Customize Type`, `Resolve type conflict`, `Open in new inspector` | Offers them in the context menu | [Q24](#q24), [Q33](#q33) |
| D8 | A null element in a `CompletelyHidden` inline-editor list gets a visible object-field row | Draws it about 6 px high | [Q13](#q13) |
| D9 | A returning `CustomAddFunction` runs once on each target's own instance | Runs once per target, always on the first target's instance | [Q14](#q14) |
| D10 | With several targets, `EnumToggleButtons` show Unity's mixed state | Shows the first target's value with no mixed state | [Q20](#q20) |

## Checks left for a person

They need a real mouse, a native menu, play mode, a restart or another machine. Do them with the editor in front, on
in-memory copies or a throwaway branch.

1. **Play mode** ([Q22](#q22)).
   - Give a component `[ShowInInspector]` members that change every frame: `Time.time`, a counter incremented in
     `Update`, and a field-backed value.
   - Do these values update with the mouse still, only on mouse move, or only when the Inspector gets focus? Compare
     with a plain serialized field changed in `Update`.
2. **Restart** ([Q31](#q31)). Expand a list and an element, restart the editor, and check whether they are still
   expanded.
3. **Right-click menus** ([Q15](#q15), [Q33](#q33)).
   - Open the real menu on a list header, a list row, a composite and an object field.
   - Note every item beyond the ones listed in Q33, and whether a right-click on a row reaches the row or the list.
4. **Drags** ([Q15](#q15), [Q30](#q30)).
   - Drag-reorder rows: does `OnValueChanged` fire, and does expansion move with the element?
   - Drag a row from one list to another.
   - Drop an asset on the title of a non-empty list's header.
5. **Prefab Revert** ([Q15](#q15)). Revert an overridden field with `OnValueChanged` on a prefab instance.
6. **Popups** ([Q13](#q13), [Q17](#q17), [Q18](#q18)).
   - Pick a type with a single real click in the managed-reference selector.
   - Measure the final heights of a `ValueDropdown` with 5 and with 40 items, and of an `AssetSelector` tree.
7. **Light skin** ([Q05](#q05), [Q12](#q12)). Box and zebra colours.
8. **Designer machines** ([Q12](#q12)). Run `Tools/Quetz/Golden Master/Dump Odin Drawer Settings` on the reference
   machine and on every designer machine.
9. **Saving after viewing** ([Q28](#q28)). On a throwaway branch, view an asset with a repairing drawer, save the project
   and check whether the file changed.
10. **Cinemachine 3** ([Q26](#q26)). Check the real `NoiseSettings` field in a project that uses it.
11. **Other lanes.**
    - Repeat the answers that name the Unity 2022.3 lane on Unity 2022.3.
    - Repeat Q02, Q05 and Q06 in a project with Odin Validator installed.

## Fixture gaps

Additions that would close the open parts above:

- **Validation ([Q02](#q02), [Q05](#q05), [Q06](#q06), [Q34](#q34)).**
  - Coupled bounds declared with `MaxValue` before `MinValue`.
  - `MinValue` declared before `ValidateInput`.
  - A wrapping message.
  - Target pairs that fail only on the second target, for `Required` and `MinValue`.
  - A field with a `Header`, a Unity attribute drawer such as `Range`, and a message.
- **Attributes on members ([Q01](#q01), [Q07](#q07), [Q08](#q08)).**
  - `PropertyOrder` ties across inheritance.
  - `[field: HideIf]`.
  - `InspectorName` on a `[ShowInInspector]` property.
- **Lists ([Q11](#q11), [Q12](#q12), [Q13](#q13), [Q14](#q14)).**
  - An inline-editor list in Boxed or Foldout mode with `ListElementLabelName`.
  - A `TableList` longer than 15 rows.
  - A field initializer on `NoDefaultConstructor`.
  - A `[SerializeReference]` array and a struct implementing `IShape`.
  - A void `CustomAddFunction`.
  - A last element sharing a sub-reference.
- **Other members ([Q17](#q17), [Q18](#q18), [Q19](#q19), [Q22](#q22), [Q25](#q25), [Q26](#q26)).**
  - A Unity `[Delayed]` member.
  - A deterministic, sorted sprite list for `ValueDropdown`.
  - A Unity-object `AssetSelector` with `FlattenTreeView`.
  - `PreviewField` with the default alignment.
  - A component fixture with runtime `[ShowInInspector]` values.
  - A UI Toolkit-only drawer nested in a composite and in a list.
- **Inline editors ([Q21](#q21)).**
  - `DrawHeader = true`.
  - Full-editor and preview modes.
  - An inlined type with a custom editor.
- **Context ([Q15](#q15), [Q30](#q30)).**
  - A prefab instance with an override.
  - A second object list to drag between.
  - A struct-valued member with a shallow `OnValueChanged`.
