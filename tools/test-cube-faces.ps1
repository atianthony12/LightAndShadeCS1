# The sky cubes' faces drawn without a camera (RealLight\Lighting\CubeFaces.cs, 2026-12-12) against Camera.RenderToCubemap
# of the same skybox material, as the cubes drew before: every face, mips 0 and 2, a busy test shader and both real sky
# shaders, at 128 and 64 px. Unity 5.6 (tools\cube-faces\CubeFacesTest.cs); the runner copies it and CubeFaces.cs into
# the project for the run and takes both out after (the test needs the mod's CubeFaces, so neither may stay in the
# project: without the other it does not compile, and then no bundle or editor test builds).
# Also CubeInputs.cs (2026-12-18; where a hidden camera still draws the cubes, Metal): it lists every global the two sky
# shaders read, keeps the cube while none moved, and is due when any one did.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-cube-faces.ps1
param([string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe")
. (Join-Path $PSScriptRoot "unity-api.ps1")
$project = Join-Path $PSScriptRoot "..\UnityProject"
$copy = Join-Path $project "Assets\Editor\CubeFacesCopy.cs"
$test = Join-Path $project "Assets\Editor\CubeFacesTest.cs"
$inputs = Join-Path $project "Assets\Editor\CubeInputsCopy.cs"
Copy-Item (Join-Path $PSScriptRoot "..\RealLight\Lighting\CubeFaces.cs") $copy -Force
Copy-Item (Join-Path $PSScriptRoot "cube-faces\CubeFacesTest.cs") $test -Force
Copy-Item (Join-Path $PSScriptRoot "..\RealLight\Lighting\CubeInputs.cs") $inputs -Force
$out = Join-Path $project "cube-faces-output.txt"
if (Test-Path $out) { Remove-Item $out -Force }
$log = Join-Path $project "cube-faces.log"
try {
    $proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
        $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "CubeFacesTest.Run", "-logFile", "`"$log`"")
} finally {
    foreach ($f in $copy, $test, $inputs) {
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
# The globals the two shaders read: every float4 / sampler declared by them and by what they include, but those only other
# shaders use (the wash, the sky's own parameters, the night floor) and the tables' constants, which move with the tables.
$listed = @((($got -match '^inputs listed ') -replace '^inputs listed ', '') -split ' ' | Where-Object { $_ })
$others = '^_RL(SkyWash|SkyParams|SkyFloor[HMT]?|SkyDome(Old|New)|Atmo[A-Z]\w*)$'
$read = @()
foreach ($n in "SkyReflection.shader", "SkyLightCube.shader", "SkyLight.cginc", "RealSky.cginc", "Atmosphere.cginc") {
    foreach ($m in [regex]::Matches([IO.File]::ReadAllText((Join-Path $project "Assets\RealLight\$n")), '(?m)^\s*(?:uniform\s+)?(?:float[234]?|sampler[23]D|samplerCUBE)\s+(_RL\w+)\s*;')) { $read += $m.Groups[1].Value }
}
$missing = @($read | Where-Object { $listed -cnotcontains $_ -and $_ -cnotmatch $others })
Check ($read.Count -ge 25 -and $missing.Count -eq 0) "CubeInputs lists every global the sky shaders read ($($read.Count) declared, $($listed.Count) listed)$(if ($missing) { ': missing ' + ($missing -join ', ') })"
$moved = @($got -match '^inputs moved ')
Check ($moved.Count -eq 87 -and @($moved -notmatch 'due True kept True$' -notmatch '_RLAtmo\.z ').Count -eq 0) "any one input 1% off is due, 0.2% off is kept ($($moved.Count) tried)"
Check (@($got -match '^inputs moved _RLAtmo\.z due False kept True$').Count -eq 1) "the camera's height alone keeps the cube"
foreach ($want in "inputs never-drawn same False", "inputs still same True True", "inputs heartbeat same False", "inputs forgotten same False",
                  "inputs sun 40 0 True 0.08 True 0.3 True 0.4 False", "inputs sun 5 0 True 0.08 False 0.3 False 0.4 False", "inputs sun -4 0 True 0.08 False 0.3 False 0.4 False") {
    Check ($got -ccontains $want) $want
}
if ($failed -gt 0) { Write-Host "$failed FAILED"; exit 1 }
Write-Host "ALL PASS ($UnityApi)"
