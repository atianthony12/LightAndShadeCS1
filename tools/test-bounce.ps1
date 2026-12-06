# The bounce's real colour (step 11b: Lighting\IndirectLight.cs, UnityProject\Assets\RealLight\Indirect.shader
# -- the shade by pixel reading the last frame's picture) on the light bench:
#
#   dotnet build RealLight/RealLight.csproj -p:Deploy=false
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-bounce.ps1
#
# Bench runs of the light the mod draws ('colour', Light and Shade's passes, the probe), read from the
# game-like views, the walls and ground in the albedos the shade by pixel guesses. Each view is
# drawn without the pass (its picture kept as the history), with it and no history (the guess),
# then frame after frame with the history (the first reads the picture without the pass: one
# bounce), and once more through a last frame's camera 15 m to the side. Checked:
#   - one bounce from the history reads as the guess (the same albedos), every view probe;
#   - the further bounces settle (the last two frames alike) and stay within half the first's
#     change (each passes through an albedo; they also darken: a neighbour the shade by pixel
#     darkened throws back less than the guess said -- a deep canyon's back wall at 2 degrees -9%);
#   - a last frame's camera elsewhere reads as a still one (the reprojection);
#   - the canyon's sun-facing row in brick red puts red into the street as physics says: the
#     change's R:G:B against the guess = (red - the guess's albedo) x the light on that row;
#   - a NaN drawn over 200 pixels of the picture after the final pass (a bad pixel from any shader)
#     stays on those pixels frame after frame (before the history kept it out: 526,000 pixels by
#     the sixth frame -- the author's city turned black, 2026-10-25).

param(
    [string]$Out = (Join-Path $env:TEMP "reallight-test-bounce"),
    [string]$Stops = 'am+02.0,am+06.0,am+17.0,noon,pm+10.0',
    [int]$Frames = 4
)

$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}

$bench = Join-Path $PSScriptRoot "bench.ps1"
$common = @('-Systems', 'colour', '-RenderItProfile', 'REAL Light', '-HeldFrom', '10.71', '-Passes', 'real', '-Shade', 'probe', '-Indirect', 'on',
            '-BenchAlbedo', 'guess', '-Bounce', $Frames, '-OnlyStops', $Stops, '-Out', $Out)
$red = @(0.45, 0.12, 0.08)

$log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench @common -BounceMove 15 -BounceNaN 6 -Tag _guess 2>&1
Check "bench, the guessed albedos" ($LASTEXITCODE -eq 0) (($log | Where-Object { $_ -like '*the engine against*' }) -replace '^\S+\s+', '')
$t = Import-Csv (Join-Path $Out "colour_guess-views.tsv") -Delimiter "`t"
$names = @($t[0].PSObject.Properties.Name | Where-Object { $_ -like 'v-*' -and $_ -notlike '*_[RGB]' })

$parity = 0.0; $parityAt = ''; $settle = 0.0; $settleAt = ''; $further = 0.0; $furtherAt = ''; $moved = 0.0; $movedAt = ''
foreach ($r in $t) {
    foreach ($n in $names) {
        $v = [double]$r.$n
        $guess = [double]$r."i_$n" - $v; $one = [double]$r."h1_$n" - $v
        $d = [Math]::Abs($one - $guess) / $v
        if ($d -gt $parity) { $parity = $d; $parityAt = "$($r.stop) $n`: {0:F4} for {1:F4}" -f $one, $guess }
        $d = [Math]::Abs([double]$r."hn_$n" - [double]$r."hp_$n") / $v
        if ($d -gt $settle) { $settle = $d; $settleAt = "$($r.stop) $n" }
        # Each further bounce passes through an albedo (the guess's at most 0.4): all of them together
        # stay within half the first bounce's change (plus 1.5% of the light). Where the first change
        # nets out near zero (sky hidden against the bounce), the further darkening is what the light
        # allows: measured 2026-11-12 at am+02.0 v-away-low -1.64% of its light on a first change of
        # +0.4% (the same -1.67% with LightParams.DuskLight 0, on +1.4%: it passed there at x1.00);
        # settled (the last two frames 0.007% apart) and darkening, as above: not noise, not a sign
        # error. It needs 1.43% of the light: 1.5%.
        $d = [Math]::Abs([double]$r."hn_$n" - [double]$r."h1_$n") / (0.5 * [Math]::Abs($one) + 0.015 * $v)
        if ($d -gt $further) { $further = $d; $furtherAt = "$($r.stop) $n`: {0:F4} on {1:F4}" -f ([double]$r."hn_$n" - [double]$r."h1_$n"), $one }
        $d = [Math]::Abs([double]$r."m1_$n" - [double]$r."h1_$n") / $v
        if ($d -gt $moved) { $moved = $d; $movedAt = "$($r.stop) $n`: {0:F4} for {1:F4}" -f ([double]$r."m1_$n" - $v), $one }
    }
}
Check "  one bounce from the history reads as the guess (the same albedos), every view probe" ($parity -lt 0.005) ("worst {0:P2} of its light ({1})" -f $parity, $parityAt)
Check "  the further bounces settle by frame $Frames" ($settle -lt 0.002) ("last two frames apart by {0:P3} at most ({1})" -f $settle, $settleAt)
Check "  the further bounces within half the first's change (+1.5% of the light)" ($further -le 1.0) ("x{0:F2} of that at most ({1})" -f $further, $furtherAt)
Check "  a last frame's camera 15 m to the side reads as a still one" ($moved -lt 0.01) ("worst {0:P2} of its light ({1})" -f $moved, $movedAt)

$nan = @(Import-Csv (Join-Path $Out "colour_guess-nan.tsv") -Delimiter "`t")
$drawn = @($nan | Where-Object { $_.frame -eq '1' } | ForEach-Object { [int]$_.pixels } | Sort-Object -Unique)
$most = ($nan | ForEach-Object { [int]$_.pixels } | Measure-Object -Maximum).Maximum
Check "  a NaN on a few pixels of the picture stays on them ($($nan.Count) frames over every view)" ($drawn.Count -eq 1 -and $drawn[0] -gt 0 -and $most -eq $drawn[0]) `
    ("drawn on {0} pixels, at most {1} pixels no number in any frame" -f ($drawn -join '/'), $most)

$log = & powershell -NoProfile -ExecutionPolicy Bypass -File $bench @common -Sunward ($red -join ',') -Tag _red 2>&1
Check "bench, the canyon's sun-facing row brick red" ($LASTEXITCODE -eq 0) (($log | Where-Object { $_ -like '*the engine against*' }) -replace '^\S+\s+', '')
$t = Import-Csv (Join-Path $Out "colour_red-views.tsv") -Delimiter "`t"
# The guess's wall albedo (LightFrame.WallColour x WallAlbedo), as bench.ps1 printed it.
$alb = ($log | Where-Object { $_ -like 'albedos: walls*' }) -replace '^albedos: walls ([0-9.]+)/([0-9.]+)/([0-9.]+),.*$', '$1 $2 $3'
$guessAlb = @($alb.Split(' ') | ForEach-Object { [double]$_ })
$worst = 0.0; $worstAt = ''
foreach ($r in $t) {
    # The light on the red row: its probes' picture over its albedo, low and half-way up.
    $light = foreach ($c in 0..2) {
        $ch = @('R', 'G', 'B')[$c]
        (([double]$r."v-front-low_$ch" + [double]$r."v-front-mid_$ch") / 2) / $red[$c]
    }
    $want = foreach ($c in 0..2) { ($red[$c] - $guessAlb[$c]) * $light[$c] }
    $have = foreach ($ch in 'R', 'G', 'B') { [double]$r."h1_v-street_$ch" - [double]$r."i_v-street_$ch" }
    $rg = ($have[0] / $have[1]) / ($want[0] / $want[1]) - 1.0
    $bg = ($have[2] / $have[1]) / ($want[2] / $want[1]) - 1.0
    $d = [Math]::Max([Math]::Abs($rg), [Math]::Abs($bg))
    if ($d -gt $worst -or $have[0] -le 0 -or $have[1] -ge 0) {
        $worst = [Math]::Max($d, $worst)
        $worstAt = "$($r.stop): R:G:B {0:F2}:1:{1:F2} for {2:F2}:1:{3:F2}" -f ($have[0] / -$have[1]), ($have[2] / -$have[1]), ($want[0] / -$want[1]), ($want[2] / -$want[1])
    }
    if ($have[0] -le 0 -or $have[1] -ge 0) { $worst = 9.9 }
}
Check "  the street takes the red row's red as its light and albedo say (R:G:B of the change)" ($worst -lt 0.15) ("worst {0:P0} off ({1})" -f $worst, $worstAt)

Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
