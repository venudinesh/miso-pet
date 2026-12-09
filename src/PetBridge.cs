using System.IO;
using System.Runtime.CompilerServices;
using SkiaSharp;

namespace Miso;

/// <summary>
/// The one piece of the pet that runs inside the shell's own render pass.
///
/// The shell's expanded icon row is drawn from a fixed CardPanel list in
/// <c>u.ut::y(SKCanvas, SKRect, uo, float, bool)</c>. The shell patch
/// (Miso.ShellPatch) widens that row by one slot and calls
/// <see cref="DrawCat"/> once per frame in the last slot, so the pet's face is
/// a real icon in the row rather than a window floating above it.
///
/// The same call publishes where the slot landed on screen, so the pet can park
/// an invisible hit target over it.
/// </summary>
public static class PetBridge
{
    private const int SpriteCols = 14;
    private const int SpriteRows = 10;

    // NotchPixel's own cat face, read off the running shell. 000000 is the
    // transparent cell around the head and ears.
    private static readonly string[] Sprite =
    {
        "000000000000000000000000000000000000000000000000000000000000000000000000000000000000",
        "000000000000F4A7B4F4A7B4F6D09C000000000000000000000000F6D09CF290A3F4B1AE000000000000",
        "0000007A654BF4A7B4F4C994F4C994F4CB96ECBB85F4CB96F07A93F3B594F07A93F07A93F4CB96000000",
        "000000F2C48EF1C18AF1C18AF1C18AF1C18AF1C18AF1C18AF1C18AF1C18AF1C18AF1C18AF2C48E000000",
        "000000F0BC84EFBC84EFBA82EFBC84A6835FEFBC84EFBA82D2A675EFBC84EFBC84EFBA82EFBC84000000",
        "000000DA9559ECB2782C26222C2622EEB77EEEB77EEEB77EEEB77E2C2622AA845EECB278DA9559000000",
        "000000B97A49ECB076ECB0762C2622EBAD72ECB076ECB076EAAD722C2622ECB076ECB076BE8E60000000",
        "000000D58B51CC925FCC925FFFE6C2FFE6C2FFE6C2FFE6C2FFE6C2FFE6C2BE8959CC925FC18654000000",
        "000000000000000000E69E60E69E60E69E60E69E60E69E61E69E61E69E61E69E61734F30000000000000",
        "000000000000000000000000000000724B2CE4985AE4995AE69C5E000000000000000000000000000000"
    };

    private static SKImage? _face;
    private static SKPaint? _paint;
    private static SKSamplingOptions _sampling;

    /// <summary>
    /// The pet's live stat block, as the room header shows it: name, stage and
    /// age, what the cat is doing right now, and the four needs as 0..1 fills.
    /// Written by the bridge on every status publish, read by the pill.
    /// </summary>
    private sealed class Stat
    {
        public string Name = "";
        public string Stage = "";
        public string Age = "";
        public string Doing = "";
        public float Food;
        public float Joy;
        public float Energy;
        public float Health;
    }

    private static Stat? _stat;

    /// <summary>
    /// True while the cat has left the notch and is out on the desktop. The room
    /// is the notch's own surface, so it does not exist while the cat is away.
    /// </summary>
    private static bool _catOut;

    public static bool CatOut => Volatile.Read(ref _catOut);

    /// <summary>Update whether the cat is out on the desktop. Called from the bridge.</summary>
    public static void SetOut(bool isOut) => Volatile.Write(ref _catOut, isOut);

    /// <summary>Update the stat block the pill paints. Called from the bridge.</summary>
    public static void SetStat(
        string name, string stage, string age, string doing,
        double food, double joy, double energy, double health)
    {
        var s = new Stat
        {
            Name = name ?? "",
            Stage = stage ?? "",
            Age = age ?? "",
            Doing = doing ?? "",

            // The page publishes the four needs on a 0..100 scale (its rings
            // divide by 100 themselves); the pill paints fills, so they are
            // normalised once, here.
            Food = Unit(food),
            Joy = Unit(joy),
            Energy = Unit(energy),
            Health = Unit(health)
        };

        Volatile.Write(ref _stat, s);
    }

    private static float Unit(double value) => (float)Math.Clamp(value / 100d, 0d, 1d);


    private static double _offsetX;
    private static double _iconSize;
    private static double _centreY;
    private static long _passSeq;
    private static long _currentPass;
    private static long _rowPass;
    private static long _rowTicks;

    /// <summary>
    /// Centre of the cat slot, relative to the row's centre, in the shell's
    /// canvas units. The row is centred on the notch, so the screen position is
    /// the notch centre plus this offset.
    /// </summary>
    public static double OffsetX => Volatile.Read(ref _offsetX);

    /// <summary>Centre of the row, vertically, in the shell's canvas units.</summary>
    public static double SlotCentreY => Volatile.Read(ref _centreY);

    /// <summary>Side of the cat slot, in the shell's canvas pixels.</summary>
    public static double IconSize => Volatile.Read(ref _iconSize);

    /// <summary>
    /// True while the shell is drawing its expanded row. The island repaints
    /// only on change, so liveness is per paint pass: the composite renderer
    /// opens a pass, and the row renderer stamps it while the row is on screen.
    /// A row that stays still keeps its stamp and stays live.
    /// </summary>
    public static bool RowVisible
    {
        get
        {
            long current = Interlocked.Read(ref _currentPass);
            if (current == 0) return false;
            if (Interlocked.Read(ref _rowPass) == current) return true;

            // The pass may be in flight: the composite opens it a few
            // microseconds before the row stamps it. A very short grace window
            // keeps the target from blinking on that edge.
            return Environment.TickCount64 - Interlocked.Read(ref _rowTicks) < 200;
        }
    }

    /// <summary>Opened by the island's composite renderer, once per paint pass.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void MarkRowHidden()
    {
        Interlocked.Exchange(ref _currentPass, Interlocked.Increment(ref _passSeq));
    }

    /// <summary>
    /// Called from the shell's tab-row renderer once per frame, in the slot the
    /// patch added. Must never throw: a broken face must not take the shell's
    /// whole paint pass down with it.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void DrawCat(
        SKCanvas canvas,
        float slotCentreX,
        float rowMidX,
        float centerY,
        float pitch,
        float iconSize,
        float alpha)
    {
        try
        {
            if (canvas is null || pitch <= 2f) return;

            var image = Face();
            if (image is null) return;

            // The row draws its glyphs at 1.25x the icon metric, centred in a
            // slot that is one pitch wide.
            float drawn = (iconSize > 2f ? iconSize : pitch * 0.6f) * 1.25f;
            float height = drawn * SpriteRows / SpriteCols;
            var dest = SKRect.Create(slotCentreX - drawn / 2f, centerY - height / 2f, drawn, height);

            var paint = _paint!;
            paint.Color = new SKColor(255, 255, 255, (byte)Math.Clamp(255f * alpha, 0f, 255f));
            canvas.DrawImage(image, dest, _sampling, paint);

            Volatile.Write(ref _offsetX, slotCentreX - rowMidX);
            Volatile.Write(ref _iconSize, pitch);
            Volatile.Write(ref _centreY, centerY);
            Interlocked.Exchange(ref _rowPass, Interlocked.Read(ref _currentPass));
            Interlocked.Exchange(ref _rowTicks, Environment.TickCount64);
        }
        catch
        {
            // A paint pass failing here would blank the whole island.
        }
    }


    /// <summary>
    /// The shell's idle pet face, drawn from the pet's own sprite, with the
    /// shell's own animation.
    ///
    /// <c>u.ut::y(SKCanvas, float, float, PetKind, lG, float)</c> is where
    /// NotchPixel paints its built-in pet inside the collapsed pill: 14x10 cell
    /// bitmaps, cell size snapped to whole device pixels. The patch replaces that
    /// method's body with this call, so the asset is the pet's, while the shell
    /// keeps deciding where the cat stands, which way it faces, which action it
    /// is doing and which frame of it.
    ///
    /// The frames come from the shell's own frame tables (read once, reflected
    /// from the running NotchPixel), so walk, sit, sleep and the sleep Zs are the
    /// animation the shell always had ï¿½ only the art behind them is the pet's.
    ///
    /// <paramref name="left"/> and <paramref name="bottom"/> are the shell's own
    /// box for the sprite, so the pill geometry lands where the shell put it.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void DrawPillFace(
        SKCanvas canvas,
        float left,
        float bottom,
        object? petKind,
        object? state,
        float alpha)
    {
        try
        {
            if (canvas is null) return;

            string kind = petKind?.ToString() ?? "Cat";
            var pose = ReadPose(state);

            string[]? rows = PetFrames(kind, pose.Action, pose.Frame);
            LogPillOnce($"call kind={kind} action={pose.Action} frame={pose.Frame} flip={pose.Flip} rows={(rows == null ? "null" : rows.Length.ToString())} alpha={alpha:0.00} catOut={CatOut}");

            float scaleX = canvas.TotalMatrix.ScaleX;
            if (!(scaleX > 0f)) scaleX = 1f;

            // Same rounding the shell applies to its own cell size: whole device
            // pixels, so the pixel art stays crisp instead of smearing.
            float cell = MathF.Max(1f, MathF.Round(2f * scaleX)) / scaleX;
            float cellStep = MathF.Round(2f * scaleX) / scaleX;
            float x0 = MathF.Round(left * scaleX) / scaleX;
            float y0 = MathF.Round((bottom - SpriteRows * cell) * scaleX) / scaleX;

            // Out on the desktop, the cat in the frame is the desktop one; a
            // sprite here would be a second cat in the same frame. The pill
            // keeps the numbers and gives the whole capsule to them.
            if (CatOut)
            {
                DrawPillHud(canvas, left, alpha, SpriteRows * cellStep, true);
                return;
            }

            if (rows is not null)
            {
                var table = TableFor(kind);
                var paint = _paint ??= new SKPaint { IsAntialias = false };
                paint.Color = new SKColor(255, 255, 255, (byte)Math.Clamp(255f * alpha, 0f, 255f));
                paint.IsAntialias = false;

                byte alphaByte = (byte)Math.Clamp(255f * alpha, 0f, 255f);
                int ink = 0;

                for (int y = 0; y < SpriteRows && y < rows.Length; y++)
                {
                    string row = rows[y];
                    for (int x = 0; x < SpriteCols && x < row.Length; x++)
                    {
                        // The shell reads its row flipped by index, so the ink
                        // test uses exactly the index the shell would: flip is
                        // handled here rather than on the draw column, which
                        // keeps the pet facing the way the shell decided.
                        int anatomy = pose.Flip ? x : SpriteCols - 1 - x;
                        if (row[anatomy] != '#') continue;

                        paint.Color = Tint(anatomy, y, table, alphaByte);

                        canvas.DrawRect(
                            x0 + x * cellStep,
                            y0 + y * cellStep,
                            cellStep,
                            cellStep,
                            paint);
                        ink++;
                    }
                }

                LogPillOnce($"ink={ink} action={pose.Action} x0={x0:0.0} y0={y0:0.0} cell={cellStep:0.00}");
                if (pose.Action == "Sleep") DrawSnooze(canvas, x0, y0, cellStep, pose.Flip, paint, alpha);
                DrawPillHud(canvas, left, alpha, SpriteRows * cellStep);
                return;
            }

            // No frame table reachable: fall back to the baked single face so the
            // pill is never empty.
            LogPillOnce($"frames null kind={kind} action={pose.Action}");
            var image = Face();
            if (image is null) return;

            var dest = SKRect.Create(x0, y0, SpriteCols * cell, SpriteRows * cell);
            var fallback = _paint!;
            fallback.Color = new SKColor(255, 255, 255, (byte)Math.Clamp(255f * alpha, 0f, 255f));
            canvas.DrawImage(image, dest, _sampling, fallback);
        }
        catch (Exception ex)
        {
            // A paint pass failing here would blank the whole pill.
            LogPillOnce("face failed: " + ex.GetType().Name + " " + ex.Message);
        }
    }

    /// <summary>The shell's sleep bubbles, in the same pixel grid as the cat.</summary>
    private static void DrawSnooze(
        SKCanvas canvas,
        float x0,
        float y0,
        float cell,
        bool flip,
        SKPaint paint,
        float alpha)
    {
        // Three-stroke Z, drawn at the head side of the cat and stepped up and
        // right the way the shell steps its own bubbles.
        float headX = x0 + (flip ? 0f : 9f) * cell;
        float headY = y0 - 1f * cell;

        paint.Color = new SKColor(255, 255, 255, (byte)Math.Clamp(200f * alpha, 0f, 255f));

        for (int i = 0; i < 2; i++)
        {
            float zx = headX + i * 2.4f * cell;
            float zy = headY - i * 2.6f * cell;
            float w = (i == 0 ? 3f : 2.2f) * cell;

            canvas.DrawRect(zx, zy, w, cell, paint);                 // top bar
            canvas.DrawRect(zx, zy + 2f * cell, w, cell, paint);     // bottom bar

            int steps = 2;
            for (int s = 0; s <= steps; s++)
            {
                float t = steps == 0 ? 0f : (float)s / steps;
                canvas.DrawRect(zx + (w - cell) * (1f - t), zy + cell * (1f + t), cell, cell, paint);
            }
        }
    }

    private static SKFont? _hudFont;
    private static SKPaint? _hudText;
    private static SKPaint? _hudBar;

    /// <summary>
    /// The pet's stat block, in the pill, on the side of the notch the room
    /// keeps its rings: what the cat is doing on the top line, the four needs
    /// as meters underneath.
    ///
    /// The cat sits at the right of the shell's compact pill, so the block
    /// grows left from the cat's edge and stops at the pill's own clip. It is
    /// sized from the cat, not from the pill: the cat is ten sprite rows tall
    /// whatever the pill's padding does, so the block stays the same weight as
    /// the sprite next to it.
    ///
    /// Nothing is drawn when the clip is too tight to read: a narrow pill keeps
    /// the cat alone rather than smearing a two-pixel bar chart.
    /// </summary>
    private static void DrawPillHud(SKCanvas canvas, float catLeft, float alpha, float catHeight, bool noCat = false)
    {
        var stat = Volatile.Read(ref _stat);
        if (stat is null) return;

        if (!canvas.TotalMatrix.TryInvert(out var inv)) return;

        var dev = canvas.DeviceClipBounds;
        if (dev.Width < 60 || dev.Height < 12) return;

        var island = inv.MapRect(new SKRect(dev.Left, dev.Top, dev.Right, dev.Bottom));

        // The shell morphs the pill (out/home) by animating its rect; mid-morph
        // frames paint the status text over a half-cleared surface, which
        // reads as a black box eating the text. Skip the text while the
        // geometry is moving or the fade is partial; the cat and the bars
        // still draw, and the text lands once the pill settles.
        bool morphing = alpha < 0.95f;
        lock (_pillGeomLock)
        {
            if (_pillGeomLast is { } last &&
                (Math.Abs(last.Item1 - island.Width) > 0.5f || Math.Abs(last.Item2 - island.Height) > 0.5f ||
                 Math.Abs(last.Item3 - island.Left) > 0.5f || Math.Abs(last.Item4 - island.Top) > 0.5f))
            {
                morphing = true;
                _pillGeomChangedAt = Environment.TickCount64;
            }
            _pillGeomLast = (island.Width, island.Height, island.Left, island.Top);
        }
        if (Environment.TickCount64 - _pillGeomChangedAt < 300) morphing = true;
        LogPillOnce($"geom w={island.Width:0} h={island.Height:0} l={island.Left:0} t={island.Top:0} morph={morphing} a={alpha:0.00}");

        float catH = catHeight > 1f ? catHeight : 20f;
        float gap = MathF.Max(4f, catH * 0.34f);
        float pad = MathF.Max(4f, catH * 0.25f);

        // Without a cat the capsule is all HUD: the block runs to the island's
        // own edge instead of stopping short of a sprite that is not there.
        float xr = noCat ? island.Right - pad : catLeft - gap;
        float xl = island.Left + pad;

        if (xr - xl < 42f) return;

        byte a = (byte)Math.Clamp(255f * alpha, 0f, 255f);

        float fs = MathF.Max(6f, MathF.Round(catH * 0.38f));
        float barsH = MathF.Max(2.5f, MathF.Round(catH * 0.14f));
        float between = MathF.Max(1.5f, MathF.Round(catH * 0.10f));

        var font = _hudFont ??= new SKFont(SKTypeface.Default);
        var text = _hudText ??= new SKPaint { IsAntialias = true };
        var bar = _hudBar ??= new SKPaint { IsAntialias = true };

        font.Size = fs;

        float blockH = fs + between + barsH;
        float top = island.MidY - blockH / 2f;
        float baseline = top + fs * 0.82f;

        // Without a sprite the capsule has no anchor on one side, so the block
        // is centred as a group instead of hanging off the cat's shoulder.
        float totalW = MathF.Min(xr - xl, catH * (noCat ? 4.6f : 3.4f));
        float groupLeft = noCat ? island.MidX - totalW / 2f : xr - totalW;

        if (stat.Doing.Length > 0 && !morphing)
        {
            text.Color = new SKColor(255, 255, 255, a);
            canvas.DrawText(
                Clip(stat.Doing, totalW, fs),
                noCat ? groupLeft : xr, baseline,
                noCat ? SKTextAlign.Left : SKTextAlign.Right, font, text);
        }

        // Four needs, same order and same colours as the room header's rings:
        // food, joy, energy, health. A track under each fill so an empty need
        // still reads as one of the four.
        const float gapPx = 3f;
        float seg = MathF.Max(3f, (totalW - gapPx * 3f) / 4f);

        float by = top + fs + between;
        float bx = groupLeft;

        bar.Color = new SKColor(255, 255, 255, (byte)(a * 0.16f));
        for (int i = 0; i < 4; i++)
            canvas.DrawRoundRect(bx + i * (seg + gapPx), by, seg, barsH, barsH / 2f, barsH / 2f, bar);

        Span<float> values = [stat.Food, stat.Joy, stat.Energy, stat.Health];
        Span<SKColor> colours =
        [
            new SKColor(232, 162, 92, a),
            new SKColor(229, 143, 184, a),
            new SKColor(127, 168, 232, a),
            new SKColor(111, 191, 120, a)
        ];

        for (int i = 0; i < 4; i++)
        {
            float v = Math.Clamp(values[i], 0f, 1f);
            if (v <= 0.001f) continue;

            // The room turns a need red under a quarter; the pill keeps the
            // same warning so a low need reads low without a number.
            bar.Color = v < 0.25f ? new SKColor(244, 80, 94, a) : colours[i];
            canvas.DrawRoundRect(
                bx + i * (seg + gapPx), by,
                MathF.Max(barsH, seg * v), barsH,
                barsH / 2f, barsH / 2f, bar);
        }
    }

    private static readonly object _pillGeomLock = new();
    private static (float, float, float, float)? _pillGeomLast;
    private static long _pillGeomChangedAt;

    private static readonly object _netLock = new();
    private static long _netTicks;
    private static long _netRxPrev;
    private static long _netTxPrev;
    private static double _netDown;
    private static double _netUp;
    private static SKFont? _trafficFont;
    private static SKPaint? _trafficText;
    private static SKPaint? _trafficDivider;

    /// <summary>
    /// Width the traffic readout reserves inside the capsule, in the bar's
    /// logical units. The shell patch stretches the capsule's rect by exactly
    /// this much before the shell paths it, so the readout lives inside the
    /// pill instead of hanging off its edge.
    /// </summary>
    public const float TrafficWidth = 118f;

    /// <summary>
    /// Stretch the capsule to make room for the readout.
    ///
    /// The shell patch calls this on the bar painter's capsule rect as soon as
    /// that rect exists, before the shell turns it into a path, a clip and a
    /// shadow. Everything downstream — the fill, the border, the drop shadow,
    /// the clip — follows the same rect, so the pill simply ends further right
    /// and leaves an empty bay at its right-hand end. Slot positions come from
    /// the view model's own offsets, so no icon moves.
    ///
    /// The rect is a fresh local on every paint, so adding here each frame is
    /// not cumulative.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void WidenCapsule(ref SKRect bar)
    {
        bar.Right += TrafficWidth;
    }

    /// <summary>
    /// Live network throughput, inside the taskbar capsule.
    ///
    /// The shell patch appends this call to
    /// <c>a.av::y(SKCanvas, float, float, float, a.aw, f.fB, float, a.aI)</c>
    /// right after the bar releases its clip. The capsule reaches further right
    /// than the shell's content does — <see cref="WidenCapsule"/> saw to that —
    /// so the readout takes the bay at the end and never overlaps a slot.
    ///
    /// Samples are taken at most once a second, and only while the bar is being
    /// repainted, so this costs one enumeration of the interface table per
    /// second and nothing at all while the bar sits still.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void DrawTraffic(SKCanvas canvas, SKRect bar)
    {
        try
        {
            if (canvas is null) return;
            if (bar.Width < TrafficWidth || bar.Height < 8f) return;

            Sample(out double down, out double up);

            float height = bar.Height;
            float size = MathF.Max(8f, MathF.Round(height * 0.36f));

            var font = _trafficFont ??= new SKFont(SKTypeface.Default);
            var text = _trafficText ??= new SKPaint { IsAntialias = true };
            var divider = _trafficDivider ??= new SKPaint { IsAntialias = true };

            font.Size = size;

            string moving = "\u2193 " + Rate(down);
            string sending = "\u2191 " + Rate(up);

            float pad = MathF.Max(8f, height * 0.34f);
            float gap = MathF.Max(7f, height * 0.34f);
            float wMoving = font.MeasureText(moving, text);
            float wSending = font.MeasureText(sending, text);

            // Both numbers grow to five characters apiece at gigabit rates. The
            // bay is fixed, so the pair steps down a size rather than creeping
            // left over the shell's last separator.
            float bay = TrafficWidth - pad * 2f;
            if (wMoving + gap + wSending > bay)
            {
                size = MathF.Max(7f, size * bay / (wMoving + gap + wSending));
                font.Size = size;
                wMoving = font.MeasureText(moving, text);
                wSending = font.MeasureText(sending, text);
            }

            float right = bar.Right - pad;
            float left = right - (wMoving + gap + wSending);
            float baseline = bar.MidY + size * 0.36f;

            // A hairline before the pair, so the readout reads as its own
            // group at the end of the capsule instead of a floating number.
            divider.Color = new SKColor(255, 255, 255, 40);
            float ruleX = MathF.Round(left - gap);
            canvas.DrawRect(ruleX, bar.MidY - height * 0.28f, 1f, height * 0.56f, divider);

            text.Color = new SKColor(222, 233, 246, 236);
            canvas.DrawText(moving, left, baseline, SKTextAlign.Left, font, text);

            // The send side sits a step back so the pair reads as two numbers
            // rather than one run of white.
            text.Color = new SKColor(163, 181, 205, 222);
            canvas.DrawText(sending, left + wMoving + gap, baseline, SKTextAlign.Left, font, text);
        }
        catch
        {
            // A bar repaint failing here would blank the whole taskbar.
        }
    }

    /// <summary>
    /// Bytes per second, in and out, averaged over the gap since the previous
    /// sample. Only interfaces that are actually carrying traffic are counted:
    /// loopback and tunnel adapters would double every byte that leaves the
    /// machine.
    /// </summary>
    private static void Sample(out double down, out double up)
    {
        lock (_netLock)
        {
            long now = Environment.TickCount64;
            long span = now - _netTicks;

            // The bar repaints far faster than a readout needs. Below a second
            // the delta is noise, so the last value stands.
            if (_netTicks != 0 && span < 900)
            {
                down = _netDown;
                up = _netUp;
                return;
            }

            long received = 0;
            long sent = 0;

            try
            {
                foreach (var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;

                    var kind = nic.NetworkInterfaceType;
                    if (kind == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                    if (kind == System.Net.NetworkInformation.NetworkInterfaceType.Tunnel) continue;

                    var stats = nic.GetIPStatistics();
                    received += stats.BytesReceived;
                    sent += stats.BytesSent;
                }
            }
            catch
            {
                // An adapter can vanish mid-enumeration. Keep the last value.
            }

            if (_netTicks != 0 && span > 0 && received >= _netRxPrev && sent >= _netTxPrev)
            {
                double seconds = span / 1000d;
                _netDown = (received - _netRxPrev) / seconds;
                _netUp = (sent - _netTxPrev) / seconds;
            }
            else if (_netTicks == 0)
            {
                // First sample is a baseline only: the counters are totals for
                // the interface's whole uptime, not for this second.
                _netDown = 0;
                _netUp = 0;
            }

            _netRxPrev = received;
            _netTxPrev = sent;
            _netTicks = now;

            down = _netDown;
            up = _netUp;
        }
    }

    /// <summary>Bytes per second as a taskbar-sized number.</summary>
    private static string Rate(double bps)
    {
        if (!(bps > 0d)) return "0";
        if (bps < 999.5d) return Math.Round(bps).ToString("0") + "B";
        if (bps < 1024d * 1024d) return (bps / 1024d).ToString(bps < 1024d * 10d ? "0.0" : "0") + "K";
        if (bps < 1024d * 1024d * 1024d) return (bps / (1024d * 1024d)).ToString(bps < 1024d * 1024d * 10d ? "0.00" : "0.0") + "M";
        return (bps / (1024d * 1024d * 1024d)).ToString("0.0") + "G";
    }

    /// <summary>Trim to what fits, with an ellipsis when it does not.</summary>
    private static string Clip(string s, float width, float size)
    {
        if (string.IsNullOrEmpty(s) || width <= 0f) return s;

        int fits = (int)MathF.Floor(width / MathF.Max(1f, size * 0.55f));
        if (s.Length <= fits) return s;
        if (fits <= 1) return s[..1];

        return s[..(fits - 1)] + "…";
    }

    private readonly struct Pose
    {
        public readonly string Action;
        public readonly int Frame;
        public readonly bool Flip;

        public Pose(string action, int frame, bool flip)
        {
            Action = action;
            Frame = frame;
            Flip = flip;
        }
    }

    private sealed class PoseReader
    {
        public System.Reflection.FieldInfo? Action;
        public System.Reflection.FieldInfo? Frame;
        public System.Reflection.FieldInfo? Flip;
        public Type? ActionType;
    }

    private static readonly Dictionary<Type, PoseReader> _poseReaders = new();

    /// <summary>
    /// Reads the shell's pet state (the <c>lG</c> struct passed into its idle pet
    /// renderer): which action the cat is doing, which tick of it, and which way
    /// it faces. Boxed in the patch, unwrapped here, so the pet's art follows the
    /// shell's own animation instead of standing still.
    ///
    /// The struct is read through its backing fields, not its getters: the
    /// getters are one-letter and overloaded (<c>O()</c> exists as both the sit
    /// row and an integer), so name lookup is ambiguous by construction. The
    /// fields are typed, so a type match is enough.
    /// </summary>
    private static Pose ReadPose(object? state)
    {
        if (state is null) return new Pose("Sit", 0, false);

        var type = state.GetType();
        PoseReader? reader;

        lock (_poseReaders)
        {
            if (!_poseReaders.TryGetValue(type, out reader))
            {
                reader = new PoseReader();
                const System.Reflection.BindingFlags any =
                    System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance;

                foreach (var fi in type.GetFields(any))
                {
                    if (fi.FieldType == typeof(int))
                    {
                        reader.Frame ??= fi;
                    }
                    else if (fi.FieldType == typeof(bool))
                    {
                        reader.Flip ??= fi;
                    }
                    else if (fi.FieldType.IsEnum &&
                             fi.FieldType.Name.Contains("PetAction", StringComparison.Ordinal))
                    {
                        reader.Action ??= fi;
                        reader.ActionType ??= fi.FieldType;
                    }
                }

                _poseReaders[type] = reader;
            }
        }

        string action = "Sit";
        int frame = 0;
        bool flip = false;

        try
        {
            if (reader.Action is not null && reader.ActionType is not null)
                action = Enum.GetName(reader.ActionType, reader.Action.GetValue(state)!) ?? "Sit";
            if (reader.Frame is not null)
                frame = (int)(reader.Frame.GetValue(state) ?? 0);
            if (reader.Flip is not null)
                flip = (bool)(reader.Flip.GetValue(state) ?? false);
        }
        catch
        {
            // Keep the resting frame rather than blanking the pill.
        }

        return new Pose(action, frame, flip);
    }

    private sealed class FrameTable
    {
        public object? Frames;
        public Type? RowType;

        // Ink bounds of the shell's stand row, in cells. Colour transfer maps the
        // pet's own palette through this box so the colours stay on the same body
        // part from frame to frame instead of sliding with the bbox of each row.
        public int MinX;
        public int MinY;
        public int RefW = 14;
        public int RefH = 10;
    }

    private static readonly Dictionary<string, FrameTable> _tables = new(StringComparer.Ordinal);

    /// <summary>
    /// The shell keeps one table per species: cat, dog, bunny, each an object
    /// with five frame arrays (stand, walk A, walk B, sit, sleep). Read it off the
    /// running shell once, then hand back the same frame the shell itself would
    /// have drawn for this action and tick.
    /// </summary>
    private static string[]? PetFrames(string kind, string action, int frame)
    {
        var table = TableFor(kind);
        if (table?.Frames is null) return null;

        string method = action switch
        {
            "Walk" => frame % 2 == 0 ? "l" : "f",
            "Sleep" => "z",
            _ => frame == 1 ? "U" : "O"
        };

        // The frame object overloads its getters (O() exists as both the sit
        // row and a string[] walk row), so the lookup is by name and return
        // type rather than GetMethod by name alone.
        return Row(table.RowType!, table.Frames!, method);
    }

    private static string[]? Row(Type rowType, object target, string name)
    {
        var mi = rowType
            .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            .FirstOrDefault(m => m.Name == name && m.GetParameters().Length == 0 && m.ReturnType == typeof(string[]));

        return mi?.Invoke(target, null) as string[];
    }

    /// <summary>Ink bounds of a 14x10 row set, in cells.</summary>
    private static void Bounds(string[] rows, out int minX, out int minY, out int w, out int h)
    {
        minX = SpriteCols;
        minY = SpriteRows;
        int maxX = -1;
        int maxY = -1;

        for (int y = 0; y < rows.Length && y < SpriteRows; y++)
        {
            string row = rows[y];
            for (int x = 0; x < SpriteCols && x < row.Length; x++)
            {
                if (row[x] != '#') continue;
                if (x < minX) minX = x;
                if (y < minY) minY = y;
                if (x > maxX) maxX = x;
                if (y > maxY) maxY = y;
            }
        }

        if (maxX < minX || maxY < minY)
        {
            minX = 0;
            minY = 0;
            w = SpriteCols;
            h = SpriteRows;
            return;
        }

        w = maxX - minX + 1;
        h = maxY - minY + 1;
    }

    /// <summary>
    /// The pet's own colour for one cell of the shell's frame. The shell only
    /// stores silhouettes, so the pet's palette is mapped through the stand
    /// frame's ink box: body part to body part, frame to frame, so the markings
    /// do not slide when the cat walks or sleeps.
    /// </summary>
    private static SKColor Tint(int x, int y, FrameTable? table, byte alpha)
    {
        int refX = table?.MinX ?? 0;
        int refY = table?.MinY ?? 0;
        int refW = table?.RefW ?? SpriteCols;
        int refH = table?.RefH ?? SpriteRows;

        float u = refW > 1 ? (x - refX) / (float)(refW - 1) : 0.5f;
        float v = refH > 1 ? (y - refY) / (float)(refH - 1) : 0.5f;

        int sx = Math.Clamp((int)MathF.Round(u * (SpriteCols - 1)), 0, SpriteCols - 1);
        int sy = Math.Clamp((int)MathF.Round(v * (SpriteRows - 1)), 0, SpriteRows - 1);

        string line = Sprite[sy];
        uint rgb = Convert.ToUInt32(line.Substring(sx * 6, 6), 16);

        if (rgb == 0) return new SKColor(255, 255, 255, alpha);

        byte r = (byte)(rgb >> 16);
        byte gch = (byte)(rgb >> 8);
        byte b = (byte)rgb;

        // The pill is near black, so a cell drawn in the pet's own shade of dark
        // fur would vanish. Lift the channel maximum to a fixed brightness and
        // keep the ratios, so the colour still reads as the pet's while every
        // cell keeps the same weight the shell's white silhouette had.
        int peak = Math.Max(r, Math.Max(gch, b));
        if (peak is > 0 and < 230)
        {
            int lift = 230;
            r = (byte)Math.Min(255, r * lift / peak);
            gch = (byte)Math.Min(255, gch * lift / peak);
            b = (byte)Math.Min(255, b * lift / peak);
        }

        return new SKColor(r, gch, b, alpha);
    }

    private static FrameTable? TableFor(string kind)
    {
        lock (_tables)
        {
            if (_tables.TryGetValue(kind, out var cached)) return cached;

            var table = new FrameTable();

            try
            {
                string field = kind switch
                {
                    "Dog" => "fUP",
                    "Bunny" => "fUe",
                    _ => "fUF"
                };

                var shell = System.Reflection.Assembly.GetEntryAssembly();
                var ut = shell?.GetType("u.ut");
                var fi = ut?.GetField(field, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);

                table.Frames = fi?.GetValue(null);
                table.RowType = table.Frames?.GetType();

                if (table.RowType is not null && table.Frames is not null)
                {
                    var stand = Row(table.RowType, table.Frames, "l");
                    if (stand is not null)
                    {
                        Bounds(stand, out table.MinX, out table.MinY, out table.RefW, out table.RefH);
                    }
                }
            }
            catch (Exception ex)
            {
                LogPillOnce("table failed: " + ex.GetType().Name + " " + ex.Message);
                table.Frames = null;
            }

            _tables[kind] = table;
            return table;
        }
    }

    private static readonly HashSet<string> _pillLogOnce = new();

    private static void LogPillOnce(string msg)
    {
        lock (_pillLogOnce)
        {
            if (!_pillLogOnce.Add(msg)) return;
        }
        System.Diagnostics.Trace.WriteLine("[pill] " + msg);
    }

    private static SKImage? Face()
    {
        var image = Volatile.Read(ref _face);
        if (image is not null) return image;

        lock (Sprite)
        {
            image = _face;
            if (image is not null) return image;

            var info = new SKImageInfo(SpriteCols, SpriteRows, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var bitmap = new SKBitmap(info);
            for (int y = 0; y < SpriteRows; y++)
            {
                string row = Sprite[y];
                for (int x = 0; x < SpriteCols; x++)
                {
                    int o = x * 6;
                    uint rgb = Convert.ToUInt32(row.Substring(o, 6), 16);
                    var color = rgb == 0
                        ? SKColors.Transparent
                        : new SKColor((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
                    bitmap.SetPixel(x, y, color);
                }
            }

            image = SKImage.FromBitmap(bitmap);
            _paint ??= new SKPaint { IsAntialias = false };
            _sampling = new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None);
            Volatile.Write(ref _face, image);
            return image;
        }
    }
}
