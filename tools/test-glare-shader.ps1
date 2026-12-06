# Glare (step 11e: UnityProject\Assets\RealLight\Glare.shader, RealLight\Lighting\GlarePass.cs) in
# Unity 5.6 (UnityProject\Assets\Editor\GlareShaderTest.cs): an HDR picture -- black, a dim ground
# over its lower half, a 4 x 4 spot 1000/800/600 bright -- through the pyramid as GlarePass builds it.
# Run after build-bundle.ps1 (it imports the shader):
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-glare-shader.ps1 [-Strength 0.04]
#
# Checked: the picture's light kept (its sum within 1%: moved, not made); the spot keeps 1 - the
# strength of its own and gets a little back; the light round it falls with distance and reaches far
# (100 px); strength 0 leaves the picture as it was; a uniform picture stays uniform (within 0.2%);
# alpha untouched.

param(
    [double]$Strength = 0.04,
    [string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe"
)
. (Join-Path $PSScriptRoot "unity-api.ps1")

$project = Join-Path $PSScriptRoot "..\UnityProject"
$inv = [System.Globalization.CultureInfo]::InvariantCulture
$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}

[System.IO.File]::WriteAllLines((Join-Path $project "glare-test-input.txt"), @("strength " + $Strength.ToString("R", $inv)))
$out = Join-Path $project "glare-test-output.txt"
if (Test-Path $out) { Remove-Item $out -Force }
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "GlareShaderTest.Run",
    "-logFile", "`"$(Join-Path $project 'glare-test.log')`"")
Test-UnityApi (Join-Path $project 'glare-test.log')
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\glare-test.log"; exit 1 }
$got = Get-Content $out
$got | ForEach-Object { Write-Host "      $_" }
if ($got | Where-Object { $_ -like "EXCEPTION*" -or $_ -like "*MISSING*" -or $_ -like "*supported=False*" }) { Write-Host "FAIL  the editor run"; exit 1 }

function Fields([string]$line) {
    $q = $line.Split(' '); $f = @{}
    for ($i = 1; $i -lt $q.Length - 1; $i++) {
        if ($q[$i] -match '^[a-z]') {
            $vals = @(); $j = $i + 1
            while ($j -lt $q.Length -and $q[$j] -notmatch '^[a-z]') { $vals += [double]::Parse($q[$j], $inv); $j++ }
            $f[$q[$i]] = $vals; $i = $j - 1
        }
    }
    return $f
}

$spot = Fields ($got | Where-Object { $_ -like 'spot sum *' })
$zero = Fields ($got | Where-Object { $_ -like 'spot0 sum *' })
$kept = $spot['sum'][1] / $spot['sum'][0] - 1.0
Check "the light kept: moved, not made" ([Math]::Abs($kept) -lt 0.01) ("sum {0:F0} -> {1:F0} ({2:+0.00%;-0.00%})" -f $spot['sum'][0], $spot['sum'][1], $kept)
$c0 = $spot['centre'][0]; $c1 = $spot['centre'][1]
Check "  the spot keeps 1 - the strength of its own, and a little back" ($c1 -ge $c0 * (1.0 - $Strength) -and $c1 -lt $c0) ("{0:F1} -> {1:F1} (at least {2:F1})" -f $c0, $c1, ($c0 * (1.0 - $Strength)))
$rings = 'at4', 'at8', 'at16', 'at32', 'at64', 'at100', 'at130'
$vals = $rings | ForEach-Object { $spot[$_][0] }
$falls = $true; for ($i = 1; $i -lt $vals.Count; $i++) { if (-not ($vals[$i] -lt $vals[$i - 1])) { $falls = $false } }
Check "  the light round it falls with distance and reaches far" ($falls -and $vals[5] -gt 0.0) (($rings | ForEach-Object { "{0} {1:G3}" -f $_, $spot[$_][0] }) -join ', ')
$z = [Math]::Abs($zero['sum'][1] / $zero['sum'][0] - 1.0)
$zr = ($rings | ForEach-Object { [Math]::Abs($zero[$_][0]) } | Measure-Object -Maximum).Maximum
Check "  strength 0: the picture as it was" ($z -lt 1e-4 -and [Math]::Abs($zero['centre'][1] - $zero['centre'][0]) -lt 1e-3 -and $zr -lt 1e-4) ("sum off by {0:E1}, rings {1:E1}" -f $z, $zr)
$nq = ($got | Where-Object { $_ -like 'nan before *' }).Split(' ')
$nb = [int]$nq[2]; $na = [int]$nq[4]; $nw = [double]::Parse($nq[6], $inv)
Check "  a NaN and an infinity in the picture: not spread (no black squares)" ($nb -eq 2 -and $na -le $nb -and $nw -lt 1e-3) ("pixels no number {0} -> {1}; every other pixel as without them within {2:P3}" -f $nb, $na, $nw)
$uq = ($got | Where-Object { $_ -like 'uniform worst *' }).Split(' ')
$uw = [double]::Parse($uq[2], $inv)
Check "  a uniform picture stays uniform" ($uw -lt 0.002) ("worst {0:P3}" -f $uw)
Check "  alpha untouched" ($spot['alpha'][0] -eq $spot['was'][0] -and [double]::Parse($uq[4], $inv) -eq [double]::Parse($uq[6], $inv)) ("{0} (was {1})" -f $spot['alpha'][0], $spot['was'][0])

$aq = ($got | Where-Object { $_ -like 'nightair *' }).Split(' ')
$share = [double]::Parse($aq[2], $inv); $want = [double]::Parse($aq[4], $inv)
$near = [double]::Parse($aq[8], $inv); $far = [double]::Parse($aq[10], $inv)
Check "the night air: the city's light added over the sky at its share (a normalised blur), every pixel a number" `
    ($aq[6] -eq 'True' -and [Math]::Abs($share / $want - 1.0) -lt 0.1) ("added {0:P2} of the picture's light for {1:P0}" -f $share, $want)
Check "  most just over the lit ground, less high up" ($near -gt $far -and $near -gt 0) ("just over it {0:F5}, at the top {1:F5}" -f $near, $far)
$lq = ($got | Where-Object { $_ -like 'nightlamp *' }).Split(' ')
$r1 = [double]::Parse($lq[2], $inv); $r15 = [double]::Parse($lq[5], $inv)
Check "  round one bright lamp: round, not the widest level's texels as squares (diagonals over axes, 1 and 1.5 texels out)" `
    ($r1 -gt 0.8 -and $r1 -lt 1.25 -and $r15 -gt 0.8 -and $r15 -lt 1.25) ("{0:F2} / {1:F2}" -f $r1, $r15)

Remove-Item (Join-Path $project "glare-test-input.txt"), (Join-Path $project "glare-test-output.txt") -ErrorAction SilentlyContinue
Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
