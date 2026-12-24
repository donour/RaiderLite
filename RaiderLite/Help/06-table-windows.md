# Table windows

Each open table has its own window in the main window's table area. A window shows the table's
name, its axes, a grid of values and the scaling in use. The first time you open a table, its
window is sized to show the whole table. After that, it opens where you last left it.

## Reading a table

| Kind | How it's shown |
|---|---|
| **Single value** | A small window with the value between **−** and **+** buttons, and its units. |
| **Array (1D)** | One row of cells. |
| **Curve (2D)** | The axis values in a row above the data. |
| **Map (3D)** | A grid of data, with the X axis along the top and the Y axis down the left. |
| **Switch** | A list of named settings to choose from (see [Switches and presets](#switches)). |

- The captions beside the axes and under the data give their names and units. If there's more
  than one scaling, click a caption to choose another (see [Scalings](scalings)).
- Hover over the table's name to read its description.
- The status bar shows the current cell's axis values, value, raw value and address. If several
  cells are selected, it also shows their minimum, maximum and average.
- If the table can't be edited, the caption under the data says why: for example, it's locked by
  the definition, it needs a higher user level, or its image is a locked revision.

## Cell colours

| Colour | Meaning |
|---|---|
| Background shading | Where the value sits between the table's smallest (**Min** colour) and largest (**Max** colour) values. |
| **Axis** colour | Axis cells, unless **Colour axis cells** is ticked in Settings. |
| Red border | The value has increased since the image was opened (or since the revert point). |
| Blue border | The value has decreased. |
| **Warning** colour | The stored value is outside the range its storage type can hold (if **Highlight values outside the storage range** is ticked in Settings). |
| **Selection** colour | The selected cells. |

While a table is being compared, the shading shows the differences instead, and cells that are
the same are grey (see [Comparing](comparing)). You can change every colour in
[Settings](settings), which also has a colour-blind friendly set.

## The window's menus

| Menu | Commands |
|---|---|
| **Table** | Table Properties, Open Section, Close. |
| **Edit** | Undo, Redo, Undo Selected Changes, Undo All Changes, Set Revert Point, Copy Selection, Copy Table, Paste, the three Interpolate commands, Rescale Axis and Select All Data. See [Editing values](editing). |
| **Compare** | Compares the table with its original values or with the same table in another image. See [Comparing](comparing). |
| **View** | Graph (Ctrl+G), and Fit Window to Table. |

A single-value window has no menu bar. Right-click it for Undo, Redo, Revert to Original, Set
Revert Point, Copy Value, Table Properties, Open Section and Close.

## Single values

Click the value and type a new one, then press **Enter** to set it or **Esc** to cancel. **Up**
and **Down** step the value by the fine step, and **Shift+Up**, **Shift+Down**, **Page Up** and
**Page Down** step it by the coarse step. The **−** and **+** buttons step it by the fine step,
or by the coarse step with **Shift+click**. The ribbon's step, **Multiply**
and **Value** boxes work on it too.

## Switches and presets {#switches}

A switch table stores one of several byte patterns, each with a name, such as "Enabled" and
"Disabled". Its window lists the names, and the one stored in the image is marked. Click another
name to store its pattern. A bit switch lists named single bits, each of which can be set or
cleared on its own. Hover over a name to see its data or bit. Below the list are the address and
the bytes stored there; if they match none of the patterns, none is marked and "(no state
matches)" is added.

Some ordinary tables also have **presets**: named sets of values listed below the grid. Click a
preset to apply it.

## Editing a whole section {#sections}

A section window shows every table of a category on one page, so you can edit them without
opening each one. To open it, do one of these:

- In the table list, select a category and press **Enter**, or right-click it and choose **Open
  Section**.
- In a table window, press **Ctrl+E** or choose **Table > Open Section**.

Single values and switches come first, in columns, then curves, then maps. Tables of a
sub-category have headings of their own. Names are shown without the category's name when they
all start with it; hover over a name to see all of it, with the table's address and description.

- Click a value, or a cell of a curve or map, and type to change it. **Enter** sets it and moves
  down. **Tab** goes to the next value, and the arrow keys move from table to table.
- Click a switch to choose its state. With the keyboard, press **Enter** or **F4** on it.
- The selection can span tables: drag or **Shift+click** down a list of single values, or
  **Ctrl+click** cells anywhere. An edit then changes all of them, as one undo step. The coarse
  and fine steps are each table's own.
- Click a curve's or map's name to select its data. Double-click any name to open that table's
  own window; both windows show the same values.
- Click the units or an axis name to choose another scaling.
- Click a heading to close or open its group. The box at the top (**Ctrl+F**) shows only the
  tables whose names contain what you type. Tables that are hidden are never edited.
- **Changes** on the ribbon shows how far each value is from its original.
- Right-click a table for its properties, scalings and presets, and to copy, paste or revert.

The window fills the table area. Double-click its title bar to make it smaller, and again to
fill the area. [Graphs](graphs) and [comparing](comparing) with another image are only in table
windows.

## Arranging windows

- Double-click a table window's title bar, or choose **View > Fit Window to Table**, to size the
  window to its table.
- **Esc** closes the active window.
- The **Window** menu arranges every open table window (section windows stay behind them). Each
  layout starts from each table's fitted size:

| Command | Layout |
|---|---|
| **Arrange** | Tries several layouts and keeps the one that shows the most of the tables. |
| **Tile Side by Side** | One column per table, each as wide as its table needs. |
| **Tile Stacked** | One row per table, each as tall as its table needs. |
| **Cascade** | Overlapping windows, each at its own size. |
| **Close All Tables** | Closes every table and section window. |

The **Window** menu also lists the open table windows, so you can switch to one.
