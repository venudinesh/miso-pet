<div align="center">

# Miso

**Taskbar traffic monitor and the orange tabby cat for Miso.**

[![Latest release](https://img.shields.io/github/v/release/venudinesh/miso-pet?label=download&color=brightgreen)](https://github.com/venudinesh/miso-pet/releases/latest)

</div>

## What this is

A patcher and setup wizard for the Miso desktop app (Microsoft Store build
`KOREINDUSTRIES.Miso` 0.5.136.0, x64). The installer copies a Miso folder to
`%LOCALAPPDATA%\Programs\Miso`, applies the bytecode patches, registers an
uninstaller, and starts the app.

Additions in 1.1.1:

- **Idle cat on first run** — fresh profiles seed the idle face as `pet`, so
  the orange tabby appears on the resting pill immediately.
- **One-time default migration** — earlier profiles carrying the stock
  `"IdleShows": "empty"` are flipped to `pet` once at install; an explicit
  choice made later is preserved.

Additions in 1.1.0:

- **Taskbar traffic readout** with visible units (`B/s`, `KB/s`, `MB/s`,
  `Mbps`) next to the taskbar pill. The pill keeps CPU, GPU and RAM; the old
  network line is suppressed.
- **Traffic settings** persisted in `%APPDATA%\Miso\traffic-settings.json` and
  exposed in Miso's Settings window. All eight options are live:
  `SwapOrder`, `ShortMode`, `HideUnit`, `SpaceBetween`, `HidePercent`,
  `MemoryMode`, `SelectedLuid`, `IntervalMs`.
- **Idle cat restored** in the pill: orange tabby body, white muzzle, chest and
  paws, pink inner ears, dark eyes on look frames, sleep Zzz, and the full
  walk/sit/look/sleep cycle driving the animation.
- Dog and bunny pets keep Miso's original monochrome rendering.

## Build

Requirements: Windows x64, .NET 10 SDK, and an unmodified Miso app folder at
`Miso_app\` (copy it from the Store install or keep an extracted copy there).

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Bundle
```

Output: `dist\MisoSetup.exe` (self-contained setup with bundled payload).

Run the traffic hook assertions:

```powershell
dotnet run --project .\tools\traffic-probe\TrafficProbe.csproj -c Release
```

## Install

Interactive: run `MisoSetup.exe`.

Silent:

```powershell
.\MisoSetup.exe /S /dest "$env:LOCALAPPDATA\Programs\Miso" /nolaunch /force
```

The source folder defaults to a bundled copy; pass `/source <folder>` to use an
existing Miso app folder.

## Layout

- `traffic/` — `Miso.Traffic.dll`: settings model, taskbar traffic hooks,
  formatting, and cat palette.
- `shared/Patcher.cs` — Cecil patch definitions and IL rewriters.
- `patch/` — command-line patcher.
- `setup/` — installer wizard and silent installer.
- `tools/` — probe harnesses and reverse-engineering helpers.
- `build.ps1` — patch, publish, and stage the bundled setup.

## Credits

Miso and NotchPixel are the work of their original authors. This repository is
a community patch and is not affiliated with KOREINDUSTRIES.
