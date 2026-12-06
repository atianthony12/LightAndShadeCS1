# Unity's "Dimensions of color surface does not match dimensions of depth surface" (2026-11-25: 49 449 times in one
# game session, about once a frame). Unity 5.6 warns on EVERY CommandBuffer.SetRenderTarget that names
# BuiltinRenderTextureType.None as the depth (one target or several, full size or not); the shade by pixel's gather
# did. This runs UnityProject\Assets\Editor\DepthBindProbe.cs in the Unity 5.6 editor: each of the mod's ways of
# binding a target of its own, alone on a legacy deferred HDR camera, the warnings counted over four renders; the
# binds as the mod has them now must give none and draw the same pixels as before; then the same with the camera's
# target swapped smaller and larger (Dynamic Resolution / Lumina), two renders a frame and a size change.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-depth-binds.ps1

param([string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe")
. (Join-Path $PSScriptRoot "unity-api.ps1")

$project = Join-Path $PSScriptRoot "..\UnityProject"
$out = Join-Path $project "depth-bind-output.txt"
if (Test-Path $out) { Remove-Item $out -Force }
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-projectPath", "`"$project`"", "-executeMethod", "DepthBindProbe.Run",
    "-logFile", "`"$(Join-Path $project 'depth-bind.log')`"")
Test-UnityApi (Join-Path $project 'depth-bind.log')
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\depth-bind.log"; exit 1 }
$got = Get-Content $out
$got | ForEach-Object { Write-Host "        $_" }

$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}
function Warnings([string]$case) {
    $line = $got | Where-Object { $_ -like "case $case *" }
    if (-not $line) { return -1 }
    return [int]($line.Split(' ')[-1])
}

if ($got | Where-Object { $_ -like "EXCEPTION*" }) { $failed++ }
Check "the probe sees the warning: the gather bound with depth None (as it was) warns every render" (((Warnings 'gather-half-old') -eq 4) -and ((Warnings 'gather-full-old') -eq 4)) ("half {0}, full {1} of 4" -f (Warnings 'gather-half-old'), (Warnings 'gather-full-old'))
Check "the gather bound with its first target's own depth (the mod now): none" (((Warnings 'gather-half-new') -eq 0) -and ((Warnings 'gather-full-new') -eq 0)) ("half {0}, full {1}" -f (Warnings 'gather-half-new'), (Warnings 'gather-full-new'))
Check "the history, the depth pyramid, the sun glare's 1 x 1 bound alone, a half-size Blit: none" (((Warnings 'history') + (Warnings 'pyramid') + (Warnings 'sunglare') + (Warnings 'half-blit') + (Warnings 'none')) -eq 0) "0 each"
$same = $got | Where-Object { $_ -like "same *" }
$allSame = @($same | Where-Object { $_ -notmatch '^same \S+ 0px-differ' -and $_ -notmatch '^same picture 0px-differ\S+ 0px-differ' }).Count -eq 0
$drawn = @($got | Where-Object { $_ -like "same gather*" -and $_ -match 'drawn 0/' }).Count -eq 0
Check "the same pixels drawn either way (the gather at half and full size, the history), something drawn" ($allSame -and $drawn) (($same -join '; '))
$dr = $got | Where-Object { $_ -like "dr *" }
$drOk = @($dr | Where-Object { $_ -notmatch 'warnings 0' }).Count -eq 0 -and @($dr | Where-Object { $_ -match 'drawn 0/' }).Count -eq 0 -and $dr.Count -eq 3
Check "Dynamic Resolution: the target swapped smaller and larger, twice a frame, a size change: none, both drawn" $drOk (($dr -join '; '))

Remove-Item $out -ErrorAction SilentlyContinue
Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
