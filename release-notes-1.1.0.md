# Miso 1.1.0 — taskbar traffic and the orange cat

The taskbar traffic monitor is back with readable units, and the idle pill cat
is orange, white and awake again.

## Taskbar traffic

- Traffic now renders in its own taskbar slot with visible units — `B/s`,
  `KB/s`, `MB/s`, `Mbps` — instead of the hidden-unit compact form.
- The pill keeps CPU, GPU and RAM. The old network line is removed.
- Traffic settings are owned by `Miso.Traffic.dll` and persisted separately
  in `%APPDATA%\Miso\traffic-settings.json`.
- All eight settings are live and exposed in Miso's Settings window:
  - `SwapOrder` — swap download/upload order.
  - `ShortMode` — compact number formatting.
  - `HideUnit` — hide the unit suffix.
  - `SpaceBetween` — space between value and unit.
  - `HidePercent` — hide percentage readouts.
  - `MemoryMode` — memory display mode.
  - `SelectedLuid` — chosen network adapter; stale LUIDs fall back to active
    adapters instead of reading zero.
  - `IntervalMs` — sampling interval override.
- Taskbar click and tooltip handlers ignore the traffic slot.

## Idle cat

- The idle pill cat renders with the orange/white tabby palette: orange body
  and stripes, white muzzle, chest and paws, pink nose and inner ears, dark
  eyes on look frames.
- The compact pill no longer rewrites `Walk` to `Sit`, so walk, sit, look and
  sleep frames animate in place again.
- Dog and bunny pets keep the original monochrome rendering.

## Install

Download `Miso-Setup-1.1.0-win-x64.exe` and run it, or install silently:

```powershell
Miso-Setup-1.1.0-win-x64.exe /S /dest "$env:LOCALAPPDATA\Programs\Miso" /nolaunch /force
```

The setup bundles a patched copy of Miso 0.5.136.0 and writes the patched app
to the destination folder. Close Miso before installing.
