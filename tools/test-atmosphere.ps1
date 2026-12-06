# One atmosphere (step 11c: Lighting\Atmosphere.cs, AtmosphereSky.cs, UnityProject\Assets\RealLight\
# Atmosphere.shader + .cginc -- Bruneton's precomputed scattering): the mod's own plan drawn by Unity
# 5.6 (UnityProject\Assets\Editor\AtmosphereShaderTest.cs), the tables read back and checked in
# numbers against the CPU's integrals, then the finished sky measured. Run after build-bundle.ps1
# and a DLL build:
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-atmosphere.ps1 [-Visibility 100] [-Haze 0] [-Ground 0.4]
#
# Checked: the transmittance table = the CPU's 500-step integral at its texels (the spectral set's
# and the finished RGB one, within 1e-3 down to 1%); the first order of scattering (Rayleigh and
# Mie) = the CPU's integral reading the same transmittance table (the port: within 1%; against
# every transmittance integrated afresh -- the method's own error -- printed); the finished sky's
# irradiance on the level = its radiance over the hemisphere (one order fewer: within 5%); the sky
# shader (RealSky.cginc's RLSkyColourAt from the tables, the model's own colour) = RealSky.ColourAt on
# the CPU (within 1% of the luminance). Measured (printed): the sky's light against the daylight
# table's (SPCTRAL2), the horizon over the zenith against the CIE clear sky the fitted sky takes,
# the zenith's colour, the twilight's fall and colours.

param(
    [double]$Visibility = 100.0,
    [double]$Haze = 0.0,
    [double]$Ground = 0.4,
    [string]$Dll = (Join-Path $PSScriptRoot "..\RealLight\bin\Debug\LightAndShade.dll"),
    [string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe"
)
. (Join-Path $PSScriptRoot "unity-api.ps1")

$managed = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
$project = Join-Path $PSScriptRoot "..\UnityProject"
[void][System.Reflection.Assembly]::LoadFrom("$managed\UnityEngine.dll")
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Dll))
$atmoType = $asm.GetType('RealLight.Lighting.Atmosphere', $true)
$skyType = $asm.GetType('RealLight.Lighting.AtmosphereSky', $true)
$tableType = $asm.GetType('RealLight.Lighting.DaylightTable', $true)
$realSkyType = $asm.GetType('RealLight.Lighting.RealSky', $true)
$rgbType = $asm.GetType('RealLight.Lighting.Rgb', $true)
$inv = [System.Globalization.CultureInfo]::InvariantCulture
function N([double]$v) { return $v.ToString("R", $inv) }

$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}

$atmo = $atmoType::Build($Visibility, $Haze, $Ground)
Write-Host ("atmosphere: visibility {0} km, haze {1:P0}, ground {2:P0} -> aerosol depth at 550 nm {3:F3}; {4} steps, {5} draws" -f `
    $Visibility, $Haze, $Ground, $atmo.AerosolDepth550, $atmo.Plan.Count, $atmo.DrawCount)

# ---- the plan, as the mod would draw it --------------------------------------------------------
$lines = New-Object System.Collections.Generic.List[string]
for ($set = 0; $set -le $atmoType::RgbSet; $set++) {
    foreach ($u in $atmo.Uniforms($set)) { $lines.Add("uniform $set $($u.Name) " + (N $u.X) + " " + (N $u.Y) + " " + (N $u.Z) + " " + (N $u.W)) }
}
$singleAt = -1
for ($i = 0; $i -lt $atmo.Plan.Count; $i++) {
    $s = $atmo.Plan[$i]
    $lines.Add("step " + ($s.Name -replace ' ', '_') + " $($s.Pass) " + [int]$s.Volume + " " + [int]$s.Clear + " $($s.Order) $($s.Set) " + (($s.Targets | ForEach-Object { "$_" }) -join ','))
    if ($singleAt -lt 0 -and $s.Name -eq 'single scattering') { $singleAt = $i }
}
$lines.Add("dump 0 Transmittance")
$lines.Add("dump $singleAt DeltaRayleigh")
$lines.Add("dump $singleAt DeltaMie")

# The sky drawn from the tables (RealSky.cginc's RLSkyColourAt) against RealSky.ColourAt: the
# model's own colour at brightness 0.85, the sun 25 degrees up, the camera 300 m up, directions all round
# and down to the horizon, and "the sky carried on" below it (the height mirrored).
$brightness = 0.85; $altitude = 0.3
$white = $tableType::Build($Visibility, $Ground).WhiteXyz
$e = 25 * [Math]::PI / 180; $a = 30 * [Math]::PI / 180
$sunWorld = [double[]]@(([Math]::Cos($e) * [Math]::Cos($a)), [Math]::Sin($e), ([Math]::Cos($e) * [Math]::Sin($a)))
$noTables = $skyType.GetConstructors()[0].Invoke(@($atmo, [float[]]@(0), [float[]]@(0), [float[]]@(0), [float[]]@(0)))
$scaleSky = $realSkyType::FromAtmosphere($noTables, 25.0, $white, $altitude)
foreach ($u in $scaleSky.Uniforms($brightness)) { $lines.Add("global $($u.Name) " + (N $u.X) + " " + (N $u.Y) + " " + (N $u.Z) + " " + (N $u.W)) }
$lines.Add("global _RLSunDir " + (N $sunWorld[0]) + " " + (N $sunWorld[1]) + " " + (N $sunWorld[2]) + " 1")
$lines.Add("global _RLSkyParams 1 " + (N ([Math]::Cos(0.25 * [Math]::PI / 180))) + " 0 0")
$skyCases = New-Object System.Collections.Generic.List[object]
foreach ($elev in 0, 2, 5, 10, 20, 35, 60, 89) {
    foreach ($az in 0, 30, 120, 210, 300) {
        $ee = $elev * [Math]::PI / 180; $aa = $az * [Math]::PI / 180
        $skyCases.Add([double[]]@(([Math]::Cos($ee) * [Math]::Cos($aa)), [Math]::Sin($ee), ([Math]::Cos($ee) * [Math]::Sin($aa)), [Math]::Sin($ee)))
    }
}
foreach ($elev in -3, -15, -40) {
    foreach ($az in 30, 210) {
        $ee = $elev * [Math]::PI / 180; $aa = $az * [Math]::PI / 180
        $skyCases.Add([double[]]@(([Math]::Cos($ee) * [Math]::Cos($aa)), [Math]::Sin($ee), ([Math]::Cos($ee) * [Math]::Sin($aa)), -[Math]::Sin($ee)))
    }
}
foreach ($c in $skyCases) { $lines.Add("skydir " + (N $c[0]) + " " + (N $c[1]) + " " + (N $c[2]) + " " + (N $c[3])) }
# Cinematic's grade on the same sky (2026-11-25), at three reference levels so that every part of the law is met: x the
# weight, y Yref, z R, w the purple light's share.
$styleCases = @(@(0.8, 0.3, 0.18, 0.7), @(0.8, 1.5, 0.9, 0.7), @(1.0, 6.0, 3.0, 0.0))
foreach ($sc in $styleCases) { $lines.Add("style " + (N $sc[0]) + " " + (N $sc[1]) + " " + (N $sc[2]) + " " + (N $sc[3])) }
[System.IO.File]::WriteAllLines((Join-Path $project "atmosphere-input.txt"), $lines)

$out = Join-Path $project "atmosphere-test-output.txt"
if (Test-Path $out) { Remove-Item $out -Force }
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -PassThru -ArgumentList @(
    $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "AtmosphereShaderTest.Run",
    "-logFile", "`"$(Join-Path $project 'atmosphere-test.log')`"")
if (-not $proc.WaitForExit(600000)) { $proc.Kill(); Write-Host "FAIL  Unity did not finish in 10 minutes"; exit 1 }
Test-UnityApi (Join-Path $project 'atmosphere-test.log')
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\atmosphere-test.log"; exit 1 }
$got = Get-Content $out
$got | ForEach-Object { Write-Host "      $_" }
if ($got | Where-Object { $_ -like "EXCEPTION*" -or $_ -like "*MISSING*" -or $_ -like "*supported=False*" }) { Write-Host "FAIL  the editor run"; exit 1 }

function Floats([string]$name) {
    $bytes = [System.IO.File]::ReadAllBytes((Join-Path $project $name))
    $f = New-Object float[] ($bytes.Length / 4)
    [System.Buffer]::BlockCopy($bytes, 0, $f, 0, $bytes.Length)
    return , $f
}

# ---- the transmittance against the CPU's integral --------------------------------------------
function TransmittanceCheck([float[]]$table, [int]$set, [string]$what) {
    $worst = 0.0; $at = ''
    for ($y = 0; $y -lt 64; $y += 3) {
        for ($x = 0; $x -lt 256; $x += 9) {
            $r = 0.0; $mu = 0.0
            $atmoType::TransmittanceRMu(($x + 0.5) / 256, ($y + 0.5) / 64, [ref]$r, [ref]$mu)
            $want = $atmo.Transmittance($set, $r, $mu)
            for ($c = 0; $c -lt 3; $c++) {
                $have = [double]$table[($y * 256 + $x) * 3 + $c]
                # Relative, down to 1% (below it float32's sum of 500 steps is its own error).
                $d = [Math]::Abs($have - $want[$c]) / [Math]::Max($want[$c], 0.01)
                if ($d -gt $worst) { $worst = $d; $at = "texel $x,$y (r {0:F1} km, mu {1:F3}) channel $c`: {2:E3} for {3:E3}" -f $r, $mu, $have, $want[$c] }
            }
        }
    }
    Check "transmittance table, $what = the CPU's integral" ($worst -lt 1e-3) ("worst {0:E1} relative ({1})" -f $worst, $at)
}
TransmittanceCheck (Floats "atmo-dump-0-Transmittance.bin") 0 "the first spectral set"
TransmittanceCheck (Floats "atmo-Transmittance.bin") $atmoType::RgbSet "the finished one (680/550/440 nm)"

# ---- the first order of scattering ---------------------------------------------------------------
[float[]]$dr = Floats "atmo-dump-$singleAt-DeltaRayleigh.bin"
[float[]]$dm = Floats "atmo-dump-$singleAt-DeltaMie.bin"
[float[]]$t0 = Floats "atmo-dump-0-Transmittance.bin"
$rayleigh = New-Object double[] 3; $mie = New-Object double[] 3
# The port: the CPU reading the same transmittance table as the GPU (only filtering and float32
# apart). The method: against every transmittance integrated afresh -- Bruneton's tables lose
# most near the horizon and through the whole air (a camera in the city reads the slices near the
# ground), printed only.
foreach ($band in @(@{ Name = 'the port, every slice (the same transmittance table)'; Slices = @(0, 1, 2, 3, 7, 19, 31); Table = $t0; Limit = 0.01 },
                    @{ Name = 'the method near the ground (slices 0-3; transmittance integrated afresh)'; Slices = @(0, 1, 2, 3); Table = $null; Limit = 1.0 },
                    @{ Name = 'the method up to the top of the air'; Slices = @(7, 19, 31); Table = $null; Limit = 1.0 })) {
    $worstR = 0.0; $worstM = 0.0; $atR = ''; $atM = ''; $n = 0
    foreach ($z in $band.Slices) {
        foreach ($y in 2, 30, 60, 66, 90, 125) {
            foreach ($x in 3, 45, 100, 166, 230) {
                $r = 0.0; $mu = 0.0; $muS = 0.0; $nu = 0.0; $ground = $false
                $atmoType::ScatteringTexel($x, $y, $z, [ref]$r, [ref]$mu, [ref]$muS, [ref]$nu, [ref]$ground)
                $atmo.SingleScattering(0, $r, $mu, $muS, $nu, $ground, $band.Table, $rayleigh, $mie)
                $o = (($z * 128 + $y) * 256 + $x) * 3
                for ($c = 0; $c -lt 3; $c++) {
                    if ($rayleigh[$c] -gt 1e-5) {
                        $d = [Math]::Abs($dr[$o + $c] - $rayleigh[$c]) / $rayleigh[$c]
                        if ($d -gt $worstR) { $worstR = $d; $atR = "texel $x,$y,$z (mu {0:F3}, mu_s {1:F3}, nu {2:F3}): {3:E3} for {4:E3}" -f $mu, $muS, $nu, $dr[$o + $c], $rayleigh[$c] }
                    }
                    if ($mie[$c] -gt 1e-5) {
                        $d = [Math]::Abs($dm[$o + $c] - $mie[$c]) / $mie[$c]
                        if ($d -gt $worstM) { $worstM = $d; $atM = "texel $x,$y,$z (mu {0:F3}, mu_s {1:F3}): {2:E3} for {3:E3}" -f $mu, $muS, $dm[$o + $c], $mie[$c] }
                    }
                }
                $n++
            }
        }
    }
    if ($band.Limit -lt 1.0) {
        Check ("single Rayleigh scattering = the CPU's, {0}" -f $band.Name) ($worstR -lt $band.Limit) ("$n texels, worst {0:P2} ({1})" -f $worstR, $atR)
        Check ("single Mie scattering = the CPU's, {0}" -f $band.Name) ($worstM -lt $band.Limit) ("worst {0:P2} ({1})" -f $worstM, $atM)
    }
    else {
        Write-Host ("      {0}: Rayleigh worst {1:P2} ({2}); Mie worst {3:P2} ({4})" -f $band.Name, $worstR, $atR, $worstM, $atM)
    }
}

# ---- the finished sky ----------------------------------------------------------------------------
[float[]]$tT = Floats "atmo-Transmittance.bin"
[float[]]$tS = Floats "atmo-Scattering.bin"
[float[]]$tM = Floats "atmo-SingleMie.bin"
[float[]]$tI = Floats "atmo-Irradiance.bin"
$sky = $skyType.GetConstructors()[0].Invoke(@($atmo, $tT, $tS, $tM, $tI))
$refY = $sky.ReferenceSun[1]

# The sky shader = the CPU's sky (x the brightness the shader carries).
$cpuSky = $realSkyType::FromAtmosphere($sky, 25.0, $white, $altitude)
$worst = 0.0; $worstAt = ''
for ($k = 0; $k -lt $skyCases.Count; $k++) {
    $q = ($got | Where-Object { $_ -like "sky $k *" }).Split(' ')
    $gpu = [double[]]@([double]::Parse($q[2], $inv), [double]::Parse($q[3], $inv), [double]::Parse($q[4], $inv))
    $c = $skyCases[$k]
    $want = $cpuSky.ColourAt([double[]]@($c[0], $c[1], $c[2]), $sunWorld, $c[3]) * $brightness
    $wantArr = @($want.R, $want.G, $want.B)
    $scale = [Math]::Max($want.Luminance, 1e-6)
    for ($ch = 0; $ch -lt 3; $ch++) {
        $d = [Math]::Abs($gpu[$ch] - $wantArr[$ch]) / $scale
        if ($d -gt $worst) { $worst = $d; $worstAt = "direction $k (y {0:F3}, drawn at {1:F3}) channel $ch`: {2:F5} for {3:F5}" -f $c[1], $c[3], $gpu[$ch], $wantArr[$ch] }
    }
}
Check "the sky shader (RealSky.cginc, one atmosphere, the model's own colour) = RealSky.ColourAt on the CPU" ($worst -lt 0.01) ("$($skyCases.Count) directions, worst {0:P2} of the luminance ({1})" -f $worst, $worstAt)
# Cinematic's grade drawn (RLSkyStyled through RLSkyColourAt) = SkyStyle.Drawn, one atmosphere: the in-game path.
$ssType = $asm.GetType('RealLight.Lighting.SkyStyle', $true); $ssValuesType = $asm.GetType('RealLight.Lighting.SkyStyle+Values', $true)
$worst = 0.0; $worstAt = ''; $met = @{ upper = 0; band = 0; ramp = 0 }
for ($s = 0; $s -lt $styleCases.Count; $s++) {
    $v = [Activator]::CreateInstance($ssValuesType); $v.W = $styleCases[$s][0]; $v.Yref = $styleCases[$s][1]; $v.R = $styleCases[$s][2]; $v.Tint = $styleCases[$s][3]
    for ($k = 0; $k -lt $skyCases.Count; $k++) {
        $q = ($got | Where-Object { $_ -like "styled $s $k *" }).Split(' ')
        $gpu = [double[]]@([double]::Parse($q[3], $inv), [double]::Parse($q[4], $inv), [double]::Parse($q[5], $inv))
        $c = $skyCases[$k]; $dir = [double[]]@($c[0], $c[1], $c[2])
        $want = $ssType::Drawn($cpuSky, $dir, $sunWorld, $c[3], $brightness, $v)
        $model = $cpuSky.ColourAt($dir, $sunWorld, $c[3]) * $brightness
        $ratio = $model.Luminance / $v.Yref
        if ($ratio -le 0.3) { $met['upper']++ } elseif ($ratio -ge 1.1) { $met['band']++ }
        if ($c[3] -lt [Math]::Sin(3 * [Math]::PI / 180)) { $met['ramp']++ }
        $wantArr = @($want.R, $want.G, $want.B); $scale = [Math]::Max($want.Luminance, 1e-6)
        for ($ch = 0; $ch -lt 3; $ch++) {
            $d = [Math]::Abs($gpu[$ch] - $wantArr[$ch]) / $scale
            if ($d -gt $worst) { $worst = $d; $worstAt = "case $s direction $k (y {0:F3}, drawn at {1:F3}) channel $ch`: {2:F5} for {3:F5}" -f $c[1], $c[3], $gpu[$ch], $wantArr[$ch] }
        }
    }
}
Check "Cinematic's grade on the sky shader, one atmosphere (RLSkyStyled through RLSkyColourAt, the read at the ramp's top a table lookup) = SkyStyle.Drawn on the CPU, three reference levels" `
    ($worst -lt 0.01 -and $met['upper'] -gt 0 -and $met['band'] -gt 0 -and $met['ramp'] -gt 0) ("worst {0:P2} of the luminance ({1}); cases darker than 0.3 x the band {2}, as bright as it {3}, within the ramp {4}" -f $worst, $worstAt, $met['upper'], $met['band'], $met['ramp'])
$table = $tableType::Build($Visibility, $Ground)
function SkyDir([double]$elevation, [double]$azimuth) {
    $e = $elevation * [Math]::PI / 180; $a = $azimuth * [Math]::PI / 180
    return [double[]]@(([Math]::Cos($e) * [Math]::Cos($a)), [Math]::Sin($e), ([Math]::Cos($e) * [Math]::Sin($a)))
}
function Chroma($xyz) { $s = $xyz[0] + $xyz[1] + $xyz[2]; return "x {0:F3} y {1:F3}" -f ($xyz[0] / $s), ($xyz[1] / $s) }

Write-Host ""
Write-Host "  sun   | sky light on the level (x the 60-deg sun): Bruneton / SPCTRAL2 | integrated / table | horizon (5 deg, 90 off the sun) / zenith: Bruneton, CIE clear | zenith colour"
$worstIntegral = 0.0; $integralAt = ''
foreach ($h in 60, 45, 30, 15, 6, 2) {
    $sunDir = SkyDir $h 0
    # The hemisphere: radiance x cos, numerically.
    $sum = 0.0
    $rings = 24; $segments = 48
    for ($i = 0; $i -lt $rings; $i++) {
        $theta = ($i + 0.5) / $rings * [Math]::PI / 2
        $w = [Math]::Sin($theta) * [Math]::Cos($theta) * ([Math]::PI / 2 / $rings) * (2 * [Math]::PI / $segments)
        for ($j = 0; $j -lt $segments; $j++) {
            $phi = ($j + 0.5) / $segments * 2 * [Math]::PI
            $d = [double[]]@(([Math]::Sin($theta) * [Math]::Cos($phi)), [Math]::Cos($theta), ([Math]::Sin($theta) * [Math]::Sin($phi)))
            $sum += $sky.SkyRadiance(0.0, $d, $sunDir)[1] * $w
        }
    }
    $irr = $sky.SkyIrradiance([Math]::Sin($h * [Math]::PI / 180))[1]
    $d = [Math]::Abs($sum / $irr - 1.0)
    if ($d -gt $worstIntegral) { $worstIntegral = $d; $integralAt = "sun $h" }
    $sunRgb = [Activator]::CreateInstance($rgbType); $skyRgb = [Activator]::CreateInstance($rgbType)
    $table.Sample($h, [ref]$sunRgb, [ref]$skyRgb)
    $zen = $sky.SkyRadiance(0.0, (SkyDir 90 0), $sunDir)
    $hor = $sky.SkyRadiance(0.0, (SkyDir 5 90), $sunDir)
    $t = $realSkyType::TurbidityFor($Visibility, $Haze)
    $a = 0.0; $b = 0.0; $c = 0.0; $dd = 0.0; $e = 0.0
    $realSkyType::CieCoefficients($t, [ref]$a, [ref]$b, [ref]$c, [ref]$dd, [ref]$e)
    $gammaZ = (90 - $h) * [Math]::PI / 180
    $cosG = [Math]::Cos(5 * [Math]::PI / 180) * [Math]::Cos(90 * [Math]::PI / 180) * [Math]::Cos($h * [Math]::PI / 180) + [Math]::Sin(5 * [Math]::PI / 180) * [Math]::Sin($h * [Math]::PI / 180)
    $cieRatio = $realSkyType::CieLuminance($a, $b, $c, $dd, $e, [Math]::Sin(5 * [Math]::PI / 180), [Math]::Acos($cosG)) / $realSkyType::CieLuminance($a, $b, $c, $dd, $e, 1.0, $gammaZ)
    Write-Host ("  {0,4}  |  {1:F4} / {2:F4} (x{3:F2})  |  {4:F3}  |  {5:F2}, {6:F2}  |  {7}" -f $h, ($irr / $refY), $skyRgb.Luminance, (($irr / $refY) / $skyRgb.Luminance), ($sum / $irr), ($hor[1] / $zen[1]), $cieRatio, (Chroma $zen))
}
Check "the sky's irradiance table = its radiance over the hemisphere (one order fewer: within 5%)" ($worstIntegral -lt 0.05) ("worst {0:P1} ({1})" -f $worstIntegral, $integralAt)

# The sky drawn IS the model (2026-11-14: no look, no horizon hold): its colour = the tables' XYZ
# white-balanced (Matrix x XYZ x AtmosphereScale, negatives held at 0), its chromaticity the tables'
# own, at every height of the sun and down to the horizon.
function RgbXyz($c) { $m = $realSkyType::SrgbToXyz; return [double[]]@(($m[0] * $c.R + $m[1] * $c.G + $m[2] * $c.B), ($m[3] * $c.R + $m[4] * $c.G + $m[5] * $c.B), ($m[6] * $c.R + $m[7] * $c.G + $m[8] * $c.B)) }
$worstModel = 0.0; $modelAt = ''; $worstXy = 0.0; $xyAt = ''
foreach ($h in 51, 30, 20, 10, 6, 4, 0, -1, -3) {
    $daySky = $realSkyType::FromAtmosphere($sky, $h, $white, $altitude)
    $sunDir = SkyDir $h 0
    $mx = $daySky.Matrix; $k = $daySky.AtmosphereScale
    foreach ($az in 0, 90, 180) {
        foreach ($el in 0, 0.5, 1, 2, 10, 45, 89) {
            $d = SkyDir $el $az
            $xyz = $sky.SkyRadiance($altitude, $d, $sunDir)
            $want = @([Math]::Max(0.0, ($mx[0] * $xyz[0] + $mx[1] * $xyz[1] + $mx[2] * $xyz[2]) * $k), [Math]::Max(0.0, ($mx[3] * $xyz[0] + $mx[4] * $xyz[1] + $mx[5] * $xyz[2]) * $k), [Math]::Max(0.0, ($mx[6] * $xyz[0] + $mx[7] * $xyz[1] + $mx[8] * $xyz[2]) * $k))
            $have = $daySky.ColourAt($d, $sunDir, [Math]::Sin($el * [Math]::PI / 180))
            $scale = [Math]::Max($have.Luminance, 1e-30)
            $diff = [Math]::Max([Math]::Abs($have.R - $want[0]), [Math]::Max([Math]::Abs($have.G - $want[1]), [Math]::Abs($have.B - $want[2]))) / $scale
            if ($diff -gt $worstModel) { $worstModel = $diff; $modelAt = "sun $h, $el up, $az off the sun" }
            # Its chromaticity the tables' own (the white balance is the daylight table's, D65: a channel held at 0 aside).
            if ($want[0] -gt 0 -and $want[1] -gt 0 -and $want[2] -gt 0) {
                $q = RgbXyz $have; $s1 = $q[0] + $q[1] + $q[2]; $s0 = $xyz[0] + $xyz[1] + $xyz[2]
                $dxy = [Math]::Max([Math]::Abs($q[0] / $s1 - $xyz[0] / $s0), [Math]::Abs($q[1] / $s1 - $xyz[1] / $s0))
                if ($dxy -gt $worstXy) { $worstXy = $dxy; $xyAt = "sun $h, $el up, $az off the sun" }
            }
        }
    }
}
Check "the sky drawn IS the model: RealSky.ColourAt = the tables' XYZ white-balanced (sun 51 to -3 deg, 0-89 deg up, three azimuths)" ($worstModel -lt 1e-9) ("worst {0:E1} of the luminance ({1})" -f $worstModel, $modelAt)
Check "the sky drawn keeps the tables' chromaticity (white balance to D65 = the daylight table's white: within 0.002 in x and y)" ($worstXy -lt 0.002) ("worst {0:F5} ({1})" -f $worstXy, $xyAt)

Write-Host ""
Write-Host "  twilight: the zenith's luminance against the sun on the horizon, and its colour"
$zenith0 = $sky.SkyRadiance(0.0, (SkyDir 90 0), (SkyDir 0 0))[1]
foreach ($h in 0, -1, -2, -3, -4, -6, -8, -10, -12) {
    $z = $sky.SkyRadiance(0.0, (SkyDir 90 0), (SkyDir $h 0))
    $anti = $sky.SkyRadiance(0.0, (SkyDir 8 180), (SkyDir $h 0))
    $toward = $sky.SkyRadiance(0.0, (SkyDir 8 0), (SkyDir $h 0))
    Write-Host ("  {0,4}  zenith x{1:E2} ({2})  8 deg up toward the sun x{3:E2} ({4}), away x{5:E2} ({6})" -f $h, ($z[1] / $zenith0), (Chroma $z), ($toward[1] / $zenith0), (Chroma $toward), ($anti[1] / $zenith0), (Chroma $anti))
}

# ---- stage 2: the twilight's hand-over ----------------------------------------------------------
# The real sky's light x Weight added over the game's sky x (1 - Cover), the game's day dome x
# GameDome: where any of the game's dome is left the real sky hides it all; the real sky's light all
# there down to -9, none by -12 (the game's DayTime 0 from -11.4); without the twilight (or with the
# fitted sky) the weight and the cover are the old opacity, the dome whole.
$worstLeak = 0.0; $leakAt = ''; $okEnds = $true; $okOld = $true
for ($h = -14.0; $h -le 8.0; $h += 0.05) {
    $w = $realSkyType::Weight($h, $true, $true); $cv = $realSkyType::Cover($h, $true, $true); $dm = $realSkyType::GameDome($h, $true, $true)
    $leak = $dm * (1.0 - $cv)
    if ($leak -gt $worstLeak) { $worstLeak = $leak; $leakAt = "{0:F2} deg" -f $h }
    if (($h -ge -9.0 -and $w -lt 1.0) -or ($h -le -12.0 -and $w -gt 0.0) -or ($h -ge -1.0 -and $cv -lt 1.0) -or ($h -le -4.0 -and $cv -gt 0.0) -or ($h -le -1.0 -and $dm -gt 0.0)) { $okEnds = $false }
    $old = $realSkyType::Opacity($h, $true)
    if ($realSkyType::Weight($h, $true, $false) -ne $old -or $realSkyType::Cover($h, $true, $false) -ne $old -or $realSkyType::GameDome($h, $true, $false) -ne 1.0) { $okOld = $false }
}
Check "the twilight: the game's day dome never shows (dome x what the real sky lets through)" ($worstLeak -lt 1e-12) ("worst {0:E1} ({1})" -f $worstLeak, $leakAt)
Check "the twilight: the real sky's light whole to -9, gone by -12; the game's sky hidden from -1 up, whole from -4 down; its dome off from -1" $okEnds ""
Check "without the twilight: the weight and the cover are the old opacity, the dome whole" $okOld ""

# ---- stage 3: the shade's sky light from the atmosphere -----------------------------------------
# The sky's light on the level and by direction (DaylightTable.WithAtmosphere, SkyLobes) against the
# daylight table's (SPCTRAL2 + the CIE clear sky's lobes): the sun kept exactly; SkyMoments' level =
# the irradiance table; then the light a frame gets (LightFrame, the author's settings) both ways.
$spectralType = $asm.GetType('RealLight.Lighting.Spectral', $true)
$sw = [Diagnostics.Stopwatch]::StartNew()
$atmoTable = $tableType::WithAtmosphere($table, $sky)
Write-Host ("      the table with the atmosphere's sky built in {0} ms" -f $sw.ElapsedMilliseconds)
$okSun = $true
$worstLevel = 0.0; $levelAt = ''
$frameType = $asm.GetType('RealLight.Lighting.LightFrame', $true)
$paramsType = $asm.GetType('RealLight.Lighting.LightParams', $true)
$probeType = $asm.GetType('RealLight.Lighting.AmbientProbe', $true)
$p = [Activator]::CreateInstance($paramsType)
$p.VisibilityKm = $Visibility; $p.GroundAlbedo = $Ground
$bm = [Activator]::CreateInstance($rgbType, @(0.0036, 0.0036, 0.0036))
Write-Host ""
Write-Host "  sun   | level sky light: atmosphere / table (x) | lobes toward, along, tilt (luminance): atmosphere | CIE | toward R:B | shade up / wall to the sun / away (lum): atmosphere | table"
foreach ($h in 60, 30, 15, 6, 2, 0.5, 0, -1, -2, -3, -4, -6, -8, -10, -12) {
    $s1 = [Activator]::CreateInstance($rgbType); $k1 = [Activator]::CreateInstance($rgbType)
    $s2 = [Activator]::CreateInstance($rgbType); $k2 = [Activator]::CreateInstance($rgbType)
    $atmoTable.Sample($h, [ref]$s1, [ref]$k1); $table.Sample($h, [ref]$s2, [ref]$k2)
    if ($s1.R -ne $s2.R -or $s1.G -ne $s2.G -or $s1.B -ne $s2.B) { $okSun = $false }
    $lv = $null; $u1 = $null; $uy = $null; $uv = $null
    $sky.SkyMoments([double]$h, 18, [ref]$lv, [ref]$u1, [ref]$uy, [ref]$uv)
    $irr = $sky.SkyIrradiance([Math]::Sin($h * [Math]::PI / 180))
    $balanced = $spectralType.GetMethod('Balanced')
    $lvBal = $balanced.Invoke($null, @([double]$lv[0], [double]$lv[1], [double]$lv[2], $white))
    $rs = $sky.ReferenceSun
    $refL = $balanced.Invoke($null, @([double]$rs[0], [double]$rs[1], [double]$rs[2], $white)).Luminance
    if ([Math]::Abs($h * 2 - [Math]::Round($h * 2)) -lt 1e-9) {
        $d = [Math]::Abs($k1.Luminance - $lvBal.Luminance / $refL) / [Math]::Max($k1.Luminance, 1e-30)
        if ($d -gt $worstLevel) { $worstLevel = $d; $levelAt = "sun $h" }
    }
    $lobeT = [Activator]::CreateInstance($rgbType); $lobeA = [Activator]::CreateInstance($rgbType); $lobeL = [Activator]::CreateInstance($rgbType)
    $atmoTable.SkyLobes([double]$h, [ref]$lobeT, [ref]$lobeA, [ref]$lobeL)
    $ct = 0.0; $ca = 0.0; $cl = 0.0
    $probeType::SkyLobes([double]$h, $realSkyType::TurbidityFor($Visibility, $Haze), [ref]$ct, [ref]$ca, [ref]$cl)
    $y = [Math]::Sin($h * [Math]::PI / 180)
    $fa = $frameType::Compute($atmoTable, $p, $y, $bm, 2.0)
    $ft = $frameType::Compute($table, $p, $y, $bm, 2.0)
    $wallA = "{0:F3} / {1:F3} / {2:F3}" -f $fa.Up.Luminance, ($fa.Side.Luminance + $fa.ShadeToward.Luminance + $fa.ShadeAlong.Luminance), ($fa.Side.Luminance - $fa.ShadeToward.Luminance + $fa.ShadeAlong.Luminance)
    $wallT = "{0:F3} / {1:F3} / {2:F3}" -f $ft.Up.Luminance, ($ft.Side.Luminance + $ft.ShadeToward.Luminance + $ft.ShadeAlong.Luminance), ($ft.Side.Luminance - $ft.ShadeToward.Luminance + $ft.ShadeAlong.Luminance)
    $ratio = if ($k2.Luminance -gt 1e-12) { "x{0:F2}" -f ($k1.Luminance / $k2.Luminance) } else { "-" }
    $rb = if ($lobeT.B -ne 0) { "{0:F2}" -f ($lobeT.R / $lobeT.B) } else { "-" }
    Write-Host ("  {0,5} |  {1:E2} / {2:E2} ({3})  |  {4:F3} {5:F3} {6:F3}  |  {7:F3} {8:F3} {9:F3}  |  {10}  |  {11}  |  {12}  | integrated/table {13:F3}" -f $h, $k1.Luminance, $k2.Luminance, $ratio, $lobeT.Luminance, $lobeA.Luminance, $lobeL.Luminance, $ct, $ca, $cl, $rb, $wallA, $wallT, ($lv[1] / [Math]::Max($irr[1], 1e-30)))
}
Check "the shade from the atmosphere keeps the table's sun exactly (SunCurve, the follow scale)" $okSun ""
Check "the shade's level light = the sky drawn over the hemisphere (SkyMoments) through the atmosphere's 60-deg sun, at the table's heights" ($worstLevel -lt 1e-9) ("worst {0:E1} ({1})" -f $worstLevel, $levelAt)

# The twilight sky drawn against the shade's night floor (the author's NightLevel), game units at
# the sky's brightness 1: where the physical twilight drops under the light the night is lit by.
$floor = $frameType::NightSky * $p.NightLevel
Write-Host ""
Write-Host ("  twilight drawn (game units, brightness 1): zenith / 8 deg up toward the sun / away; the sky's level light; the night floor {0:F3} (NightLevel {1:P0})" -f $floor, $p.NightLevel)
foreach ($h in 0, -2, -4, -6, -8, -10, -12) {
    $tsky = $realSkyType::FromAtmosphere($sky, $h, $white, 0.0)
    $sd = SkyDir $h 0
    $z = $tsky.ColourAt((SkyDir 90 0), $sd, 1.0).Luminance
    $to = $tsky.ColourAt((SkyDir 8 0), $sd, [Math]::Sin(8 * [Math]::PI / 180)).Luminance
    $aw = $tsky.ColourAt((SkyDir 8 180), $sd, [Math]::Sin(8 * [Math]::PI / 180)).Luminance
    $s1 = [Activator]::CreateInstance($rgbType); $k1 = [Activator]::CreateInstance($rgbType)
    $atmoTable.Sample($h, [ref]$s1, [ref]$k1)
    $lvl = $k1.Luminance * $frameType::ReferenceSun
    Write-Host ("  {0,4}  {1:E2} / {2:E2} / {3:E2}   level {4:E2} ({5:F1} stops {6} the floor)" -f $h, $z, $to, $aw, $lvl, [Math]::Abs([Math]::Log($lvl / $floor, 2)), $(if ($lvl -ge $floor) { "over" } else { "under" }))
}

Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
