namespace RaiderLite;

/// <summary>Base for the small fixed dialogs: OK/Cancel buttons along the bottom.</summary>
public abstract class DialogBase : Form
{
    protected readonly FlowLayoutPanel ButtonPanel = new()
    {
        Dock = DockStyle.Bottom,
        FlowDirection = FlowDirection.RightToLeft,
        AutoSize = true,
        Padding = new Padding(8),
    };
    private bool _scaled;

    protected DialogBase(string title, bool cancel = true)
    {
        Text = title;
        Font = UiFonts.Regular;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowIcon = false;

        var ok = new Button { Text = cancel ? "OK" : "Close", DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = new Size(80, 0) };
        ok.Click += (_, e) => OnOk(e);
        ButtonPanel.Controls.Add(ok);
        AcceptButton = ok;
        OkButton = ok;
        if (cancel)
        {
            var cancelButton = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(80, 0) };
            ButtonPanel.Controls.Add(cancelButton);
            CancelButton = cancelButton;
            DismissButton = cancelButton;
        }
        else
        {
            CancelButton = ok;
            DismissButton = ok;
        }
        Controls.Add(ButtonPanel);
    }

    /// <summary>
    /// The sizes in these dialogs are written for 100% display scaling, but the text follows the
    /// scaling: everything else follows it here, once, just before the window is made. The columns of
    /// a list are the exception: they have to be scaled where they are added.
    /// </summary>
    protected override void CreateHandle()
    {
        if (!_scaled)
        {
            _scaled = true;
            if (DeviceDpi != 96)
            {
                Scale(new SizeF(DeviceDpi / 96f, DeviceDpi / 96f));
                ResetButtons(this);
            }
        }
        base.CreateHandle();
    }

    /// <summary>
    /// Buttons had grown to fit their text, which was scaled already, and were then scaled again:
    /// they grow once more from the usual size of a button.
    /// </summary>
    private void ResetButtons(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            if (child is Button { AutoSize: true })
                child.Size = LogicalToDeviceUnits(new Size(75, 23));
            ResetButtons(child);
        }
    }

    /// <summary>The OK (or Close) button.</summary>
    protected Button OkButton { get; }

    /// <summary>The Cancel button, or the only button of a dialog without one.</summary>
    protected Button DismissButton { get; }

    /// <summary>
    /// The help page about this dialog ("id" or "id#anchor"): F1 and the title bar's ? button
    /// open it. Null for none.
    /// </summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string? HelpTopic
    {
        get;
        set
        {
            field = value;
            HelpButton = value != null;
        }
    }

    protected override void OnHelpButtonClicked(System.ComponentModel.CancelEventArgs e)
    {
        // Open the page rather than entering the "click a control" help mode.
        e.Cancel = true;
        if (HelpTopic != null)
            HelpForm.ShowTopic(HelpTopic);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F1 && HelpTopic != null)
        {
            HelpForm.ShowTopic(HelpTopic);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected virtual void OnOk(EventArgs e)
    {
    }
}
