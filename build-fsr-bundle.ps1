# Rebuilds FSR 3.1's shader bundle (UnityProject\Assets\Fsr: Windows, Direct3D 11 only) with Unity 5.6, checks it and puts it
# where the mod embeds it. Run it after editing anything there, then rebuild the mod.
#
#   .\build-fsr-bundle.ps1
#
# The build happens in a small copy of the project (a folder under %TEMP%): the whole project takes minutes to import.

param([string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe")

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $env:TEMP "LightAndShade-fsr-bundle"
$log = Join-Path $project "build.log"
$target = Join-Path $root "RealLight\Resources\reallight-fsr-win.bundle"
if (-not (Test-Path $Unity)) { throw "Unity not found at $Unity" }

# A mirror of the two things it builds from; the project's Library is kept between runs.
New-Item -ItemType Directory -Force (Join-Path $project "Assets\Editor") | Out-Null
robocopy (Join-Path $root "UnityProject\Assets\Fsr") (Join-Path $project "Assets\Fsr") /MIR /NJH /NJS /NFL /NDL /NP | Out-Null
robocopy (Join-Path $root "UnityProject\ProjectSettings") (Join-Path $project "ProjectSettings") /MIR /NJH /NJS /NFL /NDL /NP | Out-Null
Copy-Item (Join-Path $root "UnityProject\Assets\Editor\FsrBundleBuilder.cs*") (Join-Path $project "Assets\Editor") -Force
if (Test-Path $log) { Remove-Item $log -Force }

$p = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    "-batchmode", "-force-d3d11", "-quit", "-projectPath", "`"$project`"", "-executeMethod", "FsrBundleBuilder.Build", "-logFile", "`"$log`"")
$problems = @(Select-String -Path $log -Pattern "Shader error", "Shader warning", "error CS", "FSR BUNDLE MISSES", "FSR BUNDLE FAILED")
# Every wrapper is an empty pass off Direct3D 11, so nothing here may complain on any API.
if ($problems) { $problems | Select-Object -First 20 | ForEach-Object { Write-Host $_.Line -ForegroundColor Red }; throw "Shader problems; nothing copied ($log)" }
if ($p.ExitCode -ne 0 -or -not (Select-String -Path $log -Pattern "FSR BUNDLE OK" -SimpleMatch -Quiet)) { Get-Content $log -Tail 25; throw "The build failed (exit $($p.ExitCode)); see $log" }

$before = if (Test-Path $target) { (Get-FileHash $target -Algorithm SHA256).Hash } else { $null }
Copy-Item (Join-Path $project "Bundles\fsr-win\fsr") $target -Force
$hash = (Get-FileHash $target -Algorithm SHA256).Hash
Write-Host ("OK: {0} ({1} bytes, {2}) sha256 {3}" -f $target, (Get-Item $target).Length, $(if ($null -eq $before) { "new" } elseif ($before -eq $hash) { "UNCHANGED" } else { "changed" }), $hash) -ForegroundColor Green

# What it was built from (tools\bundle-sources.ps1 -Fsr), for tools\release.ps1.
$sources = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root "tools\bundle-sources.ps1") -Fsr
$stampFile = Join-Path $root "RealLight\Resources\bundles-built-from.txt"
$stamps = [ordered]@{}
foreach ($line in Get-Content $stampFile) { if ($line -match '^(\S+)\s+(\S+)') { $stamps[$Matches[1]] = $Matches[2] } }
$stamps["fsr-win"] = $sources
[System.IO.File]::WriteAllLines($stampFile, [string[]]@($stamps.Keys | Sort-Object | ForEach-Object { "$_ $($stamps[$_])" }))
Write-Host ("Recorded in {0}: fsr-win from sources {1}" -f $stampFile, $sources.Substring(0, 12))
