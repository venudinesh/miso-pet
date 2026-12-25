using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using SkiaSharp;
using z;

namespace Miso.Traffic;

/// <summary>
/// Entry points injected into Miso's render and sampler paths. With default
/// settings every helper returns the same text or list Miso produced itself.
/// </summary>
public static class TrafficHooks
{
    private const char ArrowDown = '\u2193';
    private const char ArrowUp = '\u2191';

    // OverlayItem flags from Miso.Core.Diagnostics.OverlayItem.
    private const int CpuFlag = 2;
    private const int GpuFlag = 4;
    private const int RamFlag = 8;
    private const int NetworkFlag = 16;
    private const int UploadFlag = 64;

    // ------------------------------------------------------------------ speed

    public static string FormatSpeed(double bytesPerSecond, bool bits)
    {
        return FormatSpeed(bytesPerSecond, bits, Settings.Current);
    }

    private static string FormatSpeed(double bytesPerSecond, bool bits, TrafficOptions o)
    {
        double value;
        string unit;
        string format;

        if (bits)
        {
            double n = bytesPerSecond * 8.0;
            if (n < 1000.0)
            {
                value = n;
                unit = "bps";
                format = "0";
            }
            else if (n < 1000000.0)
            {
                value = n / 1000.0;
                unit = "Kbps";
                format = "0";
            }
            else
            {
                value = n / 1000000.0;
                unit = "Mbps";
                format = "0.0";
            }
        }
        else
        {
            if (bytesPerSecond < 1024.0)
            {
                value = bytesPerSecond;
                unit = "B/s";
                format = "0";
            }
            else if (bytesPerSecond < 1048576.0)
            {
                value = bytesPerSecond / 1024.0;
                unit = "KB/s";
                format = "0";
            }
            else
            {
                value = bytesPerSecond / 1048576.0;
                unit = "MB/s";
                format = "0.0";
            }
        }

        if (o.ShortMode)
            format = "0";

        string number = value.ToString(format, CultureInfo.CurrentCulture);

        if (o.HideUnit)
            return number;

        if (o.ShortMode && !bits)
        {
            // Byte-rate units lose their B in short mode: B/s -> /s, KB/s -> K/s, MB/s -> M/s.
            unit = unit.Replace("B", "", StringComparison.Ordinal);
        }

        return o.SpaceBetween ? number + " " + unit : number + unit;
    }

    // ------------------------------------------------------------- stats rows

    /// <summary>The pill keeps CPU/GPU/RAM; the traffic readout lives on the taskbar.</summary>
    public static string HidePillNetwork(string line)
    {
        return string.Empty;
    }

    public static string TransformStatsNetwork(string line)
    {
        if (string.IsNullOrEmpty(line) || !Settings.Current.SwapOrder)
            return line;

        int down = line.IndexOf(ArrowDown);
        int up = line.IndexOf(ArrowUp);
        if (down < 0 || up < 0)
            return line;

        string downPart;
        string upPart;
        if (down < up)
        {
            downPart = line.Substring(down, up - down).Trim();
            upPart = line.Substring(up).Trim();
        }
        else
        {
            upPart = line.Substring(up, down - up).Trim();
            downPart = line.Substring(down).Trim();
        }
        return upPart + "   " + downPart;
    }

    public static string TransformStatsRow(string text, int row, double usedGb, double totalGb)
    {
        TrafficOptions o = Settings.Current;
        if (row == 2 && o.MemoryMode == 1 && totalGb > 0.0)
            return FormatMemory(usedGb, totalGb);
        if (o.HidePercent)
            return StripPercent(text);
        return text;
    }

    private static string FormatMemory(double usedGb, double totalGb)
    {
        return usedGb.ToString("0.0", CultureInfo.CurrentCulture)
             + "/"
             + totalGb.ToString("0.0", CultureInfo.CurrentCulture)
             + " GB";
    }

    private static string StripPercent(string text)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOf('%') < 0)
            return text;
        return text.Replace("%", "", StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- overlay

    public static (string Label, string Value, float? Level) PostOverlayItem(
        (string Label, string Value, float? Level) item,
        int kind,
        double usedGb,
        double totalGb)
    {
        TrafficOptions o = Settings.Current;
        if (kind == RamFlag && o.MemoryMode == 1 && totalGb > 0.0 && item.Value.IndexOf('%') >= 0)
            return (item.Label, FormatMemory(usedGb, totalGb), item.Level);
        if (o.HidePercent && (kind == CpuFlag || kind == GpuFlag || kind == RamFlag))
            return (item.Label, StripPercent(item.Value), item.Level);
        return item;
    }

    public static object OrderOverlayItems(object value)
    {
        if (!Settings.Current.SwapOrder || value is not Array src)
            return value;

        int net = -1, up = -1;
        for (int i = 0; i < src.Length; i++)
        {
            int v = Convert.ToInt32(src.GetValue(i), CultureInfo.InvariantCulture);
            if (v == NetworkFlag) net = i;
            else if (v == UploadFlag) up = i;
        }
        if (net < 0 || up < 0 || net == up)
            return value;

        Array copy = (Array)src.Clone();
        copy.SetValue(src.GetValue(up), net);
        copy.SetValue(src.GetValue(net), up);
        return copy;
    }

    // --------------------------------------------------------------- sampling

    public static double EffectiveInterval(double seconds)
    {
        TrafficOptions o = Settings.Current;
        if (o.IntervalMs <= 0)
            return seconds;
        int ms = Math.Clamp(o.IntervalMs, 100, 60000);
        return ms / 1000.0;
    }

    public static IReadOnlyList<zN> FilterAdapters(IReadOnlyList<zN> all)
    {
        if (all is null || all.Count == 0)
            return Array.Empty<zN>();

        var active = new List<zN>();
        for (int i = 0; i < all.Count; i++)
        {
            zN z = all[i];
            if (z.U() && z.f() && !z.O())
                active.Add(z);
        }

        if (active.Count == 0)
        {
            for (int i = 0; i < all.Count; i++)
            {
                zN z = all[i];
                if (!z.U() || z.O())
                    continue;
                uint type = z.l();
                if (type == 24 || type == 131)
                    continue;
                active.Add(z);
            }
        }

        ulong? selected = Settings.Current.SelectedLuid;
        if (!selected.HasValue)
            return active;

        ulong luid = selected.Value;
        for (int i = 0; i < active.Count; i++)
        {
            if (active[i].y() == luid)
                return new[] { active[i] };
        }
        for (int i = 0; i < all.Count; i++)
        {
            if (all[i].y() == luid)
                return new[] { all[i] };
        }
        return Array.Empty<zN>();
    }

    // --------------------------------------------------------------- taskbar

    private static readonly object SampleGate = new();
    private static readonly Stopwatch SampleClock = Stopwatch.StartNew();
    private static long _lastIn;
    private static long _lastOut;
    private static double _lastSampleSeconds;
    private static ulong? _sampleLuid;
    private static bool _hasSample;
    private static double _down;
    private static double _up;
    private static bool _bits;
    private static DateTime _bitsStamp = DateTime.MinValue;

    private static bool ReadNetworkBits()
    {
        try
        {
            string path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Miso", "settings.json");
            DateTime stamp = File.GetLastWriteTimeUtc(path);
            if (stamp != _bitsStamp)
            {
                _bitsStamp = stamp;
                if (File.Exists(path))
                {
                    using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
                    if (doc.RootElement.TryGetProperty("NetworkInBits", out JsonElement v)
                        && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False))
                    {
                        _bits = v.GetBoolean();
                    }
                }
            }
        }
        catch
        {
            // Keep the last known unit while the settings file is mid-write.
        }
        return _bits;
    }

    private static void SampleSpeeds(bool bits, out double down, out double up)
    {
        TrafficOptions o = Settings.Current;
        int intervalMs = o.IntervalMs > 0 ? Math.Clamp(o.IntervalMs, 100, 60000) : 1000;
        double now = SampleClock.Elapsed.TotalSeconds;

        lock (SampleGate)
        {
            if (_sampleLuid != o.SelectedLuid)
            {
                _sampleLuid = o.SelectedLuid;
                _hasSample = false;
            }
            if (_hasSample && (now - _lastSampleSeconds) * 1000.0 < intervalMs)
            {
                down = _down;
                up = _up;
                return;
            }

            long bytesIn = 0;
            long bytesOut = 0;
            try
            {
                var adapters = NetworkInterface.GetAllNetworkInterfaces();
                bool matchedSelected = false;
                if (o.SelectedLuid.HasValue)
                {
                    foreach (NetworkInterface ni in adapters)
                    {
                        if (ConvertInterfaceAliasToLuid(ni.Name, out ulong luid) == 0
                            && luid == o.SelectedLuid.Value)
                        {
                            matchedSelected = true;
                            IPv4InterfaceStatistics hit = ni.GetIPv4Statistics();
                            bytesIn += hit.BytesReceived;
                            bytesOut += hit.BytesSent;
                        }
                    }
                }

                // LUIDs are not stable across reboots; a stale selection falls
                // back to every active adapter rather than reading zero.
                if (!matchedSelected)
                {
                    foreach (NetworkInterface ni in adapters)
                    {
                        if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback
                            || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel
                            || ni.OperationalStatus != OperationalStatus.Up)
                        {
                            continue;
                        }

                        IPv4InterfaceStatistics stats = ni.GetIPv4Statistics();
                        bytesIn += stats.BytesReceived;
                        bytesOut += stats.BytesSent;
                    }
                }
            }
            catch
            {
                // Adapter list can change mid-enumeration; keep the current readout.
            }

            if (!_hasSample)
            {
                _lastIn = bytesIn;
                _lastOut = bytesOut;
                _lastSampleSeconds = now;
                _hasSample = true;
                _down = 0.0;
                _up = 0.0;
            }
            else
            {
                double elapsed = now - _lastSampleSeconds;
                if (elapsed <= 0.0)
                    elapsed = intervalMs / 1000.0;
                long dIn = bytesIn >= _lastIn ? bytesIn - _lastIn : 0;
                long dOut = bytesOut >= _lastOut ? bytesOut - _lastOut : 0;
                _down = dIn / elapsed;
                _up = dOut / elapsed;
                _lastIn = bytesIn;
                _lastOut = bytesOut;
                _lastSampleSeconds = now;
            }

            down = _down;
            up = _up;
        }
    }

    /// <summary>Builds the taskbar readout; every traffic option applies here.</summary>
    public static string BuildTrafficText(double down, double up, bool bits, TrafficOptions o)
    {
        string downText = ArrowDown + " " + FormatSpeed(down, bits, o);
        string upText = ArrowUp + " " + FormatSpeed(up, bits, o);
        return o.SwapOrder ? upText + "   " + downText : downText + "   " + upText;
    }

    public static string CurrentTrafficText()
    {
        bool bits = ReadNetworkBits();
        SampleSpeeds(bits, out double down, out double up);
        return BuildTrafficText(down, up, bits, Settings.Current);
    }

    public static float TaskbarSlotWidth()
    {
        string text = CurrentTrafficText();
        return Math.Clamp(30f + text.Length * 7.0f, 64f, 360f);
    }

    /// <summary>True for the traffic Extra slot; clicks on it do nothing.</summary>
    public static bool TaskbarClickGuard(f.fc slot)
    {
        return slot.y() == Miso.Core.Taskbar.TaskbarSlotKind.Extra && slot.f() == 2;
    }

    public static void DrawTaskbar(SKCanvas canvas, SKRect rect, SKColor color)
    {
        string text = CurrentTrafficText();
        using var font = new SKFont(SKTypeface.Default, 12f)
        {
            Subpixel = true,
            Edging = SKFontEdging.SubpixelAntialias,
        };
        using var paint = new SKPaint
        {
            Color = color,
            IsAntialias = true,
        };
        float width = font.MeasureText(text, paint);
        float x = rect.MidX - width / 2f;
        float y = rect.MidY + 4.3f;
        canvas.Save();
        canvas.ClipRect(rect);
        canvas.DrawText(text, x, y, SKTextAlign.Left, font, paint);
        canvas.Restore();
    }

    // ------------------------------------------------------------- idle default

    /// <summary>
    /// Receives the value a fresh settings object seeds for its idle face.
    /// Miso's constructor default is "empty" (nothing on the resting island);
    /// map that seed to "pet" so a first launch shows the cat. Values loaded
    /// from an existing settings.json bypass this and are kept as chosen.
    /// </summary>
    public static string DefaultIdleFace(string value)
    {
        if (string.IsNullOrEmpty(value)
            || string.Equals(value, "empty", StringComparison.OrdinalIgnoreCase))
            return "pet";
        return value;
    }

    // ------------------------------------------------------------- pet palette

    private const int PetCat = 0;
    private const int ActionWalk = 1;
    private const int ActionSleep = 3;

    private static readonly SKColor CatOrange = new(0xE3, 0x94, 0x55);
    private static readonly SKColor CatStripe = new(0xC9, 0x78, 0x36);
    private static readonly SKColor CatLight = new(0xEB, 0xAE, 0x74);
    private static readonly SKColor CatCream = new(0xFF, 0xE6, 0xC2);
    private static readonly SKColor CatWhite = new(0xFF, 0xF6, 0xE8);
    private static readonly SKColor CatPink = new(0xE8, 0x7B, 0x87);
    private static readonly SKColor CatDark = new(0x22, 0x16, 0x0D);

    /// <summary>
    /// Per-pixel palette for the idle cat: orange tabby with a white muzzle,
    /// chest and paws. Non-cat pets keep Miso's monochrome foreground color.
    /// </summary>
    public static SKColor PetPixelColor(
        int row,
        int col,
        bool flipped,
        int action,
        int frame,
        int kind,
        float alpha,
        SKColor baseColor)
    {
        if (kind != PetCat)
            return baseColor;

        // The art row is indexed left-to-right when flipped, mirrored otherwise.
        int c = flipped ? col : 13 - col;
        SKColor color = action switch
        {
            ActionWalk => CatWalkColor(row, c),
            ActionSleep => CatSleepColor(row, c),
            _ => CatSitColor(row, c, frame == 1),
        };
        byte a = (byte)Math.Clamp(240f * alpha, 0f, 255f);
        return color.WithAlpha(a);
    }

    private static SKColor CatWalkColor(int row, int c)
    {
        switch (row)
        {
            case 0:
                return CatOrange;
            case 1:
                if (c == 0) return CatStripe;
                return (c == 10 || c == 12) ? CatPink : CatOrange;
            case 2:
                if (c == 9 || c == 13) return CatStripe;
                return c == 11 ? CatLight : CatOrange;
            case 3:
                return c == 0 ? CatStripe : CatOrange;
            case 4:
                if (c == 0 || c == 9) return CatStripe;
                if (c == 13) return CatPink;
                if (c == 12) return CatWhite;
                if (c == 11) return CatCream;
                return CatOrange;
            case 5:
                if (c == 1) return CatStripe;
                if (c >= 11) return CatWhite;
                if (c >= 9) return CatCream;
                return (c == 4 || c == 6) ? CatStripe : CatOrange;
            case 6:
                if (c >= 10) return c == 13 ? CatCream : CatWhite;
                if (c == 8 || c == 9) return CatCream;
                return (c == 2 || c == 4 || c == 6) ? CatStripe : CatOrange;
            case 7:
                if (c >= 8 && c <= 11) return CatWhite;
                if (c == 7) return CatCream;
                if (c == 12) return CatOrange;
                return (c == 3 || c == 5) ? CatStripe : CatOrange;
            case 8:
            case 9:
                if (c >= 8) return CatWhite;
                return row == 8 ? CatOrange : CatCream;
            default:
                return CatOrange;
        }
    }

    private static SKColor CatSitColor(int row, int c, bool eyesOpen)
    {
        switch (row)
        {
            case 0:
                return CatOrange;
            case 1:
                return (c == 9 || c == 11) ? CatPink : CatOrange;
            case 2:
                if (c == 8 || c == 12) return CatStripe;
                return c == 10 ? CatLight : CatOrange;
            case 3:
                if (eyesOpen && (c == 9 || c == 11)) return CatDark;
                return (c == 8 || c == 12) ? CatStripe : CatOrange;
            case 4:
                if (c == 10) return CatPink;
                if (c == 9 || c == 11) return CatCream;
                return CatOrange;
            case 5:
                if (c == 7 || c == 12) return CatOrange;
                return c >= 10 ? CatWhite : CatCream;
            case 6:
                if (c == 12) return CatStripe;
                if (c >= 9) return CatWhite;
                if (c == 8) return CatCream;
                return c == 6 ? CatStripe : CatOrange;
            case 7:
                if (c >= 8 && c <= 11) return CatWhite;
                if (c == 12) return CatOrange;
                if (c == 5) return CatStripe;
                if (c == 7) return CatCream;
                return CatOrange;
            case 8:
                if (c == 1) return CatStripe;
                if (c == 8 || c == 9) return CatWhite;
                if (c == 7) return CatStripe;
                if (c == 10) return CatCream;
                return (c == 11 || c == 12) ? CatStripe : CatOrange;
            case 9:
                if (c <= 3) return CatStripe;
                if (c >= 7 && c <= 10) return CatWhite;
                if (c == 6 || c == 11) return CatCream;
                return CatOrange;
            default:
                return CatOrange;
        }
    }

    private static SKColor CatSleepColor(int row, int c)
    {
        switch (row)
        {
            case 5:
                return CatOrange;
            case 6:
                if (c >= 12) return CatWhite;
                if (c == 11) return CatCream;
                if (c == 10) return CatStripe;
                return (c == 7 || c == 9) ? CatStripe : CatOrange;
            case 7:
                if (c == 13) return CatWhite;
                if (c >= 9) return CatWhite;
                if (c == 8) return CatStripe;
                return (c == 5 || c == 7) ? CatStripe : CatOrange;
            case 8:
                if (c >= 7 && c <= 11) return CatWhite;
                if (c >= 12) return CatOrange;
                if (c == 6 || c == 4) return CatStripe;
                return CatOrange;
            case 9:
                if (c >= 7 && c <= 9) return CatWhite;
                if (c == 10 || c == 12 || c == 0 || c == 5) return CatStripe;
                return CatOrange;
            default:
                return CatOrange;
        }
    }

    // --------------------------------------------------------------- settings

    public static void AttachSettings(object lS)
    {
        try
        {
            if (lS is null)
                return;

            Type lSType = lS.GetType();
            Type ovType = lSType.DeclaringType ?? throw new InvalidOperationException("ov type not found");

            MethodInfo pageFactory = lSType
                .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .First(m => m.Name == "y" && m.ReturnType == typeof(StackPanel)
                    && m.GetParameters().Length == 1
                    && m.GetParameters()[0].ParameterType == typeof(string));

            var page = (StackPanel)pageFactory.Invoke(lS, new object[] { "Traffic monitor" })!;
            // ov's own page factory already appended its title block. Guard against
            // a second call on the same instance finding an existing page.
            if (page.Children.Count > 0 && page.Children[0] is TextBlock)
            {
                for (int i = 1; i < page.Children.Count; i++)
                {
                    if (page.Children[i] is FrameworkElement fe && fe.Tag as string == "Miso.Traffic")
                        return;
                }
            }

            var toggleMethod = FindStatic(ovType, "y", 5,
                typeof(string), typeof(string), typeof(bool), typeof(Func<bool, bool>), typeof(bool));
            var optionsMethod = FindStatic(ovType, "y", 6,
                typeof(string), typeof(string), typeof(IReadOnlyList<(string Key, string Label)>),
                typeof(string), typeof(Action<string>), typeof(double));
            var textMethod = FindStatic(ovType, "y", 7,
                typeof(string), typeof(string), typeof(string), typeof(Action<string>),
                typeof(double), typeof(string), typeof(bool));

            TrafficOptions o = Settings.Current;

            void Add(FrameworkElement? row)
            {
                if (row is null) return;
                row.Tag = "Miso.Traffic";
                page.Children.Add(row);
            }

            FrameworkElement Toggle(string title, string description, bool value, Func<TrafficOptions, bool, TrafficOptions> change)
            {
                var setter = new Func<bool, bool>(v =>
                {
                    Settings.Update(s => change(s, v));
                    return v;
                });
                return (FrameworkElement)toggleMethod.Invoke(null,
                    new object[] { title, description, value, setter, true })!;
            }

            FrameworkElement Options(string title, string description,
                IReadOnlyList<(string Key, string Label)> options, string selected, Action<string> onChange)
            {
                return (FrameworkElement)optionsMethod.Invoke(null,
                    new object[] { title, description, options, selected, onChange, 300.0 })!;
            }

            FrameworkElement TextRow(string title, string description, string value, Action<string> onChange)
            {
                return (FrameworkElement)textMethod.Invoke(null,
                    new object[] { title, description, value, onChange, 140.0, "Save", false })!;
            }

            Add(Toggle("Swap download and upload",
                "Show upload before download in the traffic readout.",
                o.SwapOrder, (s, v) => s with { SwapOrder = v }));

            Add(Toggle("Short mode",
                "Use whole numbers and drop the \"B\" from byte-rate units (MB/s becomes M/s).",
                o.ShortMode, (s, v) => s with { ShortMode = v }));

            Add(Toggle("Hide speed unit",
                "Show only the number, without MB/s, KB/s or Mbps.",
                o.HideUnit, (s, v) => s with { HideUnit = v }));

            Add(Toggle("Space between value and unit",
                "Keep a space between the number and its unit.",
                o.SpaceBetween, (s, v) => s with { SpaceBetween = v }));

            Add(Toggle("Hide percent",
                "Drop the % sign from CPU, GPU and RAM readings.",
                o.HidePercent, (s, v) => s with { HidePercent = v }));

            Add(Options("Memory display",
                "Show memory as a percentage or as used/total GB.",
                new (string Key, string Label)[]
                {
                    ("pct", "Percent"),
                    ("used", "Used / total"),
                },
                o.MemoryMode == 1 ? "used" : "pct",
                key => Settings.Update(s => s with { MemoryMode = key == "used" ? 1 : 0 })));

            var adapters = new List<(string Key, string Label)> { ("", "All connections") };
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                        continue;
                    if (ConvertInterfaceAliasToLuid(ni.Name, out ulong luid) != 0)
                        continue;
                    string label = string.IsNullOrWhiteSpace(ni.Name) ? ni.Description : ni.Name;
                    adapters.Add((luid.ToString(CultureInfo.InvariantCulture), label));
                }
            }
            catch
            {
                // Keep the "All connections" option even if enumeration fails.
            }

            string selectedAdapter = o.SelectedLuid.HasValue
                ? o.SelectedLuid.Value.ToString(CultureInfo.InvariantCulture)
                : "";
            Add(Options("Network adapter",
                "Choose which adapter the speed readout monitors.",
                adapters,
                selectedAdapter,
                key =>
                {
                    if (string.IsNullOrEmpty(key))
                    {
                        Settings.Update(s => s with { SelectedLuid = null });
                    }
                    else if (ulong.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong luid))
                    {
                        Settings.Update(s => s with { SelectedLuid = luid });
                    }
                }));

            Add(TextRow("Monitoring interval (ms)",
                "Sampling interval from 100 to 60000 ms. Leave blank for the built-in default.",
                o.IntervalMs > 0 ? o.IntervalMs.ToString(CultureInfo.InvariantCulture) : "",
                text =>
                {
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        Settings.Update(s => s with { IntervalMs = 0 });
                        return;
                    }
                    if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int ms))
                    {
                        ms = Math.Clamp(ms, 100, 60000);
                        Settings.Update(s => s with { IntervalMs = ms });
                    }
                }));
        }
        catch (Exception ex)
        {
            ReportError(ex);
        }
    }

    private static MethodInfo FindStatic(Type type, string name, int paramCount, params Type[] parameters)
    {
        foreach (MethodInfo m in type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (m.Name != name || m.GetParameters().Length != paramCount)
                continue;
            var ps = m.GetParameters();
            bool match = true;
            for (int i = 0; i < paramCount; i++)
            {
                if (ps[i].ParameterType != parameters[i])
                {
                    match = false;
                    break;
                }
            }
            if (match)
                return m;
        }
        throw new MissingMethodException(type.FullName, name);
    }

    private static void ReportError(Exception ex)
    {
        try
        {
            string path = Path.Combine(Path.GetTempPath(), "miso-traffic-settings-error.log");
            File.AppendAllText(path, DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture)
                + " " + ex + Environment.NewLine);
        }
        catch
        {
            // Diagnostics only.
        }
    }

    [DllImport("iphlpapi.dll", CharSet = CharSet.Unicode)]
    private static extern int ConvertInterfaceAliasToLuid(string interfaceAlias, out ulong interfaceLuid);
}
