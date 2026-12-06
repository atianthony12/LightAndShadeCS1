# The stutter probe's native calls and its stack sampler, soaked in the Unity 5.6 editor (its Mono is the game's
# kind): copies RealLight\Performance\StutterNative.cs + StackSampler.cs and tools\stutter-soak\SoakProbe.cs into
# UnityProject\Assets\Editor\StutterSoak, runs SoakProbe.Run, removes the copies. The sampler reads the editor's
# main thread every 4 ms for ~25 s while it allocates, JIT-compiles and collects hard; a hang = Unity killed after
# -TimeoutSeconds = FAIL (the sampler would freeze the game the same way). -Adversarial: collections back to back
# against a sampler with no wait (it hung within 60 s when the sampler still used SuspendThread; passes since).
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-stack-sampler.ps1

param([string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe", [int]$TimeoutSeconds = 300,
      # -Adversarial: the GC race run instead (SoakProbe.RunAdversarial): collections back to back on the sampled
      # thread, the sampler with no wait, -SoakSeconds long; it passes when Unity comes back.
      [switch]$Adversarial, [int]$SoakSeconds = 90,
      # Its own small project (made once, kept in %TEMP%): the soak needs no shader and must not wait on, or lock,
      # UnityProject while another test or session uses it.
      [string]$Project = (Join-Path $env:TEMP "reallight-stutter-soak"))

$root = Join-Path $PSScriptRoot ".."
$project = $Project
if (-not (Test-Path (Join-Path $project "Assets"))) {
    Write-Host "making the soak's Unity project at $project (once, ~1 min)"
    $make = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
        "-batchmode", "-quit", "-createProject", "`"$project`"", "-logFile", "`"$(Join-Path $env:TEMP 'reallight-stutter-soak-create.log')`"")
    if (-not (Test-Path (Join-Path $project "Assets"))) { Write-Host "FAIL  the project could not be made (exit $($make.ExitCode))"; exit 1 }
}
$dir = Join-Path $project "Assets\Editor\StutterSoak"
$out = Join-Path $project "stutter-soak-output.txt"
$log = Join-Path $project "stutter-soak.log"

function Clean {
    if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
    if (Test-Path "$dir.meta") { Remove-Item "$dir.meta" -Force }
}

Clean
New-Item -ItemType Directory -Force $dir | Out-Null
Copy-Item (Join-Path $root "RealLight\Performance\StutterNative.cs") $dir
Copy-Item (Join-Path $root "RealLight\Performance\StackSampler.cs") $dir
Copy-Item (Join-Path $PSScriptRoot "stutter-soak\SoakProbe.cs") $dir
if (Test-Path $out) { Remove-Item $out -Force }

$proc = Start-Process -FilePath $Unity -WindowStyle Hidden -PassThru -ArgumentList @(
    "-batchmode", "-projectPath", "`"$project`"", "-executeMethod", $(if ($Adversarial) { "SoakProbe.RunAdversarial" } else { "SoakProbe.Run" }),
    "-soakSeconds", "$SoakSeconds", "-logFile", "`"$log`"")
if (-not $proc.WaitForExit($TimeoutSeconds * 1000)) {
    try { $proc.Kill() } catch { }
    Start-Sleep -Seconds 2
    Clean
    Write-Host "FAIL  Unity did not finish in $TimeoutSeconds s: a HANG (the sampler deadlocked?) or a slow import; see $log"
    exit 1
}

Clean
if ($Adversarial -and (Test-Path $out)) {
    $got = Get-Content $out
    $got | ForEach-Object { Write-Host "        $_" }
    Remove-Item $out -ErrorAction SilentlyContinue
    if (@($got | Where-Object { $_ -eq "done" }).Count -eq 1) { Write-Host "ok    no hang: the sampler against back-to-back collections"; exit 0 }
    Write-Host "FAIL  the adversarial run did not finish cleanly"; exit 1
}
if (-not (Test-Path $out)) { Write-Host "FAIL  Unity wrote no output (exit $($proc.ExitCode)); see $log (a compile error?)"; exit 1 }
$got = Get-Content $out
$got | Where-Object { $_ -notlike "stutter stacks #*" } | ForEach-Object { Write-Host "        $_" }

$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" }
    else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}
function Line([string]$prefix) { return @($got | Where-Object { $_ -like "$prefix*" }) }

Check "no exception" ((Line "EXCEPTION").Count -eq 0) ((Line "EXCEPTION") -join ' ')
$cores = (Line "cores ") -join ''
Check "the CPU set table under Mono (this PC: 28 logical, 16 P)" ($cores -match '^cores (\d+) p (\d+)' -and [int]$Matches[1] -eq [Environment]::ProcessorCount -and [int]$Matches[2] -gt 0) $cores
Check "per-core times, process, threads, modules (mono.dll found)" (
    ((Line "coretimes ") -join '') -match 'True lp0 total>idle True' -and ((Line "modules ") -join '') -match 'mono True' -and ((Line "threads ") -join '') -match 'me listed True' -and
    ((Line "processes ") -join '') -match 'named [1-9]') ((Line "coretimes "), (Line "modules "), (Line "threads "), (Line "processes ") -join '; ')
Check "a thread opened and read" (((Line "thread open ") -join '') -match 'thread open True cycles True') ((Line "thread open ") -join '')
Check "the high-resolution timer waits ~1 ms" (((Line "timer ") -join '') -match 'timer True 50 waits of 1 ms took (\d+)' -and [int]$Matches[1] -lt 150) ((Line "timer ") -join '')
Check "the audio calls run" ((Line "audio dsp ").Count -eq 1) ((Line "audio dsp ") -join '')

$on = (Line "stutter stacks: sampler ON") | Select-Object -First 1
Check "the sampler started, mono's JIT table readable" ($on -match "JIT table readable") $on
Check "the sampler did not stop on an error" ((Line "stutter stacks: the sampler").Count -eq 0) ((Line "stutter stacks: the sampler") -join ' ')
$soak = (Line "soak ") -join ''
Check "it ran the whole soak with many samples, collections and JIT" ($soak -match 'collections (\d+), methods jitted (\d+), samples (\d+)' -and [int]$Matches[1] -ge 20 -and [int]$Matches[2] -ge 1000 -and [int]$Matches[3] -ge 2000) $soak
$offs = Line "stutter stacks: sampler OFF"
Check "it ended (two runs: the cost, the soak)" ((Line "done").Count -eq 1 -and $offs.Count -eq 2) ($offs -join '; ')
Check "the main thread is held < 100 us a sample" (($offs -join ' ') -match 'held ([\d.]+) us' -and [double]$Matches[1] -lt 100) ($offs -join '; ')

# Each window's report follows the "window N kind" line by number.
$spinOk = 0; $spinAll = 0; $sleepOk = 0; $sleepAll = 0; $simSeen = 0
foreach ($w in (Line "window ")) {
    if ($w -notmatch '^window (\d+) (\w+)') { continue }
    $n = $Matches[1]; $kind = $Matches[2]
    $r = (Line "stutter stacks #$n ") -join ''
    if ($r -match 'simulation thread: [1-9]') { $simSeen++ }
    $leaf = if ($r -match '; leaf: ([^;]+);') { $Matches[1] } else { "" }
    if ($kind -eq 'spin') { $spinAll++; if ($leaf -match '^(\d+)% managed \(JIT\)' -and [int]$Matches[1] -ge 80 -and $r -match 'SoakProbe\.Spin') { $spinOk++ } }
    if ($kind -eq 'sleep') { $sleepAll++; if ($r -match 'top stacks[^|]*?(\d+)% ntdll\.dll!\w*(DelayExecution|Wait)') { $sleepOk++ } }
}
Check "a managed spin is named (leaf JIT >= 80% and SoakProbe.Spin)" ($spinAll -gt 0 -and $spinOk -ge $spinAll * 0.9) "$spinOk of $spinAll windows"
Check "a sleep is named as the kernel's wait (ntdll!...DelayExecution / Wait)" ($sleepAll -gt 0 -and $sleepOk -ge $sleepAll * 0.9) "$sleepOk of $sleepAll windows"
Check "the simulation thread sampled in the windows" ($simSeen -ge ($spinAll + $sleepAll) * 0.9) "$simSeen windows"
$cost = (Line "cost ") -join ''
Check "the main thread's cost while sampled < 5%" ($cost -match 'slower (-?[\d.]+)%' -and [double]$Matches[1] -lt 5) $cost
Write-Host ("        e.g. " + (((Line "stutter stacks #2 ") -join '')))
Write-Host ("        e.g. " + (((Line "stutter stacks #3 ") -join '')))
Write-Host ("        e.g. " + (((Line "stutter stacks baseline") | Select-Object -First 1) -join ''))

Remove-Item $out -ErrorAction SilentlyContinue
Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
