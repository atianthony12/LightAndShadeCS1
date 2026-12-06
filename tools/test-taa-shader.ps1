# Light and Shade's anti-aliasing (RealLight/Taa; Lighting\TemporalAA.cs) in numbers, no pictures: a hard
# slanted edge drawn through the effect as the mod drives it (Render It!'s settings: jitter 1,
# blending 0.99, sharpen 0) for 400 frames, still and panning a quarter pixel a frame, against the
# same view supersampled 8x8 (the edge's true coverage) and the plain aliased frame -- drawn by
# Unity 5.6 (UnityProject\Assets\Editor\TaaShaderTest.cs). Run after build-bundle.ps1:
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-taa-shader.ps1

param(
    [string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe"
)
. (Join-Path $PSScriptRoot "unity-api.ps1")

$project = Join-Path $PSScriptRoot "..\UnityProject"
$inv = [System.Globalization.CultureInfo]::InvariantCulture
$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}

$out = Join-Path $project "taa-test-output.txt"
if (Test-Path $out) { Remove-Item $out -Force }
# No -quit: the test draws one frame per editor update (the camera's motion vectors need a
# previous frame) and exits by itself; killed after 5 minutes.
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -PassThru -ArgumentList @(
    $UnityBatch, "-projectPath", "`"$project`"", "-executeMethod", "TaaShaderTest.Run",
    "-logFile", "`"$(Join-Path $project 'taa-test.log')`"")
if (-not $proc.WaitForExit(300000)) { $proc.Kill(); Write-Host "FAIL  Unity did not finish in 5 minutes; see UnityProject\taa-test.log"; exit 1 }
Test-UnityApi (Join-Path $project 'taa-test.log')
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\taa-test.log"; exit 1 }
$got = Get-Content $out
$got | ForEach-Object { Write-Host "      $_" }
if ($got | Where-Object { $_ -like "EXCEPTION*" -or $_ -like "*MISSING*" -or $_ -like "*supported=False*" }) { $failed++ }
Check "the shader: seven passes (the solver, the history's start, the sharpening, the depth un-jittered, into the depth buffer and back, the jittered depth copied for OpenGL)" ($got -match "passes=7") (($got | Where-Object { $_ -like "shader *" }) -join "")

# The sharpening (pass 2): AMD's CAS, sharpen only, at its default and strongest lobes.
foreach ($l in @($got | Where-Object { $_ -like "sharpen peak *" })) {
    $q = $l.Split(' ')
    $peak = $q[2]; $diff = [double]::Parse($q[4], $inv); $changed = [int]$q[6]; $all = [int]$q[8]; $alpha = [double]::Parse($q[10], $inv)
    $kept = [int]$q[12]; $over = [int]$q[14]; $low = [double]::Parse($q[16], $inv); $high = [double]::Parse($q[17], $inv)
    Check "sharpening, lobe $peak`: AMD's CAS formula, every channel" ($diff -lt 1e-4) ("worst {0:E1}; {1} of {2} pixels changed" -f $diff, $changed, $all)
    Check "  it sharpens (most pixels of the edge, ramp and noise change), alpha kept" ($changed -gt $all / 2 -and $alpha -eq 0) ("{0} of {1}; alpha off by {2}" -f $changed, $all, $alpha)
    Check "  values over 1 left as they were (CAS sharpens nothing there), the rest within 0..1" ($kept -eq $over -and $over -gt 0 -and $low -ge 0 -and $high -le 1) ("{0} of {1} kept; range {2:F4}..{3:F4}" -f $kept, $over, $low, $high)
    $redKept = [int]$q[19]; $red = [int]$q[21]
    Check "  red over 1 beside green under it (a low sun's sky) not clipped to 1 where CAS sharpens" ($red -gt 0 -and $redKept -eq $red) ("{0} of {1} kept" -f $redKept, $red)
}
$sharp = ($got | Where-Object { $_ -like "sharpened-still *" }).Split(' ')
Check "the still view sharpened = CAS on the unsharpened TAA's picture (the history never sharpened)" ([double]::Parse($sharp[2], $inv) -lt 2e-3 -and [double]::Parse($sharp[4], $inv) -gt 0.01) ("apart by {0:E1}; {1:F3} from the unsharpened picture" -f [double]::Parse($sharp[2], $inv), [double]::Parse($sharp[4], $inv))

function Line([string]$name) {
    $q = ($got | Where-Object { $_ -like "$name edges *" }).Split(' ')
    return @{ Edges = [int]$q[2]; Plain = [double]::Parse($q[4], $inv); Taa = [double]::Parse($q[6], $inv); Interior = [double]::Parse($q[8], $inv) }
}

# PPv1's TAA as Render It! runs it: its Halton jitter is 0..1 pixel (not centred), un-jittered by a
# bilinear read -- a slight softening at edges; 0.99 blending when moving too (PPv1's default 0.85)
# -- a slow, soft history in motion. The thresholds are that algorithm's, not an ideal filter's.
$still = Line "still"
Check "still: the edge's error under half the aliased frame's" ($still.Taa -le $still.Plain / 2) ("{0} edge px: aliased {1:F3}, TAA {2:F3}" -f $still.Edges, $still.Plain, $still.Taa)
Check "  next to the edge at most a tenth off (the bilinear un-jitter's softening), nothing shifted" ($still.Interior -lt 0.1) ("worst {0:F4}" -f $still.Interior)
$settled = [double]::Parse((($got | Where-Object { $_ -like "still settled *" }).Split(' '))[2], $inv)
Check "  settled: the last 8 frames (one jitter cycle) within 6/255 of each other" ($settled -lt 6 / 255) ("{0:F4}" -f $settled)

$still0 = Line "nomotion"
Check "  without the motion vectors the same (still: they are 0)" ([math]::Abs($still0.Taa - $still.Taa) -lt 0.005) ("TAA {0:F3} / {1:F3}" -f $still0.Taa, $still.Taa)

$pan = Line "panning"
$pan0 = Line "panning-unfollowed"
Check "panning a quarter pixel a frame: the edge's error under the aliased frame's" ($pan.Taa -lt $pan.Plain) ("{0} edge px: aliased {1:F3}, TAA {2:F3}, worst elsewhere {3:F3}" -f $pan.Edges, $pan.Plain, $pan.Taa, $pan.Interior)
Check "  the history follows the motion vectors: better than left where it was" ($pan.Taa -lt $pan0.Taa -and $pan.Interior -le $pan0.Interior) ("TAA {0:F3} / {1:F3} unfollowed; worst elsewhere {2:F3} / {3:F3}" -f $pan.Taa, $pan0.Taa, $pan.Interior, $pan0.Interior)

$own = Line "panning-own"
Check "panning with the camera's own motion, Unity's vectors stale (Dynamic Resolution / Lumina): as good as with true vectors" (
    $own.Taa -lt $own.Plain -and $own.Taa -le $pan.Taa * 1.15 + 0.005 -and $own.Interior -le $pan.Interior + 0.02) (
    "TAA {0:F3} (true vectors {1:F3}, aliased {2:F3}); worst elsewhere {3:F3} / {4:F3}" -f $own.Taa, $pan.Taa, $own.Plain, $own.Interior, $pan.Interior)

$rise = Line "rising-own"
$rise0 = Line "rising-unfollowed"
Check "  rising (the vertical's sign): its own motion beats the aliased frame and the history left where it was" (
    $rise.Taa -lt $rise.Plain -and $rise.Taa -lt $rise0.Taa * 0.6 -and $rise.Interior -lt $rise0.Interior) (
    "TAA {0:F3} (aliased {1:F3}, unfollowed {2:F3}); worst elsewhere {3:F3} / {4:F3}" -f $rise.Taa, $rise.Plain, $rise0.Taa, $rise.Interior, $rise0.Interior)

Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
