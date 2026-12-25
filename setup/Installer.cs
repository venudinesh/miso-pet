using Miso.Patch;

namespace Miso.Setup;

/// <summary>
/// The install itself, with no UI of its own. The wizard and the silent path
/// both drive this, so a scripted install and a clicked install do the same
/// things in the same order.
/// </summary>
internal sealed class Installer(Options options, Action<string> log, Action<double> progress)
{
    public string? SourceDir { get; private set; }
    public PayloadInfo? Source { get; private set; }
    public string InstallDir { get; private set; } = Install.DefaultDir;
    public bool UsingBundledPayload { get; private set; }

    /// <summary>Locates the app files and inspects them. Writes nothing.</summary>
    public bool Prepare(out string message)
    {
        progress(0.02);

        var (dir, origin) = Payload.Locate(options.Source, options.SourceOrigin);

        if (dir is null && origin == "bundled inside this installer")
        {
            UsingBundledPayload = true;
            log($"payload: {origin}");
            log("unpacking");
            progress(0.08);

            try
            {
                Payload.ExtractBundled(Install.ExtractedPayloadDir, log);
            }
            catch (Exception ex)
            {
                message = "could not unpack the bundled payload: " + ex.Message;
                return false;
            }

            dir = Install.ExtractedPayloadDir;
            origin = "unpacked from this installer";
        }

        if (dir is null)
        {
            message = options.Source is null
                ? "No Miso files found. Put a 'payload' folder beside the installer, or pick the folder yourself."
                : $"'{options.Source}' is not a Miso folder.";
            return false;
        }

        var info = Patcher.Inspect(dir);
        if (!info.Usable)
        {
            message = $"{dir} - {info.Problem}";
            return false;
        }

        SourceDir = dir;
        Source = info;
        InstallDir = string.IsNullOrWhiteSpace(options.Destination)
            ? Install.DefaultDir
            : Path.GetFullPath(options.Destination!);

        log($"source: {dir}");
        log($"        {origin}");
        log($"        {info.FileCount} files, {Patcher.FormatSize(info.Bytes)}, version {info.Version}");
        log($"target: {InstallDir}");

        progress(0.15);
        message = "ready";
        return true;
    }

    /// <summary>Prepare + copy + patch + shortcuts + registry.</summary>
    public InstallResult Run()
    {
        if (!Prepare(out string message)) return new InstallResult(false, message);

        string dir = InstallDir;
        string exe = Path.Combine(dir, Install.ExeName);

        try
        {
            if (Directory.Exists(dir))
            {
                log("replacing the existing install");
                StopRunning(dir);
                ClearWithRetry(dir);
            }

            log("copying and patching");
            progress(0.2);

            var report = Patcher.Apply(SourceDir!, dir, log);
            if (!report.Succeeded)
                return new InstallResult(false, report.Error ?? "patch run failed");

            progress(0.8);
            log($"patched {report.Applied}/{Patcher.ExpectedPatchCount} methods");

            Install.EnsurePetIdleFace(log);

            // Shortcuts.
            if (options.Desktop)
            {
                Install.CreateShortcut(Install.DesktopShortcut, exe, dir, "Miso");
                log("desktop shortcut");
            }
            if (options.StartMenu)
            {
                Install.CreateShortcut(Install.StartMenuShortcut, exe, dir, "Miso");
                log("start menu shortcut");
            }
            if (options.Startup)
            {
                Install.CreateShortcut(Install.StartupShortcut, exe, dir, "Miso");
                log("startup shortcut");
            }

            progress(0.92);

            string version = Source?.Version ?? "unknown";
            Install.WriteUninstaller(dir, version, options.Desktop, options.StartMenu, options.Startup);
            Install.RegisterUninstall(dir, version, Source?.Bytes ?? 0);
            log("uninstaller registered");

            progress(1.0);
            log("done");

            return new InstallResult(true, $"Miso {version} installed to {dir}", dir, version);
        }
        catch (Exception ex)
        {
            return new InstallResult(false, ex.GetType().Name + ": " + ex.Message);
        }
    }

    /// <summary>Starts the freshly installed app. Returns the process, or null.</summary>
    public static System.Diagnostics.Process? Launch(string dir)
    {
        try
        {
            return System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = Path.Combine(dir, Install.ExeName),
                WorkingDirectory = dir,
                UseShellExecute = true,
            });
        }
        catch { return null; }
    }

    /// <summary>
    /// Closes a Miso that is running out of the folder being replaced.
    /// The app maps its runtime DLLs, so nothing can be deleted underneath it.
    /// A copy running from somewhere else is left alone.
    /// </summary>
    private void StopRunning(string dir)
    {
        string wanted = Path.GetFullPath(Path.Combine(dir, Install.ExeName));

        foreach (var process in System.Diagnostics.Process.GetProcessesByName("Miso"))
        {
            using (process)
            {
                string? path;
                try { path = process.MainModule?.FileName; }
                catch { continue; }   // another user's process; not ours to close

                if (path is null || !string.Equals(Path.GetFullPath(path), wanted, StringComparison.OrdinalIgnoreCase))
                    continue;

                log("closing the running Miso");
                try
                {
                    process.CloseMainWindow();
                    if (!process.WaitForExit(3000)) process.Kill();
                    process.WaitForExit(5000);
                }
                catch (Exception ex)
                {
                    log("  could not close it: " + ex.Message);
                }
            }
        }
    }

    /// <summary>Deletes the tree, waiting out the couple of seconds Windows holds the DLLs.</summary>
    private void ClearWithRetry(string dir)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                Patcher.Clear(dir);
                return;
            }
            catch (Exception ex) when ((ex is UnauthorizedAccessException || ex is IOException) && attempt < 9)
            {
                if (attempt == 0) log("  the folder is still locked, waiting");
                Thread.Sleep(500);
            }
        }
    }
}
