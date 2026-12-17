param([string]$Path = "$env:TEMP\sstrack-shot.png")
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class ShotDpi {
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
}
'@
[ShotDpi]::SetProcessDPIAware() | Out-Null
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
$bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$bmp = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
$g.Dispose()
$bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
Write-Output ($Path + " " + $bounds.Width + "x" + $bounds.Height)
