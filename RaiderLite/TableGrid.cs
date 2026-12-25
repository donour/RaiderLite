using RaiderLite.Core.Model;
using System.ComponentModel;

namespace RaiderLite;

/// <summary>
/// Displays a table's cells: 1D as a row, 2D as axis row over data row, 3D as a grid
/// with the X axis on top and Y axis on the left. Values are not edited in place;
/// typing starts value entry in the table toolbar, as in RomRaider.
/// </summary>
public sealed class TableGrid : DataGridView
{
    private readonly Table _table;
    private GridCell[,] _map = new GridCell[0, 0];
    private bool _syncingSelection;
    private readonly CellDisplay _display;

    public TableGrid(Table table)
    {
        _table = table;
        _display = new CellDisplay(table, () => table.CompareTable != null, cell => cell.CompareToValue);
        DoubleBuffered = true;
        VirtualMode = true;
        ReadOnly = true;
        AllowUserToAddRows = false;
        AllowUserToDeleteRows = false;
        AllowUserToResizeRows = false;
        AllowUserToResizeColumns = true;
        AllowUserToOrderColumns = false;
        RowHeadersVisible = false;
        ColumnHeadersVisible = false;
        SelectionMode = DataGridViewSelectionMode.CellSelect;
        MultiSelect = true;
        BorderStyle = BorderStyle.None;
        BackgroundColor = SystemColors.Window;
        CellBorderStyle = DataGridViewCellBorderStyle.None;
        ShowCellToolTips = true;
        StandardTab = true;
        EditMode = DataGridViewEditMode.EditProgrammatically;
        DefaultCellStyle.Font = UiFonts.Regular;
        DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
        BuildLayout();
    }

    public Table Table => _table;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CompareDisplay CompareDisplay
    {
        get => _display.CompareDisplay;
        set => _display.CompareDisplay = value;
    }

    /// <summary>Raised for RomRaider keyboard shortcuts.</summary>
    public event EventHandler<GridCommand>? Command;

    /// <summary>Raised when a value-entry key (digit, '.', '-') is typed.</summary>
    public event EventHandler<char>? ValueEntryStarted;

    public GridCell GetGridCell(int row, int col) =>
        row >= 0 && col >= 0 && row < _map.GetLength(0) && col < _map.GetLength(1) ? _map[row, col] : default;

    public GridCell CurrentGridCell => CurrentCell == null ? default : GetGridCell(CurrentCell.RowIndex, CurrentCell.ColumnIndex);

    private void BuildLayout()
    {
        _map = CellDisplay.Layout(_table);
        Columns.Clear();
        int cols = _map.GetLength(1);
        for (int c = 0; c < cols; c++)
        {
            Columns.Add(new DataGridViewTextBoxColumn
            {
                SortMode = DataGridViewColumnSortMode.NotSortable,
                Resizable = DataGridViewTriState.True,
            });
        }
        RowCount = _map.GetLength(0);
        int height = LogicalToDeviceUnits(AppSettings.Current.CellHeight);
        RowTemplate.Height = height;
        foreach (DataGridViewRow row in Rows)
            row.Height = height;

        // Keep the axes in view when the grid scrolls.
        if (_table is Table3D or Table2D && RowCount > 1)
            Rows[0].Frozen = true;
        if (_table is Table3D && Columns.Count > 1)
            Columns[0].Frozen = true;

        RefreshValues();
        AutoSizeCells();
    }

    /// <summary>Sizes columns to fit their widest value.</summary>
    public void AutoSizeCells()
    {
        var font = DefaultCellStyle.Font ?? Font;
        var bold = UiFonts.Bold;
        int narrowest = LogicalToDeviceUnits(AppSettings.Current.CellWidth), padding = LogicalToDeviceUnits(10);
        for (int c = 0; c < _map.GetLength(1); c++)
        {
            int width = narrowest;
            for (int r = 0; r < _map.GetLength(0); r++)
            {
                var gc = _map[r, c];
                if (gc.Cell == null)
                    continue;
                var size = TextRenderer.MeasureText(_display.GetText(gc), gc.Role == CellRole.Data ? font : bold);
                width = Math.Max(width, size.Width + padding);
            }
            Columns[c].Width = width;
        }
    }

    /// <summary>Preferred size to show every cell without scrolling.</summary>
    public Size ContentSize
    {
        get
        {
            int w = Columns.Cast<DataGridViewColumn>().Sum(c => c.Width);
            int h = Rows.Cast<DataGridViewRow>().Sum(r => r.Height);
            return new Size(w + 2, h + 2);
        }
    }

    /// <summary>Recomputes colour ranges and repaints. Call after values change.</summary>
    public void RefreshValues()
    {
        _display.RefreshRanges();
        Invalidate();
    }

    protected override void OnCellValueNeeded(DataGridViewCellValueEventArgs e)
    {
        e.Value = _display.GetText(GetGridCell(e.RowIndex, e.ColumnIndex));
        base.OnCellValueNeeded(e);
    }

    protected override void OnCellToolTipTextNeeded(DataGridViewCellToolTipTextNeededEventArgs e)
    {
        var gc = GetGridCell(e.RowIndex, e.ColumnIndex);
        if (gc.Cell is { IsStatic: false } cell)
        {
            var scale = cell.Table.CurrentScale;
            var tip = CellDisplay.Describe(cell);
            if (_table.CompareTable != null)
                tip += $"\nCompared: {ValueFormatter.Format(scale.ToReal(cell.CompareToValue), scale.Format)}";
            e.ToolTipText = tip;
        }
        base.OnCellToolTipTextNeeded(e);
    }

    private bool _paintFailed;

    protected override void OnCellPainting(DataGridViewCellPaintingEventArgs e)
    {
        base.OnCellPainting(e);
        if (_paintFailed || e.RowIndex < 0 || e.ColumnIndex < 0 || e.Graphics == null)
            return;
        try
        {
            PaintCell(e, e.Graphics);
        }
        catch (Exception ex)
        {
            // Reporting from inside painting would repeat on every repaint: log once and
            // fall back to the standard cell painting for the rest of this window's life.
            ErrorReporter.Log(ex);
            _paintFailed = true;
            e.Handled = false;
            Invalidate();
        }
    }

    private void PaintCell(DataGridViewCellPaintingEventArgs e, Graphics graphics)
    {
        bool current = Focused && CurrentCell != null && CurrentCell.RowIndex == e.RowIndex && CurrentCell.ColumnIndex == e.ColumnIndex;
        _display.Paint(graphics, e.CellBounds, GetGridCell(e.RowIndex, e.ColumnIndex), e.CellStyle?.Font ?? UiFonts.Regular,
            selected: (e.State & DataGridViewElementStates.Selected) != 0, current);
        e.Handled = true;
    }

    protected override void OnSelectionChanged(EventArgs e)
    {
        if (!_syncingSelection)
            SyncSelectionToModel();
        base.OnSelectionChanged(e);
    }

    private void SyncSelectionToModel()
    {
        foreach (var cell in _table.AllCells)
            cell.IsSelected = false;
        foreach (DataGridViewCell gridCell in SelectedCells)
        {
            var gc = GetGridCell(gridCell.RowIndex, gridCell.ColumnIndex);
            if (gc.Cell != null)
                gc.Cell.IsSelected = true;
        }
    }

    /// <summary>Selects every data cell (not axes).</summary>
    public void SelectAllData()
    {
        _syncingSelection = true;
        try
        {
            ClearSelection();
            for (int r = 0; r < _map.GetLength(0); r++)
            {
                for (int c = 0; c < _map.GetLength(1); c++)
                {
                    if (_map[r, c].Role == CellRole.Data)
                        Rows[r].Cells[c].Selected = true;
                }
            }
        }
        finally
        {
            _syncingSelection = false;
        }
        SyncSelectionToModel();
    }

    protected override void OnCellMouseDown(DataGridViewCellMouseEventArgs e)
    {
        // Clicking the empty corner of a 3D table selects all data.
        if (e.Button == MouseButtons.Left && GetGridCell(e.RowIndex, e.ColumnIndex).Role == CellRole.Empty && _table is Table3D)
        {
            SelectAllData();
            return;
        }
        base.OnCellMouseDown(e);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (GridCommands.FromKeys(keyData) is var c and not GridCommand.None)
        {
            Command?.Invoke(this, c);
            return true;
        }
        if (keyData == (Keys.Control | Keys.A))
        {
            SelectAll();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        char ch = e.KeyChar;
        if (GridCommands.FromChar(ch) is var c and not GridCommand.None)
        {
            Command?.Invoke(this, c);
            e.Handled = true;
            return;
        }
        if (GridCommands.StartsValue(ch))
        {
            ValueEntryStarted?.Invoke(this, ch);
            e.Handled = true;
            return;
        }
        base.OnKeyPress(e);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    /// <summary>The cell's position in the grid, for selecting from code; false if it isn't in it.</summary>
    public bool TryFindCell(DataCell cell, out Point position)
    {
        for (int r = 0; r < _map.GetLength(0); r++)
        {
            for (int c = 0; c < _map.GetLength(1); c++)
            {
                if (ReferenceEquals(_map[r, c].Cell, cell))
                {
                    position = new Point(c, r);
                    return true;
                }
            }
        }
        position = Point.Empty;
        return false;
    }
}
