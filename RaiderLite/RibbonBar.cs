using RaiderLite.Core.Model;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace RaiderLite;

/// <summary>
/// Command bar: two rows of buttons and fields, in groups with a line between them. Replaces the
/// main toolbar and RomRaider's table toolbar; the table commands act on the active table window.
/// In a narrow window it shrinks in steps (see <see cref="FitToWidth"/>), so nothing is cut off.
/// </summary>
public sealed class RibbonBar : Panel
{
    private static readonly Color Back = Color.FromArgb(246, 247, 249);
    private static readonly Color Line = Color.FromArgb(218, 220, 224);
    private static readonly Color IconColor = Color.FromArgb(50, 54, 62);
    private static readonly Color Accent = Color.FromArgb(0, 103, 192);
    private static readonly Color Green = Color.FromArgb(16, 124, 16);
    private static readonly Color Red = Color.FromArgb(196, 43, 28);
    private static readonly Color Purple = Color.FromArgb(118, 64, 168);

    private readonly MainForm _main;
    private readonly FlowLayoutPanel _groups = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Location = Point.Empty, Padding = new Padding(2, 2, 2, 1), BackColor = Back };
    private readonly ToolStripRenderer _renderer = new RibbonRenderer();
    private readonly float _dpi;

    // How the ribbon gets narrower: each step's changes, made (true) or undone (false) in order.
    private readonly List<(int Step, Action<bool> Shrink)> _shrinkers = [];
    private int _step;
    private int[]? _widths;

    private static readonly Color LabelColor = Color.FromArgb(96, 100, 108);

    // Adjust group: compact segmented fields (created in BuildAdjustGroup, which knows the DPI).
    private StepField _fineField;
    private StepField _coarseField;
    private StepField _factorField;
    private StepField _valueField;

    private TextBox _fine => _fineField.Box;
    private TextBox _coarse => _coarseField.Box;
    private TextBox _factor => _factorField.Box;
    private TextBox _value => _valueField.Box;
    private readonly ToolStripComboBox _scale = new() { DropDownStyle = ComboBoxStyle.DropDownList, ToolTipText = "Scaling of the table's values" };
    private readonly ToolStripComboBox _xScale = new() { DropDownStyle = ComboBoxStyle.DropDownList, ToolTipText = "Scaling of the X axis (the axis of a 2D table)" };
    private readonly ToolStripComboBox _yScale = new() { DropDownStyle = ComboBoxStyle.DropDownList, ToolTipText = "Scaling of the Y axis" };
    private ToolStripLabel _xScaleLabel;
    private ToolStripLabel _yScaleLabel;

    private readonly List<ToolStripItem> _romItems = [];
    private readonly List<ToolStripItem> _tableItems = [];
    private readonly List<ToolStripItem> _gridItems = [];
    private ToolStripButton _undo;
    private ToolStripButton _redo;
    private ToolStripButton _showChanges;
    private ToolStripButton _graph;
    private ToolStripButton _rescale;
    private TableEditorForm? _form;
    private bool _binding;

    public RibbonBar(MainForm main)
    {
        _main = main;
        _dpi = main.DeviceDpi / 96f;
        Dock = DockStyle.Top;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        BackColor = Back;
        Padding = new Padding(0, 0, 0, 1);
        Controls.Add(_groups);

        BuildImageGroup();
        BuildEditGroup();
        BuildAdjustGroup();
        BuildInterpolateGroup();
        BuildViewGroup();
        BuildToolsGroup();

        _fine.Leave += (_, _) => StoreIncrements();
        _coarse.Leave += (_, _) => StoreIncrements();
        _fine.KeyDown += IncrementBoxKeyDown;
        _coarse.KeyDown += IncrementBoxKeyDown;
        _factor.Leave += (_, _) => StoreFactor();
        _factor.KeyDown += FactorKeyDown;
        _value.KeyDown += ValueKeyDown;
        _scale.SelectedIndexChanged += (_, _) => ScaleSelected(_scale, _form?.ActiveTable);
        _xScale.SelectedIndexChanged += (_, _) => ScaleSelected(_xScale, XAxis(_form?.ActiveTable));
        _yScale.SelectedIndexChanged += (_, _) => ScaleSelected(_yScale, (_form?.ActiveTable as Table3D)?.YAxis);

        Bind(null);
        UpdateState(null);
    }

    // ----- fitting the window -----

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        FitToWidth();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        FitToWidth();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        FitToWidth();
    }

    /// <summary>
    /// Shrinks the ribbon no more than its width needs: first the labels of the most familiar icons
    /// go, then the axis scaling lists (table windows have them too), then the other labels.
    /// </summary>
    private void FitToWidth()
    {
        // Hiding a control isn't laid out until the window is shown, so there's nothing to measure before.
        if (_shrinkers.Count == 0 || !Visible || ClientSize.Width <= 0)
            return;
        // Measured again when the text size has changed since (another monitor or display scale).
        if (_widths == null || _widths[_step] != _groups.GetPreferredSize(Size.Empty).Width)
            _widths = MeasureSteps();
        int step = Array.FindIndex(_widths, w => w <= ClientSize.Width);
        ShrinkTo(step < 0 ? _widths.Length - 1 : step);
    }

    /// <summary>The ribbon's width at each step, from full size to smallest.</summary>
    private int[] MeasureSteps()
    {
        var widths = new int[_shrinkers.Max(s => s.Step) + 1];
        for (int step = 0; step < widths.Length; step++)
        {
            ShrinkTo(step);
            widths[step] = _groups.GetPreferredSize(Size.Empty).Width;
        }
        return widths;
    }

    private void ShrinkTo(int step)
    {
        if (step == _step)
            return;
        _groups.SuspendLayout();
        foreach (var (at, shrink) in _shrinkers)
        {
            if (at <= step != at <= _step)
                shrink(at <= step);
        }
        _step = step;
        _groups.ResumeLayout();
    }

    /// <summary>Shows only the icons of <paramref name="items"/> from <paramref name="step"/> on; their tooltips still name them.</summary>
    private void DropLabels(int step, params ToolStripItem[] items) => _shrinkers.Add((step, shrink =>
    {
        foreach (var item in items)
            item.DisplayStyle = shrink ? ToolStripItemDisplayStyle.Image : ToolStripItemDisplayStyle.ImageAndText;
    }
    ));

    /// <summary>Hides <paramref name="control"/> from <paramref name="step"/> on.</summary>
    private void Hide(int step, Control control) => _shrinkers.Add((step, shrink => control.Visible = !shrink));

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Line);
        e.Graphics.DrawLine(pen, 0, Height - 1, Width, Height - 1);
    }

    private int Px(float v) => (int)Math.Round(v * _dpi);

    // ----- groups -----

    private void BuildImageGroup()
    {
        var open = Button("Open", IconFont.Open, "Open an image (Ctrl+O)", async () => await _main.OpenImageDialogAsync(), null, Accent);
        var save = Button("Save", IconFont.Save, "Save the image (Ctrl+S)", () => _main.SaveRom(_main.CurrentRom, saveAs: false), _romItems, Accent);
        var saveAs = Button("Save As", IconFont.SaveAs, "Save the image under a new name (Ctrl+Shift+S)", () => _main.SaveRom(_main.CurrentRom, saveAs: true), _romItems);
        var close = Button("Close", IconFont.Close, "Close the image", () => _main.CloseRom(_main.CurrentRom), _romItems);
        var revision = Button("New Revision", IconFont.NewRevision, "Make a new revision from this one (Ctrl+Shift+N)", async () => await _main.NewRevisionAsync(), null, Green);
        var compare = Button("Compare", IconFont.Compare, "Compare images: list the tables that differ between two open images", () => _main.ShowCompareImages(), null);
        // Image properties stay in the File menu and the image's context menu.
        AddGroup("Image",
            Column(Row(open), Row(save)),
            Column(Row(saveAs), Row(close)),
            Column(Row(revision), Row(compare)));
        DropLabels(1, open, save, saveAs, close);
        DropLabels(5, revision, compare);
    }

    [MemberNotNull(nameof(_undo), nameof(_redo))]
    private void BuildEditGroup()
    {
        _undo = Button("Undo", IconFont.Undo, "Undo (Ctrl+Z)", () => _main.Undo(_main.CurrentRom), null);
        _redo = Button("Redo", IconFont.Redo, "Redo (Ctrl+Y)", () => _main.Redo(_main.CurrentRom), null);
        var copy = SplitButton("Copy", IconFont.Copy, "Copy the selected cells (Ctrl+C)", () => _form?.CopySelection(),
            ("Copy Whole Table", () => _form?.CopyTable()));
        var paste = Button("Paste", IconFont.Paste, "Paste into the table at the selection (Ctrl+V)", () => _form?.Paste(), _tableItems);
        var revert = SplitButton("Revert", IconFont.Revert, "Revert the selected cells to their original values", () => _form?.RunEdit("Revert selected", t => t.UndoSelected()),
            ("Revert Whole Table", () => _form?.RunEdit("Revert table", t => t.UndoAll())));
        var select = Button("Select Data", IconFont.SelectAll, "Select every data cell (click the table's top-left corner, or Ctrl+A for everything)", () => _form?.SelectAllData(), _gridItems);
        AddGroup("Edit",
            Column(Row(_undo), Row(_redo)),
            Column(Row(copy), Row(paste)),
            Column(Row(revert), Row(select)));
        DropLabels(2, _undo, _redo, copy, paste);
        DropLabels(6, revert, select);
    }

    [MemberNotNull(nameof(_fineField), nameof(_coarseField), nameof(_factorField), nameof(_valueField))]
    private void BuildAdjustGroup()
    {
        int height = Px(22), button = Px(20), icon = Px(12);

        // [ - | step | + ]: the step is editable; the buttons apply it to the selected cells.
        _fineField = new StepField(Px(34), height, button) { ToolTipText = "Fine step (editable)" };
        _fineField.AddButton(left: true, IconFont.Render(IconFont.Minus, icon, Red), "Decrease by the fine step  ( [  or  Ctrl+Shift+Down )", () => Run(GridCommand.DecrementFine));
        _fineField.AddButton(left: false, IconFont.Render(IconFont.Plus, icon, Green), "Increase by the fine step  ( ]  or  Ctrl+Shift+Up )", () => Run(GridCommand.IncrementFine));

        _coarseField = new StepField(Px(34), height, button) { ToolTipText = "Coarse step (editable)" };
        _coarseField.AddButton(left: true, IconFont.Render(IconFont.Minus, icon, Red), "Decrease by the coarse step  ( _  or  Ctrl+Down )", () => Run(GridCommand.DecrementCoarse));
        _coarseField.AddButton(left: false, IconFont.Render(IconFont.Plus, icon, Green), "Increase by the coarse step  ( +  or  Ctrl+Up )", () => Run(GridCommand.IncrementCoarse));

        // [ factor | × ]: a factor of its own, so it stays put while other values are typed.
        // Its box is wider by the button it has fewer than the value field, so the two line up.
        _factorField = new StepField(Px(56) + button + 1, height, button) { ToolTipText = "Factor to multiply by (editable)" };
        _factorField.AddButton(left: false, IconFont.Render(IconFont.Multiply, icon, Accent), "Multiply the selected cells by the factor  ( Ctrl+M )", () => Run(GridCommand.MultiplyByFactor));
        _factor.Text = AppSettings.Current.MultiplyFactor.ToString(CultureInfo.CurrentCulture);

        // [ value | set | multiply ]
        _valueField = new StepField(Px(56), height, button)
        {
            ToolTipText = "Value to set, or factor to multiply by.\nType a number in a table to start; Enter sets, Ctrl+Enter multiplies.",
        };
        _valueField.AddButton(left: false, IconFont.Render(IconFont.Accept, icon, Accent), "Set the selected cells to the value (Enter)", SetValue);
        _valueField.AddButton(left: false, IconFont.Render(IconFont.Multiply, icon, Accent), "Multiply the selected cells by the value  ( *  or  Ctrl+Enter )", () => Run(GridCommand.Multiply));

        // Steps sit centred between their buttons.
        _fine.TextAlign = _coarse.TextAlign = HorizontalAlignment.Center;

        AddGroup("Adjust",
            Column(FieldRow("Fine", 42, _fineField), FieldRow("Coarse", 42, _coarseField)),
            Column(FieldRow("Multiply", 52, _factorField), FieldRow("Value", 52, _valueField)));
    }

    /// <summary>A gray label followed by a field; the field is enabled with the table commands.</summary>
    private ToolStrip FieldRow(string label, int labelWidth, StepField field)
    {
        var host = new ToolStripControlHost(field) { AutoSize = false, Size = field.Size, Margin = new Padding(0, Px(1), Px(2), Px(1)) };
        _tableItems.Add(host);
        return Row(RowLabel(label, labelWidth), host);
    }

    [MemberNotNull(nameof(_rescale))]
    private void BuildInterpolateGroup()
    {
        var both = Button("Interpolate", IconFont.Interpolate, "Interpolate the selection in both directions (Shift+I)", () => Run(GridCommand.Interpolate), _gridItems, Purple);
        var vertical = Button("Vertical", IconFont.Vertical, "Interpolate down the columns of the selection (Shift+V)", () => Run(GridCommand.VerticalInterpolate), _gridItems, Purple);
        var horizontal = Button("Horizontal", IconFont.Horizontal, "Interpolate along the rows of the selection (Shift+H)", () => Run(GridCommand.HorizontalInterpolate), _gridItems, Purple);
        // The arrows say enough next to Interpolate.
        vertical.DisplayStyle = horizontal.DisplayStyle = ToolStripItemDisplayStyle.Image;
        _rescale = Button("Rescale Axis", IconFont.Rescale, "Rescale an axis: new breakpoints, with the data resampled so lookups stay the same", () => _form?.RescaleAxis(), null, Purple);
        AddGroup("Interpolate", Column(Row(both, vertical, horizontal), Row(_rescale)));
        DropLabels(7, both, _rescale);
    }

    [MemberNotNull(nameof(_xScaleLabel), nameof(_yScaleLabel), nameof(_showChanges), nameof(_graph))]
    private void BuildViewGroup()
    {
        // Not sized automatically: that gives them a width that ignores the display scaling.
        _scale.AutoSize = _xScale.AutoSize = _yScale.AutoSize = false;
        _scale.Width = _xScale.Width = _yScale.Width = Px(121);
        _tableItems.Add(_scale);
        _xScaleLabel = RowLabel("X axis", 42);
        _yScaleLabel = RowLabel("Y axis", 42);
        _graph = Button("Graph", IconFont.Chart, "Show or hide the graph of this table (Ctrl+G)", () => _form?.ToggleGraph(), null);
        _showChanges = Button("Changes", IconFont.History, "Show changes: the differences from the original values instead of the values", () => _form?.ToggleShowChanges(), null);

        var values = Row(RowLabel("Values", 42), _scale);
        var axes = Column(Row(_xScaleLabel, _xScale), Row(_yScaleLabel, _yScale));
        AddGroup("View", Column(values, Row(_graph, _showChanges)), axes);
        Hide(4, axes);
        Hide(8, values);
        DropLabels(8, _graph, _showChanges);
    }

    private void BuildToolsGroup()
    {
        var definitions = Button("Definitions", IconFont.Library, "Definition Manager: choose the definition files used to recognise images", () => _main.ShowDefinitionManager(), null, Accent);
        var settings = Button("Settings", IconFont.Settings, "Editor settings", () => _main.ShowSettings(), null);
        AddGroup("Tools", Column(Row(definitions), Row(settings)));
        DropLabels(3, definitions, settings);
    }

    // ----- building blocks -----

    /// <summary>Adds a group of columns; its name is only for assistive technology.</summary>
    private void AddGroup(string name, params Control[] columns)
    {
        var group = new RibbonGroup(Line) { AccessibleName = name };
        group.Controls.AddRange(columns);
        _groups.Controls.Add(group);
    }

    /// <summary>The ribbon's two rows, one above the other.</summary>
    private static FlowLayoutPanel Column(ToolStrip top, ToolStrip bottom)
    {
        var panel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0), Padding = new Padding(0), BackColor = Back };
        panel.Controls.Add(top);
        panel.Controls.Add(bottom);
        return panel;
    }

    /// <summary>One row of a column. Every row has the same height, so they line up across the ribbon.</summary>
    private ToolStrip Row(params ToolStripItem[] items)
    {
        var strip = new ToolStrip
        {
            GripStyle = ToolStripGripStyle.Hidden,
            Renderer = _renderer,
            Dock = DockStyle.None,
            AutoSize = true,
            MinimumSize = new Size(0, Px(25)),
            MaximumSize = new Size(0, Px(25)),
            CanOverflow = false,
            LayoutStyle = ToolStripLayoutStyle.HorizontalStackWithOverflow,
            BackColor = Back,
            ImageScalingSize = new Size(Px(16), Px(16)),
            Padding = new Padding(0),
            Margin = new Padding(1, 0, 1, 0),
            ShowItemToolTips = true,
            TabStop = false,
        };
        strip.Items.AddRange(items);
        return strip;
    }

    private ToolStripButton Button(string text, char glyph, string tip, Action action, List<ToolStripItem>? list, Color color = default)
    {
        var button = new ToolStripButton();
        SetUp(button, text, glyph, tip, color);
        button.Click += (_, _) => action();
        list?.Add(button);
        return button;
    }

    /// <summary>A button with a drop-down of related commands.</summary>
    private ToolStripSplitButton SplitButton(string text, char glyph, string tip, Action action, params (string Text, Action Action)[] more)
    {
        var button = new ToolStripSplitButton();
        SetUp(button, text, glyph, tip, IconColor);
        button.ButtonClick += (_, _) => action();
        foreach (var (itemText, itemAction) in more)
            button.DropDownItems.Add(itemText, null, (_, _) => itemAction());
        _tableItems.Add(button);
        return button;
    }

    private void SetUp(ToolStripItem button, string text, char glyph, string tip, Color color)
    {
        button.Text = text;
        button.Image = IconFont.Render(glyph, Px(16), color.IsEmpty ? IconColor : color);
        button.ImageScaling = ToolStripItemImageScaling.None;
        button.TextImageRelation = TextImageRelation.ImageBeforeText;
        button.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText;
        button.ImageAlign = ContentAlignment.MiddleLeft;
        button.TextAlign = ContentAlignment.MiddleLeft;
        button.AutoToolTip = false;
        button.ToolTipText = tip;
        button.Padding = new Padding(Px(3), 0, Px(3), 0);
        button.Margin = new Padding(0, Px(1), 0, Px(1));
    }

    /// <summary>A plain gray caption: visibly different from the bordered controls next to it.</summary>
    private ToolStripLabel RowLabel(string text, int width) => new(text)
    {
        AutoSize = false,
        Width = Px(width),
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = LabelColor,
    };

    // ----- state -----

    public double FineIncrement => ParseOr(_fine.Text, _form?.ActiveTable?.CurrentScale.FineIncrement ?? 1);

    public double CoarseIncrement => ParseOr(_coarse.Text, _form?.ActiveTable?.CurrentScale.CoarseIncrement ?? 1);

    public string FactorText => _factor.Text;

    public string ValueText => _value.Text;

    private static double ParseOr(string text, double fallback) => ValueFormatter.TryParse(text, out var v) ? v : fallback;

    /// <summary>Enables image commands and labels undo/redo for the current image.</summary>
    public void UpdateState(Rom? rom)
    {
        foreach (var item in _romItems)
            item.Enabled = rom != null;
        var history = rom?.History;
        _undo.Enabled = history?.CanUndo == true;
        _redo.Enabled = history?.CanRedo == true;
        _undo.ToolTipText = history?.UndoName is { } u ? $"Undo {u} (Ctrl+Z)" : "Undo (Ctrl+Z)";
        _redo.ToolTipText = history?.RedoName is { } r ? $"Redo {r} (Ctrl+Y)" : "Redo (Ctrl+Y)";
    }

    /// <summary>Shows the steps and scales of the window's active table and enables the table commands.</summary>
    public void Bind(TableEditorForm? form)
    {
        _form = form;
        _binding = true;
        try
        {
            var table = form?.ActiveTable;
            bool editable = table is not (null or TableSwitch);
            foreach (var item in _tableItems)
                item.Enabled = editable;
            foreach (var item in _gridItems)
                item.Enabled = editable && form?.HasGrid == true;
            _showChanges.Enabled = form?.HasGrid == true;
            _showChanges.Checked = form?.ShowingChanges == true;
            _graph.Enabled = form?.GraphAvailable == true;
            _graph.Checked = form?.GraphVisible == true;
            _rescale.Enabled = form?.CanRescaleAxis == true;

            if (table == null || !editable)
            {
                _fine.Text = _coarse.Text = "";
                FillScales(_scale, null);
                FillScales(_xScale, null);
                FillScales(_yScale, null);
                return;
            }

            var scale = table.CurrentScale;
            _fine.Text = scale.FineIncrement.ToString(CultureInfo.CurrentCulture) ?? "";
            _coarse.Text = scale.CoarseIncrement.ToString(CultureInfo.CurrentCulture) ?? "";
            FillScales(_scale, table);
            _xScaleLabel.Text = table is Table3D ? "X axis" : "Axis";
            FillScales(_xScale, XAxis(table));
            FillScales(_yScale, (table as Table3D)?.YAxis);
        }
        finally
        {
            _binding = false;
        }
    }

    private static Table1D? XAxis(Table? table) => table switch
    {
        Table3D t3 => t3.XAxis,
        Table2D t2 => t2.Axis,
        _ => null,
    };

    /// <summary>Lists a table's (or axis's) scalings; disabled when it has none to choose from.</summary>
    private static void FillScales(ToolStripComboBox combo, Table? table)
    {
        combo.Items.Clear();
        if (table == null)
        {
            combo.Enabled = false;
            return;
        }
        if (table.IsStaticDataTable)
        {
            combo.Items.Add("(labels)");
            combo.SelectedIndex = 0;
            combo.Enabled = false;
            return;
        }
        foreach (var s in table.Scales)
            combo.Items.Add(TableForm.ScaleText(s));
        combo.SelectedIndex = table.CurrentScale == null ? -1 : table.Scales.IndexOf(table.CurrentScale);
        combo.Enabled = table.Scales.Count > 1;
    }

    private void ScaleSelected(ToolStripComboBox combo, Table? table)
    {
        if (_binding || _form == null || table == null || table.IsStaticDataTable || combo.SelectedIndex < 0 || combo.SelectedIndex >= table.Scales.Count)
            return;
        table.SetCurrentScale(table.Scales[combo.SelectedIndex]);
        Bind(_form);
        _form.FocusCells();
    }

    /// <summary>Editing the steps changes the scale's increments, as in RomRaider.</summary>
    private void StoreIncrements()
    {
        var scale = _form?.ActiveTable?.CurrentScale;
        if (scale == null)
            return;
        if (ValueFormatter.TryParse(_fine.Text, out var fine))
            scale.FineIncrement = fine;
        if (ValueFormatter.TryParse(_coarse.Text, out var coarse))
            scale.CoarseIncrement = coarse;
    }

    private void IncrementBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Enter or Keys.Escape)
        {
            StoreIncrements();
            e.SuppressKeyPress = true;
            _form?.FocusCells();
        }
    }

    /// <summary>Keeps the typed factor for next time; one that isn't a number is put back.</summary>
    private void StoreFactor()
    {
        if (ValueFormatter.TryParse(_factor.Text, out var factor) && double.IsFinite(factor))
            AppSettings.Current.MultiplyFactor = factor;
        else
            _factor.Text = AppSettings.Current.MultiplyFactor.ToString(CultureInfo.CurrentCulture);
    }

    private void FactorKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyData == (Keys.Control | Keys.M))
        {
            Run(GridCommand.MultiplyByFactor);
            e.SuppressKeyPress = true;
        }
        else if (e.KeyCode is Keys.Enter or Keys.Escape)
        {
            StoreFactor();
            e.SuppressKeyPress = true;
            _form?.FocusCells();
        }
    }

    /// <summary>Starts typing a value: called when a number key is pressed in a table.</summary>
    public void BeginValueEntry(char first)
    {
        if (_form == null || !_value.Enabled)
            return;
        _value.Text = first.ToString();
        _value.Focus();
        _value.SelectionStart = _value.Text.Length;
        _value.SelectionLength = 0;
    }

    private void ValueKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter)
        {
            e.SuppressKeyPress = true;
            if (e.Control)
                Run(GridCommand.Multiply);
            else
                SetValue();
            _form?.FocusCells();
        }
        else if (e.KeyCode == Keys.Escape)
        {
            e.SuppressKeyPress = true;
            _form?.FocusCells();
        }
    }

    private void SetValue() => _form?.SetValue(_value.Text);

    private void Run(GridCommand command) => _form?.RunCommand(command);

    // ----- visuals -----

    /// <summary>A group of columns with a dividing line on its right.</summary>
    private sealed class RibbonGroup : FlowLayoutPanel
    {
        private readonly Color _line;

        public RibbonGroup(Color line)
        {
            _line = line;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            WrapContents = false;
            BackColor = Back;
            Margin = new Padding(0, 0, 3, 0);
            Padding = new Padding(1, 0, 5, 0);
            DoubleBuffered = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using var pen = new Pen(_line);
            e.Graphics.DrawLine(pen, Width - 1, 3, Width - 1, Height - 4);
        }
    }

    private sealed class RibbonRenderer() : ToolStripProfessionalRenderer(new RibbonColors())
    {
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var brush = new SolidBrush(Back);
            e.Graphics.FillRectangle(brush, e.AffectedBounds);
        }
    }

    private sealed class RibbonColors : ProfessionalColorTable
    {
        private static readonly Color Hover = Color.FromArgb(224, 238, 250);
        private static readonly Color HoverBorder = Color.FromArgb(180, 214, 242);
        private static readonly Color Pressed = Color.FromArgb(200, 225, 246);

        public RibbonColors()
        {
            UseSystemColors = false;
        }

        public override Color ButtonSelectedHighlight => Hover;
        public override Color ButtonSelectedGradientBegin => Hover;
        public override Color ButtonSelectedGradientMiddle => Hover;
        public override Color ButtonSelectedGradientEnd => Hover;
        public override Color ButtonSelectedBorder => HoverBorder;
        public override Color ButtonPressedGradientBegin => Pressed;
        public override Color ButtonPressedGradientMiddle => Pressed;
        public override Color ButtonPressedGradientEnd => Pressed;
        public override Color ButtonPressedBorder => HoverBorder;
        public override Color ButtonPressedHighlight => Pressed;
        public override Color ButtonCheckedGradientBegin => Pressed;
        public override Color ButtonCheckedGradientMiddle => Pressed;
        public override Color ButtonCheckedGradientEnd => Pressed;
        public override Color ButtonCheckedHighlight => Pressed;
        public override Color ButtonCheckedHighlightBorder => HoverBorder;
        public override Color CheckBackground => Pressed;
        public override Color CheckSelectedBackground => Hover;
        public override Color CheckPressedBackground => Pressed;
        public override Color ToolStripBorder => Back;
        public override Color ToolStripGradientBegin => Back;
        public override Color ToolStripGradientMiddle => Back;
        public override Color ToolStripGradientEnd => Back;
    }
}
