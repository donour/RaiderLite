using RaiderLite.Core.Model;

namespace RaiderLite;

public enum CellRole
{
    Empty,
    Data,
    XAxis,
    YAxis,
}

public enum CompareDisplay
{
    Absolute,
    Percent,
}

public readonly record struct GridCell(CellRole Role, DataCell? Cell);

/// <summary>
/// How a table's cells look, both in its own window and in a section window: where each goes in the
/// grid, and its text and colours. Cells show their values or, while <paramref name="comparing"/>,
/// their differences from the raw values <paramref name="reference"/> gives.
/// </summary>
public sealed class CellDisplay(Table table, Func<bool> comparing, Func<DataCell, double> reference)
{
    private readonly Dictionary<Table, (double Min, double Max)> _ranges = [];

    public CompareDisplay CompareDisplay { get; set; } = CompareDisplay.Absolute;

    /// <summary>
    /// The table's cells by row and column: 1D as a row, 2D as axis row over data row, 3D as a grid
    /// with the X axis on top and Y axis on the left.
    /// </summary>
    public static GridCell[,] Layout(Table table)
    {
        GridCell[,] map;
        switch (table)
        {
            case Table3D t3:
                {
                    int sx = t3.Data3D.GetLength(0), sy = t3.Data3D.GetLength(1);
                    map = new GridCell[sy + 1, sx + 1];
                    for (int x = 0; x < sx; x++)
                        map[0, x + 1] = new GridCell(CellRole.XAxis, t3.XAxis.Cells.ElementAtOrDefault(x));
                    for (int y = 0; y < sy; y++)
                    {
                        map[y + 1, 0] = new GridCell(CellRole.YAxis, t3.YAxis.Cells.ElementAtOrDefault(y));
                        for (int x = 0; x < sx; x++)
                            map[y + 1, x + 1] = new GridCell(CellRole.Data, t3.Data3D[x, y]);
                    }
                    break;
                }
            case Table2D t2:
                {
                    int n = t2.Cells.Length;
                    map = new GridCell[2, n];
                    for (int i = 0; i < n; i++)
                    {
                        map[0, i] = new GridCell(CellRole.XAxis, t2.Axis.Cells.ElementAtOrDefault(i));
                        map[1, i] = new GridCell(CellRole.Data, t2.Cells[i]);
                    }
                    break;
                }
            default:
                {
                    int n = table.Cells.Length;
                    map = new GridCell[1, n];
                    for (int i = 0; i < n; i++)
                        map[0, i] = new GridCell(CellRole.Data, table.Cells[i]);
                    break;
                }
        }
        return map;
    }

    /// <summary>Recomputes the ranges the colours are scaled to. Call after values change.</summary>
    public void RefreshRanges()
    {
        _ranges.Clear();
        ComputeRange(table, table.DataCells);
        foreach (var axis in table.Axes)
            ComputeRange(axis, axis.DataCells);
    }

    private void ComputeRange(Table t, IEnumerable<DataCell> cells)
    {
        bool compare = comparing();
        double min = double.MaxValue, max = double.MinValue;
        foreach (var cell in cells)
        {
            if (cell.IsStatic)
                continue;
            double v = compare ? cell.BinValue - reference(cell) : cell.RealValue;
            if (double.IsNaN(v))
                continue;
            min = Math.Min(min, v);
            max = Math.Max(max, v);
        }
        if (min <= max)
            _ranges[t] = (min, max);
    }

    public string GetText(GridCell gc)
    {
        var cell = gc.Cell;
        if (cell == null)
            return "";
        if (cell.IsStatic)
            return cell.StaticText ?? "";
        var scale = cell.Table.CurrentScale;
        double value = cell.RealValue;
        if (comparing())
        {
            double compared = scale.ToReal(reference(cell));
            double change = value - compared;
            if (CompareDisplay == CompareDisplay.Percent)
                return ValueFormatter.Format((compared != 0 ? change / Math.Abs(compared) : change) * 100, "0.0") + "%";
            value = change;
        }
        return ValueFormatter.Format(value, scale.Format);
    }

    /// <summary>A cell's tooltip: its value, where it is stored, and what it was if it has changed.</summary>
    public static string Describe(DataCell cell)
    {
        var scale = cell.Table.CurrentScale;
        var tip = $"{ValueFormatter.Format(cell.RealValue, scale.Format)} {scale.Unit}\n" +
                  $"Raw: {cell.BinValue} (0x{(long)cell.BinValue & 0xFFFFFFFF:X})\n" +
                  $"Address: 0x{cell.Address:X}";
        if (cell.IsChanged)
            tip += $"\nOriginal: {ValueFormatter.Format(scale.ToReal(cell.OriginalValue), scale.Format)}";
        return tip;
    }

    private Color BackgroundFor(GridCell gc, bool shaded)
    {
        var settings = AppSettings.Current;
        var cell = gc.Cell;
        if (cell == null)
            return SystemColors.Control;
        bool isAxis = gc.Role != CellRole.Data;
        if (cell.IsStatic || (isAxis && !settings.ColorAxis))
            return settings.AxisColor;
        if (settings.ValueLimitWarning && cell.IsOutOfRange)
            return settings.WarningColor;

        if (!_ranges.TryGetValue(cell.Table, out var range))
            return settings.AxisColor;

        if (comparing())
        {
            double change = cell.BinValue - reference(cell);
            if (change == 0)
                return Color.FromArgb(160, 160, 160);
            if (range.Min == range.Max)
                return settings.MaxColor;
            return ColorScaler.GetScaledColor((change - range.Min) / (range.Max - range.Min), settings.MinColor, settings.MaxColor);
        }

        if (!shaded)
            return SystemColors.Window;
        double scale = range.Max == range.Min ? 0.5 : (cell.RealValue - range.Min) / (range.Max - range.Min);
        return ColorScaler.GetScaledColor(scale, settings.MinColor, settings.MaxColor);
    }

    /// <summary>
    /// Draws a cell. <paramref name="current"/> marks the one the keyboard acts on, and
    /// <paramref name="shaded"/> colours its value against the table's others.
    /// </summary>
    public void Paint(Graphics graphics, Rectangle bounds, GridCell gc, Font dataFont, bool selected, bool current, bool shaded = true)
    {
        var settings = AppSettings.Current;
        bool isValue = gc.Cell is { IsStatic: false };
        selected &= isValue;

        var back = selected ? settings.HighlightColor : BackgroundFor(gc, shaded);
        using (var brush = new SolidBrush(back))
            graphics.FillRectangle(brush, bounds);

        // Grid lines.
        using (var pen = new Pen(gc.Cell == null ? SystemColors.Control : Color.FromArgb(90, 90, 90)))
            graphics.DrawRectangle(pen, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);

        // Changed cells: a border in the increased colour (red by default) or the decreased colour
        // (blue), against the original value, or the compared value when comparing.
        if (gc.Cell is { IsStatic: false } cell)
        {
            double before = comparing() ? reference(cell) : cell.OriginalValue;
            bool increased = cell.BinValue > before;
            if (increased || cell.BinValue < before)
            {
                using var pen = new Pen(increased ? settings.IncreaseBorder : settings.DecreaseBorder, 2);
                graphics.DrawRectangle(pen, bounds.X + 1, bounds.Y + 1, bounds.Width - 3, bounds.Height - 3);
            }
        }

        if (gc.Cell != null)
        {
            var font = gc.Role == CellRole.Data && isValue ? dataFont : UiFonts.Bold;
            var fore = selected ? Color.White : ColorScaler.ContrastText(back);
            TextRenderer.DrawText(graphics, GetText(gc), font, bounds, fore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }

        if (current)
            PaintFocus(graphics, bounds);
    }

    /// <summary>The dotted rectangle around the current cell.</summary>
    public static void PaintFocus(Graphics graphics, Rectangle bounds)
    {
        using var pen = new Pen(Color.Black) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot };
        graphics.DrawRectangle(pen, bounds.X + 2, bounds.Y + 2, bounds.Width - 5, bounds.Height - 5);
    }
}
