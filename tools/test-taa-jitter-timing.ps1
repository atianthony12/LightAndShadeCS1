# Does the anti-aliasing's jitter land on the render it is set for? (2026-12-09, the 0.1.2 release sweep.) TemporalAA sets
# its jitter in OnPreRender since 0.1.2 (after the culling: the paused shadow flicker), where Unity's documentation says a
# camera's viewing parameters "only take effect the next frame". Runs UnityProject\Assets\Editor\JitterTimingProbe.cs in the
# Unity 5.6 editor: a hard edge drawn with a +2 / -2 px jitter alternating, set in OnPreCull (0.1.1's way) and in
# OnPreRender (0.1.2's), on legacy deferred lighting (the game's), deferred shading and forward, the camera enabled and
# disabled (drawn by hand, as Dynamic Resolution and Lumina draw it). PASS: every OnPreRender render moves exactly as the
# OnPreCull one does, by its own render's jitter (no lag, never unmoved).
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-taa-jitter-timing.ps1
#   $env:REALLIGHT_UNITY_API = "GLCore"; powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-taa-jitter-timing.ps1

param([string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe")
. (Join-Path $PSScriptRoot "unity-api.ps1")

$project = (Resolve-Path (Join-Path $PSScriptRoot "..\UnityProject")).Path
$out = Join-Path $project "jitter-timing-output.txt"
$log = Join-Path $project "jitter-timing.log"
if (Test-Path $out) { Remove-Item $out -Force }
$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    $UnityBatch, "-quit", "-projectPath", "`"$project`"", "-executeMethod", "JitterTimingProbe.Run", "-logFile", "`"$log`"")
Test-UnityApi $log
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see UnityProject\jitter-timing.log"; exit 1 }

$lines = @(Get-Content $out)
$lines | ForEach-Object { Write-Host $_ }
$fail = 0
$moves = @{}
foreach ($line in $lines) {
    if ($line -match '^ERROR') { $fail++ }
    if ($line -match '^(?<case>.+) (?<mode>none|precull|prerender|keep) callbacks .*\| jitter:moved (?<moved>[^|]+)\|') {
        $moves["$($Matches['case'])|$($Matches['mode'])"] = $Matches['moved'].Trim()
    }
}

$cases = @($moves.Keys | ForEach-Object { $_.Split('|')[0] } | Sort-Object -Unique)
if ($cases.Count -lt 6) { Write-Host "FAIL  expected 6 cases (3 paths x camera on / off), read $($cases.Count)"; $fail++ }
foreach ($case in $cases) {
    $pre = $moves["$case|precull"]; $now = $moves["$case|prerender"]
    $moved = @($now -split ' ' | ForEach-Object { [double]($_.Split(':')[1]) })
    $still = @($moved | Where-Object { [math]::Abs($_) -lt 1.75 }).Count
    if ($now -ne $pre -or $still -gt 0) {
        Write-Host "FAIL  $case : OnPreRender '$now' vs OnPreCull '$pre' ($still render(s) not moved by their jitter)"
        $fail++
    } else {
        $how = if ($case -like "disabled-camera*") { " (the camera drawn by hand, as Dynamic Resolution / Lumina draw it)" } else { "" }
        Write-Host "ok    $case$how : the jitter set in OnPreRender lands on that render, as OnPreCull's ($now)"
    }
}

if ($fail -gt 0) { Write-Host "FAIL  $fail problem(s)"; exit 1 }
Write-Host "PASS  test-taa-jitter-timing ($UnityApi)"
