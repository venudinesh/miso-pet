using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Miso;

/// <summary>
/// Mirrors the frontend's store facade. The page keeps its own copy and pushes
/// 250 ms-debounced deltas through store_patch; this side is the durable half.
///
/// A patch entry value of null means "delete this key", matching the page's
/// `i === null ? delete U[e] : U[e] = i`.
/// </summary>
public sealed class Store
{
    private readonly string _path;
    private readonly JsonObject _root = new();
    private readonly object _gate = new();

    /// <summary>
    /// Raised after any successful write, with the delta that was applied.
    /// The frontend's <c>store-patch</c> event expects exactly this shape:
    /// <c>{ entries, wiped }</c>, where a null entry means "delete this key".
    /// </summary>
    public event Action<string, bool>? Changed;

    public Store(string path)
    {
        _path = path;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Load();
    }

    // ------------------------------------------------------------------ io

    private void Load()
    {
        // A fresh install has no file at all. RepairLife still has to run:
        // it seeds the 12-hour drain and forces live weather off, and on an
        // empty store those seeds are the whole point — the page's own
        // defaults are the old fast drain and weather on.
        if (!File.Exists(_path))
        {
            RepairLife();
            return;
        }

        try
        {
            var text = File.ReadAllText(_path);
            if (string.IsNullOrWhiteSpace(text))
            {
                RepairLife();
                return;
            }

            if (JsonNode.Parse(text) is JsonObject obj)
                foreach (var kv in obj)
                    _root[kv.Key] = kv.Value?.DeepClone();

            RepairLife();
        }
        catch (JsonException)
        {
            // Corrupt file: start clean rather than refuse to boot.
            _root.Clear();
            RepairLife();
        }
    }

    /// <summary>
    /// The 1.0.5 fixes, applied once at load so an existing save is repaired
    /// instead of carried forward broken:
    ///   - a cat that died on the old 30-minute drain comes back alive with
    ///     starter stats (the album keeps its farewell pages; nothing else
    ///     in the save is touched);
    ///   - the stat drain defaults to 12 hours for a full bar, and live
    ///     weather is off. Both apply only when the save has no value of
    ///     its own, so a user's own settings choices stand.
    /// </summary>
    private void RepairLife()
    {
        try
        {
            bool changed = false;

            if (_root["petLife.v1"] is JsonObject life &&
                life["isDead"] is JsonValue dead && dead.TryGetValue<bool>(out var isDead) && isDead)
            {
                life["isDead"] = false;
                life["hunger"] = 40;
                life["happiness"] = 70;
                life["energy"] = 80;
                life["health"] = 100;
                life["poops"] = 0;
                life["isSleeping"] = false;
                changed = true;
            }

            if (_root["statDrainSeconds"] is null)
            {
                _root["statDrainSeconds"] = 43200;
                changed = true;
            }

            if (_root["liveWeather"] is not JsonValue weather ||
                !weather.TryGetValue<bool>(out var live) || live)
            {
                _root["liveWeather"] = false;
                changed = true;
            }

            if (changed) Save();
        }
        catch (Exception)
        {
            // A save that cannot be repaired still boots; the page defaults apply.
        }
    }

    private void Save()
    {
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, _root.ToJsonString());
        File.Move(tmp, _path, overwrite: true);
    }

    // ------------------------------------------------------------- commands

    /// <summary>store_load — the whole map as a JSON string.</summary>
    public string LoadJson() => _root.ToJsonString();

    /// <summary>
    /// store_patch — merge a delta. Returns the canonical snapshot the page
    /// should adopt, so a concurrent write elsewhere converges.
    /// </summary>
    public object? Patch(JsonElement args)
    {
        string entriesJson;

        lock (_gate)
        {
            if (args.ValueKind != JsonValueKind.Object ||
                !args.TryGetProperty("entries", out var entries) ||
                entries.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            foreach (var prop in entries.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Null)
                    _root.Remove(prop.Name);
                else
                    _root[prop.Name] = JsonNode.Parse(prop.Value.GetRawText());
            }

            Save();
            entriesJson = entries.GetRawText();
        }

        // Outside the lock: a listener may call back into the store.
        Changed?.Invoke(entriesJson, false);
        return null;
    }

    public object? Wipe()
    {
        lock (_gate)
        {
            _root.Clear();
            try { File.Delete(_path); } catch (IOException) { }
        }

        Changed?.Invoke("{}", true);
        return null;
    }

    // ------------------------------------------------------------------ read

    /// <summary>Read a single key's JSON text, for native decisions like onboarding.</summary>
    public string? GetRaw(string key)
    {
        lock (_gate)
            return _root[key]?.ToJsonString();
    }

    /// <summary>Read a single key, for native decisions like launchAtLogin.</summary>
    public string? GetString(string key)
    {
        lock (_gate)
            return _root[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    }
}
