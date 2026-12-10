# Relief from the texture (BuildingSurface.shader) against the exact answer: the real shader in Unity 5.6
# on a wall whose height is a known sine (UnityProject\Assets\Editor\ReliefShaderTest.cs). With one sun
# and no ambient each pixel / albedo is N.L, and the height's slope says what N is. Then the relief's gates
# (an asset's own detailed normal map, a lit ACI) and their debug tint, pixel against pixel:
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-relief.ps1

param([string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe")
. (Join-Path $PSScriptRoot "unity-api.ps1")

$project = Join-Path $PSScriptRoot "..\UnityProject"
$inv = [System.Globalization.CultureInfo]::InvariantCulture
function D([string]$s) { return [double]::Parse($s, $inv) }
$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}

$out = Join-Path $project "relief-test-output.txt"
if (Test-Path $out) { Remove-Item $out -Force }
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "ReliefShaderTest.Run", "-logFile", "`"$(Join-Path $project 'relief-test.log')`"")
Test-UnityApi (Join-Path $project 'relief-test.log')
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\relief-test.log"; exit 1 }
$got = Get-Content $out
$bad = $got | Where-Object { $_ -like 'EXCEPTION*' }
if ($bad) { Write-Host "FAIL  $bad"; exit 1 }
$got | Where-Object { $_ -like 'shader*' } | Write-Host
$sun = ($got | Where-Object { $_ -like 'sun *' }).Split(' ')
$sx = D $sun[1]; $sy = D $sun[2]; $sz = D $sun[3]

# The wall faces -z, u runs along +x over 20 m; the height h = 0.5 + 0.2 sin(2 pi 8 u). The normal
# tilts k per unit of height step across a pixel (dh/dx x the pixel's size), away from +x going uphill.
function Exact([double]$u, [double]$k, [double]$pixel) {
    $slope = $k * $pixel * 0.2 * 2 * [math]::PI * 8 * [math]::Cos(2 * [math]::PI * 8 * $u) / 20.0
    $len = [math]::Sqrt(1 + $slope * $slope)
    return (-$slope * $sx - $sz) / $len
}

$flat = -$sz
foreach ($distance in 45.0, 90.0) {
    foreach ($relief in 0.0, 2.5, 7.5) {
        $rows = @($got | Where-Object { $_ -like 'read *' } | ForEach-Object { , ($_.Split(' ')) } |
            Where-Object { (D $_[1]) -eq $distance -and [math]::Abs((D $_[2]) - $relief) -lt 1e-6 })
        $worst = 0.0; $sum = 0.0; $sumWant = 0.0; $swing = 0.0; $sign = 0
        foreach ($r in $rows) {
            $u = D $r[3]; $nl = (D $r[4]) / (D $r[5])
            $want = Exact $u $relief (D $r[6])
            $worst = [math]::Max($worst, [math]::Abs($nl - $want))
            $sum += $nl
            $sumWant += $want
            $swing = [math]::Max($swing, [math]::Abs($nl - $flat))
            if (($nl - $flat) * ($want - $flat) -gt 0) { $sign++ }
        }
        # A tilted normal catches a little less on average (exactly so: the mean is held to the exact mean).
        $mean = $sum / $rows.Count
        $wantMean = $sumWant / $rows.Count
        $label = "at {0} m, tilt {1}" -f $distance, $relief
        Check ("$label : every point's N.L is the exact one") ($worst -lt 0.012) ("{0} points, worst off by {1:F4}, swing round flat +-{2:F3}" -f $rows.Count, $worst, $swing)
        Check ("$label : the wall's mean light is the exact one") ([math]::Abs($mean / $wantMean - 1) -lt 0.01) ("x{0:F4} of the exact mean, x{1:F4} of flat" -f ($mean / $wantMean), ($mean / $flat))
        if ($relief -gt 0) { Check ("$label : slopes toward the sun brighten") ($sign -ge $rows.Count - 1) ("{0} of {1}" -f $sign, $rows.Count) }
    }
}

$glass = @($got | Where-Object { $_ -like 'glass *' } | ForEach-Object { , ($_.Split(' ')) })
$worstGlass = 0.0
foreach ($r in $glass) { if ((D $r[3]) -gt 1e-4) { $worstGlass = [math]::Max($worstGlass, [math]::Abs((D $r[2]) / (D $r[3]) - 1)) } }
Check "glass is untouched at the deepest relief" (($glass.Count -gt 0) -and ($worstGlass -lt 0.01)) ("{0} points, worst x{1:F4} off the same pixel without it" -f $glass.Count, (1 + $worstGlass))

# The relief's gates (RLReliefGate in Ports\RLSurface.cginc). Every check above ran with them at 0: the relief as it
# was. Below, the defaults (the "gates" line) against none, the same pixels: on BuildingSurface.shader, then on the
# two other building ports and the LOD copies' path of BuildingSurface (their lines start with Basement, NoBase, Lod).
function Off([double]$a, [double]$b) { if ([math]::Abs($b) -lt 1e-6) { return [math]::Abs($a - $b) } return [math]::Abs($a / $b - 1) }
$gates = ($got | Where-Object { $_ -like 'gates *' })
Write-Host "      the gates' defaults: $gates"

foreach ($who in "", "Basement", "NoBase", "Lod") {
    $tag = if ($who) { " [$who]" } else { " [Default]" }
    # The lines of this shader, its name taken off: the same fields for all three.
    function Lines([string]$kind) {
        $p = if ($who) { "$who $kind" } else { $kind }
        return @($got | Where-Object { $_ -like "$p *" } | ForEach-Object { , ($_.Substring($p.Length - $kind.Length).Split(' ')) })
    }
    if ($who) { $got | Where-Object { $_ -like "$who shader*" } | ForEach-Object { Write-Host "      $_" } }

    $plain = Lines "gate plain"
    $differ = @($plain | Where-Object { (D $_[5]) -ne (D $_[6]) }).Count
    $worst = 0.0; foreach ($r in $plain) { $worst = [math]::Max($worst, (Off (D $r[6]) (D $r[5]))) }
    Check "the gates on a wall with a flat own normal and no light: its relief unchanged$tag" (($plain.Count -eq 64) -and ($worst -lt 1e-6)) ("{0} points, {1} not bit for bit, worst x{2:F7}" -f $plain.Count, $differ, (1 + $worst))

    foreach ($wall in "own0.5", "lit1") {
        $rows = Lines "gate $wall"
        $worstOn = 0.0; $swing = 0.0
        foreach ($r in $rows) { $worstOn = [math]::Max($worstOn, (Off (D $r[5]) (D $r[3]))); $swing = [math]::Max($swing, (Off (D $r[4]) (D $r[3]))) }
        $what = if ($wall -eq "lit1") { "a lit ACI (blue 1)" } else { "an own normal tilted 0.5" }
        Check "the gates on $what take our relief off$tag" (($rows.Count -eq 16) -and ($worstOn -lt 0.002) -and ($swing -gt 0.01)) ("{0} points, with the gates worst x{1:F5} off the flat pixel; without them the relief swung it x{2:F3}" -f $rows.Count, (1 + $worstOn), (1 + $swing))
    }
    $rows = Lines "gate own0.1"
    $differ = @($rows | Where-Object { (D $_[4]) -ne (D $_[5]) }).Count
    $worst = 0.0; $swing = 0.0
    foreach ($r in $rows) { $worst = [math]::Max($worst, (Off (D $r[5]) (D $r[4]))); $swing = [math]::Max($swing, (Off (D $r[4]) (D $r[3]))) }
    Check "the gates on an own normal tilted 0.1 (under the fade's start): the relief unchanged$tag" (($rows.Count -eq 16) -and ($worst -lt 1e-6) -and ($swing -gt 0.05)) ("{0} points, {1} not bit for bit, worst x{2:F7}; the relief swings it x{3:F3}" -f $rows.Count, $differ, (1 + $worst), (1 + $swing))

    # The debug tint: the final pass's colour with the switch off and on.
    foreach ($case in "plain", "glasslit", "own0.5-relief0") {
        $rows = Lines "debug $case"
        $worst = 0.0
        foreach ($r in $rows) { for ($c = 0; $c -lt 3; $c++) { $worst = [math]::Max($worst, (Off (D $r[6 + $c]) (D $r[3 + $c]))) } }
        $why = switch ($case) { "plain" { "nothing taken" } "glasslit" { "lit glass: no relief to take" } default { "the relief off" } }
        Check "debug tint: no change where the gates took nothing ($why)$tag" (($rows.Count -eq 16) -and ($worst -lt 1e-5)) ("{0} points, worst x{1:F7}" -f $rows.Count, (1 + $worst))
    }
    foreach ($case in "own0.5", "lit1") {
        $rows = Lines "debug $case"
        $worstG = 0.0; $redUp = 0
        foreach ($r in $rows) {
            $worstG = [math]::Max($worstG, [math]::Abs((D $r[7]) / (D $r[4]) - 0.2))
            if (((D $r[6]) -gt (D $r[3]) * 1.5) -and ((D $r[8]) -gt (D $r[5]) * 1.5)) { $redUp++ }
        }
        Check "debug tint: magenta where the gates took the whole share ($case)$tag" (($rows.Count -eq 16) -and ($worstG -lt 0.005) -and ($redUp -eq 16)) ("{0} points, green x0.2 within {1:F4}, red and blue up on {2}" -f $rows.Count, $worstG, $redUp)
    }
}

Remove-Item $out -ErrorAction SilentlyContinue
Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
