# The horizon's SHADER against the mod's CPU model, in numbers (no pictures): the real sky's uniforms
# and the horizon's as the mod sets them, the shader drawn by Unity 5.6 the way the mod draws it
# (UnityProject\Assets\Editor\HorizonShaderTest.cs: a command buffer at AfterImageEffectsOpaque, a
# stand-in for the game's fog under it, a plane of map up to the edge, a box on it 1.7 km inside),
# each direction rendered with and without the pass and compared with Horizon.Colour and the cover
# the shader should give, for both looks (haze over the ground, the sky carried on):
#   - the void below the horizon (past the map's edge, or across the map past its plane): the
#     colour below the horizon, fully (the fog under it gone);
#   - between the true horizon and the level: the sky's horizon colour;
#   - the map in its last kilometre: faded into it by Horizon.EdgeWeight;
#   - the box 1.7 km inside, the sky above the level: untouched;
#   - with "Horizon softness" at 50%, 100% and 200%, from 300 m up and 10 km from the edge, the sea
#     blended by Horizon.SoftWeight over the edge's fade, the box and near ground untouched.
#   - move the camera up and down after setting the uniforms, including smaller, repeated and larger renders.
# Then the sky-light cube Real Glass's water reflects (Editor\SkyLightCubeTest.cs).
# Run after build-bundle.ps1 (the shader compiles) and a DLL build:
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-horizon-shader.ps1

param(
    [string]$Dll = (Join-Path $PSScriptRoot "..\RealLight\bin\Debug\LightAndShade.dll"),
    [string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe",
    # Only these of the cases below (0, 1, ...; a run of Unity each), to share them out over copies of the project; all of them without it.
    [string]$Only = ""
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
$hzType = $asm.GetType('RealLight.Lighting.Horizon', $true)
$hzParamsType = $asm.GetType('RealLight.Lighting.Horizon+Params', $true)
$hzLookType = $asm.GetType('RealLight.Lighting.Horizon+Look', $true)
$airType = $asm.GetType('RealLight.Lighting.Air', $true)
$inv = [System.Globalization.CultureInfo]::InvariantCulture
function N([double]$v) { return $v.ToString("R", $inv) }
function Rgb([double]$r, [double]$g, [double]$b) { return [Activator]::CreateInstance($rgbType, [object[]]@($r, $g, $b)) }
$deg = [Math]::PI / 180.0
$failed = 0

function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}
function Worst([double[]]$got, [double[]]$want) {
    $w = 0.0
    foreach ($k in 0..2) {
        $rel = [Math]::Abs($got[$k] - $want[$k]) / [Math]::Max(2e-3, [Math]::Abs($want[$k]))
        if ([double]::IsNaN($rel)) { return [double]::PositiveInfinity }
        if ($rel -gt $w) { $w = $rel }
    }
    return $w
}
function Show([double[]]$c) { return "{0:F4} {1:F4} {2:F4}" -f $c[0], $c[1], $c[2] }

$level = 40.0
$height = 700.0
$eye = [double[]]@(7500.0, ($level + $height), 0.0)
$edgeFade = 1000.0

# Directions (toward +x unless said). (Not "Dir": that is Get-ChildItem's alias, and an alias wins
# over a function.)
function HzDir([double]$below, [double]$azimuth) {
    $c = [Math]::Cos($below * $deg)
    return [double[]]@(($c * [Math]::Cos($azimuth * $deg)), (-[Math]::Sin($below * $deg)), ($c * [Math]::Sin($azimuth * $deg)))
}
$boxDir = [double[]]@(-600.0, -600.0, 300.0); $bl = [Math]::Sqrt(600.0 * 600.0 * 2 + 300.0 * 300.0); $boxDir = [double[]]@(($boxDir[0] / $bl), ($boxDir[1] / $bl), ($boxDir[2] / $bl))
$cases = @(
    @{ Name = "the void 2 deg down, past the edge"; D = (HzDir -below:2.0 0.0); Kind = "below" },
    @{ Name = "the void 1.2 deg down (dip 0.85)"; D = (HzDir -below:1.2 0.0); Kind = "below" },
    @{ Name = "between the true horizon and the level, 0.5 deg down"; D = (HzDir -below:0.5 0.0); Kind = "below" },
    @{ Name = "the void 10 deg down, past the edge"; D = (HzDir -below:10.0 20.0); Kind = "below" },
    @{ Name = "the void 30 deg down, 70 m past the edge"; D = (HzDir -below:30.0 0.0); Kind = "below" },
    @{ Name = "the map 440 m in from the edge"; D = (HzDir -below:45.0 0.0); Kind = "below" },
    @{ Name = "the map 885 m in from the edge"; D = (HzDir -below:70.0 0.0); Kind = "below" },
    @{ Name = "the void seen across the map, 2.86 deg down"; D = (HzDir -below:2.86 180.0); Kind = "below" },
    @{ Name = "the box 1.7 km inside"; D = $boxDir; Kind = "same" },
    @{ Name = "the sky above the level"; D = (HzDir -below:-5.0 0.0); Kind = "same" }
)

# The softer horizon's view: 10 km from the edge, 300 m up, the ground at these distances.
$plainCases = $cases; $plainEye = $eye; $plainHeight = $height
$softEye = [double[]]@(-1360.0, ($level + 300.0), 0.0)
$softCases = @()
foreach ($far in 3000.0, 900.0, 4500.0, 5500.0, 6500.0, 8000.0, 9300.0, 9700.0, 9950.0) {
    $len = [Math]::Sqrt($far * $far + 300.0 * 300.0)
    $softCases += @{ Name = ("the map {0:F1} km away" -f ($far / 1000.0)); D = [double[]]@(($far / $len), (-300.0 / $len), 0.0); Kind = $(if ($far -lt 1000.0) { "same" } else { "below" }) }
}
$bl = [Math]::Sqrt(8260.0 * 8260.0 + 200.0 * 200.0 + 300.0 * 300.0)
$softCases += @{ Name = "the box 8.2 km away, 60 m or more over the sea"; D = [double[]]@((8260.0 / $bl), (-200.0 / $bl), (300.0 / $bl)); Kind = "same"; At = 8230.0 }
$softCases += @{ Name = "the void 1 deg down, past the edge"; D = (HzDir -below:1.0 0.0); Kind = "below" }
$softCases += @{ Name = "the sky above the level"; D = (HzDir -below:-5.0 0.0); Kind = "same" }

foreach ($case in @(@{ Sun = 50.0; Vis = 60.0; Look = 1; Soft = 1.0 }, @{ Sun = 8.0; Vis = 30.0; Look = 0; Soft = 2.0; Bed = 40.0 },
                    @{ Sun = 50.0; Vis = 60.0; Look = 1; Soft = 1.0; Bed = -8.0; Stale = 60.0 },
                    @{ Sun = 50.0; Vis = 60.0; Look = 0 }, @{ Sun = 50.0; Vis = 60.0; Look = 1 },
                    @{ Sun = 8.0; Vis = 30.0; Look = 0 }, @{ Sun = 8.0; Vis = 30.0; Look = 1 },
                    @{ Sun = 50.0; Vis = 60.0; Look = 1; Soft = 0.5; Stale = 60.0 })) {
    $caseIndex = 1 + $(if ($null -eq $caseIndex) { -1 } else { $caseIndex })
    if ($Only -ne "" -and ($Only -split "[ ,]+") -notcontains "$caseIndex") { continue }
    $softness = $(if ($case.ContainsKey('Soft')) { $case.Soft } else { 0.0 })
    if ($softness -gt 0.0) { $cases = $softCases; $eye = $softEye; $height = 300.0; $edgeFade = 250.0 }
    else { $cases = $plainCases; $eye = $plainEye; $height = $plainHeight; $edgeFade = 1000.0 }
    # The ground drawn 40 m under the sea's level (the depth has the seabed under the game's water), or 8 m over it (a shore).
    $seaHeight = $(if ($case.ContainsKey('Bed')) { $height - $case.Bed } else { $height })
    $table = $tableType::Build($case.Vis, 0.15)
    $p = [Activator]::CreateInstance($paramsType)
    $bm = Rgb 0.0036 0.0036 0.0036
    $f = $frameType::Compute($table, $p, [Math]::Sin($case.Sun * $deg), $bm, 2.0)
    $sky = $skyType::Build($case.Sun, $skyType::TurbidityFor($case.Vis, 1.0), 0.15, $table.WhiteXyz, $f.ClearSkyLight)
    # The sun a little to the side of +x.
    $sunDir = [double[]]@(([Math]::Cos($case.Sun * $deg) * [Math]::Cos(10 * $deg)), ([Math]::Sin($case.Sun * $deg)), ([Math]::Cos($case.Sun * $deg) * [Math]::Sin(10 * $deg)))

    $funcType = [System.Func``3].MakeGenericType([double[]], [double], $rgbType)
    $skyAtFn = { param([double[]]$d, [double]$ct) $sky.ColourAt($d, $sunDir, $ct) } -as $funcType

    $hp = [Activator]::CreateInstance($hzParamsType)
    $hp.Look = [Enum]::ToObject($hzLookType, $case.Look)
    $hp.Height = $seaHeight
    $hp.Ground = $hzType::Ground(0.15, $f.Sun, $sunDir[1], $f.Up)
    $hp.AerosolSigma = $airType::AerosolSigma($case.Vis, 1.0)
    $hp.EdgeFade = $edgeFade

    $lines = New-Object System.Collections.Generic.List[string]
    foreach ($u in $sky.Uniforms(1.0)) { $lines.Add($u.Name + " " + (N $u.X) + " " + (N $u.Y) + " " + (N $u.Z) + " " + (N $u.W)) }
    $lines.Add("_RLSunDir " + (N $sunDir[0]) + " " + (N $sunDir[1]) + " " + (N $sunDir[2]) + " 1")
    $lines.Add("_RLSkyParams 1 " + (N ([Math]::Cos(0.4 * $deg))) + " 0 0")
    # Stale: after a 60 m descent, using the height from Refresh would classify the whole shore as land.
    $geomHeight = $seaHeight + $(if ($case.ContainsKey('Stale')) { $case.Stale } else { 0.0 })
    $lines.Add("_RLHorizonGeom " + (N $geomHeight) + " " + (N $hzType::MapHalf) + " " + (N $edgeFade) + " " + (N $hzType::EarthRadius))
    $lines.Add("_RLHorizonLook " + $case.Look + " 1 " + (N $softness) + " " + (N ($eye[1] - $seaHeight)))
    $lines.Add("_RLHorizonGround " + (N $hp.Ground.R) + " " + (N $hp.Ground.G) + " " + (N $hp.Ground.B) + " 0")
    $lines.Add("_RLHorizonAir " + (N $hp.AerosolSigma) + " " + (N $airType::RayleighSigma) + " " + (N (1.0 / $airType::AerosolHeight)) + " " + (N (1.0 / $airType::RayleighHeight)))
    $lines.Add("eye " + (N $eye[0]) + " " + (N $eye[1]) + " " + (N $eye[2]))
    if ($softness -gt 0.0) { $lines.Add("from -1500") }
    $lines.Add("level " + (N ($eye[1] - $height)))
    foreach ($c in $cases) { $lines.Add("dir " + (N $c.D[0]) + " " + (N $c.D[1]) + " " + (N $c.D[2])) }
    [System.IO.File]::WriteAllLines((Join-Path $project "horizon-test-input.txt"), $lines)

    $out = Join-Path $project "horizon-test-output.txt"
    if (Test-Path $out) { Remove-Item $out -Force }
    $proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
        $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "HorizonShaderTest.Run",
        "-logFile", "`"$(Join-Path $project 'horizon-test.log')`"")
    Test-UnityApi (Join-Path $project 'horizon-test.log')
    if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\horizon-test.log"; exit 1 }
    $got = Get-Content $out
    $lookName = $(if ($case.Look -eq 1) { "the sky carries on" } else { "haze over the ground" })
    Write-Host ("sun {0} deg, visibility {1} km, the sky the model's own, {2}, softness {4:P0}: {3}" -f $case.Sun, $case.Vis, $lookName, $got[0], $softness)
    $got | Where-Object { $_ -like "EXCEPTION*" } | ForEach-Object { Write-Host $_; $script:failed++ }

    if ($softness -gt 0.0) {
        $moves = @($got | Where-Object { $_ -like "move *" })
        $worstMove = 0.0
        foreach ($line in $moves) {
            $v = $line.Split(' ')
            $w = Worst ([double[]]$v[3..5]) ([double[]]$v[6..8])
            $worstMove = [Math]::Max($worstMove, $w)
        }
        Check "8 km away after a descent, climb and return, including repeated and resized renders" ($moves.Count -eq 15 -and $worstMove -lt 0.01) ("{0} renders, worst versus stationary {1:P3}" -f $moves.Count, $worstMove)
    }

    $rows = @($got | Where-Object { $_ -like "dir *" })
    for ($i = 0; $i -lt $cases.Count; $i++) {
        $c = $cases[$i]; $q = $rows[$i].Split(' ')
        $plain = [double[]]@([double]::Parse($q[5], $inv), [double]::Parse($q[6], $inv), [double]::Parse($q[7], $inv))
        $shader = [double[]]@([double]::Parse($q[9], $inv), [double]::Parse($q[10], $inv), [double]::Parse($q[11], $inv))
        if ($c.Kind -eq "same") {
            $w = Worst $shader $plain
            Check ("{0}: untouched" -f $c.Name) ($w -lt 1e-4) ("{0} (without the pass {1})" -f (Show $shader), (Show $plain))
            continue
        }

        # The cover the shader should give: the void 1 (the fog stand-in painted it pure red), the map
        # the edge's weight where the ray meets its plane.
        $d = $c.D
        $void = $plain[0] -gt 0.99 -and $plain[1] -lt 1e-4 -and $plain[2] -lt 1e-4
        if ($void) { $cover = 1.0 }
        else {
            $tFlat = $(if ($c.ContainsKey('At')) { $c.At / $d[0] } else { $height / -$d[1] })
            $cover = $hzType::EdgeWeight($hzType::Outside(($eye[0] + $d[0] * $tFlat), ($eye[2] + $d[2] * $tFlat)), $edgeFade)
            $cover += (1.0 - $cover) * $hzType::SoftWeight($eye[0], $eye[2], $seaHeight, ($d[0] * $tFlat), ($d[1] * $tFlat), ($d[2] * $tFlat), $softness)
        }
        $beyond = $hzType::Colour($hp, $d, $skyAtFn)
        $want = [double[]]@(($beyond.R * $cover + $plain[0] * (1 - $cover)), ($beyond.G * $cover + $plain[1] * (1 - $cover)), ($beyond.B * $cover + $plain[2] * (1 - $cover)))
        $w = Worst $shader $want
        # On the shore's few metres a depth step shows as height: OpenGL's 24-bit depth steps 6 m at 9.7 km, 0.2 m of height here.
        $off = $(if ($case.Bed -lt 0.0 -and $env:REALLIGHT_UNITY_API -eq "GLCore") { 0.05 } else { 0.01 })
        $what = $(if ($void) { "void" } else { "the map, cover" })
        Check ("{0}: {1} {2:F3}" -f $c.Name, $what, $cover) ($w -lt $off) ("shader {0}  model {1}  worst {2:P2}" -f (Show $shader), (Show $want), $w)
    }
}

Remove-Item (Join-Path $project "horizon-test-output.txt") -ErrorAction SilentlyContinue

# The sky-light cube Real Glass's water reflects (UnityProject\Assets\Editor\SkyLightCubeTest.cs), with
# the last case's sky (sun 8 deg) under a 50% cloud: each face's centre = the sky's light along it, under the
# cloud (Horizon.SkyLightAlong) -- no Fresnel, no gain.
$lines.Clear()
$cloudCover = 0.5
$cloudLight = (Rgb 1.0 0.98 0.95) * 0.9
foreach ($u in $sky.Uniforms(1.0)) { $lines.Add($u.Name + " " + (N $u.X) + " " + (N $u.Y) + " " + (N $u.Z) + " " + (N $u.W)) }
$lines.Add("_RLSunDir " + (N $sunDir[0]) + " " + (N $sunDir[1]) + " " + (N $sunDir[2]) + " 1")
$lines.Add("_RLSkyParams 1 " + (N ([Math]::Cos(0.4 * $deg))) + " 0 0")
$lines.Add("_RLSeaCloud " + (N $cloudLight.R) + " " + (N $cloudLight.G) + " " + (N $cloudLight.B) + " " + (N $cloudCover))
[System.IO.File]::WriteAllLines((Join-Path $project "cube-test-input.txt"), $lines)
$out = Join-Path $project "cube-test-output.txt"
if (Test-Path $out) { Remove-Item $out -Force }
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "SkyLightCubeTest.Run",
    "-logFile", "`"$(Join-Path $project 'cube-test.log')`"")
Test-UnityApi (Join-Path $project 'cube-test.log')
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\cube-test.log"; exit 1 }
$got = Get-Content $out
Write-Host ("the sky-light cube: {0}, {1}" -f $got[0], $got[1])
$got | Where-Object { $_ -like "EXCEPTION*" } | ForEach-Object { Write-Host $_; $script:failed++ }
$axes = @{ 0 = @(1.0, 0.0, 0.0); 1 = @(-1.0, 0.0, 0.0); 2 = @(0.0, 1.0, 0.0); 3 = @(0.0, -1.0, 0.0); 4 = @(0.0, 0.0, 1.0); 5 = @(0.0, 0.0, -1.0) }
$names = @{ 0 = "+x (towards the sun's side)"; 1 = "-x"; 2 = "up"; 3 = "down (the horizon's colour)"; 4 = "+z"; 5 = "-z" }
$faces = 0
foreach ($line in ($got | Where-Object { $_ -like "face *" })) {
    $q = $line.Split(' ')
    $i = [int]$q[1]
    $shader = [double[]]@([double]::Parse($q[2], $inv), [double]::Parse($q[3], $inv), [double]::Parse($q[4], $inv))
    # The four centre texels lie 1/64 of the face off its axis along both other axes (0.9 deg): the
    # model averages the same four directions (the sky changes fast within a degree of the horizon).
    $axis = [double[]]$axes[$i]
    $others = @(0, 1, 2) | Where-Object { [Math]::Abs($axis[$_]) -lt 0.5 }
    $sum = [double[]]@(0.0, 0.0, 0.0)
    foreach ($su in -1.0, 1.0) { foreach ($sv in -1.0, 1.0) {
        $v = [double[]]@($axis[0], $axis[1], $axis[2])
        $v[$others[0]] += $su / 64.0; $v[$others[1]] += $sv / 64.0
        $len = [Math]::Sqrt($v[0] * $v[0] + $v[1] * $v[1] + $v[2] * $v[2])
        $u = [double[]]@(($v[0] / $len), ($v[1] / $len), ($v[2] / $len))
        $c = $hzType::SkyLightAlong($u, $sky.Colour($u, $sunDir), $cloudCover, $cloudLight)
        $sum[0] += $c.R / 4.0; $sum[1] += $c.G / 4.0; $sum[2] += $c.B / 4.0 } }
    $w = Worst $shader $sum
    Check ("the sky-light cube's {0} face: the sky's light under the cloud" -f $names[$i]) ($w -lt 0.02) ("shader {0}  model {1}  worst {2:P2}" -f (Show $shader), (Show $sum), $w)
    $faces++
}
Check "six faces came back" ($faces -eq 6) "$faces"
Remove-Item $out -ErrorAction SilentlyContinue
Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
