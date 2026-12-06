# Relief from the texture (BuildingSurface.shader) against the exact answer: the real shader in Unity 5.6
# on a wall whose height is a known sine (UnityProject\Assets\Editor\ReliefShaderTest.cs). With one sun
# and no ambient each pixel / albedo is N.L, and the height's slope says what N is:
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

Remove-Item $out -ErrorAction SilentlyContinue
Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
