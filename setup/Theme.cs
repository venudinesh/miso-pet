using System.Drawing.Drawing2D;

namespace Miso.Setup;

/// <summary>Palette and the three custom controls the wizard needs.</summary>
internal static class Theme
{
    public static readonly Color Back = Color.FromArgb(0x0E, 0x0F, 0x11);
    public static readonly Color Rail = Color.FromArgb(0x0A, 0x0B, 0x0D);
    public static readonly Color Panel = Color.FromArgb(0x16, 0x18, 0x1C);
    public static readonly Color Field = Color.FromArgb(0x1C, 0x1F, 0x24);
    public static readonly Color Line = Color.FromArgb(0x2A, 0x2D, 0x33);
    public static readonly Color Text = Color.FromArgb(0xE8, 0xEA, 0xED);
    public static readonly Color Muted = Color.FromArgb(0x8A, 0x8F, 0x98);
    public static readonly Color Dim = Color.FromArgb(0x5C, 0x61, 0x69);
    public static readonly Color Accent = Color.FromArgb(0x3D, 0xD6, 0x8C);
    public static readonly Color AccentDim = Color.FromArgb(0x1E, 0x5C, 0x42);
    public static readonly Color Warn = Color.FromArgb(0xF0, 0x9A, 0x4B);
    public static readonly Color Bad = Color.FromArgb(0xE5, 0x6B, 0x6B);

    public static readonly Font Title = new("Segoe UI Semibold", 19f, FontStyle.Regular, GraphicsUnit.Point);
    public static readonly Font Head = new("Segoe UI Semibold", 12.5f, FontStyle.Regular, GraphicsUnit.Point);
    public static readonly Font Body = new("Segoe UI", 9.75f, FontStyle.Regular, GraphicsUnit.Point);
    public static readonly Font Small = new("Segoe UI", 8.75f, FontStyle.Regular, GraphicsUnit.Point);
    public static readonly Font Mono = new("Consolas", 8.5f, FontStyle.Regular, GraphicsUnit.Point);

    public static Label Label(string text, Font font, Color colour, int x, int y, int w = 0, int h = 0)
    {
        var l = new Label
        {
            Text = text,
            Font = font,
            ForeColor = colour,
            BackColor = Back,
            AutoSize = w == 0,
            Location = new Point(x, y),
        };

        if (w != 0)
        {
            // AutoSize=false plus a fixed width is what makes Label wrap.
            // Do not set MaximumSize here: on a non-autosizing control a zero
            // height in MaximumSize clamps the control to nothing.
            l.AutoSize = false;
            l.Width = w;
            l.Height = h == 0 ? 22 : h;
        }

        return l;
    }

    public static void Style(Control c)
    {
        c.BackColor = Back;
        c.ForeColor = Text;
        c.Font = Body;
    }

    /// <summary>Round a rectangle's corners without touching the rest of the clip.</summary>
    public static GraphicsPath Round(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        int d = Math.Max(1, radius * 2);
        if (d > r.Width) d = r.Width;
        if (d > r.Height) d = r.Height;

        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d - 1, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d - 1, r.Bottom - d - 1, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d - 1, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>
    /// Fills a control's client area with its parent's background. Every control
    /// here sets AllPaintingInWmPaint, which means the framework will not paint
    /// the background for us - without this, hidden pages bleed through.
    /// </summary>
    public static void Erase(Control c, Graphics g)
    {
        Color back = c.BackColor;
        if (back.A < 255) back = c.Parent?.BackColor ?? Back;
        using var brush = new SolidBrush(back);
        g.FillRectangle(brush, c.ClientRectangle);
    }

    /// <summary>Windows 11 dark title bar. Ignored on older builds.</summary>
    public static void DarkTitleBar(IntPtr hwnd)
    {
        int on = 1;
        // 20 = DWMWA_USE_IMMERSIVE_DARK_MODE (Win10 20H1+), 19 = pre-20H1.
        if (DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int)) != 0)
            DwmSetWindowAttribute(hwnd, 19, ref on, sizeof(int));

        // Rounded corners: 33 = DWMWA_WINDOW_CORNER_PREFERENCE, 2 = round.
        int round = 2;
        DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}

/// <summary>Flat button with hover, an accent variant, and a disabled look.</summary>
internal sealed class FlatButton : Button
{
    private bool _hot;
    private bool _down;

    public bool Accent { get; init; }
    public bool Quiet { get; init; }

    public FlatButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                 | ControlStyles.ResizeRedraw | ControlStyles.UserPaint
                 | ControlStyles.Opaque, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Font = Theme.Body;
        Height = 34;
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hot = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.Erase(this, g);

        Color fill, ink, edge;
        if (!Enabled)
        {
            fill = Quiet ? Theme.Back : Theme.Field;
            ink = Theme.Dim;
            edge = Theme.Line;
        }
        else if (Accent)
        {
            fill = _down ? Color.FromArgb(0x34, 0xB8, 0x77)
                 : _hot ? Color.FromArgb(0x4A, 0xE3, 0x9A)
                 : Theme.Accent;
            ink = Color.FromArgb(0x07, 0x1A, 0x11);
            edge = fill;
        }
        else if (Quiet)
        {
            fill = _down ? Theme.Panel : _hot ? Theme.Field : Theme.Back;
            ink = _hot ? Theme.Text : Theme.Muted;
            edge = Color.Transparent;
        }
        else
        {
            fill = _down ? Color.FromArgb(0x24, 0x28, 0x2E) : _hot ? Theme.Field : Theme.Panel;
            ink = Theme.Text;
            edge = _hot ? Theme.Line : Color.FromArgb(0x22, 0x25, 0x2B);
        }

        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = Theme.Round(r, 7))
        {
            using var brush = new SolidBrush(fill);
            g.FillPath(brush, path);
            if (edge != Color.Transparent)
            {
                using var pen = new Pen(edge);
                g.DrawPath(pen, path);
            }
        }

        TextRenderer.DrawText(g, Text, Font, r, ink,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}

/// <summary>
/// Opaque page container. It deliberately does not paint itself: a custom
/// OnPaint combined with double buffering only updates the invalidated part of
/// the back buffer, so rows the previous page left behind can survive a page
/// switch as a one-pixel ghost. Letting WinForms erase the background with
/// BackColor covers the whole client area every time.
/// </summary>
internal sealed class BufferedPanel : Panel
{
    public BufferedPanel()
    {
        ResizeRedraw = true;
    }
}

/// <summary>Checkbox that draws itself, because the stock one is a white box.</summary>
internal sealed class FlatCheck : CheckBox
{
    private bool _hot;

    public FlatCheck()
    {
        // Deliberately not AllPaintingInWmPaint and not Opaque. Those two tell
        // WinForms to leave the background alone, and with a partial invalid
        // region the control then never repaints its own edge pixels - the row
        // shows whatever the previous page left there. Letting the framework
        // erase the background with BackColor keeps every pixel honest.
        SetStyle(ControlStyles.UserPaint, true);

        BackColor = Theme.Back;
        Font = Theme.Body;
        ForeColor = Theme.Text;

        // CheckBox defaults to AutoSize, which measures against the stock
        // layout and fights the width the caller sets. This control draws its
        // own box, so the size is always the caller's.
        AutoSize = false;
        Height = 24;
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hot = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.Erase(this, g);

        int box = 17;
        int top = (Height - box) / 2;
        var r = new Rectangle(1, top, box, box);

        using (var path = Theme.Round(r, 4))
        {
            using var fill = new SolidBrush(Checked ? Theme.Accent : _hot ? Theme.Field : Theme.Panel);
            g.FillPath(fill, path);

            if (!Checked)
            {
                using var pen = new Pen(_hot ? Theme.Dim : Theme.Line);
                g.DrawPath(pen, path);
            }
        }

        if (Checked)
        {
            using var pen = new Pen(Color.FromArgb(0x07, 0x1A, 0x11), 2f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
            };
            g.DrawLines(pen,
            [
                new PointF(r.X + 4.2f, r.Y + 8.6f),
                new PointF(r.X + 7.4f, r.Y + 11.8f),
                new PointF(r.X + 12.8f, r.Y + 5.2f),
            ]);
        }

        TextRenderer.DrawText(g, Text, Font,
            new Rectangle(box + 9, 0, Width - box - 9, Height),
            Enabled ? ForeColor : Theme.Dim,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        // The top row of a child window that lands on a fractional device pixel
        // is only half covered by the child, and the parent's erase is clipped to
        // exclude the child's rect - so the row keeps half of whatever the
        // previous page painted there. Repaint it from inside, last.
        using var edge = new SolidBrush(BackColor);
        g.FillRectangle(edge, 0, 0, Width, 1);
    }
}

/// <summary>A 4px progress bar that actually accepts a colour.</summary>
internal sealed class FlatProgress : Control
{
    private double _value;

    public double Value
    {
        get => _value;
        set { _value = Math.Clamp(value, 0, 1); Invalidate(); }
    }

    public bool Indeterminate { get; set; }

    public FlatProgress()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                 | ControlStyles.ResizeRedraw | ControlStyles.UserPaint
                 | ControlStyles.Opaque, true);
        Height = 4;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.Erase(this, g);

        using (var track = new SolidBrush(Theme.Field))
            g.FillRectangle(track, 0, 0, Width, Height);

        double v = _value;
        if (Indeterminate) v = 0.32;

        int w = (int)(Width * v);
        if (w < 2) return;

        using var bar = new SolidBrush(Theme.Accent);
        g.FillRectangle(bar, 0, 0, w, Height);
    }
}
