<#
.SYNOPSIS
    One command: patch a copy of Miso, build the setup wizard, stage a
    distributable.

.DESCRIPTION
    Three stages, in order:

      1. patch    - build the CLI, run it over the app copy, verify every patch applied.
      2. setup    - publish the wizard as a self-contained single-file exe.
      3. stage    - put MisoSetup.exe and its payload into dist\.

    With -Bundle the payload is zipped and appended to the setup exe, so dist\
    holds exactly one file you can hand to someone.

.PARAMETER Payload
    The unpatched app folder. Default: Miso_app beside this script.

.PARAMETER Bundle
    Append the payload archive to the setup exe. One file out.

.PARAMETER Install
    Run the built installer silently after staging.

.PARAMETER Clean
    Remove bin/obj/dist/Miso_patched first.

.EXAMPLE
    .\build.ps1 -Bundle

.EXAMPLE
    .\build.ps1 -Install
#>

[CmdletBinding()]
param(
    [string]$Payload,
    [string]$OutDir = "dist",
    [switch]$Bundle,
    [switch]$Install,
    [switch]$Clean,
    [switch]$SkipPatch
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

if (-not $Payload) { $Payload = Join-Path $root "Miso_app" }

$patchedDir = Join-Path $root "Miso_patched"
$dist = Join-Path $root $OutDir
$setupProj = Join-Path $root "setup\MisoSetup.csproj"
$patchProj = Join-Path $root "patch\Miso.Patch.csproj"
$trafficProj = Join-Path $root "traffic\Miso.Traffic.csproj"

function Step($n, $text) { Write-Host ""; Write-Host "[$n] $text" -ForegroundColor Cyan }
function Ok($text) { Write-Host "    ok   $text" -ForegroundColor DarkGreen }
function Info($text) { Write-Host "    $text" -ForegroundColor DarkGray }
function Fail($text) { Write-Host "    FAIL $text" -ForegroundColor Red }

function Size-Of($path) {
    $bytes = (Get-ChildItem $path -Recurse -File -ErrorAction SilentlyContinue |
              Measure-Object Length -Sum).Sum
    if (-not $bytes) { return "0 B" }
    if ($bytes -ge 1GB) { return "{0:0.00} GB" -f ($bytes / 1GB) }
    if ($bytes -ge 1MB) { return "{0:0.0} MB" -f ($bytes / 1MB) }
    if ($bytes -ge 1KB) { return "{0:0} KB" -f ($bytes / 1KB) }
    return "$bytes B"
}

# Windows holds the runtime DLLs mapped for a moment after the process dies.
function Remove-Tree($path) {
    if (-not (Test-Path $path)) { return }
    for ($i = 0; $i -lt 6; $i++) {
        try {
            Remove-Item $path -Recurse -Force -ErrorAction Stop
            return
        }
        catch {
            if ($i -eq 5) { throw }
            Start-Sleep -Milliseconds 500
        }
    }
}

# ----------------------------------------------------------------- 0. clean
# The app maps its runtime DLLs while it runs; nothing can overwrite them.
$running = @(Get-Process -Name Miso -ErrorAction SilentlyContinue)
if ($running.Count -gt 0) {
    Info "closing $($running.Count) running Miso process(es)"
    $running | Stop-Process -Force
    Start-Sleep -Milliseconds 1500
}

if ($Clean) {
    Step 0 "clean"
    foreach ($d in @($dist, $patchedDir)) {
        if (Test-Path $d) { Remove-Tree $d; Info "removed $d" }
    }
    Get-ChildItem $root -Recurse -Directory -Include bin, obj -ErrorAction SilentlyContinue |
        ForEach-Object { Remove-Tree $_.FullName; Info "removed $($_.FullName)" }
}

# ----------------------------------------------------------------- 1. patch
if (-not $SkipPatch) {
    Step 1 "patch the app copy"

    if (-not (Test-Path $Payload)) {
        Fail "payload not found: $Payload"
        exit 1
    }
    Info "payload  $Payload ($(Size-Of $Payload))"

    dotnet build $trafficProj -c Release -v q --nologo | Out-Null
    if ($LASTEXITCODE -ne 0) { Fail "traffic helper did not build"; exit 1 }
    Ok "traffic helper built"

    dotnet build $patchProj -c Release -v q --nologo | Out-Null
    if ($LASTEXITCODE -ne 0) { Fail "patch CLI did not build"; exit 1 }
    Ok "patch CLI built"

    if (Test-Path $patchedDir) { Remove-Item $patchedDir -Recurse -Force }

    $patchOut = & dotnet run --project $patchProj -c Release --no-build -- $Payload $patchedDir 2>&1
    $patchOut | Where-Object { $_ -match 'clean\.|MISS|rejected|cannot' } | ForEach-Object { Info $_ }

    if ($LASTEXITCODE -ne 0) { Fail "patch run failed"; exit 1 }

    $line = $patchOut | Select-String -Pattern 'clean\. (\d+)/(\d+)' | Select-Object -First 1
    if (-not $line) { Fail "patcher produced no summary"; exit 1 }
    Ok "patched $($line.Matches[0].Groups[1].Value)/$($line.Matches[0].Groups[2].Value) methods"
    Ok "tree at $patchedDir ($(Size-Of $patchedDir))"
}
else {
    Step 1 "patch the app copy - skipped"
    if (-not (Test-Path $patchedDir)) { Fail "no patched tree and -SkipPatch was set"; exit 1 }
}

# ----------------------------------------------------------------- 2. setup
Step 2 "publish the setup wizard"

dotnet publish $setupProj -c Release -r win-x64 -o $dist -v q --nologo | Out-Null
if ($LASTEXITCODE -ne 0) { Fail "setup publish failed"; exit 1 }

$exe = Join-Path $dist "MisoSetup.exe"
if (-not (Test-Path $exe)) { Fail "no MisoSetup.exe in $dist"; exit 1 }
Ok "MisoSetup.exe ($(Size-Of $exe))"

# ----------------------------------------------------------------- 3. stage
Step 3 "stage the payload"

$payloadStage = Join-Path $dist "payload"
if (Test-Path $payloadStage) { Remove-Item $payloadStage -Recurse -Force }

if ($Bundle) {
    Info "zipping $(Size-Of $Payload)"
    $zip = Join-Path $env:TEMP ("Miso-payload-" + [guid]::NewGuid().ToString("n") + ".zip")
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory(
        $Payload, $zip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
    Info "archive $(Size-Of $zip)"

    # exe || zip - the wizard finds the archive by walking back from the EOCD
    # record and reading the slice through an offset stream.
    $exeBytes = [System.IO.File]::ReadAllBytes($exe)
    $zipBytes = [System.IO.File]::ReadAllBytes($zip)
    $combined = New-Object byte[] ($exeBytes.Length + $zipBytes.Length)
    [Array]::Copy($exeBytes, 0, $combined, 0, $exeBytes.Length)
    [Array]::Copy($zipBytes, 0, $combined, $exeBytes.Length, $zipBytes.Length)
    [System.IO.File]::WriteAllBytes($exe, $combined)
    Remove-Item $zip -Force

    Ok "bundled into one file ($(Size-Of $exe))"
}
else {
    Copy-Item $Payload $payloadStage -Recurse -Force
    Ok "payload staged beside the exe ($(Size-Of $payloadStage))"
}

Write-Host ""
Write-Host "dist: $dist" -ForegroundColor Cyan
Get-ChildItem $dist | ForEach-Object {
    if ($_.PSIsContainer) { Info ("{0}\  ({1})" -f $_.Name, (Size-Of $_.FullName)) }
    else { Info ("{0}  ({1})" -f $_.Name, (Size-Of $_.FullName)) }
}

# ----------------------------------------------------------------- 4. install
if ($Install) {
    Step 4 "install silently"

    $dest = Join-Path $env:TEMP ("Miso-verify-" + [guid]::NewGuid().ToString("n"))
    $args = @("/S", "/dest", $dest, "/nolaunch", "/nodesktop", "/nostartmenu")
    if (-not $Bundle) { $args = @("/S", "/source", $payloadStage, "/dest", $dest, "/nolaunch", "/nodesktop", "/nostartmenu") }

    $p = Start-Process -FilePath $exe -ArgumentList $args -Wait -PassThru -NoNewWindow
    if ($p.ExitCode -ne 0) {
        Fail "silent install exited $($p.ExitCode); see $env:TEMP\MisoSetup.log"
        exit 1
    }

    $check = Join-Path $dest "Miso.dll"
    if (-not (Test-Path $check)) { Fail "install produced no Miso.dll"; exit 1 }
    Ok "silent install to $dest"

    Remove-Item $dest -Recurse -Force -ErrorAction SilentlyContinue
    Ok "verification folder removed"
}

Write-Host ""
Write-Host "absolute olliE. done." -ForegroundColor Green
