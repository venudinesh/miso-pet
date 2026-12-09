using System;
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace Miso;

public partial class App : Application
{
    /// <summary>Directory holding index.html, assets/, sounds/, sprites/.</summary>
    public static string WwwRoot => PetHost.WwwRoot;

    /// <summary>True when launched by the Run key rather than by the user.</summary>
    public static bool Autostarted => PetHost.Autostarted;

    /// <summary>The version the page sees, taken from the assembly manifest.</summary>
    public static string Version => PetHost.Version;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        PetHost.ConfigureStandalone(Array.Exists(e.Args, a =>
            a.Equals("--autostart", StringComparison.OrdinalIgnoreCase)));

        if (!Directory.Exists(WwwRoot))
        {
            MessageBox.Show(
                $"Missing wwwroot beside the executable.\n\n{WwwRoot}",
                "Miso", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(2);
            return;
        }

        // Single instance, like the original. A second launch surfaces the
        // running one instead of growing a second cat on the desktop.
        if (!ClaimSingleInstance())
        {
            Shutdown(0);
            return;
        }

        var window = new PetWindow();
        MainWindow = window;
        window.Show();
    }

    // One mutex for the process; held for the lifetime of the app.
    private static System.Threading.Mutex? _instance;

    private static bool ClaimSingleInstance()
    {
        try
        {
            _instance = new System.Threading.Mutex(true, @"Local\Miso", out var created);

            if (created) return true;

            // Already running: nothing to focus from here without IPC, so exit
            // quietly rather than stacking a second island.
            _instance.Dispose();
            _instance = null;
            return false;
        }
        catch (Exception)
        {
            // Mutex unavailable (unlikely): allow the launch rather than refuse.
            return true;
        }
    }
}
