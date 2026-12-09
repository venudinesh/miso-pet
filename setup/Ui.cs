using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Miso.Setup;

/// <summary>
/// The look of the wizard: a black pane with a notch hanging in its top edge,
/// the same shape the pet lives in. Two rules hold it together — one accent
/// (amber) spent only on state, and one plate of quiet type.
/// </summary>
internal static class Ui
{
    // ---- palette

    public static readonly Color Void  = Color.FromArgb(8, 9, 10);
    public static readonly Color Ink   = Color.FromArgb(17, 19, 21);
    public static readonly Color Slate = Color.FromArgb(26, 29, 32);
    public static readonly Color Hair  = Color.FromArgb(43, 47, 51);
    public static readonly Color Bone  = Color.FromArgb(237, 234, 226);
    public static readonly Color Ash   = Color.FromArgb(134, 139, 145);
    public static readonly Color Cat   = Color.FromArgb(226, 162, 72);
    public static readonly Color Bad   = Color.FromArgb(219, 114, 95);

    public static readonly Color Good = Cat;

    // ---- type

    private static readonly string[] DisplayNames =
        { "Bahnschrift", "Segoe UI Variable Display", "Segoe UI" };

    private static readonly string[] TextNames =
        { "Segoe UI Variable Text", "Segoe UI" };

    private static readonly string[] MonoNames =
        { "Cascadia Mono", "Consolas", "Courier New" };

    private static string _display = "";
    private static string _text    = "";
    private static string _mono    = "";

    private static string DisplayFace => _display.Length > 0 ? _display : _display = Pick(DisplayNames);
    private static string TextFace    => _text.Length    > 0 ? _text    : _text    = Pick(TextNames);
    private static string MonoFace    => _mono.Length    > 0 ? _mono    : _mono    = Pick(MonoNames);

    private static string Pick(string[] names)
    {
        var families = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var f in FontFamily.Families) families.Add(f.Name);

        foreach (var n in names)
            if (families.Contains(n)) return n;

        return "Segoe UI";
    }

    private static Font? _displayBig, _displayMid, _body, _bodySmall, _micro;

    public static Font DisplayBig  => _displayBig  ??= new Font(DisplayFace, 24f,   FontStyle.Regular, GraphicsUnit.Point);
    public static Font DisplayMid  => _displayMid  ??= new Font(DisplayFace, 14f,   FontStyle.Regular, GraphicsUnit.Point);
    public static Font BodyFont    => _body        ??= new Font(TextFace,    9.75f, FontStyle.Regular, GraphicsUnit.Point);
    public static Font BodySmall   => _bodySmall   ??= new Font(TextFace,    9f,    FontStyle.Regular, GraphicsUnit.Point);
    public static Font MicroFont   => _micro       ??= new Font(MonoFace,    8.25f, FontStyle.Regular, GraphicsUnit.Point);

    // ---- scaling
    //
    // Every coordinate in this wizard is written for 96 dpi and multiplied by
    // the window's own scale, because the forms run with AutoScaleMode.None and
    // paint themselves. Point-sized fonts scale on their own.

    public static float Scale(Control c) => c.DeviceDpi / 96f;

    public static int Px(Control c, double v) => (int)Math.Round(v * Scale(c));

    // ---- shapes

    public static GraphicsPath Round(Rectangle r, int radius)
    {
        var p = new GraphicsPath();

        if (radius <= 0 || r.Width <= 0 || r.Height <= 0)
        {
            p.AddRectangle(r);
            return p;
        }

        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));

        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();

        return p;
    }

    public static void Fill(Graphics g, GraphicsPath path, Color color)
    {
        using var b = new SolidBrush(color);
        g.FillPath(b, path);
    }

    // ---- window

    /// <summary>
    /// A borderless window that paints its own edge, draws itself double-buffered,
    /// and lets the top band drag it like a title bar.
    /// </summary>
    internal class UiWindow : Form
    {
        protected int DragBand => Ui.Px(this, 92);

        public UiWindow()
        {
            FormBorderStyle = FormBorderStyle.None;
            BackColor       = Ink;
            ForeColor       = Bone;
            Font            = BodyFont;
            AutoScaleMode   = AutoScaleMode.None;
            StartPosition   = FormStartPosition.CenterScreen;
            MaximizeBox     = false;
            MinimizeBox     = false;
            KeyPreview      = true;
            ShowIcon        = false;
            DoubleBuffered  = true;

            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);

            // Windows 11 rounds a borderless window at the compositor instead of
            // asking us to clip a region, which would break child hit-testing.
            var round = 2;
            try { Native.DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int)); }
            catch { }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            using var pen = new Pen(Hair);
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_NCHITTEST = 0x84;

            base.WndProc(ref m);

            if (m.Msg == WM_NCHITTEST && (int)m.Result == 1)
            {
                var p = PointToClient(Cursor.Position);
                if (p.Y >= 0 && p.Y < DragBand) m.Result = (IntPtr)2; // HTCAPTION
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) Close();
            base.OnKeyDown(e);
        }
    }

    private static class Native
    {
        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, string lParam);
    }

    // ---- buttons

    internal enum Kind { Primary, Ghost, Quiet }

    internal sealed class UiButton : Button
    {
        private Kind _kind;
        private bool _hover, _down;

        /// <summary>Lets a page promote a button once the flow settles, so the
        /// same control can be quiet on one page and primary on the next.</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Kind Kind
        {
            get => _kind;
            set { _kind = value; Invalidate(); }
        }

        public UiButton(string text, Kind kind = Kind.Ghost)
        {
            _kind = kind;

            Text      = text;
            Font      = BodyFont;
            Cursor    = Cursors.Hand;
            FlatStyle = FlatStyle.Flat;
            TabStop   = true;
            Height    = Ui.Px(this, 34);

            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            BackColor = Ink;
            Fit();
        }

        public void Fit()
        {
            var pad = Ui.Px(this, 22);
            Width   = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding).Width + pad * 2;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true;  Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var r  = new Rectangle(0, 0, Width - 1, Height - 1);
            var rd = Ui.Px(this, 7);
            var live = Enabled;

            Color fill, edge, text;

            switch (_kind)
            {
                case Kind.Primary:
                    fill = !live ? Slate : _down ? Color.FromArgb(210, 205, 194) : _hover ? Color.White : Bone;
                    edge = Color.Empty;
                    text = Ink;
                    break;

                case Kind.Ghost:
                    fill = !live ? Color.Transparent : _down ? Slate : _hover ? Slate : Color.Transparent;
                    edge = live && _hover ? Color.FromArgb(66, 71, 76) : Hair;
                    text = live ? Bone : Ash;
                    break;

                default:
                    fill = _hover && live ? Slate : Color.Transparent;
                    edge = Color.Empty;
                    text = live ? (_hover ? Bone : Ash) : Color.FromArgb(74, 78, 82);
                    break;
            }

            using (var path = Ui.Round(r, rd))
            {
                if (fill != Color.Empty && fill != Color.Transparent) Ui.Fill(g, path, fill);

                if (edge != Color.Empty)
                {
                    using var pen = new Pen(edge);
                    using var inner = Ui.Round(new Rectangle(0, 0, r.Width, r.Height), rd);
                    g.DrawPath(pen, inner);
                }

                if (Focused && ShowFocusCues && live)
                {
                    using var pen = new Pen(Color.FromArgb(120, Cat));
                    using var ring = Ui.Round(Rectangle.Inflate(r, -Ui.Px(this, 2), -Ui.Px(this, 2)), rd);
                    g.DrawPath(pen, ring);
                }
            }

            TextRenderer.DrawText(g, Text, Font, r, text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }
    }

    // ---- checkbox

    internal sealed class UiCheck : CheckBox
    {
        private bool _hover;

        public UiCheck(string text)
        {
            Text     = text;
            Font     = BodySmall;
            AutoSize = false;
            Cursor   = Cursors.Hand;
            Height   = Ui.Px(this, 26);

            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            BackColor = Ink;
            Fit();
        }

        public void Fit()
        {
            var box = Ui.Px(this, 15);
            var gap = Ui.Px(this, 11);
            var pad = Ui.Px(this, 4);

            Width = box + gap +
                    TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding).Width +
                    pad * 2;
        }

        protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
        protected override void OnMouseEnter(EventArgs e) { _hover = true;  Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var side = Ui.Px(this, 15);
            var box  = new Rectangle(0, (Height - side) / 2, side - 1, side - 1);
            var rd   = Ui.Px(this, 4);

            using (var path = Ui.Round(box, rd))
            {
                if (Checked)
                {
                    Ui.Fill(g, path, Enabled ? Cat : Color.FromArgb(96, 78, 52));
                }
                else
                {
                    Ui.Fill(g, path, _hover && Enabled ? Color.FromArgb(34, 38, 42) : Slate);

                    using var pen = new Pen(_hover && Enabled ? Color.FromArgb(72, 77, 82) : Hair);
                    g.DrawPath(pen, path);
                }

                if (Focused && ShowFocusCues && Enabled)
                {
                    using var pen = new Pen(Color.FromArgb(120, Cat));
                    using var ring = Ui.Round(Rectangle.Inflate(box, Ui.Px(this, 3), Ui.Px(this, 3)), rd + 2);
                    g.DrawPath(pen, ring);
                }
            }

            if (Checked)
            {
                var w = Ui.Px(this, 2);
                using var pen = new Pen(Ink, w) { StartCap = LineCap.Round, EndCap = LineCap.Round };

                var x = box.X + box.Width;
                var y = box.Y + box.Height;

                g.DrawLines(pen, new[]
                {
                    new PointF(box.X + box.Width * 0.26f, y - box.Height * 0.46f),
                    new PointF(box.X + box.Width * 0.44f, y - box.Height * 0.26f),
                    new PointF(x - box.Width * 0.20f, box.Y + box.Height * 0.30f),
                });
            }

            var textRect = new Rectangle(side + Ui.Px(this, 11), 0,
                                         Width - side - Ui.Px(this, 11), Height);

            TextRenderer.DrawText(g, Text, Font, textRect,
                Enabled ? (_hover ? Bone : Color.FromArgb(205, 201, 193)) : Color.FromArgb(86, 90, 94),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }
    }

    // ---- path field

    /// <summary>A rounded field with its own border, because a native TextBox
    /// cannot be given one that survives a dark theme.</summary>
    internal sealed class UiField : Panel
    {
        private bool _focus;

        public TextBox Input { get; } = new()
        {
            BorderStyle = BorderStyle.None,
            BackColor   = Slate,
            ForeColor   = Bone,
            Font        = BodyFont,
        };

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string Placeholder
        {
            get => _placeholder;
            set { _placeholder = value ?? ""; ApplyCue(); }
        }

        private string _placeholder = "";

        public UiField()
        {
            BackColor = Ink;
            Height    = Ui.Px(this, 38);

            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            Controls.Add(Input);

            Input.GotFocus     += (_, _) => { _focus = true;  Invalidate(); };
            Input.LostFocus    += (_, _) => { _focus = false; Invalidate(); };
            Input.HandleCreated += (_, _) => ApplyCue();
        }

        private void ApplyCue()
        {
            if (_placeholder.Length == 0 || !Input.IsHandleCreated) return;

            // EM_SETCUEBANNER: the edit box draws the hint itself, so it sits
            // above the field's own paint and never fights the caret.
            Native.SendMessage(Input.Handle, 0x1501, (IntPtr)1, _placeholder);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);

            var pad  = Ui.Px(this, 13);
            var line = Input.PreferredHeight;

            Input.SetBounds(pad, (Height - line) / 2, Math.Max(10, Width - pad * 2), line);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var r  = new Rectangle(0, 0, Width - 1, Height - 1);
            var rd = Ui.Px(this, 7);

            using var path = Ui.Round(r, rd);

            Ui.Fill(g, path, Slate);

            using var pen = new Pen(_focus ? Cat : Hair);
            g.DrawPath(pen, path);

            if (Placeholder.Length == 0 || Input.TextLength > 0) return;

            // The hint sits under the native edit box, which is empty here, so
            // it never fights the caret.
            TextRenderer.DrawText(g, Placeholder, Input.Font,
                new Rectangle(Input.Left, Input.Top, Input.Width, Input.Height),
                Color.FromArgb(96, Ash),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }
    }

    // ---- the notch

    /// <summary>
    /// The notch that hangs out of the top edge of the window. It carries the
    /// current step, and while work is running it carries the stage and a sweep
    /// along its lower edge — the only motion in this window.
    /// </summary>
    internal sealed class UiPill : Control
    {
        private readonly System.Windows.Forms.Timer _timer = new() { Interval = 16 };
        private float _phase;
        private string _step = "";
        private string _stage = "";
        private bool _busy;

        public UiPill()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            BackColor = Ink;
            Height    = Ui.Px(this, 30);
            _timer.Tick += (_, _) => { _phase += 0.014f; if (_phase > 2.4f) _phase = 0; Invalidate(); };
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string Step
        {
            get => _step;
            set { _step = value; Invalidate(); }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string Stage
        {
            get => _stage;
            set { _stage = value; Invalidate(); }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool Busy
        {
            get => _busy;
            set
            {
                if (_busy == value) return;

                _busy = value;
                _phase = 0;

                if (value) _timer.Start(); else _timer.Stop();

                Invalidate();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _timer.Dispose();
            base.Dispose(disposing);
        }

        // The pill is part of the window's drag band, not a place to click.
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84) { m.Result = (IntPtr)2; return; }
            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            var rad  = Ui.Px(this, 15);
            var body = new Rectangle(0, -rad, Width, Height + rad);

            using (var path = Ui.Round(body, rad))
            {
                Ui.Fill(g, path, Void);

                using var pen = new Pen(Hair);
                g.DrawPath(pen, path);
            }

            var text = _busy && _stage.Length > 0 ? _stage : _step;

            TextRenderer.DrawText(g, text, BodySmall,
                new Rectangle(0, 0, Width, Height - Ui.Px(this, 2)),
                _busy ? Cat : Ash,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);

            if (!_busy) return;

            // The sweep: a short amber run along the bottom edge, wrapped.
            var h   = Math.Max(2, Ui.Px(this, 2));
            var y   = Height - h - Ui.Px(this, 3);
            var seg = (int)(Width * 0.34f);
            var x   = (int)(_phase * (Width + seg)) - seg;

            var clip = new Rectangle(0, 0, Width, Height - h);
            g.SetClip(clip);

            using (var brush = new LinearGradientBrush(
                       new Rectangle(x, y, seg, h),
                       Color.FromArgb(0,   Cat),
                       Color.FromArgb(0,   Cat),
                       LinearGradientMode.Horizontal))
            {
                var blend = new ColorBlend(3)
                {
                    Colors    = new[] { Color.FromArgb(0, Cat), Cat, Color.FromArgb(0, Cat) },
                    Positions = new[] { 0f, 0.5f, 1f },
                };

                brush.InterpolationColors = blend;
                g.FillRectangle(brush, x, y, seg, h);
            }
        }
    }

    // ---- text helpers

    public static Label Text(string text, Font font, Color color, int width)
    {
        return new Label
        {
            Text        = text,
            Font        = font,
            ForeColor   = color,
            BackColor   = Ink,
            AutoSize    = true,
            UseMnemonic = false,
            MaximumSize = new Size(width, 0),
        };
    }

    /// <summary>Labels treat '&amp;' as a mnemonic prefix; product text must not.</summary>
    public static void NoMnemonic(Control root)
    {
        foreach (Control c in root.Controls)
        {
            if (c is Label l) l.UseMnemonic = false;
            NoMnemonic(c);
        }
    }

    // ---- the mark

    /// <summary>The pet's head, drawn rather than shipped as a bitmap: two ears,
    /// one round face, two eyes cut out of the fill. It reads at 16 px.</summary>
    internal sealed class CatMark : Control
    {
        public CatMark()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            BackColor = Ink;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float w = Width, h = Height;
            if (w < 4 || h < 4) return;

            using var brush = new SolidBrush(Cat);

            // Face: a wide dome with a flat base.
            var face = new GraphicsPath();
            face.AddArc(0.04f * w, 0.26f * h, 0.92f * w, 0.74f * h, 180, 180);
            face.AddLine(0.96f * w, 0.92f * h, 0.04f * w, 0.92f * h);
            face.CloseFigure();
            g.FillPath(brush, face);

            // Ears.
            using (var ears = new GraphicsPath())
            {
                ears.AddPolygon(new[]
                {
                    new PointF(0.10f * w, 0.34f * h),
                    new PointF(0.16f * w, 0.02f * h),
                    new PointF(0.40f * w, 0.26f * h),
                });

                ears.AddPolygon(new[]
                {
                    new PointF(0.90f * w, 0.34f * h),
                    new PointF(0.84f * w, 0.02f * h),
                    new PointF(0.60f * w, 0.26f * h),
                });

                g.FillPath(brush, ears);
            }

            // Eyes, cut back out of the fill.
            using var ink = new SolidBrush(Ink);
            var ew = Math.Max(1.4f, 0.09f * w);
            var eh = Math.Max(2.2f, 0.15f * h);

            g.FillEllipse(ink, 0.30f * w - ew / 2, 0.56f * h, ew, eh);
            g.FillEllipse(ink, 0.70f * w - ew / 2, 0.56f * h, ew, eh);

            // Whiskers: one hairline pair, low contrast.
            using var whisker = new Pen(Color.FromArgb(90, Void), Math.Max(1f, 0.05f * w));
            g.DrawLine(whisker, 0.06f * w, 0.78f * h, 0.24f * w, 0.74f * h);
            g.DrawLine(whisker, 0.94f * w, 0.78f * h, 0.76f * w, 0.74f * h);
        }
    }

    // ---- step rail

    /// <summary>
    /// Three segments hugging the header rule. Filled behind, amber on the
    /// segment in hand, hair ahead of it.
    /// </summary>
    internal sealed class UiRail : Control
    {
        private int _count = 3;
        private int _at;

        public UiRail()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            BackColor = Ink;
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int At
        {
            get => _at;
            set { _at = value; Invalidate(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var gap  = Ui.Px(this, 6);
            var seg  = (Width - gap * (_count - 1)) / _count;
            var tall = Height;

            if (seg <= 0) return;

            for (int i = 0; i < _count; i++)
            {
                var color = i < _at  ? Color.FromArgb(96, Cat)
                          : i == _at ? Cat
                          : Hair;

                using var brush = new SolidBrush(color);
                using var path  = Ui.Round(new Rectangle(i * (seg + gap), 0, seg, tall), tall / 2);

                g.FillPath(brush, path);
            }
        }
    }

    // ---- close box

    /// <summary>A close box that draws its own cross, so it never depends on a
    /// font carrying the right glyph.</summary>
    internal sealed class UiClose : Control
    {
        private bool _hover;

        public UiClose()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            BackColor = Ink;
            Cursor    = Cursors.Hand;
            TabStop   = false;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true;  Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            if (_hover)
            {
                using var path = Ui.Round(new Rectangle(0, 0, Width - 1, Height - 1), Ui.Px(this, 6));
                Ui.Fill(g, path, Slate);
            }

            var arm = Width * 0.26f;
            var cx  = Width / 2f;
            var cy  = Height / 2f;

            using var pen = new Pen(_hover ? Bone : Ash, Math.Max(1.3f, Width * 0.055f))
            {
                StartCap = LineCap.Round,
                EndCap   = LineCap.Round,
            };

            g.DrawLine(pen, cx - arm, cy - arm, cx + arm, cy + arm);
            g.DrawLine(pen, cx + arm, cy - arm, cx - arm, cy + arm);
        }
    }

    // ---- kicker

    /// <summary>A track-spaced mono line used as a label above a heading. The
    /// spacing is faked with hair spaces because GDI has no letter tracking.</summary>
    public static string Spaced(string text, int extra = 1)
    {
        var sb = new System.Text.StringBuilder(text.Length * 3);
        var gap = extra <= 0 ? "\u200a" : "\u2009";

        for (int i = 0; i < text.Length; i++)
        {
            if (i > 0) sb.Append(gap);
            sb.Append(text[i]);
        }

        return sb.ToString();
    }
}
