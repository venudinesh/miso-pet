using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Miso;

/// <summary>
/// The click target for the cat icon in NotchPixel's expanded icon row.
///
/// The icon itself is painted by the shell — the patch in
/// Miso.ShellPatch widens the row by one slot and calls
/// <see cref="PetBridge.DrawCat"/> there — so nothing here is visible. This
/// window only exists because the shell's hit enum has no pet member: it parks
/// a transparent square over the drawn slot while the row is on screen, and a
/// click opens the room.
///
/// It is its own window rather than a page element: the island page neither
/// knows where the row's slots land nor stays in the row's state while the row
/// is open.
/// </summary>
internal sealed class NotchBadge : Window
{
    private bool _wanted;   // the row is on screen and the room is not

    public NotchBadge()
    {
        WindowStyle        = WindowStyle.None;
        ResizeMode         = ResizeMode.NoResize;
        AllowsTransparency = true;
        ShowInTaskbar      = false;
        ShowActivated      = false;
        Focusable          = false;
        Topmost            = true;

        Width  = 22;
        Height = 22;

        // A transparent brush hit-tests; a null content would not. The alpha
        // must be non-zero: a WPF layered window hit-tests per pixel, and a
        // fully transparent pixel is click-through, not a target.
        Background = new SolidColorBrush(Color.FromArgb(1, 255, 255, 255));
        Content = new Border { Background = new SolidColorBrush(Color.FromArgb(1, 255, 255, 255)) };

        MouseLeftButtonUp  += (_, _) => Tray.Open();
        MouseRightButtonUp += (_, _) => Tray.Open();

        // Show once, off-screen, so the layered surface is initialised before
        // the badge is ever needed. A layered window presents black for its
        // first frame after Show(), which flashed a black square over the
        // pill every time the target came and went with the row.
        Left = -32000;
        Top = -32000;
        Show();

        // A tool window: no alt-tab entry and no taskbar button. It activates on
        // click — with WS_EX_NOACTIVATE Windows would not deliver the button
        // messages at all on a layered WPF window — which is harmless: the click
        // opens the room, and the room is what wants the focus.
        SourceInitialized += (_, _) =>
        {
            var h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            var ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
            ex |= WS_EX_TOOLWINDOW;
            SetWindowLongPtr(h, GWL_EXSTYLE, new IntPtr(ex));
        };
    }

    /// <summary>True while the shell is drawing the row, so the target is live.</summary>
    public static bool RowVisible => PetBridge.RowVisible;

    /// <summary>
    /// Park the target on the drawn slot. The shell publishes the slot as an
    /// offset from the row's centre in its canvas units, which are the island's
    /// own DIPs; the row is centred on the notch, so the screen position is the
    /// primary screen's centre plus that offset.
    /// </summary>
    public void PlaceOverSlot(double offsetX, double centreY, double iconSize)
    {
        // Everything here stays in the process's own pixel space: the pet is
        // DPI-unaware, so the shell's canvas units, PrimaryScreenWidth and this
        // window's Left/Top are already the same unit. Scaling any of them a
        // second time is what puts the target off the drawn slot.
        double side = iconSize > 2 ? iconSize : 22;

        Width  = side;
        Height = side;

        // The row is centred on the notch, which is the middle of the primary
        // screen; the shell publishes the slot as an offset from that centre.
        Left = Math.Round(SystemParameters.PrimaryScreenWidth / 2 + offsetX - side / 2);
        Top  = Math.Round(centreY - side / 2);
    }

    /// <summary>The pet's own state: the row is up, or not.</summary>
    public void SetWanted(bool wanted)
    {
        if (wanted == _wanted) return;
        _wanted = wanted;

        if (wanted)
        {
            if (!IsVisible) Show();

            // The pet window is topmost too, and while the cat roams it spans
            // the whole monitor, so the target has to be raised above it rather
            // than relying on the order the two were shown in.
            Raise();
        }
        else
        {
            // Park off-screen instead of hiding: a Hide/Show cycle is what
            // flashed the uninitialised layered surface over the pill.
            Left = -32000;
            Top = -32000;
        }
    }

    private void Raise()
    {
        var h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;
        SetWindowPos(h, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    private const int GWL_EXSTYLE      = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr value);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE     = 0x0001;
    private const uint SWP_NOMOVE     = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;
}
