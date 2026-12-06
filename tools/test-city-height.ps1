# The city as a height field (step 11d: Lighting\HeightMap.cs + CityHeight.cs, UnityProject\Assets\
# RealLight\HeightField.cginc) on the light bench -- the bench's scene cast down into the mod's own
# HeightMap (LightAndShade.dll), its sun's shadow heights swept by the same code for each stop:
#
#   dotnet build RealLight/RealLight.csproj -p:Deploy=false
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-city-height.ps1
#
# 1. The sky hidden beyond the screen (Indirect.shader's CityHidden): the shade by pixel's own hidden
#    share (bench -Indirect debug -IndirectDebug 2) with and without it, against ray casts out to the
#    height field's 400 m. Checked: the canyon's street and its two sides within 8% of the truth
#    (the screen alone: 23-39% short -- seen down the street, its walls are edge-on); no probe more
#    than 3% over the truth; roofs and open ground as before.
# 2. The shadows past the shadow distance (SunLight.shader): the game-like shadow views with the
#    shadow distance cut to 150 m (all of the tower's, the canyon's and the far view's shadows past
#    it), the LIGHT the lighting pass wrote read against ray casts toward the sun. Checked: the
#    tower's, the canyon's and the far view's shadows read right (without: all read lit); lit
#    ground no more than 1.5% read shadowed and at least 98% lit on average; within the shadow
#    distance (the yard's close view) nothing changed.

param(
    [string]$Out = (Join-Path $env:TEMP "reallight-test-city")
)

$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}

$bench = Join-Path $PSScriptRoot "bench.ps1"
$base = @('-Systems', 'colour', '-RenderItProfile', 'REAL Light', '-HeldFrom', '10.71', '-Passes', 'real', '-Out', $Out)

# ---- 1. the sky hidden beyond the screen ---------------------------------------------------------
$sky = $base + @('-Shade', 'probe', '-Indirect', 'debug', '-IndirectDebug', '2', '-OnlyStops', 'noon', '-City')
$log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench @sky -CitySky 0 -Tag _skyoff 2>&1
Check "bench, the shade by pixel alone" ($LASTEXITCODE -eq 0) (($log | Where-Object { $_ -like '*the engine against*' }) -replace '^\S+\s+', '')
$log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench @sky -CitySky 1 -Tag _skyon 2>&1
Check "bench, with the sky the height field hides" ($LASTEXITCODE -eq 0) (($log | Where-Object { $_ -like '*the engine against*' }) -replace '^\S+\s+', '')

function Hidden([string]$tag) {
    $v = Import-Csv (Join-Path $Out "colour$tag-views.tsv") -Delimiter "`t" | Select-Object -First 1
    $h = @{}
    foreach ($n in @($v.PSObject.Properties.Name | Where-Object { $_ -like 'v-*' -and $_ -notlike '*_[RGB]' })) {
        $h[$n] = [double]$v."i_$n" - [double]$v.$n
    }
    return $h
}
$off = Hidden '_skyoff'
$on = Hidden '_skyon'
$truth = @{}
foreach ($r in (Import-Csv (Join-Path $Out "colour_skyon-truthfar.tsv") -Delimiter "`t")) { $truth[$r.probe] = [double]$r.hidden }

Write-Host ""
Write-Host "  probe              screen alone   + height field   truth (400 m)"
foreach ($n in @($on.Keys | Sort-Object)) { Write-Host ("  {0,-16} {1,10:P1} {2,14:P1} {3,14:P1}" -f $n, $off[$n], $on[$n], $truth[$n]) }
$street = 0.0; $streetAt = ''
foreach ($n in 'v-street', 'v-street-back', 'v-street-front') {
    $d = [Math]::Abs($on[$n] - $truth[$n])
    if ($d -ge $street) { $street = $d; $streetAt = "$n {0:P1} for {1:P1}, the screen alone {2:P1}" -f $on[$n], $truth[$n], $off[$n] }
}
Check "  the canyon's street within 8% of the truth" ($street -le 0.08) ("worst {0:P1} off ({1})" -f $street, $streetAt)
# Walls: the truth counts the ground below them hidden too (the shade by pixel keeps the open land's
# ground there), so only the probes that face up are held to it.
$over = -1.0; $overAt = ''
foreach ($n in @($on.Keys | Where-Object { $_ -match 'street|ground|foot|roof' })) {
    $d = $on[$n] - $truth[$n]
    if ($d -gt $over) { $over = $d; $overAt = "$n {0:P1} for {1:P1}" -f $on[$n], $truth[$n] }
}
Check "  nothing facing up more than 3% over the truth" ($over -le 0.03) ("worst +{0:P1} ({1})" -f $over, $overAt)
$same = 0.0; $sameAt = ''
foreach ($n in 'v-roof', 'v-ground-open') {
    $d = [Math]::Abs($on[$n] - $off[$n])
    if ($d -ge $same) { $same = $d; $sameAt = $n }
}
Check "  roofs and open ground as before" ($same -lt 0.005) ("apart by {0:P2} at most ({1})" -f $same, $sameAt)

# ---- 2. the shadows past the shadow distance -----------------------------------------------------
$far = $base + @('-ContactViews', '8', '-ShadowDistance', '150', '-OnlyStops', 'am+06.0,am+25.0', '-City')
$log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench @far -CityShadows 0 -Tag _faroff 2>&1
Check "bench, the shadow views without" ($LASTEXITCODE -eq 0) (($log | Where-Object { $_ -like '*the engine against*' }) -replace '^\S+\s+', '')
$log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench @far -CityShadows 1 -Tag _faron 2>&1
Check "bench, the shadow views with the city's shadows" ($LASTEXITCODE -eq 0) (($log | Where-Object { $_ -like '*the engine against*' }) -replace '^\S+\s+', '')

function Pool([string]$tag) {
    $p = @{}
    foreach ($r in (Import-Csv (Join-Path $Out "colour$tag-contact.tsv") -Delimiter "`t")) {
        $key = $r.view + '|' + $(if ($r.class -like 's*') { 'shadow' } else { $r.class })
        if (-not $p.ContainsKey($key)) { $p[$key] = @(0, 0, 0.0) }
        $n = [int]$r.count
        $lit = if ($n -gt 0) { [double]$r.lit * $n } else { 0.0 }
        $p[$key] = @(($p[$key][0] + $n), ($p[$key][1] + [int]$r.wrong), ($p[$key][2] + $lit))
    }
    return $p
}
$pOff = Pool '_faroff'
$pOn = Pool '_faron'
Write-Host ""
Write-Host "  view          shadows read lit: without / with    lit ground read shadowed: without / with (mean lit)"
foreach ($v in 'tower', 'canyon', 'city-far', 'yard-close') {
    $s0 = $pOff["$v|shadow"]; $s1 = $pOn["$v|shadow"]; $g0 = $pOff["$v|lit-ground"]; $g1 = $pOn["$v|lit-ground"]
    Write-Host ("  {0,-12} {1,10:P1} / {2,6:P1} ({3})  {4,16:P1} / {5,6:P1} ({6:P1})" -f $v, ($s0[1] / $s0[0]), ($s1[1] / $s1[0]), $s1[0], ($g0[1] / $g0[0]), ($g1[1] / $g1[0]), ($g1[2] / $g1[0]))
}
$worst = 0.0; $worstAt = ''; $before = 1.0
foreach ($v in 'tower', 'canyon', 'city-far') {
    $s = $pOn["$v|shadow"]; $w = $s[1] / $s[0]
    if ($w -ge $worst) { $worst = $w; $worstAt = "$v, $($s[0]) points" }
    $before = [Math]::Min($before, $pOff["$v|shadow"][1] / $pOff["$v|shadow"][0])
}
Check "  past the shadow distance the tower's, the canyon's and the far view's shadows read right" ($worst -le 0.03 -and $before -ge 0.9) ("worst {0:P1} read lit ({1}); without, at least {2:P0}" -f $worst, $worstAt, $before)
$readShadowed = 0.0; $falseAt = ''; $mean = 1.0
foreach ($v in 'tower', 'canyon', 'city-far') {
    $g = $pOn["$v|lit-ground"]
    if ($g[1] / $g[0] -ge $readShadowed) { $readShadowed = $g[1] / $g[0]; $falseAt = $v }
    $mean = [Math]::Min($mean, $g[2] / $g[0])
}
Check "  lit ground stays lit (no more than 1.5% read shadowed, 98% lit on average)" ($readShadowed -le 0.015 -and $mean -ge 0.98) ("worst {0:P1} ({1}); mean lit at least {2:P1}" -f $readShadowed, $falseAt, $mean)
$close = 0
foreach ($k in @($pOff.Keys | Where-Object { $_ -like 'yard-close|*' })) {
    if ($pOff[$k][1] -ne $pOn[$k][1] -or [Math]::Abs($pOff[$k][2] - $pOn[$k][2]) -gt 1e-6 * [Math]::Max(1, $pOff[$k][0])) { $close++ }
}
Check "  within the shadow distance (the yard's close view) nothing changed" ($close -eq 0) "$close class(es) apart"

Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
