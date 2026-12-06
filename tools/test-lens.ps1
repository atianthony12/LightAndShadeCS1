# The camera work (RealLight/Lens: exposure, depth of field, motion blur, glare's stars, lens flare, the lens's
# panini, distortion, aberration, vignette), checked against the formulas (RealLight/Lighting/LensMath.cs, the
# built DLL) and in Unity 5.6 itself (UnityProject\Assets\Editor\LensShaderTest.cs: each pass driven as the mod
# drives it, the readings in lens-test-output.txt). Run after build-bundle.ps1 (it imports the shader) and
# dotnet build:
#
#   dotnet build RealLight/RealLight.csproj -p:Deploy=false
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-lens.ps1
#
# Checked, pure (LensMath): the focal length from the field; the thin lens's circle of confusion (zero at the
# focus, the formula); the panini projection (identity at d 0, forward and inverse agree) and its edge fit;
# Brown-Conrady and the cos^4 vignette at known points; the exposure's target and ease; the motion blur's cap;
# the spectral bands; the dirt pattern's mean (exactly 1, deterministic).
# Checked, in Unity: identity at 0 (every part); EV +1 doubles, -2 quarters; the panini and the distortion
# sample where the formulas say; the vignette values; the star streaks keep the energy and spread; the flare's
# ghost lands at the mirror of the bright spot; the circle of confusion matches the thin lens (sign and size); a
# sharp picture is returned at the focus; an out-of-focus bright spot keeps its brightness and most of its
# energy; still motion is exactly the picture; a moved camera smears its strip where it moved to.
# 
param(
    [string]$Dll = (Join-Path $PSScriptRoot "..\RealLight\bin\Debug\LightAndShade.dll"),
    [string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe"
)
. (Join-Path $PSScriptRoot "unity-api.ps1")

$ErrorActionPreference = "Stop"
$inv = [System.Globalization.CultureInfo]::InvariantCulture
$project = Join-Path $PSScriptRoot "..\UnityProject"
$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}
function D([string]$s) { return [double]::Parse($s, $inv) }

# ---- the formulas (the DLL) ------------------------------------------------------------------------------------
$managed = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
[void][System.Reflection.Assembly]::LoadFrom("$managed\UnityEngine.dll")
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Dll))
$lens = $asm.GetType('RealLight.Lighting.LensMath', $true)
function M([string]$name, [object[]]$values) { return $lens.GetMethod($name).Invoke($null, $values) }

$f = M 'FocalLength' @([double]0.024, [double]40.0)
Check "focal length from the field (24 mm sensor, 40 degrees)" ([Math]::Abs($f - 0.012 / [Math]::Tan(20 * [Math]::PI / 180)) -lt 1e-12) ("{0:F5} m" -f $f)
$c0 = M 'CircleOfConfusion' @([double]$f, [double]2.8, [double]4.0, [double]4.0)
Check "thin lens: a point at the focus has no circle" ($c0 -eq 0.0) ("{0:E2}" -f $c0)
$cn = M 'CircleOfConfusion' @([double]$f, [double]2.8, [double]4.0, [double]2.0)
$cf = M 'CircleOfConfusion' @([double]$f, [double]2.8, [double]4.0, [double]8.0)
Check "thin lens: nearer and farther than the focus, both blur" ($cn -gt 0 -and $cf -gt 0) ("2 m {0:E2}, 8 m {1:E2}" -f $cn, $cf)

$tanH = 0.75; $tanV = 0.5; $d = 0.6
$fit = M 'PaniniFit' @([double]$tanH, [double]$d)
$worstRound = 0.0
foreach ($xy in @(@(0.1, 0.05), @(0.4, -0.2), @(0.7, 0.3), @(-0.6, 0.15))) {
    $fwd = M 'PaniniForward' @([double]$xy[0], [double]$xy[1], [double]$d)
    $inv2 = M 'PaniniInverse' @([double]$fwd[0], [double]$fwd[1], [double]$d)
    $worstRound = [Math]::Max($worstRound, [Math]::Max([Math]::Abs($inv2[0] - $xy[0]), [Math]::Abs($inv2[1] - $xy[1])))
}
Check "panini: forward then inverse gives the point back" ($worstRound -lt 1e-9) ("worst {0:E1}" -f $worstRound)
$z = M 'PaniniInverse' @([double]0.3, [double]-0.2, [double]0.0)
Check "panini at d 0 is the rectilinear picture (identity)" ([Math]::Abs($z[0] - 0.3) -lt 1e-12 -and [Math]::Abs($z[1] + 0.2) -lt 1e-12) ("{0:F6} {1:F6}" -f $z[0], $z[1])
Check "panini fit: the picture's edge is the output's edge" ([Math]::Abs((M 'PaniniFit' @([double]$tanH, [double]0.0)) - 1.0) -lt 1e-12) ("fit at d 0 {0:F6}" -f $fit)
Check "distortion: identity at 0" ((M 'Distort' @([double]0.7, [double]0.0, [double]0.0)) -eq 1.0) "1"
Check "vignette: cos^4 at 45 degrees is a quarter" ([Math]::Abs((M 'Vignette' @([double]1.0, [double]0.0)) - 0.25) -lt 1e-12) ("{0:F6}" -f (M 'Vignette' @([double]1.0, [double]0.0)))
$tgt = M 'ExposureTarget' @([double]0.0, [double]-3.0, [double]2.0)
Check "exposure: the target limited to the stops" ($tgt -eq 2.0) ("{0:F2} stops (limit 2)" -f $tgt)
$e = [double]0.0
for ($i = 0; $i -lt 200; $i++) { $e = M 'Ease' @([double]$e, [double]1.0, [double]3.0, [double]1.0, [double]0.05) }
Check "exposure: eases to the target" ([Math]::Abs($e - 1.0) -lt 1e-3) ("{0:F4}" -f $e)
$up = M 'Ease' @([double]0.0, [double]1.0, [double]3.0, [double]1.0, [double]0.1)
$down = M 'Ease' @([double]0.0, [double]-1.0, [double]3.0, [double]1.0, [double]0.1)
Check "exposure: the speed for a brighter picture is the faster" ([Math]::Abs($down) -gt [Math]::Abs($up)) ("darker {0:F3} vs brighter {1:F3} after 0.1 s" -f $down, $up)
Check "motion: the smear capped" ((M 'MotionPixels' @([double]100.0, [double]0.5, [double]12.0)) -eq 12.0) "100 px at 0.5 capped to 12"
$sw = M 'SpectralWeights' @([double]0.5)
Check "chromatic: the green band at its middle" ($sw[1] -eq 1.0 -and $sw[0] -eq 0.0 -and $sw[2] -eq 0.0) ("r {0} g {1} b {2}" -f $sw[0], $sw[1], $sw[2])
$dirt = [float[]]$lens.GetMethod('Dirt').Invoke($null, [object[]]@([int]64, [int]7))
$dm = M 'Mean' @(,$dirt)
Check "dirt: mean exactly 1 over the texture" ([Math]::Abs($dm - 1.0) -lt 1e-5) ("mean {0:F7}, min {1:F3}, max {2:F2}" -f $dm, ($dirt | Measure-Object -Minimum).Minimum, ($dirt | Measure-Object -Maximum).Maximum)
$dirt2 = [float[]]$lens.GetMethod('Dirt').Invoke($null, [object[]]@([int]64, [int]7))
Check "dirt: the same pattern for the same seed" ($dirt[100] -eq $dirt2[100] -and $dirt[2000] -eq $dirt2[2000]) "deterministic"

# ---- Unity ----------------------------------------------------------------------------------------------------
$out = Join-Path $project "lens-test-output.txt"
if (Test-Path $out) { Remove-Item $out -Force }
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "LensShaderTest.Run",
    "-logFile", "`"$(Join-Path $project 'lens-test.log')`"")
Test-UnityApi (Join-Path $project 'lens-test.log')
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\lens-test.log"; exit 1 }
$got = Get-Content $out
if ($got | Where-Object { $_ -like "EXCEPTION*" -or $_ -like "*MISSING*" -or $_ -like "*supported=False*" }) {
    $got | ForEach-Object { Write-Host "      $_" }
    Write-Host "FAIL  the editor run"; exit 1
}

function Line([string]$prefix) { return ($got | Where-Object { $_ -like "$prefix*" } | Select-Object -First 1) }

$id = (Line 'identity worst').Split(' ')[2]
Check "identity: every part at 0 gives the picture back" ((D $id) -lt 1e-6) "worst $id"
$ev1 = D ((Line 'ev +1 ratio').Split(' ')[3]); $ev2 = D ((Line 'ev -2 ratio').Split(' ')[3])
Check "exposure: EV +1 doubles the linear input, -2 quarters it" ([Math]::Abs($ev1 - 2.0) -lt 1e-5 -and [Math]::Abs($ev2 - 0.25) -lt 1e-5) ("+1: x{0:F6}, -2: x{1:F6}" -f $ev1, $ev2)

# panini and distortion: the sample positions against the formulas.
function SamplesOk([string]$tag, [scriptblock]$expect) {
    $worst = 0.0; $n = 0
    foreach ($line in ($got | Where-Object { $_ -like "$tag *" })) {
        $p = $line.Split(' ')
        $x = [int]$p[1]; $y = [int]$p[2]
        $qx = (($x + 0.5) / 64.0 * 2.0 - 1.0) * $tanH; $qy = (($y + 0.5) / 64.0 * 2.0 - 1.0) * $tanV
        $ex = 0.0; $ey = 0.0
        & $expect $qx $qy ([ref]$ex) ([ref]$ey)
        if ($ex -gt 0.02 -and $ex -lt 0.98 -and $ey -gt 0.02 -and $ey -lt 0.98) {
            $worst = [Math]::Max($worst, [Math]::Max([Math]::Abs((D $p[3]) - $ex), [Math]::Abs((D $p[4]) - $ey)))
            $n++
        }
    }
    return @{ Worst = $worst; Count = $n }
}
$pan = SamplesOk 'pan' {
    param($qx, $qy, $ex, $ey)
    $fx = $qx / $fit; $fy = $qy / $fit
    $o = M 'PaniniInverse' @([double]$fx, [double]$fy, [double]$d)
    $ex.Value = $o[0] / $tanH * 0.5 + 0.5; $ey.Value = $o[1] / $tanV * 0.5 + 0.5
}
Check "panini: the sample positions of the formula" ($pan.Count -gt 20 -and $pan.Worst -lt 2e-3) ("{0} points, worst {1:E2}" -f $pan.Count, $pan.Worst)
$dis = SamplesOk 'dis' {
    param($qx, $qy, $ex, $ey)
    $n = [Math]::Sqrt(($qx / $tanV) * ($qx / $tanV) + ($qy / $tanV) * ($qy / $tanV))
    $k = M 'Distort' @([double]$n, [double]0.2, [double]-0.05)
    $ex.Value = $qx * $k / $tanH * 0.5 + 0.5; $ey.Value = $qy * $k / $tanV * 0.5 + 0.5
}
Check "distortion: the sample positions of the formula (k1 0.2, k2 -0.05)" ($dis.Count -gt 20 -and $dis.Worst -lt 2e-3) ("{0} points, worst {1:E2}" -f $dis.Count, $dis.Worst)

$worstV = 0.0; $nv = 0
foreach ($line in ($got | Where-Object { $_ -like 'vig *' })) {
    $p = $line.Split(' ')
    $qx = (([int]$p[1] + 0.5) / 64.0 * 2.0 - 1.0) * $tanH; $qy = (([int]$p[2] + 0.5) / 64.0 * 2.0 - 1.0) * $tanV
    $worstV = [Math]::Max($worstV, [Math]::Abs((D $p[3]) - (M 'Vignette' @([double]$qx, [double]$qy))))
    $nv++
}
Check "vignette: the cos^4 falloff at the sampled points" ($nv -gt 20 -and $worstV -lt 2e-3) ("{0} points, worst {1:E2}" -f $nv, $worstV)

$sq = (Line 'stars sum').Split(' ')
$starsKept = (D $sq[2]) / (D $sq[4])
Check "stars: the glare's light kept (streaks normalised)" ([Math]::Abs($starsKept - 1.0) -lt 0.002) ("sum {0:F2} of {1:F2} ({2:P3})" -f (D $sq[2]), (D $sq[4]), $starsKept)
Check "stars: the spot spread (its peak down)" ((D $sq[6]) -lt 0.5 * (D $sq[8])) ("peak {0:F1} of {1:F0}" -f (D $sq[6]), (D $sq[8]))

$gh = (Line 'ghost row').Split(' ') | Select-Object -Skip 2
$peak = 0; $best = -1.0
for ($i = 0; $i -lt $gh.Count; $i++) { if ((D $gh[$i]) -gt $best) { $best = D $gh[$i]; $peak = $i } }
$mirrorUv = 0.5 + (0.75 - 0.5) * (-0.45)     # the spot's mirror image at scale -0.45, in uv
$expectIndex = [Math]::Floor($mirrorUv * 32.0)
Check "flare: the ghost lands at the spot's mirror (scale -0.45)" ([Math]::Abs($peak - $expectIndex) -le 1) ("peak at texel {0}, mirror at {1:F1}" -f $peak, ($mirrorUv * 32.0))

# depth: the circle of confusion against the thin lens (the sign, the size).
$cocNear = (Line 'coc centre').Split(' ')
$expCoc = M 'RadiusPixels' @([double]$f, [double]2.8, [double]4.0, [double]8.0, [double]0.024, [double]96.0, [double]1.0)
$gotCoc = D $cocNear[2]
Check "circle of confusion: the thin lens at 8 m with focus 4 m" ([Math]::Abs($gotCoc / $expCoc - 1.0) -lt 0.03) ("picture {0:F4} px, formula {1:F4} px" -f $gotCoc, $expCoc)
$dofSharp = (Line 'dof sharp worst').Split(' ')[3]
Check "depth of field: at the focus the picture comes back" ((D $dofSharp) -lt 1e-5) "worst $dofSharp"

$spot = (Line 'spot in').Split(' ')
# spot in <sum> out <sum> peak in <peak> out <peak>
$energy = (D $spot[4]) / (D $spot[2])
Check "depth of field: a bright spot out of focus keeps most of its energy" ($energy -gt 0.85 -and $energy -lt 1.1) ("out/in {0:P1}" -f $energy)
$peakIn = D $spot[7]; $peakOut = D $spot[9]
Check "depth of field: and its brightness (the bright spots keep their peak)" ([Math]::Abs($peakOut / $peakIn - 1.0) -lt 0.02) ("peak {0:F0} -> {1:F0}" -f $peakIn, $peakOut)
$sc = (Line 'spot coc').Split(' ')
$expSpot = M 'RadiusPixels' @([double]$f, [double]1.4, [double]12.0, [double]6.0, [double]0.024, [double]96.0, [double]20.0)
$gotSpot = D $sc[2]
Check "circle of confusion: the spot at 6 m, focus 12 m (sign and size)" ($gotSpot -lt 0 -and [Math]::Abs($gotSpot / (-$expSpot) - 1.0) -lt 0.05) ("picture {0:F3} px, formula {1:F3} px" -f $gotSpot, (-$expSpot))

$still = (Line 'motion still worst').Split(' ')[3]
Check "motion blur: a still camera leaves the picture as it was" ((D $still) -lt 1e-6) "worst $still"
$moved = (Line 'motion moved pixels').Split(' ')
$count = [int]$moved[3]
$row = (Line 'motion row').Split(' ') | Select-Object -Skip 2
$pk = 0; $pb = -1.0
for ($i = 0; $i -lt $row.Count; $i++) { if ((D $row[$i]) -gt $pb) { $pb = D $row[$i]; $pk = $i } }
$stripAt = 64.0 - 131.9 * 1.0 / 10.0
Check "motion blur: a moved camera smears its strip where it moved to" ($count -ge 2 -and [Math]::Abs($pk - $stripAt) -le 3) ("{0} pixels smeared, the strip's peak at x {1}, expected near {2:F1}" -f $count, $pk, $stripAt)
$want = 131.9 * 1.0 / 10.0 * 0.5 + 1.6
Check "motion blur: the smear as long as the shutter says" ([Math]::Abs($count - $want) -le 3) ("{0} px, the shutter's {1:F1} px and the strip's width" -f $count, $want)

Remove-Item $out -ErrorAction SilentlyContinue
Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
