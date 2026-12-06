# The engine facts Light and Shade's Dynamic Resolution / Lumina support stands on (RealLight\GameCamera.cs,
# RealLight\Lighting\RenderSize.cs), probed in the Unity 5.6 editor the way those mods draw: the game's camera
# DISABLED and rendered by hand from a stand-in camera's OnRenderImage, its target (the screen x a factor) set
# BEFORE Render(). Runs UnityProject\Assets\Editor\DrCameraProbe.cs (+ Assets\DrProbe\DrProbeParts.cs).
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-dr-camera.ps1

param([string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe")
. (Join-Path $PSScriptRoot "unity-api.ps1")

$project = Join-Path $PSScriptRoot "..\UnityProject"
$out = Join-Path $project "dr-camera-output.txt"
if (Test-Path $out) { Remove-Item $out -Force }
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-projectPath", "`"$project`"", "-executeMethod", "DrCameraProbe.Run",
    "-logFile", "`"$(Join-Path $project 'dr-camera.log')`"")
Test-UnityApi (Join-Path $project 'dr-camera.log')
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\dr-camera.log"; exit 1 }
$got = Get-Content $out
$got | ForEach-Object { Write-Host "        $_" }

$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}
function Line([string]$prefix) { return @($got | Where-Object { $_ -like "$prefix*" }) }

if (Line "EXCEPTION") { $failed++ }

$main = Line "main "
Check "Camera.main is the stand-in, not the game's camera (why GameCamera exists)" ($main -eq "main stand-in") ($main -join '')

$cb = (Line "callbacks ") -join ''
Check "the disabled game camera rendered by hand: OnPreCull, OnPreRender, OnPostRender and Camera.onPreCull fire, at the target's size" (
    $cb -match 'OnPreCull 320x180' -and $cb -match 'OnPreRender 320x180' -and $cb -match 'OnPostRender' -and $cb -match '\[onPreCull 320x180 target small\]') $cb

$fx = Line "effect "
Check "an image effect on it is handed the target's size, the depth texture too (smaller, larger)" (
    $fx.Count -eq 2 -and $fx[0] -match 'source 320x180 dest 320x180 depth 320x180' -and $fx[1] -match 'source 1280x720 dest 1280x720 depth 1280x720') ($fx -join '; ')

$aie = Line "after-image-effects "
Check "a buffer at AfterImageEffects on CameraTarget lands in the target (with and without an image effect)" (
    $aie.Count -eq 2 -and @($aie | Where-Object { $_ -notmatch 'target \(1\.00,0\.00,1\.00\)' }).Count -eq 0) ($aie -join '; ')

$swap = (Line "swap-in-precull ") -join ''
Check "a buffer swapped in onPreCull (removed, added) runs in that render" ($swap -match '\(0\.00,0\.00,1\.00\)') $swap

$rr = (Line "rerecord-in-precull ") -join ''
Check "an attached buffer re-recorded in onPreCull runs the new commands in that render" ($rr -match '\(0\.00,0\.00,1\.00\)') $rr

$rs = Line "resize-in-precull "
$rsOk = $rs.Count -eq 3 -and $rs[0] -match 'kept 320x180' -and $rs[1] -match 'kept 1280x720' -and $rs[2] -match 'kept 320x180' -and
        @($rs | Where-Object { $_ -match 'kept \S+ \(0\.00,0\.00,0\.00\)' }).Count -eq 0 -and
        @($rs | Where-Object { ($_ -replace '^.* kept \S+ (\(\S+\)) target (\(\S+\))$', '$1') -ne ($_ -replace '^.* kept \S+ (\(\S+\)) target (\(\S+\))$', '$2') }).Count -eq 0
Check "a texture an attached buffer writes, resized in onPreCull, is written at its new size in that render (small, large, small)" $rsOk ($rs -join '; ')

$tw = (Line "twice ") -join ''
Check "two renders a frame at two sizes: onPreCull sees each size, both targets drawn" (
    $tw -match '\[onPreCull 320x180 target small\]\[onPreCull 1280x720 target large\]' -and $tw -notmatch 'small \(0\.00,0\.00,0\.00\)' -and $tw -notmatch 'large \(0\.00,0\.00,0\.00\)') $tw

$o1 = (Line "outside null-target ") -join ''
$o2 = (Line "outside target-left-set ") -join ''
Check "outside the render: the screen's size; the target's while one is left set (Lumina's SetSSAAFactor)" (
    $o1 -match '^outside null-target (\d+x\d+) screen \1$' -and $o2 -match '1280x720') "$o1; $o2"

Remove-Item $out -ErrorAction SilentlyContinue
Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
