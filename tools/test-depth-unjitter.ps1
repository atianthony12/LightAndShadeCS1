# The see-through queue against an un-jittered depth (RealLight/Taa passes 3-5, TemporalAA's
# DepthUnjitter) in Unity 5.6 (UnityProject\Assets\Editor\UnjitterTest.cs): an additive soft plane
# just in front of a slanted facade -- Workshop 2722988384's lit interiors -- through eight frames of
# the TAA's jitter, held against the same drawn with no jitter. Scenes 120 m off (the plane 15 cm in
# front) and 25 m off (2 cm), the facade turned each way across.
#   none       the see-through queue un-jittered, the depth jittered: the plane flickers
#   jittered   the see-through queue jittered too (tried 2026-10-29: steady, but far lamps flashed)
#   texture    the depth TEXTURE un-jittered alone (9aeb0a7: the soft fade; up close the depth test
#              still flickered, the author 10-30)
#   full       the depth texture and the depth BUFFER un-jittered, the jittered depth back after
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-depth-unjitter.ps1

param(
    [string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe"
)
. (Join-Path $PSScriptRoot "unity-api.ps1")

$project = Join-Path $PSScriptRoot "..\UnityProject"
$inv = [System.Globalization.CultureInfo]::InvariantCulture
$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" } else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}

$out = Join-Path $project "unjitter-output.txt"
if (Test-Path $out) { Remove-Item $out -Force }
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "UnjitterTest.Run", "-logFile", "`"$(Join-Path $project 'unjitter.log')`"")
Test-UnityApi (Join-Path $project 'unjitter.log')
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\unjitter.log"; exit 1 }
$got = Get-Content $out
$got | ForEach-Object { Write-Host "      $_" }
if ($got | Where-Object { $_ -like 'EXCEPTION*' }) { Write-Host "FAIL  the editor run"; exit 1 }

# case <scene> <mode> error e flicker f flickerworst w hidden h depthback d probefacade p probeseen s
$rows = foreach ($line in ($got | Where-Object { $_ -like 'case *' })) {
    $q = $line.Split(' ')
    [pscustomobject]@{ Scene = $q[1]; Mode = $q[2]; Error = [double]::Parse($q[4], $inv); Flicker = [double]::Parse($q[6], $inv)
        Worst = [double]::Parse($q[8], $inv); Hidden = [double]::Parse($q[10], $inv); Back = [double]::Parse($q[12], $inv)
        ProbeFacade = [double]::Parse($q[14], $inv); ProbeSeen = [double]::Parse($q[16], $inv) }
}
function Row($scene, $mode) { $rows | Where-Object { $_.Scene -eq $scene -and $_.Mode -eq $mode } }
$scenes = $rows | ForEach-Object { $_.Scene } | Select-Object -Unique

foreach ($s in $scenes) {
    $none = Row $s 'none'; $tex = Row $s 'texture'; $full = Row $s 'full'
    Check "${s}: the un-jittered depth (texture and buffer) -- the plane as with no jitter, steady frame to frame" `
        ($none.Flicker -gt 0.05 -and $full.Error -lt 0.02 -and $full.Flicker -lt 0.02 -and $full.Worst -lt 0.1) `
        ("flicker {0:P1} -> {1:P2} (worst {2:P1}), off the jitter-free picture {3:P2}; the texture alone {4:P1}" -f $none.Flicker, $full.Flicker, $full.Worst, $full.Error, $tex.Flicker)
    Check "  ${s}: the box still hides the plane; the depth texture after the queue the camera's own" ($full.Hidden -lt 0.005 -and $full.Back -lt 1e-5) `
        ("{0:P3} behind the box; depth texture off by {1:E1}" -f $full.Hidden, $full.Back)
    Check "  ${s}: the depth buffer back after the queue (a plane drawn then 10 m behind the facade: hidden by it, seen round it)" `
        ($full.ProbeFacade -lt 1e-3 -and $full.ProbeSeen -gt 1) ("on the facade {0:G3}, round it {1:G3}" -f $full.ProbeFacade, $full.ProbeSeen)
}
$near = Row 'near' 'texture'
Check "the texture alone leaves the close slope flickering (why the buffer too)" ($near.Flicker -gt 0.05) ("near, texture alone: flicker {0:P1}" -f $near.Flicker)

Remove-Item $out -ErrorAction SilentlyContinue
if ($failed) { Write-Host "$failed FAILED"; exit 1 } else { Write-Host "all passed" }
