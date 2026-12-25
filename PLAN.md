# RaiderLite — C# port of the RomRaider ECU map editor

Goal: a Windows ECU calibration editor that reads RomRaider XML definitions,
opens/saves raw binary images, and edits tables. Editing only: no logger,
no log analysis, no graphs or 3D plots.

Reference source: `C:\Users\donour\source\RomRaider` (Java/Swing).
Test material: `C:\Users\donour\source\Lotus-T4e\lotusecu-tools\romraider-defs`
plus the `calrom.bin` dumps in `lotusecu-tools\dump`.

## Terminology

RomRaider's table types, all supported:

| RomRaider type | What it is                          | Shown as                         |
|----------------|-------------------------------------|----------------------------------|
| `1D`           | scalar or plain array               | one row of cells                 |
| `2D`           | one axis + data (a curve)           | axis row above the data row      |
| `3D`           | X axis × Y axis grid (a map)        | grid: X axis on top, Y on left   |
| `Switch`       | byte patterns picked by name        | check boxes                      |
| `BitwiseSwitch`| named single bits                   | check boxes                      |

Axes can be `X Axis` / `Y Axis` (read from the ROM) or `Static X Axis` /
`Static Y Axis` (text labels from `<data>` elements).

## Solution layout

```
RaiderLite.slnx
├─ RaiderLite.Core/     class library: no UI dependencies
│   ├─ Expressions/     JEP-compatible expression parser/evaluator
│   ├─ Model/           Rom, RomId, Scale, Table*, DataCell, PresetManager
│   ├─ Definitions/     XML definition loader (DOMRomUnmarshaller + TableScaleUnmarshaller port)
│   ├─ Checksums/       ChecksumManager + STD/ALT/ALT2/BYTEXOR/COPY/E38PCM/MOTRONIC*, Subaru "Checksum Fix"
│   └─ Clipboard/       RomRaider-compatible copy/paste text formats ([Table1D]/[Table2D]/[Table3D]/[Selection1D]/[Selection3D])
├─ RaiderLite/          WinForms app (MDI)
│   ├─ MainForm         menus, ROM/table tree with filter, table toolbar, status bar
│   ├─ TableEditorForm  base of the windows that edit tables: the edit commands, undo steps, ribbon
│   ├─ TableForm        MDI child per open table: grid, preset/switch panel, description
│   ├─ TableGrid        DataGridView subclass with a table's cells
│   ├─ SectionForm      MDI child with every table of a category, drawn by SectionView
│   ├─ CellDisplay      a cell's text, heat-map colour and changed border, for both kinds of window
│   ├─ DefinitionManagerForm, SettingsForm, RomPropertiesForm, CompareForm
│   └─ AppSettings      JSON settings in %APPDATA%\RaiderLite
├─ RaiderLite.Tests/    xUnit: expressions, byte codec, definition parsing against the
│                       real Lotus defs, load/edit/save round-trips against the real bins
├─ Installer/           WiX 6 MSI (Package.wxs) harvesting a framework-dependent Release publish
└─ Directory.Build.props  product version shared by the app and the installer
```

## Behaviour to replicate (from the RomRaider source)

### Definition parsing
- `<roms>` → `<rom base="...">` inheritance chains (base parsed first, child overlays; loop detection).
- `<romid>`: xmlid, internalidaddress/internalidstring (ASCII or `0x` hex bytes; `force` with address -1),
  filesize (`b`/`kb`/`mb`), `noRamOffset`, `offset`, memmodel `endian=` override, the rest as display info.
- RAM offset = filesize − actual file length, unless `noRamOffset`; `beforeram="true"` tables ignore it.
- Tables merge by name across the chain; `base="other table"` copies a table; `omit="true"` removes it.
- A table that has no `storageaddress` anywhere in the chain is not created (as in RomRaider).
- Attributes: type, storagetype (`uint8/16/32`, `int8/16/32`, `float`, `movi20`, `movi20s`), endian,
  storageaddress (hex, `0x` optional), sizex/sizey, flipx/flipy/swapxy, skipCells, mask, dataLayout
  (`bosch_subtract`), userlevel, locked, logparam (kept, unused), category (`//` = sub-category), description.
- `<scaling>` (multiple per table, keyed by category), `<scalingbase>` + `base=` inheritance,
  expression/to_byte/format/units/fine+coarse increment/min/max. Scale round-trip validation warning.
- `<state name data>` for switches, `<bit name position>` for bitwise switches, `<data>` for static axes,
  `<description>` element, `<checksum type=... />`.
- XInclude is deliberately not supported: a definition containing `xi:include` is rejected with an error
  (an include could read any file, or reach a `\\host\share` path and leak the Windows login hash).

### Binary codec
- Big/little endian, signed/unsigned 8/16/32, IEEE float (RomRaider's legacy float-endian quirk),
  MOVI20/MOVI20S, bit masks (read shifted, write only bits inside the mask), Bosch-subtract layout,
  3D cell ordering with swapxy/flipx/flipy/skipCells.
- Cells write through to the image immediately; cells sharing an address are kept in sync.
- Value clamping to the storage type's range.

### Editing (table window + table toolbar)
- Select cells (mouse drag, shift/ctrl, keyboard). Type a number → "set value" box → Enter applies to selection.
- Increment/decrement fine & coarse (`+ _ [ ] Ctrl+↑↓ Ctrl+Shift+↑↓`), multiply by the value box (`*`, Ctrl+Enter) or by the ribbon's kept factor (Ctrl+M).
- Interpolate (Shift+I), vertical (Shift+V), horizontal (Shift+H), axis-aware like RomRaider.
- Real↔raw via expression / to_byte; approximation search when to_byte is missing.
- Scale selector per table (switches axes to the same category when possible).
- Copy selection / copy table / paste in RomRaider's clipboard formats (interoperable with RomRaider and Excel).
- Undo selected, undo all (back to revert point), set revert point. Plus a real Ctrl+Z undo stack.
- Heat-map colouring (min→max HSB blend), red/blue borders for increased/decreased cells,
  warning colour for out-of-range values, static axis labels.
- Switch / bitwise-switch / preset check boxes with description.
- Compare a table against another open ROM's table or against its original values (absolute or %).
- User level (1–5): tables above the level are read-only and optionally hidden.

### Application
- Open one or more images; definition auto-detected by internal ID across the configured definition files;
  if none match, let the user pick a definition and force-load.
- Save / Save As (checksums updated on save), close with unsaved-changes prompt, recent files.
- ROM tree: ROM → categories → tables, filter box, double-click to open.
- ROM properties (romid info), table properties (address, storage, scale…).
- Definition manager (add/remove/reorder definition files), settings dialog.

## Phases
1. Core model + expression engine + definition loader + codec, with tests against real defs/bins. — done
2. WinForms editor: tree, table windows, toolbar, editing ops, clipboard, open/save. — done
3. Checksums, compare, undo stack, properties dialogs, settings/definition manager. — done (first pass)

## Status / notes
- `dotnet test` runs 434 tests, all self-contained (inline definitions and synthetic images), so they
  run the same locally and on GitHub Actions.
- Settings live in `%APPDATA%\RaiderLite\settings.json`; `RAIDERLITE_SETTINGS` overrides the path. A setting
  that isn't valid gets its default (`TolerantJson`), and the file as it was is kept as `settings.damaged.json`.
- No `Nullable<T>` and no `!` in the app and Core: "none" is a named value (`Revision.NoParent`,
  `Rectangle.Empty`) or a `Try…` method. `string?` and other nullable references stay, for the compiler's checks.
- Image paths passed on the command line (or dropped on the window) are opened.
- Deliberate deviations from RomRaider (bug fixes): a `<scaling base=...>` without `to_byte` keeps the
  base's to_byte; the table-name address lookup isn't applied to axes; masked writes honour little-endian;
  the approximation search returns its best match; preset values handle 32-bit/signed data; an
  unparsable to_byte falls back to approximation instead of failing.
- Rescale Axis (not in RomRaider; Edit menu of a table window, or Rescale Axis on the ribbon):
  new breakpoints for one axis of a curve or map (stretch from the first breakpoint, even spacing,
  or typed), with the data resampled so ECU-style lookups (linear between breakpoints, clamped at
  the ends) give the same values at every new breakpoint. Beyond the old range the edge values are
  held (the ECU behaves as before) or the end slopes extrapolated. Repeated breakpoints (padding,
  steps) are kept. The dialog previews the stored axis and the largest change of any lookup within
  the old range; one undo step. Code: `RaiderLite.Core/Model/AxisRescaler.cs`.
- Set CRC (not in RomRaider; Tools menu): makes an image's CRC-16/ARC a chosen value by solving for
  two adjacent bytes, picked from the tables named "unused" or typed. A Lotus calibration's CRC
  covers 0x20 up to the stored CRC, found from the "cvn", "CRC stored" or "unlock magic" table;
  other images use the whole file. The bytes needn't belong to a table: `Rom.WriteBytes` writes
  and records them for undo. Code: `RaiderLite.Core/Checksums/CrcSetter.cs`, `Crc16.cs`.
- Section windows (not in RomRaider; Enter on a category in the table list, or Ctrl+E): every table
  of a category on one page, which can hold hundreds. `SectionView` is one drawn control rather
  than a grid per table, so it opens quickly and a selection can span tables. It keeps its own
  selection and lends it to a table only for an edit (`Table.WithSelection`), because the model's
  selection and compare state belong to the table's own window. Hidden tables (filtered out or in a
  closed group) are dropped from the selection. Placement: `RaiderLite.Core/Layout/SectionLayout.cs`
  (tested in `SectionLayoutTests`). No graphs or comparing with another image there.
- Window menu (replaces the stock MDI Cascade/Tile, which gave every window the same size):
  each layout starts from every table's fitted size (`TableForm.FittedWindowSize`). Arrange
  tries rows, side by side, stacked, grids, columns of stacked windows and "largest on the left",
  and keeps the one showing the most of the tables; Tile Side by Side / Tile Stacked give each
  table a column / row as wide / tall as it needs (shrunk in proportion when they don't fit);
  Cascade offsets windows at their own sizes. Single-value windows keep their fixed size. Code:
  `RaiderLite.Core/Layout/WindowArrangement.cs` (tested in `WindowArrangementTests`).
- Help (Help menu, F1): one Markdown page per topic in `RaiderLite/Help/NN-id.md`, embedded in
  the app; the number orders the contents and `id` names the page in links (`[text](id#anchor)`).
  `RaiderLite.Core/Help` parses the small Markdown subset it uses (headings, lists, tables, notes,
  code, bold, inline code, links); `HelpRtf` renders a page as RTF and `HelpForm` shows it with
  contents, search and back/forward. F1 picks the page from the focus (`MainForm.HelpContext`,
  `TableForm.HelpTopic`); dialogs set `DialogBase.HelpTopic`, which also shows the title bar's ?
  button. `HelpTests` checks that every link and every page the app opens exists.
- Known definition defect: `T4E090_defs.xml`, table "inj: afr base", Lambda scaling has
  `to_byte="((x14.6)-5)*20"` (missing `*`). RaiderLite warns and approximates.

## Releasing
1. Bump `<Version>` in `Directory.Build.props`. Windows Installer only compares the first three
   fields, so change major, minor or patch.
2. `dotnet build Installer -c Release` (or a Release build of the solution; Debug builds skip the
   installer). Output: `Installer\bin\Release\RaiderLite-<version>-x64.msi`. Copy released MSIs
   elsewhere: the next build deletes the previous one.

The MSI installs per-machine to `Program Files\RaiderLite` with a Start menu shortcut and needs the
.NET 10 Desktop Runtime (the app itself prompts with a download link if it is missing). Running a
newer MSI upgrades in place: the old version is removed inside the same transaction, so a failure
restores it. An older MSI refuses to install over a newer one; a rebuilt MSI with the same version
replaces the installed one. Settings in `%APPDATA%\RaiderLite` are never touched. Never change the
`UpgradeCode` in `Package.wxs`. No network updates, by design.

## Possible next steps
- Table search by description, per-table "favourites".
- Remember open tables per image; window positions.
- XDF import (RomRaider's conversion layer) if ever needed.

Out of scope: logger, dyno, RAM tune, XDF/VDF conversion layers, live data overlay, dataflow simulations.
