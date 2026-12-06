# The props on the graphics card (RealLight/Performance/PropInstance, PropInstancer) against the props the
# game's way (Light and Shade's port of Custom/Props/Prop/Default with the game's block), in the Unity 5.6 editor
# over the bundles that ship (UnityProject\Bundles\win\reallight and reallight-performance: build both first).
# Pixel by pixel in legacy deferred, HDR, with a shadowing sun: the material channel off and on, three target
# sizes (Dynamic Resolution's smaller and larger renders), the camera rendered twice in a frame, a size change.
# Needs the GPU (no -nographics); the game closed is kinder to it.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-prop-instance-shader.ps1
param(
    [string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe"
)
. (Join-Path $PSScriptRoot "unity-api.ps1")

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$project = Join-Path $root "UnityProject"
$log = Join-Path $project "check-prop-instance.log"
foreach ($b in @("Bundles\win\reallight", "Bundles\win\reallight-performance")) {
    if (-not (Test-Path (Join-Path $project $b))) { throw "No bundle ${b}: run build-bundle.ps1 -Only win and build-performance-bundle.ps1 first." }
}

if (Test-Path $log) { Remove-Item $log -Force }
Write-Host "Running the props test in the editor (with the GPU)..."
$p = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit",
    "-projectPath", "`"$project`"",
    "-executeMethod", "PropInstanceShaderTest.Run",
    "-logFile", "`"$log`"")
Test-UnityApi $log
if (-not (Test-Path $log)) { throw "Unity wrote no log ($log): it did not start." }
if (Select-String -Path $log -Pattern "another Unity instance is running with this project open" -SimpleMatch -Quiet) {
    throw "Another Unity instance has $project open: close it and run again."
}

$cs = Select-String -Path $log -Pattern "error CS" -SimpleMatch
if ($cs) {
    $cs | ForEach-Object { Write-Host $_.Line -ForegroundColor Red }
    throw "Scripts do not compile (see above and $log)."
}

Select-String -Path $log -Pattern "^PROP TEST" | ForEach-Object { Write-Host $_.Line }
if ($p.ExitCode -ne 0 -or -not (Select-String -Path $log -Pattern "PROP TEST OK" -SimpleMatch -Quiet)) {
    Write-Host "PROP TEST FAILED (exit $($p.ExitCode); see $log)" -ForegroundColor Red
    exit 1
}

Write-Host "ALL PASS"
