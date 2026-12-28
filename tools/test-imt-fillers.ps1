# Intersection Marking Tool's flat fillers far away under the TAA's jitter (RealLight\Performance\ImtDecals.cs, 2026-12-20):
# IMT's own filler material, out of the INSTALLED mod's DLL (nothing of it is kept in this repo), on a flat road in Unity
# 5.6, eight frames of the jitter. As IMT has it (a box 1 m tall) it must blink far away -- or this test proves nothing --
# and with the box grown as the mod grows it the light must move no more than with a box so tall that nothing fades (3%).
# The same for the box of the far fillers the mod draws itself (ImtDecals.FarHeight), at half and twice the size too, as Dynamic Resolution renders.
# The runner copies the test and ImtDecals.cs into the project for the run and takes them out after. ~1 min.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-imt-fillers.ps1
param(
    [string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe",
    [string]$Imt = "C:\Program Files (x86)\Steam\steamapps\workshop\content\255710\2140418403\IntersectionMarkingTool.dll"
)
. (Join-Path $PSScriptRoot "unity-api.ps1")
if (-not (Test-Path $Imt)) { Write-Host "SKIPPED: Intersection Marking Tool is not installed"; exit 0 }
$project = Join-Path $PSScriptRoot "..\UnityProject"
$bundle = Join-Path $env:TEMP "imt-win-test.bundle"
$stream = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($Imt)).GetManifestResourceStream("IMT.Resources.imt-win")
$bytes = New-Object byte[] $stream.Length
[void]$stream.Read($bytes, 0, $bytes.Length)
[IO.File]::WriteAllBytes($bundle, $bytes)
$copies = @{
    (Join-Path $PSScriptRoot "..\RealLight\Performance\ImtDecals.cs") = (Join-Path $project "Assets\Editor\ImtDecalsCopy.cs")
    (Join-Path $PSScriptRoot "imt-fillers\ImtFillerTest.cs") = (Join-Path $project "Assets\Editor\ImtFillerTest.cs")
    (Join-Path $PSScriptRoot "imt-fillers\ImtGround.shader") = (Join-Path $project "Assets\Editor\ImtGround.shader")
}
foreach ($c in $copies.GetEnumerator()) { Copy-Item $c.Key $c.Value -Force }
$out = Join-Path $project "imt-fillers-output.txt"
if (Test-Path $out) { Remove-Item $out -Force }
$log = Join-Path $project "imt-fillers.log"
try {
    $env:IMT_BUNDLE = $bundle
    $proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
        $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "ImtFillerTest.Run", "-logFile", "`"$log`"")
} finally {
    foreach ($f in $copies.Values) { Remove-Item $f, "$f.meta" -Force -ErrorAction SilentlyContinue }
    Remove-Item $bundle -Force -ErrorAction SilentlyContinue
}
Test-UnityApi $log
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\imt-fillers.log"; exit 1 }
$got = Get-Content $out
$got | ForEach-Object { Write-Host "      $_" }
$inv = [Globalization.CultureInfo]::InvariantCulture
$failed = 0
function Check($ok, [string]$what) { if ($ok) { Write-Host "ok    $what" } else { Write-Host "FAIL  $what"; $script:failed++ } }
Check (@($got -like "EXCEPTION*").Count -eq 0) "the editor run"
$cases = foreach ($l in @($got -like "case *")) {
    $q = $l.Split(' ')
    [pscustomobject]@{ Pitch = $q[1]; Distance = [double]$q[2]; Name = $q[3]; Still = [double]::Parse($q[7], $inv); Least = [double]::Parse($q[9], $inv); Most = [double]::Parse($q[11], $inv) }
}
Check (@($cases).Count -eq 135) "135 cases drawn"
# Known limit: 4 km away in a picture 360 lines tall a pixel is 6 m, more than the 8 m a box may grow (MostGrowth: it must not
# reach the road over or under its own) can cover. Shown, not failed.
$known = @($cases | Where-Object { $_.Name -eq 'far50' -and $_.Distance -eq 4000 })
foreach ($c in $known) { Write-Host ("known {0}, {1} m, {2} degrees: {3:P1} .. {4:P1}" -f $c.Name, $c.Distance, $c.Pitch, $c.Least, $c.Most) }
foreach ($c in $cases | Where-Object { $_.Name -match '^(grown|far)' -and $known -notcontains $_ }) {
    $like = "tall" + ($c.Name -replace '\D')
    $tall = $cases | Where-Object { $_.Name -eq $like -and $_.Pitch -eq $c.Pitch -and $_.Distance -eq $c.Distance }
    Check ($c.Still -gt 1 -and [Math]::Abs($c.Least - $tall.Least) -lt 0.03 -and [Math]::Abs($c.Most - $tall.Most) -lt 0.03) ($c.Name + ", {0} m, looking {1} degrees down: {2:P1} .. {3:P1} of the still picture (never fading: {4:P1} .. {5:P1})" -f $c.Distance, $c.Pitch, $c.Least, $c.Most, $tall.Least, $tall.Most)
}
$blink = @($cases | Where-Object { $_.Name -eq 'flat' -and $_.Distance -ge 1000 -and $_.Least -lt 0.5 })
Check ($blink.Count -gt 0) "IMT's own 1 m box blinks far away ($($blink.Count) far cases fall under half the light): the fault is there to fix"
Remove-Item $out -ErrorAction SilentlyContinue
if ($failed) { Write-Host "$failed FAILED"; exit 1 }
Write-Host "ALL PASS ($UnityApi)"
