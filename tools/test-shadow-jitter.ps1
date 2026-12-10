# Does the TAA's jitter move the sun's shadow map? (2026-12-08: the author's trees' shadows flickering with the game paused
# and the sun still.) Runs UnityProject\Assets\Editor\ShadowJitterProbe.cs in the Unity 5.6 editor: a canopy of small
# casters, Unity's stable-fit cascades, the camera and the sun still, 8 frames per mode, each held against the first
# (still / jitter / jittercull / cullonly: see the probe's header).
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-shadow-jitter.ps1

param([string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe")
. (Join-Path $PSScriptRoot "unity-api.ps1")

$project = Join-Path $PSScriptRoot "..\UnityProject"
$out = Join-Path $project "shadow-jitter-output.txt"
if (Test-Path $out) { Remove-Item $out -Force }
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "ShadowJitterProbe.Run", "-logFile", "`"$(Join-Path $project 'shadow-jitter.log')`"")
Test-UnityApi (Join-Path $project 'shadow-jitter.log')
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\shadow-jitter.log"; exit 1 }
Get-Content $out
