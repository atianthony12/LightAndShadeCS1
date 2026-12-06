# "Shade by direction" (Lighting\AmbientProbe.cs): the shade as an ambient probe in the trilight's
# place, on the light bench:
#
#   dotnet build RealLight/RealLight.csproj -p:Deploy=false
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-shade-probe.ps1
#
# Three bench runs of the light the mod draws ('colour', Light and Shade's passes, 'REAL Light' as the
# captures had it): the trilight, the probe with no direction, and the probe as the mod sets it.
# Checked:
#   - with no direction, the probe draws the trilight, every cell of the table;
#   - as the mod sets it, the engine matches the probe's polynomial at every probe's normal within
#     0.2% (Unity's coefficients are the shader's polynomial as they stand);
#   - up- and down-facing light is the trilight's, and the walls' light averaged round the compass
#     is the trilight's wall: the probe moves the shade between facings, it adds none;
#   - the canyon's back wall (facing away from the sun, in shade) gets more than under the trilight
#     once the sun lights the walls across the street.

param(
    [string]$Out = (Join-Path $env:TEMP "reallight-test-probe")
)

$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}

$bench = Join-Path $PSScriptRoot "bench.ps1"
$tables = @{}
foreach ($shade in 'trilight', 'probe0', 'probe') {
    $log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench -Systems colour -RenderItProfile 'REAL Light' -HeldFrom 10.71 `
        -Passes real -Shade $shade -Tag "-$shade" -Out $Out -AureoleLight 0 2>&1
    $engine = $log | Where-Object { $_ -like '*the engine against*' }
    Check "bench, $shade" ($LASTEXITCODE -eq 0) ($engine -replace '^\S+\s+', '')
    if ($shade -eq 'probe' -and $engine -match 'worst ([0-9.]+)%') { $script:probeEngine = [double]$Matches[1] }
    $tables[$shade] = Import-Csv (Join-Path $Out "colour-$shade.tsv") -Delimiter "`t"
}

# No direction: the trilight, cell for cell.
$worst = 0.0; $at = ''
$t = $tables['trilight']; $z = $tables['probe0']
for ($i = 0; $i -lt $t.Count; $i++) {
    foreach ($col in $t[$i].PSObject.Properties.Name) {
        if ($col -eq 'stop') { continue }
        $x = [double]$t[$i].$col; $d = [Math]::Abs([double]$z[$i].$col - $x) / [Math]::Max(1e-4, [Math]::Abs($x))
        if ($d -gt $worst) { $worst = $d; $at = "$($t[$i].stop) $col" }
    }
}
Check "the probe with no direction draws the trilight (every cell)" ($worst -lt 1e-4) ("worst {0:E1} {1}" -f $worst, $at)
Check "the engine against the probe's polynomial at every probe's normal within 0.2%" ($script:probeEngine -lt 0.2) ("worst {0}%" -f $script:probeEngine)

# The ambient a probe got in the frame without shadows: its reading less the sun x N.L and the
# moon (the anti-sun, since the bench has it) x its N.L.
function Ambient($row, [string]$probe) {
    $sun = 0.2126 * [double]$row.sunR + 0.7152 * [double]$row.sunG + 0.0722 * [double]$row.sunB
    $moon = 0.2126 * [double]$row.moonR + 0.7152 * [double]$row.moonG + 0.0722 * [double]$row.moonB
    $e = [double]$row.sun * [Math]::PI / 180
    $nl = 0.0; $nlMoon = 0.0
    if ($probe -like 'wall*') {
        $c = [Math]::Cos($e) * [Math]::Cos([double]$probe.Substring(4) * [Math]::PI / 180)
        $nl = [Math]::Max(0.0, $c); $nlMoon = [Math]::Max(0.0, -$c)
    }
    elseif ($probe -in 'roof', 'ground-sun', 'ground-shade') { $nl = [Math]::Max(0.0, [Math]::Sin($e)); $nlMoon = [Math]::Max(0.0, -[Math]::Sin($e)) }
    return [double]$row.('flat_' + $probe) - $sun * $nl - $moon * $nlMoon
}

$p = $tables['probe']
$upWorst = 0.0; $upAt = ''; $ringWorst = 0.0; $ringAt = ''; $back = 1e9; $backAt = ''
$report = New-Object System.Collections.Generic.List[string]
for ($i = 0; $i -lt $t.Count; $i++) {
    $h = [double]$t[$i].sun
    $ut = Ambient $t[$i] 'roof'; $up = Ambient $p[$i] 'roof'
    $d = [Math]::Abs($up / $ut - 1.0)
    if ($d -gt $upWorst) { $upWorst = $d; $upAt = $t[$i].stop }
    # The bench's walls face 0..180 degrees from the sun on one side: round the compass they count
    # 1, 2, 2, 2, 1 (the other side mirrors them).
    $w = @{}
    foreach ($k in '000', '045', '090', '135', '180') { $w[$k] = Ambient $p[$i] ('wall' + $k) }
    $ring = ($w['000'] + 2 * $w['045'] + 2 * $w['090'] + 2 * $w['135'] + $w['180']) / 8.0
    $side = Ambient $t[$i] 'wall090'
    $d = [Math]::Abs($ring / $side - 1.0)
    if ($d -gt $ringWorst) { $ringWorst = $d; $ringAt = "$($t[$i].stop): {0:F4} for {1:F4}" -f $ring, $side }
    $bt = [double]$t[$i].'canyon-back-mid'; $bp = [double]$p[$i].'canyon-back-mid'
    if ($h -ge 2.0 -and $bp / $bt -lt $back) { $back = $bp / $bt; $backAt = "$($t[$i].stop): {0:F3} for {1:F3}" -f $bp, $bt }
    if ($t[$i].stop -in 'am+02.0', 'am+06.0', 'am+10.0', 'am+17.0', 'am+25.0', 'noon') {
        $report.Add(("{0,-8} {1,5:F1} | {2,6:F3} | {3,6:F3} {4,6:F3} {5,6:F3} | {6,6:F3} -> {7,6:F3} ({8:+0%;-0%})" -f $t[$i].stop, $h, $side,
            $w['000'], $w['090'], $w['180'], $bt, $bp, ($bp / $bt - 1.0)))
    }
}
Check "  up-facing light is the trilight's" ($upWorst -lt 0.002) ("worst {0:P2} ({1})" -f $upWorst, $upAt)
Check "  the walls' light round the compass is the trilight's wall" ($ringWorst -lt 0.01) ("worst {0:P2} ({1})" -f $ringWorst, $ringAt)
Check "  the canyon's back wall in shade gets more than under the trilight from 2 degrees" ($back -gt 1.0) ("least x{0:F3} ({1})" -f $back, $backAt)

Write-Host ""
Write-Host "the shade on open walls by facing (trilight wall | probe: toward the sun, across, away) and the canyon's back wall:"
Write-Host ("{0,-8} {1,5} | {2,6} | {3,6} {4,6} {5,6} | {6}" -f 'stop', 'sun', 'trilit', 'toward', 'across', 'away', 'canyon back: trilight -> probe')
$report | ForEach-Object { Write-Host $_ }

Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
