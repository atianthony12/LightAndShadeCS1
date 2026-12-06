# Light and Shade's lighting pass and shadow collector (UnityProject\Assets\RealLight\SunLight.shader and
# SunShadows.shader, Lighting\LightPasses.cs) on the light bench, against Unity's own:
#
#   dotnet build RealLight/RealLight.csproj -p:Deploy=false
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-light-passes.ps1
#
# Three bench runs of the light the mod draws ('colour') at the plan's stops, the game's caster and
# Render It!'s sun bias ('REAL Light'): Unity's passes, Light and Shade's with their switches off, and
# Light and Shade's as the mod sets them. Checked:
#   - switched off, Light and Shade's passes draw Unity's, every cell of the table;
#   - switched on: every open probe facing the sun gets all of it (no acne) from 1 degree up, the
#     tower's shadow at its foot is as deep as its strength at every height, the level ground's
#     N.L is the sun's sine (the normals' 8-bit offset off), the engine matches the shader's
#     formula within 0.2%, and a wall lit next to a shadow's edge loses nothing (no edge moved).

param(
    [string]$Out = (Join-Path $env:TEMP "reallight-test-passes"),
    # The game's shadow distance (its log's "passes:" line: 1.9 km close in, to 9.5 km zoomed out).
    [double]$ShadowDistance = 2000
)

$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}

$bench = Join-Path $PSScriptRoot "bench.ps1"
$tables = @{}
foreach ($passes in 'builtin', 'copy', 'real') {
    $log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench -Systems colour -RenderItProfile 'REAL Light' -HeldFrom 10.71 `
        -Passes $passes -Tag "-$passes" -Out $Out -ShadowDistance $ShadowDistance -AureoleLight 0 2>&1
    $engine = $log | Where-Object { $_ -like '*the engine against*' }
    Check "bench, $passes passes" ($LASTEXITCODE -eq 0) ($engine -replace '^\S+\s+', '')
    if ($passes -eq 'real' -and $engine -match 'worst ([0-9.]+)%') { $script:realEngine = [double]$Matches[1] }
    $tables[$passes] = Import-Csv (Join-Path $Out "colour-$passes.tsv") -Delimiter "`t"
}

# Switched off: Unity's, cell for cell.
$worst = 0.0; $at = ''
$b = $tables['builtin']; $c = $tables['copy']
for ($i = 0; $i -lt $b.Count; $i++) {
    foreach ($col in $b[$i].PSObject.Properties.Name) {
        if ($col -eq 'stop') { continue }
        $x = [double]$b[$i].$col; $d = [Math]::Abs([double]$c[$i].$col - $x) / [Math]::Max(1e-6, [Math]::Abs($x))
        if ($d -gt $worst) { $worst = $d; $at = "$($b[$i].stop) $col" }
    }
}
Check "Light and Shade's passes switched off draw Unity's (every cell)" ($worst -lt 1e-6) ("worst {0:E1} {1}" -f $worst, $at)

# Switched on: what the shadow gave each probe, (shadowed - (flat - direct)) / direct.
function Lit($row, [string]$probe, [double]$nl) {
    $sun = 0.2126 * [double]$row.sunR + 0.7152 * [double]$row.sunG + 0.0722 * [double]$row.sunB
    $direct = $sun * $nl
    if ($direct -le 1e-6) { return [double]::NaN }
    return ([double]$row.$probe - ([double]$row.('flat_' + $probe) - $direct)) / $direct
}
$open = 1.0; $openAt = ''; $deep = 0.0; $deepAt = ''; $nlWorst = 0.0; $nlAt = ''
foreach ($row in $tables['real']) {
    $h = [double]$row.sun
    if ($h -lt 1.0) { continue }
    $e = $h * [Math]::PI / 180
    foreach ($p in @(@('wall000', [Math]::Cos($e)), @('roof', [Math]::Sin($e)), @('ground-sun', [Math]::Sin($e)))) {
        $v = Lit $row $p[0] $p[1]
        if ($v -lt $open) { $open = $v; $openAt = "$($row.stop) $($p[0])" }
    }
    $full = 1.0 - [double]$row.shadow
    $v = Lit $row 'ground-shade' ([Math]::Sin($e))
    $d = [Math]::Abs($v - $full)
    if ($d -gt $deep) { $deep = $d; $deepAt = "$($row.stop): {0:F3} for {1:F3}" -f $v, $full }
    if ($h -lt 15.0) {
        $sun = 0.2126 * [double]$row.sunR + 0.7152 * [double]$row.sunG + 0.0722 * [double]$row.sunB
        $up = 0.2126 * [double]$row.upR + 0.7152 * [double]$row.upG + 0.0722 * [double]$row.upB
        $nl = ([double]$row.'flat_ground-sun' - $up) / $sun
        $r = [Math]::Abs($nl / [Math]::Sin($e) - 1.0)
        if ($r -gt $nlWorst) { $nlWorst = $r; $nlAt = "$($row.stop): {0:F4} for {1:F4}" -f $nl, [Math]::Sin($e) }
    }
}
Check "  every open probe facing the sun gets all of it, 1 degree up (no acne)" ($open -gt 0.995) ("least {0:F4} ({1})" -f $open, $openAt)
Check "  the tower's shadow at its foot as deep as its strength, every height" ($deep -lt 0.01) ("worst off by {0:F4} ({1})" -f $deep, $deepAt)
Check "  the level ground's N.L is the sun's sine below 15 degrees (the 8-bit offset off)" ($nlWorst -lt 0.01) ("worst {0:P2} ({1})" -f $nlWorst, $nlAt)
Check "  the engine against the shader's formula within 0.2%" ($script:realEngine -lt 0.2) ("worst {0}%" -f $script:realEngine)

# The checks above hold the sky round the sun in the shade (-AureoleLight 0); the mod draws most of it
# in the lighting pass, through the sun's shadow: the engine against the formula with it.
$log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench -Systems colour -RenderItProfile 'REAL Light' -HeldFrom 10.71 `
    -Passes real -Tag "_aureole" -Out $Out -ShadowDistance $ShadowDistance 2>&1
$engine = $log | Where-Object { $_ -like '*the engine against*' }
$aureoleEngine = if ($engine -match 'worst ([0-9.]+)%') { [double]$Matches[1] } else { [double]::NaN }
Check "  with the aureole drawn in the pass, the engine against the formula within 0.2%" ($LASTEXITCODE -eq 0 -and $aureoleEngine -lt 0.2) ($engine -replace '^\S+\s+', '')
$noonB = $tables['builtin'] | Where-Object { $_.stop -eq 'noon' }; $noonR = $tables['real'] | Where-Object { $_.stop -eq 'noon' }
$midLit = Lit $noonR 'canyon-sunward-mid' ([Math]::Cos([double]$noonR.sun * [Math]::PI / 180) )
Check "  the canyon's sunward wall 4.7 m over a shadow's edge at noon keeps its sun (no edge moved)" ($midLit -gt 0.995 -and [double]$noonR.'canyon-sunward-mid' -ge [double]$noonB.'canyon-sunward-mid') ("lit {0:F4}; {1:F2} (Unity's {2:F2})" -f $midLit, [double]$noonR.'canyon-sunward-mid', [double]$noonB.'canyon-sunward-mid')

Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
