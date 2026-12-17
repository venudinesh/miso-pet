using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;

namespace Miso;

/// <summary>
/// The native half of the Tamanotch contract: 27 commands in, 8 events out.
/// Shapes are taken from the shipped bundle, not guessed.
/// </summary>
public sealed class Bridge
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = null,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never
    };

    private readonly PetWindow _win;
    private readonly Store _store;
    private readonly Window? _self;          // window that hosts this bridge's page
    private readonly Action<string>? _post;  // how replies/events reach that page

    // One store for the whole process: the island, the settings page and the
    // album all read and write the same file, and the 250 ms debounce has to
    // see every writer.
    private static Store? _shared;
    private static bool   _storeHooked;

    // The page's last publish_status payload. The album and the settings page
    // ask for it with island_call("status") and expect it back on
    // island-status — see `pi` in main-6QRCV5QV.js. That event is a stream, not
    // a one-shot: `pi.listen` subscribes once and keeps `be` current.
    private static JsonElement? _status;

    // Windows that asked for status before the island had published anything.
    // They are flushed on the next publish rather than left hanging, because
    // `await pi.listen()` gates the rest of the settings page's startup.
    private static readonly List<Bridge> _statusWaiters = new();

    public Bridge(PetWindow win)
        : this(win, null, null) { }

    public Bridge(PetWindow win, Window? self, Action<string>? post)
    {
        _win  = win;
        _self = self;
        _post = post;

        _shared ??= new Store(Path.Combine(DataDir(), "store.json"));
        _store = _shared;

        ReconcileAutostart();

        Bus.Register(this);

        if (_self is null) Bus.Island = this;

        // One subscription for the process, not one per window: the island, the
        // settings page and the album all write the same file, and every writer
        // has to reach every reader or the settings page silently does nothing.
        if (!_storeHooked)
        {
            _storeHooked = true;

            _store.Changed += (entriesJson, wiped) =>
            {
                using var doc = JsonDocument.Parse(entriesJson);

                Bus.Broadcast("store-patch", new
                {
                    entries = doc.RootElement.Clone(),
                    wiped
                });
            };
        }
    }

    private static string DataDir()    {
        var data = PetHost.DataDir;

        Directory.CreateDirectory(data);
        return data;
    }

    // ------------------------------------------------------------- inbound

    public void Receive(string json)
    {
        long id = 0;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (!root.TryGetProperty("kind", out var kindEl)) return;
            if (kindEl.GetString() != "invoke") return;   // "listen" needs no reply

            id = root.GetProperty("id").GetInt64();
            var cmd = root.GetProperty("cmd").GetString() ?? "";

            var args = root.TryGetProperty("args", out var a) ? a : default;

            var result = Dispatch(cmd, args);
            Reply(id, result, null);

            Trace.WriteLine($"[cmd] {cmd} {Truncate(json)}");
        }
        catch (Exception ex)
        {
            Reply(id, null, ex.Message);
        }
    }

    private object? Dispatch(string cmd, JsonElement a) => cmd switch
    {
        "boot"               => new { version = PetHost.Version, cursorPoll = true, autostarted = PetHost.Autostarted },
        "load_store"         => _store.LoadJson(),
        "store_patch"        => _store.Patch(a),
        "store_wipe"         => _store.Wipe(),

        "set_window_mode"    => SetWindowMode(Str(a, "mode")),
        "set_hit_rects"      => SetHitRects(a),
        "reposition"         => Reposition(),
        "hide_window"        => HideWindow(),
        "aux_drag"           => AuxDrag(),
        "quit_app"           => Quit(),

        "idle_seconds"       => _win.IdleSeconds(),
        "open_url"           => OpenUrl(Str(a, "url")),
        "keyboard_note"      => KeyboardNote(Str(a, "name"), Str(a, "text")),
        "island_call"        => IslandCall(Str(a, "method"), a),
        "log_error"          => LogError(Str(a, "message")),

        "set_tray_state"     => SetTrayState(a),
        "publish_status"     => PublishStatus(a),
        "album_save_photo"   => AlbumSave(Str(a, "name"), Str(a, "data")),
        "album_photo"        => AlbumPhoto(Str(a, "name")),

        // Roam. The cat walks the tops of real windows, so these two are the
        // whole desktop-awareness surface: one static rect, one live scan.
        "desktop_info"       => Desktop.Info(_win),
        "desktop_scan"       => Desktop.Scan(),

        "logs"               => OpenLogs(),

        "set_autostart"      => SetAutostart(a),
        "autostart_enabled"  => AutostartEnabled(),

        "show_settings"      => Windows.ShowSettings(Str(a, "tab")),
        "show_album"         => Windows.ShowAlbum(),

        "list_screens"       => Screens.List(),
        "set_screen"         => Screens.Apply(_win, Str(a, "name")),

        _ => throw new InvalidOperationException($"unknown command: {cmd}")
    };

    // ------------------------------------------------------------- outbound

    /// <summary>Drop this window from the fan-out. Called when it closes.</summary>
    public void Detach() => Bus.Unregister(this);

    private void Post(string json)
    {
        if (_post is not null) _post(json);
        else _win.Post(json);
    }

    public void Emit(string ev, object? payload)
    {
        Post(JsonSerializer.Serialize(new
        {
            kind = "event",
            @event = ev,
            eventId = 0,
            payload
        }, Json));
    }

    private void Reply(long id, object? result, string? error)
    {
        Post(JsonSerializer.Serialize(new
        {
            kind = "reply",
            id,
            result,
            error
        }, Json));
    }

    // ------------------------------------------------------------ commands

    private object? SetWindowMode(string? mode)
    {
        // Window geometry, measured from the running cutti.exe via CDP.
        // The window is NOT the island: the island is drawn on the page canvas,
        // centred, and the rest of the window stays transparent.
        //   strip  184 x 24      hidden state only (fsm "hidden")
        //   panel  720 x 320     the app's default window; island lives inside it
        //                        (compact 344x32, expanded 640x160/150/180)
        //   full   whole work area, desktop roam
        //
        // "full" is the roam surface: it has to cover the monitor the cat is on
        // and start at that monitor's origin, not the primary's.
        if (mode == "full")
        {
            var area = Screens.CurrentWorkArea(_win) ?? SystemParameters.WorkArea;

            _win.PlaceAt(area.Left, area.Top, area.Width, area.Height);
            return null;
        }

        var (w, h) = mode switch
        {
            "strip" => (184d, 24d),
            "panel" => (720d, 320d),
            _       => (720d, 320d)
        };

        // Hosted, the notch is NotchPixel's, not ours. The shell draws the pet
        // in its own island, so "strip" stays empty. "panel" is the room: the
        // page asks for it for the compact pill too, so the window decides from
        // the geometry the page publishes (PetWindow.TryOpenRoom) rather than
        // from the mode string. "full" above is the desktop roam and is always
        // allowed.
        if (PetHost.Hosted)
        {
            if (mode == "strip")
            {
                _win.HideRoom();
            }
            else if (mode == "panel" && _win.RoomIntent)
            {
                _win.TryOpenRoom();
            }

            return null;
        }

        _win.ResizeCentered(w, h);
        return null;
    }

    /// <summary>
    /// True once the page has finished its first-run onboarding. A fresh install
    /// has no key at all, which counts as "not yet" — and hosted, that onboarding
    /// is the only way a new user ever meets the pet, so the room is allowed to
    /// open for it without a tray click.
    /// </summary>
    public static bool Onboarded
    {
        get
        {
            // Stored as a JSON boolean, so the raw text is what to compare —
            // GetString only reads JSON strings.
            var raw = _shared?.GetRaw("onboardedV1");

            return raw is not null &&
                   string.Equals(raw.Trim(), "true", StringComparison.OrdinalIgnoreCase);
        }
    }

    private object? SetHitRects(JsonElement a)
    {
        if (a.ValueKind != JsonValueKind.Object ||
            !a.TryGetProperty("rects", out var r) ||
            r.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        // The page sends [{x,y,w,h}, ...] — verified from Bi() in main-6QRCV5QV.js,
        // which does ls.map(t => [t.x,t.y,t.w,t.h]). Flat number arrays are
        // accepted too so a caller can hand over a packed buffer.
        //
        // Each entry may also carry k — the publisher's key: "cat", "island" or
        // "pop". The host pads the three differently, so the key rides alongside
        // the quad list rather than inside it.
        var flat  = new List<double>(r.GetArrayLength() * 4);
        var kinds = new List<string>(r.GetArrayLength());

        foreach (var item in r.EnumerateArray())
        {
            int before = flat.Count;

            if (item.ValueKind == JsonValueKind.Object)
            {
                flat.Add(Num(item, "x"));
                flat.Add(Num(item, "y"));
                flat.Add(Num(item, "w"));
                flat.Add(Num(item, "h"));
            }
            else if (item.ValueKind == JsonValueKind.Array)
            {
                // The page's Bi() builds {x,y,w,h} objects, but the packed form
                // [x,y,w,h] is accepted too — same numbers, one less parse.
                foreach (var n in item.EnumerateArray())
                    if (n.ValueKind == JsonValueKind.Number)
                        flat.Add(n.GetDouble());
            }
            else if (item.ValueKind == JsonValueKind.Number)
            {
                flat.Add(item.GetDouble());
            }

            var kind = item.ValueKind == JsonValueKind.Object &&
                       item.TryGetProperty("k", out var k) &&
                       k.ValueKind == JsonValueKind.String
                           ? k.GetString() ?? ""
                           : "";

            for (int i = before / 4; i < flat.Count / 4; i++)
                kinds.Add(kind);
        }

        _win.ApplyHitRects(flat.ToArray(), kinds.ToArray());
        return null;
    }

    private static double Num(JsonElement o, string key) =>
        o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number
            ? v.GetDouble()
            : 0d;

    private static bool Flag(JsonElement o, string key) =>
        o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;

    private object? Reposition()
    {
        // Re-anchor on whichever monitor the island currently sits on, so a
        // multi-monitor setup does not snap it back to the primary.
        var current = Screens.CurrentName(_win);

        if (current is not null)
            Screens.Apply(_win, current);
        else
            _win.ResizeCentered(_win.Width, _win.Height);

        return null;
    }

    private object? HideWindow()
    {
        if (_self is not null) _self.Hide();
        else _win.Hide();
        return null;
    }

    // Borderless secondary windows drag by their top strip (bridge.js).
    // ReleaseCapture + WM_NCLBUTTONDOWN/HTCAPTION is the standard modal
    // move loop: Windows tracks the cursor until the button is released.
    private const int WM_NCLBUTTONDOWN = 0x00A1;
    private const int HTCAPTION = 2;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    private object? AuxDrag()
    {
        if (_self is not AuxWindow) return null;

        var hwnd = new System.Windows.Interop.WindowInteropHelper(_self).Handle;
        if (hwnd == IntPtr.Zero) return null;

        ReleaseCapture();
        SendMessage(hwnd, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
        return null;
    }

    private object? Quit()
    {
        PetHost.Exit();
        return null;
    }

    private object? OpenUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme is not ("http" or "https")) return null;

        Process.Start(new ProcessStartInfo(uri.ToString()) { UseShellExecute = true });
        return null;
    }

    private object? KeyboardNote(string? name, string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;

        // The original writes "walked on the keyboard.txt" and opens it in
        // notepad — that is the whole joke of the feature: the cat typed on your
        // keyboard and left you a note.
        try
        {
            var dir  = Path.Combine(DataDir(), "notes");
            Directory.CreateDirectory(dir);

            var file = Path.Combine(dir, "walked on the keyboard.txt");

            File.AppendAllText(file,
                $"{(string.IsNullOrWhiteSpace(name) ? "the cat" : name)}: {text}{Environment.NewLine}");

            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{file}\"")
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[note] failed: {ex.Message}");
        }

        return null;
    }

    private object? LogError(string? message)
    {
        Trace.WriteLine($"[page] {message}");
        return null;
    }

    private object? SetTrayState(JsonElement a)
    {
        // { pomodoro, phase, minutesLeft, focusMinutes, out, musicOn } — the
        // page's single source of truth for what the tray menu says.
        Tray.Update(a.GetRawText());
        return null;
    }

    private object? PublishStatus(JsonElement a)
    {
        // The island publishes its whole status object here once a second and on
        // every change. Two things follow from that:
        //   1. the latest object is cached for island_call("status"),
        //   2. the event is re-broadcast to the other windows, because `pi.listen`
        //      is a single subscription and the album/settings header would go
        //      stale without a stream.
        if (a.ValueKind != JsonValueKind.Object ||
            !a.TryGetProperty("status", out var s) ||
            s.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var status = s.Clone();
        _status = status;

        // The pill paints the pet's own HUD, so the numbers the room header
        // shows are handed to the renderer as they arrive rather than being
        // looked up again at paint time.
        try
        {
            PetBridge.SetStat(
                Str(status, "petName") ?? "Pet",
                Str(status, "stage") ?? "",
                Str(status, "ageLabel") ?? "",
                Str(status, "doing") ?? "",
                Num(status, "food"),
                Num(status, "joy"),
                Num(status, "energy"),
                Num(status, "health"));

            // The page's life state, for the pill's animation: pose, mood,
            // errand, face, place, facing, whether it is looking at you, toy
            // and zoomies. Older pages omit these; SetLife keeps the last.
            PetBridge.SetLife(
                Str(status, "pose"),
                Str(status, "mood"),
                Str(status, "errand"),
                Str(status, "face"),
                Flag(status, "isSleeping"),
                Flag(status, "isDead"),
                Num(status, "place"),
                Flag(status, "facingRight"),
                Flag(status, "looking"),
                Str(status, "toy"),
                Num(status, "zooming") != 0);

            PetBridge.SetOut(Flag(status, "out"));
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[stat] {ex.Message}");
        }

        Bridge[] waiting;

        lock (_statusWaiters)
        {
            waiting = _statusWaiters.ToArray();
            _statusWaiters.Clear();
        }

        foreach (var b in waiting)
        {
            try { b.Emit("island-status", status); }
            catch (Exception ex) { Trace.WriteLine($"[status] waiter failed: {ex.Message}"); }
        }

        if (waiting.Length > 0)
            Trace.WriteLine($"[status] flushed {waiting.Length} waiter(s)");

        Bus.BroadcastExcept(this, "island-status", status);

        return null;
    }

    private object? AlbumSave(string? name, string? base64)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(base64))
            return null;

        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            "Tamanotch");

        Directory.CreateDirectory(dir);

        // The page sends a bare base64 body (no data: prefix) plus a filename
        // that already carries its extension — see album-BWcfU6FO.js.
        var safe = string.Concat(name.Split(Path.GetInvalidFileNameChars()));
        if (string.IsNullOrWhiteSpace(safe)) safe = "photo.jpg";

        var path = Path.Combine(dir, safe);

        File.WriteAllBytes(path, Convert.FromBase64String(base64));
        return path;
    }

    /// <summary>
    /// Reads back a saved album photo as a bare base64 JPEG body. The frontend
    /// prepends <c>data:image/jpeg;base64,</c> itself, so the prefix must not be
    /// included here — see the <c>oe()</c> helper in album-BWcfU6FO.js.
    /// </summary>
    private object? AlbumPhoto(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;

        var safe = string.Concat(name.Split(Path.GetInvalidFileNameChars()));
        if (string.IsNullOrWhiteSpace(safe)) return null;

        var dir  = AlbumDir();
        var path = Path.Combine(dir, safe);

        if (!File.Exists(path)) return null;

        return Convert.ToBase64String(File.ReadAllBytes(path));
    }

    private static string AlbumDir()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            "Tamanotch");

        Directory.CreateDirectory(dir);
        return dir;
    }

    private object? OpenLogs()
    {
        // logs { open } in the original opens the log file itself, so the user
        // can read the failure the fatal dialog pointed at.
        var path = TraceLogPath();

        if (File.Exists(path)) ShellOpen(path);
        else
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) ShellOpen(dir);
        }

        return null;
    }

    private static void ShellOpen(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[shell] {path}: {ex.Message}");
        }
    }

    // ------------------------------------------------------------ autostart

    private const string RunKey      = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    // The launcher, never the shell. Only the launcher puts DOTNET_STARTUP_HOOKS
    // into the child's environment, so an entry aimed at NotchPixel.exe would log
    // in to a petless shell — which is exactly what a bare "NotchPixel" entry
    // does, and why that one is dropped when this is switched on.
    private const string RunName = "Miso";

    // The names this value has carried: the original's, then the one this
    // product used before 0.2.0. Kept readable so an upgrade clears them
    // instead of leaving a second login entry behind.
    private static readonly string[] LegacyRunNames = { "Cutti", "NotchPixel Pet" };

    /// <summary>
    /// What Windows should start at login: the launcher sitting beside this
    /// assembly, or this process when it is itself the pet launcher.
    /// The shell is never a valid target: starting NotchPixel.exe directly
    /// skips the startup hook, so the cat would not be there.
    /// </summary>
    private static string AutostartTarget()
    {
        var launcher = Path.Combine(AppContext.BaseDirectory, "Miso.exe");
        if (File.Exists(launcher)) return launcher;

        var self = Environment.ProcessPath ?? string.Empty;

        return string.Equals(Path.GetFileName(self), "Miso.exe", StringComparison.OrdinalIgnoreCase)
            ? self
            : string.Empty;
    }

    private static bool _autostartReconciled;

    /// <summary>
    /// The store remembers the switch, Windows remembers the entry, and the
    /// shell keeps an entry of its own aimed at itself. Once per process,
    /// make the registry agree with the store: the toggle the page shows has
    /// to be the thing that actually runs at login. A login entry the user
    /// disabled in Task Manager is left disabled.
    /// </summary>
    private void ReconcileAutostart()
    {
        if (_autostartReconciled) return;
        _autostartReconciled = true;

        // Only the installed product owns the login entry. A standalone
        // development run (Miso.exe out of a bin folder) must not retarget
        // Windows to the build tree.
        if (!PetHost.Hosted) return;

        try
        {
            var on = _store.GetRaw("launchAtLogin") == "true";

            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key is null) return;

            if (on)
            {
                var exe = AutostartTarget();
                if (exe.Length == 0)
                {
                    Trace.WriteLine("[autostart] no launcher beside the pet; entry left alone");
                    return;
                }

                var wanted = $"\"{exe}\" --autostart";

                if (key.GetValue(RunName) is not string current ||
                    !string.Equals(current, wanted, StringComparison.OrdinalIgnoreCase))
                {
                    key.SetValue(RunName, wanted);
                    EnableInStartupList(RunName);
                    Trace.WriteLine($"[autostart] wrote {wanted}");
                }

                // The shell's own entry starts a petless shell and races the
                // launcher for the same single instance. One entry is enough.
                DropForeignEntries(key);
            }
            else
            {
                key.DeleteValue(RunName, throwOnMissingValue: false);
                ForgetInStartupList(RunName);
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[autostart] reconcile: {ex.Message}");
        }
    }

    private object? SetAutostart(JsonElement a)
    {
        // The page calls set_autostart({ on: bool }). Accept a bare bool too so
        // a tray path can pass the value directly.
        var on = a.ValueKind == JsonValueKind.True ||
                 (a.ValueKind == JsonValueKind.Object &&
                  a.TryGetProperty("on", out var v) &&
                  (v.ValueKind == JsonValueKind.True ||
                   (v.ValueKind == JsonValueKind.String &&
                    bool.TryParse(v.GetString(), out var b) && b)));

        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (key is null) return null;

        if (on)
        {
            var exe = AutostartTarget();
            if (exe.Length == 0) return null;

            key.SetValue(RunName, $"\"{exe}\" --autostart");
            DropLegacyEntries(key);
            DropForeignEntries(key);
            EnableInStartupList(RunName);
        }
        else
        {
            key.DeleteValue(RunName, throwOnMissingValue: false);
            DropLegacyEntries(key);
            ForgetInStartupList(RunName);
        }

        return null;
    }

    /// <summary>
    /// The same switch under the names this product used before, plus the
    /// startup list's own row for each, so Settings never keeps a dead entry.
    /// </summary>
    private static void DropLegacyEntries(Microsoft.Win32.RegistryKey run)
    {
        foreach (var name in LegacyRunNames)
        {
            run.DeleteValue(name, throwOnMissingValue: false);
            ForgetInStartupList(name);
        }
    }

    private object? AutostartEnabled()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey);
            if (key?.GetValue(RunName) is not string s || s.Length == 0) return false;

            // Task Manager and Windows Settings disable an entry by writing
            // 03 beside it instead of deleting the value.
            using var approved = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ApprovedKey);
            if (approved?.GetValue(RunName) is byte[] blob && blob.Length > 0 && blob[0] == 3)
                return false;

            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Remove every other login entry that starts a program from this folder:
    /// the shell itself (a petless shell, and the one the shell rewrites on
    /// every launch) and a duplicate Miso.exe entry under an older name.
    /// </summary>
    private static void DropForeignEntries(Microsoft.Win32.RegistryKey run)
    {
        try
        {
            var folder = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);

            foreach (var name in run.GetValueNames())
            {
                if (name == RunName) continue;
                if (run.GetValue(name) is not string value) continue;

                var path = ExecutableIn(value);
                if (path.Length == 0) continue;

                var exe = Path.GetFileName(path);
                if (!string.Equals(exe, "NotchPixel.exe", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(exe, "Miso.exe", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!string.Equals(
                        Path.GetDirectoryName(path)?.TrimEnd(Path.DirectorySeparatorChar),
                        folder,
                        StringComparison.OrdinalIgnoreCase))
                    continue;

                run.DeleteValue(name, throwOnMissingValue: false);
                ForgetInStartupList(name);
            }
        }
        catch
        {
            // A registry that refuses to list is not a reason to fail the toggle.
        }
    }

    /// <summary>The executable at the head of a Run value, quotes or not.</summary>
    private static string ExecutableIn(string value)
    {
        var text = value.Trim();
        if (text.Length == 0) return string.Empty;

        if (text[0] == '"')
        {
            int close = text.IndexOf('"', 1);
            return close > 1 ? text.Substring(1, close - 1) : string.Empty;
        }

        int space = text.IndexOf(' ');
        return space < 0 ? text : text.Substring(0, space);
    }

    /// <summary>
    /// Windows keeps a second switch beside the Run value, and that blob — not
    /// the value — is what Task Manager and Settings write when a startup app is
    /// turned off. 02 in the first byte is allowed, 03 is disabled.
    /// </summary>
    private static void EnableInStartupList(string name)
    {
        try
        {
            using var approved = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(
                ApprovedKey, writable: true);

            if (approved is null) return;

            if (approved.GetValue(name) is byte[] existing &&
                existing.Length > 0 &&
                existing[0] == 2)
                return;

            approved.SetValue(
                name,
                new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 },
                Microsoft.Win32.RegistryValueKind.Binary);
        }
        catch
        {
            // Not fatal: a name with no blob is enabled by default.
        }
    }

    private static void ForgetInStartupList(string name)
    {
        try
        {
            using var approved = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                ApprovedKey, writable: true);

            approved?.DeleteValue(name, throwOnMissingValue: false);
        }
        catch
        {
            // Same as above.
        }
    }

    private static string TraceLogPath()
    {
        var dir = PetHost.DataDir;

        return Path.Combine(dir, "pet.log");
    }

    private object? IslandCall(string? method, JsonElement a)
    {
        if (string.IsNullOrEmpty(method)) return null;

        // "status" is a read: the caller wants the island's last published
        // status object back, delivered on the island-status event. If the
        // island has not published yet, park the caller — the next publish is at
        // most a second away, and `await pi.listen()` must not hang.
        if (method == "status")
        {
            if (_status is { } cached)
            {
                Emit("island-status", cached);
            }
            else
            {
                lock (_statusWaiters)
                    if (!_statusWaiters.Contains(this))
                        _statusWaiters.Add(this);
            }

            return null;
        }

        // Everything else is a command aimed at the island — the album says
        // "albumOpened", the tray drives pomodoro and roam. Forward it as the
        // island-call event with the original args intact.
        JsonElement? args = null;

        if (a.ValueKind == JsonValueKind.Object &&
            a.TryGetProperty("args", out var ar) &&
            ar.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
        {
            args = ar.Clone();
        }

        Bus.Broadcast("island-call", new { method, args });

        return null;
    }

    // ------------------------------------------------------------- helpers

    private static string? Str(JsonElement a, string key) =>
        a.ValueKind == JsonValueKind.Object &&
        a.TryGetProperty(key, out var v) &&
        v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    private static string Truncate(string s) =>
        s.Length <= 220 ? s : s[..220] + "...";
}
