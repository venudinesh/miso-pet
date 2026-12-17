# Miso 1.0.6 — startup that stays put

The "Start with Windows" switch now agrees with what Windows actually
runs.

## The login entry

- The pet reconciles its login entry at startup from its own saved
  setting: if the switch is on, `Run\Miso` is repaired to
  `"…\Miso.exe" --autostart`, enabled in the startup list, and any other
  entry in the install folder that starts `NotchPixel.exe` (or a
  duplicate `Miso.exe`) is removed.
- Why that was needed: the shell rewrites its own `Run\NotchPixel` value
  back to `NotchPixel.exe` on every launch, because a value carrying
  `--autostart` is not a file path it recognizes. A bare shell launch
  skips the startup hook, so the shell came up and the cat never did.
- The settings row now reports an entry disabled in Task Manager as off,
  instead of claiming on.
- The startup target is never the shell; if the launcher is missing the
  entry is left alone rather than pointed at `NotchPixel.exe`.
- Only the installed (hosted) pet reconciles, so a development build out
  of `bin\` cannot retarget the login entry.

Verified on a live install: with the broken state restored by hand
(`Run\NotchPixel` = bare shell, no `Run\Miso`), the next pet start wrote
`Run\Miso` back to the launcher, enabled it and removed the shell entry.

Refork by Mello.x. Not associated with the original Tamanotch author or
with NotchPixel. Frontend assets remain the original author's work — see
NOTICE.md.
