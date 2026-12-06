# The mod's instancing check (RealLight\Performance\InstancingGpuCheck.cs) run in the Unity 5.6
# editor over the bundle build-bundle.ps1 built (UnityProject\Bundles\win\reallight-performance, the bytes
# that ship): every way of instanced drawing, 64 cubes into a small picture, pixels counted against
# the same cubes drawn one by one. In Forward and in legacy deferred (the game's path), and through
# a CommandBuffer. Needs the GPU (the editor runs WITHOUT -nographics), and the game closed is
# kinder to it.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-performance-instancing.ps1
#
# Exit 0 when DrawMeshInstanced and DrawMeshInstancedIndirect both work in both paths. The line
# about the shader WITHOUT a material in the bundle says whether stripped variants were what made
# ForestPainter's grass draw nothing in the game on 2026-10-08.

param(
    [string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe"
)
. (Join-Path $PSScriptRoot "unity-api.ps1")

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$project = Join-Path $root "UnityProject"
$shared = Join-Path $root "RealLight\Performance\InstancingGpuCheck.cs"
$simDir = Join-Path $project "Assets\PerformanceSim"
$bundle = Join-Path $project "Bundles\win\reallight-performance"
$log = Join-Path $project "check-instancing.log"

if (-not (Test-Path $Unity)) { throw "Unity not found at $Unity" }
if (-not (Test-Path $bundle)) { throw "No bundle at ${bundle}: run build-bundle.ps1 first." }

New-Item -ItemType Directory -Force $simDir | Out-Null
Copy-Item $shared (Join-Path $simDir "InstancingGpuCheck.cs") -Force

if (Test-Path $log) { Remove-Item $log -Force }
Write-Host "Running the instancing check in the editor (with the GPU)..."
$p = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit",
    "-projectPath", "`"$project`"",
    "-executeMethod", "PerformanceInstancingCheck.Run",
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

Select-String -Path $log -Pattern "^INSTANCING CHECK" | ForEach-Object {
    $colour = "Gray"
    if ($_.Line -match "WORKS|CHECK OK|empty, as it should|draws, ") { $colour = "Green" }
    if ($_.Line -match "NOTHING|PARTLY|THREW|ERROR|FAILED|NOT EMPTY") { $colour = "Yellow" }
    Write-Host $_.Line -ForegroundColor $colour
}

$failed = $p.ExitCode -ne 0 -or -not (Select-String -Path $log -Pattern "INSTANCING CHECK OK" -SimpleMatch -Quiet)
if ($failed) { Write-Host "INSTANCING CHECK FAILED (exit $($p.ExitCode); see $log)" -ForegroundColor Red }

# GpuTreeCull.compute against its C# twin (Assets\Editor\PerformanceTreeCullCheck.cs), on made-up trees.
$treeLog = Join-Path $project "check-trees.log"
if (Test-Path $treeLog) { Remove-Item $treeLog -Force }
Write-Host "Running the GPU tree culling check in the editor..."
$q = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit",
    "-projectPath", "`"$project`"",
    "-executeMethod", "PerformanceTreeCullCheck.Run",
    "-logFile", "`"$treeLog`"")
Test-UnityApi $treeLog
Select-String -Path $treeLog -Pattern "^TREE CULL CHECK" | ForEach-Object {
    $colour = if ($_.Line -match "OK$| 0 slot") { "Green" } elseif ($_.Line -match "FAILED|ERROR|differ") { "Yellow" } else { "Gray" }
    Write-Host $_.Line -ForegroundColor $colour
}
if ($q.ExitCode -ne 0 -or -not (Select-String -Path $treeLog -Pattern "TREE CULL CHECK OK" -SimpleMatch -Quiet)) {
    Write-Host "TREE CULL CHECK FAILED (exit $($q.ExitCode); see $treeLog)" -ForegroundColor Red
    $failed = $true
}

if ($failed) { exit 1 }
exit 0
