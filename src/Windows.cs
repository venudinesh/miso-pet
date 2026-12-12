using System;
using System.Diagnostics;

namespace Miso;

/// <summary>
/// Owns the two secondary windows. They are created on first use and then kept
/// alive hidden, which is how the original behaves: the Tauri windows exist from
/// startup and <c>show_settings</c> / <c>show_album</c> only make them visible.
///
/// The island window is the anchor — it is the one that survives, so closing a
/// secondary window is a hide, never a close.
/// </summary>
internal static class Windows
{
    private static PetWindow?   _main;
    private static AuxWindow?   _settings;
    private static AuxWindow?   _album;

    public static void Attach(PetWindow main) => _main = main;

    /// <summary>show_settings({ tab }) — 574 x 758 DIP. The reference window
    /// measures 574 x 758 device px at 125% scale, which is 459 x 606 DIP;
    /// shipped at its device size instead, because at 459 DIP the header's
    /// close button falls off the right edge (136px portrait + title block +
    /// 26px button + padding exceeds the content width). 574 DIP keeps the
    /// whole header on screen at any display scale.</summary>
    public static object? ShowSettings(string? tab)
    {
        if (_main is null) return null;

        try
        {
            _settings ??= new AuxWindow(_main, "settings.html", 574, 758, "Miso Settings");

            _settings.Reveal(tab);
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[windows] settings failed: {ex.Message}");
        }

        return null;
    }

    /// <summary>show_album() — 395 x 606 DIP.</summary>
    public static object? ShowAlbum()
    {
        if (_main is null) return null;

        try
        {
            _album ??= new AuxWindow(_main, "album.html", 395, 606, "Album");

            _album.Reveal();
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[windows] album failed: {ex.Message}");
        }

        return null;
    }

    public static void Shutdown()
    {
        _settings?.ForceClose();
        _album?.ForceClose();
        _settings = null;
        _album = null;
    }
}
