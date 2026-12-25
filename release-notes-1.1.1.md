# Miso 1.1.1 - the idle cat on first run

Fresh installs now show the orange tabby on the resting pill immediately, and
profiles from earlier builds stop hiding it behind the old "empty" default.

## Idle cat default

- Fresh profiles seed the idle face with `pet` instead of `empty`: the patched
  constructor routes Miso's default through a helper so the first launch shows
  the cat.
- Profiles that already ran an earlier build have their saved
  `"IdleShows": "empty"` flipped to `pet` once during install, guarded by a
  `pet-idle-migrated` marker so a later explicit choice is never overwritten.
- Saved values other than `empty` (`pet`, `time`, `date`) pass through
  untouched, and a saved `settings.json` always beats the constructor default.
- The traffic probe now asserts the idle-face mapping: `empty` and null become
  `pet`, and other values stay as they are.

## Install

Download `Miso-Setup-1.1.1-win-x64.exe` and run it, or install silently:

```powershell
Miso-Setup-1.1.1-win-x64.exe /S /dest "$env:LOCALAPPDATA\Programs\Miso" /nolaunch /force
```

The setup bundles a patched copy of Miso 0.5.136.0 and writes the patched app
to the destination folder. Close Miso before installing.
