using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Miso.Setup;

/// <summary>
/// Puts Explorer's taskbar back after NotchPixel has been stopped.
///
/// NotchPixel takes the bottom edge of the screen: it turns the taskbar's
/// auto-hide on, tucks Explorer's bar behind the edge, and draws its own notch
/// there instead. Killing the shell — which is what an install or uninstall has
/// to do, because its assemblies and the DLL on disk are in use — leaves the bar
/// auto-hidden and off screen, so the desktop comes back with nothing along the
/// bottom until Explorer is restarted by hand.
///
/// <see cref="Restore"/> reverses the two parts that outlive the process. The
/// auto-hide bit is a registry value Explorer writes back on shutdown, so it is
/// cleared first; then the bar is asked to lay itself out again, and shown if it
/// is still hidden. Both steps are retried because Explorer re-applies its own
/// saved layout a moment after the bar is moved.
/// </summary>
internal static class Taskbar
{
    private const uint AbmSetState = 0x0000000A;

    private const uint AbsAlwaysOnTop = 0x00000002;

    /// <summary>Where Explorer keeps the taskbar's own layout and its auto-hide bit.</summary>
    private static readonly string[] StateKeys =
    {
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\StuckRects3",
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\StuckRects2",
    };

    /// <summary>Byte offset of the flags word inside Settings; bit 0 is auto-hide.</summary>
    private const int FlagsOffset = 8;

    private const uint AutoHide = 0x00000001;

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        public int    cbSize;
        public IntPtr hWnd;
        public uint   uCallbackMessage;
        public uint   uEdge;
        public Rect   rc;
        public IntPtr lParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int  cbSize;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? className, string? windowName);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("shell32.dll")]
    private static extern IntPtr SHAppBarMessage(uint message, ref AppBarData data);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int command);

    private const int ShowNormal = 1;
    private const int Show       = 5;

    /// <summary>
    /// Leaves the taskbar where Windows expects it if it is already there, and
    /// puts it back if the shell left it hidden or off screen. Cheap, idempotent,
    /// and safe to call when nothing was ever replaced.
    /// </summary>
    public static void Restore()
    {
        var bar = FindWindow("Shell_TrayWnd", null);
        if (bar == IntPtr.Zero) return;

        // The auto-hide bit is written back by Explorer even while the bar is
        // being moved, so clearing it once is not enough; clear before each try.
        ClearAutoHide();

        for (var attempt = 0; attempt < 8; attempt++)
        {
            if (IsOnScreen(bar) && IsWindowVisible(bar))
            {
                // Let Explorer settle, then confirm it stayed rather than
                // snapping back to the layout it had saved.
                Thread.Sleep(600);
                if (IsOnScreen(bar) && IsWindowVisible(bar)) return;
            }

            // Lay it out again: Explorer answers this by moving the bar back
            // inside the monitor and recomputing the work area around it.
            Send(bar, AbsAlwaysOnTop);

            // The shell also hides the bar outright, which no layout message
            // undoes. Ask for it back and give the window a moment to appear.
            if (!IsWindowVisible(bar)) ShowWindow(bar, ShowNormal);
            if (!IsWindowVisible(bar)) ShowWindow(bar, Show);

            ClearAutoHide();
            Thread.Sleep(400);
        }
    }

    /// <summary>
    /// Turns the taskbar's persisted auto-hide flag off, if it is on.
    ///
    /// Explorer keeps the bar's layout in a 48-byte <c>Settings</c> blob and
    /// reads it back at startup, so the flag has to come off the stored value
    /// itself — a layout message only moves the window for as long as Explorer
    /// still believes auto-hide is on.
    ///
    /// reg.exe rather than the Registry API: this runs from the single-file
    /// uninstaller, which does not carry the registry assembly.
    /// </summary>
    private static void ClearAutoHide()
    {
        foreach (var path in StateKeys)
        {
            if (!TryReadSettings(path, out var settings)) continue;
            if (settings.Length < FlagsOffset + 4) continue;

            var flags = BitConverter.ToUInt32(settings, FlagsOffset);
            if ((flags & AutoHide) == 0) continue;

            var cleared = flags & ~AutoHide;
            Buffer.BlockCopy(BitConverter.GetBytes(cleared), 0, settings, FlagsOffset, 4);

            WriteSettings(path, settings);
        }
    }

    private static bool TryReadSettings(string path, out byte[] settings)
    {
        settings = Array.Empty<byte>();

        var (code, output) = RunProcess("reg.exe", $"query \"HKCU\\{path}\" /v Settings");
        if (code != 0) return false;

        foreach (var line in output.Split('\n'))
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith("Settings", StringComparison.OrdinalIgnoreCase)) continue;

            var type = trimmed.IndexOf("REG_BINARY", StringComparison.OrdinalIgnoreCase);
            if (type < 0) return false;

            var hex = trimmed[(type + "REG_BINARY".Length)..].Trim().Replace(" ", "");
            if (hex.Length == 0 || hex.Length % 2 != 0) return false;

            var bytes = new byte[hex.Length / 2];
            for (var i = 0; i < bytes.Length; i++)
            {
                if (!byte.TryParse(hex.AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out bytes[i]))
                    return false;
            }

            settings = bytes;
            return true;
        }

        return false;
    }

    private static void WriteSettings(string path, byte[] settings)
    {
        var hex = new StringBuilder(settings.Length * 2);
        foreach (var b in settings) hex.Append(b.ToString("x2", CultureInfo.InvariantCulture));

        RunProcess("reg.exe", $"add \"HKCU\\{path}\" /v Settings /t REG_BINARY /d {hex} /f");
    }

    private static (int Code, string Output) RunProcess(string exe, string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo(exe, arguments)
            {
                UseShellExecute        = false,
                CreateNoWindow         = true,
                RedirectStandardOutput = true,
                RedirectStandardError  = true,
            };

            using var process = Process.Start(psi);
            if (process is null) return (-1, "");

            var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            process.WaitForExit(5000);
            return (process.HasExited ? process.ExitCode : -1, output);
        }
        catch (Exception)
        {
            // No registry to edit and no way to ask: the layout message below is
            // the only lever left, and the restore loop still runs.
            return (-1, "");
        }
    }

    private static void Send(IntPtr bar, uint flags)
    {
        try
        {
            var data = new AppBarData
            {
                cbSize = Marshal.SizeOf<AppBarData>(),
                hWnd   = bar,
                lParam = (IntPtr)flags,
            };

            SHAppBarMessage(AbmSetState, ref data);
        }
        catch (Exception)
        {
            // A desktop that refuses the message keeps whatever Explorer does
            // on its own; there is nothing further to try from here.
        }
    }

    /// <summary>
    /// True when the bar sits inside the bounds of the monitor it is on, rather
    /// than parked past the bottom edge the way the shell parks it.
    /// </summary>
    private static bool IsOnScreen(IntPtr bar)
    {
        if (!GetWindowRect(bar, out var rect)) return true;

        var monitor = MonitorFromWindow(bar, 2 /* nearest */);
        if (monitor == IntPtr.Zero) return true;

        var info = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info)) return true;

        return rect.Bottom <= info.Monitor.Bottom && rect.Top >= info.Monitor.Top;
    }
}
