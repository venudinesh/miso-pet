using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace Miso;

public partial class PetWindow : Window
{
    // ---------------------------------------------------------------- win32

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO li);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);

    private const int VK_LBUTTON      = 0x01;
    private const int WM_NCHITTEST    = 0x0084;
    private const int HTTRANSPARENT   = -1;

    // Extended window styles.
    //
    //   WS_EX_NOACTIVATE   the overlay never becomes the foreground window, so
    //                      the cat cannot hold the keyboard.
    //   WS_EX_TOOLWINDOW   keeps the pet out of Alt+Tab.
    //   WS_EX_TRANSPARENT  second layer only: the window region below is what
    //                      actually routes clicks, this just covers the gap
    //                      between two region updates.
    private const int GWL_EXSTYLE       = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW  = 0x00000080;
    private const int WS_EX_NOACTIVATE  = 0x08000000;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);

    // Window region: the only mechanism that removes a topmost window from hit
    // testing for *other processes*. WS_EX_TRANSPARENT alone does not do it —
    // it is a paint-ordering flag — and HTTRANSPARENT from WM_NCHITTEST only
    // redirects inside the owning thread. A region is enforced by the window
    // manager before any of that, so a click outside it never reaches this
    // process at all.
    [DllImport("gdi32.dll")]  private static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
    [DllImport("gdi32.dll")]  private static extern int CombineRgn(IntPtr dst, IntPtr a, IntPtr b, int mode);
    [DllImport("gdi32.dll")]  private static extern bool DeleteObject(IntPtr o);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool redraw);

    // WebView2 hosts its input in a separate top-level window owned by the
    // msedgewebview2 process (class Chrome_WidgetWin_1, titled after ours).
    // A region on the WPF host does not clip it: WindowFromPoint still lands
    // on that child, so the region has to be mirrored onto it as well.
    private delegate bool EnumChildProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr parent, EnumChildProc cb, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, System.Text.StringBuilder buf, int max);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, System.Text.StringBuilder buf, int max);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    private const int RGN_OR = 2;
    private const int RGN_DIFF = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref MARGINS margins);

    // ---------------------------------------------------------------- state

    private readonly Bridge _bridge;
    private readonly DispatcherTimer _tick;
    private readonly string _wwwRoot;

    private IntPtr _hwnd;
    private HwndSource? _src;
    private List<Rect> _hitRects = new();             // window-space, DIPs
    private List<string> _hitKinds = new();           // "cat" | "island" | "pop"
    private long _baseExStyle;                        // ex style without our toggle
    private bool _clickThrough = true;                // WS_EX_TRANSPARENT currently on
    private bool _leftDown;                           // left button state at last pump
    private bool _ready;

    private readonly DispatcherTimer _fadeTimer;    // restores opacity after a resize
    private long _blankUntil;                       // regions stay blanked until this tick
    private bool _blanked;                          // blank region installed by FadeNow

    private bool _roam;                               // window is the full-desktop roam surface
    private bool _room;                               // hosted: the room window is up
    private bool _roomIntent;                         // tray (or onboarding) asked for the room
    private long _roomIntentAt;                       // when the ask landed, for the settle window
    private long _roomOpenedAt;                       // when the room last opened, for the Deactivated settle
    private NotchBadge? _badge;                       // hosted: cat face in the shell's notch
    private Rect _badgeLocal;                         // badge slot, pet-window coords (click-away guard)
    private bool _wasDown;                            // left button edge tracking for click-away
    private readonly bool _badgeAlways =            // PET_BADGE_ALWAYS: pin the target, for tests
        Environment.GetEnvironmentVariable("PET_BADGE_ALWAYS") == "1";
    private string _rgnKey = "";                      // last installed region, device px
    private bool _rgnInstalled;                       // a region (even empty) is installed
    private string _rgnTargetsKey = "";               // webview windows the region was mirrored to
    private readonly List<IntPtr> _rgnTargets = new();
    private int _rgnSyncTick;                         // pump counter for region re-sync

    // Marker in _rgnKey for the hosted at-home state: an empty region, so the
    // window neither paints nor takes a click while NotchPixel's notch is the
    // one on screen.
    private const string HostedEmptyKey = "hosted:empty";

    // Height at which the published "island" rect means the room instead of the
    // compact pill. Compact is 32 DIP, expanded is 160-180; nothing the page
    // draws lands between 100 and 160, so the split is unambiguous.
    private const double ExpandedIslandHeight = 100;

    // Clearance under NotchPixel's notch. Hosted the room starts at the very top
    // of the screen, flush with the shell's notch: the page's island is square
    // at the top and rounds at the bottom, so the room reads as the same notch
    // growing down rather than a second card sitting under one.
    private const double NotchGap = 0;

    public PetWindow()
    {
        InitializeComponent();

        _wwwRoot = PetHost.WwwRoot;
        _bridge  = new Bridge(this);
        PetHost.Attach(this);

        _tick = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _tick.Tick += (_, _) => Pump();

        _fadeTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(450)
        };
        _fadeTimer.Tick += OnResizeFadeTick;

        Loaded += OnLoaded;
        Closed += (_, _) =>
        {
            _tick.Stop();
            _fadeTimer.Stop();
            _src?.RemoveHook(WndProc);
            Media.Stop();
            Tray.Shutdown();
            _bridge.Detach();
            SystemParameters.StaticPropertyChanged -= OnDisplayChanged;
            _badge?.Close();
        };

        // The hosted room behaves like a popover: clicking anywhere else on the
        // desktop dismisses it. Hover cannot do it — the pointer is not over the
        // window, which is the whole reason it is a room and not a hover panel.
        // The click that opens the room lands on the badge/pill, which takes
        // activation first; the room's own Activate() then fires a Deactivated
        // for the window it just lost. Dismissing on that would close the room
        // in the same breath it opened, so only a deactivation that arrives
        // after the room has settled (and while the pointer is off it) closes.
        Deactivated += (_, _) =>
        {
            if (!PetHost.Hosted || !_room) return;
            if (Environment.TickCount64 - _roomOpenedAt < 800) return;

            Trace.WriteLine("[room] deactivated");
            CloseRoom();
        };

        Windows.Attach(this);

        // The page listens for screen-changed and re-runs reposition(), which is
        // how the island follows a monitor hot-plug or a resolution change.
        SystemParameters.StaticPropertyChanged += OnDisplayChanged;

        // The page's island FSM assumes it is already in "panel" mode on boot
        // (windowMode field defaults to "panel"), so the host window has to
        // start at the panel size and centred. Shrinking to the 184x24 strip is
        // the page's call, made via set_window_mode("strip").
        //
        // Hosted, the notch belongs to NotchPixel: the shell draws the cat in
        // its own island, so this window starts and stays in the strip, which
        // paints nothing. It only grows when the cat is let out.
        if (PetHost.Hosted) ResizeCentered(184, 24);
        else ResizeCentered(720, 320);
    }

    // ---------------------------------------------------------------- boot

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;

        // Transparency without WS_EX_LAYERED.
        //
        // AllowsTransparency="True" would make WPF drive the window through
        // UpdateLayeredWindow. A layered window is composited by WPF alone, and
        // this window's only real content is a WebView2 child HWND that WPF
        // cannot blend, so the page never shows. A layered window also fails to
        // receive clicks here, because the layered surface WPF presents is
        // empty.
        //
        // Instead: extend the DWM frame over the whole client area and tell the
        // WPF render target that its backdrop is alpha 0. DWM then composites
        // the desktop through every pixel the page leaves empty, and the window
        // stays an ordinary window that hit-tests normally.
        var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        DwmExtendFrameIntoClientArea(_hwnd, ref margins);

        // A desktop overlay must never take focus. Without these two flags the
        // full-screen roam window becomes the foreground window when the cat is
        // let out, so the next keystrokes go into a page that has nothing to do
        // with them. TOOLWINDOW also keeps the pet out of Alt+Tab.
        _baseExStyle = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE,
            new IntPtr(_baseExStyle | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW));
        _clickThrough = false;                        // style written without it

        if (HwndSource.FromHwnd(_hwnd)?.CompositionTarget is { } ct)
            ct.BackgroundColor = System.Windows.Media.Colors.Transparent;

        _src = HwndSource.FromHwnd(_hwnd);
        _src?.AddHook(WndProc);

        // Nothing is interactive until the page publishes its first rects.
        SetClickThrough(true);

        // Hosted the window is the full work area from the start (see
        // ResizeCentered): install the empty at-home region now so the
        // full-size window takes no clicks before the page publishes.
        if (PetHost.Hosted) UpdateWindowRegion();

        try
        {
            var env = await WebEnv.GetAsync();
            await Web.EnsureCoreWebView2Async(env);

            var core = Web.CoreWebView2;

            core.Settings.AreDefaultContextMenusEnabled    = false;
            core.Settings.AreDevToolsEnabled               = false;
            core.Settings.IsStatusBarEnabled               = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsZoomControlEnabled             = false;
            core.Settings.IsSwipeNavigationEnabled         = false;

            // The whole unlock. Runs before any page script, every navigation.
            var shim = await File.ReadAllTextAsync(Path.Combine(_wwwRoot, "bridge.js"));
            await core.AddScriptToExecuteOnDocumentCreatedAsync(shim);

            core.WebMessageReceived += (_, args) => _bridge.Receive(args.WebMessageAsJson);

            // Console capture: the frontend logs "[cutti] <cmd> failed" on any
            // rejected command. Acceptance test A8 reads this stream.
            core.GetDevToolsProtocolEventReceiver("Runtime.consoleAPICalled")
                .DevToolsProtocolEventReceived += (_, args) =>
                    Trace.WriteLine("[page-console] " + args.ParameterObjectAsJson);

            await core.CallDevToolsProtocolMethodAsync("Runtime.enable", "{}");

            // Serve the folder from disk at the origin the bundle expects.
            core.SetVirtualHostNameToFolderMapping(
                "pet.local", _wwwRoot, CoreWebView2HostResourceAccessKind.Allow);

            core.Navigate("https://pet.local/index.html");

            core.NavigationCompleted += (_, args) =>
            {
                Trace.WriteLine($"[nav] ok={args.IsSuccess} status={args.HttpStatusCode}");
            };

            _ready = true;
            _tick.Start();

            // Hosted inside NotchPixel the shell already owns a tray icon; a second
            // Shell_NotifyIcon from its process would list the app twice.
            if (PetHost.ShowTray) Tray.Init(this, _bridge);
            Media.Start(_bridge);

            IsVisibleChanged += (_, _) =>
            {
                if (_ready && IsVisible) _bridge.Emit("window-shown", null);
            };

            // Hosted: the one thing the pet draws in the shell's notch.
            if (PetHost.Hosted)
            {
                _badge = new NotchBadge();
                SyncBadge();
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"WebView2 failed to initialise.\n\n{ex.Message}",
                "Miso", MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
        }
    }

    // ---------------------------------------------------------------- input

    private void OnDisplayChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (!_ready) return;

        // WorkArea / VirtualScreen* cover resolution, DPI and monitor changes.
        var name = e.PropertyName ?? "";

        if (name.StartsWith("WorkArea", StringComparison.Ordinal) ||
            name.StartsWith("VirtualScreen", StringComparison.Ordinal) ||
            name.StartsWith("PrimaryScreen", StringComparison.Ordinal))
        {
            _bridge.Emit("screen-changed", null);
        }
    }

    private void Pump()
    {
        if (!_ready) return;

        // The row's cat is a hit target, not a picture: this keeps it on the
        // drawn slot for as long as the shell keeps drawing the row.
        if (_badge is not null) SyncBadge();

        // The cursor stream is the only way the page learns the pointer is
        // near the top edge: its hover FSM, peek pill and roam controller all
        // read it. Gating it off at home starved those paths entirely — hover
        // never expanded, clicks on the strip did nothing, and the room could
        // only open from the tray/badge. The stream runs in every state;
        // what keeps a second notch off the shell's pill is the window
        // region (empty at home), not silence.
        if (PetHost.Hosted && !_room && !_roam)
        {
            // At home the page still needs the pointer: hover peeks the pill,
            // a click on it opens the room, and the roam controller watches
            // the cursor. No region work here — the empty at-home region is
            // what keeps this window inert; the stream just keeps the page
            // honest. The left button is tracked too, because the click that
            // opens the room lands while this pump owns the tick, and the
            // click-away edge detector below needs the press counted.
            if (!GetCursorPos(out var hp)) return;
            Point hlocal;
            try { hlocal = PointFromScreen(new Point(hp.X, hp.Y)); }
            catch (InvalidOperationException) { return; }

            bool down = (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;

            // A fresh press on the published pill is an ask: opening the
            // room is BeginRoomIntent's job via the tray/badge, and a pill
            // click goes through the page FSM instead. Either way the room
            // may only grow when the page itself draws it expanded, which
            // SyncHostedRoom checks on the next rect publish.
            if (down && !_wasDown && HitsAny(hlocal))
                _roomIntent = true;
            _wasDown = down;
            _leftDown = down;

            _bridge.Emit("cursor", new
            {
                x    = Math.Round(hlocal.X, 2),
                y    = Math.Round(hlocal.Y, 2),
                drag = down
            });
            return;
        }

        if (!GetCursorPos(out var p)) return;

        Point local;
        try { local = PointFromScreen(new Point(p.X, p.Y)); }
        catch (InvalidOperationException) { return; }

        // Hosted room: the window no longer sits under the pointer, so the
        // pointer is usually outside it. The page would read that as mouseLeft
        // and collapse the room back to the pill — taking the window with it.
        // While the room is up, the pointer outside the window is reported at
        // the island's centre: the page stays in its expanded state, and a
        // pointer actually on the room still arrives as its own coordinates.
        if (_room && !_roam && !IsInside(local))
            local = IslandCentre();

        // Keep the desktop usable while the cat is out.
        //
        // The window region (UpdateWindowRegion) is what actually does it: the
        // roam window is shaped to the island and the cat, so the window
        // manager never hit-tests this process anywhere else and the desktop
        // below owns those pixels outright. The style toggle here is a second
        // layer for the frame between two region updates, and it keeps the
        // page from taking focus while the pointer sits on an interactive
        // rect.
        //
        // A drag publishes a screen-sized sentinel rect so the page keeps
        // receiving pointer moves. If the release happens outside the page
        // (alt-tab, taskbar, another app), that sentinel would otherwise stay
        // in place and swallow every click on the desktop, so it is only
        // honoured while the button is actually held.
        _leftDown = (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;

        // Click-away closes the hosted room. Deactivated alone is not
        // enough: the room window carries WS_EX_NOACTIVATE, so a click on
        // the desktop does not reliably take activation away from it. A
        // fresh button-down outside every published rect (and outside the
        // notch badge, whose own click toggles the room) puts the room
        // away on the spot.
        if (_room && _leftDown && !_wasDown && !HitsAny(local) && !BadgeHits(local))
            CloseRoom();
        _wasDown = _leftDown;

        SetClickThrough(!HitsAny(local));

        // WebView2 creates and re-creates its input window asynchronously, and
        // a region installed before it exists would leave the new window
        // unclipped. Re-resolve on a slow cadence so a late window is caught.
        if (++_rgnSyncTick >= 30)
        {
            _rgnSyncTick = 0;
            UpdateWindowRegion();
        }

        var drag = _leftDown;

        _bridge.Emit("cursor", new
        {
            x    = Math.Round(local.X, 2),
            y    = Math.Round(local.Y, 2),
            drag
        });
    }

    /// <summary>True when the point is inside the pet window's own rectangle.</summary>
    private bool IsInside(Point local) =>
        local.X >= 0 && local.Y >= 0 && local.X < ActualWidth && local.Y < ActualHeight;

    /// <summary>Centre of the published island box, in window coordinates.</summary>
    private Point IslandCentre()
    {
        for (int i = 0; i < _hitRects.Count && i < _hitKinds.Count; i++)
            if (_hitKinds[i] == "island")
            {
                var r = _hitRects[i];
                return new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
            }

        return new Point(ActualWidth / 2, ActualHeight / 2);
    }

    /// <summary>
    /// True when the point is inside a published interactive rect.
    ///
    /// The cat's published box is its interaction box, not its drawn bounds, so
    /// the test inflates by a few DIPs: a pointer on the ears, the tail or the
    /// shadow still belongs to the cat.
    /// </summary>
    private bool HitsAny(Point local)
    {
        const double pad = 4;

        for (int i = 0; i < _hitRects.Count; i++)
        {
            // Speech bubbles are painted, never interactive: a click on one
            // belongs to whatever is underneath, so the region includes it but
            // hit testing does not.
            if (i < _hitKinds.Count && _hitKinds[i] == "pop") continue;

            var r = _hitRects[i];

            // Screen-sized drag sentinel: only live while a drag is in flight.
            if (r.Width > 1000 && r.Left < 0 && !_leftDown) continue;

            if (local.X >= r.Left - pad && local.X <= r.Right + pad &&
                local.Y >= r.Top  - pad && local.Y <= r.Bottom + pad)
                return true;
        }

        return false;
    }

    /// <summary>True when the point is on the notch badge slot. That click is
    /// the badge's own toggle, never a click-away.</summary>
    private bool BadgeHits(Point local) =>
        _badgeLocal.Width > 0 &&
        local.X >= _badgeLocal.Left - 4 && local.X <= _badgeLocal.Right + 4 &&
        local.Y >= _badgeLocal.Top - 4 && local.Y <= _badgeLocal.Bottom + 4;

    /// <summary>
    /// Turn mouse transparency on or off for the whole window. On means the
    /// window is invisible to the mouse and the desktop below receives the
    /// click; off means the page receives it.
    /// </summary>
    private void SetClickThrough(bool on)
    {
        if (_hwnd == IntPtr.Zero || on == _clickThrough) return;

        _clickThrough = on;

        long ex = _baseExStyle | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
        if (on) ex |= WS_EX_TRANSPARENT;

        if (_leftDown)
            Trace.WriteLine($"[clickthrough] toggle mid-press on={on}");

        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(ex));
    }

    /// <summary>
    /// Answer hit testing for the exact point of every mouse message.
    ///
    /// The style toggle in Pump is the layer that works across processes; this
    /// hook keeps the answer exact for the message in flight, so a click that
    /// lands between two pumps is still routed to the page or past it.
    /// </summary>
    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_NCHITTEST) return IntPtr.Zero;

        // lParam carries the screen point as two signed 16-bit words.
        long lp = lParam.ToInt64();
        int sx = (short)(lp & 0xFFFF);
        int sy = (short)((lp >> 16) & 0xFFFF);

        if (_hitRects.Count == 0)
        {
            handled = true;
            return new IntPtr(HTTRANSPARENT);
        }

        Point local;
        try { local = PointFromScreen(new Point(sx, sy)); }
        catch (InvalidOperationException) { return IntPtr.Zero; }

        if (HitsAny(local))
        {
            handled = false;
            return IntPtr.Zero;                          // let WebView2 have it
        }

        handled = true;
        return new IntPtr(HTTRANSPARENT);
    }

    // ---------------------------------------------------------------- api

    /// <summary>Rects are x,y,w,h quads in window DIPs.</summary>
    public void ApplyHitRects(double[] flat, string[] kinds)
    {
        var list = new List<Rect>();
        var kindList = new List<string>();

        if (flat is not null)
        {
            for (int i = 0; i + 3 < flat.Length; i += 4)
            {
                var w = flat[i + 2];
                var h = flat[i + 3];
                if (w <= 0 || h <= 0) continue;
                list.Add(new Rect(flat[i], flat[i + 1], w, h));

                int k = i / 4;
                kindList.Add(kinds is not null && k < kinds.Length ? kinds[k] ?? "" : "");
            }
        }

        _hitRects = list;
        _hitKinds = kindList;

        // The page's geometry is the one honest statement of what it is showing,
        // so the hosted window follows it (see SyncHostedRoom).
        SyncHostedRoom();

        UpdateWindowRegion();
    }

    /// <summary>
    /// Shape the roam window to the rects the page says are interactive.
    ///
    /// The full-desktop roam window is topmost, so anything it still covers
    /// eats the click before the desktop or another app ever sees it. Setting
    /// WS_EX_TRANSPARENT is not enough on its own: that flag only changes paint
    /// ordering, and the click still targets this window. HTTRANSPARENT from
    /// WM_NCHITTEST is only honoured inside the owning thread. A window region
    /// is enforced by the window manager before either of those, so the region
    /// is the real fix — outside it this process does not exist for the mouse.
    ///
    /// In strip and panel mode the window is exactly the island or the room, so
    /// it keeps the default region: the whole window is the page. The exception
    /// is the hosted room, where the window is deliberately larger than the room
    /// so the page has space to draw in, and the region is what keeps the
    /// transparent margin on the desktop.
    /// </summary>
    private void UpdateWindowRegion()
    {
        if (_hwnd == IntPtr.Zero) return;

        // Across a mode flip the page repaints its strip backing for a few
        // hundred ms while the shell pill morphs underneath; with the region
        // live those frames composite as a black box over the pill. FadeNow
        // blanks the regions (the WebView2 child window ignores WPF opacity)
        // and they stay blank until the fade tick restores them.
        if (Environment.TickCount64 < _blankUntil)
        {
            if (!_blanked) BlankRegions();
            return;
        }
        _blanked = false;

        if (!_roam)
        {
            // Hosted at home, the notch is NotchPixel's: the shell draws the cat
            // in its own island and this window paints nothing. It must
            // therefore take nothing either. An empty region removes it from hit
            // testing for the whole window manager, which no extended style
            // does; the WebView2 input window is a separate top-level window and
            // needs the same treatment.
            if (PetHost.Hosted && !_room)
            {
                if (!_rgnInstalled || _rgnKey != HostedEmptyKey)
                {
                    SetWindowRgn(_hwnd, CreateRectRgn(0, 0, 0, 0), true);
                    foreach (var h in FindWebViewWindows())
                        SetWindowRgn(h, CreateRectRgn(0, 0, 0, 0), true);

                    _rgnTargets.Clear();
                    _rgnInstalled = true;
                    _rgnKey = HostedEmptyKey;
                }
                return;
            }

            // Standalone: strip and panel are exactly the page, so the whole
            // window is the page and no region is installed.
            if (!PetHost.Hosted)
            {
                if (_rgnInstalled)
                {
                    SetWindowRgn(_hwnd, IntPtr.Zero, true);
                    foreach (var h in _rgnTargets) SetWindowRgn(h, IntPtr.Zero, true);
                    _rgnTargets.Clear();
                    _rgnInstalled = false;
                    _rgnKey = "";
                }
                return;
            }

            // Hosted room: falls through. The window is 720x320 so the page has
            // room to draw the expanded island in, and the region keeps every
            // transparent pixel around it on the desktop instead of swallowing
            // the click.
        }

        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (scale <= 0) scale = 1;

        // The published boxes are the cat's interaction bounds, not its ink,
        // and a region clips painting as well as hit testing. The cat's
        // margins are asymmetric because everything it draws outside its box
        // is above it: the ears, the speech bubble and the hearts all rise
        // from the head, while the sides only need to clear the tail and the
        // shadow. Overpadding the sides would swallow desktop clicks next to
        // the cat, so they stay tight.
        //
        // The island is the other rect and needs none of that: it paints
        // inside its own rounded box, so it gets a couple of DIPs for the
        // antialiased edge and nothing more. A tall top margin there would
        // put a dead strip under the notch.
        const double padSide   = 26;
        const double padTop    = 76;
        const double padBottom = 22;

        const double islandPadSide   = 10;
        const double islandPadTop    = 6;
        const double islandPadBottom = 10;

        // A bubble box arrives already sized to its ink, so it needs only
        // enough margin to keep the antialiased edge and the drop shadow.
        const double popPad = 3;

        var boxes = new List<(int L, int T, int R, int B)>();
        var cuts  = new List<(int L, int T, int R, int B)>();
        var key = new System.Text.StringBuilder();

        for (int i = 0; i < _hitRects.Count; i++)
        {
            var r = _hitRects[i];
            var kind = i < _hitKinds.Count ? _hitKinds[i] : "";

            // Hosted and roaming, the notch is the shell's: its pill paints the
            // cat's numbers there. The page's own island would lay its capsule
            // over that pill, so the island is left out of the region while the
            // cat is loose. What this window keeps is the cat itself.
            //
            // Leaving it out is not enough on the way home: the cat's box
            // carries a 76px top pad for its bubble, and as it docks that pad
            // overlaps the pill, letting the page's island backing composite
            // as a black rectangle over the shell capsule for a few hundred
            // ms. Subtract the island box from the union instead, so the pad
            // region over the pill never paints at all.
            if (PetHost.Hosted && _roam && kind == "island")
            {
                int cl  = (int)Math.Floor((r.Left   - islandPadSide)   * scale);
                int ct  = (int)Math.Floor((r.Top    - islandPadTop)    * scale);
                int cr  = (int)Math.Ceiling((r.Right  + islandPadSide)   * scale);
                int cb  = (int)Math.Ceiling((r.Bottom + islandPadBottom) * scale);
                cuts.Add((cl, ct, cr, cb));
                key.Append('!').Append(cl).Append(',').Append(ct).Append(',')
                   .Append(cr).Append(',').Append(cb).Append(';');
                continue;
            }

            if (r.Width <= 0 || r.Height <= 0) continue;

            // Screen-sized drag sentinel. The page publishes it so pointer
            // moves keep arriving while the cat is carried; if the release
            // lands outside the page the page never clears it, and a
            // full-screen region would swallow every desktop click for good.
            // Honour it only while the button is actually held.
            if (r.Width > 1000 && r.Left < 0 && !_leftDown) continue;

            double side;
            double top;
            double bottom;

            if (kind == "pop")
            {
                side = top = bottom = popPad;
            }
            else
            {
                // The island is flush with the top of the window and the page
                // centres it, so both are exact by construction and cannot be
                // confused with the cat, which is free to stand anywhere.
                var island = r.Top <= 0.5 &&
                             Math.Abs(r.Left + r.Width / 2 - Width / 2) < 1.5;

                side   = island ? islandPadSide   : padSide;
                top    = island ? islandPadTop    : padTop;
                bottom = island ? islandPadBottom : padBottom;
            }

            int l  = (int)Math.Floor((r.Left   - side) * scale);
            int t  = (int)Math.Floor((r.Top    - top) * scale);
            int rr = (int)Math.Ceiling((r.Right  + side) * scale);
            int bb = (int)Math.Ceiling((r.Bottom + bottom) * scale);

            key.Append(l).Append(',').Append(t).Append(',')
               .Append(rr).Append(',').Append(bb).Append(';');

            boxes.Add((l, t, rr, bb));
        }

        var next = key.ToString();

        // WebView2 keeps its input surface in its own top-level window inside
        // the msedgewebview2 process, and that window — not the WPF host — is
        // what WindowFromPoint returns. It is recreated across reloads, so the
        // target set is re-resolved on every pass rather than cached once.
        var targets = FindWebViewWindows();
        var targetsKey = string.Join(",", targets.Select(h => h.ToInt64().ToString("x")));

        if (_rgnInstalled && next == _rgnKey && targetsKey == _rgnTargetsKey)
        {
            return;
        }

        ApplyRegion(_hwnd, boxes, cuts, 0, 0);

        var hostRect = new RECT();
        GetWindowRect(_hwnd, out hostRect);

        _rgnTargets.Clear();
        foreach (var h in targets)
        {
            var wr = new RECT();
            GetWindowRect(h, out wr);
            // Region coordinates are relative to each window's own origin.
            ApplyRegion(h, boxes, cuts, hostRect.Left - wr.Left, hostRect.Top - wr.Top);
            _rgnTargets.Add(h);
        }

        _rgnInstalled = true;
        _rgnKey = next;
        _rgnTargetsKey = targetsKey;
    }

    private static void ApplyRegion(IntPtr hwnd,
                                    List<(int L, int T, int R, int B)> boxes,
                                    List<(int L, int T, int R, int B)> cuts,
                                    int dx, int dy)
    {
        IntPtr union = IntPtr.Zero;

        foreach (var b in boxes)
        {
            var part = CreateRectRgn(b.L + dx, b.T + dy, b.R + dx, b.B + dy);
            if (part == IntPtr.Zero) continue;

            if (union == IntPtr.Zero)
            {
                union = part;
            }
            else
            {
                CombineRgn(union, union, part, RGN_OR);
                DeleteObject(part);
            }
        }

        if (union == IntPtr.Zero)
        {
            // Nothing published: the cat is home and the page has nothing on
            // screen. An empty region makes the window invisible to the mouse
            // and to the eye, which is the correct state.
            union = CreateRectRgn(0, 0, 0, 0);
        }
        else
        {
            foreach (var c in cuts)
            {
                var part = CreateRectRgn(c.L + dx, c.T + dy, c.R + dx, c.B + dy);
                if (part == IntPtr.Zero) continue;
                CombineRgn(union, union, part, RGN_DIFF);
                DeleteObject(part);
            }
        }

        // SetWindowRgn takes ownership of the region; do not free it here.
        SetWindowRgn(hwnd, union, true);
    }

    /// <summary>
    /// Top-level WebView2 input windows belonging to this pet window: same
    /// title, Chrome_WidgetWin class, and a different process (msedgewebview2)
    /// from ours.
    /// </summary>
    private List<IntPtr> FindWebViewWindows()
    {
        var found = new List<IntPtr>();
        var title = Title;
        uint ownPid = (uint)Environment.ProcessId;

        EnumWindows((h, _) =>
        {
            var cls = new System.Text.StringBuilder(64);
            if (GetClassNameW(h, cls, 64) <= 0) return true;
            if (!cls.ToString().StartsWith("Chrome_WidgetWin", StringComparison.Ordinal))
                return true;

            var txt = new System.Text.StringBuilder(256);
            if (GetWindowTextW(h, txt, 256) <= 0) return true;
            if (txt.ToString() != title) return true;

            GetWindowThreadProcessId(h, out uint pid);
            if (pid == ownPid) return true;

            found.Add(h);
            return true;
        }, IntPtr.Zero);

        return found;
    }

    public void PlaceAt(double x, double y, double w, double h)
    {
        if (!_roam) FadeNow();
        FadeForResize(w > 0 ? w : Width, h > 0 ? h : Height);
        if (w > 0) Width  = w;
        if (h > 0) Height = h;
        Left = x;
        Top  = y;

        _roam = true;
        UpdateWindowRegion();
        SyncBadge();
    }

    // ---------------------------------------------------------------- room

    /// <summary>The tray's Open item has been picked: the room may open now.</summary>
    public bool RoomIntent => _roomIntent;

    /// <summary>True while the hosted room is on screen.</summary>
    public bool RoomOpen => _room;

    public void BeginRoomIntent()
    {
        // No notch while the cat is away: the click is a no-op until it returns.
        if (PetBridge.CatOut)
        {
            Trace.WriteLine("[room] ignored, cat is out");
            return;
        }

        _roomIntent = true;
        _roomIntentAt = Environment.TickCount64;
        Trace.WriteLine("[room] intent");

        // If the page is already showing the expanded room — the common case
        // after a dismissal, since the page keeps its own state — it will not
        // ask for "panel" again. The intent is enough to bring the window back.
        TryOpenRoom();
    }

    /// <summary>
    /// Put the room away. The page keeps its own state; the window goes back to
    /// the strip, which hosted is an empty region, so nothing paints and nothing
    /// is clickable until the room is asked for again.
    /// </summary>
    public void CloseRoom()
    {
        if (!PetHost.Hosted) return;

        if (_room) { Trace.WriteLine("[room] dismissed"); FadeNow(); }

        _roomIntent = false;
        _room = false;
        ResizeCentered(184, 24);
        UpdateWindowRegion();
    }

    /// <summary>
    /// Ask the hosted window to open the room if the page is showing it. The
    /// page renders the compact pill and the expanded room at the same window
    /// mode, so the decision is made on the geometry it publishes, not on the
    /// mode string.
    /// </summary>
    public void TryOpenRoom() => SyncHostedRoom();

    /// <summary>
    /// Open the room. Hosted, the notch stays NotchPixel's: the room drops in
    /// below the pill, sized to the page's own panel, so the pet's whole
    /// interface — room, coins, wardrobe, pomodoro, album entry points — is
    /// reachable without a second island.
    /// </summary>
    public void ShowRoom()
    {
        var area = Screens.CurrentWorkArea(this) ?? SystemParameters.WorkArea;

        FadeForResize(720, 320);
        if (PetHost.Hosted)
        {
            // Already the full work area (see ResizeCentered): opening the
            // room is a region change, not a resize.
            FadeNow();
            Width = area.Width; Height = area.Height; Left = area.Left; Top = area.Top;
        }
        else
        {
            Width  = 720;
            Height = 320;
            Left   = Math.Round(area.Left + (area.Width - Width) / 2);
            Top    = Math.Round(area.Top + NotchGap);
        }

        _roam = false;
        _room = true;
        _roomOpenedAt = Environment.TickCount64;

        Trace.WriteLine($"[room] open {Left},{Top} {Width}x{Height}");
        UpdateWindowRegion();
        SyncBadge();

        // The room is a popover: a click anywhere else dismisses it, and that
        // dismiss is a Deactivated. The click that asks for the room landed on
        // the cat target, so the room has to take activation itself or nothing
        // outside it will ever close it.
        if (!IsActive) Activate();
    }

    /// <summary>The page went home to the pill: hosted, that is the shell's notch alone.</summary>
    public void HideRoom()
    {
        _roomIntent = false;

        if (_room) { Trace.WriteLine("[room] close"); FadeNow(); }

        _room = false;
        ResizeCentered(184, 24);
    }

    /// <summary>
    /// Keep the hosted window honest about the page's own view.
    ///
    /// The page asks for "panel" for the compact pill as well as the expanded
    /// room, and its hover FSM asks for the pill whenever the pointer touches
    /// the top of the screen — which hosted would paint a second notch over
    /// NotchPixel's. So the window only grows when the page is really drawing
    /// the expanded room and something asked for it: the tray's Open, or
    /// first-run onboarding, which is the only surface a new install has.
    /// </summary>
    private void SyncHostedRoom()
    {
        if (!PetHost.Hosted) return;

        // The room is the notch's own surface. While the cat is out on the
        // desktop there is no notch to grow, so the room is taken down instead
        // of being kept warm for a click that should do nothing.
        //
        // No resize here: roaming owns the window geometry (the page asks for
        // "full" and the window covers the monitor), so shrinking it back to
        // the strip would clip the cat off the desktop.
        if (PetBridge.CatOut)
        {
            if (_room || _roomIntent)
            {
                Trace.WriteLine("[room] out, closed");
                _room = false;
                _roomIntent = false;
            }

            return;
        }

        // The click that asks for the room is also the click that puts the
        // shell's icon row away, so the page's own box is still the compact
        // pill on the first pass. Give it the settle window to publish the
        // room's box instead of dropping the ask on that first look.
        const long settleMs = 1500;

        // First run: a fresh install has no saved cat, so onboarding is the
        // only surface a new user has and the room grows for it without an
        // ask. After that, the page drawing the expanded room IS the ask —
        // a pill click, a tray Open, the badge — because hosted the page
        // only reaches expanded through fsm.open(), which nothing calls on
        // its own. Collapsing is the page's mouseLeft/close path reporting
        // the compact pill again, and the window follows it down.
        bool onboarding = !Bridge.Onboarded;

        if (!IslandExpanded())
        {
            if (!_room && _roomIntent && Environment.TickCount64 - _roomIntentAt < settleMs) return;

            if (!_room) return;

            Trace.WriteLine("[room] collapsed");
            _room = false;
            _roomIntent = false;
            ResizeCentered(184, 24);
            return;
        }

        if (_room) return;

        if (_roomIntent || onboarding) _roomIntentAt = Environment.TickCount64;
        ShowRoom();
    }

    /// <summary>True when the published island box is the expanded room rather than the
    /// compact pill. The page publishes it on every geometry change, including
    /// the open/close animation, so this tracks the page exactly.
    /// </summary>
    private bool IslandExpanded()
    {
        for (int i = 0; i < _hitRects.Count && i < _hitKinds.Count; i++)
            if (_hitKinds[i] == "island")
                return _hitRects[i].Height > ExpandedIslandHeight;

        return false;
    }

    /// <summary>
    /// Keep the notch badge in step with the pet. The target exists only while
    /// the shell is drawing the cat in its expanded icon row, which is when the
    /// drawn slot is on screen.
    /// </summary>
    private void SyncBadge()
    {
        if (_badge is null) return;

        // The cat is only on screen while the shell is drawing its expanded
        // row: the target follows the drawn slot and is live for exactly those
        // frames. Collapsed, the pill is the shell's own business. The target
        // stays live while the room is open too — the click toggles it shut.
        // PET_BADGE_ALWAYS keeps it up regardless, for geometry testing.
        bool live = PetHost.Hosted && IsLoaded &&
                    (NotchBadge.RowVisible || _badgeAlways);

        if (live)
        {
            _badge.PlaceOverSlot(PetBridge.OffsetX, PetBridge.SlotCentreY, PetBridge.IconSize);

            // Remember the slot in pet-window coordinates so Pump's
            // click-away can tell a badge toggle apart from a dismiss.
            _badgeLocal = new Rect(_badge.Left - Left, _badge.Top - Top, _badge.Width, _badge.Height);
        }

        _badge.SetWanted(live);
    }

    /// <summary>
    /// Resize and re-anchor to the top-centre of the work area the island is
    /// already on. Falls back to the primary work area before the first show.
    /// </summary>
    public void ResizeCentered(double w, double h)
    {
        if (PetHost.Hosted)
        {
            // Hosted the window never resizes: it is the full work area from
            // the start and the window region decides what of it is visible
            // (empty at home, the room's box when up, the cat's box roaming).
            // Resizing between strip and full on every out/home cycle was the
            // transition glitch -- the composition surface reallocated,
            // flashed black over the pill and stretched the cat sprite
            // across the old/new bounds for several frames.
            var area = Screens.CurrentWorkArea(this) ?? SystemParameters.WorkArea;
            if (_roam) FadeNow();
            FadeForResize(area.Width, area.Height);
            Width = area.Width; Height = area.Height; Left = area.Left; Top = area.Top;
            _roam = false;
            UpdateWindowRegion();
            SyncBadge();
            return;
        }

        FadeForResize(w, h);
        Width  = w;
        Height = h;

        PlaceTopCenteredOn(Screens.CurrentWorkArea(this) ?? SystemParameters.WorkArea);

        _roam = false;
        UpdateWindowRegion();
        SyncBadge();
    }

    // A size change reallocates the WebView2 composition surface, and for a
    // few frames that presents as a black box over the shell's pill and the
    // cat sprite stretched across the old/new bounds -- the out/home
    // transition glitch. Fade the surface out across the resize instead:
    // the shell pill stays visible underneath throughout, and the pet
    // surface returns once the new size has settled.
    private void FadeForResize(double w, double h)
    {
        if (Math.Abs(Width - w) <= 2 && Math.Abs(Height - h) <= 2) return;

        FadeNow();
    }

    // Mode flips (out/home, room up/down) change the region while the shell's
    // pill morphs underneath: for a few frames the stale region lets the
    // page's black strip show above the shell capsule. Fading across the
    // flip hides that lag instead of presenting it.
    private void FadeNow()
    {
        Opacity = 0;
        _blankUntil = Environment.TickCount64 + 650;
        if (_hwnd != IntPtr.Zero) BlankRegions();
        _fadeTimer.Stop();
        _fadeTimer.Interval = TimeSpan.FromMilliseconds(650);
        _fadeTimer.Start();
    }

    private void BlankRegions()
    {
        if (_hwnd == IntPtr.Zero) return;

        SetWindowRgn(_hwnd, CreateRectRgn(0, 0, 0, 0), true);
        foreach (var h in FindWebViewWindows())
            SetWindowRgn(h, CreateRectRgn(0, 0, 0, 0), true);

        _rgnTargets.Clear();
        _rgnInstalled = false;
        _rgnKey = "";
        _rgnTargetsKey = "";
        _blanked = true;
    }

    private void OnResizeFadeTick(object? sender, EventArgs e)
    {
        _fadeTimer.Stop();
        Opacity = 1;
        if (_hwnd != IntPtr.Zero) UpdateWindowRegion();
    }

    /// <summary>
    /// Anchor the current size to the top-centre of an arbitrary work area (in
    /// DIPs). Used by <c>reposition</c> and <c>set_screen</c>, which can target a
    /// monitor other than the primary.
    /// </summary>
    public void PlaceTopCenteredOn(Rect area)
    {
        // The page centres the island inside the window itself, so the window
        // only has to be centred on the monitor's width.
        Left = Math.Round(area.Left + (area.Width - Width) / 2);
        Top  = Math.Round(area.Top);

        SyncBadge();
    }

    public uint IdleSeconds()
    {
        var li = new LASTINPUTINFO
        {
            cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>()
        };

        if (!GetLastInputInfo(ref li)) return 0;

        var elapsed = Environment.TickCount64 - li.dwTime;
        return elapsed <= 0 ? 0u : (uint)(elapsed / 1000);
    }

    /// <summary>Push a JSON message into the page. Safe from any thread.</summary>
    public void Post(string json)
    {
        if (!_ready) return;

        Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
        {
            try { Web.CoreWebView2?.PostWebMessageAsJson(json); }
            catch (Exception) { /* window tearing down */ }
        });
    }
}
