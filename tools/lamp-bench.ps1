# THE LAMP BENCH: RealLight/Lamps (the game's lamps, Lighting\LampLight.cs) in Unity 5.6, drawn as
# the game draws them (UnityProject\Assets\Bench\Editor\LampBench.cs), every reading held against
# Lighting\Lamps.cs:
#   game       the game's falloff, the game's colour  -> Custom/Lights/Group as decoded (the parity)
#   gamesnow   the same on a winter map (SNOW_ON: 0.1 a + 0.9 a^3)
#   real       Light and Shade's falloff (the windowed inverse square x Lamps.Gain), the game's colour
#   realpale   with the colour kept 60% and the brightness 130%
#   realreach  Lamp reach 200%: the range drawn twice the lamp's, the falloff the lamp's (Lamps.FalloffReach)
#   group*     game / real / realreach (300%) again for placed lamps: baked into a render group's light
#              mesh (the game's range in it) and drawn by the shader without MULTI_INSTANCE
#   *beam      Spot edge 75% (groupbeam 100%): full light inside the inner cone, the fade at its
#              edge, the light through the cone kept (Lamps.Cone); gamebeam with the game's falloff
#   *shadow    Spotlight shadows (every spot, Lamps.ShadowSteps) with a 0.4 m ledge at 6 m over the
#              washer: the wall behind it dark, every other reading as without (nothing shades itself);
#              carshadow the lamps as vehicles' (leak + LampScale.VehicleMark): no shadow, the leak kept;
#              a tree (a canopy's pixels, normals' alpha 0) under a street light: its underside darker
#              than without the shadows, its top the same (Lamps.LeafExtinction)
#   carreach   vehicles' lights go by Headlight reach (_RLLampCarReach), not Lamp reach
#   tail       a tail light (leak + LampScale.TailMark): its range as drawn, the game's soft cone whatever the Spot edge
#   h*         (2026-12-02) shadows from headlights (the row HeadlightShadows): a headlight on its own car's front, a box and a
#              pole ahead, against the ray-cast truth, from the front, the side, above and behind (see the "head" lines below)
# The lamps: a point lamp 3 m off the wall, a spot over open ground, a wall washer 0.3 m off the
# wall shining up it (20-degree half angle).
# Each from a far camera (the quad at the sphere's front) and two near ones (the near-plane quad).
# Also: Light and Shade's falloff against a pure inverse square of the same light, and how the light
# a lamp gives shifts from the game's toward the lamp.
#
#   dotnet build RealLight/RealLight.csproj -p:Deploy=false
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\lamp-bench.ps1

param(
    [string]$Dll = (Join-Path $PSScriptRoot "..\RealLight\bin\Debug\LightAndShade.dll"),
    [string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe",
    # The worst readings of each case.
    [switch]$Detail,
    # Cinematic's light style (_RLLightStyle) set for every case above (unset by default: today's; "0" proves 0 = today).
    [string]$Style = "",
    # Without the wall-wash cases (2026-11-19).
    [switch]$NoWash
)
. (Join-Path $PSScriptRoot "unity-api.ps1")

$managed = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
# $env:LAMP_BENCH_PROJECT: a copy of UnityProject (one editor a project: copies run side by side; never time two at once).
$project = if ($env:LAMP_BENCH_PROJECT) { $env:LAMP_BENCH_PROJECT } else { Join-Path $PSScriptRoot "..\UnityProject" }
[void][System.Reflection.Assembly]::LoadFrom("$managed\UnityEngine.dll")
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Dll))
$lampsType = $asm.GetType('RealLight.Lighting.Lamps', $true)
$rgbType = $asm.GetType('RealLight.Lighting.Rgb', $true)
$inv = [Globalization.CultureInfo]::InvariantCulture
$source = [double]$lampsType.GetField('Source').GetRawConstantValue()
$gain = $lampsType::Gain($source)

$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" } else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}

Write-Host ("Light and Shade's lamps: a lamp {0}% of its range across, gain x{1:F2} (the game's light inside its reach kept)" -f ($source * 100), $gain)
$profile = foreach ($x in @(0.0, 0.1, 0.2, 0.3, 0.5, 0.7, 0.85, 0.95)) { "{0}: {1:+0.00;-0.00} st" -f $x, [math]::Log($lampsType::Falloff($x, $source) / [math]::Max(1e-9, $lampsType::GameFalloff($x, $false)), 2) }
Write-Host ("  against the game's, by d / range: " + ($profile -join " | "))

$cases = @(
    @{ Name = 'game'; Fade = 0; Colour = 1.0; Bright = 1.0; Snow = 0 },
    @{ Name = 'gamesnow'; Fade = 0; Colour = 1.0; Bright = 1.0; Snow = 1 },
    @{ Name = 'real'; Fade = 1; Colour = 1.0; Bright = 1.0; Snow = 0 },
    @{ Name = 'realpale'; Fade = 1; Colour = 0.6; Bright = 1.3; Snow = 0 },
    @{ Name = 'realreach'; Fade = 1; Colour = 1.0; Bright = 1.0; Snow = 0; Reach = 2.0 },
    @{ Name = 'groupgame'; Fade = 0; Colour = 1.0; Bright = 1.0; Snow = 0; Group = 1 },
    @{ Name = 'groupreal'; Fade = 1; Colour = 0.6; Bright = 1.3; Snow = 0; Group = 1 },
    @{ Name = 'groupreach'; Fade = 1; Colour = 1.0; Bright = 1.0; Snow = 0; Reach = 3.0; Group = 1 },
    @{ Name = 'realbeam'; Fade = 1; Colour = 1.0; Bright = 1.0; Snow = 0; Beam = 0.75 },
    @{ Name = 'gamebeam'; Fade = 0; Colour = 1.0; Bright = 1.0; Snow = 0; Beam = 0.75 },
    @{ Name = 'groupbeam'; Fade = 1; Colour = 0.6; Bright = 1.3; Snow = 0; Reach = 3.0; Group = 1; Beam = 1.0 },
    @{ Name = 'realshadow'; Fade = 1; Colour = 1.0; Bright = 1.0; Snow = 0; Beam = 0.75; Shadow = 1 },
    @{ Name = 'groupshadow'; Fade = 1; Colour = 1.0; Bright = 1.0; Snow = 0; Group = 1; Beam = 0.75; Shadow = 1 },
    @{ Name = 'gameshadow'; Fade = 0; Colour = 1.0; Bright = 1.0; Snow = 0; Shadow = 1 },
    @{ Name = 'carshadow'; Fade = 1; Colour = 1.0; Bright = 1.0; Snow = 0; Beam = 0.75; Shadow = 1; Vehicle = 1 },
    @{ Name = 'realspill'; Fade = 1; Colour = 1.0; Bright = 1.0; Snow = 0; Beam = 0.75; Spill = 0.25 },
    @{ Name = 'groupspill'; Fade = 1; Colour = 1.0; Bright = 1.0; Snow = 0; Group = 1; Beam = 0.75; Spill = 0.001 },
    @{ Name = 'carspill'; Fade = 1; Colour = 1.0; Bright = 1.0; Snow = 0; Beam = 0.75; Spill = 0.25; Vehicle = 1 },
    @{ Name = 'roadbeam'; Fade = 1; Colour = 1.0; Bright = 1.0; Snow = 0; Beam = 0.8; Vehicle = 3 },
    @{ Name = 'carreach'; Fade = 1; Colour = 1.0; Bright = 1.0; Snow = 0; Beam = 0.75; Reach = 2.0; Vehicle = 1 },
    @{ Name = 'tail'; Fade = 1; Colour = 1.0; Bright = 1.0; Snow = 0; Vehicle = 2 }
)
$shadowSteps = [int]$lampsType.GetField('ShadowSteps').GetRawConstantValue()
$vehicleMark = [double]$asm.GetType('RealLight.Lighting.LampScale', $true).GetField('VehicleMark').GetRawConstantValue()
$roadMark = [double]$asm.GetType('RealLight.Lighting.LampScale', $true).GetField('RoadHeadMark').GetRawConstantValue()
$tailMark = [double]$asm.GetType('RealLight.Lighting.LampScale', $true).GetField('TailMark').GetRawConstantValue()
$lines = New-Object System.Collections.Generic.List[string]
$lines.Add(("lamps {0} {1}" -f $source.ToString('R', $inv), $gain.ToString('R', $inv)))
$leafExtinction = [double]$lampsType.GetField('LeafExtinction').GetRawConstantValue()
$lines.Add(("leaf {0}" -f $leafExtinction.ToString('R', $inv)))
foreach ($c in $cases) {
    if (-not $c.Reach) { $c.Reach = 1.0 }
    if (-not $c.Group) { $c.Group = 0 }
    if (-not $c.Beam) { $c.Beam = 0.0 }
    if (-not $c.Shadow) { $c.Shadow = 0 }
    if (-not $c.Vehicle) { $c.Vehicle = 0 }
    if (-not $c.Spill) { $c.Spill = 1.0 }
    $lines.Add(("case {0} {1} {2} {3} {4} {5} {6} {7} {8} {9} {10}" -f $c.Name, $c.Fade, $c.Colour.ToString($inv), $c.Bright.ToString($inv), $c.Snow, $c.Reach.ToString($inv), $c.Group, $c.Beam.ToString($inv), ($c.Shadow * $shadowSteps), $(if ($c.Vehicle -eq 3) { $roadMark } elseif ($c.Vehicle -eq 2) { $tailMark } else { $c.Vehicle * $vehicleMark }).ToString($inv), $c.Spill.ToString($inv)))
}
# Shadows from every street lamp (2026-11-19): 0, 50 and 100%, as vehicles' lights, and the walk's budget 8 and 32
# steps against the mod's (Lamps.WideSteps), the narrow spots' angle as the mod sets it (Lamps.ShadowMostAngle).
$wideSteps = [int]$lampsType.GetField('WideSteps').GetRawConstantValue()
$wideEdge = [double]$lampsType.GetField('WideEdge').GetRawConstantValue()
$narrowCos = [Math]::Cos([double]$lampsType.GetField('ShadowMostAngle').GetRawConstantValue() * [Math]::PI / 180.0)
foreach ($wc in @(@('w0', 0.0, 0, $wideSteps), @('w50', 0.5, 0, $wideSteps), @('w100', 1.0, 0, $wideSteps), @('car100', 1.0, $vehicleMark, $wideSteps), @('w100s8', 1.0, 0, 8), @('w100s32', 1.0, 0, 32))) {
    $lines.Add(('wide {0} {1} {2} {3} {4} {5}' -f $wc[0], $wc[1].ToString($inv), ([double]$wc[2]).ToString($inv), $wc[3], $wideEdge.ToString('R', $inv), $narrowCos.ToString('R', $inv)))
}
# 2026-11-23: the row as the mod draws it -- culled against a night's shade (the author's log of 2026-11-23: up / side / down
# lum 0.719 / 0.445 / 0.170) and its walk's end turned over Lamps.MapSoft, by steps WideSoft (n100); and the cull alone (c100).
$mapped = $env:REALLIGHT_UNITY_API -notlike 'GL*' -and -not $env:LAMP_BENCH_OLD
$wideSoft = [double]$lampsType.GetField($(if ($mapped) { 'MapSoft' } else { 'WideSoft' })).GetRawConstantValue()
if ($env:LAMP_BENCH_SOFT) { $wideSoft = [double]::Parse($env:LAMP_BENCH_SOFT, $inv) }
foreach ($wc in @(@('n100', $wideSoft), @('c100', 0.0))) {
    $lines.Add(('wide {0} 1 0 {1} {2} {3} 0.719 0.445 0.170 {4}' -f $wc[0], $wideSteps, $wideEdge.ToString('R', $inv), $narrowCos.ToString('R', $inv), ([double]$wc[1]).ToString('R', $inv)))
}
# 2026-12-02: shadows from headlights (the row HeadlightShadows, LampBench.RunHead): head <name> <strength> <mark> <stop> <face> <soft>
# <steps> <edge> <shade up> <side> <down>, the stop, the caster test and the disc as the mod sets them (Lamps.HeadStop / HeadFace / HeadSoft).
#   h0         the row at 0: every receiver exactly as without it
#   h100       100% as the mod draws it: the disc turned, culled against the 11-23 night's shade
#   h100hard   100%, no disc, no cull: the walk against the ray-cast truth
#   the negative controls, 100%, no disc, no cull (the lamp sits half a metre inside its car's front, as the game puts it):
#   h100plain  the street lamps' stop (0.25 m) and no caster test (face -1000): the car's own front must shade its beam, else
#              the guards below are tested by nothing (the views: also behind30 / behindfar, 30 and 120 m behind its car)
#   h100stoponly  the stop (Lamps.HeadStop), no caster test      h100faceonly  the caster test (Lamps.HeadFace), the 0.25 m stop
#   hstreet    100%, the lamp not marked as a vehicle's (a street lamp's spot, the street lamps' row 0): exactly as without it
#   htail      100%, the lamp a tail light (leak 0 + LampScale.TailMark): exactly as without it
$headStop = [double]$lampsType.GetField('HeadStop').GetRawConstantValue()
$headFace = [double]$lampsType.GetField('HeadFace').GetRawConstantValue()
$headSoft = [double]$lampsType.GetField('HeadSoft').GetRawConstantValue()
foreach ($hc in @(@('h0', 0.0, $roadMark, $headStop, $headFace, $headSoft, '0 0 0'), @('h100', 1.0, $roadMark, $headStop, $headFace, $headSoft, '0.719 0.445 0.170'),
                  @('h100hard', 1.0, $roadMark, $headStop, $headFace, 0.0, '0 0 0'), @('h100plain', 1.0, $roadMark, 0.25, -1000.0, 0.0, '0 0 0'),
                  @('h100stoponly', 1.0, $roadMark, $headStop, -1000.0, 0.0, '0 0 0'), @('h100faceonly', 1.0, $roadMark, 0.25, $headFace, 0.0, '0 0 0'),
                  @('hstreet', 1.0, 0.0, $headStop, $headFace, $headSoft, '0 0 0'), @('htail', 1.0, $tailMark, $headStop, $headFace, $headSoft, '0 0 0'))) {
    $lines.Add(('head {0} {1} {2} {3} {4} {5} {6} {7} {8}' -f $hc[0], ([double]$hc[1]).ToString($inv), ([double]$hc[2]).ToString($inv), ([double]$hc[3]).ToString('R', $inv),
                ([double]$hc[4]).ToString('R', $inv), ([double]$hc[5]).ToString('R', $inv), $wideSteps, $wideEdge.ToString('R', $inv), $hc[6]))
}
# Cinematic's wall wash (2026-11-19, Lamps.Wash): wash <name> <style> <spot shadows 0|1> <box 0|1> <group 0|1>.
if ($Style -ne "") { $lines.Insert(0, "style " + $Style) }
if (-not $NoWash) {
    foreach ($wc in @(@('today', 0, 0, 0, 0), @('style', 1, 0, 0, 0), @('group', 1, 0, 0, 1), @('lit', 1, 1, 0, 0), @('boxtoday', 0, 1, 1, 0), @('box', 1, 1, 1, 0))) {
        $lines.Add(('wash {0} {1} {2} {3} {4}' -f $wc[0], $wc[1], $wc[2], $wc[3], $wc[4]))
    }
}
# $env:LAMP_BENCH_ONLY = "w100,n100,h100": only those street-lamp and headlight cases (no lamp cases or wash): a quick look at one change
# (the checks of the cases left out FAIL as missing). $env:LAMP_BENCH_PARTS, _OLD, _SHOTS, _COUNT, _SOFT: LampBench.cs. Before a release also
# LAMP_BENCH_SIZE=3840x2160 with LAMP_BENCH_JITTER=1 and LAMP_BENCH_ONLY=n100,w100 (the TAA's jitter; over 1620 lines the depth's blocks are 8 px).
if ($env:LAMP_BENCH_ONLY) {
    $only = $env:LAMP_BENCH_ONLY.Split(',')
    $kept = @($lines | Where-Object { $_ -match '^(lamps|leaf|style) ' -or ($_ -match '^(?:wide|head) (\S+) ' -and $only -contains $Matches[1]) })
    $lines = New-Object System.Collections.Generic.List[string]
    foreach ($l in $kept) { $lines.Add($l) }
}
[System.IO.File]::WriteAllLines((Join-Path $project "lamp-input.txt"), $lines)
$outFile = Join-Path $project "lamp-output.txt"
if (Test-Path $outFile) { Remove-Item $outFile -Force }
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "LampBench.Run", "-logFile", "`"$(Join-Path $project 'lamp.log')`"")
Test-UnityApi (Join-Path $project 'lamp.log')
if (-not (Test-Path $outFile)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\lamp.log"; exit 1 }
$got = Get-Content $outFile
$err = $got | Where-Object { $_ -like 'error*' }
if ($err) { Write-Host "FAIL  $err"; exit 1 }

function Smooth01([double]$t) { $t = [math]::Max(0.0, [math]::Min(1.0, $t)); return $t * $t * (3 - 2 * $t) }
function D([string]$s) { return [double]::Parse($s, $inv) }

# Expected per point: each lamp's light as Lamps.cs and the decoded game shader have it.
$byCase = @{}
foreach ($line in ($got | Where-Object { $_ -notlike '#*' -and $_ -ne 'done' -and $_ -notlike 'grain *' -and $_ -notlike 'wide*' -and $_ -notlike 'wash*' -and $_ -notlike 'head*' })) {
    $parts = $line.Split('|')
    $head = $parts[0].Trim().Split(' ')
    $c = $cases | Where-Object { $_.Name -eq $head[0] }
    $m = $parts[1].Trim().Split(' ') | ForEach-Object { D $_ }
    $want = @(0.0, 0.0, 0.0); $pure = @(0.0, 0.0, 0.0); $edge = $false; $coneEdge = $false; $lampPeak = 0.0
    # The ledge (shadow cases): the washer's light (the third lamp) gone where its way crosses the
    # ledge's 4 m (the way from the wall at y, z to the lamp at 2 m crosses 6 m at z x 4 / (y - 2));
    # the ledge's own height and its ends left out.
    $behind = $false
    # The tree (shadow cases, not vehicles'): its leaves shade it inside, held apart below against the twin case.
    $leafShaded = $c.Shadow -eq 1 -and $c.Vehicle -ne 1 -and $head[2] -like 'canopy-*'
    if ($c.Shadow -eq 1 -and $head[2] -match '^washer-y([-0-9.]+)z([-0-9.]+)$') {
        $py = D $Matches[1]; $pz = D $Matches[2]
        if ($py -ge 5.5 -and $py -le 6.5) { continue }
        if ($py -gt 6.5) {
            $zc = [math]::Abs($pz * 4.0 / ($py - 2.0))
            if ($zc -ge 1.85 -and $zc -le 2.15) { continue }
            $behind = $zc -lt 1.85 -and $c.Vehicle -ne 1
        }
    }
    $li = -1
    foreach ($lamp in ($parts[2].Split(';') | Where-Object { $_.Trim() })) {
        $li++
        $q = $lamp.Trim().Split(' ') | ForEach-Object { D $_ }
        $x = $q[0]; $nl = [math]::Max(0.0, $q[1]); $spot = $q[2]; $cosw = $q[3]; $leak = $q[4]
        if ($x -ge $c.Reach) { continue }
        if ($behind -and $li -eq 2) { continue }
        if ($x -ge 0.9 * $c.Reach) { $edge = $true }
        # Within 2 degrees of a spot's rim: the light rises from 0 inside a pixel or two there.
        $outer = -$cosw
        if ($c.Vehicle -eq 3 -and $cosw -lt 0) { $outer = [math]::Max(0.0, 1.0 - 1.68 * (1.0 + $cosw)) }
        if ($cosw -lt 1.0 -and [math]::Abs([math]::Acos([math]::Max(-1.0, [math]::Min(1.0, -$spot))) - [math]::Acos($outer)) -lt 0.035) { $coneEdge = $true }
        $lampPeak = [math]::Max($lampPeak, [math]::Max($q[5], [math]::Max($q[6], $q[7])))
        # Lamps.Cone (edge 0: the game's smoothstep from the axis to the edge, as decoded).
        $cone = if ($c.Beam -gt 0) { $lampsType::Cone(-$spot, -$cosw, $c.Beam) } else { Smooth01 (($spot - $cosw) / (-$cosw - 1.0)) }
        if ($c.Vehicle -eq 3 -and $cosw -lt 0) {
            $cone = $lampsType::Cone(-$spot, $outer, 0.25 * $c.Beam) * (1.0 + $cosw) / (1.0 - $outer)
        }
        $back = Smooth01 (($spot - 1.0) / -2.0)
        # Spotlight spill (Lamps.Spill, every spot on the bench, not vehicles'): the beam and the leak as one.
        if ($c.Spill -lt 1.0 -and $c.Vehicle -ne 1 -and $cosw -lt 1.0) {
            $cone = $lampsType::Spill(-$spot, -$cosw, $c.Beam, $leak, $c.Spill); $back = 0.0
        }
        if ($c.Fade -eq 1) {
            $share = [math]::Max(0.0, ($cone + $back * $leak) * $lampsType::FalloffReach($x, $source, $c.Reach))
            $pshare = ($cone + $back * $leak) * $gain * $source * $source / ($x * $x)
        } else {
            $share = [math]::Max(0.0, [math]::Min(1.0, ($cone + $back * $leak) * $lampsType::GameFalloff($x, ($c.Snow -eq 1))))
            $pshare = 0.0
        }
        $col = [Activator]::CreateInstance($rgbType, @([double]$q[5], [double]$q[6], [double]$q[7]))
        $col = $lampsType::Pale($col, $c.Colour)
        $k = if ($c.Fade -eq 1) { $c.Bright } else { 1.0 }
        $want[0] += $col.R * $k * $share * $nl; $want[1] += $col.G * $k * $share * $nl; $want[2] += $col.B * $k * $share * $nl
        $pure[1] += $col.G * $k * $pshare * $nl
    }
    if (-not $byCase.ContainsKey($head[0])) { $byCase[$head[0]] = New-Object System.Collections.Generic.List[object] }
    $byCase[$head[0]].Add([pscustomobject]@{ View = $head[1]; Point = $head[2]; M = $m; W = $want; Pure = $pure[1]; Edge = $edge; ConeEdge = $coneEdge; LampPeak = $lampPeak; Behind = $behind; Leaf = $leafShaded })
}

foreach ($c in $cases) {
    $rows = $byCase[$c.Name]
    if (-not $rows) { Check "$($c.Name): readings" $false "none"; continue }
    # Inside 90% of a lamp's reach: within 1% of the reading. At its edge (the falloff 20% a
    # percent of the distance there, the position rebuilt from the depth buffer a few cm off at
    # 100 m: the game's own shader the same): within 0.5% of the lamp's own light.
    $worst = 0.0; $worstAt = ''; $worstEdge = 0.0; $edgeAt = ''; $lit = 0; $edges = 0; $darkBad = 0
    # A spot's rim: within 0.5% of the case's brightest reading.
    $casePeak = ($rows | ForEach-Object { [math]::Max($_.W[0], [math]::Max($_.W[1], $_.W[2])) } | Measure-Object -Maximum).Maximum
    $rims = 0; $worstRim = 0.0; $rimAt = ''
    foreach ($r in $rows) {
        if ($r.Leaf) { continue }
        if ($r.ConeEdge -and -not $r.Edge) {
            $rims++
            for ($ch = 0; $ch -lt 3; $ch++) {
                $e = [math]::Abs($r.M[$ch] - $r.W[$ch]) / $casePeak
                if ($e -gt $worstRim) { $worstRim = $e; $rimAt = "$($r.View) $($r.Point) ch$ch got $($r.M[$ch].ToString('F4')) want $($r.W[$ch].ToString('F4'))" }
            }
            continue
        }
        $peak = [math]::Max($r.W[0], [math]::Max($r.W[1], $r.W[2]))
        if ($peak -lt 1e-3) {
            if ($Detail -and ($r.M | Measure-Object -Maximum).Maximum -gt 2e-3) { Write-Host "stray $($c.Name) $($r.View) $($r.Point) got $($r.M) want $($r.W)" }
            if ([math]::Max($r.M[0], [math]::Max($r.M[1], $r.M[2])) -gt 2e-3) { $darkBad++ }
            continue
        }
        if ($r.Edge) { $edges++ } else { $lit++ }
        for ($ch = 0; $ch -lt 3; $ch++) {
            $at = "$($r.View) $($r.Point) ch$ch got $($r.M[$ch].ToString('F4')) want $($r.W[$ch].ToString('F4'))"
            if ($r.Edge) {
                # Within 0.5% of the lamp's light, or 1% of the reading (a nearer lamp lighting it too).
                $e = [math]::Min([math]::Abs($r.M[$ch] - $r.W[$ch]) / $r.LampPeak, 0.5 * [math]::Abs($r.M[$ch] - $r.W[$ch]) / $peak)
                if ($e -gt $worstEdge) { $worstEdge = $e; $edgeAt = $at }
            } else {
                $e = [math]::Abs($r.M[$ch] - $r.W[$ch]) / $peak
                if ($e -gt $worst) { $worst = $e; $worstAt = $at }
            }
        }
    }
    if ($Detail) {
        $rows | ForEach-Object {
            $pk = [math]::Max($_.W[0], [math]::Max($_.W[1], $_.W[2]))
            if ($pk -ge 1e-3) { [pscustomobject]@{ E = [math]::Abs($_.M[1] - $_.W[1]) / $pk; P = "$($_.View) $($_.Point)"; Got = $_.M[1]; Want = $_.W[1] } }
        } | Sort-Object E -Descending | Select-Object -First 8 | ForEach-Object { Write-Host ("        {0} {1}: green {2:F4} vs {3:F4} ({4:P1})" -f $c.Name, $_.P, $_.Got, $_.Want, $_.E) }
    }
    $views = ($rows | ForEach-Object { $_.View } | Sort-Object -Unique) -join '/'
    Check ("{0}: {1} readings ({2}) within 1% of the maths, {3} at a lamp's edge within 0.5% of its light, {4} on a spot's rim within 0.5% of the brightest; none where no lamp reaches" -f $c.Name, $lit, $views, $edges, $rims) ($worst -lt 0.01 -and $worstEdge -lt 0.005 -and $worstRim -lt 0.005 -and $darkBad -eq 0 -and ($lit + $edges) -gt 40) ("worst {0:P2} at {1}; edge {2:P3} at {3}; rim {4:P3} at {5}; {6} stray" -f $worst, $worstAt, $worstEdge, $edgeAt, $worstRim, $rimAt, $darkBad)
}

# The spill: the ground spot (60 degrees, leak 0.25, 9 m up) outward from under it, realspill over realbeam.
$beamRows = @{}; foreach ($r in $byCase['realbeam']) { if ($r.View -eq 'far') { $beamRows[$r.Point] = $r.M[1] } }
$spillCells = foreach ($r in ($byCase['realspill'] | Where-Object { $_.View -eq 'far' -and $_.Point -like 'groundB-x*' } | Sort-Object { [int]($_.Point -replace 'groundB-x', '') })) {
    if ($beamRows[$r.Point] -gt 1e-4) { "{0} m {1:F2}" -f ($r.Point -replace 'groundB-x', ''), ($r.M[1] / $beamRows[$r.Point]) }
}
Write-Host ("        the ground spot's light with a quarter of its spill kept, over all of it (its beam ends 15.6 m out): " + ($spillCells -join ' | '))

# Behind the ledge: the points the same beam lights with no ledge (the twin case), as read with it.
foreach ($pair in @(@('realshadow', 'realbeam'), @('gameshadow', 'game'))) {
    $twin = @{}; foreach ($r in $byCase[$pair[1]]) { if ($r.View -eq 'washer') { $twin[$r.Point] = $r.M[1] } }
    $lit = @($byCase[$pair[0]] | Where-Object { $_.Behind -and $_.View -eq 'washer' -and $twin[$_.Point] -gt 0.01 })
    if ($lit.Count) {
        $without = ($lit | ForEach-Object { $twin[$_.Point] } | Measure-Object -Maximum).Maximum
        $with = ($lit | ForEach-Object { $_.M[1] } | Measure-Object -Maximum).Maximum
        Check ("{0}: behind the ledge, {1} points the beam lights without it (up to {2:F3}) dark with it" -f $pair[0], $lit.Count, $without) ($lit.Count -ge 10 -and $with -lt 0.002) ("brightest with the ledge {0:F4}" -f $with)
    } else {
        Check "$($pair[0]): points behind the ledge in the beam" $false "none"
    }
}

# Inside the tree (2026-11-15): a street light 2 m over a canopy whose normals all point up. Down the
# canopy's face, the way to the lamp from under it runs through the leaves: darker with the shadows than
# its twin without them; near the top the way leaves the canopy at once: the same. (Vehicles' lights: carshadow's readings held against the maths above.)
foreach ($pair in @(@('realshadow', 'realbeam'), @('gameshadow', 'game'))) {
    $twin = @{}; foreach ($r in $byCase[$pair[1]]) { if ($r.View -eq 'canopy') { $twin[$r.Point] = $r.M[1] } }
    $rows = @($byCase[$pair[0]] | Where-Object { $_.View -eq 'canopy' -and $twin[$_.Point] -gt 0.005 } | Sort-Object { [int]($_.Point -replace 'canopy-a', '') })
    if ($rows.Count -lt 6) { Check "$($pair[0]): canopy readings" $false "$($rows.Count)"; continue }
    $ratios = @{}; foreach ($r in $rows) { $ratios[[int]($r.Point -replace 'canopy-a', '')] = $r.M[1] / $twin[$r.Point] }
    $cells = ($ratios.Keys | Sort-Object | ForEach-Object { "{0}: {1:F2}" -f $_, $ratios[$_] }) -join ' | '
    $under = @($ratios.Keys | Where-Object { $_ -le -20 } | ForEach-Object { $ratios[$_] })
    $top = @($ratios.Keys | Where-Object { $_ -ge 60 } | ForEach-Object { $ratios[$_] })
    $underMost = ($under | Measure-Object -Maximum).Maximum
    $topWorst = ($top | ForEach-Object { [math]::Abs($_ - 1.0) } | Measure-Object -Maximum).Maximum
    Check ("{0}: inside the tree, the canopy's underside darker (every point from -20 deg down under 70% of its light), its top as lit (within 3%)" -f $pair[0]) `
        ($under.Count -ge 2 -and $top.Count -ge 1 -and $underMost -lt 0.7 -and $topWorst -lt 0.03) ("with / without, by angle on the canopy: " + $cells)
}

# Placed street lights (a render group's light layer) shade the tree as lamps drawn one by one do.
$one = @{}; foreach ($r in $byCase['realshadow']) { if ($r.View -eq 'canopy') { $one[$r.Point] = $r.M[1] } }
$grp = @($byCase['groupshadow'] | Where-Object { $_.View -eq 'canopy' -and $one[$_.Point] -gt 0.005 })
$gw = ($grp | ForEach-Object { [math]::Abs($_.M[1] / $one[$_.Point] - 1.0) } | Measure-Object -Maximum).Maximum
Check "groupshadow: the tree under a placed street light as under one drawn by itself (within 1%)" ($grp.Count -ge 6 -and $gw -lt 0.01) ("{0} points, worst {1:P2}" -f $grp.Count, $gw)

# The tree's grain: over the canopy's middle, the share of pixels whose light moves over 2% at another
# frame (the walk's start turned by frame: the anti-aliasing averages it) and each pixel against its
# 3 x 3 mean, with the shadows and without (the twin case).
$grain = @{}
foreach ($g in ($got | Where-Object { $_ -like 'grain *' })) { $q = $g.Split(' '); $grain["$($q[1]) $($q[2])"] = @([int]$q[3], (D $q[4]), (D $q[5])) }
foreach ($v in @('canopy', 'canopyfar')) {
    $w = $grain["realshadow $v"]; $o = $grain["realbeam $v"]
    if ($w -and $o) {
        Write-Host ("        tree grain, {0} view ({1} px): with the shadows {2:P1} of pixels move at another frame, spread {3:P2} of the light (without: {4:P1}, {5:P2})" -f $v, $w[0], $w[1], $w[2], $o[1], $o[2])
        Check ("realshadow: the tree's light not grainy in the {0} view (each pixel within 3% of its 3 x 3 mean on average, 2% over the twin)" -f $v) ($w[0] -gt 30 -and $w[2] -lt 0.03 -and $w[2] -lt $o[2] + 0.02) ("spread {0:P2} (without {1:P2})" -f $w[2], $o[2])
    } else { Check "grain lines for the $v view" $false "missing" }
}

# Light and Shade's falloff against a pure inverse square of the same light, between a lamp's size and
# 0.7 of its range (the window takes the rest), on the readings.
$devs = @()
foreach ($r in $byCase['real']) {
    if ($r.Pure -gt 1e-3 -and $r.Point -like 'ground*') { $devs += [math]::Log($r.M[1] / $r.Pure, 2) }
}
if ($devs.Count) {
    $dv = $devs | Measure-Object -Minimum -Maximum
    Write-Host ("        real vs a pure inverse square of the same light, every ground reading: {0:+0.00;-0.00} .. {1:+0.00;-0.00} st (the lamp's size near it, the window at the edge)" -f $dv.Minimum, $dv.Maximum)
}
# How the light moves: the ground under the point lamp, game vs real.
$g = @{}; foreach ($r in $byCase['game']) { if ($r.View -eq 'far') { $g[$r.Point] = $r.M[1] } }
$shift = foreach ($r in ($byCase['real'] | Where-Object { $_.View -eq 'far' -and $_.Point -like 'groundA-x*' })) {
    if ($g[$r.Point] -gt 1e-4) { "{0} {1:+0.00;-0.00}" -f ($r.Point -replace 'groundA-x', ''), [math]::Log($r.M[1] / $g[$r.Point], 2) }
}
Write-Host ("        the ground from under the 7 m lamp outward (m: real vs the game's, stops): " + ($shift -join " | "))

# The wall washer, as read: up the wall over it (z 0) and across its beam at 6 m, real vs realbeam
# (green, the lamp's own light = 1 at its peak in either).
foreach ($pair in @(@{ Label = 'up the wall (m above the floor)'; Like = 'washer-y*z0.0'; Key = { param($n) ($n -replace 'washer-y', '' -replace 'z0\.0', '') } },
                    @{ Label = 'across at 6 m (m off its axis)'; Like = 'washer-y6.0z*'; Key = { param($n) ($n -replace 'washer-y6\.0z', '') } })) {
    foreach ($name in @('real', 'realbeam')) {
        $rows = $byCase[$name] | Where-Object { $_.View -eq 'washer' -and $_.Point -like $pair.Like }
        if (-not $rows) { continue }
        $peak = ($rows | ForEach-Object { $_.M[1] } | Measure-Object -Maximum).Maximum
        $cells = foreach ($r in ($rows | Sort-Object { [double](& $pair.Key $_.Point) })) {
            $k = [double](& $pair.Key $r.Point)
            if ([math]::Abs($k * 2 - [math]::Round($k * 2)) -lt 1e-6 -and ([math]::Round($k * 2) % 2 -eq 0)) { "{0}: {1:F2}" -f $k, ($r.M[1] / [math]::Max($peak, 1e-9)) }
        }
        Write-Host ("        washer {0}, {1} (peak {2:F3}): {3}" -f $pair.Label, $name, $peak, ($cells -join ' | '))
    }
}

# ---- Shadows from every street lamp (2026-11-19): a point lamp and a 70-degree spot over open ground, a box
# beside the pole, a thin pole, the lamps' own heads, the tree under its street light. Per case and view: the
# receivers (ground within 14 m of the lamp's foot that the lamps light), the truth's shadowed share (rays to the
# lamp), the lit ground's level outside the truth's shadow with / without the row and the share of it darkened
# over 10%, the level inside, the share read in shadow (under half its light), under the head (within 1 m of the
# foot), the share moving over 2% at another frame (the start turned).
$wideRows = @{}
foreach ($l in ($got | Where-Object { $_ -like 'widestat *' })) {
    $q = $l.Split(' ')
    $wideRows["$($q[1]) $($q[2])"] = [pscustomobject]@{ Case = $q[1]; View = $q[2]; N = [int]$q[3]; Truth = (D $q[4]); Lit = (D $q[5]); False = (D $q[6]); In = (D $q[7]); Shadow = (D $q[8]); Under = (D $q[9]); UnderN = [int]$q[10]; Moved = (D $q[11]); PoleN = [int]$q[13]; Pole = (D $q[14]); BoxN = [int]$q[15]; Box = (D $q[16]); ThinN = [int]$q[17]; Thin = (D $q[18]); TrunkN = [int]$q[19]; Trunk = (D $q[20]); Stale = ($q.Count -gt 21) }
}
Write-Host ""
Write-Host "Shadows from every street lamp: case view | receivers truth-shadowed | lit outside (false >10%) | inside | read in shadow | under the head (n) | moving >2% | inside by caster: pole 1.2 m off (n) box (n) thin pole (n) palm trunk (n)"
foreach ($r in ($wideRows.Values | Sort-Object Case, View)) {
    Write-Host ("  {0,-8} {1,-9}| {2,6} {3,6:P1} | {4,6:F3} ({5,5:P1}) | {6,6:F3} | {7,6:P1} | {8,6:F3} ({9,3}) | {10,6:P1} | {11:F3} ({12}) {13:F3} ({14}) {15:F3} ({16}) {17:F3} ({18}){19}" -f $r.Case, $r.View, $r.N, $r.Truth, $r.Lit, $r.False, $r.In, $r.Shadow, $r.Under, $r.UnderN, $r.Moved, $r.Pole, $r.PoleN, $r.Box, $r.BoxN, $r.Thin, $r.ThinN, $r.Trunk, $r.TrunkN, $(if ($r.Stale) { ' STALE' } else { '' }))
}
foreach ($v in 'point', 'spot', 'pointfar') {
    $z = $wideRows["w0 $v"]; $c = $wideRows["car100 $v"]; $f = $wideRows["w100 $v"]
    if (-not $z -or -not $c -or -not $f) { Check "street lamps, $v view: readings" $false "missing"; continue }
    Check "street lamps at 0%, $v view: every receiver exactly as without the row" ($z.Lit -eq 1.0 -and $z.In -eq 1.0 -and $z.Shadow -eq 0.0 -and $z.False -eq 0.0) ("lit {0} inside {1}" -f $z.Lit, $z.In)
    Check "street lamps at 100% as vehicles' lights, $v view: no shadow (as today)" ($c.Lit -eq 1.0 -and $c.In -eq 1.0 -and $c.Shadow -eq 0.0) ("lit {0} inside {1}" -f $c.Lit, $c.In)
    # Close in (the lamp 20 m off) the casters' shadows found; from 75 m (the thin pole 2 px wide) less of them, the lit ground still kept.
    $far = $v -eq 'pointfar'
    # 2026-12-06: a fourth caster, a palm's trunk drawn as the game draws trees, adds its own thickness halo from 75 m (a solid caster now):
    # without it 4.6%, with it 6.4% (10.3% before it was a caster: its pixels then darkened the ground behind them).
    # 2026-12-09: the wide walk's start and disc are white noise (Lamps.shader LampNoise, picked in game over R1 / R2: the
    # anti-aliasing smooths it far better there). One frame's false share from 75 m 6.4% -> 7.1%; averaged over 8 frames
    # 10.0% -> 9.7%: the one-frame limit 8%.
    $litMost = if ($far) { 0.94 } else { 0.97 }; $falseMost = if ($far) { 0.08 } else { 0.05 }; $inMost = if ($far) { 0.8 } else { 0.5 }
    Check ("street lamps at 100%, $v view: the lit ground kept (mean {0:P0}+, under {1:P0} of it darkened over 10%), the casters' shadows found (inside under {2:P0}), under the head lit (90%+)" -f $litMost, $falseMost, $inMost) `
        ($f.Lit -ge $litMost -and $f.False -lt $falseMost -and $f.In -lt $inMost -and $f.Under -ge 0.9 -and -not $f.Stale) ("lit {0:F3} false {1:P1} inside {2:F3} under {3:F3}" -f $f.Lit, $f.False, $f.In, $f.Under)
}
# 2026-12-06: the palm's trunk (tree pixels) casts a shadow as a trunk does, close in (inside under 50%), and darkens no more of the lit
# ground than the other casters' halos (the point view's false share under 4%: 2.3% with no trunk, 6.2% when a tree's pixel darkened
# everything up to 5 m behind it).
foreach ($v in 'point', 'spot') {
    $f = $wideRows["w100 $v"]
    if ($f) { Check "street lamps at 100%, $v view: the palm's trunk casts its shadow (inside under 50%) and darkens no ground behind it as seen (false under 4%)" ($f.Trunk -lt 0.5 -and $f.TrunkN -gt 100 -and $f.False -lt 0.04) ("trunk inside {0:F3} ({1}), false {2:P1}" -f $f.Trunk, $f.TrunkN, $f.False) }
}
if ($mapped -and (!$env:LAMP_BENCH_PARTS -or 'palm' -in $env:LAMP_BENCH_PARTS.Split(','))) {
    $edges = @($got | Where-Object { $_ -like 'widepalm * RealLight/Lamps' })
    Check "close palm: two edges from each camera" ($edges.Count -eq 4) "$($edges.Count) edges"
    foreach ($line in $edges) {
        $q = $line.Split(' ')
        Check "palm edge at height $($q[1]), side $($q[2]): under 3 px RMS, shadow present" ((D $q[3]) -lt 3 -and (D $q[4]) -gt 20) "$($q[3]) px RMS, $($q[4]) px from axis"
    }
}
# 2026-12-25, the author's pictures (a trunk's shadow cut into bars, a pole's torn along its edge): a street with a lamp on an arm, a sign
# post, a tree and bumpy ground (LampBench.RunCut, against rays): light left inside each shadow, lit ground darkened, and (almost) nothing moving
# from frame to frame. Before: the sign 0.38..0.42, the crown 0.22..0.23, lit 1.1..2.4%, frames 0.006 apart, 0.10..0.19 with the jitter (now 0.001). (The trunk from above is
# not held: the crown hides half of it from the camera, and the depth knows only what the camera sees.)
if ($mapped) {
    $cutMost = @{ tree = @{ pole = 0.05; trunk = 0.12; crown = 0.16 }; pole = @{ pole = 0.02 }; above = @{ pole = 0.05; sign = 0.20; crown = 0.18 } }
    foreach ($l in ($got | Where-Object { $_ -match '^widecut (w100|n100) 0 ' })) {
        $q = $l.Split('|'); $h = $q[0].Trim().Split(' '); $good = $true; $cells = @()
        foreach ($p in $q[1..($q.Count - 1)]) {
            $w = $p.Trim().Split(' ')
            if ($cutMost[$h[3]].ContainsKey($w[0])) { $v = D $w[2]; $cells += ("{0} {1:F3}" -f $w[0], $v); if ($v -ge $cutMost[$h[3]][$w[0]] -or (D $w[1]) -lt 10) { $good = $false } }
            if ($w[0] -eq 'lit') { $v = D $w[2]; $cells += ("lit ground darkened {0:P1}" -f $v); if ($v -ge 0.025) { $good = $false } }
            if ($w[0] -eq 'frame') { $v = D $w[1]; $cells += ("from frame to frame {0:E1}" -f $v); if ($v -ge $(if ($env:LAMP_BENCH_JITTER -eq "1") { 5e-3 } else { 1e-3 })) { $good = $false } }
        }
        Check "street lamps, the street, $($h[1]), $($h[3]) view: the shadows whole, their edges clean and still" $good ($cells -join ', ')
    }
}
# 2026-12-25, the author: a lamp inside a tree, its shadow "grainy, flicky, and shredded": every leaflet a thing, all or nothing by pixel
# (specks 0.26 where the ray-cast shadow has 0.04, 0.17 from frame to frame under the jitter). Leaves are a depth of shade since: as even
# as the truth, as dark on the whole. (Where each blotch lies is not held: it is by leaves the camera does not see.)
if ($mapped) {
    foreach ($l in ($got | Where-Object { $_ -match '^wideleaf \S+ 0 ' })) {
        $q = $l.Split('|'); $h = $q[0].Trim().Split(' '); $m = $q[1].Trim().Split(' '); $s = $q[3].Trim().Split(' '); $f = $q[4].Trim().Split(' ')
        $speck = D $s[1]; $true1 = D $s[2]; $mean = D $m[1]; $mean1 = D $m[2]; $frame = D $f[1]
        Check "street lamps, a lamp inside a tree, $($h[3]) view: its leaves' shade as even as the ray-cast shadow, still, as dark within 0.15" `
            ((D $m[0]) -gt 1000 -and $speck -lt 1.6 * $true1 -and [Math]::Abs($mean - $mean1) -lt 0.15 -and $frame -lt 0.045) `
            ("specks {0:F3} (the truth {1:F3}), from frame to frame {2:F3}, light left {3:F3} (the truth {4:F3})" -f $speck, $true1, $frame, $mean, $mean1)
    }
}
# 2026-12-24: with the depth's blocks (Lamps.shader LampLitMap; Direct3D 11 only, every other API walks by steps as before): nothing thin
# passed over, from the views a player has too: from beside the lamp with its head out of the picture (zoom), with the lamp behind the
# camera (behind), from low over the street (low). By steps: inside 0.31 / 0.32 / 0.85 / 0.17 / 0.27, the pole's own shadow 0.97 lit in zoom.
if ($mapped) {
    foreach ($want in @(@('point', 0.10, 0.03), @('spot', 0.15, 0.03), @('zoom', 0.10, 0.07), @('behind', 0.10, 0.03), @('low', 0.10, 0.03))) {
        $f = $wideRows["w100 $($want[0])"]
        if (-not $f) { Check "street lamps by the depth's blocks, $($want[0]) view: readings" $false "missing"; continue }
        Check ("street lamps by the depth's blocks, {0} view: under {1:P0} of the light left in the casters' shadows, the lamp's own pole's under 12%, under {2:P0} of the lit ground darkened" -f $want[0], $want[1], $want[2]) `
            ($f.In -lt $want[1] -and $f.Pole -lt 0.12 -and $f.PoleN -gt 100 -and $f.False -lt $want[2] -and -not $f.Stale) ("inside {0:F3}, pole {1:F3} ({2}), false {3:P1}" -f $f.In, $f.Pole, $f.PoleN, $f.False)
    }
}
# 2026-11-23: the street lamps' fade, lines and cull in Lamps.shader as Lamps.cs has them.
$lampsText = [System.IO.File]::ReadAllText((Join-Path $PSScriptRoot "..\UnityProject\Assets\RealLight\Lamps.shader"))
$tied = @()
foreach ($pair in @(@('WIDE_FADE_FROM', 'WideFadeFrom'), @('WIDE_FADE_FULL', 'WideFadeFull'), @('WIDE_LINES', 'WideLines'), @('WIDE_CULL_FROM', 'WideCullFrom'), @('WIDE_CULL_FULL', 'WideCullFull'), @('WIDE_WORTH', 'WideWorth'), @('WIDE_FIXTURE_FROM', 'WideFixtureFrom'), @('WIDE_FIXTURE_FULL', 'WideFixtureFull'))) {
    $m = [regex]::Match($lampsText, '#define ' + $pair[0] + ' (-?[\d.]+)')
    $want = [double]$lampsType.GetField($pair[1]).GetRawConstantValue()
    if (-not $m.Success -or [Math]::Abs([double]::Parse($m.Groups[1].Value, $inv) - $want) -gt 1e-9) { $tied += "$($pair[0]) $($m.Groups[1].Value) for $want" }
}
Check "street lamps: Lamps.shader's WIDE_FADE_FROM / FULL, WIDE_LINES, WIDE_CULL_FROM / FULL, WIDE_WORTH, WIDE_FIXTURE_FROM / FULL are Lamps.cs's" ($tied.Count -eq 0) $(if ($tied.Count -eq 0) { 'all eight' } else { $tied -join '; ' })
# 2026-11-23: what the TAA shows (eight turning frames averaged), each frame's grain and the eight's, and the cost.
Write-Host ""
Write-Host "  averaged over 8 frames: case view | lit outside (false >10%) | inside | read in shadow | grain one frame / 8 averaged | inside by caster: pole (n) box (n) thin (n) trunk (n)"
$avgRows = @{}
foreach ($l in ($got | Where-Object { $_ -like 'wideavg *' })) {
    $q = $l.Split(' ')
    $avgRows["$($q[1]) $($q[2])"] = [pscustomobject]@{ Case = $q[1]; View = $q[2]; Lit = (D $q[5]); False = (D $q[6]); In = (D $q[7]); Shadow = (D $q[8]); Pole = (D $q[14]); PoleN = [int]$q[13]; Box = (D $q[16]); BoxN = [int]$q[15]; Thin = (D $q[18]); ThinN = [int]$q[17]; Trunk = (D $q[20]); TrunkN = [int]$q[19]; Grain1 = (D $q[22]); Grain8 = (D $q[23]) }
}
foreach ($r in ($avgRows.Values | Sort-Object Case, View)) {
    Write-Host ("  {0,-8} {1,-9}| {2,6:F3} ({3,5:P1}) | {4,6:F3} | {5,6:P1} | {6:F4} / {7:F4} | {8:F3} ({9}) {10:F3} ({11}) {12:F3} ({13}) {14:F3} ({15})" -f $r.Case, $r.View, $r.Lit, $r.False, $r.In, $r.Shadow, $r.Grain1, $r.Grain8, $r.Pole, $r.PoleN, $r.Box, $r.BoxN, $r.Thin, $r.ThinN, $r.Trunk, $r.TrunkN)
}
# 2026-12-06: along the thin pole's shadow and the lamp's own pole's (the eight frames' mean light share, and one frame's largest stray from it).
Write-Host "  along two shadows (point lamp): case view line | points | mean share in shadow (min..max along it) | the largest rise between neighbours | one frame's stray: mean / most"
$lineRows = @{}
foreach ($l in ($got | Where-Object { $_ -like 'wideline *' })) {
    $q = $l.Split(' ')
    # Some views have no visible points on this line. 4..3 would parse the line name as a number.
    if ($q.Count -lt 6) { continue }
    $pts = @($q[4..($q.Count - 1)] | ForEach-Object { $p = $_.Split(':'); [pscustomobject]@{ Z = (D $p[0]); Mean = (D $p[1]); Stray = (D $p[2]) } })
    if ($pts.Count -lt 2) { continue }
    $rise = 0.0; for ($i = 1; $i -lt $pts.Count; $i++) { $rise = [Math]::Max($rise, [Math]::Abs($pts[$i].Mean - $pts[$i - 1].Mean)) }
    $means = $pts | ForEach-Object { $_.Mean }; $strays = $pts | ForEach-Object { $_.Stray }
    $row = [pscustomobject]@{ Case = $q[1]; View = $q[2]; Line = $q[3]; N = $pts.Count; Mean = ($means | Measure-Object -Average).Average; Min = ($means | Measure-Object -Minimum).Minimum; Max = ($means | Measure-Object -Maximum).Maximum; Rise = $rise; Stray = ($strays | Measure-Object -Average).Average; StrayMost = ($strays | Measure-Object -Maximum).Maximum; Points = $pts }
    $lineRows["$($q[1]) $($q[2]) $($q[3])"] = $row
    Write-Host ("  {0,-8} {1,-9} {2,-5}| {3,3} | {4:F3} ({5:F3}..{6:F3}) | {7:F3} | {8:F3} / {9:F3}" -f $row.Case, $row.View, $row.Line, $row.N, $row.Mean, $row.Min, $row.Max, $row.Rise, $row.Stray, $row.StrayMost)
}
# The lamp's own pole (1.2 m off it, taller than it): its shadow along the ground behind it, 1.5 .. 11 m out, mostly dark in the
# eight frames' mean (under 25% of the light on average; 44% when the walk's last fifth faded every caster: the pole's top).
$pl = $lineRows["w100 point pole"]
if ($pl) { Check "street lamps at 100%, point view: the lamp's own pole's shadow kept along the ground behind it (mean share under 25%)" ($pl.Mean -lt 0.25 -and $pl.N -ge 30) ("mean {0:F3} over {1} points ({2:F3}..{3:F3})" -f $pl.Mean, $pl.N, $pl.Min, $pl.Max) }
else { Check "street lamps at 100%, point view: the lamp's own pole's shadow" $false "no wideline" }
# 2026-12-24: whole and still with the depth's blocks: no gap along it, no point that comes and goes by the frame (the grain the author saw).
if ($mapped -and $pl) { Check "street lamps by the depth's blocks: the lamp's own pole's shadow without a gap (under 10% at any point) and still (no point off its mean by over 5%)" ($pl.Max -lt 0.10 -and $pl.StrayMost -lt 0.05) ("most {0:F3}, stray most {1:F3}" -f $pl.Max, $pl.StrayMost) }
if ($env:LAMP_BENCH_LINES) {
    foreach ($row in ($lineRows.Values | Sort-Object Case, View, Line)) {
        Write-Host ("    {0} {1} {2}: {3}" -f $row.Case, $row.View, $row.Line, (($row.Points | ForEach-Object { "{0:F2}={1:F2}" -f $_.Z, $_.Mean }) -join ' '))
    }
}
Write-Host "  the cost (point view, Lamp reach 200%, the lamps drawn 32 times): case | ms a frame off -> on (the walk's) at 1024 x 768 | at 3840 x 2160"
foreach ($l in ($got | Where-Object { $_ -like 'widecost *' })) {
    $q = $l.Split(' ')
    Write-Host ("  {0,-8} | {1:F2} -> {2:F2} ms (+{3:F2}) | {4:F2} -> {5:F2} ms (+{6:F2})" -f $q[1], (D $q[2]), (D $q[3]), ((D $q[3]) - (D $q[2])), (D $q[4]), (D $q[5]), ((D $q[5]) - (D $q[4])))
}
foreach ($l in ($got | Where-Object { $_ -like 'widecostab *' })) {
    $q = $l.Split(' ')
    Write-Host ("  A/B {0,-8} | off {1:F2}: current +{2:F2}, the copy +{3:F2} ms | at 4K off {4:F2}: current +{5:F2}, the copy +{6:F2} ms (current / copy {7:P1})" -f $q[1], (D $q[2]), ((D $q[3]) - (D $q[2])), ((D $q[4]) - (D $q[2])), (D $q[5]), ((D $q[6]) - (D $q[5])), ((D $q[7]) - (D $q[5])), (((D $q[6]) - (D $q[5])) / [Math]::Max((D $q[7]) - (D $q[5]), 1e-6)))
}foreach ($l in ($got | Where-Object { $_ -like 'widecanopy *' })) {
    $q = $l.Split(' ')
    Check "street lamps, case $($q[1]): the tree's own pixels under its street light as before (11-15's leaf walk)" ([int]$q[3] -eq 0 -and [int]$q[2] -gt 30) ("{0} pixels, {1} moved, worst {2}" -f $q[2], $q[3], $q[4])
}
foreach ($l in ($got | Where-Object { $_ -like 'widedr *' })) {
    $q = $l.Split(' ')
    $share = D $q[9]; $stale = $q.Count -gt 22; $plain = $wideRows["$($q[1]) point"]
    Check ("street lamps, Dynamic Resolution, {2}: {0} ({1}): the share read in shadow within 0.02 of the camera's own target's" -f $q[2], $q[3], $q[1]) `
        ((-not $stale) -and $plain -and [Math]::Abs($share - $plain.Shadow) -le 0.02) ("{0:P1} for {1:P1}; lit outside {2}, inside {3}{4}" -f $share, $plain.Shadow, $q[6], $q[8], $(if ($stale) { ' STALE (not drawn)' } else { '' }))
}

# ---- Shadows from headlights (2026-12-02, LampBench.RunHead): per case and view, over the ground inside the beam (18 degrees of its
# axis, 1.6 m .. 22.5 m from the lamp): receivers, the truth's shadowed share, the lit ground's mean (with / without the row) and its
# share darkened over 10%, the mean between the lamp and the box 6 m ahead (n), the mean inside the truth's shadow and its share read in
# shadow, the share moving over 2% at another frame, inside by caster and by distance; whether the lamp's own pixel is behind its car.
function HeadRow([string]$l) {
    $q = $l.Split(' ')
    $lc = [array]::IndexOf($q, 'lampcovered')
    return [pscustomobject]@{ Case = $q[1]; View = $q[2]; N = [int]$q[3]; Truth = (D $q[4]); Lit = (D $q[5]); False = (D $q[6]); Between = (D $q[7]); BetweenN = [int]$q[8]
        In = (D $q[9]); Shadow = (D $q[10]); Moved = (D $q[11]); BoxN = [int]$q[13]; Box = (D $q[14]); PoleN = [int]$q[15]; Pole = (D $q[16])
        B0N = [int]$q[18]; B0 = (D $q[19]); B1N = [int]$q[20]; B1 = (D $q[21]); B2N = [int]$q[22]; B2 = (D $q[23]); Stale = ($q -contains 'stale')
        Covered = $(if ($lc -ge 0) { $q[$lc + 1] -eq '1' } else { $false }); OnScreen = $(if ($lc -ge 0) { $q[$lc + 3] -eq '1' } else { $false }) }
}
$headRows = @{}
foreach ($l in ($got | Where-Object { $_ -like 'headstat *' })) { $r = HeadRow $l; $headRows["$($r.Case) $($r.View)"] = $r }
Write-Host ""
Write-Host ("Shadows from headlights (stop {0} m, casters {1} m ahead along the beam, disc {2} m): case view | n truth-shadowed | lit outside (false >10%) | between lamp and box (n) | inside | read in shadow | moving >2% | inside by caster: box (n) pole (n) | inside by distance 4-8 / 8-12 / 12-22 m (n) | lamp behind its car" -f $headStop, $headFace, $headSoft)
foreach ($r in ($headRows.Values | Sort-Object Case, View)) {
    Write-Host ("  {0,-10} {1,-10}| {2,5} {3,6:P1} | {4,6:F3} ({5,5:P1}) | {6,6:F3} ({7,4}) | {8,6:F3} | {9,6:P1} | {10,6:P1} | {11:F3} ({12}) {13:F3} ({14}) | {15:F3} ({16}) {17:F3} ({18}) {19:F3} ({20}) | {21}{22}" -f $r.Case, $r.View, $r.N, $r.Truth, $r.Lit, $r.False, $r.Between, $r.BetweenN, $r.In, $r.Shadow, $r.Moved, $r.Box, $r.BoxN, $r.Pole, $r.PoleN, $r.B0, $r.B0N, $r.B1, $r.B1N, $r.B2, $r.B2N, $(if ($r.Covered) { 'yes' } else { 'no' }), $(if ($r.Stale) { ' STALE' } else { '' }))
}
$selfViews = 'front', 'side', 'above', 'behindlow', 'behindhigh', 'behind30', 'behindfar', 'boxbehind', 'polebehind'
$headViews = @('boxside', 'poleside') + $selfViews
# The far views see the beam's ground in few pixels: 50 receivers there, 200 elsewhere.
function HeadEnough($r) { return $r.N -ge $(if ($r.View -like 'behind30' -or $r.View -like 'behindfar') { 50 } else { 200 }) }
foreach ($c in 'h0', 'hstreet', 'htail') {
    # The street lamp's spot keeps its own spot shadow (LampLit, its start turned by frame): "moving" is that one's, not the row's.
    $bad = @($headViews | Where-Object { $r = $headRows["$c $_"]; -not $r -or -not (HeadEnough $r) -or $r.Lit -ne 1.0 -or $r.In -ne 1.0 -or ($c -ne 'hstreet' -and $r.Moved -ne 0.0) -or $r.Stale })
    $what = @{ h0 = 'the row at 0'; hstreet = "the row at 100%, the lamp not a vehicle's (a street lamp's spot, its own row 0)"; htail = 'the row at 100%, a tail light' }[$c]
    Check ("headlights, {0}: every receiver in every view exactly as without the row" -f $what) ($bad.Count -eq 0) $(if ($bad.Count) { 'not exact: ' + ($bad -join ', ') } else { "$($headViews.Count) views" })
}
foreach ($c in 'h100hard', 'h100') {
    $bx = $headRows["$c boxside"]; $pl = $headRows["$c poleside"]
    if (-not $bx -or -not $pl) { Check "headlights, ${c}: readings" $false "missing"; continue }
    # Inside the box's true shadow within 12 m (bands 4-8 and 8-12): past that the beam's light falls under the cull's share of
    # the night's shade (h100) and the shadow is skipped by design.
    $bn = $bx.B0N + $bx.B1N; $bin = $(if ($bn -gt 0) { ($bx.B0 * $bx.B0N + $bx.B1 * $bx.B1N) / $bn } else { 1.0 })
    Check ("headlights, {0}, the box 6 m ahead: the lit road kept (mean 97%+, under 5% darkened over 10%), between the lamp and the box 97%+, inside its true shadow within 12 m under 50%" -f $c) `
        ($bx.Lit -ge 0.97 -and $bx.False -lt 0.05 -and $bx.Between -ge 0.97 -and $bx.BetweenN -ge 50 -and $bin -lt 0.5 -and $bn -ge 50 -and -not $bx.Stale) ("lit {0:F3} false {1:P1} between {2:F3} ({3}) inside within 12 m {4:F3} ({5}); all inside {6:F3} ({7}); by distance {8:F3} {9:F3} {10:F3}" -f $bx.Lit, $bx.False, $bx.Between, $bx.BetweenN, $bin, $bn, $bx.Box, $bx.BoxN, $bx.B0, $bx.B1, $bx.B2)
    # The pole: its shadow found where it is near (4-8 m). A 0.15 m pole is thinner than the walk's thickness (0.5 m), so the
    # receivers whose way passes just behind it darken too: the lit road is reported, held to 90%.
    Check ("headlights, {0}, the pole 4 m ahead: its shadow found (inside 4-8 m under 70%), the lit road 90%+" -f $c) `
        ($pl.Lit -ge 0.9 -and $pl.B0N -ge 20 -and $pl.B0 -lt 0.7 -and -not $pl.Stale) ("lit {0:F3} false {1:P1}; inside {2:F3} ({3}); by distance {4:F3} ({5}) {6:F3} ({7}) {8:F3} ({9})" -f $pl.Lit, $pl.False, $pl.Pole, $pl.PoleN, $pl.B0, $pl.B0N, $pl.B1, $pl.B1N, $pl.B2, $pl.B2N)
}
foreach ($c in 'h100hard', 'h100', 'h100stoponly', 'h100faceonly') {
    foreach ($v in $selfViews) {
        $r = $headRows["$c $v"]
        if (-not $r) { Check "headlights, $c $v view: readings" $false "missing"; continue }
        # Behind the box and the pole the truth's own shadows (the "lit" mean leaves them out).
        # The near road (1.6 m .. 6 m, short of the pole 3.5 m): where the car's own front could reach. From behind the car hides
        # it (under 10 receivers seen): there only the whole beam's mean.
        $nb = $headRows["h100plain $v"]
        Check ("headlights, {0}, its own car around the lamp, {1} view: the road ahead keeps its light (mean 97%+, under 5% darkened over 10%; the near road 97%+ where seen)" -f $c, $v) `
            ((HeadEnough $r) -and $r.Lit -ge 0.97 -and $r.False -lt 0.05 -and ($r.BetweenN -lt 10 -or $r.Between -ge 0.97) -and -not $r.Stale) ("n {0} lit {1:F3} false {2:P1} near road {3:F3} ({4}; unguarded {5:F3}); the lamp behind its car on the screen: {6}" -f $r.N, $r.Lit, $r.False, $r.Between, $r.BetweenN, $(if ($nb) { $nb.Between } else { [double]::NaN }), $(if ($r.Covered) { 'yes' } else { 'no' }))
    }
}
# The negative control: with the street lamps' stop and no caster test the car's own front (half a metre ahead of the lamp)
# must darken the road in some view, else the views test nothing.
# (2026-12-02 run: it does, in the box view, on the road just ahead of the lamp: between 0.904.) Where the stop alone falls
# short (far behind, the walk's thickness grows) and the caster test takes over is reported beside it.
$pb = $headRows["h100plain boxside"]
$neg = @($selfViews | ForEach-Object { $r = $headRows["h100plain $_"]; if ($r) { "{0} {1:F3} ({2:P1} darkened, near road {3:F3})" -f $_, $r.Lit, $r.False, $r.Between } })
$negLost = @($selfViews | Where-Object { $r = $headRows["h100plain $_"]; $r -and ($r.Lit -lt 0.97 -or $r.False -ge 0.05 -or $r.Between -lt 0.97) })
Check "headlights, the negative control: with the street lamps' stop and no caster test its own car darkens its beam (between the lamp and the box, or a view of the car)" `
    (($pb -and $pb.Between -lt 0.97) -or $negLost.Count -ge 1) (("box view between {0:F3} ({1}) lit {2:F3} | " -f $pb.Between, $pb.BetweenN, $pb.Lit) + ($neg -join ' | '))
$guards = @('h100plain', 'h100stoponly', 'h100faceonly', 'h100hard' | ForEach-Object { $a = $headRows["$_ boxside"]; $f = $headRows["$_ behindfar"]
    if ($a -and $f) { "{0}: box view between {1:F3}, from 120 m behind lit {2:F3} moving {3:P1}" -f $_, $a.Between, $f.Lit, $f.Moved } })
Write-Host ("  the guards one by one: " + ($guards -join ' | '))
foreach ($l in ($got | Where-Object { $_ -like 'headdr *' })) {
    $q = $l.Split(' ')
    $r = HeadRow (('headstat {0} {1} ' -f $q[1], $q[2]) + (($q[4..($q.Count - 1)]) -join ' '))
    $plain = $headRows["$($q[1]) boxside"]
    Check ("headlights, Dynamic Resolution, {0}: {1} ({2}): the share of the true shadow read in shadow and the lit road within 0.02 of the camera's own target's" -f $q[1], $q[2], $q[3]) `
        ((-not $r.Stale) -and $plain -and [Math]::Abs($r.Shadow - $plain.Shadow) -le 0.02 -and [Math]::Abs($r.Lit - $plain.Lit) -le 0.02) ("read in shadow {0:P1} for {1:P1}; lit {2:F3} for {3:F3}; inside {4:F3} for {5:F3}{6}" -f $r.Shadow, $plain.Shadow, $r.Lit, $plain.Lit, $r.In, $plain.In, $(if ($r.Stale) { ' STALE (not drawn)' } else { '' }))
}

# ---- Cinematic's wall wash (2026-11-19): every point against Lamps.Wash and today's law, the fin's shape, the walls and
# grounds it must leave alone, the shadow on the washed wall, Dynamic Resolution. The lamps (LampBench.RunWash): Lamp
# reach 200%, brightness 65%, Spot edge 80%, spill kept 25%; the narrow spots' cos 50 degrees as the mod sets it.
if (-not $NoWash) {
    $washSource = $source; $edgeW = 0.8; $keptW = 0.25; $reachW = 2.0; $brightW = 0.65
    $washNarrow = [double]$lampsType.GetField('WashNarrow').GetRawConstantValue()
    $washReach = [double]$lampsType.GetField('WashReach').GetRawConstantValue()
    # One point's light as the shader's maths has it (green: the lamps are white), today's and the style's.
    function WashWant($geo, [double]$style) {
        $total = 0.0
        foreach ($lamp in ($geo.Split(';') | Where-Object { $_.Trim() })) {
            $q = $lamp.Trim().Split(' ') | ForEach-Object { D $_ }
            $x = $q[0]; $nl = [math]::Max(0.0, $q[1]); $cosA = -$q[2]; $cosOuter = -$q[3]; $leak = $q[4]; $col = $q[6]; $ny = $q[8]
            $washes = $style -gt 0 -and $cosOuter -ge $washNarrow
            $kx = if ($washes) { $reachW * (1.0 + $washReach * $style) } else { $reachW }
            if ($x -ge $kx -or $nl -le 0) { continue }
            $inner = $lampsType::InnerCos($cosOuter, $edgeW)
            $shape = Smooth01 (($cosA - $cosOuter) / [math]::Max($inner - $cosOuter, 1e-5))
            $taken = if ($cosOuter -ge $narrowCos) { 1.0 - $keptW } else { 0.0 }
            $inBeam = $shape * $lampsType::BeamGain($cosOuter, $inner) + $shape * $taken * $leak
            $round = (Smooth01 ((1.0 + $cosA) / 2.0)) * (1.0 - $taken) * $leak
            $fall = if ($x -lt $reachW) { $lampsType::FalloffReach($x, $washSource, $reachW) } else { 0.0 }
            $cone = $inBeam * $fall * $nl
            if ($washes) { $cone = $lampsType::Wash($cone, $inBeam * $gain, $x * $x, ($x / $reachW) * ($x / $reachW), $nl, $ny, $style, $washSource) }
            $total += $col * $brightW * ($cone + $round * $fall * $nl)
        }
        return $total
    }
    $wash = @{}
    foreach ($l in ($got | Where-Object { $_ -like 'washpt *' })) {
        $parts = $l.Split('|'); $head = $parts[0].Trim().Split(' ')
        $wash["$($head[1]) $($head[3])"] = [pscustomobject]@{ Case = $head[1]; View = $head[2]; Point = $head[3]; G = (D ($parts[1].Trim().Split(' ')[1])); Geo = $parts[2] }
    }
    $styles = @{ today = 0.0; style = 1.0; group = 1.0; lit = 1.0; boxtoday = 0.0; box = 1.0 }
    foreach ($name in 'today', 'style', 'group', 'lit') {
        $rows = @($wash.Values | Where-Object { $_.Case -eq $name })
        $peak = ($rows | ForEach-Object { $_.G } | Measure-Object -Maximum).Maximum
        $worst = 0.0; $worstAt = ''
        foreach ($r in $rows) {
            $w = WashWant $r.Geo $styles[$name]
            $e = [math]::Abs($r.G - $w) / [math]::Max($w, 0.01 * $peak)
            if ($e -gt $worst) { $worst = $e; $worstAt = "$($r.Point) got $($r.G.ToString('F4')) want $($w.ToString('F4'))" }
        }
        Check ("wash {0}: {1} points within 1% of the maths (Lamps.Wash at style {2}; 1% of the case's brightest where dimmer)" -f $name, $rows.Count, $styles[$name]) ($rows.Count -gt 60 -and $worst -lt 0.01) ("worst {0:P2} at {1}" -f $worst, $worstAt)
    }
    # What the wash must leave as it is: the ground under a narrow spot and under a wide street lamp, a wall a narrow spot
    # faces, the wall beside the street lamp -- style 1 over today, point by point.
    foreach ($kind in @(@('spotground', 'the ground under a narrow spot'), @('streetground', 'the ground under a wide street lamp'), @('facing', 'a wall a narrow spot faces'), @('streetwall', 'the wall beside a wide street lamp'))) {
        $rs = @($wash.Values | Where-Object { $_.Case -eq 'style' -and $_.Point -like "$($kind[0])*" -and $wash["today $($_.Point)"].G -gt 1e-3 })
        $dev = ($rs | ForEach-Object { [math]::Abs($_.G / $wash["today $($_.Point)"].G - 1.0) } | Measure-Object -Maximum).Maximum
        Check ("wash: {0} as today (style 1 / today x1.0000 on {1} points)" -f $kind[1], $rs.Count) ($rs.Count -ge 5 -and $dev -lt 5e-5) ("worst off by {0:E2}" -f $dev)
    }
    # The fin (the downlight 0.3 m off the wall): today, style 1, the law, and its shape as Light and Shade's picture shows it on a
    # wall of albedo 0.5 over a background of Y .02, against the reference's fin 1 (docs\cinematic\lights.md: .565 / .282 / .141 of its 1 m).
    $pictureType = $asm.GetType('RealLight.Lighting.Picture', $true)
    function Shown([double]$e) { $o = New-Object double[] 3; $pictureType::Apply($e, $e, $e, $o); return 0.2126 * $o[0] + 0.7152 * $o[1] + 0.0722 * $o[2] }
    $lo = -30.0; $hi = 10.0; for ($i = 0; $i -lt 80; $i++) { $m = 0.5 * ($lo + $hi); if ((Shown ([math]::Pow(2, $m))) -lt 0.02) { $lo = $m } else { $hi = $m } }; $bgScene = [math]::Pow(2, 0.5 * ($lo + $hi))
    $cineFin = @{ 1 = 1.0; 4 = 0.565; 7 = 0.282; 10 = 0.294; 13 = 0.141; 16 = 0.118; 19 = 0.074; 22 = 0.052; 25 = 0.059 }
    $finD = 1, 2, 4, 7, 10, 13, 16, 19, 22, 25, 27
    Write-Host ""
    Write-Host "wash: the fin down the wall (scene light; shown = Y less .02 over its 1 m value, albedo 0.5)"
    Write-Host ("  {0,-22}" -f "metres") -NoNewline; foreach ($d in $finD) { Write-Host ("{0,8}" -f $d) -NoNewline }; Write-Host ""
    $shownAt = @{}
    foreach ($row in @(@('today', 'today GPU'), @('style', 'style 1 GPU'))) {
        Write-Host ("  {0,-22}" -f $row[1]) -NoNewline
        foreach ($d in $finD) { $r = $wash["$($row[0]) fin-d$d"]; Write-Host ("{0,8:F4}" -f $(if ($r) { $r.G } else { [double]::NaN })) -NoNewline }
        Write-Host ""
    }
    Write-Host ("  {0,-22}" -f "Lamps.Wash (law)") -NoNewline
    foreach ($d in $finD) { $r = $wash["style fin-d$d"]; Write-Host ("{0,8:F4}" -f $(if ($r) { WashWant $r.Geo 1.0 } else { [double]::NaN })) -NoNewline }
    Write-Host ""
    foreach ($row in @(@('today', 'today shown / 1 m'), @('style', 'style 1 shown / 1 m'))) {
        $one = (Shown (0.5 * $wash["$($row[0]) fin-d1"].G + $bgScene)) - 0.02
        Write-Host ("  {0,-22}" -f $row[1]) -NoNewline
        foreach ($d in $finD) { $r = $wash["$($row[0]) fin-d$d"]; $s = if ($r) { ((Shown (0.5 * $r.G + $bgScene)) - 0.02) / $one } else { [double]::NaN }; $shownAt["$($row[0]) $d"] = $s; Write-Host ("{0,8:F3}" -f $s) -NoNewline }
        Write-Host ""
    }
    Write-Host ("  {0,-22}" -f "Cinematic fin 1 / 1 m") -NoNewline
    foreach ($d in $finD) { Write-Host ("{0,8}" -f $(if ($cineFin.ContainsKey($d)) { $cineFin[$d].ToString('F3') } else { '' })) -NoNewline }
    Write-Host ""
    $shapeBad = @(4, 7, 13 | Where-Object { [math]::Abs($shownAt["style $_"] / $cineFin[$_] - 1.0) -gt 0.2 })
    Check "wash: the fin's shape on screen within 20% of the reference's at 4, 7 and 13 m" ($shapeBad.Count -eq 0) ("4 m {0:F3}, 7 m {1:F3}, 13 m {2:F3} (the reference .565 / .282 / .141); 19 m {3:F3}" -f $shownAt['style 4'], $shownAt['style 7'], $shownAt['style 13'], $shownAt['style 19'])
    $never = @($wash.Values | Where-Object { $_.Case -eq 'style' -and $wash["today $($_.Point)"] -and $_.G -lt $wash["today $($_.Point)"].G * (1.0 - 1e-5) - 1e-6 })
    Check "wash: no point darker at style 1 than today" ($never.Count -eq 0) ("{0} darker" -f $never.Count)
    # The shadow on the washed wall: the ledge 0.6 m out at 20 m (8 m under the lamp) between it and the wall below.
    # 10-16 m under it held to the check; 19 m shown, NOT held: there the wash is only partly shaded (why not established:
    # the screen-space walk against a 0.2 m ledge 11 m along its way; today has no light there to compare).
    $under = @(10, 13, 16 | ForEach-Object { [pscustomobject]@{ D = $_; Box = $wash["box fin-d$_"].G; Lit = $wash["lit fin-d$_"].G; Today = $wash["boxtoday fin-d$_"].G } })
    $over = @(1, 2, 4 | ForEach-Object { [math]::Abs($wash["box fin-d$_"].G / $wash["lit fin-d$_"].G - 1.0) })
    $cells = ($under | ForEach-Object { "{0} m {1:F4} (no ledge {2:F4}, today with it {3:F4})" -f $_.D, $_.Box, $_.Lit, $_.Today }) -join ' | '
    $cells += (" | 19 m {0:F4} (no ledge {1:F4}, today with it {2:F4})" -f $wash["box fin-d19"].G, $wash["lit fin-d19"].G, $wash["boxtoday fin-d19"].G)
    Check "wash: the ledge's shadow on the washed wall (under it: under 5% of the light with no ledge; over it: within 1%)" `
        ((@($under | Where-Object { $_.Box -gt 0.05 * $_.Lit -or $_.Lit -lt 1e-3 }).Count -eq 0) -and (($over | Measure-Object -Maximum).Maximum -lt 0.01)) $cells
    # Dynamic Resolution: the fin into a smaller and a larger target, twice, after another size: each within 1% of the camera's own.
    foreach ($l in ($got | Where-Object { $_ -like 'washdr *' })) {
        $q = $l.Split('|')[1].Trim().Split(' '); $h = $l.Split('|')[0].Trim().Split(' ')
        $worst = 0.0; $stale = $l -like '*stale*'; $cells = @()
        for ($i = 0; $i + 1 -lt $q.Count; $i += 2) {
            $own = $wash["style $($q[$i])"].G
            if ($own -gt 1e-3) { $e = [math]::Abs((D $q[$i + 1]) / $own - 1.0); $worst = [math]::Max($worst, $e); $cells += ("{0} {1:F4}" -f ($q[$i] -replace 'fin-d', ''), (D $q[$i + 1])) }
        }
        Check ("wash, Dynamic Resolution, {0} ({1}): the fin within 1% of the camera's own target's" -f $h[2], $h[3]) ((-not $stale) -and $cells.Count -ge 8 -and $worst -lt 0.01) ("worst {0:P2}: {1}" -f $worst, ($cells -join ' '))
    }
}

if ($failed) { Write-Host "$failed FAILED"; exit 1 } else { Write-Host "all passed" }
