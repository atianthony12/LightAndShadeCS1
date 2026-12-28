# "Shade by pixel" (Lighting\IndirectLight.cs, UnityProject\Assets\RealLight\Indirect.shader): dark
# corners and one bounce, added into the light buffer before the final pass, on the light bench:
#
#   .\build-bundle.ps1; dotnet build RealLight/RealLight.csproj -p:Deploy=false
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-shade-pixel.ps1
#
# Bench runs of the light the mod draws ('colour', Light and Shade's passes, the probe, 'REAL Light' as
# the captures had it), read from game-like views (1920x1080, 30-degree field of view) each drawn
# without and with the pass. Checked:
#   - the pass rebuilds each view probe's world position from depth and Unity's camera matrices;
#   - strength 0 writes the light buffer back as it was, every view probe;
#   - nothing goes below zero;
#   - open roof and open ground take only the step to the open land's probe (no buildings hide
#     their sky) -- the screen part stays within 3% there;
#   - a canyon's shaded back wall gets less than the open tower's shaded wall facing the same way
#     (the wall across hides its sky);
#   - the ground at the tower's foot in its shadow gets less than 10 m out (the tower hides sky);
#   - the ground at the sunlit wall's foot gets more than open sunlit ground at a low sun (the
#     wall's bounce) at 3-6 degrees, and keeps its bounce at 1-2 under the dusk's light;
#   - at half size (the Medium preset), every view probe within 3% of the full size's (4% under
#     2 degrees, under the dusk's light);
#   - the faster gather's depth pyramid: within 2.5% of the gather without it (4% two levels coarser);
#   - the lighter gather (half the rays, the Medium preset): within 4% of the full one, 8% as shipped;
#   - Creases in sunlight: at 0 nothing moves; at 100% a crease on the facade darkens, open ground
#     does not (the open roof by a few percent at a low sun).
# The view camera has the game's clip planes (near 1.25 m, far 20 km): its depth's precision. The
# game draws with HDR (the log: "DeferredLighting, HDR True"); the pass's path for a camera without
# it (exp2(-light) in 8 bits) cannot be drawn here -- the bench's float target keeps HDR on.

param(
    [string]$Out = (Join-Path $env:TEMP "reallight-test-pixel")
)

$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}

$bench = Join-Path $PSScriptRoot "bench.ps1"
$common = @('-Systems', 'colour', '-RenderItProfile', 'REAL Light', '-HeldFrom', '10.71', '-Passes', 'real', '-Shade', 'probe', '-Out', $Out)
$inv = [System.Globalization.CultureInfo]::InvariantCulture

# The reconstruction, at the -8-degree stop: the position / 1000 is ADDED to the light in a half-float
# buffer, so the light must be small. At the 0-degree stop the wall facing the sun still holds ~0.6-0.9,
# where a half-float step is ~0.5 m of this encoding: OpenGL then read 0.67 m on v-sunward-low, D3D11
# 0.20 m, likely from a hair's difference in the sun's light (inferred; 12-05: at -8 degrees both read the same, worst 0.33 m).
$log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench @common -Indirect debug -IndirectDebug 1 -Look 'am-08.0' -Tag _debug 2>&1
Check "bench, debug" ($LASTEXITCODE -eq 0) (($log | Where-Object { $_ -like '*the engine against*' }) -replace '^\S+\s+', '')
$worst = 0.0; $at = ''; $n = 0
foreach ($line in ($log | Where-Object { $_ -like 'debug v-*' })) {
    if ($line -match '^debug (\S+)\s+rebuilt \(\s*(\S+)\s+(\S+)\s+(\S+)\)\s+point \(\s*(\S+)\s+(\S+)\s+(\S+)\)') {
        $d = [Math]::Sqrt([Math]::Pow([double]$Matches[2] - [double]$Matches[5], 2) + [Math]::Pow([double]$Matches[3] - [double]$Matches[6], 2) +
                          [Math]::Pow([double]$Matches[4] - [double]$Matches[7], 2))
        $n++
        if ($d -gt $worst) { $worst = $d; $at = $Matches[1] }
    }
}
Check "the world position rebuilt at every view probe within 0.5 m" ($n -ge 15 -and $worst -lt 0.5) ("{0} probes, worst {1:F2} m ({2})" -f $n, $worst, $at)

# Strength 0: the light buffer written back as it was.
$log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench @common -Indirect on -IndirectStrength 0 -Tag _zero 2>&1
Check "bench, strength 0" ($LASTEXITCODE -eq 0) (($log | Where-Object { $_ -like '*the engine against*' }) -replace '^\S+\s+', '')
$z = Import-Csv (Join-Path $Out "colour_zero-views.tsv") -Delimiter "`t"
$names = @($z[0].PSObject.Properties.Name | Where-Object { $_ -like 'v-*' -and $_ -notlike '*_[RGB]' })
$worst = 0.0; $at = ''
foreach ($r in $z) {
    foreach ($v in $names) {
        $a = [double]$r.$v; $d = [Math]::Abs([double]$r.("i_" + $v) - $a) / [Math]::Max(1e-3, $a)
        if ($d -gt $worst) { $worst = $d; $at = "$($r.stop) $v" }
    }
}
Check "strength 0 leaves every view probe as it was" ($worst -lt 1e-3) ("worst {0:P3} ({1})" -f $worst, $at)

# In full.
$log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench @common -Indirect on -Tag _on 2>&1
Check "bench, in full" ($LASTEXITCODE -eq 0) (($log | Where-Object { $_ -like '*the engine against*' }) -replace '^\S+\s+', '')
$t = Import-Csv (Join-Path $Out "colour_on-views.tsv") -Delimiter "`t"
function W($r, [string]$v) { return [double]$r.("i_v-" + $v) }
function O($r, [string]$v) { return [double]$r.("v-" + $v) }
$least = 1e9; $leastAt = ''
$open = 0.0; $openAt = ''
$back = 0.0; $backAt = ''
$foot = 0.0; $footAt = ''
$bounce = 1e9; $bounceAt = ''
$bounceLow = 1e9; $bounceLowAt = ''
$report = New-Object System.Collections.Generic.List[string]
foreach ($r in $t) {
    $h = [double]$r.sun
    foreach ($v in $names) {
        $x = [double]$r.("i_" + $v)
        if ($x -lt $least) { $least = $x; $leastAt = "$($r.stop) $v" }
    }
    if ($h -lt 0.0) { continue }
    $step = [double]$r.openstep
    foreach ($v in 'roof', 'ground-open') {
        $d = [Math]::Abs((W $r $v) - (O $r $v) - $step) / (O $r $v)
        if ($d -gt $open) { $open = $d; $openAt = "$($r.stop) $v" }
    }
    $q = (W $r 'back-mid') / (W $r 'away-mid')
    if ($q -gt $back) { $back = $q; $backAt = "$($r.stop): {0:F3} for {1:F3}" -f (W $r 'back-mid'), (W $r 'away-mid') }
    $q = (W $r 'foot-shade') / (W $r 'ground-shade')
    if ($q -gt $foot) { $foot = $q; $footAt = "$($r.stop): {0:F3} for {1:F3}" -f (W $r 'foot-shade'), (W $r 'ground-shade') }
    if ($h -ge 2.5 -and $h -le 6.0) {
        $q = (W $r 'foot-sun') / (W $r 'ground-open')
        if ($q -lt $bounce) { $bounce = $q; $bounceAt = "$($r.stop): {0:F3} for {1:F3}" -f (W $r 'foot-sun'), (W $r 'ground-open') }
    }
    elseif ($h -ge 1.0 -and $h -lt 2.5) {
        $q = (W $r 'foot-sun') / (W $r 'ground-open')
        if ($q -lt $bounceLow) { $bounceLow = $q; $bounceLowAt = "$($r.stop): {0:F3} for {1:F3}" -f (W $r 'foot-sun'), (W $r 'ground-open') }
    }
    if ($r.stop -in 'am+00.0', 'am+02.0', 'am+06.0', 'am+10.0', 'am+17.0', 'am+25.0', 'noon') {
        $cells = foreach ($v in 'street', 'street-back', 'back-low', 'back-mid', 'front-low', 'foot-shade', 'foot-sun', 'away-low', 'away-mid', 'roof', 'ground-open') {
            "{0,8:P0}" -f ((W $r $v) / (O $r $v) - 1.0)
        }
        $report.Add(("{0,-8} {1,5:F1} |" -f $r.stop, $h) + ($cells -join ''))
    }
}
Check "nothing below zero" ($least -ge 0.0) ("least {0:F4} ({1})" -f $least, $leastAt)
Check "open roof and ground: the open land's step, the screen part within 3%" ($open -lt 0.03) ("worst {0:P1} ({1})" -f $open, $openAt)
Check "the canyon's shaded back wall gets less than the open tower's away wall" ($back -lt 1.0) ("most x{0:F3} ({1})" -f $back, $backAt)
Check "the ground at the tower's shaded foot gets less than 10 m out" ($foot -lt 1.0) ("most x{0:F3} ({1})" -f $foot, $footAt)
Check "the ground at the sunlit wall's foot gets more than open ground at 3-6 degrees" ($bounce -gt 1.0) ("least x{0:F3} ({1})" -f $bounce, $bounceAt)
# At 1-2 degrees the dusk's light (ad0d516, LightFrame.DuskSky) sets the shade: a floor over the day's
# own sky, light from the whole dome, half of which the sunlit wall hides from its foot -- more than its
# bounce from so low a sun gives back. Measured 2026-11-12: least x0.815 (pm+01.0), x0.945 at pm+02.0;
# the same bench with LightParams.DuskLight 0 x1.169 / x1.448. At 0 degrees (the sun on the horizon,
# next to nothing on the wall to bounce) the foot reads x0.69 (x0.72 with DuskLight 0). So 0.8: above
# what the foot reads with no bounce to speak of. (The dusk's floor moves the shade by pixel's numbers up to ~10
# degrees, e.g. the street at 6 degrees -21% with it, -2% without: whether a chosen fill light should
# be hidden like the sky is the author's call, not this test's.)
Check "the ground at the sunlit wall's foot keeps its bounce at 1-2 degrees under the dusk's light" ($bounceLow -gt 0.8) ("least x{0:F3} ({1})" -f $bounceLow, $bounceLowAt)

# At half size (the Medium preset): the gather and blur on a quarter of the pixels, brought back to
# each by depth -- every view probe's light within 3% (of the light without) of the full size's, from
# 1 degree under the horizon up (2026-10-26: worst 2.6%, front-low; most under 1%).
$log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench @common -Indirect on -IndirectHalf -Tag _half 2>&1
Check "bench, at half size" ($LASTEXITCODE -eq 0) (($log | Where-Object { $_ -like '*the engine against*' }) -replace '^\S+\s+', '')
$hf = Import-Csv (Join-Path $Out "colour_half-views.tsv") -Delimiter "`t"
$worst = 0.0; $at = ''
$worstLow = 0.0; $atLow = ''
for ($i = 0; $i -lt $t.Count; $i++) {
    $h = [double]$t[$i].sun
    if ($h -lt -1.0) { continue }
    foreach ($v in $names) {
        $d = [Math]::Abs([double]$hf[$i].("i_" + $v) - [double]$t[$i].("i_" + $v)) / [Math]::Max([double]$t[$i].$v, 1e-3)
        if ($h -lt 2.0) { if ($d -gt $worstLow) { $worstLow = $d; $atLow = "$($t[$i].stop) $v" } }
        elseif ($d -gt $worst) { $worst = $d; $at = "$($t[$i].stop) $v" }
    }
}
Check "half size: every view probe within 3% of the full size's from 2 degrees up" ($worst -lt 0.03) ("worst {0:P1} ({1})" -f $worst, $at)
# Under 2 degrees the dusk's light (ad0d516) is most of the light and the pass hides a larger share of
# it, so the change -- and the half size's error on it -- is larger. Measured 2026-11-12: worst 3.9%
# (pm+00.0 v-front-mid, the change -42.7% of the light); the same bench with LightParams.DuskLight 0
# 2.5% there (change -26.3%). The half size's error against the change itself is the same both ways,
# 9.2% / 9.5%: the bound was stale, not the half size. Hence 4% below 2 degrees.
Check "half size: every view probe within 4% of the full size's from -1 to 2 degrees (the dusk's light)" ($worstLow -lt 0.04) ("worst {0:P1} ({1})" -f $worstLow, $atLow)

# The faster gather's depth pyramid (the row ShadeByPixelFast, bench -DepthMips): every view probe within
# 2.5% (of the light without the pass) of the gather without it, in full and at half size, from 1 degree
# under the horizon up; with the levels forced 2 coarser (-DepthMipBias 2) within 4%. Measured 2026-11-12
# (the author's LightAndShade.xml A27EF5DB): worst 1.8% in full (am+03.0 v-back-mid), 2.3% at half size
# (am+00.0 v-street), 2.9% two levels coarser.
function MipWorst($off, [string]$tag) {
    $on = Import-Csv (Join-Path $Out "colour$tag-views.tsv") -Delimiter "`t"
    $w = 0.0; $where = ''
    for ($i = 0; $i -lt $off.Count; $i++) {
        if ([double]$off[$i].sun -lt -1.0) { continue }
        foreach ($v in $names) {
            $d = [Math]::Abs([double]$on[$i].("i_" + $v) - [double]$off[$i].("i_" + $v)) / [Math]::Max([double]$off[$i].$v, 1e-3)
            if ($d -gt $w) { $w = $d; $where = "$($off[$i].stop) $v" }
        }
    }
    return @($w, $where)
}
$log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench @common -Indirect on -DepthMips -Tag _mips 2>&1
Check "bench, the depth pyramid" ($LASTEXITCODE -eq 0) (($log | Where-Object { $_ -like '*the engine against*' }) -replace '^\S+\s+', '')
$log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench @common -Indirect on -DepthMips -IndirectHalf -Tag _mipshalf 2>&1
Check "bench, the depth pyramid at half size" ($LASTEXITCODE -eq 0) (($log | Where-Object { $_ -like '*the engine against*' }) -replace '^\S+\s+', '')
$log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench @common -Indirect on -DepthMips -DepthMipBias 2 -Tag _mips2 2>&1
Check "bench, the depth pyramid two levels coarser" ($LASTEXITCODE -eq 0) (($log | Where-Object { $_ -like '*the engine against*' }) -replace '^\S+\s+', '')
$m = MipWorst $t '_mips'
Check "depth pyramid: every view probe within 2.5% of the gather without it" ($m[0] -lt 0.025) ("worst {0:P1} ({1})" -f $m[0], $m[1])
$m = MipWorst $hf '_mipshalf'
Check "depth pyramid at half size: every view probe within 2.5% of half size without it" ($m[0] -lt 0.025) ("worst {0:P1} ({1})" -f $m[0], $m[1])
$m = MipWorst $t '_mips2'
Check "depth pyramid two levels coarser: every view probe within 4% of the gather without it" ($m[0] -lt 0.04) ("worst {0:P1} ({1})" -f $m[0], $m[1])

# The lighter gather (ShadeByPixelSlices 2, the Medium preset; bench -IndirectLight): half the rays, at half size, against
# all of them at half size: alone, and with what the mod ships with (bent normals, the city's heights, the pyramid).
# Measured 2026-12-24: alone worst 3.1% (pm+00.0 v-street), mean 0.3%; as shipped worst 6.5% (am+00.0 v-back-low, darker), mean
# 1.3%: with fewer directions the city's share over the screen's is found a little larger in deep shade.
$shipped = @('-Bent', '1', '-BentVariant', '1', '-OverhangDepth', '3', '-City', '-CitySky', '1', '-CityShadows', '1', '-DepthMips')
$log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench @common -Indirect on -IndirectHalf -IndirectLight -Tag _light 2>&1
Check "bench, half the rays" ($LASTEXITCODE -eq 0) (($log | Where-Object { $_ -like '*the engine against*' }) -replace '^\S+\s+', '')
$log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench @common -Indirect on -IndirectHalf @shipped -Tag _ship 2>&1
Check "bench, as shipped" ($LASTEXITCODE -eq 0) (($log | Where-Object { $_ -like '*the engine against*' }) -replace '^\S+\s+', '')
$log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench @common -Indirect on -IndirectHalf -IndirectLight @shipped -Tag _shiplight 2>&1
Check "bench, half the rays, as shipped" ($LASTEXITCODE -eq 0) (($log | Where-Object { $_ -like '*the engine against*' }) -replace '^\S+\s+', '')
$m = MipWorst $hf '_light'
Check "half the rays: every view probe within 4% of all of them, and not the same picture" ($m[0] -lt 0.04 -and $m[0] -gt 0.0) ("worst {0:P1} ({1})" -f $m[0], $m[1])
$m = MipWorst (Import-Csv (Join-Path $Out "colour_ship-views.tsv") -Delimiter "`t") '_shiplight'
Check "half the rays, as shipped: every view probe within 8% of all of them, and not the same picture" ($m[0] -lt 0.08 -and $m[0] -gt 0.0) ("worst {0:P1} ({1})" -f $m[0], $m[1])

# Creases in sunlight (the row SunCreases, bench -SunCreases; _RLGatherSun): with the facade (a recess
# under an overhang, letters off a sunlit wall). At 0 every view probe as with no switch at all; at 100%
# the close surfaces hide the sun as cloud would spread it: the space under the letters and the recess's
# top darken, open ground keeps its light. Measured 2026-11-12 (this bench, the author's LightAndShade.xml
# A27EF5DB): f-letter-15 at noon -31.6%, f-recess-05 at am+10.0 -2.6%; ground-open 0.0%; the open roof
# -6.0% at am+10.0 (a sun this low sits in the cone's lower edge, where the roof's own samples, given
# their thickness, hide a sliver above its plane) and 0% at noon; v-foot-shade -20..-30% (the sun the
# shadow lets through, hidden by the tower's wall too).
$creaseStops = 'am+10.0,am+25.0,noon'
$log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench @common -Indirect on -Facade -OnlyStops $creaseStops -Tag _cnone 2>&1
Check "bench, the facade" ($LASTEXITCODE -eq 0) (($log | Where-Object { $_ -like '*the engine against*' }) -replace '^\S+\s+', '')
$log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench @common -Indirect on -Facade -OnlyStops $creaseStops -SunCreases 0 -Tag _c0 2>&1
Check "bench, the facade, creases in sunlight 0" ($LASTEXITCODE -eq 0) (($log | Where-Object { $_ -like '*the engine against*' }) -replace '^\S+\s+', '')
$log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench @common -Indirect on -Facade -OnlyStops $creaseStops -SunCreases 1 -Tag _c1 2>&1
Check "bench, the facade, creases in sunlight 100%" ($LASTEXITCODE -eq 0) (($log | Where-Object { $_ -like '*the engine against*' }) -replace '^\S+\s+', '')
$cn = Import-Csv (Join-Path $Out "colour_cnone-views.tsv") -Delimiter "`t"
$c0 = Import-Csv (Join-Path $Out "colour_c0-views.tsv") -Delimiter "`t"
$c1 = Import-Csv (Join-Path $Out "colour_c1-views.tsv") -Delimiter "`t"
$cnames = @($cn[0].PSObject.Properties.Name | Where-Object { $_ -like 'i_*' -and $_ -notlike '*_[RGB]' })
$worst = 0.0; $at = ''
for ($i = 0; $i -lt $cn.Count; $i++) {
    foreach ($v in $cnames) {
        $d = [Math]::Abs([double]$c0[$i].$v - [double]$cn[$i].$v)
        if ($d -gt $worst) { $worst = $d; $at = "$($cn[$i].stop) $v" }
    }
}
Check "creases in sunlight 0: every view probe exactly as without the row" ($worst -eq 0.0) ("worst {0} ({1})" -f $worst, $at)
function CreaseLoss([string]$stop, [string]$v) {
    $i = [array]::IndexOf(@($cn | ForEach-Object { $_.stop }), $stop)
    return [double]$c1[$i]."i_$v" / [double]$cn[$i]."i_$v" - 1.0
}
$letter = CreaseLoss 'noon' 'f-letter-15'; $recess = CreaseLoss 'am+10.0' 'f-recess-05'
Check "creases in sunlight 100%: under a letter at noon at least 15% darker" ($letter -lt -0.15) ("{0:P1}" -f $letter)
Check "creases in sunlight 100%: the recess's top at 10 degrees at least 1.5% darker" ($recess -lt -0.015) ("{0:P1}" -f $recess)
$ground = 0.0; $roof = 0.0
foreach ($s in 'am+10.0', 'am+25.0', 'noon') {
    $ground = [Math]::Max($ground, [Math]::Abs((CreaseLoss $s 'v-ground-open')))
    $roof = [Math]::Max($roof, [Math]::Abs((CreaseLoss $s 'v-roof')))
}
Check "creases in sunlight 100%: open ground within 1%, the open roof within 7%" ($ground -lt 0.01 -and $roof -lt 0.07) ("ground {0:P1}, roof {1:P1} at most" -f $ground, $roof)

Write-Host ""
Write-Host "the light with the shade by pixel against without, by view probe (canyon 2:1, the tower 60 m):"
Write-Host (("{0,-8} {1,5} |" -f 'stop', 'sun') + ((('street', 'st-back', 'back-lo', 'back-mid', 'front-lo', 'foot-sh', 'foot-sun', 'away-lo', 'away-mid', 'roof', 'ground') | ForEach-Object { "{0,8}" -f $_ }) -join ''))
$report | ForEach-Object { Write-Host $_ }

Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
