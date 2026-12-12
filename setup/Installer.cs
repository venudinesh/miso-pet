using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Miso.Setup;

internal sealed class InstallException : Exception
{
    public InstallException(string message) : base(message) { }
}

/// <summary>
/// Everything the wizard does to the machine, with no UI in it.
///
/// Install and uninstall mirror install.ps1 / uninstall.ps1 step for step, so a
/// script install and a wizard install leave the folder in the same state.
/// </summary>
internal static class Installer
{
    public const string ProductName   = "Miso";
    public const string Publisher     = "Mello.x";
    public const string Version       = "1.0.4";
    public const string UninstallerName = "Uninstall Miso.exe";

    /// <summary>
    /// What the same product was called before 0.2.0. Every build up to 0.1.20
    /// wrote its own files, keys and shortcuts under that name, and an upgrade
    /// has to clear them or the folder carries two of everything.
    /// </summary>
    private const string LegacyName = "NotchPixel Pet";

    /// <summary>Where the uninstaller lives, inside the NotchPixel folder.</summary>
    public const string PetFolder = "Pet";

    /// <summary>
    /// Written only when this setup is the thing that put NotchPixel in the
    /// folder. Its presence is what lets uninstall take the whole folder back
    /// out; a shell the user installed themselves is left alone.
    /// </summary>
    public const string BundleMarker = "Miso.bundle";

    private const string UninstallKey =
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Miso";

    private const string LegacyUninstallKey =
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\NotchPixelPet";

    private static readonly string[] HostedFiles =
    {
        "Miso.exe",
        "Miso.Hook.dll",
        "Miso.Core.dll",
        "Miso.ShellPatch.exe",
    };

    // The shell's patched deps.json (Miso.Core + Miso.Hook in its graph).
    // Without it a bare NotchPixel.exe launch has no hook resolver and every
    // frame pass throws FileNotFound for Miso.Core. Shipped in the payload
    // as NotchPixel.deps.json; installed beside the shell's own file with
    // the original kept as .bak.
    private const string DepsFile = "NotchPixel.deps.json";
    private const string DepsBackup = "NotchPixel.deps.json.bak";

    // Older builds shipped the launcher as a framework-dependent trio. Leaving
    // them behind lets the apphost pick the stale managed copy instead of the
    // bundled one.
    private static readonly string[] StaleFiles =
    {
        "Miso.dll",
        "Miso.runtimeconfig.json",
        "Miso.deps.json",

        // The names before 0.2.0. Nothing refers to them any more, so they are
        // removed on the way in rather than left in the folder for ever.
        "NotchPixel Pet.exe",
        "NotchPixel.Pet.Hook.dll",
        "NotchPixel.Pet.Core.dll",
        "NotchPixel.Pet.ShellPatch.exe",
        "NotchPixel.pet.bundle",
    };

    // ------------------------------------------------------------- discovery

    /// <summary>
    /// The NotchPixel folder, if one can be found without asking. Store copies
    /// live in a protected folder and are not returned here; the wizard lets
    /// the user point at their own folder in that case.
    /// </summary>
    public static string? DetectShell()
    {
        foreach (var dir in CandidateFolders())
            if (dir is not null && File.Exists(Path.Combine(dir, "NotchPixel.exe")))
                return dir;

        return null;
    }

    /// <summary>
    /// The folder to put in the path box before the user touches anything: the
    /// install that is actually here, else the place a machine-wide install
    /// goes, so the box is never empty and never points at a data folder.
    /// </summary>
    public static string DefaultFolder
    {
        get
        {
            var found = DetectShell();
            if (found is not null) return found;

            return Path.Combine(ProgramFilesX86(), "NotchPixel");
        }
    }

    /// <summary>
    /// C:\Program Files (x86), from the shell so a redirected folder is honoured,
    /// with the literal path as a fallback.
    /// </summary>
    private static string ProgramFilesX86()
    {
        var path = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        return string.IsNullOrWhiteSpace(path) ? @"C:\Program Files (x86)" : path;
    }

    private static List<string> CandidateFolders()
    {
        var seen = new List<string>();

        void Add(string? dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            if (seen.Contains(dir, StringComparer.OrdinalIgnoreCase)) return;
            seen.Add(dir);
        }

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        // Install locations only. There is one NotchPixel, and the wizard
        // should point at it rather than at a leftover data folder.
        Add(Path.Combine(local, "Programs", "NotchPixel"));
        Add(@"C:\Program Files\NotchPixel");
        Add(@"C:\Program Files (x86)\NotchPixel");
        Add(Path.Combine(local, "NotchPixel"));

        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var uninstall = root.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Uninstall");
                if (uninstall is null) continue;

                foreach (var sub in uninstall.GetSubKeyNames())
                {
                    using var key = uninstall.OpenSubKey(sub);
                    if (key?.GetValue("InstallLocation") is not string loc) continue;

                    var name = key.GetValue("DisplayName") as string ?? "";
                    if (!name.Contains("NotchPixel", StringComparison.OrdinalIgnoreCase)) continue;

                    Add(loc);
                }
            }
            catch
            {
                // A key this process may not read is not a detection failure.
            }
        }

        foreach (var p in Process.GetProcessesByName("NotchPixel"))
        {
            try { Add(Path.GetDirectoryName(p.MainModule?.FileName)); }
            catch { }
            finally { p.Dispose(); }
        }

        return seen;
    }

    // ---------------------------------------------------------------- folder

    public static bool CanWrite(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, ".notchpixel-write-" + Guid.NewGuid().ToString("N")[..8]);
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Runs this same executable again with administrator rights and waits for
    /// it. Used when the chosen folder is one a standard user cannot write —
    /// Program Files, which is the default.
    /// </summary>
    public static int RunElevated(string arguments, Action<string> log)
    {
        var exe = Environment.ProcessPath
                  ?? throw new InstallException("The setup could not locate itself to elevate.");

        log("  asking for administrator rights");

        var psi = new ProcessStartInfo(exe, arguments)
        {
            UseShellExecute = true,
            Verb            = "runas",
        };

        try
        {
            using var process = Process.Start(psi)
                                ?? throw new InstallException("Administrator rights were refused.");

            process.WaitForExit();
            return process.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new InstallException(
                "Administrator rights were refused, so nothing was written. " +
                "Run the setup as administrator, or choose a folder you can write.");
        }
    }

    /// <summary>
    /// The pet lives inside NotchPixel. There is one install and one folder;
    /// if that folder cannot be written, the setup stops rather than growing a
    /// second copy of the shell somewhere else.
    /// </summary>
    public static void EnsureWritable(string folder)    {
        if (CanWrite(folder)) return;

        throw new InstallException(
            $"'{folder}' is read-only. Run the setup as administrator, or install " +
            "Miso somewhere you can write first.");
    }

    // --------------------------------------------------------------- install

    public static void Install(
        string folder,
        bool desktop,
        bool startMenu,
        bool launch,
        bool closeShell,
        Action<string> log,
        Action<string>? stage = null)
    {
        if (!Directory.Exists(folder))
        {
            if (!Payload.HasShell)
                throw new InstallException($"Folder not found: {folder}");

            Directory.CreateDirectory(folder);
        }

        if (!File.Exists(Path.Combine(folder, "NotchPixel.exe")))
        {
            // Nothing here to add the pet to. If this setup carries NotchPixel,
            // this is where it goes — but only into a folder of its own, never
            // on top of somebody else's files.
            if (!Payload.HasShell || Directory.EnumerateFileSystemEntries(folder).Any())
                throw new InstallException(
                    Payload.HasShell
                        ? $"'{folder}' is not empty and has no NotchPixel.exe. Pick an empty folder."
                        : $"NotchPixel.exe is not in '{folder}'. Pick the folder that holds it.");

            stage?.Invoke("Installing Miso");

            EnsureWritable(folder);
            Payload.ExtractShell(folder, log);

            // NotchPixel came from this setup, so uninstall takes it away again.
            // A folder that already held the shell gets no marker and keeps it.
            try { File.WriteAllText(Path.Combine(folder, BundleMarker), "Miso\n"); }
            catch (Exception ex) { log($"  could not mark the folder: {ex.Message}"); }
        }

        // A folder installed by an earlier build of this setup already belongs
        // to it, even though it carries no marker: the Apps & features entry is
        // the proof, and it lets uninstall take the whole folder back.
        if (!File.Exists(Path.Combine(folder, BundleMarker)) && HasUninstallEntry(folder))
        {
            try { File.WriteAllText(Path.Combine(folder, BundleMarker), "Miso\n"); }
            catch (Exception ex) { log($"  could not mark the folder: {ex.Message}"); }
        }

        stage?.Invoke("Closing Miso");

        EnsureWritable(folder);

        var target = folder;
        log($"installing into {target}");

        StopShell(closeShell, log);
        RemoveStaleFiles(target, log);
        RemoveLegacyEntries(target, log);

        stage?.Invoke("Copying the pet");

        var payload = Payload.Extract();

        foreach (var file in HostedFiles)
        {
            var from = Path.Combine(payload, file);
            var to   = Path.Combine(target, file);
            if (!File.Exists(from))
                throw new InstallException($"The setup payload has no '{file}'. Download the setup again.");

            if (!string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
                File.Copy(from, to, overwrite: true);

            log($"  {file}");
        }

        var wwwFrom = Path.Combine(payload, "wwwroot");
        var wwwTo   = Path.Combine(target, "wwwroot");
        if (!Directory.Exists(wwwFrom))
            throw new InstallException("The setup payload has no wwwroot. Download the setup again.");

        if (Directory.Exists(wwwTo)) Directory.Delete(wwwTo, recursive: true);
        CopyTree(wwwFrom, wwwTo, _ => { });
        log($"  wwwroot\\ ({CountFiles(wwwTo)} files)");

        // The shell's deps graph, with the pet in it. See DepsFile above.
        var depsFrom = Path.Combine(payload, DepsFile);
        if (File.Exists(depsFrom))
        {
            var depsTo = Path.Combine(target, DepsFile);
            try
            {
                if (File.Exists(depsTo) && !File.Exists(Path.Combine(target, DepsBackup)))
                    File.Copy(depsTo, Path.Combine(target, DepsBackup));
                File.Copy(depsFrom, depsTo, overwrite: true);
                log($"  {DepsFile} (Miso.Core + Miso.Hook added)");
            }
            catch (Exception ex)
            {
                log($"  could not install {DepsFile}: {ex.Message}");
            }
        }
        else
        {
            log("  deps: payload has no patched deps.json; bare shell launches will fail to load Miso.Core");
        }

        // The shell must not be running: its assemblies are loaded and the
        // patcher rewrites NotchPixel.dll on disk. StopShell above handled it.
        stage?.Invoke("Patching the shell");

        var patchExe = Path.Combine(target, "Miso.ShellPatch.exe");
        var (code, output) = RunTool(patchExe, "install", target);
        if (code != 0)
            throw new InstallException($"The shell patch failed ({code}).{Environment.NewLine}{output}");
        log("  shell patched (the row icon, the pill face and the About page)");

        stage?.Invoke("Setting the notch");

        WriteShellSettings("pet", log);
        RepairAutostart(target, log);
        if (desktop)   CreateShortcut(DesktopLink(), target, "Desktop shortcut", log);
        if (startMenu) CreateShortcut(StartMenuLink(), target, "Start menu shortcut", log);

        var uninstaller = WriteUninstaller(target);
        WriteUninstallEntry(target, uninstaller, log);

        log("done");

        if (launch)
        {
            stage?.Invoke("Starting the pet");
            Launch(target, log);
        }
    }

    public static void Launch(string target, Action<string> log)
    {
        var exe = Path.Combine(target, "Miso.exe");
        if (!File.Exists(exe))
        {
            log("  launcher missing, not starting");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = target, UseShellExecute = true });
            log("  started Miso");
        }
        catch (Exception ex)
        {
            log($"  could not start: {ex.Message}");
        }
    }

    private static void StopShell(bool closeShell, Action<string> log)
    {
        var running = new List<Process>();
        foreach (var name in new[] { "NotchPixel", "Miso" })
            running.AddRange(Process.GetProcessesByName(name));

        if (running.Count == 0) return;

        if (!closeShell)
            throw new InstallException(
                "Miso is running. Close it, then run the setup again.");

        log("  closing Miso");
        foreach (var p in running)
        {
            try
            {
                p.Kill(entireProcessTree: false);
                p.WaitForExit(4000);
            }
            catch { }
            finally { p.Dispose(); }
        }

        Thread.Sleep(1200);

        // The shell parks Explorer's taskbar while it runs, so a plain kill
        // leaves the desktop without one until Explorer is restarted.
        Taskbar.Restore();
    }

    private static void RemoveStaleFiles(string target, Action<string> log)
    {
        foreach (var stale in StaleFiles)
        {
            var path = Path.Combine(target, stale);
            if (!File.Exists(path)) continue;
            try { File.Delete(path); log($"  removed stale {stale}"); }
            catch { }
        }
    }

    /// <summary>
    /// 0.2.0 renamed the product. An install over 0.1.x finds the previous
    /// build's login entry, Apps &amp; features row, shortcuts and uninstaller
    /// still pointing at this folder; each goes, but only when it points here,
    /// so a second install somewhere else is never touched.
    /// </summary>
    private static void RemoveLegacyEntries(string target, Action<string> log)
    {
        var wish = Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar);

        const string run      = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run";
        const string approved = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

        foreach (var (name, value) in RunValues(run))
        {
            if (!string.Equals(name, LegacyName, StringComparison.OrdinalIgnoreCase)) continue;

            var exe = ExecutableIn(value);
            if (exe.Length == 0 || !SameFolder(exe, wish)) continue;

            RunProcess("reg.exe", $"delete \"{run}\" /v \"{name}\" /f");

            // Explorer's own switch beside the value, or Settings keeps a row
            // for an app that no longer starts.
            RunProcess("reg.exe", $"delete \"{approved}\" /v \"{name}\" /f");
            log("  removed the old login entry");
        }

        if (UninstallEntryAt(LegacyUninstallKey, wish))
        {
            RunProcess("reg.exe", $"delete \"HKCU\\{LegacyUninstallKey}\" /f");
            log("  removed the old Apps & features entry");
        }

        foreach (var link in new[]
                 {
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                                  LegacyName + ".lnk"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                                  LegacyName + ".lnk"),
                 })
        {
            if (!File.Exists(link) || !LinkPointsInto(link, wish)) continue;
            try { File.Delete(link); log("  removed an old shortcut"); }
            catch { }
        }

        var oldUninstaller = Path.Combine(target, PetFolder, "Uninstall " + LegacyName + ".exe");
        if (!File.Exists(oldUninstaller)) return;

        try { File.Delete(oldUninstaller); log("  removed the old uninstaller"); }
        catch { }
    }

    /// <summary>
    /// The uninstaller is this same executable, copied into a folder of its own
    /// inside the NotchPixel folder.
    ///
    /// It gets its own folder because a single-file .NET executable probes its
    /// own directory before its bundle: parked next to NotchPixel.exe it would
    /// load the shell's copy of a framework assembly and fail on the version.
    /// A folder of one file has nothing to fight with.
    /// </summary>
    private static string WriteUninstaller(string target)
    {
        var self = Environment.ProcessPath
            ?? throw new InstallException("Could not locate the setup executable.");

        var dir  = Path.Combine(target, PetFolder);
        var dest = Path.Combine(dir, UninstallerName);

        if (string.Equals(self, dest, StringComparison.OrdinalIgnoreCase)) return dest;

        Directory.CreateDirectory(dir);
        File.Copy(self, dest, overwrite: true);

        // A single-file publish is the shipped shape and needs nothing else. A
        // development build keeps its app assembly beside the apphost, so the
        // copy carries it too, plus a framework-dependent runtime config: the
        // one a dev build writes says "self-contained", and a bare folder like
        // this one has no runtime files to satisfy that.
        var stem = Path.Combine(
            Path.GetDirectoryName(self) ?? "",
            Path.GetFileNameWithoutExtension(self));

        var appDll = stem + ".dll";
        if (File.Exists(appDll))
        {
            File.Copy(appDll, Path.Combine(dir, Path.GetFileName(appDll)), overwrite: true);

            // The deps file from a dev build lists the runtime pack, which this
            // bare folder does not have; the framework supplies it instead.
            var config = FrameworkConfig();
            File.WriteAllText(Path.Combine(dir, Path.GetFileName(stem) + ".runtimeconfig.json"), config);

            // The host looks for the config under the executable's own name.
            File.WriteAllText(Path.Combine(dir, Path.GetFileNameWithoutExtension(dest) + ".runtimeconfig.json"), config);
        }

        return dest;
    }

    private static string FrameworkConfig() =>
        """
        {
          "runtimeOptions": {
            "tfm": "net10.0",
            "framework": { "name": "Microsoft.WindowsDesktop.App", "version": "10.0.0" },
            "configProperties": {
              "System.Runtime.Serialization.EnableUnsafeBinaryFormatterSerialization": false
            }
          }
        }
        """;

    private static void WriteUninstallEntry(string target, string uninstaller, Action<string> log)
    {
        try
        {
            var key = $"HKCU\\{UninstallKey}";

            var sizeKb = 0L;
            var www = Path.Combine(target, "wwwroot");
            foreach (var dir in new[] { target, www })
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { sizeKb += new FileInfo(f).Length / 1024; } catch { }
                }
            }

            RegAdd(key, "DisplayName",          ProductName);
            RegAdd(key, "DisplayVersion",       Version);
            RegAdd(key, "Publisher",            Publisher);
            // The launcher carries the cat, so the row in Apps & features does too.
            RegAdd(key, "DisplayIcon",          Path.Combine(target, "Miso.exe"));
            RegAdd(key, "InstallLocation",      target);
            RegAdd(key, "UninstallString",      $"\"{uninstaller}\" /uninstall");
            RegAdd(key, "QuietUninstallString", $"\"{uninstaller}\" /uninstall /silent");
            RegAdd(key, "NoModify",             "1", "REG_DWORD");
            RegAdd(key, "NoRepair",             "1", "REG_DWORD");
            if (sizeKb > 0) RegAdd(key, "EstimatedSize", (sizeKb + 1).ToString(), "REG_DWORD");

            log("  added to Apps & features");
        }
        catch (Exception ex)
        {
            log($"  could not add the uninstall entry: {ex.Message}");
        }
    }

    /// <summary>One registry value, written by reg.exe.</summary>
    private static void RegAdd(string key, string name, string data, string type = "REG_SZ")
    {
        var psi = new ProcessStartInfo("reg.exe")
        {
            UseShellExecute        = false,
            CreateNoWindow         = true,
            RedirectStandardOutput = true,
            RedirectStandardError  = true,
        };

        psi.ArgumentList.Add("add");
        psi.ArgumentList.Add(key);
        psi.ArgumentList.Add("/v");
        psi.ArgumentList.Add(name);
        psi.ArgumentList.Add("/t");
        psi.ArgumentList.Add(type);
        psi.ArgumentList.Add("/d");
        psi.ArgumentList.Add(data);
        psi.ArgumentList.Add("/f");

        using var p = Process.Start(psi)
            ?? throw new InstallException("reg.exe could not be started.");

        p.StandardOutput.ReadToEnd();
        p.StandardError.ReadToEnd();
        p.WaitForExit(30_000);

        if (!p.HasExited || p.ExitCode != 0)
            throw new InstallException($"reg add {name} failed ({p.ExitCode}).");
    }

    private static void RemoveUninstallEntry(string target, Action<string> log)
    {
        // reg.exe rather than the Registry API: the uninstaller runs from its
        // own folder, and a single-file app that touches this API from there
        // fails to load Microsoft.Win32.Registry at all. reg.exe has no such
        // dependency and returns an exit code worth reading.
        //
        // One entry, one machine: a copy of the setup pointed at a different
        // folder must not take an install it does not own out of the list.
        var wish = Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar);

        foreach (var (key, label) in new[]
                 {
                     (UninstallKey, "Apps & features"),
                     (LegacyUninstallKey, "the old Apps & features"),
                 })
        {
            var location = UninstallLocation(key);

            if (location is null)
            {
                if (key == UninstallKey) log("  no Apps & features entry to remove");
                continue;
            }

            if (location.Length > 0 &&
                !string.Equals(location, wish, StringComparison.OrdinalIgnoreCase))
            {
                if (key == UninstallKey)
                    log("  a different folder owns the Apps & features entry; it stays");
                continue;
            }

            var (code, _) = RunProcess("reg.exe", $"delete \"HKCU\\{key}\" /f");
            if (code == 0) log($"  removed from {label}");
        }
    }

    /// <summary>
    /// The InstallLocation of an Apps &amp; features row, or null when the row
    /// is not there. An empty string means the row exists without a readable
    /// path, which is still this setup's own.
    /// </summary>
    private static string? UninstallLocation(string key)
    {
        var (code, output) = RunProcess(
            "reg.exe", $"query \"HKCU\\{key}\" /v InstallLocation");

        if (code != 0) return null;

        var line = output.Split('\n')
                         .Select(l => l.TrimEnd('\r'))
                         .FirstOrDefault(l => l.Contains("REG_SZ")) ?? "";

        var at = line.IndexOf("REG_SZ", StringComparison.Ordinal);

        return at < 0
            ? ""
            : line[(at + 6)..].Trim().TrimEnd(Path.DirectorySeparatorChar);
    }

    /// <summary>True when that row exists and its location is this folder.</summary>
    private static bool UninstallEntryAt(string key, string folder)
    {
        var location = UninstallLocation(key);
        if (location is null) return false;

        return location.Length == 0 ||
               string.Equals(location, folder, StringComparison.OrdinalIgnoreCase);
    }

    private static string StartMenuLink() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            ProductName + ".lnk");

    private static string DesktopLink() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            ProductName + ".lnk");

    private static void CreateShortcut(string link, string target, string label, Action<string> log)
    {
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null) return;

            dynamic shell = Activator.CreateInstance(type)!;
            dynamic shortcut = shell.CreateShortcut(link);
            shortcut.TargetPath       = Path.Combine(target, "Miso.exe");
            shortcut.WorkingDirectory = target;
            shortcut.IconLocation     = Path.Combine(target, "Miso.exe");
            shortcut.Description      = "A small cat for the notch";
            shortcut.Save();

            Marshal.FinalReleaseComObject(shortcut);
            Marshal.FinalReleaseComObject(shell);

            log($"  {label}");
        }
        catch (Exception ex)
        {
            log($"  could not create the {label.ToLowerInvariant()}: {ex.Message}");
        }
    }

    /// <summary>
    /// An existing login entry that starts NotchPixel.exe itself would start a
    /// petless shell, because only the launcher puts the hook in the child's
    /// environment. Turning the option back on would then look like the setup
    /// silently ignored it, so an entry pointing at this folder is carried over
    /// to the launcher instead of being left behind.
    ///
    /// The registry is read and written through reg.exe rather than the managed
    /// API: the uninstaller runs from inside the NotchPixel folder, where the
    /// shell's own assemblies shadow what this program carries.
    /// </summary>
    private static void RepairAutostart(string target, Action<string> log)
    {
        const string run      = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run";
        const string approved = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

        const string petName  = "Miso";
        const string shellExe = "NotchPixel.exe";

        var wish = Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar);
        var found = false;

        foreach (var (name, value) in RunValues(run))
        {
            if (name == petName) continue;

            var exe = ExecutableIn(value);
            if (exe.Length == 0) continue;
            if (!string.Equals(Path.GetFileName(exe), shellExe,
                               StringComparison.OrdinalIgnoreCase)) continue;
            if (!SameFolder(exe, wish)) continue;

            RunProcess("reg.exe", $"delete \"{run}\" /v \"{name}\" /f");
            found = true;
        }

        var launcher = Path.Combine(target, "Miso.exe");
        if (!found || !File.Exists(launcher)) return;

        RunProcess("reg.exe", $"add \"{run}\" /v \"{petName}\" /t REG_SZ /d \"\\\"{launcher}\\\" --autostart\" /f");

        // Explorer's own switch beside the value: 02 is allowed, 03 is off.
        RunProcess("reg.exe", $"add \"{approved}\" /v \"{petName}\" /t REG_BINARY /d 020000000000000000000000 /f");

        log("  login entry moved to the pet launcher");
    }

    /// <summary>
    /// Take the login entry back out. Both the Run value and Explorer's own
    /// switch beside it, or Settings would keep a row for an app that is gone.
    /// </summary>
    private static void RemoveAutostart(string target, Action<string> log)
    {
        const string run      = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run";
        const string approved = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

        var wish = Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar);

        // A plain shell entry left behind by an earlier version would start a
        // petless NotchPixel after the folder is gone, so it goes too — but only
        // the one that points at this folder.
        var ours = new List<string>();

        foreach (var (name, value) in RunValues(run))
        {
            var exe = ExecutableIn(value);
            if (exe.Length == 0) continue;
            if (!SameFolder(exe, wish)) continue;

            RunProcess("reg.exe", $"delete \"{run}\" /v \"{name}\" /f");
            ours.Add(name);
        }

        // One entry, one machine: only the values this folder owned come out,
        // so a copy of the setup aimed at another folder cannot unhook it.
        foreach (var (key, name) in new[]
                 {
                     (run, "Miso"),
                     (run, "Cutti"),
                     (run, LegacyName),
                     (approved, "Miso"),
                     (approved, LegacyName),
                 })
        {
            if (!ours.Contains(name)) continue;

            // Absent is the normal case, so a non-zero exit is not reported.
            RunProcess("reg.exe", $"delete \"{key}\" /v \"{name}\" /f");
        }

        log("  removed the login entry");
    }

    /// <summary>Every value under a Run key, read through reg.exe.</summary>
    private static List<(string Name, string Value)> RunValues(string key)
    {
        var values = new List<(string, string)>();

        var (code, output) = RunProcess("reg.exe", $"query \"{key}\"");
        if (code != 0) return values;

        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r', ' ');

            int type = line.IndexOf("    REG_", StringComparison.Ordinal);
            if (type <= 0) continue;

            var name = line[..type].Trim();
            if (name.Length == 0 || !line.StartsWith("    ", StringComparison.Ordinal)) continue;

            var rest  = line[(type + 4)..].TrimStart();
            int space = rest.IndexOf("    ", StringComparison.Ordinal);

            values.Add((name, space < 0 ? "" : rest[space..].Trim()));
        }

        return values;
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

    private static bool SameFolder(string exe, string folder)
    {
        try
        {
            return string.Equals(
                Path.GetDirectoryName(Path.GetFullPath(exe))
                    ?.TrimEnd(Path.DirectorySeparatorChar),
                folder,
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void RemoveShortcuts(string target, Action<string> log)
    {
        foreach (var (link, label) in new[]
                 {
                     (DesktopLink(),  "desktop shortcut"),
                     (StartMenuLink(), "Start menu shortcut"),
                 })
        {
            try
            {
                if (!File.Exists(link)) continue;

                // A link that points somewhere else belongs to another install;
                // one product name, one machine, so leave it.
                if (!LinkPointsInto(link, target)) continue;

                File.Delete(link);
                log($"  removed {label}");
            }
            catch (Exception ex)
            {
                log($"  could not remove the {label}: {ex.Message}");
            }
        }
    }

    /// <summary>The target of a .lnk, or an empty string when it cannot be read.</summary>
    private static bool LinkPointsInto(string link, string target)
    {
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null) return true;

            dynamic shell = Activator.CreateInstance(type)!;
            dynamic shortcut = shell.CreateShortcut(link);

            string path = shortcut.TargetPath;
            if (path.Length == 0) return true;

            return SameFolder(path, Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar));
        }
        catch (Exception)
        {
            return true;
        }
    }

    /// <summary>
    /// Writes the two keys the shell reads to put the pet's face in its pill.
    /// The settings file is the shell's own; every other key is left alone.
    ///
    /// The edit is textual on purpose. The uninstaller runs from inside the
    /// NotchPixel folder, next to the shell's own copy of System.Text.Json, and
    /// the loader resolves that file before the one bundled in this executable.
    /// Two string values do not justify a JSON parser or that dependency.
    /// </summary>
    private static void WriteShellSettings(string idleShows, Action<string> log)
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "NotchPixel", "settings.json");

        if (!File.Exists(path))
        {
            log("  notch: no settings.json yet — the cat appears after Miso runs once");
            return;
        }

        try
        {
            var json = File.ReadAllText(path);

            json = SetString(json, "IdleShows", idleShows);
            if (idleShows == "pet") json = SetString(json, "IdlePet", "cat");

            File.WriteAllText(path, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            log(idleShows == "pet"
                ? "  notch: IdleShows=pet IdlePet=cat"
                : "  notch: pet face off");
        }
        catch (Exception ex)
        {
            log($"  notch: could not write settings.json ({ex.Message})");
        }
    }

    /// <summary>
    /// Replace one string value, or append the key if it is absent. Only the
    /// first occurrence of the key is touched, and escapes inside the old value
    /// are respected, so an unrelated nested object cannot be shifted.
    /// </summary>
    private static string SetString(string json, string key, string value)
    {
        var needle = "\"" + key + "\"";
        var at     = json.IndexOf(needle, StringComparison.Ordinal);

        if (at >= 0)
        {
            var colon = json.IndexOf(':', at + needle.Length);
            if (colon > 0)
            {
                var open = json.IndexOf('"', colon + 1);
                if (open > 0)
                {
                    var close = open + 1;
                    while (close < json.Length)
                    {
                        if (json[close] == '\\') { close += 2; continue; }
                        if (json[close] == '"') break;
                        close++;
                    }

                    if (close < json.Length)
                        return json[..(open + 1)] + value + json[close..];
                }
            }
        }

        var end = json.LastIndexOf('}');
        if (end < 0) return json;

        var head = json[..end].TrimEnd();
        var comma = head.Length > 0 && head[^1] == '{' ? "" : ",";

        return head + comma + needle + ":\"" + value + "\"" + json[end..];
    }

    // ------------------------------------------------------------- uninstall

    public static void Uninstall(
        string target,
        bool deleteData,
        Action<string> log,
        Action<string>? stage = null,
        bool deferSelfRemoval = false)
    {
        if (!Directory.Exists(target))
            throw new InstallException($"Folder not found: {target}");

        log($"uninstalling from {target}");

        stage?.Invoke("Closing Miso");

        foreach (var name in new[] { "NotchPixel", "Miso" })
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                try
                {
                    log($"  closing {p.ProcessName}");
                    p.Kill(entireProcessTree: false);
                    p.WaitForExit(4000);
                }
                catch { }
                finally { p.Dispose(); }
            }
        }

        Thread.Sleep(1200);

        // Put the shell's own DLL back before its patcher goes away.
        stage?.Invoke("Restoring Miso");

        var patchExe = Path.Combine(target, "Miso.ShellPatch.exe");
        if (File.Exists(patchExe))
        {
            var (code, output) = RunTool(patchExe, "uninstall", target);
            if (code == 0) log("  NotchPixel.dll restored");
            else log($"  shell restore failed ({code}): {output.Trim()}");
        }

        stage?.Invoke("Removing the pet");

        foreach (var file in HostedFiles)
        {
            var path = Path.Combine(target, file);
            if (!File.Exists(path)) continue;

            try { File.Delete(path); log($"  removed {file}"); }
            catch (Exception ex) { log($"  could not remove {file}: {ex.Message}"); }
        }

        // The uninstaller sits in its own folder; removing it means removing
        // that folder too, which cannot be done while it is running.
        var selfDir = Path.GetDirectoryName(Environment.ProcessPath ?? "");
        var uninstaller = Path.Combine(target, PetFolder, UninstallerName);

        // When this setup installed NotchPixel as well, the whole folder goes —
        // the marker is only written on that path, so a shell the user brought
        // with them is never touched.
        var bundled = File.Exists(Path.Combine(target, BundleMarker));
        var selfRoot = bundled ? target : Path.Combine(target, PetFolder);

        if (File.Exists(uninstaller))
        {
            if (string.Equals(uninstaller, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
            {
                // A window keeps the file locked until it closes, so the page
                // parks the job and fires it on the way out.
                if (deferSelfRemoval) PendingSelfRemoval = (uninstaller, selfRoot);
                else RemoveSelf(uninstaller, selfRoot, log);
            }
            else
            {
                try
                {
                    // The folder holds the uninstaller and, on a build that
                    // needs them, its app assembly and json sidecars.
                    Directory.Delete(Path.Combine(target, PetFolder), recursive: true);
                    log($"  removed {UninstallerName}");
                }
                catch (Exception ex) { log($"  could not remove {UninstallerName}: {ex.Message}"); }
            }
        }

        var www = Path.Combine(target, "wwwroot");
        if (Directory.Exists(www))
        {
            try { Directory.Delete(www, recursive: true); log("  removed wwwroot\\"); }
            catch (Exception ex) { log($"  could not remove wwwroot: {ex.Message}"); }
        }

        WriteShellSettings("empty", log);
        RemoveShortcuts(target, log);
        RemoveAutostart(target, log);
        RemoveUninstallEntry(target, log);

        stage?.Invoke("Clearing up");

        if (deleteData)
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            foreach (var data in new[]
                     {
                         Path.Combine(local, "Miso"),
                         Path.Combine(local, "NotchPixel", "Pet"),
                     })
            {
                if (!Directory.Exists(data)) continue;

                try { Directory.Delete(data, recursive: true); log("  removed saved pet data"); }
                catch (Exception ex) { log($"  could not remove saved data: {ex.Message}"); }
            }
        }

        stage?.Invoke("Restoring the taskbar");

        // NotchPixel owns the bottom edge while it runs: Explorer's own bar is
        // parked past the screen edge and hidden. The shell is gone now, so give
        // the desktop back before the wizard closes.
        Taskbar.Restore();

        // A setup-run uninstall leaves its own process outside the folder, so
        // the bundle it installed can be taken away here and now. When the
        // uninstaller runs from inside the folder, RemoveSelf above already
        // parked that job for after this process exits.
        if (bundled && !Inside(target, Environment.ProcessPath))
            RemoveFolder(target, log);

        log(bundled
            ? "done. Miso is fully removed."
            : "done. NotchPixel.exe and its own files are untouched.");
    }

    /// <summary>
    /// True when Apps &amp; features already carries this product for this
    /// folder, under either name it has shipped as.
    /// </summary>
    private static bool HasUninstallEntry(string folder)
    {
        var wish = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);

        return UninstallEntryAt(UninstallKey, wish) ||
               UninstallEntryAt(LegacyUninstallKey, wish);
    }

    private static bool Inside(string folder, string? path)
    {
        if (string.IsNullOrEmpty(path)) return false;

        try
        {
            var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar)
                       + Path.DirectorySeparatorChar;

            return Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Drops a folder tree, retrying: Explorer and the shell can hold a handle
    /// for a moment after the app they watch closes, and one failed pass would
    /// leave a half-deleted install behind.
    /// </summary>
    private static void RemoveFolder(string folder, Action<string> log)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                if (!Directory.Exists(folder)) return;

                Directory.Delete(folder, recursive: true);
                log("  removed the Miso folder");
                return;
            }
            catch (Exception)
            {
                Thread.Sleep(250);
            }
        }

        log($"  '{folder}' could not be removed; delete it by hand");
    }

    // ---------------------------------------------------------------- helpers

    private static (int Code, string Output) RunTool(string exe, string mode, string target)
    {
        if (!File.Exists(exe))
            throw new InstallException($"'{Path.GetFileName(exe)}' is missing from '{target}'.");

        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute        = false,
            RedirectStandardOutput = true,
            RedirectStandardError  = true,
            CreateNoWindow         = true,
        };
        psi.ArgumentList.Add(mode);
        psi.ArgumentList.Add(target);

        using var p = Process.Start(psi)
            ?? throw new InstallException($"Could not start '{Path.GetFileName(exe)}'.");

        var stdout = p.StandardOutput.ReadToEnd();
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit(120_000);

        var text = (stdout + Environment.NewLine + stderr).Trim();
        return (p.HasExited ? p.ExitCode : -1, text);
    }

    /// <summary>Run a Windows tool and hand back its exit code and its say.</summary>
    private static (int Code, string Output) RunProcess(string exe, string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo(exe, arguments)
            {
                UseShellExecute        = false,
                RedirectStandardOutput = true,
                RedirectStandardError  = true,
                CreateNoWindow         = true,
            };

            using var p = Process.Start(psi)
                ?? throw new InstallException($"Could not start '{exe}'.");

            var stdout = p.StandardOutput.ReadToEnd();
            var stderr = p.StandardError.ReadToEnd();
            p.WaitForExit(60_000);

            return (p.HasExited ? p.ExitCode : -1, (stdout + " " + stderr).Trim());
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }

    private static void CopyTree(string from, string to, Action<string> log)
    {
        Directory.CreateDirectory(to);

        foreach (var dir in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));

        var done = 0;
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(from, file);
            File.Copy(file, Path.Combine(to, rel), overwrite: true);

            if (++done % 200 == 0) log($"  {done} files…");
        }
    }

    private static int CountFiles(string dir) =>
        Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Count() : 0;

    /// <summary>
    /// A running executable may be renamed but not deleted. Rename it out of the
    /// way, hand the rename to a detached shell, and let that shell delete the
    /// renamed file (and its now-empty folder) after this process has exited.
    /// No elevation, no reboot.
    /// </summary>
    /// <summary>Set when the running uninstaller must delete itself after its
    /// window closes: the executable stays locked while the page is up.</summary>
    public static (string Path, string Folder)? PendingSelfRemoval { get; private set; }

    /// <summary>Fires the parked self-removal, if there is one.</summary>
    public static void FinishSelfRemoval()
    {
        if (PendingSelfRemoval is not { } pending) return;

        PendingSelfRemoval = null;
        RemoveSelf(pending.Path, pending.Folder, _ => { });
    }

    private static void RemoveSelf(string path, string folder, Action<string> log)
    {
        var temp = path + ".removing";

        try
        {
            File.Move(path, temp, overwrite: true);
        }
        catch
        {
            log($"  {Path.GetFileName(path)} stays in the folder; delete it by hand");
            return;
        }

        try
        {
            // The window may hold the file for a moment after it closes, and a
            // single-file bundle can take a while to let go, so retry in a
            // detached shell until the name is free, then drop the folder.
            string Q(string p) => p.Replace("'", "''");

            // Both loops retry: Explorer can hold a handle on the folder for a
            // moment after the wizard closes, and a single failed pass would
            // leave the whole tree behind.
            var script =
                $"for ($i = 0; $i -lt 240; $i++) {{ " +
                $"Remove-Item -LiteralPath '{Q(temp)}' -Force -ErrorAction SilentlyContinue; " +
                $"if (-not (Test-Path -LiteralPath '{Q(temp)}')) {{ break }}; " +
                $"Start-Sleep -Milliseconds 500 }}; " +
                $"for ($i = 0; $i -lt 480; $i++) {{ " +
                $"Remove-Item -LiteralPath '{Q(folder)}' -Recurse -Force -ErrorAction SilentlyContinue; " +
                $"if (-not (Test-Path -LiteralPath '{Q(folder)}')) {{ break }}; " +
                $"Start-Sleep -Milliseconds 250 }}";

            var psi = new ProcessStartInfo("powershell.exe")
            {
                Arguments       = "-NoProfile -NonInteractive -WindowStyle Hidden -Command \"" + script + "\"",
                CreateNoWindow  = true,
                UseShellExecute = false,
                WindowStyle     = ProcessWindowStyle.Hidden,
            };

            Process.Start(psi);
            log($"  removed {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            log($"  {Path.GetFileName(path)} renamed; delete {Path.GetFileName(temp)} by hand ({ex.Message})");
        }
    }
}
