using System.Globalization;
using System.IO;
using Miso.Traffic;
using SkiaSharp;

// Exercises the pure hooks against known inputs so a formatting regression
// shows up before the app ever runs. AttachSettings needs a live WPF tree and
// is verified by launching Miso instead.

int fails = 0;

void Check(string label, string got, string want)
{
    bool ok = got == want;
    if (!ok) fails++;
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {label,-46} got=[{got}] want=[{want}]");
}

void Apply(TrafficOptions o)
{
    Settings.Update(_ => o);
}

void Reset() => Apply(new TrafficOptions());

Console.WriteLine("--- default: byte rate ---");
Reset();
Check("1 MiB/s", TrafficHooks.FormatSpeed(1048576.0, false), "1.0 MB/s");
Check("512 KiB/s", TrafficHooks.FormatSpeed(524288.0, false), "512 KB/s");
Check("900 B/s", TrafficHooks.FormatSpeed(900.0, false), "900 B/s");
Check("2.5 MiB/s", TrafficHooks.FormatSpeed(2621440.0, false), "2.5 MB/s");

Console.WriteLine("--- default: bit rate ---");
Check("10 Mbit/s", TrafficHooks.FormatSpeed(1250000.0, true), "10.0 Mbps");
Check("100 kbit/s", TrafficHooks.FormatSpeed(12500.0, true), "100 Kbps");
Check("500 bit/s", TrafficHooks.FormatSpeed(62.5, true), "500 bps");

Console.WriteLine("--- short mode ---");
Apply(new TrafficOptions { ShortMode = true });
Check("1 MiB/s", TrafficHooks.FormatSpeed(1048576.0, false), "1 M/s");
Check("512 KiB/s", TrafficHooks.FormatSpeed(524288.0, false), "512 K/s");
Check("900 B/s", TrafficHooks.FormatSpeed(900.0, false), "900 /s");
Check("2.6 MiB/s rounds", TrafficHooks.FormatSpeed(2726297.0, false), "3 M/s");
Check("10 Mbit/s keeps unit", TrafficHooks.FormatSpeed(1250000.0, true), "10 Mbps");

Console.WriteLine("--- hide unit ---");
Apply(new TrafficOptions { HideUnit = true });
Check("1 MiB/s", TrafficHooks.FormatSpeed(1048576.0, false), "1.0");
Apply(new TrafficOptions { HideUnit = true, ShortMode = true });
Check("1 MiB/s short", TrafficHooks.FormatSpeed(1048576.0, false), "1");

Console.WriteLine("--- no space ---");
Apply(new TrafficOptions { SpaceBetween = false });
Check("1 MiB/s", TrafficHooks.FormatSpeed(1048576.0, false), "1.0MB/s");
Check("10 Mbit/s", TrafficHooks.FormatSpeed(1250000.0, true), "10.0Mbps");

Console.WriteLine("--- stats network swap / pill hide ---");
Reset();
const string NetLine = "\u2193 1.0 MB/s   \u2191 512 KB/s";
Check("kept as-is", TrafficHooks.TransformStatsNetwork(NetLine), NetLine);
Apply(new TrafficOptions { SwapOrder = true });
Check("swapped", TrafficHooks.TransformStatsNetwork(NetLine), "\u2191 512 KB/s   \u2193 1.0 MB/s");
Check("no arrows untouched", TrafficHooks.TransformStatsNetwork("CPU 12%"), "CPU 12%");
Check("pill network hidden", TrafficHooks.HidePillNetwork(NetLine), "");

Console.WriteLine("--- taskbar readout ---");
Reset();
Check("default taskbar text",
    TrafficHooks.BuildTrafficText(1048576.0, 524288.0, false, new TrafficOptions()),
    "\u2193 1.0 MB/s   \u2191 512 KB/s");
Check("swapped taskbar text",
    TrafficHooks.BuildTrafficText(1048576.0, 524288.0, false, new TrafficOptions { SwapOrder = true }),
    "\u2191 512 KB/s   \u2193 1.0 MB/s");
Check("short taskbar text",
    TrafficHooks.BuildTrafficText(1048576.0, 524288.0, false, new TrafficOptions { ShortMode = true }),
    "\u2193 1 M/s   \u2191 512 K/s");
Check("hidden unit taskbar text",
    TrafficHooks.BuildTrafficText(1048576.0, 524288.0, false, new TrafficOptions { HideUnit = true }),
    "\u2193 1.0   \u2191 512");
Check("no space taskbar text",
    TrafficHooks.BuildTrafficText(1048576.0, 524288.0, false, new TrafficOptions { SpaceBetween = false }),
    "\u2193 1.0MB/s   \u2191 512KB/s");

Console.WriteLine("--- stats rows ---");
Reset();
Check("cpu row default", TrafficHooks.TransformStatsRow("CPU 12%", 0, 8.0, 32.0), "CPU 12%");
Check("ram row default", TrafficHooks.TransformStatsRow("RAM 25%", 2, 8.0, 32.0), "RAM 25%");
Apply(new TrafficOptions { HidePercent = true });
Check("cpu row hide %", TrafficHooks.TransformStatsRow("CPU 12%", 0, 8.0, 32.0), "CPU 12");
Check("ram row hide %", TrafficHooks.TransformStatsRow("RAM 25%", 2, 8.0, 32.0), "RAM 25");
Apply(new TrafficOptions { MemoryMode = 1 });
Check("ram used/total", TrafficHooks.TransformStatsRow("RAM 25%", 2, 8.0, 32.0), "8.0/32.0 GB");
Check("cpu row unaffected", TrafficHooks.TransformStatsRow("CPU 12%", 0, 8.0, 32.0), "CPU 12%");
Check("total zero falls back", TrafficHooks.TransformStatsRow("RAM 25%", 2, 0.0, 0.0), "RAM 25%");

Console.WriteLine("--- overlay items ---");
Reset();
var ram = ("RAM", "25%", (float?)0.25f);
var same = TrafficHooks.PostOverlayItem(ram, 8, 8.0, 32.0);
Check("ram default", same.Value, "25%");
Apply(new TrafficOptions { MemoryMode = 1 });
var used = TrafficHooks.PostOverlayItem(ram, 8, 8.0, 32.0);
Check("ram used/total", used.Value, "8.0/32.0 GB");
Check("ram level kept", used.Level?.ToString("0.00", CultureInfo.InvariantCulture) ?? "null", "0.25");
Apply(new TrafficOptions { HidePercent = true });
Check("ram hide %", TrafficHooks.PostOverlayItem(ram, 8, 8.0, 32.0).Value, "25");
var cpu = ("CPU", "12%", (float?)0.12f);
Check("cpu hide %", TrafficHooks.PostOverlayItem(cpu, 2, 0, 0).Value, "12");
var gpuOff = ("GPU", "-", (float?)null);
Check("gpu dash untouched", TrafficHooks.PostOverlayItem(gpuOff, 4, 0, 0).Value, "-");
var net = ("NET", "1.0 MB/s", (float?)null);
Check("network untouched", TrafficHooks.PostOverlayItem(net, 16, 0, 0).Value, "1.0 MB/s");

Console.WriteLine("--- overlay order ---");
Reset();
var order = new[] { 1, 2, 4, 8, 16, 64, 32 };
string Join(object o) => string.Join(",", ((int[])o));
Check("default order", Join(TrafficHooks.OrderOverlayItems(order)), "1,2,4,8,16,64,32");
Apply(new TrafficOptions { SwapOrder = true });
Check("swapped order", Join(TrafficHooks.OrderOverlayItems(order)), "1,2,4,8,64,16,32");
Check("source array untouched", string.Join(",", order), "1,2,4,8,16,64,32");

Console.WriteLine("--- interval ---");
Reset();
Check("default passes through", TrafficHooks.EffectiveInterval(3.0).ToString("0.###", CultureInfo.InvariantCulture), "3");
Apply(new TrafficOptions { IntervalMs = 500 });
Check("500 ms", TrafficHooks.EffectiveInterval(3.0).ToString("0.###", CultureInfo.InvariantCulture), "0.5");
Apply(new TrafficOptions { IntervalMs = 5 });
Check("below floor clamps", TrafficHooks.EffectiveInterval(3.0).ToString("0.###", CultureInfo.InvariantCulture), "0.1");
Apply(new TrafficOptions { IntervalMs = 999999 });
Check("above ceiling clamps", TrafficHooks.EffectiveInterval(3.0).ToString("0.###", CultureInfo.InvariantCulture), "60");

Console.WriteLine("--- idle face default ---");
Check("fresh empty default becomes pet", TrafficHooks.DefaultIdleFace("empty"), "pet");
Check("null default becomes pet", TrafficHooks.DefaultIdleFace(null!), "pet");
Check("pet default stays pet", TrafficHooks.DefaultIdleFace("pet"), "pet");
Check("saved time passes through", TrafficHooks.DefaultIdleFace("time"), "time");
Check("saved date passes through", TrafficHooks.DefaultIdleFace("date"), "date");

Console.WriteLine("--- pet palette ---");
static string Rgba(SKColor c) => $"{c.Red:X2}{c.Green:X2}{c.Blue:X2}{c.Alpha:X2}";
var baseColor = new SKColor(0xFF, 0xAA, 0x55, 0xF0);
Check("cat walk orange body", Rgba(TrafficHooks.PetPixelColor(5, 7, true, 1, 0, 0, 1f, baseColor)), "E39455F0");
Check("cat walk white chest", Rgba(TrafficHooks.PetPixelColor(5, 11, true, 1, 0, 0, 1f, baseColor)), "FFF6E8F0");
Check("cat walk stripe tail", Rgba(TrafficHooks.PetPixelColor(5, 1, true, 1, 0, 0, 1f, baseColor)), "C97836F0");
Check("cat sit pink nose", Rgba(TrafficHooks.PetPixelColor(4, 10, true, 0, 0, 0, 1f, baseColor)), "E87B87F0");
Check("cat look dark eye", Rgba(TrafficHooks.PetPixelColor(3, 9, true, 0, 1, 0, 1f, baseColor)), "22160DF0");
Check("cat sit closed eye stripe", Rgba(TrafficHooks.PetPixelColor(3, 8, true, 0, 0, 0, 1f, baseColor)), "C97836F0");
Check("cat sleep white belly", Rgba(TrafficHooks.PetPixelColor(8, 8, true, 3, 0, 0, 1f, baseColor)), "FFF6E8F0");
Check("cat sleep dark stripe", Rgba(TrafficHooks.PetPixelColor(8, 6, true, 3, 0, 0, 1f, baseColor)), "C97836F0");
Check("cat mirrored col", Rgba(TrafficHooks.PetPixelColor(5, 3, false, 0, 0, 0, 1f, baseColor)), "FFF6E8F0");
Check("cat half alpha", Rgba(TrafficHooks.PetPixelColor(5, 7, true, 1, 0, 0, 0.5f, baseColor)), "E3945578");
Check("dog passthrough", Rgba(TrafficHooks.PetPixelColor(5, 7, true, 1, 0, 1, 1f, baseColor)), "FFAA55F0");
Check("bunny passthrough", Rgba(TrafficHooks.PetPixelColor(5, 7, true, 1, 0, 2, 1f, baseColor)), "FFAA55F0");

Console.WriteLine("--- persistence round trip ---");
Apply(new TrafficOptions
{
    SwapOrder = true,
    ShortMode = true,
    HideUnit = true,
    SpaceBetween = false,
    HidePercent = true,
    MemoryMode = 1,
    IntervalMs = 750,
});
Console.WriteLine("wrote " + Settings.FilePath);
Console.WriteLine(File.ReadAllText(Settings.FilePath));

Reset();
Console.WriteLine(fails == 0 ? "ALL OK" : $"{fails} FAILURES");
return fails == 0 ? 0 : 1;
