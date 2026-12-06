# Offline checks of Light and Shade's stars (Lighting\StarSky.cs -- pure code), against the BUILT mod DLL and the game's own star
# catalogue (StarsData, read out of resources.assets as the game's Resources.Load would):
#
#   dotnet build RealLight/RealLight.csproj -p:Deploy=false
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-stars.ps1
#
# Covered: the catalogue (count, the non-stars left out, named stars' magnitudes and colours, its frame); the colour chain
# (B-V -> temperature -> sRGB); the sky's brightness (dark sky, twilight, moon, the city) and the limiting magnitude it gives;
# the galactic frame; the faint stars; how a star is shown (Peak, Over); the twinkle; where the sky's axes go.

param(
    [string]$Dll = (Join-Path $PSScriptRoot "..\RealLight\bin\Debug\LightAndShade.dll"),
    [string]$Assets = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\resources.assets"
)

$managed = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
[void][System.Reflection.Assembly]::LoadFrom("$managed\UnityEngine.dll")
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Dll))
$sky = $asm.GetType('RealLight.Lighting.StarSky', $true)
$nightType = $asm.GetType('RealLight.Lighting.StarSky+Night', $true)
$failed = 0

function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}

# ---- the game's catalogue: a TextAsset named StarsData, its bytes 9110 x 24 -------------------------------------------------
$b = [IO.File]::ReadAllBytes($Assets)
$name = [Text.Encoding]::ASCII.GetBytes("StarsData")
$want = 9110 * 24
$data = $null
for ($i = 4; $i -lt $b.Length - 40 -and $data -eq $null; $i++) {
    if ($b[$i] -ne 0x53 -or $b[$i + 4] -ne 0x73) { continue }
    $hit = $true
    for ($k = 0; $k -lt $name.Length; $k++) { if ($b[$i + $k] -ne $name[$k]) { $hit = $false; break } }
    if (-not $hit -or [BitConverter]::ToInt32($b, $i - 4) -ne 9) { continue }
    $p = $i + 9; while ($p % 4 -ne 0) { $p++ }
    if ([BitConverter]::ToInt32($b, $p) -eq $want) { $data = New-Object byte[] $want; [Array]::Copy($b, $p + 4, $data, 0, $want) }
}
Check "the game's catalogue found in resources.assets (StarsData, 9110 x 24 bytes)" ($data -ne $null) ""
if ($data -eq $null) { Write-Host "$failed check(s) FAILED"; exit 1 }

function Get-Raw([int]$hr, [int]$k) { return [BitConverter]::ToSingle($data, (($hr - 1) * 6 + $k) * 4) }
function Get-Mag([int]$hr) { $l = 0.22 * (Get-Raw $hr 3) + 0.707 * (Get-Raw $hr 4) + 0.071 * (Get-Raw $hr 5); return $sky::MagnitudeZero - 2.5 * [Math]::Log10($l) }
function Get-Colour([int]$hr) { return $sky::ColourOf($sky::TemperatureOf($sky::ColourIndexFromHue([Math]::Log((Get-Raw $hr 5) / (Get-Raw $hr 3))))) }

$stars = $sky::ReadCatalogue($data)
Check "the catalogue read: its 9110 entries less the 14 non-stars at one position" ($stars.Count -eq 9096) ("{0} stars" -f $stars.Count)
$named = @(@(2491, 'Sirius', -1.46), @(2326, 'Canopus', -0.74), @(7001, 'Vega', 0.03), @(5340, 'Arcturus', -0.05), @(424, 'Polaris', 1.98), @(1713, 'Rigel', 0.13), @(4730, 'Acrux A', 1.33))
$worst = 0.0; $at = ''
foreach ($n in $named) { $d = [Math]::Abs((Get-Mag $n[0]) - $n[2]); if ($d -gt $worst) { $worst = $d; $at = $n[1] } }
Check "named stars' V from the catalogue's light (Sirius, Canopus, Vega, Arcturus, Polaris, Rigel, Acrux A): within 0.25 mag" ($worst -lt 0.25) ("worst {0:F2} ({1})" -f $worst, $at)
$bright6 = 0; foreach ($s in $stars) { if ($s.Magnitude -lt 6.0) { $bright6++ } }
$expect6 = $sky::CountBrighterThan(6.0)
Check "stars brighter than 6 against the count law (10^(0.48 m + 0.8))" ([Math]::Abs($bright6 / $expect6 - 1) -lt 0.3) ("{0} against {1:F0}" -f $bright6, $expect6)
Check "the catalogue's frame: Polaris within 1.5 deg of its pole (B1950 89.0)" ((Get-Raw 424 2) -gt [Math]::Cos(1.5 * [Math]::PI / 180)) ("sin(dec) {0:F5}" -f (Get-Raw 424 2))

# ---- colours ---------------------------------------------------------------------------------------------------------------
$t0 = $sky::TemperatureOf(0.0); $tsun = $sky::TemperatureOf(0.65)
Check "Ballesteros: B-V 0 ~ 10000 K, the sun's 0.65 ~ 5800 K" ([Math]::Abs($t0 - 10100) -lt 300 -and [Math]::Abs($tsun - 5780) -lt 100) ("{0:F0} K, {1:F0} K" -f $t0, $tsun)
$w = $sky::ColourOf(6504.0)
Check "a 6504 K black body near white in sRGB (D65 lies just off the locus): channels within 6%" ([Math]::Max([Math]::Abs($w.R - 1), [Math]::Max([Math]::Abs($w.G - 1), [Math]::Abs($w.B - 1))) -lt 0.06) ("{0:F3} {1:F3} {2:F3}" -f $w.R, $w.G, $w.B)
$bet = Get-Colour 2061; $rig = Get-Colour 1713; $sir = Get-Colour 2491
Check "Betelgeuse orange (r > g > b, b/r < 0.5), Rigel blue-white (b > r), Sirius near white (b/r 1.0..1.6)" `
    ($bet.R -gt $bet.G -and $bet.G -gt $bet.B -and $bet.B / $bet.R -lt 0.5 -and $rig.B -gt $rig.R -and $sir.B / $sir.R -gt 1.0 -and $sir.B / $sir.R -lt 1.6) `
    ("Betelgeuse {0:F2} {1:F2} {2:F2}, Rigel {3:F2} {4:F2} {5:F2}, Sirius {6:F2} {7:F2} {8:F2}" -f $bet.R, $bet.G, $bet.B, $rig.R, $rig.G, $rig.B, $sir.R, $sir.G, $sir.B)
$lumOk = $true; foreach ($s in $stars) { if ([Math]::Abs($s.Colour.Luminance - 1) -gt 1e-6) { $lumOk = $false; break } }
Check "every star's colour at luminance 1 (its light is its magnitude's alone)" $lumOk ""

# ---- the sky's brightness and the limit ------------------------------------------------------------------------------------
Check "nL <-> mag/arcsec2 round trip (Krisciunas and Schaefer's conversion)" ([Math]::Abs($sky::MagPerArcsec2($sky::Nanolamberts(19.3)) - 19.3) -lt 1e-9) ""
$l22 = $sky::LimitingMagnitude(22.0); $l18 = $sky::LimitingMagnitude(18.0)
Check "the limit: a 22.0 sky ~6.6, an 18.0 city sky ~4.0" ([Math]::Abs($l22 - 6.62) -lt 0.05 -and [Math]::Abs($l18 - 3.97) -lt 0.05) ("{0:F2}, {1:F2}" -f $l22, $l18)
Check "the dark sky brighter toward the horizon (van Rhijn x extinction): zenith 21.9" `
    ([Math]::Abs($sky::MagPerArcsec2($sky::DarkSky(1.0)) - 21.9) -lt 1e-6 -and $sky::DarkSky(0.1) -gt 1.5 * $sky::DarkSky(1.0)) `
    ("zenith {0:F2}, 6 deg up {1:F2} mag/arcsec2" -f $sky::MagPerArcsec2($sky::DarkSky(1.0)), $sky::MagPerArcsec2($sky::DarkSky(0.1)))

function New-Night([double]$sun, [double]$pollution, [double]$share, [bool]$moon, [double]$moonUp, [double]$phase) {
    $n = [Activator]::CreateInstance($nightType)
    $n.Twilight = $sky::TwilightZenith($sun)
    $n.Pollution = $sky::PollutionZenith($pollution, $share)
    $n.MoonOn = $moon
    $h = $moonUp * [Math]::PI / 180
    $n.MoonX = [Math]::Cos($h); $n.MoonY = [Math]::Sin($h); $n.MoonZ = 0.0
    $n.MoonPhase = $phase
    return $n
}
function Zenith($n) { return $sky::LimitAt($n, 0.0, 1.0, 0.0) }

Write-Host "  the twilight (no moon, no city): the limit at the zenith"
$prev = -99.0; $mono = $true; $line = ''
foreach ($h in -1, -3, -6, -9, -12, -15, -18, -24) {
    $lim = Zenith (New-Night $h 0.0 0.0 $false 0 0)
    if ($lim -lt $prev - 1e-9) { $mono = $false }
    $prev = $lim
    $line += ("  {0}: {1:F2}" -f $h, $lim)
}
Write-Host $line
$l6 = Zenith (New-Night -6 0 0 $false 0 0); $l9 = Zenith (New-Night -9 0 0 $false 0 0); $l12 = Zenith (New-Night -12 0 0 $false 0 0); $l18 = Zenith (New-Night -18 0 0 $false 0 0)
Check "the twilight: the limit only rises as the sun sinks; at -6 the brightest only (< 1), -9 the first to third magnitudes, -12 past 4, -18 the dark sky's (6.4..6.7)" `
    ($mono -and $l6 -lt 1.0 -and $l9 -gt 0.5 -and $l9 -lt 4.0 -and $l12 -gt 4.0 -and $l18 -gt 6.4 -and $l18 -lt 6.7) ("-6 {0:F2}, -9 {1:F2}, -12 {2:F2}, -18 {3:F2}" -f $l6, $l9, $l12, $l18)

$p0 = Zenith (New-Night -30 0.0 0.5 $false 0 0); $pd = Zenith (New-Night -30 0.4 0.5 $false 0 0); $p1 = Zenith (New-Night -30 1.0 1.0 $false 0 0)
Check "the city: 0% the dark sky's limit, the default 40% (a suburb, share 50%) 5..6, 100% downtown ~3" `
    ([Math]::Abs($p0 - $l18) -lt 0.05 -and $pd -gt 5.0 -and $pd -lt 6.0 -and $p1 -gt 2.5 -and $p1 -lt 3.6) ("{0:F2}, {1:F2}, {2:F2}" -f $p0, $pd, $p1)

$full = New-Night -30 0.0 0.0 $true 50 0; $newm = New-Night -30 0.0 0.0 $true 50 180
$skyFull = $sky::MagPerArcsec2($sky::SkyAt($full, 0.0, 1.0, 0.0))
Check "the moon: full 50 deg up brightens the zenith to 17.5..19.5 mag/arcsec2 (Krisciunas and Schaefer) and takes > 1 mag off the limit; new: < 0.1" `
    ($skyFull -gt 17.5 -and $skyFull -lt 19.5 -and ($l18 - (Zenith $full)) -gt 1.0 -and ($l18 - (Zenith $newm)) -lt 0.1) ("zenith {0:F2} mag/arcsec2, limit {1:F2} (new {2:F2})" -f $skyFull, (Zenith $full), (Zenith $newm))
$set = New-Night -30 0.0 0.0 $true -5 0
Check "the moon set: no light of it" ([Math]::Abs((Zenith $set) - (Zenith (New-Night -30 0 0 $false 0 0))) -lt 1e-9) ""
$near = $sky::LimitAt($full, [Math]::Cos(55 * [Math]::PI / 180), [Math]::Sin(55 * [Math]::PI / 180), 0.0)
$far = $sky::LimitAt($full, -[Math]::Cos(40 * [Math]::PI / 180), [Math]::Sin(40 * [Math]::PI / 180), 0.0)
Check "the moon's sky brighter near it: the limit 5 deg from it lower than 90 deg away" ($near -lt $far) ("{0:F2} against {1:F2}" -f $near, $far)
$low = $sky::LimitAt((New-Night -30 0 0 $false 0 0), 0.0, [Math]::Sin(5 * [Math]::PI / 180), 1.0)
Check "toward the horizon fewer stars (the air's dimming and its brighter sky): 5 deg up the limit > 1 mag under the zenith's" (($l18 - $low) -gt 1.0) ("{0:F2}" -f $low)

# ---- the galaxy ------------------------------------------------------------------------------------------------------------
function Get-Galactic([double[]]$v) {
    $c = $sky::GalacticCentre; $n90 = $sky::GalacticNinety; $pl = $sky::GalacticPole
    $x = $v[0] * $c[0] + $v[1] * $c[1] + $v[2] * $c[2]; $y = $v[0] * $n90[0] + $v[1] * $n90[1] + $v[2] * $n90[2]; $z = $v[0] * $pl[0] + $v[1] * $pl[1] + $v[2] * $pl[2]
    return @(([Math]::Atan2($y, $x) * 180 / [Math]::PI), ([Math]::Asin([Math]::Max(-1.0, [Math]::Min(1.0, $z))) * 180 / [Math]::PI))
}
function Get-Star([int]$hr) { return [double[]]@((Get-Raw $hr 0), (Get-Raw $hr 1), (Get-Raw $hr 2)) }
$deneb = Get-Galactic (Get-Star 7924); $sirG = Get-Galactic (Get-Star 2491); $polG = Get-Galactic (Get-Star 424); $antG = Get-Galactic (Get-Star 6134)
$l360 = $deneb[0]; if ($l360 -lt 0) { $l360 += 360 }
Check "the galactic frame (B1950): Deneb l 84 b +2, Sirius b -9, Polaris b +26.5, Antares l 351.9 b +15.1 (within 1.5 deg)" `
    ([Math]::Abs($l360 - 84.3) -lt 1.5 -and [Math]::Abs($deneb[1] - 2.0) -lt 1.5 -and [Math]::Abs($sirG[1] + 8.9) -lt 1.5 -and [Math]::Abs($polG[1] - 26.5) -lt 1.5 -and [Math]::Abs($antG[0] + 8.1) -lt 1.5 -and [Math]::Abs($antG[1] - 15.1) -lt 1.5) `
    ("Deneb {0:F1} {1:F1}, Sirius b {2:F1}, Polaris b {3:F1}, Antares {4:F1} {5:F1}" -f $l360, $deneb[1], $sirG[1], $polG[1], $antG[0], $antG[1])
Check "the Milky Way: brightest at the centre (its peak), a fifth or less 20 deg off the plane, a quarter of the peak opposite the centre on it" `
    ([Math]::Abs($sky::MilkyWay(0, 0) - $sky::MilkyWayPeak) -lt 1e-9 -and $sky::MilkyWay(90, 20) -lt 0.2 * $sky::MilkyWay(90, 0) -and [Math]::Abs($sky::MilkyWay(180, 0) / $sky::MilkyWayPeak - 0.25) -lt 0.01) ""

# ---- the faint stars -------------------------------------------------------------------------------------------------------
$faint = $sky::Faint(1977)
$expect = $sky::CountBrighterThan($sky::FaintestMagnitude) - $sky::CountBrighterThan($sky::CatalogueComplete)
$inPlane = 0; $atPole = 0; $magOk = $true
foreach ($s in $faint) {
    $g = Get-Galactic ([double[]]@($s.X, $s.Y, $s.Z))
    if ([Math]::Abs($g[1]) -lt 10) { $inPlane++ } elseif ([Math]::Abs($g[1]) -gt 60) { $atPole++ }
    if ($s.Magnitude -lt $sky::CatalogueComplete - 1e-9 -or $s.Magnitude -gt $sky::FaintestMagnitude + 1e-9) { $magOk = $false }
}
# Per steradian: |b| < 10 is 0.1736 of the sphere, |b| > 60 is 0.1340.
$ratio = ($inPlane / 0.1736) / ($atPole / 0.1340)
Check "the faint stars: the count law's 6.5..7.8, the same every load, about three times as dense along the plane as at its poles" `
    ($faint.Count -eq [Math]::Round($expect) -and $magOk -and $ratio -gt 2.2 -and $ratio -lt 3.2 -and ($sky::Faint(1977))[123].X -eq $faint[123].X) ("{0} stars, plane / poles {1:F2}" -f $faint.Count, $ratio)

# ---- how a star is shown ---------------------------------------------------------------------------------------------------
$shown = [Func[double, double]] { param($r) return $r / (1.0 + $r) }
$behind = 0.004
$atLimit = $sky::Over($shown, $behind, 0.035, $false); $cap = $sky::Over($shown, $behind, 0.92, $true)
Check "Over: the radiance shown 0.035 over the sky behind it, and the one shown at 0.92 (a Reinhard curve)" `
    ([Math]::Abs($shown.Invoke($behind + $atLimit) - $shown.Invoke($behind) - 0.035) -lt 1e-6 -and [Math]::Abs($shown.Invoke($behind + $cap) - 0.92) -lt 1e-6) ("{0:G4}, {1:G4}" -f $atLimit, $cap)
$lim = 5.5
$pk = @(); foreach ($m in 6.0, 5.5, 4.0, 2.0, 0.0, -1.0, -1.5) { $pk += $sky::Peak($m, $lim, $atLimit, $cap) }
$monoP = $true; for ($i = 1; $i -lt $pk.Count; $i++) { if ($pk[$i] -lt $pk[$i - 1] - 1e-12) { $monoP = $false } }
Check "Peak: none past the limit, brighter by magnitude, the cap from the brightest on" `
    ($pk[0] -eq 0 -and $monoP -and [Math]::Abs($pk[5] - $cap) -lt 1e-9 -and [Math]::Abs($pk[6] - $cap) -lt 1e-9) (($pk | ForEach-Object { "{0:G3}" -f $_ }) -join ' ')
$moonT = $asm.GetType('RealLight.Lighting.Moon', $true); $gtT = $asm.GetType('RealLight.Lighting.GameTonemap', $true)
$authorTone = $gtT.GetProperty('Author').GetValue($null, $null)
$capLine = ''; $capOk = $true
foreach ($share in 0.0, 1.0) {
    $curve = [Func[double, double]] { param($r) $moonT::ShownAs($authorTone, $share, $r) }.GetNewClosure()
    $capR = $sky::CapOver($curve, 0.004); $limR = $sky::Over($curve, 0.004, $sky::AtLimit, $false); $moonR = $moonT::RadianceShownAs($authorTone, $share, $moonT::Shown)
    $shownCap = $curve.Invoke(0.004 + $capR)
    if (-not ($capR -lt 1e3 -and $shownCap -le $sky::Cap + 1e-6 -and $limR -lt $capR)) { $capOk = $false }
    $capLine += ("picture share {0}: limit {1:G3}, brightest {2:G3} shown {3:F3} (the moon's highlands {4:G3}); " -f $share, $limR, $capR, $shownCap, $moonR)
}
Check "the brightest star through the game's own curves (the camera's tonemapper, Light and Shade's picture): a finite radiance, shown at most the cap" $capOk $capLine
Check "Twinkle: 8% at the zenith, more toward the horizon, at most 60%; 0 off" `
    ([Math]::Abs($sky::Twinkle(1.0, 1.0) - 0.08) -lt 1e-9 -and $sky::Twinkle(3.0, 1.0) -gt 0.4 -and $sky::Twinkle(5.0, 1.0) -le 0.6 -and $sky::Twinkle(5.0, 0.0) -eq 0) ""

# ---- the frame -------------------------------------------------------------------------------------------------------------
$okAxes = $true; $worstAxes = 0.0
foreach ($ra in 0.0, 37.0, 123.4, 270.0) {
    $ax = $null; $ay = $null; $az = $null
    $args3 = [object[]]@($ra, $ax, $ay, $az)
    [void]$sky.GetMethod('Axes').Invoke($null, $args3)
    $ax = $args3[1]; $ay = $args3[2]; $az = $args3[3]
    $a = $ra * [Math]::PI / 180
    $sx = $ax[0] * [Math]::Cos($a) + $ay[0] * [Math]::Sin($a); $sy = $ax[1] * [Math]::Cos($a) + $ay[1] * [Math]::Sin($a); $sz = $ax[2] * [Math]::Cos($a) + $ay[2] * [Math]::Sin($a)
    $e = [Math]::Abs($sx) + [Math]::Abs($sy) + [Math]::Abs($sz + 1)
    # East of the sun (RA + 90) where the sun stood a quarter day earlier: (0, -1, 0) before the turn.
    $ex = -$ax[0] * [Math]::Sin($a) + $ay[0] * [Math]::Cos($a); $ey = -$ax[1] * [Math]::Sin($a) + $ay[1] * [Math]::Cos($a); $ez = -$ax[2] * [Math]::Sin($a) + $ay[2] * [Math]::Cos($a)
    $e += [Math]::Abs($ex) + [Math]::Abs($ey + 1) + [Math]::Abs($ez) + [Math]::Abs($az[0] - 1)
    if ($e -gt $worstAxes) { $worstAxes = $e }
}
Check "the sky's axes: the sun's RA onto the game's sun (0, 0, -1) before the turn, east of it onto (0, -1, 0), the pole onto +x" ($worstAxes -lt 1e-9) ("worst {0:E1}" -f $worstAxes)
$ra1 = $sky::SunRightAscension(0.0); $ra2 = $sky::SunRightAscension(365.2422 / 4)
Check "the sun's RA: 0 at a city's first day, a quarter turn a quarter year on" ([Math]::Abs($ra1) -lt 1e-9 -and [Math]::Abs($ra2 - 90) -lt 1e-6) ("{0:F3}, {1:F3}" -f $ra1, $ra2)

Write-Host ""
if ($failed -gt 0) { Write-Host "$failed check(s) FAILED"; exit 1 }
Write-Host "all passed"
