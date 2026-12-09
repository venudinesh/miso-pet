# Builds the whole project and stages it into dist\.
#
#   .\build.ps1              release build, staged to dist\
#   .\build.ps1 -Clean       wipe bin\, obj\ and dist\ first
#   .\build.ps1 -Standalone  also publish the pet as a separate exe
#   .\build.ps1 -Shell D:\NotchPixel
#                            carry that NotchPixel folder inside the setup, so
#                            one download installs the shell and the pet
#
# dist\ is what install.ps1 needs: the pet as a library, the startup hook that
# loads it into NotchPixel, and the launcher that starts NotchPixel with the
# hook set. -Standalone adds dist\standalone\, for development only - the
# shipped app is NotchPixel itself.

[CmdletBinding()]
param(
    [switch]$Clean,
    [switch]$Standalone,
    [string]$Shell
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist'

if ($Clean) {
    foreach ($p in $dist,
                   (Join-Path $root 'bin'),
                   (Join-Path $root 'obj'),
                   (Join-Path $root 'core\bin'), (Join-Path $root 'core\obj'),
                   (Join-Path $root 'hook\bin'), (Join-Path $root 'hook\obj'),
                   (Join-Path $root 'launcher\bin'), (Join-Path $root 'launcher\obj'),
                   (Join-Path $root 'setup\bin'), (Join-Path $root 'setup\obj'),
                   (Join-Path $root 'shell\bin'), (Join-Path $root 'shell\obj')) {
        if (Test-Path $p) { Remove-Item $p -Recurse -Force }
    }
}

if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
New-Item -ItemType Directory -Path $dist -Force | Out-Null

$hookOut = Join-Path $root 'hook\bin\Release\net10.0-windows10.0.19041.0\win-x64'

Write-Host 'building the pet library'
dotnet build (Join-Path $root 'core\Miso.Core.csproj') -c Release -v q --nologo
if ($LASTEXITCODE -ne 0) { throw 'core build failed' }

Write-Host 'building the startup hook'
dotnet build (Join-Path $root 'hook\Miso.Hook.csproj') -c Release -v q --nologo
if ($LASTEXITCODE -ne 0) { throw 'hook build failed' }

Copy-Item (Join-Path $hookOut 'Miso.Hook.dll') $dist
Copy-Item (Join-Path $hookOut 'Miso.Core.dll') $dist

# The shell patcher is what puts the cat inside NotchPixel's icon row. It runs
# at install time, against the user's own NotchPixel.dll, and keeps the
# original beside it.
Write-Host 'publishing the shell patcher'
$patchStage = Join-Path $root 'patch-stage'
if (Test-Path $patchStage) { Remove-Item $patchStage -Recurse -Force }

$patchArgs = @(
    'publish', (Join-Path $root 'shell\Miso.ShellPatch.csproj'),
    '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:EnableCompressionInSingleFile=true',
    '-o', $patchStage, '-v', 'q', '--nologo'
)
dotnet @patchArgs
if ($LASTEXITCODE -ne 0) { throw 'shell patcher publish failed' }

Copy-Item (Join-Path $patchStage 'Miso.ShellPatch.exe') $dist
Remove-Item $patchStage -Recurse -Force

Write-Host 'publishing the launcher'
$launcherStage = Join-Path $root 'launcher-stage'
if (Test-Path $launcherStage) { Remove-Item $launcherStage -Recurse -Force }

dotnet publish (Join-Path $root 'launcher\Miso.Launcher.csproj') `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -o $launcherStage -v q --nologo
if ($LASTEXITCODE -ne 0) { throw 'launcher publish failed' }

# The launcher is the double-click target, so it carries its own runtime: the
# shell is self-contained and says nothing about a shared runtime being present.
Copy-Item (Join-Path $launcherStage 'Miso.exe') $dist
Remove-Item $launcherStage -Recurse -Force

Copy-Item (Join-Path $root 'wwwroot') $dist -Recurse

# The setup executable carries everything above as a zip resource, so the one
# file a user downloads is enough. The zip is built here, embedded by the
# publish below, and deleted again so it never sits in the repo.
Write-Host 'building the setup wizard'
$setupStage = Join-Path $root 'setup-stage'
if (Test-Path $setupStage) { Remove-Item $setupStage -Recurse -Force }

$payloadZip = Join-Path $root 'setup\payload.zip'
if (Test-Path $payloadZip) { Remove-Item $payloadZip -Force }

$payloadSources = @(
    'Miso.exe',
    'Miso.Hook.dll',
    'Miso.Core.dll',
    'Miso.ShellPatch.exe',
    'wwwroot'
)
Compress-Archive -Path ($payloadSources | ForEach-Object { Join-Path $dist $_ }) `
                 -DestinationPath $payloadZip -CompressionLevel Optimal

# A setup that carries NotchPixel installs both: the shell first, the pet on top.
# The folder comes from -Shell, or from the usual places when it is not named.
$shellZip = Join-Path $root 'setup\shell.zip'
if (Test-Path $shellZip) { Remove-Item $shellZip -Force }

if (-not $Shell) {
    $candidates = @(
        (Join-Path (Split-Path $root -Parent) 'NotchPixel_patched'),
        (Join-Path $env:LOCALAPPDATA 'Programs\NotchPixel'),
        'C:\Program Files\NotchPixel',
        'C:\Program Files (x86)\NotchPixel'
    )

    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path (Join-Path $candidate 'NotchPixel.exe'))) { $Shell = $candidate; break }
    }
}

if ($Shell) {
    if (-not (Test-Path (Join-Path $Shell 'NotchPixel.exe'))) { throw "$Shell has no NotchPixel.exe" }

    # A folder the pet is installed in has a patched DLL and the original kept
    # beside it. Packing that would bake the patch into the shell this setup
    # hands out, so the source has to be a clean NotchPixel.
    if (Test-Path (Join-Path $Shell 'NotchPixel.dll.orig')) {
        throw "$Shell still has the pet installed. Run its uninstaller first, then rebuild."
    }

    Write-Host "packing NotchPixel from $Shell"
    $shellStage = Join-Path $root 'shell-stage'
    if (Test-Path $shellStage) { Remove-Item $shellStage -Recurse -Force }

    $skipFiles = @('*.orig.dll', 'NotchPixel.orig.dll', 'Miso.*', 'Miso.exe', 'NotchPixel Pet.exe', 'NotchPixel.Pet.*', 'NotchPixel.pet.bundle', '*.removing')
    robocopy $Shell $shellStage /E /NFL /NDL /NJH /NJS /NP /XF $skipFiles /XD 'wwwroot', 'Pet' | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "could not read $Shell" }

    Compress-Archive -Path (Join-Path $shellStage '*') -DestinationPath $shellZip -CompressionLevel Optimal
    Remove-Item $shellStage -Recurse -Force

    Write-Host ("  shell.zip  {0:N1} MB" -f ((Get-Item $shellZip).Length / 1MB))
}
else {
    Write-Host 'no NotchPixel folder found; the setup will only add the pet'
}

$setupArgs = @(
    'publish', (Join-Path $root 'setup\Miso.Setup.csproj'),
    '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:EnableCompressionInSingleFile=true',
    '-o', $setupStage, '-v', 'q', '--nologo'
)
try {
    dotnet @setupArgs
    if ($LASTEXITCODE -ne 0) { throw 'setup publish failed' }
}
finally {
    Remove-Item $payloadZip -Force -ErrorAction SilentlyContinue
    Remove-Item $shellZip   -Force -ErrorAction SilentlyContinue
}

Copy-Item (Join-Path $setupStage 'Miso Setup.exe') $dist
Remove-Item $setupStage -Recurse -Force

foreach ($script in 'install.ps1', 'uninstall.ps1', 'README.md') {
    Copy-Item (Join-Path $root $script) $dist
}

$hosted = Get-ChildItem $dist -File
Write-Host ''
Write-Host ("payload: {0} files, {1:N1} MB" -f $hosted.Count, (($hosted | Measure-Object Length -Sum).Sum / 1MB))

if ($Standalone) {
    Write-Host ''
    Write-Host 'publishing the standalone pet (development only)'
    dotnet build (Join-Path $root 'Miso.Standalone.csproj') -c Release -v q --nologo
    if ($LASTEXITCODE -ne 0) { throw 'standalone build failed' }

    $standaloneDir = Join-Path $dist 'standalone'
    $pubArgs = @(
        'publish', (Join-Path $root 'Miso.Standalone.csproj'),
        '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
        '-p:PublishSingleFile=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:EnableCompressionInSingleFile=true',
        '-o', $standaloneDir, '-v', 'q', '--nologo'
    )
    dotnet @pubArgs
    if ($LASTEXITCODE -ne 0) { throw 'standalone publish failed' }

    Get-ChildItem $standaloneDir -Filter *.pdb -File | Remove-Item -Force -ErrorAction SilentlyContinue
    Write-Host ("standalone: {0:N1} MB" -f ((Get-ChildItem $standaloneDir -Recurse -File | Measure-Object Length -Sum).Sum / 1MB))
}

Write-Host ''
Write-Host '  copy dist\* next to NotchPixel.exe, then run install.ps1'
