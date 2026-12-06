# The game's own daylight (Lighting\GameLight.cs, DayNightProperties read off the IL on
# 2026-10-24) against what the game actually did, no game needed:
#
#   dotnet build RealLight/RealLight.csproj -p:Deploy=false
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-game-light.ps1
#
# The reference is the log of the capture of 2026-10-24 15:08 (the author's city, latitude 39):
# at each morning stop the clock, the drawn sun's height, the luminance of the sun the game drew
# and the light its ambient colours gave an up, a sideways and a down surface (read before Light and
# Shade wrote its own). The inputs are the ones the game had then: DayNightProperties as the log
# found it (exposure 0.681, Rayleigh 1.854, sky tint 0.09/0.21/0.86) with Render It!'s active
# profile ("REAL Light"): its sun intensity 6.5 (the log's 6.0 is read at load, before Render It!
# applies; 6.0 leaves every stop's sun a constant 19% short) and its four colour gradients.

param(
    [string]$Dll = (Join-Path $PSScriptRoot "..\RealLight\bin\Debug\LightAndShade.dll")
)

$managed = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
[void][System.Reflection.Assembly]::LoadFrom("$managed\UnityEngine.dll")
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Dll))
$gradientType = $asm.GetType('RealLight.Lighting.GameGradient', $true)
$inputsType = $asm.GetType('RealLight.Lighting.GameLightInputs', $true)
$gameType = $asm.GetType('RealLight.Lighting.GameLight', $true)
$sunType = $asm.GetType('RealLight.Capture.GameSun', $true)
$rgbType = $asm.GetType('RealLight.Lighting.Rgb', $true)
$failed = 0

function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}

function Gradient([object[]]$keys) {
    $g = [Activator]::CreateInstance($gradientType)
    foreach ($k in $keys) { [void]$g.Add32([double]$k[0], [int]$k[1], [int]$k[2], [int]$k[3]) }
    return $g
}

$p = [Activator]::CreateInstance($inputsType)
$p.Latitude = 39.0
$p.SunIntensity = 6.5; $p.Exposure = 0.681; $p.Rayleigh = 1.854
$p.TintR = 0.09; $p.TintG = 0.21; $p.TintB = 0.86
$p.LightColour = Gradient @(@(0.23, 36, 48, 58), @(0.26, 245, 173, 84), @(0.32, 249, 208, 144), @(0.5, 252, 222, 186), @(0.68, 249, 208, 144), @(0.74, 245, 173, 84), @(0.77, 36, 48, 58))
$p.SkyColour = Gradient @(@(0.225, 30, 32, 40), @(0.25, 55, 65, 63), @(0.28, 165, 179, 219), @(0.72, 148, 179, 219), @(0.75, 55, 65, 63), @(0.775, 28, 32, 40))
$p.EquatorColour = Gradient @(@(0.225, 26, 25, 36), @(0.25, 80, 70, 50), @(0.28, 102, 138, 168), @(0.72, 139, 140, 127), @(0.75, 80, 70, 50), @(0.775, 20, 25, 36))
$p.GroundColour = Gradient @(@(0.24, 20, 20, 20), @(0.27, 51, 51, 51), @(0.73, 51, 51, 51), @(0.76, 20, 20, 20))

# clock, the drawn sun's height, the game's sun luminance, its ambient on up / side / down.
$log = @(
    @('04:51:41', -1.5, 0.50, 0.039, 0.047, -0.002),
    @('05:00:00', 0.0, 1.83, 0.050, 0.065, -0.003),
    @('05:05:36', 1.0, 3.80, 0.072, 0.079, -0.003),
    @('05:11:16', 2.0, 7.29, 0.098, 0.095, -0.002),
    @('05:16:58', 3.0, 12.59, 0.130, 0.114, -0.001),
    @('05:25:38', 4.5, 13.75, 0.177, 0.136, 0.001),
    @('05:34:26', 6.0, 14.13, 0.231, 0.161, 0.004),
    @('05:46:22', 8.0, 14.64, 0.317, 0.198, 0.007),
    @('05:58:33', 10.0, 15.17, 0.333, 0.204, 0.008))

Write-Host ("{0,-9} {1,6} {2,6} | {3,13} | {4,23} | {5,23}" -f "clock", "sun", "model", "sun lum", "ambient up/side/down", "logged")
$worstSun = 0.0; $worstAmb = 0.0; $worstHeight = 0.0
foreach ($row in $log) {
    $c = [TimeSpan]::Parse($row[0]).TotalHours
    $t = $sunType::TimeOfDay($c, 5.0, 20.0)
    $g = $gameType::Compute($p, $t)
    $sun = $g.SunLinear($false).Luminance
    $up = [Activator]::CreateInstance($rgbType); $side = [Activator]::CreateInstance($rgbType); $down = [Activator]::CreateInstance($rgbType)
    $g.AmbientLight([ref]$up, [ref]$side, [ref]$down)
    $worstHeight = [Math]::Max($worstHeight, [Math]::Abs($g.SunElevation - $row[1]))
    if ($row[2] -gt 1.0) { $worstSun = [Math]::Max($worstSun, [Math]::Abs($sun / $row[2] - 1.0)) }
    foreach ($k in 0..2) {
        $mine = @($up.Luminance, $side.Luminance, $down.Luminance)[$k]
        $worstAmb = [Math]::Max($worstAmb, [Math]::Abs($mine - $row[3 + $k]))
    }
    Write-Host ("{0,-9} {1,6:F1} {2,6:F2} | {3,6:F2} {4,6:F2} | {5,7:F3} {6,7:F3} {7,7:F3} | {8,7:F3} {9,7:F3} {10,7:F3}" -f `
        $row[0], $row[1], $g.SunElevation, $sun, $row[2], $up.Luminance, $side.Luminance, $down.Luminance, $row[3], $row[4], $row[5])
}

Write-Host ""
Check "the sun's height from the clock" ($worstHeight -lt 0.05) ("worst {0:F3} deg off the drawn one" -f $worstHeight)
Check "the sun's light (where the log has two figures)" ($worstSun -lt 0.01) ("worst {0:P1} off" -f $worstSun)

# Not a check: the ambient from Render It!'s gradients comes out 2-3x too dark on the walls, and
# the log's negative "down" needs a black ground colour, which none of Render It!'s keys has. The
# game's ambient gradients at capture time came from elsewhere (Theme Mixer's mix, the theme), so
# its inputs need reading in the game. Light and Shade writes its own ambient over them anyway.
Write-Host ("note  the ambient from Render It!'s gradients is {0:F3} off the log's at worst: not the game's inputs then" -f $worstAmb)

# The defaults are the constructor's: BetaR at 680/550/440 with no tint is the game's known
# (0.005807, 0.01357, 0.03313).
$d = [Activator]::CreateInstance($inputsType)
$b = $gameType::BetaROf($d)
Check "BetaR at the constructor's wavelengths" ([Math]::Abs($b.R - 0.005807) -lt 2e-6 -and [Math]::Abs($b.G - 0.01357) -lt 2e-5 -and [Math]::Abs($b.B - 0.03313) -lt 3e-5) ("{0:F6} {1:F5} {2:F5}" -f $b.R, $b.G, $b.B)

# The sun's switch: on from 0.24 to 0.76 of the sun's day (5:46 and 18:14 on the sun's clock).
$off = $gameType::Compute($d, 5.7); $on = $gameType::Compute($d, 5.8)
Check "the sun switches on at 0.24 of the day" ((-not $off.SunOn) -and $on.SunOn) ("5.7 h {0}, 5.8 h {1}" -f $off.SunOn, $on.SunOn)

Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
