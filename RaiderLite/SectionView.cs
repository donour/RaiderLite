using System.ComponentModel;
using RaiderLite.Core.Layout;
using RaiderLite.Core.Model;

namespace RaiderLite;

/// <summary>
/// Shows and edits the tables of a section on one scrolling page: single values and switches as
/// lines in columns, then curves, then maps, packed as tightly as the width allows. It is one drawn
/// control, not a grid per table, so a section of hundreds of tables opens and scrolls quickly and
/// a selection can span tables. The selection is this view's own: tables only see it during an
/// edit (<see cref="Table.WithSelection"/>), as their own windows have selections too.
/// </summary>
public sealed class SectionView : ScrollableControl
{
    private static readonly Color HeadingBack = Color.FromArgb(230, 234, 240);
    private static readonly Color HeadingColor = Color.FromArgb(50, 54, 62);
    private static readonly Color CaptionColor = Color.FromArgb(96, 100, 108);
    private static readonly Color StripeColor = Color.FromArgb(246, 247, 250);
    private static readonly Color FrameColor = Color.FromArgb(90, 90, 90);
    private static readonly Color UnchangedColor = Color.FromArgb(160, 160, 160);

    private const TextFormatFlags TextFlags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
        TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;

    /// <summary>Units or an axis name beside a table's title; clicking it changes that scaling.</summary>
    private sealed class Caption(Table table, string text)
    {
        public Table Table { get; } = table;
        public string Text { get; } = text;
        public int Width { get; } = MeasureText(text, UiFonts.Regular);
        public Rectangle Bounds { get; set; }
    }

    /// <summary>One table on the page. Rectangles are in page coordinates (not scrolled).</summary>
    private sealed class Item(Table table, CellDisplay display)
    {
        public Table Table { get; } = table;
        public CellDisplay Display { get; } = display;
        public TableShape Shape { get; } = table.Shape;
        public GridCell[,] Cells { get; } = table.Shape switch
        {
            TableShape.Switch => new GridCell[1, 1],
            TableShape.Scalar => new[,] { { new GridCell(CellRole.Data, table.DataCells.First()) } },
            _ => CellDisplay.Layout(table),
        };
        public int Rows => Cells.GetLength(0);
        public int Columns => Cells.GetLength(1);
        public bool IsSwitch => Shape == TableShape.Switch;
        /// <summary>A single value or switch: a name and a field, on one line of a list.</summary>
        public bool IsLine => Shape is TableShape.Switch or TableShape.Scalar;
        /// <summary>Whether the first column is a Y axis. Such a grid is never split over several lines.</summary>
        public bool HasYAxis => !IsLine && Table is Table3D;

        public string Label { get; set; } = "";
        public string SubCategory { get; set; } = "";
        public bool Measured { get; set; }
        public int LabelWidth { get; set; }
        public int CellWidth { get; set; }
        public int YAxisWidth { get; set; }
        /// <summary>The units, then the axes.</summary>
        public List<Caption> Captions { get; } = [];

        public Rectangle Bounds { get; set; }
        public Rectangle LabelBounds { get; set; }
        /// <summary>The cells, or the field of a line.</summary>
        public Rectangle Grid { get; set; }
        /// <summary>Columns of a curve on each line of cells.</summary>
        public int PerLine { get; set; } = 1;
        public bool Striped { get; set; }
    }

    private sealed class Heading(string key, string text, IReadOnlyList<Item> items)
    {
        public string Key { get; } = key;
        public string Text { get; } = text;
        public IReadOnlyList<Item> Items { get; } = items;
        public Rectangle Bounds { get; set; }
    }

    private sealed record Position(Item Item, int Row, int Column)
    {
        public GridCell Cell => Item.Cells[Row, Column];
        /// <summary>Whether the cursor can be here: on a value or a switch, but not a label.</summary>
        public bool IsStop => Item.IsSwitch || Cell.Cell is { IsStatic: false };
    }

    /// <summary>What is at a point of the page.</summary>
    private abstract record Hit;
    private sealed record HeadingHit(Heading Heading) : Hit;
    private abstract record ItemHit(Item Item) : Hit;
    private sealed record LabelHit(Item Item) : ItemHit(Item);
    private sealed record CaptionHit(Item Item, Caption Caption) : ItemHit(Item);
    private sealed record CellHit(Position Position) : ItemHit(Position.Item);

    private readonly SectionForm _form;
    private readonly ToolTip _tips = new() { AutoPopDelay = 30000 };
    private readonly Dictionary<Table, Item> _items = [];
    private readonly HashSet<string> _collapsed = [];
    private List<Heading> _headings = [];
    /// <summary>The items on the page (not in a closed group), in reading order.</summary>
    private List<Item> _shown = [];
    private int _arrangedWidth;

    private HashSet<DataCell> _selected = [];
    private Position? _current;
    private Position? _anchor;
    /// <summary>While dragging: what was selected before, that the dragged range is added to.</summary>
    private HashSet<DataCell>? _dragBase;
    private Hit? _hover;

    private TextBox? _edit;
    private string? _editUnchanged;
    private bool _showingChanges;
    private bool _paintFailed;

    public SectionView(SectionForm form)
    {
        _form = form;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
        AutoScroll = true;
        TabStop = true;
        BackColor = SystemColors.Window;
        Font = UiFonts.Regular;
        AccessibleRole = AccessibleRole.Table;
        AccessibleName = "Section";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _tips.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>The cells the commands act on.</summary>
    public IReadOnlyCollection<DataCell> SelectedCells => _selected;

    public Table? CurrentTable => _current?.Item.Table;

    public (GridCell Cell, int Column, int Row) CurrentCell => _current is { } at ? (at.Cell, at.Column, at.Row) : default;

    public bool IsEditing => _edit != null;

    /// <summary>Whether cells show their difference from the original values.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowingChanges
    {
        get => _showingChanges;
        set
        {
            _showingChanges = value;
            RefreshTables(_items.Keys);
        }
    }

    // ----- contents -----

    /// <summary>
    /// Shows these tables, in this order. Names are shown without their first
    /// <paramref name="prefix"/> characters; tables of a sub-category get headings of their own.
    /// </summary>
    public void SetTables(IEnumerable<(Table Table, string SubCategory)> tables, int prefix)
    {
        CommitEdit();
        var items = new List<Item>();
        foreach (var (table, subCategory) in tables)
        {
            if (!_items.TryGetValue(table, out var item))
            {
                item = new Item(table, new CellDisplay(table, () => _showingChanges, cell => cell.OriginalValue));
                item.Display.RefreshRanges();
                _items[table] = item;
            }
            item.Label = table.Name[prefix..];
            item.SubCategory = subCategory;
            items.Add(item);
        }

        _headings = [];
        foreach (var category in items.GroupBy(i => i.SubCategory).OrderBy(g => g.Key.Length > 0))
        {
            var lines = category.Where(i => i.IsLine).ToList();
            AddHeading(category.Key, lines.All(i => i.IsSwitch) ? "Switches" : lines.Any(i => i.IsSwitch) ? "Values and switches" : "Values", lines);
            AddHeading(category.Key, "Curves", category.Where(i => i.Shape == TableShape.Array).ToList());
            AddHeading(category.Key, "Maps", category.Where(i => i.Shape == TableShape.Map).ToList());
        }
        Arrange();
    }

    private void AddHeading(string category, string kind, List<Item> items)
    {
        if (items.Count > 0)
            _headings.Add(new Heading($"{category}|{(items[0].IsLine ? "Lines" : kind)}", $"{(category.Length > 0 ? category + ": " : "")}{kind} ({items.Count})", items));
    }

    /// <summary>Shows the current values of these tables, making room if they got wider.</summary>
    public void RefreshTables(IEnumerable<Table> tables)
    {
        bool wider = false;
        foreach (var table in tables)
        {
            if (!_items.TryGetValue(table, out var item))
                continue;
            item.Display.RefreshRanges();
            if (item.Measured)
            {
                // Never narrower: the page shouldn't move with every digit typed.
                var (cell, yAxis) = MeasureCells(item);
                wider |= cell > item.CellWidth || yAxis > item.YAxisWidth;
                item.CellWidth = Math.Max(cell, item.CellWidth);
                item.YAxisWidth = Math.Max(yAxis, item.YAxisWidth);
            }
            Invalidate(item.Bounds);
        }
        if (wider)
            Arrange();
    }

    /// <summary>Measures these tables again, as their scaling (or the cell size) has changed.</summary>
    public void Remeasure(IEnumerable<Table>? tables = null)
    {
        foreach (var table in tables ?? _items.Keys)
        {
            if (!_items.TryGetValue(table, out var item))
                continue;
            item.Measured = false;
            item.Display.RefreshRanges();
        }
        Arrange();
    }

    // ----- layout -----

    private int Px(int value) => (int)Math.Round(value * DeviceDpi / 96.0);

    private static int CellHeight => AppSettings.Current.CellHeight;

    private int Margins => Px(6);

    /// <summary>Between the lines of cells of a curve too long for one.</summary>
    private int LineGap => Px(3);

    private int TitleHeight => Px(18);

    private static int MeasureText(string text, Font font) =>
        text.Length == 0 ? 0 : TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue), TextFlags).Width;

    private void Measure(Item item)
    {
        item.LabelWidth = MeasureText(item.Label, item.IsLine ? UiFonts.Regular : UiFonts.Bold);
        if (item.Measured)
            return;
        item.Measured = true;
        (item.CellWidth, item.YAxisWidth) = MeasureCells(item);
        item.Captions.Clear();
        if (item.IsSwitch)
            return;
        item.Captions.Add(new Caption(item.Table, Units(item.Table)));
        if (item.IsLine)
            return;
        foreach (var axis in item.Table.Axes)
        {
            // Labels (a static axis) speak for themselves.
            if (axis.IsStaticDataTable)
                continue;
            var units = Units(axis);
            var name = axis.Name.Trim();
            var text = name.Length == 0 || name.Equals(units, StringComparison.OrdinalIgnoreCase) ? units : $"{name} ({units})";
            item.Captions.Add(new Caption(axis, item.HasYAxis ? $"{(axis.AxisKind == AxisKind.Y ? "Y" : "X")}: {text}" : $"by {text}"));
        }
    }

    private static string Units(Table table) => table.CurrentScale.IsRaw ? "raw" : table.CurrentScale.Unit;

    /// <summary>The width of an item's cells (one width, so columns line up between tables), and of its Y axis.</summary>
    private (int Cell, int YAxis) MeasureCells(Item item)
    {
        if (item.IsSwitch)
        {
            int widest = item.Table is TableBitwiseSwitch
                ? MeasureText(StateText(item.Table), UiFonts.Regular)
                : item.Table.Presets.Presets.Select(p => MeasureText(p.Name, UiFonts.Regular)).DefaultIfEmpty(0).Max();
            return (Math.Clamp(widest + Px(24), Px(84), Px(250)), 0);
        }

        int cell = 0, yAxis = 0;
        for (int row = 0; row < item.Rows; row++)
        {
            for (int column = 0; column < item.Columns; column++)
            {
                var gc = item.Cells[row, column];
                if (gc.Cell == null)
                    continue;
                int width = MeasureText(item.Display.GetText(gc), gc.Role == CellRole.Data ? UiFonts.Regular : UiFonts.Bold) + Px(8);
                if (gc.Role == CellRole.YAxis)
                    yAxis = Math.Max(yAxis, width);
                else
                    cell = Math.Max(cell, width);
            }
        }
        // In steps, so that tables of about the same width line up.
        int step = Px(4);
        cell = (Math.Max(cell, Px(item.IsLine ? 48 : 28)) + step - 1) / step * step;
        return (cell, item.HasYAxis ? Math.Max(yAxis, Px(28)) : 0);
    }

    /// <summary>Places everything for the control's width.</summary>
    private void Arrange()
    {
        _arrangedWidth = Width;
        // Always leaves room for the scrollbar, so that showing it doesn't change the layout.
        int width = Math.Max(Px(200), Width - SystemInformation.VerticalScrollBarWidth - 2 * Margins);
        int y = 0, right = 0;
        _shown = [];
        foreach (var heading in _headings)
        {
            heading.Bounds = new Rectangle(0, y, width, Px(20));
            y += heading.Bounds.Height + Px(4);
            if (_collapsed.Contains(heading.Key))
                continue;
            foreach (var item in heading.Items)
                Measure(item);
            if (heading.Items[0].IsLine)
                ArrangeLines(heading.Items, width, y);
            else
                ArrangeBlocks(heading.Items, width, y);
            _shown.AddRange(heading.Items);
            y = heading.Items.Max(i => i.Bounds.Bottom) + Px(8);
            right = Math.Max(right, heading.Items.Max(i => i.Bounds.Right));
        }

        // Tables that are no longer on the page must not be edited with those that are.
        var shown = _shown.Select(i => i.Table).ToHashSet();
        _selected.RemoveWhere(c => !shown.Contains(c.Table.TopLevel));
        if (_anchor is { } anchor && !shown.Contains(anchor.Item.Table))
            _anchor = null;
        if (_current is { } current && !shown.Contains(current.Item.Table))
            _current = null;
        if (_current == null)
            MoveTo(FirstStop(0));

        AutoScrollMinSize = new Size(right > Width - SystemInformation.VerticalScrollBarWidth ? right + Margins : 0, y);
        PlaceEdit();
        Invalidate();
    }

    /// <summary>Single values and switches, in columns of equal width.</summary>
    private void ArrangeLines(IReadOnlyList<Item> items, int width, int top)
    {
        int pad = Px(6);
        int label = Math.Min(items.Max(i => i.LabelWidth), Px(340));
        int value = items.Max(i => i.IsSwitch ? 0 : i.CellWidth);
        int units = Math.Min(items.Max(i => i.IsSwitch ? 0 : i.Captions[0].Width), Px(80));
        int field = Math.Max(value + Px(4) + units, items.Max(i => i.IsSwitch ? i.CellWidth : 0));
        int column = label + pad + field;
        int gap = Px(18), height = CellHeight;
        int columns = Math.Clamp((width + gap) / (column + gap), 1, items.Count);
        var places = SectionLayout.Columns(items.Count, columns);
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var (at, line, band) = places[i];
            int x = Margins + at * (column + gap), y = top + line * height + band * Px(8);
            item.Bounds = new Rectangle(x, y, column, height);
            item.LabelBounds = new Rectangle(x + Px(2), y, label, height);
            item.Grid = new Rectangle(x + label + pad, y, item.IsSwitch ? field : value, height);
            item.Striped = line % 2 == 0;
            if (!item.IsSwitch)
                item.Captions[0].Bounds = new Rectangle(item.Grid.Right + Px(4), y, units, height);
        }
    }

    /// <summary>Curves or maps: a title over the cells, wrapped if a curve is wider than the page.</summary>
    private void ArrangeBlocks(IReadOnlyList<Item> items, int width, int top)
    {
        var sizes = items.Select(i => SizeBlock(i, width)).ToList();
        var places = SectionLayout.Pack(sizes, width, Px(10));
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            item.Bounds = new Rectangle(places[i] + new Size(Margins, top), sizes[i]);
            int x = item.Bounds.X, y = item.Bounds.Y, gap = Px(6);
            item.LabelBounds = new Rectangle(x, y, Math.Min(item.LabelWidth, sizes[i].Width), TitleHeight);
            x = item.LabelBounds.Right + gap;
            foreach (var caption in item.Captions)
            {
                // A map's axes go on a line of their own, a curve's after its units.
                if (item.HasYAxis && caption == item.Captions.ElementAtOrDefault(1))
                    (x, y) = (item.Bounds.X, y + TitleHeight - Px(2));
                caption.Bounds = new Rectangle(x, y, Math.Clamp(item.Bounds.Right - x, 0, caption.Width), TitleHeight);
                x += caption.Width + gap;
            }
            y += TitleHeight;
            item.Grid = new Rectangle(item.Bounds.X, y, sizes[i].Width, item.Bounds.Bottom - y);
        }
    }

    private Size SizeBlock(Item item, int width)
    {
        int cells, height, gap = Px(6);
        int title = item.LabelWidth + gap + item.Captions[0].Width;
        int axes = item.Captions.Skip(1).Sum(c => c.Width + gap);
        if (item.HasYAxis)
        {
            item.PerLine = item.Columns;
            cells = item.YAxisWidth + (item.Columns - 1) * item.CellWidth;
            height = TitleHeight + item.Rows * CellHeight + (axes > 0 ? TitleHeight - Px(2) : 0);
        }
        else
        {
            item.PerLine = Math.Clamp(width / item.CellWidth, 1, item.Columns);
            int lines = (item.Columns + item.PerLine - 1) / item.PerLine;
            cells = item.PerLine * item.CellWidth;
            height = TitleHeight + lines * item.Rows * CellHeight + (lines - 1) * LineGap;
            title += axes;
        }
        // Names are worth the room; a long axis name can be cut short (it's in the tooltip).
        int named = item.LabelWidth + gap + item.Captions[0].Width;
        int wanted = Math.Max(named, Math.Min(Math.Max(title, item.HasYAxis ? axes : 0), Px(360)));
        return new Size(Math.Max(cells, Math.Min(wanted, width)), height);
    }

    private Rectangle CellBounds(Position at)
    {
        var item = at.Item;
        if (item.IsLine)
            return item.Grid;
        int height = CellHeight;
        if (item.HasYAxis)
        {
            // Below the axis captions, if there are any: the grid ends where the block does.
            int top = item.Bounds.Bottom - item.Rows * height;
            int x = at.Column == 0 ? 0 : item.YAxisWidth + (at.Column - 1) * item.CellWidth;
            return new Rectangle(item.Grid.X + x, top + at.Row * height, at.Column == 0 ? item.YAxisWidth : item.CellWidth, height);
        }
        int line = at.Column / item.PerLine;
        return new Rectangle(item.Grid.X + at.Column % item.PerLine * item.CellWidth,
            item.Grid.Y + line * (item.Rows * height + LineGap) + at.Row * height, item.CellWidth, height);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (Width == _arrangedWidth || _headings.Count == 0)
            return;
        bool wasVisible = _current is { } before && ViewBounds.IntersectsWith(CellBounds(before));
        Arrange();
        if (wasVisible && _current is { } at)
            ScrollTo(at);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        Remeasure();
    }

    // ----- scrolling -----

    /// <summary>The part of the page that is in view.</summary>
    private Rectangle ViewBounds => new(-AutoScrollPosition.X, -AutoScrollPosition.Y, ClientSize.Width, ClientSize.Height);

    private Rectangle ToClient(Rectangle page) => page with { X = page.X + AutoScrollPosition.X, Y = page.Y + AutoScrollPosition.Y };

    private Point ToPage(Point client) => new(client.X - AutoScrollPosition.X, client.Y - AutoScrollPosition.Y);

    /// <summary>Scrolls no more than it takes to show a cell, with the table's title if it fits.</summary>
    private void ScrollTo(Position at)
    {
        var view = ViewBounds;
        var cell = CellBounds(at);
        var item = at.Item.Bounds;
        int top = cell.Bottom - item.Top + Margins < view.Height ? item.Top : cell.Top;
        int left = cell.Right - item.Left + Margins < view.Width ? item.Left : cell.Left;
        int x = left < view.Left ? left - Margins : cell.Right > view.Right ? cell.Right + Margins - view.Width : view.Left;
        int y = top < view.Top ? top - Margins : cell.Bottom > view.Bottom ? cell.Bottom + Margins - view.Height : view.Top;
        if (x != view.Left || y != view.Top)
            AutoScrollPosition = new Point(Math.Max(0, x), Math.Max(0, y));
    }

    private new void Invalidate(Rectangle page) => base.Invalidate(ToClient(page));

    // ----- painting -----

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        try
        {
            if (!_paintFailed)
            {
                PaintPage(e.Graphics, e.ClipRectangle);
                return;
            }
        }
        catch (Exception ex)
        {
            // Reporting from inside painting would repeat on every repaint: log it once.
            ErrorReporter.Log(ex);
            _paintFailed = true;
        }
        TextRenderer.DrawText(e.Graphics, "This section can't be shown. Its tables still open in their own windows.", UiFonts.Regular,
            ClientRectangle, SystemColors.GrayText, SystemColors.Window, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    private void PaintPage(Graphics g, Rectangle clip)
    {
        if (_headings.Count == 0)
        {
            TextRenderer.DrawText(g, "No matching tables.", UiFonts.Regular, ClientRectangle, SystemColors.GrayText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        // Everything is drawn in client coordinates: TextRenderer ignores a scrolled Graphics.
        foreach (var heading in _headings)
        {
            var bounds = ToClient(heading.Bounds);
            // Across the window, however far it is scrolled sideways.
            (bounds.X, bounds.Width) = (0, ClientSize.Width);
            if (!bounds.IntersectsWith(clip))
                continue;
            using (var back = new SolidBrush(HeadingBack))
                g.FillRectangle(back, bounds);
            var glyph = _collapsed.Contains(heading.Key) ? "\u25b8" : "\u25be";
            TextRenderer.DrawText(g, $"{glyph} {heading.Text}", UiFonts.Bold, bounds with { X = bounds.X + Margins }, HeadingColor, TextFlags);
        }
        foreach (var item in _shown)
        {
            if (ToClient(item.Bounds).IntersectsWith(clip))
                PaintItem(g, item, clip);
        }
    }

    private void PaintItem(Graphics g, Item item, Rectangle clip)
    {
        if (item.IsLine && item.Striped)
        {
            using var stripe = new SolidBrush(StripeColor);
            g.FillRectangle(stripe, ToClient(item.Bounds));
        }
        // The bar above the page says when the whole image is locked; this is about the table.
        bool readOnly = item.Table.ReadOnlyReason != null && item.Table.Rom?.ReadOnlyReason == null;
        TextRenderer.DrawText(g, item.Label, item.IsLine ? UiFonts.Regular : UiFonts.Bold, ToClient(item.LabelBounds),
            readOnly ? SystemColors.GrayText : SystemColors.WindowText, TextFlags);
        foreach (var caption in item.Captions)
            TextRenderer.DrawText(g, caption.Text, UiFonts.Regular, ToClient(caption.Bounds), CaptionColor, TextFlags);

        if (item.IsSwitch)
        {
            PaintSwitch(g, item);
            return;
        }
        for (int row = 0; row < item.Rows; row++)
        {
            for (int column = 0; column < item.Columns; column++)
            {
                var at = new Position(item, row, column);
                var bounds = ToClient(CellBounds(at));
                if (!bounds.IntersectsWith(clip))
                    continue;
                item.Display.Paint(g, bounds, at.Cell, UiFonts.Regular,
                    selected: at.Cell.Cell is { } cell && _selected.Contains(cell), current: Focused && _current == at, shaded: !item.IsLine);
            }
        }
    }

    private void PaintSwitch(Graphics g, Item item)
    {
        var bounds = ToClient(item.Grid);
        var settings = AppSettings.Current;
        var changed = item.Table.DataCells.FirstOrDefault(c => c.IsChanged);
        using (var back = new SolidBrush(_showingChanges && changed == null ? UnchangedColor : SystemColors.Window))
            g.FillRectangle(back, bounds);
        using (var frame = new Pen(FrameColor))
            g.DrawRectangle(frame, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
        if (changed != null)
        {
            using var border = new Pen(changed.BinValue > changed.OriginalValue ? settings.IncreaseBorder : settings.DecreaseBorder, 2);
            g.DrawRectangle(border, bounds.X + 1, bounds.Y + 1, bounds.Width - 3, bounds.Height - 3);
        }
        int arrow = Px(14);
        TextRenderer.DrawText(g, StateText(item.Table), UiFonts.Regular, new Rectangle(bounds.X + Px(5), bounds.Y, bounds.Width - Px(5) - arrow, bounds.Height),
            SystemColors.WindowText, TextFlags);
        TextRenderer.DrawText(g, "\u25be", UiFonts.Regular, new Rectangle(bounds.Right - arrow, bounds.Y, arrow, bounds.Height), CaptionColor, TextFlags);
        if (Focused && _current?.Item == item)
            CellDisplay.PaintFocus(g, bounds);
    }

    /// <summary>The state a switch is in, or the bits that are set in a bit switch.</summary>
    private static string StateText(Table table)
    {
        var active = table.Presets.Presets.Where(p => PresetManager.IsActive(table, p)).Select(p => p.Name).ToList();
        if (table is TableBitwiseSwitch)
            return active.Count == 0 ? "None" : string.Join(", ", active);
        return active.Count == 0 ? "(no state matches)" : active[0];
    }

    // ----- selecting -----

    /// <summary>Changes what is selected and where the cursor is, and repaints the tables it touches.</summary>
    private void ChangeSelection(HashSet<DataCell> selected, Position? current)
    {
        var touched = _selected.Concat(selected).Select(c => c.Table.TopLevel).ToHashSet();
        if (_current is { } from)
            touched.Add(from.Item.Table);
        if (current is { } to)
            touched.Add(to.Item.Table);
        _selected = selected;
        _current = current;
        foreach (var table in touched)
            Invalidate(_items[table].Bounds);
        _form.OnCursorMoved();
    }

    /// <summary>Puts the cursor on a cell and selects just that; a switch has no cell to select.</summary>
    private void MoveTo(Position? target)
    {
        _anchor = target;
        ChangeSelection(target is { Cell.Cell: { } cell } ? [cell] : [], target);
        if (target is { } at && IsHandleCreated)
            ScrollTo(at);
    }

    /// <summary>Selects from the anchor to <paramref name="target"/>, along with <paramref name="others"/>.</summary>
    private void ExtendTo(Position target, HashSet<DataCell> others)
    {
        var from = _anchor ??= target;
        ChangeSelection([.. others, .. Range(from, target)], target);
        ScrollTo(target);
    }

    /// <summary>The values between two positions: a block of one table, or a run of single values.</summary>
    private IEnumerable<DataCell> Range(Position start, Position end)
    {
        if (start.Item != end.Item)
        {
            int a = _shown.IndexOf(start.Item), b = _shown.IndexOf(end.Item);
            return _shown[Math.Min(a, b)..(Math.Max(a, b) + 1)].Where(i => i.IsLine).SelectMany(Data);
        }
        return from row in Enumerable.Range(Math.Min(start.Row, end.Row), Math.Abs(start.Row - end.Row) + 1)
               from column in Enumerable.Range(Math.Min(start.Column, end.Column), Math.Abs(start.Column - end.Column) + 1)
               let cell = start.Item.Cells[row, column].Cell
               where cell is { IsStatic: false }
               select cell;
    }

    /// <summary>Selects the data (not the axes) of the current table.</summary>
    public void SelectAllData()
    {
        if (_current is { } at)
            SelectData(at.Item, add: false);
    }

    private void SelectData(Item item, bool add)
    {
        if (DataStart(item) is not { } start)
            return;
        _anchor = start;
        ChangeSelection([.. add ? _selected : [], .. Data(item)], _current is { } at && at.Item == item ? at : start);
    }

    private static IEnumerable<DataCell> Data(Item item) => item.IsSwitch ? [] : item.Table.DataCells.Where(c => !c.IsStatic);

    /// <summary>Every place in a table the cursor can be, row by row.</summary>
    private static IEnumerable<Position> Stops(Item item) =>
        from row in Enumerable.Range(0, item.Rows)
        from column in Enumerable.Range(0, item.Columns)
        let at = new Position(item, row, column)
        where at.IsStop
        select at;

    /// <summary>A table's first data cell (or the switch).</summary>
    private static Position? DataStart(Item item) =>
        Stops(item).FirstOrDefault(p => item.IsSwitch || p.Cell.Role == CellRole.Data);

    private Position? FirstStop(int from) =>
        _shown.Skip(from).Select(DataStart).FirstOrDefault(p => p != null);

    // ----- mouse -----

    /// <summary>What is at a point of the view; null for nothing.</summary>
    private Hit? HitTest(Point client)
    {
        var p = ToPage(client);
        foreach (var heading in _headings)
        {
            if (p.Y >= heading.Bounds.Top && p.Y < heading.Bounds.Bottom)
                return new HeadingHit(heading);
        }
        foreach (var item in _shown)
        {
            if (!item.Bounds.Contains(p))
                continue;
            if (item.LabelBounds.Contains(p))
                return new LabelHit(item);
            if (item.Captions.FirstOrDefault(c => c.Bounds.Contains(p)) is { } caption)
                return new CaptionHit(item, caption);
            var at = CellNear(item, p);
            return CellBounds(at).Contains(p) ? new CellHit(at) : null;
        }
        return null;
    }

    /// <summary>The cell of a table at a point on the page, or the closest to it.</summary>
    private Position CellNear(Item item, Point p)
    {
        if (item.IsLine)
            return new Position(item, 0, 0);
        int height = CellHeight;
        if (item.HasYAxis)
        {
            int x = p.X - item.Grid.X - item.YAxisWidth;
            int y = p.Y - (item.Bounds.Bottom - item.Rows * height);
            return new Position(item, Math.Clamp(y < 0 ? 0 : y / height, 0, item.Rows - 1), x < 0 ? 0 : Math.Min(1 + x / item.CellWidth, item.Columns - 1));
        }
        int lines = (item.Columns + item.PerLine - 1) / item.PerLine;
        int lineHeight = item.Rows * height + LineGap;
        int line = Math.Clamp((p.Y - item.Grid.Y) / lineHeight, 0, lines - 1);
        int row = Math.Clamp((p.Y - item.Grid.Y - line * lineHeight) / height, 0, item.Rows - 1);
        int column = line * item.PerLine + Math.Clamp((p.X - item.Grid.X) / item.CellWidth, 0, item.PerLine - 1);
        return new Position(item, row, Math.Min(column, item.Columns - 1));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        // First, so that a step typed in the ribbon is stored for the table it was typed for.
        Focus();
        CommitEdit();
        var hit = HitTest(e.Location);
        bool add = (ModifierKeys & Keys.Control) != 0, extend = (ModifierKeys & Keys.Shift) != 0;

        if (e.Button == MouseButtons.Right)
        {
            if (hit is ItemHit { Item: var clicked })
            {
                // Clicking in the selection keeps it.
                if (hit is CellHit { Position: { IsStop: true } target })
                {
                    if (!(target.Cell.Cell is { } cell && _selected.Contains(cell)))
                        MoveTo(target);
                }
                else if (_current?.Item != clicked)
                {
                    SelectItem(clicked);
                }
                ShowItemMenu(clicked, e.Location);
            }
            return;
        }
        if (e.Button != MouseButtons.Left)
            return;

        switch (hit)
        {
            case HeadingHit { Heading: var heading }:
                if (!_collapsed.Remove(heading.Key))
                    _collapsed.Add(heading.Key);
                Arrange();
                break;
            case CaptionHit { Item: var item, Caption: var caption }:
                if (_current?.Item != item)
                    SelectItem(item);
                TableForm.ShowScaleMenu(caption.Table, this, e.Location);
                break;
            case LabelHit { Item: { IsLine: false } item }:
                SelectData(item, add);
                break;
            case LabelHit { Item: var item }:
                // The name of a single value is as good as the value.
                StartSelecting(new Position(item, 0, 0), add, extend);
                break;
            case CellHit { Position: { Item.IsSwitch: true } at }:
                MoveTo(at);
                ShowStates(at.Item);
                break;
            case CellHit { Position: var at }:
                StartSelecting(at, add, extend);
                break;
        }
    }

    /// <summary>
    /// A left click on a cell, where a drag can start: selects it, or with <paramref name="add"/> adds it
    /// to the selection (or takes it out), or with <paramref name="extend"/> selects up to it.
    /// </summary>
    private void StartSelecting(Position at, bool add, bool extend)
    {
        if (!at.IsStop)
        {
            // The empty corner of a map selects its data, as in its own window; labels do nothing.
            if (at.Cell.Role == CellRole.Empty)
                SelectData(at.Item, add);
        }
        else if (extend && _anchor is { } anchor && (anchor.Item == at.Item || anchor.Item.IsLine && at.Item.IsLine))
        {
            _dragBase = add ? [.. _selected] : [];
            ExtendTo(at, _dragBase);
        }
        else if (add)
        {
            HashSet<DataCell> next = [.. _selected];
            if (at.Cell.Cell is { } cell && !next.Remove(cell))
                next.Add(cell);
            _anchor = at;
            ChangeSelection(next, at);
            _dragBase = next;
        }
        else
        {
            MoveTo(at);
            _dragBase = [];
        }
    }

    /// <summary>Puts the cursor on a table's first value, or selects all of a curve's or map's.</summary>
    private void SelectItem(Item item)
    {
        if (item.IsLine)
            MoveTo(new Position(item, 0, 0));
        else
            SelectData(item, add: false);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragBase != null && e.Button == MouseButtons.Left && _anchor is { } anchor)
        {
            Position? target;
            if (anchor.Item.IsLine)
                target = HitTest(e.Location) is ItemHit { Item: { IsLine: true } item } ? new Position(item, 0, 0) : null;
            else
                target = CellNear(anchor.Item, ToPage(e.Location));
            if (target is { } at && at != _current && (at.IsStop || !at.Item.IsLine))
                ExtendTo(at, _dragBase);
            return;
        }

        var hit = HitTest(e.Location);
        if (hit == _hover)
            return;
        _hover = hit;
        Cursor = hit is HeadingHit or CaptionHit or CellHit { Item.IsSwitch: true } ? Cursors.Hand : Cursors.Default;
        _tips.SetToolTip(this, Describe(hit));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _dragBase = null;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = null;
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button != MouseButtons.Left)
            return;
        var hit = HitTest(e.Location);
        if (hit is LabelHit { Item: var item })
            _form.OpenTable(item.Table);
        else if (hit is CellHit { Position: { IsStop: true, Item.IsSwitch: false } })
            BeginEdit(null);
    }

    private static string? Describe(Hit? hit)
    {
        switch (hit)
        {
            case CaptionHit { Caption: var caption }:
                return $"{caption.Text}\nClick to change the scaling";
            case CellHit { Position.Cell.Cell: { IsStatic: false } cell }:
                return CellDisplay.Describe(cell);
            case ItemHit { Item: var item } when hit is LabelHit || item.IsSwitch:
                var table = item.Table;
                var tip = $"{table.Name}\n{table.ShapeDescription} at 0x{table.StorageAddress:X}";
                if (item.IsSwitch)
                    tip += $": {StateText(table)}";
                if (table.ReadOnlyReason is { } reason)
                    tip += $"\nCan't be changed: {reason}";
                if (TableForm.DescriptionTip(table) is { } description)
                    tip += "\n\n" + description;
                return hit is LabelHit ? tip + "\n\nDouble-click the name to open the table in its own window" : tip;
            default:
                return null;
        }
    }

    // ----- menus -----

    /// <summary>The states of a switch, or the bits of a bit switch, under its field.</summary>
    private void ShowStates(Item item)
    {
        var menu = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true };
        AddPresets(menu.Items, item.Table);
        var field = ToClient(item.Grid);
        MainForm.ShowAndDispose(menu, this, new Point(field.Left, field.Bottom));
    }

    private void AddPresets(ToolStripItemCollection items, Table table)
    {
        foreach (var entry in table.Presets.Presets)
        {
            items.Add(new ToolStripMenuItem(entry.Name.Replace("&", "&&"), null, (_, _) => _form.SetPreset(table, entry))
            {
                Checked = PresetManager.IsActive(table, entry),
            });
        }
    }

    private void ShowItemMenu(Item item, Point location)
    {
        var table = item.Table;
        var menu = new ContextMenuStrip();
        menu.Items.Add("&Open Table Window", null, (_, _) => _form.OpenTable(table));
        menu.Items.Add("Table &Properties...", null, (_, _) => _form.ShowProperties(table));
        menu.Items.Add(new ToolStripSeparator());
        if (!item.IsSwitch)
        {
            var scaling = new ToolStripMenuItem("&Scaling") { Enabled = table.Scales.Count > 1 };
            foreach (var scale in table.Scales)
                scaling.DropDownItems.Add(new ToolStripMenuItem(TableForm.ScaleText(scale), null, (_, _) => table.SetCurrentScale(scale)) { Checked = ReferenceEquals(scale, table.CurrentScale) });
            menu.Items.Add(scaling);
        }
        if (table.Presets.Presets.Count > 0)
        {
            var presets = new ToolStripMenuItem(item.IsSwitch ? "&State" : "P&resets");
            AddPresets(presets.DropDownItems, table);
            menu.Items.Add(presets);
        }
        menu.Items.Add(new ToolStripSeparator());
        if (!item.IsSwitch)
        {
            menu.Items.Add(new ToolStripMenuItem("&Copy", null, (_, _) => _form.RunCommand(GridCommand.Copy)) { ShortcutKeyDisplayString = "Ctrl+C" });
            menu.Items.Add("Copy &Whole Table", null, (_, _) => _form.CopyTable());
            menu.Items.Add(new ToolStripMenuItem("P&aste", null, (_, _) => _form.RunCommand(GridCommand.Paste)) { ShortcutKeyDisplayString = "Ctrl+V" });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("&Revert Selected Cells", null, (_, _) => _form.RunEdit("Revert selected", t => t.UndoSelected()));
        }
        menu.Items.Add(new ToolStripMenuItem("Revert Whole &Table", null, (_, _) => _form.RevertTable(table)) { Enabled = table.IsChanged });
        menu.Items.Add("Set Revert Poi&nt", null, (_, _) => table.SetRevertPoint());
        MainForm.ShowAndDispose(menu, this, location);
    }

    // ----- keyboard -----

    protected override bool IsInputKey(Keys keyData) => (keyData & Keys.KeyCode) switch
    {
        Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Enter => true,
        // Ctrl+Tab switches windows.
        Keys.Tab => (keyData & Keys.Control) == 0,
        _ => base.IsInputKey(keyData),
    };

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // Also gets the keys of the box a value is typed in.
        if (_edit != null)
        {
            if (EditKey(keyData))
                return true;
        }
        else if (GridCommands.FromKeys(keyData) is var command and not GridCommand.None)
        {
            _form.RunCommand(command);
            return true;
        }
        else if (keyData == (Keys.Control | Keys.A) && _current is { } at)
        {
            SelectEverything(at.Item);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    /// <summary>Ctrl+A: every cell of a curve or map, axes included, or every single value of its list.</summary>
    private void SelectEverything(Item item)
    {
        if (!item.IsLine)
            ChangeSelection([.. Stops(item).Select(p => p.Cell.Cell).OfType<DataCell>()], _current);
        else if (_headings.FirstOrDefault(h => h.Items.Contains(item)) is { } list)
            ChangeSelection([.. list.Items.SelectMany(Data)], _current);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || _current is not { } at)
            return;
        e.Handled = true;
        switch (e.KeyCode)
        {
            case Keys.Left:
                Step(Direction.Left, e.Shift);
                break;
            case Keys.Right:
                Step(Direction.Right, e.Shift);
                break;
            case Keys.Up:
                Step(Direction.Up, e.Shift);
                break;
            case Keys.Down when e.Alt && at.Item.IsSwitch:
            case Keys.F4 or Keys.Enter or Keys.Space when at.Item.IsSwitch:
                ScrollTo(at);
                ShowStates(at.Item);
                break;
            case Keys.Down or Keys.Enter:
                Step(Direction.Down, e.Shift && e.KeyCode == Keys.Down);
                break;
            case Keys.Tab:
                NextCell(back: e.Shift);
                break;
            case Keys.Home when e.Control:
                MoveTo(FirstStop(0));
                break;
            case Keys.End when e.Control:
                MoveTo(FirstStop(_shown.Count - 1));
                break;
            case Keys.Home:
                MoveTo(Stops(at.Item).First(p => p.Row == at.Row));
                break;
            case Keys.End:
                MoveTo(Stops(at.Item).Last(p => p.Row == at.Row));
                break;
            case Keys.PageUp or Keys.PageDown:
                var from = CellBounds(at);
                from.Y += (e.KeyCode == Keys.PageDown ? 1 : -1) * Math.Max(CellHeight, ClientSize.Height - 2 * CellHeight);
                MoveTo(_shown.SelectMany(Stops).MinBy(p => Distance(CellBounds(p), from)));
                break;
            case Keys.F2:
                BeginEdit(null);
                break;
            case Keys.Apps:
            case Keys.F10 when e.Shift:
                ScrollTo(at);
                ShowItemMenu(at.Item, new Point(ToClient(CellBounds(at)).Left, ToClient(CellBounds(at)).Bottom));
                break;
            default:
                e.Handled = false;
                break;
        }
    }

    private static long Distance(Rectangle a, Rectangle b)
    {
        long x = a.X - b.X, y = a.Y - b.Y;
        return x * x + y * y;
    }

    /// <summary>An arrow key: to the next cell of the table, or from its edge to the table nearest that way.</summary>
    private void Step(Direction direction, bool extend)
    {
        if (_current is not { } at)
            return;
        var next = Inside(at, direction);
        if (next == null)
        {
            // Single values extend to each other; a block of cells stays in its table.
            var stops = _shown.Where(i => i != at.Item && (!extend || i.IsLine && at.Item.IsLine)).SelectMany(Stops).ToList();
            int found = SectionLayout.Neighbour(CellBounds(at), direction, stops.ConvertAll(CellBounds));
            if (found < 0)
                return;
            next = stops[found];
        }
        if (extend)
            ExtendTo(next, []);
        else
            MoveTo(next);
    }

    /// <summary>The next cell of the same table that way, passing over labels; null at its edge.</summary>
    private static Position? Inside(Position at, Direction direction)
    {
        var item = at.Item;
        do
        {
            int row = at.Row + (direction == Direction.Down ? 1 : direction == Direction.Up ? -1 : 0);
            int column = at.Column + (direction == Direction.Right ? 1 : direction == Direction.Left ? -1 : 0);
            // Down from a line of a long curve is its next line.
            if (row >= item.Rows && !item.HasYAxis)
                (row, column) = (0, column + item.PerLine);
            else if (row < 0 && !item.HasYAxis)
                (row, column) = (item.Rows - 1, column - item.PerLine);
            if (row < 0 || row >= item.Rows || column < 0 || column >= item.Columns)
                return null;
            at = new Position(item, row, column);
        }
        while (!at.IsStop);
        return at;
    }

    /// <summary>Tab: along the data of the table, then to the next table.</summary>
    private void NextCell(bool back)
    {
        if (_current is not { } at)
            return;
        // From an axis cell, along that axis.
        var stops = Stops(at.Item).Where(p => p.Cell.Role == at.Cell.Role).ToList();
        int next = stops.IndexOf(at) + (back ? -1 : 1);
        if (next >= 0 && next < stops.Count)
        {
            MoveTo(stops[next]);
            return;
        }
        int item = _shown.IndexOf(at.Item) + (back ? -1 : 1);
        if (item < 0 || item >= _shown.Count)
            return;
        MoveTo(back && !_shown[item].IsLine ? Stops(_shown[item]).Last() : DataStart(_shown[item]));
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        base.OnKeyPress(e);
        if (GridCommands.FromChar(e.KeyChar) is var command and not GridCommand.None)
        {
            _form.RunCommand(command);
            e.Handled = true;
        }
        else if (GridCommands.StartsValue(e.KeyChar))
        {
            BeginEdit(e.KeyChar.ToString());
            e.Handled = true;
        }
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        if (_current is { } at)
            Invalidate(at.Item.Bounds);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        if (_current is { } at)
            Invalidate(at.Item.Bounds);
    }

    // ----- typing values -----

    /// <summary>
    /// Opens a box on the current cell to type a value in, starting with <paramref name="typed"/>
    /// or else the value there. It goes into every selected cell.
    /// </summary>
    private void BeginEdit(string? typed)
    {
        if (_current is not { Cell.Cell: { IsStatic: false } cell } at || !_form.CheckEditable(at.Item.Table))
            return;
        if (!_selected.Contains(cell))
            MoveTo(at);
        ScrollTo(at);
        _editUnchanged = typed == null ? ValueFormatter.Format(cell.RealValue, cell.Table.CurrentScale.Format) : null;
        _edit = new TextBox
        {
            AutoSize = false,
            BorderStyle = BorderStyle.FixedSingle,
            Font = UiFonts.Regular,
            TextAlign = HorizontalAlignment.Center,
            Text = typed ?? _editUnchanged,
            AccessibleName = $"{at.Item.Table.Name} value",
        };
        PlaceEdit();
        // Clicking elsewhere stores the value, as in a single value's own window.
        _edit.Leave += (_, _) => EndEdit(store: true);
        Controls.Add(_edit);
        _edit.Focus();
        if (typed == null)
            _edit.SelectAll();
        else
            _edit.Select(_edit.TextLength, 0);
    }

    private void PlaceEdit()
    {
        if (_edit == null || _current is not { } at)
            return;
        var cell = ToClient(CellBounds(at));
        int width = Math.Max(cell.Width, Px(56));
        _edit.Bounds = new Rectangle(cell.X - (width - cell.Width) / 2, cell.Y, width, cell.Height);
    }

    private bool EditKey(Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Enter:
                if (EndEdit(store: true, keepWrong: true) && _selected.Count == 1)
                    Step(Direction.Down, extend: false);
                return true;
            case Keys.Control | Keys.Enter:
                EndEdit(store: true, multiply: true, keepWrong: true);
                return true;
            case Keys.Escape:
                EndEdit(store: false);
                return true;
            case Keys.Tab:
            case Keys.Shift | Keys.Tab:
                if (EndEdit(store: true, keepWrong: true))
                    NextCell(back: keyData != Keys.Tab);
                return true;
            case Keys.Up:
            case Keys.Down:
                if (EndEdit(store: true, keepWrong: true))
                    Step(keyData == Keys.Up ? Direction.Up : Direction.Down, extend: false);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Stores a value that is still being typed.</summary>
    public void CommitEdit() => EndEdit(store: true);

    /// <summary>
    /// Closes the box, storing its value in the selected cells (or multiplying them by it) unless it
    /// was left as it was. With <paramref name="keepWrong"/>, one that isn't a number stays open to be
    /// corrected, and the result is false.
    /// </summary>
    private bool EndEdit(bool store, bool multiply = false, bool keepWrong = false)
    {
        if (_edit is not { } box)
            return true;
        var text = box.Text.Trim();
        store &= text.Length > 0 && text != _editUnchanged;
        if (store && keepWrong && !ValueFormatter.TryParse(text, out _))
        {
            _form.SetValue(text);   // says that it isn't one
            box.SelectAll();
            return false;
        }

        _edit = null;
        if (box.Focused)
        {
            Focus();
            Controls.Remove(box);
            box.Dispose();
        }
        else
        {
            // It is just losing the focus, which must finish before the box goes.
            box.Hide();
            BeginInvoke(() =>
            {
                Controls.Remove(box);
                box.Dispose();
            });
        }
        if (store && multiply)
            _form.Multiply(text);
        else if (store)
            _form.SetValue(text);
        return true;
    }
}
