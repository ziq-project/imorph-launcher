using System.ComponentModel;
using System.Runtime.InteropServices;

namespace iMorphUpdater;

public static class Theme
{
    public static readonly Color Bg = Color.FromArgb(20, 22, 26);
    public static readonly Color Panel = Color.FromArgb(28, 31, 38);
    public static readonly Color Panel2 = Color.FromArgb(36, 40, 49);
    public static readonly Color Border = Color.FromArgb(56, 62, 74);
    public static readonly Color Text = Color.FromArgb(232, 234, 238);
    public static readonly Color Muted = Color.FromArgb(139, 146, 160);
    public static readonly Color Accent = Color.FromArgb(220, 20, 60);
    public static readonly Color Ok = Color.FromArgb(74, 201, 126);
    public static readonly Color Warn = Color.FromArgb(240, 180, 60);
    public static readonly Color Err = Color.FromArgb(255, 100, 100);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>Dunkle Titelleiste (Windows 10 2004+ / 11). Fehler werden ignoriert.</summary>
    public static void DarkTitleBar(IntPtr handle)
    {
        try { int v = 1; DwmSetWindowAttribute(handle, 20, ref v, sizeof(int)); } catch { }
    }

    public static Button MakeButton(string text, bool primary = false)
    {
        var b = new Button
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Accent : Panel2,
            ForeColor = Text,
            Cursor = Cursors.Hand,
            Font = new Font("Segoe UI Semibold", 9.5f),
            UseVisualStyleBackColor = false,
        };
        b.FlatAppearance.BorderColor = primary ? Accent : Border;
        b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(240, 50, 85) : Color.FromArgb(48, 53, 64);
        b.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(180, 15, 50) : Color.FromArgb(28, 31, 38);
        return b;
    }

    public static TextBox MakeTextBox() => new()
    {
        BackColor = Panel2,
        ForeColor = Text,
        BorderStyle = BorderStyle.FixedSingle,
        Font = new Font("Segoe UI", 9.5f),
    };
}

public sealed class DarkProgress : Control
{
    private double _v;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public double Value
    {
        get => _v;
        set { _v = Math.Clamp(value, 0, 100); Invalidate(); }
    }

    public DarkProgress()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Height = 12;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Theme.Panel2);
        using var fill = new SolidBrush(Theme.Accent);
        e.Graphics.FillRectangle(fill, 0, 0, (int)(Width * _v / 100.0), Height);
        using var pen = new Pen(Theme.Border);
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }
}
