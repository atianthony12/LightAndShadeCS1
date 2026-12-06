# Draws the mod's button icon, RealLight\Resources\LightIcon.png (128 x 128, transparent): a
# low warm sun behind a skyline, the towers' sunlit sides light and their shaded sides blue-grey
# -- the light in the shade being what the mod is about. Run it again after changing it; the
# csproj embeds the file.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\make-icon.ps1

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing
$out = Join-Path $PSScriptRoot "..\RealLight\Resources\LightIcon.png"

$size = 128
$bmp = New-Object System.Drawing.Bitmap $size, $size
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([System.Drawing.Color]::Transparent)

# The sun's glow: a disc fading from warm white at its middle to nothing at its edge.
$path = New-Object System.Drawing.Drawing2D.GraphicsPath
$path.AddEllipse(18, -12, 92, 92)
$glow = New-Object System.Drawing.Drawing2D.PathGradientBrush $path
$glow.CenterPoint = New-Object System.Drawing.PointF 64, 30
$glow.CenterColor = [System.Drawing.Color]::FromArgb(235, 255, 168, 72)
$glow.SurroundColors = [System.Drawing.Color[]]@([System.Drawing.Color]::FromArgb(0, 255, 150, 60))
$g.FillPath($glow, $path)

# The sun.
$sun = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 255, 236, 200))
$g.FillEllipse($sun, 49, 14, 30, 30)

# The towers: x, top, width; each a sunlit left face and a shaded right face.
$lit = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 236, 226, 210))
$shade = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 120, 136, 160))
$edge = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 60, 66, 78)), 2
$towers = @(@(8, 70, 26), @(36, 46, 24), @(62, 62, 30), @(94, 80, 26))
foreach ($t in $towers) {
    $x = $t[0]; $top = $t[1]; $w = $t[2]
    $half = [int]($w * 0.45)
    $g.FillRectangle($lit, $x, $top, $half, 124 - $top)
    $g.FillRectangle($shade, $x + $half, $top, $w - $half, 124 - $top)
    $g.DrawRectangle($edge, $x, $top, $w, 124 - $top)
}

$bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose()
$bmp.Dispose()
Write-Host "wrote $out"
