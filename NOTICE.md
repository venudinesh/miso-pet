# NOTICE

## Frontend assets

The following files are the original Tamanotch frontend, extracted from the
shipped application and reproduced byte-identical:

```
wwwroot/index.html
wwwroot/settings.html
wwwroot/album.html
wwwroot/assets/*            (except the three files listed below)
wwwroot/sounds/*
wwwroot/icon.png
```

Copyright in those files belongs to their original author. This repository does
not license them and does not claim authorship. They are included so the
companion host can run the real UI rather than a lookalike. If you redistribute
this repository, that fact travels with it.

### Locally modified frontend files

Eight files are the original assets with additions, not byte-identical copies:

```
wwwroot/assets/settings-BBs2rFPV.js    close button in the header, coin amount editor,
                                       click-to-edit cat name, Play/Pause music button,
                                       Quit row on the Desktop tab, weather group and
                                       shell-monitor row removed
wwwroot/assets/main-6QRCV5QV.js        bubble union box published through set_hit_rects,
                                       feed button and coin editor in the room header,
                                       break-reminder popup disabled, onboarding city
                                       step removed, drag pointer capture
wwwroot/assets/settings-B5LJkrW3.css   styles for the added controls
wwwroot/assets/main-B5e5eJiZ.css       styles for the feed button and coin editor
wwwroot/assets/icons-DlR62MjH.js       stat-drain default 12 h, death grace x10,
                                       live-weather getter forced off
wwwroot/assets/art-DfXUYlhy.js         duplicate purr on desktop pet removed
```

The additions are limited to: a close button that calls the existing
`hide_window` command, a number input plus Set button beside the coin display
that writes the wallet through the page's own store, a Quit row in the About
tab that calls `quit_app`, and a bubble union box published through the existing
`set_hit_rects` path so the window region covers the speech bubble. The 1.0.5
pass adds the room-header feed button (`life.request("eat")`), the click-to-edit
coin field and cat-name field (both write through the page's own store), a
Play/Pause music button on the Sound tab (writes `musicOn` to the store), a Quit
row on the Desktop tab, removal of the live-weather settings group and the
onboarding city step, a 12-hour stat-drain default with a tenfold death grace,
and pointer capture so a dragged cat follows the hand outside the window. The
native host also repairs a dead save and seeds the slow drain at load
(`src/Store.cs`).

The three `wwwroot/*.html` files carry one further change: their `<title>` names
this product rather than the original one, because the window title is what the
taskbar and Alt+Tab show.

One removal: the "Support Tamanotch / Buy me a coffee" row in the About tab and
its `buymeacoffee.com` URL constant are gone. That row was the original author's
tip jar and it does not belong in a refork. The `tamanotch.app` link above it is
untouched.

Nothing else in either file was changed.

## Reimplementation

Everything else is original:

```
src/*.cs
src/*.xaml
src/app.manifest
tools/make-icon.ps1
wwwroot/bridge.js
```

`src/app.ico` is generated from `wwwroot/icon.png` by `tools/make-icon.ps1`, so
it is the same artwork as the original icon, resampled. Same provenance as the
frontend above.

No code from the original Tauri host was decompiled into this repository. The
native side was written against the IPC contract observed in the shipped
bundle: command names, argument shapes, event names, payload shapes, store
schema, window modes and tray strings.
