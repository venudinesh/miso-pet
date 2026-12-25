using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace Miso.Setup;

/// <summary>Everything the wizard writes outside the install folder.</summary>
internal static class Install
{
    public const string ExeName = "Miso.exe";
    public const string ShortcutName = "Miso";

    public static string DefaultDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs", "Miso");

    public static string StateDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MisoSetup");

    public static string UninstallerPath => Path.Combine(StateDir, "Uninstall.cmd");

    public static string ExtractedPayloadDir => Path.Combine(StateDir, "payload");

    public static string DesktopShortcut => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), ShortcutName + ".lnk");

    public static string StartMenuShortcut => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Microsoft", "Windows", "Start Menu", "Programs", ShortcutName + ".lnk");

    public static string StartupShortcut => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Microsoft", "Windows", "Start Menu", "Programs", "Startup", ShortcutName + ".lnk");

    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Miso";
    private const string PetIdleMarker = "pet-idle-migrated";

    public static string AppSettingsDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Miso");

    public static string AppSettingsPath => Path.Combine(AppSettingsDir, "settings.json");

    /// <summary>
    /// A profile that already ran an earlier build can carry Miso's stock
    /// default, "IdleShows": "empty", in settings.json - which beats the
    /// patched constructor default and leaves the resting island without the
    /// cat. Flip that old default to "pet" once per machine; the marker keeps
    /// later reinstalls out of a choice the user made in the meantime.
    /// </summary>
    public static void EnsurePetIdleFace(Action<string> log)
    {
        string marker = Path.Combine(StateDir, PetIdleMarker);
        if (File.Exists(marker))
            return;

        try
        {
            string path = AppSettingsPath;
            if (File.Exists(path) && JsonNode.Parse(File.ReadAllText(path)) is JsonObject root)
            {
                string? key = null;
                foreach (var property in root)
                {
                    if (string.Equals(property.Key, "IdleShows", StringComparison.OrdinalIgnoreCase))
                    {
                        key = property.Key;
                        break;
                    }
                }

                if (key is not null
                    && root[key] is JsonValue current
                    && current.TryGetValue<string>(out string? text)
                    && string.Equals(text, "empty", StringComparison.OrdinalIgnoreCase))
                {
                    root[key] = "pet";
                    File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                    log("idle face default: empty -> pet");
                }
            }

            Directory.CreateDirectory(StateDir);
            File.WriteAllText(marker, "pet");
        }
        catch (Exception ex)
        {
            log("could not update the saved idle face default: " + ex.Message);
        }
    }

    /// <summary>Writes a .lnk through the WScript.Shell COM object.</summary>
    public static void CreateShortcut(string lnkPath, string targetExe, string workingDir, string description)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(lnkPath)!);

        var progId = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("WScript.Shell is not registered on this machine");

        dynamic shell = Activator.CreateInstance(progId)!;
        dynamic lnk = shell.CreateShortcut(lnkPath);
        lnk.TargetPath = targetExe;
        lnk.WorkingDirectory = workingDir;
        lnk.IconLocation = targetExe + ",0";
        lnk.Description = description;
        lnk.Save();
    }

    public static void DeleteShortcut(string lnkPath)
    {
        try { if (File.Exists(lnkPath)) File.Delete(lnkPath); }
        catch { /* a shortcut we cannot delete is not worth failing an install over */ }
    }

    /// <summary>
    /// Writes the uninstaller outside the install folder so it can delete that
    /// folder wholesale without deleting itself mid-run.
    /// </summary>
    public static void WriteUninstaller(string installDir, string version, bool desktop, bool startMenu, bool startup)
    {
        Directory.CreateDirectory(StateDir);

        string dir = installDir.TrimEnd('\\');
        var lines = new List<string>
        {
            "@echo off",
            "setlocal",
            $"set \"NPDIR={dir}\"",
            "if exist \"%NPDIR%\\" + ExeName + "\" taskkill /f /im \"" + ExeName + "\" >nul 2>&1",
            "timeout /t 1 /nobreak >nul",
            "reg delete \"HKCU\\" + UninstallKey + "\" /f >nul 2>&1",
        };

        if (desktop) lines.Add("del /f /q \"" + DesktopShortcut + "\" >nul 2>&1");
        if (startMenu) lines.Add("del /f /q \"" + StartMenuShortcut + "\" >nul 2>&1");
        if (startup) lines.Add("del /f /q \"" + StartupShortcut + "\" >nul 2>&1");

        lines.Add("rmdir /s /q \"%NPDIR%\" >nul 2>&1");
        lines.Add("del /f /q \"%~f0\" >nul 2>&1");
        lines.Add("exit /b 0");

        File.WriteAllText(UninstallerPath, string.Join("\r\n", lines) + "\r\n", System.Text.Encoding.ASCII);
    }

    public static void RegisterUninstall(string installDir, string version, long bytes)
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey, writable: true);
        if (key is null) return;

        key.SetValue("DisplayName", "Miso");
        key.SetValue("DisplayVersion", version);
        key.SetValue("Publisher", "bench");
        key.SetValue("InstallLocation", installDir);
        key.SetValue("DisplayIcon", Path.Combine(installDir, ExeName) + ",0");
        key.SetValue("UninstallString", $"cmd.exe /c \"\"{UninstallerPath}\"\"");
        key.SetValue("QuietUninstallString", $"cmd.exe /c \"\"{UninstallerPath}\"\"");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", (int)Math.Max(1, bytes / 1024), RegistryValueKind.DWord);
    }

    public static void UnregisterUninstall()
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false); }
        catch { /* nothing registered is the same as removed */ }
    }
}
