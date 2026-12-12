<div align="center">

<img src="wwwroot/icon.png" width="128" alt="Miso">

# Miso

**A small cat that lives at the top of your screen.**

He sits in the notch, naps while you work, gets hungry, and walks around your
desktop when you let him out.

[![Latest release](https://img.shields.io/github/v/release/venudinesh/miso-pet?label=download&color=brightgreen)](https://github.com/venudinesh/miso-pet/releases/latest)
[![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4)](#install)
[![License](https://img.shields.io/badge/license-MIT-blue)](LICENSE)
[![Refork by Mello.x](https://img.shields.io/badge/refork-Mello.x-ff69b4)](#credits)

</div>

---

## What is this?

Miso is a cat for the [NotchPixel] bar — the thin strip that replaces the
Windows taskbar with a notch at the top of the screen, the same idea as the one
on newer MacBooks.

He is not a floating window and not a second app you have to launch or close. He
lives *inside* NotchPixel: one icon in the notch, one entry in Task Manager, one
thing called Miso in your Start menu. Quit it and he is gone with it.

Nothing about your desktop changes while he is around. Your files, your windows,
your clicks — all normal. The only pixels he claims are the ones he is actually
drawn on.

[NotchPixel]: https://github.com/venudinesh/miso-pet#requirements

## What he does

| | |
| --- | --- |
| 🐾 **Lives in the notch** | One extra icon in the notch's icon row, animated as he walks, sits and sleeps. |
| 🏠 **Has a room** | Click his icon and a little room opens: feed him, pet him, play, check how he is doing. Click anywhere else and it closes. |
| 🚶 **Can go outside** | Let him out and he walks your screen, sits on the edges of windows, and comes back when you call him. Your desktop stays fully clickable while he is out. |
| 🌙 **Sleeps on a schedule** | He naps when you are away and yawns when you come back. |
| 📈 **Has needs** | Hunger, joy, energy and health tick along on their own and are saved between sessions. |
| 🕐 **Extras** | A focus timer, a photo album, music detection, and a small live download/upload readout in the notch. |

Nothing is stored online. No account, no telemetry, no installer that downloads
more of itself later. The whole thing is one file.

## Install

1. **Download the setup** — [latest release](https://github.com/venudinesh/miso-pet/releases/latest) →
   `Miso-Setup-<version>-win-x64.exe`
2. **Run it.** Windows may ask for administrator rights, because the default
   folder is inside Program Files. That is normal.
3. **Press Install.** It installs NotchPixel and the cat together, adds a
   shortcut, and starts it.

That is all. The cat appears in the notch, at the top of your screen.

> **If Windows shows a blue "Windows protected your PC" screen**, click
> *More info* → *Run anyway*. The setup is not code-signed yet, which is the
> only reason that screen appears.

**First time in the notch?** Click the little chevron at the right-hand end of
the bar. The icon row opens, and the cat is the last icon in it.

## Using him

| Do this | What happens |
| --- | --- |
| Click his icon in the notch row | Opens his room |
| Click anywhere outside the room | Room closes |
| Plate button, top-right of the room | Feeds him |
| Coin field beside his coins in the room | Type an amount, Enter or Set |
| Click the cat in the room | He purrs |
| Drag the cat around the room | He gets picked up, and drops with a little weight |
| Gear icon | Settings — Cat (click his name to edit it), Desktop (Quit Miso lives here), Sound (Play/Pause music button), Island, About |
| Settings → Sound | Play/Pause music button; there is no live-weather setting any more |
| Let him out from the room or the tray | He walks the desktop |
| Tray icon → menu | Room, let him out, focus timer, album, music, settings, quit |
| Double-click the tray icon | Opens / closes the room |
| Settings → About → Quit | Closes the cat. NotchPixel itself stays open. |

**Start with Windows** is off by default. Turn it on in Settings and he will be
waiting for you at login.

## Uninstall

**Apps & features → Miso → Uninstall.** Or open
`<install folder>\Pet\Uninstall Miso.exe`.

Everything the setup put there goes away: the cat, the patched notch, the
shortcuts, the login entry — and the taskbar comes back. If the setup also
installed NotchPixel for you, NotchPixel goes too. A NotchPixel you already had
stays exactly where it is.

Your cat's save file lives in `%LOCALAPPDATA%\Miso\`. Uninstall leaves it alone,
so a reinstall picks up where you left off. Delete that folder for a fresh cat.

## Something looks wrong?

**The cat is not in the notch.** Close NotchPixel and open it again from the
shortcut. If NotchPixel was already running when you installed, the cat only
appears the next time it starts.

**Nothing appears at all.** Open `%LOCALAPPDATA%\Miso\host.log`. If it is not
there, the cat never started: reinstall, and do not launch `NotchPixel.exe`
directly — use the shortcut or `Miso.exe`.

**NotchPixel closes a second after it opens.** Antivirus may be holding the
patched file. Add the NotchPixel folder to your antivirus exclusions, then run
the setup again.

**A virus warning appeared after installing.** Read the path Windows names before
doing anything. The setup only writes into the folder you chose, plus
`%LOCALAPPDATA%\Miso` and one login entry. To put the cat in the notch it patches
`NotchPixel.dll` and keeps the untouched copy as `NotchPixel.dll.orig`, and some
scanners dislike any program that rewrites a file on disk. If the warning names
something *outside* the NotchPixel folder, it is not this. `Get-MpThreatDetection`
in PowerShell lists the exact path of every detection.

**He stopped following the cursor.** That is on purpose. He only follows now and
then, otherwise he would be in the way all day.

---

# For developers

Everything below is about building the thing, not using it.

## Requirements

- Windows 10 1809+ or Windows 11, x64
- The [.NET 10 SDK](https://dotnet.microsoft.com/download)
- A NotchPixel folder to add the cat to — the setup can also carry one

No npm, no bundler, no extra package feed.

## Build

```powershell
.\build.ps1                                        # everything
.\build.ps1 -Clean                                 # wipe bin\, obj\, dist\ first
.\build.ps1 -Standalone                            # also the standalone pet exe
.\build.ps1 -Shell D:\NotchPixel                   # carry that NotchPixel in the setup
```

`build.ps1` runs five builds in dependency order and stages each result into
`dist\`:

| Step | Project | Ends up in `dist\` as |
|---|---|---|
| pet library | `core\Miso.Core.csproj` | `Miso.Core.dll` |
| startup hook | `hook\Miso.Hook.csproj` | `Miso.Hook.dll` |
| shell patcher | `shell\Miso.ShellPatch.csproj` | `Miso.ShellPatch.exe` |
| launcher | `launcher\Miso.Launcher.csproj` | `Miso.exe` |
| setup wizard | `setup\Miso.Setup.csproj` | `Miso Setup.exe` |
| page | `wwwroot\` | `wwwroot\` |

The patcher and the launcher are published self-contained for `win-x64`, so the
machine that runs them needs no .NET install of its own. The wizard is published
single-file. `-Standalone` additionally publishes the WPF window in `src\`
(`Miso.Standalone.csproj`) into `dist\standalone\`; that is a development build —
the shipped app is Miso: NotchPixel with the cat inside it.

The setup is then assembled: `build.ps1` zips the staged payload into
`setup\payload.zip`, and with `-Shell` it also zips that NotchPixel folder into
`setup\shell.zip` — minus `NotchPixel.dll.orig`, the cat's own files and its
`Pet\` folder, so a bundle taken from an already-patched install never carries
the patch. Both zips are embedded in the wizard as resources and deleted again,
so they never sit in the repo.

Without `-Shell` the setup only adds the cat to a NotchPixel that is already
there; with it, the same file installs the shell too and the wizard accepts an
empty folder. When `-Shell` is omitted, `build.ps1` looks for
`..\NotchPixel_patched`, then `%LOCALAPPDATA%\Programs\NotchPixel`, then
`C:\Program Files\NotchPixel`, then `C:\Program Files (x86)\NotchPixel`.

`dist\` holds `Miso Setup.exe` (the one file to hand out), the same payload loose
for anyone who prefers scripts, and `install.ps1` / `uninstall.ps1` / `README.md`.

## Scripted install

```powershell
$exe = ".\Miso Setup.exe"

# silent
& $exe /silent /dir:"D:\Apps\NotchPixel" /nolaunch /nostartmenu /nodesktop

# silent uninstall, with the save file
& $exe /uninstall /silent /data /dir:"D:\Apps\NotchPixel"
```

| flag | meaning |
|---|---|
| `/dir:<path>` | install folder; defaults to the detected NotchPixel, else `C:\Program Files (x86)\NotchPixel` |
| `/silent` | no window |
| `/log:<file>` | write what a silent run did — the only way to see an elevated pass |
| `/desktop` / `/nodesktop` | desktop shortcut, on by default |
| `/startmenu` / `/nostartmenu` | Start menu shortcut, on by default |
| `/launch` / `/nolaunch` | start NotchPixel when the install finishes |
| `/close` / `/noclose` | close a running NotchPixel first, on by default |
| `/uninstall` | run as the uninstaller |
| `/data` | with `/uninstall`, also delete `%LOCALAPPDATA%\Miso` |

The setup detects a folder a standard user cannot write — Program Files, which is
the default — and runs itself once more with administrator rights. There is one
install and one folder; it never grows a second copy of the shell somewhere else.
A folder with no `NotchPixel.exe` is where the shell goes when the setup carries
one; a folder with somebody else's files in it is refused.

`install.ps1` does the same job from a `dist\` folder that already has the
payload next to `NotchPixel.exe`:

```powershell
.\install.ps1                                  # target = the folder the script is in
.\install.ps1 -Target "D:\Apps\NotchPixel"     # target = an existing NotchPixel folder
```

## What lands in the install folder

```
Miso.exe             launcher; sets DOTNET_STARTUP_HOOKS for one child
Miso.Hook.dll        startup hook, hosts the cat inside the shell
Miso.Core.dll        the cat itself
Miso.ShellPatch.exe  patches the shell DLL: row slot, pill face, traffic, room
wwwroot\             the frontend
NotchPixel.dll.orig  the untouched shell DLL, kept for uninstall
Pet\Uninstall Miso.exe
```

The patcher keeps the untouched DLL as `NotchPixel.dll.orig`, so installs never
stack and an uninstall is a file copy back. Installing again re-patches from the
original every time. It also writes two keys into
`%APPDATA%\NotchPixel\settings.json`: `IdleShows = pet` and `IdlePet = cat`,
which is what puts the cat's face in the collapsed pill.

Uninstall is scoped: it removes the login entry, the Apps & features row and the
shortcuts only when they actually belong to the folder being uninstalled, so one
install cannot take another's away. Upgrading from 0.1.x (when the product was
called NotchPixel Pet) clears the old files, keys and shortcuts on the way in.

## Layout

```
core\                     Miso.Core — the cat itself, as a library
src\                      every source file the library compiles
  App.xaml(.cs)           standalone startup: mutex, trace listener, dispatcher
  PetHost.cs              host abstraction: hosted flag, data folder, exit, tray
  PetBridge.cs            the cat sprite + row geometry, called from the shell
  PetWindow.xaml(.cs)     the window; hit testing, placement, resize, modes
  Bridge.cs               the 27 commands, event emit, island_call forwarding
  Bus.cs                  native -> page event broadcast
  Windows.cs              cached secondary windows (settings, album)
  AuxWindow.cs            opaque secondary window host
  Tray.cs                 Shell_NotifyIcon tray icon + popup menu
  Screens.cs              monitor enumeration and placement
  Desktop.cs              window scan, foreground window, perches
  Media.cs                WinRT SMTC media detection
  Store.cs                JSON store with patch / wipe semantics
  WebEnv.cs               one shared WebView2 environment, stale-cache sweep
  app.ico, app.manifest
hook\                     Miso.Hook — the startup hook
  StartupHook.cs          process guards, ALC resolver, STA thread, dispatcher
launcher\                 Miso.exe — sets the hook var on one child
wwwroot\                  the frontend
tools\                    make-icon.ps1, probes
build.ps1                 builds all of it, stages dist\
setup\                    Miso Setup — the wizard and the uninstaller
install.ps1               drops the payload into a NotchPixel folder
uninstall.ps1             removes it and hands the notch back
```

## How the cat gets inside the notch

Miso keeps the original Tamanotch web frontend and replaces its Rust host with a
WPF + WebView2 host that answers the exact Tauri IPC contract the page expects.
Nothing in `wwwroot/` was rewritten; a single shim, `wwwroot/bridge.js`, installs
`window.__TAURI_INTERNALS__` and `window.__TAURI_EVENT_PLUGIN_INTERNALS__` before
the page boots, so the bundle talks to the native host through the same
`invoke` / `listen` API it was compiled against. Verified against the shipped
bundle: 27 commands, 8 events, 31 `island_call` methods, 25 store keys.

The host runs in one of two shapes, from one codebase:

| Shape | Host | Tray | Exit closes |
| --- | --- | --- | --- |
| hosted | `Miso.Hook.dll` loaded into `NotchPixel.exe` | "Miso", the cat's way in | the cat only |
| standalone | `Miso.exe` (development build) | "Miso" | the pet process |

Hosted, the cat draws no notch of its own. NotchPixel's notch carries him in two
places, and both are the cat: one extra slot in the shell's expanded icon row,
and the shell's idle pill face, whose renderer the patcher wires to
`PetBridge.DrawPillFace`. Clicking the row slot sends him out and opens the room;
the room closes on any click outside it. The pet window stays in its 184×24 strip
with an empty window region: it paints nothing and takes no clicks. It only grows
when the cat is let out, and then it is the full-desktop roam surface.

The same paint pass carries a live traffic readout. The patcher appends
`PetBridge.DrawTraffic` to the shell's taskbar painter and stretches the pill's
capsule rect by `PetBridge.TrafficWidth` first, so the readout sits inside the
pill's right-hand bay instead of hanging off its edge: `↓` down, `↑` up, both in
bytes per second. It is not a second window — it draws in the bar's own Skia
pass, so it inherits the bar's scale, position and auto-hide.

### The hook

`DOTNET_STARTUP_HOOKS` is read by the CLR before the host's `Main`, so the cat
never needs NotchPixel's binaries patched for that part. `Miso.exe` sets the
variable on exactly one child process and nothing else, then stays alive as the
launcher. The hook guards itself: it fires only when `Environment.ProcessPath` is
`NotchPixel`; it skips any launch with command-line arguments (the shell
relaunches itself as `NotchPixel.exe --nightlight-helper <pid>`, and that child
must not host a second cat); it fires once behind an `Interlocked` flag; it
stands down if a standalone pet already holds `Local\Miso`; it registers an
`AssemblyLoadContext.Default.Resolving` handler, because the self-contained
host's TPA list comes from `NotchPixel.deps.json` and does not name the cat's
assemblies; and it wraps everything in try/catch, so a hook failure leaves the
shell running.

The cat's window is created on an STA thread the hook owns, with its own
`Dispatcher`. `PetHost.Hosted` is true in that shape, which suppresses the tray
and routes shutdown through `PetHost.Exit()` — closing the cat and the thread,
never `Application.Current.Shutdown()`, which would take NotchPixel with it.

### Start with Windows

The login entry points at **`Miso.exe`**, never at `NotchPixel.exe`. Only the
launcher puts the hook in the child's environment, so an entry aimed at the shell
would log in to a notch without a cat. The launcher strips `--autostart` from the
child's command line (the shell reads arguments as helper modes) and passes it
through `MISO_AUTOSTART=1`. The setup carries an older entry over:

```
HKCU\Software\Microsoft\Windows\CurrentVersion\Run
    Miso    REG_SZ    "<folder>\Miso.exe" --autostart
```

The toggle writes that value and clears Explorer's own switch beside it, because
Task Manager and Settings write that blob rather than the value when a startup
app is turned off. Turning the toggle off — or uninstalling — removes both.

### Where data lives

```
%LOCALAPPDATA%\Miso\store.json                cat state, album, settings
%LOCALAPPDATA%\Miso\pet.log                   diagnostic trace
%LOCALAPPDATA%\Miso\host.log                  startup-hook trace (hosted only)
%LOCALAPPDATA%\Miso\launcher.log              launcher failures (hosted only)
%USERPROFILE%\Pictures\Tamanotch\             saved album photos
%APPDATA%\NotchPixel\settings.json            NotchPixel's own settings; IdleShows / IdlePet
HKCU\Software\Microsoft\Windows\CurrentVersion\Run   value "Miso" (start with Windows)
```

A 0.1.x install kept its save in `%LOCALAPPDATA%\NotchPixel\Pet\`; the first run
of 0.2.0 copies `store.json` across, so the cat keeps his stats.

## Architecture notes

### The three load-bearing decisions

**1. Composition control, not `WebView2`.**

`Microsoft.Web.WebView2.Wpf.WebView2` derives from `HwndHost`. It creates a real
child HWND, and the desktop composites that child as an opaque surface — every
transparent pixel in the page paints black, no matter what
`DefaultBackgroundColor` says. The window uses `WebView2CompositionControl`,
which visual-hosts the same content through DirectComposition inside the WPF
visual tree. Page alpha reaches the window surface, DWM composites the desktop
through it, and there is no child HWND to fight.

**2. Hit testing: a window region on the host *and* on WebView2's input window.**

The page publishes live interactive rectangles through `set_hit_rects` on every
animation frame. `PetWindow.UpdateWindowRegion()` turns them into a union of
`CreateRectRgn` rectangles — the island and the cat, each with its own padding —
and installs it with `SetWindowRgn`. Outside that region the window manager never
hit-tests this process, so the desktop below owns those pixels outright.

Three flags are not enough, and each one fails for its own reason:

- `WS_EX_TRANSPARENT` is a paint-ordering flag. The click still targets the
  window.
- `HTTRANSPARENT` from `WM_NCHITTEST` is only honoured while the hit test stays
  inside the owning thread. The desktop runs in `explorer.exe`.
- A region on the WPF host does not clip WebView2. WebView2 hosts its input in a
  **separate top-level window** (class `Chrome_WidgetWin_1`, titled after the
  host) owned by the `msedgewebview2` process, and that window is what
  `WindowFromPoint` returns. The same region is therefore mirrored onto every
  such window, translated by the offset between the two windows' screen origins,
  and re-resolved on a slow cadence because WebView2 recreates it.

The region is cleared (`SetWindowRgn(hwnd, IntPtr.Zero, true)`) on the host and on
each WebView2 window whenever the cat is not roaming, so strip and panel mode keep
a normal rectangular window. Hosted is the exception: there the window gets an
**empty** region instead, so it neither paints nor takes a click while
NotchPixel's notch is the one on screen.

The screen-sized drag sentinel the page publishes while the cat is carried is
honoured only while `VK_LBUTTON` is down. A release that lands off-window never
clears it, and a full-screen region would swallow the desktop for good.
`HitsAny` inflates each published rect by a few DIPs for the style toggle, which
stays as a second layer for the frame between two region updates.
`WS_EX_NOACTIVATE` and `WS_EX_TOOLWINDOW` keep the window out of focus and out of
Alt+Tab, so a roaming cat never steals keystrokes.

**3. The page owns the logic.**

`island_call` is a forwarder, not an implementation. When native code needs to act
on the cat — tray menu, media change, screen change — it emits an event or
forwards a method and lets the bundle's own state machine decide. There is no
duplicated cat logic on the native side.

### The cat in the icon row

The shell has no pet tab, so two pieces put the cat in its row and make him
clickable:

- **The drawing.** `Miso.ShellPatch` rewrites `u.ut::y(...)` — the tab-row
  renderer — with dnlib: it widens the row by one count, stops the icon loop one
  slot early, inserts `PetBridge.DrawCat(...)` before the divider, and shifts the
  divider and its trailing count one pitch so the new slot is not clipped. It
  keeps `NotchPixel.dll.orig` and re-patches from it, so installs never stack
  insertions; uninstall restores the original.
- **The click.** `NotchBadge` is a 22 DIP transparent window parked over the drawn
  slot. The shell's hit enum has no pet member, so the badge is the hit target: a
  click toggles `Tray.Open()`. Its `Background` alpha is 1, not fully transparent
  — a WPF layered window hit-tests per pixel, and a fully transparent pixel is
  click-through.

`PetBridge` publishes the drawn slot's offset from the row centre, the row's
mid-Y and the slot pitch, so the badge lands on the icon and nowhere else. The
row paints only while it is on screen, so `DrawCat` stamps the paint pass; the
target is live exactly while the newest pass is a row pass (with a 200 ms grace
window for the frame in between). `PET_BADGE_ALWAYS=1` pins the badge on for
geometry testing.

### Window modes

| Mode | Size |
| --- | --- |
| `strip` | 184 × 24 DIP, centred at the top |
| `panel` | 720 × 320 DIP, centred at the top (standalone default) |
| `full` | whole work area, needed when the cat roams |

Hosted, `strip` is the only mode below `full`: the notch belongs to the shell.
Sizes are device-independent pixels; the process is per-monitor-v2 aware, so on a
125% display they are multiplied by 1.25 at the device level.

## IPC contract

Commands (page → native):

```
boot                load_store          store_patch         store_wipe
set_window_mode     set_hit_rects       reposition          hide_window
quit_app            idle_seconds        show_settings       show_album
open_url            set_autostart       autostart_enabled   list_screens
set_screen          set_tray_state      keyboard_note       island_call
log_error           album_save_photo    album_photo         logs
desktop_info        desktop_scan        publish_status
```

Events (native → page):

```
cursor {x, y, drag}         tray (string)       window-shown
island-status (stream)      island-call {method, args}
screen-changed              store-patch {entries, wiped}     media {playing, track}
```

`bridge.js` is the only file that knows any of this. The bundle calls
`window.__TAURI_INTERNALS__.invoke(cmd, args)` and receives a promise; the shim
posts to `chrome.webview` and resolves on the reply.

## Troubleshooting (build and internals)

**The cat does not appear inside NotchPixel.** Check
`%LOCALAPPDATA%\Miso\host.log`. No file at all means the hook never loaded:
`DOTNET_STARTUP_HOOKS` was not set, or the launcher was not used. A
`FileNotFoundException` for `Miso.Core` means the ALC resolver did not run.

**NotchPixel exits immediately with `-532462766`.** That is `0xE0434352`, an
unhandled .NET exception in the hook. The hook is supposed to swallow its own
failures; check `launcher.log` for the exit code and `host.log` for the last line.

**A black rectangle behind the island.** The composition control was replaced by
plain `WebView2`. Put `WebView2CompositionControl` back in `PetWindow.xaml`.

**Clicks do nothing but the cat animates.** `set_hit_rects` is not arriving, so
the window is fully click-through. Check `pet.log` for `set_hit_rects` entries;
the page publishes them continuously while the island animates.

**The desktop becomes unclickable while the cat roams.** The region is not
installed, or it is installed on the host but not on WebView2's input window.
Both must hold:

- `UpdateWindowRegion()` ran with `_roam` true, so `_hitRects` is non-empty.
- `FindWebViewWindows()` found the `Chrome_WidgetWin_1` window titled after the
  pet. If it did not, WebView2 had not created it yet; the 30-tick resync in
  `Pump()` catches it a second later.

**The cat stops following the pointer.** That is intended. `boot` returns
`cursorPoll: true`, which turns off the page's own `followPageCursor()` path and
leaves the host `cursor` event as the only source. The bundle's own gates keep
following rare: distance under 300 px, cursor moved within 1.2 s, 90 s since the
last follow, plan weight 1, pounce cooldown 25 s.

**Window is invisible but the process runs.** `wwwroot` is missing beside the
exe. The app shows a message box and exits with code 2 in that case.

**Second standalone launch exits immediately.** Single instance. A mutex named
`Local\Miso` is held by the first process. The hosted cat does not take that
mutex, so a standalone cat and a hosted cat cannot both be up — whichever starts
second stands down.

**An edited frontend asset does not show up after a rebuild.** WebView2 keeps
`Cache`, `Code Cache`, `GPUCache` and `Service Worker` in
`%LOCALAPPDATA%\Miso\EBWebView` and serves the virtual host from them.
`WebEnv.DropStaleCache` deletes those four directories whenever the exe is newer
than `build.stamp` in the output folder, so a normal rebuild is enough.

**The tray shows the generic Windows icon.** `app.ico` is missing or the exe was
built without `ApplicationIcon`. Run `tools\make-icon.ps1` and rebuild.

---

## Credits

This project is a refork, and it would not exist without the work below.

### Thank you

**To the NotchPixel team** — thank you for building the bar this cat lives in. Miso exists because NotchPixel turned the top of the screen into a home, and this project is a fan-made companion that runs inside it. If you like the notch, [get NotchPixel](https://www.notchpixel.com): the real thing, by the people who made it.

**To Tamanotch and Luiz Mello** — thank you for the cat. Every pixel of Cutti, the rooms, the art, the sounds and the whole frontend in `wwwroot/` is your work, used here with gratitude and kept byte-identical. Miso is only a new Windows host wrapped around your pet.

| | |
| --- | --- |
| **Tamanotch** | The original cat, the room, the art, the sounds and the entire web frontend inside `wwwroot/`. All of that is the original author's work, kept byte-identical. Miso is a new host wrapped around it. |
| **Mello.x** | The refork itself: the Windows host, the click-through windowing, the startup hook, the notch integration, the installer and the release packaging. |
| **NotchPixel** | The bar the cat lives inside. |
| **Microsoft** | .NET, WPF, WebView2 and WebView2CompositionControl. |
| **SkiaSharp / Skia** | The rendering underneath NotchPixel, including the pass the cat's icon and readout are drawn into. |
| **dnlib** | The IL reader/writer the shell patcher uses. |
| **ManagedShell, NAudio, QRCoder, Vortice** | Pieces of NotchPixel that the cat draws beside. |

If any of the above has a licence or attribution requirement this file misses,
open an issue and it will be corrected.

## License

The **code in this repository** — `src\`, `core\`, `hook\`, `launcher\`, `shell\`,
`setup\`, `tools\` and `wwwroot\bridge.js` — is MIT licensed. See [LICENSE](LICENSE).

The **frontend assets** in `wwwroot/` are not covered by that licence. They are
the original Tamanotch frontend, reproduced byte-identical, and copyright in them
belongs to their original author. `NOTICE.md` lists exactly what is original and
what was added. The same goes for `src/app.ico`, which is resampled from the
original icon.

If you fork this, keep `NOTICE.md` with it.

---

<div align="center">

**Refork by Mello.x**

<sub>Not associated with the original Tamanotch author, or with NotchPixel.
Made for Windows because the cat deserved a notch on this side of the fence.</sub>

</div>
