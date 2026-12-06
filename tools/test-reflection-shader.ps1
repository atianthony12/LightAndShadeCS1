# The reflections of the real sky (RealLight/SkyReflection, step 6) against the mod's CPU model, in
# numbers (no pictures): the globals as LightController sets them for four skies -- day, a low sun
# under half a cloud cover, the twilight, the night -- the cube drawn by Unity 5.6 the way
# ReflectionCube.cs draws it (UnityProject\Assets\Editor\ReflectionCubeTest.cs), 1536 texels read
# back with their directions, each against Reflection.Along. Then the engine probe the stand-in rests
# on: the global set in Camera.onPreCull is what that camera draws with, it is back after
# Camera.onPostRender, and another camera never sees it. Run after build-bundle.ps1 and a DLL build:
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-reflection-shader.ps1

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
$reflType = $asm.GetType('RealLight.Lighting.Reflection', $true)
$rgbType = $asm.GetType('RealLight.Lighting.Rgb', $true)
$inv = [System.Globalization.CultureInfo]::InvariantCulture
function N([double]$v) { return $v.ToString("R", $inv) }
function Rgb([double]$r, [double]$g, [double]$b) { return [Activator]::CreateInstance($rgbType, [object[]]@($r, $g, $b)) }
function Show($c) { return "{0:F4} {1:F4} {2:F4}" -f $c[0], $c[1], $c[2] }

$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}

# The author's settings (LightAndShade.xml, 10-24) under Render It!'s sun scale.
$p = [Activator]::CreateInstance($paramsType)
$p.ShadeFill = 1.75; $p.GroundAlbedo = 0.40; $p.Canyon = 2.0; $p.VisibilityKm = 100.0; $p.NightLevel = 9.3; $p.SunScale = 6.54
$table = $tableType::Build(100.0, 0.40)
$betaM = Rgb 0.0036 0.0036 0.0036
$deg = [Math]::PI / 180
$probeDone = $false

foreach ($case in @(@{ Name = "day"; Sun = 40.0; Cover = 0.0; Strength = 1.0 },
                    @{ Name = "low sun, half cloud"; Sun = 4.0; Cover = 0.5; Strength = 1.5 },
                    @{ Name = "twilight"; Sun = -2.0; Cover = 0.0; Strength = 1.0 },
                    @{ Name = "night"; Sun = -15.0; Cover = 0.0; Strength = 1.0 })) {
    $p.CloudCover = $case.Cover
    $sy = [Math]::Sin($case.Sun * $deg); $cy = [Math]::Cos($case.Sun * $deg)
    $f = $frameType::Compute($table, $p, $sy, $betaM, 2.0)
    # The sun off the x axis (azimuth 30 deg), as the game's never lies on one.
    $sunDir = [double[]]@(($cy * [Math]::Cos(30 * $deg)), $sy, ($cy * [Math]::Sin(30 * $deg)))
    $sky = $skyType::Build($case.Sun, $skyType::TurbidityFor(100.0, 1.0), 0.40, $table.WhiteXyz, $f.ClearSkyLight)
    $weight = $skyType::Opacity($case.Sun, $true)
    $cloudLight = $f.CloudColour * ($f.ClearSkyLight * $f.RealSkyBrightness * $f.DiffuseGain)
    $city = $reflType::City($f.Sun * $p.SunScale, $sy, $f.Side)
    $gain = $reflType::Gain($f.Side, $case.Strength)

    $lines = New-Object System.Collections.Generic.List[string]
    foreach ($u in $sky.Uniforms($f.RealSkyBrightness)) { $lines.Add($u.Name + " " + (N $u.X) + " " + (N $u.Y) + " " + (N $u.Z) + " " + (N $u.W)) }
    $lines.Add("_RLSunDir " + (N $sunDir[0]) + " " + (N $sunDir[1]) + " " + (N $sunDir[2]) + " " + (N $weight))
    $lines.Add("_RLSkyParams 1 " + (N ([Math]::Cos(0.4 * $deg))) + " 0 0")
    $lines.Add("_RLSeaCloud " + (N $cloudLight.R) + " " + (N $cloudLight.G) + " " + (N $cloudLight.B) + " " + (N $f.CloudCover))
    $lines.Add("_RLReflSky " + (N $f.Up.R) + " " + (N $f.Up.G) + " " + (N $f.Up.B) + " " + (N $weight))
    $lines.Add("_RLReflCity " + (N $city.R) + " " + (N $city.G) + " " + (N $city.B) + " 0")
    $lines.Add("_RLReflGain " + (N $gain.R) + " " + (N $gain.G) + " " + (N $gain.B) + " 0")
    [System.IO.File]::WriteAllLines((Join-Path $project "reflection-test-input.txt"), $lines)

    $out = Join-Path $project "reflection-test-output.txt"
    if (Test-Path $out) { Remove-Item $out -Force }
    $proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
        $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "ReflectionCubeTest.Run",
        "-logFile", "`"$(Join-Path $project 'reflection-test.log')`"")
    Test-UnityApi (Join-Path $project 'reflection-test.log')
    if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\reflection-test.log"; exit 1 }
    $got = Get-Content $out
    $got | Where-Object { $_ -like "EXCEPTION*" } | ForEach-Object { Write-Host $_; $script:failed++ }

    $worst = 0.0; $worstAt = ''; $n = 0; $above = 0; $below = 0
    foreach ($line in ($got | Where-Object { $_ -like "dir *" })) {
        $q = $line.Split(' ')
        $d = [double[]]@([double]::Parse($q[1], $inv), [double]::Parse($q[2], $inv), [double]::Parse($q[3], $inv))
        $len = [Math]::Sqrt($d[0] * $d[0] + $d[1] * $d[1] + $d[2] * $d[2]); $d = [double[]]@(($d[0] / $len), ($d[1] / $len), ($d[2] / $len))
        $g = [double[]]@([double]::Parse($q[5], $inv), [double]::Parse($q[6], $inv), [double]::Parse($q[7], $inv))
        $e = $reflType::Along($d, $sky, $sunDir, $f.RealSkyBrightness, $f.CloudCover, $cloudLight, $weight, $f.Up, $city, $gain)
        $ev = [double[]]@($e.R, $e.G, $e.B)
        foreach ($k in 0..2) {
            $off = [Math]::Abs($g[$k] - $ev[$k]) / [Math]::Max($ev[$k], 0.01)
            if ($off -gt $worst) { $worst = $off; $worstAt = ("dir {0:F3} {1:F3} {2:F3}: shader {3}  model {4}" -f $d[0], $d[1], $d[2], (Show $g), (Show $ev)) }
        }
        if ($d[1] -ge 0) { $above++ } else { $below++ }
        $n++
    }
    Check ("{0} (sun {1} deg, real sky x{2:F2}, cover {3:P0}): every texel is Reflection.Along" -f $case.Name, $case.Sun, $weight, $case.Cover) `
        (($n -eq 1536) -and ($worst -lt 0.01)) ("{0} texels ({1} above the horizon, {2} below), worst {3:P2} at {4}" -f $n, $above, $below, $worst, $worstAt)

    if (-not $probeDone) {
        $probeDone = $true
        $t = ($got | Where-Object { $_ -like "probe target *" }).Split(' ')
        $o = ($got | Where-Object { $_ -like "probe other *" }).Split(' ')
        $back = ($got | Where-Object { $_ -like "probe restored *" }) -like "*True"
        $tg = [double]::Parse($t[3], $inv); $tr = [double]::Parse($t[2], $inv)
        $og = [double]::Parse($o[3], $inv); $or = [double]::Parse($o[2], $inv)
        Check "engine: the cube set in Camera.onPreCull is what that camera's draws sample" (($tg -gt 0.9) -and ($tr -lt 0.1)) ("r {0:F2} g {1:F2} (ours green)" -f $tr, $tg)
        Check "  and the global is the old one again after Camera.onPostRender" $back "$back"
        Check "  another camera samples the old one (theirs red)" (($or -gt 0.9) -and ($og -lt 0.1)) ("r {0:F2} g {1:F2}" -f $or, $og)
    }
}

Remove-Item (Join-Path $project "reflection-test-input.txt") -ErrorAction SilentlyContinue
Remove-Item (Join-Path $project "reflection-test-output.txt") -ErrorAction SilentlyContinue
Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
