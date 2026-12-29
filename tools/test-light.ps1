# Offline checks of the light model, run against the BUILT mod DLL, no game needed:
#
#   dotnet build RealLight/RealLight.csproj -p:Deploy=false
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-light.ps1
#
# What is covered (Lighting\Daylight.cs, Lighting\LightFrame.cs -- pure code):
# - the daylight table against what real clear-sky daylight does: the reference sun at 1, a
#   near-white high sun, a dimmer and redder low one, nothing below the horizon, a sky light of
#   the right share, a bluer and dimmer twilight;
# - Unity's ambient mix against the editor probe of 2026-10-01 (ShadeSH9 of each trilight colour
#   alone), and its inverse: the light asked for is the light a surface gets;
# - Unity's colour conversions against the same probe (the sRGB curve, the 2.2 power above 1);
# - one frame at noon, at a low sun and at night with the default settings: the numbers the
#   author's game will get, printed as a table, and the relationships every slider promises
#   (exposure on everything, the sun slider on the sun alone, the sky's brightness through its
#   shader's power).

param(
    [string]$Dll = (Join-Path $PSScriptRoot "..\RealLight\bin\Debug\LightAndShade.dll")
)

$managed = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
[void][System.Reflection.Assembly]::LoadFrom("$managed\UnityEngine.dll")
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Dll))
$tableType = $asm.GetType('RealLight.Lighting.DaylightTable', $true)
$mixType = $asm.GetType('RealLight.Lighting.AmbientMix', $true)
$spaceType = $asm.GetType('RealLight.Lighting.ColourSpace', $true)
$frameType = $asm.GetType('RealLight.Lighting.LightFrame', $true)
$paramsType = $asm.GetType('RealLight.Lighting.LightParams', $true)
$rgbType = $asm.GetType('RealLight.Lighting.Rgb', $true)
$failed = 0

function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}

function Rgb([double]$r, [double]$g, [double]$b) { return [Activator]::CreateInstance($rgbType, [object[]]@($r, $g, $b)) }
function Lum($c) { return $c.Luminance }
function Show($c) { return "{0:F3} {1:F3} {2:F3}" -f $c.R, $c.G, $c.B }

function Sample($table, [double]$h) {
    $args1 = [object[]]@($h, $null, $null)
    $tableType.GetMethod('Sample').Invoke($table, $args1)
    return @{ Sun = $args1[1]; Sky = $args1[2] }
}

# ---- the daylight table ---------------------------------------------------------------------

$sw = [Diagnostics.Stopwatch]::StartNew()
$t = $tableType::Build(30.0, 0.15)
Check "the table builds" ($t -ne $null) ("{0} ms" -f $sw.ElapsedMilliseconds)

$defaultParams = [Activator]::CreateInstance($paramsType)
$gameBetaM = Rgb 0.0036 0.0036 0.0036
function Frame0([double]$elevation) {
    return $frameType::Compute($t, $defaultParams, [math]::Sin($elevation * [math]::PI / 180), $gameBetaM, 1.413)
}

$ref = Sample $t 60
Check "the sun at 60 degrees has luminance 1" ([math]::Abs((Lum $ref.Sun) - 1) -lt 0.01) ("{0:F4}" -f (Lum $ref.Sun))
$s = $ref.Sun
# Against the camera's 6500 K white (UE5's default; since 2026-10-02): a 5000-5500 K sun reads warm.
Check "  and is a warm white against a 6500 K camera (blue / red 0.55..0.80)" ($s.B / $s.R -gt 0.55 -and $s.B / $s.R -lt 0.80) ("rgb " + (Show $s))

$low = Sample $t 10
Check "a 10-degree sun is a fifth to a third of it" ((Lum $low.Sun) -gt 0.15 -and (Lum $low.Sun) -lt 0.35) ("{0:F3}" -f (Lum $low.Sun))
Check "  and orange (blue / red under 0.4)" ($low.Sun.B / $low.Sun.R -lt 0.4) ("rgb " + (Show $low.Sun))

$two = Sample $t 2
Check "a 2-degree sun is almost gone (under 2%)" ((Lum $two.Sun) -lt 0.02) ("{0:F4}" -f (Lum $two.Sun))

$set = Sample $t (-1)
Check "no sun below the horizon" ((Lum $set.Sun) -eq 0) ("{0}" -f (Lum $set.Sun))

$share = (Lum $ref.Sky) / (Lum $ref.Sun)
Check "the sky's light on the ground is 10-35% of the sun's (30 km)" ($share -gt 0.10 -and $share -lt 0.35) ("{0:F3}" -f $share)
Check "  and bluer than the sun" ($ref.Sky.B / $ref.Sky.R -gt $s.B / $s.R) ("sky " + (Show $ref.Sky))

$prev = -1; $mono = $true
foreach ($h in 1..75) { $l = Lum (Sample $t $h).Sun; if ($l -le $prev) { $mono = $false }; $prev = $l }
Check "the sun brightens all the way up" $mono ""

$tw = Sample $t (-3)
$top = Sample $t 0.5
Check "twilight at -3 degrees: dimmer than at sunset" ((Lum $tw.Sky) -lt (Lum $top.Sky) / 5) ("{0:F5} vs {1:F5}" -f (Lum $tw.Sky), (Lum $top.Sky))
Check "  and blue (blue / red over 1.5)" ($tw.Sky.B / $tw.Sky.R -gt 1.5) ("blue / red {0:F2}" -f ($tw.Sky.B / $tw.Sky.R))
$prev = 1e9; $mono = $true
foreach ($i in 0..60) { $h = 10 - $i * 0.5; $l = Lum (Frame0 $h).Up; if ($l -gt $prev + 1e-12) { $mono = $false; Write-Host "   up rises at $h deg: $l > $prev" }; $prev = $l }
Check "from a 10-degree sun to 20 degrees below the horizon, the shade only gets darker" $mono ""
Check "no negative colour at a 2-degree sun" ($two.Sun.B -ge 0 -and $two.Sun.G -ge 0) ("rgb " + (Show $two.Sun))

$hazy = Sample ($tableType::Build(15.0, 0.15)) 60
$clear = Sample ($tableType::Build(60.0, 0.15)) 60
Check "hazier air: more of the light from the sky" ((Lum $hazy.Sky) -gt (Lum $clear.Sky)) ("15 km {0:F3}, 60 km {1:F3}" -f (Lum $hazy.Sky), (Lum $clear.Sky))

# ---- Unity's colour conversions (editor probe, 2026-10-01) ---------------------------------------

Check "gamma 0.5 -> linear 0.21404" ([math]::Abs($spaceType::GammaToLinear([double]0.5) - 0.21404) -lt 1e-5) ("{0:F5}" -f $spaceType::GammaToLinear([double]0.5))
Check "gamma 2 -> linear 4.59479 (a 2.2 power above 1)" ([math]::Abs($spaceType::GammaToLinear([double]2) - 4.59479) -lt 1e-4) ("{0:F5}" -f $spaceType::GammaToLinear([double]2))
$bad = 0
foreach ($i in 0..400) { $v = $i / 100.0; $back = $spaceType::LinearToGamma([double]$spaceType::GammaToLinear([double]$v)); if ([math]::Abs($back - $v) -gt 1e-9) { $bad++ } }
Check "gamma -> linear -> gamma, 0 to 4" ($bad -eq 0) "$bad off"

# ---- Unity's ambient mix (editor probe, 2026-10-01: each colour alone at 0.5) -----------------

$zero = Rgb 0 0 0
$half = Rgb 0.21404 0.21404 0.21404
$out = [object[]]@($half, $zero, $zero, $null, $null, $null)
$mixType.GetMethod('Forward').Invoke($null, $out)
Check "sky alone: up / side / down = 0.21404 / 0.01889 / 0.01259" (([math]::Abs($out[3].R - 0.21404) -lt 1e-4) -and ([math]::Abs($out[4].R - 0.01889) -lt 1e-4) -and ([math]::Abs($out[5].R - 0.01259) -lt 1e-4)) ("{0:F5} {1:F5} {2:F5}" -f $out[3].R, $out[4].R, $out[5].R)
$out = [object[]]@($zero, $half, $zero, $null, $null, $null)
$mixType.GetMethod('Forward').Invoke($null, $out)
Check "equator alone: -0.01259 / 0.17627 / -0.01259" (([math]::Abs($out[3].R + 0.01259) -lt 1e-4) -and ([math]::Abs($out[4].R - 0.17627) -lt 1e-4) -and ([math]::Abs($out[5].R + 0.01259) -lt 1e-4)) ("{0:F5} {1:F5} {2:F5}" -f $out[3].R, $out[4].R, $out[5].R)

$up = Rgb 0.62 0.84 1.20; $side = Rgb 0.57 0.68 0.87; $down = Rgb 0.53 0.53 0.53
$sol = [object[]]@($up, $side, $down, $null, $null, $null)
$mixType.GetMethod('Solve').Invoke($null, $sol)
$fwd = [object[]]@($sol[3], $sol[4], $sol[5], $null, $null, $null)
$mixType.GetMethod('Forward').Invoke($null, $fwd)
$err = [math]::Max([math]::Abs($fwd[3].B - $up.B), [math]::Max([math]::Abs($fwd[4].G - $side.G), [math]::Abs($fwd[5].R - $down.R)))
Check "solved trilight gives the asked-for light back" ($err -lt 1e-9) ("sky " + (Show $sol[3]) + ", equator " + (Show $sol[4]) + ", ground " + (Show $sol[5]))

# ---- frames with the defaults ------------------------------------------------------------------

$p = [Activator]::CreateInstance($paramsType)
$betaM = Rgb 0.0036 0.0036 0.0036
# The defaults' own air (the visibility and the ground of LightParams), as the game builds it.
$tDefault = $tableType::Build($p.VisibilityKm, $p.GroundAlbedo)
function Frame([double]$elevation, $params, [double]$gamma = 1.413) {
    $y = [math]::Sin($elevation * [math]::PI / 180)
    return $frameType::Compute($tDefault, $params, $y, $betaM, $gamma)
}

Write-Host ""
Write-Host ("      the defaults: {0} km, ground {1}%, buildings h/w {2}, clear sky" -f $p.VisibilityKm, ($p.GroundAlbedo * 100), $p.Canyon)
Write-Host "      sun    sun (linear)            lum   | shade up / side / down   | sunlit:shaded wall | sky: sunset brightness"
foreach ($h in @(60, 45, 30, 20, 10, 5, 2, -2, -6, -15)) {
    $f = Frame $h $p
    Write-Host ("      {0,4}   {1}  {2,5:F2} | {3:F3} / {4:F3} / {5:F3}    | {6,5:F1}:1            | {7:F2} {8:F2}" -f $h, (Show $f.Sun), (Lum $f.Sun), (Lum $f.Up), (Lum $f.Side), (Lum $f.Down), $f.WallContrast, $f.SunsetTime, $f.SkyBrightness)
}
Write-Host ""

$noon = Frame 60 $p
Check "noon: the sun is the game's 3.13" ([math]::Abs((Lum $noon.Sun) - 3.13) -lt 0.02) ("{0:F3}" -f (Lum $noon.Sun))
# The defaults since 2026-10-29 (the shade at its real 100%, a city's 15% ground) give 6.3:1, the old 175% / 40% 3-4:1.
Check "noon: a sunlit wall is 4-8x one in shade (the game alone: 17x)" ($noon.WallContrast -gt 4 -and $noon.WallContrast -lt 8) ("{0:F2}:1" -f $noon.WallContrast)
Check "noon: the sky's own sunset term is 1 (Rayleigh 1)" ($noon.SunsetTime -eq 1) ("{0}" -f $noon.SunsetTime)
Check "noon: the sky's betaR is the game's own at 680/550/440 nm" ([math]::Abs($noon.SkyBetaR.R - 0.005807) -lt 2e-5 -and [math]::Abs($noon.SkyBetaR.B - 0.03313) -lt 2e-4) ("betaR " + $noon.SkyBetaR)
Check "noon: no moon" ((Lum $noon.Moon) -eq 0) ("{0}" -f (Lum $noon.Moon))

$evening = Frame 20 $p
# 60 km air (the default since 2026-10-02) sheds less sky light than 30 km: 9:1 where 30 km gave 6.3:1.
Check "a 20-degree sun: the wall contrast is at its strongest (7-14x; the game alone: 30x)" ($evening.WallContrast -gt 7 -and $evening.WallContrast -lt 14) ("{0:F2}:1" -f $evening.WallContrast)

$night = Frame (-20) $p
Check "night: no sun" ((Lum $night.Sun) -eq 0) ("{0}" -f (Lum $night.Sun))
Check "  the moon and the night sky" ((Lum $night.Moon) -gt 0.05 -and (Lum $night.Up) -gt 0.02) ("moon {0:F3}, up {1:F3}" -f (Lum $night.Moon), (Lum $night.Up))

# The city's glow (LightFrame.CityGlowSky, CityLights): none in open country, the author's 10-27 night
# (NightLevel 860%, cloud 64%, built up 80%) +1.5 stops on level ground and warmer, none by day.
$cityLightsType = $asm.GetType('RealLight.Lighting.CityLights', $true)
Check "city glow: none in open country (built up 0)" ((Lum $night.CityGlow) -eq 0) ("{0}" -f (Lum $night.CityGlow))
$pc0 = [Activator]::CreateInstance($paramsType); $pc0.NightLevel = 8.6; $pc0.CloudCover = 0.64
$pc1 = [Activator]::CreateInstance($paramsType); $pc1.NightLevel = 8.6; $pc1.CloudCover = 0.64; $pc1.CityShare = 0.8
$cn0 = Frame (-24) $pc0; $cn1 = Frame (-24) $pc1
$cityStops = [math]::Log((Lum $cn1.Up) / (Lum $cn0.Up), 2)
$br0 = $cn0.Up.B / $cn0.Up.R; $br1 = $cn1.Up.B / $cn1.Up.R
Check "  the author's night downtown: +1.3..+1.7 stops on level ground, the walls too, warmer" ($cityStops -gt 1.3 -and $cityStops -lt 1.7 -and [math]::Log((Lum $cn1.Side) / (Lum $cn0.Side), 2) -gt 1.0 -and $br1 -lt $br0) ("up {0:F3} -> {1:F3} ({2:+0.00} st), side {3:F3} -> {4:F3}, blue/red {5:F2} -> {6:F2}" -f (Lum $cn0.Up), (Lum $cn1.Up), $cityStops, (Lum $cn0.Side), (Lum $cn1.Side), $br0, $br1)
$pcClear = [Activator]::CreateInstance($paramsType); $pcClear.NightLevel = 8.6; $pcClear.CityShare = 0.8
Check "  the clouds give it back x(1 + 2c)" ([math]::Abs((Lum $cn1.CityGlow) / (Lum (Frame (-24) $pcClear).CityGlow) - 2.28) -lt 1e-9) ("x{0:F3}" -f ((Lum $cn1.CityGlow) / (Lum (Frame (-24) $pcClear).CityGlow)))
$pcNoon0 = [Activator]::CreateInstance($paramsType); $pcNoon0.CloudCover = 1.0
$pcNoon1 = [Activator]::CreateInstance($paramsType); $pcNoon1.CloudCover = 1.0; $pcNoon1.CityShare = 1.0; $pcNoon1.CityGlow = 3.0
Check "  by day, even overcast at 300%, nothing (none from 2 deg up)" ((Lum (Frame 30 $pcNoon1).Side) -eq (Lum (Frame 30 $pcNoon0).Side) -and (Lum (Frame 2 $pcNoon1).Up) -eq (Lum (Frame 2 $pcNoon0).Up)) ("side {0:F4}" -f (Lum (Frame 30 $pcNoon1).Side))
$dusk = foreach ($h in @(2, 0, -2, -4, -6)) { "{0}: {1:F3}" -f $h, (Lum (Frame $h $pc1).Up) }
Write-Host ("        the author's night downtown through the dusk, level light: " + ($dusk -join " | "))

# The dusk's light (LightFrame.DuskSky): the author's 2026-11-05 pair, ground black under a lit sky,
# because the sky's light falls through the night's floor just above the horizon.
function DuskParams([double]$light, [double]$cloud) {
    $q = [Activator]::CreateInstance($paramsType); $q.SunScale = 6.8; $q.CloudCover = $cloud; $q.DuskLight = $light
    return $q
}
$dkOn = DuskParams 1.0 0.47; $dkOff = DuskParams 0.0 0.47
$dkRows = foreach ($h in @(6, 4, 2, 0, -2, -4, -6, -8)) { "{0}: {1:F3} (was {2:F3})" -f $h, (Lum (Frame $h $dkOn).Up), (Lum (Frame $h $dkOff).Up) }
Write-Host ("        the dusk's level light at the author's scale, cloud 47%: " + ($dkRows -join " | "))
$dkGain = (Lum (Frame (-2) $dkOn).Up) / (Lum (Frame (-2) $dkOff).Up)
Check "dusk light: the ground about a stop up 2 deg under the horizon" ($dkGain -gt 1.8 -and $dkGain -lt 2.6) ("x{0:F2}" -f $dkGain)
$dkMono = $true
foreach ($cloud in @(0.0, 0.47, 1.0)) {
    $q = DuskParams 1.0 $cloud; $prev = 1e9
    foreach ($i in 0..50) { $h = 15 - $i * 0.5; $l = Lum (Frame $h $q).Up; if ($l -gt $prev + 1e-9) { $dkMono = $false; Write-Host "   up rises at $h deg, cloud ${cloud}: $l > $prev" }; $prev = $l }
}
Check "  from 15 deg down the evening still only gets darker, clear or overcast" $dkMono ""
$dkSame = $true
foreach ($case in @(@(50, 0.0), @(50, 1.0), @(20, 0.47), @(-12, 0.47), @(-30, 0.0))) {
    $a = Frame $case[0] (DuskParams 1.0 $case[1]); $b = Frame $case[0] (DuskParams 0.0 $case[1])
    if ((Lum $a.Up) -ne (Lum $b.Up) -or (Lum $a.Side) -ne (Lum $b.Side) -or (Lum $a.Down) -ne (Lum $b.Down)) { $dkSame = $false; Write-Host ("   changed at {0} deg, cloud {1}" -f $case[0], $case[1]) }
}
Check "  nothing by day, under overcast at noon, or at night" $dkSame ""
$dkOver = Frame (-2) (DuskParams 1.0 1.0)
Check "  none under full overcast: no lit cloud base" ((Lum $dkOver.DuskLight) -eq 0) ("{0:F3}" -f (Lum $dkOver.DuskLight))
$dkNight = Lum (Frame (-20) $dkOff).Up
$dkPrev = 1e9; $dkStep = 0.0
foreach ($i in 0..240) { $h = 3 - $i * 0.05; $l = Lum (Frame $h $dkOn).Up; if ($dkPrev -lt 1e8) { $dkStep = [math]::Max($dkStep, $dkPrev - $l) }; $dkPrev = $l }
Check "  it meets the night's light with no step" ($dkStep -lt 0.02 -and [math]::Abs((Lum (Frame (-9) $dkOn).Up) - $dkNight) -lt 1e-9) ("largest fall in 0.05 deg {0:F4}" -f $dkStep)
$dkPhys = DuskParams 1.0 0.47; $dkPhys.SunScale = 1.0; $dkPhysOff = DuskParams 0.0 0.47; $dkPhysOff.SunScale = 1.0
Check "  under the night's floor (a scale of 1) it adds nothing" ((Lum (Frame 0 $dkPhys).Up) -eq (Lum (Frame 0 $dkPhysOff).Up)) ("{0:F3}" -f (Lum (Frame 0 $dkPhys).Up))
$dkCloud = (Frame 0 (DuskParams 1.0 0.9)).DuskLight; $dkClear = (Frame 0 (DuskParams 1.0 0.0)).DuskLight; $dkBlue = (Frame (-4) $dkOn).DuskLight; $dkNoon = (Frame 0 $dkOn).DuskLight
Check "  warmer under the sunset's clouds than clear, bluer as it goes" (($dkCloud.B / $dkCloud.R) -lt ($dkClear.B / $dkClear.R) -and ($dkBlue.B / $dkBlue.R) -gt ($dkNoon.B / $dkNoon.R)) ("B/R at 0 deg cloud 90% {0:F2}, clear {1:F2}; cloud 47% {2:F2}, at -4 {3:F2}" -f ($dkCloud.B / $dkCloud.R), ($dkClear.B / $dkClear.R), ($dkNoon.B / $dkNoon.R), ($dkBlue.B / $dkBlue.R))
$grid = New-Object 'single[]' 289; for ($i = 0; $i -lt 289; $i++) { $grid[$i] = 35 }
Check "  floor area: a 20 x 20 m, 35 m block = 4000 m2 (3.5 m storeys); the share half at a ratio 0.5" ([math]::Abs($cityLightsType::FloorArea($grid, -10, -10, 10, 10) - 4000) -lt 1e-6 -and [math]::Abs($cityLightsType::Share(0.5) - 0.5) -lt 1e-12) ("{0:F0} m2, share(2) {1:F2}" -f $cityLightsType::FloorArea($grid, -10, -10, 10, 10), $cityLightsType::Share(2.0))

$p2 = [Activator]::CreateInstance($paramsType); $p2.ExposureEv = 1.0
$bright = Frame 60 $p2
Check "+1 stop: the sun twice as bright" ([math]::Abs((Lum $bright.Sun) / (Lum $noon.Sun) - 2) -lt 1e-9) ("x{0:F4}" -f ((Lum $bright.Sun) / (Lum $noon.Sun)))
Check "  the shade twice as bright" ([math]::Abs((Lum $bright.Side) / (Lum $noon.Side) - 2) -lt 1e-9) ("x{0:F4}" -f ((Lum $bright.Side) / (Lum $noon.Side)))
Check "  the sky twice as bright on screen (its power 1.413)" ([math]::Abs([math]::Pow($bright.SkyBrightness / $noon.SkyBrightness, 1.413) - 2) -lt 1e-6) ("x{0:F4}" -f [math]::Pow($bright.SkyBrightness / $noon.SkyBrightness, 1.413))

$p3 = [Activator]::CreateInstance($paramsType); $p3.SunStrength = 1.5
$strong = Frame 60 $p3
Check "the sun slider moves the sun alone" ([math]::Abs((Lum $strong.Sun) / (Lum $noon.Sun) - 1.5) -lt 1e-9 -and [math]::Abs((Lum $strong.Side) - (Lum $noon.Side)) -lt 1e-12) ("sun x{0:F3}, shade x{1:F3}" -f ((Lum $strong.Sun) / (Lum $noon.Sun)), ((Lum $strong.Side) / (Lum $noon.Side)))

$p4 = [Activator]::CreateInstance($paramsType); $p4.ShadeFill = 2.0
$flat = Frame 60 $p4
Check "the shade slider moves the shade alone" ([math]::Abs((Lum $flat.Side) / (Lum $noon.Side) - 2.0 / $p.ShadeFill) -lt 1e-9 -and [math]::Abs((Lum $flat.Sun) - (Lum $noon.Sun)) -lt 1e-12) ("shade x{0:F3}, sun x{1:F3}" -f ((Lum $flat.Side) / (Lum $noon.Side)), ((Lum $flat.Sun) / (Lum $noon.Sun)))

# ---- under the game's sun (Render It!'s; the sun is held off in this version) ----------------------

# The author's game, 11:56 log: Render It!'s sun lum 5.17 at 50.9 degrees, 100 km, ground 40%.
$tAuthor = $tableType::Build(100.0, 0.40)
$y51 = [math]::Sin(50.9 * [math]::PI / 180)
$follow = $frameType::FollowScale($tAuthor, $y51, 5.17)
Check "the game's 5.17 sun at 50.9 deg is 1.7x the real one (the log's 3.04)" ([math]::Abs($follow - 1.70) -lt 0.02) ("x{0:F3}" -f $follow)
Check "  not compared below 10 deg, nor with the game's sun off (the last one is kept)" ([double]::IsNaN($frameType::FollowScale($tAuthor, [math]::Sin(9.9 * [math]::PI / 180), 5.17)) -and [double]::IsNaN($frameType::FollowScale($tAuthor, $y51, 0.0))) "NaN, NaN"
Check "  held within three stops" ([math]::Abs($frameType::FollowScale($tAuthor, $y51, 1000.0) - 8) -lt 1e-9 -and [math]::Abs($frameType::FollowScale($tAuthor, $y51, 0.001) - 0.125) -lt 1e-9) ("x{0} / x{1}" -f $frameType::FollowScale($tAuthor, $y51, 1000.0), $frameType::FollowScale($tAuthor, $y51, 0.001))
# The same sun in the defaults' air (Frame's table).
$follow = $frameType::FollowScale($tDefault, $y51, 5.17)
$pg = [Activator]::CreateInstance($paramsType); $pg.GameSun = 5.17; $pg.SunScale = $follow
$under = Frame 50.9 $pg
$ours = Frame 50.9 $p
Check "  the shade and both skies on its scale (the game's sky through its power)" ([math]::Abs((Lum $under.Side) / (Lum $ours.Side) - $follow) -lt 1e-9 -and [math]::Abs($under.RealSkyBrightness / $ours.RealSkyBrightness - $follow) -lt 1e-9 -and [math]::Abs([math]::Pow($under.SkyBrightness / $ours.SkyBrightness, 1.413) - $follow) -lt 1e-6) ("shade x{0:F3}, real sky x{1:F3}, game sky on screen x{2:F3}" -f ((Lum $under.Side) / (Lum $ours.Side)), ($under.RealSkyBrightness / $ours.RealSkyBrightness), [math]::Pow($under.SkyBrightness / $ours.SkyBrightness, 1.413))
Check "  a sunlit wall keeps the real ratio to one in shade" ([math]::Abs($under.WallContrast - $ours.WallContrast) / $ours.WallContrast -lt 0.01) ("{0:F2}:1, under the real sun {1:F2}:1" -f $under.WallContrast, $ours.WallContrast)
$pgNight = [Activator]::CreateInstance($paramsType); $pgNight.GameSun = 0.0; $pgNight.SunScale = $follow
$nightUnder = Frame (-20) $pgNight
Check "  the night's floor is the night's, whatever the scale" ([math]::Abs((Lum $nightUnder.Up) - (Lum $night.Up)) -lt 1e-12) ("up {0:F4}" -f (Lum $nightUnder.Up))

# ---- clouds and buildings ---------------------------------------------------------------------

# The model's own light (shade slider 100%): the slider's fade under cloud is checked on its own below.
$open = [Activator]::CreateInstance($paramsType); $open.Canyon = 0.0; $open.CloudCover = 0.0; $open.ShadeFill = 1.0; $open.ShadeBlue = 1.0
$f0 = Frame 50 $open
Check "open country, clear sky: a wall gets half the sky and half the ground" ([math]::Abs($f0.Side.Luminance - 0.5 * ($f0.Up.Luminance + $f0.Down.Luminance)) -lt 1e-9) ("side {0:F3}, up {1:F3}, down {2:F3}" -f $f0.Side.Luminance, $f0.Up.Luminance, $f0.Down.Luminance)
Check "  none of it the overcast's" ($f0.OvercastShare -eq 0) ("{0}" -f $f0.OvercastShare)

$cloudy = [Activator]::CreateInstance($paramsType); $cloudy.Canyon = 0.0; $cloudy.CloudCover = 0.47; $cloudy.CloudShadowsDrawn = $true; $cloudy.ShadeFill = 1.0
$f1 = Frame 50 $cloudy
Check "a fair-weather cover (47%): brighter shade (Kasten & Czeplak's diffuse x1.4)" ($f1.Up.Luminance / $f0.Up.Luminance -gt 1.2 -and $f1.Up.Luminance / $f0.Up.Luminance -lt 1.6) ("x{0:F2}" -f ($f1.Up.Luminance / $f0.Up.Luminance))
Check "  and greyer (blue / red of a wall in shade under 1.2)" ($f1.Side.B / $f1.Side.R -lt 1.2 -and $f1.Side.B / $f1.Side.R -lt $f0.Side.B / $f0.Side.R) ("{0:F2}, clear {1:F2}" -f ($f1.Side.B / $f1.Side.R), ($f0.Side.B / $f0.Side.R))
Check "  the sun untouched where the clouds' shadows are drawn" ([math]::Abs($f1.Sun.Luminance - $f0.Sun.Luminance) -lt 1e-12) ("{0:F3}" -f $f1.Sun.Luminance)
$overcast = [Activator]::CreateInstance($paramsType); $overcast.CloudCover = 0.97
$f2 = Frame 50 $overcast
Check "overcast with no cloud shadows drawn: the sun dimmed to under a tenth" ($f2.Sun.Luminance / $f0.Sun.Luminance -lt 0.1) ("x{0:F3}" -f ($f2.Sun.Luminance / $f0.Sun.Luminance))
$off = [Activator]::CreateInstance($paramsType); $off.Canyon = 0.0; $off.CloudCover = 0.97; $off.CloudLight = $false; $off.ShadeFill = 1.0
$f3 = Frame 50 $off
Check "  the clouds switch off: the clear-sky light" ([math]::Abs($f3.Up.Luminance - $f0.Up.Luminance) -lt 1e-12) ("{0:F3}" -f $f3.Up.Luminance)

# The overcast sky (CIE type 1, Moon and Spencer 1942): a wall gets 0.396 of the level light where a
# uniform sky gives it half -- (3 pi + 8) / (7 pi) of the uniform sky's share.
Check "the overcast sky on a wall: (3 pi + 8) / (14 pi) = 0.396 of the level light" ([math]::Abs($frameType::OvercastWall / 2 - 0.39618) -lt 1e-5) ("{0:F5}" -f ($frameType::OvercastWall / 2))
$grey = [Activator]::CreateInstance($paramsType); $grey.Canyon = 0.0; $grey.CloudCover = 1.0; $grey.ShadeFill = 1.0
$f5 = Frame 50 $grey
Check "  full cover: all the sky light is the overcast's" ([math]::Abs($f5.OvercastShare - 1) -lt 1e-9) ("{0:F4}" -f $f5.OvercastShare)
Check "  open country under it: a wall gets 0.396 of the sky and half the ground" ([math]::Abs($f5.Side.Luminance - (0.5 * $frameType::OvercastWall * $f5.Up.Luminance + 0.5 * $f5.Down.Luminance)) -lt 1e-9) ("side {0:F4}, up {1:F4}, down {2:F4}" -f $f5.Side.Luminance, $f5.Up.Luminance, $f5.Down.Luminance)
Check "  the level light as before (the overcast's shape moves none of it)" ([math]::Abs($f5.Up.Luminance - $f5.Illuminance * $f5.SunScale) / $f5.Up.Luminance -lt 1e-9) ("up {0:F4}, the light on level ground {1:F4}" -f $f5.Up.Luminance, $f5.Illuminance)
$half = [Activator]::CreateInstance($paramsType); $half.Canyon = 0.0; $half.CloudCover = 0.6; $half.ShadeFill = 1.0
$f6 = Frame 50 $half
Check "  broken cloud: a part overcast, a wall between the two" ($f6.OvercastShare -gt 0.2 -and $f6.OvercastShare -lt 0.95 -and $f6.Side.Luminance -lt 0.5 * ($f6.Up.Luminance + $f6.Down.Luminance) -and $f6.Side.Luminance -gt 0.5 * ($frameType::OvercastWall * $f6.Up.Luminance + $f6.Down.Luminance)) ("share {0:F2}, side {1:F4}" -f $f6.OvercastShare, $f6.Side.Luminance)

# The shade slider lifts the shade against the sun: with the sun gone behind the clouds, the real light.
$clearLift = [Activator]::CreateInstance($paramsType); $clearLift.CloudCover = 0.0; $clearLift.ShadeFill = 1.75
$greyLift = [Activator]::CreateInstance($paramsType); $greyLift.CloudCover = 1.0; $greyLift.ShadeFill = 1.75
$greyReal = [Activator]::CreateInstance($paramsType); $greyReal.CloudCover = 1.0; $greyReal.ShadeFill = 1.0
$halfLift = [Activator]::CreateInstance($paramsType); $halfLift.CloudCover = 0.6; $halfLift.ShadeFill = 1.75
$fl = Frame 50 $clearLift; $gl = Frame 50 $greyLift; $gr = Frame 50 $greyReal; $hl = Frame 50 $halfLift
Check "the shade slider: whole in clear air" ([math]::Abs($fl.FillUnderCloud - 1.75) -lt 1e-12) ("{0:F3}" -f $fl.FillUnderCloud)
Check "  none under full cover: the slider at 175% gives the 100% light" ([math]::Abs($gl.FillUnderCloud - 1) -lt 1e-12 -and [math]::Abs((Lum $gl.Side) - (Lum $gr.Side)) -lt 1e-12 -and [math]::Abs((Lum $gl.Up) - (Lum $gr.Up)) -lt 1e-12) ("fill {0:F3}, side {1:F4} / {2:F4}" -f $gl.FillUnderCloud, (Lum $gl.Side), (Lum $gr.Side))
Check "  between with broken cloud, by the sun's beam left" ($hl.FillUnderCloud -gt 1 -and $hl.FillUnderCloud -lt 1.75) ("{0:F3}" -f $hl.FillUnderCloud)
$lowFill = [Activator]::CreateInstance($paramsType); $lowFill.CloudCover = 1.0; $lowFill.ShadeFill = 0.5
Check "  a darker slider gives way the same (the real light under overcast)" ([math]::Abs((Frame 50 $lowFill).FillUnderCloud - 1) -lt 1e-12) ("{0:F3}" -f (Frame 50 $lowFill).FillUnderCloud)

$street = [Activator]::CreateInstance($paramsType); $street.Canyon = 1.0; $street.CloudCover = 0.0; $street.ShadeBlue = 1.0
$f4 = Frame 50 $street
Check "a street as wide as its buildings are tall: greyer walls in shade" ($f4.Side.B / $f4.Side.R -lt $f0.Side.B / $f0.Side.R) ("{0:F2}, open {1:F2}" -f ($f4.Side.B / $f4.Side.R), ($f0.Side.B / $f0.Side.R))

# Blue in the shade (2026-10-29): the sky's light toward neutral by day, its luminance kept; none at the horizon.
$neutralSky = [Activator]::CreateInstance($paramsType); $neutralSky.Canyon = 0.0; $neutralSky.CloudCover = 0.0; $neutralSky.ShadeFill = 1.0; $neutralSky.ShadeBlue = 0.0
$f7 = Frame 50 $neutralSky
Check "blue in the shade 0%: the sky's light neutral, its luminance kept" ([math]::Abs($f7.Up.Luminance - $f0.Up.Luminance) / $f0.Up.Luminance -lt 1e-9 -and $f7.Up.B / $f7.Up.R -lt $f0.Up.B / $f0.Up.R -and $f7.Up.B / $f7.Up.R -lt 1.05) ("up B/R {0:F2} (real sky {1:F2}), lum {2:F4} / {3:F4}" -f ($f7.Up.B / $f7.Up.R), ($f0.Up.B / $f0.Up.R), $f7.Up.Luminance, $f0.Up.Luminance)
$f8 = Frame -0.5 $neutralSky; $f9 = Frame -0.5 $open
Check "  none with the sun at the horizon (the twilight's blue kept)" ([math]::Abs($f8.Up.B - $f9.Up.B) -lt 1e-12 -and [math]::Abs($f8.Up.R - $f9.Up.R) -lt 1e-12) ("up B/R {0:F3} / {1:F3}" -f ($f8.Up.B / $f8.Up.R), ($f9.Up.B / $f9.Up.R))

# ---- the real sky (Preetham 1999) ----------------------------------------------------------------

$skyType = $asm.GetType('RealLight.Lighting.RealSky', $true)
Check "turbidity: 30 km is about 3, 100 km about 2 (Preetham's clear skies)" ([math]::Abs($skyType::TurbidityFor(30.0, 1.0) - 3.06) -lt 0.05 -and [math]::Abs($skyType::TurbidityFor(100.0, 1.0) - 1.95) -lt 0.05) ("{0:F2} / {1:F2}" -f $skyType::TurbidityFor(30.0, 1.0), $skyType::TurbidityFor(100.0, 1.0))
$light = Frame 50 $defaultParams
$rs = $skyType::Build(50.0, 3.0, 0.15, $t.WhiteXyz, $light.ClearSkyLight)
$sunDir = [double[]]@([math]::Cos(50 * [math]::PI / 180), [math]::Sin(50 * [math]::PI / 180), 0.0)
function SkyAt([double]$elev, [double]$az = 90.0) { $e = $elev * [math]::PI / 180; $a = $az * [math]::PI / 180; return $rs.Colour([double[]]@(([math]::Cos($e) * [math]::Cos($a)), ([math]::Sin($e)), ([math]::Cos($e) * [math]::Sin($a))), $sunDir) }
function Hue($c) { $mx = [math]::Max($c.R, [math]::Max($c.G, $c.B)); $mn = [math]::Min($c.R, [math]::Min($c.G, $c.B)); if ($mx - $mn -lt 1e-12) { return -1 }
    if ($mx -eq $c.B) { return 60 * (($c.R - $c.G) / ($mx - $mn) + 4) } elseif ($mx -eq $c.G) { return 60 * (($c.B - $c.R) / ($mx - $mn) + 2) } else { $h = 60 * ((($c.G - $c.B) / ($mx - $mn)) % 6); if ($h -lt 0) { $h += 360 }; return $h } }
$zen = SkyAt 90; $ten = SkyAt 10; $low = SkyAt 2
Check "the zenith is blue (blue / red over 1.8)" ($zen.B / $zen.R -gt 1.8) ("rgb " + (Show $zen))
Check "10 degrees up is about as bright as the zenith (0.7-1.6x; the CIE clear sky), not 5x as the game's sky" ((Lum $ten) / (Lum $zen) -gt 0.7 -and (Lum $ten) / (Lum $zen) -lt 1.6) ("x{0:F2}" -f ((Lum $ten) / (Lum $zen)))
Check "  and still blue (blue / red over 1.3)" ($ten.B / $ten.R -gt 1.3) ("rgb " + (Show $ten))
Check "2 degrees up: paler, not white (blue / red over 1.1)" ($low.B / $low.R -gt 1.1) ("rgb " + (Show $low))
# The third run's pink horizon: Preetham's colour went violet to pink there (hue 249-331).
$hues = @(); foreach ($az in 30.0, 90.0, 180.0) { foreach ($e in 1.0, 3.0, 5.0) { $hues += (Hue (SkyAt $e $az)) } }
$worstHue = ($hues | Measure-Object -Maximum).Maximum
Check "the horizon (1-5 degrees, toward / side-on / away from the sun) stays blue, never violet or pink (hue under 235)" ($worstHue -lt 235 -and ($hues | Measure-Object -Minimum).Minimum -gt 180) (($hues | ForEach-Object { "{0:F0}" -f $_ }) -join " ")
# Toward a low sun the model's fit drifted green-cyan (hue 140-175 at saturation 0.2); held to the
# daylight locus, only a near-white tint may remain there.
$greens = @()
foreach ($visLow in 60.0, 15.0) {
    $tLow = $tableType::Build($visLow, 0.15); $pLow = [Activator]::CreateInstance($paramsType); $pLow.VisibilityKm = $visLow
    $fLow = $frameType::Compute($tLow, $pLow, [math]::Sin(20 * [math]::PI / 180), $gameBetaM, 1.413)
    $rsLow = $skyType::Build(20.0, $skyType::TurbidityFor($visLow, 1.0), 0.15, $tLow.WhiteXyz, $fLow.ClearSkyLight)
    $sunLow = [double[]]@([math]::Cos(20 * [math]::PI / 180), [math]::Sin(20 * [math]::PI / 180), 0.0)
    foreach ($az in 30.0, 90.0, 180.0) { foreach ($e in 0.5, 1.0, 2.0, 3.0, 5.0) {
        $er = $e * [math]::PI / 180; $ar = $az * [math]::PI / 180
        $c = $rsLow.Colour([double[]]@(([math]::Cos($er) * [math]::Cos($ar)), ([math]::Sin($er)), ([math]::Cos($er) * [math]::Sin($ar))), $sunLow)
        $mx = [math]::Max($c.R, [math]::Max($c.G, $c.B)); $sat = ($mx - [math]::Min($c.R, [math]::Min($c.G, $c.B))) / $mx; $hue = Hue $c
        if ($hue -gt 75 -and $hue -lt 185 -and $sat -gt 0.12) { $greens += ("{0} km az {1} {2} deg: hue {3:F0} sat {4:F2}" -f $visLow, $az, $e, $hue, $sat) }
    } }
}
Check "a 20-degree sun (60 and 15 km): no green-cyan band at the horizon (hue 75-185 only near white, saturation under 0.12)" ($greens.Count -eq 0) ($(if ($greens.Count -eq 0) { "none" } else { $greens -join "; " }))
# No look on the sky since 2026-11-14: its colour is the model's, on the screen's colours (no channel under 0).
$plainSky = $rs.Colour([double[]]@(-0.5, 0.7, 0.5), $sunDir)
Check "the sky's colour is the model's own and never under 0 in a channel" ($plainSky.R -ge 0 -and $plainSky.G -ge 0 -and $plainSky.B -ge 0) ("rgb " + (Show $plainSky) + ("  hue {0:F1}" -f (Hue $plainSky)))
# The sky sheds the clear-sky light the shade gets: its radiance x cos over the hemisphere / pi.
$sum = 0.0; $rings = 32; $segs = 64
for ($i = 0; $i -lt $rings; $i++) {
    $th = ($i + 0.5) / $rings * [math]::PI / 2
    $w = [math]::Sin($th) * [math]::Cos($th) * ([math]::PI / 2 / $rings) * (2 * [math]::PI / $segs)
    for ($j = 0; $j -lt $segs; $j++) {
        $ph = ($j + 0.5) / $segs * 2 * [math]::PI
        # Each element in its own parentheses: PowerShell's comma binds tighter than *.
        $dir = [double[]]@(([math]::Sin($th) * [math]::Cos($ph)), ([math]::Cos($th)), ([math]::Sin($th) * [math]::Sin($ph)))
        $sum += (Lum ($rs.Colour($dir, $sunDir))) * $w
    }
}
Check "the sky's light on level ground is the clear-sky light the shade gets (within 3%)" ([math]::Abs($sum / [math]::PI / $light.ClearSkyLight - 1) -lt 0.03) ("{0:F3} vs {1:F3}" -f ($sum / [math]::PI), $light.ClearSkyLight)

$sunset = [object[]]@([double]0, $null, $null, $null)
$frameType.GetMethod('SunTerms').Invoke($null, $sunset)
Check "the game's sun terms at the horizon: day 0.739, sunset 0" ([math]::Abs($sunset[1] - 0.739) -lt 1e-9 -and $sunset[3] -eq 0) ("day {0:F3}, night {1:F3}, sunset {2:F3}" -f $sunset[1], $sunset[2], $sunset[3])

# ---- the picture (Picture.cs) ------------------------------------------------------------------

$picType = $asm.GetType('RealLight.Lighting.Picture', $true)
# 0.0 and 1.0, not 0 and 1: [math]::Max(0, $v) picks the INTEGER overload and truncates.
function Code([double]$v) { $v = [math]::Max(0.0, [math]::Min(1.0, $v)); $s = if ($v -le 0.0031308) { 12.92 * $v } else { 1.055 * [math]::Pow($v, 1 / 2.4) - 0.055 }; return 255 * $s }
function Shown([double]$scene) { $c = $picType::Apply((Rgb $scene $scene $scene)); return Code (Lum $c) }

# Step 9 (2026-10-24): Light and Shade's picture is fitted to the author's look -- the game's tonemapper
# and Relight2 Lush -- by tools\picture-bench.ps1. Today's greys through that chain (the bench's
# greys.tsv, step 7's tone apart), scene grey -> screen code; the fit is held to them within 7
# (its worst, 6.5 at a 0.15 grey: the pixels it was fitted on are coloured, the knots' tint warms greys).
$lush = @(@(0.02, 9), @(0.05, 25), @(0.1, 49), @(0.15, 75), @(0.2, 102), @(0.3, 145), @(0.4, 175), @(0.6, 207), @(0.8, 221), @(1.1, 236), @(2.0, 248))
$worst = 0.0; $line = @()
foreach ($r in $lush) { $d = (Shown $r[0]) - $r[1]; $line += ("{0}:{1:F0}/{2}" -f $r[0], (Shown $r[0]), $r[1]); if ([math]::Abs($d) -gt $worst) { $worst = [math]::Abs($d) } }
Check "the picture's greys meet the game's camera + Relight2 Lush from deep shade to past white (within 7/255)" ($worst -le 7) (($line -join " ") + ("  worst {0:F1}" -f $worst))
$flat = (Code ($picType::GameGrey(0.05))) - 25
Check "  where the game's camera alone is far off (a 0.05 grey over 30/255 too light)" ($flat -gt 30) ("{0:F0}/255 for 25" -f (Code ($picType::GameGrey(0.05))))
Check "the game's own picture: black lifted to grey (0.01 -> about 41/255)" ([math]::Abs((Code ($picType::GameGrey(0.01))) - 41) -lt 3) ("{0:F1}/255" -f (Code ($picType::GameGrey(0.01))))

$mono = $true; $prev = -1.0
foreach ($e in -14..10) { $v = $picType::Curve([math]::Pow(2, $e)); if ($v -lt $prev) { $mono = $false }; $prev = $v }
Check "the curve: black stays black, it only rises, and rolls off without reaching white (2^10 under 1)" ($picType::Curve(0.0) -eq 0.0 -and $mono -and $prev -lt 1.0 -and $prev -gt 0.995) ("2^10 -> {0:F5}" -f $prev)
$rows = 0.0; foreach ($k in 0..2) { $m = $picType::Mixer; $rows = [math]::Max($rows, [math]::Abs($m[$k * 3] + $m[$k * 3 + 1] + $m[$k * 3 + 2] - 1.0)) }
Check "the channel mixer keeps a grey (its rows sum to 1)" ($rows -lt 1e-7) ("worst {0:E1}" -f $rows)
$inGamut = $true; $nan = $false
foreach ($c in @(@(5.0, 0.1, 0.05), @(0.02, 0.3, 4.0), @(0.0, 0.0, 9.0), @(40.0, 40.0, 40.0), @(1e-7, 0.0, 0.0))) {
    $o = $picType::Apply((Rgb $c[0] $c[1] $c[2]))
    foreach ($v in $o.R, $o.G, $o.B) { if ([double]::IsNaN($v)) { $nan = $true } elseif ($v -lt 0.0 -or $v -gt 1.0) { $inGamut = $false } }
}
Check "bright and saturated colours stay on the screen (0..1, no NaN)" ($inGamut -and -not $nan) ""
$white = $picType::Apply((Rgb 40.0 40.0 40.0))
Check "  a very bright grey is near white and still a grey" ($white.G -gt 0.95 -and [math]::Abs($white.R - $white.B) -lt 0.02) (Show $white)
$names = @($picType::Uniforms() | ForEach-Object { $_.Name })
Check "the shader's 11 globals (mixer rows, curve, six knots)" ($names.Count -eq 11 -and $names -contains '_RLCamCurve2' -and $names -contains '_RLCamKnot5') ($names -join ' ')

# ---- the air (Air.cs) ---------------------------------------------------------------------------

$airType = $asm.GetType('RealLight.Lighting.Air', $true)
$s60 = $airType::AerosolSigma(60.0, 1.0)
$t60 = $airType::Transmittance(0.0, 0.0, 60000.0, $s60)
Check "Koschmieder: at sea level, a black thing at the visibility keeps 2% of its contrast" ([math]::Abs($t60 - 0.02) -lt 1e-6) ("{0:F5}" -f $t60)
$flat = $airType::Transmittance(50.0, 50.0, 3000.0, $s60)
$down = $airType::Transmittance(2000.0, 0.0, 3000.0, $s60)
Check "  from 2 km up, 3 km of air is clearer than 3 km along the street" ($down -gt $flat) ("{0:F3} vs {1:F3}" -f $down, $flat)
# The Haze starts at row: none nearer than it, the same air past it as a camera standing at the start,
# no edge where it begins; a start of 0 is the air as before; the thickest fog takes the start away.
$startNear = $airType::Transmittance(50.0, 50.0, 1500.0, $s60, 1.0, 2000.0)
$startSame = $airType::Transmittance(50.0, 50.0, 5000.0, $s60, 1.0, 2000.0) - $airType::Transmittance(50.0, 50.0, 3000.0, $s60, 1.0)
$startEdge = 1.0 - $airType::Transmittance(50.0, 50.0, 2001.0, $s60, 1.0, 2000.0)
$startSlant = $airType::Transmittance(800.0, 0.0, 4000.0, $s60, 1.0, 2000.0) - $airType::Transmittance(400.0, 0.0, 2000.0, $s60, 1.0)
$startZero = $airType::Transmittance(800.0, 0.0, 4000.0, $s60, 1.0, 0.0) - $airType::Transmittance(800.0, 0.0, 4000.0, $s60, 1.0)
$startRgb = $airType::TransmittanceRgb(50.0, 50.0, 1500.0, $s60, 1.0, 2000.0)
Check "the haze's start: nothing nearer than it (level and by channel)" (($startNear -eq 1.0) -and ($startRgb.R -eq 1.0) -and ($startRgb.G -eq 1.0) -and ($startRgb.B -eq 1.0)) ("{0:F5}" -f $startNear)
Check "  past it, the air of a camera standing there (level, slanted); no edge; 0 = the air as before" (([math]::Abs($startSame) -lt 1e-12) -and ([math]::Abs($startSlant) -lt 1e-12) -and ($startEdge -lt 1e-3) -and ($startZero -eq 0.0)) ("{0:E2} {1:E2}, first metre {2:E2}" -f $startSame, $startSlant, $startEdge)
Check "  the game's fog takes it away: all of it at clear weather, half at 0.5, none at the thickest" (($airType::StartInFog(2000.0, 0.0) -eq 2000.0) -and ($airType::StartInFog(2000.0, 0.5) -eq 1000.0) -and ($airType::StartInFog(2000.0, 1.0) -eq 0.0)) ""
$a = $airType::OpticalDepth(100.0, 100.4, 1000.0, 1200.0); $b = $airType::OpticalDepth(100.0, 101.6, 1000.0, 1200.0)
Check "  the slant formula meets the level one" ([math]::Abs($a - $b) / $a -lt 1e-3) ("{0:F3} / {1:F3}" -f $a, $b)
Check "the game's thickest fog brings the visibility down to 0.8 km" ([math]::Abs($airType::VisibilityInFog(60.0, 1.0) - 0.8) -lt 1e-9 -and [math]::Abs($airType::VisibilityInFog(60.0, 0.0) - 60.0) -lt 1e-9) ("{0:F2} / {1:F2}" -f $airType::VisibilityInFog(60.0, 1.0), $airType::VisibilityInFog(60.0, 0.0))
# Hidden/DayNight/Fog over a sky pixel: saturate(1 - y / band), y = the far plane's height there
# (the camera's height looking level, 0 where the far plane dips to sea level).
function BandFog([double]$y, [double]$band) { [math]::Max(0.0, [math]::Min(1.0, 1.0 - $y / $band)) }
$bandOk = $true; $bandText = @()
foreach ($camY in 150.0, 700.0, 2500.0) {
    $h = $airType::HorizonHeight(800.0, 1.0, $camY)
    $atHorizon = BandFog $camY $h; $above = BandFog ($camY + 50.0) $h; $atSea = BandFog 0.0 $h; $mid = BandFog ($camY / 2.0) $h
    if ($atHorizon -gt 1e-4 -or $above -gt 0.0 -or $atSea -lt 1.0 -or [math]::Abs($mid - 0.5) -gt 1e-3) { $bandOk = $false }
    $bandText += "cam {0:F0} m: {1:F3} at the horizon, {2:F2} half way down, {3:F2} at sea level" -f $camY, $atHorizon, $mid, $atSea
}
Check "the game's horizon band by day: ends exactly at the horizon, full where the far plane meets the sea" $bandOk ($bandText -join "; ")
$night = $airType::HorizonHeight(3250.0, 0.0, 700.0); $noCam = $airType::HorizonHeight(3250.0, 1.0, [double]::NaN)
Check "  its own at night and before the camera is known" ([math]::Abs($night - 3250.0) -lt 0.5 -and [math]::Abs($noCam - 3250.0) -lt 0.5) ("{0:F0} / {1:F0} / dusk half way {2:F0}" -f $night, $noCam, $airType::HorizonHeight(3250.0, 0.5, 700.0))
$natNight = $airType::BandWeight(0.0, 0.0); $cineNight = $airType::BandWeight(0.0, 1.0); $cineDusk = $airType::BandWeight(0.4, 1.0)
$natDusk = $airType::BandWeight(0.4, 0.0); $natDay = $airType::BandWeight(1.0, 0.0); $cineDay = $airType::BandWeight(1.0, 1.0)
Check "  off the night sky in Natural (nothing over the horizon at 3200 m of band), Cinematic's night and dusk as before" ($natNight -eq 1.0 -and $natDusk -eq 1.0 -and $natDay -eq 1.0 -and $cineDay -eq 1.0 -and $cineNight -eq 0.0 -and [math]::Abs($cineDusk - 0.4) -lt 1e-12 -and (BandFog 750.0 ($airType::HorizonHeight(3200.0, $natNight, 700.0))) -eq 0.0 -and (BandFog 750.0 ($airType::HorizonHeight(3200.0, $cineNight, 700.0))) -gt 0.7) ("Natural {0:F1} / {1:F1} / {2:F1}, Cinematic {3:F1} / {4:F1} / {5:F1} (night / dusk / day)" -f $natNight, $natDusk, $natDay, $cineNight, $cineDusk, $cineDay)
# By channel (step 4): the clean air takes blue first, the haze nearly greyly; green is the
# one-share air's within a few percent (its clean air there is 550 nm against the luminance's mix).
$rgbFar = $airType::TransmittanceRgb(50.0, 50.0, 10000.0, $s60)
$oneFar = $airType::Transmittance(50.0, 50.0, 10000.0, $s60)
Check "the air by channel: 10 km along the street lets through less blue than green than red" ($rgbFar.B -lt $rgbFar.G -and $rgbFar.G -lt $rgbFar.R) ("R {0:F3} G {1:F3} B {2:F3}" -f $rgbFar.R, $rgbFar.G, $rgbFar.B)
Check "  green within 3% of the one share it replaces" ([math]::Abs($rgbFar.G / $oneFar - 1.0) -lt 0.03) ("{0:F4} for {1:F4}" -f $rgbFar.G, $oneFar)

# Haze colour's warm side (2026-10-29): toward a 4000 K white at the air's own luminance.
$blueAir = Rgb 0.30 0.42 0.62
$lumOf = { param($c) 0.2126 * $c.R + 0.7152 * $c.G + 0.0722 * $c.B }
$warmAll = $airType::Warmed($blueAir, -1.0); $warmHalf = $airType::Warmed($blueAir, -0.5); $same = $airType::Warmed($blueAir, 0.5)
Check "warm haze: the warm white has unit luminance, red over green over blue" ([math]::Abs((& $lumOf $airType::WarmHaze) - 1.0) -lt 1e-3 -and $airType::WarmHaze.R -gt $airType::WarmHaze.G -and $airType::WarmHaze.G -gt $airType::WarmHaze.B) ("{0}" -f $airType::WarmHaze)
Check "warm haze: -100% is the warm white at the air's luminance, -50% half way, 0% and up untouched" ([math]::Abs((& $lumOf $warmAll) - (& $lumOf $blueAir)) -lt 1e-9 -and [math]::Abs($warmAll.B / $warmAll.R - $airType::WarmHaze.B / $airType::WarmHaze.R) -lt 1e-9 -and [math]::Abs($warmHalf.R - 0.5 * ($blueAir.R + $warmAll.R)) -lt 1e-9 -and $same.R -eq $blueAir.R -and $same.B -eq $blueAir.B) ("all {0}, half {1}" -f $warmAll, $warmHalf)
$clean = $airType::TransmittanceRgb(50.0, 50.0, 10000.0, 0.0)
Check "  clean air alone: blue's extinction 5.7x red's (the game's 680/550/440 nm)" ([math]::Abs([math]::Log($clean.B) / [math]::Log($clean.R) - 5.705) -lt 0.01) ("x{0:F3}" -f ([math]::Log($clean.B) / [math]::Log($clean.R)))
# The slider scales the clean air with the haze (10-24: at 0% the clean air alone still took 12% at 10 km).
$none = $airType::TransmittanceRgb(50.0, 50.0, 10000.0, $airType::AerosolSigma(60.0, 0.0), 0.0)
$half = $airType::TransmittanceRgb(50.0, 50.0, 10000.0, $airType::AerosolSigma(60.0, 0.5), 0.5)
$halfOff = [math]::Max([math]::Abs([math]::Log($half.R) / [math]::Log($rgbFar.R) - 0.5), [math]::Abs([math]::Log($half.B) / [math]::Log($rgbFar.B) - 0.5))
Check "the haze slider: 0% lets everything through, 50% half the air (clean and haze) at 10 km" (($none.R -eq 1.0) -and ($none.G -eq 1.0) -and ($none.B -eq 1.0) -and ($halfOff -lt 1e-9)) ("0%: {0} {1} {2}; 50%: R {3:F3} G {4:F3} B {5:F3}" -f $none.R, $none.G, $none.B, $half.R, $half.G, $half.B)
# The air shows its sky through the game's tonemapper (GameTonemap): on a grey, the picture's
# GameGrey (the same disassembly; it rounds the way back to 0.895); colour ratios kept.
$tm = $asm.GetType('RealLight.Lighting.GameTonemap', $true)::Author
$tmOff = 0.0
foreach ($s in 0.01, 0.05, 0.2, 1.0, 3.5, 10.0) { $tmOff = [math]::Max($tmOff, [math]::Abs($tm.Show((Rgb $s $s $s)).G / $picType::GameGrey($s) - 1.0)) }
$tmBlue = $tm.Show((Rgb 3.0 3.5 4.2))
Check "the game's tonemapper as the air shows its sky: GameGrey on greys within 0.05%, ratios kept" (($tmOff -lt 5e-4) -and ([math]::Abs($tmBlue.B / $tmBlue.R - 1.4) -lt 1e-9)) ("worst {0:P3}; sky 3.0/3.5/4.2 -> codes {1:F0} {2:F0} {3:F0}" -f $tmOff, (Code $tmBlue.R), (Code $tmBlue.G), (Code $tmBlue.B))
# The sun glare's wash (2026-11-14): its white card (SunGlare.ClearCard) is the clear sky's at the sun's height, on the
# sky's scale -- the cloud cover, the clouds' shadows, the Light in the shade row and the game's sun as drawn must not
# move it (a smaller card would wash a day sky whose blue is at the screen's ceiling); the sun's scale moves it as it
# moves the sky. And the wash's gate: a dim colour far over the card is left alone, one at the ceiling washed.
$glareType = $asm.GetType('RealLight.Lighting.SunGlare', $true); $tmType = $asm.GetType('RealLight.Lighting.GameTonemap', $true)
$cardWorst = 0.0; $cardRows = @()
foreach ($wcH in 2.0, 10.0, 30.0, 60.0) {
    $wcRef = $null
    foreach ($wcV in @(@(0.0, 1.0, $false, -1.0), @(0.5, 1.0, $false, -1.0), @(1.0, 1.0, $false, -1.0), @(0.0, 0.7, $false, -1.0), @(0.0, 1.5, $false, -1.0), @(0.5, 1.0, $true, -1.0), @(0.0, 1.0, $false, 3.0))) {
        $wcP = [Activator]::CreateInstance($paramsType); $wcP.SunScale = 7.0; $wcP.CloudCover = $wcV[0]; $wcP.ShadeFill = $wcV[1]; $wcP.CloudShadowsDrawn = $wcV[2]; $wcP.GameSun = $wcV[3]
        $wcC = $glareType::ClearCard((Frame $wcH $wcP))
        if ($null -eq $wcRef) { $wcRef = $wcC; $cardRows += ("{0:F0} deg {1:F4}" -f $wcH, $wcC) } else { $cardWorst = [math]::Max($cardWorst, [math]::Abs($wcC / $wcRef - 1.0)) }
    }
}
$pScaled = [Activator]::CreateInstance($paramsType); $pScaled.SunScale = 14.0
$pBase = [Activator]::CreateInstance($paramsType); $pBase.SunScale = 7.0
$scaleRatio = $glareType::ClearCard((Frame 30.0 $pScaled)) / $glareType::ClearCard((Frame 30.0 $pBase))
Check "the wash's card: the clear sky's at the sun's height alone (cloud 0/0.5/1, Light in the shade 70/150%, cloud shadows, the game's sun: none move it)" ($cardWorst -lt 1e-12 -and [math]::Abs($scaleRatio - 2.0) -lt 1e-9) ("{0}; worst {1:E1}; x2 the sun's scale: x{2:F3}" -f ($cardRows -join ', '), $cardWorst, $scaleRatio)
$dimWashed = $tmType::Wash((Rgb 0.5 0.3 0.2), 50.0, 1.0); $topWashed = $tmType::Wash((Rgb 1.3 0.7 0.3), 50.0, 1.0); $underCard = $tmType::Wash((Rgb 1.3 0.7 0.3), 0.9, 1.0); $setWashed = $tmType::Wash((Rgb 1.3 0.7 0.3), 50.0, 1.0, $tmType::WashFrom, $tmType::WashTo, 0.0); $halfSet = $tmType::Wash((Rgb 1.3 0.7 0.3), 50.0, 1.0, $tmType::WashFrom, $tmType::WashTo, 0.5)
Check "  the wash's gate: 50 cards but no channel near the ceiling, left alone; a channel over it, washed; under a card, left alone; the sun set (its disc's share 0), left alone; half the disc, half the wash" ($dimWashed.R -eq 0.5 -and $dimWashed.B -eq 0.2 -and $topWashed.B -gt 0.3 + 1e-3 -and $underCard.B -eq 0.3 -and $setWashed.B -eq 0.3 -and [math]::Abs($halfSet.B - 0.5 * (0.3 + $topWashed.B)) -lt 1e-12) ("dim {0}; at the ceiling {1}; half the disc {2}" -f $dimWashed, $topWashed, $halfSet)
Check "the real sky's opacity: off, full from 6 degrees and none at the horizon" ([math]::Abs($skyType::Opacity(6.0, $false) - 1) -lt 1e-12 -and $skyType::Opacity(0.0, $false) -eq 0) ("{0:F2} at 6, {1:F2} at 3, {2:F2} at 0" -f $skyType::Opacity(6.0, $false), $skyType::Opacity(3.0, $false), $skyType::Opacity(0.0, $false))
Check "  at sunset: full at the horizon, half at -1.5, none from -3 (the game's night as ever)" ([math]::Abs($skyType::Opacity(0.0, $true) - 1) -lt 1e-12 -and [math]::Abs($skyType::Opacity(-1.5, $true) - 0.5) -lt 1e-12 -and $skyType::Opacity(-3.0, $true) -eq 0 -and $skyType::Opacity(-8.0, $true) -eq 0) ("{0:F2} / {1:F2} / {2:F2}" -f $skyType::Opacity(0.0, $true), $skyType::Opacity(-1.5, $true), $skyType::Opacity(-3.0, $true))

# ---- below the horizon (Horizon.cs) -----------------------------------------------------------------

$hzType = $asm.GetType('RealLight.Lighting.Horizon', $true)
$hzParamsType = $asm.GetType('RealLight.Lighting.Horizon+Params', $true)
$hzLookType = $asm.GetType('RealLight.Lighting.Horizon+Look', $true)
$deg = [Math]::PI / 180.0

$dip = [Math]::Asin($hzType::DipSin(700.0)) / $deg
Check "the round Earth: from 700 m the true horizon dips 0.85 deg, 94 km away" ([math]::Abs($dip - 0.849) -lt 0.005 -and [math]::Abs($hzType::SphereDistance(700.0, -[Math]::Sin(($dip + 0.01) * $deg)) / 1000.0 - 90.0) -lt 10.0) ("{0:F3} deg" -f $dip)
$t30 = $hzType::SphereDistance(700.0, -0.5)
Check "  30 deg down it is the flat ground's distance; above the dip, none" ([math]::Abs($t30 / 1400.0 - 1.0) -lt 1e-3 -and [double]::IsInfinity($hzType::SphereDistance(700.0, -[Math]::Sin(0.5 * $deg)))) ("{0:F1} m" -f $t30)

# The edge's fade: as the game's edge fog's ramp, over the last kilometre.
$e0 = $hzType::EdgeWeight($hzType::Outside(7000.0, 0.0), 1000.0); $e1 = $hzType::EdgeWeight($hzType::Outside(8140.0, -300.0), 1000.0)
$e2 = $hzType::EdgeWeight($hzType::Outside(-200.0, 8640.0), 1000.0); $e3 = $hzType::EdgeWeight($hzType::Outside(9000.0, 9000.0), 1000.0)
Check "the map's edge fades over its last km: none 1.6 km in, half 500 m in, all at the edge and past it" ($e0 -eq 0 -and [math]::Abs($e1 - 0.5) -lt 1e-9 -and $e2 -eq 1 -and $e3 -eq 1) ("{0} / {1:F2} / {2} / {3}" -f $e0, $e1, $e2, $e3)

# The colour, with the 50-deg sky ($rs, $sunDir above) as drawn (the model's own).
$funcType = [System.Func``3].MakeGenericType([double[]], [double], $rgbType)
$skyAtFn = { param([double[]]$d, [double]$ct) $rs.ColourAt($d, $sunDir, $ct) } -as $funcType
$hp = [Activator]::CreateInstance($hzParamsType)
$hp.Height = 700.0
# The softer horizon (Horizon.SoftWeight): a band under the line where the map ends, by the angle, so as high in the picture from
# every height (the author, 2026-12-25: "higher values are causing the map edge to really diminish"); the near city, the row at 0%
# and the land untouched; all of it on the line.
$softAt = { param([double]$far, [double]$up, [double]$edge, [double]$row) $hzType::SoftWeight(8640.0 - $edge, 0.0, $up, $far, -$up, 0.0, $row) }
$softRow = @(500.0, 1500.0, 3000.0, 4000.0, 5000.0, 6000.0, 8000.0, 10000.0 | ForEach-Object { & $softAt $_ 300.0 10000.0 1.0 })
$softMono = $true; for ($i = 1; $i -lt $softRow.Count; $i++) { if ($softRow[$i] -lt $softRow[$i - 1]) { $softMono = $false } }
Check "the softer horizon: none near, under 1% at 3 km of 10 from 300 m up, all at the edge" ($softMono -and $softRow[0] -eq 0 -and $softRow[1] -eq 0 -and $softRow[2] -lt 0.01 -and $softRow[7] -gt 0.9999) (($softRow | ForEach-Object { "{0:P0}" -f $_ }) -join " ")
# The angle under the line where half and a tenth of it are left, in lines of a 2160-line picture 30 degrees high.
$bandAt = { param([double]$up, [double]$edge, [double]$row, [double]$share)
    $lo = 3000.0; $hi = $edge
    for ($k = 0; $k -lt 40; $k++) { $mid = 0.5 * ($lo + $hi); if ((& $softAt $mid $up $edge $row) -gt $share) { $hi = $mid } else { $lo = $mid } }
    [Math]::Tan([Math]::Atan($up / $hi) - [Math]::Atan($up / $edge)) * 1080.0 / [Math]::Tan(15.0 * $deg) }
$halves = @(); $tenths = @()
foreach ($up in 1000.0, 2000.0, 4000.0) { foreach ($edge in 9000.0, 14000.0) { $halves += (& $bandAt $up $edge 1.0 0.5); $tenths += (& $bandAt $up $edge 1.0 0.1) } }
$h = $halves | Measure-Object -Minimum -Maximum; $t = $tenths | Measure-Object -Minimum -Maximum
Check "  as high in the picture from 1 to 4 km up: half at 23-36 of 2160 lines under the line, a tenth by 64" ($h.Minimum -gt 23 -and $h.Maximum -lt 36 -and $t.Minimum -gt 40 -and $t.Maximum -lt 64) ("{0:F0}..{1:F0}, {2:F0}..{3:F0}" -f $h.Minimum, $h.Maximum, $t.Minimum, $t.Maximum)
$twice = (& $bandAt 3000.0 9000.0 2.0 0.5) / (& $bandAt 3000.0 9000.0 1.0 0.5)
Check "  the row is its width: twice as high at 200%; over 99% of the sky 2 lines under the line" ([Math]::Abs($twice - 2.0) -lt 0.1 -and (& $softAt 8965.0 1000.0 9000.0 1.0) -gt 0.99) ("x{0:F2}" -f $twice)
# From low over the water nearly all the sea is that close under the line (the author's shot, 2026-12-25: a white band before the city): only the
# last 3 km to the map's edge may take it, at 300% too, over a deep bed too.
$inMost = 0.0; foreach ($up in 5.0, 20.0, 60.0, 107.0, 200.0, 450.0, 1000.0) { foreach ($edge in 5000.0, 9000.0, 14000.0) { foreach ($in in 3000.0, 4000.0, 6000.0) { if ($in -lt $edge) { foreach ($deep in 0.0, 0.1 * $up) {
    $k = ($up + $deep) / $up; $inMost = [Math]::Max($inMost, $hzType::SoftWeight(8640.0 - $edge, 0.0, $up, ($edge - $in) * $k, -$up * $k, 0.0, 3.0)) } } } } }
$low = @(500.0, 1500.0, 2400.0 | ForEach-Object { & $softAt (9000.0 - $_) 60.0 9000.0 1.0 })
Check "  from 5 m to 1 km up none further in than 3 km from the edge, at 300% too; from 60 m up most of it 500 m in, a tenth by 2.5 km" ($inMost -eq 0 -and $low[0] -gt 0.85 -and $low[1] -gt 0.3 -and $low[2] -lt 0.12) ("{0:P1} further in; {1}" -f $inMost, (($low | ForEach-Object { "{0:P0}" -f $_ }) -join " "))
Check "  at 0% none anywhere, to the bit" ((& $softAt 9999.0 300.0 10000.0 0.0) -eq 0 -and (& $softAt 10000.0 300.0 10000.0 0.0) -eq 0) ""
Check "  looking down near the edge (1.5 km up, 400 of 500 m to it) and at the street there: under 2%" ((& $softAt 400.0 1500.0 500.0 1.0) -lt 0.02 -and (& $softAt 200.0 5.0 500.0 1.0) -lt 0.01) ("{0:P2} {1:P2}" -f (& $softAt 400.0 1500.0 500.0 1.0), (& $softAt 200.0 5.0 500.0 1.0))
$street = @(0.5, 0.8, 0.9, 0.95 | ForEach-Object { & $softAt ($_ * 1000.0) 30.0 1000.0 1.0 }); $street5 = @(0.9, 0.95 | ForEach-Object { & $softAt ($_ * 500.0) 30.0 500.0 1.0 })
Check "  a player building at the edge, the camera 1 km inside: under 5% at 900 m, under 20% at 950; 500 m inside: under 2%" ($street[2] -lt 0.05 -and $street[3] -lt 0.2 -and $street5[1] -lt 0.02) ((($street + $street5) | ForEach-Object { "{0:P1}" -f $_ }) -join " ")
# The land keeps its colours: at every distance short of the edge, 15 m over the sea or more.
$landMost = 0.0; foreach ($far in 3000.0, 6000.0, 8000.0, 9900.0) { foreach ($up in 15.0, 40.0, 290.0, 800.0) { $landMost = [Math]::Max($landMost, $hzType::SoftWeight(-1360.0, 0.0, 300.0, $far, $up - 300.0, 0.0, 3.0)) } }
$shore = @(0.0, 2.0, 5.0, 10.0, 15.0 | ForEach-Object { $hzType::SoftWeight(-1360.0, 0.0, 300.0, 9500.0, $_ - 300.0, 0.0, 1.0) })
Check "  none on the land from 15 m over the sea up, at 300% too; a shore 9.5 km away goes over to it" ($landMost -eq 0 -and $shore[0] -gt 0.9 -and $shore[1] -gt 0.9 -and $shore[2] -gt $shore[3] -and $shore[3] -gt 0 -and $shore[4] -eq 0) (($shore | ForEach-Object { "{0:P0}" -f $_ }) -join " ")
# The depth has the seabed under the game's water: the same stretch of sea blended alike over a bed 10 or 40 m under it.
$bedAt = { param([double]$far, [double]$deep) $k = (300.0 + $deep) / 300.0; $hzType::SoftWeight(-1360.0, 0.0, 300.0, $far * $k, -300.0 * $k, 0.0, 1.0) }
$bedOff = 0.0; foreach ($far in 3000.0, 5000.0, 7000.0, 7400.0) { $bedOff = [Math]::Max($bedOff, [Math]::Abs((& $bedAt $far 10.0) - (& $bedAt $far 40.0))) }
Check "  the sea over a bed 10 and 40 m deep: the same up to 7.4 km of 10, all sky where the bed ends" ($bedOff -lt 0.01 -and (& $bedAt (10000.0 * 300.0 / 340.0) 40.0) -gt 0.9999) ("{0:P2} apart" -f $bedOff)
# Volumetric Weather's haze over the sky at the horizon (its HorizonHaze.At for a level ray x its strength x 0.35..1).
$veil = @((& { $hzType::CloudVeil(1.0, 0.0, 1000.0) }), (& { $hzType::CloudVeil(1.0, 1.0, 1000.0) }), (& { $hzType::CloudVeil(1.0, 0.0, 140.0) }), (& { $hzType::CloudVeil(1.0, 1.0, -10.0) }), (& { $hzType::CloudVeil(0.0, 1.0, 1000.0) }))
Check "  the clouds' haze: 35% under an open sky, all under a closed one, half of it 140 m under the base, none from the base up or without them" ([Math]::Abs($veil[0] - 0.35) -lt 1e-9 -and [Math]::Abs($veil[1] - 1.0) -lt 1e-9 -and [Math]::Abs($veil[2] - 0.175) -lt 1e-9 -and $veil[3] -eq 0 -and $veil[4] -eq 0) (($veil | ForEach-Object { "{0:P0}" -f $_ }) -join " ")
# That haze on Natural's nights (Horizon.NightHazeLeft): dark up to 40% cover, its own light from 85%; day, sunset, twilight, Cinematic
# and the view from the clouds' height as they were, to the bit.
$left = { param([double]$cover, [double]$sun, [double]$style, [double]$under) $hzType::NightHazeLeft($cover, $sun, $style, $under) }
$row = @(0.0, 0.15, 0.4, 0.5, 0.625, 0.75, 0.85, 1.0 | ForEach-Object { & $left $_ -40.0 0.0 1000.0 })
$mono = $true; for ($i = 1; $i -lt $row.Count; $i++) { if ($row[$i] -lt $row[$i - 1]) { $mono = $false } }
Check "  that haze on Natural's nights: no light up to 40% cover, half at 62%, all of it from 85%" ($mono -and $row[1] -eq 0 -and $row[2] -eq 0 -and [Math]::Abs($row[4] - 0.5) -lt 1e-9 -and $row[6] -eq 1 -and $row[7] -eq 1) (($row | ForEach-Object { "{0:P0}" -f $_ }) -join " ")
$kept = $true; foreach ($c in 0.0, 0.15, 0.4, 0.7, 1.0) { foreach ($s in 60.0, 10.0, 0.0, -4.0, -9.0) { if ((& $left $c $s 0.0 1000.0) -ne 1) { $kept = $false } }; foreach ($s in 40.0, -10.0, -50.0) { if ((& $left $c $s 1.0 1000.0) -ne 1) { $kept = $false } }; if ((& $left $c -50.0 0.0 0.0) -ne 1 -or (& $left $c -50.0 0.0 -900.0) -ne 1) { $kept = $false } }
Check "  as it is by day and down to a sun 9 deg under the horizon, in Cinematic at any hour, from the clouds' base up" $kept ("half way in at -10.5 deg: {0:P0}" -f (& $left 0.15 -10.5 0.0 1000.0))
# The game's night colours on Natural's nights (Horizon.NightColour): the game's own theme shows the author's dark horizon, a darker
# theme keeps its own; twilight and Cinematic as they were, to the bit.
$styleType = $hzType.Assembly.GetType("RealLight.Lighting.SkyStyle")
$gameH = Rgb 0.43 0.47 0.5; $gameZ = Rgb 0.00196 0.00278 0.00388; $darkH = $hzType::DarkNightHorizon; $darkZ = $hzType::DarkNightZenith
$glow = { param($h, $z, [double]$y) Lum ($styleType::GameGlow($h, $z, 1.0, 2.0, $true, $y)) }
$nh = $hzType::NightColour($gameH, $darkH, -40.0, 0.0); $nz = $hzType::NightColour($gameZ, $darkZ, -40.0, 0.0)
$was = & $glow $gameH $gameZ 0.0; $now = & $glow $nh $nz 0.0; $want = & $glow $darkH $darkZ 0.0
Check "  the theme's night glow on Natural's nights: the dark horizon, under a 25th of the game's own theme's" ([Math]::Abs($now / $want - 1.0) -lt 1e-9 -and $now -lt $was / 25.0 -and [Math]::Abs((& $glow $nh $nz 0.5) / (& $glow $darkH $darkZ 0.5) - 1.0) -lt 1e-9) ("{0:F4} -> {1:F4}" -f $was, $now)
$same = { param($a, $b) $a.R -eq $b.R -and $a.G -eq $b.G -and $a.B -eq $b.B }
$blackZ = Rgb 0.0001 0.0002 0.0003; $kept = (& $same ($hzType::NightColour($blackZ, $darkZ, -40.0, 0.0)) $blackZ) -and (& $same ($hzType::NightColour($darkZ, $darkZ, -10.5, 0.0)) $darkZ)
foreach ($s in 60.0, 0.0, -6.0) { if (-not (& $same ($hzType::NightColour($gameZ, $darkZ, $s, 0.0)) $gameZ)) { $kept = $false } }
foreach ($s in 40.0, -10.5, -50.0) { if (-not (& $same ($hzType::NightColour($gameZ, $darkZ, $s, 1.0)) $gameZ)) { $kept = $false } }
Check "  a darker theme keeps its own, and so do twilight down to -6 deg and Cinematic at any hour" $kept
# From dusk to night the horizon's glow (x 1 - the real sky's weight, UpdateBelow) is never brighter than the dark theme's own.
$rsType = $hzType.Assembly.GetType("RealLight.Lighting.RealSky"); $worst = 0.0; $at = 0.0
for ($s = -4.0; $s -ge -14.0; $s -= 0.25) {
    $k = 1.0 - $rsType::Weight($s, $true, $true)
    $a = $hzType::NightColour($gameH, $darkH, $s, 0.0); $z = $hzType::NightColour($gameZ, $darkZ, $s, 0.0)
    $over = (& $glow (Rgb ($a.R * $k) ($a.G * $k) ($a.B * $k)) $z 0.0) - (& $glow (Rgb ($darkH.R * $k) ($darkH.G * $k) ($darkH.B * $k)) $darkZ 0.0)
    if ($over -gt $worst) { $worst = $over; $at = $s }
}
Check "  and through dusk no more of it shows than under the dark theme, at any sun height" ($worst -lt 1e-9) ("at most {0:E1} more, at {1:F2} deg" -f $worst, $at)
$hp.Ground = $hzType::Ground(0.15, (Rgb 3.0 2.9 2.7), 0.77, (Rgb 0.45 0.5 0.6))
$hp.AerosolSigma = $airType::AerosolSigma(60.0, 1.0)
function Down([double]$below, [double]$az = 90.0) { $e = -$below * $deg; $a = $az * $deg; return [double[]]@(([math]::Cos($e) * [math]::Cos($a)), ([math]::Sin($e)), ([math]::Cos($e) * [math]::Sin($a))) }
function Below([double]$below, [double]$az = 90.0) { return $hzType::Colour($hp, (Down $below $az), $skyAtFn) }
$ground = $hp.Ground
Check "the ground under the haze: 15% grey lit by the sun on the level and the light from above" ([math]::Abs($ground.G - 0.15 * (2.9 * 0.77 + 0.5)) -lt 1e-12) (Show $ground)

$hp.Look = [Enum]::ToObject($hzLookType, 0)
$horizon = SkyAt 0.0
$atDip = Below ($dip - 0.01); $justPast = Below ($dip + 0.02); $two = Below 2.0; $ten = Below 10.0; $down = Below 90.0
$above = $rs.Colour((Down -5.0), $sunDir)
$skyDip = $rs.ColourAt((Down ($dip - 0.01)), $sunDir, 0.0)
Check "haze: up to the true horizon the horizon's colour exactly (continuous with the sky, which holds its height at 0 there)" ((Lum $atDip) -eq (Lum $skyDip) -and $atDip.B -eq $skyDip.B) ("{0} / the sky: {1}" -f (Show $atDip), (Show $skyDip))
$g1 = $hzType::GroundTransmittance($hp, -[Math]::Sin(($dip + 0.001) * $deg)); $g2 = $hzType::GroundTransmittance($hp, -[Math]::Sin(($dip + 0.02) * $deg))
Check "  past it the ground eases in from nothing (no line at the true horizon)" ($g1 -lt 1e-3 -and $g2 -lt 0.01 -and $g2 -gt $g1) ("{0:P3} at +0.001 deg, {1:P2} at +0.02" -f $g1, $g2)
$tr2 = $hzType::GroundTransmittance($hp, -[Math]::Sin(2 * $deg)); $tr10 = $hzType::GroundTransmittance($hp, -[Math]::Sin(10 * $deg)); $tr90 = $hzType::GroundTransmittance($hp, -1.0)
Check "  further down more of the ground shows (60 km visibility, 700 m up)" ($tr2 -lt $tr10 -and $tr10 -lt $tr90 -and $tr90 -gt 0.8) ("{0:P0} at 2 deg, {1:P0} at 10, {2:P0} straight down" -f $tr2, $tr10, $tr90)
Check "  and the colour goes from the horizon's toward the ground's" ([math]::Abs((Lum $down) - ($tr90 * (Lum $ground) + (1 - $tr90) * (Lum (Below 90.0)))) -lt 1 -and [math]::Abs((Lum $ten) - ($tr10 * (Lum $ground) + (1 - $tr10) * (Lum ($rs.ColourAt((Down 10.0), $sunDir, 0.0))))) -lt 1e-12) ("2 deg {0}, 10 deg {1}, straight down {2}" -f (Show $two), (Show $ten), (Show $down))
Check "  above the horizon: the sky" ((Lum ($hzType::Colour($hp, (Down -5.0), $skyAtFn))) -eq (Lum $above)) (Show $above)

$hp.Look = [Enum]::ToObject($hzLookType, 1)
$s0 = Below 0.001; $s5 = Below 5.0; $s30 = Below 30.0; $up5 = SkyAt 5.0; $up30 = SkyAt 30.0
Check "the sky carries on: at the horizon the horizon's colour" ([math]::Abs((Lum $s0) / (Lum $horizon) - 1) -lt 1e-3) (Show $s0)
Check "  5 and 30 deg down as the sky 5 and 30 deg up (the sun's glow seen from where it is)" ([math]::Abs((Lum $s5) / (Lum $up5) - 1) -lt 0.2 -and [math]::Abs((Lum $s30) / (Lum $up30) - 1) -lt 0.3 -and (Lum $s30) -lt (Lum $s5)) ("down {0} / {1}, up {2} / {3}" -f (Show $s5), (Show $s30), (Show $up5), (Show $up30))
$d30 = Down 30.0; $mirror = [double[]]@($d30[0], -$d30[1], $d30[2])
$cAt = $rs.ColourAt($d30, $sunDir, 0.5)
Check "  the height mirrored, the sun's angle the ray's own (no sun below the horizon)" ([math]::Abs((Lum $s30) / (Lum $cAt) - 1) -lt 1e-9 -and [math]::Abs((Lum $s30) - (Lum ($rs.Colour($mirror, $sunDir)))) -gt 1e-6) ("30 down {0:F4}, mirrored ray {1:F4}" -f (Lum $s30), (Lum ($rs.Colour($mirror, $sunDir))))
$check = $rs.ColourAt((Down -20.0), $sunDir, [Math]::Sin(20 * $deg)); $plain = SkyAt 20.0
Check "  RealSky.ColourAt at the ray's own height is RealSky.Colour" ([math]::Abs($check.R - $plain.R) + [math]::Abs($check.B - $plain.B) -lt 1e-12) (Show $check)

# The sky's light (the water's cube): under cloud, the CIE
# standard overcast sky -- a third as bright at the horizon as overhead.
$ovH = $hzType::UnderCloud((Rgb 1 1 1), 0.0, 1.0, (Rgb 0.7 0.7 0.7)); $ovZ = $hzType::UnderCloud((Rgb 1 1 1), 1.0, 1.0, (Rgb 0.7 0.7 0.7))
Check "  overcast: the horizon a third of the zenith, the sky's light on the level kept (Lz = 9/7 E/pi)" ([math]::Abs($ovH.G / $ovZ.G - 1.0 / 3.0) -lt 1e-12 -and [math]::Abs($ovZ.G - 0.9) -lt 1e-12) ("horizon {0:F3}, zenith {1:F3} for E/pi 0.7" -f $ovH.G, $ovZ.G)

# Volumetric Weather's clouds under the real sky (CloudLight): the sun the game draws, (colour x
# intensity).linear, over the one the clouds take, colour.linear x intensity. The author's game,
# 2026-10-10 (VW log: sun=4.358x(0.988,0.870,0.727); Light and Shade measured lum 19.61): x5.89.
$clType = $asm.GetType('RealLight.Lighting.CloudLight', $true)
$sunCol = Rgb 0.988 0.870 0.727
$sunI = 4.358
$sunDrawn = $spaceType::GammaToLinear((Rgb ($sunCol.R * $sunI) ($sunCol.G * $sunI) ($sunCol.B * $sunI)))
$clRatio = $clType::Ratio($sunCol, $sunI, $sunDrawn, $false)
Write-Host ""
Check "clouds under the real sky: the drawn sun over the clouds' own, the author's game x5.89" ([math]::Abs($sunDrawn.Luminance - 19.61) -lt 0.05 -and [math]::Abs($clRatio - 5.893) -lt 0.005) ("drawn lum {0:F2}, x{1:F3}" -f $sunDrawn.Luminance, $clRatio)
$clLinear = $clType::Ratio($sunCol, $sunI, $sunDrawn, $true)
$clOff = $clType::Ratio($sunCol, 0.0, $sunDrawn, $false)
$clUnder1 = $clType::Ratio((Rgb 0.5 0.5 0.5), 0.8, $spaceType::GammaToLinear((Rgb 0.4 0.4 0.4)), $false)
Check "  1 with linear-intensity lights, a sun off, or a dim sun (never darker than the game's)" ($clLinear -eq 1.0 -and $clOff -eq 1.0 -and $clUnder1 -eq 1.0) ("{0} / {1} / {2}" -f $clLinear, $clOff, $clUnder1)
$clHuge = $clType::Ratio((Rgb 1 1 1), 100.0, $spaceType::GammaToLinear((Rgb 100 100 100)), $false)
Check "  held at x16" ($clHuge -eq 16.0) ("x{0}" -f $clHuge)
$clE0 = $clType::Eased($clRatio, 0.0); $clE1 = $clType::Eased($clRatio, 1.0); $clEh = $clType::Eased($clRatio, 0.5)
Check "  eased in with the sky's opacity: 1 at none, all of it at full" ($clE0 -eq 1.0 -and [math]::Abs($clE1 - $clRatio) -lt 1e-12 -and [math]::Abs($clEh - (1.0 + ($clRatio - 1.0) / 2.0)) -lt 1e-12) ("x{0:F3} / x{1:F3} / x{2:F3}" -f $clE0, $clEh, $clE1)

# The moon's light on the clouds (CloudLight.MoonShare / WithMoon, 2026-11-15): the author's game, VW's
# log at night moon=3.065x(0.141,0.188,0.227); at 18:52 (sun -10.1) the clouds were lit x3.91, by 19:05
# (sun -12.5) x1.00 -- "the light goes away".
$moonCol = Rgb 0.141 0.188 0.227
$moonI = 3.065
$moonDrawn = $spaceType::GammaToLinear((Rgb ($moonCol.R * $moonI) ($moonCol.G * $moonI) ($moonCol.B * $moonI)))
$moonRatio = $clType::Ratio($moonCol, $moonI, $moonDrawn, $false)
Check "the moon on the clouds: its own light over the clouds' take of it, x3-3.6 (the liked 18:52 look x3.91)" ($moonRatio -gt 3.0 -and $moonRatio -lt 3.6) ("x{0:F3}" -f $moonRatio)
$msUp = $clType::MoonShare(30.0, 0.4); $msLow = $clType::MoonShare(1.0, 0.4); $msSet = $clType::MoonShare(-1.0, 0.4); $msOver = $clType::MoonShare(30.0, 1.0); $msMost = $clType::MoonShare(30.0, 0.75)
Check "  all of it while the moon is up under broken cloud, none set or under a full overcast, partly near the horizon" `
    ($msUp -eq 1.0 -and $msMost -eq 1.0 -and $msSet -eq 0.0 -and $msOver -eq 0.0 -and $msLow -gt 0.0 -and $msLow -lt 1.0) `
    ("up {0:F2}, 1 deg {1:F2}, set {2:F2}, cover 75% {3:F2}, 100% {4:F2}" -f $msUp, $msLow, $msSet, $msMost, $msOver)
$sunHeld = 5.893
$dusk = @(-6.0, -8.0, -9.0, -10.0, -11.0, -12.0, -14.0, -24.0) | ForEach-Object { $clType::WithMoon($clType::Eased($sunHeld, $skyType::Weight($_, $true, $true)), $moonRatio, $clType::MoonShare(-$_, 0.4)) }
$noDip = $true; for ($i = 1; $i -lt $dusk.Count; $i++) { if ($dusk[$i] -gt $dusk[$i - 1] + 1e-9) { $noDip = $false } }
Check "  through the dusk: never under the moon's own, falling to it and held there all night (no x1)" `
    ($noDip -and ($dusk | Where-Object { $_ -lt $moonRatio - 1e-9 }).Count -eq 0 -and [math]::Abs($dusk[$dusk.Count - 1] - $moonRatio) -lt 1e-9) `
    (($dusk | ForEach-Object { "x{0:F2}" -f $_ }) -join ' / ')
$noMoon = $clType::WithMoon(1.0, $moonRatio, 0.0)
Check "  no moon share and no sky: x1 as before" ($noMoon -eq 1.0) ("x{0}" -f $noMoon)

# The sun behind Volumetric Weather's far clouds (CloudFade, 2026-11-15): the author's game, VW's log at
# sunset: curved clouds 40% (far sky 100%), base 1600 m, haze 60% over 30 km, march to 2000 km past the
# curved horizon, the map's edge 8140 m, nothing painted under Light and Shade's sky.
$cfType = $asm.GetType('RealLight.Lighting.CloudFade', $true)
$layerType = $asm.GetType('RealLight.Lighting.CloudFade+Layer', $true)
function Layer([double]$curve, [double]$reach, [double]$share, [double]$paint) {
    $l = [Activator]::CreateInstance($layerType)
    $l.Curve = $curve; $l.Bottom = 1600.0; $l.Top = 4600.0; $l.Reach = $reach
    $l.CurveShare = $share; $l.InverseHaze = 1.0 / 30000.0; $l.MapEdge = 8140.0
    $l.NightOpacity = 0.0; $l.Extent = 8640.0; $l.EdgeStart = 0.7; $l.Paint = $paint
    return $l
}
function SunAt([double]$deg) { $r = $deg * [math]::PI / 180.0; return @([math]::Cos($r), [math]::Sin($r)) }
$curved = Layer (0.4 / (2.0 * 6371000.0)) 2000000.0 1.0 0.0
$s04 = SunAt 0.4; $s5 = SunAt 5.0; $s60 = SunAt 60.0
$fSet = $cfType::FadedShare($curved, 0.0, 300.0, 0.0, $s04[0], $s04[1], 0.0)
$f5 = $cfType::FadedShare($curved, 0.0, 300.0, 0.0, $s5[0], $s5[1], 0.0)
$f60 = $cfType::FadedShare($curved, 0.0, 300.0, 0.0, $s60[0], $s60[1], 0.0)
Check "the sun behind VW's far clouds: curved, at sunset 55-60% of a cloud on its line faded see-through, little at 60 deg" `
    ($fSet -gt 0.55 -and $fSet -le 0.6 -and $f5 -lt $fSet -and $f60 -lt 0.05) ("0.4 deg {0:F3}, 5 deg {1:F3}, 60 deg {2:F3}" -f $fSet, $f5, $f60)
$solid = $cfType::SunCover(1.0 - $fSet, $fSet)
Check "  a solid cloud there (its cover in the frame 1 - that) hides the sun whole again; half a cloud is half" `
    ($solid -eq 1.0 -and [math]::Abs($cfType::SunCover(0.5 * (1.0 - $fSet), $fSet) - 0.5) -lt 1e-9) ("{0:F3}" -f $solid)
$asRead = $true; foreach ($c in @(0.0, 0.03, 0.37, 0.5, 0.999, 1.0)) { if ($cfType::SunCover($c, 0.0) -ne $c) { $asRead = $false } }
Check "  nothing faded (no VW, its clouds hidden, the sun clear of them): the cover as read, to the bit" $asRead "0 .. 1"
$capped = $cfType::SunCover(0.1, 0.99)
Check "  a cloud nearly gone at the march's end: its cover x4 at most" ([math]::Abs($capped - 0.4) -lt 1e-9) ("{0:F3}" -f $capped)
$fPaint = $cfType::FadedShare((Layer (0.4 / (2.0 * 6371000.0)) 2000000.0 1.0 1.0), 0.0, 300.0, 0.0, $s04[0], $s04[1], 0.0)
$fAbove = $cfType::FadedShare($curved, 0.0, 6000.0, 0.0, $s60[0], $s60[1], 0.0)
Check "  none where VW paints the faded share (the game's sky) or the sun's line never meets the layer" ($fPaint -eq 0.0 -and $fAbove -eq 0.0) ("{0} / {1}" -f $fPaint, $fAbove)
$flat = Layer 0.0 60000.0 0.0 0.0
$s2 = SunAt 2.0
$fFlat = $cfType::FadedShare($flat, 0.0, 300.0, 0.0, $s2[0], $s2[1], 0.0)
$pFlat = $cfType::Presence($flat, 1300.0 / $s2[1])
$want = [math]::Pow(1.0 - (1300.0 / $s2[1]) / 60000.0, 2.0)
$halfSky = Layer (0.4 / (2.0 * 6371000.0)) 2000000.0 0.5 0.0
$fHalf = $cfType::FadedShare($halfSky, 0.0, 300.0, 0.0, $s04[0], $s04[1], 0.0)
Check "  flat clouds (no curve) left as they were (their fade, entered at the base 37 km out, is mirrored); half the far sky, less" `
    ($fFlat -eq 0.0 -and [math]::Abs($pFlat - $want) -lt 1e-6 -and $fHalf -gt 0.0 -and $fHalf -lt $fSet) ("{0} (presence {1:F3}); half {2:F3}" -f $fFlat, $pFlat, $fHalf)

# The clouds' shade (CloudLight.ShadeColour): the game's twilight ambient (the 'REAL Light' key 55,
# 65, 63, warmed by the game: VW's log 2026-10-26 shade (0.162, 0.164, 0.117)) in the real sky's hue.
$twGame = Rgb 0.45 0.452 0.375
$twUp = Rgb 0.30 0.33 0.45
$twShade = $clType::ShadeColour($twGame, $twUp, -1.0)
$twLumIn = ($spaceType::GammaToLinear($twGame)).Luminance; $twLumOut = ($spaceType::GammaToLinear($twShade)).Luminance
$twNoon = $clType::ShadeColour($twGame, $twUp, 45.0); $twNight = $clType::ShadeColour($twGame, $twUp, -25.0)
Check "the clouds' shade at twilight: the real sky's hue (bluer than green, green not over red-and-blue), the game's brightness" `
    ($twShade.B -gt $twShade.G -and $twShade.G -lt [math]::Max($twShade.R, $twShade.B) -and [math]::Abs($twLumOut / $twLumIn - 1.0) -lt 1e-9) `
    ("game {0} -> {1}, luminance x{2:F6}" -f (Show $twGame), (Show $twShade), ($twLumOut / $twLumIn))
Check "  by day and at night the game's as it was" ($twNoon.R -eq $twGame.R -and $twNoon.G -eq $twGame.G -and $twNight.B -eq $twGame.B -and $clType::SkyHueShare(45.0) -eq 0.0 -and $clType::SkyHueShare(-25.0) -eq 0.0) ""
Check "  all of the sky's hue from 4 degrees up to 12 down, none from 12 up or 18 down" ($clType::SkyHueShare(4.0) -eq 1.0 -and $clType::SkyHueShare(-12.0) -eq 1.0 -and $clType::SkyHueShare(12.0) -eq 0.0 -and $clType::SkyHueShare(-18.0) -eq 0.0 -and $clType::SkyHueShare(8.0) -gt 0.0 -and $clType::SkyHueShare(8.0) -lt 1.0) ""

# The clouds over the sky on Light and Shade's picture by day, on the sky's curve through the twilight
# (CloudLight.PictureShare; the author 2026-10-26: by day "too dark", at 1 and -3.6 deg yellow and black).
$ps = @(40.0, 12.0, 8.0, 4.0, 1.1, -3.6) | ForEach-Object { $clType::PictureShare($_) }
Check "the clouds over the sky on the picture from 12 degrees up, on the sky's curve from 4 down (18:02 at 1.1, 18:18 at -3.6)" `
    ($ps[0] -eq 1.0 -and $ps[1] -eq 1.0 -and $ps[2] -gt 0.0 -and $ps[2] -lt 1.0 -and $ps[3] -eq 0.0 -and $ps[4] -eq 0.0 -and $ps[5] -eq 0.0) `
    ("40 / 12 / 8 / 4 / 1.1 / -3.6 deg: {0:F2} / {1:F2} / {2:F2} / {3:F2} / {4:F2} / {5:F2}" -f $ps[0], $ps[1], $ps[2], $ps[3], $ps[4], $ps[5])

# The sun's shadows by its height (SunShadows): Render It!'s strength from 45 degrees up, the low
# sun's share from 10 down, smoothly between. The DLSS 5 captures: 0.65 right at noon (sun 50),
# about 0.45-0.5 wanted at 07:00 (sun 19).
$ssType = $asm.GetType('RealLight.Lighting.SunShadows', $true)
Write-Host ""
$ssNoon = $ssType::Strength([single]0.65, 50.0, 0.7); $ss45 = $ssType::Strength([single]0.65, 45.0, 0.7)
$ss19 = $ssType::Strength([single]0.65, 19.4, 0.7); $ss30 = $ssType::Strength([single]0.65, 30.0, 0.7)
$ss10 = $ssType::Strength([single]0.65, 10.0, 0.7); $ssDawn = $ssType::Strength([single]0.65, 2.0, 0.7); $ssNight = $ssType::Strength([single]0.65, -20.0, 0.7)
Write-Host ("        Render It!'s 0.65, low sun keeps 70%: sun 50 {0:F3} | 45 {1:F3} | 30 {2:F3} | 19.4 {3:F3} | 10 {4:F3} | 2 {5:F3} | night {6:F3}" -f $ssNoon, $ss45, $ss30, $ss19, $ss10, $ssDawn, $ssNight)
Check "the sun's shadows: as set from 45 degrees up, 70% of it from 10 down" ([math]::Abs($ssNoon - 0.65) -lt 1e-6 -and [math]::Abs($ss45 - 0.65) -lt 1e-6 -and [math]::Abs($ss10 - 0.455) -lt 1e-6 -and $ssDawn -eq $ss10 -and $ssNight -eq $ss10) ("{0:F3} / {1:F3}" -f $ssNoon, $ss10)
Check "  at 07:00 (sun 19.4) where the capture put it, 0.45-0.5" ($ss19 -ge 0.45 -and $ss19 -le 0.50) ("{0:F3}" -f $ss19)
$ssRise = $true; $ssPrev = -1.0; for ($e = -5.0; $e -le 60.0; $e += 0.5) { $v = $ssType::Share($e, 0.7); if ($v -lt $ssPrev - 1e-12) { $ssRise = $false }; $ssPrev = $v }
$ssStep = [math]::Abs($ssType::Share(10.001, 0.7) - $ssType::Share(9.999, 0.7)) + [math]::Abs($ssType::Share(45.001, 0.7) - $ssType::Share(44.999, 0.7))
Check "  never falls as the sun rises, no step at 10 or 45 degrees" ($ssRise -and $ssStep -lt 1e-6) ("steps {0:E1}" -f $ssStep)
$ssAll = $ssType::Strength([single]0.65, 5.0, 1.0); $ssOver = $ssType::Strength([single]1.0, 50.0, 1.0); $ssZero = $ssType::Strength([single]0.0, 5.0, 0.3)
Check "  100% keeps the set strength all day; within 0..1" ([math]::Abs($ssAll - 0.65) -lt 1e-6 -and $ssOver -eq 1.0 -and $ssZero -eq 0.0) ("{0:F3} / {1:F3} / {2:F3}" -f $ssAll, $ssOver, $ssZero)

# The game's sun on the real sun's curve (SunCurve, "Sun by its height"): the share drawn = the real
# clear sun's share of its noon over the game's share of its own, within [floor, 1]; the colour the
# real sun's, held at its 10-degree colour below. The game: DayNightProperties' own gradient, Render
# It!'s 6.5 x exposure 0.681, the author's city (latitude 39) and air (100 km).
$shadowsType = $asm.GetType('RealLight.Lighting.SunShadows', $true)
Check "sun spread by cloud: none up to 40% cover, the row at full cover, half way between" ($shadowsType::WideShare(0.4, 1.0, 45.0) -eq 0.0 -and $shadowsType::WideShare(1.0, 0.8, 45.0) -eq 0.8 -and [math]::Abs($shadowsType::WideShare(0.7, 1.0, 45.0) - 0.5) -lt 1e-9) ""
Check "sun spread by cloud: none with the sun down (the light buffer holds the moon and lamps), whole from 2 degrees, no row no spread" ($shadowsType::WideShare(1.0, 1.0, -3.0) -eq 0.0 -and $shadowsType::WideShare(1.0, 1.0, 0.0) -eq 0.0 -and $shadowsType::WideShare(1.0, 1.0, 2.0) -eq 1.0 -and $shadowsType::WideShare(1.0, 0.0, 45.0) -eq 0.0) ""
$curveType = $asm.GetType('RealLight.Lighting.SunCurve', $true)
$glType = $asm.GetType('RealLight.Lighting.GameLight', $true)
$gradType = $asm.GetType('RealLight.Lighting.GameGradient', $true)
$gameSunType = $asm.GetType('RealLight.Capture.GameSun', $true)
$gIn = [Activator]::CreateInstance($asm.GetType('RealLight.Lighting.GameLightInputs', $true))
$gIn.Latitude = 39.0; $gIn.SunIntensity = 6.5; $gIn.Exposure = 0.681
$gNoon = $glType::Compute($gIn, 12.0)
$cNoon = $curveType::GameNoon($gradType::DefaultLight().Evaluate(0.5), 0.681, 6.5, 39.0, $false)
$gNoonLin = $gNoon.SunLinear($false)
Write-Host ""
Check "the sun's curve: the game's noon as GameLight makes it at m_TimeOfDay 12 (sun 51 deg)" ([math]::Abs($cNoon.R - $gNoonLin.R) + [math]::Abs($cNoon.G - $gNoonLin.G) + [math]::Abs($cNoon.B - $gNoonLin.B) -lt 1e-9 -and [math]::Abs($curveType::NoonDirY(39.0) - $gNoon.SunY) -lt 1e-9) ("lum {0:F3} / {1:F3}, sun {2:F2} deg" -f (Lum $cNoon), (Lum $gNoonLin), $gNoon.SunElevation)
$scRows = @(); $scWorst = 0.0; $scFloorOk = $true; $scRise = $true; $scPrev = 0.0; $scKeep = 0.0; $scHold = 0.0; $scHigh = 0.0
$c10 = (Sample $tAuthor 10.0).Sun.Chroma
foreach ($h in @(-1.5, 0.0, 1.0, 2.7, 4.5, 6.0, 8.0, 10.0, 13.0, 17.0, 25.0, 35.0, 45.0)) {
    $hour = $gameSunType::HourAt($h, $true, 5.0, 20.0, 39.0)
    $gl = $glType::Compute($gIn, $gameSunType::TimeOfDay($hour, 5.0, 20.0))
    $gs = $gl.SunLinear($false)
    if ((Lum $gs) -le 1e-6) { continue }
    $k = $curveType::Factor($tAuthor, $gl.SunY, (Lum $gs), $gNoon.SunY, (Lum $gNoonLin), 0.5)
    $drawn = $curveType::Sun($tAuthor, $gl.SunY, $gs, $k, $true)
    $real = (Sample $tAuthor $gl.SunElevation).Sun.Luminance / (Sample $tAuthor $gNoon.SunElevation).Sun.Luminance
    $want = [math]::Min(1.0, [math]::Max(0.5, $real / ((Lum $gs) / (Lum $gNoonLin))))
    $scWorst = [math]::Max($scWorst, [math]::Abs($k - $want))
    if ($k -lt 0.5 - 1e-12 -or $k -gt 1.0 + 1e-12) { $scFloorOk = $false }
    if ($k -lt $scPrev - 1e-12) { $scRise = $false }; $scPrev = $k
    $scKeep = [math]::Max($scKeep, [math]::Abs((Lum $drawn) / ((Lum $gs) * $k) - 1.0))
    $dc = $drawn.Chroma
    if ($gl.SunElevation -le 10.0) { $scHold = [math]::Max($scHold, [math]::Abs($dc.R - $c10.R) + [math]::Abs($dc.G - $c10.G) + [math]::Abs($dc.B - $c10.B)) }
    else { $tc = (Sample $tAuthor $gl.SunElevation).Sun.Chroma; $scHigh = [math]::Max($scHigh, [math]::Abs($dc.R - $tc.R) + [math]::Abs($dc.G - $tc.G) + [math]::Abs($dc.B - $tc.B)) }
    $scRows += "{0:F1}: game {1:P0} of noon, real {2:P0} -> x{3:F2}, R/G {4:F2} B/G {5:F2}" -f $gl.SunElevation, ((Lum $gs) / (Lum $gNoonLin)), $real, $k, ($drawn.R / $drawn.G), ($drawn.B / $drawn.G)
}
Write-Host ("        rising: " + ($scRows -join " | "))
Check "  the share is the real sun's curve over the game's, within [50%, 1], never falling as the sun rises" ($scWorst -lt 1e-12 -and $scFloorOk -and $scRise) ("worst {0:E1}" -f $scWorst)
$kNoon = $curveType::Factor($tAuthor, $gNoon.SunY, (Lum $gNoonLin), $gNoon.SunY, (Lum $gNoonLin), 0.5)
Check "  the noon sun is the game's (x1)" ([math]::Abs($kNoon - 1.0) -lt 1e-12) ("x{0}" -f $kNoon)
$c10Rg = $c10.R / $c10.G; $c10Bg = $c10.B / $c10.G
Check "  its luminance kept; its colour the real sun's, held at 10 deg below (R/G 1.52, B/G 0.41 at 100 km)" ($scKeep -lt 1e-9 -and $scHold -lt 1e-9 -and $scHigh -lt 1e-9 -and [math]::Abs($c10Rg - 1.52) -lt 0.01 -and [math]::Abs($c10Bg - 0.41) -lt 0.01) ("luminance off by {0:E1}; held {1:E1}, above {2:E1}; R/G {3:F3} B/G {4:F3}" -f $scKeep, $scHold, $scHigh, $c10Rg, $c10Bg)
$y3 = [math]::Sin(3.0 * [math]::PI / 180); $g3 = Rgb 13.0 8.0 2.0
$kAll = $curveType::Factor($tAuthor, $y3, (Lum $g3), $gNoon.SunY, (Lum $gNoonLin), 1.0)
$plain = $curveType::Sun($tAuthor, $y3, $g3, 0.5, $false)
Check "  floor 100%: the game's strength, the real colour alone; without the colour: the game's x the share" ($kAll -eq 1.0 -and [math]::Abs($plain.R - 6.5) + [math]::Abs($plain.G - 4.0) + [math]::Abs($plain.B - 1.0) -lt 1e-12) ("x{0}, {1}" -f $kAll, (Show $plain))
$kNone = $curveType::Factor($tAuthor, $y3, 0.0, $gNoon.SunY, (Lum $gNoonLin), 0.5); $kNoNoon = $curveType::Factor($tAuthor, $y3, 5.0, $gNoon.SunY, 0.0, 0.5)
$dark = $curveType::Sun($tAuthor, $y3, (Rgb 0 0 0), 1.0, $true)
Check "  nothing to compare (no game sun, no noon): left as it is" ($kNone -eq 1.0 -and $kNoNoon -eq 1.0 -and (Lum $dark) -eq 0.0) ("x{0} / x{1}" -f $kNone, $kNoNoon)
# ---- the shade by direction (AmbientProbe, "Shade by direction") ---------------------------------
# Unity 5.6's probe is the shader's polynomial as it stands (editor, 10-24): no direction gives the
# three surfaces exactly; with it, a wall facing phi from the sun gets Side + D cos(phi) + F cos(2 phi),
# up and down unchanged; the walls across a street by their profile angle.
$probeType = $asm.GetType('RealLight.Lighting.AmbientProbe', $true)
$probeParams = [Activator]::CreateInstance($paramsType)
Write-Host ""
Write-Host "      sun | side  | toward  across  away (probe, the sun at azimuth 30 deg) | hold"
$pWorst = 0.0; $dWorst = 0.0; $azWorst = 0.0; $holdMin = 1.0
$sx = [math]::Sin(30 * [math]::PI / 180); $sz = [math]::Cos(30 * [math]::PI / 180)
foreach ($h in @(-4, 1, 5, 10, 20, 30, 45, 60, 80)) {
    $f = Frame $h $probeParams
    $c0 = $probeType::Coefficients($f, $sx, $sz, 0.0)
    foreach ($pair in @(@(0, 1, 0, $f.Up), @(0, -1, 0, $f.Down), @($sz, 0, -$sx, $f.Side), @(-$sx, 0, -$sz, $f.Side))) {
        $v = $probeType::Evaluate($c0, $pair[0], $pair[1], $pair[2])
        foreach ($ch in 'R', 'G', 'B') { $pWorst = [math]::Max($pWorst, [math]::Abs($v.$ch - $pair[3].$ch) / [math]::Max(1e-6, $pair[3].$ch)) }
    }
    $c = $probeType::Coefficients($f, $sx, $sz, 1.0)
    $k = $probeType::Hold($f); $holdMin = [math]::Min($holdMin, $k)
    foreach ($phi in 0, 45, 90, 135, 180, 250) {
        $a = ($phi + 30) * [math]::PI / 180
        $v = $probeType::Evaluate($c, [math]::Sin($a), 0.0, [math]::Cos($a)).Luminance
        $want = (Lum $f.Side) + $k * ((Lum $f.ShadeToward) * [math]::Cos($phi * [math]::PI / 180) + (Lum $f.ShadeAlong) * [math]::Cos(2 * $phi * [math]::PI / 180))
        $azWorst = [math]::Max($azWorst, [math]::Abs($v - $want) / [math]::Max(1e-6, $want))
    }
    foreach ($n in @(@(0, 1, 0), @(0, -1, 0))) {
        $v = $probeType::Evaluate($c, $n[0], $n[1], $n[2]).Luminance; $w = $probeType::Evaluate($c0, $n[0], $n[1], $n[2]).Luminance
        $dWorst = [math]::Max($dWorst, [math]::Abs($v - $w) / [math]::Max(1e-6, $w))
    }
    Write-Host ("      {0,3} | {1:F3} | {2:F3}   {3:F3}   {4:F3}                             | {5:F2}" -f $h, (Lum $f.Side),
        $probeType::Evaluate($c, $sx, 0.0, $sz).Luminance, $probeType::Evaluate($c, $sz, 0.0, -$sx).Luminance, $probeType::Evaluate($c, -$sx, 0.0, -$sz).Luminance, $k)
}
Check "no direction: the probe gives up / side / down exactly (any wall)" ($pWorst -lt 1e-9) ("worst {0:E1}" -f $pWorst)
Check "with it: a wall facing phi from the sun gets side + D cos phi + F cos 2 phi" ($azWorst -lt 1e-9) ("worst {0:E1}" -f $azWorst)
Check "with it: up and down unchanged" ($dWorst -lt 1e-9) ("worst {0:E1}" -f $dWorst)
Check "the defaults need no hold (no normal under half its three-colour light)" ($holdMin -ge 0.999) ("least {0:F3}" -f $holdMin)
$a1 = 0.0; $a2 = 0.0
$probeType::SunlitWalls(0.5, [math]::Sqrt(0.75), 0.0, [ref]$a1, [ref]$a2)
$b1 = 0.0; $b2 = 0.0
$probeType::SunlitWalls([math]::Sin(10 * [math]::PI / 180), [math]::Cos(10 * [math]::PI / 180), 1.0, [ref]$b1, [ref]$b2)
Check "walls across, no street's shade: the half-cosine's harmonics (cos h / 2, 2 cos h / 3 pi)" ([math]::Abs($a1 - [math]::Sqrt(0.75) / 2) -lt 1e-3 -and [math]::Abs($a2 - 2 * [math]::Sqrt(0.75) / (3 * [math]::PI)) -lt 1e-3) ("{0:F4} {1:F4}" -f $a1, $a2)
Check "walls across at 10 deg in a street as wide as tall: shaded to near a box of sin h (2 sin h / pi)" ([math]::Abs($b1 - 2 * [math]::Sin(10 * [math]::PI / 180) / [math]::PI) -lt 0.01) ("{0:F4} for {1:F4}" -f $b1, (2 * [math]::Sin(10 * [math]::PI / 180) / [math]::PI))

# ---- the tone by the sun (Tone, step 7) ------------------------------------------------------------
# DLSS 5's tone on the finished picture: on greys (screen codes) it meets the day's curve the split
# measured on the reference capture (2026-10-22 22-29-29), keeps it down to the horizon (DLSS 5's
# own low-sun lift was "too flat" for the author), fades out over the twilight, leaves code 130
# alone, never turns a tone over (darker in, darker out), changes nothing at night or at strength 0,
# and its grade (tools\dlss5-grade.ps1) warms the dark tones, leaves a white white and takes a
# fifth of a bright colour's tint, every colour keeping the tone's luminance.
$toneType = $asm.GetType('RealLight.Lighting.Tone', $true)
function Lin([double]$c) { $c = $c / 255.0; if ($c -le 0.04045) { return $c / 12.92 } return [math]::Pow(($c + 0.055) / 1.055, 2.4) }
function ToneCode($table, [double]$code) { $y = Lin $code; return Code (Lum ($toneType::Apply((Rgb $y $y $y), $table))) }
Write-Host ""
Write-Host "      sun | code   7   20   41   84  130  197  219  242  (tone by the sun, greys)"
foreach ($h in @(-8, -4, 0, 4.5, 7, 10, 30)) {
    $t = $toneType::Table($h, 1.0, 0.0)
    Write-Host ("      {0,4} |    {1}" -f $h, ((@(7, 20, 41, 84, 130, 197, 219, 242) | ForEach-Object { "{0,5:F0}" -f (ToneCode $t $_) }) -join ''))
}
$day = $toneType::Table(30.0, 1.0, 0.0); $low = $toneType::Table(1.0, 1.0, 0.0); $dusk = $toneType::Table(-3.5, 1.0, 0.0)
# The split's measured codes (the reference capture by day): within 8.
$dayWant = @{ 20 = 24; 41 = 45.5; 84 = 88; 197 = 184; 219 = 206; 242 = 228 }
$dayOff = 0.0; foreach ($k in $dayWant.Keys) { $dayOff = [math]::Max($dayOff, [math]::Abs((ToneCode $day $k) - $dayWant[$k])) }
Check "by day: the reference capture's tone within 8 codes (shade lifted a little, whites rolled off)" ($dayOff -le 8) ("worst {0:F1} codes; 41 -> {1:F0}, 242 -> {2:F0}" -f $dayOff, (ToneCode $day 41), (ToneCode $day 242))
$lowOff = 0.0; foreach ($k in @(7, 20, 41, 84, 197, 242)) { $lowOff = [math]::Max($lowOff, [math]::Abs((ToneCode $low $k) - (ToneCode $day $k))) }
$duskMid = ToneCode $dusk 41
Check "a low sun: the day's tone (no lift of its own), half of it 3.5 deg down" (($lowOff -lt 0.01) -and ($duskMid -gt 41) -and ($duskMid -lt (ToneCode $day 41))) ("sun 1 deg off the day's by {0:F2} codes; 41 -> {1:F0} at 1 deg, {2:F1} at -3.5" -f $lowOff, (ToneCode $low 41), $duskMid)
$pivotOff = 0.0; foreach ($h in @(-3, 0, 5, 10, 40)) { $pivotOff = [math]::Max($pivotOff, [math]::Abs((ToneCode ($toneType::Table($h, 1.0, 1.0)) 130) - 130)) }
Check "code 130 is left alone (the split's pin), grade and all" ($pivotOff -lt 0.5) ("worst {0:F2} codes" -f $pivotOff)
$night = $toneType::Table(-6.0, 1.0, 1.0); $none = $toneType::Table(20.0, 0.0, 0.0)
Check "at night (6 deg down) and at strength and colour 0 it changes nothing" (($toneType::IsIdentity($night)) -and ($toneType::IsIdentity($none))) "every entry 0"
$turned = ''
foreach ($h in @(-5, -1, 1, 3, 6, 9, 15, 50)) {
    foreach ($s in @(0.5, 1.0, 2.0)) {
        $t = $toneType::Table($h, $s, 1.0); $last = -1.0
        for ($k = 0; $k -le 400; $k++) {
            $y = [math]::Pow(2.0, -14.0 + 14.0 * $k / 400.0)
            $o = Lum ($toneType::Apply((Rgb $y $y $y), $t))
            if ($o -lt $last) { $turned = "sun $h strength $s at $y"; break }
            $last = $o
        }
    }
}
Check "no tone turns over: a darker grey stays darker (any height, strength to 200%)" ($turned -eq '') $(if ($turned) { $turned } else { "greys 2^-14..1, 400 steps" })
$graded = $toneType::Table(30.0, 1.0, 1.0)
$dk = $toneType::Apply((Rgb (Lin 27) (Lin 27) (Lin 27)), $graded); $br = $toneType::Apply((Rgb (Lin 242) (Lin 242) (Lin 242)), $graded)
$lumOff = [math]::Max([math]::Abs((Lum $dk) / (Lum ($toneType::Apply((Rgb (Lin 27) (Lin 27) (Lin 27)), $day))) - 1), [math]::Abs((Lum $br) / (Lum ($toneType::Apply((Rgb (Lin 242) (Lin 242) (Lin 242)), $day))) - 1))
Check "the grade: dark tones warmer, a white still white (within 3 codes), a grey keeping the tone's luminance" (($dk.R -gt $dk.B) -and ([math]::Abs((Code $br.B) - (Code $br.R)) -le 3) -and ($lumOff -lt 0.002)) ("code 27 -> {0:F0} {1:F0} {2:F0}, 242 -> {3:F0} {4:F0} {5:F0}; luminance off {6:P2}" -f (Code $dk.R), (Code $dk.G), (Code $dk.B), (Code $br.R), (Code $br.G), (Code $br.B), $lumOff)
# Colours by day: their luminance the tone's for a grey of theirs, and a bright colour keeping about
# four fifths of its tint (DLSS 5's, tools\dlss5-grade.ps1); warm walls stay warm, the bluish shade less blue.
$colOff = 0.0; $keptAt = @()
foreach ($c in @(@(0.6, 0.45, 0.3), @(0.3, 0.45, 0.7), @(0.8, 0.8, 0.8), @(0.05, 0.06, 0.09), @(0.9, 0.2, 0.05))) {
    $in = Rgb $c[0] $c[1] $c[2]; $o = $toneType::Apply($in, $graded); $y = Lum $in
    $grey = Lum ($toneType::Apply((Rgb $y $y $y), $graded))
    $colOff = [math]::Max($colOff, [math]::Abs((Lum $o) / $grey - 1))
}
$warm = $toneType::Apply((Rgb 0.6 0.45 0.3), $graded); $blue = $toneType::Apply((Rgb 0.3 0.45 0.7), $graded)
$keptWarm = [math]::Log($warm.B / $warm.R, 2) / [math]::Log(0.3 / 0.6, 2); $keptBlue = [math]::Log($blue.B / $blue.R, 2) / [math]::Log(0.7 / 0.3, 2)
Check "the grade on colours: the tone's luminance kept, a bright warm wall and a bluish one keep 65-95% of their tint" (($colOff -lt 1e-9) -and ($keptWarm -gt 0.65) -and ($keptWarm -lt 0.95) -and ($keptBlue -gt 0.65) -and ($keptBlue -lt 0.95)) ("luminance off {0:E1}; warm keeps {1:P0} of its blue over red, bluish {2:P0}" -f $colOff, $keptWarm, $keptBlue)

# ---- reflections of the real sky (Lighting/Reflection.cs, step 6) ------------------------------
# The game lights a reflection by (1 + its surface's light): with the gain, a wall in the shade
# reflects the cube's light x strength. The cube against the Sunny theme's own (decoded from
# sharedassets12.assets, 2026-10-24: whole sphere 0.341, above the horizon 0.291, below 0.392;
# overhead 0.12, the horizon 0.50) under the author's settings: fill 175%, ground 40%, buildings
# h/w 2, 100 km, night 930%, the game's sun on Render It!'s scale (x6.54).
$reflType = $asm.GetType('RealLight.Lighting.Reflection', $true)
$side = Rgb 5.2 5.45 6.1
$gain = $reflType::Gain($side, 1.0)
$back = [math]::Max([math]::Max([math]::Abs($gain.R * (1 + $side.R) - 1), [math]::Abs($gain.G * (1 + $side.G) - 1)), [math]::Abs($gain.B * (1 + $side.B) - 1))
Check "a wall in the shade reflects the cube's light: gain x (1 + its shade) = the strength" ($back -lt 1e-12) ("gain " + (Show $gain) + ", off by {0:E1}" -f $back)
$cityNight = $reflType::City((Rgb 3 3 3), -0.3, $side)
$wc = $frameType.GetField('WallColour').GetValue($null); $wa = $frameType.GetField('WallAlbedo').GetValue($null)
Check "  the city with the sun down: the walls' albedo and colour x the shade on a wall" ([math]::Abs($cityNight.G - $wc.G * $wa * $side.G) -lt 1e-12) ("city " + (Show $cityNight))
$up = Rgb 0.3 0.35 0.45
$sum = 0.0; $n = 0
for ($i = 0; $i -lt 2000; $i++) {
    $y = ($i + 0.5) / 2000.0
    $sum += (Lum ($reflType::ShadeSky($up, $y))) * $y; $n++
}
Check "  the shade's sky (CIE overcast shape): its cosine-weighted mean is the up light" ([math]::Abs(2.0 * $sum / $n - (Lum $up)) -lt 1e-4) ("{0:F5} for {1:F5}" -f (2.0 * $sum / $n), (Lum $up))

$pA = [Activator]::CreateInstance($paramsType)
$pA.ShadeFill = 1.75; $pA.GroundAlbedo = 0.40; $pA.Canyon = 2.0; $pA.VisibilityKm = 100.0; $pA.NightLevel = 9.3; $pA.SunScale = 6.54
$golden = [math]::PI * (3.0 - [math]::Sqrt(5.0))
$dirs = @(); for ($i = 0; $i -lt 600; $i++) { $y = 1.0 - 2.0 * ($i + 0.5) / 600; $r = [math]::Sqrt(1 - $y * $y); $dirs += , [double[]]@(($r * [math]::Cos($golden * $i)), $y, ($r * [math]::Sin($golden * $i))) }
Write-Host ""
Write-Host "      the cube under the author's settings (luminance; the Sunny theme's: overhead 0.12, horizon 0.50, above 0.29, below 0.39, all 0.34)"
Write-Host "      sun    real sky | overhead  horizon  nadir  | above  below  all"
$clearCloud = Rgb 0 0 0
$dayHalves = @(); $nightCity = 0.0; $seamOff = 0.0
foreach ($h in @(51, 30, 10, 3, -2, -10)) {
    $sy = [math]::Sin($h * [math]::PI / 180); $cy = [math]::Cos($h * [math]::PI / 180)
    $fA = $frameType::Compute($tAuthor, $pA, $sy, $betaM, 2.0)
    $sunDir = [double[]]@($cy, $sy, 0.0)
    $sky = $skyType::Build([double]$h, $skyType::TurbidityFor(100.0, 1.0), 0.40, $tAuthor.WhiteXyz, $fA.ClearSkyLight)
    $weight = $skyType::Opacity([double]$h, $true)
    $city = $reflType::City($fA.Sun * $pA.SunScale, $sy, $fA.Side)
    $g = $reflType::Gain($fA.Side, 1.0)
    $at = { param($d) $reflType::Along([double[]]$d, $sky, $sunDir, $fA.RealSkyBrightness, 0.0, $clearCloud, $weight, $fA.Up, $city, $g) }
    $above = 0.0; $below = 0.0; $na = 0; $nb = 0
    foreach ($d in $dirs) { $l = Lum (& $at $d); if ($d[1] -ge 0) { $above += $l; $na++ } else { $below += $l; $nb++ } }
    $above /= $na; $below /= $nb
    $over = Lum (& $at @(0.0, 1.0, 0.0)); $hor = Lum (& $at @(0.0, 0.0, 1.0)); $nadir = Lum (& $at @(0.0, -1.0, 0.0))
    Write-Host ("      {0,4}   {1,5:F2}    | {2:F3}     {3:F3}    {4:F3}  | {5:F3}  {6:F3}  {7:F3}" -f $h, $weight, $over, $hor, $nadir, $above, $below, (0.5 * ($above + $below)))
    if ($h -ge 10) { $dayHalves += , @($above, $below) }
    if ($h -le -10) { $nightCity = $nadir }
    # Seamless at the horizon: just below it is the horizon's sky.
    $justBelow = & $at @(0.0, -1e-9, 1.0); $justAbove = & $at @(0.0, 0.0, 1.0)
    $seamOff = [math]::Max($seamOff, [math]::Abs((Lum $justBelow) / [math]::Max(1e-9, (Lum $justAbove)) - 1))
}
Write-Host ""
# A rough surface reflects the cube's average; from a city camera most walls reflect the half below.
$worstAll = 0.0; $worstBelow = 0.0
foreach ($p2 in $dayHalves) {
    $worstAll = [math]::Max($worstAll, [math]::Abs([math]::Log(0.5 * ($p2[0] + $p2[1]) / 0.341, 2)))
    $worstBelow = [math]::Max($worstBelow, [math]::Abs([math]::Log($p2[1] / 0.392, 2)))
}
Check "by day (sun 10-51 deg) the cube's average and its half below within a stop of the Sunny theme's (0.34, 0.39)" (($worstAll -le 1.0) -and ($worstBelow -le 1.0)) ("worst {0:F2} / {1:F2} stops" -f $worstAll, $worstBelow)
Check "  no seam at the horizon (the city fades into the horizon's sky)" ($seamOff -lt 1e-6) ("off by {0:E1}" -f $seamOff)

# Wet ground (2026-12-28, a player: "Sky override option causes roads and foliage to turn white in rain"): roads and terrain
# reflect the cube only when wet, R = cube x 0.2 s (albedo + 0.25), and draw light x (albedo (1 - s)^2 + R) + R (the game's
# Custom/Net/Road and Custom/Terrain/Default, disassembled). They lie level, in more light than the wall the gain was for.
$pictureType = $asm.GetType('RealLight.Lighting.Picture', $true)
function ShownCode([double]$y) { return 255.0 * [math]::Pow($pictureType::Curve($y), 1.0 / 2.2) }
$dryGain = $reflType::Gain($side, (Rgb 20 20 20), 0.0, 0.8); $wallGain = $reflType::Gain($side, 0.8)
Check "dry ground: the gain is the wall's to the bit, whatever the light on level ground" (($dryGain.R -eq $wallGain.R) -and ($dryGain.G -eq $wallGain.G) -and ($dryGain.B -eq $wallGain.B)) (Show $dryGain)
$shadeGain = $reflType::Gain($side, (Rgb 1 1 1), 1.0, 1.0); $wallOne = $reflType::Gain($side, 1.0)
Check "  wet, in less light than a wall: the wall's still (never brighter)" ($shadeGain.G -eq $wallOne.G) (Show $shadeGain)
$wetOff = 0.0; $falls = $true; $before = 1e9
$levelRgb = Rgb 8 9 10
for ($i = 0; $i -le 20; $i++) { $g = $reflType::Gain($side, $levelRgb, $i / 20.0, 1.0).G; if ($g -gt $before) { $falls = $false }; $before = $g }
$wetGain = $reflType::Gain($side, $levelRgb, 1.0, 1.0)
$wetOff = [math]::Max([math]::Abs($wetGain.R * 9 - 1), [math]::Abs($wetGain.B * 11 - 1))
Check "  soaked: a level surface reflects the cube's light x the strength; it only falls on the way there" ($falls -and $wetOff -lt 1e-12) ("gain " + (Show $wetGain))
Write-Host ""
Write-Host "      soaked asphalt (albedo 0.06, s 1), its luminance (screen code through the picture's curve)"
Write-Host "      sun  cover  clouds' shadows | dry           wet, wall's gain   wet, as drawn"
$wetWorst = 0.0; $wasWhite = 0.0
foreach ($h in @(50, 20)) { foreach ($cover in @(0.8, 0.9, 1.0)) { foreach ($drawn in @($true, $false)) {
    $sy = [math]::Sin($h * [math]::PI / 180); $cy = [math]::Cos($h * [math]::PI / 180)
    $pW = [Activator]::CreateInstance($paramsType)
    $pW.GroundAlbedo = 0.40; $pW.Canyon = 2.0; $pW.VisibilityKm = 100.0; $pW.SunScale = 6.63; $pW.CloudLight = $true; $pW.CloudCover = $cover; $pW.CloudShadowsDrawn = $true
    $fW = $frameType::Compute($tAuthor, $pW, $sy, $betaM, 2.0)
    $sunW = $fW.Sun * $pW.SunScale   # the game's sun: whole in its own rain, under the clouds' shadows with Volumetric Weather
    $level = $reflType::LevelLight($fW.SkyUp, $sunW, $sy, $drawn, $fW.BeamGain)
    $skyW = $skyType::Build([double]$h, $skyType::TurbidityFor(100.0, 1.0), 0.40, $tAuthor.WhiteXyz, $fW.ClearSkyLight)
    $cloudW = $fW.CloudColour * ($fW.ClearSkyLight * $fW.RealSkyBrightness * $fW.DiffuseGain)
    $cityW = $reflType::City($sunW, $sy, $fW.SkySide)
    $shown = @(); $E = Lum $level; $shown += $E * 0.06
    foreach ($wetness in @(0.0, 1.0)) {
        $gW = $reflType::Gain($fW.SkySide, $level, $wetness, 1.0)
        $cubeW = Lum ($reflType::Along([double[]]@(0.0, 0.5, 0.866), $skyW, [double[]]@($cy, $sy, 0.0), $fW.RealSkyBrightness, $cover, $cloudW, 1.0, $fW.SkyUp, $cityW, $gW))
        $shown += (1.0 + $E) * $cubeW * 0.2 * (0.06 + 0.25)
    }
    Write-Host ("      {0,3}  {1,4:P0}   {2,-15} | {3:F3} ({4,3:F0})   {5:F3} ({6,3:F0})        {7:F3} ({8,3:F0})" -f $h, $cover, $drawn, $shown[0], (ShownCode $shown[0]), $shown[1], (ShownCode $shown[1]), $shown[2], (ShownCode $shown[2]))
    # What a level mirror of this reflectance gives of the sky itself: the light seen, not the light x (1 + the ground's).
    $wetWorst = [math]::Max($wetWorst, $shown[2] / $shown[1]); $wasWhite = [math]::Max($wasWhite, $shown[1] / $shown[0])
}}}
Write-Host ""
Check "  in rain the wet asphalt is darker than it was with the wall's gain, at every cover and height" ($wetWorst -lt 0.75) ("at most x{0:F2} of it" -f $wetWorst)
Check "  at night the city below is the shade on a wall: no sun in it" ($nightCity -lt 0.1) ("nadir {0:F3}" -f $nightCity)

# Light and Shade's own in Render It!'s place (Independence, step 10): DayNightProperties' inputs at the
# author's 'REAL Light' profile and the theme's exposure light the game as the 2026-10-24 23:28-23:32
# log found it (the game's noon sun lum 20.33 -- "its noon lum 20.33" -- and 18.53 at 31.5 deg).
$indType = $asm.GetType('RealLight.Lighting.Independence', $true)
$own = $indType::Inputs(39.0, 0.0)
$ownNoon = (Lum ($glType::Compute($own, 12.0).SunLinear($false)))
$own315 = @($true, $false) | ForEach-Object {
    $hr = $gameSunType::HourAt(31.5, $_, 5.0, 20.0, 39.0)
    Lum ($glType::Compute($own, $gameSunType::TimeOfDay($hr, 5.0, 20.0)).SunLinear($false))
}
Write-Host ""
Check "Light and Shade's own light inputs: the game's sun as the log found it under Render It! (noon lum 20.33, 18.53 at 31.5 deg)" ([math]::Abs($ownNoon / 20.33 - 1) -lt 0.002 -and ([math]::Abs($own315[0] / 18.53 - 1) -lt 0.003 -or [math]::Abs($own315[1] / 18.53 - 1) -lt 0.003)) ("noon {0:F3}, 31.5 deg {1:F3} rising / {2:F3} setting" -f $ownNoon, $own315[0], $own315[1])
$ownLight = $indType::Gradient($indType::LightColour); $defLight = $gradType::DefaultLight()
$dayOff = 0.0; for ($tt = 0.26; $tt -le 0.74; $tt += 0.01) { $a1 = $ownLight.Evaluate($tt); $b1 = $defLight.Evaluate($tt); $dayOff = [math]::Max($dayOff, [math]::Abs($a1.R - $b1.R) + [math]::Abs($a1.G - $b1.G) + [math]::Abs($a1.B - $b1.B)) }
$night1 = $ownLight.Evaluate(0.1)
Check "  its light gradient is the game's own by day, Render It!'s darker blue at night (the moon's colour)" ($dayOff -lt 1e-12 -and [math]::Abs($night1.R * 255 - 36) -lt 1e-9 -and [math]::Abs($night1.B * 255 - 58) -lt 1e-9) ("day off by {0:E1}; night {1:F0}/{2:F0}/{3:F0}" -f $dayOff, ($night1.R * 255), ($night1.G * 255), ($night1.B * 255))
$ownedOk = $indType::Owned($false, $true) -and $indType::Owned($false, $false) -and $indType::Owned($true, $false) -and -not $indType::Owned($true, $true)
Check "  each group held always without Render It!, with it unless Render It!'s is chosen for it" $ownedOk "default with/without Render It!, chosen without it: held; chosen with it: Render It!'s"

# The city as a height field (step 11d, Lighting\HeightMap.cs): a building's mesh grid (the game's
# m_heights, 17 x 17 over its bounds) rasterised where it stands and turned; the sun's shadow height
# swept once against a ray marched through the map from every point; a smaller map taking what
# stands outside it from a larger one; the half floats the textures get.
Write-Host ""
$hmType = $asm.GetType('RealLight.Lighting.HeightMap', $true)
function Grid17([double]$top) { $g = New-Object float[] 289; for ($i = 0; $i -lt 289; $i++) { $g[$i] = [float]$top }; return , $g }
$terrainFlat = [Func[float, float, float]] { param($x, $z) return [float]5.0 }
$hm = $hmType::Centred(256, 2.0, 100.0, 200.0)
$hm.Terrain($terrainFlat)
$turn = 30.0 * [math]::PI / 180
# A turn of 30 degrees about -y as Unity's Quaternion.AngleAxis(30, down) puts the mesh's x and z axes.
$axX = [math]::Cos($turn); $axZ = [math]::Sin($turn); $azX = -[math]::Sin($turn); $azZ = [math]::Cos($turn)
$hm.Building(100.0, 5.0, 200.0, $axX, $axZ, $azX, $azZ, -10.0, -20.0, 10.0, 20.0, (Grid17 30.0))
$raised = 0; for ($i = 0; $i -lt $hm.Height.Length; $i++) { if ($hm.Height[$i] -gt 34.9) { $raised++ } }
$centre = $hm.HeightAt(100.0, 200.0); $outside = $hm.HeightAt(100.0 + 25.0 * $axX, 200.0 + 25.0 * $axZ)
$corner = $hm.HeightAt(100.0 + 9.0 * $axX + 19.0 * $azX, 200.0 + 9.0 * $axZ + 19.0 * $azZ)
Check "height field: a turned 20 x 40 m building stands 30 m over the ground where it is, its area within a texel's rim" ([math]::Abs($centre - 35.0) -lt 1e-4 -and [math]::Abs($outside - 5.0) -lt 1e-4 -and [math]::Abs($corner - 35.0) -lt 1e-4 -and [math]::Abs($raised * 4.0 - 800.0) -lt 120.0 * 2.0) ("centre {0:F2}, a corner {1:F2}, 5 m off its side {2:F2}; {3} texels raised = {4} m2 for 800" -f $centre, $corner, $outside, $raised, ($raised * 4))
$coarse = $hmType::Centred(64, 8.4375, 0.0, 0.0)
$coarse.Terrain($terrainFlat)
$coarse.Building(3.0, 5.0, 3.0, 1.0, 0.0, 0.0, 1.0, -1.5, -1.5, 1.5, 1.5, (Grid17 8.0))
$small = 0; for ($i = 0; $i -lt $coarse.Height.Length; $i++) { if ($coarse.Height[$i] -gt 12.9) { $small++ } }
Check "  a 3 m hut on 8.4 m texels still stands (its grid points put into their texels)" ($small -ge 1) "$small texel(s) at its top"

# A small city of boxes on flat ground, the sun from the south-west at 20 and at 5 degrees: whether
# a point is in shadow by the swept shadow height (y < S) against marching the map toward the sun.
$city = $hmType::Centred(256, 2.0, 0.0, 0.0)
$city.Terrain($terrainFlat)
$rnd = New-Object System.Random 11
for ($k = 0; $k -lt 40; $k++) {
    $bx = $rnd.NextDouble() * 400 - 200; $bz = $rnd.NextDouble() * 400 - 200; $a = $rnd.NextDouble() * [math]::PI
    $city.Building($bx, 5.0, $bz, [math]::Cos($a), [math]::Sin($a), -[math]::Sin($a), [math]::Cos($a), -4.0 - $rnd.NextDouble() * 10, -4.0 - $rnd.NextDouble() * 10, 4.0 + $rnd.NextDouble() * 10, 4.0 + $rnd.NextDouble() * 10, (Grid17 (8.0 + $rnd.NextDouble() * 60)))
}
foreach ($case in @(@(20.0, 217.0), @(5.0, 217.0), @(35.0, 290.0))) {
    $el = $case[0] * [math]::PI / 180; $az = $case[1] * [math]::PI / 180
    $sun = [double[]]@(([math]::Cos($el) * [math]::Sin($az)), [math]::Sin($el), ([math]::Cos($el) * [math]::Cos($az)))
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $city.SweepSun($sun, $null)
    $ms = $sw.ElapsedMilliseconds
    $n = 0; $miss = 0; $shadowed = 0; $hard = 0
    for ($k = 0; $k -lt 4000; $k++) {
        $px = $rnd.NextDouble() * 480 - 240; $pz = $rnd.NextDouble() * 480 - 240
        $py = $city.HeightAt($px, $pz) + 0.5 + $rnd.NextDouble() * 20
        $bySweep = $py -lt $city.SunAt($px, $pz)
        $byMarch = $city.ShadowedByMarch($px, $py, $pz, $sun, 2000.0)
        $n++; if ($byMarch) { $shadowed++ }
        if ($bySweep -ne $byMarch) {
            # On a shadow's edge (the march itself changes within a texel aside or a metre up or down), or not.
            $miss++; $edge = $false
            foreach ($d in @(@(2, 0, 0), @(-2, 0, 0), @(0, 0, 2), @(0, 0, -2), @(0, 1, 0), @(0, -1, 0), @(2, 0, 2), @(-2, 0, -2), @(2, 0, -2), @(-2, 0, 2))) {
                if ($city.ShadowedByMarch($px + $d[0], $py + $d[1], $pz + $d[2], $sun, 2000.0) -ne $byMarch) { $edge = $true }
            }
            if (-not $edge) { $hard++ }
        }
    }
    Check ("  the sun's shadow height (sun {0} deg, from {1} deg) = a ray marched through the map, away from the shadows' edges" -f $case[0], $case[1]) ($hard -eq 0) ("{0} points, {1} in shadow, {2} told otherwise ({3:P2}), {4} of them away from an edge; swept in {5} ms" -f $n, $shadowed, $miss, ($miss / $n), $hard, $ms)
}

# A near map inside the whole one: a tower outside the near map, toward the sun, shades its ground.
$whole = $hmType::Centred(128, 8.0, 0.0, 0.0)
$whole.Terrain($terrainFlat)
$whole.Building(-300.0, 5.0, 0.0, 1.0, 0.0, 0.0, 1.0, -8.0, -8.0, 8.0, 8.0, (Grid17 200.0))
$near = $hmType::Centred(128, 2.0, 0.0, 0.0)
$near.Terrain($terrainFlat)
$el = 30.0 * [math]::PI / 180
$sunW = [double[]]@(-[math]::Cos($el), [math]::Sin($el), 0.0)
$whole.SweepSun($sunW, $null)
$near.SweepSun($sunW, $whole)
$farGround = $near.SunAt(-50.0, 0.0) - 5.0; $wantGround = 205.0 - 250.0 * [math]::Tan($el) - 5.0
$aside = $near.SunAt(-50.0, 60.0)
Check "  a near map takes the shadow of what stands outside it from the whole map's" ([math]::Abs($farGround - $wantGround) -lt 6.0 -and $aside -lt 5.5) ("250 m from a 200 m tower at 30 deg: shadow {0:F1} m deep over the ground (the tower's own {1:F1}); 60 m aside {2:F1}" -f $farGround, $wantGround, ($aside - 5.0))

function HalfValue([uint16]$h) {
    $s = if ($h -band 0x8000) { -1.0 } else { 1.0 }; $e = ($h -shr 10) -band 0x1F; $m = $h -band 0x3FF
    if ($e -eq 0) { return $s * $m * [math]::Pow(2, -24) }
    return $s * (1.0 + $m / 1024.0) * [math]::Pow(2, $e - 15)
}
$halfOk = $true; $halfLine = @()
foreach ($v in 0.0, 1.0, -1.0, 0.1, 5.5, 1000.25, 1234.6, -10000.0, 65504.0, 1e6, 3e-6) {
    $back = HalfValue ($hmType::Half([float]$v))
    $want = [math]::Max(-65504.0, [math]::Min(65504.0, $v))
    $tol = [math]::Max([math]::Abs($want) * 0.0005, 6e-8)
    if ([math]::Abs($back - $want) -gt $tol) { $halfOk = $false }
    $halfLine += ("{0} -> {1}" -f $v, $back)
}
Check "  heights as half floats (the textures' RHalf): within half a unit in the last place, the largest number past the range" $halfOk ($halfLine -join ', ')

# ---- Light and Shade's moon (Lighting\Moon.cs) -----------------------------------------------------

$moonType = $asm.GetType('RealLight.Lighting.Moon', $true)
$toneType = $asm.GetType('RealLight.Lighting.GameTonemap', $true)
$syn = $moonType::SynodicDays
Check "the moon: a city's first night is full, a quarter cycle on the first quarter, round again after a month" `
    ([math]::Abs($moonType::Elongation(0.0) - 180.0) -lt 1e-9 -and [math]::Abs($moonType::Elongation($syn * 0.75) - 90.0) -lt 1e-6 -and [math]::Abs($moonType::Elongation($syn) - 180.0) -lt 1e-6) `
    ("{0:F2} / {1:F2} / {2:F2} deg" -f $moonType::Elongation(0.0), $moonType::Elongation($syn * 0.75), $moonType::Elongation($syn))
$moonDay = $moonType::Elongation(1.0) - $moonType::Elongation(0.0)
Check "  it moves 12.2 degrees a day from the sun (moonrise ~49 minutes later)" ([math]::Abs($moonDay - 360.0 / $syn) -lt 1e-6) ("{0:F3} deg, {1:F1} min" -f $moonDay, ($moonDay / 360.0 * 24 * 60))
Check "  lit: none new, half at the quarters, all full" ([math]::Abs($moonType::Illuminated(0.0)) -lt 1e-12 -and [math]::Abs($moonType::Illuminated(90.0) - 0.5) -lt 1e-12 -and [math]::Abs($moonType::Illuminated(180.0) - 1.0) -lt 1e-12) ""
Check "  earthshine: all of it new, none full" ([math]::Abs($moonType::EarthshineAt(0.0) - $moonType::Earthshine) -lt 1e-12 -and [math]::Abs($moonType::EarthshineAt(180.0)) -lt 1e-12) ""
$ls = @($moonType::LommelSeeliger(1.0, 1.0), $moonType::LommelSeeliger(0.2, 0.2), $moonType::LommelSeeliger(0.0, 0.5), $moonType::LommelSeeliger(-0.3, 0.5))
Check "  Lommel-Seeliger: a full moon as bright at its edge as at its centre, nothing past the terminator" ([math]::Abs($ls[0] - 1.0) -lt 1e-12 -and [math]::Abs($ls[1] - 1.0) -lt 1e-12 -and $ls[2] -eq 0.0 -and $ls[3] -eq 0.0) (($ls | ForEach-Object { "{0:F3}" -f $_ }) -join ' ')
$tone = $toneType::Author
function SrgbCode([double]$v) { if ($v -le 0.0031308) { $s = 12.92 * $v } else { $s = 1.055 * [math]::Pow($v, 1 / 2.4) - 0.055 }; return [math]::Round(255 * [math]::Min(1.0, $s)) }
$moonLines = @(); $moonOk = $true
foreach ($share in 0.0, 1.0, 0.5) {
    $moonL = $moonType::RadianceShownAs($tone, $share, $moonType::Shown)
    $hi = $moonType::ShownAs($tone, $share, $moonL); $mare = $moonType::ShownAs($tone, $share, $moonL * $moonType::MariaAlbedo)
    $gap = (SrgbCode $hi) - (SrgbCode $mare)
    $least = if ($share -ge 1.0) { 25 } else { 15 }
    if ([math]::Abs($hi - $moonType::Shown) -gt 1e-6 -or (SrgbCode $hi) -gt 225 -or $gap -lt $least) { $moonOk = $false }
    $moonLines += ("picture {0:P0}: radiance {1:F3}, highlands {2} maria {3}" -f $share, $moonL, (SrgbCode $hi), (SrgbCode $mare))
}
Check "  its brightness: a full moon's highlands at code ~220 through the sky's curve, the maria 25+ codes darker at night (Light and Shade's picture), 15+ through the game's" $moonOk ($moonLines -join '; ')
$mc = $moonType::Colour
Check "  its colour: luminance 1, cooler than white, warmer than the moonlight" ([math]::Abs($mc.Luminance - 1.0) -lt 1e-9 -and $mc.B -gt $mc.R -and ($mc.B / $mc.R) -lt ($frameType::MoonColour.B / $frameType::MoonColour.R)) ("rgb " + (Show $mc))
Check "  the stars behind it: none at -10 deg, all at -18" ($moonType::HidesStars(-10.0) -eq 0.0 -and $moonType::HidesStars(-18.0) -eq 1.0 -and [math]::Abs($moonType::HidesStars(-14.0) - 0.5) -lt 1e-12) ""
$lightOk = $true; $lightLine = @()
foreach ($v in @(@(0.0, 0.8, 0.6), @(0.6, -0.5, 0.62), @(0.0, -1.0, 0.0), @(1.0, 0.1, 0.0))) {
    $lx = 0.0; $ly = 0.0; $lz = 0.0
    $moonType::LightDirection($v[0], $v[1], $v[2], [ref]$lx, [ref]$ly, [ref]$lz)
    $len = [math]::Sqrt($lx * $lx + $ly * $ly + $lz * $lz)
    $h = [math]::Asin($ly) * 180.0 / [math]::PI
    $flatIn = [math]::Sqrt($v[0] * $v[0] + $v[2] * $v[2]); $flatOut = [math]::Sqrt($lx * $lx + $lz * $lz)
    $bearing = if ($flatIn -gt 1e-6 -and $flatOut -gt 1e-6) { ($v[0] * $lx + $v[2] * $lz) / ($flatIn * $flatOut) } else { 1.0 }
    $vh = [math]::Asin($v[1] / [math]::Sqrt($v[0] * $v[0] + $v[1] * $v[1] + $v[2] * $v[2])) * 180.0 / [math]::PI
    $wantH = [math]::Max($vh, $moonType::LightFrom)
    if ([math]::Abs($len - 1.0) -gt 1e-9 -or ($flatIn -gt 1e-6 -and [math]::Abs($h - $wantH) -gt 1e-6) -or $bearing -lt 1.0 - 1e-9) { $lightOk = $false }
    $lightLine += ("{0:F0} deg -> {1:F1} deg" -f $vh, $h)
}
Check "  its light: from the moon when it stands 20 deg up or more, else 20 deg up on its bearing; unit" $lightOk ($lightLine -join ', ')

# The shadow cascades by the zoom (CascadeFit): the bench's 35 m view on the game's split.
$fitType = $asm.GetType('RealLight.Lighting.CascadeFit', $true)
$split = $fitType.GetMethod('Split')
$game = New-Object UnityEngine.Vector3 0.067, 0.2, 0.467
$close = $split.Invoke($null, @($game, [single]34.6, [single]2000))
$far = $split.Invoke($null, @($game, [single]280, [single]2000))
$odd = $split.Invoke($null, @($game, [single]34.6, [single]0))
Check "the cascades by the zoom: 35 m from the focus, the first ends there (an eighth-octave step), the others in with it" `
    ([Math]::Abs($close.x - 0.01675) -lt 1e-4 -and [Math]::Abs($close.y - 0.0590) -lt 2e-4 -and [Math]::Abs($close.z - 0.2119) -lt 2e-4) `
    ("{0:F4}/{1:F4}/{2:F4}" -f $close.x, $close.y, $close.z)
Check "  280 m from it (past the game's first cascade), and no distance: the game's split" ($far -eq $game -and $odd -eq $game) `
    ("{0:F3}/{1:F3}/{2:F3}" -f $far.x, $far.y, $far.z)

# ---- the material layer's CPU twins: the material by pixel's channels, the albedo grid ----
$matType = $asm.GetType('RealLight.Lighting.Materials', $true)
# The material by pixel: the normals' alpha and back, a thin surface's range left alone.
$worstChannel = 0.0
foreach ($r in 0.1, 0.15, 0.3, 0.5, 0.8, 1.0) { $worstChannel = [math]::Max($worstChannel, [math]::Abs($matType::ChannelRoughness($matType::ChannelAlpha($r)) - $r)) }
Check "the normals' alpha says a roughness and back" ($worstChannel -lt 1e-9) ("worst {0:E1}" -f $worstChannel)
Check "  no material says nothing, the smoothest stays over a thin surface's 0.5" (($matType::ChannelAlpha(1.0) -eq 1.0) -and ($matType::ChannelAlpha(0.1) -ge 0.5)) ("{0} / {1}" -f $matType::ChannelAlpha(1.0), $matType::ChannelAlpha(0.1))
$gridM = $matType::AlbedoGrid()
Check "  the albedo grid holds 8 tables, the last the roughest's" (($gridM.Length -eq 256) -and ([math]::Abs($gridM[224 + 31] - ($matType::AlbedoTable(1.0))[31]) -lt 1e-12)) ("{0} entries" -f $gridM.Length)

# The back-scatter lobe (Shine.Back, 2026-12-03, the row GlintBack): DOWN-SUN views (the eye on the sun's side), where the
# glints' own lobe shows nothing, so a sign slip in the mirror would pass every toward-the-sun check.
$shineType = $asm.GetType('RealLight.Lighting.Shine', $true)
function Toward([double]$elev, [double]$azim) { $e = $elev * [math]::PI / 180; $z = $azim * [math]::PI / 180; return , ([double[]]@(([math]::Cos($e) * [math]::Sin($z)), [math]::Sin($e), ([math]::Cos($e) * [math]::Cos($z)))) }
$upB = [double[]]@(0.0, 1.0, 0.0); $sunB = Toward 30 0
Check "back lobe: its roughness 0.5 is GGX alpha 0.25; 100% = a dielectric's 4%" (($shineType::BackAlpha -eq 0.25) -and ([math]::Abs($shineType::BackRho(1.0) - 0.04) -lt 1e-12) -and ($shineType::BackRho(-1.0) -eq 0.0)) ("alpha {0}, rho(1) {1}" -f $shineType::BackAlpha, $shineType::BackRho(1.0))
# The overseer's hand numbers: sun 30 deg up, flat ground, the eye on the sun's side at its azimuth; seen from the side;
# a wall facing the sun.
$handB = @(@(15, 0.3192), @(30, 0.2937), @(45, 0.1354), @(60, 0.0438), @(75, 0.0155))
$offB = @(); $gotB = @()
foreach ($h in $handB) {
    $b = $shineType::Back($upB, (Toward $h[0] 0), $sunB, 0.04, 0.25); $gotB += ("{0}: {1:F4}" -f $h[0], $b)
    if ([math]::Abs($b / $h[1] - 1) -gt 0.01) { $offB += "view $($h[0]): $b for $($h[1])" }
}
$sideB = $shineType::Back($upB, (Toward 30 90), $sunB, 0.04, 0.25); $gotB += ("side {0:F4}" -f $sideB)
if ([math]::Abs($sideB / 0.0029 - 1) -gt 0.01 + 0.00005 / 0.0029) { $offB += "side: $sideB for 0.0029" }
$wallB = $shineType::Back([double[]]@(0.0, 0.0, 1.0), (Toward 30 0), $sunB, 0.04, 0.25); $gotB += ("wall {0:F4}" -f $wallB)
if ([math]::Abs($wallB / 0.1829 - 1) -gt 0.01) { $offB += "wall: $wallB for 0.1829" }
Check "back lobe: the seven hand numbers within 1% (sun 30 deg, rho 0.04, alpha 0.25)" ($offB.Count -eq 0) $(if ($offB.Count -eq 0) { $gotB -join ', ' } else { $offB -join '; ' })
# Where it peaks. Its distribution is whole (n.hb = 1) exactly at v = l; over the view's azimuth at the sun's elevation the
# lobe is largest at the sun's azimuth. NOT over the view's elevation: the visibility term grows as n.v falls (sun 30: a
# view 20 deg up reads more than one 30 deg up; sun 20: it rises all the way to grazing) -- reported, not hidden.
$nhAtSun = $shineType::BackVector($upB, $sunB, $sunB)
$peakAz = 0; $peakVal = -1.0
for ($az = -180; $az -le 180; $az += 1) { $b = $shineType::Back($upB, (Toward 30 $az), $sunB, 0.04, 0.25); if ($b -gt $peakVal) { $peakVal = $b; $peakAz = $az } }
$peakEl = 0; $peakElVal = -1.0
for ($el = 1; $el -le 89; $el += 1) { $b = $shineType::Back($upB, (Toward $el 0), $sunB, 0.04, 0.25); if ($b -gt $peakElVal) { $peakElVal = $b; $peakEl = $el } }
Check "back lobe: n.hb = 1 at v = l; over the view's azimuth (30 deg up) the peak is the sun's azimuth" (([math]::Abs($nhAtSun[1] - 1.0) -lt 1e-12) -and ($peakAz -eq 0)) ("n.hb {0:F12}, peak at azimuth {1} ({2:F4}); over the elevation at the sun's azimuth the peak is at {3} deg ({4:F4}), not 30 (Vis)" -f $nhAtSun[1], $peakAz, $peakVal, $peakEl, $peakElVal)
# Nothing where the sun is behind the surface or the share is 0; finite at grazing view and grazing sun.
$zeroB = @(); $nanB = @()
foreach ($sunEl in @(-30, -1, 0)) { foreach ($vEl in @(5, 30, 80)) { $b = $shineType::Back($upB, (Toward $vEl 0), (Toward $sunEl 0), 0.04, 0.25); if ($b -ne 0.0) { $zeroB += "sun $sunEl view $vEl -> $b" } } }
foreach ($vEl in @(10, 45)) { if ($shineType::Back($upB, (Toward $vEl 0), $sunB, 0.0, 0.25) -ne 0.0) { $zeroB += "rho 0 view $vEl" } }
foreach ($vEl in @(0.0, 1e-6, 1e-3, -0.5)) {
    foreach ($sunEl in @(1e-6, 1e-3, 0.5, 30)) {
        foreach ($az in @(0, 90, 180)) {
            $b = $shineType::Back($upB, (Toward $vEl $az), (Toward $sunEl 0), 0.16, 0.25)
            if ([double]::IsNaN($b) -or [double]::IsInfinity($b) -or $b -lt 0.0 -or $b -gt 100.0) { $nanB += "view $vEl/$az sun $sunEl -> $b" }
        }
    }
}
Check "back lobe: 0 for n.l <= 0 and for rho 0" ($zeroB.Count -eq 0) $(if ($zeroB.Count -eq 0) { "11 cases" } else { $zeroB -join '; ' })
Check "back lobe: finite and bounded as n.v -> 0 and n.l -> 0 (rho 0.16, the row's 400%)" ($nanB.Count -eq 0) $(if ($nanB.Count -eq 0) { "48 cases" } else { $nanB -join '; ' })
# The ground glint's CPU twin with it: the back term added at its rho, 0 = the glint as before.
$gA = $matType::GroundGlint($upB, (Toward 30 0), $sunB, 0.6, 1.0, 0.2, 1.0, 0.3, 0.29, 0.28, 1.0)
$gB = $matType::GroundGlint($upB, (Toward 30 0), $sunB, 0.6, 1.0, 0.2, 1.0, 0.3, 0.29, 0.28, 1.0, 0.0)
$gC = $matType::GroundGlint($upB, (Toward 30 0), $sunB, 0.6, 1.0, 0.2, 1.0, 0.3, 0.29, 0.28, 1.0, 0.04)
Check "back lobe: Materials.GroundGlint with rho 0 is the glint as before; with 0.04 it adds Shine.Back" (($gA -eq $gB) -and ([math]::Abs($gC - $gA - $shineType::Back($upB, (Toward 30 0), $sunB, 0.04)) -lt 1e-12)) ("{0:F4} / {1:F4} / {2:F4}" -f $gA, $gB, $gC)
$ux = [single]0; $uy = [single]0
$shineType::BackUniform(2.5, [ref]$ux, [ref]$uy)
Check "back lobe: _RLGlintBack from the row (250%): rho 0.1, alpha 0.25" (([math]::Abs($ux - 0.1) -lt 1e-6) -and ($uy -eq 0.25)) ("{0} {1}" -f $ux, $uy)

# Vehicles' lights (VehicleLamps): the game's headlight and the Workshop's two tail effects told apart,
# a siren and an aircraft's red light left alone, black-body colours, each car's own, the brake's ease.
$vl = $asm.GetType('RealLight.Lighting.VehicleLamps', $true)
function Kind($r, $g, $b, $spot, $blinks, $facing, $ground) { return $vl::Classify([double]$r, [double]$g, [double]$b, [bool]$spot, [bool]$blinks, [double]$facing, [bool]$ground).ToString() }
Check "vehicle lights: headlight, both Workshop tail lights (Area, no direction), a spot tail, siren, chassis, aircraft" `
    ((Kind 1 1 0.97 $true $false 0.99 $true) -eq 'Head' -and (Kind 1 0.39 0.39 $false $false 1 $true) -eq 'Tail' -and (Kind 1 0 0 $false $false 1 $true) -eq 'Tail' -and
     (Kind 1 0 0 $true $false -0.97 $true) -eq 'Tail' -and (Kind 1 0 0 $true $true 0.47 $true) -eq 'Siren' -and (Kind 1 0 0 $true $true 0.47 $false) -eq 'Other' -and (Kind 0.38 1 0.29 $true $false 0 $true) -eq 'Other' -and
     (Kind 1 0.38 0.38 $true $false 0.57 $false) -eq 'Other' -and (Kind 1 1 1 $true $false -1 $true) -eq 'Other') "as expected"
# The game's and the Workshop's lights as their assets have them (2026-12-20): blink, turn, m_offRange.x, range.
Check "vehicle lights: the game's sirens told by their day and reach; headlights, tail lights, blinkers" `
    ($vl::IsSiren($false, $false, 1000.0, 20.0) -and -not $vl::IsSiren($false, $false, 0.1, 15.0) -and -not $vl::IsSiren($false, $false, 0.6, 7.0) -and -not $vl::IsSiren($false, $false, 1000.0, 10.0) -and
     $vl::IsSiren($true, $false, 0.5, 5.0) -and $vl::IsSiren($false, $true, 0.5, 5.0)) "as expected"
Check "vehicle lights: a siren at the game's strength by day, the headlights' at night" `
    ($vl::SirenScale(4.0, 1.0) -eq 1.0 -and $vl::SirenScale(4.0, 0.0) -eq 4.0 -and $vl::SirenScale(0.5, 0.5) -eq 0.75) "1 / 4 / 0.75"
$b65 = $vl::Blackbody(6504.0); $b34 = $vl::Blackbody(3400.0); $b39 = $vl::Blackbody(3999.0); $b40 = $vl::Blackbody(4001.0)
Check "vehicle lights: a black body at 6504 K is about the white; 3400 K warm, luminance 1; continuous at 4000 K" `
    ([Math]::Abs($b65.R / $b65.B - 1) -lt 0.1 -and $b34.R / $b34.B -gt 3 -and [Math]::Abs($b34.Luminance - 1) -lt 1e-9 -and [Math]::Abs($b39.R / $b40.R - 1) -lt 0.02) `
    ("6504 K R/B {0:F3}; 3400 K R/B {1:F2}" -f ($b65.R / $b65.B), ($b34.R / $b34.B))
$counts = @{ warm = 0; xenon = 0; led = 0 }; $low = 1e9; $high = 0.0
for ($id = 1; $id -le 16384; $id++) {
    $g = 0.0; $k = $vl::Kelvin($vl::Slot([uint32]$id), 0.45, 0.3, [ref]$g)
    $low = [Math]::Min($low, $k); $high = [Math]::Max($high, $k)
    if ($k -lt 3800) { $counts.warm++ } elseif ($k -lt 5500) { $counts.xenon++ } else { $counts.led++ }
}
Check "vehicle lights: 45% warm, 30% LED over 16384 ids, within 1 point; temperatures in their spreads" `
    ([Math]::Abs($counts.warm / 16384.0 - 0.45) -lt 0.01 -and [Math]::Abs($counts.led / 16384.0 - 0.3) -lt 0.01 -and $low -ge 3190 -and $high -le 7010) `
    ("{0} / {1} / {2}; {3:F0}..{4:F0} K" -f $counts.warm, $counts.xenon, $counts.led, $low, $high)
$over = 0.0; $k2 = $vl::Kelvin(63, 0.8, 0.8, [ref]$over); $k3 = 0.0; $k4 = $vl::Kelvin(0, 0.8, 0.8, [ref]$k3)
Check "vehicle lights: warm + LED past 100%: half each, no xenon" ($k2 -gt 6000 -and $k4 -lt 3800 -and $over -eq 1.15) ("{0:F0} / {1:F0} K" -f $k4, $k2)
$on = 0.0; for ($i = 0; $i -lt 15; $i++) { $on = $vl::Ease($on, 1.0, 1.0 / 60.0, $vl::BrakeRise(0.25), $vl::BrakeFall(0.25)) }
$off = 1.0; for ($i = 0; $i -lt 15; $i++) { $off = $vl::Ease($off, 0.0, 1.0 / 60.0, $vl::BrakeRise(0.25), $vl::BrakeFall(0.25)) }
Check "vehicle lights: a 0.25 s brake fade is 95% on in 0.25 s at 60 fps, 87% off, no faster from a long frame" `
    ([Math]::Abs($on - 0.95) -lt 0.002 -and [Math]::Abs($off - 0.135) -lt 0.002 -and $vl::Ease(0.0, 1.0, 100.0, 0.1, 0.1) -le 1.0) ("{0:F3} / {1:F3}" -f $on, $off)
Check "vehicle lights: the beam's cone: a car ahead, one coming on a wide road, not one on a bridge, off to the side or behind" `
    ($vl::InBeam(80.0, 0.5, 0.0) -and $vl::InBeam(100.0, -12.0, 1.0) -and -not $vl::InBeam(80.0, 0.0, 12.0) -and -not $vl::InBeam(30.0, 15.0, 0.0) -and -not $vl::InBeam(-5.0, 0.0, 0.0) -and -not $vl::InBeam(200.0, 0.0, 0.0)) "as expected"
Check "vehicle lights: the strength runs from the tail's to the brake's" ([Math]::Abs($vl::TailStrength(0.3, 1.5, 0.5) - 0.9) -lt 1e-9 -and $vl::TailStrength(0.3, 1.5, 2.0) -eq 1.5) "0.9 half way"

# ---- Night light colour (the row NightColour, 2026-11-19; no look sets it since Cinematic's night became Natural's) ----
# 0 is the old code exactly (the frame dumped field by field before and after the change matched to
# the last bit); here: its colour only, the levels kept; the day untouched; the sky's readers on the
# night's own colours; a downtown roof on screen at 100% within 0.03 a channel of the reference's unlit roof.
$lfType = $frameType
$nightTint0 = $lfType::NightTint($lfType::NightSkyColour, 0.0)
Check "night colour: at 0 the floor's colour is its own" ([Math]::Abs($nightTint0.R - $lfType::NightSkyColour.R) -lt 1e-15 -and [Math]::Abs($nightTint0.B - $lfType::NightSkyColour.B) -lt 1e-15) (Show $nightTint0)
$v = $lfType::NightViolet
Check "night colour: the violet's green is its lowest channel, luminance 1" ($v.G -lt $v.R -and $v.G -lt $v.B -and [Math]::Abs($v.Luminance - 1) -lt 1e-12) (Show $v)
$gameLightType = $asm.GetType('RealLight.Lighting.GameLight', $true); $indepType = $asm.GetType('RealLight.Lighting.Independence', $true)
$inputs = $indepType::Inputs(39.0, 0.0)
$lo = 0.0; $hi = 12.0; for ($k = 0; $k -lt 60; $k++) { $mid = 0.5 * ($lo + $hi); if ($gameLightType::Compute($inputs, $mid).SunElevation -lt -18.0) { $lo = $mid } else { $hi = $mid } }
$moonLevel = $gameLightType::Compute($inputs, $lo).MoonLinear($false) * [Math]::Sin(20.0 * [Math]::PI / 180)
$worstLevel = 0.0; $dayDiff = 0.0; $skyDiff = 0.0; $triDiff = 0.0; $triSame = 0.0; $roofs = @()
foreach ($case in @(@(0.0, 0.0), @(0.8, 0.0), @(0.8, 0.64))) {
    foreach ($h in -18.0, -4.0, -1.0, 30.0) {
        $p0 = [Activator]::CreateInstance($paramsType); $p0.CityShare = $case[0]; $p0.CloudCover = $case[1]
        $p1 = [Activator]::CreateInstance($paramsType); $p1.CityShare = $case[0]; $p1.CloudCover = $case[1]; $p1.NightColour = 1.0
        # By day on the game's scale (the follow scale about x8): on test-light's own (x1) the floor would show at noon.
        if ($h -eq 30.0) { $p0.SunScale = 8.0; $p1.SunScale = 8.0 }
        $f0 = Frame $h $p0; $f1 = Frame $h $p1
        foreach ($pair in @(@($f0.Up, $f1.Up), @($f0.Side, $f1.Side), @($f0.Down, $f1.Down))) { $worstLevel = [Math]::Max($worstLevel, [Math]::Abs($pair[1].Luminance / [Math]::Max(1e-12, $pair[0].Luminance) - 1)) }
        $skyDiff = [Math]::Max($skyDiff, [Math]::Abs($f1.SkyUp.R - $f0.Up.R) + [Math]::Abs($f1.SkyUp.G - $f0.Up.G) + [Math]::Abs($f1.SkyUp.B - $f0.Up.B) +
                                         [Math]::Abs($f1.SkySide.R - $f0.Side.R) + [Math]::Abs($f1.SkySide.G - $f0.Side.G) + [Math]::Abs($f1.SkySide.B - $f0.Side.B))
        foreach ($pair in @(@($f1.SkyAmbientSky, $f0.AmbientSky), @($f1.SkyAmbientEquator, $f0.AmbientEquator), @($f1.SkyAmbientGround, $f0.AmbientGround))) { $triDiff = [Math]::Max($triDiff, [Math]::Abs($pair[0].R - $pair[1].R) + [Math]::Abs($pair[0].G - $pair[1].G) + [Math]::Abs($pair[0].B - $pair[1].B)) }
        foreach ($pair in @(@($f0.SkyAmbientSky, $f0.AmbientSky), @($f0.SkyAmbientEquator, $f0.AmbientEquator), @($f0.SkyAmbientGround, $f0.AmbientGround))) { $triSame = [Math]::Max($triSame, [Math]::Abs($pair[0].R - $pair[1].R) + [Math]::Abs($pair[0].G - $pair[1].G) + [Math]::Abs($pair[0].B - $pair[1].B)) }
        if ($h -eq 30.0) { $dayDiff = [Math]::Max($dayDiff, [Math]::Abs($f1.Up.B - $f0.Up.B) + [Math]::Abs($f1.Side.G - $f0.Side.G)) }
        if ($h -eq -18.0 -and $case[0] -gt 0) {
            $roof = $picType::Apply(($f1.Up + $moonLevel) * 0.15); $s = $roof.R + $roof.G + $roof.B
            $roofs += , @(($roof.R / $s), ($roof.G / $s), ($roof.B / $s), $roof.Luminance)
        }
    }
}
Check "night colour: at 100% every level is what it was (up, side, down; night, dusk, sunset, day)" ($worstLevel -lt 1e-9) ("worst {0:E1}" -f $worstLevel)
Check "night colour: by day (30 deg) nothing moves" ($dayDiff -eq 0.0) ("{0:E1}" -f $dayDiff)
Check "night colour: what draws the sky reads the night's own colours (SkyUp / SkySide at 100% = Up / Side at 0)" ($skyDiff -lt 1e-12) ("{0:E1}" -f $skyDiff)
Check "night colour: the trilight other mods read (Volumetric Weather's rain, spray, fog) at 100% = the trilight at 0; at 0 the same as the surfaces', to the bit" ($triDiff -lt 1e-12 -and $triSame -eq 0.0) ("{0:E1} / {1:E1}" -f $triDiff, $triSame)
$roofOff = 0.0; foreach ($r in $roofs) { $roofOff = [Math]::Max($roofOff, [Math]::Max([Math]::Abs($r[0] - 0.26), [Math]::Max([Math]::Abs($r[1] - 0.19), [Math]::Abs($r[2] - 0.55)))) }
Check "night colour: a downtown roof (15%, the moon on it) on screen at 100%, clear and under 64% cloud, within 0.03 a channel of Cinematic's .26/.19/.55" ($roofOff -lt 0.03) `
    (($roofs | ForEach-Object { "{0:F2}/{1:F2}/{2:F2} Y {3:F3}" -f $_[0], $_[1], $_[2], $_[3] }) -join "; ")

# ---- Dusk and night tone (the row DuskTone, 2026-11-19): the law (the shader: test-tone-shader) ----
$toneType = $asm.GetType('RealLight.Lighting.Tone', $true)
Check "dusk tone: none at 0, none by day (8 deg)" ($toneType::IsIdentity($toneType::GroundTable(-4.0, 0.0)) -and $toneType::IsIdentity($toneType::GroundTable(8.0, 1.0))) "identity"
$targets = @(@(0.0, -6.5, 0.43, 0.32, 0.26), @(0.0, -3.5, 0.39, 0.29, 0.32), @(0.0, -1.0, 0.40, 0.33, 0.27),
             @(-4.0, -6.5, 0.30, 0.29, 0.41), @(-4.0, -3.5, 0.30, 0.29, 0.41), @(-4.0, -1.0, 0.43, 0.33, 0.24), @(-18.0, -1.0, 0.43, 0.31, 0.26))
$worst = 0.0; $yOff = 0.0
foreach ($t in $targets) {
    $y = [Math]::Pow(2.0, $t[1]); $o = $toneType::Apply((Rgb $y $y $y), $toneType::GroundTable($t[0], 1.0)); $s = $o.R + $o.G + $o.B
    $worst = [Math]::Max($worst, [Math]::Max([Math]::Abs($o.R / $s - $t[2]), [Math]::Max([Math]::Abs($o.G / $s - $t[3]), [Math]::Abs($o.B / $s - $t[4]))))
    $yOff = [Math]::Max($yOff, [Math]::Abs($o.Luminance / $y - 1))
}
Check "dusk tone: a grey at the sunset's (0 deg) and the dusk's (-4) dark / mid / high and the night's highlights lands on the reference's colour within 0.006, its luminance kept" `
    ($worst -lt 0.006 -and $yOff -lt 1e-4) ("worst {0:F4}, luminance {1:E1}" -f $worst, $yOff)
$keepLow = 1.0
foreach ($st in -3.5, -2.5, -1.0, 0.0) { $r = 0.0; $g = 0.0; $b = 0.0; $k = 0.0; $toneType::GroundChange($st, -18.0, 1.0, [ref]$r, [ref]$g, [ref]$b, [ref]$k); $keepLow = [Math]::Min($keepLow, 1.0 + $k) }
Check "dusk tone: at night lamp pools, lit windows and coloured lights keep at least 80% of their own tint (the mids up)" ($keepLow -ge 0.8 - 1e-9) ("least {0:F2}" -f $keepLow)
$roofPrev = $roofs[0]; $y = $roofPrev[3]; $in = (Rgb $roofPrev[0] $roofPrev[1] $roofPrev[2]) * ($y / (0.2126 * $roofPrev[0] + 0.7152 * $roofPrev[1] + 0.0722 * $roofPrev[2]))
$o = $toneType::Apply($in, $toneType::GroundTable(-18.0, 1.0)); $s = $o.R + $o.G + $o.B
Check "dusk tone: with Night light colour 100% a downtown roof does not go past Cinematic's violet (green no lower, blue no higher than .19 / .55)" ($o.G / $s -ge 0.19 - 0.005 -and $o.B / $s -le 0.55 + 0.005) ("{0:F2}/{1:F2}/{2:F2}" -f ($o.R / $s), ($o.G / $s), ($o.B / $s))

# ---- Day tone (the row DayTone, Cinematic's, 2026-12-27): the law (the shader: test-tone-shader) ----
Check "day tone: none at 0, none up to 8 degrees (the dusk tone ends at 6), whole from 20, a quarter from 85% cover" `
    ((0..80 | Where-Object { $toneType::DayStrength(1.0, -90 + $_ * 98 / 80.0, 0.0) -ne 0.0 }).Count -eq 0 -and $toneType::DayStrength(0.0, 50.0, 0.0) -eq 0.0 -and $toneType::IsIdentity($toneType::DayTable(0.0)) -and
     $toneType::DayStrength(1.0, 20.0, 0.6) -eq 1.0 -and [Math]::Abs($toneType::DayStrength(1.0, 50.0, 0.85) - 0.25) -lt 1e-9) "0 .. 1, overcast $($toneType::DayStrength(1.0, 50.0, 1.0))"
[void][System.Reflection.Assembly]::LoadFrom((Resolve-Path $Dll).Path)
Add-Type -ReferencedAssemblies (Resolve-Path $Dll).Path -TypeDefinition @'
using System; using RealLight.Lighting;
public static class DayToneTest {
    static double Lin(double c) { c /= 255; return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
    static double Code(double y) { return 255 * (y <= 0.0031308 ? 12.92 * y : 1.055 * Math.Pow(y, 1 / 2.4) - 0.055); }
    public static double[] Grey(double s, double code) { double y = Lin(code); var o = Tone.ApplyDay(new Rgb(y, y, y), Tone.DayTable(s)); return new[] { Code(o.R), Code(o.G), Code(o.B) }; }
    // The least rise of a channel over the 1021 quarter codes of grey.
    public static double Rise(double s) { double w = 9; var t = Tone.DayTable(s); Rgb p = new Rgb(0, 0, 0); for (int i = 1; i <= 1020; i++) { double y = Lin(i / 4.0); var o = Tone.ApplyDay(new Rgb(y, y, y), t); w = Math.Min(w, Math.Min(Code(o.R) - Code(p.R), Math.Min(Code(o.G) - Code(p.G), Code(o.B) - Code(p.B)))); p = o; } return w; }
    // Over a 33^3 grid of colours: the brightest channel past the range, the luminance off, the most a strong colour (purity 0.85 up) moves.
    public static double[] Grid(double s) { double top = 0, lum = 0, strong = 0; var t = Tone.DayTable(s); for (int i = 0; i < 35937; i++) { var c = new Rgb(Lin(i % 33 * 255 / 32.0), Lin(i / 33 % 33 * 255 / 32.0), Lin(i / 1089 * 255 / 32.0)); var o = Tone.ApplyDay(c, t); double m = Math.Max(c.R, Math.Max(c.G, c.B)), l = Math.Min(c.R, Math.Min(c.G, c.B)); top = Math.Max(top, Math.Max(o.R, Math.Max(o.G, o.B))); if (c.Luminance > 1e-4) lum = Math.Max(lum, Math.Abs(o.Luminance / c.Luminance - 1)); if (m > 0 && (m - l) / m >= 0.85) strong = Math.Max(strong, Math.Abs(o.R - c.R) + Math.Abs(o.G - c.G) + Math.Abs(o.B - c.B)); } return new[] { top, lum, strong }; }
}
'@
$gl = @(64, 128, 180, 210, 240, 255 | ForEach-Object { $q = [DayToneTest]::Grey(1.0, $_); "{0} -> {1:F0}/{2:F0}/{3:F0}" -f $_, $q[0], $q[1], $q[2] })
$g64 = [DayToneTest]::Grey(1.0, 64); $g210 = [DayToneTest]::Grey(1.0, 210); $g255 = [DayToneTest]::Grey(1.0, 255)
Check "day tone: a dark midtone turns lavender, a bright one ivory, white stays white" ($g64[2] - $g64[1] -gt 4 -and $g64[2] -gt $g64[0] -and $g210[0] - $g210[2] -gt 6 -and [Math]::Abs($g255[0] - $g255[2]) -lt 0.01) ($gl -join ", ")
Check "day tone: every channel of a grey rises with it, at 100% and at 200%" ([DayToneTest]::Rise(1.0) -gt 0 -and [DayToneTest]::Rise(2.0) -gt 0) ("{0:F3} / {1:F3} codes a quarter code at least" -f [DayToneTest]::Rise(1.0), [DayToneTest]::Rise(2.0))
$grid = [DayToneTest]::Grid(1.0); $grid2 = [DayToneTest]::Grid(2.0)
Check "day tone: over 35937 colours nothing leaves the screen's range (half a percent at 200%), luminance kept, strong colours untouched (100% and 200%)" ($grid[0] -le 1.0 -and $grid2[0] -le 1.005 -and $grid[1] -lt 1e-3 -and $grid2[1] -lt 1e-3 -and $grid[2] -lt 1e-9) ("most {0:F4} / {1:F4}, luminance {2:E1} / {3:E1}, strong {4:E1}" -f $grid[0], $grid2[0], $grid[1], $grid2[1], $grid[2])

# ---- the violet night sky (NightSky, 2026-11-19; a look, the Cinematic look's until its night became Natural's) ----

$nsType = $asm.GetType('RealLight.Lighting.NightSky', $true)
$nsChainType = $asm.GetType('RealLight.Lighting.NightSky+Chain', $true)
$nsKnotsType = $asm.GetType('RealLight.Lighting.NightSky+Knots', $true)
$nsTone = $asm.GetType('RealLight.Lighting.Tone', $true)
$nsPic = $asm.GetType('RealLight.Lighting.Picture', $true)
$nsSky = $asm.GetType('RealLight.Lighting.RealSky', $true)
$nsGameTm = $asm.GetType('RealLight.Lighting.GameTonemap', $true)::Author
function NsChain([double]$bypass, [double]$air, $table) {
    $c = [Activator]::CreateInstance($nsChainType)
    $c.Bypass = $bypass; $c.Air = $air; $c.Game = $nsGameTm; $c.Tone = $table
    return $c
}
function NsTable([double]$h) {
    $tb = $nsTone::Table($h, 0.45, 0.45)
    if ($nsTone::IsIdentity($tb)) { return $null }
    return , $tb
}
$nsKnotNames = 'Horizon', 'Mid', 'High'
$nsTargets = @{ Horizon = $nsType::Target($nsType::HorizonY, $nsType::HorizonShare, 1.0); Mid = $nsType::Target($nsType::MidY, $nsType::MidShare, 1.0); High = $nsType::Target($nsType::HighY, $nsType::HighShare, 1.0) }

# The solve: each knot on screen within 1e-4 (relative, per channel) through every state of the chain.
$nsWorst = 0.0; $nsCases = 0
foreach ($w in 0.0, 0.5, 1.0) { foreach ($a in 0.0, 0.24, 0.96) { foreach ($th in -1.0, -3.0, -6.0) {
    $ch = NsChain $w $a (NsTable $th)
    $k = $nsType::Solve(1.0, $ch, [Activator]::CreateInstance($nsKnotsType))
    foreach ($n in $nsKnotNames) {
        $o = $nsType::Shown($k.$n, $ch); $tg = $nsTargets[$n]
        $nsWorst = [Math]::Max($nsWorst, [Math]::Max([Math]::Abs($o.R / $tg.R - 1), [Math]::Max([Math]::Abs($o.G / $tg.G - 1), [Math]::Abs($o.B / $tg.B - 1))))
    }
    $nsCases++
}}}
Check "night sky: the three knots solved back through the night air (0 / 24 / 96%), the curves (the game's 0 / 50 / 100% on the sky) and the tone (-1 / -3 / -6 deg) land on the reference's on screen within 1e-4" `
    ($nsWorst -lt 1e-4 -and $nsCases -eq 27) ("{0} chains, worst {1:E2}" -f $nsCases, $nsWorst)
$ch = NsChain 0.0 0.24 $null
$k1 = $nsType::Solve(1.0, $ch, [Activator]::CreateInstance($nsKnotsType)); $k2 = $nsType::Solve(2.0, $ch, [Activator]::CreateInstance($nsKnotsType))
$o1 = $nsType::Shown($k1.Mid, $ch); $o2 = $nsType::Shown($k2.Mid, $ch)
Check "night sky: the level multiplies the knots' luminance on screen, their colour kept (x2: 30 deg Y 0.32)" ([Math]::Abs($o2.Luminance / $o1.Luminance - 2) -lt 1e-3 -and [Math]::Abs($o2.R / $o2.Luminance - $o1.R / $o1.Luminance) -lt 1e-3) `
    ("x1 {0:F4}, x2 {1:F4}" -f $o1.Luminance, $o2.Luminance)
"night sky: scene knots at night (picture, night air 24%): horizon {0} / 30 deg {1} / zenith {2}" -f (Show $k1.Horizon), (Show $k1.Mid), (Show $k1.High) | Write-Host
# The blue hour's colours (BlueHour, 2026-11-19: the author's reference picture just after sunset): the same solve, the same bound.
$bc = $nsType::BlueHourColours
$bhTargets = @{ Horizon = $nsType::Target($bc.HorizonY, $bc.HorizonShare, 1.0); Mid = $nsType::Target($bc.MidY, $bc.MidShare, 1.0); High = $nsType::Target($bc.HighY, $bc.HighShare, 1.0) }
$bhWorst = 0.0; $bhCases = 0
foreach ($w in 0.0, 0.5, 1.0) { foreach ($a in 0.0, 0.24, 0.96) { foreach ($th in -1.0, -3.0, -6.0) {
    $ch = NsChain $w $a (NsTable $th)
    $k = $nsType::Solve(1.0, $ch, [Activator]::CreateInstance($nsKnotsType), $bc)
    foreach ($kn in $nsKnotNames) {
        $o = $nsType::Shown($k.$kn, $ch); $tg = $bhTargets[$kn]
        $bhWorst = [Math]::Max($bhWorst, [Math]::Max([Math]::Abs($o.R / $tg.R - 1), [Math]::Max([Math]::Abs($o.G / $tg.G - 1), [Math]::Abs($o.B / $tg.B - 1))))
    }
    $bhCases++
}}}
Check "blue hour sky: its three knots land on the picture's on screen within 1e-4 through the same 27 chains" ($bhWorst -lt 1e-4 -and $bhCases -eq 27) ("{0} chains, worst {1:E2}" -f $bhCases, $bhWorst)
$kn0 = $nsType::Solve(1.0, (NsChain 0.0 0.24 $null), [Activator]::CreateInstance($nsKnotsType)); $kn1 = $nsType::Solve(1.0, (NsChain 0.0 0.24 $null), [Activator]::CreateInstance($nsKnotsType), $nsType::NightColours)
Check "night sky: Solve without colours is the night's colours, to the bit" ($kn0.Horizon.R -eq $kn1.Horizon.R -and $kn0.Mid.G -eq $kn1.Mid.G -and $kn0.High.B -eq $kn1.High.B) (Show $kn0.Mid)

# The gate, NightSky 0 and the floor.
Check "night sky: the gate is 0 with the sun at or over the horizon, whole from -1 deg, in between under 1" `
    ($nsType::Gate(0.0) -eq 0.0 -and $nsType::Gate(5.0) -eq 0.0 -and $nsType::Gate(-1.0) -eq 1.0 -and $nsType::Gate(-18.0) -eq 1.0 -and $nsType::Gate(-0.5) -gt 0.0 -and $nsType::Gate(-0.5) -lt 1.0) `
    ("0: {0}, -0.5: {1:F3}, -1: {2}" -f $nsType::Gate(0.0), $nsType::Gate(-0.5), $nsType::Gate(-1.0))
$offAll = $true
foreach ($h in 10.0, 0.0, -0.5, -3.0, -12.0, -40.0) { foreach ($sk in $true, $false) { foreach ($pc in $true, $false) { if ($nsType::Wanted(0.0, $h, $sk, $pc)) { $offAll = $false } } } }
$upAll = $true; foreach ($h in 0.0, 0.001, 30.0) { if ($nsType::Wanted(1.0, $h, $true, $true)) { $upAll = $false } }
Check "night sky: at level 0 never wanted (nothing attached, no cloud light raised); at level 1 not with the sun up, nor without Light and Shade's sky or picture" `
    ($offAll -and $upAll -and $nsType::Wanted(1.0, -0.01, $true, $true) -and -not $nsType::Wanted(1.0, -5.0, $false, $true) -and -not $nsType::Wanted(1.0, -5.0, $true, $false)) ""
$z = $nsType::Target($nsType::MidY, $nsType::MidShare, 0.0)
Check "night sky: level 0 = no target at all" ($z.R -eq 0.0 -and $z.G -eq 0.0 -and $z.B -eq 0.0) ""
$g = $k1.Mid
$add1 = $nsType::Added($g, $g.Luminance * 1.2, 1.0); $add2 = $nsType::Added($g, $g.Luminance * 0.4, 1.0); $add3 = $nsType::Added($g, 0.0, 0.5)
Check "night sky: the floor adds nothing over a brighter model sky, brings a darker one up to the glow's luminance, half of it at gate 50%" `
    ($add1.R -eq 0.0 -and $add1.G -eq 0.0 -and $add1.B -eq 0.0 -and [Math]::Abs($add2.Luminance + 0.4 * $g.Luminance - $g.Luminance) -lt 1e-9 -and [Math]::Abs($add3.Luminance - 0.5 * $g.Luminance) -lt 1e-9) ""
Check "night sky: the cloud light for Volumetric Weather is raised to 1.3 while drawn (its painting off: 1 + RealLightPaintFade 0.3), never lowered" `
    ($nsType::CloudLight(1.0) -eq 1.3 -and $nsType::CloudLight(3.2) -eq 3.2 -and $nsType::CloudLightFloor -eq 1.3) ""
$above = $nsType::At($k1, 1e-6); $below = $nsType::At($k1, -1e-6); $gone = $nsType::At($k1, -$nsType::BelowFade); $half = $nsType::At($k1, -0.5 * $nsType::BelowFade)
Check "night sky: continuous at the horizon, faded out by ~8 deg below it (no line where it stops), the horizon's colour all the way down" `
    ([Math]::Abs($above.Luminance / $below.Luminance - 1) -lt 1e-4 -and $gone.Luminance -eq 0.0 -and [Math]::Abs($half.Luminance / $k1.Horizon.Luminance - 0.5) -lt 1e-6 -and [Math]::Abs($half.R / $half.Luminance - $k1.Horizon.R / $k1.Horizon.Luminance) -lt 1e-9) `
    ("+0: {0:F5}, -0: {1:F5}, half way {2:F4}" -f $above.Luminance, $below.Luminance, $half.Luminance)

# The sweep: the sky on screen from sun 0 to -18 in 0.1 deg steps, seven directions, with the real sky's
# own twilight under it as the mod draws it (one atmosphere's tables when built, else Hosek-Wilkie's), its
# weight, the curves' hand-over, the night air (200%, clear: what the Cinematic look set when it carried the sky) and the tone -- and the glow's floor
# over it. No dip and rise again over 0.3 stop; no step over 0.1 stop between two 0.1-deg steps.
$nsTables = Join-Path $env:LOCALAPPDATA 'RealLight bench\sky-tables\default'
$nsAtmo = $null
if (Test-Path (Join-Path $nsTables 'atmo-Scattering.bin')) {
    function NsFloats([string]$path) { $bytes = [IO.File]::ReadAllBytes($path); $fl = New-Object float[] ($bytes.Length / 4); [Buffer]::BlockCopy($bytes, 0, $fl, 0, $bytes.Length); return , $fl }
    $nsAtmoType = $asm.GetType('RealLight.Lighting.Atmosphere', $true); $nsAtmoSkyType = $asm.GetType('RealLight.Lighting.AtmosphereSky', $true)
    $nsModel = $nsAtmoType::Build(100.0, $nsSky::SkyHaze, 0.15)
    [float[]]$t1 = NsFloats (Join-Path $nsTables 'atmo-Transmittance.bin'); [float[]]$t2 = NsFloats (Join-Path $nsTables 'atmo-Scattering.bin')
    [float[]]$t3 = NsFloats (Join-Path $nsTables 'atmo-SingleMie.bin'); [float[]]$t4 = NsFloats (Join-Path $nsTables 'atmo-Irradiance.bin')
    $nsAtmo = $nsAtmoSkyType.GetConstructors()[0].Invoke(@($nsModel, $t1, $t2, $t3, $t4))
}
$nsDay = $tableType::Build(100.0, 0.15)
$nsBright = 8.0   # LightFrame.RealSkyBrightness below 10 deg: the exposure (1) x the follow scale held at its 10-deg value, 8 (docs\inzoi\sky-colours.txt)
$nsDirs = @(@('zenith', 90.0, 0.0), @('45 up toward', 45.0, 0.0), @('30 up toward', 30.0, 0.0), @('30 up away', 30.0, 180.0), @('horizon toward', 0.0, 0.0), @('horizon across', 0.0, 90.0), @('horizon away', 0.0, 180.0))
function NsDir([double]$el, [double]$az) { $e = $el * [Math]::PI / 180; $q = $az * [Math]::PI / 180; return [double[]]@(([Math]::Cos($e) * [Math]::Cos($q)), [Math]::Sin($e), ([Math]::Cos($e) * [Math]::Sin($q))) }
$nsSeries = @{}; foreach ($dd in $nsDirs) { $nsSeries[$dd[0]] = New-Object System.Collections.Generic.List[double]; $nsSeries[$dd[0] + ' model'] = New-Object System.Collections.Generic.List[double] }
$nsLast = [Activator]::CreateInstance($nsKnotsType)
$nsRows = @{}
for ($i = 0; $i -le 180; $i++) {
    $h = -0.1 * $i
    $wt = $nsSky::Weight($h, $true, $nsAtmo -ne $null)
    $nAir = [Math]::Max(0.0, [Math]::Min(1.0, (-2.0 - $h) / 8.0)); $nAir = $nAir * $nAir * (3.0 - 2.0 * $nAir)
    $ch = NsChain $wt (0.12 * $nAir * 2.0) (NsTable $h)
    $nsLast = $nsType::Solve(1.0, $ch, $nsLast)
    $gate = $nsType::Gate($h)
    $sun = NsDir $h 0.0
    $rs = $null
    if ($wt -gt 0.0) {
        $rs = if ($nsAtmo -ne $null) { $nsSky::FromAtmosphere($nsAtmo, $h, $nsDay.WhiteXyz, 0.0) } else { $nsSky::Build($h, $nsSky::TurbidityFor(100.0, $nsSky::SkyHaze), 0.15, $nsDay.WhiteXyz, ($frameType::Compute($nsDay, [Activator]::CreateInstance($paramsType), [Math]::Sin($h * [Math]::PI / 180), (Rgb 0.0036 0.0036 0.0036), 1.413)).ClearSkyLight) }
    }
    foreach ($dd in $nsDirs) {
        $d = NsDir $dd[1] $dd[2]
        $model = Rgb 0.0 0.0 0.0
        if ($rs -ne $null) { $model = $rs.ColourAt($d, $sun, [Math]::Max(0.0, $d[1])) * ($nsBright * $wt) }
        $glow = $nsType::At($nsLast, $d[1])
        $total = $model + $nsType::Added($glow, $model.Luminance, $gate)
        $shown = $nsType::Shown($total, $ch).Luminance
        $nsSeries[$dd[0]].Add($shown)
        $nsSeries[$dd[0] + ' model'].Add($nsType::Shown($model, $ch).Luminance)
    }
}
$nsDip = 0.0; $nsStep = 0.0; $nsGateStep = 0.0; $nsDipAt = ''
foreach ($dd in $nsDirs) {
    $s = $nsSeries[$dd[0]]; $n = $s.Count
    $pre = New-Object double[] $n; $suf = New-Object double[] $n
    $m = 0.0; for ($q = 0; $q -lt $n; $q++) { $m = [Math]::Max($m, $s[$q]); $pre[$q] = $m }
    $m = 0.0; for ($q = $n - 1; $q -ge 0; $q--) { $m = [Math]::Max($m, $s[$q]); $suf[$q] = $m }
    for ($q = 0; $q -lt $n; $q++) {
        $v = [Math]::Max($s[$q], 1e-9)
        $dip = [Math]::Min([Math]::Log($pre[$q] / $v, 2), [Math]::Log($suf[$q] / $v, 2))
        if ($dip -gt $nsDip) { $nsDip = $dip; $nsDipAt = "{0} at {1:F1} deg" -f $dd[0], (-0.1 * $q) }
        if ($q -gt 0) { $st = [Math]::Abs([Math]::Log([Math]::Max($s[$q], 1e-9) / [Math]::Max($s[$q - 1], 1e-9), 2)); if ($q -gt 10) { $nsStep = [Math]::Max($nsStep, $st) } else { $nsGateStep = [Math]::Max($nsGateStep, $st) } }
    }
}
Check ("night sky: sun 0 to -18 in 0.1 deg steps, 7 directions ({0}): no dip and rise again over 0.3 stop; from -1 deg (the gate whole) no step over 0.1 stop" -f $(if ($nsAtmo -ne $null) { "one atmosphere's twilight" } else { "Hosek-Wilkie's sky: one atmosphere's tables not built" })) `
    ($nsDip -lt 0.3 -and $nsStep -lt 0.1) ("deepest dip {0:F3} stop ({1}), largest step {2:F3} stop from -1 deg; in the gate (0..-1) {3:F3} stop a 0.1 deg" -f $nsDip, $nsDipAt, $nsStep, $nsGateStep)
Write-Host "night sky on screen (Y; in brackets the model alone):"
Write-Host ("  {0,-6} " -f 'sun') -NoNewline; foreach ($dd in $nsDirs) { Write-Host ("{0,-22}" -f $dd[0]) -NoNewline }; Write-Host ""
foreach ($hs in 0.0, -0.5, -1.0, -2.0, -3.0, -4.0, -6.0, -9.0, -10.5, -12.0, -18.0) {
    $q = [int][Math]::Round(-$hs * 10)
    Write-Host ("  {0,-6} " -f $hs) -NoNewline
    foreach ($dd in $nsDirs) { Write-Host ("{0,-22}" -f ("{0:F3} ({1:F3})" -f $nsSeries[$dd[0]][$q], $nsSeries[$dd[0] + ' model'][$q])) -NoNewline }
    Write-Host ""
}
$nightOk = $true
foreach ($pair in @(@('zenith', 0.11), @('30 up toward', 0.16), @('30 up away', 0.16), @('horizon toward', 0.19), @('horizon away', 0.19))) {
    foreach ($q in 60, 105, 120, 180) { if ([Math]::Abs($nsSeries[$pair[0]][$q] / $pair[1] - 1) -gt 0.01) { $nightOk = $false } }
}
Check "night sky: from -6 deg down (the curves' hand-over at -9..-12 included) Cinematic's 0.11 / 0.16 / 0.19 on screen within 1%" $nightOk ""

# A road headlight told from every other vehicle light by its leak (LampScale.Marked, 2026-12-28; Lamps.shader's test of it), with other
# mods' halos given the leak + 2 they always were: Volumetric Weather's multiply their light by it.
$scale = $asm.GetType('RealLight.Lighting.LampScale', $true)
$marked = $scale.GetMethod('Marked', [Reflection.BindingFlags]'Static,NonPublic,Public')
$isRoad = { param([single]$leak) $s = [double]$leak * 1024.0; $s -= [Math]::Floor($s); $leak -ge 1.5 -and $leak -lt 3.5 -and $s -gt 0.125 -and $s -lt 0.375 }
$wrong = 0; $most = 0.0
for ($k = 0; $k -le 4000; $k++) {
    $leak = [single]($k / 4000.0)
    $head = [single]$marked.Invoke($null, @($leak, $true)); $other = [single]$marked.Invoke($null, @($leak, $false))
    if (-not (& $isRoad $head) -or (& $isRoad $other)) { $wrong++ }
    $most = [Math]::Max($most, [Math]::Max([Math]::Abs($head - $leak - 2.0), [Math]::Abs($other - $leak - 2.0)))
}
Check "a road headlight is told from any other vehicle light at every leak, a tail light is neither, and other mods' halos still read the leak + 2" ($wrong -eq 0 -and $most -lt 0.001 -and -not (& $isRoad ([single]4.0))) ("{0} wrong of 4001, {1:E1} off at the most" -f $wrong, $most)
# ---- Cinematic's wall wash (2026-11-19, Lamps.Wash; Settings.LightStyle) -----------------------------------------
Write-Host ""
$lampsT = $asm.GetType('RealLight.Lighting.Lamps', $true)
# The three copies of the law: Lamps.cs's constants, Lamps.shader's RL_WASH_*, Light Maker's LightCommon.cginc LM_WASH_*;
# and the two shader functions, word for word once their prefixes are the same.
$inv = [Globalization.CultureInfo]::InvariantCulture
$shaderPath = Join-Path $PSScriptRoot "..\UnityProject\Assets\RealLight\Lamps.shader"
$lmPath = Join-Path $PSScriptRoot "..\..\LightMaker\UnityProject\Assets\LightMaker\LightCommon.cginc"
$shaderText = [IO.File]::ReadAllText($shaderPath)
$names = @{ F = 'WashF'; Q = 'WashQ'; B = 'WashB'; LEVEL = 'WashLevel'; REACH = 'WashReach'; NARROW = 'WashNarrow' }
function Defines([string]$text, [string]$prefix) {
    $d = @{}
    foreach ($m in [regex]::Matches($text, "#define\s+$prefix(\w+)\s+([0-9.]+)")) { $d[$m.Groups[1].Value] = [double]::Parse($m.Groups[2].Value, $inv) }
    return $d
}
function WashBody([string]$text, [string]$fn, [string]$prefix) {
    $i = $text.IndexOf("float $fn("); if ($i -lt 0) { return "" }
    $j = $text.IndexOf("return (g > 0.0", $i); $k = $text.IndexOf("}", $j)
    return ([regex]::Replace($text.Substring($i, $k + 1 - $i).Replace($fn, 'WASH').Replace($prefix, 'K_'), '\s+', ' '))
}
$rl = Defines $shaderText 'RL_WASH_'
$bad = @()
foreach ($k in $names.Keys) {
    $cs = [double]$lampsT.GetField($names[$k]).GetRawConstantValue()
    if (-not $rl.ContainsKey($k) -or [Math]::Abs($rl[$k] - $cs) -gt 1e-8) { $bad += "RL_WASH_$k $($rl[$k]) vs Lamps.$($names[$k]) $cs" }
}
if (Test-Path $lmPath) {
    $lmText = [IO.File]::ReadAllText($lmPath)
    $lm = Defines $lmText 'LM_WASH_'
    foreach ($k in $names.Keys) {
        $cs = [double]$lampsT.GetField($names[$k]).GetRawConstantValue()
        if (-not $lm.ContainsKey($k) -or [Math]::Abs($lm[$k] - $cs) -gt 1e-8) { $bad += "LM_WASH_$k $($lm[$k]) vs Lamps.$($names[$k]) $cs" }
    }
    $same = (WashBody $shaderText 'RLWash' 'RL_WASH_') -eq (WashBody $lmText 'LMWash' 'LM_WASH_') -and (WashBody $shaderText 'RLWash' 'RL_WASH_').Length -gt 300
    Check "the wash: Lamps.cs, Lamps.shader and Light Maker's LightCommon.cginc hold the same six constants, the two shader functions the same text" ($bad.Count -eq 0 -and $same) ("{0}; functions alike {1}" -f ($(if ($bad.Count) { $bad -join '; ' } else { 'constants agree' })), $same)
} else {
    Check "the wash: Lamps.cs and Lamps.shader hold the same six constants (Light Maker not beside this repo: its copy not read)" ($bad.Count -eq 0) ($bad -join '; ')
}

$washF = [double]$lampsT.GetField('WashF').GetRawConstantValue()
$src = [double]$lampsT.GetField('Source').GetRawConstantValue()
$gainL = $lampsT::Gain($src)
# today's cone light on a receiver (beam 1, the falloff's shape and window at Lamp reach 2), and the style's
function TodayAt([double]$x, [double]$ndl) { return $lampsT::FalloffReach($x, $src, 2.0) * $ndl }
function WashAt([double]$x, [double]$ndl, [double]$ny, [double]$s) { return $lampsT::Wash((TodayAt $x $ndl), $gainL, $x * $x, ($x / 2.0) * ($x / 2.0), $ndl, $ny, $s, $src) }
$zero = 0; $dimmer = 0; $ground = 0; $facing = 0; $n = 0
foreach ($x in 0.02, 0.1, 0.3, 0.6, 1.0, 1.5, 1.9, 2.2, 2.6, 2.95) {
    foreach ($ndl in 0.0, 0.001, 0.01, 0.05, 0.1, 0.2, 0.3, 0.45, 0.6, 0.8, 1.0) {
        foreach ($ny in 0.0, 0.3, 0.5, 0.65, 0.8, 1.0) {
            $t = TodayAt $x $ndl
            foreach ($s in 0.0, 0.25, 0.5, 1.0) {
                $w = WashAt $x $ndl $ny $s; $n++
                if ($s -eq 0.0 -and $w -ne $t) { $zero++ }
                if ($w -lt $t) { $dimmer++ }
                if ($s -gt 0 -and $ny -ge 0.8 -and $w -ne $t) { $ground++ }
                if ($s -gt 0 -and $ndl -ge 2 * $washF -and $w -ne $t) { $facing++ }
            }
        }
    }
}
Check "the wash: at style 0 exactly today's light, never dimmer at any style, level ground (|n.y| >= 0.8) and walls a lamp faces (N.L >= 0.6) exactly today's ($n cases over distance, N.L, |n.y|, style)" `
    ($zero -eq 0 -and $dimmer -eq 0 -and $ground -eq 0 -and $facing -eq 0) ("{0} off at style 0, {1} dimmer, {2} ground moved, {3} facing walls moved" -f $zero, $dimmer, $ground, $facing)
Check "the wash takes narrow spots only: a 40-degree spot yes; a 75-degree street light, a point lamp, a vehicle's 40-degree spot no" `
    ($lampsT::WashTakes([Math]::Cos(40 * [Math]::PI / 180), $false) -and -not $lampsT::WashTakes([Math]::Cos(75 * [Math]::PI / 180), $false) -and
     -not $lampsT::WashTakes(-100000.0, $false) -and -not $lampsT::WashTakes([Math]::Cos(40 * [Math]::PI / 180), $true)) ""
# The fin (docs\cinematic\lights.md section 2): the game's Flood Light Short (half 40, range 10, intensity 8, leak 0.5) under the
# default rows (brightness 65%, reach 2, Spot edge 80%, spill kept 25%), 0.3 m off a wall of albedo 0.5, aimed down it,
# through Light and Shade's picture over a wall of Y .02: its shape against its own 1 m value, the reference's fin 1 .565 / .282 / .141.
$picT = $asm.GetType('RealLight.Lighting.Picture', $true)
function ShownY([double]$e) { $o = New-Object double[] 3; $picT::Apply($e, $e, $e, $o); return 0.2126 * $o[0] + 0.7152 * $o[1] + 0.0722 * $o[2] }
$lo = -30.0; $hi = 10.0; for ($i = 0; $i -lt 80; $i++) { $m = 0.5 * ($lo + $hi); if ((ShownY ([Math]::Pow(2, $m))) -lt 0.02) { $lo = $m } else { $hi = $m } }; $bgS = [Math]::Pow(2, 0.5 * ($lo + $hi))
$cosO = [Math]::Cos(40 * [Math]::PI / 180); $innerC = $lampsT::InnerCos($cosO, 0.8); $bgain = $lampsT::BeamGain($cosO, $innerC)
function Fin([double]$d, [double]$s) {
    $dd = [Math]::Sqrt($d * $d + 0.09); $x = $dd / 10.0; $ndl = 0.3 / $dd; $cosA = $d / $dd
    $t = [Math]::Max(0.0, [Math]::Min(1.0, ($cosA - $cosO) / ($innerC - $cosO))); $shape = $t * $t * (3 - 2 * $t)
    $inBeam = $shape * $bgain + $shape * 0.75 * 0.5
    $u = (1.0 + $cosA) / 2.0; $round = $u * $u * (3 - 2 * $u) * 0.25 * 0.5
    $fall = $lampsT::FalloffReach($x, $src, 2.0)
    $cone = $inBeam * $fall * $ndl
    if ($s -gt 0) { $cone = $lampsT::Wash($cone, $inBeam * $gainL, $x * $x, ($x / 2.0) * ($x / 2.0), $ndl, 0.0, $s, $src) }
    return 8.0 * 0.65 * ($cone + $round * $fall * $ndl)
}
$one = (ShownY (0.5 * (Fin 1 1.0) + $bgS)) - 0.02
$finShape = @{}; foreach ($d in 4, 7, 13, 19, 31) { $finShape[$d] = ((ShownY (0.5 * (Fin $d 1.0) + $bgS)) - 0.02) / $one }
$today4 = ((ShownY (0.5 * (Fin 4 0.0) + $bgS)) - 0.02) / ((ShownY (0.5 * (Fin 1 0.0) + $bgS)) - 0.02)
Check "the wash: the fin's shape on screen within 20% of the reference's fin 1 at 4, 7 and 13 m (.565 / .282 / .141 of its 1 m value)" `
    ([Math]::Abs($finShape[4] / 0.565 - 1) -le 0.2 -and [Math]::Abs($finShape[7] / 0.282 - 1) -le 0.2 -and [Math]::Abs($finShape[13] / 0.141 - 1) -le 0.2) `
    ("4 m {0:F3}, 7 m {1:F3}, 13 m {2:F3}; 19 m {3:F3} (the reference .074), 31 m {4:F3} (the reference .027, past the 30 m window); today 4 m {5:F3}" -f $finShape[4], $finShape[7], $finShape[13], $finShape[19], $finShape[31], $today4)

# ---- Cinematic's sky (2026-11-20, Lighting/SkyStyle.cs; Settings.SkyStyle, the Cinematic look's alone) ----------------------
# The twilight grade on the sky DRAWN (RealSky.cginc's RLSkyStyled), the purple light, the navy night base (Sky pass 5).
$ssType = $asm.GetType('RealLight.Lighting.SkyStyle', $true)
$ssValuesType = $asm.GetType('RealLight.Lighting.SkyStyle+Values', $true)
$ssShaders = Join-Path $PSScriptRoot '..\UnityProject\Assets\RealLight'
$ssCginc = Get-Content (Join-Path $ssShaders 'RealSky.cginc') -Raw
$ssSkyShader = Get-Content (Join-Path $ssShaders 'Sky.shader') -Raw
$ssLight = Get-Content (Join-Path $ssShaders 'SkyLight.cginc') -Raw
$ssInv = [Globalization.CultureInfo]::InvariantCulture

# The shader's constants are the C# ones.
$mt = [regex]::Match($ssCginc, '#define RL_STYLE_TINT float3\(([0-9.]+), ([0-9.]+), ([0-9.]+)\)')
$mf = [regex]::Match($ssCginc, '#define RL_STYLE_TINT_FROM ([0-9.]+)'); $mu = [regex]::Match($ssCginc, '#define RL_STYLE_TINT_FULL ([0-9.]+)')
$ssTintOk = $mt.Success -and [double]::Parse($mt.Groups[1].Value, $ssInv) -eq $ssType::Tint[0] -and [double]::Parse($mt.Groups[2].Value, $ssInv) -eq $ssType::Tint[1] -and [double]::Parse($mt.Groups[3].Value, $ssInv) -eq $ssType::Tint[2]
$ssFromOk = $mf.Success -and [Math]::Abs([double]::Parse($mf.Groups[1].Value, $ssInv) - [Math]::Sin($ssType::TintFrom * [Math]::PI / 180)) -lt 1e-9
$ssFullOk = $mu.Success -and [Math]::Abs([double]::Parse($mu.Groups[1].Value, $ssInv) - [Math]::Sin($ssType::TintFull * [Math]::PI / 180)) -lt 1e-9
$ssFloorOk = $ssCginc.Contains('max(_RLSkyStyle.y, 1e-6)') -and $ssType::ReferenceFloor -eq 1e-6
$mc0 = [regex]::Match($ssCginc, '#define RL_STYLE_CHROMA_FROM ([0-9.]+)'); $mc1 = [regex]::Match($ssCginc, '#define RL_STYLE_CHROMA_FULL ([0-9.]+)'); $mr = [regex]::Match($ssCginc, '#define RL_STYLE_RAMP ([0-9.]+)')
$ssFloorOk = $ssFloorOk -and $mc0.Success -and [double]::Parse($mc0.Groups[1].Value, $ssInv) -eq $ssType::ChromaFrom -and $mc1.Success -and [double]::Parse($mc1.Groups[1].Value, $ssInv) -eq $ssType::ChromaFull -and
             $mr.Success -and [Math]::Abs([double]::Parse($mr.Groups[1].Value, $ssInv) - [Math]::Sin($ssType::RampTop * [Math]::PI / 180)) -lt 1e-9
$ssGlowOk = $ssSkyShader.Contains(('float k = {0:0.0} / max(y + {1}, {1});' -f $ssType::GlowPath, $ssType::GlowOffset.ToString($ssInv)))
Check "Cinematic's sky: the shaders' constants are SkyStyle's (the purple light's shares, its 3 / 14 deg as sines; the reference's floor; the game's glow path 8 / 0.06)" `
    ($ssTintOk -and $ssFromOk -and $ssFullOk -and $ssFloorOk -and $ssGlowOk) ("tint {0} from {1} full {2} floor {3} glow {4}" -f $ssTintOk, $ssFromOk, $ssFullOk, $ssFloorOk, $ssGlowOk)
# Who reads the graded sky: what is drawn (the sky's pass, the air, below the horizon, the violet floor, the night base's floor)
# and its images (the reflection cube, the sky-light cube Real Glass's water mirrors) through RLSkyColourAt; the moon's day
# term the model's (the moon unchanged); the light (shade, probe, cloud light) never reads the shader's sky.
$ssReaders = $ssCginc.Contains('return RLSkyStyled(RLSkyModelAt(d, cosTheta), d, saturate(cosTheta));') -and $ssLight.Contains('return RLSkyColour(d);') -and
             $ssSkyShader.Contains('RLSkyModelAt(_RLMoonDir.xyz, _RLMoonDir.y)') -and $ssSkyShader.Contains('float3 rgb = RLSkyColour(d);') -and
             (Get-Content (Join-Path $ssShaders 'SkyReflection.shader') -Raw).Contains('RLUnderCloud(RLSkyColourAt(d, height), height)')
Check "Cinematic's sky: the sky drawn and its reflections read the grade (RLSkyColourAt: the sky, the air, below the horizon, the floors, the reflection cube, the water's sky cube); the moon by day the model (RLSkyModelAt)" $ssReaders ""
# Eye level (2026-11-21): the sky below it (Horizon.shader) and the air's colour (Air.shader) carry pass 5's navy floor and
# dome (RLSkyFloorAdded, globals NightBaseOverlay publishes only while drawn and clears on detach); the air's colour keeps
# the sky drawn at its 2-degree lift (RLSkyAirColour; since 2026-11-25 the grade keeps the model's own fall in the last 3 degrees).
$ssHorizonSrc = Get-Content (Join-Path $ssShaders 'Horizon.shader') -Raw; $ssAirSrc = Get-Content (Join-Path $ssShaders 'Air.shader') -Raw
$ssNboSrc = Get-Content (Join-Path $PSScriptRoot '..\RealLight\Lighting\NightBaseOverlay.cs') -Raw
$ssEye = $ssHorizonSrc.Contains('sky += RLSkyFloorAdded(sky, sine, d);') -and $ssAirSrc.Contains('float3 air = RLSkyAirColour(a);') -and
         $ssCginc.Contains('air = RLSkyColourAt(a, a.y);') -and $ssNboSrc.Contains('double share = Attached ?') -and $ssNboSrc.Contains("ClearFloor();`n            Log.Msg(""night base: off")
Check "Cinematic's sky, eye level: below it (Horizon) and the air read pass 5's floor and dome (RLSkyFloorAdded), published only while pass 5 is drawn, cleared when it goes; the air off the grade = RLSkyColourAt as before" $ssEye ""

# Off: the model to the bit.
$ssOffSame = $true
foreach ($cc in @(@(0.3, 0.2, 0.1), @(1e-7, 2e-5, 0.4), @(25.0, 10.0, 1.9), @(0.0, 0.0, 0.0))) {
    $c0 = Rgb $cc[0] $cc[1] $cc[2]
    foreach ($sn in -0.2, 0.0, 0.3, 1.0) {
        $o = $ssType::Styled($c0, [Activator]::CreateInstance($ssValuesType), $sn, 0.5)
        if ($o.R -ne $c0.R -or $o.G -ne $c0.G -or $o.B -ne $c0.B) { $ssOffSame = $false }
    }
}
$ssOffV = $ssType::Compute(0.0, -3.0, 0.2, $true)
Check "Cinematic's sky: strength 0 sets nothing (all four values 0) and the law at those values is the model to the bit" ($ssOffSame -and -not $ssOffV.On -and $ssOffV.W -eq 0 -and $ssOffV.Yref -eq 0 -and $ssOffV.R -eq 0 -and $ssOffV.Tint -eq 0) ""
# The law since 2026-11-25 (the cube on the luminance, the colour's deepening by Y / Yref, the contrast up the sky ramped in
# over the first 3 degrees): docs\cinematic\horizon1125\.
$ssUp = [Math]::Sin(10 * [Math]::PI / 180)
$ssRef = $ssType::Grade((Rgb 0.25 0.25 0.25), 1.0, 0.25, 0.3, $ssUp, [double]::NaN); $ssTwice = $ssType::Grade((Rgb 0.5 0.5 0.5), 1.0, 0.25, 0.3, $ssUp, [double]::NaN)
Check "Cinematic's sky: at w 1 the band (a grey at the reference) lands on R, a grey x2 over it on R x8 (the cube, on the luminance)" `
    ([Math]::Abs($ssRef.R - 0.3) -lt 1e-12 -and [Math]::Abs($ssTwice.Luminance / 0.3 - 8.0) -lt 1e-9) ("{0:F5} / {1:F4}" -f $ssRef.R, ($ssTwice.Luminance / 0.3))
# The colour: as bright as the band (Y / Yref >= ChromaFull) the model's own shares; dark (<= ChromaFrom) the per-channel cube's.
function SsShare3($c) { $t = $c.R + $c.G + $c.B; return @(($c.R / $t), ($c.G / $t), ($c.B / $t)) }
$ssBand = Rgb 0.6 0.28 0.1; $ssBand = $ssBand * (1.2 * 0.25 / $ssBand.Luminance)
$ssBandOut = $ssType::Grade($ssBand, 1.0, 0.25, 0.3, $ssUp, [double]::NaN)
$ssDark = Rgb 0.03 0.04 0.09; $ssDarkOut = $ssType::Grade($ssDark, 1.0, 0.25, 0.3, $ssUp, [double]::NaN)
$ssCube = Rgb ([Math]::Pow(0.03, 3)) ([Math]::Pow(0.04, 3)) ([Math]::Pow(0.09, 3))
$a1 = SsShare3 $ssBandOut; $a2 = SsShare3 $ssBand; $b1 = SsShare3 $ssDarkOut; $b2 = SsShare3 $ssCube; $ssShareMiss = 0.0
foreach ($k in 0..2) { $ssShareMiss = [Math]::Max($ssShareMiss, [Math]::Max([Math]::Abs($a1[$k] - $a2[$k]), [Math]::Abs($b1[$k] - $b2[$k]))) }
Check "Cinematic's sky: a colour as bright as the band (Y / Yref 1.2) keeps the model's shares (no clipped red slab); a dark one (0.3 and under) takes the per-channel cube's" ($ssShareMiss -lt 1e-12) ("{0:E1}" -f $ssShareMiss)
# Eye level: each direction keeps the model's own fall from 3 deg (Ytop) to the line, under the graded value at 3 deg:
# R (Ytop / Yref)^3 x Y / Ytop; from 3 deg up Ytop is not read. Over the ramp, darker than 0.3 x the band: the per-channel
# cube of 2026-11-20 exactly (the upper sky as before).
$ssEye = $ssType::Grade((Rgb 0.1 0.1 0.1), 1.0, 0.25, 0.3, 0.0, 0.2)
$ssTop0 = $ssType::Grade((Rgb 0.1 0.1 0.1), 1.0, 0.25, 0.3, [Math]::Sin(3 * [Math]::PI / 180), 0.2); $ssTop1 = $ssType::Grade((Rgb 0.1 0.1 0.1), 1.0, 0.25, 0.3, [Math]::Sin(3 * [Math]::PI / 180), [double]::NaN)
$ssEyeWant = 0.3 * [Math]::Pow(0.2 / 0.25, 3) * (0.1 / 0.2)
$ssBlue = Rgb 0.02 0.035 0.07; $ssBlueOut = $ssType::Grade($ssBlue, 0.8, 0.25, 0.3, 0.5, [double]::NaN)
$ssBlueK = 0.25 * [Math]::Pow(0.3 / 0.25, 0.8); $ssBlueP = 2.6
$ssBlueMiss = [Math]::Max([Math]::Abs($ssBlueOut.R / ($ssBlueK * [Math]::Pow(0.02 / 0.25, $ssBlueP)) - 1), [Math]::Max([Math]::Abs($ssBlueOut.G / ($ssBlueK * [Math]::Pow(0.035 / 0.25, $ssBlueP)) - 1), [Math]::Abs($ssBlueOut.B / ($ssBlueK * [Math]::Pow(0.07 / 0.25, $ssBlueP)) - 1)))
Check "Cinematic's sky, eye level: the sky at the line = R (Ytop / Yref)^3 x Y / Ytop (the model's own fall from 3 deg); from 3 deg up Ytop not read; the upper sky (darker than 0.3 x the band, w 0.8) the per-channel cube exactly" `
    ([Math]::Abs($ssEye.Luminance / $ssEyeWant - 1) -lt 1e-12 -and $ssTop0.R -eq $ssTop1.R -and $ssBlueMiss -lt 1e-12) `
    ("{0:F5} for {1:F5}; upper sky {2:E1}" -f $ssEye.Luminance, $ssEyeWant, $ssBlueMiss)
$ssT = $ssType::Tinted((Rgb 0.2 0.3 0.6), 1.0)
Check "Cinematic's sky: the purple light keeps the luminance and moves the shares by (1.28, 0.72, 1.0)" `
    ([Math]::Abs($ssT.Luminance - (Rgb 0.2 0.3 0.6).Luminance) -lt 1e-12 -and [Math]::Abs(($ssT.R / $ssT.G) / ((0.2 * 1.28) / (0.3 * 0.72)) - 1) -lt 1e-12) (Show $ssT)

# The pictures (docs\cinematic\match-2026-11-20.md section 1, the probe's numbers): x, y, Y on screen, shares.
$ssPics = @{
  'picture 1 (just after sunset)' = @{ W = 2000; H = 1125; Horizon = 455; Sun = -1.5; BoundY = 0.4; Pts = @(
    @(1650,40,0.0260,0.23,0.16,0.61), @(1650,80,0.0292,0.25,0.16,0.59), @(1650,120,0.0328,0.27,0.17,0.56), @(1650,160,0.0375,0.30,0.18,0.53),
    @(1650,200,0.0433,0.35,0.19,0.46), @(1650,240,0.0506,0.41,0.19,0.40), @(1650,280,0.0590,0.49,0.20,0.31), @(1650,320,0.0661,0.57,0.20,0.22),
    @(1650,360,0.0728,0.68,0.18,0.14), @(1650,400,0.0669,0.78,0.13,0.09),
    @(330,120,0.1070,0.33,0.17,0.50), @(330,160,0.1274,0.36,0.18,0.46), @(330,200,0.1528,0.40,0.19,0.41), @(330,240,0.1835,0.44,0.21,0.35),
    @(330,280,0.2112,0.49,0.23,0.29), @(330,320,0.2442,0.56,0.24,0.20), @(330,360,0.2703,0.65,0.23,0.12), @(330,400,0.2572,0.75,0.18,0.07)) }
  'picture 3 (minutes after sunset)' = @{ W = 2000; H = 1125; Horizon = 745; Sun = -3.0; BoundY = 0.25; Pts = @(
    @(1300,42,0.0119,0.12,0.17,0.71), @(1300,87,0.0133,0.11,0.16,0.72), @(1300,132,0.0152,0.12,0.16,0.72), @(1300,177,0.0173,0.12,0.16,0.72),
    @(1300,222,0.0201,0.12,0.16,0.71), @(1300,267,0.0236,0.13,0.17,0.70), @(1300,312,0.0284,0.14,0.17,0.68), @(1300,357,0.0340,0.16,0.18,0.65),
    @(1300,402,0.0420,0.19,0.19,0.62), @(1300,447,0.0522,0.22,0.20,0.57), @(1300,492,0.0655,0.26,0.22,0.52), @(1300,537,0.0868,0.33,0.24,0.43),
    @(1300,582,0.1151,0.41,0.26,0.33), @(1300,627,0.1433,0.50,0.27,0.23), @(1300,672,0.1698,0.65,0.23,0.12)) }
}
function SsPixelDir([double]$x, [double]$y, $pic, [double]$vfov, [double]$az0) {
    $f = ($pic.H / 2.0) / [Math]::Tan($vfov * [Math]::PI / 360)
    $p = [Math]::Atan(($pic.Horizon - $pic.H / 2.0) / $f)
    $vx = $x - $pic.W / 2.0; $vy = -($y - $pic.H / 2.0); $vz = $f
    $n = [Math]::Sqrt($vx * $vx + $vy * $vy + $vz * $vz); $vx /= $n; $vy /= $n; $vz /= $n
    $wy = $vy * [Math]::Cos($p) + $vz * [Math]::Sin($p); $wz = -$vy * [Math]::Sin($p) + $vz * [Math]::Cos($p)
    return @(([Math]::Asin([Math]::Max(-1.0, [Math]::Min(1.0, $wy))) * 180 / [Math]::PI), ($az0 + [Math]::Atan2($vx, $wz) * 180 / [Math]::PI))
}
function SsShares($c) { $t = $c.R + $c.G + $c.B + 1e-12; return @(($c.R / $t), ($c.G / $t), ($c.B / $t)) }
function SsStops([double]$y) { return [Math]::Log([Math]::Max($y, 1e-9), 2) }
# The sky drawn at the sun's height h along (el, az), scene light: the model x the sky's brightness, styled, x its weight.
$ssSkyCache = @{}
function SsModel([double]$h) {
    if (-not $ssSkyCache.ContainsKey($h)) { $ssSkyCache[$h] = $nsSky::FromAtmosphere($nsAtmo, $h, $nsDay.WhiteXyz, 0.0) }
    return $ssSkyCache[$h]
}
function SsValues([double]$h, [double]$strength) {
    $rs = SsModel $h; $sun = NsDir $h 0.0
    return $ssType::Compute($strength, $h, $ssType::Reference($rs, $sun, $nsBright), $true)
}
function SsDrawn([double]$h, $v, [double[]]$d) {
    $rs = SsModel $h; $sun = NsDir $h 0.0
    return $ssType::Drawn($rs, $d, $sun, $d[1], $nsBright, $v) * $nsSky::Weight($h, $true, $true)
}
if ($nsAtmo -eq $null) {
    Check "Cinematic's sky: the pictures' targets need one atmosphere's tables (run tools\sky-colours.ps1 -Build)" $false "no tables at $nsTables"
} else {
    foreach ($pn in 'picture 3 (minutes after sunset)', 'picture 1 (just after sunset)') {
        $pic = $ssPics[$pn]; $h = $pic.Sun; $v = SsValues $h 1.0; $ch = NsChain ($nsSky::Weight($h, $true, $true)) 0.0 (NsTable $h)
        $best = $null; $bestAny = $null
        foreach ($vfov in 45.0, 50.0, 55.0, 60.0, 65.0, 70.0) { for ($az0 = 0.0; $az0 -le 30.0; $az0 += 2.5) {
            $sy = 0.0; $sc = 0.0
            foreach ($pt in $pic.Pts) {
                $pd = SsPixelDir $pt[0] $pt[1] $pic $vfov $az0
                $o = $nsType::Shown((SsDrawn $h $v (NsDir ([Math]::Max(0.2, $pd[0])) $pd[1])), $ch)
                $dy = (SsStops $o.Luminance) - (SsStops $pt[2]); $sy += $dy * $dy
                $sh = SsShares $o; $sc += ($sh[0] - $pt[3]) * ($sh[0] - $pt[3]) + ($sh[1] - $pt[4]) * ($sh[1] - $pt[4]) + ($sh[2] - $pt[5]) * ($sh[2] - $pt[5])
            }
            $ry = [Math]::Sqrt($sy / $pic.Pts.Count); $rc = [Math]::Sqrt($sc / $pic.Pts.Count); $score = $ry / $pic.BoundY + $rc / 0.06
            $row = @($score, $vfov, $az0, $ry, $rc)
            if ($bestAny -eq $null -or $score -lt $bestAny[0]) { $bestAny = $row }
            if ($ry -le $pic.BoundY -and $rc -le 0.06 -and ($best -eq $null -or $score -lt $best[0])) { $best = $row }
        } }
        $show = if ($best -ne $null) { $best } else { $bestAny }
        Check ("Cinematic's sky: {0} at sun {1} deg through the chain (brightness x8, the game's tonemapper, tone 45 / 45) within {2} stop rms and shares rms 0.06, the lens 45-70 deg and the heading 0-30 deg free" -f $pn, $h, $pic.BoundY) `
            ($best -ne $null) ("vfov {0} heading {1}: Y rms {2:F3} stop, shares rms {3:F3} (w {4:F2}, Yref {5:F4}, R {6:F3}, purple light {7:F2})" -f $show[1], $show[2], $show[3], $show[4], $v.W, $v.Yref, $v.R, $v.Tint)
    }
    # The reflections are images of the sky drawn: Reflection.Along (the reflection cube's law, its shader the same) with the style on.
    $rfType = $asm.GetType('RealLight.Lighting.Reflection', $true)
    $rfH = -1.5; $rfV = SsValues $rfH 1.0; $rfRs = SsModel $rfH; $rfSun = NsDir $rfH 0.0; $rfWorst = 0.0; $rfMoved = 0.0
    foreach ($rfEl in 10.0, 30.0, 70.0) {
        $rfD = NsDir $rfEl 20.0
        $rfGot = $rfType::Along($rfD, $rfRs, $rfSun, $nsBright, 0.0, (Rgb 0 0 0), 1.0, (Rgb 0 0 0), (Rgb 0 0 0), (Rgb 1 1 1), $rfV)
        $rfWant = $ssType::Drawn($rfRs, $rfD, $rfSun, $rfD[1], $nsBright, $rfV)
        $rfOld = $rfType::Along($rfD, $rfRs, $rfSun, $nsBright, 0.0, (Rgb 0 0 0), 1.0, (Rgb 0 0 0), (Rgb 0 0 0), (Rgb 1 1 1))
        $rfWorst = [Math]::Max($rfWorst, [Math]::Abs($rfGot.Luminance / $rfWant.Luminance - 1)); $rfMoved = [Math]::Max($rfMoved, [Math]::Log($rfOld.Luminance / $rfGot.Luminance, 2))
    }
    Check "Cinematic's sky: the reflection cube's sky (Reflection.Along) is the sky drawn, styled (sun -1.5, 10 / 30 / 70 deg up); without the style the model's" ($rfWorst -lt 1e-12) ("worst {0:E1}; the model's would be up to {1:F2} stop brighter" -f $rfWorst, $rfMoved)

    # Looking INTO the sunset (2026-11-25, docs\cinematic\horizon1125\: the plane picture's column through the sunset point,
    # 3840 x 2160, horizon row 1062, at vfov 65: el, Y on screen, shares). Before, the band's red went 1.2-1.8 x white on
    # screen from sun -0.5 to -2 (a clipped red slab from 1 to 6 deg up) where the picture is orange, red in the last degree only.
    $saPts = @(@(0.1, 0.2130, 0.86, 0.08, 0.06), @(0.5, 0.2811, 0.83, 0.11, 0.06), @(1.0, 0.3380, 0.79, 0.15, 0.06), @(1.6, 0.3839, 0.75, 0.18, 0.07),
               @(2.1, 0.4187, 0.72, 0.21, 0.07), @(3.1, 0.4422, 0.68, 0.25, 0.07), @(4.2, 0.4400, 0.67, 0.26, 0.07), @(6.2, 0.4091, 0.62, 0.29, 0.09))
    $saH = -0.5; $saV = SsValues $saH 1.0; $saCh = NsChain ($nsSky::Weight($saH, $true, $true)) 0.0 (NsTable $saH)
    $saSy = 0.0; $saSc = 0.0; $saLine = @()
    foreach ($pt in $saPts) {
        $o = $nsType::Shown((SsDrawn $saH $saV (NsDir $pt[0] 0.0)), $saCh)
        $oc = Rgb ([Math]::Min(1.0, $o.R)) ([Math]::Min(1.0, $o.G)) ([Math]::Min(1.0, $o.B))
        $dy = (SsStops $oc.Luminance) - (SsStops $pt[1]); $saSy += $dy * $dy
        $sh = SsShares $oc; $saSc += ($sh[0] - $pt[2]) * ($sh[0] - $pt[2]) + ($sh[1] - $pt[3]) * ($sh[1] - $pt[3]) + ($sh[2] - $pt[4]) * ($sh[2] - $pt[4])
        $saLine += ("{0} deg {1:F3} {2:F2}/{3:F2}/{4:F2}" -f $pt[0], $oc.Luminance, $sh[0], $sh[1], $sh[2])
    }
    $saRy = [Math]::Sqrt($saSy / $saPts.Count); $saRc = [Math]::Sqrt($saSc / $saPts.Count)
    Check "Cinematic's sky, looking into the sunset (sun -0.5, the plane picture's column through the sunset point, 0.1-6.2 deg up, clipped as on screen): within 0.2 stop rms and shares rms 0.05 (the per-channel cube: shares rms ~0.14)" `
        ($saRy -le 0.2 -and $saRc -le 0.05) ("Y rms {0:F3} stop, shares rms {1:F3}: {2}" -f $saRy, $saRc, ($saLine -join '; '))
    $saMost = 0.0; $saAt = ''
    foreach ($h in -0.5, -1.0, -1.5, -2.0, -3.0) {
        $v = SsValues $h 1.0; $ch = NsChain ($nsSky::Weight($h, $true, $true)) 0.0 (NsTable $h)
        for ($el = 0.0; $el -le 10.0; $el += 0.25) {
            $o = $nsType::Shown((SsDrawn $h $v (NsDir $el 0.0)), $ch)
            if ($o.R -gt $saMost) { $saMost = $o.R; $saAt = "sun $h, $el deg up" }
        }
    }
    Check "Cinematic's sky, looking into the sunset: the band's red on screen never far past white, 1.2 (sun -0.5..-3, 0-10 deg up toward the sun; it was 1.2-1.8; the picture .96 at 1 deg)" ($saMost -le 1.2) ("most {0:F3} at {1}" -f $saMost, $saAt)
    # No rim at the line (2026-11-25: a first version lifted every azimuth by the sunward column's fall, x1.2-2 over the sky
    # 3 deg up away from the sun): the sky drawn at eye level against 3 deg up is at most the model's own ratio there.
    $rmWorst = 0.0; $rmAt = ''
    foreach ($h in -0.5, -1.0, -2.0, -3.0, -4.0, -6.0) {
        $v = SsValues $h 1.0
        for ($az = 0.0; $az -le 180.0; $az += 15.0) {
            $rs = SsModel $h; $sun = NsDir $h 0.0; $d0 = NsDir 0.0 $az; $d3 = NsDir 3.0 $az
            $m = ($rs.ColourAt($d0, $sun, 0.0).Luminance) / ($rs.ColourAt($d3, $sun, $d3[1]).Luminance)
            $g = (SsDrawn $h $v $d0).Luminance / (SsDrawn $h $v $d3).Luminance
            if ($g / $m -gt $rmWorst) { $rmWorst = $g / $m; $rmAt = "sun $h az $az (drawn {0:F3}, model {1:F3})" -f $g, $m }
        }
    }
    Check "Cinematic's sky, no rim at eye level: the sky at the line over the sky 3 deg up is at most the model's own ratio (sun -0.5..-6, every 15 deg of azimuth)" ($rmWorst -le 1.0 + 1e-9) ("worst x{0:F4}: {1}" -f $rmWorst, $rmAt)
}

# The night base: its knots on screen at night (sun -18: the picture's curve, the night air at 100%, the tone) are picture 2's
# far sky; the game's glow comes back in full under the horizon; base + the glow taken away = the base exactly.
$ssNightCh = NsChain 0.0 0.12 (NsTable -18.0)
$ssKn = $nsType::Solve(1.0, $ssNightCh, [Activator]::CreateInstance($nsKnotsType), $ssType::NavyColours)
$ssNc = $ssType::NavyColours
$ssKnWorst = 0.0; $ssKnLine = @()
foreach ($pair in @(@('horizon', 0.0, $ssNc.HorizonY, $ssNc.HorizonShare), @('30 deg', 0.5, $ssNc.MidY, $ssNc.MidShare), @('zenith', 1.0, $ssNc.HighY, $ssNc.HighShare))) {
    $o = $nsType::Shown(($nsType::At($ssKn, $pair[1])), $ssNightCh); $tg = $nsType::Target($pair[2], $pair[3], 1.0)
    $ssKnWorst = [Math]::Max($ssKnWorst, [Math]::Max([Math]::Abs($o.R / $tg.R - 1), [Math]::Max([Math]::Abs($o.G / $tg.G - 1), [Math]::Abs($o.B / $tg.B - 1))))
    $sh = SsShares $o; $ssKnLine += ("{0} Y {1:F4} ({2:F2}/{3:F2}/{4:F2})" -f $pair[0], $o.Luminance, $sh[0], $sh[1], $sh[2])
}
$o10 = $nsType::Shown(($nsType::At($ssKn, [Math]::Sin(10 * [Math]::PI / 180))), $ssNightCh); $o20 = $nsType::Shown(($nsType::At($ssKn, [Math]::Sin(20 * [Math]::PI / 180))), $ssNightCh)
Check "Cinematic's sky, the night base on screen at night (sun -18: the picture's curve, the night air 12%, the tone): picture 2's far sky, navy, brighter toward the horizon, within 1e-3" `
    ($ssKnWorst -lt 1e-3) (($ssKnLine -join '; ') + ("; 10 deg Y {0:F4}, 20 deg {1:F4}" -f $o10.Luminance, $o20.Luminance))
$ssGame = Rgb 0.004 0.0035 0.0045
$ssAddUp = 0.0
foreach ($sn in 1.0, 0.5, 0.1, 0.0, -0.05) {
    $b = $ssType::BaseAt($ssKn, $ssGame, $sn); $a = $ssType::BaseAdded($ssKn, $ssGame, $sn, 1.0, 0.0)
    $ssAddUp = [Math]::Max($ssAddUp, [Math]::Abs($ssGame.R + $a.R - $b.R) + [Math]::Abs($ssGame.G + $a.G - $b.G) + [Math]::Abs($ssGame.B + $a.B - $b.B))
}
$ssUnder = $ssType::BaseAdded($ssKn, $ssGame, -$nsType::BelowFade, 1.0, 0.0); $ssAt0 = $ssType::BaseAt($ssKn, $ssGame, -1e-9)
Check "Cinematic's sky, the night base: the glow + what pass 5 adds = the base (the stars and a game moon keep their increment); under the horizon back to the game's glow by NightSky.BelowFade, continuous at 0" `
    ($ssAddUp -lt 1e-15 -and $ssUnder.R -eq 0 -and $ssUnder.G -eq 0 -and $ssUnder.B -eq 0 -and [Math]::Abs($ssAt0.Luminance / $ssKn.Horizon.Luminance - 1) -lt 1e-6) ("{0:E1}" -f $ssAddUp)
$ssGl = $ssType::GameGlow((Rgb 0.5 0.5 0.5), (Rgb 0.001 0.002 0.004), 0.38317, 1.413, $true, 1.0)
$ssGl0 = $ssType::GameGlow((Rgb 0.5 0.5 0.5), (Rgb 0.001 0.002 0.004), 0.38317, 1.413, $true, -0.5)
$ssGl1 = $ssType::GameGlow((Rgb 0.5 0.5 0.5), (Rgb 0.001 0.002 0.004), 0.38317, 1.413, $true, -0.06)
$xz = 8.0 / 1.06 * 0.001; $want = [Math]::Pow(0.38317 * 0.5 * $xz * (2 - $xz), 1.413)
Check "Cinematic's sky, the game's glow as its skybox draws it: (0.38317 x H x(2 - x))^1.413, x = Z 8 / max(y + 0.06, 0.06); the same at and under the horizon's 0.06" `
    ([Math]::Abs($ssGl.R / $want - 1) -lt 1e-12 -and $ssGl0.B -eq $ssGl1.B) ("{0:E4} for {1:E4}" -f $ssGl.R, $want)

# The base's share by the sun is what the sky's pass leaves of the game's sky with one atmosphere's twilight (1 - RealSky.Cover):
# the glow taken away never more than shows.
$ssCovWorst = 0.0; for ($h = 2.0; $h -ge -14.0; $h -= 0.05) { $ssCovWorst = [Math]::Max($ssCovWorst, [Math]::Abs($ssType::BaseWeight($h) - (1.0 - $nsSky::Cover($h, $true, $true)))) }
Check "Cinematic's sky, the night base's share by the sun = 1 - the sky pass's cover (one atmosphere's twilight), +2..-14 deg" ($ssCovWorst -lt 1e-12) ("{0:E1}" -f $ssCovWorst)

# The sweep from +2 to -12 deg by 0.1 (and by 0.01 round the hand-overs), ten directions, the whole drawn sky on screen: the
# model (styled) x its weight, the game's night glow under it by what the real sky leaves of it (with the base in the base's
# share), the night air at 100%, the curves by the weight, the tone. A representative game night: its glow AT THE HORIZON shows
# Y .004 (.33/.31/.36) at -18 (the author's nights measured .004 with no rise toward the horizon: the glow cannot be more), its
# H solved back from that, x the game's NightTime, held back by the real sky's weight (UpdateBelow). Natural = strength 0.
if ($nsAtmo -ne $null) {
    $ssCz = 0.38317; $ssCw = 1.413; $ssZ0 = Rgb 0.002 0.002 0.002
    $ssX1 = 8.0 / 0.06 * 0.002
    $ssMiss = 0.0
    $ssGz = $nsType::Solve((Rgb 0.00415 0.00390 0.00453), $ssNightCh, (Rgb 0 0 0), [ref]$ssMiss)
    $ssDen = $ssCz * $ssX1 * (2 - $ssX1)
    $ssH0 = Rgb ([Math]::Pow($ssGz.R, 1 / $ssCw) / $ssDen) ([Math]::Pow($ssGz.G, 1 / $ssCw) / $ssDen) ([Math]::Pow($ssGz.B, 1 / $ssCw) / $ssDen)
    function SsNightTime([double]$h) {
        $y = [Math]::Max([Math]::Sin($h * [Math]::PI / 180), -0.1975)
        $day = [Math]::Max(0.0, [Math]::Min(1.0, [Math]::Atan($y * 5.35) / 1.1 + 0.739))
        return 1.0 - $day
    }
    $ssDirs = @(@('zenith', 90.0, 0.0), @('45 toward', 45.0, 0.0), @('30 toward', 30.0, 0.0), @('15 toward', 15.0, 0.0), @('5 toward', 5.0, 0.0),
                @('30 away', 30.0, 180.0), @('15 away', 15.0, 180.0), @('horizon toward', 0.0, 0.0), @('horizon across', 0.0, 90.0), @('horizon away', 0.0, 180.0))
    $script:ssLastKn = [Activator]::CreateInstance($nsKnotsType)
    function SsAt([double]$h, [double]$strength) {
        $wt = $nsSky::Weight($h, $true, $true); $cover = $nsSky::Cover($h, $true, $true)
        $nAir = [Math]::Max(0.0, [Math]::Min(1.0, (-2.0 - $h) / 8.0)); $nAir = $nAir * $nAir * (3.0 - 2.0 * $nAir)
        $ch = NsChain $wt (0.12 * $nAir) (NsTable $h)
        $v = if ($strength -gt 0) { SsValues $h $strength } else { [Activator]::CreateInstance($ssValuesType) }
        # Pass 5 after the sky's pass (NightBaseOverlay.KeepAfterSky): the skybox x (1 - cover), then the base, its share limited to that.
        $a = $strength * [Math]::Min($ssType::BaseWeight($h), $(if ($wt -gt 0) { 1.0 - $cover } else { 1.0 }))
        if ($a -gt 0) { $script:ssLastKn = $nsType::Solve(1.0, $ch, $script:ssLastKn, $ssType::NavyColours) }
        $hEff = $ssH0 * ((SsNightTime $h) * (1.0 - $wt))
        $out = @{}
        foreach ($dd in $ssDirs) {
            $d = NsDir $dd[1] $dd[2]
            $game = $ssType::GameGlow($hEff, $ssZ0, $ssCz, $ssCw, $true, $d[1])
            $model = if ($wt -gt 0) { SsDrawn $h $v $d } else { Rgb 0 0 0 }
            $total = $model + $game * (1.0 - $cover)
            if ($a -gt 0) { $total = $total + $ssType::BaseAdded($script:ssLastKn, $game, $d[1], $a, $model.Luminance) }
            $out[$dd[0]] = SsStops ($nsType::Shown($total, $ch)).Luminance
        }
        return $out
    }
    $ssSeries = @()
    for ($i = 0; $i -le 140; $i++) { $h = [Math]::Round(2.0 - 0.1 * $i, 2); $ssSeries += , @($h, (SsAt $h 1.0), (SsAt $h 0.0)) }
    $ssWorst = @(0.0, '', 0.0); $ssNat = @(0.0, '', 0.0); $ssExtra = @(0.0, '', 0.0, 0.0); $ssNat9 = @(0.0, '', 0.0)
    for ($i = 1; $i -lt $ssSeries.Count; $i++) {
        foreach ($dd in $ssDirs) {
            $n = $dd[0]
            $ds = [Math]::Abs($ssSeries[$i][1][$n] - $ssSeries[$i - 1][1][$n]); $dn = [Math]::Abs($ssSeries[$i][2][$n] - $ssSeries[$i - 1][2][$n])
            if ($ds -gt $ssWorst[0]) { $ssWorst = @($ds, $n, $ssSeries[$i][0]) }
            if ($dn -gt $ssNat[0]) { $ssNat = @($dn, $n, $ssSeries[$i][0]) }
            if ($ssSeries[$i][0] -ge -9.0 -and $dn -gt $ssNat9[0]) { $ssNat9 = @($dn, $n, $ssSeries[$i][0]) }
            if ($ds - $dn -gt $ssExtra[0]) { $ssExtra = @(($ds - $dn), $n, $ssSeries[$i][0], $dn) }
        }
    }
    $ssRise = @(0.0, ''); $ssRiseN = @(0.0, '')
    foreach ($dd in $ssDirs) {
        $n = $dd[0]; $lowS = 99.0; $lowN = 99.0
        for ($i = 0; $i -lt $ssSeries.Count; $i++) {
            $lowS = [Math]::Min($lowS, $ssSeries[$i][1][$n]); $lowN = [Math]::Min($lowN, $ssSeries[$i][2][$n])
            if ($ssSeries[$i][1][$n] - $lowS -gt $ssRise[0]) { $ssRise = @(($ssSeries[$i][1][$n] - $lowS), ("{0} by sun {1}" -f $n, $ssSeries[$i][0])) }
            if ($ssSeries[$i][2][$n] - $lowN -gt $ssRiseN[0]) { $ssRiseN = @(($ssSeries[$i][2][$n] - $lowN), ("{0} by sun {1}" -f $n, $ssSeries[$i][0])) }
        }
    }
    Write-Host ("note  Cinematic's sky, the sweep: the most it brightens again after a low as the sun sinks {0:F2} stop ({1}); Natural's {2:F2} ({3})" -f $ssRise[0], $ssRise[1], $ssRiseN[0], $ssRiseN[1])
    Write-Host ("note  Cinematic's sky, the sweep +2..-12 deg by 0.1: the largest step on screen {0:F3} stop ({1}, to sun {2}); Natural's own largest down to -9 (the model alone: under it the stand-in game glow comes back) {3:F3} ({4}, to {5}); the most over Natural's at the same place {6:F3} ({7}, to {8}, Natural {9:F3} there)" -f `
        $ssWorst[0], $ssWorst[1], $ssWorst[2], $ssNat9[0], $ssNat9[1], $ssNat9[2], $ssExtra[0], $ssExtra[1], $ssExtra[2], $ssExtra[3])
    # Continuity: round each hand-over no 0.01-deg step stands out of its neighbours (a jump is one step far larger than the
    # steps 0.02 deg before and after it; a knee -- the sky falling through the navy floor and held there -- is not: the step
    # into it is the size of the ones before). 2026-11-25: was "a 0.01-deg step at most 2.5 tenths of the largest 0.1-deg
    # step", which a knee fails (the far sky falling 0.027 stop a 0.01 deg into the floor at -4.81, then flat); kept as a note.
    $ssCont = 0.0; $ssContAt = ''; $ssOld = 0.0; $ssOldAt = ''
    foreach ($win in @(@(2.2, 1.8), @(1.2, -1.2), @(-1.3, -1.7), @(-1.8, -2.2), @(-3.3, -3.7), @(-3.8, -4.2), @(-4.8, -5.2), @(-5.8, -6.2), @(-8.8, -9.2), @(-11.6, -12.0))) {
        $pts = @()
        for ($q = -3; $q -le [Math]::Round(($win[0] - $win[1]) / 0.01) + 3; $q++) { $h = [Math]::Round($win[0] - 0.01 * $q, 3); $pts += , @($h, (SsAt $h 1.0)) }
        foreach ($dd in $ssDirs) {
            $n = $dd[0]; $big = 0.0; $small = 0.0
            $steps = @(); for ($j = 1; $j -lt $pts.Count; $j++) { $steps += [Math]::Abs($pts[$j][1][$n] - $pts[$j - 1][1][$n]) }
            for ($j = 2; $j -lt $steps.Count - 2; $j++) {
                $r = $steps[$j] / [Math]::Max(0.002, [Math]::Max($steps[$j - 2], $steps[$j + 2]))
                if ($r -gt $ssCont) { $ssCont = $r; $ssContAt = "{0} at sun {1} (0.01 step {2:F4} stop, 0.02 before / after {3:F4} / {4:F4})" -f $n, $pts[$j + 1][0], $steps[$j], $steps[$j - 2], $steps[$j + 2] }
            }
            for ($j = 4; $j -lt $pts.Count - 3; $j++) { $small = [Math]::Max($small, [Math]::Abs($pts[$j][1][$n] - $pts[$j - 1][1][$n])) }
            for ($j = 13; $j -lt $pts.Count - 3; $j++) { $big = [Math]::Max($big, [Math]::Abs($pts[$j][1][$n] - $pts[$j - 10][1][$n])) }
            $r = if ($big -gt 1e-4) { $small * 10.0 / $big } else { 0.0 }
            if ($r -gt $ssOld) { $ssOld = $r; $ssOldAt = "{0} in {1}..{2} deg (0.01: {3:F4}, 0.1: {4:F4} stop)" -f $n, $win[0], $win[1], $small, $big }
        }
    }
    Check "Cinematic's sky, no step: round every hand-over (the grade's ends +2 / -2, the purple light's knots, R's knots, the base's ends -1 / -4, the model's fade) no 0.01-deg step over 2.5 x the steps 0.02 deg before and after it (0.002 stop floor)" `
        ($ssCont -le 2.5) ("worst x{0:F2}: {1}" -f $ssCont, $ssContAt)
    Write-Host ("note  Cinematic's sky, the old continuity measure (a 0.01-deg step against the largest 0.1-deg one there; knees count): worst x{0:F2}: {1}" -f $ssOld, $ssOldAt)
    $ssEnd = $ssSeries[$ssSeries.Count - 1]
    Write-Host ("note  Cinematic's sky at -12 deg on screen: zenith {0:F4}, 30 away {1:F4}, horizon away {2:F4} (Natural {3:F4} / {4:F4} / {5:F4})" -f `
        [Math]::Pow(2, $ssEnd[1]['zenith']), [Math]::Pow(2, $ssEnd[1]['30 away']), [Math]::Pow(2, $ssEnd[1]['horizon away']), [Math]::Pow(2, $ssEnd[2]['zenith']), [Math]::Pow(2, $ssEnd[2]['30 away']), [Math]::Pow(2, $ssEnd[2]['horizon away']))
    $ssLines = @()
    foreach ($row in $ssSeries) {
        if ([Math]::Abs($row[0] * 2 - [Math]::Round($row[0] * 2)) -lt 1e-6) {
            $ssLines += ("sun {0,5:F1}: " -f $row[0]) + (($ssDirs | ForEach-Object { "{0} {1:F4}|{2:F4}" -f $_[0], [Math]::Pow(2, $row[1][$_[0]]), [Math]::Pow(2, $row[2][$_[0]]) }) -join '  ')
        }
    }
    $ssTable = Join-Path $env:TEMP 'reallight-skystyle-sweep.txt'
    [IO.File]::WriteAllLines($ssTable, $ssLines)
    Write-Host "note  Cinematic's sky, the sweep on screen (Cinematic | Natural) every half degree: $ssTable"
}

# ---- Cinematic's city glow dome (2026-11-20, Lighting/CityDome.cs; Garstang's single scattering) --------------------------
# The law against picture 2 (its dome's profile and its row across the frame), on screen through the night chain over the
# navy base; no emitters = nothing; a camera inside a city; a redo's largest change; the build's cost; a dark tower.
$cdType = $asm.GetType('RealLight.Lighting.CityDome', $true)
$cdEmType = $asm.GetType('RealLight.Lighting.CityDome+Emitter', $true)
function CdShown($scene) { return $nsType::Shown($scene, $ssNightCh) }
function CdBase([double]$sine) { return $nsType::At($ssKn, $sine) }
function CdShares($c) { $t = $c.R + $c.G + $c.B + 1e-12; return @(($c.R / $t), ($c.G / $t), ($c.B / $t)) }
$cdRms = 0.0
$cdK = $cdType::SolveAmplitude($ssNightCh, $ssKn, [ref]$cdRms)
$cdRef = $cdType::ReferenceProfile()
$cdPts = @(); $cdBlue = 0.0; $cdBlueN = 0
for ($i = 0; $i -lt $cdRef.Length; $i++) {
    $sine = [Math]::Sin($cdType::ProfileElevation[$i] * [Math]::PI / 180); $b = CdBase $sine
    $s0 = CdShown $b; $s1 = CdShown ($b + $cdRef[$i] * $cdK)
    $ex = Rgb ($s1.R - $s0.R) ($s1.G - $s0.G) ($s1.B - $s0.B); $sh = CdShares $ex
    $cdPts += ("{0:F1} {1:F4}/{2:F4}" -f $cdType::ProfileElevation[$i], $ex.Luminance, $cdType::ProfileExcess[$i])
    if ($i -ge 2 -and $i -le 6) { $cdBlue += ($sh[0] - 0.16) * ($sh[0] - 0.16) + ($sh[1] - 0.30) * ($sh[1] - 0.30) + ($sh[2] - 0.54) * ($sh[2] - 0.54); $cdBlueN++ }
    if ($i -eq 0) { $cdLast = $sh }
    if ($i -eq 3) { $cdMidSh = $sh }
}
Check "Cinematic's city glow: the reference downtown (FAR 2, sigma 1 km, 8 km off, eye 30 m) on screen over the navy base: picture 2's dome within 0.15 stop rms after one amplitude (deg excess ours/picture)" `
    ($cdRms -le 0.15) ("rms {0:F3} stop, amplitude {1:E3}; {2}" -f $cdRms, $cdK, ($cdPts -join ', '))
$cdBlueRms = [Math]::Sqrt($cdBlue / $cdBlueN)
Check "Cinematic's city glow: blue through the dome (7-19 deg: picture 2's .16/.30/.54) within shares rms 0.06 (0.03 until 2026-11-22, when the lamps' colour went half way warmer at the author's word)" ($cdBlueRms -le 0.06) ("rms {0:F3}; at 10 deg {1:F2}/{2:F2}/{3:F2}" -f $cdBlueRms, $cdMidSh[0], $cdMidSh[1], $cdMidSh[2])
Write-Host ("note  Cinematic's city glow, the last degree over the skyline (1.5 deg): {0:F2}/{1:F2}/{2:F2} for picture 2's warm-neutral .32/.35/.33 -- NOT met: the aerosol's share that would warm it brightens it 2-8x there (a 300 m haze tried: rms 0.3-1.2 stop)" -f $cdLast[0], $cdLast[1], $cdLast[2])

# No emitters, nothing.
$cdEmpty = $cdType::Build([Array]::CreateInstance($cdEmType, 0), 0.0, 100.0, 0.0, 0.0)
$cdEmptyMax = 0.0; foreach ($t in $cdEmpty.Texels) { $cdEmptyMax = [Math]::Max($cdEmptyMax, $t.R + $t.G + $t.B) }
Check "Cinematic's city glow: no emitters (none built, an empty grid) = nothing anywhere" ($cdEmptyMax -eq 0.0 -and $cdType::FromGrid($null, $null).Length -eq 0 -and $cdType::Sample($null, [double[]]@(0, 1, 0)).Luminance -eq 0) ""

# Downtown only (2026-11-21, the author: "I'd like for the downtown area to have the dome only, and rural areas not to have
# it"): CityDome.FromGrid weights each cell by its neighbourhood's floor-area ratio against the map's densest. A grid like the
# author's city (a 3 x 3-cell core at FAR 2.5, a ring at 1.2, low-density land at ~0.32 over 6 x 3 km): from that land 3 km
# north of the core the glow behind and overhead goes; a map of villages (FAR 0.1) glows nowhere; the city's light is kept
# (scaled up by what was taken, at most DenseGainMost times); the log's map is the grid.
function CdGrid([double]$coreFar, [double]$ringFar, [double]$landFar) {
    $ar = New-Object double[] ($cdType::Cells * $cdType::Cells)
    for ($z = 0; $z -lt $cdType::Cells; $z++) { for ($x = 0; $x -lt $cdType::Cells; $x++) {
        $cx = $cdType::CellCentre($x); $cz = $cdType::CellCentre($z); $f = 0.0
        if ([Math]::Abs($cx) -lt 300 -and [Math]::Abs($cz) -lt 300) { $f = $coreFar } elseif ([Math]::Abs($cx) -lt 600 -and [Math]::Abs($cz) -lt 600) { $f = $ringFar }
        elseif ([Math]::Pow(($cx + 300) / 1500, 2) + [Math]::Pow(($cz - 1400) / 3000, 2) -lt 1) { $f = $landFar * (0.7 + 0.6 * (($x * 7 + $z * 13) % 10) / 10) }
        $ar[$z * $cdType::Cells + $x] = $f * $cdType::CellArea } }
    return , $ar
}
function CdPlain($ar) {
    $list = New-Object System.Collections.Generic.List[object]
    for ($i = 0; $i -lt $ar.Length; $i++) { if ($ar[$i] -gt 0) { $em = [Activator]::CreateInstance($cdEmType); $em.X = $cdType::CellCentre($i % $cdType::Cells); $em.Z = $cdType::CellCentre([Math]::Floor($i / $cdType::Cells)); $em.Y = 0.0; $em.Area = $ar[$i]; $list.Add($em) } }
    $arr = [Array]::CreateInstance($cdEmType, $list.Count); for ($q = 0; $q -lt $list.Count; $q++) { $arr[$q] = $list[$q] }; return , $arr
}
function CdLum($em, [double]$ex, [double]$ey, [double]$ez, [double]$azDeg, [double]$elDeg) { $az = $azDeg * [Math]::PI / 180; $el = $elDeg * [Math]::PI / 180; $ray = 0.0; $mie = 0.0
    $cdType::Integrate($em, $ex, $ey, $ez, [Math]::Cos($el) * [Math]::Sin($az), [Math]::Sin($el), [Math]::Cos($el) * [Math]::Cos($az), 0.0, [ref]$ray, [ref]$mie); return ($cdType::Colour($ray, $mie)).Luminance }
$dgArea = CdGrid 2.5 1.2 0.32; $dgY = New-Object double[] $dgArea.Length
$dgInfo = $null; $dgNew = $cdType::FromGrid($dgArea, $dgY, [ref]$dgInfo); $dgOld = CdPlain $dgArea
$dgR = @{}
foreach ($pair in @(@('before', $dgOld), @('after', $dgNew))) {
    $em = $pair[1]; $dgT = CdLum $em -300.0 60.0 3000.0 180.0 3.0
    $dgR[$pair[0]] = @(((CdLum $em -300.0 60.0 3000.0 0.0 3.0) / $dgT), ((CdLum $em -300.0 60.0 3000.0 0.0 89.9) / $dgT), ((CdLum $em -300.0 60.0 3000.0 210.0 3.0) / $dgT), $dgT)
}
Check "Cinematic's city glow, downtown only: from low-density land 3 km off the core, the glow behind (3 deg up) and overhead under 5% of the glow toward the core (it was all round), 30 deg aside under 10%" `
    ($dgR['after'][0] -lt 0.05 -and $dgR['after'][1] -lt 0.05 -and $dgR['after'][2] -lt 0.10 -and $dgR['before'][0] -gt 0.08) `
    ("behind / overhead / 30 deg aside x{0:F3} / {1:F3} / {2:F3} of toward (before x{3:F3} / {4:F3} / {5:F3}); toward x{6:F2} of before; {7} of {8} cells glow, {9:P0} of the floors x{10:F2}, densest neighbourhood FAR {11:F2} (from {12:F2} to {13:F2})" -f `
     $dgR['after'][0], $dgR['after'][1], $dgR['after'][2], $dgR['before'][0], $dgR['before'][1], $dgR['before'][2], ($dgR['after'][3] / $dgR['before'][3]), $dgInfo.KeptCells, $dgInfo.Cells, $dgInfo.KeptShare, $dgInfo.Gain, $dgInfo.Peak, $dgInfo.From, $dgInfo.Full)
$dgSum = 0.0; foreach ($em in $dgNew) { $dgSum += $em.Area }; $dgTotal = 0.0; foreach ($a in $dgArea) { $dgTotal += $a }
$dgVil = $cdType::FromGrid((CdGrid 0.1 0.1 0.1), $dgY)
$dgEven = CdGrid 0.6 0.6 0.6; $dgEvenInfo = $null; $dgEvenE = $cdType::FromGrid($dgEven, $dgY, [ref]$dgEvenInfo); $dgEvenSum = 0.0; foreach ($em in $dgEvenE) { $dgEvenSum += $em.Area }; $dgEvenTot = 0.0; foreach ($a in $dgEven) { $dgEvenTot += $a }
Check "Cinematic's city glow, downtown only: a map of villages (FAR 0.1 at most) glows nowhere; the city's light kept where the gain allows (the core's x4 cap here: 4 x what glows), an even city's light kept whole" `
    ($dgVil.Length -eq 0 -and [Math]::Abs($dgSum / ($dgInfo.KeptShare * $dgTotal * [Math]::Min($cdType::DenseGainMost, 1.0 / $dgInfo.KeptShare)) - 1) -lt 1e-9 -and [Math]::Abs($dgEvenSum / $dgEvenTot - 1) -lt 1e-9) `
    ("villages: {0} emitters; the city: {1:F2} of its floors' light; an even city at FAR 0.6: {2:F4} of its light, {3} of {4} cells" -f $dgVil.Length, ($dgSum / $dgTotal), ($dgEvenSum / $dgEvenTot), $dgEvenInfo.KeptCells, $dgEvenInfo.Cells)
$dgMap = $cdType::Map($dgArea, $dgInfo, 0.0, 0.0)
$dgHash = ($dgMap | Where-Object { $_.Contains('#') }).Count
Check "Cinematic's city glow: the log's map of the emitters is the grid (64 rows of 64, the eye's cell marked once, glowing cells as digits, the rest dots)" `
    ($dgMap.Length -eq 64 -and @($dgMap | Where-Object { $_.Length -ne 64 }).Count -eq 0 -and $dgHash -eq 1 -and (($dgMap -join '') -match '[1-9]') -and (($dgMap -join '') -match '\.')) ""

# The panel's "Dome spread" (2026-11-21): 50% = the law above to the bit; less spread keeps fewer cells, more keeps more
# (monotone); 100% lets even a map of villages glow (the floor goes), 0% only the densest blocks. "Dome brightness"
# multiplies the dome's scale and 0 builds nothing (the call site).
$dsCells = @(); $dsSame = $true
foreach ($s in 0.0, 0.25, 0.5, 0.75, 1.0) { $inf = $null; [void]$cdType::FromGrid($dgArea, $dgY, $s, [ref]$inf); $dsCells += $inf.KeptCells }
$inf5 = $null; $e5 = $cdType::FromGrid($dgArea, $dgY, 0.5, [ref]$inf5)
if ($e5.Length -ne $dgNew.Length) { $dsSame = $false } else { for ($q = 0; $q -lt $e5.Length; $q++) { if ($e5[$q].Area -ne $dgNew[$q].Area) { $dsSame = $false } } }
$dsVil1 = $cdType::FromGrid((CdGrid 0.1 0.1 0.1), $dgY, 1.0, [ref]$inf)
$dsMono = $true; for ($q = 1; $q -lt $dsCells.Count; $q++) { if ($dsCells[$q] -lt $dsCells[$q - 1]) { $dsMono = $false } }
$lcSrc = Get-Content (Join-Path $PSScriptRoot '..\RealLight\Lighting\LightController.cs') -Raw
$dsCall = $lcSrc.Contains('_domeK * _baseShare * _domeBrightness') -and $lcSrc.Contains('&& _domeBrightness > 0.0)') -and $lcSrc.Contains('sea, _domeSpread);')
Check "Cinematic's city glow, the panel's spread: 50% = the 11-21 law to the bit, cells kept grow with the spread, 100% lets villages glow, 0% keeps the core; brightness scales the dome (0 builds nothing)" `
    ($dsSame -and $dsMono -and $dsCells[0] -ge 1 -and $dsCells[0] -lt $dsCells[2] -and $dsCells[4] -gt $dsCells[2] -and $dsVil1.Length -gt 0 -and $dsCall) `
    ("cells kept at 0 / 25 / 50 / 75 / 100%: {0}; villages at 100%: {1} emitters" -f ($dsCells -join ' / '), $dsVil1.Length)

# The hand-over (CityDome.Handover, what CityGlowDome's two textures follow): the first panorama of a night eases in from
# nothing over EaseSeconds (no pop); the next one takes over from the one shown, continuous at its start.
$hoType = $asm.GetType('RealLight.Lighting.CityDome+Handover', $true)
$ho = [Activator]::CreateInstance($hoType)
$hoCity = $cdType::Gaussian(0.0, 0.0, 2.0, 1000.0)
$hoP1 = ($cdType::Build($hoCity, 0.0, 30.0, -8000.0, 0.0)).Texels; $hoP2 = ($cdType::Build($hoCity, 300.0, 30.0, -8000.0, 0.0)).Texels
$hoD = [double[]]@(0.0, [Math]::Sin(5 * [Math]::PI / 180), [Math]::Cos(5 * [Math]::PI / 180))
$hoFull = $cdType::Sample($hoP1, $hoD).Luminance
$ho.TakeUp($hoP1, 100.0)
$hoA = @($ho.At($hoD, 100.0).Luminance, $ho.At($hoD, 100.5).Luminance, $ho.At($hoD, 101.0).Luminance, $ho.At($hoD, 105.0).Luminance)
$hoBefore = $ho.At($hoD, 110.0).Luminance; $ho.TakeUp($hoP2, 110.0); $hoAfter = $ho.At($hoD, 110.0).Luminance; $hoEnd = $ho.At($hoD, 111.0).Luminance
$ho.Reset(); $ho.TakeUp($hoP2, 200.0); $hoAgain = $ho.At($hoD, 200.0).Luminance
Check "Cinematic's city glow: the first panorama of a night eases in from nothing (0, half, whole at 0 / 0.5 / 1 s), the next takes over continuously, a new night starts from nothing again" `
    ($hoA[0] -eq 0.0 -and [Math]::Abs($hoA[1] / $hoFull - 0.5) -lt 1e-9 -and [Math]::Abs($hoA[2] / $hoFull - 1) -lt 1e-12 -and $hoA[3] -eq $hoA[2] -and [Math]::Abs($hoAfter - $hoBefore) -lt 1e-12 -and [Math]::Abs($hoEnd / $cdType::Sample($hoP2, $hoD).Luminance - 1) -lt 1e-12 -and $hoAgain -eq 0.0) `
    ("{0:F5} / {1:F5} / {2:F5} of {3:F5}; at the hand-over {4:F5} -> {5:F5}" -f $hoA[0], $hoA[1], $hoA[2], $hoFull, $hoBefore, $hoAfter)
$csSrc = Get-Content (Join-Path $PSScriptRoot '..\RealLight\Lighting\CityGlowDome.cs') -Raw
Check "Cinematic's city glow: CityGlowDome follows the hand-over (its old texture black for a first; forgotten by day)" ($csSrc.Contains('_old = first ? Upload(swap, _handover.Old) : _new;') -and (Get-Content (Join-Path $PSScriptRoot '..\RealLight\Lighting\LightController.cs') -Raw).Contains('_dome.Forget();')) ""

# The row across picture 2, 80 px over the skyline (3.9 deg at vfov 55): the dome follows the AREA of lit land. The row's
# shape is the picture's city's layout, which is not known: two layouts of Gaussians (FAR 2, sigma 500 m) spread across the
# view are reported (one amplitude each, excess on screen over the base against the row less the far sky there, .0080, over
# the 11 points over .004); the check is the property: a 6-km spread makes the dome that much wider than the 1-km reference.
$cdRowX = @(40, 180, 320, 460, 600, 740, 880, 1020, 1160, 1300, 1440, 1580, 1720, 1860)
$cdRowY = @(0.019, 0.023, 0.027, 0.031, 0.034, 0.035, 0.035, 0.038, 0.029, 0.020, 0.017, 0.012, 0.009, 0.008)
$cdEl = 80.0 / 1125.0 * 55.0 * [Math]::PI / 180; $cdF = 562.5 / [Math]::Tan(27.5 * [Math]::PI / 180)
$cdB = CdBase ([Math]::Sin($cdEl)); $cdSb = (CdShown $cdB).Luminance
function CdSpread([double]$z, [double]$x0, [double]$x1, [double]$depth) {
    $list = New-Object System.Collections.Generic.List[object]
    for ($q = 0; $q -lt 13; $q++) { foreach ($em in $cdType::Gaussian($x0 + ($x1 - $x0) * $q / 12.0, $z + $depth * (($q % 3) - 1) / 2.0, 2.0, 500.0)) { $list.Add($em) } }
    $arr = [Array]::CreateInstance($cdEmType, $list.Count); for ($q = 0; $q -lt $list.Count; $q++) { $arr[$q] = $list[$q] }
    return , $arr
}
function CdAlong($emitters, [double]$az, [double]$el) { $ray = 0.0; $mie = 0.0; $cdType::Integrate($emitters, 0.0, 30.0, 0.0, [Math]::Cos($el) * [Math]::Sin($az), [Math]::Sin($el), [Math]::Cos($el) * [Math]::Cos($az), 0.0, [ref]$ray, [ref]$mie); return $cdType::Colour($ray, $mie) }
$cdRowNotes = @()
foreach ($lay in @(@('6 km across, 8 km off (x -4.5..+1.5 km)', 8000.0, -4500.0, 1500.0, 0.0), @('8 km across, 4-8 km off (x -6..+2 km)', 6000.0, -6000.0, 2000.0, 4000.0))) {
    $em = CdSpread $lay[1] $lay[2] $lay[3] $lay[4]
    $g = @(); foreach ($x in $cdRowX) { $g += , (CdAlong $em ([Math]::Atan(($x - 1000) / $cdF)) $cdEl) }
    $lo = -40.0; $hi = 20.0
    for ($it = 0; $it -lt 50; $it++) {
        $mid = 0.5 * ($lo + $hi); $ls = @()
        for ($q = 0; $q -lt $cdRowX.Count; $q++) { $pe = $cdRowY[$q] - 0.0080; if ($pe -lt 0.004) { continue }; $ls += [Math]::Log([Math]::Max(1e-9, (CdShown ($cdB + $g[$q] * [Math]::Exp($mid))).Luminance - $cdSb) / $pe, 2) }
        if ((($ls | Measure-Object -Average).Average) -lt 0) { $lo = $mid } else { $hi = $mid }
    }
    $mean = ($ls | Measure-Object -Average).Average; $s = 0.0; foreach ($l in $ls) { $s += ($l - $mean) * ($l - $mean) }
    $cdRowNotes += ("{0}: rms {1:F2} stop ({2})" -f $lay[0], [Math]::Sqrt($s / $ls.Count), (($ls | ForEach-Object { "{0:+0.00;-0.00}" -f ($_ - $mean) }) -join ' '))
}
foreach ($n in $cdRowNotes) { Write-Host "note  Cinematic's city glow, picture 2's row 80 px over the skyline against emitters spread $n" }
function CdWidth($emitters) {
    $v = @(); for ($a = -80; $a -le 80; $a++) { $v += (CdAlong $emitters ($a * [Math]::PI / 180) $cdEl).Luminance }
    $top = ($v | Measure-Object -Maximum).Maximum; return @($v | Where-Object { $_ -ge 0.5 * $top }).Count
}
$cdW1 = CdWidth ($cdType::Gaussian(0.0, 8000.0, 2.0, 1000.0)); $cdW6 = CdWidth (CdSpread 8000.0 -4500.0 1500.0 0.0)
Check "Cinematic's city glow, sideways: it follows the lit land -- 6 km of it across the view 8 km off makes the dome at 3.9 deg at least twice as wide (at half its most) as the 1-km reference's" `
    ($cdW6 -ge 2 * $cdW1) ("{0} deg for {1} deg" -f $cdW6, $cdW1)

# Three cities on screen (the amplitude above, the base under it): from inside (eye 300 m up at the centre) and from 8 km.
function CdView($emitters, [double]$ex, [double]$ey, [double]$ez, [double]$towardX, [double]$towardZ) {
    $p = $cdType::Build($emitters, $ex, $ey, $ez, 0.0)
    $len = [Math]::Sqrt($towardX * $towardX + $towardZ * $towardZ); $c10 = [Math]::Cos(10 * [Math]::PI / 180)
    $d10 = if ($len -gt 1e-9) { [double[]]@(($c10 * $towardX / $len), [Math]::Sin(10 * [Math]::PI / 180), ($c10 * $towardZ / $len)) } else { [double[]]@(0.0, [Math]::Sin(10 * [Math]::PI / 180), $c10) }
    $out = @()
    foreach ($d in @([double[]]@(0.0, 1.0, 0.0), $d10)) {
        $b = CdBase $d[1]; $tot = (CdShown ($b + ($cdType::Sample($p.Texels, $d)) * $cdK)).Luminance; $out += $tot; $out += ($tot - (CdShown $b).Luminance)
    }
    $out += $p.Ms; $out += $p.Emitters
    return , $out
}
$cdTown = $cdType::Gaussian(0.0, 0.0, 0.3, 500.0)
$cdDown = $cdType::Gaussian(0.0, 0.0, 2.0, 1000.0)
$cdBigL = New-Object System.Collections.Generic.List[object]
for ($gx = -11; $gx -lt 11; $gx++) { for ($gz = -11; $gz -lt 11; $gz++) { $em = [Activator]::CreateInstance($cdEmType); $em.X = ($gx + 0.5) * 270.0; $em.Z = ($gz + 0.5) * 270.0; $em.Y = 0.0; $em.Area = 0.6 * 270.0 * 270.0; $cdBigL.Add($em) } }
$cdBig = [Array]::CreateInstance($cdEmType, $cdBigL.Count); for ($q = 0; $q -lt $cdBigL.Count; $q++) { $cdBig[$q] = $cdBigL[$q] }
$cdViews = @(
    @('a small town (FAR 0.3, sigma 500 m) from inside', $cdTown, 0.0, 300.0, 0.0, 0.0, 1.0),
    @('the same from 8 km', $cdTown, 0.0, 30.0, -8000.0, 0.0, 1.0),
    @('the reference downtown (FAR 2, sigma 1 km) from inside', $cdDown, 0.0, 300.0, 0.0, 0.0, 1.0),
    @('the same from 8 km (the picture''s)', $cdDown, 0.0, 30.0, -8000.0, 0.0, 1.0),
    @('a large city (FAR 0.6 over 6 x 6 km, 484 cells) from inside', $cdBig, 0.0, 300.0, 0.0, 0.0, 1.0),
    @('the same from 8 km off its edge', $cdBig, 0.0, 30.0, -11000.0, 0.0, 1.0))
$cdSane = $true; $cdViewLines = @()
foreach ($v in $cdViews) {
    $r = CdView $v[1] $v[2] $v[3] $v[4] $v[5] $v[6]
    if ([double]::IsNaN($r[0]) -or [double]::IsNaN($r[2]) -or $r[0] -gt 0.5 -or $r[2] -gt 0.5) { $cdSane = $false }
    $cdViewLines += ("{0}: zenith {1:F4} (+{2:F4}), 10 deg up toward it {3:F4} (+{4:F4}); built in {5:F0} ms over {6} emitters" -f $v[0], $r[0], $r[1], $r[2], $r[3], $r[4], $r[5])
    if ($v[0] -like 'a large city*inside') { $cdBigInside = $r }
    if ($v[0] -like 'the same from 8 km off its edge') { $cdBigOut = $r }
}
Check "Cinematic's city glow: a camera inside a city stays sane (finite, under 0.5 on screen) and its zenith is brighter than the city's seen from 8 km" ($cdSane -and $cdBigInside[0] -gt $cdBigOut[0]) ""
foreach ($l in $cdViewLines) { Write-Host "note  Cinematic's city glow on screen (total, + over the navy base): $l" }

# A redo's largest change: the eye moved CityDome.MoveStep inside the large city and 8 km off the reference: the most any
# texel moves on screen (total over the base), in stops; the ease spreads it over a second.
$cdMoves = @()
foreach ($m in @(@('inside the large city, 300 m up', $cdBig, 0.0, 300.0, 0.0), @('8 km off the reference downtown, 30 m up', $cdDown, 0.0, 30.0, -8000.0), @('8 km off it, 300 m up', $cdDown, 0.0, 300.0, -8000.0))) {
    $p0 = $cdType::Build($m[1], $m[2], $m[3], $m[4], 0.0); $p1 = $cdType::Build($m[1], $m[2] + $cdType::MoveStep, $m[3], $m[4], 0.0)
    $most = 0.0; $most1 = 0.0
    for ($el = 0; $el -lt $cdType::Elevations; $el++) { for ($az = 0; $az -lt $cdType::Azimuths; $az++) {
        $d = $cdType::TexelDirection($az, $el); $b = CdBase $d[1]; $q = $el * ($cdType::Azimuths + 1) + $az
        $s0 = (CdShown ($b + $p0.Texels[$q] * $cdK)).Luminance; $s1 = (CdShown ($b + $p1.Texels[$q] * $cdK)).Luminance
        $most = [Math]::Max($most, [Math]::Abs([Math]::Log($s1 / $s0, 2)))
        if ($el -ge 1) { $most1 = [Math]::Max($most1, [Math]::Abs([Math]::Log($s1 / $s0, 2))) }
    } }
    $cdMoves += ("{0}: {1:F3} stop ({2:F3} from the row over the horizon up: the horizon's row skims the city)" -f $m[0], $most, $most1)
}
Write-Host ("note  Cinematic's city glow, a redo ({0} m moved): the largest change on screen {1}, eased over {2} s" -f $cdType::MoveStep, ($cdMoves -join '; '), $cdType::EaseSeconds)

# Spokes: just over the skyline (rows 0-3), the most two neighbouring azimuth columns differ on screen (total over the base),
# for the 270-m grid city seen from outside -- rays skimming single cells would show as streaks: within the city's span
# (both texels at least 0.9 of the row's most: its flat middle) and at its edge (the square city's own fall, 5.6 deg a texel).
$cdSpokes = @()
foreach ($m in @(@('30 m up, 8 km off', 30.0), @('300 m up, 8 km off', 300.0))) {
    $p = $cdType::Build($cdBig, -11000.0, $m[1], 0.0, 0.0); $most = 0.0; $edge = 0.0; $w = $cdType::Azimuths + 1
    for ($el = 0; $el -le 3; $el++) {
        $top = 0.0; for ($az = 0; $az -lt $cdType::Azimuths; $az++) { $top = [Math]::Max($top, $p.Texels[$el * $w + $az].Luminance) }
        for ($az = 0; $az -lt $cdType::Azimuths; $az++) {
            $d = $cdType::TexelDirection($az, $el); $b = CdBase $d[1]
            $s0 = (CdShown ($b + $p.Texels[$el * $w + $az] * $cdK)).Luminance; $s1 = (CdShown ($b + $p.Texels[$el * $w + $az + 1] * $cdK)).Luminance
            $r = [Math]::Abs([Math]::Log($s1 / $s0, 2))
            if ($p.Texels[$el * $w + $az].Luminance -ge 0.9 * $top -and $p.Texels[$el * $w + $az + 1].Luminance -ge 0.9 * $top) { $most = [Math]::Max($most, $r) } else { $edge = [Math]::Max($edge, $r) }
        }
    }
    $cdSpokes += ("{0}: within the span {1:F3} stop, at its edge {2:F3}" -f $m[0], $most, $edge)
    if ($m[1] -eq 30.0) { $cdSpokeIn = $most }
}
Check "Cinematic's city glow: no spokes just over the skyline (rows 0-3, neighbouring azimuths) within a 270-m grid city's flat middle seen from 8 km, under 0.15 stop (the flat middle's own grid alignment and flank; its edge is the square city's own fall)" ($cdSpokeIn -lt 0.15) ($cdSpokes -join '; ')

# A dark tower 6 km off in front of the dome: its unlit face (a scene grey shown .047 as the reference's dark roofs) with the night
# air's 12% of what is round it (the glow beside it) against the sky beside it (the base + the reference's glow at 2 deg).
$cdSine2 = [Math]::Sin(2.0 * [Math]::PI / 180); $cdSky2 = (CdBase $cdSine2) + ($cdType::Sample(($cdType::Build($cdDown, 0.0, 30.0, -8000.0, 0.0)).Texels, [double[]]@(0.0, $cdSine2, 1.0))) * $cdK
$cdNoAir = NsChain 0.0 0.0 (NsTable -18.0)
$cdTower = $nsType::Shown(((Rgb 0.112 0.112 0.112) + $cdSky2 * 0.12), $cdNoAir); $cdSkyShown = (CdShown $cdSky2)
Write-Host ("note  Cinematic's city glow, a dark tower 6 km off against the dome at 2 deg: the tower {0:F4}, the sky beside it {1:F4} on screen ({2:+0.00;-0.00} stop against it; the night air adds {3:F4} to the tower)" -f `
    $cdTower.Luminance, $cdSkyShown.Luminance, [Math]::Log($cdTower.Luminance / $cdSkyShown.Luminance, 2), ($nsType::Shown(((Rgb 0.112 0.112 0.112) + $cdSky2 * 0.12), $cdNoAir).Luminance - $nsType::Shown((Rgb 0.112 0.112 0.112), $cdNoAir).Luminance))


# The lamps' haze at night (2026-11-22, the author with four night reference pictures: "the haze around the lights ...
# especially when on hazy days"): GlarePass.HaloFactor, its haze from Air.HazeShare (the game's fog and the Visibility row).
$hz = @(@(100.0, 0.0), @(100.0, 0.5), @(100.0, 1.0), @(30.0, 0.0), @(10.0, 0.0), @(0.8, 0.0)) | ForEach-Object { $airType::HazeShare($_[0], $_[1]) }
Check "the air's haze: 0 in the clearest air (100 km, no fog), 1 in the thickest fog, rising as the Visibility row falls (30 / 10 / 0.8 km)" `
    (($hz[0] -eq 0.0) -and ([Math]::Abs($hz[2] - 1.0) -lt 1e-9) -and ($hz[3] -gt 0.0) -and ($hz[4] -gt $hz[3]) -and ([Math]::Abs($hz[5] - 1.0) -lt 1e-9)) ("{0:F3} {1:F3} {2:F3} {3:F3} {4:F3} {5:F3}" -f $hz[0], $hz[1], $hz[2], $hz[3], $hz[4], $hz[5])
Write-Host ("note  the air's haze at 100 km with fog 0 / 50% / 100%: {0:F3} / {1:F3} / {2:F3}; at 30 / 10 / 0.8 km, no fog: {3:F3} / {4:F3} / {5:F3}" -f $hz[0], $hz[1], $hz[2], $hz[3], $hz[4], $hz[5])
$glareType = $asm.GetType('RealLight.Lighting.GlarePass', $true)
$oldHalo = { param($n, $fog, $rain) 1.0 + $n * (0.5 + 1.5 * $fog + 1.0 * $rain) }
$hBad = @()
foreach ($c in @(@(1.0, 0.0, 0.0), @(1.0, 1.0, 0.0), @(1.0, 0.0, 0.5), @(0.0, 1.0, 1.0), @(0.4, 1.0, 0.3))) {
    $new = $glareType::HaloFactor([single]$c[0], [single]$airType::HazeShare(100.0, $c[1]), [single]$c[2])
    $old = & $oldHalo $c[0] $c[1] $c[2]
    if ([Math]::Abs($new - $old) -gt 1e-5) { $hBad += "n $($c[0]) fog $($c[1]) rain $($c[2]): $new for $old" }
}
Check "the lamps' halos as before in clear air, in the thickest fog and in rain (the Visibility row at its top), none by day" ($hBad.Count -eq 0) ($hBad -join "; ")
Write-Host ("note  the lamps' halos at night, clear: x{0:F2}; Visibility 30 km x{1:F2}, 10 km x{2:F2}; fog 50% x{3:F2} (before x{4:F2}); thickest fog x{5:F2}" -f `
    $glareType::HaloFactor(1, 0, 0), $glareType::HaloFactor(1, [single]$hz[3], 0), $glareType::HaloFactor(1, [single]$hz[4], 0), $glareType::HaloFactor(1, [single]$hz[1], 0), (& $oldHalo 1.0 0.5 0.0), $glareType::HaloFactor(1, 1, 0))

# FSR's picture against the frame's (FsrCheck, off Direct3D 11), at 16 x 16: what stops it, and a black frame, where a match says nothing.
$fcType = $asm.GetType('RealLight.Lighting.FsrCheck', $true)
function Grey16([int]$up, [int]$down) {
    $c = [Activator]::CreateInstance([UnityEngine.Color32[]], 256)
    for ($i = 0; $i -lt 256; $i++) { $v = [byte]$(if ($i -lt 128) { $down } else { $up }); $c[$i] = New-Object UnityEngine.Color32 $v, $v, $v, 255 }
    return , $c
}
$fcDay = Grey16 200 60; $fcNight = Grey16 28 9; $fcBlack = Grey16 0 0
$fcOff = @(@($fcDay, $fcDay), @($fcDay, $fcBlack), @($fcDay, (Grey16 60 200)), @($fcNight, $fcBlack), @($fcBlack, $fcDay)) | ForEach-Object { $fcType::Apart($_[0], $_[1]) }
Check "FSR's picture: the frame itself passes; black, upside down, black at night or light on a black frame do not" `
    (($fcOff[0] -eq 0) -and (@($fcOff[1..4] | Where-Object { $_ -le $fcType::Most }).Count -eq 0)) (($fcOff | ForEach-Object { "{0:P0}" -f $_ }) -join ", ")
Check "... and a black frame is not said to be checked, a night's or a day's is" `
    ($fcType::Dark($fcBlack) -and -not $fcType::Dark($fcNight) -and -not $fcType::Dark($fcDay)) ""

Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
