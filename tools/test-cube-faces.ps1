# The sky cubes' faces drawn without a camera (RealLight\Lighting\CubeFaces.cs, 2026-12-12) against Camera.RenderToCubemap
# of the same skybox material, as the cubes drew before: every face, mips 0 and 2, a busy test shader and both real sky
# shaders, at 128 and 64 px. Unity 5.6 (tools\cube-faces\CubeFacesTest.cs); the runner copies it and CubeFaces.cs into
# the project for the run and takes both out after (the test needs the mod's CubeFaces, so neither may stay in the
# project: without the other it does not compile, and then no bundle or editor test builds).
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-cube-faces.ps1
param([string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe")
. (Join-Path $PSScriptRoot "unity-api.ps1")
$project = Join-Path $PSScriptRoot "..\UnityProject"
$copy = Join-Path $project "Assets\Editor\CubeFacesCopy.cs"
$test = Join-Path $project "Assets\Editor\CubeFacesTest.cs"
Copy-Item (Join-Path $PSScriptRoot "..\RealLight\Lighting\CubeFaces.cs") $copy -Force
Copy-Item (Join-Path $PSScriptRoot "cube-faces\CubeFacesTest.cs") $test -Force
$out = Join-Path $project "cube-faces-output.txt"
if (Test-Path $out) { Remove-Item $out -Force }
$log = Join-Path $project "cube-faces.log"
try {
    $proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
        $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "CubeFacesTest.Run", "-logFile", "`"$log`"")
} finally {
    foreach ($f in $copy, $test) {
        Remove-Item $f -Force -ErrorAction SilentlyContinue
        Remove-Item "$f.meta" -Force -ErrorAction SilentlyContinue
    }
}
Test-UnityApi $log
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\cube-faces.log"; exit 1 }
$got = Get-Content $out
$got | ForEach-Object { Write-Host "      $_" }
$failed = 0
function Check([bool]$ok, [string]$what) { if ($ok) { Write-Host "PASS  $what" } else { Write-Host "FAIL  $what"; $script:failed++ } }
$inv = [System.Globalization.CultureInfo]::InvariantCulture
Check (($got -match '^(error|missing)').Count -eq 0) "no error, every shader found"
$cubes = @($got -match '^cube ')
Check ($cubes.Count -eq 6) "6 cubes compared"
foreach ($l in $cubes) {
    if ($l -match '^cube (\S+) (\d+) refDrawn (\w+) drawn (\w+) restored (\w+) worst (\S+) over (\d+) of (\d+) spread (\S+)') {
        $worst = [double]::Parse($Matches[6], $inv); $spread = [double]::Parse($Matches[9], $inv)
        Check ($Matches[3] -eq 'True' -and $Matches[4] -eq 'True' -and $Matches[5] -eq 'True') "$($Matches[1]) $($Matches[2]) px: both drawn, the active target put back"
        Check ([int]$Matches[7] -eq 0) "$($Matches[1]) $($Matches[2]) px: no pixel over 1/255 apart (worst $($Matches[6]))"
        if ($Matches[1] -eq 'CubeDirTest') { Check ($spread -gt 0.5) "CubeDirTest $($Matches[2]) px: the picture varies (spread $($Matches[9])): the comparison is not empty" }
    } else { Check $false "unreadable: $l" }
}
if ($failed -gt 0) { Write-Host "$failed FAILED"; exit 1 }
Write-Host "ALL PASS ($UnityApi)"
