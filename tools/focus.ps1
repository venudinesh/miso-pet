param(
    [string]$ProcName = "MisoSetup",
    [string]$Shot = "",
    [int]$Pad = 10
)

Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class WF {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L,T,R,B; }
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr p);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
  public delegate bool EnumProc(IntPtr h, IntPtr p);
  public static List<IntPtr> ByPid(uint want) {
    var l = new List<IntPtr>();
    EnumWindows((h,p) => { uint pid; GetWindowThreadProcessId(h, out pid); if (pid==want && IsWindowVisible(h)) l.Add(h); return true; }, IntPtr.Zero);
    return l;
  }
}
'@

[WF]::SetProcessDPIAware() | Out-Null

$procs = @(Get-Process $ProcName -ErrorAction SilentlyContinue)
if ($procs.Count -eq 0) { Write-Output "$ProcName not running"; exit 1 }

$hs = [WF]::ByPid([uint32]$procs[0].Id)
if ($hs.Count -eq 0) { Write-Output "no visible window"; exit 1 }

$target = $hs[0]
foreach ($h in $hs) {
  $r = New-Object WF+RECT
  if ([WF]::GetWindowRect($h, [ref]$r)) {
    if (($r.R - $r.L) -gt 200) { $target = $h }
  }
}

[WF]::ShowWindow($target, 9) | Out-Null          # SW_RESTORE
[WF]::SetWindowPos($target, [IntPtr](-1), 0, 0, 0, 0, 0x0003) | Out-Null   # TOPMOST, no move
Start-Sleep -Milliseconds 250
[WF]::SetWindowPos($target, [IntPtr](-2), 0, 0, 0, 0, 0x0003) | Out-Null   # NOTOPMOST
[WF]::SetForegroundWindow($target) | Out-Null
[WF]::BringWindowToTop($target) | Out-Null
Start-Sleep -Milliseconds 400

$rect = New-Object WF+RECT
[WF]::GetWindowRect($target, [ref]$rect) | Out-Null
Write-Output "hwnd $target rect ($($rect.L),$($rect.T))-($($rect.R),$($rect.B)) = $($rect.R-$rect.L)x$($rect.B-$rect.T)"

if ($Shot) {
  Add-Type -AssemblyName System.Drawing
  $w = ($rect.R - $rect.L) + 2*$Pad
  $h = ($rect.B - $rect.T) + 2*$Pad
  $bmp = New-Object System.Drawing.Bitmap $w, $h
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen(($rect.L - $Pad), ($rect.T - $Pad), 0, 0, (New-Object System.Drawing.Size $w, $h))
  $g.Dispose()
  $bmp.Save($Shot, [System.Drawing.Imaging.ImageFormat]::Png)
  $bmp.Dispose()
  Write-Output "saved $Shot"
}
