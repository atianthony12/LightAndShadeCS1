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
Check "the run finished (the synthetic checks after the camera's)" ($got -contains "done") ($got[-1])
Check "the shader: ten passes (the solver, the history's start, the sharpening, the depth un-jittered, into the depth buffer and back, the jittered depth copied for OpenGL, SMAA's edges, weights and blend)" ($got -match "passes=10") (($got | Where-Object { $_ -like "shader *" }) -join "")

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

# ---- 0.1.3 (2026-12-13): every case above drawn again with the solver's Catmull-Rom history ("-filters") and with
# SMAA before it ("-smaa", the default "SMAA + Temporal"); then SMAA alone, non-finite values, white noise, the cost.
function Num([string]$prefix, [int]$at) { return [double]::Parse((($got | Where-Object { $_ -like "$prefix *" }) -split ' ')[$at], $inv) }

# PPv1's path must be what it was before 0.1.3 (its only change: nothing that is not finite kept, the identity
# otherwise). The numbers are Direct3D 11's on this machine, measured 2026-12-13 before any 0.1.3 shader change.
if ($env:REALLIGHT_UNITY_API -ne "GLCore") {
    $base = @{ "still" = 0.09601518; "panning" = 0.178666547; "rising-own" = 0.1787796; "panning-unfollowed" = 0.401502371 }
    $worst = 0.0
    foreach ($k in $base.Keys) { $worst = [math]::Max($worst, [math]::Abs((Line $k).Taa - $base[$k])) }
    Check "PPv1's path (TaaFilters off, Temporal) = before 0.1.3, to 1e-6 (D3D11's numbers)" ($worst -lt 1e-6) ("worst {0:E1}" -f $worst)
}

# Catmull-Rom: the same when still (it reads the texel itself there), sharper in motion, the noise unchanged.
$sf = Line "still-filters"; $pf = Line "panning-filters"; $of = Line "panning-own-filters"; $rf = Line "rising-own-filters"
Check "Catmull-Rom history: the still view as PPv1's" ([math]::Abs($sf.Taa - $still.Taa) -lt 1e-5 -and [math]::Abs($sf.Interior - $still.Interior) -lt 1e-5) ("TAA {0:F5} / {1:F5}" -f $sf.Taa, $still.Taa)
Check "  panning, its own motion, rising: each no worse than PPv1's bilinear history" ($pf.Taa -le $pan.Taa -and $of.Taa -le $own.Taa -and $rf.Taa -le $rise.Taa) (
    "panning {0:F3} / {1:F3}, own {2:F3} / {3:F3}, rising {4:F3} / {5:F3}" -f $pf.Taa, $pan.Taa, $of.Taa, $own.Taa, $rf.Taa, $rise.Taa)
$np = Num "noise ppv1" 3; $nb = Num "noise ppv1" 5; $nfp = Num "noise filters" 3; $nfb = Num "noise filters" 5
Check "  white noise redrawn every frame (the lamp and soft shadows' stipple): averaged as well" ($nfp -le $np * 1.01 -and $nfb -le $nb * 1.01) ("pixel {0:F4} / {1:F4}, 15 px block {2:F4} / {3:F4}" -f $nfp, $np, $nfb, $nb)

# SMAA + Temporal: softer still than Temporal alone (SMAA's smoothing under the jitter's), far better than aliased;
# smoother where the history is thrown away (a car: no motion vectors here) and a calmer stipple.
$ss = Line "still-smaa"; $gs = Line "grey-sharp-smaa"; $ps = Line "panning-smaa"; $pus = Line "panning-unfollowed-smaa"
$os = Line "panning-own-smaa"; $rs = Line "rising-own-smaa"; $ob = Line "object-filters"; $obs = Line "object-smaa"; $fb = Line "object-fast-filters"; $fbs = Line "object-fast-smaa"
Check "SMAA + Temporal, still: the edge's error under 0.6 of the aliased frame's (softer than Temporal's)" ($ss.Taa -lt $ss.Plain * 0.6 -and $ss.Interior -lt 0.25) (
    "aliased {0:F3}, SMAA + Temporal {1:F3} (Temporal {2:F3}); worst elsewhere {3:F3}" -f $ss.Plain, $ss.Taa, $sf.Taa, $ss.Interior)
$sss = Num "still-smaa settled" 2
# (Measured 2026-12-13: 6.2/255, Temporal's 4.1/255: SMAA's picture follows the jittered edge a little.)
Check "  settled: the last 8 frames within 8/255 of each other" ($sss -lt 8 / 255) ("{0:F4} ({1:F1}/255)" -f $sss, ($sss * 255))
Check "  what players see (mid greys, CAS at its default lobe): under 0.6 of the aliased frame's" ($gs.Taa -lt $gs.Plain * 0.6) ("aliased {0:F3}, {1:F3} (Temporal {2:F3})" -f $gs.Plain, $gs.Taa, (Line "grey-sharp-filters").Taa)
Check "  a moving object without motion vectors (cars), slow and fast: better than Temporal alone" ($obs.Taa -lt $ob.Taa -and $fbs.Taa -lt $fb.Taa) (
    "slow {0:F3} / {1:F3}, fast {2:F3} / {3:F3} (aliased {4:F3})" -f $obs.Taa, $ob.Taa, $fbs.Taa, $fb.Taa, $obs.Plain)
Check "  the history left where it was (thrown away): better than Temporal alone" ($pus.Taa -lt (Line "panning-unfollowed-filters").Taa) ("{0:F3} / {1:F3}" -f $pus.Taa, (Line "panning-unfollowed-filters").Taa)
# (Measured 2026-12-13: panning 0.197 against Temporal's 0.171, +15%: the same softness as when still.)
Check "  panning (true vectors, own motion) and rising: under the aliased frame's, within 20% of Temporal's (softer)" (
    $ps.Taa -lt $ps.Plain -and $ps.Taa -le $pf.Taa * 1.2 -and $os.Taa -le $of.Taa * 1.2 -and $rs.Taa -lt $rs.Plain -and $rs.Taa -le $rf.Taa * 1.2) (
    "panning {0:F3} / {1:F3}, own {2:F3} / {3:F3}, rising {4:F3} / {5:F3}" -f $ps.Taa, $pf.Taa, $os.Taa, $of.Taa, $rs.Taa, $rf.Taa)
$nsp = Num "noise smaa" 3; $nsb = Num "noise smaa" 5
Check "  white noise redrawn every frame: no less averaged than Temporal alone" ($nsp -le $np * 1.01 -and $nsb -le $nb * 1.01) ("pixel {0:F4} / {1:F4}, block {2:F4} / {3:F4}" -f $nsp, $np, $nsb, $nb)

# SMAA 1x alone on the aliased frame, at the render's size (Dynamic Resolution / Lumina: 48 and 96 for 64).
foreach ($size in 64, 48, 96) {
    $q = ($got | Where-Object { $_ -like "smaa-size $size *" }) -split ' '
    $plain = [double]::Parse($q[5], $inv); $smaa = [double]::Parse($q[7], $inv); $inner = [double]::Parse($q[9], $inv); $x = [int]$q[11]; $y = [int]$q[12]
    $edge = [double]::Parse($q[14], $inv)
    Check "SMAA alone at $size px: the edge's error under 0.6 of the aliased frame's; off the edge within 0.05 (the outer pixels apart)" (
        $smaa -lt $plain * 0.6 -and $inner -lt 0.05) ("aliased {0:F3}, SMAA {1:F3}; worst elsewhere {2:F3} at {3},{4}; on the picture's outer pixels {5:F3}" -f $plain, $smaa, $inner, $x, $y, $edge)
}
Check "  twice in one frame at two sizes (both mods on): each as alone" ((Num "smaa-twice" 2) -eq 0 -and (Num "smaa-twice" 4) -eq 0) ("diff {0} / {1}" -f (Num "smaa-twice" 2), (Num "smaa-twice" 4))
Check "  a flat 2.5 (HDR, no edge) out as it went in" ((Num "smaa-flat" 2) -lt 1e-6) ("{0:E1}" -f (Num "smaa-flat" 2))
$lo = Num "smaa-hdr" 2; $hi = Num "smaa-hdr" 3; $away = Num "smaa-hdr" 5
Check "  a 3.0 block on 0.2: within 0.2..3.0, untouched away from its edge" ($lo -ge 0.199 -and $hi -le 3.001 -and $away -lt 1e-3) ("{0:F4}..{1:F4}, away {2:E1}" -f $lo, $hi, $away)
Check "  a NaN and an infinity in: nothing not finite out" ((Num "smaa-nonfinite" 2) -eq 0) ("{0}" -f (Num "smaa-nonfinite" 2))
foreach ($c in "ppv1", "filters", "smaa") {
    Check "the solver ($c) fed a NaN and an infinity once: none kept after 100 frames, the picture back to 0.5" ((Num "solver-nonfinite $c" 3) -eq 0 -and (Num "solver-nonfinite $c" 5) -eq 0) (
        "{0} not finite, {1} off" -f (Num "solver-nonfinite $c" 3), (Num "solver-nonfinite $c" 5))
}

# The cost on this machine's GPU (blocks of 8 px in random greys: an edge at every block border, SMAA's worst).
foreach ($l in @($got | Where-Object { $_ -like "cost *" })) {
    $q = $l -split ' '
    Write-Host ("note  cost {0}: solver {1:F3} ms (Catmull-Rom {2:F3}), SMAA's three passes {3:F3} ms" -f $q[1], [double]::Parse($q[3], $inv), [double]::Parse($q[5], $inv), [double]::Parse($q[7], $inv))
}

Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
