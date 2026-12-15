# SMAA's two precomputed lookup textures (Jimenez et al., SMAA 2.8, MIT: the files its AreaTex.py / SearchTex.py write) as the
# raw bytes the mod embeds (RealLight\Resources\Smaa\): SmaaArea.bytes = 160 x 560 texels, R then G per texel; SmaaSearch.bytes
# = 64 x 16 texels, R. Rows in the PNG's order, top row first: SMAA addresses both with Direct3D's top-left origin, and Unity
# maps a raw texture's first row to v = 0 on every platform, so the first row is where SMAA's y = 0 looks.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\make-smaa-textures.ps1 -From <folder with AreaTex.png and SearchTex.png>
#
# The PNGs used (2026-12-13): ReShade's SweetFX copy (%LOCALAPPDATA%\RHI\reshade\Textures\SweetFX\SweetFX), shipped beside its
# SMAA.fxh = SMAA.hlsl 2.8. Stops if a texture is not what SMAA expects: the area's sizes and an empty blue channel, the
# search's sizes and its three values 0, 127, 254 (it is a 2-bit palette PNG).
param(
    [string]$From = (Join-Path $env:LOCALAPPDATA "RHI\reshade\Textures\SweetFX\SweetFX")
)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName PresentationCore, WindowsBase
$outDir = Join-Path $PSScriptRoot "..\RealLight\Resources\Smaa"
New-Item -ItemType Directory -Force $outDir | Out-Null

function Read-Bgr([string]$path) {
    $fs = [IO.File]::OpenRead($path)
    try {
        $d = [Windows.Media.Imaging.BitmapDecoder]::Create($fs, 'PreservePixelFormat', 'OnLoad')
        $f = $d.Frames[0]
        $c = New-Object Windows.Media.Imaging.FormatConvertedBitmap($f, [Windows.Media.PixelFormats]::Bgr24, $null, 0)
        $stride = $c.PixelWidth * 3
        $px = New-Object byte[] ($stride * $c.PixelHeight)
        $c.CopyPixels($px, $stride, 0)
        return @{ W = $c.PixelWidth; H = $c.PixelHeight; Px = $px }
    } finally { $fs.Close() }
}

$area = Read-Bgr (Join-Path $From "AreaTex.png")
if ($area.W -ne 160 -or $area.H -ne 560) { throw "AreaTex.png is $($area.W) x $($area.H), not 160 x 560" }
$n = $area.W * $area.H
$rg = New-Object byte[] ($n * 2)
$blue = 0; $nonZero = 0
for ($i = 0; $i -lt $n; $i++) {
    $b = $area.Px[$i * 3]; $g = $area.Px[$i * 3 + 1]; $r = $area.Px[$i * 3 + 2]
    if ($b -ne 0) { $blue++ }
    if ($r -ne 0 -or $g -ne 0) { $nonZero++ }
    $rg[$i * 2] = $r; $rg[$i * 2 + 1] = $g
}
if ($blue -ne 0) { throw "AreaTex.png: $blue texels with blue (SMAA's area is R and G only)" }
if ($nonZero -lt $n / 10) { throw "AreaTex.png: only $nonZero texels carry an area" }
[IO.File]::WriteAllBytes((Join-Path $outDir "SmaaArea.bytes"), $rg)

$search = Read-Bgr (Join-Path $From "SearchTex.png")
if ($search.W -ne 64 -or $search.H -ne 16) { throw "SearchTex.png is $($search.W) x $($search.H), not 64 x 16" }
$m = $search.W * $search.H
$r8 = New-Object byte[] $m
$values = @{}
for ($i = 0; $i -lt $m; $i++) {
    $b = $search.Px[$i * 3]; $g = $search.Px[$i * 3 + 1]; $r = $search.Px[$i * 3 + 2]
    # Its palette is red alone (R8 in SMAA's own files); a grey palette would do as well.
    if (-not (($g -eq 0 -and $b -eq 0) -or ($r -eq $g -and $g -eq $b))) { throw "SearchTex.png: texel $i is neither red alone nor grey ($r $g $b)" }
    $r8[$i] = $r
    $values[[int]$r] = 1 + [int]$values[[int]$r]
}
$seen = (@($values.Keys | Sort-Object) -join " ")
if ($seen -ne "0 127 254") { throw "SearchTex.png holds the values $seen, not 0 127 254" }
[IO.File]::WriteAllBytes((Join-Path $outDir "SmaaSearch.bytes"), $r8)

Write-Host ("area: 160 x 560, {0} texels with an area, blue empty -> SmaaArea.bytes ({1} bytes)" -f $nonZero, $rg.Length)
Write-Host ("search: 64 x 16, values {0} ({1}) -> SmaaSearch.bytes ({2} bytes)" -f $seen, ((@($values.Keys | Sort-Object) | ForEach-Object { "$_ x$($values[$_])" }) -join ", "), $r8.Length)
