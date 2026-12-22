# Rebuilds FSR 3.1's shader bundle (UnityProject\Assets\Fsr) with Unity 5.6, checks it and puts it where the mod embeds it. Run it
# after editing anything there, then rebuild the mod.
#
#   .\build-fsr-bundle.ps1          Windows alone (Direct3D 11): day to day
#   .\build-fsr-bundle.ps1 -All     Linux (OpenGL Core) and the Mac (Metal) too: before a release or a test build for them
#
# The build happens in a small copy of the project (a folder under %TEMP%): the whole project takes minutes to import.

param([switch]$All, [string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe")

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $env:TEMP "LightAndShade-fsr-bundle"
$log = Join-Path $project "build.log"
$platforms = @(if ($All) { "win", "linux", "mac" } else { "win" })
if (-not (Test-Path $Unity)) { throw "Unity not found at $Unity" }

# A mirror of the two things it builds from; the project's Library is kept between runs.
New-Item -ItemType Directory -Force (Join-Path $project "Assets\Editor") | Out-Null
robocopy (Join-Path $root "UnityProject\Assets\Fsr") (Join-Path $project "Assets\Fsr") /MIR /NJH /NJS /NFL /NDL /NP | Out-Null
robocopy (Join-Path $root "UnityProject\ProjectSettings") (Join-Path $project "ProjectSettings") /MIR /NJH /NJS /NFL /NDL /NP | Out-Null
Copy-Item (Join-Path $root "UnityProject\Assets\Editor\FsrBundleBuilder.cs*") (Join-Path $project "Assets\Editor") -Force
if (Test-Path $log) { Remove-Item $log -Force }

$env:FSR_BUNDLES = $platforms -join ","
$p = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    "-batchmode", "-force-d3d11", "-quit", "-projectPath", "`"$project`"", "-executeMethod", "FsrBundleBuilder.Build", "-logFile", "`"$log`"")
$problems = @(Select-String -Path $log -Pattern "Shader error", "Shader warning", "error CS", "FSR BUNDLE MISSES", "FSR BUNDLE FAILED")
# Every wrapper is an empty pass off Direct3D 11, so nothing here may complain on any API.
if ($problems) { $problems | Select-Object -First 20 | ForEach-Object { Write-Host $_.Line -ForegroundColor Red }; throw "Shader problems; nothing copied ($log)" }
if ($p.ExitCode -ne 0 -or -not (Select-String -Path $log -Pattern "FSR BUNDLE OK" -SimpleMatch -Quiet)) { Get-Content $log -Tail 25; throw "The build failed (exit $($p.ExitCode)); see $log" }

# Linux's and the Mac's do not open in this editor: a program a compute pass is counted in the file itself (an API that refused one
# leaves an empty kernel behind, and a build that says nothing).
$marks = @{ linux = "layout\(local_size_x"; mac = "(?m)^kernel void computeMain" }
$builder = Get-Content (Join-Path $root "UnityProject\Assets\Editor\FsrBundleBuilder.cs") -Raw
$passes = [regex]::Matches($builder, '"Assets/Fsr/\w+\.compute"').Count
foreach ($name in $platforms) {
    if (-not $marks[$name]) { continue }
    $text = [System.Text.Encoding]::ASCII.GetString([System.IO.File]::ReadAllBytes((Join-Path $project "Bundles\fsr-$name\fsr")))
    $found = [regex]::Matches($text, $marks[$name]).Count
    if ($found -ne $passes) { throw "The $name bundle holds $found compute programs, not $passes; nothing copied" }
}

foreach ($name in $platforms) {
    $target = Join-Path $root "RealLight\Resources\reallight-fsr-$name.bundle"
    $before = if (Test-Path $target) { (Get-FileHash $target -Algorithm SHA256).Hash } else { $null }
    Copy-Item (Join-Path $project "Bundles\fsr-$name\fsr") $target -Force
    $hash = (Get-FileHash $target -Algorithm SHA256).Hash
    Write-Host ("OK: {0} ({1} bytes, {2}) sha256 {3}" -f $target, (Get-Item $target).Length, $(if ($null -eq $before) { "new" } elseif ($before -eq $hash) { "UNCHANGED" } else { "changed" }), $hash) -ForegroundColor Green
}

# What it was built from (tools\bundle-sources.ps1 -Fsr), for tools\release.ps1.
$sources = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root "tools\bundle-sources.ps1") -Fsr
$stampFile = Join-Path $root "RealLight\Resources\bundles-built-from.txt"
$stamps = [ordered]@{}
foreach ($line in Get-Content $stampFile) { if ($line -match '^(\S+)\s+(\S+)') { $stamps[$Matches[1]] = $Matches[2] } }
foreach ($name in $platforms) { $stamps["fsr-$name"] = $sources }
[System.IO.File]::WriteAllLines($stampFile, [string[]]@($stamps.Keys | Sort-Object | ForEach-Object { "$_ $($stamps[$_])" }))
Write-Host ("Recorded in {0}: {1} from sources {2}" -f $stampFile, (($platforms | ForEach-Object { "fsr-$_" }) -join ", "), $sources.Substring(0, 12))
