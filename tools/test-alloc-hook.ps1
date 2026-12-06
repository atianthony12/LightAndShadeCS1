# The allocation probe (RealLight\Performance\AllocProbe.cs: Mono's allocation hook + the runtime's report flag it
# sets) proven twice:
#   1. in the Unity 5.6 editor (its own Mono build);
#   2. in a 64-bit player built from the same project, with the GAME's Cities_Data\Mono\mono.dll put in its place
#      (the editor is 5.6.6, the game 5.6.7: the game's runtime is the one that counts).
# A 45 s soak first (busy threads, native threads entering managed code, GCs, armed in the middle), then each case
# allocates 10000 of one kind and must be counted exactly, the sampled stacks must name the allocating method and
# thread, Stop must keep the reporting allocators, Disarm must count nothing. See tools\alloc-hook\AllocHookTest.cs.
# Uses the stutter soak's scratch project (%TEMP%\reallight-stutter-soak, made here if missing).
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-alloc-hook.ps1

param([string]$Unity = "C:\Program Files\Unity\Editor\Unity.exe",
      [string]$GameMono = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Mono\mono.dll",
      [string]$Project = (Join-Path $env:TEMP "reallight-stutter-soak"),
      [int]$TimeoutSeconds = 600)

if (-not (Test-Path (Join-Path $Project "Assets"))) {
    Write-Host "making the scratch Unity project at $Project (once, ~1 min)"
    Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -ArgumentList @("-batchmode", "-quit", "-createProject", "`"$Project`"",
        "-logFile", "`"$(Join-Path $env:TEMP 'reallight-stutter-soak-create.log')`"") | Out-Null
    if (-not (Test-Path (Join-Path $Project "Assets"))) { Write-Host "FAIL  the project could not be made"; exit 1 }
}

$runtimeDir = Join-Path $Project "Assets\AllocHook"
$editorDir = Join-Path $Project "Assets\Editor\AllocHook"
$player = Join-Path $env:TEMP "reallight-alloc-player"
$exe = Join-Path $player "AllocHook.exe"
function Clean {
    foreach ($d in $runtimeDir, $editorDir) { if (Test-Path $d) { Remove-Item $d -Recurse -Force }; if (Test-Path "$d.meta") { Remove-Item "$d.meta" -Force } }
    foreach ($f in "AllocHookScene.unity", "AllocHookScene.unity.meta") { $p = Join-Path $Project "Assets\$f"; if (Test-Path $p) { Remove-Item $p -Force } }
}
Clean
New-Item -ItemType Directory -Force $runtimeDir, $editorDir | Out-Null
Copy-Item (Join-Path $PSScriptRoot "alloc-hook\AllocHookTest.cs") $runtimeDir
Copy-Item (Join-Path $PSScriptRoot "alloc-hook\AllocHookRunner.cs") $runtimeDir
Copy-Item (Join-Path $PSScriptRoot "..\RealLight\Performance\AllocProbe.cs") $runtimeDir
Copy-Item (Join-Path $PSScriptRoot "alloc-hook\AllocHookBuild.cs") $editorDir

function RunUnity([string[]]$arguments, [string]$what) {
    $proc = Start-Process -FilePath $Unity -WindowStyle Hidden -PassThru -ArgumentList $arguments
    if (-not $proc.WaitForExit($TimeoutSeconds * 1000)) { try { $proc.Kill() } catch { }; Clean; Write-Host "FAIL  $what did not finish in $TimeoutSeconds s"; exit 1 }
}

$failed = 0
function Check([string]$name, $ok, $detail) {
    if ($ok) { Write-Host "ok    $name  ->  $detail" } else { Write-Host "FAIL  $name  ->  $detail"; $script:failed++ }
}
function Line([string[]]$got, [string]$like) { ($got | Where-Object { $_ -like $like }) -join ' // ' }
function Judge([string]$where, [string[]]$got, [bool]$player) {
    $got | ForEach-Object { Write-Host "        $_" }
    Check "$where`: no exception" (@($got | Where-Object { $_ -clike "EXCEPTION*" -or $_ -clike "SOAK*" }).Count -eq 0) "-"
    $follow = Line $got "follow *"
    Check "$where`: armed through Follow in the soak" ($follow -like "follow alloc: armed in the soak; the runtime's report flag found at*") $follow
    $soak = Line $got "soak: *"
    $ok = $soak -match 'busy loops (\d+), native threads run (\d+), native threads hung (\d+), GCs asked (\d+), reports (\d+), native threads.? arrays counted (\d+)$'
    Check "$where`: the soak ran clean (busy, native threads entering managed code, GCs, its own reports)" ($ok -and [int]$Matches[1] -gt 100 -and [int]$Matches[2] -gt 50 -and [int]$Matches[3] -eq 0 -and [int]$Matches[4] -gt 5 -and [int]$Matches[5] -ge 12 -and [int]$Matches[6] -gt 0) $soak
    $arm = Line $got "arm:*"
    Check "$where`: armed" ($arm -like "arm: armed;*") $arm
    if ($player) { Check "$where`: the flag found where the disassembly put it" ($arm -match 'mono\.dll\+0x262300 ') $arm }
    foreach ($c in "objects compiled after", "byte arrays compiled before", "int arrays compiled after", "strings",
                   "boxes compiled after", "another thread, compiled after") {
        $line = Line $got "case $c`:*"
        Check "$where`: $c counted exactly" ($line -match ' count 10000 bytes [1-9]') $line
    }
    # Objects and boxes from code compiled before arming: the JIT gave that code Mono's fast allocator, never
    # reported in a player (the probe's coverage figure says how much it misses); the editor reports from its start.
    foreach ($c in "objects compiled before", "boxes compiled before") {
        $line = Line $got "case $c`:*"
        if ($player) { Write-Host "info  $where`: $c arming (not expected to count): $line" }
        else { Check "$where`: $c counted exactly" ($line -match ' count 10000 bytes [1-9]') $line }
    }
    $code = Line $got "report alloc code*"
    Check "$where`: the sampled code names MakeBig on MAIN" ($code -match '\d+% System\.Double\[\] <- AllocHookTest\.MakeBig \[Assembly-CSharp\] on #\d+ MAIN') $code
    foreach ($s in @(@("objects", 'Spot \[Assembly-CSharp\] <- AllocHookTest\.MakeSpotObjects \[Assembly-CSharp\] on #\d+ OTHER'),
                     @("strings", 'System\.String <- (String\.\w+ <- )?AllocHookTest\.MakeSpotStrings \[Assembly-CSharp\] on #\d+ OTHER'),
                     @("boxes", 'System\.UInt64 <- AllocHookTest\.MakeSpotBoxes \[Assembly-CSharp\] on #\d+ OTHER'))) {
        Check "$where`: the sampled code names the $($s[0])' maker on OTHER" ($code -match $s[1]) "-"
    }
    $threads = Line $got "report alloc threads*"
    Check "$where`: the threads named" ($threads -match ' MAIN ' -and $threads -match ' OTHER ') $threads
    $late = Line $got "case compiled while stopped:*"
    Check "$where`: code compiled while stopped is still seen" ($late -match ' count 10000 bytes [1-9]') $late
    # The coverage figure in a GC-free window: ~100% when every object comes from code compiled after arming; in a
    # player, objects from code compiled before are missing from it (only their holder array is seen).
    $seen = Line $got "calibration seen:*"
    $ok = $seen -match 'the hook saw (\d+)% of it'
    Check "$where`: coverage figure ~100% when all is seen" ($ok -and [int]$Matches[1] -ge 95 -and [int]$Matches[1] -le 105) $seen
    $unseen = Line $got "calibration unseen:*"
    $ok = $unseen -match 'the hook saw (\d+)% of it'
    if ($player) { Check "$where`: coverage figure shows what code compiled before arming hides" ($ok -and [int]$Matches[1] -le 30) $unseen }
    else { Check "$where`: coverage figure ~100% (the editor sees everything)" ($ok -and [int]$Matches[1] -ge 95) $unseen }
    $off = Line $got "disarmed:*"
    Check "$where`: disarmed = nothing counted" ($off -match 'counted 0 more') $off
}

# 1. the editor
$out = Join-Path $Project "alloc-hook-output.txt"
if (Test-Path $out) { Remove-Item $out -Force }
RunUnity @("-batchmode", "-projectPath", "`"$Project`"", "-executeMethod", "AllocHookTest.Run", "-logFile", "`"$(Join-Path $Project 'alloc-hook.log')`"") "the editor run"
if (-not (Test-Path $out)) { Clean; Write-Host "FAIL  the editor wrote no output; see $(Join-Path $Project 'alloc-hook.log')"; exit 1 }
Judge "editor" (Get-Content $out) $false

# 2. a player with the game's mono.dll
if (Test-Path $player) { Remove-Item $player -Recurse -Force }
$env:ALLOC_HOOK_PLAYER = $exe
RunUnity @("-batchmode", "-projectPath", "`"$Project`"", "-executeMethod", "AllocHookBuild.Build", "-logFile", "`"$(Join-Path $Project 'alloc-hook-build.log')`"") "the player build"
Clean
$built = if (Test-Path "$exe.build.txt") { Get-Content "$exe.build.txt" -Raw } else { "no build report" }
if (-not (Test-Path $exe)) { Write-Host "FAIL  the player was not built: $built; see $(Join-Path $Project 'alloc-hook-build.log')"; exit 1 }
$monoDir = Join-Path $player "AllocHook_Data\Mono"
$theirs = Join-Path $monoDir "mono.dll"
if (-not (Test-Path $theirs)) { Write-Host "FAIL  the player has no $theirs"; exit 1 }
Copy-Item $GameMono $theirs -Force
$hash = (Get-FileHash $theirs).Hash
Check "the player runs the game's mono.dll" ($hash -eq (Get-FileHash $GameMono).Hash) $hash.Substring(0, 16)
$pout = Join-Path $player "alloc-hook-output.txt"
$run = Start-Process -FilePath $exe -PassThru -WindowStyle Hidden -ArgumentList @("-batchmode", "-nographics", "-logFile", "`"$(Join-Path $player 'player.log')`"")
if (-not $run.WaitForExit(300000)) {
    try { $run.Kill() } catch { }
    $progress = Join-Path $player "alloc-hook-progress.txt"
    Write-Host "FAIL  the player did not quit in 300 s; its last steps:"
    if (Test-Path $progress) { Get-Content $progress | ForEach-Object { Write-Host "        $_" } } else { Write-Host "        (none: the test never started)" }
    exit 1
}
if (-not (Test-Path $pout)) { Write-Host "FAIL  the player wrote no output (exit $($run.ExitCode)); see $(Join-Path $player 'player.log')"; exit 1 }
Judge "player + the game's mono.dll" (Get-Content $pout) $true

Write-Host ""
if ($failed -eq 0) { Write-Host "all passed" } else { Write-Host "$failed FAILED"; exit 1 }
