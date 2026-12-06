# The picture and air SHADERS against the mod's CPU models, in numbers (no pictures): the globals
# as LightController sets them, colours through RealLight/Camera (Picture.Apply on the CPU; and in a
# camera: a sky pixel keeping the game's tonemapper, GameTonemap, a box taking the picture), lit
# grey boxes at known distances and the ground seen from above under RealLight/Air (an image effect
# on the picture: before x Air.TransmittanceRgb + the horizon sky (the model's own), as the
# game's tonemapper shows it (GameTonemap) x the rest, the haze slider at 50% on the clean air
# too), and a sky pixel the air must leave alone -- drawn by Unity 5.6 the way the mod draws them
# (UnityProject\Assets\Editor\PictureShaderTest.cs). Run after build-bundle.ps1 (the shaders
# compile) and a DLL build:
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-picture-shader.ps1

param(
    [string]$Dll = (Join-Path $PSScriptRoot "..\RealLight\bin\Debug\LightAndShade.dll"),
    [string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe"
)
. (Join-Path $PSScriptRoot "unity-api.ps1")

$managed = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
$project = Join-Path $PSScriptRoot "..\UnityProject"
[void][System.Reflection.Assembly]::LoadFrom("$managed\UnityEngine.dll")
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Dll))
$tableType = $asm.GetType('RealLight.Lighting.DaylightTable', $true)
$frameType = $asm.GetType('RealLight.Lighting.LightFrame', $true)
$paramsType = $asm.GetType('RealLight.Lighting.LightParams', $true)
$skyType = $asm.GetType('RealLight.Lighting.RealSky', $true)
$rgbType = $asm.GetType('RealLight.Lighting.Rgb', $true)
$picType = $asm.GetType('RealLight.Lighting.Picture', $true)
$airType = $asm.GetType('RealLight.Lighting.Air', $true)
$inv = [System.Globalization.CultureInfo]::InvariantCulture
function N([double]$v) { return $v.ToString("R", $inv) }
function Rgb([double]$r, [double]$g, [double]$b) { return [Activator]::CreateInstance($rgbType, [object[]]@($r, $g, $b)) }

$failed = 0
$lines = New-Object System.Collections.Generic.List[string]

# Light and Shade's picture (step 9): its constants as CameraTakeover.SetGlobals writes them, the game's
# tonemapper as Hold writes it for what keeps it (the author's camera); the sky's weight 0 for the
# blit (part 4 draws the sky with it at 1), no edge fade, no cover.
foreach ($u in $picType::Uniforms()) { $lines.Add($u.Name + " " + (N $u.X) + " " + (N $u.Y) + " " + (N $u.Z) + " " + (N $u.W)) }
$tm = $asm.GetType('RealLight.Lighting.GameTonemap', $true)::Author
$lines.Add("_RLCamGame " + (N $tm.Exposure) + " " + (N (1.0 / $tm.White)) + " " + (N (1.0 / $tm.Gamma)) + " 1")
$lines.Add("_RLCamGameFilmic " + (N $tm.A) + " " + (N $tm.B) + " " + (N $tm.C) + " " + (N $tm.D))
$lines.Add("_RLCamGameFilmic2 " + (N $tm.E) + " " + (N $tm.F) + " 0 0")
$lines.Add("_RLSkyLutBypass 0")
$lines.Add("_RLCoverOn 0")
$lines.Add("_RLEdgeFade 0 0 0 0")
$lines.Add("_RLCamLights 0 " + (N $picType::LightPurityFrom) + " " + (N $picType::LightPurityTo) + " -1")
$colours = @(@(0, 0, 0), @(0.02, 0.02, 0.02), @(0.18, 0.18, 0.18), @(0.5, 0.4, 0.3), @(0.9, 0.9, 0.9), @(0.25, 0.35, 0.6), @(3, 2.5, 2), @(10, 10, 10),
    @(0.1, 0.25, 0.9), @(0.3, 0.6, 1.8),
    # Coloured lights (2026-11-03): a red light at the saturation, one drifting 10% toward white, a
    # green signal, a sodium lamp's orange, a warm window (left to the picture: not pure enough).
    @(6, 0, 0), @(6, 0.6, 0.6), @(0.05, 2, 0.1), @(1, 0.32, 0.03), @(1, 0.7, 0.4))
foreach ($c in $colours) { $lines.Add("colour " + (N $c[0]) + " " + (N $c[1]) + " " + (N $c[2])) }

# The real sky's globals (sun 50 degrees towards +x, 60 km), as SkyOverlay.SetGlobals writes them,
# and the air's, as AirOverlay.SetGlobals does (clear sky: the air's colour is the sky's).
$vis = 60.0
$table = $tableType::Build($vis, 0.15)
$p = [Activator]::CreateInstance($paramsType)
$bm = Rgb 0.0036 0.0036 0.0036
$f = $frameType::Compute($table, $p, [Math]::Sin(50 * [Math]::PI / 180), $bm, 2.0)
$sky = $skyType::Build(50.0, $skyType::TurbidityFor($vis, 1.0), 0.15, $table.WhiteXyz, $f.ClearSkyLight)
$h = 50 * [Math]::PI / 180
$sun = [double[]]@(([Math]::Cos($h)), ([Math]::Sin($h)), 0.0)
foreach ($u in $sky.Uniforms(1.0)) { $lines.Add($u.Name + " " + (N $u.X) + " " + (N $u.Y) + " " + (N $u.Z) + " " + (N $u.W)) }
# The air takes the sky's colour as the sky is drawn: the model's own (no look since 2026-11-14), the
# haze fading toward the sky as shown.
$lines.Add("_RLSunDir " + (N $sun[0]) + " " + (N $sun[1]) + " 0 1")
$lines.Add("_RLSkyParams 1 " + (N ([Math]::Cos(0.4 * [Math]::PI / 180))) + " 0 0")
# The haze slider at 50%: the haze and the clean air both halved, as AirOverlay.SetGlobals writes them.
$haze = 0.5
$sigma = $airType::AerosolSigma($vis, $haze)
$lines.Add("_RLAirSigma " + (N $sigma) + " " + (N ($airType::RayleighSigma * $haze)) + " " + (N (1.0 / $airType::AerosolHeight)) + " " + (N (1.0 / $airType::RayleighHeight)))
$rayleigh = $airType::RayleighRgb; $aerosol = $airType::AerosolSpectrum
# The Haze starts at row at 300 m (.w): every air check below is on the path past it.
$airStart = 300.0
$lines.Add("_RLAirRayleigh " + (N ($rayleigh.R * $haze)) + " " + (N ($rayleigh.G * $haze)) + " " + (N ($rayleigh.B * $haze)) + " " + (N $airStart))
$lines.Add("_RLAirAerosol " + (N ($aerosol.R * $sigma)) + " " + (N ($aerosol.G * $sigma)) + " " + (N ($aerosol.B * $sigma)) + " 0")
$lines.Add("_RLAirParams 1 0 1 0")
$lines.Add("_RLAirCloud 1 1 1 0")
# The game's tonemapper as the author's camera has it (AirOverlay.SetCamera; globals in the test).
$lines.Add("_RLAirTonemap " + (N $tm.Exposure) + " " + (N (1.0 / $tm.White)) + " " + (N (1.0 / $tm.Gamma)) + " 1")
$lines.Add("_RLAirFilmic " + (N $tm.A) + " " + (N $tm.B) + " " + (N $tm.C) + " " + (N $tm.D))
$lines.Add("_RLAirFilmic2 " + (N $tm.E) + " " + (N $tm.F) + " 0 0")
$height = 50.0
$lines.Add("height " + (N $height))
$boxes = @(2000.0, 8000.0)
foreach ($d in $boxes) { $lines.Add("box " + (N $d)) }
$slantHeight = 500.0; $slantPitch = 10.0
$lines.Add("slant " + (N $slantHeight) + " " + (N $slantPitch))
# The light shafts (step 11d): the sun's share of the air's light the shadowed air loses, the sun the
# shadow heights are for (the air's sun).
$shaftK = 0.6
$lines.Add("shafts " + (N $shaftK))
# The sky's wash round a bright sun (2026-11-14; GameTonemap.Wash): a white card of 0.02 puts the sky pixel and the
# air's sky colour well into it (the tests' sky is drawn at brightness 1); off for every other check.
$washCard = 0.02
$tmType = $asm.GetType('RealLight.Lighting.GameTonemap', $true)
$tmWash = $tmType::Author; $tmWash.WashCard = $washCard
$lines.Add("wash " + (N (1.0 / $washCard)) + " " + (N $tmType::WashFrom) + " " + (N (1.0 / [Math]::Log($tmType::WashTo / $tmType::WashFrom))) + " 1")
$lines.Add("_RLCitySun " + (N $sun[0]) + " " + (N $sun[1]) + " " + (N $sun[2]) + " 1")
[System.IO.File]::WriteAllLines((Join-Path $project "picture-test-input.txt"), $lines)

$out = Join-Path $project "picture-test-output.txt"
if (Test-Path $out) { Remove-Item $out -Force }
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "PictureShaderTest.Run",
    "-logFile", "`"$(Join-Path $project 'picture-test.log')`"")
Test-UnityApi (Join-Path $project 'picture-test.log')
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\picture-test.log"; exit 1 }
$got = Get-Content $out
$got | Where-Object { $_ -like "shader *" -or $_ -like "EXCEPTION*" } | ForEach-Object { Write-Host $_ }
if ($got | Where-Object { $_ -like "EXCEPTION*" }) { $failed++ }

function Parse([string[]]$q, [int]$at) { return @([double]::Parse($q[$at], $inv), [double]::Parse($q[$at + 1], $inv), [double]::Parse($q[$at + 2], $inv)) }

# (1) The picture: within 0.002 of the CPU's display-linear value (float pow and exp on the GPU).
$i = 0
foreach ($line in ($got | Where-Object { $_ -like "colour *" })) {
    $q = $line.Split(' ')
    $in = Parse $q 1; $g = Parse $q 5
    $e = $picType::Apply((Rgb $in[0] $in[1] $in[2]))
    $worst = [Math]::Max([Math]::Abs($g[0] - $e.R), [Math]::Max([Math]::Abs($g[1] - $e.G), [Math]::Abs($g[2] - $e.B)))
    $ok = $worst -lt 0.002
    if (-not $ok) { $failed++ }
    Write-Host ("{0}  picture ({1,5} {2,5} {3,5})  shader {4,7:F4} {5,7:F4} {6,7:F4}  model {7,7:F4} {8,7:F4} {9,7:F4}  off {10:F5}" -f `
        $(if ($ok) { "ok  " } else { "FAIL" }), $in[0], $in[1], $in[2], $g[0], $g[1], $g[2], $e.R, $e.G, $e.B, $worst)
    $i++
}
if ($i -ne $colours.Count) { Write-Host "FAIL  $i of $($colours.Count) colours came back"; $failed++ }

# (1b) Coloured lights: every pixel an emitter, the row at 100% -- Picture.ApplyWithLights; a red
# light red (no green or blue), the warm window as the picture has it.
$i = 0
$lightGot = @{}
foreach ($line in ($got | Where-Object { $_ -like "light *" })) {
    $q = $line.Split(' ')
    $in = Parse $q 1; $g = Parse $q 5
    $e = $picType::ApplyWithLights((Rgb $in[0] $in[1] $in[2]), 1.0, 1.0)
    $worst = [Math]::Max([Math]::Abs($g[0] - $e.R), [Math]::Max([Math]::Abs($g[1] - $e.G), [Math]::Abs($g[2] - $e.B)))
    $ok = $worst -lt 0.002
    if (-not $ok) { $failed++ }
    Write-Host ("{0}  coloured light ({1,5} {2,5} {3,5})  shader {4,7:F4} {5,7:F4} {6,7:F4}  model {7,7:F4} {8,7:F4} {9,7:F4}  off {10:F5}" -f `
        $(if ($ok) { "ok  " } else { "FAIL" }), $in[0], $in[1], $in[2], $g[0], $g[1], $g[2], $e.R, $e.G, $e.B, $worst)
    $lightGot[("{0},{1},{2}" -f $in[0], $in[1], $in[2])] = $g
    $i++
}
if ($i -ne $colours.Count) { Write-Host "FAIL  $i of $($colours.Count) coloured lights came back"; $failed++ }
$red = $lightGot["6,0,0"]; $window = $lightGot["1,0.7,0.4"]; $grey = $lightGot["0.18,0.18,0.18"]
$filmRed = $picType::Apply((Rgb 6 0 0)); $filmWindow = $picType::Apply((Rgb 1 0.7 0.4)); $filmGrey = $picType::Apply((Rgb 0.18 0.18 0.18))
$okRed = $red -and $red[0] -gt 0.98 -and $red[1] -lt 0.005 -and $red[2] -lt 0.005
Write-Host ("{0}  a red light (6 HDR) shows red: {1:F3} {2:F3} {3:F3} (the picture alone {4:F3} {5:F3} {6:F3})" -f $(if ($okRed) { "ok  " } else { "FAIL" }), $red[0], $red[1], $red[2], $filmRed.R, $filmRed.G, $filmRed.B)
if (-not $okRed) { $failed++ }
$okSame = $window -and $grey -and [Math]::Abs($window[0] - $filmWindow.R) -lt 0.002 -and [Math]::Abs($window[2] - $filmWindow.B) -lt 0.002 -and [Math]::Abs($grey[1] - $filmGrey.G) -lt 0.002
Write-Host ("{0}  a warm window and a grey keep the picture's colour, emitters or not" -f $(if ($okSame) { "ok  " } else { "FAIL" }))
if (-not $okSame) { $failed++ }

# (2) The air on the picture: before x transmittance + the horizon sky in the ray's direction (from
# 2 degrees up) as the tonemapper shows it x (1 - transmittance), by channel,
# within 0.002 + 1%.
function AirModel($before, [double[]]$dir, [double]$y0, [double]$y1, [double]$distance, $tone = $null, [double]$gain = 1.0) {
    if (-not $tone) { $tone = $tm }
    $lift = $airType::HorizonLift
    $a = @($dir[0], [Math]::Max($dir[1], $lift), $dir[2]); $len = [Math]::Sqrt($a[0] * $a[0] + $a[1] * $a[1] + $a[2] * $a[2])
    $shown = $tone.Show($sky.Colour([double[]]@(($a[0] / $len), ($a[1] / $len), ($a[2] / $len)), $sun) * $gain)
    $tr = $airType::TransmittanceRgb($y0, $y1, $distance, $sigma, $haze, $airStart)
    return @{ T = $tr.Luminance; E = @(($before[0] * $tr.R + $shown.R * (1 - $tr.R)), ($before[1] * $tr.G + $shown.G * (1 - $tr.G)), ($before[2] * $tr.B + $shown.B * (1 - $tr.B))) }
}
function AirCheck([string]$what, $before, $after, $model) {
    $e = $model.E; $worst = 0.0
    foreach ($k in 0..2) { $off = [Math]::Abs($after[$k] - $e[$k]) / (0.002 + 0.01 * [Math]::Abs($e[$k])); if ($off -gt $worst) { $worst = $off } }
    $ok = $worst -le 1.0 -and $before[0] -gt 0.01
    if (-not $ok) { $script:failed++ }
    Write-Host ("{0}  air {1} (keeps {2:P0})  before {3,6:F4} {4,6:F4} {5,6:F4}  shader {6,6:F4} {7,6:F4} {8,6:F4}  model {9,6:F4} {10,6:F4} {11,6:F4}  {12:F2} of the tolerance" -f `
        $(if ($ok) { "ok  " } else { "FAIL" }), $what, $model.T, $before[0], $before[1], $before[2], $after[0], $after[1], $after[2], $e[0], $e[1], $e[2], $worst)
}
$tanHalf = [Math]::Tan(15.0 * [Math]::PI / 180)
$i = 0
foreach ($line in ($got | Where-Object { $_ -like "box *" })) {
    $q = $line.Split(' ')
    $d = [double]::Parse($q[1], $inv); $x = [int]$q[2]; $b = Parse $q 4; $g = Parse $q 8
    $sx = ((($x + 0.5) / 65.0) * 2.0 - 1.0) * $tanHalf
    $dl = [Math]::Sqrt(1.0 + $sx * $sx)
    AirCheck ("at {0,5} m, pixel {1,2}" -f $d, $x) $b $g (AirModel $b @(($sx / $dl), 0.0, (1.0 / $dl)) $height $height ($d * $dl))
    $i++
}
if ($i -ne 2 * $boxes.Count) { Write-Host "FAIL  $i of $(2 * $boxes.Count) box pixels came back"; $failed++ }
$washLine = $got | Where-Object { $_ -like "airwash *" }
if ($washLine) {
    $q = $washLine.Split(' ')
    $d = [double]::Parse($q[1], $inv); $b = Parse $q 4; $g = Parse $q 8
    $sx = (((32 + 0.5) / 65.0) * 2.0 - 1.0) * $tanHalf
    $dl = [Math]::Sqrt(1.0 + $sx * $sx)
    AirCheck ("at {0,5} m with the sky's wash (a white card {1}; exposed x8, a channel at the ceiling)" -f $d, $washCard) $b $g (AirModel $b @(($sx / $dl), 0.0, (1.0 / $dl)) $height $height ($d * $dl) $tmWash 8.0)
}
else { Write-Host "FAIL  no airwash line"; $failed++ }
$slantLine = $got | Where-Object { $_ -like "slant before *" }
if ($slantLine) {
    $q = $slantLine.Split(' ')
    $b = Parse $q 2; $g = Parse $q 6
    $p = $slantPitch * [Math]::PI / 180
    AirCheck ("on the ground {0:F0} m below, {1:F0} deg down" -f $slantHeight, $slantPitch) $b $g (AirModel $b @(0.0, (-[Math]::Sin($p)), ([Math]::Cos($p))) $slantHeight 0.0 ($slantHeight / [Math]::Sin($p)))
}
else { Write-Host "FAIL  no slant line"; $failed++ }

# (3) The sky pixel, before and after the air.
$skyLine = $got | Where-Object { $_ -like "sky before *" }
if ($skyLine) {
    $q = $skyLine.Split(' ')
    $b = Parse $q 2; $a = Parse $q 6
    $diff = [Math]::Max([Math]::Abs($a[0] - $b[0]), [Math]::Max([Math]::Abs($a[1] - $b[1]), [Math]::Abs($a[2] - $b[2])))
    $ok = $diff -lt 1e-5
    if (-not $ok) { $failed++ }
    Write-Host ("{0}  a sky pixel is left alone by the air (off by {1:E1})" -f $(if ($ok) { "ok  " } else { "FAIL" }), $diff)
}
else { Write-Host "FAIL  no sky line"; $failed++ }

# (5) The light shafts: the box 2 km ahead with the ray in the city's shadow (all of it, none, its
# first 1000 m) against the CPU's march -- 16 steps from each half-size texel's own start (interleaved
# gradient noise at its centre, frame 0), each weighted by the in-scatter its stretch gives (exp of
# minus the luminance-weighted optical depth), the shadow heights read between texel centres; the
# texels blurred both ways (9 taps, a Gaussian of 2 texels; one depth on the box's face) and read
# bilinear at the test pixel (65 px wide: half size 32, the pixel at 15.5) -- the air's light
# x (1 - k (1 - the sunlit share)), within 0.002 + 1%.
function Frac([double]$v) { return $v - [Math]::Floor($v) }
function ShaftStart([double]$x, [double]$y) { return Frac (52.9829189 * (Frac ($x * 0.06711056 + $y * 0.00583715))) }
function ShaftLitAt([double]$edge, [double]$distance, [double]$start) {
    $w = @(0.2126, 0.7152, 0.0722)
    $before = 1.0; $lit = 0.0; $total = 0.0
    for ($j = 0; $j -lt 16; $j++) {
        $s = $distance * ($j + 1) / 16
        $tr = $airType::TransmittanceRgb($height, $height, $s, $sigma, $haze, $airStart)
        $after = [Math]::Exp($w[0] * [Math]::Log($tr.R) + $w[1] * [Math]::Log($tr.G) + $w[2] * [Math]::Log($tr.B))
        $z = $distance * ($j + $start) / 16
        $fz = ($z + 1000.0) / 62.5 - 0.5; $z0 = [Math]::Floor($fz); $t = $fz - $z0
        $s0 = if (-1000.0 + ([Math]::Max(0, [Math]::Min(63, $z0)) + 0.5) * 62.5 -lt $edge) { 10000.0 } else { -10000.0 }
        $s1 = if (-1000.0 + ([Math]::Max(0, [Math]::Min(63, $z0 + 1)) + 0.5) * 62.5 -lt $edge) { 10000.0 } else { -10000.0 }
        $sh = $s0 + ($s1 - $s0) * $t
        $v = [Math]::Max(0.0, [Math]::Min(1.0, ($height - $sh) / 2.0 + 0.5))
        $lit += ($before - $after) * $v; $total += $before - $after; $before = $after
    }
    return $lit / [Math]::Max($total, 1e-6)
}
function ShaftLit([double]$edge, [double]$distance) {
    $g = @(-4..4 | ForEach-Object { [Math]::Exp(-$_ * $_ / 8.0) }); $gs = ($g | Measure-Object -Sum).Sum
    $wx = @{}
    for ($i = 11; $i -le 20; $i++) {
        $v = 0.0
        foreach ($c in 15, 16) { $k = $i - $c; if ([Math]::Abs($k) -le 4) { $v += 0.5 * $g[$k + 4] / $gs } }
        $wx[$i] = $v
    }
    $sum = 0.0
    for ($ix = 11; $ix -le 20; $ix++) {
        for ($iy = 11; $iy -le 20; $iy++) {
            $sum += $wx[$ix] * $wx[$iy] * (ShaftLitAt $edge $distance (ShaftStart ($ix + 0.5) ($iy + 0.5)))
        }
    }
    return $sum
}
$shaftLines = @($got | Where-Object { $_ -like "shaft *" })
if ($shaftLines.Count -ne 3) { Write-Host "FAIL  $($shaftLines.Count) of 3 shaft lines came back"; $failed++ }
foreach ($line in $shaftLines) {
    $q = $line.Split(' ')
    $band = $q[1]; $b = Parse $q 3; $g = Parse $q 7
    $edge = switch ($band) { 'all' { 1e9 } 'first' { 1000.0 } default { -1e9 } }
    $lit = ShaftLit $edge 2000.0
    $m = AirModel $b @(0.0, 0.0, 1.0) $height $height 2000.0
    $tr = $airType::TransmittanceRgb($height, $height, 2000.0, $sigma, $haze, $airStart)
    $trs = @($tr.R, $tr.G, $tr.B)
    $keep = 1.0 - $shaftK * (1.0 - $lit)
    $model = @{ T = $m.T; E = @(0..2 | ForEach-Object { $b[$_] * $trs[$_] + ($m.E[$_] - $b[$_] * $trs[$_]) * $keep }) }
    AirCheck ("with light shafts, the ray {0} in shadow ({1:P0} of its light sunlit, the air's light x{2:F3})" -f $band, $lit, $keep) $b $g $model
}

# (4) The picture in a camera: the sky (its bypass at 1) as the game's tonemapper shows it, a box
# straight ahead as the picture -- within 0.002 + 1% of the CPU, from the same half-float frame.
# (5) The sky wholly covered (clouds): none of the cover on the picture (the twilight) as the sky,
# all of it (the day) as the city.
foreach ($what in @(@('picsky', 'the sky keeps the game''s tonemapper'), @('picwash', 'the sky x8 with the wash round a bright sun (GameTonemap.Wash: a channel at the ceiling)'), @('picwashdim', 'the sky x1 with the wash on: no channel near the ceiling, unwashed'), @('picbox', 'a box takes the picture'),
                    @('piccover0', 'clouds over the sky at twilight take the sky''s curve'), @('piccover1', 'clouds over the sky by day take the picture'))) {
    $pl = $got | Where-Object { $_ -like ($what[0] + " before *") }
    if (-not $pl) { Write-Host ("FAIL  no {0} line" -f $what[0]); $failed++; continue }
    $q = $pl.Split(' ')
    $b = Parse $q 2; $a = Parse $q 6
    $e = if ($what[0] -eq 'picwash' -or $what[0] -eq 'picwashdim') { $tmWash.Show((Rgb $b[0] $b[1] $b[2])) } elseif ($what[0] -eq 'picsky' -or $what[0] -eq 'piccover0') { $tm.Show((Rgb $b[0] $b[1] $b[2])) } else { $picType::Apply((Rgb $b[0] $b[1] $b[2])) }
    $ev = @($e.R, $e.G, $e.B); $worst = 0.0
    foreach ($k in 0..2) { $off = [Math]::Abs($a[$k] - $ev[$k]) / (0.002 + 0.01 * [Math]::Abs($ev[$k])); if ($off -gt $worst) { $worst = $off } }
    $ok = $worst -le 1.0 -and $b[0] -gt 0.01
    if (-not $ok) { $failed++ }
    Write-Host ("{0}  {1}  before {2,6:F4} {3,6:F4} {4,6:F4}  shader {5,6:F4} {6,6:F4} {7,6:F4}  model {8,6:F4} {9,6:F4} {10,6:F4}  {11:F2} of the tolerance" -f `
        $(if ($ok) { "ok  " } else { "FAIL" }), $what[1], $b[0], $b[1], $b[2], $a[0], $a[1], $a[2], $ev[0], $ev[1], $ev[2], $worst)
}

# (6) The wash's gate: x8, a channel at the ceiling, the wash moves the colour (not a vacuous match); x1, nothing near
# the ceiling, the colour exactly as unwashed, many white cards over or not.
$pw = $got | Where-Object { $_ -like "picwash before *" }; $pd = $got | Where-Object { $_ -like "picwashdim before *" }
if ($pw -and $pd) {
    $q = $pw.Split(' '); $b = Parse $q 2; $a = Parse $q 6
    $plain = $tm.Show((Rgb $b[0] $b[1] $b[2])); $moved = [Math]::Max([Math]::Abs($a[0] - $plain.R), [Math]::Max([Math]::Abs($a[1] - $plain.G), [Math]::Abs($a[2] - $plain.B)))
    $top = [Math]::Max($plain.R, [Math]::Max($plain.G, $plain.B)); $cards = (Rgb $b[0] $b[1] $b[2]).Luminance / $washCard
    $q2 = $pd.Split(' '); $b2 = Parse $q2 2; $a2 = Parse $q2 6
    $plain2 = $tm.Show((Rgb $b2[0] $b2[1] $b2[2])); $moved2 = [Math]::Max([Math]::Abs($a2[0] - $plain2.R), [Math]::Max([Math]::Abs($a2[1] - $plain2.G), [Math]::Abs($a2[2] - $plain2.B)))
    $top2 = [Math]::Max($plain2.R, [Math]::Max($plain2.G, $plain2.B)); $cards2 = (Rgb $b2[0] $b2[1] $b2[2]).Luminance / $washCard
    $ok = $moved -gt 0.01 -and $top -ge 0.95 -and $moved2 -lt 0.002 + 0.01 * $top2 -and $top2 -lt 0.8 -and $cards2 -gt $tmType::WashFrom
    if (-not $ok) { $failed++ }
    Write-Host ("{0}  the wash's gate: at the ceiling (top {1:F2}, {2:F0} cards) moved {3:F3}; under it (top {4:F2}, {5:F0} cards) moved {6:F4}" -f `
        $(if ($ok) { "ok  " } else { "FAIL" }), $top, $cards, $moved, $top2, $cards2, $moved2)
}
else { Write-Host "FAIL  no picwash / picwashdim lines"; $failed++ }

Remove-Item (Join-Path $project "picture-test-input.txt"), (Join-Path $project "picture-test-output.txt") -ErrorAction SilentlyContinue
Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
