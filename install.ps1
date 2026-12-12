# Drops the pet into a NotchPixel folder and puts a launcher on the Start menu.
#
#   .\install.ps1                                  # target = the folder this script sits in
#   .\install.ps1 -Target "D:\Apps\NotchPixel"     # target = an existing NotchPixel folder
#
# NotchPixel itself keeps its own files; the only change is NotchPixel.dll,
# which is patched so its expanded icon row has the cat as a real icon. The
# untouched DLL is kept as NotchPixel.dll.orig. What lands next to it:
#
#   Miso.exe             launcher, sets the hook env var for one child
#   Miso.Hook.dll        startup hook, hosts the pet inside the shell
#   Miso.Core.dll        the pet itself
#   Miso.ShellPatch.exe  the row patch, run once by this script
#   wwwroot\                       the frontend
#
# Undo with uninstall.ps1.

[CmdletBinding()]
param(
    [string]$Target = $PSScriptRoot
)

$ErrorActionPreference = 'Stop'
$source = $PSScriptRoot

$shell = Join-Path $Target 'NotchPixel.exe'
if (-not (Test-Path $shell)) {
    throw "NotchPixel.exe not found in '$Target'. Pass -Target with the folder that holds it."
}

$payload = @(
    'Miso.exe',
    'Miso.Hook.dll',
    'Miso.Core.dll',
    'Miso.ShellPatch.exe'
)

foreach ($file in $payload) {
    $from = Join-Path $source $file
    if (-not (Test-Path $from)) { throw "payload missing: $from (run build.ps1 first)" }
}

# The shell must not be running: its assemblies are loaded and would be replaced
# under it.
$running = Get-Process -Name 'NotchPixel' -ErrorAction SilentlyContinue
if ($running) {
    throw 'Miso is running. Close it, then run this again.'
}

foreach ($file in $payload) {
    $from = Join-Path $source $file
    if (-not (Test-Path $from)) { throw "payload missing: $from (run build.ps1 first)" }

    $to = Join-Path $Target $file
    if ([System.IO.Path]::GetFullPath($from) -ne [System.IO.Path]::GetFullPath($to)) {
        Copy-Item $from $to -Force
    }
    Write-Host "  $file"
}

# Older builds shipped the launcher as a framework-dependent trio. The launcher
# is single-file now; leaving those behind would let the apphost pick the stale
# managed copy instead of the bundled one. The names before 0.2.0 are cleared
# for the same reason: nothing refers to them any more.
foreach ($stale in 'Miso.dll', 'Miso.runtimeconfig.json', 'Miso.deps.json',
                   'NotchPixel Pet.exe', 'NotchPixel.Pet.Hook.dll',
                   'NotchPixel.Pet.Core.dll', 'NotchPixel.Pet.ShellPatch.exe',
                   'NotchPixel.pet.bundle') {
    $path = Join-Path $Target $stale
    if (Test-Path $path) { Remove-Item $path -Force; Write-Host "  removed stale $stale" }
}

$wwwTarget = Join-Path $Target 'wwwroot'
$wwwSource = Join-Path $source 'wwwroot'
if ([System.IO.Path]::GetFullPath($wwwSource) -ne [System.IO.Path]::GetFullPath($wwwTarget)) {
    if (Test-Path $wwwTarget) { Remove-Item $wwwTarget -Recurse -Force }
    Copy-Item $wwwSource $wwwTarget -Recurse -Force
}
Write-Host ("  wwwroot\  ({0} files)" -f (Get-ChildItem $wwwTarget -Recurse -File).Count)

# ---------------------------------------------------------------- deps
#
# The shell is a self-contained app whose assembly list comes from
# NotchPixel.deps.json. Without the pet's entries there, a launch that skips
# the launcher (Run key aimed at NotchPixel.exe, a bare double-click) has no
# hook to resolve Miso.Core and every frame pass throws FileNotFound —
# the "Miso hit a problem" dialog. The shipped deps.json carries Miso.Core
# and Miso.Hook in the win-x64 target so the shell binds the pet either way;
# the hook's Resolving handler stays as the belt for the launcher path.
$depsTarget = Join-Path $Target 'NotchPixel.deps.json'
$depsSource = Join-Path $source 'NotchPixel.deps.json'
if (Test-Path $depsSource) {
    if (-not (Test-Path "$depsTarget.bak")) {
        Copy-Item $depsTarget "$depsTarget.bak" -Force
    }
    Copy-Item $depsSource $depsTarget -Force
    Write-Host '  NotchPixel.deps.json (Miso.Core + Miso.Hook added)'
}
else {
    Write-Host '  deps: no patched NotchPixel.deps.json in payload; bare NotchPixel.exe launches will fail to load Miso.Core'
}

# The login entry must start the launcher, never the shell directly: only
# the launcher puts DOTNET_STARTUP_HOOKS in the child's environment. An
# existing bare-shell entry is retargeted at Miso.exe.
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
try {
    $run = Get-ItemProperty $runKey -ErrorAction SilentlyContinue
    $bareShell = '"{0}\NotchPixel.exe"' -f $Target
    if ($run -and $run.NotchPixel -eq $bareShell) {
        Set-ItemProperty $runKey -Name 'NotchPixel' -Value ('"{0}\Miso.exe" --autostart' -f $Target)
        Write-Host '  autostart: retargeted Run\NotchPixel at Miso.exe (bare shell launch cannot load the pet)'
    }
    elseif ($run -and $run.Miso) {
        Write-Host "  autostart: $($run.Miso)"
    }
}
catch {
    Write-Host "  autostart: could not inspect Run key ($($_.Exception.Message))"
}

# ---------------------------------------------------------------- the row
#
# The cat lives in NotchPixel's own expanded icon row. The shell's row renderer
# is rewritten once, here, by the patcher: one extra slot, and one call that
# paints the pet's face there. Nothing else in NotchPixel is touched.
$patchExe = Join-Path $Target 'Miso.ShellPatch.exe'
& $patchExe install $Target
if ($LASTEXITCODE -ne 0) { throw "shell patch failed ($LASTEXITCODE)" }

# ---------------------------------------------------------------- the notch
#
# There is one notch, and it is NotchPixel's. Its island has a pet idle face -
# IdleFaceKind.Pet, drawn from IdlePet (cat / dog / bunny) - and that face is
# the pet's face in the collapsed pill, so it is switched on here. The patcher
# above rewrites the face renderer to draw the pet's own sprite, so the pill is
# the same cat the icon row and the desktop carry, not the shell's stand-in and
# not a second cat.
#
# The shell reads its settings once at start, so this lands on its next start.
$settings = Join-Path $env:APPDATA 'NotchPixel\settings.json'
if (Test-Path $settings) {
    try {
        $cfg = Get-Content $settings -Raw | ConvertFrom-Json
        $cfg | Add-Member -NotePropertyName 'IdleShows' -NotePropertyValue 'pet' -Force
        $cfg | Add-Member -NotePropertyName 'IdlePet'   -NotePropertyValue 'cat' -Force

        $utf8 = New-Object System.Text.UTF8Encoding($false)
        [System.IO.File]::WriteAllText(
            $settings,
            ($cfg | ConvertTo-Json -Depth 12),
            $utf8)

        Write-Host '  notch: IdleShows=pet IdlePet=cat (the pill draws the pet sprite)'
    }
    catch {
        Write-Host "  notch: could not write settings.json ($($_.Exception.Message))"
    }
}
else {
    Write-Host '  notch: no settings.json yet, Miso will show the cat after it starts once'
}

# Start menu entry. Points at the launcher, not at NotchPixel.exe, so the hook
# is always in the environment when the shell starts.
$programs = [Environment]::GetFolderPath('Programs')
$link = Join-Path $programs 'Miso.lnk'

$shellHost = New-Object -ComObject WScript.Shell
$shortcut = $shellHost.CreateShortcut($link)
$shortcut.TargetPath = Join-Path $Target 'Miso.exe'
$shortcut.WorkingDirectory = $Target
$shortcut.IconLocation = Join-Path $Target 'Miso.exe'
$shortcut.Description = 'A small cat for the notch'
$shortcut.Save()

Write-Host ''
Write-Host "installed into $Target"
Write-Host "start menu: $link"
Write-Host ''
Write-Host 'Launch "Miso" from the Start menu. The pet runs inside the'
Write-Host 'Miso process and lives in Miso''s notch - the shell draws'
Write-Host 'him in its own island. The pet''s tray icon opens the room, lets him'
Write-Host 'out on the desktop, and exits.'
