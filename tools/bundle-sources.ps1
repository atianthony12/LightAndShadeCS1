# The shader bundles' sources as one hash (2026-12-04, Volumetric Weather's and RealFlag's way), so a release knows
# whether a bundle was built from the shaders as they stand. Day to day only the Windows bundles are built
# (source\repos\CLAUDE.md), so the Mac and Linux ones go stale between releases, and a stale Mac bundle would pass
# test-metal while shipping old shaders.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\bundle-sources.ps1                # the main bundles' sources
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\bundle-sources.ps1 -Performance   # the Performance bundles'
#
# Main: every .shader and .cginc under UnityProject\Assets\RealLight (Ports\ included) + Editor\BundleBuilder.cs.
# Performance: every .shader, .cginc and .compute under UnityProject\Assets\Performance, every .cginc under
# Assets\RealLight (PropInstance.shader includes Ports\PropDefault.cginc) + Editor\PerformanceBundleBuilder.cs.
# Fsr (2026-12-20, build-fsr-bundle.ps1): everything under UnityProject\Assets\Fsr + Editor\FsrBundleBuilder.cs.
# Names relative to Assets and contents, line endings made LF (a checkout's autocrlf changes nothing).
# build-bundle.ps1 and build-performance-bundle.ps1 write it, per bundle they built, into
# RealLight\Resources\bundles-built-from.txt ("win <hash>", "perf-mac <hash>", ...); tools\release.ps1 refuses
# unless every bundle's line matches.

param([switch]$Performance, [switch]$Fsr)

$root = Split-Path -Parent $PSScriptRoot
$assets = Join-Path $root "UnityProject\Assets"

if ($Fsr) {
    $files = @(Get-ChildItem (Join-Path $assets "Fsr") -File -Recurse | Where-Object { @(".shader", ".cginc", ".compute", ".hlsl", ".h") -contains $_.Extension })
    $files += Get-Item (Join-Path $assets "Editor\FsrBundleBuilder.cs")
} elseif ($Performance) {
    $files = @(Get-ChildItem (Join-Path $assets "Performance") -File -Recurse | Where-Object { @(".shader", ".cginc", ".compute") -contains $_.Extension })
    $files += @(Get-ChildItem (Join-Path $assets "RealLight") -File -Recurse -Filter *.cginc)
    $files += Get-Item (Join-Path $assets "Editor\PerformanceBundleBuilder.cs")
} else {
    $files = @(Get-ChildItem (Join-Path $assets "RealLight") -File -Recurse | Where-Object { @(".shader", ".cginc") -contains $_.Extension })
    $files += Get-Item (Join-Path $assets "Editor\BundleBuilder.cs")
}

$text = New-Object System.Text.StringBuilder
$prefix = (Resolve-Path $assets).Path.Length + 1
foreach ($f in ($files | Sort-Object FullName)) {
    $name = $f.FullName.Substring($prefix).Replace('\', '/')
    # (Worked out first: inside a method's brackets the comma of -replace would part two arguments.)
    $content = [System.IO.File]::ReadAllText($f.FullName) -replace "`r`n", "`n"
    [void]$text.Append($name).Append("`n").Append($content).Append("`n")
}

$sha = [System.Security.Cryptography.SHA256]::Create()
$bytes = $sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($text.ToString()))
-join ($bytes | ForEach-Object { $_.ToString("x2") })
