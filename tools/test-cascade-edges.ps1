# The sun's shadow edges across the cascades' splits (2026-12-02), drawn by Unity 5.6 with Light and Shade's
# shadow collector (UnityProject\Assets\RealLight\SunShadows.shader) as the mod sets it
# (UnityProject\Assets\Editor\CascadeEdgeProbe.cs): a row of identical boxes running away from the camera,
# each shadow's edge parallel to the view, its width across the ground measured in metres (10%..90% of the
# lit share), against the distance and the cascade the collector picked (its debug view 5), the texel
# (view 3) and the soft shadow's radius (view 8). Contact shadows off for the measure; soft shadows,
# the receiver's plane and offset, the sun's bias, the cascade fit from the mod's DLL.
#
#   dotnet build RealLight/RealLight.csproj -p:Deploy=false
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-cascade-edges.ps1
#
# -Split game: the game's split (0.064/0.227/0.498); fit (default): CascadeFit.Split for the camera's
# focus, as the mod draws with Cascade fit to focus on. -Transition: the cascade transition's band share
# (_RLCascadeBlend.x; 0 = off). Writes <Out>\edges-<split>-<tag>.tsv.

param(
    [string]$Out = (Join-Path $env:TEMP "reallight-cascade-edges"),
    [string]$Dll = (Join-Path $PSScriptRoot "..\RealLight\bin\Debug\LightAndShade.dll"),
    [string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe",
    [ValidateSet('game', 'fit')][string]$Split = 'fit',
    [double]$Distance = 1857,
    [double]$Elevation = 40, [double]$Azimuth = 20,
    [double]$CameraHeight = 25, [double]$Focus = 100,
    [string]$Size = '3840x2160',
    [int]$Frames = 8,
    [double]$Transition = 0.0,
    # One wall of 1 m boxes from 40 to 700 m, an edge read every metre (the transition's band is a few metres).
    [switch]$Wall,
    [string]$Tag = 'off'
)
. (Join-Path $PSScriptRoot "unity-api.ps1")

$managed = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
$project = Join-Path $PSScriptRoot "..\UnityProject"
[void][System.Reflection.Assembly]::LoadFrom("$managed\UnityEngine.dll")
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Dll))
$inv = [System.Globalization.CultureInfo]::InvariantCulture
function N([double]$v) { return $v.ToString("R", $inv) }
function D([string]$s) { return [double]::Parse($s, $inv) }
function Const([string]$type, [string]$name) { return [double]$asm.GetType($type, $true).GetField($name).GetRawConstantValue() }

$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}

# The mod's own numbers (LightPasses, Settings.Defaults, Independence, CascadeFit).
$sunDiameter = Const 'RealLight.Lighting.LightPasses' 'SunDiameter'
$most = Const 'RealLight.Lighting.LightPasses' 'PenumbraMostTexels'
$fromTexels = Const 'RealLight.Lighting.LightPasses' 'PenumbraFrom'
$floor = Const 'RealLight.Lighting.LightPasses' 'PenumbraFloor'
$offset = Const 'RealLight.Lighting.LightPasses' 'ShadowOffset'
$soft = Const 'RealLight.Settings+Defaults' 'SoftShadows'
$bias = Const 'RealLight.Lighting.Independence' 'SunShadowBias'
$game = New-Object UnityEngine.Vector3 0.064, 0.227, 0.498
$fit = $asm.GetType('RealLight.Lighting.CascadeFit', $true)
$cut = if ($Split -eq 'fit') { $fit.GetMethod('Split').Invoke($null, @($game, [single]$Focus, [single]$Distance)) } else { $game }
$w, $h = $Size -split 'x'

New-Item -ItemType Directory -Force $Out | Out-Null
$in = Join-Path $Out "probe-$Split-$Tag.in"
$raw = Join-Path $Out "probe-$Split-$Tag.txt"
$lines = @(
    "out $raw", "size $w $h", "distance $(N $Distance)", "split $(N $cut.x) $(N $cut.y) $(N $cut.z)",
    "sun $(N $Elevation) $(N $Azimuth)", "bias $(N $bias)", "camera $(N $CameraHeight) $(N $Focus)")
if ($Wall) { $lines += @("boxes 40 1 660", "box 1 4 1", "profile -2.6 2.6 0.02", "lines 3 0.3") }
else { $lines += @("boxes 45 10 60", "box 1 4 6", "profile -2.6 2.6 0.02", "lines 7 0.5") }
$lines += @(
    "global _RLShadowPlane 1", "global _RLShadowOffset $(N $offset)",
    "gvec _RLPenumbra $(N ($sunDiameter * $soft)) $(N $most) $(N $fromTexels) $(N $floor)",
    "gvec _RLContact 0 0.005 0.5 2", "global _RLContactSteps 24",
    # The collector as before (the transition off): the edges, the cascade, the texel, the radius.
    "gvec _RLCascadeBlend 0 0 0 0",
    "global _RLShadowDebug 0", "run lit $Frames",
    "global _RLShadowDebug 5", "run cascade 1",
    "global _RLShadowDebug 3", "run texel 1",
    "global _RLShadowDebug 8", "run radius $Frames",
    "global _RLShadowDebug 0")
if ($Transition -gt 0) {
    # The transition: its band forced to the next cascade (each band's other result), then as drawn (more
    # frames: its pick is noise the anti-aliasing averages), its cascade and its chance by point (view 10).
    $lines += @(
        "gvec _RLCascadeBlend $(N $Transition) 1 0 0", "run next $Frames",
        "gvec _RLCascadeBlend $(N $Transition) 0 0 0", "run on $(4 * $Frames)",
        "global _RLShadowDebug 10", "run chance 1",
        "global _RLShadowDebug 0",
        # Dynamic Resolution / Lumina: the camera's target at half the size, then back (a size change
        # between frames): the same in kind there, and the same as before once back.
        "resize $([int]$w / 2) $([int]$h / 2)", "run onhalf $(4 * $Frames)",
        "resize $w $h", "run onagain $(4 * $Frames)",
        "gvec _RLCascadeBlend 0 0 0 0")
}
[System.IO.File]::WriteAllLines($in, $lines)
if (Test-Path $raw) { Remove-Item $raw -Force }
$log = Join-Path $Out "probe-$Split-$Tag.log"
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "CascadeEdgeProbe.Run", "-probeIn", "`"$in`"", "-logFile", "`"$log`"")
Test-UnityApi $log
if (-not (Test-Path $raw)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see $log"; exit 1 }
$got = Get-Content $raw
$got | Where-Object { $_ -like "EXCEPTION*" -or $_ -like "input*" } | ForEach-Object { Write-Host $_ }
if ($got | Where-Object { $_ -like "EXCEPTION*" }) { exit 1 }
$errors = @(Get-Content $log | Where-Object { $_ -match 'Shader error|Shader warning' })
Check "the collector compiled clean" ($errors.Count -eq 0) ("{0} shader messages" -f $errors.Count)

$prof = ($got | Where-Object { $_ -like "profile *" }) -split ' '
$x0 = D $prof[1]; $dx = D $prof[2]; $n = [int]$prof[3]
$boxes = @{}
foreach ($line in ($got | Where-Object { $_ -like "box *" })) {
    $q = $line -split ' '
    $boxes[[int]$q[1]] = @{ Z = (D $q[3]); Depth = (D $q[5]); Distance = (D $q[7]); Pixel = (D $q[9]) }
}
$runs = @{}
foreach ($line in ($got | Where-Object { $_ -like "run *" })) {
    $parts = $line -split ' \| '
    $q = $parts[0] -split ' '
    $mean = [double[]]($q[4..($q.Length - 1)] | ForEach-Object { D $_ })
    $firstQ = ($parts[1] -split ' ')
    $first = [double[]]($firstQ[1..($firstQ.Length - 1)] | ForEach-Object { D $_ })
    $runs["$($q[1]) $($q[2])"] = @{ Mean = $mean; First = $first }
}

# The edge in a profile (lit on the low side): where it crosses 90% and 10% going into the shadow.
function Cross($p, [double]$level, [int]$start) {
    for ($k = [Math]::Max($start, 1); $k -lt $p.Length; $k++) {
        if ($p[$k] -lt $level -and $p[$k - 1] -ge $level) { return ($k - 1) + ($p[$k - 1] - $level) / ($p[$k - 1] - $p[$k]) }
    }
    return -1.0
}
function Edge($p) {
    $k90 = Cross $p 0.9 1
    if ($k90 -lt 0) { return $null }
    $k10 = Cross $p 0.1 ([int][Math]::Floor($k90))
    $k50 = Cross $p 0.5 ([int][Math]::Floor($k90))
    if ($k10 -lt 0 -or $k50 -lt 0) { return $null }
    $lo = ($p[([int][Math]::Ceiling($k10))..($p.Length - 1)] | Measure-Object -Minimum).Minimum
    $hi = ($p[0..([int][Math]::Floor($k90))] | Measure-Object -Maximum).Maximum
    return @{ Width = ($k10 - $k90) * $dx; At = $k50; Full = ($lo -lt 0.05 -and $hi -gt 0.95) }
}

$tsv = New-Object System.Collections.Generic.List[string]
$tsv.Add("box`tz`tdistance`tdepth`tcascade`ttexel_m`tradius_texels`tpixel_m`twidth_m`twidth_first_m`twidth_pixels`tfull")
$rows = @()
foreach ($b in ($boxes.Keys | Sort-Object)) {
    $lit = $runs["lit $b"]
    $e = Edge $lit.Mean
    $ef = Edge $lit.First
    if ($e -eq $null) { continue }
    $at = [int][Math]::Round($e.At)
    $lo = [int][Math]::Floor($e.At - $e.Width / $dx); $hi = [int][Math]::Ceiling($e.At + $e.Width / $dx)
    $lo = [Math]::Max($lo, 0); $hi = [Math]::Min($hi, $n - 1)
    $c = $runs["cascade $b"].First
    $cascade = $c[$at] / 0.25 - 1.0
    # Straddling: the cascade view not one cascade over the edge's span.
    $span = $c[$lo..$hi]
    $pure = (($span | Measure-Object -Maximum).Maximum - ($span | Measure-Object -Minimum).Minimum) -lt 0.02 -and [Math]::Abs($cascade - [Math]::Round($cascade)) -lt 0.05
    $texel = $runs["texel $b"].First[$at] * 2.0
    $radius = $runs["radius $b"].Mean[$at] * 16.0
    $box = $boxes[$b]
    $row = [pscustomobject]@{ Box = $b; Z = $box.Z; Distance = $box.Distance; Depth = $box.Depth; Cascade = $(if ($pure) { [int][Math]::Round($cascade) } else { -1 })
        Texel = $texel; Radius = $radius; Pixel = $box.Pixel; Width = $e.Width; WidthFirst = $(if ($ef) { $ef.Width } else { [double]::NaN }); Pixels = $e.Width / $box.Pixel; Full = $e.Full }
    $rows += $row
    $tsv.Add(("{0}`t{1}`t{2:F1}`t{3:F1}`t{4}`t{5:F4}`t{6:F2}`t{7:F4}`t{8:F4}`t{9:F4}`t{10:F1}`t{11}" -f $row.Box, $row.Z, $row.Distance, $row.Depth, $row.Cascade, $row.Texel, $row.Radius, $row.Pixel, $row.Width, $row.WidthFirst, $row.Pixels, $row.Full))
}
$tsvPath = Join-Path $Out "edges-$Split-$Tag.tsv"
[System.IO.File]::WriteAllLines($tsvPath, $tsv)

Write-Host ("split {0:F4}/{1:F4}/{2:F4} of {3} m (first {4:F0} m), sun {5} deg up, frames {6}, transition {7}" -f $cut.x, $cut.y, $cut.z, $Distance, ($cut.x * $Distance), $Elevation, $Frames, $Transition)
Write-Host "box  dist m  cascade  texel m  radius tx  pixel m  width m  (frame 0)  px   full"
foreach ($r in $rows) {
    Write-Host ("{0,3}  {1,6:F1}  {2,7}  {3,7:F3}  {4,9:F2}  {5,7:F4}  {6,7:F3}  ({7,7:F3})  {8,4:F0}  {9}" -f $r.Box, $r.Distance, $r.Cascade, $r.Texel, $r.Radius, $r.Pixel, $r.Width, $r.WidthFirst, $r.Pixels, $r.Full)
}

# Each split: the median width of the 3 usable edges just before it against the 3 just after.
$usable = @($rows | Where-Object { $_.Cascade -ge 0 -and $_.Full -and $_.Pixels -ge 3 })
for ($c = 0; $c -lt 3; $c++) {
    $before = @($usable | Where-Object { $_.Cascade -eq $c } | Sort-Object Distance | Select-Object -Last 3)
    $after = @($usable | Where-Object { $_.Cascade -eq $c + 1 } | Sort-Object Distance | Select-Object -First 3)
    if ($before.Count -eq 0 -or $after.Count -eq 0) { Write-Host "split $c|$($c + 1): not enough usable edges either side"; continue }
    $mb = ($before | ForEach-Object { $_.Width } | Sort-Object)[[int][Math]::Floor(($before.Count - 1) / 2)]
    $ma = ($after | ForEach-Object { $_.Width } | Sort-Object)[[int][Math]::Floor(($after.Count - 1) / 2)]
    Write-Host ("split {0}|{1}: width {2:F3} m before ({3:F0}..{4:F0} m), {5:F3} m after ({6:F0}..{7:F0} m): x{8:F2}" -f $c, ($c + 1), $mb, $before[0].Distance, $before[-1].Distance, $ma, $after[0].Distance, $after[-1].Distance, ($ma / $mb))
}
Write-Host "table: $tsvPath"

if ($Transition -gt 0) {
    # Each edge against the two cascades' own results: off = this cascade (Unity's pick), next = its band
    # forced to the next cascade, on = as drawn; per sample the expectation (1 - chance) off + chance next.
    $sumOn = 0.0; $sumWant = 0.0; $sumMid = 0.0; $samples = 0; $worstRow = 0.0; $worstRowAt = ''
    $ttsv = New-Object System.Collections.Generic.List[string]
    $ttsv.Add("box`tdistance`tchance_at_edge`twidth_off_m`twidth_next_m`twidth_on_m`tmean_off`tmean_next`tmean_on`tmean_want")
    $trows = @()
    foreach ($b in ($boxes.Keys | Sort-Object)) {
        if (-not $runs.ContainsKey("on $b")) { continue }
        $off = $runs["lit $b"].Mean; $nx = $runs["next $b"].Mean; $on = $runs["on $b"].Mean; $p = $runs["chance $b"].First
        $eOff = Edge $off; $eNext = Edge $nx; $eOn = Edge $on
        if ($eOff -eq $null -or $eOn -eq $null) { continue }
        $pAt = $p[[int][Math]::Round($eOff.At)]
        $rOn = 0.0; $rWant = 0.0; $rOff = 0.0; $rNext = 0.0; $m = 0
        for ($k = 0; $k -lt $n; $k++) {
            if ($p[$k] -le 0.0) { continue }
            $want = (1.0 - $p[$k]) * $off[$k] + $p[$k] * $nx[$k]
            $rOn += $on[$k]; $rWant += $want; $rOff += $off[$k]; $rNext += $nx[$k]; $m++
            $sumOn += $on[$k]; $sumWant += $want; $sumMid += 0.5 * ($off[$k] + $nx[$k]); $samples++
        }
        $row = [pscustomobject]@{ Box = $b; Distance = $boxes[$b].Distance; Chance = $pAt; Off = $eOff.Width; Next = $(if ($eNext) { $eNext.Width } else { [double]::NaN }); On = $eOn.Width
            MeanOff = $(if ($m) { $rOff / $m } else { [double]::NaN }); MeanNext = $(if ($m) { $rNext / $m } else { [double]::NaN }); MeanOn = $(if ($m) { $rOn / $m } else { [double]::NaN }); MeanWant = $(if ($m) { $rWant / $m } else { [double]::NaN }) }
        $trows += $row
        if ($m -gt 0 -and [Math]::Abs($row.MeanOn - $row.MeanWant) -gt $worstRow) { $worstRow = [Math]::Abs($row.MeanOn - $row.MeanWant); $worstRowAt = "box $b at $([Math]::Round($row.Distance, 1)) m" }
        $ttsv.Add(("{0}`t{1:F1}`t{2:F3}`t{3:F4}`t{4:F4}`t{5:F4}`t{6:F4}`t{7:F4}`t{8:F4}`t{9:F4}" -f $b, $row.Distance, $row.Chance, $row.Off, $row.Next, $row.On, $row.MeanOff, $row.MeanNext, $row.MeanOn, $row.MeanWant))
    }
    $ttsvPath = Join-Path $Out "transition-$Split-$Tag.tsv"
    [System.IO.File]::WriteAllLines($ttsvPath, $ttsv)

    # The edges around each band (chance > 0 at the edge or within 6 rows of one that has it).
    $inBand = @(for ($k = 0; $k -lt $trows.Count; $k++) { if ($trows[$k].Chance -gt 0) { $k } })
    Write-Host ""
    Write-Host "transition $Transition of each sphere's radius: the edges round each band"
    Write-Host "box  dist m  chance  width off  next    on      (m)"
    $shown = @{}
    foreach ($k in $inBand) { for ($j = [Math]::Max(0, $k - 6); $j -le [Math]::Min($trows.Count - 1, $k + 6); $j++) { $shown[$j] = $true } }
    foreach ($j in ($shown.Keys | Sort-Object)) {
        $r = $trows[$j]
        Write-Host ("{0,3}  {1,6:F1}  {2,6:F2}  {3,8:F3}  {4,6:F3}  {5,6:F3}" -f $r.Box, $r.Distance, $r.Chance, $r.Off, $r.Next, $r.On)
    }

    # The step: the largest ratio of neighbouring edges' widths, off and on, over the rows shown.
    $stepOff = 1.0; $stepOn = 1.0; $stepOffAt = ''; $stepOnAt = ''
    $ordered = @($shown.Keys | Sort-Object)
    for ($q = 1; $q -lt $ordered.Count; $q++) {
        $a = $trows[$ordered[$q - 1]]; $c2 = $trows[$ordered[$q]]
        if ($ordered[$q] -ne $ordered[$q - 1] + 1) { continue }
        $ro = [Math]::Max($a.Off, $c2.Off) / [Math]::Max([Math]::Min($a.Off, $c2.Off), 1e-6)
        $rn = [Math]::Max($a.On, $c2.On) / [Math]::Max([Math]::Min($a.On, $c2.On), 1e-6)
        if ($ro -gt $stepOff) { $stepOff = $ro; $stepOffAt = "{0:F0} m" -f $c2.Distance }
        if ($rn -gt $stepOn) { $stepOn = $rn; $stepOnAt = "{0:F0} m" -f $c2.Distance }
    }
    Write-Host ("the widest step between neighbouring edges: off x{0:F2} at {1}, on x{2:F2} at {3}" -f $stepOff, $stepOffAt, $stepOn, $stepOnAt)
    Check "transition: some edges fall in a band" ($inBand.Count -ge 3) ("{0} edges with a chance > 0" -f $inBand.Count)
    if ($Wall) { Check "transition: the edge ramps across the band (no neighbouring step over x1.5, off has one)" (($stepOn -lt 1.5) -and ($stepOff -ge 1.5)) ("on x{0:F2}, off x{1:F2}" -f $stepOn, $stepOff) }
    $meanOn = $sumOn / [Math]::Max($samples, 1); $meanWant = $sumWant / [Math]::Max($samples, 1); $meanMid = $sumMid / [Math]::Max($samples, 1)
    Check "transition: the mean lit share over the bands within 1% of the two cascades' own results by their chances" ($samples -gt 0 -and [Math]::Abs($meanOn - $meanWant) -lt 0.01) ("on {0:F4}, want {1:F4} ({2} samples; the two cascades' plain mean {3:F4}); worst edge {4:F4} at {5}" -f $meanOn, $meanWant, $samples, $meanMid, $worstRow, $worstRowAt)
    Write-Host "table: $ttsvPath"

    # Dynamic Resolution: the half-size target's bands against the full size's, and back at the full size
    # every profile as it was (nothing carried from one render or size to the next).
    $halfOn = 0.0; $halfWant = 0.0; $halfN = 0; $same = 0; $differ = 0
    foreach ($b in ($boxes.Keys | Sort-Object)) {
        if (-not $runs.ContainsKey("onhalf $b")) { continue }
        $p = $runs["chance $b"].First; $hv = $runs["onhalf $b"].Mean; $fv = $runs["on $b"].Mean
        for ($k = 0; $k -lt $n; $k++) { if ($p[$k] -gt 0.0) { $halfOn += $hv[$k]; $halfWant += $fv[$k]; $halfN++ } }
        if ((($runs["onagain $b"].Mean) -join ' ') -eq (($runs["on $b"].Mean) -join ' ')) { $same++ } else { $differ++ }
    }
    $hOn = $halfOn / [Math]::Max($halfN, 1); $hWant = $halfWant / [Math]::Max($halfN, 1)
    Check "dynamic resolution: a half-size target's bands hold the same mean lit share (within 1%)" ($halfN -gt 0 -and [Math]::Abs($hOn - $hWant) -lt 0.01) ("half {0:F4}, full {1:F4} over {2} samples" -f $hOn, $hWant, $halfN)
    Check "dynamic resolution: back at the full size after the half, every edge as before" ($differ -eq 0 -and $same -gt 0) ("$same same, $differ differ")
}
$twice = @($got | Where-Object { $_ -like "twice *" })
$twiceBad = @($twice | Where-Object { $_ -notmatch ' 0 of ' })
Check "two renders in one frame draw the same mask (both mods on: the game's camera twice)" ($twice.Count -gt 0 -and $twiceBad.Count -eq 0) ("{0} runs, {1} differ{2}" -f $twice.Count, $twiceBad.Count, $(if ($twiceBad.Count) { ": " + $twiceBad[0] } else { "" }))
if ($failed -gt 0) { exit 1 }
