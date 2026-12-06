# Unity's camera motion vectors when the camera is DISABLED and rendered by hand (Dynamic Resolution's and
# Lumina's way) against an enabled camera: real frames (the editor in play mode, NOT batch mode: batch mode
# never moves a frame on). Runs UnityProject\Assets\Editor\MotionVectorProbe.cs + Assets\DrProbe\MotionPlayProbe.cs.
# Found 2026-12-03: enabled 0 px while still; disabled-by-hand a constant stale vector -> TemporalAA.OwnMotion.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-motion-vectors.ps1

param([string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe")
. (Join-Path $PSScriptRoot "unity-api.ps1")

$project = (Resolve-Path (Join-Path $PSScriptRoot "..\UnityProject")).Path
$out = Join-Path $project "motion-output.txt"
if (Test-Path $out) { Remove-Item $out -Force }
$proc = Start-Process -FilePath $Unity -PassThru -ArgumentList @(
    $UnityForce, "-projectPath", "`"$project`"", "-executeMethod", "MotionVectorProbe.Run", "-logFile", "`"$(Join-Path $project 'motion.log')`"")
if (-not $proc.WaitForExit(400000)) { $proc.Kill(); Write-Host "FAIL  Unity did not finish"; exit 1 }
Test-UnityApi (Join-Path $project 'motion.log')
Remove-Item (Join-Path $project "motion-play.flag") -ErrorAction SilentlyContinue
if (-not (Test-Path $out)) { Write-Host "FAIL  no output; see UnityProject\motion.log"; exit 1 }
$got = Get-Content $out
$got | ForEach-Object { Write-Host "      $_" }
$enabled = ($got | Where-Object { $_ -like "enabled:*" }) -join ''
$byHand = ($got | Where-Object { $_ -like "disabled-by-hand:*" }) -join ''
# The last (still) frame of each: [fN x 1 centre X,Y px, ...]
function LastCentre([string]$l) { $m = [regex]::Matches($l, 'centre (-?[\d.]+),(-?[\d.]+) px'); $c = $m[$m.Count - 1]; return [math]::Abs([double]$c.Groups[1].Value) + [math]::Abs([double]$c.Groups[2].Value) }
$e = LastCentre $enabled; $h = LastCentre $byHand
Write-Host ("enabled camera, still: {0:F2} px; disabled and rendered by hand, still: {1:F2} px (stale when > 1: why TemporalAA has its own motion)" -f $e, $h)
if ($e -lt 0.01) { Write-Host "ok    an enabled camera's vectors are 0 when still" } else { Write-Host "FAIL  an enabled camera's vectors are not 0 when still"; exit 1 }
