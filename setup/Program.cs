using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Miso.Setup;

/// <summary>
/// Two programs in one file: the install wizard and the uninstaller.
///
/// The mode is chosen by the command line, and by the name the executable was
/// copied under — the uninstaller is this same binary, copied into the
/// NotchPixel folder as "Uninstall Miso.exe" at install time. That
/// keeps one file to build and nothing extra to ship.
///
///   Miso Setup.exe                    install, wizard
///   Miso Setup.exe /dir:D:\Apps\NotchPixel
///   Miso Setup.exe /silent /dir:D:\Apps\NotchPixel
///   Uninstall Miso.exe /uninstall
///   Uninstall Miso.exe /uninstall /silent [/data]
/// </summary>
internal static class Program
{
    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);

    [STAThread]
    private static int Main(string[] args)
    {
        var opts = Cli.Parse(args);

        var exeName = Path.GetFileName(Environment.ProcessPath ?? "");
        var uninstallMode = opts.Uninstall ||
                            exeName.StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase);

        // Silent runs are started from a console or by an installer; give them
        // one so their log is visible instead of vanishing into a WinExe.
        if (opts.Silent) AttachConsole(-1);

        try
        {
            // A machine-wide install lives in Program Files, where this
            // standard-user process cannot write. Hand the whole job to the
            // same executable run once with administrator rights.
            if (uninstallMode && !opts.Elevated)
            {
                var target = UninstallForm.ResolveTarget(opts.Dir);

                if (!Installer.CanWrite(target))
                {
                    var relaunch = "/elevated /uninstall " +
                                   (opts.Data   ? "/data "   : "") +
                                   (opts.Silent ? "/silent " : "") +
                                   $"/dir:\"{target}\"" +
                                   (opts.LogFile is null ? "" : $" /log:\"{opts.LogFile}\"");

                    return Installer.RunElevated(relaunch, line => { if (opts.Silent) Console.WriteLine(line); });
                }
            }

            if (opts.Silent) return RunSilent(opts, uninstallMode);

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

            if (uninstallMode)
            {
                Application.Run(new UninstallForm(UninstallForm.ResolveTarget(opts.Dir)));
                return 0;
            }

            Application.Run(new SetupForm(opts.Dir));
            return 0;
        }
        catch (Exception ex)
        {
            if (opts.Silent)
            {
                Console.Error.WriteLine("failed: " + ex.GetType().Name + ": " + ex.Message);
                Console.Error.WriteLine(ex.StackTrace);

                if (!string.IsNullOrWhiteSpace(opts.LogFile))
                {
                    try
                    {
                        File.AppendAllText(
                            opts.LogFile,
                            $"failed: {ex.GetType().Name}: {ex.Message}{Environment.NewLine}{ex.StackTrace}{Environment.NewLine}");
                    }
                    catch (Exception) { }
                }
            }
            else MessageBox.Show(ex.Message, "Miso Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);

            return 1;
        }
        finally
        {
            Payload.Cleanup();
        }
    }

    /// <summary>
    /// Silent output goes to the console when there is one, and to a file when
    /// the caller asked for one with /log:. An elevated pass cannot write to the
    /// console of the process that started it, so a file is the only way to see
    /// what it did.
    /// </summary>
    private static Action<string> Logger(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return Console.WriteLine;

        return line =>
        {
            Console.WriteLine(line);

            try
            {
                File.AppendAllText(path, line + Environment.NewLine);
            }
            catch (Exception)
            {
                // A log that cannot be written is not a reason to fail the job.
            }
        };
    }

    private static int RunSilent(Cli opts, bool uninstallMode)
    {
        var log = Logger(opts.LogFile);

        if (uninstallMode)
        {
            Installer.Uninstall(UninstallForm.ResolveTarget(opts.Dir), opts.Data, log);
            return 0;
        }

        var folder = opts.Dir ?? Installer.DetectShell() ?? Installer.DefaultFolder;

        if (!Installer.CanWrite(folder))
        {
            // Program Files, by default. Do the whole install in one elevated
            // run rather than half-writing before the first refusal.
            if (opts.Elevated)
                throw new InstallException($"'{folder}' still cannot be written with administrator rights.");

            // The elevated pass writes only. NotchPixel is started afterwards
            // by this standard-user process, so the app does not inherit admin.
            var code = Installer.RunElevated(opts.SilentArguments(folder, includeLaunch: false), log);
            if (code != 0)
                throw new InstallException($"The elevated install exited with {code}.");

            if (opts.Launch) Installer.Launch(folder, log);

            return 0;
        }

        Installer.Install(
            folder,
            desktop:          opts.Desktop,
            startMenu:        opts.StartMenu,
            launch:           opts.Launch,
            closeShell:       opts.CloseShell,
            log);

        return 0;
    }

    private sealed class Cli
    {
        public bool   Uninstall  = false;
        public bool   Elevated   = false;
        public bool   Silent     = false;
        public bool   Data       = false;
        public bool   Desktop    = true;
        public bool   StartMenu  = true;
        public bool   Launch     = false;
        public bool   CloseShell = true;
        public string? Dir       = null;
        public string? LogFile   = null;

        public static Cli Parse(string[] args)
        {
            var c = new Cli();

            foreach (var raw in args)
            {
                var a = raw.Trim();

                if (Is(a, "/uninstall") || Is(a, "--uninstall")) { c.Uninstall = true; continue; }
                if (Is(a, "/silent") || Is(a, "--silent"))       { c.Silent = true; continue; }
                if (Is(a, "/data"))                              { c.Data = true; continue; }
                if (Is(a, "/desktop"))                           { c.Desktop = true; continue; }
                if (Is(a, "/nodesktop"))                         { c.Desktop = false; continue; }
                if (Is(a, "/startmenu"))                         { c.StartMenu = true; continue; }
                if (Is(a, "/launch"))                            { c.Launch = true; continue; }
                if (Is(a, "/nolaunch"))                          { c.Launch = false; continue; }
                if (Is(a, "/nostartmenu"))                       { c.StartMenu = false; continue; }
                if (Is(a, "/close"))                             { c.CloseShell = true; continue; }
                if (Is(a, "/noclose"))                           { c.CloseShell = false; continue; }
                if (Is(a, "/elevated"))                          { c.Elevated = true; continue; }

                if (a.StartsWith("/dir:", StringComparison.OrdinalIgnoreCase))
                {
                    c.Dir = a[5..].Trim('"');
                    continue;
                }

                if (a.StartsWith("--dir=", StringComparison.OrdinalIgnoreCase))
                {
                    c.Dir = a[6..].Trim('"');
                    continue;
                }

                if (a.StartsWith("/log:", StringComparison.OrdinalIgnoreCase))
                {
                    c.LogFile = a[5..].Trim('"');
                    continue;
                }

                if (a.StartsWith("--log=", StringComparison.OrdinalIgnoreCase))
                {
                    c.LogFile = a[6..].Trim('"');
                    continue;
                }
            }

            return c;

            static bool Is(string value, string want) =>
                string.Equals(value, want, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>This run's choices, for a repeat of the install that elevates.</summary>
        public string SilentArguments(string folder, bool includeLaunch = true) =>
            string.Join(" ", new[]
            {
                "/elevated",
                "/silent",
                $"/dir:\"{folder}\"",
                Desktop    ? "/desktop"   : "/nodesktop",
                StartMenu  ? "/startmenu" : "/nostartmenu",
                Launch && includeLaunch ? "/launch" : "/nolaunch",
                CloseShell ? "/close"     : "/noclose",
                LogFile is null ? "" : $"/log:\"{LogFile}\"",
            }.Where(a => a.Length > 0));
    }
}
