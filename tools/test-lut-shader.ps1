# The LUT shader (RealLight/SkyLut: the game's colour LUT on the city, not on the sky) in numbers,
# no pictures: UnityProject\Assets\Editor\SkyLutShaderTest.cs renders a box and the sky round it
# through the shader as the game's ColorCorrectionLut runs it (pass 1, linear space), with a 16^3
# LUT that is a linear function of its coordinates -- so its trilinear lookup is exact -- and this
# checks every pixel against the game's own formula (Hidden/3DLUTColorCorrection, disassembled
# 2026-10-02: square root, the LUT, squared back):
#   - the box (drawn: in the depth texture) is graded whatever the bypass;
#   - the sky is graded at bypass 0 (the shader is then the game's), untouched at 1, half way at 0.5.
# Run after build-bundle.ps1 (the shader compiles):
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-lut-shader.ps1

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

# The game's formula with the test's LUT, f(x) = (0.9 g + 0.05, 0.8 b + 0.1, 0.7 r + 0.2) of x = sqrt(c).
function Graded([double[]]$c) {
    $x = @([Math]::Sqrt([Math]::Max(0.0, $c[0])), [Math]::Sqrt([Math]::Max(0.0, $c[1])), [Math]::Sqrt([Math]::Max(0.0, $c[2])))
    # The LUT's coordinate is clamped to its cells' centres (clamp addressing).
    $x = $x | ForEach-Object { [Math]::Min(1.0, $_) }
    $f = @((0.9 * $x[1] + 0.05), (0.8 * $x[2] + 0.1), (0.7 * $x[0] + 0.2))
    return [double[]]@(($f[0] * $f[0]), ($f[1] * $f[1]), ($f[2] * $f[2]))
}
function Lerp([double[]]$a, [double[]]$b, [double]$t) { return [double[]]@(($a[0] + ($b[0] - $a[0]) * $t), ($a[1] + ($b[1] - $a[1]) * $t), ($a[2] + ($b[2] - $a[2]) * $t)) }
function Worst([double[]]$got, [double[]]$want) {
    $w = 0.0
    foreach ($k in 0..2) { $rel = [Math]::Abs($got[$k] - $want[$k]) / [Math]::Max(1e-3, [Math]::Abs($want[$k])); if ($rel -gt $w) { $w = $rel } }
    return $w
}
function Show([double[]]$c) { return "{0:F4} {1:F4} {2:F4}" -f $c[0], $c[1], $c[2] }

$out = Join-Path $project "lut-test-output.txt"
if (Test-Path $out) { Remove-Item $out -Force }
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "SkyLutShaderTest.Run",
    "-logFile", "`"$(Join-Path $project 'lut-test.log')`"")
Test-UnityApi (Join-Path $project 'lut-test.log')
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\lut-test.log"; exit 1 }
$lines = Get-Content $out
$lines | Where-Object { $_ -like "shader *" -or $_ -like "format *" -or $_ -like "EXCEPTION*" } | ForEach-Object { Write-Host $_ }

$inputLine = $lines | Where-Object { $_ -like "input *" }
if (-not $inputLine) { Write-Host "FAIL  no input line"; exit 1 }
$q = $inputLine.Split(' ')
$box = [double[]]@([double]::Parse($q[2], $inv), [double]::Parse($q[3], $inv), [double]::Parse($q[4], $inv))
$sky = [double[]]@([double]::Parse($q[6], $inv), [double]::Parse($q[7], $inv), [double]::Parse($q[8], $inv))
Write-Host ("input: box {0}, sky {1}" -f (Show $box), (Show $sky))
Check "the scene has a box and a sky that differ" ((Worst $box $sky) -gt 0.05) ""

$seen = 0
foreach ($line in ($lines | Where-Object { $_ -like "bypass *" })) {
    $p = $line.Split(' ')
    $t = [double]::Parse($p[1], $inv)
    $gotBox = [double[]]@([double]::Parse($p[3], $inv), [double]::Parse($p[4], $inv), [double]::Parse($p[5], $inv))
    $gotSky = [double[]]@([double]::Parse($p[7], $inv), [double]::Parse($p[8], $inv), [double]::Parse($p[9], $inv))
    $wantBox = Graded $box
    $wantSky = Lerp (Graded $sky) $sky $t
    $wb = Worst $gotBox $wantBox; $ws = Worst $gotSky $wantSky
    Check ("bypass {0}: the box graded as the game's LUT shader grades it" -f $t) ($wb -lt 0.005) ("shader {0}  formula {1}  worst {2:P2}" -f (Show $gotBox), (Show $wantBox), $wb)
    Check ("bypass {0}: the sky {1}" -f $t, $(if ($t -eq 0) { "graded (the game's shader)" } elseif ($t -eq 1) { "untouched" } else { "half way" })) ($ws -lt 0.005) ("shader {0}  formula {1}  worst {2:P2}" -f (Show $gotSky), (Show $wantSky), $ws)
    $seen++
}
Check "three bypass levels came back" ($seen -eq 3) "$seen"

# The map's edge faded into the distance (Horizon.shader; SkyLut keeps the LUT off it by the same
# weight): the box's face half faded -> half graded; the sky untouched; with the fade off, graded.
function Triple([string[]]$p, [int]$at) { return [double[]]@([double]::Parse($p[$at], $inv), [double]::Parse($p[$at + 1], $inv), [double]::Parse($p[$at + 2], $inv)) }
$edgeLine = $lines | Where-Object { $_ -like "edge *" }
if (-not $edgeLine) { Check "the edge-fade line came back" $false "" }
else {
    $ep = $edgeLine.Split(' ')
    $ePlain = Triple $ep 2; $eFaded = Triple $ep 6; $eUnfaded = Triple $ep 10; $eSkyPlain = Triple $ep 14; $eSky = Triple $ep 18
    $half = Lerp (Graded $ePlain) $ePlain 0.5
    Check "the map's edge: what was drawn 30 m in from it (a 60 m fade) half graded (camera moved off the origin)" ((Worst $eFaded $half) -lt 0.005) ("shader {0}  formula {1}" -f (Show $eFaded), (Show $half))
    Check "  with the fade off, graded as ever" ((Worst $eUnfaded (Graded $ePlain)) -lt 0.005) (Show $eUnfaded)
    Check "  the sky keeps its colour" ((Worst $eSky $eSkyPlain) -lt 0.005) (Show $eSky)
    # The softer horizon over it (HorizonSoft.cginc, Horizon.SoftWeight's law): 2900 of the 2930 m to that edge at eye level, so on
    # the line itself: all of it but the share taken off nearer than 3 km (the land keeps its grading).
    $soft = ([Math]::Pow((2900.0 * 2900.0 + 100.0) / 9.0e6, 2) - 0.005) / 0.995
    $kept = 0.5 + 0.5 * $soft
    $eSoft = Triple $ep 22; $eSoftSky = Triple $ep 26; $sPlain = Triple $ep 34; $sSky = Triple $ep 38
    $wantSoft = Lerp (Graded $sPlain) $sPlain $kept; $half = Lerp (Graded $sPlain) $sPlain 0.5
    Check ("  the softer horizon over it: {0:P0} ungraded" -f $kept) ((Worst $eSoft $wantSoft) -lt 0.005) ("shader {0}  formula {1}" -f (Show $eSoft), (Show $wantSoft))
    Check "    the sky still its own" ((Worst $eSoftSky $sSky) -lt 0.005) (Show $eSoftSky)
    $land = Triple $ep 30
    Check "  after climbing 20 m at the same sea level, only the map's edge fade remains" ((Worst $land $half) -lt 0.005) ("shader {0}  formula {1}" -f (Show $land), (Show $half))
}

# Volumetric Weather's haze, laid over the empty sky at the horizon, on what is blended into that sky too (SkyCover's pass 3), by
# the same weight: light x share over the box, its share counted as coverage by the LUT; the sky itself (and the box's mirror image) untouched.
$veils = @($lines | Where-Object { $_ -like "veil *" })
foreach ($line in $veils) {
    $v = $line.Split(' ')
    $w = $(if ($v[1] -eq "200") { 1.0 } else { 0.5 })
    $plain = Triple $v 3; $got = Triple $v 7; $graded = Triple $v 11; $sPlain = Triple $v 15; $sGot = Triple $v 19
    $a = 0.4 * $w
    $want = [double[]]@(($plain[0] * (1 - $a) + 0.3 * $w), ($plain[1] * (1 - $a) + 0.2 * $w), ($plain[2] * (1 - $a) + 0.1 * $w))
    $wantGraded = Lerp (Graded $want) $want ($w * (1.0 - $a))
    Check ("the clouds' haze on what is blended {0:P0} into the sky" -f $w) ((Worst $got $want) -lt 0.01) ("shader {0}  formula {1} (without it {2})" -f (Show $got), (Show $want), (Show $plain))
    Check "  graded by its coverage, as the sky under it is" ((Worst $graded $wantGraded) -lt 0.015) ("shader {0}  formula {1}" -f (Show $graded), (Show $wantGraded))
    Check "  the sky, where the clouds' own shader draws it, untouched" ((Worst $sGot $sPlain) -lt 1e-4) (Show $sGot)
}
Check "two haze cases came back" ($veils.Count -eq 2) "$($veils.Count)"
$asked = $lines | Where-Object { $_ -like "property *" }
Check "a material value outside its Properties block is found once set, not before (CloudCover.ReadHaze)" ($asked -eq "property False True 4") "$asked"

# Clouds and smoke over the sky (a premultiplied layer, alpha 0.6, over the box's corner and the sky):
# the coverage buffers leave the picture and its alpha as they were; with the cover on, the layer
# over the sky takes the LUT by its coverage (bypass 1 x (1 - 0.6)), over the box all of it, the bare
# sky none -- and the cover is not upside down (the mirrored pixel untouched).
$layeredLine = $lines | Where-Object { $_ -like "layered *" }
$buffersLine = $lines | Where-Object { $_ -like "buffers *" }
$cover0 = $lines | Where-Object { $_ -like "cover 0 *" }
$cover1 = $lines | Where-Object { $_ -like "cover 1 *" }
if (-not $layeredLine -or -not $buffersLine -or -not $cover0 -or -not $cover1) { Check "the coverage lines came back" $false "" }
else {
    $lp = $layeredLine.Split(' '); $bp = $buffersLine.Split(' ')
    $lSky = Triple $lp 2; $lBox = Triple $lp 6; $lBare = Triple $lp 10; $lMirror = Triple $lp 14
    $lAlpha = Triple $lp 18
    $bSky = Triple $bp 2; $bBox = Triple $bp 6; $bBare = Triple $bp 10; $bAlpha = Triple $bp 14
    Check "the coverage buffers alone: the picture unchanged" ((Worst $bSky $lSky) -lt 1e-4 -and (Worst $bBox $lBox) -lt 1e-4 -and (Worst $bBare $lBare) -lt 1e-4) ("{0} / {1}" -f (Show $bSky), (Show $bBox))
    Check "  and its alpha as it was (a + o(1 - a))" ((Worst $bAlpha $lAlpha) -lt 2e-3) ("{0} (without them {1})" -f (Show $bAlpha), (Show $lAlpha))
    Check "  the layer is there (red over the sky)" ($lSky[0] -gt $lBare[0] + 0.2) ("{0} against the bare sky {1}" -f (Show $lSky), (Show $lBare))

    $p0 = $cover0.Split(' '); $p1 = $cover1.Split(' ')
    $c0Sky = Triple $p0 3
    Check "cover off (as before): the layer over the sky skips the LUT -- the seam" ((Worst $c0Sky $lSky) -lt 0.005) (Show $c0Sky)
    $c1Sky = Triple $p1 3; $c1Box = Triple $p1 7; $c1Bare = Triple $p1 11; $c1Mirror = Triple $p1 15
    $wantSky = Lerp (Graded $lSky) $lSky 0.4
    Check "cover on: the layer over the sky takes the LUT by its coverage (60%)" ((Worst $c1Sky $wantSky) -lt 0.01) ("shader {0}  formula {1}" -f (Show $c1Sky), (Show $wantSky))
    Check "  over the box, all of it" ((Worst $c1Box (Graded $lBox)) -lt 0.005) (Show $c1Box)
    Check "  the bare sky and its mirror image keep their colour" ((Worst $c1Bare $lBare) -lt 0.005 -and (Worst $c1Mirror $lMirror) -lt 0.005) ("{0} / {1}" -f (Show $c1Bare), (Show $c1Mirror))

    # Volumetric Weather's clouds under their base draw at queue 2520: graded the same.
    $earlyLine = $lines | Where-Object { $_ -like "early2520 *" }
    if (-not $earlyLine) { Check "the early-queue line came back" $false "" }
    else {
        $e = $earlyLine.Split(' ')
        $eSky = Triple $e 2
        Check "a layer at queue 2520 (the clouds under their base) takes the LUT by its coverage too" ((Worst $eSky $wantSky) -lt 0.01) ("shader {0}  formula {1}" -f (Show $eSky), (Show $wantSky))
    }
}

Remove-Item $out -ErrorAction SilentlyContinue
Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
