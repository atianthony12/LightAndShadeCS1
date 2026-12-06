# Offline checks of the pure parts (Snapshot, Verdict, TestResult) on made-up numbers: every
# verdict a player can get, and the culprit test's arithmetic. Loads the mod's DLL from bytes
# (Smart App Control blocks LoadFrom of a fresh unsigned DLL).
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-performance-verdict.ps1 [-Dll <path>]

param([string]$Dll = (Join-Path $PSScriptRoot "..\RealLight\bin\Debug\LightAndShade.dll"))

$ErrorActionPreference = "Stop"
[void][System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes((Resolve-Path $Dll)))

$failed = 0
function Check([string]$name, [bool]$ok, [string]$detail) {
    if ($ok) { Write-Host "PASS $name" }
    else { Write-Host "FAIL $name -- $detail"; $script:failed++ }
}

function Snap([double]$frame, [double]$wait, [double]$scripts, [double]$render, [double]$camera, [double]$after) {
    $s = New-Object RealLight.Performance.Snapshot
    $s.Frames = 20; $s.Seconds = 2; $s.FrameMs = $frame; $s.SlowestMs = $frame * 1.3
    $s.WaitSplit = $true; $s.WaitMs = $wait; $s.ScriptsMs = $scripts
    $s.RenderMeasured = $true; $s.RenderMs = $render; $s.AfterMs = $after
    $c = New-Object RealLight.Performance.CameraTime; $c.Name = "Main Camera"; $c.Ms = $camera
    $s.Cameras.Add($c)
    return $s
}

function Sys($s, [string]$name, [int]$cat, [double]$ms, [double]$draws) {
    $t = New-Object RealLight.Performance.SystemTime
    $t.Name = $name; $t.Category = $cat; $t.Ms = $ms; $t.DefaultCalls = $draws
    $s.Systems.Add($t)
}

# ---- live verdicts
$s = Snap 15 10 2 2 1 0
$v = [RealLight.Performance.Verdict]::ForLive($s)
Check "smooth" ($v -like "Smooth here (67 fps)*") $v

$s = Snap 100 5 10 60 20 5
Sys $s "Buildings" 1 30 900
Sys $s "Vehicles" 5 18 400
Sys $s "Props" 2 5 2000
$v = [RealLight.Performance.Verdict]::ForLive($s)
Check "render-bound names the two biggest" ($v -like "*drawing code is the limit (60 of 100 ms). Biggest: buildings 30 ms, vehicles 18 ms.*") $v

$s = Snap 100 55 10 20 10 5
$v = [RealLight.Performance.Verdict]::ForLive($s)
Check "GPU-bound" ($v -like "The graphics card is the limit*55 ms*") $v

$s = Snap 100 5 10 20 60 5
$v = [RealLight.Performance.Verdict]::ForLive($s)
Check "Unity drawing step" ($v -like "Unity's drawing step is the limit (65 of 100 ms)*") $v

$s = Snap 100 5 60 20 10 5
$s.WaitSplit = $false
$v = [RealLight.Performance.Verdict]::ForLive($s)
Check "scripts, wait not split" ($v -like "Scripts take 60 of 100 ms (with the wait*") $v

$s = Snap 15 10 2 2 1 0
$s.SimStepsPerSecond = 240; $s.SimTicksPerSecond = 60; $s.SimStepMs = 16
$v = [RealLight.Performance.Verdict]::ForLive($s)
Check "simulation flat out" ($v -like "*simulation is flat out (96% of a core)*") $v

$s = Snap 15 10 2 2 1 0
$s.SimStepsPerSecond = 240; $s.SimTicksPerSecond = 60; $s.SimStepMs = 16; $s.SimPaused = $true
$v = [RealLight.Performance.Verdict]::ForLive($s)
Check "paused simulation is not flat out" (-not ($v -like "*flat out*")) $v

$s = Snap 100 5 10 60 20 5
Sys $s "Buildings" 1 30 900
Sys $s "Props" 2 5 2000
Check "draws by category" ([RealLight.Performance.Snapshot]$s).DrawsOf(2) -eq 2000 ""
$line = $s.Describe()
Check "log line" ($line -like "10.0 fps, 100.0 ms a frame*Buildings 30.00 ms/900+0+0*") $line

# ---- the culprit test
function Step([int]$step, [double]$frame, [double]$render, [double]$camera) {
    $r = New-Object RealLight.Performance.StepResult
    $r.Step = $step; $r.Frames = 30; $r.FrameMs = $frame; $r.RenderMs = $render; $r.CameraMs = $camera
    return $r
}

$t = New-Object RealLight.Performance.TestResult
$t.Steps.Add((Step 0 100 60 30))
$t.Steps.Add((Step 1 70 60 5))
$t.Steps.Add((Step 2 85 45 30))
$t.Steps.Add((Step 3 98 59 30))
$t.Steps.Add((Step 6 60 25 25))
$t.Steps.Add((Step 9 104 62 31))
$b = $t.Baseline()
Check "baseline is the two baselines' mean" ($b.FrameMs -eq 102) $b.FrameMs
Check "drift" ([math]::Abs($t.Drift() - 4 / 102) -lt 1e-9) $t.Drift()
$order = ($t.BySaving() | ForEach-Object { [int]$_.Step }) -join ","
Check "by saving" ($order -eq "6,1,2,3") $order
$v = [RealLight.Performance.Verdict]::ForTest($t)
Check "test verdict" ($v -like "Biggest: without buildings saves 42 ms a frame (9.8 -> 16.7 fps). Buildings (with their props) are the main cost. Mostly in the game's own drawing code.*Then: shadows 32 ms, vehicles 17 ms.*") $v
Check "small saving not listed" (-not ($v -like "*citizens*")) $v

$t = New-Object RealLight.Performance.TestResult
$t.Steps.Add((Step 0 100 60 30))
$t.Steps.Add((Step 1 105 60 29))
$t.Steps.Add((Step 9 120 60 30))
$t.Stopped = "the camera moved"
$v = [RealLight.Performance.Verdict]::ForTest($t)
Check "nothing stands out, drift, stopped" ($v -like "Nothing on its own*run it again*Stopped early: the camera moved.") $v

Check "no result" ([RealLight.Performance.Verdict]::ForTest((New-Object RealLight.Performance.TestResult)) -eq "No result yet.") ""

# ---- the near props (PropStats)
$P = [RealLight.Performance.PropStats]
Check "batch draws: 0, 1 one by one" (($P::BatchDrawsFor(0, 16) -eq 0) -and ($P::BatchDrawsFor(1, 16) -eq 1)) ""
Check "batch draws: 2..16 one draw, 17 two, tier 4" (($P::BatchDrawsFor(2, 16) -eq 1) -and ($P::BatchDrawsFor(16, 16) -eq 1) -and ($P::BatchDrawsFor(17, 16) -eq 2) -and ($P::BatchDrawsFor(9, 4) -eq 3)) ""
$p = New-Object RealLight.Performance.PropStats
$p.BatchingOn = $true; $p.Frames = 20; $p.Near = 22000; $p.BatchDraws = 1200; $p.SingleFlushes = 300
$p.ByWay[0] = 18000; $p.ByWay[9] = 2500; $p.ByWay[5] = 1500
Check "draws now = left one by one + batches" ($p.DrawsNow -eq 5500) $p.DrawsNow
Check "could batch counts the batched" ($p.CouldBatch -eq 18000) $p.CouldBatch
$order = ($p.Blockers() | ForEach-Object { [int]$_ }) -join ","
Check "blockers, most first, without batched" ($order -eq "9,5") $order
$t = New-Object RealLight.Performance.PropTypeStats
$t.Name = "Street Light"; $t.Shader = "Custom/Props/Prop/Default"; $t.Vertices = 600; $t.Tier = 16; $t.Way = 0; $t.Near = 300; $t.Batched = 300; $t.LodDistance = 100; $t.GameLodDistance = 45; $t.VcFloor = 120
$p.Top.Add($t)
$line = $p.Describe(30)
Check "props log line" ($line -like "near props 22000 a frame*batching ON*batched 18000 in 1200 draws*prop draws now 5500*Tilted 2500*`n  1. Street Light: 300.0 a frame, batched 300.0, 600 vertices (16 a batch)*full detail to 100 m (game 45), 120.0 beyond*") $line
Check "props one line in the live log" (-not $p.Describe(0).Contains("`n")) ""

# ---- the roads' parts (NetStats)
$r = New-Object RealLight.Performance.NetStats
function Part([string]$name, [int]$depth, [double]$ms, [double]$calls) {
    $p = New-Object RealLight.Performance.NetPart; $p.Name = $name; $p.Depth = $depth; $p.Ms = $ms; $p.Calls = $calls; $r.Parts.Add($p)
}
Part "Nodes" 0 4 1000; Part "Segments" 0 18 1700; Part "Segment meshes" 1 3 1700; Part "Lanes" 1 11 14000; Part "Props on roads" 2 6 2300; Part "markings SegmentMarkingManager.Render" 1 2.5 1700
$r.Transpilers = "adaptiveroads on NetSegment.RenderInstance"
Check "roads: rest = system - nodes - segments" ([math]::Abs($r.Rest(26) - 4) -lt 1e-9) $r.Rest(26)
$line = $r.Describe(26)
Check "roads log line" ($line -like "roads 26.0 ms: | Nodes 4.00 (1000) | Segments 18.00 (1700), Segment meshes 3.00 (1700), Lanes 11.00 (14000), > Props on roads 6.00 (2300)*rest of the loop 4.00 | transpilers inside: adaptiveroads*") $line

# ---- the load timeline's pairing (LoadEvents) on a made-up load: types are LoadingProfiler.Type's values
$ev = New-Object 'System.Collections.Generic.List[RealLight.Performance.LoadEvent]'
function Ev([int]$type, [string]$name, [long]$ms) { $ev.Add((New-Object RealLight.Performance.LoadEvent($type, $name, $ms))) }
Ev 0 "Deserialize" 1000          # BeginLoading
Ev 6 "NetManager" 1100           #   BeginDeserialize
Ev 7 "NetManager" 4100           #   EndDeserialize
Ev 8 "NetManager" 4200           #   BeginAfterDeserialize
Ev 1 $null 4300                  #     PauseLoading (waiting for the scenes)
Ev 2 $null 9300                  #     ContinueLoading
Ev 9 "NetManager" 9500           #   EndAfterDeserialize
Ev 3 $null 10000                 # EndLoading
Ev 0 "LevelLoaded" 11000         # BeginLoading, never ended
Ev 0 "tiny" 12050; Ev 3 $null 12060   # inside it, 10 ms
$spans = [RealLight.Performance.LoadEvents]::Pair($ev)
Check "load: 5 spans" ($spans.Count -eq 5) $spans.Count
Check "load: tiny inside the open span" ($spans[4].Name -eq "tiny" -and $spans[4].Depth -eq 1 -and $spans[4].Ms -eq 10 -and -not $spans[4].Open) "$($spans[4].Depth) $($spans[4].Ms)"
Check "load: outer 9 s, depth 0" ($spans[0].Name -eq "Deserialize" -and $spans[0].Ms -eq 9000 -and $spans[0].Depth -eq 0) "$($spans[0].Name) $($spans[0].Ms) $($spans[0].Depth)"
Check "load: read NetManager 3 s, depth 1" ($spans[1].Name -eq "read NetManager" -and $spans[1].Ms -eq 3000 -and $spans[1].Depth -eq 1) "$($spans[1].Name) $($spans[1].Ms)"
Check "load: pause on the innermost" ($spans[2].Name -eq "after reading NetManager" -and $spans[2].PausedMs -eq 5000 -and $spans[0].PausedMs -eq 0) "$($spans[2].PausedMs) $($spans[0].PausedMs)"
Check "load: open span ends at the last event" ($spans[3].Name -eq "LevelLoaded" -and $spans[3].Open -and $spans[3].EndMs -eq 12060 -and $spans[3].Depth -eq 0) "$($spans[3].Name) $($spans[3].EndMs) $($spans[3].Depth)"
$lines = [RealLight.Performance.LoadEvents]::Format($spans, 500, 200, 40, $null)
Check "load: 'tiny' (10 ms) left out" ($lines.Count -eq 4) ($lines -join " / ")
Check "load: line with start, indent, wait" ($lines[2] -eq "+3.70 s   after reading NetManager 5.30 s (of which waiting 5.00 s)") $lines[2]
Check "load: open flagged" ($lines[3] -like "*LevelLoaded*NOT FINISHED*") $lines[3]
$capped = [RealLight.Performance.LoadEvents]::Format($spans, 500, 200, 2, $null)
Check "load: cap sums the rest" ($capped.Count -eq 3 -and $capped[2] -eq "... 2 more of at least 0.20 s (outermost of them 1.06 s)") ($capped -join " / ")
$longest = [RealLight.Performance.LoadEvents]::Longest($spans, 0, 2, 200)
Check "load: longest" ($longest -eq "Deserialize 9.00 s, LevelLoaded 1.06 s") $longest
Check "load: seconds format" ([RealLight.Performance.LoadEvents]::Seconds(167200) -eq "2:47 min" -and [RealLight.Performance.LoadEvents]::Seconds(26400) -eq "26.4 s") ([RealLight.Performance.LoadEvents]::Seconds(167200))

Write-Host ""
if ($failed -eq 0) { Write-Host "ALL PASS" } else { Write-Host "$failed FAILED"; exit 1 }
