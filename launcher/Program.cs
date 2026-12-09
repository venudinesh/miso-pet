using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Miso.Launcher;

/// <summary>
/// Starts the NotchPixel shell with the pet hook loaded.
///
/// The hook is delivered through DOTNET_STARTUP_HOOKS, which the CLR reads from
/// the environment of the process being started. Setting it on the machine would
/// reach every .NET program on the system, so it is set on this one child only.
/// </summary>
internal static class Program
{
    private const string ShellExe = "NotchPixel.exe";
    private const string HookDll = "Miso.Hook.dll";

    [STAThread]
    private static int Main(string[] args)
    {
        var dir = AppContext.BaseDirectory;
        var shell = Path.Combine(dir, ShellExe);
        var hook = Path.Combine(dir, HookDll);

        if (!File.Exists(shell))
        {
            Fail($"NotchPixel.exe not found beside the launcher.\n\n{dir}");
            return 2;
        }

        if (!File.Exists(hook))
        {
            Fail($"Miso.Hook.dll not found beside the launcher.\n\n{dir}");
            return 3;
        }

        var start = new ProcessStartInfo(shell)
        {
            UseShellExecute = false,
            WorkingDirectory = dir,
        };

        // The login entry starts the launcher, not the shell: only this process
        // puts the hook in the child's environment. `--autostart` is the pet's
        // flag, so it is taken off the command line before the shell sees it —
        // the shell reads arguments as helper modes — and handed over in the
        // environment instead.
        var autostart = Array.Exists(
            args, a => a.Equals("--autostart", StringComparison.OrdinalIgnoreCase));

        foreach (var arg in args)
        {
            if (arg.Equals("--autostart", StringComparison.OrdinalIgnoreCase)) continue;
            start.ArgumentList.Add(arg);
        }

        start.Environment["DOTNET_STARTUP_HOOKS"] = hook;

        if (autostart) start.Environment["MISO_AUTOSTART"] = "1";

        try
        {
            // Start it and let go. The hook is read at process creation, so
            // nothing here is needed once NotchPixel is running; waiting would
            // leave this launcher sitting in Task Manager as a second app.
            using var child = Process.Start(start);
            return child is null ? 4 : 0;
        }
        catch (Exception ex)
        {
            Fail($"Could not start Miso.\n\n{ex.Message}");
            return 5;
        }
    }

    private static void Fail(string message)
    {
        // The launcher is WinExe: a dialog alone leaves nothing behind to read.
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Miso");

            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "launcher.log"),
                $"[{DateTime.Now:O}] {message}{Environment.NewLine}");
        }
        catch (Exception)
        {
            // Diagnostics only.
        }

        MessageBoxW(IntPtr.Zero, message, "Miso", 0x10);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "MessageBoxW")]
    private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);
}
