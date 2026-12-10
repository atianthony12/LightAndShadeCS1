# The sun's glint on roads and bare ground (RealLight/Materials pass 1) and the glints' spread
# (RealLight/SunLight), drawn by Unity 5.6 as the mod draws them (UnityProject\Assets\Editor\
# GroundGlintShaderTest.cs), against the mod's CPU model (Lighting\Materials.cs GroundGlint,
# Lighting\Shine.cs Lobe), in numbers:
#   - trees (a normals' alpha under 0.5: Light and Shade's tree mark and the game's 0, 2026-12-02): Materials.TreeKeep of the ground glint where they
#     kept the ground's stencil bit, and of the layer's sun highlight (pass 0 alone, no sky);
#   - the model: grey keeps the whole glint, green a quarter; spread 0 is Materials.Sun; the spread's tail
#     is normalised as GGX is (its integral of D cos over the hemisphere is 1);
#   - the shader: every lit ground point's added colour is the sun x Materials.GroundGlint of what the
#     shader read there (the mask, the picture before); none in the shadow, none on the box (no stencil);
#     the same twice in a row and after other sizes; with the camera's target swapped smaller and larger
#     at onPreCull (Dynamic Resolution / Lumina) each point against the model with that size's own mask;
#   - the lighting pass: the light buffer's alpha with the glints at spread 1 over spread 0 is Shine.Lobe's.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-ground-glint.ps1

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
$shine = $asm.GetType('RealLight.Lighting.Shine', $true)
$inv = [System.Globalization.CultureInfo]::InvariantCulture
function D([string]$s) { return [double]::Parse($s, $inv) }
function Vec($q, [int]$at) { return , ([double[]]@((D $q[$at]), (D $q[$at + 1]), (D $q[$at + 2]))) }
function Unit([double[]]$a) { $l = [Math]::Sqrt($a[0] * $a[0] + $a[1] * $a[1] + $a[2] * $a[2]); return , ([double[]]@(($a[0] / $l), ($a[1] / $l), ($a[2] / $l))) }

$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}

# ---- The model ----
$keepGrey = $mat::GroundKeep(0.30, 0.29, 0.28); $keepAsphalt = $mat::GroundKeep(0.05, 0.05, 0.055); $keepGreen = $mat::GroundKeep(0.12, 0.30, 0.08)
Check "model: grey and asphalt keep the whole glint, green a quarter" (($keepGrey -eq 1.0) -and ($keepAsphalt -eq 1.0) -and ([Math]::Abs($keepGreen - $mat::GrassKeep) -lt 1e-12)) ("grey {0}, asphalt {1}, green {2:F4}" -f $keepGrey, $keepAsphalt, $keepGreen)
# 2026-12-02: every tree reads as one (the game's and Volumetric Weather's 0, Light and Shade's mark); the ground's 1,
# the other surfaces' 1 and the material by pixel's 0.5..1 do not.
$notTrees = @(1.0, 0.5, 0.6, 0.998) | Where-Object { $mat::IsTree($_) }
$trees = @(0.0, (1.0 / 255.0), $mat::TreeMark, 0.49) | Where-Object { -not $mat::IsTree($_) }
Check "model: a normals' alpha under 0.5 reads as a tree (0, 1/255, the mark), not 1 nor the material by pixel's 0.5..1" (($notTrees.Count -eq 0) -and ($trees.Count -eq 0) -and ($mat::GlintKeep(0.0) -eq $mat::TreeKeep) -and ($mat::GlintKeep(1.0) -eq 1.0) -and ($mat::GlintKeep($mat::TreeMark) -eq $mat::TreeKeep)) ("mark {0}, keep {1}" -f $mat::TreeMark, $mat::TreeKeep)
$up = [double[]]@(0, 1, 0); $eyeDir = [double[]]@(0, 0.3, -0.954); $sunDir = [double[]]@(0, 0.34, 0.94)
$onTree = $mat::GroundGlint($up, $eyeDir, $sunDir, 0.6, 1.0, 0.2, 1.0, 0.12, 0.30, 0.08, $mat::TreeMark)
$onGameTree = $mat::GroundGlint($up, $eyeDir, $sunDir, 0.6, 1.0, 0.2, 1.0, 0.12, 0.30, 0.08, 0.0)
$onGrey = $mat::GroundGlint($up, $eyeDir, $sunDir, 0.6, 1.0, 0.2, 1.0, 0.30, 0.29, 0.28, 1.0)
Check "model: a tree keeps TreeKeep of the ground glint whatever its colour (not the grass share on top)" (([Math]::Abs($onTree / $onGrey - $mat::TreeKeep) -lt 1e-12) -and ([Math]::Abs($onGameTree / $onGrey - $mat::TreeKeep) -lt 1e-12)) ("mark x{0}, alpha 0 x{1}" -f ($onTree / $onGrey), ($onGameTree / $onGrey))
$worstSame = 0.0
foreach ($e in 5, 20, 50) {
    $er = $e * [Math]::PI / 180; $l = [double[]]@(0, [Math]::Sin($er), [Math]::Cos($er))
    foreach ($d in 10, 30, 60) {
        foreach ($az in 0, 40, 120) {
            $dr = $d * [Math]::PI / 180; $ar = $az * [Math]::PI / 180
            $v = [double[]]@((-[Math]::Cos($dr) * [Math]::Sin($ar)), [Math]::Sin($dr), (-[Math]::Cos($dr) * [Math]::Cos($ar)))
            foreach ($r in 0.3, 0.6, 1.0) {
                $a = $mat::Sun([double[]]@(0, 1, 0), $v, $l, $r); $b = $shine::Lobe([double[]]@(0, 1, 0), $v, $l, $r, 0.0)
                $worstSame = [Math]::Max($worstSame, [Math]::Abs($a - $b) / [Math]::Max($a, 1e-12))
            }
        }
    }
}
Check "model: spread 0 is the glints' GGX lobe (Materials.Sun)" ($worstSame -lt 1e-12) ("worst {0:E2} relative over 81 cases" -f $worstSame)
# The tail's normalisation: integral of D(h) cos(h) over the hemisphere of h, by the midpoint rule in cos.
$sum = 0.0; $steps = 200000
for ($i = 0; $i -lt $steps; $i++) { $c = ($i + 0.5) / $steps; $sum += $shine::Tail($c) * $c * 2 * [Math]::PI / $steps }
Check "model: the spread's tail integrates to 1 as GGX does (GTR, gamma 1, a 0.5)" ([Math]::Abs($sum - 1.0) -lt 1e-4) ("{0:F6}" -f $sum)

# ---- The shader in Unity 5.6 ----
$out = Join-Path $project "ground-glint-test-output.txt"
if (Test-Path $out) { Remove-Item $out -Force }
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "GroundGlintShaderTest.Run",
    "-logFile", "`"$(Join-Path $project 'ground-glint-test.log')`"")
Test-UnityApi (Join-Path $project 'ground-glint-test.log')
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\ground-glint-test.log"; exit 1 }
$got = Get-Content $out
$got | Where-Object { $_ -like "EXCEPTION*" -or $_ -like "shader*" } | ForEach-Object { Write-Host $_ }
Check "shader: RealLight/Materials supported, two passes" ([bool]($got | Where-Object { $_ -like "shader RealLight/Materials supported=True passes=2" })) "the layer and the ground glint"
if ($got | Where-Object { $_ -like "EXCEPTION*" }) { $failed++ }

$inLine = ($got | Where-Object { $_ -like "input *" }) -split ' '
$sun = [double[]]@((D $inLine[2]), (D $inLine[3]), (D $inLine[4])); $leak = D $inLine[5]
$toSun = Vec $inLine 8; $rough = D $inLine[13]
$treeKeepIn = D $inLine[$inLine.Length - 1]
Check "input: the test's tree share is Materials.TreeKeep (MaterialLayer.SetGround hands the shader that)" ([Math]::Abs($treeKeepIn - $mat::TreeKeep) -lt 1e-6) ("test {0}, mod {1}" -f $treeKeepIn, $mat::TreeKeep)
# The normals' alpha each point's surface writes: the tree patch Light and Shade's tree mark, the game's tree patch 0,
# the rest 1 (the bench's ground and box, as the game's terrain and buildings).
function NormalsAlpha([string]$name) { if ($name -eq 'tree') { return $mat::TreeMark } if ($name -eq 'tree-game') { return 0.0 } return 1.0 }
$eyes = @{}
foreach ($line in ($got | Where-Object { $_ -like "view *" })) { $q = $line -split ' '; $eyes[$q[1]] = Vec $q 2 }

$worstLit = 0.0; $worstLitAt = ''; $lit = 0; $worstDark = 0.0; $box = 0.0; $repeat = 0; $worstSize = 0.0; $worstSizeAt = ''; $sizes = 0; $greenShare = $null
$treeShare = $null; $worstLayer = 0.0; $worstLayerAt = ''; $layers = 0; $treeLayer = $null; $gameTreeShare = $null; $gameTreeLayer = $null
foreach ($line in ($got | Where-Object { $_ -like "point *" })) {
    $parts = $line -split ' \| '
    $q = $parts[0] -split ' '
    $view = $q[1]; $name = $q[2]; $seen = $q[4] -eq '1'
    if (-not $seen) { continue }
    $at = Vec $q 6; $n = Vec $q 10
    $fields = @{}
    foreach ($p in $parts[1..($parts.Length - 1)]) { $f = $p -split ' '; $fields[$f[0]] = $f }
    $before = [double[]]@((D $fields['before'][1]), (D $fields['before'][2]), (D $fields['before'][3]))
    $after = [double[]]@((D $fields['after'][1]), (D $fields['after'][2]), (D $fields['after'][3]))
    $mask = D $fields['mask'][1]
    $eye = $eyes[$view]
    $v = Unit ([double[]]@(($eye[0] - $at[0]), ($eye[1] - $at[1]), ($eye[2] - $at[2])))
    if (($fields['again'][1..3] -join ' ') -ne ($fields['after'][1..3] -join ' ') -or ($fields['back'][1..3] -join ' ') -ne ($fields['after'][1..3] -join ' ')) { $repeat++ }
    $isBox = $name -like 'box*'
    $na = NormalsAlpha $name
    $glint = $mat::GroundGlint($n, $v, $toSun, $rough, $mask, $leak, 1.0, $before[0], $before[1], $before[2], $na)
    # Pass 0 alone (strength 1, roughness 1, no sky): the sun's highlight x the share this surface keeps.
    if ($mask -ge $leak + 0.01) {
        $layerAdd = D $fields['layer'][1]
        $layerWant = $sun[0] * $mat::Sun($n, $v, $toSun, 1.0) * $mat::Unshadow($mask, $leak) * $mat::GlintKeep($na)
        $err = [Math]::Abs($layerAdd - $layerWant) / [Math]::Max($layerWant, 1e-6)
        $layers++
        if ($err -gt $worstLayer) { $worstLayer = $err; $worstLayerAt = "$view $name ($layerAdd for $layerWant)" }
        if ($name -eq 'tree') {
            $treeLayer = $layerAdd / ($sun[0] * $mat::Sun($n, $v, $toSun, 1.0) * $mat::Unshadow($mask, $leak))
            $treeShare = ($after[0] - $before[0]) / ($sun[0] * $mat::GroundGlint($n, $v, $toSun, $rough, $mask, $leak, 1.0, $before[0], $before[1], $before[2], 1.0))
        }
        if ($name -eq 'tree-game') {
            $gameTreeLayer = $layerAdd / ($sun[0] * $mat::Sun($n, $v, $toSun, 1.0) * $mat::Unshadow($mask, $leak))
            $gameTreeShare = ($after[0] - $before[0]) / ($sun[0] * $mat::GroundGlint($n, $v, $toSun, $rough, $mask, $leak, 1.0, $before[0], $before[1], $before[2], 1.0))
        }
    }
    for ($c = 0; $c -lt 3; $c++) {
        $add = $after[$c] - $before[$c]
        if ($isBox) { $box = [Math]::Max($box, [Math]::Abs($add)); continue }
        $want = $sun[$c] * $glint
        if ($mask -lt $leak + 0.01) { $worstDark = [Math]::Max($worstDark, [Math]::Abs($add)); continue }
        $err = [Math]::Abs($add - $want) / [Math]::Max($want, 1e-6)
        if ($err -gt $worstLit) { $worstLit = $err; $worstLitAt = "$view $name ch$c ($add for $want)" }
        if ($c -eq 0) { $lit++ }
    }
    if ($name -eq 'green' -and $mask -ge $leak + 0.01) { $greenShare = $mat::GroundKeep($before[0], $before[1], $before[2]) }
    # The swapped sizes against the model with their own mask (same world point, same v).
    if (-not $isBox) {
        foreach ($s in 'small', 'large') {
            $f = $fields[$s]; $m = D $f[5]
            if ($m -lt $leak + 0.01) { continue }
            $g = $mat::GroundGlint($n, $v, $toSun, $rough, $m, $leak, 1.0, $before[0], $before[1], $before[2], $na)
            $err = [Math]::Abs((D $f[1]) - $sun[0] * $g) / [Math]::Max($sun[0] * $g, 1e-6)
            $sizes++
            if ($err -gt $worstSize) { $worstSize = $err; $worstSizeAt = "$view $name $s" }
        }
    }
}
Check "shader: every lit ground point adds the sun x Materials.GroundGlint of what it read (2 views)" (($lit -ge 6) -and ($worstLit -lt 0.03)) ("{0} points, worst {1:P2} at {2}" -f $lit, $worstLit, $worstLitAt)
Check "shader: nothing in the sun's shadow (its 20% leak kept out)" ($worstDark -lt 1e-4) ("worst {0:E2}" -f $worstDark)
Check "shader: nothing on the box (no ground stencil there)" ($box -eq 0.0) ("worst {0:E2}" -f $box)
Check "shader: green ground keeps a quarter" (($greenShare -ne $null) -and ([Math]::Abs($greenShare - $mat::GrassKeep) -lt 0.01)) ("keep {0}" -f $greenShare)
Check "shader: a tree over the ground's stencil keeps Materials.TreeKeep of the ground glint (pass 1)" (($treeShare -ne $null) -and ([Math]::Abs($treeShare - $mat::TreeKeep) -lt 0.03 * $mat::TreeKeep)) ("keep {0}" -f $treeShare)
Check "shader: the layer's sun highlight (pass 0) is Materials.Sun x GlintKeep at every lit point" (($layers -ge 7) -and ($worstLayer -lt 0.03)) ("{0} points, worst {1:P2} at {2}" -f $layers, $worstLayer, $worstLayerAt)
Check "shader: a tree keeps Materials.TreeKeep of the layer's sun highlight (pass 0)" (($treeLayer -ne $null) -and ([Math]::Abs($treeLayer - $mat::TreeKeep) -lt 0.03 * $mat::TreeKeep)) ("keep {0}" -f $treeLayer)
Check "shader: a tree at the game's normals' alpha 0 keeps the same Materials.TreeKeep (pass 1)" (($gameTreeShare -ne $null) -and ([Math]::Abs($gameTreeShare - $mat::TreeKeep) -lt 0.03 * $mat::TreeKeep)) ("keep {0}" -f $gameTreeShare)
Check "shader: a tree at the game's normals' alpha 0 keeps the same Materials.TreeKeep (pass 0)" (($gameTreeLayer -ne $null) -and ([Math]::Abs($gameTreeLayer - $mat::TreeKeep) -lt 0.03 * $mat::TreeKeep)) ("keep {0}" -f $gameTreeLayer)
Check "shader: the same twice in a row and after a smaller and a larger render" ($repeat -eq 0) ("$repeat points differ")
Check "dynamic resolution: a smaller and a larger target swapped at onPreCull, each against the model" (($sizes -ge 8) -and ($worstSize -lt 0.06)) ("{0} readings, worst {1:P2} at {2} (a pixel of another size: another v)" -f $sizes, $worstSize, $worstSizeAt)

# The glints' spread in the lighting pass: alpha at spread 1 over spread 0 = Shine.Lobe's ratio.
$alpha = @{}
foreach ($line in ($got | Where-Object { $_ -like "shine *" })) {
    $parts = $line -split ' \| '; $q = $parts[0] -split ' '; $l = $parts[1] -split ' '
    $alpha["$($q[1]) $($q[2])"] = @{ Eye = (Vec $q 4); At = (Vec $q 8); N = (Vec $q 12); A = (D $l[4]) }
}
$hiddenAcross = @{}
foreach ($line in ($got | Where-Object { $_ -like "point across *" })) { $q = $line -split ' '; if ($q[4] -ne '1') { $hiddenAcross[$q[2]] = $true } }
$worstRatio = 0.0; $ratios = 0; $ratioText = ''
foreach ($name in 'ground-a', 'ground-b', 'ground-c', 'box-east') {
    $a0 = $alpha["0 $name"]; $a1 = $alpha["1 $name"]
    if ($a0 -eq $null -or $a1 -eq $null -or $a0.A -le 1e-4) { continue }
    if ($hiddenAcross[$name]) { continue }
    $v = Unit ([double[]]@(($a0.Eye[0] - $a0.At[0]), ($a0.Eye[1] - $a0.At[1]), ($a0.Eye[2] - $a0.At[2])))
    $want = $shine::Lobe($a0.N, $v, $toSun, 0.5, 1.0) / $shine::Lobe($a0.N, $v, $toSun, 0.5, 0.0)
    $got1 = $a1.A / $a0.A
    $err = [Math]::Abs($got1 - $want) / $want
    $worstRatio = [Math]::Max($worstRatio, $err); $ratios++
    $ratioText += ("{0} x{1:F3} (model x{2:F3}); " -f $name, $got1, $want)
}
Check "lighting pass: the glints at spread 1 over spread 0 are Shine.Lobe's" (($ratios -ge 3) -and ($worstRatio -lt 0.01)) ("worst {0:P2}: {1}" -f $worstRatio, $ratioText)

# ---- The back-scatter lobe DOWN-SUN (2026-12-03, Shine.Back): the camera on the sun's side looking along the sun's direction ----
# Every reading above ran with _RLGlintBack 0 (and the run before the change gave the same lines: compared by the overseer's
# brief by hand, not here). These run it at rho 0.04 (the row's 100%), alpha 0.25, against the CPU twins.
$downHead = ($got | Where-Object { $_ -like "down eye *" }) -split ' \| '
if (-not $downHead) { Write-Host "FAIL  no down-sun lines in the output"; $failed++ }
else {
    $dq = $downHead[0] -split ' '; $downEye = Vec $dq 2
    $bq = $downHead[1] -split ' '; $rhoB = D $bq[1]; $alphaB = D $bq[2]
    Check "down-sun input: the back lobe's alpha is Shine.BackAlpha, rho the row's 100% (Shine.BackRho(1))" (([Math]::Abs($alphaB - $shine::BackAlpha) -lt 1e-6) -and ([Math]::Abs($rhoB - $shine::BackRho(1.0)) -lt 1e-6)) ("rho {0}, alpha {1}" -f $rhoB, $alphaB)
    $wGround = 0.0; $wGroundAt = ''; $wBack = 0.0; $wBackAt = ''; $wLayer = 0.0; $wLayerAt = ''; $wLayerBack = 0.0; $wLayerBackAt = ''
    $nGround = 0; $nLayer = 0; $boxOn = 0.0; $repeatD = 0; $wSize = 0.0; $wSizeAt = ''; $nSize = 0; $hidden = @()
    $rowBack = @{}; $rowLayer = @{}; $rowText = @(); $least = [double]::MaxValue; $downMask = @{}
    foreach ($line in ($got | Where-Object { $_ -like "down *" -and $_ -notlike "down eye *" })) {
        $parts = $line -split ' \| '; $q = $parts[0] -split ' '
        $name = $q[1]; if ($q[3] -ne '1') { $hidden += $name; continue }
        $at = Vec $q 5; $n = Vec $q 9
        $f = @{}; foreach ($p in $parts[1..($parts.Length - 1)]) { $x = $p -split ' '; $f[$x[0]] = $x }
        $rgb = { param($k) , ([double[]]@((D $f[$k][1]), (D $f[$k][2]), (D $f[$k][3]))) }
        $before = & $rgb 'before'; $off = & $rgb 'off'; $on = & $rgb 'on'; $lOff = & $rgb 'layeroff'; $lOn = & $rgb 'layeron'
        $mask = D $f['mask'][1]; $downMask[$name] = $mask
        $v = Unit ([double[]]@(($downEye[0] - $at[0]), ($downEye[1] - $at[1]), ($downEye[2] - $at[2])))
        if ((($f['again'][1..3] -join ' ') -ne ($f['on'][1..3] -join ' ')) -or (($f['return'][1..3] -join ' ') -ne ($f['on'][1..3] -join ' '))) { $repeatD++ }
        $isBox = $name -like 'box*'
        if ($mask -lt $leak + 0.01) { Write-Host "note  down-sun $name in the sun's shadow (mask $mask): skipped"; continue }
        $un = $mat::Unshadow($mask, $leak)
        $backCpu = $shine::Back($n, $v, $toSun, $rhoB, $alphaB)
        $least = [Math]::Min($least, $backCpu)
        # Pass 0 alone (strength 1, roughness 1, no sky): the sun x (Materials.Sun + Shine.Back) x the shadow; and the back part alone.
        $layerWant = $sun[0] * ($mat::Sun($n, $v, $toSun, 1.0) + $backCpu) * $un
        $layerGot = $lOn[0] - $before[0]
        $e = [Math]::Abs($layerGot - $layerWant) / [Math]::Max($layerWant, 1e-6); $nLayer++
        if ($e -gt $wLayer) { $wLayer = $e; $wLayerAt = "$name ($layerGot for $layerWant)" }
        $lbGot = $lOn[0] - $lOff[0]; $lbWant = $sun[0] * $backCpu * $un
        $e = [Math]::Abs($lbGot - $lbWant) / [Math]::Max($lbWant, 1e-6)
        if ($e -gt $wLayerBack) { $wLayerBack = $e; $wLayerBackAt = "$name ($lbGot for $lbWant)" }
        if ($name -like 'down-centre' -or $name -like 'down-row*') { $rowLayer[$name] = $lbGot }
        if ($isBox) { for ($c = 0; $c -lt 3; $c++) { $boxOn = [Math]::Max($boxOn, [Math]::Abs($on[$c] - $before[$c])) }; $rowText += ("{0}: layer +{1:F4} (CPU {2:F4})" -f $name, $lbGot, $lbWant); continue }
        # Pass 1: the whole glint with the back lobe = the sun x Materials.GroundGlint(.., rho); the back part alone.
        $keepB = $mat::GroundKeep($before[0], $before[1], $before[2])
        for ($c = 0; $c -lt 3; $c++) {
            $want = $sun[$c] * $mat::GroundGlint($n, $v, $toSun, $rough, $mask, $leak, 1.0, $before[0], $before[1], $before[2], 1.0, $rhoB)
            $e = [Math]::Abs(($on[$c] - $before[$c]) - $want) / [Math]::Max($want, 1e-6)
            if ($e -gt $wGround) { $wGround = $e; $wGroundAt = "$name ch$c ($($on[$c] - $before[$c]) for $want)" }
            $wantB = $sun[$c] * $backCpu * $un * $keepB
            $e = [Math]::Abs(($on[$c] - $off[$c]) - $wantB) / [Math]::Max($wantB, 1e-6)
            if ($e -gt $wBack) { $wBack = $e; $wBackAt = "$name ch$c ($($on[$c] - $off[$c]) for $wantB)" }
        }
        $nGround++
        if ($name -like 'down-centre' -or $name -like 'down-row*') { $rowBack[$name] = $on[0] - $off[0] }
        $rowText += ("{0}: ground +{1:F4} (CPU {2:F4}), layer +{3:F4} (CPU {4:F4}), v {5:F1} deg up" -f $name, ($on[0] - $off[0]), ($sun[0] * $backCpu * $un * $keepB), $lbGot, $lbWant, ([Math]::Asin($v[1]) * 180 / [Math]::PI))
        foreach ($s in 'small', 'large') {
            $x = $f[$s]; $m = D $x[5]
            if ($m -lt $leak + 0.01) { continue }
            $g = $sun[0] * $mat::GroundGlint($n, $v, $toSun, $rough, $m, $leak, 1.0, $before[0], $before[1], $before[2], 1.0, $rhoB)
            $e = [Math]::Abs((D $x[1]) - $g) / [Math]::Max($g, 1e-6); $nSize++
            if ($e -gt $wSize) { $wSize = $e; $wSizeAt = "$name $s" }
        }
    }
    if ($hidden.Count -gt 0) { Write-Host ("note  down-sun points hidden from the camera: " + ($hidden -join ', ')) }
    Check "down-sun: pass 1 adds the sun x Materials.GroundGlint(.., rho) at every lit ground point" (($nGround -ge 6) -and ($wGround -lt 0.03)) ("{0} points, worst {1:P2} at {2}" -f $nGround, $wGround, $wGroundAt)
    Check "down-sun: pass 1's back part alone (on - off) = the sun x Shine.Back x the shadow x the share, never 0" (($nGround -ge 6) -and ($wBack -lt 0.03) -and ($least -gt 1e-3)) ("worst {0:P2} at {1}; least CPU lobe {2:F4}" -f $wBack, $wBackAt, $least)
    Check "down-sun: pass 0 alone adds the sun x (Materials.Sun + Shine.Back) at every lit point (ground and the box's sunlit faces)" (($nLayer -ge 8) -and ($wLayer -lt 0.03)) ("{0} points, worst {1:P2} at {2}" -f $nLayer, $wLayer, $wLayerAt)
    Check "down-sun: pass 0's back part alone (on - off) = the sun x Shine.Back x the shadow" ($wLayerBack -lt 0.03) ("worst {0:P2} at {1}" -f $wLayerBack, $wLayerBackAt)
    Check "down-sun: nothing on the box from pass 1 with the lobe on (no ground stencil there)" ($boxOn -eq 0.0) ("worst {0:E2}" -f $boxOn)
    Check "down-sun: the same twice in a row and back at the plain size after a smaller and a larger render" ($repeatD -eq 0) ("$repeatD points differ")
    Check "down-sun dynamic resolution: a smaller and a larger target swapped at onPreCull, with the lobe on, each against the model" (($nSize -ge 8) -and ($wSize -lt 0.06)) ("{0} readings, worst {1:P2} at {2}" -f $nSize, $wSize, $wSizeAt)
    $bestG = ($rowBack.GetEnumerator() | Sort-Object Value -Descending | Select-Object -First 1).Key
    $bestL = ($rowLayer.GetEnumerator() | Sort-Object Value -Descending | Select-Object -First 1).Key
    Check "down-sun: across the sun's azimuth (one distance, one elevation) the lobe is brightest where v = l (pass 1 and pass 0)" (($rowBack.Count -ge 5) -and ($bestG -eq 'down-centre') -and ($bestL -eq 'down-centre')) ("pass 1 {0}, pass 0 {1} of {2}" -f $bestG, $bestL, $rowBack.Count)
    $rowText | ForEach-Object { Write-Host "        $_" }

    # The lighting pass: the light buffer's alpha with the lobe on over off at each spread = 1 + Shine.Back / Shine.Lobe (the
    # pass's own light and the shadow cancel), and on - off = Gain x Back x lit / (n.l x the mask) on lit ground (no probe:
    # _RLAmb 0; the pass divides by its own light, sun x n.l x the shadow map's attenuation, which is the mask read above).
    $sh = @{}
    foreach ($line in ($got | Where-Object { $_ -like "downshine *" })) {
        $parts = $line -split ' \| '; $q = $parts[0] -split ' '; $l = $parts[1] -split ' '
        $sh["$($q[1]) $($q[2]) $($q[3])"] = @{ Eye = (Vec $q 5); At = (Vec $q 9); N = (Vec $q 13); A = (D $l[4]) }
    }
    $wRatio = 0.0; $wRatioAt = ''; $nRatio = 0; $wAbs = 0.0; $wAbsAt = ''; $rowShine = @{}
    foreach ($spread in '0', '0.5') {
        foreach ($key in ($sh.Keys | Where-Object { $_ -like "$spread 0 *" })) {
            $name = ($key -split ' ')[2]
            if ($hidden -contains $name) { continue }
            $a0 = $sh[$key]; $a1 = $sh["$spread 1 $name"]
            if ($a1 -eq $null -or $a0.A -le 1e-4) { continue }
            $v = Unit ([double[]]@(($a0.Eye[0] - $a0.At[0]), ($a0.Eye[1] - $a0.At[1]), ($a0.Eye[2] - $a0.At[2])))
            $bk = $shine::Back($a0.N, $v, $toSun, $rhoB, $alphaB)
            $want = 1.0 + $bk / $shine::Lobe($a0.N, $v, $toSun, 0.5, (D $spread))
            $e = [Math]::Abs(($a1.A / $a0.A) - $want) / $want; $nRatio++
            if ($e -gt $wRatio) { $wRatio = $e; $wRatioAt = ("{0} spread {1}: x{2:F3} (model x{3:F3})" -f $name, $spread, ($a1.A / $a0.A), $want) }
            if ($name -like 'down-*' -and $downMask.ContainsKey($name)) {
                $mk = $downMask[$name]
                $abs = $shine::Gain * $bk * $mat::Unshadow($mk, $leak) / ($mat::Dot($a0.N, $toSun) * $mk)
                $e = [Math]::Abs(($a1.A - $a0.A) - $abs) / $abs
                if ($e -gt $wAbs) { $wAbs = $e; $wAbsAt = ("{0} spread {1}: +{2:F4} (Gain Back lit / (n.l mask) {3:F4}, mask {4})" -f $name, $spread, ($a1.A - $a0.A), $abs, $mk) }
                if ($spread -eq '0.5' -and ($name -like 'down-centre' -or $name -like 'down-row*')) { $rowShine[$name] = $a1.A - $a0.A }
            }
        }
    }
    Check "down-sun lighting pass: the alpha with the lobe over without = 1 + Shine.Back / Shine.Lobe (spread 0 and 0.5)" (($nRatio -ge 12) -and ($wRatio -lt 0.01)) ("{0} readings, worst {1:P2} at {2}" -f $nRatio, $wRatio, $wRatioAt)
    Check "down-sun lighting pass: the lobe's part = Gain x Shine.Back x lit / (n.l x mask) on lit ground (own light, no probe)" ($wAbs -lt 0.03) ("worst {0:P2} at {1}" -f $wAbs, $wAbsAt)
    $bestS = ($rowShine.GetEnumerator() | Sort-Object Value -Descending | Select-Object -First 1).Key
    Check "down-sun lighting pass: across the sun's azimuth the lobe's part is brightest where v = l" (($rowShine.Count -ge 5) -and ($bestS -eq 'down-centre')) ("{0} of {1}: {2}" -f $bestS, $rowShine.Count, (($rowShine.GetEnumerator() | Sort-Object Name | ForEach-Object { "{0} +{1:F4}" -f $_.Key, $_.Value }) -join ', '))
}

Remove-Item (Join-Path $project "ground-glint-test.log") -ErrorAction SilentlyContinue
# The sun's cookie (2026-12-09, Volumetric Weather's cloud shadows): the glint left = the sun Unity's lighting pass let
# through, at every point with a glint; the points span the ramp (not one value); the cookie off = the glint whole.
$cookieLines = @(Get-Content $out | Where-Object { $_ -like "cookie *" })
$cookieBad = @(); $cookieShares = @(); $offBad = @()
function After([string[]]$f, [string]$key) { return [double]::Parse($f[[Array]::IndexOf($f, $key) + 1], $inv) }
foreach ($line in $cookieLines) {
    $f = $line -split '\s+'
    $unity = After $f "unity"; $ours = After $f "ours"; $off = After $f "off"; $glint = After $f "glint"
    if ($glint -lt 0.001 -or $unity -lt 0) { continue }
    $cookieShares += $unity
    if ([math]::Abs($ours - $unity) -gt 0.01) { $cookieBad += "$($f[1]) ours $ours unity $unity" }
    if ([math]::Abs($off - 1.0) -gt 0.001) { $offBad += "$($f[1]) $off" }
}
Check "cookie lines for every point" ($cookieLines.Count -ge 5) "$($cookieLines.Count) lines"
Check "the ground glint under the sun's cookie = the sun Unity's lighting pass let through, within 0.01" `
    ((@($cookieShares).Count -ge 3) -and $cookieBad.Count -eq 0) ("$($cookieShares.Count) points with a glint " + ($cookieBad -join "; "))
$spread = if ($cookieShares.Count -gt 0) { ($cookieShares | Measure-Object -Maximum).Maximum - ($cookieShares | Measure-Object -Minimum).Minimum } else { 0 }
Check "the points span the cookie's ramp" ($spread -gt 0.05) ("shares " + (($cookieShares | ForEach-Object { [string]::Format($inv, "{0:0.000}", $_) }) -join ", "))
Check "with _RLMatCookieOn 0 the glint is whole again (a cookie on the sun ignored)" ($offBad.Count -eq 0) ($offBad -join "; ")

if ($failed -gt 0) { Write-Host "$failed check(s) FAILED"; exit 1 }
Write-Host "all checks passed"
