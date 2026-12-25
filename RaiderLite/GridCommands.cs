namespace RaiderLite;

/// <summary>Keyboard commands that table and section windows carry out on their selected cells.</summary>
public enum GridCommand
{
    None,
    IncrementCoarse,
    DecrementCoarse,
    IncrementFine,
    DecrementFine,
    /// <summary>By the number in the Value box.</summary>
    Multiply,
    /// <summary>By the ribbon's Multiply factor.</summary>
    MultiplyByFactor,
    Copy,
    Paste,
    Interpolate,
    VerticalInterpolate,
    HorizontalInterpolate,
    Undo,
    Redo,
}

/// <summary>The keys of the grid commands (RomRaider's, with some additions).</summary>
public static class GridCommands
{
    /// <summary>The command of a key combination, or <see cref="GridCommand.None"/>.</summary>
    public static GridCommand FromKeys(Keys keyData) => keyData switch
    {
        Keys.Control | Keys.Up => GridCommand.IncrementCoarse,
        Keys.Control | Keys.Down => GridCommand.DecrementCoarse,
        Keys.Control | Keys.Shift | Keys.Up => GridCommand.IncrementFine,
        Keys.Control | Keys.Shift | Keys.Down => GridCommand.DecrementFine,
        Keys.Control | Keys.Oemplus or Keys.Control | Keys.Add => GridCommand.IncrementFine,
        Keys.Control | Keys.OemMinus or Keys.Control | Keys.Subtract => GridCommand.DecrementFine,
        Keys.Control | Keys.Enter => GridCommand.Multiply,
        Keys.Control | Keys.M => GridCommand.MultiplyByFactor,
        Keys.Control | Keys.C => GridCommand.Copy,
        Keys.Control | Keys.Insert => GridCommand.Copy,
        Keys.Control | Keys.V => GridCommand.Paste,
        Keys.Shift | Keys.Insert => GridCommand.Paste,
        Keys.Shift | Keys.I => GridCommand.Interpolate,
        Keys.Shift | Keys.V => GridCommand.VerticalInterpolate,
        Keys.Shift | Keys.H => GridCommand.HorizontalInterpolate,
        Keys.Control | Keys.Z => GridCommand.Undo,
        Keys.Control | Keys.Y => GridCommand.Redo,
        Keys.Control | Keys.Shift | Keys.Z => GridCommand.Redo,
        _ => GridCommand.None,
    };

    /// <summary>The command of a typed character, or <see cref="GridCommand.None"/>.</summary>
    public static GridCommand FromChar(char ch) => ch switch
    {
        '+' => GridCommand.IncrementCoarse,
        '_' => GridCommand.DecrementCoarse,
        ']' => GridCommand.IncrementFine,
        '[' => GridCommand.DecrementFine,
        '*' => GridCommand.Multiply,
        _ => GridCommand.None,
    };

    /// <summary>Whether typing <paramref name="ch"/> on a cell starts entering a value.</summary>
    public static bool StartsValue(char ch) => char.IsDigit(ch) || ch == '.' || ch == ',' || ch == '-';
}
