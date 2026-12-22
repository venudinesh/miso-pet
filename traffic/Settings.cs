using System.IO;
using System.Text.Json;

namespace Miso.Traffic;

/// <summary>
/// Traffic monitor options. One immutable instance is published atomically;
/// render and sampler threads read the volatile snapshot without locking.
/// </summary>
public sealed record TrafficOptions
{
    public bool SwapOrder { get; init; }
    public bool ShortMode { get; init; }
    public bool HideUnit { get; init; }
    public bool SpaceBetween { get; init; } = true;
    public bool HidePercent { get; init; }
    public int MemoryMode { get; init; }
    public ulong? SelectedLuid { get; init; }
    public int IntervalMs { get; init; }
}

public static class Settings
{
    private static readonly object Gate = new();
    private static TrafficOptions _current = Load();
    private static string? _path;

    public static string FilePath
    {
        get
        {
            if (_path is null)
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Miso");
                _path = Path.Combine(dir, "traffic-settings.json");
            }
            return _path;
        }
    }

    public static TrafficOptions Current => Volatile.Read(ref _current);

    public static void Update(Func<TrafficOptions, TrafficOptions> change)
    {
        lock (Gate)
        {
            var next = Normalize(change(_current));
            Volatile.Write(ref _current, next);
            Save(next);
        }
    }

    private static TrafficOptions Normalize(TrafficOptions opts)
    {
        if (opts.MemoryMode is < 0 or > 1)
            opts = opts with { MemoryMode = 0 };
        if (opts.IntervalMs < 0)
            opts = opts with { IntervalMs = 0 };
        else if (opts.IntervalMs > 0)
            opts = opts with { IntervalMs = Math.Clamp(opts.IntervalMs, 100, 60000) };
        return opts;
    }

    private static TrafficOptions Load()
    {
        try
        {
            string path = FilePath;
            if (File.Exists(path))
            {
                var opts = JsonSerializer.Deserialize<TrafficOptions>(File.ReadAllText(path),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (opts is not null)
                    return Normalize(opts);
            }
        }
        catch
        {
            // A broken settings file must never take the display down.
        }
        return new TrafficOptions();
    }

    private static void Save(TrafficOptions opts)
    {
        try
        {
            string path = FilePath;
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            string json = JsonSerializer.Serialize(opts, new JsonSerializerOptions
            {
                WriteIndented = true,
            });
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            // Write failures leave the in-memory snapshot in force.
        }
    }
}
