# Rebuilds the instancing test's shader bundle with Unity 5.6, checks what it holds, and drops it
# where the mod embeds it (RealLight\Resources). Run this after editing anything under
# UnityProject\Assets, then rebuild the mod.
#
#   .\build-bundle.ps1          # the Windows bundle (day to day: the author's rule, 2026-10-30)
#   .\build-bundle.ps1 -All     # Windows, Linux and Mac (a release; then test-metal / test-amd)
#
# Light and Shade has never shipped a Mac or Linux bundle: without one, ShaderBundle says so in the log
# on those platforms and the instancing test does not run there.
#
# What it checks, and why (the sister mods' lessons):
# - Unity's log for "Shader error" / "Shader warning": a shader that fails to compile still
#   produces a bundle (containing a broken shader) and exit code 0.
# - Assets\Editor\PerformanceShaderCheck.cs: the errors Unity keeps on the imported asset and never prints,
#   and each shader's passes.
# - The instanced material (PerformanceBundleBuilder: "BUNDLE BUILD: material ... enableInstancing=True"):
#   without it Unity strips InstanceTest's INSTANCING_ON variants from the bundle.
# - tools\bundle-apis.ps1 on EACH BUNDLE THAT SHIPS (built uncompressed for that reason): every
#   shader named in PerformanceBundleBuilder.cs must be in it, with real code for every graphics API of its
#   platform. Unity leaves an EMPTY 4-byte blob, no message, exit 0, for an API it cannot compile
#   a shader for (Metal at `#pragma target 4.0`; InstanceTestIndirect needs 4.5).
# - Each bundle's hash before and after, printed: UNCHANGED after a shader edit is a problem,
#   UNCHANGED without one is expected (bundle builds are deterministic).
# Then run tools\test-performance-instancing.ps1: the mod's own check, in the editor, over the bundle built here.

param(
    [string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe",
    # Every platform (release builds only).
    [switch]$All
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root "UnityProject"
$log = Join-Path $project "build.log"
$resources = Join-Path $root "RealLight\Resources"
$apisTool = Join-Path $root "tools\bundle-apis.ps1"
$builder = Join-Path $project "Assets\Editor\PerformanceBundleBuilder.cs"
$shared = Join-Path $root "RealLight\Performance\InstancingGpuCheck.cs"
$simDir = Join-Path $project "Assets\PerformanceSim"

# One row per bundle: its name, and the platform ids every shader in it must carry
# (1 D3D9, 4 D3D11, 14 Metal, 15 OpenGLCore, 18 Vulkan). Must match PerformanceBundleBuilder.Targets.
$targets = @(
    @{ Name = "win";   Platforms = "4,15";  Needs = "Direct3D 11 + OpenGL Core" },
    @{ Name = "linux"; Platforms = "15";    Needs = "OpenGL Core" },
    @{ Name = "mac";   Platforms = "14,15"; Needs = "Metal + OpenGL Core" }
)
if (-not $All) {
    $targets = @($targets | Where-Object { $_.Name -eq "win" })
}

if (-not (Test-Path $Unity)) { throw "Unity not found at $Unity" }
if (-not (Test-Path $apisTool)) { throw "Missing $apisTool" }
if (-not (Test-Path $builder)) { throw "Missing $builder" }
if (-not (Test-Path $shared)) { throw "Missing $shared" }

# The shaders to expect, by their names inside the files: read out of PerformanceBundleBuilder.cs's list
# of files, the one list.
$shaders = @()
foreach ($m in [regex]::Matches((Get-Content $builder -Raw), '"(Assets/Performance/Shaders/\w+\.shader)"')) {
    $file = Join-Path $project ($m.Groups[1].Value -replace '/', '\')
    if (-not (Test-Path $file)) { throw "Missing $file (listed in PerformanceBundleBuilder.cs)" }
    $name = [regex]::Match((Get-Content $file -Raw), 'Shader\s+"([^"]+)"').Groups[1].Value
    if (-not $name) { throw "No Shader name in $file" }
    $shaders += $name
}
if ($shaders.Count -eq 0) { throw "No shader names found in $builder" }
Write-Host ("Expecting {0} shaders: {1}" -f $shaders.Count, ($shaders -join ", "))

New-Item -ItemType Directory -Force $resources | Out-Null
$before = @{}
foreach ($t in $targets) {
    $f = Join-Path $resources ("reallight-performance-" + $t.Name + ".bundle")
    $before[$t.Name] = if (Test-Path $f) { (Get-FileHash $f -Algorithm SHA256).Hash } else { $null }
}

# The editor compiles every script under Assets first, PerformanceInstancingCheck.cs included, which needs the
# mod's InstancingGpuCheck.cs: refresh the copy, or a stale one fails the build.
New-Item -ItemType Directory -Force $simDir | Out-Null
Copy-Item $shared (Join-Path $simDir "InstancingGpuCheck.cs") -Force

$checkLog = Join-Path $project "check.log"
if (Test-Path $checkLog) { Remove-Item $checkLog -Force }
Write-Host "Checking the shaders compile (PerformanceShaderCheck)..."
$c = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    "-batchmode", "-nographics", "-quit",
    "-projectPath", "`"$project`"",
    "-executeMethod", "PerformanceShaderCheck.Run",
    "-logFile", "`"$checkLog`"")
if (-not (Test-Path $checkLog)) { throw "Unity wrote no log ($checkLog): it did not start." }
if (Select-String -Path $checkLog -Pattern "another Unity instance is running with this project open" -SimpleMatch -Quiet) {
    throw "Another Unity instance has $project open: close it and run again."
}
Select-String -Path $checkLog -Pattern "SHADER CHECK" -SimpleMatch | ForEach-Object { Write-Host $_.Line }
if ($c.ExitCode -ne 0 -or -not (Select-String -Path $checkLog -Pattern "SHADER CHECK OK" -SimpleMatch -Quiet)) {
    Select-String -Path $checkLog -Pattern "error CS", "Scripts have compiler errors" -SimpleMatch | ForEach-Object { Write-Host $_.Line -ForegroundColor Red }
    throw "A shader or script does not compile (see above and $checkLog); nothing built."
}

if (Test-Path $log) { Remove-Item $log -Force }
$names = ($targets | ForEach-Object { $_.Name }) -join ","
Write-Host "Building the bundles ($names) with Unity (headless)..."
$p = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    "-batchmode", "-nographics", "-quit",
    "-projectPath", "`"$project`"",
    "-executeMethod", "PerformanceBundleBuilder.Build",
    "-logFile", "`"$log`"",
    "-bundleTargets", $names)

Select-String -Path $log -Pattern "^BUNDLE BUILD" | ForEach-Object {
    $colour = if ($_.Line -match "ERROR|FAILED") { "Red" } else { "Gray" }
    Write-Host $_.Line -ForegroundColor $colour
}
if ($p.ExitCode -ne 0) {
    Get-Content $log -Tail 25
    throw "Unity exited with code $($p.ExitCode). See $log"
}

$shaderProblems = Select-String -Path $log -Pattern "Shader error", "Shader warning" -SimpleMatch
if ($shaderProblems) {
    $shaderProblems | ForEach-Object { Write-Host $_.Line -ForegroundColor Red }
    throw "A shader compiled with errors or warnings; nothing copied."
}

if (-not (Select-String -Path $log -Pattern "enableInstancing=True" -SimpleMatch -Quiet)) {
    throw "The instanced material was not made (no 'enableInstancing=True' in $log); nothing copied."
}

foreach ($t in $targets) {
    $marker = "BUNDLE BUILD OK: " + $t.Name
    if (-not (Select-String -Path $log -Pattern $marker -SimpleMatch -Quiet)) {
        throw "Marker '$marker' missing from the log. See $log"
    }
}

Write-Host "Checking what each bundle holds..."
foreach ($t in $targets) {
    $built = Join-Path $project ("Bundles\" + $t.Name + "\reallight-performance")
    & powershell -NoProfile -ExecutionPolicy Bypass -File $apisTool -Bundle $built -Expect $t.Platforms -Shaders ($shaders -join ",")
    if ($LASTEXITCODE -ne 0) {
        throw ("The " + $t.Name + " bundle does not hold " + $t.Needs + " for every shader; nothing copied.")
    }
}

foreach ($t in $targets) {
    $src = Join-Path $project ("Bundles\" + $t.Name + "\reallight-performance")
    $dst = Join-Path $resources ("reallight-performance-" + $t.Name + ".bundle")
    Copy-Item $src $dst -Force
    $hash = (Get-FileHash $dst -Algorithm SHA256).Hash
    $state = if ($null -eq $before[$t.Name]) { "new" } elseif ($before[$t.Name] -eq $hash) { "UNCHANGED" } else { "changed" }
    Write-Host ("OK: {0} ({1} bytes, {2}) sha256 {3}" -f $dst, (Get-Item $dst).Length, $state, $hash) -ForegroundColor Green
}

# What each bundle was built from (tools\bundle-sources.ps1 -Performance), for tools\release.ps1 ("perf-<name>").
$sourcesHash = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot "tools\bundle-sources.ps1") -Performance
$stampFile = Join-Path $resources "bundles-built-from.txt"
$stamps = [ordered]@{}
if (Test-Path $stampFile) { foreach ($line in Get-Content $stampFile) { if ($line -match '^(\S+)\s+(\S+)') { $stamps[$Matches[1]] = $Matches[2] } } }
foreach ($t in $targets) { $stamps["perf-" + $t.Name] = $sourcesHash }
[System.IO.File]::WriteAllLines($stampFile, [string[]]@($stamps.Keys | Sort-Object | ForEach-Object { "$_ $($stamps[$_])" }))
Write-Host ("Recorded in {0}: {1} from sources {2}" -f $stampFile, (($targets | ForEach-Object { "perf-" + $_.Name }) -join ", "), $sourcesHash.Substring(0, 12))

Write-Host "Now run tools\test-performance-instancing.ps1 (the check over this bundle), then rebuild the mod to embed it."
