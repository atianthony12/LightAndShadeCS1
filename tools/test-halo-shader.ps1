# The halos round lamps and vehicles' lights (UnityProject\Assets\RealLight\LightHalo.shader, RealLight\Lighting\HaloLight.cs,
# 2026-12-27) in Unity 5.6, in a small project of its own in %TEMP% (one an API: the D3D11 and GLCore runs can go at once). ~1 min.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-halo-shader.ps1
#
# Checked: against Volumetric Weather's two shaders pixel by pixel, the game's look and the mod's, placed lamps and lights
# drawn one by one, four camera places, five weathers (skipped without that repo beside this one); this mod's own marks and
# longer ranges taken back off (the halo as wide as the game's); how wide each light's halo was, is with the row off and on;
# no NaN; nothing drawn by a lamp that is off; Dynamic Resolution (smaller, larger, several renders, back again).
param([string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe")
. (Join-Path $PSScriptRoot "unity-api.ps1")
$root = Split-Path $PSScriptRoot
$weather = Join-Path $root "..\VolumetricClouds"
$weatherAt = "8b5f266" # the commit LightHalo.shader was made from
$inv = [Globalization.CultureInfo]::InvariantCulture
$project = Join-Path $env:TEMP "reallight-halo-$UnityApi"
$assets = Join-Path $project "Assets"
if (Test-Path $assets) { Remove-Item $assets -Recurse -Force }
New-Item -ItemType Directory -Force (Join-Path $assets "Editor"), (Join-Path $assets "Ref"), (Join-Path $project "ProjectSettings") | Out-Null
Copy-Item (Join-Path $root "UnityProject\ProjectSettings\*") (Join-Path $project "ProjectSettings") -Force
foreach ($f in "LightHalo.shader", "HaloFlare.cginc") { Copy-Item (Join-Path $root "UnityProject\Assets\RealLight\$f") $assets }
Copy-Item (Join-Path $PSScriptRoot "halo\HaloShaderTest.cs") (Join-Path $assets "Editor")

# The mod's look, read from its source.
$source = Get-Content (Join-Path $root "RealLight\Lighting\HaloLight.cs") -Raw
$block = [regex]::Match($source, 'HaloLook Small = new HaloLook\s*\{(.+?)\};', 'Singleline').Groups[1].Value
$look = @([regex]::Matches($block, '(\w+) = new Vector4\(([^)]*)\)') | ForEach-Object { ($_.Groups[2].Value -replace 'f', '') -replace ',\s*', ' ' })
if ($look.Count -ne 6) { Write-Host "FAIL  HaloLook.Small not read from HaloLight.cs ($($look.Count) vectors)"; exit 1 }
[IO.File]::WriteAllLines((Join-Path $project "look.txt"), $look)

$haveWeather = $false
git -C $weather cat-file -e "${weatherAt}^{commit}" 2>$null
if ($LASTEXITCODE -eq 0) {
    foreach ($f in "LightHalo.shader", "LightHaloDynamic.shader", "HaloFlare.cginc") {
        $text = ((git -C $weather show "${weatherAt}:UnityProject/Assets/VolumetricClouds/$f") -join "`n") -replace 'Shader "VolumetricClouds/', 'Shader "HaloTest/'
        [IO.File]::WriteAllText((Join-Path $assets "Ref\$f"), $text + "`n")
    }
    $haveWeather = $true
}

$out = Join-Path $project "halo-output.txt"
$log = Join-Path $project "halo.log"
if (Test-Path $out) { Remove-Item $out -Force }
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "HaloShaderTest.Run", "-logFile", "`"$log`"")
Test-UnityApi $log
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see $log"; exit 1 }
$got = Get-Content $out
$failed = 0
function Check($ok, [string]$what) { if ($ok) { Write-Host "ok    $what" } else { Write-Host "FAIL  $what"; $script:failed++ } }
$got | Where-Object { $_ -notlike "compare*" } | ForEach-Object { Write-Host "      $_" }
Check (@($got -like "EXCEPTION*").Count -eq 0) "the editor run"
Check (@($got -like "shader Custom/Lights/GroupVolume passes 1 queue 2990 supported True").Count -eq 1) "the game's own name, one pass, the game's queue"

$compared = foreach ($l in @($got -like "compare *")) {
    if ($l -notmatch '^compare (.+) : lit (\d+) over (\d+) bad (\d+) worst (\S+) sums (\S+) (\S+)$') { Write-Host "FAIL  $l"; $failed++; continue }
    [pscustomobject]@{ Name = $Matches[1]; Lit = [int]$Matches[2]; Over = [int]$Matches[3]; Bad = [int]$Matches[4]; Worst = [double]::Parse($Matches[5], $inv); Off = [Math]::Abs([double]::Parse($Matches[6], $inv) - [double]::Parse($Matches[7], $inv)) / [Math]::Max(1.0, [double]::Parse($Matches[7], $inv)) }
}
# A few pixels may fall either side of a halo's rim or a depth step (32-bit floats, two compilations); all the light must agree.
function Judge([string]$kind, [int]$count, [string]$what) {
    $c = @($compared | Where-Object { $_.Name -like "$kind *" })
    $off = @($c | Where-Object { $_.Bad -gt 0 -or $_.Over -gt [Math]::Max(16, $_.Lit / 500) -or $_.Worst -gt 0.05 -or $_.Off -gt 1e-3 })
    $off | Select-Object -First 5 | ForEach-Object { Write-Host "      $($_.Name): lit $($_.Lit), differ $($_.Over), not a number $($_.Bad), worst $($_.Worst)" }
    $lit = ($c | Measure-Object Lit -Sum).Sum
    Check ($c.Count -eq $count -and $off.Count -eq 0 -and $lit -gt 10000) ("$what ({0} pictures, {1} lit pixels, {2} differ)" -f $c.Count, $lit, ($c | Measure-Object Over -Sum).Sum)
}
Judge "undone" 40 "this mod's marks and reach leave no trace in the halo"
if ($haveWeather) {
    Judge "batched" 40 "placed lamps as Volumetric Weather's shader draws them"
    Judge "single" 40 "lights drawn one by one as Volumetric Weather's shader draws them, without the marks and the reach"
} else { Write-Host "SKIPPED: no Volumetric Weather repository beside this one, nothing compared with its shaders" }
Judge "again" 4 "the same picture again after three renders of other sizes"

foreach ($l in @($got -like "width *")) {
    $q = $l.Split(' '); $v = @{}
    for ($i = 3; $i -lt $q.Count; $i += 2) { $p = $q[$i + 1].Split(','); $v[$q[$i]] = @([double]::Parse($p[0], $inv), [double]::Parse($p[1], $inv)) }
    if (-not $haveWeather) { continue }
    $same = [Math]::Abs($v.off[0] - $v.game[0]) -lt 0.5 -and [Math]::Abs($v.off[1] - $v.game[1]) -le 0.002 * $v.game[1] + 0.01
    Check $same ("{0,-10} {1,-6}: the game's {2,5:F1} m wide, light {3,8:F1}; before this fix {4,5:F1} m, {5,8:F1}; row off {6,5:F1} m, {7,8:F1}; on {8,5:F1} m, {9,8:F1}; with Volumetric Weather drawing them {10,5:F1} m, {11,8:F1}" -f
        $q[1], $q[2], $v.game[0], $v.game[1], $v.was[0], $v.was[1], $v.off[0], $v.off[1], $v.on[0], $v.on[1], $v.both[0], $v.both[1])
}
$day = @($got -like "day *")
Check ($day.Count -eq 1 -and [double]::Parse($day[0].Split(' ')[1], $inv) -eq 0) "a lamp off by day draws nothing"
$sizes = @($got -like "size *")
$worst = 0.0; $mean = 0.0
foreach ($l in $sizes) { $q = $l.Split(' '); $worst = [Math]::Max($worst, [double]::Parse($q[9], $inv)); $mean = [Math]::Max($mean, [Math]::Abs([double]::Parse($q[5], $inv) / [double]::Parse($q[7], $inv) - 1)) }
Check ($sizes.Count -eq 12 -and $mean -lt 0.1 -and $worst -lt 0.15) ("Dynamic Resolution at 50, 125 and 200% of 1080 lines: the light within {0:P1} of the screen's, any eighth of the picture within {1:P1} of the brightest" -f $mean, $worst)
if ($failed) { Write-Host "$failed FAILED"; exit 1 }
Write-Host "ALL PASS ($UnityApi)"
