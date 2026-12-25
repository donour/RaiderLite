using RaiderLite.Core.Layout;
using RaiderLite.Core.Model;
using System.ComponentModel;

namespace RaiderLite;

/// <summary>
/// MDI child window that shows and edits every table of a section (a category of the table list, or
/// a group in it) on one page: a filter box over a <see cref="SectionView"/>.
/// </summary>
public sealed class SectionForm : TableEditorForm
{
    /// <summary>Between the categories of a section's path, as its title shows it.</summary>
    public const string PathSeparator = " \u203a ";

    private readonly MainForm _main;
    private readonly Rom _rom;
    private readonly SectionView _view;
    private readonly TextBox _filter = new() { PlaceholderText = "Filter this section (Ctrl+F)", AccessibleName = "Filter this section" };
    private readonly Label _count = new() { AutoSize = true, ForeColor = Color.FromArgb(96, 100, 108) };
    /// <summary>Length of the start of every name that only repeats the section's.</summary>
    private readonly int _prefix;

    // Changes since the view was last refreshed.
    private readonly HashSet<Table> _changed = [];
    private readonly HashSet<Table> _rescaled = [];
    private bool _refreshPending;
    private Table? _boundTable;

    /// <summary>The bounds that fill the table area; empty until the window has filled it.</summary>
    private Rectangle _filledBounds;
    /// <summary>Empty when there is no place to return to.</summary>
    private Rectangle _boundsBeforeFill;

    public SectionForm(MainForm main, Rom rom, string path, IReadOnlyList<Table> tables) : base(main)
    {
        _main = main;
        _rom = rom;
        Path = path;
        // A table without any values has nothing to show here.
        Tables = [.. tables.Where(t => t.DataCells.Any())];
        _prefix = SectionLayout.RepeatedPrefix(path, [.. Tables.Select(t => t.Name)]);
        ShowIcon = false;
        // As for table windows (a maximized child hides its caption): double-click the title bar.
        MaximizeBox = false;
        Font = UiFonts.Regular;
        BackColor = SystemColors.Window;
        MinimumSize = new Size(LogicalToDeviceUnits(320), LogicalToDeviceUnits(200));
        UpdateCaption();

        int Px(int value) => LogicalToDeviceUnits(value);
        var bar = new Panel { Dock = DockStyle.Top, Height = Px(30), BackColor = SystemColors.Window };
        _filter.SetBounds(Px(6), Px(4), Px(240), _filter.PreferredHeight);
        _count.Location = new Point(_filter.Right + Px(10), Px(7));
        bar.Controls.Add(_filter);
        bar.Controls.Add(_count);
        _view = new SectionView(this) { Dock = DockStyle.Fill };
        // Fill first, so the bar docks above it.
        Controls.Add(_view);
        Controls.Add(bar);

        _filter.TextChanged += (_, _) => ShowTables();
        _filter.KeyDown += (_, e) =>
        {
            if (e.KeyCode is Keys.Down or Keys.Enter)
            {
                _view.Focus();
                e.SuppressKeyPress = true;
            }
        };
        foreach (var table in Tables)
        {
            table.DataChanged += OnTableDataChanged;
            table.ScaleChanged += OnTableScaleChanged;
        }
        ShowTables();
    }

    /// <summary>The section's name: its category, and the groups below that if it is one of them.</summary>
    public string Path { get; }

    /// <summary>Every table of the section, whether or not the filter or the user level shows it.</summary>
    public IReadOnlyList<Table> Tables { get; }

    /// <summary>Text the names of the tables shown contain.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Filter
    {
        get => _filter.Text;
        set => _filter.Text = value;
    }

    private void ShowTables()
    {
        var filter = _filter.Text.Trim();
        var listed = Tables.Where(MainForm.IsListed);
        if (AppSettings.Current.SortTableTree)
            listed = listed.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase);
        var all = listed.ToList();
        var shown = all.Where(t => t.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
        _view.SetTables(shown.Select(t => (t, SubCategory(t))), _prefix);
        _count.Text = (shown.Count < all.Count ? $"{shown.Count} of " : "") + (all.Count == 1 ? "1 table" : $"{all.Count} tables");
    }

    private string SubCategory(Table table)
    {
        var category = Path.Replace(PathSeparator, "//", StringComparison.Ordinal) + "//";
        return table.Category.StartsWith(category, StringComparison.OrdinalIgnoreCase)
            ? table.Category[category.Length..].Replace("//", PathSeparator, StringComparison.Ordinal)
            : "";
    }

    // ----- the active table and selection -----

    public override Rom Rom => _rom;

    public override Table? ActiveTable => _view.CurrentTable;

    public override (GridCell Cell, int Column, int Row) CursorCell => _view.CurrentCell;

    public override IReadOnlyCollection<DataCell> EditedCells => _view.SelectedCells;

    public override string HelpTopic => "table-windows#sections";

    public override bool HasGrid => true;

    public override void UpdateCaption() => Text = $"{Path} - {_main.ImageName(_rom)}";

    public override void ApplySettings()
    {
        ShowTables();
        _view.Remeasure();
    }

    public override void FocusCells() => _view.Focus();

    public override void SelectAllData() => _view.SelectAllData();

    public override void CommitTyping() => _view.CommitEdit();

    public override bool ShowingChanges => _view.ShowingChanges;

    public override void ToggleShowChanges()
    {
        _view.ShowingChanges = !_view.ShowingChanges;
        BindToolbar();
    }

    /// <summary>The cursor or selection changed: shows the steps, scalings and cell it is about now.</summary>
    internal void OnCursorMoved()
    {
        if (_main.ActiveMdiChild != this)
            return;
        if (_boundTable != ActiveTable)
            BindToolbar();
        _main.UpdateCellStatus(this);
    }

    private void BindToolbar()
    {
        if (_main.ActiveMdiChild != this)
            return;
        _boundTable = ActiveTable;
        _main.Toolbar.Bind(this);
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        _boundTable = ActiveTable;
    }

    // ----- editing -----

    /// <summary>Whether a table can be changed; if not, says why.</summary>
    internal bool CheckEditable(Table table)
    {
        if (_rom.ReadOnlyReason != null)
            _main.OnEditBlocked(_rom);
        else if (table.ReadOnlyReason is { } reason)
            _main.SetStatus($"{table.Name} can't be changed: {reason}.");
        else
            return true;
        return false;
    }

    public override void RunEdit(string name, Action<Table> action)
    {
        _view.CommitEdit();
        var cells = SelectionByTable();
        if (cells.Count == 0)
        {
            _main.SetStatus($"{name}: no values are selected.");
            return;
        }
        EditTables(name, [.. cells.Keys], t => t.WithSelection(cells[t], action));
    }

    private Dictionary<Table, List<DataCell>> SelectionByTable() =>
        _view.SelectedCells.GroupBy(c => c.Table.TopLevel).ToDictionary(g => g.Key, g => g.ToList());

    internal void SetPreset(Table table, PresetEntry entry) => TogglePreset(table, entry);

    internal void RevertTable(Table table) => EditTables("Revert table", [table], t => t.UndoAll());

    internal void OpenTable(Table table) => _main.OpenTable(table);

    internal void ShowProperties(Table table) => _main.ShowTableProperties(table);

    protected override string? SelectionText()
    {
        var cells = SelectionByTable();
        if (cells.Count == 0)
            return null;
        if (cells.Count == 1)
        {
            string? text = null;
            var (table, selected) = cells.First();
            table.WithSelection(selected, t => text = TableClipboard.CopySelection(t));
            return text;
        }
        // RomRaider's formats are for one table: several go on a line each, for a spreadsheet or notes.
        return string.Join(Environment.NewLine, Tables.Where(cells.ContainsKey).Select(t =>
            t.Name + "\t" + string.Join("\t", t.AllCells.Where(cells[t].Contains).Select(c => ValueFormatter.ToClipboardString(c.RealValue)))));
    }

    protected override void PasteText(string text)
    {
        if (ActiveTable is not { } table || table is TableSwitch)
            return;
        var cells = SelectionByTable().GetValueOrDefault(table) ?? [];
        EditTables("Paste", [table], t => t.WithSelection(cells, s => TableClipboard.Paste(s, text)));
    }

    // ----- keeping up with changes -----

    private void OnTableDataChanged(object? sender, EventArgs e) => QueueRefresh(_changed, sender);

    private void OnTableScaleChanged(object? sender, EventArgs e) => QueueRefresh(_rescaled, sender);

    /// <summary>Refreshes once for all the cells of a bulk edit, which each report their change.</summary>
    private void QueueRefresh(HashSet<Table> tables, object? sender)
    {
        if (IsDisposed || Disposing || !IsHandleCreated || sender is not Table table)
            return;
        tables.Add(table);
        if (_refreshPending)
            return;
        _refreshPending = true;
        BeginInvoke(() =>
        {
            _refreshPending = false;
            if (IsDisposed)
                return;
            if (_rescaled.Count > 0)
            {
                _view.Remeasure([.. _rescaled]);
                if (ActiveTable is { } active && _rescaled.Contains(active))
                    BindToolbar();
            }
            _view.RefreshTables([.. _changed.Except(_rescaled)]);
            _rescaled.Clear();
            _changed.Clear();
            _main.UpdateCellStatus(this);
        });
    }

    // ----- window -----

    /// <summary>Bounds to open at (where this section was last), or empty to fill the table area.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Rectangle InitialBounds { get; set; }

    /// <summary>Whether the window fills the table area (and follows its size) rather than having a place of its own.</summary>
    public bool FillsArea => !_filledBounds.IsEmpty && (WindowState == FormWindowState.Normal ? Bounds : RestoreBounds) == _filledBounds;

    private void Fill()
    {
        _filledBounds = new Rectangle(Point.Empty, _main.MdiClientArea);
        Bounds = _filledBounds;
        // Not quite what was asked for if the area is smaller than the window can be.
        _filledBounds = Bounds;
    }

    internal void OnEditorAreaResized()
    {
        if (WindowState == FormWindowState.Normal && FillsArea && !_main.MdiClientArea.IsEmpty)
            Fill();
    }

    public override void ToggleFit()
    {
        if (WindowState != FormWindowState.Normal)
        {
            WindowState = FormWindowState.Normal;
        }
        else if (FillsArea)
        {
            var area = _main.MdiClientArea;
            Bounds = _boundsBeforeFill.IsEmpty
                ? new Rectangle(area.Width / 8, area.Height / 8, area.Width * 3 / 4, area.Height * 3 / 4)
                : _boundsBeforeFill;
            KeepInView();
        }
        else
        {
            _boundsBeforeFill = Bounds;
            Fill();
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // MDI applies a default size and position when the child is shown, so size here.
        if (InitialBounds.IsEmpty)
        {
            Fill();
        }
        else
        {
            Bounds = InitialBounds;
            KeepInView();
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _view.Focus();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.F))
        {
            _filter.Focus();
            _filter.SelectAll();
            return true;
        }
        if (keyData == Keys.Escape)
        {
            // Out of the filter first; the window closes from the cells, as table windows do.
            if (!_filter.Focused)
                Close();
            else if (_filter.TextLength > 0)
                _filter.Clear();
            else
                _view.Focus();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        foreach (var table in Tables)
        {
            table.DataChanged -= OnTableDataChanged;
            table.ScaleChanged -= OnTableScaleChanged;
        }
        _main.OnSectionClosed(this);
        base.OnFormClosed(e);
    }
}
