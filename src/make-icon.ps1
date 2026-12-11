param([string]$Destination = (Join-Path $PSScriptRoot 'StreamForge.ico'))
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class IconHandle { [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr hIcon); }
'@
$bitmap = New-Object System.Drawing.Bitmap 64,64
$graphics = [System.Drawing.Graphics]::FromImage($bitmap)
$graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$graphics.Clear([System.Drawing.Color]::FromArgb(16,24,39))
$brush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(46,212,182))
$graphics.FillEllipse($brush,4,4,56,56)
$pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(16,24,39)),5
$pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
$pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
$graphics.DrawLine($pen,32,17,32,39)
$graphics.DrawLine($pen,22,31,32,41)
$graphics.DrawLine($pen,32,41,42,31)
$graphics.DrawLine($pen,21,48,43,48)
$handle = $bitmap.GetHicon()
try {
    $icon = [System.Drawing.Icon]::FromHandle($handle)
    $stream = [System.IO.File]::Create($Destination)
    try { $icon.Save($stream) } finally { $stream.Dispose(); $icon.Dispose() }
} finally {
    [IconHandle]::DestroyIcon($handle) | Out-Null
    $pen.Dispose(); $brush.Dispose(); $graphics.Dispose(); $bitmap.Dispose()
}
