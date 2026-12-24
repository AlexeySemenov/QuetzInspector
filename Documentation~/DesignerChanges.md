# What changes for designers: <project>

> A template. Copy it into the project's documents when the project moves from Odin Inspector to Quetz Inspector, fill in
> the parts in angle brackets, delete what does not apply, and keep it next to the migration report the wizard writes
> (`Docs/quetz-migration.md`). Everything above the line "Project specifics" holds for every project; the departures are
> those of the package version named below, from [Decisions.md](Decisions.md#departures-from-odin).

- Package: Quetz Inspector `<version>`, installed `<date>`.
- Migration report: `Docs/quetz-migration.md`.
- Contact for inspector problems in the first week: `<person>`.

## In short

Your data did not change. The wizard rewrote only C# files, removed Odin's folder and its defines, and checked that every
reference in every asset, prefab and scene resolves exactly as before. Inspectors look and behave as with Odin, apart from
the points below. If something looks wrong, do not work around it in the data: tell `<person>`, with the asset and a
screenshot.

## What looks or behaves differently

### Everywhere

- **No animations.** `ShowIf`/`HideIf`, foldouts of lists and nested objects, and the opening of inline editors appear and
  disappear at once (A1).
- **Object fields are Unity's.** The round field with the pencil and the picker buttons is gone; the object selector was
  already Unity's (A2). With several objects selected, a mixed value shows Unity's dash instead of `— Conflict (<Type>)`.
- **Types without inspector attributes get Unity's own inspector.** Quetz draws only types that use its attributes, a
  project drawer, or `[SerializeReference]`. Every other type looks exactly as in a project without Odin: lists say
  "Element 0", and `+` copies the last element.
- **Context menus are shorter.** The quaternion draw modes and presets, *Customize Type*, *Resolve type conflict* and
  *Open in new inspector* are gone (D7).
- **The Odin Localization Editor window is gone.** Use Unity's Localization Tables window.
- **Odin Validator's messages are gone** (only for a project that had it). Quetz draws the messages of the inspector
  attributes, but not Validator's own, such as the error under a reference to a deleted asset. Such a field reads
  `Missing`.

### Editing values

- **Bounds clamp the edited value every time** (`MinValue`, `MaxValue`); on a vector only the component you edited is
  clamped (D1). Values outside the bounds are never changed just by looking at them.
- **Delayed fields commit on Enter and when you click elsewhere** (D2). With Odin, text typed into a delayed field was
  sometimes lost when you clicked away.
- **`OnValueChanged` code runs at once**, in the same click, not on the next redraw (A5). Undo and redo run it only when
  the value itself changed (A3).
- **Several objects selected:** validation shows the message of the first object that fails, checked on every object
  (D5); toggle buttons of an enum show Unity's mixed state (D10); a custom add function runs once per object on that
  object's own list, also when it adds the entry itself (D9, D28).

### Lists and references

- To copy an element, right-click its row and choose *Copy*, then right-click the list's header and choose *Paste
  Element*. It adds the copy at the end.
- Dropping an asset on a list header always appends it at the end (D3).
- A row dragged by its handle onto another list moves there; hold Ctrl when you let go to copy it. It works between
  components and between Inspector windows, and one Ctrl+Z restores both lists (D19). What to know:
  - the line shows where the row will land; on another list's header, or on a closed list, it goes to the end, and a
    frame around the header shows that; on the header of its own open list it goes above the first row shown;
  - rest the row on the title of a closed list for a moment and the list opens, so that you can aim between its rows;
  - the forbidden cursor means that no list there takes the row: it has another type, is read-only, filtered, shown as
    a table, or managed by the project's code; let go there, or press Escape, and nothing changes;
  - an entry of a catalog that keeps its entries in its own file stays in the catalog, and the other list gets a link
    to the same entry, not a duplicate (another catalog may make its own copy of it);
  - between a prefab and its instance, its variant or a prefab that contains it, a row can only be copied, with Ctrl;
  - a list takes only rows of its own type, and a scene object does not go into an asset;
  - a list that holds a *Missing* reference takes no rows, and that row cannot leave it, because its data would be
    lost;
  - types without inspector attributes show Unity's lists, which neither give nor take such a row.
- A managed-reference foldout stays clickable when the field is disabled, also when play mode disables it (D4).
- An empty element in a list whose elements are drawn completely hidden gets a visible object-field row (D8).
- An empty list that the code shares with another field (an `Array.Empty` default, for example) looks like any other
  empty list, not like Odin's grey reference box (D17).
- A managed reference whose class was renamed or deleted reads *Missing (<type>)*, with a warning box naming the class
  that is gone. Its data stays as it was until you pick another type (D18).
- The right-click menu of a `[SerializeReference]` list's header has no *Change Type*, and vector rows offer no presets
  (D20).
- A list row whose content is wider than the inspector stays inside the inspector instead of running past its edge (D21).
- Lists whose add and remove buttons run the project's own code (catalogs that create and delete their entries
  themselves): Undo does not undo such an add or remove, because the project code owns it (D22). These lists refuse
  dropped assets and *Paste Element*, *Clear Collection* removes the entries one by one through the project code, and
  their rows have no *Duplicate* or *Delete Array Element* items (D23).
- A table whose elements are plain objects, texts or numbers shows each value in its row; Odin left those rows empty
  (D24).
- In prefab instances and variants, a field inside a `[SerializeReference]` object that you changed shows bold, with the
  blue bar and Revert, like any other overridden field (D25).

### Layout

- A `Header` above a `[Min]` field or an animation curve appears once, not twice (D13).
- `HorizontalGroup` margins are ignored (D14); no project sets them.
- `MinMaxSlider` is Unity's slider: dragging the bar between the thumbs moves both (D15).
- An inline property over a multi-column row stays inside the inspector instead of running past its edge (D16).
- A few blocks sit 1 to 3 px away from where Odin put them (D26).
- A rarely seen case: on a field with both a Unity decorator and a Unity attribute drawer, Quetz's messages sit above the
  header (A6).

---

## Project specifics

### Types that look different

<Paste the table from **Tools ▸ Quetz ▸ Activation Report ▸ Export Markdown...**: the types Odin drew that Quetz leaves
to Unity's inspector, the attributes that no longer do anything, and the members with a departure.>

### Repairs you may see once

<List the project drawers that repair data while drawing, from the migration report (Inspect All, "expected heals"): the
first time such an asset is shown it is marked changed, and saving it writes the repaired value, as Odin did.>

### Checked with the team

| Area | Checked by | Date | Result |
|---|---|---|---|
| Catalogs: add, remove, rename an entry; ids | | | |
| `[SerializeReference]` lists: `+`, change type, remove | | | |
| Right-click menus on lists, rows and fields | | | |
| Undo and redo after edits in lists and nested objects | | | |
| Prefab variants: override, revert, apply | | | |
| Several objects selected: edit, validation messages | | | |
| Paging and search in long lists | | | |
| Foldouts after an editor restart | | | |
| Buttons in play mode | | | |
| <project areas> | | | |

### Known open points

<What the team found during the check that is not fixed yet, with who owns it.>
