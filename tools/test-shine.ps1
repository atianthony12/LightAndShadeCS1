# The highlight by material (Lighting\Shine.cs; RealLight/SunLight writes it into the light buffer's
# alpha, Indirect.shader's write-back keeps it) on the light bench, in numbers: the same scene drawn
# matte, with the assets' specular maps as the game's alpha has them today (Unity's Blinn, exponent
# 128), and with Light and Shade's highlight -- bench.ps1 (-Passes real -Shade probe -Indirect on
# -GlossViews), the differences read against what the model says:
#
#   1. the engine check of every run, now with the highlight on the open probes (bench.ps1);
#   2. each game-like view point: the highlight read (glossy - matte) without and with the shade by
#      pixel against 0.5 s x Gain x strength x the lobe toward its camera x the sun's luminance,
#      where ray casts find it wholly in the sun; nothing where wholly in the shadow (stops with the
#      moon drawn left out there: its pass writes its own highlight, from the anti-sun);
#   3. the tower's foot in its shadow: no highlight (the shadow's leak taken out), against the
#      highlight the same point gets drawn without shadows;
#   then each view point's strongest highlight over the stops, in stops: today's, and Light and Shade's
#   for -Shine and every -Also setting.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-shine.ps1 [-Shine '1,0.5'] [-Also '1,0.3;4,0.5'] [-Gloss '0.15,0.1,0.5']

param(
    # The highlight: 'strength,roughness'.
    [string]$Shine = '1,0.5',
    # More settings to read the highlight with, ';' between them (no checks: the table only).
    [string]$Also = '',
    # The specular maps: 'wall,ground,sunward row' (vanilla walls ~0.05-0.2; a plaza; a glossy row).
    [string]$Gloss = '0.15,0.1,0.5',
    [string]$Stops = 'am+02.0,am+06.0,am+10.0,am+25.0,noon',
    [string]$Settings = (Join-Path $env:LOCALAPPDATA "Colossal Order\Cities_Skylines\LightAndShade.xml")
)

$inv = [System.Globalization.CultureInfo]::InvariantCulture
$benchOut = Join-Path $env:LOCALAPPDATA 'RealLight bench'
$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}
function D([string]$s) { return [double]::Parse($s, $inv) }

# A table left by an earlier run must not stand in for one that failed.
function Bench([string]$tag, [object[]]$more) {
    Remove-Item (Join-Path $benchOut "real$tag*.tsv") -ErrorAction SilentlyContinue
    $log = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'bench.ps1') -Systems real -Passes real -Shade probe -Indirect on -GlossViews `
        -Settings $Settings -RenderItProfile 'REAL Light' -OnlyStops $Stops -Tag $tag @more 2>&1
    $engine = $log | Where-Object { "$_" -match 'the engine against' } | Select-Object -First 1
    Check "bench $tag" ($LASTEXITCODE -eq 0 -and (Test-Path (Join-Path $benchOut "real$tag-views.tsv"))) ("$engine".Trim())
    if (-not (Test-Path (Join-Path $benchOut "real$tag-views.tsv"))) { $log | Select-Object -Last 20 | Write-Host; throw "the bench wrote no real$tag-views.tsv" }
}

$settingsList = @($Shine) + @($Also -split ';' | Where-Object { $_ })
Write-Host "the light bench, stops ${Stops}, gloss ${Gloss}: matte, today's alpha (Blinn), Light and Shade's highlight ($($settingsList -join ' | ')) ..."
Bench '-shine-matte' @()
Bench '-shine-blinn' @('-Gloss', $Gloss)
for ($k = 0; $k -lt $settingsList.Count; $k++) { Bench "-shine-real$k" @('-Gloss', $Gloss, '-Shine', $settingsList[$k]) }

$matteViews = Import-Csv (Join-Path $benchOut 'real-shine-matte-views.tsv') -Delimiter "`t"
$blinnViews = Import-Csv (Join-Path $benchOut 'real-shine-blinn-views.tsv') -Delimiter "`t"
$want = Import-Csv (Join-Path $benchOut 'real-shine-real0-shine.tsv') -Delimiter "`t"
$matte = Import-Csv (Join-Path $benchOut 'real-shine-matte.tsv') -Delimiter "`t"
$real = Import-Csv (Join-Path $benchOut 'real-shine-real0.tsv') -Delimiter "`t"
function Row($rows, [string]$stop) { return $rows | Where-Object { $_.stop -eq $stop } | Select-Object -First 1 }
$moonOn = @{}
foreach ($r in $real) { $moonOn[$r.stop] = ((D $r.moonR) + (D $r.moonG) + (D $r.moonB)) -gt 0 }

# ---- 2. the view points --------------------------------------------------------------------------
$worstLit = 0.0; $worstLitAt = ''; $countLit = 0; $sumLit = 0.0
$worstShade = 0.0; $worstShadeAt = ''; $countShade = 0
foreach ($w in $want) {
    if ((D $w.sun) -lt 0.5) { continue }
    $m = Row $matteViews $w.stop
    $lit = D $w.lit
    foreach ($pair in @(@('view', $w.view, ''), @('viewi', $w.viewi, 'i_'))) {
        $read = (D $pair[1]) - (D $m.($pair[2] + $w.point))
        $expect = D $w.expect
        if ($lit -ge 0.999) {
            $err = [Math]::Abs($read - $expect) / [Math]::Max($expect, 0.002 * (D $pair[1]))
            $countLit++; $sumLit += $err
            if ($err -gt $worstLit) { $worstLit = $err; $worstLitAt = "{0} {1} ({2}): read {3:F5} want {4:F5}" -f $w.stop, $w.point, $pair[0], $read, $expect }
        }
        elseif ($lit -le 0.001 -and -not $moonOn[$w.stop]) {
            $err = [Math]::Abs($read) / [Math]::Max((D $pair[1]), 1e-6)
            $countShade++
            if ($err -gt $worstShade) { $worstShade = $err; $worstShadeAt = "{0} {1} ({2}): read {3:F5} of {4:F4}" -f $w.stop, $w.point, $pair[0], $read, (D $pair[1]) }
        }
    }
}
Check "views in the sun: the highlight read = the model's (without / with the shade by pixel)" ($worstLit -lt 0.03) ("{0} readings, mean error {1:P2}, worst {2:P2} ({3})" -f $countLit, ($sumLit / [Math]::Max(1, $countLit)), $worstLit, $worstLitAt)
Check "views in a shadow, no moon: no highlight" ($worstShade -lt 0.002) ("{0} readings (moon at {1}), worst {2:P3} of the light ({3})" -f $countShade,
    (@($moonOn.Keys | Where-Object { $moonOn[$_] }) -join ', '), $worstShade, $worstShadeAt)

# ---- 3. the tower's foot in its shadow -----------------------------------------------------------
$leaks = foreach ($r in $real) {
    if ((D $r.sun) -lt 0.5) { continue }
    $m = Row $matte $r.stop
    $open = (D $r.'flat_ground-shade') - (D $m.'flat_ground-shade')
    $shaded = (D $r.'ground-shade') - (D $m.'ground-shade')
    if ($open -gt 1e-4) { [pscustomobject]@{ Stop = $r.stop; Share = $shaded / $open } }
}
$worstLeak = ($leaks | ForEach-Object { [Math]::Abs($_.Share) } | Measure-Object -Maximum).Maximum
Check "the tower's foot in its shadow: no highlight (the shadow's leak taken out)" ($worstLeak -lt 0.02) (($leaks | ForEach-Object { "{0} {1:P1}" -f $_.Stop, $_.Share }) -join ', ')

# ---- each view point's strongest highlight over the stops ----------------------------------------
$names = @($want | Select-Object -ExpandProperty point -Unique)
$speck = @{}; foreach ($w in $want) { $speck[$w.point] = D $w.speck }
function Strongest($views) {
    $out = @{}
    foreach ($n in $names) {
        $best = 0.0; $at = ''
        foreach ($stop in ($Stops -split ',')) {
            $base = D (Row $matteViews $stop).('i_' + $n); $x = D (Row $views $stop).('i_' + $n)
            if ($base -le 1e-6) { continue }
            $st = [Math]::Log($x / $base, 2)
            if ($st -gt $best) { $best = $st; $at = $stop }
        }
        $out[$n] = @($best, $at)
    }
    return $out
}
Write-Host ""
Write-Host "each view point's strongest highlight over the stops, in stops over the matte surface (with the shade by pixel; s = the point's specular map)"
Write-Host (("{0,-22}" -f "") + (($names | ForEach-Object { $n = $_ -replace '^v-', ''; "{0,12}" -f $(if ($n.Length -gt 11) { $n.Substring(0, 11) } else { $n }) }) -join ''))
Write-Host (("{0,-22}" -f "s") + (($names | ForEach-Object { "{0,12}" -f ("{0:F2}" -f (2 * $speck[$_])) }) -join ''))
$rows = @(, @("today (Blinn 128)", $blinnViews))
for ($k = 0; $k -lt $settingsList.Count; $k++) {
    $sp = $settingsList[$k] -split ','
    $rows += , @(("shine {0:P0} r {1}" -f (D $sp[0]), $sp[1]), (Import-Csv (Join-Path $benchOut "real-shine-real$k-views.tsv") -Delimiter "`t"))
}
foreach ($row in $rows) {
    $s = Strongest $row[1]
    Write-Host (("{0,-22}" -f $row[0]) + (($names | ForEach-Object { "{0,12}" -f $(if ($s[$_][0] -gt 0.005) { "{0:+0.00} {1}" -f $s[$_][0], ($s[$_][1] -replace '^am\+0?', '' -replace '\.0$', '') } else { '0' }) }) -join ''))
}

Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
