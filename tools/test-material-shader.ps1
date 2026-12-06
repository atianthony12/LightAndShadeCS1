# Real materials (RealLight/Materials, step 8) against the mod's CPU model (Lighting\Materials.cs), in
# numbers (no pictures): drawn by Unity 5.6 as MaterialLayer.cs draws it -- after the final pass of a
# legacy deferred HDR camera with Light and Shade's lighting pass and shadow collector, the sun's shadow
# mask copied at LightEvent.AfterScreenspaceMask (UnityProject\Assets\Editor\MaterialShaderTest.cs).
# Each point's colour with the layer against Materials.Layer from what the shader read there; what it
# read against the scene (the position, the normal, the sky, the shadow); the sky, strength 0 and the
# alpha left alone. Then the model itself: Karis's DFG fit against the integral of its own sun lobe
# (the two halves of one BRDF). Run after build-bundle.ps1 and a DLL build:
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-material-shader.ps1

param(
    [string]$Dll = (Join-Path $PSScriptRoot "..\RealLight\bin\Debug\LightAndShade.dll"),
    [string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe"
)
. (Join-Path $PSScriptRoot "unity-api.ps1")

$managed = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
$project = Join-Path $PSScriptRoot "..\UnityProject"
[void][System.Reflection.Assembly]::LoadFrom("$managed\UnityEngine.dll")
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Dll))
$mat = $asm.GetType('RealLight.Lighting.Materials', $true)
$rgbType = $asm.GetType('RealLight.Lighting.Rgb', $true)
$inv = [System.Globalization.CultureInfo]::InvariantCulture
function D([string]$s) { return [double]::Parse($s, $inv) }
function Rgb([double]$r, [double]$g, [double]$b) { return [Activator]::CreateInstance($rgbType, [object[]]@($r, $g, $b)) }
function Vec($q, [int]$at) { return , ([double[]]@((D $q[$at]), (D $q[$at + 1]), (D $q[$at + 2]))) }
function Len([double[]]$a) { return [Math]::Sqrt($a[0] * $a[0] + $a[1] * $a[1] + $a[2] * $a[2]) }

$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}

# ---- The model: the sun's lobe integrated over the sky = the DFG fit the sky's reflection uses ----
# Int D Vis F n.l dw over every light direction is what the lobe reflects of a uniform sky (the
# directional albedo); Karis's fit is of the same split-sum term (with UE4's separable Smith-Schlick
# G, not the height-correlated one): the two halves of the layer should agree. Integrated by GGX
# importance sampling of the half vector (Karis 2013's IntegrateBRDF): weight Vis F n.l 4 v.h / n.h.
$table = New-Object System.Collections.Generic.List[string]
$worst = 0.0; $worstAt = ''
foreach ($r in @(0.4, 0.5, 0.7, 0.9, 1.0)) {
    $alpha = $mat::Alpha($r)
    foreach ($nv in @(1.0, 0.5, 0.2, 0.1, 0.05)) {
        $sv = [Math]::Sqrt(1 - $nv * $nv)
        $sum = 0.0; $count = 4096
        for ($i = 0; $i -lt $count; $i++) {
            # Hammersley: i / N and the radical inverse of i.
            $u = ($i + 0.5) / $count; $bits = $i; $rad = 0.0; $f = 0.5
            while ($bits -gt 0) { if ($bits -band 1) { $rad += $f }; $bits = $bits -shr 1; $f *= 0.5 }
            $phi = 2 * [Math]::PI * $rad
            $ch = [Math]::Sqrt((1 - $u) / (1 + ($alpha * $alpha - 1) * $u)); $sh = [Math]::Sqrt(1 - $ch * $ch)
            $hx = $sh * [Math]::Cos($phi); $hy = $ch; $hz = $sh * [Math]::Sin($phi)
            $vh = $sv * $hx + $nv * $hy
            $ly = 2 * $vh * $hy - $nv
            if ($ly -le 0 -or $vh -le 0) { continue }
            $sum += $mat::Visibility($ly, $nv, $alpha) * $mat::Fresnel($vh) * $ly * 4 * $vh / $ch
        }
        $integral = $sum / $count
        $fit = $mat::Albedo($mat::AlbedoTable($r), $nv)
        $off = [Math]::Abs($integral - $fit)
        $table.Add(("{0,4:P0} n.v {1,4}: 4096 samples {2:F4}, the table {3:F4}" -f $r, $nv, $integral, $fit))
        if ($off -gt $worst) { $worst = $off; $worstAt = ("roughness {0}, n.v {1}: 4096 samples {2:F4}, the table {3:F4}" -f $r, $nv, $integral, $fit) }
    }
}
Check "model: the albedo table (1024 samples an entry, interpolated) is its lobe's integral" ($worst -lt 0.003) ("worst {0:F4} at {1}" -f $worst, $worstAt)
$table | ForEach-Object { Write-Host "        $_" }

# The same integral another way: a plain grid over the light's directions (no importance sampling;
# fine for a rough lobe), (1/pi) Int pi D Vis F n.l dw = what Materials.Sun gives summed over the sky.
$worst = 0.0; $worstAt = ''
foreach ($r in @(0.7, 1.0)) {
    $t = $mat::AlbedoTable($r)
    foreach ($nv in @(1.0, 0.5, 0.2)) {
        $n = [double[]]@(0.0, 1.0, 0.0); $v = [double[]]@(([Math]::Sqrt(1 - $nv * $nv)), $nv, 0.0)
        $sum = 0.0; $steps = 160
        for ($i = 0; $i -lt $steps; $i++) {
            $ct = ($i + 0.5) / $steps; $st = [Math]::Sqrt(1 - $ct * $ct)
            for ($j = 0; $j -lt $steps; $j++) {
                $ph = 2 * [Math]::PI * ($j + 0.5) / $steps
                $sum += $mat::Sun($n, $v, [double[]]@(($st * [Math]::Cos($ph)), $ct, ($st * [Math]::Sin($ph))), $r)
            }
        }
        $grid = $sum * (2 * [Math]::PI / ($steps * $steps)) / [Math]::PI
        $off = [Math]::Abs($grid - $mat::Albedo($t, $nv))
        if ($off -gt $worst) { $worst = $off; $worstAt = ("roughness {0}, n.v {1}: grid {2:F4}, table {3:F4}" -f $r, $nv, $grid, $mat::Albedo($t, $nv)) }
    }
}
Check "model: the sun's highlight summed over the whole sky reflects what the table says (one BRDF, two halves)" ($worst -lt 0.003) ("worst {0:F4} at {1}" -f $worst, $worstAt)

$t7 = $mat::AlbedoTable(0.7)
$a = $mat::Albedo($t7, 1.0); $g = $mat::Albedo($t7, 0.1)
Check "model: at 70% the layer reflects a few percent square on, more at grazing" (($a -gt 0.015) -and ($a -lt 0.05) -and ($g -gt $a)) ("{0:P1} square on, {1:P1} at n.v 0.1" -f $a, $g)
$tables = @{ 0.7 = $t7; 0.4 = $mat::AlbedoTable(0.4) }
$lines = New-Object System.Collections.Generic.List[string]
foreach ($k in $tables.Keys) { $lines.Add("albedo " + $k.ToString("R", $inv) + " " + (($tables[$k] | ForEach-Object { $_.ToString("R", $inv) }) -join ' ')) }
[System.IO.File]::WriteAllLines((Join-Path $project "material-test-input.txt"), $lines)
Check "model: a shadow strength of 0.8 lets 20% into the mask; the highlight takes none of it" (([Math]::Abs($mat::Unshadow(0.2, 0.2)) -lt 1e-9) -and ([Math]::Abs($mat::Unshadow(1.0, 0.2) - 1.0) -lt 1e-9)) "Unshadow(0.2) = 0, Unshadow(1) = 1"

# ---- The shader in Unity 5.6 ----
$out = Join-Path $project "material-test-output.txt"
if (Test-Path $out) { Remove-Item $out -Force }
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "MaterialShaderTest.Run",
    "-logFile", "`"$(Join-Path $project 'material-test.log')`"")
Test-UnityApi (Join-Path $project 'material-test.log')
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\material-test.log"; exit 1 }
$got = Get-Content $out
$got | Where-Object { $_ -like "EXCEPTION*" -or $_ -like "shader*" } | ForEach-Object { Write-Host $_ }
if ($got | Where-Object { $_ -like "EXCEPTION*" }) { $failed++ }

$in = ($got | Where-Object { $_ -like "input *" }).Split('|')
$sunQ = $in[0].Trim().Split(' '); $sun = Rgb (D $sunQ[2]) (D $sunQ[3]) (D $sunQ[4]); $leak = D $sunQ[5]
$towardQ = $in[1].Trim().Split(' '); $l = Vec $towardQ 1
$ungainQ = $in[2].Trim().Split(' '); $ungain = Vec $ungainQ 1
$cityQ = $in[3].Trim().Split(' '); $city = Rgb (D $cityQ[1]) (D $cityQ[2]) (D $cityQ[3])
$cubeQ = $in[4].Trim().Split(' '); $cubeLin = Vec $cubeQ 1
$open = D ($in[5].Trim().Split(' ')[1])

$roughness = 0.0; $strength = 0.0; $view = ''; $cam = $null
$worstColour = 0.0; $worstColourAt = ''; $points = 0; $skyOk = $true; $zeroOk = $true; $alphaOk = $true
$worstPos = 0.0; $worstPosAt = ''; $worstN = 0.0; $worstNAt = ''; $worstEnv = 0.0; $worstNv = 0.0; $openOk = $true
$maskShadow = @(); $maskSun = @(); $glints = @()
foreach ($line in $got) {
    $q = $line.Split(' ')
    if ($line -like "case *") { $roughness = D $q[2]; $strength = D $q[4]; continue }
    if ($line -like "view *") { $view = $q[1]; $cam = Vec $q 2; continue }
    if ($line -like "sky *") {
        $parts = $line.Split('|'); $b = $parts[1].Trim().Split(' '); $f = $parts[2].Trim().Split(' ')
        foreach ($k in 1..4) { if ([Math]::Abs((D $b[$k]) - (D $f[$k])) -gt 1e-6) { $skyOk = $false } }
        continue
    }
    if ($line -notlike "point *") { continue }
    $parts = $line.Split('|')
    $head = $parts[0].Trim().Split(' ')
    $name = $head[2]
    if ($name -like "*-HIDDEN") { Write-Host "FAIL  $view $name is hidden from its camera"; $failed++; continue }
    $at = Vec $head 4; $trueN = Vec $head 8
    $before = $parts[1].Trim().Split(' '); $after = $parts[2].Trim().Split(' ')
    $d1 = $parts[3].Trim().Split(' '); $d2 = $parts[4].Trim().Split(' '); $d3 = $parts[5].Trim().Split(' '); $d4 = $parts[6].Trim().Split(' ')
    $mask = D $d1[1]; $openRead = D $d1[2]; $nvRead = D $d1[3]
    $wpos = [double[]]@(((D $d2[1]) * 1000), ((D $d2[2]) * 1000), ((D $d2[3]) * 1000))
    $env = Rgb (D $d3[1]) (D $d3[2]) (D $d3[3])
    $n = $mat::Normalize((Vec $d4 1))
    $v = $mat::Normalize([double[]]@(($cam[0] - $wpos[0]), ($cam[1] - $wpos[1]), ($cam[2] - $wpos[2])))
    $points++

    # What the shader read, against the scene.
    # Off the point's own plane (along it, the pixel's footprint: a metre at grazing).
    $dist = Len ([double[]]@(($at[0] - $cam[0]), ($at[1] - $cam[1]), ($at[2] - $cam[2])))
    $posOff = [Math]::Abs($mat::Dot([double[]]@(($wpos[0] - $at[0]), ($wpos[1] - $at[1]), ($wpos[2] - $at[2])), $trueN)) / $dist
    $along = Len ([double[]]@(($wpos[0] - $at[0]), ($wpos[1] - $at[1]), ($wpos[2] - $at[2])))
    if ($along -gt 3.0) { $posOff = [Math]::Max($posOff, 1.0) }
    if ($posOff -gt $worstPos) { $worstPos = $posOff; $worstPosAt = "$view $name" }
    $nOff = Len ([double[]]@(($n[0] - $trueN[0]), ($n[1] - $trueN[1]), ($n[2] - $trueN[2])))
    if ($nOff -gt $worstN) { $worstN = $nOff; $worstNAt = "$view $name" }
    foreach ($k in 0..2) {
        $want = $cubeLin[$k] * $ungain[$k]; $have = @($env.R, $env.G, $env.B)[$k]
        $worstEnv = [Math]::Max($worstEnv, [Math]::Abs($have / $want - 1))
    }
    $worstNv = [Math]::Max($worstNv, [Math]::Abs($nvRead - [Math]::Max($mat::Dot($n, $v), 1e-4)))
    if ([Math]::Abs($openRead - $open) -gt 0.002) { $openOk = $false }
    if ($roughness -eq 0.7 -and $strength -eq 1) {
        if ($name -eq "ground-shadow") { $maskShadow += $mask }
        if ($name -in @("ground-sun", "box-east", "box-top", "slab", "ground-far", "ground-mid", "ground-near")) { $maskSun += $mask }
    }

    # The colour, against Materials.Layer from the same inputs.
    $layerArgs = [object[]]@($n, $v, $l, $sun, $mask, $leak, $openRead, $env, $city, $roughness, $tables[$roughness], $strength, $null, 0.0)
    [void]$mat.GetMethod('Layer').Invoke($null, $layerArgs)
    $add = $layerArgs[12]; $keep = [double]$layerArgs[13]
    $want = @(((D $before[1]) * $keep + $add.R), ((D $before[2]) * $keep + $add.G), ((D $before[3]) * $keep + $add.B))
    foreach ($k in 0..2) {
        $have = D $after[$k + 1]
        $off = [Math]::Abs($have - $want[$k]) / [Math]::Max($want[$k], 0.01)
        if ($off -gt $worstColour) { $worstColour = $off; $worstColourAt = ("{0} {1} roughness {2} strength {3}: shader {4:F5}, model {5:F5}" -f $view, $name, $roughness, $strength, $have, $want[$k]) }
    }
    if ($strength -eq 0) { foreach ($k in 1..3) { if ([Math]::Abs((D $before[$k]) - (D $after[$k])) -gt 1e-6) { $zeroOk = $false } } }
    if ([Math]::Abs((D $after[4]) - (D $before[4])) -gt 1e-6) { $alphaOk = $false }
    if ($strength -eq 1 -and $view -eq "toward-sun") {
        $glints += ("{0} at {1:P0}: x{2:F2} ({3:F3} -> {4:F3})" -f $name, $roughness, ((D $after[2]) / [Math]::Max((D $before[2]), 1e-6)), (D $before[2]), (D $after[2]))
    }
}

Check "shader: every point's colour is Materials.Layer of what the shader read (2 views, 2 roughnesses, strength 1 and 0)" ($worstColour -lt 0.005) ("{0} points, worst {1:P2} at {2}" -f $points, $worstColour, $worstColourAt)
Check "  the world position rebuilt from the depth after the final pass (on the point's plane, within 3 m of it)" ($worstPos -lt 0.001) ("worst {0:P3} of the distance off the plane at {1}" -f $worstPos, $worstPosAt)
Check "  the normal read from the normals buffer after the final pass" ($worstN -lt 0.012) ("worst {0:F4} at {1}" -f $worstN, $worstNAt)
Check "  the sky read from the cube at its mip x the gain divided out" ($worstEnv -lt 0.002) ("worst {0:P2}" -f $worstEnv)
Check "  n.v and the shade by pixel's open share as set" (($worstNv -lt 1e-4) -and $openOk) ("n.v worst {0:E1}, open share {1}" -f $worstNv, $open)
$ms = ($maskShadow | Measure-Object -Average).Average; $mu = ($maskSun | Measure-Object -Minimum).Minimum
Check "  the sun's shadow mask copied at AfterScreenspaceMask: 1 - strength in the box's shadow, lit in the sun" (([Math]::Abs($ms - $leak) -lt 0.02) -and ($mu -gt 0.85)) ("shadow {0:F3} (1 - strength {1:F2}), sunlit at least {2:F3}" -f $ms, $leak, $mu)
Check "the sky's pixels are left as they were" $skyOk "$skyOk"
Check "strength 0 leaves every pixel as it was (the blend's identity)" $zeroOk "$zeroOk"
Check "the alpha is left as it was (the sky's coverage map reads it)" $alphaOk "$alphaOk"

# The order after the final pass: a buffer copying the picture there, added before the layer, copies it
# without the layer; with the layer put first (MaterialLayer.KeepFirst) the copy is the picture.
function OrderLine([string]$run) {
    $line = $got | Where-Object { $_ -like "order $run *" }
    if (-not $line) { return $null }
    $parts = $line.Split('|'); $head = $parts[0].Trim().Split(' ')
    $c = $parts[1].Trim().Split(' '); $p = $parts[2].Trim().Split(' ')
    $off = 0.0
    foreach ($k in 1..3) { $off = [Math]::Max($off, [Math]::Abs((D $c[$k]) - (D $p[$k])) / [Math]::Max((D $p[$k]), 0.01)) }
    return @{ Names = $head[2]; Off = $off }
}
$added = OrderLine "added"; $moved = OrderLine "moved"
$offLine = $got | Where-Object { $_ -like "order off *" }
$orderOk = $added -and $moved -and ($added.Names -eq 'copy_of_the_picture,layer') -and ($added.Off -gt 0.01) -and
    ($moved.Names -eq 'layer,copy_of_the_picture') -and ($moved.Off -lt 1e-4) -and ($offLine -eq 'order off 0')
Check "the layer put first after the final pass: a copy taken there has it in (Real Glass's pixel under the pane)" $orderOk `
    ("added after the copy: {0}, the copy off the picture by {1:P1}; put first: {2}, off by {3:P3}; all taken off: {4}" -f `
        $added.Names, $added.Off, $moved.Names, $moved.Off, $offLine)

# Metal and lacquer: what the surface is, against the same patch as a plain dielectric.
function KindRow($n) {
    $line = $got | Where-Object { $_ -like "kind $n *" }
    $row = @{}
    foreach ($part in ($line -split "\| ")[1..4]) {
        $bits = @($part.Trim() -split "[ ,()]+" | Where-Object { $_ -ne "" })
        $row[$bits[0]] = @([double]::Parse($bits[1], [Globalization.CultureInfo]::InvariantCulture), [double]::Parse($bits[2], [Globalization.CultureInfo]::InvariantCulture), [double]::Parse($bits[3], [Globalization.CultureInfo]::InvariantCulture))
    }
    return $row
}
$kRed = KindRow 0; $kBlue = KindRow 1
# The light cancels between the two paints: metal's red over blue differs by what the paints' colours do.
function Rb($c) { return $c[0] / $c[2] }
function Lin($g) { return [math]::Pow(($g + 0.055) / 1.055, 2.4) }
$paints = (Lin 0.75) / (Lin 0.15) / ((Lin 0.15) / (Lin 0.7))
$metalShift = (Rb $kRed.metal) / (Rb $kBlue.metal)
$dielShift = (Rb $kRed.dielectric) / (Rb $kBlue.dielectric)
Check "metal keeps the surface's colour in what it reflects, a dielectric adds the sky's" ([math]::Abs([math]::Log($metalShift / $paints)) -lt 0.5 -and $dielShift -lt 0.3 * $metalShift) ("paints {0:F0}, metal {1:F0}, dielectric {2:F0}" -f $paints, $metalShift, $dielShift)
$sum = { param($c) $c[0] + $c[1] + $c[2] }
Check "metal is not the dielectric" ([math]::Abs((& $sum $kRed.metal) / (& $sum $kRed.dielectric) - 1) -gt 0.02) ("{0:F4} against {1:F4}" -f (& $sum $kRed.metal), (& $sum $kRed.dielectric))
$gainRed = $kRed.lacquer[0] - $kRed.dielectric[0]; $gainBlue = $kBlue.lacquer[0] - $kBlue.dielectric[0]
Check "lacquer adds a broad lobe in the paint's colour" ($gainRed -gt 0 -and $gainRed -gt 1.5 * $gainBlue) ("red channel + {0:F4} on red paint, + {1:F4} on blue" -f $gainRed, $gainBlue)

# ---- The back-scatter lobe DOWN-SUN on the material by pixel (2026-12-03, Shine.Back) ----
# Every line above ran with _RLGlintBack 0. Here a patch seen with the sun behind the camera (v = l), as a dielectric and as
# bare metal, the lobe off and on (rho 0.04, alpha 0.25): the dielectric adds the sun x Back x the shadow; the metal's light
# (what it reflects over what it received) rises by the sun's luminance x Back -- at rho, NOT x its F0 of 1 (x25).
$shineT = $asm.GetType('RealLight.Lighting.Shine', $true)
$bcHead = $got | Where-Object { $_ -like "backcase eye *" }
if (-not $bcHead) { Write-Host "FAIL  no back-scatter lines in the output"; $failed++ }
else {
    $hp = $bcHead -split ' \| '; $hq = $hp[0] -split ' '; $eyeB = Vec $hq 2; $atB = Vec $hq 6
    $bq = $hp[1] -split ' '; $rhoB = D $bq[1]; $alphaB = D $bq[2]
    $sq = $hp[2] -split ' '; $sunW = [double[]]@((D $sq[1]), (D $sq[2]), (D $sq[3]))
    $lumW = 0.2126 * $sunW[0] + 0.7152 * $sunW[1] + 0.0722 * $sunW[2]
    $nB = [double[]]@(0.0, 1.0, 0.0)
    $vB = $mat::Normalize([double[]]@(($eyeB[0] - $atB[0]), ($eyeB[1] - $atB[1]), ($eyeB[2] - $atB[2])))
    $backB = $shineT::Back($nB, $vB, $l, $rhoB, $alphaB)
    $bcRows = @{}
    foreach ($line in ($got | Where-Object { $_ -like "backcase dielectric *" -or $_ -like "backcase metal *" })) {
        $parts = $line -split ' \| '; $h = $parts[0] -split ' '
        $row = @{ Channel = (D $h[3]) }
        foreach ($p in $parts[1..($parts.Length - 1)]) { $x = $p -split ' '; $row[$x[0]] = [double[]]@((D $x[1]), (D $x[2]), (D $x[3])) }
        $bcRows[$h[1]] = $row
    }
    $di = $bcRows['dielectric']; $me = $bcRows['metal']
    $litD = $mat::Unshadow($di['mask'][0], $leak); $litM = $mat::Unshadow($me['mask'][0], $leak)
    $worstD = 0.0; $dText = @()
    for ($c = 0; $c -lt 3; $c++) {
        $want = $sunW[$c] * $backB * $litD; $have = $di['on'][$c] - $di['off'][$c]
        $worstD = [Math]::Max($worstD, [Math]::Abs($have - $want) / $want); $dText += ("{0:F4} for {1:F4}" -f $have, $want)
    }
    Check "back lobe down-sun: a dielectric of the material by pixel adds the sun x Shine.Back x the shadow (on - off)" (($worstD -lt 0.03) -and ($backB -gt 0.1) -and ($litD -gt 0.9)) ("{0} (Back {1:F4}, lit {2:F3}, n.v read {3:F4} for {4:F4}); worst {5:P2}" -f ($dText -join ', '), $backB, $litD, $di['mask'][2], $mat::Dot($nB, $vB), $worstD)
    # The metal: on / off = (lum(reflected) + lum(sun) (L1 + Back) lit) / (lum(reflected) + lum(sun) L1 lit), L1 its own GGX
    # lobe at F0 1 and the roughness the shader decodes from the 8-bit channel (flat: no geometric term).
    $chan = [Math]::Round($me.Channel * 255.0) / 255.0; $xm = 1.0 - $chan; $kindM = [Math]::Floor([Math]::Min($xm, 0.4999) * 6.0)
    $ownM = 1.0 - 0.9 * [Math]::Min([Math]::Max(($xm - $kindM / 6.0) / 0.16, 0.0), 1.0); $alphaM = $ownM * $ownM
    $hB = $mat::Normalize([double[]]@(($l[0] + $vB[0]), ($l[1] + $vB[1]), ($l[2] + $vB[2])))
    $nlB = $mat::Dot($nB, $l); $nvB = [Math]::Max($mat::Dot($nB, $vB), 1e-4)
    $l1 = [Math]::PI * $mat::Distribution([Math]::Max($mat::Dot($nB, $hB), 0.0), $alphaM) * $mat::Visibility($nlB, $nvB, $alphaM) * $nlB
    $refl = $me['reflected']; $lumR = 0.2126 * $refl[0] + 0.7152 * $refl[1] + 0.0722 * $refl[2]
    $wantM = ($lumR + $lumW * ($l1 + $backB) * $litM) / ($lumR + $lumW * $l1 * $litM)
    $x25 = ($lumR + $lumW * ($l1 + 25.0 * $backB) * $litM) / ($lumR + $lumW * $l1 * $litM)
    $worstM = 0.0; $mText = @()
    for ($c = 0; $c -lt 3; $c++) {
        $have = $me['on'][$c] / $me['off'][$c]
        $worstM = [Math]::Max($worstM, [Math]::Abs(($have - 1.0) - ($wantM - 1.0)) / ($wantM - 1.0)); $mText += ("x{0:F4}" -f $have)
    }
    Check "back lobe down-sun: bare metal takes it at rho (on / off = the model's), not x its F0 of 1" (($worstM -lt 0.03) -and ($kindM -eq 1)) ("{0} for x{1:F4} (x25 would be x{2:F3}); its own lobe {3:E2} at alpha {4:F4}, reflected lum {5:F4}, lit {6:F3}; worst {7:P2} of the rise" -f ($mText -join ' '), $wantM, $x25, $l1, $alphaM, $lumR, $litM, $worstM)
}

Write-Host ""
Write-Host "the ground low toward the sun (20 deg up), green with / without:"
$glints | ForEach-Object { Write-Host "  $_" }

# ---- Screen-space reflections (2026-12-02, the row MaterialScreenReflections) ----
# The cases above ran with the row at 0 (the trace's uniform zeroed): every check there is the program as before. These
# lines are the row at 100% against a history made as IndirectLight makes it (MaterialShaderTest.Ssr): a smooth wall
# reflecting a bright box, its sky, a cylinder's scan across the fades, the history not valid, the TAA's frame turned,
# 20 frames fed back, and Dynamic Resolution's renders (tools\test-dr-camera.ps1's way).
Write-Host ""
$shaderText = Get-Content (Join-Path $project "Assets\RealLight\Materials.shader") -Raw
function ShaderDefine([string]$name) {
    $m = [regex]::Match($shaderText, "#define\s+$name\s+([-0-9.]+)")
    if (-not $m.Success) { return [double]::NaN }
    return D $m.Groups[1].Value
}
$pairs = @(@('TRACE_MOST_STEPS', $mat::TraceSteps), @('TRACE_STEP_PIXELS', $mat::TraceStepPixels), @('TRACE_LINES', $mat::TraceLines),
    @('TRACE_SHARP', $mat::TraceSharp), @('TRACE_NONE', $mat::TraceNone), @('TRACE_EDGE', $mat::TraceEdge),
    @('TRACE_TOWARD_FROM', $mat::TraceTowardFrom), @('TRACE_TOWARD_FULL', $mat::TraceTowardFull), @('TRACE_FACE', $mat::TraceFace),
    @('TRACE_END', $mat::TraceEnd), @('TRACE_MOST_TAP', $mat::TraceMostTap))
$off = @($pairs | Where-Object { [Math]::Abs((ShaderDefine $_[0]) - [double]$_[1]) -gt 1e-9 } | ForEach-Object { "$($_[0]) $(ShaderDefine $_[0]) vs $($_[1])" })
Check "ssr: the shader's TRACE_* defines are Materials.Trace*" ($off.Count -eq 0) $(if ($off.Count -eq 0) { "$($pairs.Count) agree" } else { $off -join '; ' })

function Cols([string]$part) { return , ([double[]]@($part.Trim().Split(' ') | Select-Object -Skip 1 | ForEach-Object { D $_ })) }
function Lum3([double[]]$c) { return 0.2126 * $c[0] + 0.7152 * $c[1] + 0.0722 * $c[2] }
function RelOff([double[]]$a, [double[]]$b) {
    $m = 0.0
    foreach ($k in 0..2) { $m = [Math]::Max($m, [Math]::Abs($a[$k] - $b[$k]) / [Math]::Max([Math]::Abs($b[$k]), 0.01)) }
    return $m
}

$layerLine = $got | Where-Object { $_ -like "ssr layer-in-history *" }
if (-not $layerLine) { Write-Host "FAIL  ssr: no SSR lines in the output"; $failed++ }
else {
    $lp = $layerLine.Split('|'); $with = Cols $lp[1]; $without = Cols $lp[2]; $pic = Cols $lp[3]
    Check "ssr: the history holds the picture with the layer in it (both after the final pass, the layer first)" `
        (((RelOff $with $pic) -lt 0.02) -and ((Lum3 $without) -lt 0.8 * (Lum3 $with))) `
        ("history {0:F4}, picture {1:F4}, history without the layer {2:F4} (luminance)" -f (Lum3 $with), (Lum3 $pic), (Lum3 $without))

    $table2 = New-Object System.Collections.Generic.List[string]
    $sameSky = $true; $mirrorOk = $true; $weightOk = $true; $fadeOk = $true; $linearOk = $true; $metalOk = $true
    $worstHit = 0.0; $worstW = 0.0; $worstSure = 0.0
    foreach ($line in ($got | Where-Object { $_ -like "ssr point *" })) {
        $p = $line.Split('|'); $h = $p[0].Trim().Split(' ')
        $kind = [int]$h[2]; $rr = D $h[3]; $where = $h[4]
        $b0 = Cols $p[1]; $b1 = Cols $p[2]; $r0 = Cols $p[3]; $r1 = Cols $p[4]; $w = Cols $p[5]; $info = Cols $p[6]; $hist = Cols $p[7]
        $g = $p[8].Trim().Split(' ')
        $kindName = @('dielectric', 'metal', 'lacquer')[$kind]
        if ($where -eq 'sky' -or $g[1] -eq 'none') {
            # The ray meets nothing: today's value, to the bit.
            if (($p[1].Trim().Substring(3) -ne $p[2].Trim().Substring(3)) -or $w[0] -ne 0) { $sameSky = $false }
            if ($rr -eq 0.15) { $table2.Add(("{0,-10} {1:F2} sky      ray meets nothing: w {2}, b1 = b0 to the bit: {3}" -f $kindName, $rr, $w[0], ($p[1].Trim().Substring(3) -eq $p[2].Trim().Substring(3)))) }
            continue
        }
        # How sure, by the CPU: the hit's facing, the screen's border, the way's end, the ray's way ahead (Materials.Trace*).
        $cpuSure = $mat::TraceFacing((D $g[2])) * $mat::TraceBorder((D $g[3]), (D $g[4])) * $mat::TraceAlong((D $g[5])) * $mat::TraceAway((D $g[6]))
        # The weight: the row (1) x the share by the roughness the shader decoded (w.b) x how sure (w.g, the CPU's x the
        # share of the footprint's taps that showed the surface).
        $cpuW = $mat::TraceShare($w[2]) * $w[1]
        $worstW = [Math]::Max($worstW, [Math]::Abs($w[0] - $cpuW))
        if ($w[1] -gt $cpuSure + 0.01) { $weightOk = $false }
        if ($rr -eq 0.15) {
            $worstSure = [Math]::Max($worstSure, [Math]::Abs($w[1] - $cpuSure))
            # What is reflected: Materials.Traced(today's, the history where the CPU's ray meets the box, the weight).
            $want = $mat::Traced((Rgb $r0[0] $r0[1] $r0[2]), (Rgb $hist[0] $hist[1] $hist[2]), $w[0])
            $offHit = RelOff $r1 ([double[]]@($want.R, $want.G, $want.B))
            $worstHit = [Math]::Max($worstHit, $offHit)
            if ($offHit -gt 0.03) { $mirrorOk = $false }
            # What the surface does with it: today's maths. A dielectric / lacquer adds a fixed share of what it reflects
            # (the same in every channel); metal multiplies the light by the luminance of it.
            if ($kind -eq 1) {
                $ratios = @(0..2 | ForEach-Object { $b1[$_] / $b0[$_] }); $lumRatio = (Lum3 $r1) / (Lum3 $r0)
                foreach ($q in $ratios) { if ([Math]::Abs($q / $lumRatio - 1) -gt 0.02) { $metalOk = $false } }
                $how = "b1/b0 {0:F4} {1:F4} {2:F4}, lum r1/r0 {3:F4}" -f $ratios[0], $ratios[1], $ratios[2], $lumRatio
            }
            else {
                $ratios = @(0..2 | ForEach-Object { ($b1[$_] - $b0[$_]) / ($r1[$_] - $r0[$_]) })
                foreach ($q in $ratios) { if ([Math]::Abs($q / $ratios[0] - 1) -gt 0.02) { $linearOk = $false } }
                $how = "(b1-b0)/(r1-r0) {0:F4} {1:F4} {2:F4}" -f $ratios[0], $ratios[1], $ratios[2]
            }
            $table2.Add(("{0,-10} {1:F2} mirror   w {2:F3} (CPU sure {3:F3}) | reflected {4:F4} {5:F4} {6:F4} vs history {7:F4} {8:F4} {9:F4} ({10:P2}) | {11}" -f `
                $kindName, $rr, $w[0], $cpuSure, $r1[0], $r1[1], $r1[2], $hist[0], $hist[1], $hist[2], $offHit, $how))
        }
        else {
            # The roughness series: blurred and faded; at 0.45 and up nothing (0.45's decoded roughness sits a hair under).
            if ($rr -ge 0.6 -and (($p[1].Trim().Substring(3) -ne $p[2].Trim().Substring(3)) -or $w[0] -ne 0)) { $fadeOk = $false }
            if ($rr -ge 0.45 -and $w[0] -gt 0.001) { $fadeOk = $false }
            $table2.Add(("{0,-10} {1:F2} mirror   decoded {2:F3}, w {3:F4} = share {4:F4} x sure {5:F3} | footprint {6:F2} px | reflected lum {7:F4} (today {8:F4}, box {9:F4})" -f `
                $kindName, $rr, $w[2], $w[0], $mat::TraceShare($w[2]), $w[1], $info[0], (Lum3 $r1), (Lum3 $r0), (Lum3 $hist)))
        }
    }
    Check "ssr: a ray meeting nothing (the sky) keeps today's value to the bit, weight 0" $sameSky "$sameSky"
    Check "ssr: at roughness 0.15 how sure = the CPU's (facing x border x way's end x way ahead)" ($worstSure -lt 0.03) ("worst {0:F4}" -f $worstSure)
    Check "ssr: the weight = Materials.TraceShare(the decoded roughness) x how sure; never surer than the CPU" (($worstW -lt 0.01) -and $weightOk) ("worst {0:F5}" -f $worstW)
    Check "ssr: at 0.15 what is reflected = Materials.Traced(today's, the history where the CPU's ray meets the box, w) (3%)" $mirrorOk ("worst {0:P2}" -f $worstHit)
    Check "ssr: dielectric and lacquer add one share of what they reflect in every channel (today's maths)" $linearOk "$linearOk"
    Check "ssr: metal multiplies by the luminance of what it reflects (today's maths)" $metalOk "$metalOk"
    Check "ssr: roughness 0.45 and up: no trace (0.60 to the bit)" $fadeOk "$fadeOk"
    $blur = @($got | Where-Object { $_ -like "ssr blur *" })
    $table2 | ForEach-Object { Write-Host "        $_" }
    $blur | ForEach-Object { Write-Host "        $_" }

    foreach ($line in ($got | Where-Object { $_ -like "ssr scan *" })) {
        $p = $line.Split('|')
        $zero = [regex]::Match($line, 'zero-weight (\d+) same (\d+)'); $back = [regex]::Match($line, 'back (\d+) same (\d+)')
        $offS = [regex]::Match($line, 'off-screen (\d+) weight-0 (\d+)')
        $ok = ($zero.Groups[1].Value -eq $zero.Groups[2].Value) -and ($back.Groups[1].Value -eq $back.Groups[2].Value) -and ($offS.Groups[1].Value -eq $offS.Groups[2].Value)
        $tail = (@($p[5..7]) | ForEach-Object { $_.Trim() }) -join ' | '
        Check ("ssr: " + $p[0].Trim().Substring(4) + ": weight 0, rays back at the camera, rays leaving the screen = today's") $ok `
            ("{0} | {1} | {2} | {3}" -f $p[1].Trim(), $p[2].Trim(), $p[3].Trim(), $tail)
    }

    $inv0 = [regex]::Match(($got | Where-Object { $_ -like "ssr invalid *" }), 'differ (\d+) of (\d+)')
    Check "ssr: the history not valid: today's picture, every pixel" ($inv0.Success -and $inv0.Groups[1].Value -eq '0') ("{0} of {1} differ" -f $inv0.Groups[1].Value, $inv0.Groups[2].Value)

    $taa = [regex]::Match(($got | Where-Object { $_ -like "ssr taa *" }), 'moving (\d+) of (\d+) traced (\d+) moving-traced (\d+)')
    $allShare = [double]$taa.Groups[1].Value / [double]$taa.Groups[2].Value; $tracedShare = [double]$taa.Groups[4].Value / [Math]::Max([double]$taa.Groups[3].Value, 1)
    Check "ssr: the frame turned (TAA's load): pixels moving > 0.5% far under the wet streets' 2.2% (here < 1.1%)" ($taa.Success -and $allShare -lt 0.011 -and $tracedShare -lt 0.011) `
        ("{0:P2} of all pixels, {1:P2} of the traced ({2} of {3})" -f $allShare, $tracedShare, $taa.Groups[4].Value, $taa.Groups[3].Value)

    foreach ($line in ($got | Where-Object { $_ -like "ssr feedback *" })) {
        $p = $line.Split('|'); $h = $p[0].Trim().Split(' ')
        $lof = D ([regex]::Match($line, 'last-over-first ([-0-9.E]+)').Groups[1].Value)
        $means = Cols $p[3]
        $spread = (($means | Measure-Object -Maximum).Maximum - ($means | Measure-Object -Minimum).Minimum) / $means[0]
        # Settled: the frame from which every later mean stays within 0.01% of the last.
        $settle = 1
        for ($f = $means.Count - 1; $f -ge 0; $f--) { if ([Math]::Abs($means[$f] / $means[$means.Count - 1] - 1) -gt 1e-4) { $settle = $f + 2; break } }
        Check ("ssr: 20 frames fed back, " + @('dielectric', 'metal', 'lacquer')[[int]$h[2]] + " at strength " + $h[3] + ": the picture settles, nothing builds up") `
            ([Math]::Abs($lof - 1) -lt 0.01) ("last over first {0:F5}, means spread {1:P3}, settled from frame {2} | {3}" -f $lof, $spread, $settle, $p[1].Trim())
    }

    $drOk = $true; $drLines = New-Object System.Collections.Generic.List[string]; $plainLum = 0.0
    foreach ($line in ($got | Where-Object { $_ -like "ssr dr *" })) {
        $p = $line.Split('|'); $name = $p[0].Trim().Split(' ')[2]
        $renders = @([regex]::Matches($p[1], '\[([0-9x]+) history ([0-9x]+) (valid|not-valid)\]') | ForEach-Object { $_.Groups[3].Value })
        $readsValid = @([regex]::Matches($p[2], '(valid|not-valid)\]') | ForEach-Object { $_.Groups[1].Value })
        $plainLum = Lum3 (Cols $p[$p.Count - 1])
        $histLum = Lum3 (Cols $p[3])
        $text = "{0,-24}" -f $name
        for ($i = 0; $i -lt $renders.Count; $i++) {
            $t = $p[5 + $i].Trim()
            $tracedSaid = [regex]::Match($t, ' traced (yes|no) ').Groups[1].Value
            $rm = [regex]::Match($t, ' r ([-0-9.E]+) ([-0-9.E]+) ([-0-9.E]+) ')
            $rLum = Lum3 ([double[]]@((D $rm.Groups[1].Value), (D $rm.Groups[2].Value), (D $rm.Groups[3].Value)))
            $todayPart = [regex]::Match($t, ' today ([-0-9.E ]+)$').Groups[1].Value.Trim()
            $rPart = [regex]::Match($t, ' r ([-0-9.E]+ [-0-9.E]+ [-0-9.E]+ [-0-9.E]+) w').Groups[1].Value
            $wv = D ([regex]::Match($t, ' w ([-0-9.E]+) ').Groups[1].Value)
            # The measured render traced exactly when its history was valid.
            if (($tracedSaid -eq 'yes') -ne ($renders[$i] -eq 'valid')) { $drOk = $false }
            # The re-reads: valid -> the box (within 10% of the plain run's), not valid -> today's to the bit.
            $readOk = if ($readsValid[$i] -eq 'valid') { [Math]::Abs($rLum / $plainLum - 1) -lt 0.1 } else { ($rPart -eq $todayPart) -and $wv -eq 0 }
            if (-not $readOk) { $drOk = $false }
            $text += (" | {0}: measured {1} (history {2}), re-read lum {3:F4} ({4:+0.0%;-0.0%} vs plain, {5:+0.0%;-0.0%} vs its history) w {6}" -f `
                $t.Split(' ')[0], $tracedSaid, $renders[$i], $rLum, ($rLum / $plainLum - 1), ($rLum / $histLum - 1), $wv)
        }
        if ($name -in @('small', 'large', 'large-on-small-history')) { $text += " | history " + $p[4].Trim() }
        $drLines.Add($text)
    }
    Check "ssr: Dynamic Resolution (smaller, larger, history at another size, twice a frame, a size change): traced only on a valid history, the box within 10% of the plain run" `
        ($drOk -and $drLines.Count -ge 10) ("{0} runs, plain lum {1:F4}" -f $drLines.Count, $plainLum)
    $drLines | ForEach-Object { Write-Host "        $_" }
}

if (-not $env:RL_KEEP_OUTPUT) { Remove-Item $out -ErrorAction SilentlyContinue }
Remove-Item (Join-Path $project "material-test-input.txt") -ErrorAction SilentlyContinue
Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
