# The real sky's colours in numbers (no pictures): one atmosphere's model (Bruneton's tables, built by
# Unity 5.6 from the mod's own plan as tools\test-atmosphere.ps1 builds them) read in fixed
# directions at fixed sun heights, and shown the way the game shows it -- for comparing with Unreal's
# SkyAtmosphere (tools\ue-bench.ps1 -Sky), the literature and pictures. Measures only: nothing of the
# mod changes.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\sky-colours.ps1 [-Build] [-AltitudeKm 0] [-Out docs\inzoi\sky-colours.txt]
#
# Per sun height (60 30 19 10 5 2 -1 -3 -6 degrees), air (the mod's: 100 km, the sky's haze RealSky.SkyHaze;
# and, not the mod, 60 and 30 km with the visibility's own haze) and view (the zenith; 45 20 10 5 2 0 degrees up, toward the sun's
# azimuth, across it (90) and away (180)):
#   xy       the sky's CIE 1931 xy as drawn (RealSky.ColourAt: the model's own since 2026-11-14; the
#            white balance is the daylight table's white, D65)
#   Y/zen    the luminance over the zenith's
#   /crd     the sky's radiance over a level white Lambert card's: "phys" pi L / (sun E sin h + sky E)
#            from the tables alone; "game" the sky as drawn (x its brightness) over the card as the mod
#            lights it (the drawn sun x sin h + LightFrame's Up)
#   NOW      on screen as drawn: x the sky's brightness, the game's Filmic (GameTonemap.Author, which the sky
#            keeps), Tone by the sun (45% / 45%), the sRGB curve; noTone without Tone
#   (picture) the same through Light and Shade's picture instead (the 2026-11-14 trial, withdrawn), for reference
#   BEFORE   before phase 1b (docs\inzoi\sky-colours-1a.csv: the look, 85%, aerosol 0.0706, old curve)
#   UNREAL   Unreal's SkyAtmosphere through its own tonemapper (docs\inzoi\ue-sky-tone-1a.csv), its white
#            card put where the mod's card shows (display linear x the cards' luminance ratio)
#
# Exposure inputs, as LightController feeds them by default: ExposureEv 0 (Light and Shade's picture holds
# the camera); SunScale = LightFrame.FollowScale of the GAME's sun (Scope.Sun is off: the sun is the
# game's, made by Independence's inputs, m_Exposure 0.681 x m_SunIntensity 6.5, through GameLight's
# port of the IL at the author's latitude 39), held below 10 degrees at its 10-degree value; the sky's
# brightness = that (LightFrame.RealSkyBrightness) x TwilightLift (1 at the default). The drawn sun =
# SunCurve's (the real sun's curve on the game's noon) x ClearSun 0.9.

param(
    [switch]$Build,
    [double]$AltitudeKm = 0.0,
    [string]$Out = (Join-Path $PSScriptRoot '..\docs\inzoi\sky-colours.txt'),
    [string]$Dll = (Join-Path $PSScriptRoot '..\RealLight\bin\Debug\LightAndShade.dll'),
    [string]$Unity = 'C:\Program Files\Unity\Editor\Unity.exe'
)
$ErrorActionPreference = 'Stop'
$managed = 'C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed'
$project = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\UnityProject'))
[void][Reflection.Assembly]::LoadFrom("$managed\UnityEngine.dll")
$asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes([IO.Path]::GetFullPath($Dll)))
function T([string]$n) { return $asm.GetType("RealLight.Lighting.$n", $true) }
$atmoType = T 'Atmosphere'; $atmoSkyType = T 'AtmosphereSky'; $tableType = T 'DaylightTable'; $realSkyType = T 'RealSky'
$rgbType = T 'Rgb'; $frameType = T 'LightFrame'; $paramsType = T 'LightParams'
$gameLightType = T 'GameLight'; $indepType = T 'Independence'; $sunCurveType = T 'SunCurve'; $toneType = T 'Tone'; $toneMapType = T 'GameTonemap'
$inv = [Globalization.CultureInfo]::InvariantCulture
function N([double]$v) { return $v.ToString('R', $inv) }
function NewRgb([double]$r, [double]$g, [double]$b) { return [Activator]::CreateInstance($rgbType, [object[]]@($r, $g, $b)) }

$lines = New-Object System.Collections.Generic.List[string]
function Say([string]$s) { Write-Host $s; $script:lines.Add($s) }

# ---- the tables ---------------------------------------------------------------------------------
$Ground = 0.15   # Settings.Defaults.GroundBounce -> LightFrame.GroundAlbedo (no snow)
$tableRoot = Join-Path $env:LOCALAPPDATA 'RealLight bench\sky-tables'
function Floats([string]$path) {
    $bytes = [IO.File]::ReadAllBytes($path)
    $f = New-Object float[] ($bytes.Length / 4)
    [Buffer]::BlockCopy($bytes, 0, $f, 0, $bytes.Length)
    return , $f
}
function Tables([string]$name, [double]$vis, [double]$haze) {
    $atmo = $atmoType::Build($vis, $haze, $Ground)
    $dir = Join-Path $tableRoot $name
    $stamp = "aod550 {0} ground {1}" -f (N $atmo.AerosolDepth550), (N $Ground)
    $names = 'Transmittance', 'Scattering', 'SingleMie', 'Irradiance'
    $have = (Test-Path (Join-Path $dir 'stamp.txt')) -and ((Get-Content (Join-Path $dir 'stamp.txt')) -eq $stamp)
    foreach ($n in $names) { if (-not (Test-Path (Join-Path $dir "atmo-$n.bin"))) { $have = $false } }
    if ($Build -or -not $have) {
        Write-Host "tables '$name' ($stamp): building in Unity 5.6 ..."
        $in = New-Object System.Collections.Generic.List[string]
        for ($set = 0; $set -le $atmoType::RgbSet; $set++) {
            foreach ($u in $atmo.Uniforms($set)) { $in.Add("uniform $set $($u.Name) " + (N $u.X) + ' ' + (N $u.Y) + ' ' + (N $u.Z) + ' ' + (N $u.W)) }
        }
        foreach ($s in $atmo.Plan) {
            $in.Add('step ' + ($s.Name -replace ' ', '_') + " $($s.Pass) " + [int]$s.Volume + ' ' + [int]$s.Clear + " $($s.Order) $($s.Set) " + (($s.Targets | ForEach-Object { "$_" }) -join ','))
        }
        [IO.File]::WriteAllLines((Join-Path $project 'atmosphere-input.txt'), $in)
        $outFile = Join-Path $project 'atmosphere-test-output.txt'
        if (Test-Path $outFile) { Remove-Item $outFile -Force }
        $proc = Start-Process -FilePath $Unity -WindowStyle Hidden -PassThru -ArgumentList @(
            '-batchmode', '-quit', '-projectPath', "`"$project`"", '-executeMethod', 'AtmosphereShaderTest.Run',
            '-logFile', "`"$(Join-Path $project 'atmosphere-test.log')`"")
        if (-not $proc.WaitForExit(900000)) { $proc.Kill(); throw 'Unity did not finish in 15 minutes' }
        $got = if (Test-Path $outFile) { Get-Content $outFile } else { @() }
        if (-not ($got -contains 'written') -or ($got | Where-Object { $_ -like 'EXCEPTION*' -or $_ -like '*MISSING*' })) {
            throw "Unity's tables failed (exit $($proc.ExitCode)): $($got -join ' | ')"
        }
        New-Item -ItemType Directory -Force $dir | Out-Null
        foreach ($n in $names) { Copy-Item (Join-Path $project "atmo-$n.bin") (Join-Path $dir "atmo-$n.bin") -Force }
        Set-Content (Join-Path $dir 'stamp.txt') $stamp
        Write-Host ("  " + (($got | Where-Object { $_ -like 'precomputed*' }) -join ''))
    }
    $ctor = $atmoSkyType.GetConstructors()[0]
    [float[]]$tT = Floats (Join-Path $dir 'atmo-Transmittance.bin'); [float[]]$tS = Floats (Join-Path $dir 'atmo-Scattering.bin')
    [float[]]$tM = Floats (Join-Path $dir 'atmo-SingleMie.bin'); [float[]]$tI = Floats (Join-Path $dir 'atmo-Irradiance.bin')
    return $ctor.Invoke(@($atmo, $tT, $tS, $tM, $tI))
}

# ---- the game's sun and the scale the sky is drawn on ----------------------------------------------
function GameAt([double]$latitude, [double]$elevation) {
    $inputs = $indepType::Inputs($latitude, 0.0)
    $lo = 4.0; $hi = 12.0
    for ($k = 0; $k -lt 60; $k++) {
        $mid = 0.5 * ($lo + $hi)
        if ($gameLightType::Compute($inputs, $mid).SunElevation -lt $elevation) { $lo = $mid } else { $hi = $mid }
    }
    return $gameLightType::Compute($inputs, 0.5 * ($lo + $hi))
}
$tm = $toneMapType::Author
function Srgb([double]$v) { $v = [Math]::Max(0.0, [Math]::Min(1.0, $v)); if ($v -le 0.0031308) { return 12.92 * $v } return 1.055 * [Math]::Pow($v, 1 / 2.4) - 0.055 }
function Hex($c) { return '#{0:X2}{1:X2}{2:X2}' -f [int][Math]::Round(255 * (Srgb $c.R)), [int][Math]::Round(255 * (Srgb $c.G)), [int][Math]::Round(255 * (Srgb $c.B)) }
function Screen($c, [double]$bright, $toneTable, [double]$washCard = 0.0, [double]$washShare = 1.0) {
    $shown = $tm.Show($c * $bright)
    # The wash round a bright sun (the Sky tab's "Sun glare", on by default; 2026-11-14): the scene over a level white card's.
    if ($washCard -gt 0.0) { $shown = $toneMapType::Wash($shown, ($c * $bright).Luminance, $washCard, $toneMapType::WashFrom, $toneMapType::WashTo, $washShare) }
    if ($toneTable) { $shown = $toneType::Apply($shown, $toneTable) }
    return $shown
}
function Xy([double[]]$xyz) { $s = $xyz[0] + $xyz[1] + $xyz[2]; if ($s -le 0) { return @(0.0, 0.0) }; return @(($xyz[0] / $s), ($xyz[1] / $s)) }
function RgbToXyz($c) { $m = $realSkyType::SrgbToXyz; return [double[]]@(($m[0] * $c.R + $m[1] * $c.G + $m[2] * $c.B), ($m[3] * $c.R + $m[4] * $c.G + $m[5] * $c.B), ($m[6] * $c.R + $m[7] * $c.G + $m[8] * $c.B)) }
function ViewDir([double]$elevation, [double]$azimuth) {
    $e = $elevation * [Math]::PI / 180; $a = $azimuth * [Math]::PI / 180
    return [double[]]@(([Math]::Cos($e) * [Math]::Cos($a)), [Math]::Sin($e), ([Math]::Cos($e) * [Math]::Sin($a)))
}
function ModelRgb($rs, [double[]]$xyz) {
    $m = $rs.Matrix; $k = $rs.AtmosphereScale
    return NewRgb ([Math]::Max(0.0, ($m[0] * $xyz[0] + $m[1] * $xyz[1] + $m[2] * $xyz[2]) * $k)) ([Math]::Max(0.0, ($m[3] * $xyz[0] + $m[4] * $xyz[1] + $m[5] * $xyz[2]) * $k)) ([Math]::Max(0.0, ($m[6] * $xyz[0] + $m[7] * $xyz[1] + $m[8] * $xyz[2]) * $k))
}

$suns = 60.0, 30.0, 19.0, 10.0, 5.0, 2.0, -1.0, -3.0, -6.0
$views = New-Object System.Collections.Generic.List[object]
$views.Add(@('zenith', 90.0, 0.0))
foreach ($az in 0.0, 90.0, 180.0) { foreach ($el in 45.0, 20.0, 10.0, 5.0, 2.0, 0.0) { $views.Add(@(("{0,2:F0}up {1,3:F0}az" -f $el, $az), $el, $az)) } }
$lat = 39.0
$params0 = [Activator]::CreateInstance($paramsType)
$picType = T 'Picture'

Say ("sky-colours  {0:yyyy-MM-dd HH:mm}  DLL {1:yyyy-MM-dd HH:mm}  camera altitude {2} km (the model's; the game's camera is 0-10 km up)" -f (Get-Date), (Get-Item $Dll).LastWriteTime, $AltitudeKm)
Say ("the sky is the model's own (no look since 2026-11-14), its brightness the model's (x1), its haze RealSky.SkyHaze {0} of the visibility's; defaults: Visibility {1} km, ground {2}" -f $realSkyType::SkyHaze, $params0.VisibilityKm, $Ground)

# The follow scale against the game's log (2026-11-12: x6.58 at 42.1 deg, lum 19.16; 11-14: x6.78 at 34.9, lum 18.72).
$tableCheck = $tableType::Build(100.0, $Ground)
foreach ($pair in @(@(42.1, 6.58, 19.16), @(34.9, 6.78, 18.72))) {
    $g = GameAt $lat $pair[0]
    $lum = $g.SunLinear($false).Luminance
    Say ("follow scale check: {0} deg -> game sun lum {1:F2} (log {2}), scale x{3:F2} (log x{4})" -f $pair[0], $lum, $pair[2], $frameType::FollowScale($tableCheck, $g.SunY, $lum), $pair[1])
}

# Before phase 1b (docs\inzoi\sky-colours-1a.csv, the 'default' air then: aerosol 0.0706, the author's look at 85%,
# the game's Filmic + Tone) and Unreal through its own tonemapper (docs\inzoi\ue-sky-tone-1a.csv, aerosol
# 0.0706, the white card at 1.0) -- shown here with Unreal's white card put where the mod's card shows
# (display linear x the ratio of the two cards' luminance: a normalisation, not a re-render).
$here = Join-Path $PSScriptRoot '..\docs\inzoi'
$before = @{}; $ueTone = @{}
if (Test-Path (Join-Path $here 'sky-colours-1a.csv')) { Import-Csv (Join-Path $here 'sky-colours-1a.csv') | Where-Object { $_.Cfg -eq 'default' } | ForEach-Object { $before["$([double]$_.Sun)|$([double]$_.El)|$([double]$_.Az)"] = ($_.Today -split ' / ')[0] } }
if (Test-Path (Join-Path $here 'ue-sky-tone-1a.csv')) { Import-Csv (Join-Path $here 'ue-sky-tone-1a.csv') | ForEach-Object { $ueTone["$([double]$_.Sun)|$($_.View)"] = $_.Hex } }
function Decode([string]$hex) {
    $v = foreach ($i in 1, 3, 5) { $c = [Convert]::ToInt32($hex.Substring($i, 2), 16) / 255.0; if ($c -le 0.04045) { $c / 12.92 } else { [Math]::Pow(($c + 0.055) / 1.055, 2.4) } }
    return NewRgb $v[0] $v[1] $v[2]
}
function UeShown([double]$h, [string]$view, $modCard) {
    $hex = $ueTone["$h|$view"]; $card = $ueTone["$h|card"]
    if (-not $hex -or -not $card) { return '-' }
    $k = $modCard.Luminance / [Math]::Max(1e-9, (Decode $card).Luminance)
    $c = (Decode $hex) * $k
    return Hex $c
}

$configs = @(
    @{ Name = 'default'; Tables = 'default'; Vis = 100.0; Haze = $realSkyType::SkyHaze },
    # Not the mod: the sky's haze tied to the visibility (tried 2026-11-14, withdrawn), for the hazy pictures.
    @{ Name = 'v60-haze1'; Tables = 'v60-haze1'; Vis = 60.0; Haze = 1.0 },
    @{ Name = 'v30-haze1'; Tables = 'v30-haze1'; Vis = 30.0; Haze = 1.0 })
$summary = New-Object System.Collections.Generic.List[object]
foreach ($cfg in $configs) {
    $sky = Tables $cfg.Tables $cfg.Vis $cfg.Haze
    $table = $tableType::Build($cfg.Vis, $Ground)
    $shade = $tableType::WithAtmosphere($table, $sky)
    Say ''
    Say ("==== {0}: visibility {1} km -> the sky's aerosol depth at 550 nm {2:F4} (turbidity {3:F2}); ground {4}; Mie g {5}, single-scattering albedo {6}" -f `
        $cfg.Name, $cfg.Vis, $sky.Model.AerosolDepth550, $realSkyType::TurbidityFor($cfg.Vis, $cfg.Haze), $Ground, $atmoType::MiePhaseG, $atmoType::MieSingleScatteringAlbedo)
    foreach ($h in $suns) {
        $sunDir = ViewDir $h 0.0
        $rs = $realSkyType::FromAtmosphere($sky, $h, $table.WhiteXyz, $AltitudeKm)
        # The game's sun at this height (latitude 39; 60 deg needs latitude 29, noon 61), the scale held at 10 deg below 10.
        $gLat = if ($h -gt 51.0) { 29.0 } else { $lat }
        $g = GameAt $gLat $h
        $gScale = if ($h -lt 10.0) { GameAt $lat 10.0 } else { $g }
        $scale = $frameType::FollowScale($table, $gScale.SunY, $gScale.SunLinear($false).Luminance)
        $gameSun = $g.SunLinear($false)
        $noon = $sunCurveType::GameNoon($indepType::Gradient($indepType::LightColour).Evaluate(0.5), $indepType::Exposure, $indepType::SunIntensity, $gLat, $false).Luminance
        $factor = $sunCurveType::Factor($table, $g.SunY, $gameSun.Luminance, $sunCurveType::NoonDirY($gLat), $noon, 0.5)
        $drawn = $sunCurveType::Sun($table, $g.SunY, $gameSun, $factor, $true) * 0.9
        $p = [Activator]::CreateInstance($paramsType)
        $p.VisibilityKm = $cfg.Vis; $p.GroundAlbedo = $Ground; $p.SunScale = $scale; $p.GameSun = $drawn.Luminance; $p.AureoleLight = 0.75
        $betaM = NewRgb 0.0036 0.0036 0.0036
        $f = $frameType::Compute($shade, $p, [Math]::Sin($h * [Math]::PI / 180), $betaM, 1.413)
        $sinH = [Math]::Max(0.0, [Math]::Sin($h * [Math]::PI / 180))
        $card = $drawn.Luminance * $sinH + $f.Up.Luminance
        # The wash's white (2026-11-14): a level white card under the clear sky on the sky's scale (SunGlare.ClearCard).
        $washCard = (T 'SunGlare')::ClearCard($f)
        # ... none once the sun's disc has set (SkyOverlay.DiscShare at the default Sun size, 85%).
        $washShare = (T 'SkyOverlay')::DiscShare($h, 0.85)
        $toneTable = $toneType::Table($h, 0.45, 0.45)
        # The sky's brightness as LightController gives it: the model's x the exposure (0 EV) x the scale x TwilightLift (1).
        $bright = $f.RealSkyBrightness * $realSkyType::TwilightLift($h, 1.0)
        $cardShown = $toneType::Apply($picType::Apply((NewRgb $card $card $card)), $toneTable)
        # The tables alone: a white card's light, the sun's E sin h + the sky's E, both XYZ Y in the tables' units.
        $sunE = $sky.Model.SunXyz($h)[1]
        $skyE = $sky.SkyIrradiance([Math]::Sin($h * [Math]::PI / 180))[1]
        $cardPhys = $sunE * $sinH + $skyE
        $zen = $sky.SkyRadiance($AltitudeKm, (ViewDir 90.0 0.0), $sunDir)
        Say ''
        Say ("-- sun {0} deg ({1}): follow scale x{2:F2}{3}; the sky's brightness x{4:F2}; drawn sun lum {5:F2}; level white card: game {6:F3} (sun {7:F3} + Up {8:F3}) shown {9}; tables: sun E {10:E3} sin h + sky E {11:E3}" -f `
            $h, $cfg.Name, $scale, $(if ($h -lt 10) { ' (held: the 10-deg value)' } elseif ($h -gt 51) { ' (latitude 29)' } else { '' }), $bright, `
            $drawn.Luminance, $card, ($drawn.Luminance * $sinH), $f.Up.Luminance, (Hex $cardShown), $sunE, $skyE)
        Say ('  {0,-11} {1,-13} {2,6} {3,8} {4,8} | {5,-8} {6,-8} {7,-8} {8,-8} | {9,-8} | {10,-8} | {11}' -f 'view', 'xy (D65 white)', 'Y/zen', 'phys/crd', 'game/crd', 'NOW', 'glareOff', 'noTone', '(picture)', 'BEFORE', 'UNREAL', 'model RGB (game units, x1)')
        foreach ($v in $views) {
            $d = ViewDir $v[1] $v[2]
            $cos = [Math]::Max(0.0, $d[1])
            $angle = [Math]::Acos([Math]::Max(-1.0, [Math]::Min(1.0, $d[0] * $sunDir[0] + $d[1] * $sunDir[1] + $d[2] * $sunDir[2]))) * 180 / [Math]::PI
            $xyz = $sky.SkyRadiance($AltitudeKm, $d, $sunDir)
            $model = $rs.ColourAt($d, $sunDir, $cos)
            $xw = Xy (RgbToXyz $model)
            $pic = $toneType::Apply($picType::Apply($model * $bright), $toneTable)
            $picRaw = $picType::Apply($model * $bright)
            $old = Screen $model $bright $toneTable $washCard $washShare
            $off = Screen $model $bright $toneTable
            $was = if ($cfg.Name -eq 'default') { $before["$h|$($v[1])|$($v[2])"] } else { $null }
            $ueView = if ($v[0] -eq 'zenith') { 'sky-zenith' } else { 'sky-{0:00}up-{1:000}az' -f $v[1], $v[2] }
            $ue = if ($cfg.Name -eq 'default') { UeShown $h $ueView $cardShown } else { '-' }
            $mark = if ($angle -lt 3.0) { ' <- ON THE SUN' } elseif ($angle -lt 8.0) { (' <- {0:F0} deg from the sun' -f $angle) } else { '' }
            Say ('  {0,-11} {1:F4} {2:F4} {3,6:F2} {4,8:F3} {5,8:F3} | {6} {7} {8} {9} | {10,-8} | {11,-8} | {12:F3} {13:F3} {14:F3}{15}' -f `
                $v[0], $xw[0], $xw[1], ($xyz[1] / $zen[1]), ([Math]::PI * $xyz[1] / $cardPhys), ($model.Luminance * $bright / $card), `
                (Hex $old), (Hex $off), (Hex (Screen $model $bright $null)), (Hex $pic), $(if ($was) { $was } else { '-' }), $ue, $model.R, $model.G, $model.B, $mark)
            $summary.Add([pscustomobject]@{ Cfg = $cfg.Name; Sun = $h; View = $v[0]; El = $v[1]; Az = $v[2]; xA = (Xy $xyz)[0]; yA = (Xy $xyz)[1]; xW = $xw[0]; yW = $xw[1]
                                            YZen = $xyz[1] / $zen[1]; Phys = [Math]::PI * $xyz[1] / $cardPhys; Game = $model.Luminance * $bright / $card; WashCards = $model.Luminance * $bright / $washCard
                                            Now = (Hex $old); GlareOff = (Hex $off); Picture = (Hex $pic); Before = $was; Unreal = $ue; Card = (Hex $cardShown); Angle = $angle })
        }
    }
}

# ---- the inZoi street picture (the sun on the horizon), straight above its sun ----------------------
Say ''
Say 'inZoi street (docs\inzoi\street.png, sun centre 979,798; 21x21 means, display): 60 px #FFFFD9, 100 #FFFFD6, 200 #FFECCC, 300 #FBD5BC, 450 #DECBBD, 600 #CAB6AB, 760 (the frame''s top) #AC9EA0'
foreach ($h in 2.0, -1.0) {
    $rows = $summary | Where-Object { $_.Cfg -eq 'default' -and $_.Sun -eq $h -and $_.Az -eq 0.0 -and $_.El -ne 90.0 } | Sort-Object El
    Say ("  the model toward the sun at {0} deg (0 2 5 10 20 45 up), as drawn: {1}" -f $h, (($rows | ForEach-Object { $_.Now }) -join ' '))
}

# ---- the camera's height ---------------------------------------------------------------------------
$sky = Tables 'default' 100.0 $realSkyType::SkyHaze
Say ''
Say 'the camera''s height (default tables): xyA and Y over the 0-km zenith''s'
foreach ($h in 30.0, 5.0) {
    $sunDir = ViewDir $h 0.0
    $z0 = $sky.SkyRadiance(0.0, (ViewDir 90.0 0.0), $sunDir)[1]
    foreach ($alt in 0.0, 0.3, 1.0, 3.0, 10.0) {
        $cells = foreach ($v in @(@(90.0, 0.0), @(2.0, 90.0), @(2.0, 0.0))) {
            $xyz = $sky.SkyRadiance($alt, (ViewDir $v[0] $v[1]), $sunDir); $xa = Xy $xyz
            '{0:F4} {1:F4} Y {2:F2}' -f $xa[0], $xa[1], ($xyz[1] / $z0)
        }
        Say ("  sun {0,4} alt {1,4} km: zenith {2} | 2up 90az {3} | 2up 0az {4}" -f $h, $alt, $cells[0], $cells[1], $cells[2])
    }
}

# The wash round a bright sun ("Sun glare", 2026-11-14): every row it changes (its scene over GameTonemap.WashFrom
# level white cards), old -> new; every other row keeps its hex exactly.
Say ''
Say ("the sky's wash (Sun glare on; from {0} to {1} white cards): the rows it changes, glareOff -> NOW" -f $toneMapType::WashFrom, $toneMapType::WashTo)
$changed = $summary | Where-Object { $_.Now -ne $_.GlareOff }
foreach ($row in $changed) { Say ('  {0,-9} sun {1,4} {2,-11} {3,6:F2} clear cards: {4} -> {5}' -f $row.Cfg, $row.Sun, $row.View, $row.WashCards, $row.GlareOff, $row.Now) }
$under = $summary | Where-Object { $_.WashCards -le $toneMapType::WashFrom }
$keptUnder = ($under | Where-Object { $_.Now -eq $_.GlareOff }).Count
Say ("  {0} rows changed of {1}; rows at or under {2} card(s): {3}, of them unchanged {4}" -f $changed.Count, $summary.Count, $toneMapType::WashFrom, $under.Count, $keptUnder)

# The table for the other tools (ue-bench -Sky reads it): one row per configuration, sun and view.
$csv = [IO.Path]::ChangeExtension($Out, '.csv')
$summary | Export-Csv -NoTypeInformation -Path $csv -Encoding UTF8
[IO.File]::WriteAllLines([IO.Path]::GetFullPath($Out), $lines)
Write-Host ''
Write-Host "written: $Out and $csv"
