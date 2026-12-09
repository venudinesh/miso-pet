using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Threading;

// Global namespace is required: the CLR resolves the startup hook by looking for
// a type named StartupHook with a public static Initialize() in the global
// namespace of the hook assembly.
internal static class StartupHook
{
    private const string HostProcessName = "NotchPixel";

    private static int _started;

    public static void Initialize()
    {
        // A hook failure must never take the host down with it.
        try
        {
            Start();
        }
        catch (Exception ex)
        {
            Log($"initialize failed: {ex}");
        }
    }

    private static void Start()
    {
        // First, before anything else: make sure a crash inside the pet is
        // written down rather than showing up as a bare 0xE0434352 exit code.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log($"appdomain unhandled: {e.ExceptionObject}");

        // The host is a self-contained app: its assembly list comes from
        // NotchPixel.deps.json, which knows nothing about the pet. Anything not
        // in that list is invisible to the default load context unless it is
        // resolved by hand from the executable's own folder.
        System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += (_, name) =>
        {
            var candidate = Path.Combine(AppContext.BaseDirectory, name.Name + ".dll");
            return File.Exists(candidate)
                ? System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyPath(candidate)
                : null;
        };

        // DOTNET_STARTUP_HOOKS is inherited by every .NET process the shell
        // starts, so the first thing to do is prove this is the shell itself.
        var path = Environment.ProcessPath;
        if (path is null) return;

        if (!string.Equals(
                Path.GetFileNameWithoutExtension(path),
                HostProcessName,
                StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // The shell spawns helper copies of itself (--nightlight-helper, update
        // stubs). Only the argument-less launch is the real shell window.
        if (Environment.GetCommandLineArgs().Length > 1)
        {
            Log("helper instance; hosted pet skipped");
            return;
        }

        if (Interlocked.Exchange(ref _started, 1) != 0) return;

        // The standalone pet holds this mutex for its lifetime. Two cats on one
        // desktop is not a merge, it is a bug.
        if (StandaloneRunning())
        {
            Log("standalone pet already running; hosted instance skipped");
            return;
        }

        var wwwRoot = ResolveWwwRoot();
        if (wwwRoot is null)
        {
            Log("wwwroot not found; hosted instance skipped");
            return;
        }

        // The launcher strips `--autostart` before handing the command line on —
        // the shell reads arguments as helper modes — and leaves this in the
        // environment instead, so a login launch is still known to be one.
        if (Environment.GetEnvironmentVariable("MISO_AUTOSTART") == "1")
            Log("starting from the login entry");

        Log($"hosting pet in pid={Environment.ProcessId} root={wwwRoot}");

        var thread = new Thread(() => Run(wwwRoot))
        {
            IsBackground = true,
            Name = "Miso (hosted)",
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private static void Run(string wwwRoot)
    {
        try
        {
            var dispatcher = Dispatcher.CurrentDispatcher;

            dispatcher.UnhandledException += (_, e) =>
            {
                Log($"dispatcher unhandled: {e.Exception}");
                e.Handled = true;
            };

            Miso.PetHost.ConfigureHosted(
                wwwRoot,
                dispatcher,
                autostarted: Environment.GetEnvironmentVariable("MISO_AUTOSTART") == "1");

            Log("creating pet window");
            var window = new Miso.PetWindow();
            Log("showing pet window");
            window.Show();
            Log("pet window shown");

            Dispatcher.Run();
        }
        catch (Exception ex)
        {
            Log($"pet thread failed: {ex}");
        }
    }

    private static bool StandaloneRunning()
    {
        try
        {
            return Mutex.TryOpenExisting(@"Local\Miso", out var existing)
                ? CloseAndReport(existing)
                : false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool CloseAndReport(Mutex existing)
    {
        existing.Dispose();
        return true;
    }

    /// <summary>
    /// The hook ships beside NotchPixel.exe, so wwwroot normally sits in the
    /// shell's own folder. A user-local copy wins when present, which is what an
    /// install that cannot write into Program Files uses.
    /// </summary>
    private static string? ResolveWwwRoot()
    {
        var candidates = new[]
        {
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Miso", "wwwroot"),
            Path.Combine(AppContext.BaseDirectory, "wwwroot"),
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NotchPixel", "Pet", "wwwroot"),
        };

        foreach (var candidate in candidates)
        {
            if (File.Exists(Path.Combine(candidate, "index.html")))
                return candidate;
        }

        return null;
    }

    private static void Log(string message)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Miso");

            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "host.log"),
                $"[{DateTime.Now:O}] {message}{Environment.NewLine}");
        }
        catch (Exception)
        {
            // Diagnostics only.
        }
    }
}
