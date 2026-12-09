# Removes everything install.ps1 added. NotchPixel itself is left alone.
#
#   .\uninstall.ps1
#   .\uninstall.ps1 -Target "D:\Apps\NotchPixel"

[CmdletBinding()]
param(
    [string]$Target = $PSScriptRoot
)

$ErrorActionPreference = 'Stop'

$running = Get-Process -Name 'NotchPixel' -ErrorAction SilentlyContinue
if ($running) {
    Write-Host 'Miso is running; closing it'
    $running | Stop-Process -Force
    Start-Sleep -Seconds 2
}

foreach ($file in 'Miso.exe', 'Miso.Hook.dll', 'Miso.Core.dll',
                 'NotchPixel Pet.exe', 'NotchPixel.Pet.Hook.dll',
                 'NotchPixel.Pet.Core.dll', 'NotchPixel.pet.bundle') {
    $path = Join-Path $Target $file
    if (Test-Path $path) { Remove-Item $path -Force; Write-Host "  removed $file" }
}

# Put the shell's own DLL back before its patcher goes away.
$patchExe = Join-Path $Target 'Miso.ShellPatch.exe'
if (Test-Path $patchExe) {
    & $patchExe uninstall $Target
    Remove-Item $patchExe -Force
    Write-Host '  removed Miso.ShellPatch.exe'
}

$www = Join-Path $Target 'wwwroot'
if (Test-Path $www) { Remove-Item $www -Recurse -Force; Write-Host '  removed wwwroot\' }

# Hand the notch back. The shell's settings file is its own; only the two keys
# install.ps1 set are reverted.
$settings = Join-Path $env:APPDATA 'NotchPixel\settings.json'
if (Test-Path $settings) {
    try {
        $cfg = Get-Content $settings -Raw | ConvertFrom-Json
        $cfg | Add-Member -NotePropertyName 'IdleShows' -NotePropertyValue 'empty' -Force

        $utf8 = New-Object System.Text.UTF8Encoding($false)
        [System.IO.File]::WriteAllText($settings, ($cfg | ConvertTo-Json -Depth 12), $utf8)
        Write-Host '  notch pet: off'
    }
    catch {
        Write-Host "  notch pet: could not write settings.json ($($_.Exception.Message))"
    }
}

foreach ($link in (Join-Path ([Environment]::GetFolderPath('Programs')) 'Miso.lnk'),
                   (Join-Path ([Environment]::GetFolderPath('Programs')) 'NotchPixel Pet.lnk')) {
    if (Test-Path $link) { Remove-Item $link -Force; Write-Host "  removed $([IO.Path]::GetFileName($link))" }
}

Write-Host ''
Write-Host 'uninstalled. NotchPixel.exe and its own files are untouched.'
