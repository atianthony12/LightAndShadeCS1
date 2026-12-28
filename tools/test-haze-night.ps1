# Volumetric Weather's haze over the horizon, dark on Natural's nights (RealLight\Lighting\CloudCover.cs DarkenHaze, 2026-12-28):
# the mod's own DLL on a box drawn with Volumetric Weather's own cloud shader in Unity 5.6, in a small project of its own in
# %TEMP%. The darkening lands in the render it is set for, at three target sizes and two in a row; day, twilight, Cinematic, a
# closed sky and the view from the clouds are left as they are; Volumetric Weather's material is never written.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-haze-night.ps1 [-Bundle <volumetricclouds-win.bundle>]
#
# Build the mod first (the DLL of bin\Debug is tested).
param(
    [string]$Bundle = "",
    [string]$Game = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed",
    [string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe"
)
. (Join-Path $PSScriptRoot "unity-api.ps1")
$root = Split-Path $PSScriptRoot
if (-not $Bundle) { $Bundle = Join-Path $root "..\VolumetricClouds\VolumetricClouds\Resources\volumetricclouds-win.bundle" }
if (-not (Test-Path $Bundle)) { Write-Host "SKIPPED: no Volumetric Weather bundle at $Bundle"; exit 0 }
$dll = Join-Path $root "RealLight\bin\Debug\LightAndShade.dll"
if (-not (Test-Path $dll)) { Write-Host "FAIL  build the mod first ($dll)"; exit 1 }
$project = Join-Path $env:TEMP "reallight-haze-night"
New-Item -ItemType Directory -Force (Join-Path $project "Assets\Editor"), (Join-Path $project "ProjectSettings") | Out-Null
Copy-Item (Join-Path $root "UnityProject\ProjectSettings\*") (Join-Path $project "ProjectSettings") -Force
Copy-Item (Join-Path $PSScriptRoot "haze\HazeNightTest.cs") (Join-Path $project "Assets\Editor") -Force
$out = Join-Path $project "haze-output.txt"
$log = Join-Path $project "haze.log"
Remove-Item $out, (Join-Path $project "ls.log") -Force -ErrorAction SilentlyContinue
$env:HAZE_GAME = $Game; $env:HAZE_LS = $dll; $env:HAZE_BUNDLE = (Resolve-Path $Bundle).Path
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "HazeNightTest.Run", "-logFile", "`"$log`"")
Test-UnityApi $log
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see $log"; exit 1 }
$got = Get-Content $out
$got | ForEach-Object { Write-Host "      $_" }
if (@($got -like "EXCEPTION*").Count -gt 0 -or @($got -match '^wrong 0$').Count -ne 1) { Write-Host "FAILED"; exit 1 }
Write-Host "ALL PASS ($UnityApi)"
