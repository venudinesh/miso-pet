param(
    [string]$Action = "rect",
    [int]$X = 1280,
    [int]$Y = 3,
    [string]$Shot = "",
    [int]$Left = 0,
    [int]$Top = 0,
    [int]$Width = 2560,
    [int]$Height = 120
)

Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public static class W
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }

    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr p);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, int dx, int dy, uint d, UIntPtr e);
    [DllImport("user32.dll")] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr child, string cls, string title);

    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }

    public delegate bool EnumProc(IntPtr h, IntPtr p);

    public static List<IntPtr> ByPid(uint want)
    {
        var list = new List<IntPtr>();
        EnumWindows((h, p) =>
        {
            uint pid;
            GetWindowThreadProcessId(h, out pid);
            if (pid == want) list.Add(h);
            return true;
        }, IntPtr.Zero);
        return list;
    }
}
'@

[W]::SetProcessDPIAware() | Out-Null

$procs = @(Get-Process Miso -ErrorAction SilentlyContinue)
$proc = $procs | Sort-Object Id -Descending | Select-Object -First 1
if ($null -eq $proc -and $Action -ne "shot") { Write-Output "Miso not running"; exit 1 }

switch ($Action) {
    "rect" {
        foreach ($h in [W]::ByPid([uint32]$proc.Id)) {
            $cls = New-Object System.Text.StringBuilder 256
            [W]::GetClassName($h, $cls, 256) | Out-Null
            $r = New-Object W+RECT
            if (-not [W]::GetWindowRect($h, [ref]$r)) { continue }
            $w = $r.R - $r.L; $ht = $r.B - $r.T
            if ($w -le 0 -or $ht -le 0) { continue }
            $vis = [W]::IsWindowVisible($h)
            $style = "{0:X8}" -f [W]::GetWindowLong($h, -16)
            $ex = "{0:X8}" -f [W]::GetWindowLong($h, -20)
            Write-Output ("hwnd {0} cls '{1}' vis {2} rect ({3},{4})-({5},{6}) = {7}x{8} style {9} ex {10}" -f $h, $cls.ToString(), $vis, $r.L, $r.T, $r.R, $r.B, $w, $ht, $style, $ex)
        }
    }
    "hover" {
        $hs = [W]::ByPid([uint32]$proc.Id)
        foreach ($h in $hs) {
            $cls = New-Object System.Text.StringBuilder 256
            [W]::GetClassName($h, $cls, 256) | Out-Null
            if ($cls.ToString() -eq "N") { [W]::SetWindowPos($h, [IntPtr](-1), 0, 0, 0, 0, 0x0003) | Out-Null }
        }
        [W]::SetCursorPos($X, $Y) | Out-Null
        $p = New-Object W+POINT
        [W]::GetCursorPos([ref]$p) | Out-Null
        Write-Output "cursor now ($($p.X),$($p.Y))"
    }
    "cursor" {
        [W]::SetCursorPos($X, $Y) | Out-Null
        Write-Output "cursor set ($X,$Y)"
    }
    "click" {
        [W]::SetCursorPos($X, $Y) | Out-Null
        Start-Sleep -Milliseconds 120
        [W]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 60
        [W]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
        Write-Output "clicked ($X,$Y)"
    }
    "shot" {
        Add-Type -AssemblyName System.Drawing
        $bmp = New-Object System.Drawing.Bitmap $Width, $Height
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CopyFromScreen($Left, $Top, 0, 0, (New-Object System.Drawing.Size $Width, $Height))
        $g.Dispose()
        $bmp.Save($Shot, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        Write-Output "saved $Shot"
    }
}
