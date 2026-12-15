# The sun's own glare (2026-11-14: UnityProject\Assets\RealLight\SunGlare.shader, RealLight\Lighting\SunGlare.cs and
# SunGlarePass.cs) in Unity 5.6 (UnityProject\Assets\Editor\SunGlareShaderTest.cs): a perspective HDR camera (30
# degrees high, 600 x 400, legacy deferred, an image effect in its chain), a grey clear, the glare's command buffer
# at AfterImageEffects as SunGlarePass builds it, black boxes in front of the sun where a case wants them; against
# the mod's CPU maths (SunGlare.Added). Run after build-bundle.ps1 (it imports the shader) and a DLL build:
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-sun-glare.ps1
#
# Checked: the GPU's glare = the CPU's (every row on, a grid of pixels); the sun hidden: nothing added (bit for
# bit); half of its disc hidden, below or above its centre (the sun high on the screen: a depth read upside down
# finds open sky): half; the ghosts where the maths puts them (the ghost map = the CPU's; the pentagon's middle
# within 1.5 px of k x the sun's place); the rays: 12 peaks 30 degrees apart, every third strong (the ring the same turned 90
# degrees, not 30); every pixel a number with the sun at the frame's centre (the ghosts' axis of no
# length), on its edge and behind the camera (nothing then); off: the picture bit for bit.
# The sun shafts (passes 3-8, the Sky tab's row since 2026-12-10): open sky = the CPU's law; hidden whole: nothing; through a
# tree = picture 4's row; the disc hidden, the gaps open: still there; the mod's TAA jitter over 40 renders: consecutive
# renders within 2% with the kept mask (11% each render alone); a pan, the tree uncovered, a restart; the sun leaving the
# frame; Dynamic Resolution the mods' way (the target set before the render). Run with $env:REALLIGHT_UNITY_API="GLCore" too.

param(
    [string]$Dll = (Join-Path $PSScriptRoot "..\RealLight\bin\Debug\LightAndShade.dll"),
    [string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe"
)
. (Join-Path $PSScriptRoot "unity-api.ps1")

$managed = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
$project = Join-Path $PSScriptRoot "..\UnityProject"
[void][System.Reflection.Assembly]::LoadFrom("$managed\UnityEngine.dll")
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes((Resolve-Path $Dll)))
$glareT = $asm.GetType('RealLight.Lighting.SunGlare', $true)
$rgbT = $asm.GetType('RealLight.Lighting.Rgb', $true)
$inv = [System.Globalization.CultureInfo]::InvariantCulture
function N([double]$v) { return $v.ToString("R", $inv) }
function D([string]$s) { return [double]::Parse($s, $inv) }
$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}

# A 30-degree sun's colour (about the model's), the glare's from it; strength 1 (the fit's).
$colour = $glareT::GlareColour([Activator]::CreateInstance($rgbT, [object[]]@([double]1.2, [double]1.0, [double]0.7)))
# The Cinematic look's (2026-11-20): the wide skirt at a height the test can see (0.5; the look's is SunGlare.WideAt0), the
# shafts at SunShafts 1 (SunGlarePass.SetStyle's values), a tree's lattice: squares 0.02 of the frame's width apart, holes 0.008.
$wideIn = @(0.5, $glareT::WideScale)
$shaftsIn = @($glareT::ShaftGain, $glareT::ShaftMaskRadius, $glareT::ShaftDecay, $glareT::ShaftReach)
$latticeIn = @(0.02, 0.008)
[System.IO.File]::WriteAllLines((Join-Path $project "sunglare-test-input.txt"), @(("colour " + (N $colour.R) + " " + (N $colour.G) + " " + (N $colour.B)), ("ease " + (N $glareT::EaseWeight(0.1, $false)) + " " + (N $glareT::EaseWeight(1.0 / 60.0, $false))),
    ("wide " + (N $wideIn[0]) + " " + (N $wideIn[1])), ("shafts " + (N $shaftsIn[0]) + " " + (N $shaftsIn[1]) + " " + (N $shaftsIn[2]) + " " + (N $shaftsIn[3])), ("lattice " + (N $latticeIn[0]) + " " + (N $latticeIn[1])), ("keep " + (N $glareT::ShaftKeepStill))))
$out = Join-Path $project "sunglare-test-output.txt"
if (Test-Path $out) { Remove-Item $out -Force }
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "SunGlareShaderTest.Run",
    "-logFile", "`"$(Join-Path $project 'sunglare-test.log')`"")
Test-UnityApi (Join-Path $project 'sunglare-test.log')
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\sunglare-test.log"; exit 1 }
$got = Get-Content $out
$got | Where-Object { $_ -notlike 'px *' -and $_ -notlike 'ghostmap*' -and $_ -notlike 'rays ring*' -and $_ -notlike 'wide *' -and $_ -notlike 'openpx *' -and $_ -notlike 'spx *' } | ForEach-Object { Write-Host "      $_" }
if ($got | Where-Object { $_ -like "EXCEPTION*" -or $_ -like "*MISSING*" -or $_ -like "*supported=False*" }) { Write-Host "FAIL  the editor run"; exit 1 }
Check "the shader: nine passes (the sun shafts 3-8)" (($got | Where-Object { $_ -like 'shader *' }) -like '*passes=9*') (($got | Where-Object { $_ -like 'shader *' }))

function Line([string]$prefix) { return (($got | Where-Object { $_ -like "$prefix*" }) | Select-Object -First 1).Split(' ') }
$aq = Line 'aspect '; $aspect = D $aq[1]; $W = [int]$aq[3]; $H = [int]$aq[4]
$sq = Line 'free sun '; $sxV = D $sq[2]; $syV = D $sq[3]
$sx = ($sxV - 0.5) * $aspect; $sy = $syV - 0.5
function P([double]$x, [double]$y) { return @(((($x + 0.5) / $W - 0.5) * $aspect), (($y + 0.5) / $H - 0.5)) }

# A: CPU = GPU.
$worst = 0.0; $n = 0; $peak = 0.0
foreach ($l in ($got | Where-Object { $_ -like 'px *' })) {
    $q = $l.Split(' '); $p = P (D $q[1]) (D $q[2])
    $cpu = $glareT::Added($p[0], $p[1], $sx, $sy, $colour, 1.0, 1.0, 1.0)
    foreach ($pair in @(@($cpu.R, (D $q[3])), @($cpu.G, (D $q[4])), @($cpu.B, (D $q[5])))) {
        $worst = [Math]::Max($worst, [Math]::Abs($pair[0] - $pair[1])); $peak = [Math]::Max($peak, $pair[0])
    }
    $n++
}
Check "the GPU's glare = the CPU's (SunGlare.Added), every row on" ($n -gt 100 -and $worst -lt 0.002) ("{0} pixels, worst {1:E2} (the largest share {2:F3})" -f $n, $worst, $peak)

# B: hidden.
$hq = Line 'hidden changed '
Check "the sun hidden behind a box: nothing added" ([int]$hq[2] -eq 0) ("pixels changed {0} (max {1})" -f $hq[2], $hq[4])

# C: half hidden.
$cq = Line 'half low '
$lowShare = D $cq[2]; $highShare = D $cq[4]
Check "the disc's lower half hidden: half the glare (a depth read upside down would give all of it)" ([Math]::Abs($lowShare - 0.5) -lt 0.1) ("{0:F3}" -f $lowShare)
Check "  its upper half hidden: half" ([Math]::Abs($highShare - 0.5) -lt 0.1) ("{0:F3}" -f $highShare)

# D: the ghosts (flare 1 minus flare 0), on a 5-px grid from (2, 2).
$gmap = (Line 'ghostmap'); $vals = @(); for ($i = 1; $i -lt $gmap.Count; $i++) { $vals += D $gmap[$i] }
$cols = [int][Math]::Ceiling(($W - 2) / 5.0)
$gWorst = 0.0; $gN = 0
$k1 = $glareT::PentagonAt; $c1x = $k1 * $sx; $c1y = $k1 * $sy; $r1 = $glareT::PentagonSize
$wx = 0.0; $wy = 0.0; $ws = 0.0
for ($i = 0; $i -lt $vals.Count; $i++) {
    $x = 2 + 5 * ($i % $cols); $y = 2 + 5 * [Math]::Floor($i / $cols); $p = P $x $y
    $all = $glareT::Added($p[0], $p[1], $sx, $sy, $colour, 1.0, 1.0, 1.0)
    if ($all.G -lt 0.999) {
        $cpu = $all.G - $glareT::Added($p[0], $p[1], $sx, $sy, $colour, 1.0, 1.0, 0.0).G
        $gWorst = [Math]::Max($gWorst, [Math]::Abs($cpu - $vals[$i] / (1 - 0.2))); $gN++
    }
    $dx = $p[0] - $c1x; $dy = $p[1] - $c1y
    if ([Math]::Sqrt($dx * $dx + $dy * $dy) -lt 0.6 * $r1 -and $vals[$i] -gt 0) { $wx += $p[0] * $vals[$i]; $wy += $p[1] * $vals[$i]; $ws += $vals[$i] }
}
Check "the ghosts: the GPU's map = the CPU's" ($gN -gt 1000 -and $gWorst -lt 0.002) ("{0} points, worst {1:E2}" -f $gN, $gWorst)
$offPx = if ($ws -gt 0) { [Math]::Sqrt([Math]::Pow(($wx / $ws - $c1x) * $H, 2) + [Math]::Pow(($wy / $ws - $c1y) * $H, 2)) } else { 999 }
Check "  the pentagon's middle at k x the sun's place (k $k1)" ($offPx -lt 1.5) ("{0:F2} px off (want ({1:F4}, {2:F4}) H from the centre)" -f $offPx, $c1x, $c1y)

# E: the rays, the sun at the frame's centre.
$eq = Line 'centre sun '
Check "the sun at the frame's centre (the ghosts' axis of no length): every pixel a number" ($eq[5] -eq 'True' -and $eq[6] -eq 'True') ("at {0}, {1}" -f $eq[2], $eq[3])
$rq = Line 'rays ring'; $ring = @(); for ($i = 2; $i -lt $rq.Count; $i++) { $ring += D $rq[$i] }
$mx = ($ring | Measure-Object -Maximum).Maximum
$peaks = @(); for ($a = 0; $a -lt 360; $a++) { $v = $ring[$a]; if ($v -gt 0.15 * $mx -and $v -ge $ring[($a + 1) % 360] -and $v -gt $ring[($a + 359) % 360]) { $peaks += $a } }
$main = @($peaks | Where-Object { $ring[$_] -gt 0.6 * $mx })
function Turned([int]$by) {
    $mean = ($ring | Measure-Object -Average).Average; $num = 0.0; $d1 = 0.0; $d2 = 0.0
    for ($a = 0; $a -lt 360; $a++) { $u = $ring[$a] - $mean; $w = $ring[($a + $by) % 360] - $mean; $num += $u * $w; $d1 += $u * $u; $d2 += $w * $w }
    return $num / [Math]::Sqrt($d1 * $d2)
}
$corr90 = Turned 90; $corr30 = Turned 30
$angleOff = ($peaks | ForEach-Object { $m = (($_ - $glareT::RayAngle) % 30 + 30) % 30; [Math]::Min($m, 30 - $m) } | Measure-Object -Maximum).Maximum
$mainOff = ($main | ForEach-Object { $m = (($_ - $glareT::RayAngle - 60) % 90 + 90) % 90; [Math]::Min($m, 90 - $m) } | Measure-Object -Maximum).Maximum
Check "the rays: $($glareT::RayCount), every 30 deg from $($glareT::RayAngle), every third strong (4-fold)" `
    ($peaks.Count -eq 12 -and $angleOff -le 1.5 -and $main.Count -eq 4 -and $mainOff -le 1.5 -and $corr90 -gt 0.98 -and $corr30 -lt 0.9) `
    ("{0} peaks at {1} (off by {2} deg at most); the strong {3} at {4}; the ring against itself turned 90 deg {5:F4}, 30 deg {6:F4}" -f `
        $peaks.Count, ($peaks -join ' '), $angleOff, $main.Count, ($main -join ' '), $corr90, $corr30)

# F, G, H.
$fq = Line 'edge sun '
Check "the sun on the frame's edge: every pixel a number, some glare" ($fq[5] -eq 'True' -and (D $fq[7]) -gt 0.0 -and [int]$fq[9] -gt 0) ("at {0}, {1}; a share {2} 40 px in; {3} pixels changed" -f $fq[2], $fq[3], $fq[7], $fq[9])
$bq = Line 'behind changed '
Check "the sun behind the camera: nothing, every pixel a number" ([int]$bq[2] -eq 0 -and $bq[4] -eq 'True') ("pixels changed {0}" -f $bq[2])
$oq = Line 'off changed '
Check "off: the picture bit for bit" ([int]$oq[2] -eq 0) ("pixels changed {0}" -f $oq[2])

# I, J, K: the share seen eased over time (SunGlare.EaseWeight), started whole, a kept value that is no number dropped.
$iq = Line 'ease hidden '
$s0 = D $iq[2]; $s1 = D $iq[4]; $most = D $iq[6]; $rising = $iq[8] -eq 'True'; $last = D $iq[10]
$want = 1.0 - [Math]::Exp(-1.0)
Check "the share seen eased: hidden to seen reaches 63% after 0.1 s" ($s0 -lt 1e-3 -and [Math]::Abs($s1 - $want) -lt 0.01) ("hidden {0:F4}; one 0.1-s frame later {1:F4} (want {2:F4})" -f $s0, $s1, $want)
Check "  then rises without overshoot to all of it" ($rising -and $most -le 1.001 -and $last -gt 0.99) ("rising {0}, the most {1:F4}, after 30 frames of 1/60 s {2:F4}" -f $rising, $most, $last)
$jq = Line 'restart '
Check "  off then on: no stale value (the share whole at once)" ((D $jq[1]) -lt 1e-3) ("seen 1, then hidden and restarted: {0}" -f $jq[1])
$kq = Line 'nan kept '
Check "  a kept share that is no number does not survive" ($kq[2] -eq 'True' -and [Math]::Abs((D $kq[4]) - 1.0) -lt 1e-3 -and $kq[7] -eq 'True') ("kept NaN {0}; the next frame's share {1}; every pixel a number {2}" -f $kq[2], $kq[4], $kq[7])

# L: the camera drawing to the screen (no target texture).
$lq = Line 'screen size '
if ([int]$lq[2] -gt 16 -and [int]$lq[3] -gt 16) {
    $bw = [int]$lq[2]; $bh = [int]$lq[3]; $ba = D $lq[5]
    $hq2 = Line 'screen half '
    $sbx = ((D $hq2[4]) - 0.5) * $ba; $sby = (D $hq2[5]) - 0.5
    $worst2 = 0.0; $n2 = 0
    foreach ($l in ($got | Where-Object { $_ -like 'spx *' })) {
        $q = $l.Split(' '); $x = D $q[1]; $y = D $q[2]
        $p = @(((($x + 0.5) / $bw - 0.5) * $ba), (($y + 0.5) / $bh - 0.5))
        $e = $glareT::Added($p[0], $p[1], $sbx, $sby, $colour, 1.0, 1.0, 1.0)
        $gpu = @((D $q[3]), (D $q[4]), (D $q[5])); $bg = @((D $q[6]), (D $q[7]), (D $q[8])); $cpu = @($e.R, $e.G, $e.B)
        for ($c = 0; $c -lt 3; $c++) { $model = $bg[$c] + $cpu[$c] * (1 - $bg[$c]); if ($bg[$c] -lt 0.999) { $worst2 = [Math]::Max($worst2, [Math]::Abs([Math]::Min(1.0, $model) - [Math]::Min(1.0, $gpu[$c]))) } }
        $n2++
    }
    Check "drawn to the screen (no target texture): the disc's lower half hidden, half" ([Math]::Abs((D $hq2[2]) - 0.5) -lt 0.1) ("{0} ({1} x {2})" -f $hq2[2], $bw, $bh)
    $screenGrey = D $hq2[7]
    if ($screenGrey -ge 0.0 -and $screenGrey -le 1.0) { Check "  the glare where the CPU puts it (an 8-bit screen: within 0.01)" ($n2 -gt 50 -and $worst2 -lt 0.01) ("{0} pixels, worst {1:E2}; {2} pixels changed" -f $n2, $worst2, $hq2[9]) }
    else { Write-Host ("NOTE  the screen could not be read back in the editor (its grey read {0}): the glare drawn to the screen is not checked, only the share seen" -f $screenGrey) }
}
else { Write-Host "NOTE  the editor gave the camera no screen to draw to (size $($lq[2]) x $($lq[3])): the screen case did not run" }

# ---- The Cinematic look (2026-11-20): the wide skirt in pass 1, the light shafts (passes 3-6) ------------------------------
$sgSrc = Get-Content (Join-Path $PSScriptRoot '..\UnityProject\Assets\RealLight\SunGlare.shader') -Raw
Check "the sun shafts' constants are SunGlare's (taps, mask taps, edge, the two cuts)" `
    ($sgSrc.Contains("#define SHAFT_TAPS $($glareT::ShaftTaps)") -and $sgSrc.Contains("#define SHAFT_MASK_TAPS $($glareT::ShaftMaskTaps)") -and $sgSrc.Contains("#define SHAFT_EDGE " + $glareT::ShaftEdge.ToString($inv)) -and
     $sgSrc.Contains("#define SHAFT_MASK_CUT " + $glareT::ShaftMaskCut.ToString($inv)) -and $sgSrc.Contains("#define SHAFT_CUT " + $glareT::ShaftCut.ToString($inv))) ""
$cutAt = [Math]::Min(1.0, $glareT::ShaftsMost * $glareT::ShaftGain * $glareT::ShaftOpen($glareT::ShaftCut))
Check "past the shafts' cut ($($glareT::ShaftCut) H) the open-sky shafts at the row's most are under half a code" ($cutAt -lt 0.5 / 255) ("{0:E2}" -f $cutAt)
Check "the kept mask's weight: none after a restart or a move that is no number, the still weight still, the moving one from $($glareT::ShaftKeepMoveMetres) m" `
    ((@($glareT::ShaftKeepWeight($true, 0.0), $glareT::ShaftKeepWeight($false, [double]::NaN), $glareT::ShaftKeepWeight($false, 0.0), $glareT::ShaftKeepWeight($false, 99.0)) | ForEach-Object { $_.ToString('0.###', $inv) }) -join ' ') `
    ("0 0 " + $glareT::ShaftKeepStill.ToString('0.###', $inv) + " " + $glareT::ShaftKeepMoving.ToString('0.###', $inv))
# M: the wide skirt against SunGlare.Added with the wide term.
$wq = Line 'wide sun '; $wsx = ((D $wq[2]) - 0.5) * $aspect; $wsy = (D $wq[3]) - 0.5
$wWorst = 0.0; $wN = 0; $wMoved = 0.0
foreach ($l in ($got | Where-Object { $_ -like 'wide *' -and $_ -notlike 'wide sun*' })) {
    $q = $l.Split(' '); $p = P (D $q[1]) (D $q[2])
    $cpu = $glareT::Added($p[0], $p[1], $wsx, $wsy, $colour, 1.0, 1.0, 1.0, $wideIn[0])
    $old = $glareT::Added($p[0], $p[1], $wsx, $wsy, $colour, 1.0, 1.0, 1.0)
    $wWorst = [Math]::Max($wWorst, [Math]::Abs((D $q[4]) - $cpu.G)); $wMoved = [Math]::Max($wMoved, $cpu.G - $old.G); $wN++
}
Check "the wide skirt (its height $($wideIn[0]), e-fold $($glareT::WideScale) H) on the GPU = SunGlare.Added with it, above the sun (within 0.004 of the headroom)" ($wN -gt 10 -and $wWorst -lt 0.004 -and $wMoved -gt 0.05) ("{0} pixels, worst {1:E2}, the term adds up to {2:F3}" -f $wN, $wWorst, $wMoved)
$cOld = $glareT::Added(0.0, 0.05, 0.0, 0.0, $colour, 1.0, 1.0, 1.0); $cNew = $glareT::Added(0.0, 0.05, 0.0, 0.0, $colour, 1.0, 1.0, 1.0, 0.0)
Check "the wide term at 0 is the glare to the bit (CPU)" ($cOld.R -eq $cNew.R -and $cOld.G -eq $cNew.G -and $cOld.B -eq $cNew.B) ""
# N1: open sky against the law (the gain x the two passes' sum of the exponentials).
$oq = Line 'open sun '; $W2 = $W; $openWorst = 0.0; $openN = 0; $openTop = 0.0; $openLine = @()
foreach ($l in ($got | Where-Object { $_ -like 'openpx *' })) { $q = $l.Split(' '); $openTop = [Math]::Max($openTop, (D $q[2])) }
foreach ($l in ($got | Where-Object { $_ -like 'openpx *' })) {
    $q = $l.Split(' '); $d = (D $q[1]) / $H; $gpu = D $q[2]
    $cpu = [Math]::Min(1.0, $shaftsIn[0] * $glareT::ShaftOpen($d))
    if ($d -ge 0.04 -and $d -le 0.3 -and $cpu -gt 0.01 * $openTop) { $openWorst = [Math]::Max($openWorst, [Math]::Abs($gpu - $cpu) / $cpu); $openN++ }
    if ([int]$q[1] % 20 -eq 2) { $openLine += ("{0:F3} H {1:F3}/{2:F3}" -f $d, $gpu, $cpu) }
}
Check "the shafts in open sky (the sun at (0.6, 0.55)) along the line to its left = the gain x SunGlare.ShaftOpen (the quarter-size mask and the two blur passes), within 12%" ($openN -gt 10 -and $openWorst -lt 0.12) ("{0} points, worst {1:P1}; {2}" -f $openN, $openWorst, ($openLine -join ', '))
$hq = Line 'shafts hidden changed '
Check "the shafts with the sun hidden whole (a box over it and round it): nothing, bit for bit" ([int]$hq[3] -eq 0) ($hq[3] + " pixels changed")
# N3: the holes against picture 4's row through the trees.
$rowTarget = @{ '70' = 0.92; '110' = 0.73; '150' = 0.54; '190' = 0.40; '230' = 0.25; '270' = 0.13 }
$rowOff = @(); $rowLine = @()
foreach ($l in ($got | Where-Object { $_ -like 'holesrow *' })) { $q = $l.Split(' '); $t = $rowTarget[$q[1]]; $v = D $q[2]; $rowOff += [Math]::Log([Math]::Max($v, 1e-6) / $t, 2); $rowLine += ("{0} px {1:F3}/{2:F2}" -f $q[1], $v, $t) }
$rowMean = ($rowOff | Measure-Object -Average).Average; $rowMax = ($rowOff | ForEach-Object { [Math]::Abs($_) } | Measure-Object -Maximum).Maximum
$hsq = Line 'holes seen '
Check "the shafts through a tree (a lattice of black squares, holes $($latticeIn[1]) of every $($latticeIn[0]) of the frame, the disc $($hsq[2]) seen): along the sun's row to its left within 0.5 stop of picture 4's at every distance (ours/picture's)" `
    ($rowOff.Count -eq 6 -and $rowMax -le 0.5) ("worst {0:F2} stop, mean {1:+0.00;-0.00} (the gain that would centre it: x{2:F2}); {3}" -f $rowMax, $rowMean, [Math]::Pow(2, -$rowMean), ($rowLine -join ', '))
# N9: the disc hidden behind a leaf, the gaps round it open.
$dq = Line 'discbox seen '
Check "the sun's disc hidden (a box over it alone) in the tree: the glare's share 0, the shafts still through the gaps (the row at 150 px over 30% of the tree's alone; the box takes the falloff's core, 0.03 H round the sun; before 2026-12-10: none)" `
    ((D $dq[2]) -lt 0.01 -and (D $dq[4]) -gt 0.3 * (D $dq[6])) ("disc seen {0}, row {1:F1} of {2:F1}" -f $dq[2], (D $dq[4]), (D $dq[6]))
# N5: the mod's TAA jitter, 40 renders: each render alone (what was held, 2026-11-20: 11%) and with the kept mask.
$ja = Line 'jitter alone '; $jk = Line 'jitter kept '
Write-Host ("      each render alone: consecutive renders' light differs up to {0:P2} (whole), {1:P2} (the row at 150 px); per pixel mean {2:P2}" -f (D $ja[3]), (D $ja[5]), (D $ja[15]))
Check "the shafts through the tree under the TAA's jitter with the kept mask: consecutive renders within 2% (the whole frame's light, the row's at 150 px)" `
    ((D $jk[3]) -lt 0.02 -and (D $jk[5]) -lt 0.02) ("whole {0:P2}, row {1:P2}; per pixel (where over a tenth of the most, {2} px): worst {3:P1}, mean {4:P2}" -f (D $jk[3]), (D $jk[5]), $jk[11], (D $jk[13]), (D $jk[15]))
$keptBias = (D $jk[9]) / (D $ja[9]) - 1; $keptBiasT = (D $jk[7]) / (D $ja[7]) - 1
Check "the kept mask's light = the renders' own mean over the 8 jitters (the row within 5%, the whole within 3%)" ([Math]::Abs($keptBias) -lt 0.05 -and [Math]::Abs($keptBiasT) -lt 0.03) ("row {0:+0.0%;-0.0%}, whole {1:+0.0%;-0.0%}" -f $keptBias, $keptBiasT)
# N7: a pan.
$pt = Line 'pan turned '; $pu = Line 'pan unturned '; $ps = Line 'pan still '
$panRow = (D $pt[3]) / (D $ps[3]) - 1; $panTot = (D $pt[5]) / (D $ps[5]) - 1; $unRow = (D $pu[3]) / (D $ps[3]) - 1
Check "a pan (0.15 deg a render, 24 renders) with the kept mask turned with the camera: as the view held still (the row within 5%, the whole within 3%), every pixel a number" `
    ([Math]::Abs($panRow) -lt 0.05 -and [Math]::Abs($panTot) -lt 0.03 -and $pt[7] -eq 'True') ("row {0:+0.0%;-0.0%}, whole {1:+0.0%;-0.0%} (not turned: row {2:+0.0%;-0.0%})" -f $panRow, $panTot, $unRow)
# N8: uncovered, restart.
$uq = Line 'uncovered kept '
$unc = (D $uq[2]) / (D $uq[4]) - 1
Check "the tree gone after converging on it: the kept mask held to the new neighbourhood, the light within 5% of the mask alone at once; a restart = the mask alone, bit for bit" `
    ([Math]::Abs($unc) -lt 0.05 -and [int]$uq[7] -eq 0) ("{0:+0.0%;-0.0%}; a second fresh render changed {1} pixels" -f $unc, $uq[7])
# N4: the sun leaving the frame.
$eq = (Line 'shafts edge') | Select-Object -Skip 2
$eVals = @($eq | ForEach-Object { D ($_.Split(':')[1]) }); $eU = @($eq | ForEach-Object { D ($_.Split(':')[0]) })
$eStep = 0.0; for ($k = 1; $k -lt $eVals.Count; $k++) { $eStep = [Math]::Max($eStep, ($eVals[$k] - $eVals[$k - 1]) / [Math]::Max(1e-9, $eVals[0])) }
$eBig = 0.0; for ($k = 1; $k -lt $eVals.Count; $k++) { $eBig = [Math]::Max($eBig, ($eVals[$k - 1] - $eVals[$k]) / [Math]::Max(1e-9, $eVals[0])) }
Check "the shafts as the sun leaves the frame's left edge: they fade (never grow), none once it is off, no step over a third of their light" `
    ($eStep -le 1e-6 -and $eVals[$eVals.Count - 1] -eq 0.0 -and $eVals[$eVals.Count - 2] -eq 0.0 -and $eBig -lt 0.34) (($eq) -join ' ')
# N6: Dynamic Resolution, the mods' way (the target set before Render(); test-dr-camera.ps1): half and twice the size, twice a
# frame at one size, a size change; the kept mask follows the render (a new size: none of it).
$drq = (Line 'shafts drdirect back'); $drBack = $drq[3] -eq 'True'; $drWorst = 0.0; $drTwice = 0.0
foreach ($cell in ($drq | Select-Object -Skip 4)) {
    $v = @($cell.Split(':')[1].Split('/') | ForEach-Object { D $_ })
    foreach ($m in 1, 3, 4) { $drWorst = [Math]::Max($drWorst, [Math]::Abs($v[$m] / $v[0] - 1)) }
    $drTwice = [Math]::Max($drTwice, [Math]::Abs($v[2] / $v[1] - 1))
}
Check "the shafts under Dynamic Resolution (the target set before the render: half and twice the size, twice at one size, resized): the picture at the same uv within 8% (the quarter-size mask's own grain at another size), twice the same within 1e-6, the target put back" `
    ($drBack -and $drWorst -lt 0.08 -and $drTwice -lt 1e-6) ("worst {0:E2}, twice {1:E1}" -f $drWorst, $drTwice)
$drs = (Line 'shafts dr back')
Write-Host ("      (the old emulation, the target swapped at onPreCull: " + (($drs | Select-Object -Skip 4) -join ' ') + ")")

Remove-Item (Join-Path $project "sunglare-test-input.txt"), $out -ErrorAction SilentlyContinue
Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
