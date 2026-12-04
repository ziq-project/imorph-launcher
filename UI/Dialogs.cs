namespace iMorphUpdater;

public sealed class InputDialog : Form
{
    private readonly TextBox _tb = Theme.MakeTextBox();

    private InputDialog(string title, string prompt)
    {
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
        ClientSize = new Size(560, 130);

        var lbl = new Label { Text = prompt, Left = 16, Top = 14, Width = 528, Height = 40, ForeColor = Theme.Text };
        _tb.SetBounds(16, 58, 528, 26);
        var ok = Theme.MakeButton("OK", true); ok.SetBounds(344, 90, 96, 30); ok.DialogResult = DialogResult.OK;
        var cancel = Theme.MakeButton("Abbrechen"); cancel.SetBounds(448, 90, 96, 30); cancel.DialogResult = DialogResult.Cancel;
        Controls.AddRange(new Control[] { lbl, _tb, ok, cancel });
        AcceptButton = ok; CancelButton = cancel;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.DarkTitleBar(Handle);
    }

    public static string? Ask(IWin32Window owner, string title, string prompt)
    {
        using var d = new InputDialog(title, prompt);
        return d.ShowDialog(owner) == DialogResult.OK ? d._tb.Text : null;
    }
}

public sealed class ListDialog : Form
{
    private readonly ListBox _list = new();

    private ListDialog(string title, string prompt, IEnumerable<object> items)
    {
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Bg; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9.5f);
        ClientSize = new Size(620, 280);

        var lbl = new Label { Text = prompt, Left = 16, Top = 14, Width = 588, Height = 22 };
        _list.SetBounds(16, 40, 588, 190);
        _list.BackColor = Theme.Panel2; _list.ForeColor = Theme.Text; _list.BorderStyle = BorderStyle.FixedSingle;
        foreach (var i in items) _list.Items.Add(i);
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;

        var ok = Theme.MakeButton("Wiederherstellen", true); ok.SetBounds(400, 240, 112, 30); ok.DialogResult = DialogResult.OK;
        var cancel = Theme.MakeButton("Abbrechen"); cancel.SetBounds(520, 240, 84, 30); cancel.DialogResult = DialogResult.Cancel;
        Controls.AddRange(new Control[] { lbl, _list, ok, cancel });
        AcceptButton = ok; CancelButton = cancel;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.DarkTitleBar(Handle);
    }

    public static BackupInfo? Pick(IWin32Window owner, List<BackupInfo> backups)
    {
        using var d = new ListDialog("Backup wiederherstellen", "Welches Backup soll zurückgespielt werden?", backups.Cast<object>());
        return d.ShowDialog(owner) == DialogResult.OK ? d._list.SelectedItem as BackupInfo : null;
    }
}
