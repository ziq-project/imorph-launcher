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

/// <summary>Dünner, abgerundeter Fortschrittsbalken (unsichtbar bei 0 %).</summary>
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
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Height = 6;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_v <= 0) return;
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var track = new RectangleF(0, 0, Width - 1, Height - 1);
        using (var tp = Round(track, Height / 2f)) using (var tb = new SolidBrush(Color.FromArgb(36, 40, 49))) g.FillPath(tb, tp);
        float w = (float)(track.Width * _v / 100.0);
        if (w < Height) w = Height;
        var fillRect = new RectangleF(0, 0, w, track.Height);
        using var fp = Round(fillRect, Height / 2f);
        using var fb = new System.Drawing.Drawing2D.LinearGradientBrush(fillRect, Color.FromArgb(220, 20, 60), Color.FromArgb(255, 77, 109), 0f);
        g.FillPath(fb, fp);
    }

    internal static System.Drawing.Drawing2D.GraphicsPath Round(RectangleF r, float radius)
    {
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var p = new System.Drawing.Drawing2D.GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}

/// <summary>Status als abgerundete „Pill“ mit farbigem Punkt.</summary>
public sealed class StatusPill : Control
{
    private string _text = "";
    private Color _color = Theme.Muted;
    private const int MaxTextWidth = 540;

    public StatusPill()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Font = new Font("Segoe UI Semibold", 9.5f);
        Height = 30;
        TabStop = false;
    }

    public void Set(string text, Color color)
    {
        _text = text; _color = color;
        int tw = Math.Min(TextRenderer.MeasureText(text, Font).Width, (int)(MaxTextWidth * DeviceDpi / 96.0));
        int w = tw + (int)(44 * DeviceDpi / 96.0);
        int cx = Left + Width / 2;
        if (Parent != null) cx = Parent.ClientSize.Width / 2;
        SetBounds(cx - w / 2, Top, w, Height);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var r = new RectangleF(0, 0, Width - 1, Height - 1);
        using (var path = DarkProgress.Round(r, Height / 2f))
        using (var bg = new SolidBrush(Color.FromArgb(36, _color))) g.FillPath(bg, path);
        float s = DeviceDpi / 96f;
        float dot = 8 * s;
        using (var db = new SolidBrush(_color)) g.FillEllipse(db, 15 * s, (Height - dot) / 2, dot, dot);
        var tr = new Rectangle((int)(30 * s), 0, Width - (int)(42 * s), Height);
        TextRenderer.DrawText(g, _text, Font, tr, _color,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.Left);
    }
}

/// <summary>Großer, abgerundeter Hauptbutton mit Farbverlauf.</summary>
public sealed class RoundButton : Control
{
    private bool _hover, _down;

    public RoundButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        TabStop = true;
        Font = new Font("Segoe UI Semibold", 12f);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Focus(); Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Enter or Keys.Space || base.IsInputKey(keyData);
    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Enter or Keys.Space) OnClick(EventArgs.Empty);
        base.OnKeyUp(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var r = new RectangleF(0, 0, Width - 1, Height - 1);
        Color top = Color.FromArgb(255, 77, 109), bot = Color.FromArgb(220, 20, 60);
        if (!Enabled) { top = Color.FromArgb(90, 52, 62); bot = Color.FromArgb(78, 36, 48); }
        else if (_down) { top = Color.FromArgb(220, 20, 60); bot = Color.FromArgb(180, 15, 50); }
        else if (_hover) { top = Color.FromArgb(255, 100, 128); bot = Color.FromArgb(235, 40, 80); }
        using (var path = DarkProgress.Round(r, 12 * DeviceDpi / 96f))
        using (var br = new System.Drawing.Drawing2D.LinearGradientBrush(r, top, bot, 90f))
            g.FillPath(br, path);
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, Enabled ? Color.White : Color.FromArgb(170, 150, 156),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        if (Focused && ShowFocusCues)
        {
            using var pen = new Pen(Color.FromArgb(120, 255, 255, 255)) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot };
            g.DrawRectangle(pen, 4, 4, Width - 9, Height - 9);
        }
    }
}
