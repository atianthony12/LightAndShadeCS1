# The capture's surface picture (RealLight/Surface: each pixel's world normal and distance, from
# the depth texture) against the scene itself, in Unity 5.6: UnityProject\Assets\Editor\
# SurfaceShaderTest.cs draws a ground plane and a turned box from 100 m up through the command
# buffer RealLight/Capture/SurfaceShot.cs builds, and compares every texel with a physics ray
# cast through its centre. Checks: the right way up (the ground at the bottom faces up), the
# normals within 5 degrees (1 on average), the distances within 4%, the sky where nothing was hit, the screen
# itself untouched. Run after build-bundle.ps1 (the shader compiles):
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-surface-shader.ps1

param(
    [string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe"
)
. (Join-Path $PSScriptRoot "unity-api.ps1")

$project = Join-Path $PSScriptRoot "..\UnityProject"
$inv = [System.Globalization.CultureInfo]::InvariantCulture
$failed = 0

function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}
function D([string]$s) { return [double]::Parse($s, $inv) }

$out = Join-Path $project "surface-test-output.txt"
if (Test-Path $out) { Remove-Item $out -Force }
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "SurfaceShaderTest.Run",
    "-logFile", "`"$(Join-Path $project 'surface-test.log')`"")
Test-UnityApi (Join-Path $project 'surface-test.log')
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\surface-test.log"; exit 1 }
$lines = Get-Content $out
$lines | ForEach-Object { Write-Host "  | $_" }
if ($lines | Where-Object { $_ -like "EXCEPTION*" }) { Write-Host "FAIL  the test threw"; exit 1 }

$shaderLine = $lines | Where-Object { $_ -like "shader *" }
Check "the shader compiled, one pass" ($shaderLine -like "*supported=True passes=1*") $shaderLine

$t = ($lines | Where-Object { $_ -like "texels *" }).Split(' ')
$checked = [int]$t[2]; $skyRight = [int]$t[6]; $skyWrong = [int]$t[8]; $hitAsSky = [int]$t[10]
Check "most texels checked (not at an edge)" ($checked -gt 1000) "$checked"
Check "the sky where nothing is hit" ($skyRight -gt 50 -and $skyWrong -eq 0) "sky $skyRight, wrong $skyWrong"
Check "nothing drawn shows as sky" ($hitAsSky -eq 0) "$hitAsSky"

$a = ($lines | Where-Object { $_ -like "angle *" }).Split(' ')
# Limits from the first runs: the far ground (600 m+, 10-20 deg) is where the depth buffer's
# precision and 8-bit normals show (worst 3.4 deg, mean 0.3); the distance's 8-bit log step is
# +-2.1%, plus half a full-size pixel at a low angle (worst 3.1%). Enough to tell a sun-facing
# front from a turned-away one, which is all the analysis asks.
Check "normals within 5 degrees of the surface's (every texel), 1 on average" ((D $a[2]) -lt 5.0 -and (D $a[4]) -lt 1.0) ("worst {0} deg, mean {1}" -f $a[2], $a[4])
$d = ($lines | Where-Object { $_ -like "distance *" }).Split(' ')
Check "distances within 4% (8-bit log: +-2.1%, and half a pixel at a low angle)" ((D $d[2]) -lt 0.04) ("worst {0:P2}" -f (D $d[2]))

$g = ($lines | Where-Object { $_ -like "probe ground *" }).Split(' ')
Check "the ground at the bottom of the picture faces up (the picture is the right way up)" ((D $g[4]) -gt 0.98) ($g[3..5] -join ' ')
$s = ($lines | Where-Object { $_ -like "screen *" }).Split(' ')
Check "the screen itself untouched" ((D $s[1]) -lt 1e-6) $s[1]

Remove-Item $out -ErrorAction SilentlyContinue
Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
