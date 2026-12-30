# The tone SHADER (RealLight/Tone) against the mod's CPU model (Lighting\Tone.cs), in numbers (no
# pictures): the table as TonePass sets it at a low sun (the strongest tone, the grade on), colours
# through the shader (within 0.2% of Tone.Apply), and a camera's picture through the image effect
# added last into an 8-bit sRGB target as the game's picture is after its tonemapper (within 1.5
# codes) -- drawn by Unity 5.6 (UnityProject\Assets\Editor\ToneShaderTest.cs); and the definition
# (Lighting\Definition.cs) through the pass's own three steps on a picture with dots and a sky. Run after
# build-bundle.ps1 (the shader compiles) and a DLL build:
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-tone-shader.ps1

param(
    [string]$Dll = (Join-Path $PSScriptRoot "..\RealLight\bin\Debug\LightAndShade.dll"),
    [string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe",
    [double]$Sun = 1.0
)
. (Join-Path $PSScriptRoot "unity-api.ps1")

$managed = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
$project = Join-Path $PSScriptRoot "..\UnityProject"
[void][System.Reflection.Assembly]::LoadFrom("$managed\UnityEngine.dll")
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Dll))
$toneType = $asm.GetType('RealLight.Lighting.Tone', $true)
$rgbType = $asm.GetType('RealLight.Lighting.Rgb', $true)
$inv = [System.Globalization.CultureInfo]::InvariantCulture
function N([double]$v) { return $v.ToString("R", $inv) }
function Rgb([double]$r, [double]$g, [double]$b) { return [Activator]::CreateInstance($rgbType, [object[]]@($r, $g, $b)) }
function Code([double]$y) { $y = [Math]::Max(0.0, [Math]::Min(1.0, $y)); return 255.0 * $(if ($y -le 0.0031308) { 12.92 * $y } else { 1.055 * [Math]::Pow($y, 1 / 2.4) - 0.055 }) }
function Lin([double]$c) { if ($c -le 0.04045) { return $c / 12.92 } return [Math]::Pow(($c + 0.055) / 1.055, 2.4) }

$failed = 0
$lines = New-Object System.Collections.Generic.List[string]
$table = $toneType::Table($Sun, 1.0, 1.0)
$lines.Add("range " + (N $toneType::From) + " " + (N (1.0 / ($toneType::To - $toneType::From))) + " " + (N ($toneType::Size - 1)) + " 0")
for ($i = 0; $i -lt $toneType::Size; $i++) { $lines.Add("table $i " + (N $table[$i * 4]) + " " + (N $table[$i * 4 + 1]) + " " + (N $table[$i * 4 + 2]) + " " + (N $table[$i * 4 + 3])) }
$colours = @(@(0, 0, 0), @(0.0003, 0.0003, 0.0003), @(0.002, 0.002, 0.002), @(0.02, 0.015, 0.01), @(0.0884, 0.0884, 0.0884), @(0.2227, 0.2227, 0.2227),
    @(0.5, 0.4, 0.3), @(0.25, 0.35, 0.6), @(0.891, 0.891, 0.891), @(1, 1, 1), @(0.9, 0.2, 0.05))
foreach ($c in $colours) { $lines.Add("colour " + (N $c[0]) + " " + (N $c[1]) + " " + (N $c[2])) }
$backgrounds = @(@(0.01, 0.01, 0.01), @(0.05, 0.04, 0.03), @(0.2227, 0.2227, 0.2227), @(0.6, 0.65, 0.7))
foreach ($c in $backgrounds) { $lines.Add("background " + (N $c[0]) + " " + (N $c[1]) + " " + (N $c[2])) }
# The definition at DLSS 5's strength, its blur for the test's 288-pixel-tall picture.
$defType = $asm.GetType('RealLight.Lighting.Definition', $true)
$lines.Add("definition " + (N $defType::Dark) + " " + (N $defType::Bright) + " " + (N $defType::Lift) + " 1")
$sigma = [float]0; $taps = 0; $step = [float]0
$defType::Blur(288, [ref]$sigma, [ref]$taps, [ref]$step)
$lines.Add("blur " + (N $sigma) + " " + $taps + " " + (N $step))
# The dusk and night tone (2026-11-19): its table at the sunset (0 deg), the dusk (-4) and the night
# (-18) at 100%, and colours through it: greys at its dark / mid / high levels, then coloured ones.
$groundSets = @(0.0, -4.0, -18.0, 45.0) # the last: the day tone (Tone.DayTable, 2026-12-27)
$groundTabs = @()
for ($s = 0; $s -lt $groundSets.Count; $s++) {
    $gt = if ($s -eq 3) { $toneType::DayTable(1.0) } else { $toneType::GroundTable($groundSets[$s], 1.0) }; $groundTabs += , $gt
    for ($i = 0; $i -lt $toneType::Size; $i++) { $lines.Add("groundtable $s $i " + (N $gt[$i * 4]) + " " + (N $gt[$i * 4 + 1]) + " " + (N $gt[$i * 4 + 2]) + " " + (N $gt[$i * 4 + 3])) }
}
$groundColours = @(@(0.011049, 0.011049, 0.011049), @(0.088388, 0.088388, 0.088388), @(0.5, 0.5, 0.5),
    @(0.05, 0.04, 0.03), @(0.1646, 0.1086, 0.0735), @(0.27, 0.06, 0.015), @(0.0335, 0.0255, 0.0752), @(0.62, 0.55, 0.42), @(0.55, 0.62, 0.72), @(0.95, 0.93, 0.9), @(1, 1, 1))
foreach ($c in $groundColours) { $lines.Add("groundcolour " + (N $c[0]) + " " + (N $c[1]) + " " + (N $c[2])) }
# The Quick settings' grade (2026-12-09, Lighting\Grade.cs): (contrast, gamma, saturation, warmth) sets as TonePass.SetGrade
# writes them; the first neutral (not drawn: the colour back to the bit), then each slider alone at both ends, then all at once.
$gradeType = $asm.GetType('RealLight.Lighting.Grade', $true)
$gradeSets = @(@(1, 1, 1, 0), @(1.5, 1, 1, 0), @(0.5, 1, 1, 0), @(1, 2, 1, 0), @(1, 0.5, 1, 0), @(1, 1, 2, 0), @(1, 1, 0, 0),
    @(1, 1, 1, 1), @(1, 1, 1, -1), @(1.25, 1.3, 1.4, 0.35), @(0.8, 0.85, 0.6, -0.5))
foreach ($s in $gradeSets) {
    $warm = $gradeType::WarmthGains([double]$s[3])
    $on = if ($gradeType::IsNeutral([double]$s[0], [double]$s[1], [double]$s[2], [double]$s[3])) { 0 } else { 1 }
    $lines.Add("grade " + (N ([float]$s[0])) + " " + (N ([float](1.0 / $s[1]))) + " " + (N ([float]$s[2])) + " $on " + (N ([float]$warm.R)) + " " + (N ([float]$warm.G)) + " " + (N ([float]$warm.B)))
}
$gradeColours = @(@(0, 0, 0), @(0.002, 0.002, 0.002), @(0.0331, 0.0331, 0.0331), @(0.2140, 0.2140, 0.2140), @(0.5, 0.4, 0.3), @(0.25, 0.35, 0.6),
    @(0.9, 0.2, 0.05), @(1, 1, 1), @(1.6, 1.2, 0.7))
foreach ($c in $gradeColours) { $lines.Add("gradecolour " + (N $c[0]) + " " + (N $c[1]) + " " + (N $c[2])) }
[System.IO.File]::WriteAllLines((Join-Path $project "tone-test-input.txt"), $lines)

$out = Join-Path $project "tone-test-output.txt"
if (Test-Path $out) { Remove-Item $out -Force }
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "ToneShaderTest.Run",
    "-logFile", "`"$(Join-Path $project 'tone-test.log')`"")
Test-UnityApi (Join-Path $project "tone-test.log")
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\tone-test.log"; exit 1 }
$got = Get-Content $out
$got | Where-Object { $_ -like "shader *" -or $_ -like "EXCEPTION*" } | ForEach-Object { Write-Host $_ }
if ($got | Where-Object { $_ -like "EXCEPTION*" -or $_ -like "*MISSING*" -or $_ -like "*supported=False*" }) { $failed++ }

function Parse([string[]]$q, [int]$at) { return @([double]::Parse($q[$at], $inv), [double]::Parse($q[$at + 1], $inv), [double]::Parse($q[$at + 2], $inv)) }

# (1) The colours: within 0.2% (+1e-6) of the CPU's (float exp2 and log2 on the GPU).
$i = 0
foreach ($line in ($got | Where-Object { $_ -like "colour *" })) {
    $q = $line.Split(' ')
    $in = Parse $q 1; $g = Parse $q 5
    $e = $toneType::Apply((Rgb $in[0] $in[1] $in[2]), $table)
    $worst = 0.0
    foreach ($k in 0..2) { $want = @($e.R, $e.G, $e.B)[$k]; $worst = [Math]::Max($worst, [Math]::Abs($g[$k] - $want) / ([Math]::Abs($want) + 1e-6 / 0.002)) }
    $ok = $worst -lt 0.002
    if (-not $ok) { $failed++ }
    Write-Host ("{0}  tone ({1,7} {2,7} {3,7})  shader {4,8:F5} {5,8:F5} {6,8:F5}  model {7,8:F5} {8,8:F5} {9,8:F5}  off {10:P3}" -f `
        $(if ($ok) { "ok  " } else { "FAIL" }), $in[0], $in[1], $in[2], $g[0], $g[1], $g[2], $e.R, $e.G, $e.B, $worst)
    $i++
}
if ($i -ne $colours.Count) { Write-Host "FAIL  $i of $($colours.Count) colours came back"; $failed++ }

# (2) The camera's picture through the effect added last: the 8-bit picture before, through the
# CPU model, against the 8-bit picture after, within 1.5 codes.
$i = 0
foreach ($line in ($got | Where-Object { $_ -like "camera *" })) {
    $q = $line.Split(' ')
    $b = Parse $q 1; $a = Parse $q 5
    $e = $toneType::Apply((Rgb (Lin $b[0]) (Lin $b[1]) (Lin $b[2])), $table)
    $want = @((Code $e.R), (Code $e.G), (Code $e.B)); $have = @(($a[0] * 255), ($a[1] * 255), ($a[2] * 255))
    $worst = 0.0; foreach ($k in 0..2) { $worst = [Math]::Max($worst, [Math]::Abs($have[$k] - $want[$k])) }
    $changed = [Math]::Abs($a[0] - $b[0]) + [Math]::Abs($a[1] - $b[1]) + [Math]::Abs($a[2] - $b[2])
    $ok = $worst -le 1.5 -and ($changed -gt 0 -or $worst -le 0.5)
    if (-not $ok) { $failed++ }
    Write-Host ("{0}  camera, codes {1,3:F0} {2,3:F0} {3,3:F0} -> {4,3:F0} {5,3:F0} {6,3:F0}  model {7,5:F1} {8,5:F1} {9,5:F1}  off {10:F2} codes" -f `
        $(if ($ok) { "ok  " } else { "FAIL" }), ($b[0] * 255), ($b[1] * 255), ($b[2] * 255), $have[0], $have[1], $have[2], $want[0], $want[1], $want[2], $worst)
    $i++
}
if ($i -ne $backgrounds.Count) { Write-Host "FAIL  $i of $($backgrounds.Count) camera pictures came back"; $failed++ }

# (3) The definition (the tone none): the surroundings' stops the blur gave -- on flat ground far
# from the squares and right under the sky the ground's own (the sky left out), at a square's
# centre between the ground's and the square's, near the share of a 4 x 4-block square under the
# Gaussian -- and each point's change against Definition.Change with them (the block's stops the
# square's own); the sky untouched, the colour's ratios kept.
$ground = [Math]::Log(0.2, 2)
# A 4-texel square centred under a Gaussian of $sigma texels: the share per axis (erf, Abramowitz
# and Stegun 7.1.26), squared.
$z = 2.0 / ($sigma * [Math]::Sqrt(2.0)); $t = 1.0 / (1.0 + 0.3275911 * $z)
$erf = 1.0 - (((((1.061405429 * $t - 1.453152027) * $t) + 1.421413741) * $t - 0.284496736) * $t + 0.254829592) * $t * [Math]::Exp(-$z * $z)
$share = $erf * $erf
$i = 0
foreach ($line in ($got | Where-Object { $_ -like "definition *" })) {
    $q = $line.Split(' ')
    $name = $q[1]; $before = [double]::Parse($q[2], $inv); $after = [double]::Parse($q[3], $inv)
    $r = [double]::Parse($q[4], $inv); $b = [double]::Parse($q[5], $inv); $around = [double]::Parse($q[6], $inv)
    $near = [Math]::Log($before, 2)
    $wantAround = $(if ($name -eq 'flat' -or $name -eq 'under-sky') { $ground } elseif ($name -eq 'sky') { $around } else { $ground + $share * ($near - $ground) })
    $aroundOk = [Math]::Abs($around - $wantAround) -le $(if ($name -eq 'flat' -or $name -eq 'under-sky') { 0.005 } else { 0.06 * [Math]::Abs($near - $ground) })
    $want = $(if ($name -eq 'sky') { 0.0 } else { $defType::Change($near, $around, $before, 1.0) })
    $have = [Math]::Log([Math]::Max($after, 1e-9) / $before, 2)
    $ok = $aroundOk -and [Math]::Abs($have - $want) -le 0.01 -and [Math]::Abs($r - $after) -le 1e-5 + 1e-4 * $after -and [Math]::Abs($b - $after) -le 1e-5 + 1e-4 * $after
    if (-not $ok) { $failed++ }
    Write-Host ("{0}  definition, {1,-10} {2,6:F3} -> {3,8:F5}: {4,6:F3} stops, model {5,6:F3}; surroundings {6,6:F3} stops, want {7,6:F3}" -f `
        $(if ($ok) { "ok  " } else { "FAIL" }), $name, $before, $after, $have, $want, $around, $wantAround)
    $i++
}
if ($i -ne 5) { Write-Host "FAIL  $i of 5 definition points came back"; $failed++ }

# (3b) At the horizon the definition fades by the haze's own weight (by the real sky's day weight): none where the ground is
# hazed whole into the sky, half half way, all of it inside the map and at night.
$i = 0
foreach ($line in ($got | Where-Object { $_ -like "hazed *" })) {
    $q = $line.Split(' ')
    $w = [double]::Parse($q[2], $inv); $before = [double]::Parse($q[3], $inv); $full = [double]::Parse($q[4], $inv); $after = [double]::Parse($q[5], $inv)
    $want = (1.0 - $w) * [Math]::Log($full / $before, 2)
    $have = [Math]::Log([Math]::Max($after, 1e-9) / $before, 2)
    $ok = [Math]::Abs($have - $want) -le 0.002
    if (-not $ok) { $failed++ }
    Write-Host ("{0}  definition, {1,-10} hazed {2,4:P0}: {3,6:F3} stops, want {4,6:F3}" -f $(if ($ok) { "ok  " } else { "FAIL" }), $q[1], $w, $have, $want)
    $i++
}
if ($i -ne 20) { Write-Host "FAIL  $i of 20 hazed points came back"; $failed++ }

# (4) Trees and grass keep the share they are given of the deepening, and the lift; the solid square beside them what it had.
$i = 0
foreach ($line in ($got | Where-Object { $_ -like "trees *" })) {
    $q = $line.Split(' ')
    $keep = [double]::Parse($q[1], $inv); $before = [double]::Parse($q[2], $inv); $after = [double]::Parse($q[3], $inv); $around = [double]::Parse($q[4], $inv)
    $brightWas = [double]::Parse($q[5], $inv); $brightNow = [double]::Parse($q[6], $inv)
    $d = [Math]::Log($before, 2) - $around
    $want = $keep * $defType::Dark * $d + $defType::Lift * (1.0 - $before)
    $have = [Math]::Log([Math]::Max($after, 1e-9) / $before, 2)
    $ok = [Math]::Abs($have - $want) -le 0.015 -and [Math]::Abs($brightNow - $brightWas) -le 1e-4
    if (-not $ok) { $failed++ }
    Write-Host ("{0}  definition on trees at {1:P0}: {2,6:F3} stops, model {3,6:F3}; a solid square beside them {4:F5} -> {5:F5}" -f $(if ($ok) { "ok  " } else { "FAIL" }), $keep, $have, $want, $brightWas, $brightNow)
    $i++
}
if ($i -ne 2) { Write-Host "FAIL  $i of 2 tree cases came back"; $failed++ }

# (4b) A silhouette (2026-12-06, the dark rim round backlit trees at sunset): a dark square off the blocks' grid, at the
# ground's depth (a window in its wall: the definition as fitted) and 10 stops of depth in front of the ground (a palm
# before the sea). In front: inside the square and on the far ground the model holds (Change with the pixel's own stops
# and its surroundings, within 0.02 stop), and the ground beside the square changes as the far ground does (within 0.03
# stop: no rim from the blocks, no aura from the surroundings). At one depth the old law: the ground beside the window
# deepened by it, below the far ground.
$toneText = [System.IO.File]::ReadAllText((Join-Path $PSScriptRoot "..\UnityProject\Assets\RealLight\Tone.shader"))
$sigmaTied = [regex]::Match($toneText, '#define DEF_DEPTH_SIGMA ([\d.]+)')
$keepTied = [regex]::Match($toneText, '#define DEF_DEPTH_KEEP ([\d.]+)')
$aroundTied = [regex]::Match($toneText, '#define DEF_AROUND_SIGMA ([\d.]+)')
$tiedOk = $sigmaTied.Success -and $keepTied.Success -and $aroundTied.Success -and
    [Math]::Abs([double]::Parse($sigmaTied.Groups[1].Value, $inv) - $defType::DepthSigma) -lt 1e-9 -and
    [Math]::Abs([double]::Parse($keepTied.Groups[1].Value, $inv) - $defType::DepthKeep) -lt 1e-12 -and
    [Math]::Abs([double]::Parse($aroundTied.Groups[1].Value, $inv) - $defType::AroundSigma) -lt 1e-9
if (-not $tiedOk) { $failed++ }
Write-Host ("{0}  definition: Tone.shader's DEF_DEPTH_SIGMA / DEF_DEPTH_KEEP / DEF_AROUND_SIGMA are Definition.DepthSigma / DepthKeep / AroundSigma ({1} / {2} / {3})" -f $(if ($tiedOk) { "ok  " } else { "FAIL" }), $sigmaTied.Groups[1].Value, $keepTied.Groups[1].Value, $aroundTied.Groups[1].Value)
$edges = @{}
foreach ($line in ($got | Where-Object { $_ -like "edge *" })) {
    $q = $line.Split(' ')
    $edges["$($q[1]) $($q[2])"] = @([double]::Parse($q[3], $inv), [double]::Parse($q[4], $inv), [double]::Parse($q[5], $inv))
}
if ($edges.Count -ne 18) { Write-Host "FAIL  $($edges.Count) of 18 silhouette points came back"; $failed++ }
else {
    $changeOf = { param($e) [Math]::Log([Math]::Max($e[1], 1e-9) / $e[0], 2) }
    $farNear = & $changeOf $edges["near 450"]
    $farSame = & $changeOf $edges["same 450"]
    foreach ($x in 320, 450) {
        $n = $edges["near $x"]
        $have = & $changeOf $n
        $want = $defType::Change([Math]::Log($n[0], 2), $n[2], $n[0], 1.0)
        $ok = [Math]::Abs($have - $want) -le 0.02
        if (-not $ok) { $failed++ }
        Write-Host ("{0}  definition, silhouette x {1} (in front, away from the edge): {2,6:F3} stops (model {3,6:F3}; surroundings {4,6:F3})" -f $(if ($ok) { "ok  " } else { "FAIL" }), $x, $have, $want, $n[2])
    }
    foreach ($x in 341, 342, 343, 345, 348, 352, 360) {
        $have = & $changeOf $edges["near $x"]
        $same = & $changeOf $edges["same $x"]
        $ok = [Math]::Abs($have - $farNear) -le 0.03
        if (-not $ok) { $failed++ }
        Write-Host ("{0}  definition, silhouette x {1}: the ground beside it {2,6:F3} stops, the far ground {3,6:F3} (at the window's depth {4,6:F3})" -f $(if ($ok) { "ok  " } else { "FAIL" }), $x, $have, $farNear, $same)
    }
    # At one depth (a window in its wall) the definition as fitted: the wall just beside the dark window stands above its
    # surroundings less than the far wall does (the window is in them), so it keeps more: the dip a few pixels out.
    $dip = (& $changeOf $edges["same 345"]) - $farSame
    $ok = $dip -lt -0.03
    if (-not $ok) { $failed++ }
    Write-Host ("{0}  definition, window at the wall's depth: the wall 4 px out {1:F3} stops from the far wall's (the old law kept)" -f $(if ($ok) { "ok  " } else { "FAIL" }), $dip)
}
# (5) The engine: trees and grass's share made before the final pass on a legacy deferred camera,
# the right way up. Picture rows from the bottom; each quarter holds a quad or the empty sky.
$line = $got | Where-Object { $_ -like "thin *" } | Select-Object -First 1
if (-not $line) { Write-Host "FAIL  no thin line came back"; $failed++ } else {
    $q = $line.Split(' ') | Select-Object -Skip 1 | ForEach-Object { [double]::Parse($_, $inv) }
    Write-Host ("deferred camera, thin share by quarter (blocks' rows 16 then 48, columns 32 then 96): {0:F3} {1:F3} {2:F3} {3:F3}" -f $q[0], $q[1], $q[2], $q[3])
    $ok = ($q | Measure-Object -Maximum).Maximum -ge 0.99 -and ($q | Where-Object { $_ -ge 0.99 }).Count -eq 1
    $flip = $q[3] -lt 0.99
    if (-not $ok) { $failed++ }
    Write-Host ("{0}  deferred camera: the normals' alpha read before the final pass, one quarter thin ({1})" -f $(if ($ok) { "ok  " } else { "FAIL" }), $(if ($flip) { "upside down in the texture: as the depth" } else { "upper right as drawn" }))
}

# (6) The dusk and night tone, drawn on the ground only: the ground row within 0.2% of Tone.Apply with
# its table; off (flag 0) the colour as it came; the SKY row with it on the very same as with it off;
# greys at its levels on the reference's colours (the sunset's and the dusk's three, the night's highlights).
$gTargets = @{ '0|0' = @(0.43, 0.32, 0.26); '0|1' = @(0.39, 0.29, 0.32); '0|2' = @(0.40, 0.33, 0.27);
               '1|0' = @(0.30, 0.29, 0.41); '1|1' = @(0.30, 0.29, 0.41); '1|2' = @(0.43, 0.33, 0.24); '2|2' = @(0.43, 0.31, 0.26) }
$i = 0; $perSet = @{}
foreach ($line in ($got | Where-Object { $_ -like "ground *" })) {
    $q = $line.Split(' ')
    $set = [int]$q[1]; $in = Parse $q 2; $g = Parse $q 6; $off = Parse $q 10; $sky = @($q[14], $q[15], $q[16]); $skyOff = @($q[18], $q[19], $q[20])
    $k = $perSet[$set]; if ($k -eq $null) { $k = 0 }; $perSet[$set] = $k + 1
    $e = if ($set -eq 3) { $toneType::ApplyDay((Rgb $in[0] $in[1] $in[2]), $groundTabs[3]) } else { $toneType::Apply((Rgb $in[0] $in[1] $in[2]), $groundTabs[$set]) }
    $worst = 0.0; $offWorst = 0.0
    foreach ($c in 0..2) {
        $want = @($e.R, $e.G, $e.B)[$c]; $worst = [Math]::Max($worst, [Math]::Abs($g[$c] - $want) / ([Math]::Abs($want) + 1e-6 / 0.002))
        $offWorst = [Math]::Max($offWorst, [Math]::Abs($off[$c] - $in[$c]) / ([Math]::Abs($in[$c]) + 1e-6))
    }
    $skySame = ($sky -join ' ') -eq ($skyOff -join ' ')
    $sum = $g[0] + $g[1] + $g[2]; $share = "{0:F3}/{1:F3}/{2:F3}" -f ($g[0] / $sum), ($g[1] / $sum), ($g[2] / $sum)
    $target = $gTargets["$set|$k"]; $onTarget = $true; $tNote = ''
    if ($k -lt 3 -and $target -ne $null) {
        $dev = [Math]::Max([Math]::Abs($g[0] / $sum - $target[0]), [Math]::Max([Math]::Abs($g[1] / $sum - $target[1]), [Math]::Abs($g[2] / $sum - $target[2])))
        $onTarget = $dev -le 0.006; $tNote = " target {0:F2}/{1:F2}/{2:F2} off {3:F4}" -f $target[0], $target[1], $target[2], $dev
    }
    $yIn = 0.2126 * $in[0] + 0.7152 * $in[1] + 0.0722 * $in[2]; $yOut = 0.2126 * $g[0] + 0.7152 * $g[1] + 0.0722 * $g[2]
    $ok = $worst -lt 0.002 -and $offWorst -lt 1e-5 -and $skySame -and $onTarget -and [Math]::Abs($yOut / $yIn - 1) -lt 1e-3
    if (-not $ok) { $failed++ }
    Write-Host ("{0}  dusk tone, set {1} ({2,5} deg), ({3:F4} {4:F4} {5:F4}) -> {6} model off {7:P3}; off {8:E1}; sky the same: {9}; luminance x{10:F4}{11}" -f `
        $(if ($ok) { "ok  " } else { "FAIL" }), $set, $groundSets[$set], $in[0], $in[1], $in[2], $share, $worst, $offWorst, $skySame, ($yOut / $yIn), $tNote)
    $i++
}
if ($i -ne $groundSets.Count * $groundColours.Count) { Write-Host "FAIL  $i of $($groundSets.Count * $groundColours.Count) dusk tone colours came back"; $failed++ }
# ... and the night as TonePass sets it (the tone's table all 0, the colour passed through): the sky
# row the very colour that came in, to the bit; the ground row the night's dusk tone.
$i = 0
foreach ($line in ($got | Where-Object { $_ -like "groundkeep *" })) {
    $q = $line.Split(' ')
    $inText = ($q[1..3] -join ' '); $skyText = ($q[5..7] -join ' '); $in = Parse $q 1; $g = Parse $q 9
    $e = $toneType::Apply((Rgb $in[0] $in[1] $in[2]), $groundTabs[2])
    $worst = 0.0; foreach ($c in 0..2) { $want = @($e.R, $e.G, $e.B)[$c]; $worst = [Math]::Max($worst, [Math]::Abs($g[$c] - $want) / ([Math]::Abs($want) + 1e-6 / 0.002)) }
    $ok = $skyText -eq $inText -and $worst -lt 0.002
    if (-not $ok) { $failed++ }
    Write-Host ("{0}  dusk tone at night, the tone's table all 0: sky ({1}) -> ({2}) the same: {3}; ground off the model {4:P3}" -f $(if ($ok) { "ok  " } else { "FAIL" }), $inText, $skyText, ($skyText -eq $inText), $worst)
    $i++
}
if ($i -ne $groundColours.Count) { Write-Host "FAIL  $i of $($groundColours.Count) night pass-through colours came back"; $failed++ }

# (7) The Quick settings' grade: set 0 (neutral, not drawn) gives the colour back to the bit; every other set within 0.3%
# (+2e-5: the power's floor near black) of Grade.Apply; and, from the model, the ends do what their names say (a grey's
# luminance kept by the warmth, black and white kept by gamma and contrast).
$i = 0
foreach ($line in ($got | Where-Object { $_ -like "grade *" })) {
    $q = $line.Split(' ')
    $set = [int]$q[1]; $inText = ($q[2..4] -join ' '); $outText = ($q[6..8] -join ' '); $in = Parse $q 2; $g = Parse $q 6
    $s = $gradeSets[$set]
    if ($set -eq 0) {
        $ok = $outText -eq $inText
        $note = "neutral: the same to the bit: $ok"
    } else {
        $e = $gradeType::Apply((Rgb $in[0] $in[1] $in[2]), [double]$s[0], [double]$s[1], [double]$s[2], [double]$s[3])
        $worst = 0.0; foreach ($c in 0..2) { $want = @($e.R, $e.G, $e.B)[$c]; $worst = [Math]::Max($worst, [Math]::Abs($g[$c] - $want) / ([Math]::Abs($want) + 2e-5 / 0.003)) }
        $ok = $worst -lt 0.003 -and -not ($g | Where-Object { [double]::IsNaN($_) -or [double]::IsInfinity($_) })
        $note = "({0:F4} {1:F4} {2:F4}) model off {3:P3}" -f $g[0], $g[1], $g[2], $worst
    }
    if (-not $ok) { $failed++ }
    Write-Host ("{0}  grade {1} (contrast {2}, gamma {3}, saturation {4}, warmth {5}), ({6}) -> {7}" -f $(if ($ok) { "ok  " } else { "FAIL" }), $set, $s[0], $s[1], $s[2], $s[3], $inText, $note)
    $i++
}
if ($i -ne $gradeSets.Count * $gradeColours.Count) { Write-Host "FAIL  $i of $($gradeSets.Count * $gradeColours.Count) graded colours came back"; $failed++ }
$mid = 0.2140
foreach ($w in @(-1.0, 1.0)) {
    $e = $gradeType::Apply((Rgb $mid $mid $mid), 1.0, 1.0, 1.0, $w)
    $y = 0.2126 * $e.R + 0.7152 * $e.G + 0.0722 * $e.B
    $ok = [Math]::Abs($y / $mid - 1) -lt 1e-6 -and $(if ($w -gt 0) { $e.R -gt $e.B } else { $e.B -gt $e.R })
    if (-not $ok) { $failed++ }
    Write-Host ("{0}  model: warmth {1:+0;-0} turns a grey {2} with its luminance kept (x{3:F6})" -f $(if ($ok) { "ok  " } else { "FAIL" }), $w, $(if ($w -gt 0) { "orange" } else { "blue" }), ($y / $mid))
}
foreach ($k in @(@(1.5, 1.0), @(0.5, 1.0), @(1.0, 2.0), @(1.0, 0.5))) {
    $black = $gradeType::Apply((Rgb 0 0 0), $k[0], $k[1], 1.0, 0.0); $white = $gradeType::Apply((Rgb 1 1 1), $k[0], $k[1], 1.0, 0.0)
    $grey = $gradeType::Apply((Rgb $mid $mid $mid), $k[0], $k[1], 1.0, 0.0); $dark = $gradeType::Apply((Rgb 0.05 0.05 0.05), $k[0], $k[1], 1.0, 0.0)
    $want = if ($k[1] -gt 1) { $grey.G -gt $mid } elseif ($k[1] -lt 1) { $grey.G -lt $mid } elseif ($k[0] -gt 1) { $dark.G -lt 0.05 } else { $dark.G -gt 0.05 }
    # Within 5e-5 (a hundredth of an 8-bit code): the powers' floor (Grade.Tiny) under a contrast of 0.5 leaves white 0.999989.
    $ok = $black.G -lt 5e-5 -and [Math]::Abs($white.G - 1) -lt 5e-5 -and $want
    if (-not $ok) { $failed++ }
    Write-Host ("{0}  model: contrast {1}, gamma {2}: black {3:E1}, white {4:F6}, display mid-grey {5:F4} -> {6:F4}, a dark grey 0.05 -> {7:F4}" -f $(if ($ok) { "ok  " } else { "FAIL" }), $k[0], $k[1], $black.G, $white.G, $mid, $grey.G, $dark.G)
}

# (8) Clouds keep their whites (2026-12-30): over the sky by day, and over the ground from up at the clouds; anything else is toned
# as ever (the ground seen from the city, the twilight, no cover, the dark tones).
$i = 0
foreach ($line in ($got | Where-Object { $_ -like "cloud *" })) {
    $q = $line.Split(' ')
    $cover = [double]::Parse($q[3], $inv); $in = [double]::Parse($q[4], $inv); $g = [double]::Parse($q[5], $inv)
    $toned = $toneType::Apply((Rgb $in $in $in), $table).G
    $t = [Math]::Max(0.0, [Math]::Min(1.0, ($in - 0.2) / 0.25)); $bright = $t * $t * (3 - 2 * $t)
    $keeps = $(if ($q[1] -eq 'twilight' -or ($q[1] -eq 'city' -and $q[2] -eq 'ground')) { 0.0 } else { $cover * $bright })
    $want = $toned + ($in - $toned) * $keeps
    $ok = [Math]::Abs($g - $want) -le 0.002 * $want + 1e-6
    if (-not $ok) { $failed++ }
    Write-Host ("{0}  cloud, {1,-8} over the {2,-6} cover {3:F1}, {4:F2} -> {5:F4} (want {6:F4}, toned {7:F4})" -f $(if ($ok) { "ok  " } else { "FAIL" }), $q[1], $q[2], $cover, $in, $g, $want, $toned)
    $i++
}
if ($i -ne 126) { Write-Host "FAIL  $i of 126 cloud points came back"; $failed++ }
# ... Cinematic's day tone: none on whole cloud, some on half, more on bare ground.
$day = @($got | Where-Object { $_ -like "cloudday *" } | ForEach-Object { [double]::Parse($_.Split(' ')[2], $inv) })
$ok = $day.Count -eq 3 -and $day[2] -lt 1e-6 -and $day[1] -gt 1e-4 -and $day[0] -gt $day[1]
if (-not $ok) { $failed++ }
Write-Host ("{0}  the day tone's change under cloud cover 0, 0.5, 1: {1}" -f $(if ($ok) { "ok  " } else { "FAIL" }), (($day | ForEach-Object { $_.ToString("E2", $inv) }) -join ", "))
# ... and the same at any render size (Dynamic Resolution, Lumina), two sizes in one frame, the white still a white.
$i = 0
foreach ($line in ($got | Where-Object { $_ -like "cloudsize *" })) {
    $q = $line.Split(' '); $most = [double]::Parse($q[2], $inv); $kept = [double]::Parse($q[3], $inv)
    $ok = $most -lt 1e-5 -and [Math]::Abs($kept - 1.0) -lt 1e-3
    if (-not $ok) { $failed++ }
    Write-Host ("{0}  cloud whites under Dynamic Resolution, rendered at x{1}: off the plain size by {2:E1}, white kept at {3:F4}" -f $(if ($ok) { "ok  " } else { "FAIL" }), ([double]$q[1] / 2), $most, $kept)
    $i++
}
if ($i -ne 4) { Write-Host "FAIL  $i of 4 render sizes came back"; $failed++ }

Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
