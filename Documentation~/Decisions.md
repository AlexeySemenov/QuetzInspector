# Decisions

Odin Inspector behaviour that Quetz has to match or deliberately depart from. Every answer is observed from outside, in a
running editor with Odin installed, never taken from Odin's code. An answer says what was seen, how it was seen, and
what Quetz does about it.

Reference environment: Unity 6000.3.20f1, Odin Inspector 3.3.1.13 without Odin Validator, Windows, dark skin, inspector
450 px wide. The Unity 2022.3 lane is observed through golden-master dumps and the few observations that name it; an
answer that depends on the Unity version says so.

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
- **Attribute drawers (2026-12-10).** Later answers come from Odin's golden-master dumps of collection-free parity
  fixtures (`QuetzAttributeFixture`, `QuetzGroupFixture`, `QuetzEdgeFixture`, `QuetzHealedReferenceFixture` and
  additions to the component fixture) on both Unity versions, and from Odin's gallery pictures of them
  ([Baseline.md](Baseline.md)), read for message texts, numbers and closed picker texts. Paragraphs marked with that
  date are observed this way.
- **Collections (2026-12-11).** Later answers come from Odin's golden-master dumps of the collection fixtures (lists,
  tables, managed references, inline editors and four kinds of catalog) on both Unity versions, from Odin's gallery
  pictures of them, and from eight observations of Odin's list operations made through its public API with synthetic
  events, listed under [Odin observations for collections](#odin-observations-for-collections). Paragraphs marked with
  that date are observed this way.
- **Parity (2026-12-11 and 2026-12-12).** The last answers come from observations O9 to O18, made the same way on Unity
  6000.3 and, for O17 and O18, on Unity 2022.3 with Odin Validator installed
  ([Later observations](#later-observations)). Paragraphs that name one of them are observed this way.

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
| [Q12](#q12) | List chrome and defaults as the drawer preferences set them, on the reference machine and every designer machine: paging and page size, item count, draggable, index labels, open by default, paging hidden while collapsed or with one page, foldout hidden while empty, the one-page button, paging in tables, zebra row colours for both skins, the foldout animation, the quaternion draw mode. | answered |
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

  Until they are observed, Quetz follows [K2](#k2).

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

**Observed on 2026-12-10.**

- **Declaration order does not decide.** Crossed coupled bounds declared with `MaxValue` before `MinValue` show the
  `MinValue` message too when both fail, on both Unity versions.
- **A float is compared with the bound as a double.** A float member holding `0.01f` under `MinValue(0.01)` shows
  `Value must be ≥ 0.01, but is 0.01.`, and so do `0.3f` under `MaxValue(0.3)` and `0.1f` under `MaxValue(0.1)`, also
  per vector component: the float's double value lies on the wrong side of the bound. A float at `0.02f` and a double at
  0.01 show nothing.
- **Method.** The parity fixtures' dumps, and Odin's gallery picture of a probe asset with those members.
- **Quetz.** The same comparison and texts. The clamp stores `(float)bound`, so a float clamped to such a bound keeps
  Odin's message ([K21](#k21)).

**Observed on 2026-12-12** ([O17, O18](#later-observations)). With Odin Validator installed, Odin's Inspector also draws
Validator's own messages: a warning under a `[SerializeReference]` value type, and an error under a Unity object
reference that no longer resolves. Quetz does not replace Odin Validator. It draws the plain value ([Q37](#q37)) and
Unity's `Missing` object field ([A2](#departures-from-odin)). The golden master of the 2022.3 production project, which
has Validator installed, shows no other box of Validator's.

**Left.**

- Clamping while editing on the Unity 2022.3 lane; the 2022.3 dumps confirm the texts only.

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
- **Quetz.** The same, with Unity's slider: dragging the bar between the thumbs moves both, departure
  [D15](#departures-from-odin).
  - A drag writes only the thumbs that moved by more than float rounding. Unity recomputes the max as
    min + (max − min) on every drag step ([Spikes.md, I9](Spikes.md#editor-facts-the-attribute-drawers-rest-on)), so a
    min-thumb drag never writes the max, and a min thumb pushed onto the max stops there.
  - A thumb's rounding floor is 4 float epsilons of the largest finite magnitude among its own value and the limits; the
    max's also counts the min, because Unity computes it from the min. A thumb that comes back infinite or NaN is not
    written, and one that comes back finite from an infinite or NaN value is. With an infinite max, a min-thumb drag
    writes the min only and a max-thumb drag writes the limit Unity returns.
  - With several targets, a moved thumb or a typed field is written to every target, and each target keeps its other
    component, on serialized and `[ShowInInspector]` members alike. A `Vector2Int` thumb is written when its rounded
    value changes.
  - The min and max fields are 40 px wide with 3 px gaps; Odin's look about 39 px wide (a person check).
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
- **Quetz.** The same; this matches the plan. The rules are compiled into each condition, and a string member or call
  is read once ([K18](#k18)).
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

**Observed on 2026-12-10.**

- **Order across kinds.** Validators follow declaration order whatever their kind: a `MinValue` declared before a
  `ValidateInput` shows its box first. `InfoBox`es still come before every validator.
- **Wrapping.** A long text wraps at the box's text width and the box grows with it: a two-line `InfoBox` at the full
  428 px width is 30 or 31 px, depending on where its block starts ([L11](#l11)); two validation lines are 36 px; an
  `InfoBox` of eleven lines in a 104.75 px column is 139 px.
- **A `Header`, a `Range` and an `InfoBox` on one field** form a 74 px block: the `Header`'s 28, the box's 26 and 2,
  then the 18 px row. The dump does not show whether the box sits below the `Header`.
- **Numbers.** A bound prints as its double in 15 significant digits: `MinValue(0.01f)` reads
  `Value must be ≥ 0.00999999977648258, but is 0.`, and `float.Epsilon` reads `1.40129846432482E-45`. A value prints as
  its own type prints it: a float 0.3 under `MinValue(1)` reads `but is 0.3.` Both follow the current culture: under
  ru-RU the decimal separator is a comma ([O14](#later-observations), 2026-12-11).
- **`AssetsOnly`** on a null reference shows nothing.
- **2022.3.** The same texts and order, and the same one-line heights.
- **Quetz.** The same ([K19](#k19)). Box heights are measured from the text ([K20](#k20)).

**Left.**

- Light-skin colours.
- Where the box sits against the `Header` of a field drawn by a Unity attribute drawer: Quetz draws it above (A6).
- Measurements in the Inspector window rather than the probe.
- Messages of more than two lines on the Unity 2022.3 lane.

### Q06

**`ValidateInput` binding and targets.** Answered.

- **Observed.**
  - A one-parameter method is bound whatever its parameter is called (`IsPositiveResources(int resources)`). It runs on
    every validation pass, which means every repaint.
  - With several targets, the condition runs only for the first target in selection order, and the other targets'
    methods are never called. The message depends on the selection order, and the field shows the mixed-value dash
    either way.
- **Observed on 2026-12-10.**
  - `Required` and `MinValue` are also checked on the first target only: a pair whose second target fails shows no
    message, on both Unity versions.
  - Odin binds all four validator signatures: `bool M(T)`, `bool M(T, ref string)`,
    `bool M(T, ref string, ref InfoMessageType)` and `bool M(T, ref string, ref InfoMessageType?)`. A validator that
    passes through any of them shows no box.
- **Method.** Typing on one target; two-target trees in both orders, with each validator call recorded.
- **Quetz.**
  - Bind the first parameter by position, and the four signatures ([K19](#k19)).
  - Validate every target and show the message of the first target that fails, departure
    [D5](#departures-from-odin).
  - Validators run on every Layout and keep no result.
- **Left.** Nothing for Quetz.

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

**List chrome and defaults.** Answered. The defaults are the reference machine's values (decided on 2026-12-11): there is
no survey of other machines.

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
- **Paging.** Paging appears from 16 items as `◄ [1] / 2 ►`, next to a `▼`/`▲` toggle that shows
  every row on one page and back ([O12](#later-observations)). It is hidden while
  the list is collapsed and with 15 or fewer items.
- **`+` on a collapsed list** leaves the list collapsed.

**Method.** The drawer-settings survey (`Tools/Quetz/Golden Master/Dump Odin Drawer Settings`), a live read of the same
public settings, and captures.

**Quetz.** These values are the `ListDefaults`. Foldout animation is not copied (accepted departure A1).

**Observed on 2026-12-11** ([O6](#odin-observations-for-collections)). With Odin's persistent state switched off, every
visible empty list starts open, in both passes of a dump. An empty `TableList` is the exception: it starts closed. Quetz
records them so ([L23](#l23)).

**Observed later** ([O12, O13](#later-observations)).

- A page after the first is laid out as a list that holds only that page's elements.
- Every table header has a toggle that draws the table as a list, and back. The state is not kept
  ([K36](#k36)).

**Left.**

- The light skin.
- Odin's list form of a table with more than 15 elements. `ShowPagingInTables` is false, and Quetz's `TableList` has no
  paging option, so no table pages, in its list form either ([K34](#k34)).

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
- **Observed on 2026-12-11** ([O10, O11](#later-observations)). The header adds elements in two other ways. `Paste Element`
  appends a deep copy of the copied element ([K35](#k35)). `Set Collection Size` opens a 300 × 56 drop-down that closes
  before a script can type into it, so how it fills the new slots and how many undo steps it makes are not observed.
- **Left.**
  - `Set Collection Size` under Odin: Return, Escape and the undo steps.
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
- **Observed on 2026-12-11** ([O1](#odin-observations-for-collections)). A void `CustomAddFunction`, which adds the
  element itself, runs once, on the first target only. The other targets get nothing.
- **Method.** Two in-memory targets in both orders, with the calls recorded and the identity of every element checked.
- **Quetz.**
  - Copies go through `ManagedReferenceCloner` per target, as planned: a new instance with new reference ids, and
    references shared inside the copied element stay shared inside the copy only ([K29](#k29)).
  - With `AddCopiesLastElement` on a `[SerializeReference]` list, `+` copies each target's last element without a type
    picker when every target has one. Otherwise it opens the picker for all targets.
  - A returning add function runs once on each target's own instance, departure [D9](#departures-from-odin). A void
    one runs once on each target as well, where Odin runs it on the first target only, departure
    [D28](#departures-from-odin) ([K28](#k28)).
- **Left.**
  - In Odin, a last element that shares a sub-reference with another element.
  - In Odin, `AddCopiesLastElement` with several targets of which one has no element.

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

**Observed on 2026-12-11** ([O4, O7](#odin-observations-for-collections)).

- Unity's own Duplicate and Delete commands, applied to a row of a list with an `IncludeChildren` handler, run no
  handler, on that draw or later ones.
- A shallow handler on a struct-valued member fires once when one of the struct's fields changes.
- Odin starts a native drag loop for a row, which waits for a real mouse. A scripted drag hangs the editor, so whether a
  reorder runs handlers stays a person check ([O11](#later-observations)).

**Method.** Typing, row removal, menu items run through `PopulateGenericMenu`, and undo or redo of the copy's own group
and of an unrelated object, with every handler call recorded.

**Quetz.**

- Fire after `ApplyModifiedProperties`, in the same event, accepted departure A5.
- Fire once per committed change.
- Fire on structural changes for shallow and `IncludeChildren` handlers alike, and on child edits only for
  `IncludeChildren`, counting edits inside an element's inline editor as child edits.
- A shallow handler on a struct-valued member fires when one of the struct's fields changes, as Odin's does.
- `InvokeOnUndoRedo` fires only when the handler's own value changed, accepted departure A3.
- Unity's Duplicate or Delete on a row is a size change from outside, which runs the list's handlers on the next Layout
  ([K26](#k26)). Odin runs none; catalogs that keep their sub-assets through such a handler need it.
- List and table rows take `Duplicate`, `Delete`, `SoftDelete`, `Copy` and `Paste` before their own controls, so these
  commands do nothing on a row, as in Odin. A text field being edited keeps Copy, Paste and Delete. The list header's own
  fields, the search field and the page number, take them the same way.
- `Paste Element` is an add, so it runs the handlers of an add ([K35](#k35)).

**Left.**

- Context-menu Revert on a prefab instance.
- Drag-reorder of rows.
- The real right-click menu.
- In Odin, a shallow handler on a list edited through its elements' inline editors. Quetz runs the list's
  `IncludeChildren` handlers only.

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
- **Observed on 2026-12-10.** The fixtures' gallery shows `Null` for a null object as well, on an object dropdown and
  on a `Sprite`, not `null`. Odin records no child records and the member's label for every `ValueDropdown` row.
- **Method.** Popups opened, captured and closed inside one call, with item counts from 1 to 40.
- **Quetz.** The same, with `Null` for any null value ([K23](#k23)).
  - The closed field reads the matching item's text, `Null` for a null value (with the script icon on a `Type`
    member; a destroyed object reads the same), the value's own text when the list does not hold it, and `—` when the
    targets differ.
  - The getter runs when the popup opens, and on Layout only when the value, the mixed state or the tree changed.
  - A pick is written only when it fits the member ([K23](#k23)).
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
- **Observed on 2026-12-10.** On a Unity-object member Odin records the label as `""` and hidden, although it draws
  it. An interface-typed member keeps its recorded label.
- **Method.** Popups opened, captured and closed inside one call; the selection tree read through Odin's public API.
- **Quetz.** The same, with `⋮` as a separate button before Unity's object field (A2; Odin's pencil button is not
  carried over).
  - The recorder writes the label hidden as Odin does, while the label is drawn.
  - Candidates are searched on the first click and kept until the project changes. Sub-assets are the ones the
    project window shows, in its order ([K23](#k23)).
  - An interface-typed member keeps the one-line text of [K17](#k17); its type selector comes with the managed-reference
    drawers.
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
- **Observed on 2026-12-10.** An explicit height sets the row: `Height = 100` gives 100 px, `PreviewField(64, ...)` 64.
  The row height does not depend on the alignment or the value, and the member records no child records.
- **Method.** Rects, a pixel scan of the empty square, and captures with assets assigned to a copy.
- **Quetz.** The same height. The square is Unity's object field drawn square, so its thumbnail, picker, drag and drop
  and ping are Unity's (A2, [K22](#k22)).
- **Left.**
  - Hover, click and drag on the square.
  - Where the parameterless form and `Right` put the square in Odin. Quetz puts it at the value column's start for the
    parameterless form and `Left`, at its end for `Right`.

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

**Observed on 2026-12-10.** Rows wrap by the widest name: every observed row count, from one row of three names to
four rows of eight, fits `max(1, floor(W / widest))` buttons per row ([L18](#l18)).

**Quetz.** The same, except that mixed toggles show Unity's mixed state, departure [D10](#departures-from-odin).

- **Several targets holding different values.** A click on a `[Flags]` button clears its bits on every target only when
  every target holds all of them, and sets them on every target otherwise. Each target keeps its other bits, unnamed ones
  included, and the click is one undo step. With D10 nothing is drawn pressed, so a button every target holds is cleared
  from an unpressed look, as the one-target rule does. The flags popup checks an item only when every target holds its
  bits, and a pick does what its check mark showed. `None` and plain enum values are written to every target.
- **Enum values are read and written whole,** as 64-bit values, so a `uint`-backed value from 2^31 up (a `[Flags]`
  bit 31) survives the popup, the flags menu and the toggle buttons. Unity serializes no `long`- or `ulong`-backed enum
  ([Spikes.md, I11](Spikes.md#editor-facts-the-attribute-drawers-rest-on)).

**Left.** The open enum popups, because they may be native menus.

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

**Left.** A comparison with Unity's own `[Delayed]` on focus loss, on the Unity `[Delayed]` member the fixtures now hold.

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
- **Observed on 2026-12-11.** The real case, on 6000.3, in a production project's golden master: a Cinemachine 3
  `NoiseSettings` field, a Unity object type whose drawer is UI Toolkit only, inside a managed reference. Odin reserves a
  19 px host row, recorded at 40/389. Quetz draws an object field at 43/383. The field's record and its two ancestors'
  heights are allowed under A4.
- **Quetz.**
  - A Unity object field whose type has only a UI Toolkit drawer is drawn as an object field, accepted departure A4.
  - Any other type is drawn by Quetz's own drawers, departure [D6](#departures-from-odin).
  - In no host may one property break the layout of the rest.
- **Left.**
  - A non-object type with such a drawer nested inside a composite or a list.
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
- **Observed on 2026-12-10** ([L12](#l12)).
  - `HorizontalLine = false` makes the title row 18 px instead of 21: a `Title` and its field are 46 px.
    `Bold = false` and an alignment change no rect.
  - In a `HorizontalGroup` column a `Title` member starts 2 px lower than outside one: 51 px at the group's y, the
    group 53.
  - A `TitleGroup` draws its title above the group's block, like a `Title` on the group, with the members at +31.
- **Method.** Pixel measurements in the probe, repeated in the Inspector window at 800 px.
- **Quetz.** The same.
- **Left.** The look of the subtitle, the line and the alignments (a person check).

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
- **Observed on 2026-12-10.** A hidden member's `Title` is not drawn either.
- **Method.** Rects and captures in both condition states, on one target and two in both orders.
- **Quetz.** Decorators share the member's visibility everywhere, and a column whose members are all hidden is dropped.
- **Left.**
  - List elements, inline hosts and other group kinds.
  - `ShowIf`.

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
- Wrong types are refused. So are scene objects where the element's own object field refuses them: on a list of an asset,
  and on a list or element type with `AssetsOnly`.
- A drop on the header of a non-empty list always appends at the end with the Copy cursor, whether the list is collapsed
  or expanded. This is departure [D3](#departures-from-odin).
- A row dragged from another list moves there, or is copied with Control ([K38](#k38)). What differs from Odin is departure
  [D19](#departures-from-odin).
- A list whose structure belongs to the project refuses every drop, departure [D23](#departures-from-odin)
  ([K28](#k28)).

**Left.** For a real mouse:

- A drop on the header of a non-empty list, and on the title of a collapsed one.
- A row dragged between lists in Odin was answered by script ([O19](#later-observations)), but not for Control, for two
  windows, and for what follows Escape or a release outside every list.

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

**Observed on 2026-12-11** ([O3, O8](#odin-observations-for-collections)).

- Odin's own menu on a row of any kind has none of Unity's array-element items: nothing on value and composite rows,
  `Open in new inspector` on object rows, `Change Type` and `Customize Type` on managed-reference rows, the vector
  presets on vector rows.
- On a list with a void `CustomAddFunction`, the header offers
  `Set Collection Size - disabled by 'void <name>'` (disabled), a separator and an enabled `Clear Collection`.
- `Paste Element` sits between `Set Collection Size` and the separator, on a project-owned list too
  ([O10](#later-observations)). None of Odin's own menus offers `Copy`.

**Method.** `probe.MenuItems` on every list, row, composite and reference of the fixture, on one target and two.

**Quetz.**

- List headers offer `Set Collection Size`, which opens a small window with a size field, a separator and
  `Clear Collection`, under the same conditions as Odin. On a list whose structure belongs to the project
  `Set Collection Size` is disabled with Odin's text ([K28](#k28)). `Paste Element` follows `Set Collection Size` while
  Quetz's clipboard holds an element that fits ([K35](#k35)).
- Managed references, list elements included, offer `Change Type`. It opens the type picker under the type cell, or
  under the header row when the header shows no type cell. A `[SerializeReference]` list header does not offer it,
  departure [D20](#departures-from-odin).
- Rows and composites get only Unity's own property menu, through `BeginProperty`, and a row whose Unity menu has no
  `Copy` gets one from Quetz ([K35](#k35)). On the rows of a list whose structure
  belongs to the project, Unity's `Duplicate Array Element` and `Delete Array Element` are removed, departure
  [D23](#departures-from-odin).
- With the GUI disabled (`ReadOnly`, a false `EnableIf`) Unity calls no menu hook
  ([Spikes.md, SP1](Spikes.md#editor-facts-the-collections-rest-on)). Quetz then takes the right-click on a list or
  managed-reference header itself: it builds Unity's items with Unity's own builder, which disables Copy and Paste, and
  adds its own items, all disabled. The header is not drawn enabled for its menu, because that would enable Unity's Paste
  on a read-only list. If Unity's builder is not found, the package says so once and Unity's own menu stays. Odin's
  header under `DisableIf` keeps its items enabled; Quetz's are disabled there too.
- `Customize Type`, `Resolve type conflict` and `Open in new inspector` are not carried over, departure
  [D7](#departures-from-odin).

**Left.** The real right-click menu on a list header, a row, a composite and an object field: whether Odin or Unity adds
Copy, Paste, Revert or Duplicate, whether a right-click on a row reaches the row or the list, and whether a real
right-click on a row under Odin adds Unity's array-element items. In Quetz, the real right-click on a disabled header.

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
    are never called. `Required` and `MinValue` check the first target only as well ([Q06](#q06)).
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
  - **Under `DisableIf(true)`, `DisableInPlayMode` and `DisableInEditorMode`** the managed reference is locked in the same
    way, and the composite and the list stay clickable, on their arrows only ([O20](#later-observations)).
- **Method.** Clicks on each foldout, with the expanded state read before and after.
- **Quetz.** Foldouts stay clickable under every disabled state, departure [D4](#departures-from-odin).
- **Left.** Nothing. Every attribute that disables a managed reference locks its foldout; `ReadOnly` does not.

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

## Odin observations for collections

Observed on 2026-12-11 on Unity 6000.3.20f1 with Odin 3.3.1.13, in a fixture project, through Odin's public API
(`PropertyTree`, `InspectorProperty`, `IPropertyValueEntry`) and synthetic events in a 450 px window. Each operation ran on
a copy of a fixture asset made with `AssetDatabase.CopyAsset` and deleted afterwards. The catalogs are the fixtures' four
kinds: `QuetzWatchedCatalog`, whose `OnValueChanged(IncludeChildren)` handler clones a dropped entry into a sub-asset and
destroys a removed one, both without Undo; `QuetzValidatedCatalog`, which does the same in `OnValidate`;
`QuetzCustomCatalog`, whose void `CustomAddFunction` and `CustomRemoveElementFunction` create and destroy sub-assets; and
`QuetzSearchableCatalog`.

**A correction.** The first run drew Odin's tree with `Draw(false)`, which turns off Odin's undo registration, and so
reported no undo step for O2, O3 and O5. That was an artefact of the probe: Odin's Inspector draws with undo. O2, O3 and
O5 were observed again with `Draw(true)` the same day, and the tables below give that run's outcome. The earlier "Odin
records no undo" is withdrawn.

| Id | Question | Odin | Decides |
|---|---|---|---|
| O1 | A void `CustomAddFunction` on two targets | One call, on the first target only. The second target is unchanged | [Q14](#q14), [K28](#k28) |
| O2 | Undo after a void custom add and after a custom remove | The add records no undo step: Ctrl+Z leaves the new entry. The remove records one: Ctrl+Z puts the array back with the entry the function destroyed as a Missing reference, which a save writes as `{fileID: 0}` | [D22](#departures-from-odin), [K28](#k28) |
| O3 | A drop on a list with a void `CustomAddFunction`, and `Clear Collection` there | The drop is written into the array without the add function, so another file's entry lands in the catalog. `Clear Collection` stays enabled, calls no remove function and orphans every sub-asset. Each records one undo step, whose Ctrl+Z restores the array | [D23](#departures-from-odin), [K28](#k28) |
| O4 | Unity's `DuplicateCommand` and `DeleteCommand` on a row while Odin draws a list with `OnValueChanged(IncludeChildren)` | No handler runs, on that draw or the six after it. Duplicate lists one sub-asset twice, Delete orphans one. Unity's own undo restores the array | [K26](#k26), [Q15](#q15) |
| O5 | Undo after `×`, a drag-in, Unity's Duplicate and `Clear Collection` on the watched and validated catalogs | One undo step each, Unity's own for Duplicate. The watched handler runs twice per `×`, drag-in or Clear, and not for Duplicate. Outcomes in the table below | [K27](#k27) |
| O6 | An empty list's `expanded` with Odin's persistent state switched off | Open in both passes. An empty `TableList`, a D17 reference box and a pair whose lists are null in one target are closed | [Q12](#q12), [L23](#l23) |
| O7 | A shallow `OnValueChanged` on a struct member when one of its fields changes | It fires once | [Q15](#q15) |
| O8 | Unity's array-element items on a row under Odin | Odin's own row menu has none: nothing on value and composite rows, `Open in new inspector` on object rows, `Change Type` and `Customize Type` on managed-reference rows, the vector presets on vector rows. A real right-click is a person check | [Q33](#q33), [D23](#departures-from-odin) |

What Odin's undo does after each operation, with the catalog's array and sub-assets read in memory and in the file after
`SaveAssets`:

| Catalog, operation | After the operation | After Ctrl+Z | The file after Ctrl+Z and a save | After redo |
|---|---|---|---|---|
| Custom, void custom add | one entry and one sub-asset more | unchanged | the new entry kept | unchanged |
| Custom, `×` (the remove function) | the entry removed, its sub-asset destroyed | the entry back as a Missing reference | `{fileID: 0}` in its slot | removed again |
| Custom, a drop of another file's entry | a foreign entry in the array | the array as before | as before | the foreign entry again |
| Custom, `Clear Collection` | no entries, every sub-asset orphaned | the array as before | as before | cleared again, orphans again |
| Watched, `×` | the entry removed and destroyed by the handler | the entry back as a Missing reference | `{fileID: 0}` in its slot | removed again |
| Watched, a drag-in | the handler's clone added | the array as before, the clone left loose | the loose clone kept in the file | the clone listed again |
| Watched, Unity's Duplicate | one sub-asset listed twice | the array as before | as before | listed twice again |
| Watched, `Clear Collection` | no entries, all destroyed by the handler | every entry back as a Missing reference | `{fileID: 0}` in every slot | cleared again |
| Validated, `×` | the entry removed, `OnValidate` destroyed it | `OnValidate` refills the slot with a new blank entry; the removed data is gone | the blank entry | removed again |
| Validated, a drag-in or Unity's Duplicate | a clone added | the array as before, `OnValidate` destroyed the loose clone | as before | the added slot again, refilled with a blank entry |
| Validated, `Clear Collection` | no entries | every slot refilled with a blank entry | the blank entries | cleared again |

Not observed: what Odin's `Set Collection Size` window does with Return and Escape, a move ([O11](#later-observations)),
Unity's Delete under Odin with undo recorded by Odin, and the real right-click menu.

### Later observations

Observed on 2026-12-11 on Unity 6000.3.20f1 (O9 to O16) and on 2026-12-12 on Unity 2022.3.62f2 with Odin Validator
installed (O17, O18, and O9 and O16 again), with Odin 3.3.1.13, the same public API and synthetic events, `Draw(true)`
throughout. Trees ran on in-memory copies, catalogs on copied assets that were deleted afterwards. O19 was observed on
2026-12-13 on 6000.3, with Unity's own `DragAndDrop.StartDrag` replaced in memory for the run, so that no native drag
started: the events a real drag sends were sent by script. O20 was observed on 2026-12-24 on both versions, in one editor
session that entered and left play mode without a domain reload, in a window of the test's own; Unity's Inspector window
was read too, under Odin on 6000.3 only.

| Id | Question | Odin | Decides |
|---|---|---|---|
| O9 | How are `BoundsInt`, `Bounds`, `RectInt` and `Hash128` drawn? | All four are foldout composites, 18 px closed. Open: `BoundsInt` is 58 px, a `Position` and a `Size` row of three ints; `Bounds` is 58 px, a `Center` and an `Extent` row of three floats; `RectInt` is 98 px, four int rows; `Hash128` is 338 px, sixteen int rows, one per byte. In a variant that overrides one component, only that component carries the prefab mark. The same on 2022.3 | [L30](#l30) |
| O10 | `Copy` and `Paste Element` | `Paste Element` shows on a list header when the clipboard's value fits the element type; text in the system copy buffer counts as a string. It appends a deep copy, a managed reference under a new id, to the first target only, in one undo step. A project's void add function is not called, even where `Set Collection Size` is disabled for it | [K35](#k35), [D23](#departures-from-odin) |
| O11 | `Set Collection Size`, and a row drag with its undo | Not answered by script. The dialogue is a 300 × 56 drop-down that closes before synthetic keys reach it, and a synthetic row drag starts a native drag loop that waits for a real mouse (worked around in O19) | [Q13](#q13), [Q15](#q15), [Q30](#q30) |
| O12 | Pages after the first | The next-page button opens page 2, laid out like page 1 with that page's elements: a 12-element list with pages of 10 is 72 px, its rows at 25 and 50. The toggle beside the page controls shows every row on one page and back; it opens no element | [L20](#l20), [K34](#k34) |
| O13 | The toggle in a table's header | A 22 px cell left of `+`, on every table, empty ones included. A click draws each element as an ordinary list row. It changes no data and records no undo, and a new tree starts as a table again | [K36](#k36) |
| O14 | Message numbers under ru-RU | They follow the current culture: `Value must be ≥ 1, but is 0,3.` and `Value must be ≥ 0,00999999977648258, but is 0.` The number fields themselves still read `0.3` | [K19](#k19) |
| O15 | The GUI state an inlined custom IMGUI editor starts with | In `Boxed` mode: label width 150, field width 50, indent 0, the host's enabled state, white colours, hierarchy mode and wide mode off; the host's `Indent` and `LabelWidth` do not reach it. In `Foldout` mode: the host's label width, indent 1, hierarchy mode on, wide mode off. After the editor, the host's state is back whatever the editor left behind | [K30](#k30) |
| O16 | Two objects of a type whose project editor lacks `CanEditMultipleObjects` | Unity's own default inspector for several objects. Odin's editor is not chosen. The same on 2022.3 | [K37](#k37) |
| O17 | `[SerializeReference]` on a `bool`, with and without Odin Validator | Without Validator a plain 18 px toggle. With it, 56 px at the root: Validator's warning that value types are not supported by `[SerializeReference]` | [Q02](#q02) |
| O18 | `PreviewField` and an object field whose reference no longer resolves | `PreviewField(Left)` is 50 px, set or null, on both versions. With Validator and a broken reference its error box adds about 100 px: 156 px in one project. The box names the asset, so its height depends on the name | [Q02](#q02), [Q19](#q19) |
| O19 | A row dragged to another list | It moves, between two lists of one object and between two objects in one window, in one undo step. The gap opens before the row under the pointer, whatever half; an open header means row 0, the title of a closed one the end. Each list's handler runs once; with two objects the destination's runs while the source still has the row. A value class goes into a `[SerializeReference]` list and back; a derived object or reference goes into a list of its base. `IsReadOnly`, `DraggableItems = false` and a custom add function do not refuse a row, and the function is not called. A scene object lands in an asset's list and is saved as `{fileID: 0}`. With two objects selected the first one's row goes into both lists, and the second one's is lost. An entry dragged out of a catalog whose handler destroys unlisted sub-assets is destroyed wherever the handler runs before another catalog cloned it | [K38](#k38), [D19](#departures-from-odin) |
| O20 | `HideInPlayMode`, `HideInEditorMode`, `DisableInPlayMode` and `DisableInEditorMode`, and several conditions on one member | A hidden member takes no space, and its title, header and messages go with it; so does a box or a button row with no visible member. A disabled member is greyed with its messages and children, and its managed-reference foldout is locked ([Q35](#q35)). On a list the attribute applies to the list; on a class it applies to every member of that type, and to each element of a list of it, but not to the rows of a `TableList`: their cells stay visible and editable. `[ShowInInspector]` properties and buttons follow the same rules, and the getter of a hidden property still runs, twice a frame. When the mode changes under an open inspector, all follow it but `DisableInEditorMode`: a member with no other enabling attribute stays disabled until the inspector is made again. **Several visibility attributes on one member:** only the last one declared counts, `ShowIf` and `HideIf` included. The same for the enabling ones, except that in play mode a last `DisableInEditorMode` decides nothing and the attribute before it counts. The four attributes behave the same on both Unity versions; the pairs, the table and the getters were read on 6000.3 | [K40](#k40), [D4, D29](#departures-from-odin) |

On a catalog whose handler destroys a removed sub-asset with `Undo.DestroyObjectImmediate`, and registers its clones with
`Undo` before it records the array, one Ctrl+Z under Odin gives back the entries and their sub-assets after `×`, a drag-in
and `Clear Collection`, and the saved file is clean. Without that the results are those of the table above ([K27](#k27)).

## Inspector core

The inspector core draws every activated type with Quetz's own property tree (Phase 2). Its layout was matched against
Odin's golden masters of a production project and of the parity fixtures ([GoldenMaster.md](GoldenMaster.md#quetz-side)),
at 450 px in the dump host, on Unity 6000.3.20f1 and 2022.3.62f2.

- **L entries** record Odin's layout as those dumps show it. Quetz reproduces each to the recorded 0.01 px.
- **K entries** record what Quetz decided where Odin gave no answer, or where Quetz has to choose for itself.

The attribute drawers (Phase 3) added expressions, messages and validation, clamping, the attribute drawers and the
remaining groups. They were matched the same way, against fresh Odin dumps of collection-free parity fixtures on both
Unity versions and against the production golden masters: L11–L19 and K18–K25, with K3, K4, K5, K10 and K17 amended.

The collections (Phase 4) added lists, tables, managed references and inline editors, with the list operations and the
element rules. They were matched against fresh Odin dumps of collection fixtures on both Unity versions, against the
production golden masters, and against Odin's own list operations
([Odin observations for collections](#odin-observations-for-collections)): L20–L29 and K26–K34, with L1, L5, L12, K9,
K19 and K24 amended.

The parity and performance round (Phase 6) closed what was visible in the production projects, on both Unity versions:
L30 and K35–K37, with L23, L26, L29, K5, K6, K19, K26–K30 and K34 amended.

| Id | Topic |
|---|---|
| [L1](#l1) | Block margins and the root inset |
| [L2](#l2) | Vertical rhythm |
| [L3](#l3) | `Header` and `Space` rows |
| [L4](#l4) | `[Min]` rows |
| [L5](#l5) | The value column |
| [L6](#l6) | Vectors |
| [L7](#l7) | `Rect` |
| [L8](#l8) | `HorizontalGroup` columns |
| [L9](#l9) | `InlineProperty` |
| [L10](#l10) | Buttons |
| [L11](#l11) | Message boxes |
| [L12](#l12) | `Title` and `TitleGroup` |
| [L13](#l13) | `BoxGroup` |
| [L14](#l14) | `ButtonGroup` |
| [L15](#l15) | `VerticalGroup` and nested groups |
| [L16](#l16) | `SuffixLabel` |
| [L17](#l17) | `MultiLineProperty` and `[TextArea]` |
| [L18](#l18) | `EnumToggleButtons` |
| [L19](#l19) | Other attribute rows |
| [L20](#l20) | The list block |
| [L21](#l21) | Row x and width |
| [L22](#l22) | Element forms and labels |
| [L23](#l23) | Record fields of collections |
| [L24](#l24) | Managed references |
| [L25](#l25) | Inline editors |
| [L26](#l26) | `TableList` |
| [L27](#l27) | Collection margins |
| [L28](#l28) | Groups and collections |
| [L29](#l29) | Collections on Unity 2022.3 |
| [L30](#l30) | `BoundsInt`, `Bounds`, `RectInt` and `Hash128` |
| [K1](#k1) | Activation |
| [K2](#k2) | Members the dumps do not settle |
| [K3](#k3) | Conditions, labels and resolver errors |
| [K4](#k4) | Groups other than `HorizontalGroup` |
| [K5](#k5) | Fields Unity draws |
| [K6](#k6) | Delayed fields |
| [K7](#k7) | `LayerMask` |
| [K8](#k8) | Setters, buttons and handlers |
| [K9](#k9) | When `OnValueChanged` runs |
| [K10](#k10) | Writes through a value entry |
| [K11](#k11) | Failures in project code |
| [K12](#k12) | `ExitGUIException` |
| [K13](#k13) | Project drawers |
| [K14](#k14) | Structure changes |
| [K15](#k15) | Mixed values |
| [K16](#k16) | Read-only foldouts |
| [K17](#k17) | `[ShowInInspector]` values |
| [K18](#k18) | Expressions |
| [K19](#k19) | Messages and validation |
| [K20](#k20) | Message boxes |
| [K21](#k21) | Clamping |
| [K22](#k22) | Attribute drawers |
| [K23](#k23) | Pickers and popups |
| [K24](#k24) | Decorators and wrappers |
| [K25](#k25) | The editor theme |
| [K26](#k26) | Size changes from outside |
| [K27](#k27) | List operations |
| [K28](#k28) | Lists whose structure belongs to the project |
| [K29](#k29) | Managed references |
| [K30](#k30) | Inline editors |
| [K31](#k31) | `Searchable` |
| [K32](#k32) | Several targets in collections |
| [K33](#k33) | Element attributes |
| [K34](#k34) | Expansion and list state |
| [K35](#k35) | Copy and Paste Element |
| [K36](#k36) | A table drawn as a list |
| [K37](#k37) | Several objects of a type with a single-object editor |
| [K38](#k38) | Rows dragged between lists |
| [K39](#k39) | Long strings and lists over several targets |
| [K40](#k40) | Attributes that follow the editor's mode |

### L1

**Block margins and the root inset.**

- **Margins.** Every drawn block has a left and a right margin.
  - 3 and 3: plain rows, Unity-drawn rows, vector rows, collapsed composites, `InlineProperty` hosts, and lists at
    indent 0. Other collections follow [L27](#l27).
  - 0 and 0: a `[Min]` row, a button, the 8 px reservation of a `Header` ([L3](#l3)) and the row of any other
    decorator.
  - An open composite takes the smaller margin of its children on each side; its own header row counts as 3 and 3.
  - A `HorizontalGroup` passes on its first column's left margin, or 0 when an indent precedes the columns, and its last
    column's right margin. Other group kinds take the smallest margins of their children.
- **Placement.** In a list whose smallest margins are mL, a block with margins m sits at
  `x = list x + m.left − mL.left` and is `list width + mL.left + mL.right − m.left − m.right` wide. A plain row is
  therefore at 21/422 in a list that holds a zero-margin block, and at 18/428 otherwise.
- **The root list.** On 6000.3 a ScriptableObject's root list is not inset: every root block is at 18/428. A
  MonoBehaviour's root list follows the rule. On 2022.3 both follow it.
- **Indentation** does not move rects. A child block has its parent's x and width, and depth shows only in the label,
  15 px per level.
- **Evidence.** All 10,639 rows of the production project; the fixtures' MonoBehaviour whose first member has a
  `Header` (21/422) and its two-column `HorizontalGroup` (21/422, columns 209.5 wide).

### L2

**Vertical rhythm.**

- The first drawn root block is at y 24: the 4 px top, the Script row of 18 and a 2 px gap.
- Blocks follow each other 2 px apart. The gap is 0 between two zero-margin blocks (button after button, group after
  group, button and group), between two `[Min]` rows, and between a `[Min]` row and a `Header` block.
- A hidden member takes no space and no gap.
- An open foldout's first child is 20 px below the start of its field: the 18 px header and 2. An open composite is its
  decorators, plus 18 + 2, plus its children with 2 px between them, with nothing below the last child.
- **Evidence.** All 11,969 y values of the production project.

### L3

**`Header` and `Space` rows.**

- **`Header`.** It is drawn in the list just above the member's block, and the recorded block includes it:
  - an 8 px zero-margin reservation, left out on the first root block drawn;
  - an 18 px label row with the field's side margins;
  - the 2 px top margin of the field.

  A `Header` therefore adds 28 px, or 20 on the first root block, and n of them add 28 or 20, plus 28 for each further
  one. A nested first child keeps 28. The text is bold 12 pt, its cap top 12 px below the block top ([Q27](#q27)).
- **`Space(n)`.** A plain layout space of n px with no gap before it. The next row's 2 px follow, so a `Space` block is
  n + 2 + the field.
- **Evidence.** 372 `Header` blocks of 28 px and 56 of 20 in the production project, all on ScriptableObject roots; the
  fixtures' MonoBehaviour first member (h 38, inset like a plain row) and `[Space(10)]` (h 30, no gap before it).

### L4

**`[Min]` rows.**

- A field with Unity's `[Min]` is a 20 px block with zero margins. Its field sits in the 18 px band 1 px below the block
  top. It is 0 px from a neighbouring `[Min]` row and 2 px from a plain row.
- **Quetz.** Draws Unity's own field in that band ([K5](#k5)). Odin's second `Header` on `[Header]` + `[Min]` is not
  copied, departure [D13](#departures-from-odin).
- **Evidence.** The fixtures' two `[Min]` members (h 20 each, 0 px apart), and over 3,000 such rows in three other
  production projects.

### L5

**The value column.**

- Values start at `row x + labelWidth + 2`, rounded half to even. The value column's width is
  `round(row width − labelWidth − 2)`: the difference is rounded, not the label width (`QuetzLayout.ValueWidth`).
- At 450 px the label width is 163 on 6000.3, so values start 165 px right of the row. On 2022.3 it is 162.5, so a row at
  18 starts its values at 182 and a row inset to 21 at 186.
- With a whole label width the two ways of rounding agree. With 2022.3's half-pixel label widths, at the root and in list
  rows, they do not: `InlineProperty` content, an `InlineProperty` reference's content and vector rows in such a row are
  238 px wide where `width − round(labelWidth + 2)` gives 237 (observed 2026-12-11).
- **Evidence.** Every vector component and every `InlineProperty` content rect. On 2022.3 the fixtures showed 64 x
  differences under a single offset for all rows, and none under this rule.

### L6

**Vectors.**

- `Vector2`, `Vector3`, `Vector4`, `Vector2Int` and `Vector3Int` are one row: the label, then n equal fields with 3 px
  gaps over the value column ([L5](#l5)).
  - Each field is `(W − 3 (n − 1)) / n` wide for a value column W; field i starts at `x0 + i (width + 3)`.
  - Positions and widths are rounded half to even: a `Vector4` at 18/428 has fields at 183, 250, 316 and 382, each 64
    wide.
- Each component is recorded as a child of the row, labelled `X`, `Y`, `Z` and a lower-case `w`.
- A `Quaternion` is one row of three components, its Euler angles ([Q24](#q24)), and has no recorded children.
- **Evidence.** All 1,288 components of the production project.

### L7

**`Rect`.** A foldout like a composite's. Open, it holds a `Position` and a `Size` row, each a vector row over two of
the `Rect`'s own fields; open, the block is 58 px. Their paths are `<rect>.position` and `<rect>.size`.

### L8

**`HorizontalGroup` columns.**

- **The block** is 2 px, the tallest column, and 2 px: 22 for single-line columns. Rows and blocks inside a column take
  the column's x and width exactly.
- **The region** is the block shifted right by 15 px per indent level, or the `InlineProperty` content region.
- **Widths** come from the `HorizontalGroup` attribute of each column's first member:
  - 0 or less is automatic;
  - up to 1 is that share of the region, with no gap taken off;
  - above 1 is pixels.

  Automatic columns share what fixed columns and the 3 px gaps leave. Widths are not rounded, and fixed shares can
  overflow by the gaps: 0.5 and 0.5 of 428 give 214 at 18 and 214 at 235.
- **Hidden columns.** A column whose members are all hidden is dropped and the others share its width ([Q29](#q29)).
- **Labels.** Each column's label width is `max(0.45 × column width − 40, 60)` ([Q16](#q16)).
- `MarginLeft` and `MarginRight` are ignored, departure [D14](#departures-from-odin).
- **Evidence.** An automatic column beside a 0.3 one: 296.6 and 128.4; 0.65 and 0.35 of a 263 px content region: 170.95
  at 183 and 92.05 at 356.95.

### L9

**`InlineProperty`.**

- No foldout: the children are always drawn, with the indent level reset to 0.
- With a label, the label sits in the label column of the first line and the content takes the value column
  ([L5](#l5)). The content's own list keeps the inset rule of [L1](#l1). With `HideLabel` the content is the host's own
  list.
- The host has the content's height and takes its top and bottom margins from the content. Its side margins are 3 and 3.
- The content's labels restart the root label width from the content's left edge, or use `LabelWidth` when it is set
  ([Q27](#q27)).
- A `HorizontalGroup` of several columns in labelled content keeps to the value column, where Odin lays it out wider,
  departure [D16](#departures-from-odin).
- **Evidence.** Two rows inside a labelled host: 38 px, the rows at 183/263. A `HorizontalGroup` inside one: 22 px,
  the group at 183/263.

### L10

**Buttons.** One zero-margin row across the whole width: 18 px for `Small`, the default, 31 for `Large`, or
`ButtonHeight`. Consecutive buttons have no gap between them, so small ones follow each other every 18 px ([L2](#l2)).

### L11

**Message boxes.**

- **Place.** A member's messages are part of its block, between its decorator rows and its field: each box, then 2 px,
  then the next box or the field. Each box is a row with field margins (3, 3, 2, 2), or (0, 0, 2, 2) in a
  `HorizontalGroup` column, as wide as the block.
  - Under a `Header`: 8 + 18 + 2 + box + 2 + field. Under a `Title`: 31 + box + 2 + field. Under `Space(n)`:
    n + 2 + box + 2 + field. Above a `[Min]` row: box + 2 + 20.
- **Heights.** An `InfoBox` is its text's height plus its padding, at least 26 px for Info and Error and 24 for Warning;
  `None` has no minimum, so one line is 18. A validation box is at least 32 px, and 36 with two lines. The text wraps at
  the box's width less its insets ([K20](#k20)); in a `HorizontalGroup` column Odin lays the box out at the column's
  previous width, floored.
- **Margins.** Visible messages cap each side margin of the block at 3, so a message row never makes a zero-margin
  block: in an inset list it sits at 21/422 like a plain row. A member with messages has a 2 px top margin; in a
  `HorizontalGroup` column it starts 2 px down, while a column of buttons only starts at 0.
- **Fractional records.** A line of message text is 12.11 px on 6000.3, so a box's height can carry a fraction.
  GUILayout places each child of a vertical group at the rounded exact y with the rounded exact height, while the exact
  heights add up ([Spikes.md, I6](Spikes.md#editor-facts-the-attribute-drawers-rest-on)). Odin's golden master records a
  block from the rounded exact start of its first row to the rounded exact end of its last, so a block after such a box
  can record a pixel more than GUILayout's rect: a 50.21 px block that starts .32 px past a whole pixel records 51, the
  same block as the first root block records 50. Quetz records the same way. In a `HorizontalGroup` row the tallest
  column's fraction is taken as the largest column fraction, and a group drawn inside a member's block does not restart
  the fraction at its own rounded origin; no gated sample tells either apart ([Fixture gaps](#fixture-gaps)).
- **Evidence.** The fixtures' messages on both versions: one-line boxes of 26, 24, 26 and 18 px, a two-line `InfoBox`
  of 31 (6000.3) and 30 (2022.3), two validation lines of 36, a box under a `Header` (80), a `Title` (83) and a
  `Space` (78), and three boxes over a field (114 = 26 + 2 + 32 + 2 + 32 + 2 + 18). Nine message entries of a production
  project (52, and 80 under a `Header`), a two-line Warning in a 420 px box (30), a box above a `[Min]` row (52) and an
  `InfoBox` of eleven lines in a 104.75 px column (139).

### L12

**`Title` and `TitleGroup`.**

- **`Title`.** An 8 px zero-margin reservation, left out on the first root block, then the title row: 21 px, or 18 with
  `HorizontalLine = false`, plus 18 for a subtitle, with margins (0, 3, 0, 2). A `Title` therefore adds 31 above its
  field: 49 with an 18 px field, 46 without the line, 67 with a subtitle, and 41 as the first root block. A `Header` on
  the same member stays above and adds its 28 (77). `Bold = false` and the alignment change no rect.
- On 2022.3 the first root block's title row sits at 18/425: the (0, 3) row against the inset list.
- **In a `HorizontalGroup` column** the row's margins are (0, 0, 2, 2): 8 + 2 + 21 + 2 + field, so the member is 51 px
  at the group's y and the group 53.
- A hidden member's `Title` is not drawn ([Q29](#q29)). On a list it is drawn above the list block: above a collapsed
  list it adds 31 to the list's 22 ([L20](#l20)).
- **`TitleGroup`.** The same title row with the group's name, drawn above the group's block like a `Title` on the group.
  The members follow at +31 with no bottom padding: at 18/428 under a 6000.3 ScriptableObject root, at 21/422 in a
  MonoBehaviour's inset list and on 2022.3. The group's record covers the title row and its members.
- **Paint.** A bold or plain title at the row's left, a grey 10 pt subtitle, and a 1 px line 4 px above the row's
  bottom (a person check).
- **Evidence.** Every `Title` constructor argument and `TitleGroup` of the fixtures on both versions, a titled
  column, the component fixture's inset root, 72 production rows per version, and a production `TitleGroup` of 192 px
  (31 + 161).

### L13

**`BoxGroup`.**

- A labelled box has margins (0, 0, 0, 2) and padding (4, 4, 24, 3): it is 24 + its content + 3 high, and its members
  sit at x + 4 with the width less 8 (22/420 at a 6000.3 root), whatever their own margins, a button included.
  `CenterLabel` changes no rect. With `ShowLabel = false` the padding is (4, 4, 3, 3): one 18 px row gives 24.
- Inside, GUILayout's margins apply: no gap after a `HorizontalGroup`, 2 px after a list and before a zero-top-margin
  block.
- A box gives its list margins (0, 0) and a 0 top margin.
- **Paint.** Unity's help box, with a 22 px header band holding the group's name (a person check).
- **Evidence.** The fixtures' labelled, unlabelled and centred boxes (45 px with one member at 22/420, +24; 24) on both
  versions, a box over `[ShowInInspector]` members with a message, three-deep nested groups, and production boxes of up
  to five members.

### L14

**`ButtonGroup`.**

- One zero-margin row as high as its tallest button: 18 px, or 31 with a `Large` one. The cells are contiguous: cell i
  is `c_i + (W − Σc) / n` wide, where `c_i` is its label's width in the button style, so the cells share the row's
  slack equally. Positions and widths are rounded half to even.
- On 6000.3 label widths are fractional, so "Focus Previous" and "Focus Next" give 225 | 203. On 2022.3 they are whole
  pixels, and the half-pixel split rounds to 226 | 202
  ([Spikes.md, I7](Spikes.md#editor-facts-the-attribute-drawers-rest-on)). Two labels of equal width give 214 | 214.
- Each button's record is its cell. A group gives its list margins (0, 0) and a 0 top margin.
- **Evidence.** The fixtures' named and default groups on both versions, and 156 groups of a production project.

### L15

**`VerticalGroup` and nested groups.**

- **As a `HorizontalGroup` column** a `VerticalGroup` is the column ([L8](#l8)): its members stack from the group's y
  with 2 px between them. A column whose members are all hidden is dropped, and still counts in `siblingIndex`.
- **Nested paths.** A group `A/B` is a group node at its owner's depth + 1, labelled with the nicified last segment. A
  member carries the innermost group's kind and id, and every group attribute it declares.
- **The three-column row.** A `HorizontalGroup` of three `VerticalGroup` columns, each a `Header` over a `HideLabel`
  field, at a ScriptableObject root: the row at 18/428 and 48 px high (each column 28 + 18), the columns 140.67 wide
  at 18, 161.67 and 305.33, and the next field 50 px down. Inside a composite foldout the region starts 15 px right
  ([L8](#l8)). As a labelled `InlineProperty` host, departure [D16](#departures-from-odin).
- **Evidence.** 24 group records and 16 nested `HorizontalGroup` and `VerticalGroup` pairs of the fixtures per version;
  the three-column row at the root, in a composite and inline without a label, in A, B, the pair and the type default.

### L16

**`SuffixLabel`.**

- **Overlay.** No rect changes: the suffix is painted grey, right-aligned inside the field's value rect, below any
  `Header` ([Q05](#q05)).
- **Beside the field.** The row's margins are (3, 4), so in an inset list the row is 1 px narrower than a plain row
  (21/421); under a 6000.3 ScriptableObject root, which is not inset, it stays at 18/428. On a Unity `[Min]` row the
  margins are (0, 4): 18/427 beside plain rows at 21/425. The field gives up the suffix's width plus 2, and the suffix is
  painted right-aligned in that strip.
- A block with a suffix beside its field has a right margin of 4; visible messages cap it at 3.
- **Evidence.** Several hundred production rows of both kinds, 30 of them on `[Min]` rows in a MonoBehaviour, and the
  fixtures on both versions.

### L17

**`MultiLineProperty` and `[TextArea]`.**

- **`MultiLineProperty(n)`** is `18 n` px whatever its text: 72 for 4, 54 for the default 3, 36 for 2 (inside a box).
- **Unity's `[TextArea(min, max)]`** on a string, drawn by Odin's own drawer, is `19 + 13 × clamp(L, min, max)` px,
  where L is the number of visual lines of the text at the value column's width: `[TextArea]` is (3, 3), so 58; an empty
  `TextArea(2, 4)` is 45; a text that wraps to three lines in `TextArea(1, 4)` is 58.
- Quetz counts L as the text-area style's measured height less 3, divided by a line of 14.53 px on 6000.3 and 15 on
  2022.3, rounded, at the previous Repaint's value-column width with no inset
  ([Spikes.md, I7](Spikes.md#editor-facts-the-attribute-drawers-rest-on)). Every observed height matches; no dump fixes
  the inset ([Fixture gaps](#fixture-gaps)).
- **Evidence.** The fixtures on both versions, and production members of 54, 36, 58 and 45 px.

### L18

**`EnumToggleButtons`.**

- One button per named value, composites and `None` included, `InspectorName` honoured, in rows of
  `max(1, floor(W / widest))` buttons. W is the value column (263 at 18/428 on 6000.3, 258 on an inset 2022.3 row), and
  `widest` the width of the widest name in Unity's label style, which is its text plus 2 px of padding. Rows are 18 px
  with 2 px between them: `18 r + 2 (r − 1)`.
- The margin over the text width that fits every observed row count lies in (0.3, 5.05] on 6000.3 and in (−0.4, 3.5] on
  2022.3; the label style's 2 px sits in both.
- No child records, and `expanded` false.
- **Evidence.** Fixture enums on one row and on two, two enums of eight buttons whose widest names bracket the margin,
  a production enum of eight names on four rows (98) and one on a single row.

### L19

**Other attribute rows.**

- **`PreviewField`.** A row of `Height` px, 50 by default, with margins (3, 3), whatever the alignment and value; no
  child records and `expanded` false.
- **`ValueDropdown`.** An 18 px row with its `LabelText`; no child records, also for objects; `expanded` false.
- **`AssetSelector`.** An 18 px row with no child records. On a Unity-object member the label is recorded as `""` and
  hidden while it is drawn ([Q18](#q18)).
- **`MinMaxSlider`.** An 18 px row, 52 with its message; no `x` or `y` child records; `expanded` true in the forced
  pass.
- **`LabelWidth`** changes no recorded rect in any dump: columns ignore it ([Q16](#q16)). It moves the value column of
  vectors and inline content, which no dump shows.
- **Evidence.** The fixtures on both versions and four production projects, from 4 to several hundred rows of each.

### L20

**The list block.**

- **Height** is A + H + B.
  - A: the decorators and messages above the list, as on a field ([L3](#l3), [L11](#l11), [L12](#l12)).
  - H: the 22 px header, in every state: collapsed, open and empty, with paging, a search field, `OnTitleBarGUI`,
    `HideAddButton` or `ShowFoldout = false`. A null list (`nullReference`) and a pair whose list is null in one target
    (`referencePathConflict`) are one 18 px row. Odin's 25 px box for an empty array that another member shares is
    departure [D17](#departures-from-odin).
  - B, only while the list is open and its current page shows rows: the sum of the row slots. A slot is
    `max(h, 19) + 6` for an element of height h: 18 gives 25, 20 gives 26, 22 gives 28.
- **Lengths that differ** between targets ([Q34](#q34)): the shared rows, then a dashed row of 19 px when the page shows
  the last shared row. A page that the shared rows fill without reaching the last one has no dashed row: the first page
  of a pair of 20 and 17 elements is 22 + 15 × 25 = 397. A list with no row shared by every target is open with the
  dashed row alone: 41 px.
- **Rows.** Row i starts at `list y + A + 25 + Σ slot(j < i)`. Only page 1 is recorded: min(n, page size) rows, or all n
  without paging. Later pages follow the same rules.
- **Quetz** draws each row as a GUILayout group with 3 px of padding above and below, so the slot follows from the
  element's own height.
- **Evidence.** Every list and row of the four production golden masters outside D17 and D21, and of the fixtures on
  both versions: 328 list and 223 row records per lane.

### L21

**Row x and width.**

- A row is at `x = list x + i + 15k + Lh` and is `list width − 2i − 15k − Lh − Rr` wide.
  - Lh, the handle cell: 25 with drag handles, 7 without (`ReadOnly`, or `DraggableItems = false`). Under `DisableIf`
    the handles keep their 25, while Odin records `listDraggable` false.
  - Rr, the remove cell: 20 with the `×` button, 4 without.
  - k: the foldout-headed ancestors between the list and the nearest list element or the root: a composite or a
    managed reference with a header, not an `InlineProperty` host. Inside `InlineProperty` content, which resets the
    indent to 0, the levels the content reset still count.
  - i: 3 when the list block carries a `Header` or `Title` in an inset list, otherwise 0.
- For a list at 18/428, `DraggableItems = false` alone puts its rows at 25/401 (Lh 7, Rr 20), and `HideRemoveButton`
  alone at 43/399 (Lh 25, Rr 4).
- **Quetz** draws the handle and remove cells as zero-width cells with those margins. GUILayout then fits the element
  between them, whatever the element's own margins and whatever controls `OnBeginListElementGUI` and
  `OnEndListElementGUI` add around it. In a `HorizontalGroup` column or a table cell, whose members are pinned ([L8](#l8)),
  the element is pinned between the two cells.
- A row whose content is wider than the inspector stays inside it, departure [D21](#departures-from-odin).
- **Evidence.** Every row of the four production golden masters and of the fixtures, the D21 rows aside. In one project
  75 rows start after a button that `OnBeginListElementGUI` draws.

### L22

**Element forms and labels.**

- **A single-line element** (a leaf, an object, an enum) is 18 px, its label `""` and hidden. `ShowIndexLabels` makes
  the label the index, not hidden, with the same rect.
- **A composite element** without `ListElementLabelName` or index labels is flat: no header, its children from the
  row's y, its label `""` and hidden. With either it is a foldout, 18 px closed and 20 + its children open, titled with
  the label member's value: a property such as a computed label works, another value gives its `ToString()`, and null
  gives `""`. An `InlineProperty` element with index labels stays flat, with the index in its label column.
- **The arrow of a class in a row** stands inside the header, 2 to 10 px from its left edge with the name at 14 or 15
  px, and 15 px further in per level below the row. At the root it stands left of the header, which in a row is the
  handle's cell. Measured in the pixels of Odin's galleries, 2026-12-13. Where one of Unity's own drawers draws the
  foldout, and for a labelled managed reference at the left edge of a flat row, Unity's arrow stays in the handle's
  cell; there only the left 12 of the handle's 25 px pick the row up.
- **A managed-reference element** open: a 20 px header, its label `""` and hidden. Closed (null, types differing, or no
  drawable members): 18 px, labelled `<List> [i]`, not hidden. Under `HideReferenceObjectPicker` it is flat.
- **An inline-editor element** is labelled `<List label> [i]`, not hidden. Its drawn header shows the
  `ListElementLabelName` text of the first target's object, or nothing without one ([Q11](#q11)).
- `PreviewField`, `MultiLineProperty` and `[TextArea]` elements are recorded `<List label> [i]` and drawn without a
  label.
- **Labels in element content** shrink so a labelled value column starts at the root's value column: row x + 165 at the
  root (164 on 2022.3), +3 when the content is inset. `LabelWidth(n)` is measured from the element's left edge
  ([Q16](#q16)).
- **Evidence.** Every element record of the four production golden masters and of the fixtures on both versions.

### L23

**Record fields of collections.**

- **`expanded`** in the default pass: true for an empty list, one with no row shared by every target; false with rows,
  unless `DefaultExpandedState = true` or `ShowFoldout = false`; false for a null list and an empty table. In the forced
  pass a list is open once it has rows, and so is a table, whose rows are not recorded. A managed reference is closed in
  the default pass ([L24](#l24)). A hidden empty list is recorded closed.
- **`listCount`** is −1 for a null `[SerializeReference]` list only. A null list that Unity serializes is recorded as an
  empty one: Unity writes it as an empty array.
- **`targetCounts`** and **`targetManagedTypes`** hold each target's length and runtime type when several targets are
  drawn.
- **`prefabOverride`** on a list record is the flag of its `Array.size`: true when the length changed from the prefab,
  false when only elements are overridden
  ([Spikes.md, SP6](Spikes.md#editor-facts-the-collections-rest-on)). On a managed-reference record it is Unity's own
  flag of the property, departure [D25](#departures-from-odin).
- **`valueState`**: `collectionLengthConflict` for lengths that differ; `referenceValueConflict` for a managed reference
  whose runtime types differ; `reference` for a managed reference that an earlier slot holds too ([K29](#k29)). Odin's
  `reference` for an empty array another member shares is D17; Quetz records `none`.
- The `list*` fields come from `ListDrawerSettings` or `TableList` over the drawer preferences ([Q12](#q12)).

### L24

**Managed references.**

- **Heights.** Closed, null, types differing or a missing type: 18, plus the D18 box when the type is missing.
  `Required` on a null reference: 52 (a message, [K19](#k19)). Open: 20 + the children under the gaps of [L2](#l2),
  nothing below the last child.
- **`InlineProperty`.** No foldout: the header, then the children at the aligned value column (183; 182 on 2022.3), then
  3 px. Null is 21. Types differing between targets: 18, with no trailing 3 px.
- **`HideReferenceObjectPicker`** drops the type cell of a value: no header row of its own.
- **State.** Always closed in the default pass. Null, types differing and a missing type have no foldout and read closed
  in both passes.
- **Labels.** Closed: the member's label. Open: `""` and hidden while the picker is shown and the member is editable;
  under `ReadOnly` or `HideReferenceObjectPicker` the label stays in both states.
- **Margins** (3, 3); open, it takes its children's smallest ([L1](#l1)).
- A managed-reference header is an indent level for lists inside it: their rows at +40, and +55 two deep.
- A slot that an earlier slot of the pass holds too is a 25 px reference box ([K29](#k29)).
- **Evidence.** All 1,576 managed-reference records of the production golden masters and the fixtures fit.

### L25

**Inline editors.**

- **`CompletelyHidden`**: the inlined object's own root content, from its first row's top to its last block's bottom,
  plus that block's bottom margin (2, or 0 after a `[Min]` row). Its margins are (0, 0). A null member draws nothing:
  on 6000.3 it is recorded 0 × 0 where the next block starts; on 2022.3 as an empty block the inspector's width wide and
  0 high. A null list element gets an object-field row, departure [D8](#departures-from-odin).
- **`Boxed`**: collapsed or null 25, margins (0, 0). Expanded: 24 + the content + the larger of 3 and its last block's
  bottom margin.
- **`Foldout`**: collapsed 18, margins (3, 3); null 18 at (3, 3); open 20 + the content + its last block's bottom
  margin, at (0, 0), with `expanded` true.
- The content has no Script row and starts at its own first row ([Q21](#q21)).
- No child records: what an inline editor draws reaches only its own height.
- **Evidence.** All 625 `CompletelyHidden` records of the production golden masters; the fixtures' expanded `Boxed`
  members and rows (136), `Foldout` rows (129) and `CompletelyHidden` members on both versions.

### L26

**`TableList`.**

- 22 px collapsed, empty or null. Open: the 22 px header, a 21 px column header and one row per element. A row of
  single-line cells is 24 px: 2, the 18 px field and 4. Taller cells make the row taller.
- One column per child of the first element, titled with its label. An element without members has one untitled
  column, departure [D24](#departures-from-odin). Cells draw the children without labels, 3 px in from their column,
  and the `×` cell is 22 px. A table is not draggable and has no paging or search field. Its header has a toggle that
  draws it as a list ([K36](#k36)).
- Quetz ignores a `ListDrawerSettings` beside `TableList`, so no table is a list whose structure belongs to the project
  ([K28](#k28)).
- With several targets a table draws the smaller count and no dashed row.
- No row or cell records. The table's header has no margins of its own; the table has a field's (3, 3) at every
  indent.
- Odin's dump records 18 px rows (43 + 18n) on entries it settles in two frames, before it has measured its rows: an
  18-row fixture table records 367, while Odin's picture of it shows 24 px rows. Quetz draws 24 px rows everywhere; such
  records are allowed under `QUETZ`.
- **Evidence.** The fixtures' tables of class, struct, object and string rows, of 1, 2 and 3 rows: 67, 91 and 115 px on
  both versions.

### L27

**Collection margins** (extends [L1](#l1)).

- A list at indent 0: (3, 3). At indent 1 or more: (0, 3), so its plain siblings are inset 3 px on the left only.
  Inside `InlineProperty` content the levels the content reset count for the indent.
- A list with a decorator: the block (0, 0), its body (3, 3). A null list: (3, 3). A table: (3, 3).
- Inline editors: `Boxed` (0, 0); `Foldout` with a value (3, 3) closed and (0, 0) open; `Foldout` null (3, 3);
  `CompletelyHidden` with members (0, 0).
- **Evidence.** The siblings of nested lists in the production golden masters (over 500 records at +3), and a fixture
  list of milestones inside a list (71/335).

### L28

**Groups and collections.**

- A `HorizontalGroup` inside an element follows [L8](#l8) with the element as its region; inside `InlineProperty`
  content the region is the aligned value column (183, 186 inset, 182 on 2022.3).
- Groups inside managed references, lists inside managed references and managed references in lists follow the rules
  above with no extra offset.
- **Evidence.** Over 5,000 group records inside elements, 33 groups and 35 lists inside managed references, and 893
  managed references in lists, all exact. No project or fixture has a list inside a group column.

### L29

**Collections on Unity 2022.3.**

- Of 1,001 fixture collection records only these differ from 6000.3: the dashed row is 18 px (an open list with no
  shared row 40), the body of a decorated list at the root is inset (11 records), and the value column starts at 164
  (182 aligned) with the width rule of [L5](#l5).
- A labelled `InlineProperty` host whose content holds a block with no right margin (a `Header`, a `Title`, a button, a
  `BoxGroup`, or a row that ends in one) has no right margin itself: 425 px wide in an inset list, not 422. On 6000.3 it
  keeps the margin. Eight fixture hosts show it; no production project has one.
- A row of three `Header` columns never gets narrower than 333 px in Odin, on both versions. In an inset list on 2022.3
  its element has 332 px, so Odin widens the element by 1 px, 378 against 377. That is departures D16 and D21, not a rule
  of this version.

### L30

**`BoundsInt`, `Bounds`, `RectInt` and `Hash128`.**

- Each is a foldout composite over its serialized children, 18 px closed, with a composite's margins ([L1](#l1)).
- Open: `BoundsInt` and `Bounds` are 20 px and two vector rows ([L6](#l6)), `Position` and `Size` or `Center` and
  `Extent`, 58 px in all. `RectInt` is four int rows, 98 px. `Hash128` is sixteen int rows, 338 px; a byte is recorded
  and edited as an int.
- Prefab marks are per component, not on the struct or on its vector rows.
- **Evidence.** The fixtures at the root, in an element of a struct list and in a prefab variant, on both versions, and 20
  components of a production project ([O9](#later-observations)).

### K1

**Activation.**

- A MonoBehaviour or ScriptableObject type is drawn by Quetz when the walk of
  [GoldenMaster.md](GoldenMaster.md#which-objects-are-recorded) selects it with Quetz's attributes. That holds when a
  Quetz attribute sits on the type, a member or a type it serializes; when it carries an attribute a project
  `QuetzAttributeDrawer` targets; when it holds a value type a project `QuetzValueDrawer` targets; or when it holds a
  `[SerializeReference]` field.
- These keep their own or Unity's editor: a type with its own editor, a `[DisableQuetzInspector]` type, and the
  package's own types.
- The answer does not depend on the order in which types are checked. A field type's answer is kept per serialization
  depth, because Unity's depth limit makes the answer depend on the depth at which the type is reached.

### K2

**Members the dumps do not settle** ([Q01](#q01), Left).

- Static `[ShowInInspector]` members and static buttons sort like instance ones, by declaration.
- An override sits at its base declaration.
- A `new` `[Button]` or `[ShowInInspector]` member that hides a shown base member visible to it takes that member's
  place. It keeps the base member's position and brings its own method or property, attributes and label.
  - A private base member is not hidden in C#: both stay, and they share a path.
  - Unity-serialized fields are never merged.
- A static button, setter or `OnValueChanged` handler runs once; an instance one runs once per target, in target order.
- A method with parameters gets no button and is logged once.
- `PropertyOrder` on a group attribute is ignored: the group sits where its first member sits.

### K3

**Conditions, labels and resolver errors.**

- Several `ShowIf` and `HideIf` on one member combine with AND: the member is visible when every `ShowIf` holds and no
  `HideIf` does. `EnableIf` and `DisableIf` combine the same way. `ReadOnly` makes the member not editable. Odin uses
  the last one declared and ignores the others, departure [D29](#departures-from-odin). The attributes that follow the
  editor's mode join these conditions ([K40](#k40)).
- A condition names a field, a property or a parameterless method, static or instance, of any access, or is an `@`
  expression, and is read on the first target's live parent ([Q04](#q04), [Q34](#q34)).
- **Expressions and `$` texts are evaluated** ([K18](#k18)): conditions, `InfoBox` texts and `VisibleIf`, `LabelText`,
  `PropertyTooltip`, `Title`, its subtitle and `SuffixLabel`, `MinValue` and `MaxValue` bounds, `ValidateInput`
  conditions and default messages, `OnValueChanged` actions and `ValueDropdown` getters.
- **A text Quetz cannot evaluate is a fault**: one that does not bind, one whose owner is null somewhere on its path,
  or one whose project code throws. The member stays visible, enabled and editable, and an error box
  `<Attribute> "<declared text>": <reason>` is drawn above its other messages ([K19](#k19)). This refines the plan's
  "an error box instead of the field": the field is kept.
  - A faulted condition leaves the member visible and enabled. An `InfoBox` whose `VisibleIf` faults is shown.
  - A faulted bound does not clamp. A faulted `ValueDropdown` getter leaves the member's ordinary field.
  - A faulted label, tooltip, title or suffix text keeps the last text it showed, at first the member's name.
- **Logging, once per key.** A text that does not bind, or whose owner is null, logs a warning; project code that throws
  logs an error. Each cause has its own key (`<key>:bind`, `<key>:missing` and `<key>`), so a throw after a warning still
  reaches the console once; the line prints the plain key. `ValidateInput`, `ValueDropdown` (a getter result that is no
  collection, an enumeration that throws) and `OnValueChanged` split their keys the same way.
- **`OnValueChanged` actions** run only on a user change, so a `$` action, or an `@` action that does not bind, is only
  logged, once, and draws no box.
- How Odin shows such errors is not observed ([Fixture gaps](#fixture-gaps)).

### K4

**Groups other than `HorizontalGroup`.**

- Every group attribute builds a group node, so the members and every later sibling index match Odin's model.
- `VerticalGroup`, `BoxGroup`, `ButtonGroup` and `TitleGroup` are drawn with Odin's layout ([L12](#l12)–[L15](#l15)).
  A `VerticalGroup` outside a `HorizontalGroup` is a stack without chrome whose margins are its members'; no dump shows
  Odin's.
- A `ButtonGroup` keeps its buttons on one row whatever else its path holds: a field or a subgroup on the group's path
  is drawn after the row as an ordinary member, with its own decorators, messages and record. A `ButtonGroup` with no
  visible button has no row and takes a `VerticalGroup`'s margins. No dump shows such a group with another visible
  member on its path.
- A `BoxGroup` inside a `HorizontalGroup` column pins its members to its own inner rect.
- A group none of whose members is visible is not drawn. It is recorded as hidden, with a zero rect, as Odin records it
  (seen on 2026-12-24, on a box and a button row). Such a column of a `HorizontalGroup` has no record in either tool.

### K5

**Fields Unity draws.**

- Unity's own field draws:
  - a field whose Unity property drawer draws in IMGUI;
  - a `[Min]` field ([L4](#l4));
  - a type Quetz has no control for: `char` and fixed buffers. `Bounds`, `BoundsInt`, `RectInt` and `Hash128` are
    composites ([L30](#l30)).

  Quetz still applies the member's visibility, label and tooltip.
- **Decorators.** When Unity's drawer is the field's only drawer, Quetz draws the field's Unity decorators itself
  ([L3](#l3)) and has Unity skip them ([Spikes.md, R5](Spikes.md#unity-internals-the-inspector-core-reads)). With
  stacked drawers, Unity draws the field whole, decorators included (A6).
- **A drawer without IMGUI** gives an object field for a Unity object field (A4); any other field is drawn by Quetz's own
  drawers (D6).
- **If Unity's drawer lookup changes,** the package says so once and finds drawers through public reflection. Unity then
  draws each field that has a drawer whole, its decorators included.
- **`[TextArea]`** on a string whose only Unity drawer is Unity's own is drawn by Quetz with the metrics of Odin's own
  drawer ([L17](#l17)), not Unity's 66 px for up to three lines. With another drawer stacked on it, Unity draws it.
  `[Multiline]` keeps Unity's drawer.

### K6

**Delayed fields.**

- `DelayedProperty` commits on Enter and on focus loss and discards on Escape (D2). So does Unity's `[Delayed]`.
- Quetz draws a delayed field with only its label inside Unity's property scope, and the field after it.
  - Inside the scope, Unity's Escape handling writes the values of the last non-delayed number field edited onto the
    property: silently on an int, with an error on a string. Unity's own `[Delayed]` drawer does this too.
  - A Unity `[Delayed]` int, float or string whose only Unity drawer is Unity's own is therefore drawn by Quetz. With
    another drawer stacked on it, Unity draws it.
- A delayed `long` is a text field over invariant digits: text that is not a number keeps the value.
- The label belongs to its field: it takes the focused colour while the field has the keyboard, and a click on it focuses
  the field.
- **Cost:** a delayed number cannot be dragged by its label and takes no math expression. No production project has a
  delayed number.

### K7

**`LayerMask`.**

- A mask field over the named layers, in index order. Drawing never writes, departure [D11](#departures-from-odin).
- A pick writes `~0` for Everything and 0 for Nothing. Otherwise it writes the picked named layers plus the stored bits
  on unnamed layers. With several targets, each keeps its own unnamed bits.
- Layer names are read at most once a second, shared by every field.
- **Left for a person.** A pick in the native menu on two objects with different unnamed bits.

### K8

**Setters, buttons and handlers.**

- **A `[ShowInInspector]` setter** runs after the event's pending writes, in the same event and undo group:
  1. undo is recorded on every target;
  2. every target is set dirty;
  3. the setter runs per target, and a struct parent is written back;
  4. prefab instance modifications are recorded.

  A setter that saves its own asset leaves it clean.
- **A button** runs after the event, from `EditorApplication.delayCall`, per target in target order. With
  `DirtyOnClick`, the default, the same order applies around it, in one undo group named after the button.
- **`OnValueChanged` handlers** run in the same order.

### K9

**When `OnValueChanged` runs.**

- In the same event, right after the change is applied (A5). Each handler runs once per event, once per target on its
  live parent.
- A change runs the member's own handlers and every ancestor's `IncludeChildren` handlers.
- A write through a value entry, such as a drawer's `SmartValue` or a heal, counts as a change. `SmartValue` and
  `WeakSmartValue` on several targets run the handlers after the last target is written.
- **Collections** ([K26](#k26), [K27](#k27)).
  - Adding, inserting, removing, clearing, resizing, a drop, a project's add or remove function and Change Type are
    structural: the list's or reference's own handlers run too, besides every ancestor's `IncludeChildren` handlers.
  - A change that keeps the size, or the managed reference, is a child change: only `IncludeChildren` handlers run.
  - A reordered list counts as a child change. A row that leaves for another list or comes from one, and a copy made by
    a drag, are structural for that list ([K38](#k38)).
  - A change inside an element's inline editor is a child change of the host list ([K30](#k30)).
- **After undo or redo** (A3), an `InvokeOnUndoRedo` handler runs only if its member's value changed. It records no
  undo, so the redo stack survives.

### K10

**Writes through a value entry.** A project drawer's `SmartValue` or `SetValue` writes nothing when the value is equal.
Otherwise it applies at once, in an undo group of its own named `Change <label>`, unless the current group was opened
by such a write. A heal on the first draw after a selection is therefore one undo step and does not rename the
selection's group ([Q28](#q28)). A `QuetzValueEntry<ulong>` on a serialized member writes every `ulong`, above
`long.MaxValue` included.

### K11

**Failures in project code.**

- **Code that runs every frame** is guarded: getters, conditions, drawers, and the `Equals`, `GetHashCode` and
  `ToString` of values that Quetz compares or shows.
  - A failure becomes an error box or a fallback.
  - It logs one error per key per session, and the line names the key.
  - Notes about what Quetz does not do yet are warnings, once per key.
- **Code that a user action runs once** logs every failure: a setter, a handler or a button.
- **A project drawer that throws** shows an error box from the next event on. The tree draws nothing more until the
  next Layout.
- **An exception from below a drawer's `CallNextDrawer`** is logged against the property, not the drawer. The drawer is
  replaced by an error box only after three failed draws in a row.
- **Nothing reaches the Inspector** except `ExitGUIException` ([K12](#k12)).

### K12

**`ExitGUIException`.**

- From project code it always passes through, also when reflection has wrapped it, so Unity ends the GUI event.
- A queued setter or handler that ends the event does not drop the calls queued after it, nor the handlers of the
  setter's own member: they run while the event unwinds, still in the same event and undo group.
- A button runs outside any GUI event, so its `ExitGUIException` ends that call only. The other targets still run.

### K13

**Project drawers.**

- **Matching.** A `QuetzValueDrawer<T>` matches the member's declared type exactly, after its open generic arguments
  are closed over that type.
  - A generic constraint the type does not meet means no match.
  - Subclasses do not match.
  - When two value drawers match one type, the first by full type name wins and the other is logged.
- **Lifetime.** One drawer instance per node, for as long as the node lives.
- **The bracket around a drawer.**
  - Pending writes are applied before it draws.
  - Inside `CallNextDrawer` and after the drawer, writes are applied, and the tree reads its objects again if their
    dirty counts moved.
  - A drawer's `SerializedProperty` writes and its in-place heals followed by `SetDirty` both land.

### K14

**Structure changes.** When a node's property stops resolving, the rest of that event draws nothing. The nodes are
rebuilt on the next Layout, and a repaint is requested.

### K15

**Mixed values.** A field shows Unity's mixed state only when its targets' values really differ. Each target is checked
on its own, because Unity reports equal fields as different after a managed reference whose type differs between the
targets. After a write from outside, Unity's cached mixed state is cleared before the tree reads it again.

### K16

**Read-only foldouts.** Under `ReadOnly`, `DisableIf` or a false `EnableIf`, a foldout still opens and closes
([Q35](#q35), [D4](#departures-from-odin)). Only the toggle is enabled:

- Unity's property menu on the header is the read-only one, with Copy and a disabled Paste.
- The children stay greyed.

### K17

**`[ShowInInspector]` values.**

- They are drawn by declared type. An int, long, float, double, bool, string, enum, Unity object, `Color` or
  `Vector2/3/4` gets a control, and a get-only member's control is disabled. Any other type reads as one line of text.
- A `Vector2`, `Vector3` or `Vector4` is a vector row laid out as [L6](#l6) lays out serialized vectors: 13 px mini labels
  X, Y, Z and w, and equal fields with 3 px gaps over the value column. Each component has its own field and its own
  mixed state, so on targets holding different values only a component that differs shows a dash. The edited
  components, clamped by `MinValue` and `MaxValue` (D1), are written into each target's own vector, also when the typed
  or clamped value equals the first target's, all in the event's undo group ([K8](#k8)).
- An edited scalar is clamped before it is written (D1, [K21](#k21)). The attribute drawers of [K22](#k22) work on these
  members too.

### K18

**Expressions.**

- **Compiled once.** A `$member` or `@expression` text is parsed once, then bound and compiled with
  `System.Linq.Expressions` once per context type, text and result kind
  ([Spikes.md, I1](Spikes.md#editor-facts-the-attribute-drawers-rest-on)). Evaluating it runs no reflection and allocates
  nothing. A body that does not compile runs through a reflection interpreter with the same results, logged once; no
  text in the fixtures or the production projects needed it on either Unity version. Parses, bindings, member readers
  and the read chains from a target to a member's parent are cached for the domain; a chain is keyed by its fields,
  because one path can cross different managed-reference types.
- **Context.** The member's live parent, a boxed copy for a struct parent: the first target's for conditions and
  texts, each target's for `ValidateInput`, expression bounds ([K19](#k19)) and actions.
- **Binding.** The grammar is `QuetzExpressionParser`'s: a member path, a parameterless call, `!` and
  `string.IsNullOrEmpty(path)`.
  - Segment 0 is a field or property of the context type or a base type, of any access, static or instance; a
    parameterless method when it is the called last segment, nearest declaring type first; a nested type of the context
    type or its declaring types; or the longest dotted prefix naming a loaded type (`UnityEngine.Application`).
  - Later segments are members of the previous segment's declared type, static only after a type.
  - Typing is C#'s: `!` needs a bool, `string.IsNullOrEmpty` a string, and anything else is a bind fault.
  - A null owner on the path makes the read a fault for that evaluation ([K3](#k3)); it never throws.
- **Struct fields are used in place,** as C# uses them: a call through a struct field on the path, also a nested or a
  static one, or on a struct parent, changes the field. A readonly field, and the struct result of a property or a
  method, are copies, as in C# ([Spikes.md, I3](Spikes.md#editor-facts-the-attribute-drawers-rest-on)). The interpreter
  writes its struct copies back after a call, so it gives the same results.
- **Interfaces.** A step typed by an interface also searches the interfaces it extends, every interface before the
  ones it extends, then `object` (`GetType`, `ToString`). A member that an intermediate interface hides with `new`
  therefore binds the hiding declaration, as in C#, whatever order the runtime lists the interfaces in
  ([Spikes.md, I4](Spikes.md#editor-facts-the-attribute-drawers-rest-on)). When two interfaces that do not extend each
  other both declare the name, which C# reports as ambiguous, the one that extends more interfaces wins, then the one
  first by ordinal full name.
- **Conditions** compile [Q04](#q04) in: a bool as is; a string read once, true when not null or empty; a Unity object
  through Unity's null check; an enum or integer with an enum or integer compare value compared as a 64-bit integer; an
  enum or any other value type without one as true. Nullable, object and interface values, and other compare values,
  follow Q04's general rule.
- **Bounds** convert a numeric result to double; any other type is a bind fault. `MinValue(string)` and
  `MaxValue(string)` take `@expression` or a bare member name; a `$` bound is a fault.
- **Texts** (`InfoBox`, the `ValidateInput` default message, `LabelText`, `PropertyTooltip`, `Title`, its subtitle and
  `SuffixLabel`) are plain text, `$member` or `@expression`. A string result is the text, null is `""`, and anything
  else its guarded `ToString()`. They are evaluated on Layout, on the first target's parent, while the member is
  visible; a label or tooltip is replaced only when its text changed. A `TitleGroup`'s title is plain text.
- **Actions.** An `@` `OnValueChanged` action runs once per target on its live parent; a struct parent is written back.
  A `ValueDropdown` getter is a member name or `@expression`.

### K19

**Messages and validation.**

- **Sources and where they apply.**

  | Source | Applies to | Shows a message when |
  |---|---|---|
  | `InfoBox` | any member: leaves, Unity-drawn fields, composites, buttons, `[ShowInInspector]` members, collections, managed references and inline editors | `VisibleIf` holds, or is not set |
  | `ValidateInput` | any member but a button, collections included | the condition returns false |
  | `Required` | reference-typed members and elements, managed references included; on a list, a null list only | Unity-null (a missing reference too), a null or empty string, any other null reference; a value type never fails |
  | `MinValue`, `MaxValue` | numeric scalars and vectors, serialized or `[ShowInInspector]`, elements and members of managed references included | the value, or a component, is outside its bound |
  | `AssetsOnly` | Unity-object members and elements | a non-null object is not a persistent asset; null is silent, as in Odin ([Q05](#q05)) |
  | `MinMaxSlider` | its `Vector2` or `Vector2Int` | either component is outside the limits; a min above the max alone is fine ([Q03](#q03)) |

  Elements take these rules through their element entry, at any depth inside lists and managed references
  ([K33](#k33)). An element's message names it `<List> [i]`.
- **Order.** Faults ([K3](#k3)), then every `InfoBox` in declaration order, then the validators in declaration order
  across kinds ([Q05](#q05)). `MinValue` and `MaxValue` give one message, at the first declared bound: the `MinValue`
  text when both fail ([Q02](#q02)), one line per failing component on a vector, in x, y, z, w order. Each validator
  adds at most one message.
- **Every Layout, no cache.** Every source runs on every Layout of a visible member, writes nothing and keeps no
  result ([Q06](#q06)). A source keeps its last text against its inputs, so an unchanged message allocates nothing.
  Values are read from each target through compiled readers that copy struct steps into locals; the parent is read only
  for expression bounds, `ValidateInput` owners and `$` and `@` texts. A `[ShowInInspector]` member whose getter threw
  shows its error box ([K11](#k11)) and no messages.
- **Several targets** (D5). Targets are checked in target order and the first failing target's message is shown.
  `Required`, `AssetsOnly`, `MinMaxSlider` and constant bounds check the first target only when the targets hold the same
  value. Expression bounds and instance `ValidateInput` methods check every target; a static `ValidateInput` method
  stops at the first target when the values agree.
- **`ValidateInput` binding.** `bool M(T)`, `bool M(T, ref string)`, `bool M(T, ref string, ref InfoMessageType)` and
  `bool M(T, ref string, ref InfoMessageType?)`, nearest declaring type first, then the overload with the most
  parameters, the nullable form before the plain one; the first parameter binds by position ([Q06](#q06)). An `@` text
  is a bool expression, and a bool field, property or parameterless method of that name is taken as a condition. A
  null owner of such a condition is a fault, not a pass.
- **`ValidateInput` result.** On a fail, a non-empty message the method set replaces the default text, and a severity
  it set replaces the attribute's. A `None` severity draws the Info icon.
- **Texts.** `<Nice Name> is required`; `Value must be ≥ <bound>, but is <value>.` and its `≤` twin; one line
  `x must be ≥ <bound>, but is <value>.` per failing component; `<TypeName> <object name> is not an asset.`;
  `Value is invalid for '<Nice Name>'`; `Number is not in range.`. The nice name is the member's nicified name, not its
  `LabelText`. A `$` or `@` message that yields null draws an empty box of the minimum height.
- **Numbers.** A bound prints as its double in 15 significant digits (`0.00999999977648258` for `0.01f`,
  `1.40129846432482E-45` for `float.Epsilon`); a value prints as its own type prints it (`-5`, `0.3`, `-2.25`), as Odin's
  gallery shows ([Q05](#q05)). Both use the current culture, as Odin's do ([O14](#later-observations)).

### K20

**Message boxes.**

- **One text style on both Unity versions:** the editor's default font at size 10, word-wrapped. `InfoBox` text starts
  25 px into the box, with 3 px above and below; validation and fault text starts 31 px in, with 6 px above and below;
  both end 3 px before the right edge. A line is 12.11 px on 6000.3 and 12 on 2022.3, and GUILayout measures it itself,
  so the height follows the text and the box width ([Spikes.md, I5](Spikes.md#editor-facts-the-attribute-drawers-rest-on)).
- **A box is a GUILayout row:** an icon cell that holds the minimum height beside a word-wrapped text cell, so the text
  is measured at the width the box gets: the current one at a root row, the previous frame's floored width in a
  `HorizontalGroup` column ([L11](#l11)).
- **Paint.** Unity's help box as fill and border, the same for every severity; a validation or fault box is inset 1 px on
  each side. A 16 px console icon sits where [Q05](#q05) places it, vertically centred, with none on a `None` `InfoBox`
  and the Info icon on a `None` validation. The text is vertically centred. The look is a person check.
- **Records** follow Odin's rule for fractional rows ([L11](#l11)).

### K21

**Clamping.**

- `MinValue` and `MaxValue` clamp only a user edit, never on draw (D1), where the edit is written:
  - an int field after its own range clamp, and a long, uint or ulong field before its unsigned clamp;
  - a float or double field, delayed ones at commit;
  - the edited component of a vector row only;
  - a `[ShowInInspector]` scalar, and the edited components of a `[ShowInInspector]` vector, before the write;
  - a numeric field Unity drew (a `[Min]` row with `MinValue`), whose pending value is clamped before it is applied.
- **Whole numbers.** A minimum rounds up and a maximum rounds down, so the stored value meets its bound.
- **Crossed bounds.** Min first, then max, so max wins ([Q02](#q02)). The bounds are read on the first target's parent,
  because one value is written to every target. A faulted bound does not clamp.
- **Floats.** A float is compared with the bound as a double and clamped to `(float)bound`; where the two differ the
  message stays after the clamp, as Odin's does ([Q02](#q02)).
- `MinMaxSlider` fields clamp by their own rule ([Q03](#q03)).
- **Limit.** A `ulong` above `long.MaxValue` shows negative in its field and cannot be typed; a `[Min]` row with a
  `MinValue` clamp on such a value would write the bound. No project holds such a value.

### K22

**Attribute drawers.**

- **One per member,** in this order: `ValueDropdown`, `AssetSelector`, `PreviewField`, `EnumToggleButtons`,
  `MinMaxSlider`, `MultiLineProperty`, Odin's `[TextArea]` ([K5](#k5)). It replaces the member's ordinary field; a
  project value drawer still comes before it, and its `CallNextDrawer` lands in it.
- **Serialized and `[ShowInInspector]` members alike,** inside Unity's property scope (prefab bold, the override bar,
  Unity's menu), with the mixed state. A drawer writes only on a user change: a serialized member through the tree's
  pending write, a `[ShowInInspector]` member through the queued write of [K8](#k8). With targets holding different
  values, a composite value is written per target, each keeping what was not edited.
- **Scope.** `ValueDropdown` and `AssetSelector` draw leaves and `[ShowInInspector]` members; on a composite or vector
  member a `ValueDropdown` keeps the ordinary drawing (no project has one). An interface-typed `AssetSelector` member
  keeps the one-line text of [K17](#k17) and its label.
- **`MinMaxSlider`** ([Q03](#q03), D15). Limits: on a slider whose range is about 1e-4 of its magnitude, drags of a pixel
  or less are lost to the rounding floor; with a stored min of ±`float.MaxValue` a max-thumb drag writes nothing; Unity
  offers no thumb to grab with a NaN max; a `Vector2Int` slider with fractional limits can round a moved or typed value
  past a limit. No project has such a slider.
- **`EnumToggleButtons`** ([Q20](#q20), [L18](#l18)). The buttons per row are decided on Layout from the previous
  Repaint's width and kept for that frame's other events, because a `HorizontalGroup` column's label width differs
  between Layout and Repaint ([L8](#l8)): the number of rows a Repaint draws is the one its Layout reserved. With targets
  holding different values, nothing is drawn pressed (D10). Unnamed bits are never written by drawing.
- **`MultiLineProperty` and `[TextArea]`.** Unity's text area, word-wrapped, over the value column, or the whole row
  under `HideLabel`; read-only when the member is not editable. A text with CRLF line breaks is written only on a user
  change.
- **`PreviewField`.** The square is Unity's object field drawn `Height × Height` at the value column's start (`Left` and
  the parameterless form) or end (`Right`), so its thumbnail, picker, drag and drop and ping are Unity's (A2). While
  Unity loads previews, the inspector repaints at most ten times a second and 50 times per member.
- **`AssetsOnly`.** The object field refuses scene objects, on serialized and `[ShowInInspector]` members.

### K23

**Pickers and popups.**

- **One route for answers.** A pick reaches the inspector that opened the popup as a command event keyed by the tree
  and the member's path. The member's drawer takes it in that event and writes it through the normal path, inside the
  tree's apply bracket, so a drawer that repairs its value while drawing cannot roll the pick back ([Q28](#q28)). An
  answer no drawer took in its event is dropped, never applied later. The selector reports a pick after its own GUI
  pass. The flags enum menu answers through the same route.
- **The selector** of `ValueDropdown` and `AssetSelector` is as wide as the field, with 23 px rows, 1 px separators,
  the current value highlighted, an optional search field, folder headings that cannot be picked, a search that lists
  matching items flat, and Up, Down, Return and Escape. An empty list says so.
- **`ValueDropdown` getter.** It runs when the popup opens, and on Layout only when the member's value, its mixed state
  or the tree changed; the closed text is kept in between ([Q17](#q17)). A getter that faults, returns no collection or
  throws while enumerating is a fault ([K3](#k3)): its error box shows from the next Layout, and the member keeps its
  ordinary field.
- **`ValueDropdown` writes.** A pick is written to every target when it differs from the first target's value or the
  targets differ, and only while the member is editable.
  - Into a serialized whole-number or enum member, a whole number or an enum is written only when it fits the member's
    own type, or an enum member's underlying type. An enum of another type is taken by its number. A `ulong` above
    `long.MaxValue` goes into a `ulong` member exactly.
  - Into a float or double member, any whole or real number, except a finite double beyond float's range into a float.
    Infinities and NaN are kept, and a value beyond float's precision is rounded.
  - Into any other serialized member, and into any `[ShowInInspector]` member, only a value of the member's exact type.
  - A pick that does not fit is not written, and logs one warning per member and picked type.
- **Undo.** A pick into a serialized member is one undo step. A pick into a member Unity does not serialize records no
  undo step, because Unity's undo stores serialized state only, as for every `[ShowInInspector]` write ([K8](#k8)).
- **`AssetSelector` candidates** are searched on the first click, never while drawing, and kept until the project
  changes. For a non-component type: the assets of the type, folders skipped, with the main asset and the sub-assets the
  project window shows, files in the project window's order. For a component type: the prefabs whose root holds the
  component, found through the scripts of the type and its subtypes; a built-in component type loads every prefab. A
  failure while loading keeps what was found, logged once.
- **`AssetSelector` rows.** With `FlattenTreeView`, one row per candidate: its full path, `<file>/<name>` for a sub-asset,
  and a mini thumbnail. Otherwise an indented list: a heading per folder segment, the main asset by its object name, a
  file whose main asset is not a candidate as a heading, its sub-assets one level below; the search matches full paths.
  The popup is as wide as the value column, button included, always searchable, and has no None row ([Q18](#q18)).

### K24

**Decorators and wrappers.**

- **`Title`** items come after the member's `Header`, `Space` and Unity decorators ([Q27](#q27)). On a list the
  `Title` is drawn above the list block ([L12](#l12)). On a field whose decorators Unity draws itself (A6), Quetz still
  draws the `Title`, as it draws the `InfoBox` and `ValidateInput` messages there.
- **`LabelWidth`** sets the label width of its member and the member's children; in a `HorizontalGroup` column it
  replaces the column's own label width ([Q16](#q16)).
- **`SuffixLabel`** applies once, to the next row its member's field takes ([L16](#l16)). A member's children, an inline
  host's content and a group's members never take their owner's suffix.

### K25

**The editor theme.** The package's cached styles, colours and icons follow a switch of the editor theme, which reloads
no domain: a style is rebuilt when the skin differs from the one it was built under, and a built-in icon is loaded per
skin ([Spikes.md, I10](Spikes.md#editor-facts-the-attribute-drawers-rest-on)). That covers the message boxes and their
icons, `SuffixLabel`, the `Title` subtitle, `MultiLineProperty` and `[TextArea]`, the `BoxGroup` label, the
`AssetSelector` button, the selector rows, the `ValueDropdown` script icon and the toolbar `+`.

### K26

**Size changes from outside.** A list or a managed reference can change shape without a Quetz operation: Unity's
Duplicate or Delete Array Element, an undo, a project callback, a script.

- On every Layout, a built list whose length differs, on some target, from the length it was built with, and a built
  managed reference whose id moved, drop their children, which are built again. Built lists and references below a
  collapsed or hidden node are checked too, parent first.
- What else runs depends on the cause:
  - after an undo or a redo: only A3, the handlers whose value changed;
  - after a project callback that Quetz guards (an `OnTitleBarGUI` body, a confirmed `QuetzEditorGUI.ShowDropdown`
    pick, a custom add or remove function, a button): the rebuild, no handler;
  - otherwise, when a target's dirty count moved since the last Layout and is above 0: a structural change of that list
    or reference, which runs its own handlers and every ancestor's `IncludeChildren` handlers, once per target;
  - otherwise (a reload, an import, a save): the rebuild only.
- **One acknowledgement per target.** The dirty count a tree reaches by its own write, or after it has handled an outside
  change, is acknowledged for that target in every tree that shows it, so a second Inspector on the same object does not
  run the handlers again. The acknowledgement ends as soon as a tree sees the target at any other count. Counts start
  again from 0 at a save, so without that a later change could land on an old acknowledged count and be missed.
- "Moved", not "rose": a save resets the dirty count to 0, and a reimport after it leaves it there
  ([Spikes.md, SP7](Spikes.md#editor-facts-the-collections-rest-on)).
- After a growth from outside of a `[SerializeReference]` list, or of a list whose elements hold managed references, a
  copy that shares a reference id with another slot is detached ([K29](#k29)), in the undo group of the change.
- Odin runs no handler for Unity's Duplicate and Delete ([O4](#odin-observations-for-collections)). Quetz does, because
  catalogs keep their sub-assets through those handlers: a duplicate would otherwise share a sub-asset, and a delete
  orphan one. A handler that clones or destroys without Undo then leaves, after Ctrl+Z, a loose clone or a Missing entry
  ([K27](#k27)).
- **Limit.** An outside write that follows an edit and a save with no Layout of the Inspector between them is not seen.
  Only a script that saves and writes in one go does that.

### K27

**List operations.**

- **One undo step per operation,** named `Add Element`, `Insert Element`, `Remove Element`, `Move Element`,
  `Clear Collection`, `Set Collection Size`, `Paste Element` ([K35](#k35)) or `Drop Objects` (`Change Type` for a managed
  reference, [K29](#k29)). It runs
  after every tree applied its writes, in the same event, through a single-target `SerializedObject` per target and its
  `ApplyModifiedProperties`, where `OnValidate` runs. The list's children are built again on the next Layout.
- **Handlers.** Every operation but a move is structural ([K9](#k9)).
- **Remove** deletes until the size dropped
  ([Spikes.md, SP2](Spikes.md#editor-facts-the-collections-rest-on)), so `OnValidate` cannot refill a slot that a first
  delete only set to null.
- **`+`** appends the [Q13](#q13) default to each target's own list ([Q34](#q34)): a class is constructed with its
  initializers, through a non-public constructor too, or left uninitialized without one; a Unity object is null; a
  `[SerializeReference]` element is added only when the type picker confirms. A composite is written whole through
  `boxedValue`; where that fails, each child is reset and the instance's leaves written
  ([Spikes.md, SP4](Spikes.md#editor-facts-the-collections-rest-on)). The copy `InsertArrayElementAtIndex` makes is
  replaced, or kept and detached for `AddCopiesLastElement` ([K29](#k29)).
- **`Set Collection Size`**: growth fills the new slots with defaults, `[SerializeReference]` slots with null; a shrink
  removes from the end.
- **Drops** insert at the gap, or append on the header (D3). The wrong type, and a scene object where the element's
  object field refuses one (a list of an asset, `AssetsOnly`), are refused. A GameObject gives its component of the
  element type. A row of another list has rules of its own ([K38](#k38)).
- **Shared rows.** With several targets the rows drawn are the smallest per-target length. Unity's `arraySize` of a
  `List<T>` over several targets can be the first target's
  ([Spikes.md, SP9](Spikes.md#editor-facts-the-collections-rest-on)).
- **Undo after a project's repair.** Ctrl+Z restores the array, not what a handler or `OnValidate` did without Undo.
  After `×`, `Clear Collection` or a shrink on a catalog whose handler destroys the removed sub-assets without Undo,
  Ctrl+Z brings the entries back as Missing references, and a save writes them as `{fileID: 0}`. After a drag-in, the
  handler's clone stays loose in the file. An `OnValidate` catalog refills the emptied slots with blank entries. Odin's
  Inspector does the same ([O5](#odin-observations-for-collections)). The owner of such a catalog should make its handler
  drop Missing entries, or record its destroys and clones with `Undo`. The order that works, under Odin and Quetz alike:
  register each new sub-asset with `Undo.RegisterCreatedObjectUndo`, record the catalog with `Undo.RecordObject`, write
  the array, and destroy a removed sub-asset with `Undo.DestroyObjectImmediate`. An `OnValidate` must do so only inside an
  event (`Event.current != null`), or every import and reload that repairs a catalog leaves undo steps. One limit is
  Unity's: a redo writes the array before it creates the sub-asset again, so the array in memory holds a dead reference
  until the catalog is loaded again; the file is right.

### K28

**Lists whose structure belongs to the project.** A list with a void `CustomAddFunction` or a
`CustomRemoveElementFunction` belongs to the project: its functions add and remove the elements, and often create or
destroy sub-assets and save.

- The functions run on each target's own owner, inside the guard of [K26](#k26), and the target is then set dirty and
  read again. A static void add runs once. Odin runs a void add on the first target only
  ([O1](#odin-observations-for-collections)); Quetz runs it on every target, as D9 does for a returning add. Departure
  [D28](#departures-from-odin).
- Quetz records no undo step of its own around them. An undo step could restore the array, not the sub-assets the
  function created or destroyed: it would orphan a sub-asset after an add and leave a Missing entry after a remove. Odin
  records none around a void add either; around a remove it records one, departure [D22](#departures-from-odin).
- `Set Collection Size` is disabled, with Odin's text `Set Collection Size - disabled by '<return type> <name>'`, and so
  is `Paste Element` ([K35](#k35)).
  `Clear Collection` runs the remove function for each element, last first. Drops are refused, and a row dragged to another
  list is copied there and stays ([K38](#k38)). The rows' object fields
  are drawn without Unity's array-element menu items; writes still go through the element's property. Departure
  [D23](#departures-from-odin).

### K29

**Managed references.**

- **Header** ([Q37](#q37), [L24](#l24)): with a value, a foldout, the class icon and `<Type> (<FieldType>)`; null,
  `None (<FieldType>)`; types differing between targets, `— Conflict (<FieldType>)` ([Q34](#q34)); a type that no longer
  loads, `Missing (<FieldType>)` and a warning box, departure [D18](#departures-from-odin). The last three have no
  foldout. Type names are `Declaring.Name`, without the namespace; the record's `managedType` is the full name. The
  foldout stays clickable when disabled (D4).
- **Picker.** Only the arrow at the type cell's right opens it, never under `HideReferenceObjectPicker` or `ReadOnly`.
  Candidates follow [Q37](#q37), found when it opens and kept per field type. `None` first, then a flat list in ordinal
  order, with a search field always. `None` is highlighted when the reference holds null, and nothing is when its type is
  not a candidate. Escape, or closing without a pick, changes nothing. `Change Type` in the context
  menu opens it under the type cell, or under the header row when no type cell is drawn ([Q33](#q33)).
- **Change Type** writes one new instance per target, through each target's own `SerializedObject`, in one undo step
  `Change Type`. On a type conflict the picked type goes to every target. A type without a parameterless constructor is
  created uninitialized.
- **Children** are the members of the first target's runtime type.
- **Never a shared id.** A copy (`AddCopiesLastElement`, a returning custom add of a reference, a detach) is a new
  instance of the source's runtime type, filled field by field. Each reference inside it becomes a new instance, and
  references shared inside the copied element stay shared inside the copy only
  ([Spikes.md, SP3](Spikes.md#editor-facts-the-collections-rest-on)).
- **Detach.** After Unity copies an element (`InsertArrayElementAtIndex`, a growth of `arraySize`, a duplicate from
  outside, [K26](#k26)), every reference in the copy whose id another slot of the object holds is replaced by such a
  copy, in the same undo group. For a list that grew outside Quetz, the elements are taken in order, and an id held
  outside the list or by an earlier element marks the copy; references shared across its elements are split then. A
  failure is logged once and leaves Unity's copy as it is.
- **Missing types** (D18) are read per target when the objects change. Unity reports such a slot with id −2, so the slot
  is found in the asset's text ([Spikes.md, SP5](Spikes.md#editor-facts-the-collections-rest-on)). Quetz never writes it.
  In an object that is not a text asset the slot shows Odin's null look. The box follows Quetz's own writes until the file
  is written again:
  - a picked type ends it. Picking `None` writes nothing, because Unity already reads the slot as null, so the box and
    the data stay;
  - an element that a list operation removes or moves to another index loses it, because Unity keeps a missing type's
    data only at its index: the next save writes null there. A slot whose index stays keeps its box;
  - an undo or a redo reads the file again.
- **Aliases.** A slot that holds the object an earlier visible slot of the same pass holds is drawn as Odin's 25 px
  reference box: closed, greyed, `Reference to <the first slot's path>` with Odin's `$i` element steps, recorded
  `reference`. The first slot is the editable one; giving it another type ends the alias.
- **Prefab instances and variants.** Inside a reference's value, overridden members keep Unity's bold label, blue bar
  and Revert, departure [D25](#departures-from-odin).

### K30

**Inline editors.**

- **Members** are drawn by a nested Quetz tree: no Script row and no header ([Q21](#q21)), in the host's expansion
  namespace. When Unity would pick a project or package editor for the object, not a fallback, that editor draws
  instead: a `QuetzEditor` subclass as a nested tree, any other IMGUI editor through its `OnInspectorGUI`. An editor with
  only UI Toolkit falls back to the nested tree, logged once.
- **Lifetime.** A nested tree is made only when its members draw (visible, on the current page, open), and kept per host
  tree, node and object set. It is dropped after 60 host Layouts without a draw or when an object dies, and disposed with
  the host tree. A catalog of a hundred entries therefore does not make a hundred editors.
- **A project's IMGUI editor** starts with the state Odin gives it ([O15](#later-observations)): in `Boxed` and
  `CompletelyHidden` mode label width 150, field width 50, indent 0, hierarchy mode and wide mode off; in `Foldout` mode
  the host's widths and indent, with wide mode off. The enabled state and the colours are the host's. Whatever the editor
  changes of these is put back after it.
- **Recursion.** An object that a tree up the host chain already draws, the root included, or a depth over 8, gets the
  object field only, logged once.
- **Several targets.** One nested tree when every target holds the same object, or objects of one type; otherwise the
  object field only.
- **Modes.** `Boxed`: a box whose header row holds the foldout, the label and the object field, collapsed by default.
  `Foldout`: the object field's row as a foldout, the members one level deeper. `CompletelyHidden`: the members only.
  `Expanded = true` starts open. `ReadOnly` stays expandable ([K16](#k16)).
- **Changes inside** reach the host: each change the nested tree applies is a child change of the host node, so the
  host list's `IncludeChildren` handlers run ([Q15](#q15)). A plain editor's writes are seen through the objects' dirty
  counts.
- Dumps draw nested trees and never record them: their heights reach the host's records ([L25](#l25)).

### K31

**`Searchable`** ([Q32](#q32)).

- A query matches as a subsequence. A lowercase letter matches either case, an uppercase one only at the start of a
  word.
- An element's text holds its child values, recursively, its member names and its type's full name. An inline-editor
  element of any mode matches by its object's name only. The texts are built again only when the query or the objects
  change.
- While filtering: the count reads `n / m Items`, `+` and the drag handles are hidden, matching rows stay collapsed,
  paging pages the matches, and a list with no match loses its foldout.

### K32

**Several targets in collections** ([Q34](#q34)).

- **Lists.** The header reads `a / b items`. The shared rows, the smallest per-target length, are drawn, then the dashed
  row ([L20](#l20)). `+` appends to each target's own list; `×` on row i removes element i from every target that has
  one; the drag handles are hidden while the lengths differ.
- **Managed references.** Types that differ read `— Conflict (<FieldType>)` with no foldout, and Change Type writes the
  picked type to every target ([K29](#k29)).
- **Inline editors** ([K30](#k30)) and the project's add functions ([K28](#k28), D9) as above.

### K33

**Element attributes.**

- Every element of a list shares one element entry: the list's attributes, less those marked
  `[DontApplyToListElements]`, `TableList` and `ListDrawerSettings`, plus the element type's class-level attributes. That
  is how `ReadOnly`, `MinValue`, `MaxValue`, `Required`, `AssetsOnly`, `InlineEditor`, `InlineProperty` ([Q10](#q10)),
  `HideReferenceObjectPicker`, `HideLabel`, `PreviewField` and the value drawers reach the elements.
- Unity's `Header`, `Space` and `Tooltip` stay on the element entry for the record, and no element draws them.
- **Messages** ([K19](#k19)). Elements take every validator not marked `[DontApplyToListElements]`; the list keeps
  `InfoBox`, `ValidateInput`, and `Required` for a null list. An element's message names it `<List> [i]`:
  `Required Elements [1] is required`.
- **Clamping** ([K21](#k21)) applies to elements and to members inside managed references, at any depth.
- **Conditions** inside an element follow [K3](#k3) with the element as parent. A hidden member's decorators are not
  drawn inside elements and inline hosts either ([Q29](#q29)).

### K34

**Expansion and list state.**

- **Expansion** ([Q31](#q31)). A node that starts open (`ListDrawerSettings.DefaultExpandedState`,
  `InlineEditor(Expanded = true)`) and is closed stays closed: the store keeps its closed key. An empty list has no
  foldout and reads `Empty`; its stored state applies once it has rows. `+` never changes it.
- **The one-page toggle** (`▼`, then `▲`), beside the page controls, shows every row on one page, with the page controls
  disabled, and goes back to pages. It opens no row ([O12](#later-observations)). A page after the first is laid out like
  the first, with its own elements.
- **Per tree**, keyed by the list's path, for the tree's lifetime and across rebuilds of its nodes: the page index,
  clamped to the pages there are, the one-page toggle, the search query and whether a table is drawn as a list
  ([K36](#k36)). None of them is saved. A drag in progress is one for the whole editor ([K38](#k38)).
- **Table columns.** Widths per tree and list, draggable, scaled to fill the table, never saved.
- **Defaults** are one set of constants, the reference machine's ([Q12](#q12)): pages of 15, paging hidden while
  collapsed or with one page, the foldout hidden while empty, the item count shown, no index labels, closed by default,
  zebra rows of 0.235 and 0.200 on the dark skin and 0.839 and 0.788 on the light one, no paging in tables.

### K35

**Copy and Paste Element** ([Q33](#q33), [O10](#later-observations)).

- **Copy.** Unity's `Copy` in a row's property menu also copies the first target's element into Quetz's own clipboard. A
  row whose Unity menu has no `Copy`, such as a managed reference, gets Quetz's. A right-click on a row outside its
  controls opens the element's menu, so a flat composite row can be copied too.
- **What is kept.** A Unity object as it is. A plain value, a string or a class by value, as it was when it was copied:
  every managed reference in it, at any depth inside a copied struct or class, is cloned at that moment, so a later edit of
  the source does not reach the copy.
- **Paste Element** stands under `Set Collection Size` while the copy fits the list's element type. A Unity object never
  fits a `[SerializeReference]` list. A scene object fits only where a drop could put it: not in a list of an asset or of a
  prefab asset, and not under `AssetsOnly`.
- **Pasting** appends one element to the first target's list, as Odin's does, in one undo step `Paste Element`. References
  get new ids at every paste, never the source's or an earlier paste's. The list's handlers run as for an add ([K27](#k27)).
- **The system copy buffer.** Quetz's copy holds until something else is copied. After that, or with nothing copied, the
  buffer's text pastes into lists of strings.
- **A list whose structure belongs to the project** shows the item disabled, departure [D23](#departures-from-odin).
- **Limits.**
  - A `char` row pastes as `\0`.
  - On 2022.3 Unity cannot read a row of a closed generic class by value, so it is not copied; the package logs it.
  - In an editor whose language is not English, Quetz's `Copy` can stand beside Unity's.
- The recorder never writes the item: it depends on the clipboard, which no dump fixes.

### K36

**A table drawn as a list** ([O13](#later-observations)).

- Every `TableList` header has a 22 px toggle left of `+`. A click draws the table with the list drawer, rows, handles and
  `×` as for any list, below a 19 px button `Draw as table` that goes back.
- It changes no data and records no undo. The form is kept for the tree's lifetime only, as in Odin. Dumps always draw
  the table.

### K37

**Several objects of a type with a single-object editor** ([O16](#later-observations)).

- When a type's project editor has no `CanEditMultipleObjects`, Unity looks for another editor for a selection of
  several such objects and finds Quetz's fallback editor. The fallback then draws Unity's default inspector, as Unity
  does without Quetz. One selected object keeps its project editor.
- The recorder writes the editor as `<default>`, as Odin's dump does.

### K38

**Rows dragged between lists** ([Q30](#q30), [O19](#later-observations)).

- **The gesture.** Inside its own list a row is reordered as before. More than 11 px outside the list, over a list
  inside its own rows that takes the row, or where the view ends, the reorder goes over to Unity's drag, which reaches
  other components and other windows. The view ends at the window's top, bottom or right side, at the edge of the
  visible part of a scroll view, and in the last 24 px before that edge when the view can still scroll that way and the
  mouse moved towards it since the press; all of these count after 6 px of movement. A list that starts within 40 px of
  the window's left side keeps its reorder 40 px to the left, because its handles are near that side; a list in another
  list's row keeps 11 px. Escape ends the reorder.
- **Move or copy.** The row moves. With Control held at the drop it is copied, also inside its own list. The cursor says
  which: an arrow with a plus for a copy inside the list, Unity's move or copy cursor once the row left it, and the
  forbidden one where no list takes the row. After 6 px of movement Control changes the gap and the cursor, also when it
  is pressed or let go without a mouse move (checked with scripted key events; a real keyboard is a person check). A
  copy in its own list never lands above the row: project code that repairs repeated entries lets the first one keep its
  identity. A copied class or managed reference is a new instance ([K29](#k29)); a copied Unity object is the same
  object, listed twice.
- **The row stays in its list**, so the drop is a copy without Control, when the list's structure belongs to the project
  ([K28](#k28)), or when the row is a sub-asset in the file of the list's own object: the project's code would destroy
  an entry its catalog no longer lists.
- **What fits.** The same kind of slot. Unity objects and managed references fit a list whose element type is their own
  type or a base of it; a null fits related types. Values, by-value classes included, need the same element type.
  Nothing is converted: a GameObject does not become its component.
- **A list refuses a row** when it is disabled, read-only, filtering, null, drawn as a table, has
  `DraggableItems = false`, or belongs to the project; when a scene object would be saved as none (a list of an asset,
  another scene, `AssetsOnly`); when the list lies inside the row itself, also through a shared reference or an inline editor; and when
  the row is a sub-asset in the file of the list's own object and the list already holds it. A refusing list leaves the
  row to the list around it. A closed title that opens under a resting row or asset refuses nothing: the drop is still
  the list's.
- **Several targets.** When both lists show the same objects in the same order, each object moves its own row, to the
  end where its list is shorter. One object that refuses, refuses for all; one whose row has to stay makes every row
  stay. Any other drag between several objects is refused.
- **Prefabs.** Between a component and the same component of the prefab it is made from, in either direction, a row is
  copied with Control and never moved: what leaves the prefab leaves the instance too. While the prefab is open in
  Prefab Mode this holds for every component of its file and of what is made from it. The same holds between a prefab
  file and any prefab file made with it, as a variant's base or nested, also when the outer one has removed the inner
  one's objects: saving the inner file makes Unity load the outer one again, without a row that was not saved there yet.
- **Missing types** (D18). Unity keeps such data only at its index. A row that holds a missing type does not leave its
  list: let go outside, it stays where it was. A list that holds one takes no row, and a row above one is copied with
  Control and never moved. In an object that has a missing type whose slot cannot be located, as in a scene, in Prefab
  Mode or in a list renamed since its file was saved, every null reference counts as possibly missing.
- **Where it lands.** As a dropped object does ([Q30](#q30)): before a row in its upper half, after it in its lower
  half, at the end on a header, a collapsed or an empty list. The open header of the row's own list is the gap before
  the first row drawn, on page 2 that page's first. One gap is shown over all inspectors. A row that would land at the
  end from a header, a closed or an empty list frames that header, and the line after the last row is drawn as well when
  that row is shown; dragged assets get no frame. After the drop a paged list shows the page with the row.
- **Back to its own list.** A row let go in the window it was taken from, at the height of its own list or no more than
  40 px above or below it, where no other list is, goes back to that list: to the gap at that height, or to the nearer
  end. A list around it does not count as another list, and a component's title bar and a foldout outside every list
  count as nothing there. Anywhere else a release changes nothing.
- **Writing.** One undo step, `Move Element` or `Copy Element`, for both lists, whatever their objects and windows. The
  new element is compared with the row before anything is applied; if it differs, nothing is written. Between two
  objects the destination is applied and read back before the source row goes; in one object both changes are applied
  together. If the destination did not keep the row, because its `OnValidate` threw it out, the whole drop is taken
  back. If the source changed while the destination was written, its row stays and is then in both lists. If the row
  changed or went away during the drag, nothing is written. Each of these logs one warning.
- **Ids.** Inside one object a moved managed reference keeps its instance, its id and whoever shares it. Another object,
  and every copy, gets new instances under new ids.
- **Handlers.** After both lists are final, in the same event: the destination's, then the source's unless its row
  stayed, structural for both ([K9](#k9)). An `IncludeChildren` handler above both lists runs once.
- **Scrolling.** Within 24 px of the top or bottom edge of the Inspector's scroll view, the view scrolls while a row is
  dragged. An IMGUI scroll view of a project's window does not. Turning the wheel during a reorder does not count as
  moving towards an edge, so it does not start the drag.
- **Limits.**
  - Both lists must be drawn by Quetz. A type Quetz does not draw ([K1](#k1)) shows Unity's lists, which neither give
    nor take such a row. One Quetz attribute on any member, such as `[ListDrawerSettings]`, is enough, unless the type
    has an editor of its own or `[DisableQuetzInspector]`.
  - A list whose structure belongs to the project ignores Control in the reorder; once the row left the block, a drop
    with Control back on that list is refused.
  - A window opened during the drag takes rows at once, but it does not scroll, and a gap may stay behind in it, until a
    list took the row there and no drag event reached another window for a second.
  - A row flicked out so fast that the Inspector did not draw between the press and the first move is not taken back by
    its own list over another component: let go there, nothing changes.
  - A foldout that Unity draws, in a component without Quetz attributes, refuses a row that rests on it, also near the
    row's own list.
  - In a list with a missing type, a reorder that shifts its slot still loses the data, as before ([K29](#k29)).
  - The path in the warning about a copy that differs counts the new element, so it can be one index too high.

### K39

**Long strings and lists over several targets** ([Spikes.md, SP15](Spikes.md#editor-facts-the-collections-rest-on)).

- **Unity's limit.** Over several objects Unity compares and lists an array only up to
  `SerializedObject.maxArraySizeForMultiEditing`, 64 by default, and a string is an array of its UTF-8 bytes. Past the
  limit two different strings of one length read as equal: the field showed the first target's text without `—`, and
  picking that text did not write it to the other targets. A list with more than 64 rows in every target read `Empty`,
  and `Set Collection Size` started at 0.
- **Quetz** raises the limit to 4,096 for every tree with several targets. The mixed look, the rows, the write and
  Unity's own controls inside the tree follow from that; no drawer compares strings itself.
- **Why not higher.** Unity compares every array again after each change. With two objects of 1,000 rows and 1,000 floats
  a change costs 11 ms on 6000.3 and 23 ms on 2022.3, against 1 and 2 ms before; a draw without a change costs the same
  as before. Without a limit, two objects with 1 MB of bytes and 10,000 rows took over a second per change. The longest
  list drawn in the production projects has 226 rows.
- **Limit.** A string or list longer than 4,096 still reads as described above.

### K40

**Attributes that follow the editor's mode** ([O20](#later-observations)).

- `HideInPlayMode` and `HideInEditorMode` decide visibility, `DisableInPlayMode` and `DisableInEditorMode` the member's own
  enabled state, exactly as `ShowIf` and `EnableIf` do ([K3](#k3)): a hidden member takes its decorators and messages with
  it, a disabled one greys its children, a list keeps the attribute to itself, and a class-level one applies to every
  member of that type and to every element of a list of it. The rows of a `TableList` ignore a class-level one, in Odin too.
- **When.** The mode is `Application.isPlaying`, read on every `Layout`. An inspector that stays open while the mode
  changes follows it at once. Odin leaves `DisableInEditorMode` members disabled there until the inspector is made again.
  This is not copied, and it does not show in Unity's Inspector window, which makes its editors again when the mode
  changes: there both tools unlock the member in play mode.
- **Order.** A member the mode hides does not evaluate its `ShowIf`, `HideIf`, `EnableIf` or `DisableIf`: they may name
  state that exists only in the other mode.
- **Getters.** The getter of a hidden `[ShowInInspector]` property still runs on every `Layout`, as under a false `ShowIf`
  and as in Odin. One that needs the other mode's state has to check for it: what it throws is logged once ([K3](#k3)).
- Two attributes that hide in both modes hide the member always, and two that disable in both disable it always.
- An object that only play mode creates is drawn by the same rules; nothing here depends on the asset or scene.

## Departures from Odin

**Accepted with the plan**, before the observations:

| Id | Quetz | Odin | Answer |
|---|---|---|---|
| A1 | No show/hide or foldout animation | Animates foldouts for 0.13 s | [Q12](#q12), [Q21](#q21) |
| A2 | Unity's standard object field and object selector | Its own field with pencil and picker buttons, and `— Conflict (<Type>)` for mixed values | [Q36](#q36) |
| A3 | `InvokeOnUndoRedo` handlers fire only when their own value changed | Every such handler fires on every undo and redo, even for an unrelated object | [Q15](#q15) |
| A4 | A Unity object field whose type has only a UI Toolkit drawer is an object field | Reserves a 19 px row for the UI Toolkit element: observed on 6000.3 for a Cinemachine 3 `NoiseSettings` field inside a managed reference (2026-12-11). A non-object type is hosted over a reserved row in the Inspector window and breaks a plain IMGUI host, see D6 | [Q26](#q26) |
| A5 | `OnValueChanged` runs in the same GUI event, right after `ApplyModifiedProperties` | Runs on the next draw | [Q15](#q15) |
| A6 | On a field with both a Unity decorator and a Unity attribute drawer, Quetz's messages are drawn above the `Header` that Unity draws | Not observed for an attribute drawer; on a leaf with a type-bound Unity drawer, decorators stay above messages | [Q05](#q05) |

**Accepted on 2026-12-08**, proposed from the answers above:

| Id | Quetz | Odin | Answer |
|---|---|---|---|
| D1 | An edited scalar is clamped to its bound every time; an edited vector has only the edited component clamped | Skips the clamp when the result equals the previous value; clamps the untouched vector components and not the edited one | [Q02](#q02) |
| D2 | `DelayedProperty` commits on Enter and on focus loss | Commits on Enter only; pending text survives focus loss and is usually committed by a later click, but is sometimes dropped | [Q25](#q25) |
| D3 | A drop on a non-empty list's header appends at the end with the Copy cursor, expanded or collapsed | Over the title: the None cursor, yet a synthetic drop on an expanded list appends (collapsed not checked). Over the right part: inserts at row 0, or at a stale index on a collapsed list | [Q30](#q30) |
| D4 | A managed-reference foldout stays clickable under every attribute that disables it: `EnableIf`, `DisableIf`, and since 2026-12-24 `DisableInPlayMode` and `DisableInEditorMode` | Locks it in its current state | [Q35](#q35) |
| D5 | Validation runs on every target and shows the first failing target's message | Runs `ValidateInput`, `Required` and `MinValue` on the first target only, on both Unity versions | [Q06](#q06), [Q34](#q34) |
| D6 | A non-object type with only a UI Toolkit drawer is drawn by Quetz's own drawers | Hosts the UI Toolkit element in the Inspector window; breaks a plain IMGUI host | [Q26](#q26) |
| D7 | Not carried over: the quaternion draw-mode switch and presets, `Customize Type`, `Resolve type conflict`, `Open in new inspector` | Offers them in the context menu | [Q24](#q24), [Q33](#q33) |
| D8 | A null element in a `CompletelyHidden` inline-editor list gets a visible object-field row. A null `CompletelyHidden` member that is not a list element draws nothing, as in Odin | Draws the element about 6 px high | [Q13](#q13), [L25](#l25) |
| D9 | A returning `CustomAddFunction` runs once on each target's own instance | Runs once per target, always on the first target's instance | [Q14](#q14) |
| D10 | With several targets, `EnumToggleButtons` show Unity's mixed state | Shows the first target's value with no mixed state | [Q20](#q20) |

**Accepted with the inspector core** (2026-12-10):

| Id | Quetz | Odin | Answer |
|---|---|---|---|
| D11 | Drawing a `LayerMask` never writes, also when the mask has bits on unnamed layers | Dirtied such masks on draw: a config of a production project, and the fixture prefab whose mask is `~0` | [K7](#k7) |
| ~~D12~~ | ~~For now, lists, arrays, managed references and `InlineEditor` members in an activated type are drawn by Unity's property field, with Quetz's visibility and label~~ | ~~Its own list, managed-reference and inline-editor drawers~~ | Retired on 2026-12-11: Quetz draws them itself ([L20](#l20)–[L29](#l29), [K26](#k26)–[K34](#k34)) |

**Accepted with the attribute drawers** (2026-12-10); D13 and D14 were proposed with the inspector core:

| Id | Quetz | Odin | Answer |
|---|---|---|---|
| D13 | A `Header` above a `[Min]` field or an `AnimationCurve` is drawn once | Draws it twice: blocks of 76 and 73 px in other production projects | [L4](#l4) |
| D14 | `HorizontalGroup`'s `MarginLeft` and `MarginRight` are ignored: on 6000.3 a (10, 10) row's two columns are 212.5 px wide, at 18 and 233.5 | Applies them: 28/202.5 and 243.5/202.5 on 6000.3, 28/201 and 242/201 on 2022.3. On 2022.3 the row then passes no left margin out and sits at 18/425 where Quetz's, like any plain row, is inset to 21/422. No project sets them | [L8](#l8) |
| D15 | `MinMaxSlider` is Unity's slider: dragging the bar between the thumbs moves both | A click left or right of the centre moves one thumb | [Q03](#q03) |
| D16 | An `InlineProperty` host over a `HorizontalGroup` of several columns stays inside the inspector: its row takes the 263 px value column, columns 85.67 wide | Lays the row out 333 px wide from x 183, past the inspector's edge, columns 109 wide. On 2022.3 the same row in an element of an inset list, 332 px wide, widens the element by 1 px | [L9](#l9), [L15](#l15), [L29](#l29) |

**Accepted with the collections**: D17–D23 on 2026-12-10, before they were built; D24 and D25 on 2026-12-11. D22 rests on
the observation with Odin's undo on ([O2](#odin-observations-for-collections)); an earlier reading of Odin without undo
had made it look unneeded. D19 refused every row of another list until 2026-12-13; it now names what differs.

| Id | Quetz | Odin | Answer |
|---|---|---|---|
| D17 | An empty array that shares its instance with another member, such as a C# `Array.Empty<T>()` initializer or an empty array Unity shares, is drawn as the ordinary empty list it is | Draws a collapsed 25 px reference box with no decorators or messages and zero margins | [L20](#l20), [L23](#l23) |
| D18 | A managed reference whose type no longer loads shows `Missing (<FieldType>)` and, below it, the warning box `Missing type <namespace.class>, <assembly>: kept as is until another type is picked.` Nothing is written, and the type picker stays | Draws a null reference, 18 px | [K29](#k29) |
| D19 | A row dragged to another list: values need the same element type; a sub-asset in its catalog's own file is copied, not moved; a list with `IsReadOnly`, `DraggableItems = false` or a structure of the project's own takes no row, nor does a list that cannot keep a scene object or already holds the sub-asset; with several objects each moves its own row; a prefab exchanges only copies with what is made from it or with it; a missing type's data is never shifted; the row lands at the gap shown, at the end on a header. The row stays where it is while it is dragged | Moves the row out of a catalog, into lists with `IsReadOnly`, `DraggableItems = false` or a custom add function, and between `[SerializeReference]` and value lists; it refuses other value types too. Loses data in some: the catalog's handler destroys the entry, a scene object is saved as none, the second selected object's row is lost. Draws the row at the pointer. Prefabs and missing types were not observed | [O19](#later-observations), [K38](#k38) |
| D20 | Not carried over, beyond D7: the vector presets of a row's menu, and `Change Type` on the header of a `[SerializeReference]` list | Offers them | [Q33](#q33) |
| D21 | A list row stays inside the inspector when its content is wider | Widens the row past the inspector's edge, in three production projects | [L21](#l21) |
| D22 | No undo step of Quetz's own around a void `CustomAddFunction` or a `CustomRemoveElementFunction`: the project's function owns the change | Records one around a custom remove, whose Ctrl+Z brings the entry the function destroyed back as a Missing reference; none around a void add | [O2](#odin-observations-for-collections), [K28](#k28) |
| D23 | A list whose structure belongs to the project refuses drops and `Paste Element`, its `Clear Collection` runs the remove function for each element, and its rows offer no Unity array-element items | Accepts a drop and `Paste Element` without the add function, so another file's entry lands in the list; clears without the remove function, orphaning every sub-asset; its own row menu has no Unity array-element items either | [O3, O8](#odin-observations-for-collections), [O10](#later-observations), [K28](#k28) |
| D24 | A `TableList` row of an element without members (an object, a string, a number) shows the element's value | Draws the row empty, with only the `×` | [L26](#l26) |
| D25 | Inside a `[SerializeReference]` value of a prefab instance or variant, an overridden member keeps Unity's bold label, blue bar and Revert, and the reference's record carries Unity's own override flag | Flags only a new or retyped reference | [L23](#l23), [K29](#k29) |

**Accepted with the parity round** (2026-12-11):

| Id | Quetz | Odin | Answer |
|---|---|---|---|
| D26 | Three layouts keep a residual of 1 to 3 px: a `Title` over a `HideLabel` `InlineProperty` that holds a list, as a MonoBehaviour's first root block, sits at 18/428; a `BoxGroup` after message boxes of fractional height is 176 px, its member with a two-line box 51; a vector with a two-line `MaxValue` box after such boxes is 57 px | 15/431; 175 and 50; 56 px | [L11](#l11), [L12](#l12) |
| ~~D27~~ | ~~The menu of a disabled list or managed-reference header has Unity's items only~~ | ~~Shows its own items, disabled~~ | Accepted in case it was needed, and not needed: Quetz shows its items there, disabled ([Q33](#q33)) |
| D28 | A void `CustomAddFunction` runs once on each target's own owner; a static one runs once | Runs it on the first target only | [O1](#odin-observations-for-collections), [K28](#k28) |

**Proposed on 2026-12-24**, with the attributes that follow the editor's mode. Quetz has combined conditions this way since
the inspector core ([K3](#k3)); what Odin does was not known until O20. No member on a recent branch of the four projects
has two conditions of one kind.

| Id | Quetz | Odin | Answer |
|---|---|---|---|
| D29 | Several visibility conditions on one member (`ShowIf`, `HideIf`, `HideInPlayMode`, `HideInEditorMode`) all count, in any order; so do several enabling ones | Uses the last one declared and ignores the others: `[ShowIf(no)] [ShowIf(yes)]` shows the member, `[ShowIf(yes)] [ShowIf(no)]` hides it. In play mode a last `DisableInEditorMode` leaves the decision to the attribute before it | [O20](#later-observations), [K3](#k3) |

## Checks left for a person

They need a real mouse, a native menu, play mode, a restart or another machine. Do them with the editor in front, on
in-memory copies or a throwaway branch.

The maintainers keep one checklist for a release outside this repository, because it names assets of production projects.
It merges the items below with the checks of [Spikes.md](Spikes.md) and [Migration.md](Migration.md#checks-left-for-a-person),
says which of them block a migration, and takes the results. An item leaves this list once its answer stands above.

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
   - Drag a row from one list to another, in one component, to another component and to another Inspector, with and without
     Control ([K38](#k38)): the cursors, Escape, a release over the Scene view and the Project window, the scrolling at the
     view's edge, the wheel during a reorder, a release on the next component's title bar, a closed list that opens under a
     resting row, Control pressed and let go without moving the mouse, and one Ctrl+Z. Also a quick flick out of the list, the
     wheel while the row is over another list, a row dragged right after a file was dragged in from the Project window, and
     two Inspectors docked side by side.
   - Drop an asset on the title of a non-empty list's header.
5. **Prefab Revert** ([Q15](#q15)). Revert an overridden field with `OnValueChanged` on a prefab instance.
6. **Popups** ([Q13](#q13), [Q17](#q17), [Q18](#q18)).
   - Pick a type with a single real click in the managed-reference selector.
   - Measure the final heights of a `ValueDropdown` with 5 and with 40 items, and of an `AssetSelector` tree.
7. **Light skin** ([Q05](#q05), [Q12](#q12)). Box and zebra colours.
8. **Designer machines** ([Q12](#q12)). Withdrawn on 2026-12-11: the defaults are the reference machine's.
9. **Saving after viewing** ([Q28](#q28)). On a throwaway branch, view an asset with a repairing drawer, save the project
   and check whether the file changed.
10. **Cinemachine 3** ([Q26](#q26)). Answered by a production golden master on 6000.3: departure
    [A4](#departures-from-odin).
11. **Other lanes.**
    - Repeat the answers that name the Unity 2022.3 lane on Unity 2022.3. Drawing is covered by the 2022.3 dumps; what
      Odin does while a value is edited is not.
    - Odin Validator is answered ([Q02](#q02), [O17, O18](#later-observations)).
12. **Inspector core.** In a project with Odin removed:
    - Right-click an overridden field that Quetz draws on a prefab instance, and Revert it.
    - Pick objects with the mouse in Unity's selector for an object field inside a `HorizontalGroup`, an
      `InlineProperty` and a composite.
    - Click a button with two objects selected.
    - Right-click a delayed field's value area: Unity's property menu should still open ([K6](#k6)).
    - Pick a layer on two objects whose masks have different unnamed bits ([K7](#k7)), and pick a value of a `[Flags]`
      enum: each should write once and fire `OnValueChanged` once.
    - Compare `Header`, `Space` and `[Min]` rows with Odin's, and a type Quetz does not draw with Unity's own inspector.
    - Run **Inspect All** and **Compare Odin and Quetz Dumps...** from the menu ([GoldenMaster.md](GoldenMaster.md#quetz-side)).
13. **Attribute drawers.** In a project with Odin removed, next to Odin's gallery pictures of the parity fixtures
    ([Baseline.md](Baseline.md)), on both skins:
    - Message boxes: fill, border, icon size and place, text placement, the `None` looks and a fault box ([K20](#k20)).
    - `Title` text, subtitle and line; the `BoxGroup` body, header band and centred label; `ButtonGroup` cells;
      `TitleGroup`.
    - `EnumToggleButtons` rows: button widths, the pressed and mixed looks, and a real click.
    - `SuffixLabel` beside the field and as an overlay; typing and scrolling in `MultiLineProperty` and `[TextArea]`.
    - `PreviewField` squares, `Left` and `Right`, with a `Sprite`, a `Texture2D`, a prefab and a `Material`; drag and drop
      onto them and ping.
    - `MinMaxSlider` field widths (40 px against Odin's about 39) and a real bar drag (D15).
    - `AssetsOnly` and `AssetSelector` refusing a scene object dragged onto them.
    - `ValueDropdown`: the closed look, the list's row height, separators and highlight, search from ten items, the
      keyboard, the `Null` texts and the script icon, a `Sprite` item's thumbnail.
    - `AssetSelector`: the `⋮` button and the object field next to Odin's, the selector tree in a real project (folders,
      indentation, scrolling), its search, the flat list of `FlattenTreeView`, and a list for a component type.
    - The flags enum menu, now answered through the popup route of [K23](#k23); a pick in Unity's object selector on
      2022.3.
    - Switch the editor theme in Preferences with these drawers in view: the message icons, the `ValueDropdown` script
      icon, the toolbar `+` and the text styles should follow without a domain reload ([K25](#k25)).
14. **Culture** ([K19](#k19)). Answered by script ([O14](#later-observations)): both follow the current culture.
15. **Collections.** In a project with Odin removed, next to Odin's gallery pictures of the collection fixtures, on both
    skins:
    - Right-click a list header, a row, a row of a list whose structure belongs to the project, a managed-reference
      header and an object field ([Q33](#q33)). Under Odin, check whether a real right-click on a row adds Unity's
      `Duplicate Array Element` and `Delete Array Element` ([O8](#odin-observations-for-collections)).
    - Drag with the mouse: reorder rows, drag assets in, drop on the title of a non-empty list's header and of a
      collapsed one, and drag rows to other lists (item 4). Under Odin, drag a sub-asset of another catalog onto a
      list with a void `CustomAddFunction` ([O3](#odin-observations-for-collections)).
    - Pick a type with one real click in the type popup, search it, pick `None`, close it with Escape; open it from
      `Change Type`, also on a reference under `HideReferenceObjectPicker` ([Q13](#q13), [Q37](#q37)). Pick an entry with
      the mouse in a catalog's two-type title-bar dropdown.
    - The look of the list header (border, count, `+`, paging `◄ [1] / 2 ►`, the one-page toggle, search field), the rows
      (zebra, `ElementColor`, `≡`, `×`) and the header box 15 px in at indent 1; the managed-reference header (class icon,
      `None`, the conflict dash, `Missing` with its box, the reference box of an alias); the `Boxed` box, its header
      band, the foldout arrows and the label width inside a box; a table's borders, zebra, header band, `×` and cell
      insets ([Q12](#q12)).
    - Type in a search field, use the paging buttons and the one-page toggle, and the `Set Collection Size` window with Return and
      Escape; press the Duplicate and Delete shortcuts on a focused row.
    - Drag a table's column divider, right-click its column header, type in a cell and use a cell's object picker.
    - Restart the editor with lists and elements expanded ([Q31](#q31)).
    - A custom editor drawn inline, a self-referencing inline editor's header, and the prefab bold of an inline header
      label.
    - On a catalog whose handler destroys removed entries, `×` then Ctrl+Z, and the same under Odin ([K27](#k27)).
    - A prefab variant whose component holds `[SerializeReference]` values: open it in the Inspector, override a member
      inside a value and revert it from the field's menu ([D25](#departures-from-odin)).
16. **Parity round.** In a project with Odin removed:
    - Copy and Paste Element by a real right-click ([K35](#k35)): `Copy` on an int row, on a struct row outside its fields
      and on a managed-reference row; `Paste Element` on the header; one Ctrl+Z; disabled on a list whose structure belongs
      to the project. Under Odin, where the real menus offer `Copy`.
    - A right-click on a disabled list header and on a disabled managed reference: Unity's Copy and Paste and Quetz's items,
      all disabled ([Q33](#q33)).
    - The table's toggle and `Draw as table` ([K36](#k36)), next to Odin's.
    - A `BoundsInt` closed and open, with the prefab bar on one changed component ([L30](#l30)).
    - Two selected objects of a type with a single-object editor ([K37](#k37)), and whether the Inspector adds its own note
      above Unity's default inspector.
    - With the keyboard in a list's page or search field, the Duplicate and Delete shortcuts leave the list alone
      ([Q15](#q15)).
    - Two Inspectors, one locked, on a catalog whose handler watches its children: Unity's Duplicate on a row runs the
      handler once ([K26](#k26)).

## Fixture gaps

Additions that would close the open parts above:

- **Attributes on members ([Q01](#q01), [Q07](#q07), [Q08](#q08)).**
  - `PropertyOrder` ties across inheritance.
  - `[field: HideIf]`.
  - `InspectorName` on a `[ShowInInspector]` property.
- **Lists ([Q11](#q11), [Q13](#q13), [Q14](#q14), [L28](#l28)).** The collection fixtures of 2026-12-11 closed the
  table over 15 rows, the void `CustomAddFunction` and the struct candidate of a `[SerializeReference]` field (Unity
  cannot hold a struct there). Still open:
  - An inline-editor list in Boxed or Foldout mode with `ListElementLabelName`, compared with Odin.
  - A field initializer on `NoDefaultConstructor`.
  - A last element sharing a sub-reference, copied by Odin.
  - A list that is hidden and is the first list of its object.
  - A list of `char` and a list of a closed generic class, for `Paste Element` ([K35](#k35)).
  - A list in a `HorizontalGroup` column (its handles and buttons work, its layout was never compared with Odin); a table
    below indent 0, in a group column, with a `SuffixLabel`, or of `[SerializeReference]` elements.
  - A managed-reference alias ([K29](#k29)) that is a labelled member, whose first slot's path runs through a group, or
    that only some targets hold.
- **Other members ([Q17](#q17), [Q22](#q22), [Q26](#q26)).**
  - A deterministic, sorted sprite list for `ValueDropdown`.
  - A component fixture with runtime `[ShowInInspector]` values.
  - A UI Toolkit-only drawer of a non-object type nested in a composite and in a list.
- **Inline editors ([Q21](#q21)).**
  - `DrawHeader = true`.
  - Full-editor and preview modes.
- **Attribute drawers.** The 2026-12-10 fixtures answered the validation gaps above (coupled bounds in both orders,
  `MinValue` before `ValidateInput`, wrapping messages, second-target pairs, a `Header` with `Range` and a message), a
  flattened `AssetSelector` and a default `PreviewField`. Not settled by any dump yet:
  - `TitleGroup` or `BoxGroup` as the first root block; a `Large` button in a `ButtonGroup`; a `BoxGroup` in a
    `HorizontalGroup` column; a `ButtonGroup` whose path also holds a field or a subgroup ([K4](#k4)).
  - The text inset of Odin's `[TextArea]` drawer: every fixture text has the same line count over the plausible widths
    ([L17](#l17)).
  - `LabelWidth` in a column or on a vector; a standalone `VerticalGroup`; a `Header` in a column on the first root
    block.
  - A `$` or `@` message that yields null; the `Required` and `ValidateInput` default texts on a member with
    `LabelText` ([K19](#k19)).
  - How Odin shows a text it cannot evaluate ([K3](#k3)).
  - Messages of more than two lines on 2022.3.
  - A `Title` on an `InlineProperty` `HideLabel` member that holds a list, as a MonoBehaviour's first root block: one
    production sample, departure [D26](#departures-from-odin); the forms with only one of the two traits match.
  - A `BoxGroup` after fractional message boxes: whether a group restarts the fraction at its own rounded origin, and
    a `HorizontalGroup` row whose columns end on different fractions ([L11](#l11)). One production sample, departure
    [D26](#departures-from-odin).
  - A `ValueDropdown` on a composite or vector member, and an `@` condition that returns neither a bool nor a value
    [Q04](#q04) covers.
