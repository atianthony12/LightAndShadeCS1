# Light and Shade's stars SHADER (UnityProject\Assets\RealLight\Stars.shader) against the CPU's law (Lighting\StarSky.cs), in numbers,
# drawn by Unity 5.6 (UnityProject\Assets\Editor\StarsShaderTest.cs). Run after build-bundle.ps1 (the shader compiles) and a DLL
# build:
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-stars-shader.ps1
#
# Checked: each star's peak = StarSky.Peak x OverHorizon (within 1%), its light = peak x 2 pi sigma^2 at the width the shader
# promises (within 5%: a sampled Gaussian); none past the limit, under the horizon or by the game's moon; Dynamic Resolution
# (a smaller and a larger target swapped at onPreCull, twice a frame, a size change between frames): the same peak, the same
# light on the screen (the smaller held at the least width); half a pixel's jitter keeps the light (within 3%); nothing on a box
# in front; the Milky Way bright toward the galactic centre, none at its pole or under a city's sky, every pixel finite.

param(
    [string]$Dll = (Join-Path $PSScriptRoot "..\RealLight\bin\Debug\LightAndShade.dll"),
    [string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe"
)
. (Join-Path $PSScriptRoot "unity-api.ps1")

$managed = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
$project = Join-Path $PSScriptRoot "..\UnityProject"
[void][System.Reflection.Assembly]::LoadFrom("$managed\UnityEngine.dll")
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Dll))
$sky = $asm.GetType('RealLight.Lighting.StarSky', $true)
$nightType = $asm.GetType('RealLight.Lighting.StarSky+Night', $true)
$inv = [System.Globalization.CultureInfo]::InvariantCulture
function N([double]$v) { return $v.ToString("R", $inv) }
$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}
function Get-Dir([double]$up, [double]$az) {
    $h = $up * [Math]::PI / 180; $a = $az * [Math]::PI / 180
    return [double[]]@(([Math]::Cos($h) * [Math]::Cos($a)), ([Math]::Sin($h)), ([Math]::Cos($h) * [Math]::Sin($a)))
}

# The frame: the galactic centre straight up, l 90 toward +x, the galactic pole toward +z (columns of the catalogue's axes).
$c = $sky::GalacticCentre; $n90 = $sky::GalacticNinety; $pl = $sky::GalacticPole
$axX = [double[]]@($n90[0], $c[0], $pl[0]); $axY = [double[]]@($n90[1], $c[1], $pl[1]); $axZ = [double[]]@($n90[2], $c[2], $pl[2])
function ToData([double[]]$w) {
    return [double[]]@(($w[0] * $axX[0] + $w[1] * $axX[1] + $w[2] * $axX[2]), ($w[0] * $axY[0] + $w[1] * $axY[1] + $w[2] * $axY[2]), ($w[0] * $axZ[0] + $w[1] * $axZ[1] + $w[2] * $axZ[2]))
}

$night = [Activator]::CreateInstance($nightType)
$night.Twilight = $sky::TwilightZenith(-30.0)
$night.Pollution = $sky::PollutionZenith(0.4, 0.5)
$night.MoonOn = $true
$moon = Get-Dir 40 0
$night.MoonX = $moon[0]; $night.MoonY = $moon[1]; $night.MoonZ = $moon[2]; $night.MoonPhase = 30.0
$atLimit = 0.02; $cap = 2.0; $base = 0.8; $screen = 65.0; $least = 0.5; $maskCos = [Math]::Cos(3.5 * [Math]::PI / 180)
$dark = $sky::Nanolamberts($sky::DarkSkyZenith)

$lines = New-Object System.Collections.Generic.List[string]
$lines.Add("_RLStarAxisX " + (N $axX[0]) + " " + (N $axX[1]) + " " + (N $axX[2]) + " 0")
$lines.Add("_RLStarAxisY " + (N $axY[0]) + " " + (N $axY[1]) + " " + (N $axY[2]) + " 0")
$lines.Add("_RLStarAxisZ " + (N $axZ[0]) + " " + (N $axZ[1]) + " " + (N $axZ[2]) + " 0")
$lines.Add("_RLStarSky " + (N $night.Twilight) + " " + (N $night.Pollution) + " " + (N $dark) + " " + (N $sky::Extinction))
$lines.Add("_RLStarMoon " + (N $moon[0]) + " " + (N $moon[1]) + " " + (N $moon[2]) + " 30")
$lines.Add("_RLStarMoonMask 1 " + (N $maskCos) + " " + (N $screen) + " " + (N $least))
$lines.Add("_RLStarLevels " + (N $atLimit) + " " + (N $cap) + " " + (N $sky::Brightest) + " " + (N $base))
$lines.Add("_RLStarTwinkle 0 0 0 1")
$lines.Add("_RLMilkyWay 0.1 0.1 0.1 " + (N $sky::MilkyWayPeak))
$lines.Add("_RLGalaxyCentre " + (N $c[0]) + " " + (N $c[1]) + " " + (N $c[2]) + " 0")
$lines.Add("_RLGalaxyNinety " + (N $n90[0]) + " " + (N $n90[1]) + " " + (N $n90[2]) + " 0")
$lines.Add("_RLGalaxyPole " + (N $pl[0]) + " " + (N $pl[1]) + " " + (N $pl[2]) + " 0")
$lines.Add("brightsky " + (N $night.Twilight) + " " + (N ($sky::PollutionZenith(1.0, 1.0))) + " " + (N $dark) + " " + (N $sky::Extinction))

# The stars: where (height, azimuth), magnitude (or 'limit' for 0.1 brighter than the limit there), what the CPU expects.
$cases = @(
    @{ Up = 60; Az = 180; M = 1.0; Why = 'bright, high' },
    @{ Up = 30; Az = 90; M = 3.0; Why = 'third magnitude' },
    @{ Up = 80; Az = 200; M = -1.4; Why = 'past the brightest (grows)' },
    @{ Up = 20; Az = 270; M = 'limit'; Why = 'just over the limit' },
    @{ Up = 45; Az = 135; M = 9.0; Why = 'past the limit: none' },
    @{ Up = -3; Az = 60; M = 0.0; Why = 'under the horizon: none' },
    @{ Up = 42; Az = 0; M = 0.0; Why = "by the game's moon: none" },
    @{ Up = 12; Az = 300; M = 2.0; Why = 'low' }
)
$expect = @()
foreach ($k in $cases) {
    $w = Get-Dir $k.Up $k.Az
    $limit = $sky::LimitAt($night, $w[0], $w[1], $w[2])
    $m = if ($k.M -eq 'limit') { $limit - 0.1 } else { [double]$k.M }
    $seen = $sky::Seen($m, $limit) * $sky::OverHorizon($w[1])
    if (($w[0] * $moon[0] + $w[1] * $moon[1] + $w[2] * $moon[2]) -gt $maskCos) { $seen = 0.0 }
    $peak = $sky::Peak($m, $limit, $atLimit, $cap) * $sky::OverHorizon($w[1])
    if ($seen -eq 0.0) { $peak = 0.0 }
    $t = [Math]::Max(0.0, [Math]::Min(1.0, ($limit - $m) / [Math]::Max($limit - $sky::Brightest, 0.5)))
    $grow = (1.0 + 0.8 * $t * $t) * (1.0 + 0.35 * [Math]::Max(0.0, $sky::Brightest - $m))
    $colour = $sky::ColourOf($sky::TemperatureOf(0.3))
    $d = ToData $w
    $lines.Add("star " + (N $d[0]) + " " + (N $d[1]) + " " + (N $d[2]) + " " + (N $m) + " 0.37 " + (N $colour.R) + " " + (N $colour.B) + " 0")
    $expect += , @{ Why = $k.Why; Peak = $peak; Grow = $grow; Limit = $limit; M = $m }
}
$lines.Add("milky 0 1 0")
$lines.Add("milky 0 0.17 0.985")
[System.IO.File]::WriteAllLines((Join-Path $project "stars-test-input.txt"), $lines)

$out = Join-Path $project "stars-test-output.txt"
if (Test-Path $out) { Remove-Item $out -Force }
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "StarsShaderTest.Run",
    "-logFile", "`"$(Join-Path $project 'stars-test.log')`"")
Test-UnityApi (Join-Path $project 'stars-test.log')
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\stars-test.log"; exit 1 }
$got = Get-Content $out
Write-Host $got[0]
if ($got | Where-Object { $_ -like "EXCEPTION*" }) { Write-Host ("FAIL  " + (($got | Where-Object { $_ -like "EXCEPTION*" }) -join ' ')); $failed++ }
Check "the shader: RealLight/Stars, supported, 2 passes" ($got[0] -like "*supported=True passes=2*") ""

function Val($row, [string]$key) { $q = $row.Split(' '); for ($i = 0; $i -lt $q.Length - 1; $i++) { if ($q[$i] -eq $key) { return [double]::Parse($q[$i + 1], $inv) } }; return [double]::NaN }
$rows = $got | Where-Object { $_ -like "star *" }
$worstPeak = 0.0; $worstSum = 0.0; $worstDr = 0.0; $worstJit = 0.0; $noneOk = $true; $atPeak = ''; $atSum = ''; $atDr = ''; $atJit = ''
for ($i = 0; $i -lt $expect.Count; $i++) {
    $e = $expect[$i]; $r = $rows[$i]
    $peak = Val $r 'peak'; $sum = Val $r 'sum'
    $sigma = [Math]::Max($least, $base) * $e.Grow
    $want = $e.Peak * 2 * [Math]::PI * $sigma * $sigma
    Write-Host ("  {0,-28} m {1,6:F2} limit {2:F2}: peak {3:G4} (CPU {4:G4}), light {5:G4} (CPU {6:G4})" -f $e.Why, $e.M, $e.Limit, $peak, $e.Peak, $sum, $want)
    if ($e.Peak -eq 0.0) { if ($sum -gt 1e-9) { $noneOk = $false }; continue }
    $dp = [Math]::Abs($peak / $e.Peak - 1); if ($dp -gt $worstPeak) { $worstPeak = $dp; $atPeak = $e.Why }
    $ds = [Math]::Abs($sum / $want - 1); if ($ds -gt $worstSum) { $worstSum = $ds; $atSum = $e.Why }
    # DR: the light on the screen (x (65 / size)^2) as the plain run's; the smaller target held at the least width.
    $sSmall = [Math]::Max($least, $base * 33 / $screen) * $e.Grow; $sLarge = [Math]::Max($least, $base * 129 / $screen) * $e.Grow
    $wantSmall = $e.Peak * 2 * [Math]::PI * $sSmall * $sSmall; $wantLarge = $e.Peak * 2 * [Math]::PI * $sLarge * $sLarge
    foreach ($pair in @(@('small', $wantSmall), @('twice', $wantSmall), @('resized', $wantSmall), @('large', $wantLarge))) {
        $d = [Math]::Abs((Val $r $pair[0]) / $pair[1] - 1); if ($d -gt $worstDr) { $worstDr = $d; $atDr = "$($e.Why), $($pair[0])" }
    }
    foreach ($pk in 'smallpeak', 'largepeak') { $d = [Math]::Abs((Val $r $pk) / $e.Peak - 1); if ($d -gt $worstDr) { $worstDr = $d; $atDr = "$($e.Why), $pk" } }
    if ($r -notlike "*target back True*") { $worstDr = 99; $atDr = "the target not put back" }
    $dj = [Math]::Abs((Val $r 'jittered') / $sum - 1); if ($dj -gt $worstJit) { $worstJit = $dj; $atJit = $e.Why }
}
Check "each star's peak = StarSky.Peak x OverHorizon (the shader's law = the CPU's)" ($worstPeak -lt 0.01) ("worst {0:P2} ({1})" -f $worstPeak, $atPeak)
Check "each star's light = peak x 2 pi sigma^2 at the promised width" ($worstSum -lt 0.05) ("worst {0:P2} ({1})" -f $worstSum, $atSum)
Check "none past the limit, under the horizon or by the game's moon" $noneOk ""
Check "Dynamic Resolution: a smaller / larger target (twice a frame, a size change between): the same peak, the light at the width the target's size gives" ($worstDr -lt 0.05) ("worst {0:P2} ({1})" -f $worstDr, $atDr)
Check "half a pixel's jitter (the anti-aliasing's) keeps each star's light" ($worstJit -lt 0.03) ("worst {0:P2} ({1})" -f $worstJit, $atJit)
$box = $got | Where-Object { $_ -like "box *" }
Check "nothing on a box in front (the depth test), the star above it still drawn" ((Val $box 'it') -lt 1e-9 -and (Val $box 'sum') -gt 0) $box
$mw = $got | Where-Object { $_ -like "milky *" }
$centre = Val $mw[0] 'mean'; $poleMw = Val $mw[1] 'mean'; $bright = Val $mw[0] 'bright'; $moonlit = Val $mw[0] 'moonlit'; $core = Val $mw[0] 'centre'
Check "the Milky Way (the default 40% city, the moon set): shown toward the galactic centre, ~none at its pole; under a gibbous moon or a city's sky far less; every pixel finite" `
    ($centre -gt 0.01 -and $poleMw -lt 0.05 * $centre -and $bright -lt 0.05 * $centre -and $moonlit -lt 0.5 * $centre -and $mw[0] -like "*finite True*" -and $mw[1] -like "*finite True*") `
    ("frame mean {0:G4} (its centre {1:G4}), pole {2:G4}, moon up {3:G4}, city sky {4:G4}" -f $centre, $core, $poleMw, $moonlit, $bright)

if ($failed -eq 0) { Remove-Item (Join-Path $project "stars-test-input.txt"), $out -ErrorAction SilentlyContinue }
Write-Host ""
if ($failed -gt 0) { Write-Host "$failed check(s) FAILED"; exit 1 }
Write-Host "all passed"
