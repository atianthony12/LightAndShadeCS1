# The Cubemap sky without the game's classic fog (2026-12-13): RealLight/Sky pass 6 against the classic fog's formula on sky
# pixels (the cube toward the fog colour below the fog height), the scene untouched, two render sizes; and RealLight/CubeCopy
# (the cube copied for Real Glass's water) through CubeFaces against the cube. Unity 5.6
# (tools\cubemap-sky\CubemapSkyTest.cs); the runner copies it and CubeFaces.cs into the Unity project for the run only (left
# there alone it would not compile, and no bundle or editor test would build). Run after build-bundle.ps1 -Only win.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-cubemap-sky.ps1
param([string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe")
. (Join-Path $PSScriptRoot "unity-api.ps1")
$project = Join-Path $PSScriptRoot "..\UnityProject"
$copy = Join-Path $project "Assets\Editor\CubeFacesCopy.cs"
$test = Join-Path $project "Assets\Editor\CubemapSkyTest.cs"
Copy-Item (Join-Path $PSScriptRoot "..\RealLight\Lighting\CubeFaces.cs") $copy -Force
Copy-Item (Join-Path $PSScriptRoot "cubemap-sky\CubemapSkyTest.cs") $test -Force
$out = Join-Path $project "cubemap-sky-output.txt"
if (Test-Path $out) { Remove-Item $out -Force }
$log = Join-Path $project "cubemap-sky.log"
try {
    $proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
        $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "CubemapSkyTest.Run", "-logFile", "`"$log`"")
} finally {
    foreach ($f in $copy, $test) {
        Remove-Item $f -Force -ErrorAction SilentlyContinue
        Remove-Item "$f.meta" -Force -ErrorAction SilentlyContinue
    }
}
Test-UnityApi $log
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\cubemap-sky.log"; exit 1 }
$got = Get-Content $out
$got | ForEach-Object { Write-Host "      $_" }
$failed = 0
function Check([bool]$ok, [string]$what) { if ($ok) { Write-Host "PASS  $what" } else { Write-Host "FAIL  $what"; $script:failed++ } }
$inv = [System.Globalization.CultureInfo]::InvariantCulture
Check (($got -match '^error').Count -eq 0) "no error"
Check (($got -match '^sky shader passes 7 supported True$').Count -eq 1) "RealLight/Sky has its 7 passes"
Check (($got -match '^cubecopy passes 1$').Count -eq 1) "RealLight/CubeCopy has its pass"
foreach ($l in ($got -match '^sky \d')) {
    if ($l -match '^sky (\S+) scene (\d+) changed (\d+) skypixels (\d+) inband (\d+) off (\d+) worst (\S+)') {
        Check ([int]$Matches[2] -gt 1000 -and [int]$Matches[3] -eq 0) "$($Matches[1]): the scene untouched ($($Matches[3]) of $($Matches[2]) changed)"
        Check ([int]$Matches[4] -gt 1000 -and [int]$Matches[5] -gt 50) "$($Matches[1]): sky pixels checked ($($Matches[4])), $($Matches[5]) in the fog band"
        Check ([int]$Matches[6] -eq 0) "$($Matches[1]): every sky pixel = the classic fog's sky within 0.01 (worst $($Matches[7]))"
    } else { Check $false "unreadable: $l" }
}
$c = @($got -match '^copy drawn True worst (\S+)')
Check ($c.Count -eq 1 -and [double]::Parse(($c[0] -split ' ')[-1], $inv) -lt 0.002) "the water's copy = the cubemap's faces"
if ($failed -gt 0) { Write-Host "$failed FAILED"; exit 1 }
Write-Host "ALL PASS ($UnityApi)"
