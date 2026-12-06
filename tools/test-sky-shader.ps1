# The real sky SHADER against the mod's CPU model, in numbers (no pictures): the uniforms as
# SkyOverlay sets them (no look since 2026-11-14: the sky IS the model), directions with the colour RealSky.Colour gives, the shader drawn by Unity
# 5.6 the way the mod draws it (UnityProject\Assets\Editor\SkyShaderTest.cs), every pixel read back
# and compared. Run after build-bundle.ps1 (the shader compiles) and a DLL build:
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-sky-shader.ps1
#
# Then the Cinematic look's violet night sky (pass 4, NightSkyShaderTest.cs in the same Editor folder) against NightSky's law,
# and Cinematic's sky (SkyStyleShaderTest.cs: the grade on pass 0, the navy night base of pass 5) against SkyStyle's.
#
# Passes when every direction is within 1% (relative) and the box in front of the camera is not
# painted over with sky.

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
$inv = [System.Globalization.CultureInfo]::InvariantCulture
function N([double]$v) { return $v.ToString("R", $inv) }

$failed = 0
$lines = New-Object System.Collections.Generic.List[string]
foreach ($case in @(@{ Sun = 50.0; Vis = 60.0 }, @{ Sun = 12.0; Vis = 15.0 }, @{ Sun = 30.0; Vis = 60.0 }, @{ Sun = 45.0; Vis = 100.0 }, @{ Sun = 2.0; Vis = 60.0 })) {
    $table = $tableType::Build($case.Vis, 0.15)
    $p = [Activator]::CreateInstance($paramsType)
    $bm = [Activator]::CreateInstance($rgbType, [object[]]@([double]0.0036, [double]0.0036, [double]0.0036))
    $f = $frameType::Compute($table, $p, [Math]::Sin($case.Sun * [Math]::PI / 180), $bm, 2.0)
    $sky = $skyType::Build($case.Sun, $skyType::TurbidityFor($case.Vis, 1.0), 0.15, $table.WhiteXyz, $f.ClearSkyLight)

    # The sun towards +x at its height; the uniforms as SkyOverlay.SetGlobals writes them (from
    # RealSky.Uniforms; brightness 1, opacity 1).
    $h = $case.Sun * [Math]::PI / 180
    $sun = [double[]]@(([Math]::Cos($h)), ([Math]::Sin($h)), 0.0)
    $lines.Clear()
    foreach ($u in $sky.Uniforms(1.0)) { $lines.Add($u.Name + " " + (N $u.X) + " " + (N $u.Y) + " " + (N $u.Z) + " " + (N $u.W)) }
    $lines.Add("_RLSunDir " + (N $sun[0]) + " " + (N $sun[1]) + " 0 1")
    $lines.Add("_RLSunDisc 0 0 0 " + (N ([Math]::Cos(0.8 * [Math]::PI / 180))))
    $lines.Add("_RLSkyParams 1 " + (N ([Math]::Cos(0.4 * [Math]::PI / 180))) + " 1 0")

    $expected = @()
    foreach ($d in @(@(0, 1, 0.0001), @(0, 0.0523, 1), @(0, 0.174, 1), @(0, 0.5, 1), @(-1, 0.3, 0.2), @(0.8, 0.35, 0.6), @(1, 0.17, -0.3), @(1, 0.1, 0.3))) {
        $v = [double[]]@($d[0], $d[1], $d[2]); $len = [Math]::Sqrt($v[0] * $v[0] + $v[1] * $v[1] + $v[2] * $v[2])
        $u = [double[]]@(($v[0] / $len), ($v[1] / $len), ($v[2] / $len))
        $c = $sky.Colour($u, $sun)
        $expected += , @($u, $c)
        $lines.Add("dir " + (N $u[0]) + " " + (N $u[1]) + " " + (N $u[2]))
    }
    [System.IO.File]::WriteAllLines((Join-Path $project "sky-test-input.txt"), $lines)

    $out = Join-Path $project "sky-test-output.txt"
    if (Test-Path $out) { Remove-Item $out -Force }
    $proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
        $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "SkyShaderTest.Run",
        "-logFile", "`"$(Join-Path $project 'sky-test.log')`"")
    Test-UnityApi (Join-Path $project 'sky-test.log')
    if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\sky-test.log"; exit 1 }
    $got = Get-Content $out
    Write-Host ("sun {0} deg, visibility {1} km, the model's own colour (no look): {2}" -f $case.Sun, $case.Vis, $got[0])

    $i = 0
    foreach ($line in ($got | Where-Object { $_ -like "dir *" })) {
        $q = $line.Split(' ')
        $g = @([double]::Parse($q[5], $inv), [double]::Parse($q[6], $inv), [double]::Parse($q[7], $inv))
        $e = $expected[$i][1]
        $worst = 0.0
        foreach ($k in 0..2) {
            $want = @($e.R, $e.G, $e.B)[$k]
            $rel = [Math]::Abs($g[$k] - $want) / [Math]::Max(1e-4, [Math]::Abs($want))
            if ($rel -gt $worst) { $worst = $rel }
        }
        $ok = $worst -lt 0.01
        if (-not $ok) { $failed++ }
        Write-Host ("{0}  dir ({1,6:F3} {2,6:F3} {3,6:F3})  shader {4,7:F4} {5,7:F4} {6,7:F4}  model {7,7:F4} {8,7:F4} {9,7:F4}  worst {10:P2}" -f `
            $(if ($ok) { "ok  " } else { "FAIL" }), $expected[$i][0][0], $expected[$i][0][1], $expected[$i][0][2], $g[0], $g[1], $g[2], $e.R, $e.G, $e.B, $worst)
        $i++
    }
    if ($i -ne $expected.Count) { Write-Host "FAIL  $i of $($expected.Count) directions came back"; $failed++ }

    $box = $got | Where-Object { $_ -like "box *" }
    if ($box) {
        $q = $box.Split(' ')
        $b = [double]::Parse($q[2], $inv) + [double]::Parse($q[3], $inv) + [double]::Parse($q[4], $inv)
        $ok = $b -lt 0.05
        if (-not $ok) { $failed++ }
        Write-Host ("{0}  a box in front of the camera is left alone (sum {1:F4}, black)" -f $(if ($ok) { "ok  " } else { "FAIL" }), $b)
    }
    else { Write-Host "FAIL  no box line"; $failed++ }
}


# ---- the Cinematic look's violet night sky (pass 4; NightSky, NightSkyOverlay, 2026-11-19) ----------------------
# The pass against NightSky's law: the glow alone at night (above, at and under the horizon), the floor over a real
# sky (pass 0 x its weight), no glow on what was drawn, a premultiplied layer over it, Dynamic Resolution's target
# swapped at onPreCull, and a dark roof under the skyline through the glare's composite (reported).
$ngType = $asm.GetType('RealLight.Lighting.NightSky', $true)
$ngChain = [Activator]::CreateInstance($asm.GetType('RealLight.Lighting.NightSky+Chain', $true))
$ngChain.Bypass = 0.0; $ngChain.Air = 0.24; $ngChain.Game = $asm.GetType('RealLight.Lighting.GameTonemap', $true)::Author; $ngChain.Tone = $null
$ngKnots = $ngType::Solve(1.0, $ngChain, [Activator]::CreateInstance($asm.GetType('RealLight.Lighting.NightSky+Knots', $true)))
$ngGate = 1.0
$ngTable = $tableType::Build(60.0, 0.15)
$ngP = [Activator]::CreateInstance($paramsType)
$ngBm = [Activator]::CreateInstance($rgbType, [object[]]@([double]0.0036, [double]0.0036, [double]0.0036))
$ngF = $frameType::Compute($ngTable, $ngP, [Math]::Sin(2.0 * [Math]::PI / 180), $ngBm, 2.0)
$ngSky = $skyType::Build(2.0, $skyType::TurbidityFor(60.0, 1.0), 0.15, $ngTable.WhiteXyz, $ngF.ClearSkyLight)
$ngH = 2.0 * [Math]::PI / 180
$ngSun = [double[]]@(([Math]::Cos($ngH)), ([Math]::Sin($ngH)), 0.0)
$ngDirs = @(@(0, 1, 0.0001), @(0, 0.5, 0.866), @(-0.6, 0.5, 0.62), @(0.85, 0.17, 0.5), @(1, 0.05, 0.1), @(-1, 0.02, 0.3), @(0, 0.0005, 1), @(0, -0.03, 1), @(0.3, -0.07, 1), @(0, -0.2, 1))
$ngUnits = @()
foreach ($dd in $ngDirs) { $vv = [double[]]@($dd[0], $dd[1], $dd[2]); $ll = [Math]::Sqrt($vv[0] * $vv[0] + $vv[1] * $vv[1] + $vv[2] * $vv[2]); $ngUnits += , [double[]]@(($vv[0] / $ll), ($vv[1] / $ll), ($vv[2] / $ll)) }
function NgRgb([double]$r, [double]$g, [double]$b) { return [Activator]::CreateInstance($rgbType, [object[]]@($r, $g, $b)) }
# The weight: so that the model at 30 deg up stands near the glow (the floor acts on some directions, not others).
$ngModel30 = $ngSky.Colour($ngUnits[1], $ngSun)
$ngWeight = 1.1 * $ngType::At($ngKnots, 0.5).Luminance / [Math]::Max(1e-9, $ngModel30.Luminance)
$ngLines = New-Object System.Collections.Generic.List[string]
foreach ($u in $ngSky.Uniforms(1.0)) { $ngLines.Add($u.Name + " " + (N $u.X) + " " + (N $u.Y) + " " + (N $u.Z) + " " + (N $u.W)) }
$ngLines.Add("_RLSunDir " + (N $ngSun[0]) + " " + (N $ngSun[1]) + " 0 1")
$ngLines.Add("_RLSunDisc 0 0 0 " + (N ([Math]::Cos(0.8 * [Math]::PI / 180))))
$ngLines.Add("_RLSkyParams 1 " + (N ([Math]::Cos(0.4 * [Math]::PI / 180))) + " " + (N $ngWeight) + " 0")
$ngLines.Add("_RLNightHorizon " + (N $ngKnots.Horizon.R) + " " + (N $ngKnots.Horizon.G) + " " + (N $ngKnots.Horizon.B) + " 0")
$ngLines.Add("_RLNightMid " + (N $ngKnots.Mid.R) + " " + (N $ngKnots.Mid.G) + " " + (N $ngKnots.Mid.B) + " 0")
$ngLines.Add("_RLNightHigh " + (N $ngKnots.High.R) + " " + (N $ngKnots.High.G) + " " + (N $ngKnots.High.B) + " 0")
$ngLines.Add("_RLNightParams " + (N $ngGate) + " 0 " + (N $ngType::BelowFade) + " " + (N $ngType::MidSine))
$ngLines.Add("weight " + (N $ngWeight)); $ngLines.Add("gate " + (N $ngGate))
$ngRoof = 0.112   # a roof shown Y 0.047 through Light and Shade's picture at night (the reference's dark roofs)
$ngLines.Add("roof " + (N $ngRoof)); $ngLines.Add("glare 0.06"); $ngLines.Add("air 0.24")
foreach ($uu in $ngUnits) { $ngLines.Add("dir " + (N $uu[0]) + " " + (N $uu[1]) + " " + (N $uu[2])) }
[System.IO.File]::WriteAllLines((Join-Path $project "night-test-input.txt"), $ngLines)
$ngOut = Join-Path $project "night-test-output.txt"
if (Test-Path $ngOut) { Remove-Item $ngOut -Force }
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "NightSkyShaderTest.Run",
    "-logFile", "`"$(Join-Path $project 'night-test.log')`"")
Test-UnityApi (Join-Path $project 'night-test.log')
Write-Host ""
if (-not (Test-Path $ngOut)) { Write-Host "FAIL  Unity wrote no night sky output (exit $($proc.ExitCode)); see UnityProject\night-test.log"; $failed++ }
else {
    $ngGot = Get-Content $ngOut
    Write-Host ("night sky (pass 4): {0}; knots (scene) horizon {1:F4} {2:F4} {3:F4} / 30 deg {4:F4} {5:F4} {6:F4} / zenith {7:F4} {8:F4} {9:F4}; the model x{10:F4} under the floor" -f `
        $ngGot[0], $ngKnots.Horizon.R, $ngKnots.Horizon.G, $ngKnots.Horizon.B, $ngKnots.Mid.R, $ngKnots.Mid.G, $ngKnots.Mid.B, $ngKnots.High.R, $ngKnots.High.G, $ngKnots.High.B, $ngWeight)
    if ($ngGot | Where-Object { $_ -like "EXCEPTION*" }) { Write-Host ("FAIL  " + (($ngGot | Where-Object { $_ -like "EXCEPTION*" }) -join ' ')); $failed++ }
    if ($ngGot[0] -notlike "*passes=6*") { Write-Host "FAIL  the sky shader has not 6 passes"; $failed++ }
    function NgParse($row, [int]$at) { $qq = $row.Split(' '); return [double[]]@([double]::Parse($qq[$at], $inv), [double]::Parse($qq[$at + 1], $inv), [double]::Parse($qq[$at + 2], $inv)) }
    function NgRel($a, $b) { $w = 0.0; foreach ($kk in 0..2) { $w = [Math]::Max($w, [Math]::Abs($a[$kk] - $b[$kk]) / [Math]::Max(2e-3, [Math]::Abs($b[$kk]))) }; return $w }
    $nightRows = @($ngGot | Where-Object { $_ -like "night *" }); $floorRows = @($ngGot | Where-Object { $_ -like "floor *" }); $modelRows = @($ngGot | Where-Object { $_ -like "model *" })
    $ngWorstNight = 0.0; $ngWorstFloor = 0.0; $ngWorstModel = 0.0; $ngActed = 0; $ngUp = 0
    for ($j = 0; $j -lt $ngUnits.Count; $j++) {
        $uu = $ngUnits[$j]
        $glow = $ngType::At($ngKnots, $uu[1])
        $wantN = $ngType::Added($glow, 0.0, $ngGate)
        $gotN = NgParse $nightRows[$j] 5
        $ngWorstNight = [Math]::Max($ngWorstNight, (NgRel $gotN @($wantN.R, $wantN.G, $wantN.B)))
        Write-Host ("  night elev {0,6:F2} deg: shader {1:F4} {2:F4} {3:F4}  law {4:F4} {5:F4} {6:F4}" -f ([Math]::Asin($uu[1]) * 180 / [Math]::PI), $gotN[0], $gotN[1], $gotN[2], $wantN.R, $wantN.G, $wantN.B)
        if ($uu[1] -gt 0.0) {
            $ngUp++
            $m = $ngSky.Colour($uu, $ngSun) * $ngWeight
            $add = $ngType::Added($glow, $m.Luminance, 1.0)
            if ($add.Luminance -gt 0.0) { $ngActed++ }
            $gotF = NgParse $floorRows[$j] 5; $gotM = NgParse $modelRows[$j] 5
            $ngWorstFloor = [Math]::Max($ngWorstFloor, (NgRel $gotF @(($m.R + $add.R), ($m.G + $add.G), ($m.B + $add.B))))
            $ngWorstModel = [Math]::Max($ngWorstModel, (NgRel $gotM @($m.R, $m.G, $m.B)))
            Write-Host ("  floor elev {0,6:F2} deg: shader {1:F4} {2:F4} {3:F4}  law {4:F4} {5:F4} {6:F4}  (model lum {7:F4}, glow {8:F4}{9})" -f ([Math]::Asin($uu[1]) * 180 / [Math]::PI), $gotF[0], $gotF[1], $gotF[2], `
                ($m.R + $add.R), ($m.G + $add.G), ($m.B + $add.B), $m.Luminance, $glow.Luminance, $(if ($add.Luminance -gt 0) { ', floor acting' } else { '' }))
        }
    }
    foreach ($pair in @(@('the glow alone at night (above, at and under the horizon; gone 8 deg under it) = NightSky.At x the gate, within 1%', $ngWorstNight),
                        @('over the real sky: the floor by luminance (model + what lifts it to the glow, nothing over a brighter one), within 1%', $ngWorstFloor),
                        @('the real sky alone (pass 0) still = the model, within 1%', $ngWorstModel))) {
        $okk = $pair[1] -lt 0.01; if (-not $okk) { $failed++ }
        Write-Host ("{0}  night sky: {1}  ->  worst {2:P2}" -f $(if ($okk) { "ok  " } else { "FAIL" }), $pair[0], $pair[1])
    }
    $okk = $ngActed -ge 1 -and $ngActed -lt $ngUp; if (-not $okk) { $failed++ }
    Write-Host ("{0}  night sky: the floor case has directions both under and over the glow  ->  acting on {1} of {2}" -f $(if ($okk) { "ok  " } else { "FAIL" }), $ngActed, $ngUp)
    $boxRow = $ngGot | Where-Object { $_ -like "box *" }; $bq = $boxRow.Split(' ')
    $onBox = [double]::Parse($bq[4], $inv); $aboveBox = [double]::Parse($bq[11], $inv)
    $okk = $onBox -lt 1e-6 -and $aboveBox -gt 0.05; if (-not $okk) { $failed++ }
    Write-Host ("{0}  night sky: no glow on what was drawn (a black box, the depth mask), the glow over it  ->  {1}" -f $(if ($okk) { "ok  " } else { "FAIL" }), ($boxRow -replace '^box ', ''))
    $mid30 = $ngType::At($ngKnots, 0.5)
    # The layer's colour as the shader gets it: a Color property is uploaded as sRGB -> linear in a linear project.
    $lay = foreach ($cv in 0.05, 0.04, 0.08) { if ($cv -le 0.04045) { $cv / 12.92 } else { [Math]::Pow(($cv + 0.055) / 1.055, 2.4) } }
    foreach ($row in ($ngGot | Where-Object { $_ -like "layer *" })) {
        $a = [double]::Parse($row.Split(' ')[1], $inv); $gotL = NgParse $row 3
        $wantL = @(($lay[0] * $a + (1 - $a) * $mid30.R), ($lay[1] * $a + (1 - $a) * $mid30.G), ($lay[2] * $a + (1 - $a) * $mid30.B))
        $rl = NgRel $gotL $wantL; $okk = $rl -lt 0.01; if (-not $okk) { $failed++ }
        Write-Host ("{0}  night sky: under a premultiplied layer at alpha {1}: layer + (1 - alpha) x the glow  ->  {2:F4} {3:F4} {4:F4} for {5:F4} {6:F4} {7:F4}" -f $(if ($okk) { "ok  " } else { "FAIL" }), $a, $gotL[0], $gotL[1], $gotL[2], $wantL[0], $wantL[1], $wantL[2])
    }
    $drWorst = 0.0; $drBack = $true; $drN = 0
    foreach ($row in ($ngGot | Where-Object { $_ -like "dr *" })) {
        $plain = NgParse $row 5
        foreach ($at in 9, 13, 17, 21) { $drWorst = [Math]::Max($drWorst, (NgRel (NgParse $row $at) $plain)) }
        if ($row -notlike "*target back True") { $drBack = $false }
        $drN++
    }
    $okk = $drWorst -lt 1e-4 -and $drBack -and $drN -eq $ngUnits.Count; if (-not $okk) { $failed++ }
    Write-Host ("{0}  night sky, Dynamic Resolution: the target swapped at onPreCull (33 px and 129 px for 65), twice a frame, resized between frames: the same light by direction ({1} directions), the target put back  ->  worst {2:E2}" -f $(if ($okk) { "ok  " } else { "FAIL" }), $drN, $drWorst)
    foreach ($row in ($ngGot | Where-Object { $_ -like "drbox *" })) {
        $q2 = $row.Split(' '); $most = [double]::Parse($q2[5], $inv); $abv = [double]::Parse($q2[7], $inv)
        $okk = $most -lt 1e-6 -and $abv -gt 0.05; if (-not $okk) { $failed++ }
        Write-Host ("{0}  night sky, Dynamic Resolution: the depth mask at {1} px (no glow on the box, the glow over it)  ->  {2} / {3:F4}" -f $(if ($okk) { "ok  " } else { "FAIL" }), $q2[1], $most, $abv)
    }
    $roofRow = $ngGot | Where-Object { $_ -like "roof *" }
    if (-not $roofRow) { Write-Host "FAIL  night sky: no roof line"; $failed++ }
    else {
        $picT = $asm.GetType('RealLight.Lighting.Picture', $true)
        $rq = $roofRow.Split(' ')
        Write-Host ("night sky, a dark roof 2.5 km off under the skyline (scene grey {0}, shown 0.047; skyline row {1}), through the glare (6%) and the night air (24%), without the glow -> with it, on screen (Light and Shade's picture):" -f $ngRoof, $rq[3])
        $ix = 4
        foreach ($label in 'below2', 'below6', 'below16', 'below40', 'above4', 'above40', 'above120') {
            while ($rq[$ix] -ne $label) { $ix++ }
            $w0 = [double[]]@([double]::Parse($rq[$ix + 1], $inv), [double]::Parse($rq[$ix + 2], $inv), [double]::Parse($rq[$ix + 3], $inv))
            $w1 = [double[]]@([double]::Parse($rq[$ix + 5], $inv), [double]::Parse($rq[$ix + 6], $inv), [double]::Parse($rq[$ix + 7], $inv))
            $s0 = $picT::Apply((NgRgb $w0[0] $w0[1] $w0[2])); $s1 = $picT::Apply((NgRgb $w1[0] $w1[1] $w1[2]))
            Write-Host ("  {0,-9} scene lum {1:F4} -> {2:F4}; shown Y {3:F4} -> {4:F4} ({5:+0.00;-0.00} stop)" -f $label, `
                (0.2126 * $w0[0] + 0.7152 * $w0[1] + 0.0722 * $w0[2]), (0.2126 * $w1[0] + 0.7152 * $w1[1] + 0.0722 * $w1[2]), $s0.Luminance, $s1.Luminance, [Math]::Log([Math]::Max($s1.Luminance, 1e-9) / [Math]::Max($s0.Luminance, 1e-9), 2))
        }
    }
}
Remove-Item (Join-Path $project "night-test-input.txt"), (Join-Path $project "night-test-output.txt") -ErrorAction SilentlyContinue


# ---- Cinematic's sky (SkyStyle, 2026-11-20): the grade on pass 0 and the navy night base (pass 5) ----------------------
# Pass 0 with _RLSkyStyle set against SkyStyle.Styled (and all 0 = the model); pass 5 over a one-colour skybox against
# SkyStyle.BaseAdded with the game's three night globals (negative channels take the glow away), as a floor under the
# graded model, the depth mask, and Dynamic Resolution's target swapped at onPreCull, twice a frame, resized.
$ssType = $asm.GetType('RealLight.Lighting.SkyStyle', $true)
$ssV = [Activator]::CreateInstance($asm.GetType('RealLight.Lighting.SkyStyle+Values', $true))
$ssV.W = 0.8; $ssV.Yref = $ssType::Reference($ngSky, $ngSun, 1.0); $ssV.R = 0.5 * $ssV.Yref; $ssV.Tint = 0.7
$ssChain = [Activator]::CreateInstance($asm.GetType('RealLight.Lighting.NightSky+Chain', $true))
$ssChain.Bypass = 0.0; $ssChain.Air = 0.12; $ssChain.Game = $ngChain.Game; $ssChain.Tone = $null
$ssKn = $ngType::Solve(1.0, $ssChain, [Activator]::CreateInstance($asm.GetType('RealLight.Lighting.NightSky+Knots', $true)), $ssType::NavyColours)
$ssH = NgRgb 1.6 1.2 0.8; $ssZ = NgRgb 0.004 0.003 0.002; $ssCz = 0.38317; $ssCw = 1.413; $ssShare = 0.75
$ssUnder = NgRgb 0.4 0.3 0.25
$ssLines = New-Object System.Collections.Generic.List[string]
foreach ($u in $ngSky.Uniforms(1.0)) { $ssLines.Add($u.Name + " " + (N $u.X) + " " + (N $u.Y) + " " + (N $u.Z) + " " + (N $u.W)) }
$ssLines.Add("_RLSunDir " + (N $ngSun[0]) + " " + (N $ngSun[1]) + " 0 1")
$ssLines.Add("_RLSunDisc 0 0 0 " + (N ([Math]::Cos(0.8 * [Math]::PI / 180))))
$ssLines.Add("_RLSkyParams 1 " + (N ([Math]::Cos(0.4 * [Math]::PI / 180))) + " 1 0")
$ssLines.Add("_RLSkyStyle " + (N $ssV.W) + " " + (N $ssV.Yref) + " " + (N $ssV.R) + " " + (N $ssV.Tint))
$ssLines.Add("_RLBaseHorizon " + (N $ssKn.Horizon.R) + " " + (N $ssKn.Horizon.G) + " " + (N $ssKn.Horizon.B) + " 0")
$ssLines.Add("_RLBaseMid " + (N $ssKn.Mid.R) + " " + (N $ssKn.Mid.G) + " " + (N $ssKn.Mid.B) + " 0")
$ssLines.Add("_RLBaseHigh " + (N $ssKn.High.R) + " " + (N $ssKn.High.G) + " " + (N $ssKn.High.B) + " 0")
$ssLines.Add("_RLBaseParams " + (N $ssShare) + " 1 " + (N $ngType::BelowFade) + " " + (N $ngType::MidSine))
$ssLines.Add("_NightHorizonColor " + (N $ssH.R) + " " + (N $ssH.G) + " " + (N $ssH.B) + " 1")
$ssLines.Add("_NightZenithColor " + (N $ssZ.R) + " " + (N $ssZ.G) + " " + (N $ssZ.B) + " 1")
$ssLines.Add("_ColorCorrection " + (N $ssCz) + " " + (N $ssCw) + " 0 0")
$ssLines.Add("under " + (N $ssUnder.R) + " " + (N $ssUnder.G) + " " + (N $ssUnder.B) + " 0")
# The city's glow dome (CityDome): two panoramas of a Gaussian town 3 km off seen from two eyes, eased 30%, x0.7 (scaled up
# to the base's level for the test).
$cdType = $asm.GetType('RealLight.Lighting.CityDome', $true)
$cdCity = $cdType::Gaussian(0.0, 3000.0, 1.0, 800.0)
$cdOld = $cdType::Build($cdCity, 0.0, 30.0, 0.0, 0.0); $cdNew = $cdType::Build($cdCity, 150.0, 80.0, 400.0, 0.0)
$cdMax = 0.0; foreach ($t in $cdNew.Texels) { $cdMax = [Math]::Max($cdMax, $t.Luminance) }
$cdScale = 0.7 * 0.3 / $cdMax; $cdEase = 0.3
for ($q = 0; $q -lt $cdOld.Texels.Length; $q++) {
    $ssLines.Add("domeold $q " + (N ([double][single]$cdOld.Texels[$q].R)) + " " + (N ([double][single]$cdOld.Texels[$q].G)) + " " + (N ([double][single]$cdOld.Texels[$q].B)))
    $ssLines.Add("domenew $q " + (N ([double][single]$cdNew.Texels[$q].R)) + " " + (N ([double][single]$cdNew.Texels[$q].G)) + " " + (N ([double][single]$cdNew.Texels[$q].B)))
}
$ssLines.Add("dome " + (N $cdScale) + " " + (N $cdEase) + " 0 0")
foreach ($uu in $ngUnits) { $ssLines.Add("dir " + (N $uu[0]) + " " + (N $uu[1]) + " " + (N $uu[2])) }
[System.IO.File]::WriteAllLines((Join-Path $project "skystyle-test-input.txt"), $ssLines)
$ssOut = Join-Path $project "skystyle-test-output.txt"
if (Test-Path $ssOut) { Remove-Item $ssOut -Force }
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "SkyStyleShaderTest.Run",
    "-logFile", "`"$(Join-Path $project 'skystyle-test.log')`"")
Test-UnityApi (Join-Path $project 'skystyle-test.log')
Write-Host ""
if (-not (Test-Path $ssOut)) { Write-Host "FAIL  Unity wrote no Cinematic sky output (exit $($proc.ExitCode)); see UnityProject\skystyle-test.log"; $failed++ }
else {
    $ssGot = Get-Content $ssOut
    Write-Host ("Cinematic's sky (pass 0 graded, pass 5 the night base): {0}; the grade w {1} Yref {2:F4} R {3:F4} purple {4}; base share {5}" -f $ssGot[0], $ssV.W, $ssV.Yref, $ssV.R, $ssV.Tint, $ssShare)
    if ($ssGot | Where-Object { $_ -like "EXCEPTION*" }) { Write-Host ("FAIL  " + (($ssGot | Where-Object { $_ -like "EXCEPTION*" }) -join ' ')); $failed++ }
    if ($ssGot[0] -notlike "*passes=6*") { Write-Host "FAIL  the sky shader has not 6 passes"; $failed++ }
    function SsRel($a, $b) { $w = 0.0; foreach ($kk in 0..2) { $w = [Math]::Max($w, [Math]::Abs($a[$kk] - $b[$kk]) / [Math]::Max(2e-3, [Math]::Abs($b[$kk]))) }; return $w }
    $rows = @{}; foreach ($kind in 'graded', 'off', 'base', 'floor', 'dome') { $rows[$kind] = @($ssGot | Where-Object { $_ -like "$kind *" }) }
    $worst = @{ graded = 0.0; off = 0.0; base = 0.0; floor = 0.0; dome = 0.0 }; $negative = 0; $domeMost = 0.0
    for ($j = 0; $j -lt $ngUnits.Count; $j++) {
        $uu = $ngUnits[$j]
        $model = $ngSky.Colour($uu, $ngSun)
        $graded = $ssType::Drawn($ngSky, $uu, $ngSun, $uu[1], 1.0, $ssV)
        $game = $ssType::GameGlow($ssH, $ssZ, $ssCz, $ssCw, $true, $uu[1])
        $add = $ssType::BaseAdded($ssKn, $game, $uu[1], $ssShare, 0.0)
        $addF = $ssType::BaseAdded($ssKn, $game, $uu[1], 0.6, $graded.Luminance)
        if ($add.R -lt 0 -or $add.G -lt 0 -or $add.B -lt 0) { $negative++ }
        $want = @{ graded = @($graded.R, $graded.G, $graded.B); off = @($model.R, $model.G, $model.B)
                   base = @(($ssUnder.R + $add.R), ($ssUnder.G + $add.G), ($ssUnder.B + $add.B))
                   floor = @((0.6 * $ssUnder.R + $addF.R + $graded.R), (0.6 * $ssUnder.G + $addF.G + $graded.G), (0.6 * $ssUnder.B + $addF.B + $graded.B)) }
        $cdGlow = [Activator]::CreateInstance($rgbType, [object[]]@(0.0, 0.0, 0.0))
        $cdA = $cdType::Sample($cdOld.Texels, $uu); $cdB = $cdType::Sample($cdNew.Texels, $uu)
        $cdGlow = [Activator]::CreateInstance($rgbType, [object[]]@((($cdA.R + ($cdB.R - $cdA.R) * $cdEase) * $cdScale), (($cdA.G + ($cdB.G - $cdA.G) * $cdEase) * $cdScale), (($cdA.B + ($cdB.B - $cdA.B) * $cdEase) * $cdScale)))
        $domeMost = [Math]::Max($domeMost, $cdGlow.Luminance)
        $want['dome'] = @(($want['base'][0] + $cdGlow.R), ($want['base'][1] + $cdGlow.G), ($want['base'][2] + $cdGlow.B))
        foreach ($kind in 'graded', 'off', 'base', 'floor', 'dome') {
            $q = $rows[$kind][$j].Split(' ')
            $gotv = @([double]::Parse($q[5], $inv), [double]::Parse($q[6], $inv), [double]::Parse($q[7], $inv))
            $worst[$kind] = [Math]::Max($worst[$kind], (SsRel $gotv $want[$kind]))
        }
        Write-Host ("  elev {0,6:F2} deg: graded {1} for {2:F4} {3:F4} {4:F4} | base {5} for {6:F5} {7:F5} {8:F5}" -f ([Math]::Asin($uu[1]) * 180 / [Math]::PI), ($rows['graded'][$j] -replace '^graded .* got ', ''), `
            $want['graded'][0], $want['graded'][1], $want['graded'][2], ($rows['base'][$j] -replace '^base .* got ', ''), $want['base'][0], $want['base'][1], $want['base'][2])
    }
    foreach ($pair in @(@('pass 0 with the grade on = SkyStyle.Styled (the grade, the purple light), within 1%', $worst['graded']),
                        @('pass 0 with _RLSkyStyle all 0 = the model, within 1%', $worst['off']),
                        @('pass 5 over the skybox = it + share x (the base - the game''s glow), negative channels taking the glow away, within 1% (0.002 floor)', $worst['base']),
                        @('pass 5 after pass 0 (cover 0.4: the skybox x 0.6), share 0.6, a floor under the graded model drawn, within 1% (0.002 floor)', $worst['floor']),
                        @('pass 5 with the city''s glow dome read: + scale x lerp(old, new, ease) = CityDome.Sample, within 1% (0.002 floor)', $worst['dome']))) {
        $okk = $pair[1] -lt 0.01; if (-not $okk) { $failed++ }
        Write-Host ("{0}  Cinematic's sky: {1}  ->  worst {2:P2}" -f $(if ($okk) { "ok  " } else { "FAIL" }), $pair[0], $pair[1])
    }
    $okk = $domeMost -gt 0.01; if (-not $okk) { $failed++ }
    Write-Host ("{0}  Cinematic's sky: the dome case reads a glow of the base's order (its most {1:F4})" -f $(if ($okk) { "ok  " } else { "FAIL" }), $domeMost)
    $okk = $negative -ge 1; if (-not $okk) { $failed++ }
    Write-Host ("{0}  Cinematic's sky: the base case takes the glow away somewhere (a channel added below 0)  ->  {1} of {2} directions" -f $(if ($okk) { "ok  " } else { "FAIL" }), $negative, $ngUnits.Count)
    $boxRow = $ssGot | Where-Object { $_ -like "box *" }; $bq = $boxRow.Split(' ')
    $okk = [double]::Parse($bq[4], $inv) -lt 1e-6; if (-not $okk) { $failed++ }
    Write-Host ("{0}  Cinematic's sky: pass 5 adds and takes nothing on what was drawn (a black box, the depth test)  ->  {1}" -f $(if ($okk) { "ok  " } else { "FAIL" }), ($boxRow -replace '^box ', ''))
    foreach ($row in ($ssGot | Where-Object { $_ -like "drbox *" })) {
        $q2 = $row.Split(' '); $okk = [double]::Parse($q2[5], $inv) -lt 1e-6; if (-not $okk) { $failed++ }
        Write-Host ("{0}  Cinematic's sky, Dynamic Resolution: the depth test at {1} px (nothing on the box)  ->  {2}" -f $(if ($okk) { "ok  " } else { "FAIL" }), $q2[1], $q2[5])
    }
    $drWorst = 0.0; $drBack = $true; $drN = 0
    foreach ($row in ($ssGot | Where-Object { $_ -like "dr *" })) {
        $plain = NgParse $row 5
        foreach ($at in 9, 13, 17, 21) { $drWorst = [Math]::Max($drWorst, (SsRel (NgParse $row $at) $plain)) }
        if ($row -notlike "*target back True") { $drBack = $false }
        $drN++
    }
    # 1e-3, not pass 4's 1e-4: here the test's glow is steep at the horizon (x = Z 8 / (y + 0.06)) and taken away from a
    # skybox 10x the base, so float rounding of the centre pixel's direction shows; a size read would be order 1.
    $okk = $drWorst -lt 1e-3 -and $drBack -and $drN -eq $ngUnits.Count; if (-not $okk) { $failed++ }
    Write-Host ("{0}  Cinematic's sky, Dynamic Resolution: pass 5 (the base and the glow dome) with the target swapped at onPreCull (33 px and 129 px for 65), twice a frame, resized between frames: the same by direction ({1} directions), the target put back  ->  worst {2:E2}" -f $(if ($okk) { "ok  " } else { "FAIL" }), $drN, $drWorst)

    # The seam at eye level (2026-11-21, the author's "the horizon edge shows"): pass 0 + pass 5 + the Horizon pass in deep
    # twilight (the graded sky far under the navy base), 0.15 deg over and under eye level at four azimuths. With the floor's
    # globals the two sides agree (the sky below eye level carries pass 5's base and dome); without them (the old Horizon
    # pass) the side under eye level is the graded sky alone, far darker -- the line.
    $seam = @{}
    foreach ($row in ($ssGot | Where-Object { $_ -like "seam *" })) { $q = $row.Split(' '); $seam[$q[1] + ' ' + $q[2] + ' ' + $q[3]] = $row }
    $seamWorst = 0.0; $seamLaw = 0.0; $seamOff = 1e9; $seamDr = 0.0; $seamLines = @()
    $seamV = [Activator]::CreateInstance($asm.GetType('RealLight.Lighting.SkyStyle+Values', $true)); $seamV.W = 1.0; $seamV.Yref = $ssV.Yref; $seamV.R = [double][single]($ssV.Yref * 1e-3); $seamV.Tint = 0.0
    foreach ($az in '0', '90', '180', '270') {
        $over = NgParse $seam["on $az over"] 5; $under = NgParse $seam["on $az under"] 5
        $overOff = NgParse $seam["off $az over"] 5; $underOff = NgParse $seam["off $az under"] 5
        $lo = 0.2126 * $over[0] + 0.7152 * $over[1] + 0.0722 * $over[2]; $lu = 0.2126 * $under[0] + 0.7152 * $under[1] + 0.0722 * $under[2]
        $lou = 0.2126 * $overOff[0] + 0.7152 * $overOff[1] + 0.0722 * $overOff[2]; $luu = 0.2126 * $underOff[0] + 0.7152 * $underOff[1] + 0.0722 * $underOff[2]
        # Under eye level against the law: the graded sky at eye level + the base's horizon knot x its fill + the dome along d.
        $ar = [double]$az * [Math]::PI / 180; $s15 = [Math]::Sin(0.15 * [Math]::PI / 180); $c15 = [Math]::Cos(0.15 * [Math]::PI / 180)
        $dU = [double[]]@(($c15 * [Math]::Sin($ar)), (-$s15), ($c15 * [Math]::Cos($ar))); $dH = [double[]]@([Math]::Sin($ar), 0.0, [Math]::Cos($ar))
        $g = $ssType::Drawn($ngSky, $dH, $ngSun, 0.0, 1.0, $seamV); $b = $ssKn.Horizon
        $fill = [Math]::Max(0.0, 1.0 - $g.Luminance / $b.Luminance)
        $cA = $cdType::Sample($cdOld.Texels, $dU); $cB = $cdType::Sample($cdNew.Texels, $dU)
        $law = @(($g.R + $b.R * $fill + ($cA.R + ($cB.R - $cA.R) * $cdEase) * $cdScale), ($g.G + $b.G * $fill + ($cA.G + ($cB.G - $cA.G) * $cdEase) * $cdScale), ($g.B + $b.B * $fill + ($cA.B + ($cB.B - $cA.B) * $cdEase) * $cdScale))
        $seamLaw = [Math]::Max($seamLaw, (SsRel $under $law))
        # Over against under where the dome is flat (away from the test town, az 90-270): the line itself.
        if ($az -ne '0') { $seamWorst = [Math]::Max($seamWorst, (SsRel $under $over)) }
        $seamOff = [Math]::Min($seamOff, [Math]::Log([Math]::Max($lou, 1e-12) / [Math]::Max($luu, 1e-12), 2))
        foreach ($side in 'over', 'under') { foreach ($at in 9, 13) { $seamDr = [Math]::Max($seamDr, (SsRel (NgParse $seam["on $az $side"] $at) (NgParse $seam["on $az $side"] 5))) } }
        $seamLines += ("az {0}: over {1:F4} under {2:F4} (without the floor {3:F4} / {4:F4})" -f $az, $lo, $lu, $lou, $luu)
    }
    $okk = $seamWorst -lt 0.03 -and $seam.Count -eq 16; if (-not $okk) { $failed++ }
    Write-Host ("{0}  Cinematic's sky, eye level in deep twilight (pass 0, pass 5, the Horizon pass): 0.15 deg under it = 0.15 deg over it within 3% with the floor's globals, where the dome is flat (az 90-270; toward the test town the dome itself rises 12% in that 0.3 deg)  ->  worst {1:P2}; {2}" -f $(if ($okk) { "ok  " } else { "FAIL" }), $seamWorst, ($seamLines -join '; '))
    $okk = $seamLaw -lt 0.01; if (-not $okk) { $failed++ }
    Write-Host ("{0}  Cinematic's sky, eye level: under it (the Horizon pass) = the graded sky at eye level + the base's horizon knot x its fill + the dome (CityDome.Sample, faded under eye level), within 1% (0.002 floor), all four azimuths  ->  worst {1:P2}" -f $(if ($okk) { "ok  " } else { "FAIL" }), $seamLaw)
    $okk = $seamOff -gt 1.0; if (-not $okk) { $failed++ }
    Write-Host ("{0}  Cinematic's sky, eye level: without the floor's globals (the old Horizon pass) the side under it is over a stop darker (the test sees the line)  ->  least {1:F2} stop" -f $(if ($okk) { "ok  " } else { "FAIL" }), $seamOff)
    $okk = $seamDr -lt 1e-3; if (-not $okk) { $failed++ }
    Write-Host ("{0}  Cinematic's sky, eye level, Dynamic Resolution: the target swapped smaller and larger at onPreCull, the same both sides  ->  worst {1:E2}" -f $(if ($okk) { "ok  " } else { "FAIL" }), $seamDr)
}
Remove-Item (Join-Path $project "skystyle-test-input.txt"), (Join-Path $project "skystyle-test-output.txt") -ErrorAction SilentlyContinue

Remove-Item (Join-Path $project "sky-test-input.txt"), (Join-Path $project "sky-test-output.txt") -ErrorAction SilentlyContinue
Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
