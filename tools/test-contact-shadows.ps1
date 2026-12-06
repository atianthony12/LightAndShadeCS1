# Contact shadows (Light and Shade's shadow collector, UnityProject\Assets\RealLight\SunShadows.shader;
# Lighting\LightPasses.cs) on the light bench, against ray casts:
#
#   dotnet build RealLight/RealLight.csproj -p:Deploy=false
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-contact-shadows.ps1
#
# The bench's shadow views (game-like cameras on the yard of small casters, the tower, the canyon,
# the whole bench from 3.7 km) at nine sun heights, the light the mod draws ('colour'), Light and
# Shade's passes with contact shadows off and as the mod sets them, at the game's two shadow
# distances: 2 km (close in: the views up to 300 m and the grazing one) and 9.5 km (zoomed out:
# the views from 1.35 and 3.7 km). Each grid point facing the sun is cast toward the sun's centre
# and rim: lit by all, shadowed by all (classed by how far its caster is along the ray), or an
# edge (left out). Checked:
#   - no new shadow in the light: the lit ground within 0.05% of the points, walls and the rest
#     within 0.3% (the edge of a caster's own foot);
#   - the big shadows as they were (the tower's, the canyon's: the map has them);
#   - the shadows whose caster is within 1 m along the ray mostly given back, within 1-4 m at
#     least some, none further out lost.
# tools\test-light-passes.ps1 checks the probes with the same passes (contact shadows on).

param(
    [string]$Out = (Join-Path $env:TEMP "reallight-test-contact"),
    [string]$Stops = 'am+01.0,am+02.0,am+04.5,am+06.0,am+10.0,am+17.0,am+25.0,noon,pm+03.0',
    [int]$Stride = 5
)

$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}

$bench = Join-Path $PSScriptRoot "bench.ps1"
$runs = @{}
foreach ($distance in 2000, 9500) {
    foreach ($contact in 'off', 'on') {
        $tag = "-$distance-$contact"
        $extra = if ($contact -eq 'off') { @('-ContactReach', '0') } else { @() }
        $log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench -Systems colour -RenderItProfile 'REAL Light' -HeldFrom 10.71 `
            -Passes real -ShadowDistance $distance -ContactViews $Stride -OnlyStops $Stops -Tag $tag -Out $Out @extra 2>&1
        $info = $log | Where-Object { $_ -like 'shadows: distance*' }
        Check "bench, shadow distance $distance m, contact shadows $contact" ($LASTEXITCODE -eq 0) ($info -replace '^shadows: ', '')
        $pool = @{}
        foreach ($r in (Import-Csv (Join-Path $Out "colour$tag-contact.tsv") -Delimiter "`t")) {
            $key = $r.view + '|' + $r.class
            if (-not $pool.ContainsKey($key)) { $pool[$key] = @(0, 0) }
            $pool[$key] = @(($pool[$key][0] + [int]$r.count), ($pool[$key][1] + [int]$r.wrong))
        }
        $runs["$distance|$contact"] = $pool
    }
}

# The views each shadow distance stands for in the game (CameraController sets the distance from
# the camera's height: 1.9 km close in, 9.5 km zoomed out).
$views = @{ 2000 = @('yard-close', 'yard-toward', 'yard-away', 'yard-grazing', 'tower', 'canyon'); 9500 = @('yard-far', 'city-far') }
function Pool([int]$distance, [string]$contact, [string[]]$viewList, [string[]]$classes) {
    $n = 0; $bad = 0
    foreach ($v in $viewList) { foreach ($c in $classes) { $x = $runs["$distance|$contact"]["$v|$c"]; if ($x) { $n += $x[0]; $bad += $x[1] } } }
    return @($n, $bad)
}

Write-Host ""
Write-Host "read wrong, off -> on (points): shadows by their caster's distance along the ray, the light by surface"
$classes = @('s0', 's1', 's2', 's3', 's4', 'lit-ground', 'lit-wall', 'lit-other')
Write-Host (("{0,-19}" -f "view") + (($classes | ForEach-Object { "{0,17}" -f $_ }) -join ''))
foreach ($distance in 2000, 9500) {
    foreach ($v in $views[$distance]) {
        $cells = $classes | ForEach-Object {
            $a = $runs["$distance|off"]["$v|$_"]; $b = $runs["$distance|on"]["$v|$_"]
            if ($a -and $a[0] -gt 0) { "{0,17}" -f ("{0:P0}->{1:P0} ({2})" -f ($a[1] / $a[0]), ($b[1] / $b[0]), $a[0]) } else { "{0,17}" -f '-' }
        }
        Write-Host (("{0,-19}" -f "$v ($([int]($distance / 1000)) km)") + ($cells -join ''))
    }
}
Write-Host ""

foreach ($distance in 2000, 9500) {
    foreach ($v in $views[$distance]) {
        foreach ($c in 'lit-ground', 'lit-wall', 'lit-other') {
            $a = $runs["$distance|off"]["$v|$c"]; $b = $runs["$distance|on"]["$v|$c"]
            if (-not $a -or $a[0] -eq 0) { continue }
            $added = ($b[1] - $a[1]) / $a[0]
            $limit = if ($c -eq 'lit-ground') { 0.0005 } else { 0.003 }
            Check "  no new shadow in the light: $v, $c" ($added -le $limit) ("{0:P2} of {1} points more read shadowed (at most {2:P2})" -f $added, $a[0], $limit)
        }
    }
}

foreach ($v in 'tower', 'canyon') {
    $worst = 0.0; $at = ''
    foreach ($c in 's0', 's1', 's2', 's3', 's4') {
        $a = $runs["2000|off"]["$v|$c"]; $b = $runs["2000|on"]["$v|$c"]
        if (-not $a -or $a[0] -eq 0) { continue }
        $d = [Math]::Abs($b[1] - $a[1]) / $a[0]
        if ($d -ge $worst) { $worst = $d; $at = $c }
    }
    Check "  the big shadows as they were: $v" ($worst -le 0.002) ("worst {0:P2} ({1})" -f $worst, $at)
}

$yard = @('yard-close', 'yard-toward', 'yard-away', 'yard-grazing')
foreach ($c in @(@('s0', 0.35, 'within 1 m'), @('s1', 0.9, '1-4 m'), @('s2', 1.0, '4-16 m'), @('s3', 1.0, '16-64 m'))) {
    $a = Pool 2000 'off' $yard @($c[0]); $b = Pool 2000 'on' $yard @($c[0])
    $ratio = if ($a[1] -gt 0) { $b[1] / $a[1] } else { 0.0 }
    Check ("  close in, the yard's shadows cast from {0} read lit: at most x{1} of the map's alone" -f $c[2], $c[1]) ($ratio -le $c[1]) `
        ("{0} -> {1} of {2} (x{3:F2})" -f $a[1], $b[1], $a[0], $ratio)
}
$a = Pool 9500 'off' $views[9500] @('s1', 's2', 's3'); $b = Pool 9500 'on' $views[9500] @('s1', 's2', 's3')
Check "  zoomed out, the shadows cast from 1-64 m read lit: fewer" ($b[1] -lt $a[1]) ("{0} -> {1} of {2}" -f $a[1], $b[1], $a[0])

# Soft shadows: one more run close in with them off (contact shadows on); the penumbrae against
# the sun's whole disc (the bench's <system><Tag>-edges.tsv), and nothing more read wrong.
$log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench -Systems colour -RenderItProfile 'REAL Light' -HeldFrom 10.71 `
    -Passes real -ShadowDistance 2000 -ContactViews $Stride -OnlyStops $Stops -Tag '-2000-hard' -Out $Out -SoftShadows 0 2>&1
Check "bench, shadow distance 2000 m, soft shadows off" ($LASTEXITCODE -eq 0) ""
$hard = @{}
foreach ($r in (Import-Csv (Join-Path $Out "colour-2000-hard-contact.tsv") -Delimiter "`t")) {
    $key = $r.view + '|' + $r.class
    if (-not $hard.ContainsKey($key)) { $hard[$key] = @(0, 0) }
    $hard[$key] = @(($hard[$key][0] + [int]$r.count), ($hard[$key][1] + [int]$r.wrong))
}
function EdgeError([string]$tag, [string]$view) {
    $n = 0; $e = 0.0
    foreach ($r in (Import-Csv (Join-Path $Out "colour$tag-edges.tsv") -Delimiter "`t")) {
        if ($r.view -eq $view) { $n += [int]$r.count; $e += [double]$r.error }
    }
    return $e / [Math]::Max(1, $n)
}
foreach ($v in 'tower', 'canyon') {
    $a = EdgeError '-2000-hard' $v; $b = EdgeError '-2000-on' $v
    Check "  soft shadows: $v's edges against the sun's whole disc no further off than the 5x5's" ($b -le $a + 0.002) ("mean |lit - true| {0:F3} -> {1:F3}" -f $a, $b)
}
$worse = 0; $of = 0
foreach ($v in $views[2000]) {
    foreach ($c in $classes) {
        $a = $hard["$v|$c"]; $b = $runs["2000|on"]["$v|$c"]
        if ($a -and $b) { $worse += [Math]::Max(0, $b[1] - $a[1]); $of += $a[0] }
    }
}
Check "  soft shadows: no more points read wrong than with the 5x5" ($worse -le 0.0002 * $of) ("{0} more of {1}" -f $worse, $of)

Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
