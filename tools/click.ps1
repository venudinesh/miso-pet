param([int]$X, [int]$Y, [switch]$Double)

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class WC {
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int dx, int dy, uint d, UIntPtr e);
  public static void Click() {
    mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
    System.Threading.Thread.Sleep(60);
    mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
  }
}
'@

[WC]::SetProcessDPIAware() | Out-Null
[WC]::SetCursorPos($X, $Y) | Out-Null
Start-Sleep -Milliseconds 150
[WC]::Click()
if ($Double) { Start-Sleep -Milliseconds 90; [WC]::Click() }
Write-Output "clicked ($X,$Y)"
