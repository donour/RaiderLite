using RaiderLite.Core.Model;

namespace RaiderLite;

/// <summary>
/// An MDI child window that edits tables: one table (<see cref="TableForm"/>) or all those of a
/// section (<see cref="SectionForm"/>). Holds the commands both have, which the ribbon, the menus
/// and the keyboard run on the window's selected cells.
/// </summary>
public abstract class TableEditorForm : Form
{
    private readonly MainForm _main;

    protected TableEditorForm(MainForm main) => _main = main;

    public abstract Rom? Rom { get; }

    /// <summary>The table the cursor is in, whose steps and scalings the ribbon shows. Null in a section with nothing to edit.</summary>
    public abstract Table? ActiveTable { get; }

    /// <summary>The cell the cursor is on, and its column and row in the table's grid.</summary>
    public abstract (GridCell Cell, int Column, int Row) CursorCell { get; }

    /// <summary>The cells the commands act on.</summary>
    public abstract IReadOnlyCollection<DataCell> EditedCells { get; }

    /// <summary>The help page for F1.</summary>
    public abstract string HelpTopic { get; }

    /// <summary>Names the image in the title bar, after it was saved or renamed.</summary>
    public abstract void UpdateCaption();

    /// <summary>Re-reads labels and sizes after a settings change.</summary>
    public abstract void ApplySettings();

    /// <summary>Puts the focus back on the cells after using the ribbon.</summary>
    public abstract void FocusCells();

    /// <summary>Stores a value that is still being typed, before its image is saved or closed.</summary>
    public abstract void CommitTyping();

    /// <summary>Whether the window has cells to select (not just one value).</summary>
    public abstract bool HasGrid { get; }

    /// <summary>Selects every data cell (not axes) of the active table.</summary>
    public abstract void SelectAllData();

    // Graphs belong to the windows of single tables.
    public virtual bool GraphAvailable => false;
    public virtual bool GraphVisible => false;
    public virtual void ToggleGraph()
    {
    }

    /// <summary>Whether cells show their change from the original values.</summary>
    public abstract bool ShowingChanges { get; }

    public abstract void ToggleShowChanges();

    // ----- editing -----

    /// <summary>
    /// Runs an edit on the selected cells of every table that has any, as one undo step.
    /// <paramref name="action"/> gets each of those tables, with its cells selected.
    /// </summary>
    public abstract void RunEdit(string name, Action<Table> action);

    /// <summary>
    /// Runs an edit on each of <paramref name="tables"/> (of one image) as one undo step, reporting
    /// user level and lock problems and values the scaling can't store.
    /// </summary>
    protected void EditTables(string name, IReadOnlyList<Table> tables, Action<Table> action)
    {
        int rejectedBefore = Rom?.RejectedWrites ?? 0;
        var refused = new List<string>();
        UserLevelException? tooHigh = null;
        try
        {
            using (Rom?.History.Begin(name))
            {
                foreach (var table in tables)
                {
                    if (table.Locked)
                    {
                        refused.Add($"{table.Name} is locked");
                        continue;
                    }
                    try
                    {
                        action(table);
                    }
                    catch (UserLevelException ex)
                    {
                        tooHigh ??= ex;
                        refused.Add($"{table.Name} requires user level {ex.Level}");
                    }
                }
            }
        }
        catch (ImageReadOnlyException)
        {
            // A locked revision: nothing was written; offer a new revision to make the change in.
            _main.OnEditBlocked(Rom);
            return;
        }

        int rejected = (Rom?.RejectedWrites ?? 0) - rejectedBefore;
        if (rejected > 0)
        {
            _main.SetStatus($"{name}: {rejected} cell{(rejected == 1 ? " was" : "s were")} left unchanged; " +
                            "the definition's scaling gives no valid raw value for that input.");
        }
        if (tooHigh != null && refused.Count == tables.Count)
        {
            var hint = tooHigh.Level > CoreSettings.Current.UserLevel ? "\nChange the user level in View > User Level." : "";
            MessageBox.Show(this, tooHigh.Message + hint, "Table not modified",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        else if (refused.Count > 0)
        {
            _main.SetStatus((tables.Count > 1 ? $"{name}: {refused.Count} of {tables.Count} tables left unchanged. " : "") +
                            string.Join("; ", refused.Take(3)) + (refused.Count > 3 ? "; ..." : "."));
        }
    }

    public void RunCommand(GridCommand command)
    {
        var toolbar = _main.Toolbar;
        switch (command)
        {
            case GridCommand.IncrementCoarse:
                Step(1, toolbar.CoarseIncrement, s => s.CoarseIncrement);
                break;
            case GridCommand.DecrementCoarse:
                Step(-1, toolbar.CoarseIncrement, s => s.CoarseIncrement);
                break;
            case GridCommand.IncrementFine:
                Step(1, toolbar.FineIncrement, s => s.FineIncrement);
                break;
            case GridCommand.DecrementFine:
                Step(-1, toolbar.FineIncrement, s => s.FineIncrement);
                break;
            case GridCommand.Multiply:
                Multiply(toolbar.ValueText);
                break;
            case GridCommand.MultiplyByFactor:
                Multiply(toolbar.FactorText);
                break;
            case GridCommand.Copy:
                CopySelection();
                break;
            case GridCommand.Paste:
                Paste();
                break;
            case GridCommand.Interpolate:
                RunEdit("Interpolate", t => t.Interpolate());
                break;
            case GridCommand.VerticalInterpolate:
                RunEdit("Vertical interpolate", t => t.VerticalInterpolate());
                break;
            case GridCommand.HorizontalInterpolate:
                RunEdit("Horizontal interpolate", t => t.HorizontalInterpolate());
                break;
            case GridCommand.Undo:
                _main.Undo(Rom);
                break;
            case GridCommand.Redo:
                _main.Redo(Rom);
                break;
        }
    }

    /// <summary>
    /// Steps the selected cells. The ribbon's step is in the active table's units, so other tables
    /// use the step of their own scaling.
    /// </summary>
    private void Step(int direction, double activeStep, Func<Scale, double> ownStep) =>
        RunEdit(direction > 0 ? "Increment" : "Decrement",
            t => t.Increment(direction * (ReferenceEquals(t, ActiveTable) ? activeStep : ownStep(t.CurrentScale))));

    public void SetValue(string text)
    {
        if (!ValueFormatter.TryParse(text, out _))
        {
            _main.SetStatus($"\"{text}\" is not a number.");
            return;
        }
        RunEdit("Set value", t => t.SetRealValue(text));
    }

    public void Multiply(string text)
    {
        if (!ValueFormatter.TryParse(text, out var factor))
        {
            _main.SetStatus("Enter a number to multiply by.");
            return;
        }
        RunEdit($"Multiply by {text}", t => t.Multiply(factor));
    }

    /// <summary>Stores a switch state or preset, or clears a bit that is set.</summary>
    protected void TogglePreset(Table table, PresetEntry entry)
    {
        bool active = PresetManager.IsActive(table, entry);
        bool clear = active && entry.IsBitMask;
        EditTables($"{(clear ? "Clear" : "Set")} {entry.Name}", [table], t =>
        {
            if (clear)
                PresetManager.Clear(t, entry);
            else if (!active)
                PresetManager.Apply(t, entry);
        });
    }

    // ----- clipboard -----

    public void CopySelection()
    {
        if (SelectionText() is { } text)
            SetClipboard(text);
    }

    /// <summary>The selected cells as clipboard text, or null if there are none.</summary>
    protected abstract string? SelectionText();

    public void CopyTable()
    {
        if (ActiveTable is { } table)
            SetClipboard(TableClipboard.CopyTable(table));
    }

    protected void SetClipboard(string text)
    {
        try
        {
            Clipboard.SetText(text);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            _main.SetStatus("The clipboard is in use by another program.");
        }
    }

    public void Paste()
    {
        string text;
        try
        {
            text = Clipboard.GetText();
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            return;
        }
        PasteText(text);
    }

    /// <summary>Pastes into the active table at its selected cells.</summary>
    protected abstract void PasteText(string text);

    // ----- axes -----

    /// <summary>Whether the active table has an axis stored in the image (curves and maps without label axes).</summary>
    public bool CanRescaleAxis => ActiveTable is Table2D or Table3D && ActiveTable.Axes.Any(a => !a.IsStaticDataTable);

    /// <summary>Rescales one axis and resamples the data along it (one undo step).</summary>
    public void RescaleAxis()
    {
        if (!CanRescaleAxis || ActiveTable is not { } table)
            return;
        // Start with the axis the cursor is on, if any.
        var initial = (CursorCell.Cell.Role, table) switch
        {
            (CellRole.YAxis, Table3D t3) => t3.YAxis,
            (_, Table3D t3) => t3.XAxis,
            (_, Table2D t2) => t2.Axis,
            _ => null,
        };
        using var dialog = new RescaleAxisForm(table, initial);
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Plan is not { CanApply: true } plan)
            return;
        try
        {
            EditTables("Rescale axis", [table], _ => plan.Apply());
        }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(this, ex.Message, "Axis not rescaled", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var scale = table.CurrentScale;
        _main.SetStatus(plan.MaxChange == 0
            ? $"Rescaled the axis of {table.Name}; lookups within the old range are unchanged."
            : $"Rescaled the axis of {table.Name}; largest change within the old range {ValueFormatter.Format(Math.Abs(plan.MaxChange), scale.Format)} {(scale.IsRaw ? "" : scale.Unit)}".TrimEnd() + ".");
    }

    // ----- window -----

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        _main.OnEditorActivated(this);
    }

    /// <summary>Moves (and if necessary shrinks) the window so it lies inside the editor area.</summary>
    public void KeepInView()
    {
        if (WindowState != FormWindowState.Normal)
            return;
        var area = _main.MdiClientArea;
        if (area.Width <= 0 || area.Height <= 0)
            return;
        int w = Math.Max(MinimumSize.Width, Math.Min(Width, area.Width));
        int h = Math.Max(MinimumSize.Height, Math.Min(Height, area.Height));
        int x = Math.Max(0, Math.Min(Left, area.Width - w));
        int y = Math.Max(0, Math.Min(Top, area.Height - h));
        var target = new Rectangle(x, y, w, h);
        if (target != Bounds)
            Bounds = target;
    }

    private const int WM_NCLBUTTONDBLCLK = 0x00A3;
    private const int HTCAPTION = 2;

    protected override void WndProc(ref Message m)
    {
        // Maximized MDI children lose their caption, so double-clicking it fits the window instead.
        if (m.Msg == WM_NCLBUTTONDBLCLK && m.WParam == HTCAPTION)
        {
            ToggleFit();
            return;
        }
        base.WndProc(ref m);
    }

    /// <summary>Fits the window to its contents, or returns to the size and place it had before.</summary>
    public abstract void ToggleFit();
}
