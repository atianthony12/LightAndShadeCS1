# The visibility bitmask (step 11b: UnityProject\Assets\RealLight\Indirect.shader -- a surface the
# shade by pixel meets hides the sky only as deep behind it as it is) on the light bench:
#
#   dotnet build RealLight/RealLight.csproj -p:Deploy=false
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-shade-halo.ps1
#
# The game-like views read the shade by pixel's own hidden share (bench -Indirect debug
# -IndirectDebug 2) against ray casts within its reach (the bench's truth), with a tree in the yard
# (a 6 m crown on a 0.4 m trunk, its normals' alpha 0 as the game's trees write it) and the ground
# behind it and beside it. Drawn twice: as the mod draws (IndirectLight's thicknesses) and with the
# tree as solid as a building (the horizon as it was). Checked:
#   - the ground behind the tree loses no more sky than the tree really hides (+3% of the
#     hemisphere): no dark halo; solid, the same ground read 37-85% hidden;
#   - the ground beside it and every building probe (tower, canyon) read the same both ways: the
#     thin thickness touches only what the game marks thin;
#   - the canyon's walls within 4% of the truth (the horizon kept for buildings: a roof seen over
#     a street hides the wall under it, which the screen does not show).

param(
    [string]$Out = (Join-Path $env:TEMP "reallight-test-shade-halo"),
    [string]$Stop = 'noon'
)

$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}

$bench = Join-Path $PSScriptRoot "bench.ps1"
$common = @('-Systems', 'colour', '-RenderItProfile', 'REAL Light', '-HeldFrom', '10.71', '-Passes', 'real', '-Shade', 'probe',
            '-Indirect', 'debug', '-IndirectDebug', '2', '-Halo', '-OnlyStops', $Stop, '-Out', $Out)

function Hidden([string]$tag) {
    $v = Import-Csv (Join-Path $Out "colour$tag-views.tsv") -Delimiter "`t" | Select-Object -First 1
    $h = @{}
    foreach ($n in @($v.PSObject.Properties.Name | Where-Object { ($_ -like 'v-*' -or $_ -like 'h-*') -and $_ -notlike '*_[RGB]' })) {
        $h[$n] = [double]$v."i_$n" - [double]$v.$n
    }
    return $h
}

$log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench @common -Tag _halo 2>&1
Check "bench, the shade by pixel as the mod draws it" ($LASTEXITCODE -eq 0) (($log | Where-Object { $_ -like '*the engine against*' }) -replace '^\S+\s+', '')
$log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench @common -ThinThickness 1e6 -Tag _solid 2>&1
Check "bench, the tree as solid as a building" ($LASTEXITCODE -eq 0) (($log | Where-Object { $_ -like '*the engine against*' }) -replace '^\S+\s+', '')

$mod = Hidden '_halo'
$solid = Hidden '_solid'
$truth = @{}
foreach ($r in (Import-Csv (Join-Path $Out "colour_halo-truth.tsv") -Delimiter "`t")) { $truth[$r.probe] = [double]$r.hidden }

$behind = @($mod.Keys | Where-Object { $_ -like 'h-behind-*' } | Sort-Object)
$worst = -1.0; $at = ''
foreach ($n in $behind) {
    $d = $mod[$n] - $truth[$n]
    if ($d -gt $worst) { $worst = $d; $at = "$n {0:P1} for {1:P1}; solid {2:P1}" -f $mod[$n], $truth[$n], $solid[$n] }
}
Check "  the ground behind the tree: no more hidden than the truth + 3%" ($behind.Count -eq 3 -and $worst -le 0.03) ("worst +{0:P1} ({1})" -f $worst, $at)
$halo = @($behind | ForEach-Object { $solid[$_] - $truth[$_] } | Measure-Object -Minimum).Minimum
Check "  ... where the tree as solid read a halo" ($halo -gt 0.2) ("solid: at least +{0:P0} over the truth" -f $halo)

$same = 0.0; $sameAt = ''
foreach ($n in @($mod.Keys | Where-Object { $_ -notlike 'h-behind-*' })) {
    $d = [Math]::Abs($mod[$n] - $solid[$n])
    if ($d -ge $same) { $same = $d; $sameAt = $n }
}
Check "  beside the tree and every building probe: the same both ways" ($same -lt 0.001) ("apart by {0:P2} at most ({1})" -f $same, $sameAt)

$walls = 0.0; $wallsAt = ''
foreach ($n in 'v-back-low', 'v-back-mid', 'v-front-low', 'v-front-mid') {
    $d = [Math]::Abs($mod[$n] - $truth[$n])
    if ($d -ge $walls) { $walls = $d; $wallsAt = "$n {0:P1} for {1:P1}" -f $mod[$n], $truth[$n] }
}
Check "  the canyon's walls within 4% of the truth" ($walls -le 0.04) ("worst {0:P1} off ({1})" -f $walls, $wallsAt)

Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
