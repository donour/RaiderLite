using RaiderLite.Core.Checksums;
using RaiderLite.Core.Model;

namespace RaiderLite;

/// <summary>
/// Set CRC: gives the image a chosen CRC by changing two bytes in a row that the ECU doesn't use,
/// picked from the tables named "unused" or typed. Stays open after an update to show the result.
/// </summary>
public sealed class SetCrcForm : DialogBase
{
    private const string ManualEntry = "Enter an address...";

    private readonly Rom _rom;
    /// <summary>What the ECU checks, where the definition says; its stored CRC is the CVN.</summary>
    private readonly CrcRegion _checked;
    private readonly ComboBox _region = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 400 };
    private readonly Label _current = new() { AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
    private readonly Label _cvn = new() { AutoSize = true, Margin = new Padding(3, 6, 3, 3), AccessibleName = "CVN now" };
    private readonly ComboBox _pair = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 400 };
    private readonly TextBox _address = new() { Width = 110, AccessibleName = "Address" };
    private readonly TextBox _desired = new() { Width = 110, AccessibleName = "Desired CRC" };
    private readonly Label _change = new() { AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
    private readonly Label _warnings = new() { AutoSize = true, MaximumSize = new Size(510, 0), ForeColor = Color.FromArgb(157, 93, 0), Margin = new Padding(3, 8, 3, 3), UseMnemonic = false };
    private readonly Label _error = new() { AutoSize = true, MaximumSize = new Size(510, 0), ForeColor = Color.FromArgb(196, 43, 28), Margin = new Padding(3, 8, 3, 3), UseMnemonic = false };
    private readonly Label _done = new() { AutoSize = true, MaximumSize = new Size(510, 0), ForeColor = Color.FromArgb(15, 123, 15), Margin = new Padding(3, 8, 3, 3), UseMnemonic = false };
    private CrcPlan? _plan;

    public SetCrcForm(Rom rom, string imageName) : base("Set CRC")
    {
        HelpTopic = "images#set-crc";
        _rom = rom;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        OkButton.Text = "Update";
        DismissButton.Text = "Close";

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Padding = new Padding(10) };
        void Row(string label, Control control)
        {
            layout.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 12, 3) });
            layout.Controls.Add(control);
        }
        void Full(Control control)
        {
            layout.Controls.Add(control);
            layout.SetColumnSpan(control, 2);
        }
        static Control WithHint(Control control, string hint)
        {
            var panel = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            panel.Controls.Add(control);
            panel.Controls.Add(new Label { Text = hint, AutoSize = true, Margin = new Padding(3, 6, 3, 3), ForeColor = SystemColors.GrayText });
            return panel;
        }

        Row("Image", new Label { Text = imageName, AutoSize = true, Margin = new Padding(3, 6, 3, 3), UseMnemonic = false });
        Row("CRC covers", _region);
        var now = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        now.Controls.Add(_current);
        now.Controls.Add(new Label { Text = "CVN now", AutoSize = true, Margin = new Padding(24, 6, 9, 3) });
        now.Controls.Add(_cvn);
        Row("CRC now", now);
        Row("Bytes to change", _pair);
        Row("Address", WithHint(_address, "hex; this byte and the next one change"));
        Row("Desired CRC", WithHint(_desired, "hex, up to FFFF"));
        Row("New values", _change);
        Full(_warnings);
        Full(_error);
        Full(_done);
        Controls.Add(layout);
        layout.BringToFront();

        var regions = CrcSetter.Regions(rom);
        _checked = regions[0];
        _region.Items.AddRange([.. regions]);
        _region.Enabled = regions.Count > 1;
        _region.SelectedIndex = 0;
        // The CRC the image already claims to have is the one the ECU expects.
        if (_checked.TryReadStoredCrc(rom, out ushort stored))
            _desired.Text = Hex(stored);

        _pair.Items.AddRange([.. CrcSetter.UnusedPairs(rom), ManualEntry]);
        _pair.SelectedIndexChanged += (_, _) => PairChanged();
        _pair.SelectedIndex = 0;

        _region.SelectedIndexChanged += (_, _) => Recalculate();
        _address.TextChanged += (_, _) => Recalculate();
        _desired.TextChanged += (_, _) => Recalculate();
        Recalculate();
        Shown += (_, _) =>
        {
            _desired.Focus();
            _desired.SelectAll();
        };
    }

    /// <summary>The last update made, or null if there was none.</summary>
    public CrcPlan? Applied { get; private set; }

    private static string Hex(int value) => $"0x{value:X4}";

    private void PairChanged()
    {
        // Typing starts from the address last picked.
        if (_pair.SelectedItem is UnusedPair pair)
            _address.Text = Hex(pair.Address);
        _address.ReadOnly = _pair.SelectedItem is UnusedPair;
    }

    private void Recalculate()
    {
        if (_region.SelectedItem is not CrcRegion region)
            return;
        _plan = null;
        _done.Visible = false;
        _current.Text = $"{Hex(Crc16.Compute(_rom.Binary.AsSpan(region.Start, region.Length)))} (CRC-16/ARC)";
        _cvn.Text = _checked.TryReadStoredCrc(_rom, out ushort stored) ? $"{Hex(stored)} (stored at {Hex(_checked.StoredAt)})" : "not in the definition";

        string? error = null;
        if (!HexUtil.TryHexToInt(_address.Text, out int address) || address < 0)
            error = "Enter the address of the first byte to change, in hex.";
        else if (!HexUtil.TryHexToInt(_desired.Text, out int desired) || desired is < 0 or > 0xFFFF)
            error = "Enter the desired CRC: a hex number from 0 to FFFF.";
        else
            _plan = CrcSetter.Plan(_rom, region, address, (ushort)desired);

        error ??= _plan?.Error;
        _change.Text = _plan is not { CanApply: true } plan ? ""
            : plan.NewBytes.SequenceEqual(plan.OldBytes) ? "No change needed"
            : string.Join("     ", plan.NewBytes.Select((b, i) => $"{Hex(plan.Address + i)}: {plan.OldBytes[i]:X2} → {b:X2}"));
        _warnings.Text = string.Join(Environment.NewLine, (_plan?.Warnings ?? []).Select(w => "⚠ " + w));
        _warnings.Visible = _warnings.Text.Length > 0;
        _error.Text = error ?? "";
        _error.Visible = error != null;
        OkButton.Enabled = error == null;
    }

    protected override void OnOk(EventArgs e)
    {
        DialogResult = DialogResult.None;
        if (_plan is not { CanApply: true } plan)
            return;
        try
        {
            plan.Apply();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ImageReadOnlyException)
        {
            MessageBox.Show(this, ex.Message, "CRC not set", MessageBoxButtons.OK, MessageBoxIcon.Information);
            Recalculate();
            return;
        }
        Applied = plan;
        // Works the CRC out again from the image, so "CRC now" is the actual result.
        Recalculate();
        _done.Text = $"The CRC is now {Hex(plan.Desired)}. Save the image to keep it; editing the image again changes the CRC.";
        _done.Visible = true;
    }
}
