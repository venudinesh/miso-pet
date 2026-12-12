using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Miso;

/// <summary>
/// Process-level services the pet needs no matter who started it.
///
/// The pet has two hosts:
///
///   standalone  Miso.exe — its own process, its own WPF Application,
///               its own tray icon.
///   hosted      Miso.Hook.dll loaded into the NotchPixel shell through
///               DOTNET_STARTUP_HOOKS. There is no Application object of our own
///               (NotchPixel owns the one in the process), so the pet runs on a
///               dedicated STA thread with its own Dispatcher and must never call
///               Application.Current — that would reach the shell's app object and
///               its Shutdown() would take the whole shell down.
///
/// Everything that used to read App.* reads here instead, and every shutdown path
/// goes through Exit() so hosted mode tears the pet down without killing the host.
/// </summary>
public static class PetHost
{
    private static string? _wwwRoot;
    private static Dispatcher? _dispatcher;

    /// <summary>
    /// Everything this app writes for itself: the store, the logs, the WebView2
    /// profile. Kept out of the install folder, which is machine-wide and read
    /// only for a standard user.
    /// </summary>
    public static string DataDir =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Miso");

    static PetHost() => MigrateLegacyData();

    /// <summary>
    /// 0.2.0 renamed the product and moved its data with it. A 0.1.x install
    /// keeps its cat: the store is copied across once, if the new folder has
    /// none of its own. The old folder is left where it is.
    /// </summary>
    private static void MigrateLegacyData()
    {
        try
        {
            var target = DataDir;
            if (File.Exists(Path.Combine(target, "store.json"))) return;

            var legacy = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NotchPixel", "Pet");

            var store = Path.Combine(legacy, "store.json");
            if (!File.Exists(store)) return;

            Directory.CreateDirectory(target);
            File.Copy(store, Path.Combine(target, "store.json"));
        }
        catch (Exception)
        {
            // A missing save is not a reason to refuse to start.
        }
    }

    /// <summary>True when running inside the NotchPixel shell.</summary>
    public static bool Hosted { get; private set; }

    /// <summary>Directory holding index.html, assets/, sounds/, sprites/.</summary>
    public static string WwwRoot =>
        _wwwRoot ??= Path.Combine(AppContext.BaseDirectory, "wwwroot");

    /// <summary>Version string the page sees, from the pet assembly manifest.</summary>
    public static string Version { get; private set; } = ReadVersion();

    /// <summary>True when launched by the Run key rather than by the user.</summary>
    public static bool Autostarted { get; private set; }

    /// <summary>
    /// Hosted, the notch is the shell's, so this icon is the pet's only way in:
    /// it opens the room, lets the cat out on the desktop, and exits. It is
    /// named "Miso" so it never reads as a second NotchPixel.
    /// </summary>
    public static bool ShowTray => true;

    /// <summary>
    /// The dispatcher the pet's window lives on. Standalone that is the WPF
    /// application's; hosted it is the private thread the hook starts.
    /// </summary>
    public static Dispatcher Dispatcher =>
        _dispatcher
        ?? Application.Current?.Dispatcher
        ?? Dispatcher.CurrentDispatcher;

    /// <summary>The pet window this process is showing, if any.</summary>
    public static PetWindow? Window { get; private set; }

    private static string ReadVersion()
    {
        try
        {
            return typeof(PetHost).Assembly.GetName().Version is { } v
                ? $"{v.Major}.{v.Minor}.{v.Build}"
                : "0.0.0";
        }
        catch (Exception)
        {
            return "0.0.0";
        }
    }

    /// <summary>Called by the startup hook before any pet window is built.</summary>
    public static void ConfigureHosted(string wwwRoot, Dispatcher dispatcher, bool autostarted = false)
    {
        Hosted = true;
        Autostarted = autostarted;
        _wwwRoot = wwwRoot;
        _dispatcher = dispatcher;
        StartLogging();
    }

    /// <summary>Called by the standalone host once it knows how it was started.</summary>
    public static void ConfigureStandalone(bool autostarted)
    {
        Hosted = false;
        Autostarted = autostarted;
        _dispatcher = null;
        StartLogging();
    }

    private static bool _logging;

    /// <summary>
    /// Everything written through Debug/Trace lands in a file beside the store,
    /// so a headless run still leaves evidence. In hosted mode the shell's own
    /// trace listeners are none of our business; this adds ours alongside.
    /// </summary>
    public static void StartLogging()
    {
        if (_logging) return;
        _logging = true;

        try
        {
            var logDir = DataDir;
            Directory.CreateDirectory(logDir);

            var logPath = Path.Combine(logDir, "pet.log");

            // The trace logs every page command, publish_status included, so
            // an append-only file grows without bound. Rotate mid-session
            // as well as at startup: a 10 MB cap with two generations kept
            // (pet.log, pet.log.old), whatever the run length.
            try
            {
                RotateLog(logPath);
            }
            catch (Exception)
            {
                // Rotation is housekeeping; a locked log still boots.
            }

            var listener = new TextWriterTraceListener(logPath);
            Trace.Listeners.Add(listener);
            Trace.AutoFlush = true;
            _logListener = listener;
            _logPath = logPath;
            _logTimer = new System.Threading.Timer(_ => RotateLog(logPath), null,
                TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(5));
            Trace.WriteLine($"--- start {DateTime.Now:O} hosted={Hosted} autostart={Autostarted} ---");
        }
        catch (Exception)
        {
            // Logging is diagnostic only; never block startup on it.
        }
    }

    private static System.Diagnostics.TextWriterTraceListener? _logListener;
    private static string? _logPath;
    private static System.Threading.Timer? _logTimer;
    private static readonly object _rotateGate = new();

    /// <summary>
    /// Keep at most two generations: pet.log rotates to pet.log.old past
    /// 10 MB. Runs from the startup path and from a 5-minute timer, so a
    /// long session cannot grow the file without bound. The listener is
    /// flushed and detached around the move, then re-attached on the
    /// fresh file, so no write lands in the old generation.
    /// </summary>
    private static void RotateLog(string logPath)
    {
        lock (_rotateGate)
        {
            try
            {
                var info = new FileInfo(logPath);
                if (!info.Exists || info.Length <= 10 * 1024 * 1024) return;

                var old = logPath + ".old";

                if (_logListener is not null)
                {
                    Trace.Listeners.Remove(_logListener);
                    _logListener.Flush();
                    _logListener.Dispose();
                    _logListener = null;
                }

                if (File.Exists(old)) File.Delete(old);
                File.Move(logPath, old);

                _logListener = new System.Diagnostics.TextWriterTraceListener(logPath);
                Trace.Listeners.Add(_logListener);
                Trace.AutoFlush = true;
                Trace.WriteLine($"--- rotated {DateTime.Now:O} ---");
            }
            catch (Exception)
            {
                // A locked log keeps writing to the current generation.
            }
        }
    }

    internal static void Attach(PetWindow window) => Window = window;

    /// <summary>
    /// Ends the pet. Standalone that closes the process; hosted it closes the pet
    /// window and stops the private dispatcher, leaving NotchPixel running.
    /// </summary>
    public static void Exit()
    {
        var dispatcher = _dispatcher;

        if (dispatcher is null || dispatcher.CheckAccess())
        {
            TearDown();
            return;
        }

        dispatcher.BeginInvoke(TearDown);
    }

    private static void TearDown()
    {
        Trace.WriteLine($"[host] exit hosted={Hosted}");

        try
        {
            Tray.Shutdown();
            Windows.Shutdown();
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[host] teardown: {ex.Message}");
        }

        try
        {
            Window?.Close();
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[host] close: {ex.Message}");
        }

        Window = null;

        if (Hosted)
        {
            _dispatcher?.BeginInvokeShutdown(DispatcherPriority.Normal);
            return;
        }

        Application.Current?.Shutdown();
    }
}
