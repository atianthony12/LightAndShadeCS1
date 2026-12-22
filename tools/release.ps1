# Checks and stages a Workshop release of Light and Shade, so that what is left by hand is the in-game run and the
# click in the game's Content Manager. Volumetric Weather's script (2026-10-20), as Real Glass and RealFlag run
# it, ported 2026-12-04 with every check those mods' releases make, and Light and Shade's own:
# the Performance bundles, OpenGL Core. Every step checks itself and the script STOPS at the first thing that is
# not right (-DryRun: runs every check and counts the problems). Nothing it does is hard to undo (the one folder
# it would take away, for a later update, is moved, not deleted).
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\release.ps1 -DryRun     # every check, nothing staged
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\release.ps1             # the real thing
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\release.ps1 -AfterRun   # after the in-game run: the logs
#   ... -CompilersPassedAt <commit>   # skips Apple's and AMD's compilers (~5 h), see below
#
# -CompilersPassedAt <commit> (2026-12-10, the author: "Add the switch"): a run whose Metal and AMD steps passed at that
# commit (a dry run's log says so: the author's word, not checked here) lets this run skip both, ONLY when every bundle
# file is byte for byte what it was at that commit (git: the commit is HEAD's ancestor, no RealLight\Resources\*.bundle
# differs or is new). Those steps compile the bundles' own bytes: the same bytes give the same result. Anything else
# stops the release at the start.
#
# What it does, in order (about 2 hours, most of it test-amd):
#   1. Ready: the game closed; the tree committed; ModsLibCS1 pinned and pushed; Mod.Version not yet a tag;
#      CHANGELOG.md dated for it; no personal name in tracked files; EVERY bundle (main and Performance, every
#      platform) built from the shader sources as they stand (tools\bundle-sources.ps1's stamps); the notices'
#      libraries and their section on the shaders standing in for the game's own, every such shader covered by
#      tools\public-source-withheld.txt (left out of the public source); the Workshop pieces (preview image,
#      description within Steam's 8000 characters, the change note, the screenshots).
#   2. Builds the mod (one build for everyone since 2026-12-05) into Addons\Mods\LightAndShade (built = deployed,
#      checked by hash), then reads the deployed
#      DLL: Mod.Version; every resource RealLight.csproj and ModsLibCS1 embed, at its size on disk; each bundle
#      holding every shader of its list with real code for every API of its platform (bundle-apis.ps1); the
#      folder exactly the four shipped files, the libraries and notices the repo's. Then the public source:
#      tools\publish-source.ps1 as a dry run on HEAD (never -Push), its copy checked and built; any problem it
#      counts fails the release.
#   3. Every test: the offline ones; every Unity 5.6 editor test TWICE, on Direct3D 11 and on OpenGL Core (Linux
#      draws on GL; tools\unity-api.ps1 makes the editor use it and checks it did) -- the shader tests (GPU = CPU in
#      numbers), the light bench's, and the Dynamic Resolution / Lumina gate (test-dr-camera, test-depth-binds and
#      every shader test's own DR cases: smaller, larger, twice a frame, a size change; their lines are printed
#      in a step of their own, the root CLAUDE.md's "report its numbers"); the stack sampler's soak; Apple's Metal
#      compiler on every Metal program and kernel of BOTH mac bundles; AMD's compiler on every Direct3D 11 program
#      of BOTH win bundles (compute included). One failure stops the release.
#   4. Prints the other installed mods on the game methods Light and Shade patches (tools\scan-mods.ps1; never stops).
#   5. THE FIRST UPLOAD ($workshopId empty): Addons\Mods\LightAndShade holds the build the Share button
#      uploads; prints the steps by hand. A LATER ONE: copies the four files into the SUBSCRIBED Workshop folder,
#      reads them back, parks the local copy (RealFlag's way).
#   -AfterRun, once the in-game run on that build is done: LightAndShade.log names this
#      version; LightAndShade.log and Cities_Data\output_log.txt counted for exceptions, errors, Unity's depth-size
#      warning and any message repeating (every frame); crash folders since the session started. Report: counts.
#
# Not checkable from here, listed at the end every time: the shaders' licence question (CLAUDE.md, the author's
# decision), a Mac and a Linux run, the in-game look.

param(
    [switch]$DryRun,
    [switch]$AfterRun,
    [string]$CompilersPassedAt = ""
)

# Not "Stop": under it, PowerShell 5.1 turns anything git or dotnet write to stderr into an exception. Every step
# below checks its own result.
$ErrorActionPreference = "Continue"

$root = Split-Path -Parent $PSScriptRoot
# The published item's id, once there is one: every update then goes through its subscribed folder.
$workshopId = "3852056941"
$workshop = "C:\Program Files (x86)\Steam\steamapps\workshop\content\255710\$workshopId"
$game = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines"
$deployed = "$env:LOCALAPPDATA\Colossal Order\Cities_Skylines\Addons\Mods\LightAndShade"
$parked = "$env:LOCALAPPDATA\Colossal Order\Cities_Skylines\RealLight-dev-parked"
$rlLog = "$env:LOCALAPPDATA\Colossal Order\Cities_Skylines\LightAndShade.log"
$shipped = @("LightAndShade.dll", "UnifiedUILib.dll", "CitiesHarmony.API.dll", "THIRD-PARTY-NOTICES.md")
$sources = @{
    "UnifiedUILib.dll"       = Join-Path $root "libs\UnifiedUILib.dll"
    "CitiesHarmony.API.dll"  = Join-Path $root "libs\CitiesHarmony.API.dll"
    "THIRD-PARTY-NOTICES.md" = Join-Path $root "THIRD-PARTY-NOTICES.md"
}
$builtDll = Join-Path $root "RealLight\bin\Debug\LightAndShade.dll"
$deployedDll = Join-Path $deployed "LightAndShade.dll"

# Offline tests (no Unity editor).
$offlineTests = @("light", "settings", "localization", "capture", "game-light", "stars", "performance-probe", "performance-verdict", "sister-profiles", "profiles", "fov-guard")
# Every test that draws in the Unity 5.6 editor: run on Direct3D 11, then on OpenGL Core.
$unityTests = @("dr-camera", "depth-binds", "motion-vectors",
    "tone-shader", "glare-shader", "sun-glare", "lens", "picture-shader", "lut-shader", "horizon-shader", "sky-shader", "cubemap-sky", "stars-shader",
    "reflection-shader", "cube-faces", "surface-shader", "material-shader", "ground-glint", "relief", "taa-shader", "taa-jitter-timing", "depth-unjitter", "imt-fillers", "cascade-edges",
    "prop-instance-shader", "performance-instancing", "atmosphere",
    "light-passes", "shade-probe", "shade-pixel", "shade-halo", "bounce", "shine", "city-height", "contact-shadows", "lamp-bench")
$apis = @("D3D11", "GLCore")
# The bundles: file, the stamp's name, the list's builder file + asset folder, the platform ids each shader must carry
# (build-bundle.ps1's table), and whether the release needs it (the Performance tab's Mac and Linux bundles are the
# author's keep-or-drop call: checked when present, a note when not).
$bundles = @(
    @{ File = "reallight-fsr-win";           Stamp = "fsr-win";    Builder = "FsrBundleBuilder.cs";         Folder = "Fsr";         Platforms = "4";     Needed = $true },
    @{ File = "reallight-fsr-linux";         Stamp = "fsr-linux";  Builder = "FsrBundleBuilder.cs";         Folder = "Fsr";         Platforms = "15";    Needed = $true },
    @{ File = "reallight-fsr-mac";           Stamp = "fsr-mac";    Builder = "FsrBundleBuilder.cs";         Folder = "Fsr";         Platforms = "14";    Needed = $true },
    @{ File = "reallight-win";               Stamp = "win";        Builder = "BundleBuilder.cs";            Folder = "RealLight";   Platforms = "4,15";  Needed = $true },
    @{ File = "reallight-linux";             Stamp = "linux";      Builder = "BundleBuilder.cs";            Folder = "RealLight";   Platforms = "15";    Needed = $true },
    @{ File = "reallight-mac";               Stamp = "mac";        Builder = "BundleBuilder.cs";            Folder = "RealLight";   Platforms = "14,15"; Needed = $true },
    @{ File = "reallight-performance-win";   Stamp = "perf-win";   Builder = "PerformanceBundleBuilder.cs"; Folder = "Performance"; Platforms = "4,15";  Needed = $true },
    @{ File = "reallight-performance-linux"; Stamp = "perf-linux"; Builder = "PerformanceBundleBuilder.cs"; Folder = "Performance"; Platforms = "15";    Needed = $false },
    @{ File = "reallight-performance-mac";   Stamp = "perf-mac";   Builder = "PerformanceBundleBuilder.cs"; Folder = "Performance"; Platforms = "14,15"; Needed = $false }
)

$problems = 0
$started = Get-Date
function Step([string]$text) { Write-Host ""; Write-Host ("== {0}  ({1:hh\:mm\:ss})" -f $text, ((Get-Date) - $started)) -ForegroundColor Cyan }
function Ok([string]$text) { Write-Host "   ok    $text" }
function Note([string]$text) { Write-Host "   note  $text" -ForegroundColor Yellow }
function Stop-Release([string]$text) {
    Write-Host "   STOP  $text" -ForegroundColor Red
    if ($DryRun -or $AfterRun) { $script:problems++; return }
    Write-Host ""
    Write-Host "Nothing was staged. Fix it and run again." -ForegroundColor Red
    exit 1
}
function DllVersion([string]$path) { return [System.Reflection.AssemblyName]::GetAssemblyName($path).Version }
function ReleaseOf([System.Version]$v) { return "{0}.{1}.{2}" -f $v.Major, $v.Minor, $v.Build }
function SameFile([string]$a, [string]$b) { return (Get-FileHash $a -Algorithm SHA256).Hash -eq (Get-FileHash $b -Algorithm SHA256).Hash }
function GameRunning { return [bool](Get-Process -Name "Cities" -ErrorAction SilentlyContinue) }
# A PNG's size from its IHDR (bytes 16-23, big-endian), without loading it.
function PngSize([string]$path) {
    $b = [System.IO.File]::ReadAllBytes($path)
    if ($b.Length -lt 24 -or $b[1] -ne 0x50 -or $b[2] -ne 0x4E -or $b[3] -ne 0x47) { return $null }
    return @((([int]$b[16] -shl 24) -bor ([int]$b[17] -shl 16) -bor ([int]$b[18] -shl 8) -bor $b[19]), (([int]$b[20] -shl 24) -bor ([int]$b[21] -shl 16) -bor ([int]$b[22] -shl 8) -bor $b[23]))
}
# A JPEG's size from its first SOF marker, without loading it.
function JpegSize([string]$path) {
    $b = [System.IO.File]::ReadAllBytes($path)
    if ($b.Length -lt 4 -or $b[0] -ne 0xFF -or $b[1] -ne 0xD8) { return $null }
    $i = 2
    while ($i + 9 -lt $b.Length) {
        if ($b[$i] -ne 0xFF) { $i++; continue }
        $m = $b[$i + 1]
        if ($m -ge 0xC0 -and $m -le 0xCF -and $m -ne 0xC4 -and $m -ne 0xC8 -and $m -ne 0xCC) {
            return @((([int]$b[$i + 7] -shl 8) -bor $b[$i + 8]), (([int]$b[$i + 5] -shl 8) -bor $b[$i + 6]))
        }
        $i += 2 + (([int]$b[$i + 2] -shl 8) -bor $b[$i + 3])
    }
    return $null
}
# One tool or test in a child PowerShell; its output lines, its exit code in $script:lastExit.
function Run([string]$script, [string[]]$arguments, [string]$api = "") {
    $old = $env:REALLIGHT_UNITY_API
    $env:REALLIGHT_UNITY_API = $api
    $out = @(& powershell -NoProfile -ExecutionPolicy Bypass -File $script @arguments 2>&1 | ForEach-Object { "$_" })
    $script:lastExit = $LASTEXITCODE
    $env:REALLIGHT_UNITY_API = $old
    return ,$out
}
# A test passed: exit 0, no FAIL line, no "N FAILED", and it said so at the end.
function Passed([string[]]$out) {
    if ($script:lastExit -ne 0) { return $false }
    # Case-sensitive: "FAIL" / "STOP" open a failing line, "N FAILED" counts failures ("0 failed" is a pass).
    if (@($out | Where-Object { $_ -cmatch '^\s*(FAIL\b|STOP\b)' -or $_ -cmatch '\b[1-9]\d* FAILED\b' -or $_ -cmatch '\bCHECK FAILED\b' }).Count -gt 0) { return $false }
    $last = (@($out | Where-Object { $_.Trim() }) | Select-Object -Last 1)
    return "$last" -match '(?i)\bpass|\bpassed\b|\bok\b'
}
function Last([string[]]$out) { return ((@($out | Where-Object { $_.Trim() }) | Select-Object -Last 1) -join "").Trim() }

# ---- -AfterRun: the game's logs after the in-game run on the staged build -----------------------------------------

if ($AfterRun) {
    $modCs = Get-Content (Join-Path $root "RealLight\Mod.cs") -Raw
    $version = if ($modCs -match 'public const string Version = "(\d+\.\d+\.\d+)"') { $Matches[1] } else { "?" }

    Step "LightAndShade.log: $version ran"
    $sessionStart = (Get-Date).AddDays(-1)
    if (-not (Test-Path $rlLog)) { Write-Host "   STOP  no ${rlLog}: run the game first" -ForegroundColor Red; exit 1 }
    else {
        $first = (Get-Content $rlLog -TotalCount 1) -join ""
        if ($first -notmatch [regex]::Escape("Light and Shade $version")) {
            Stop-Release "its first line is not ${version}: $first"
        } else { Ok $first }
        $sessionStart = (Get-Item $rlLog).CreationTime
        if ($first -match 'session started (\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)') { $sessionStart = [datetime]::ParseExact($Matches[1], "yyyy-MM-dd HH:mm:ss", $null) }
        if ((Test-Path $deployedDll) -and (Test-Path $builtDll) -and -not (SameFile $deployedDll $builtDll)) { Note "Addons\Mods\LightAndShade\LightAndShade.dll is not the build in bin\Debug (rebuilt since?)" }
    }

    Step "LightAndShade.log: warnings, errors, exceptions, repeating lines"
    $lines = @(Get-Content $rlLog -Encoding UTF8)
    $warn = @($lines | Where-Object { $_ -match '^\d\d:\d\d:\d\d WARN' })
    $err = @($lines | Where-Object { $_ -match '^\d\d:\d\d:\d\d (ERROR|FAIL)' -or $_ -cmatch '\w*Exception\b' })
    # A message repeating: the same text (time cut off, numbers made #) more than once every 2 s on average over the
    # session (and over 100 times). The 5 s detail lines stay under it; a line written every frame does not.
    $stamps = @($lines | Where-Object { $_ -match '^\d\d:\d\d:\d\d ' } | ForEach-Object { [TimeSpan]::Parse($_.Substring(0, 8)).TotalSeconds })
    $span = 0.0
    if ($stamps.Count -gt 1) { $span = $stamps[-1] - $stamps[0]; if ($span -lt 0) { $span += 86400 } }
    $limit = [Math]::Max(100, [int]($span / 2))
    $rep = @($lines | ForEach-Object { ($_ -replace '^\d\d:\d\d:\d\d ', '') -replace '\d+(\.\d+)?', '#' } | Group-Object | Where-Object { $_.Count -gt $limit } | Sort-Object Count -Descending)
    Ok ("{0} lines: {1} WARN, {2} ERROR/exception, {3} message(s) repeating over {4} times" -f $lines.Count, $warn.Count, $err.Count, $rep.Count, $limit)
    foreach ($w in ($warn | Select-Object -First 8)) { Write-Host "         $w" }
    if ($err.Count -gt 0) { $err | Select-Object -First 8 | ForEach-Object { Write-Host "         $_" }; Stop-Release "$($err.Count) error or exception line(s) in LightAndShade.log" }
    if ($rep.Count -gt 0) { $rep | Select-Object -First 5 | ForEach-Object { Write-Host ("         x{0}  {1}" -f $_.Count, $_.Name) }; Stop-Release "a message repeats in LightAndShade.log (every frame?)" }
    $camera = @($lines | Where-Object { $_ -match 'INFO  (render size:|camera: .*(Dynamic Resolution|Lumina|stand-in|disabled))' })
    if ($camera.Count -gt 0) { Ok ("Dynamic Resolution / Lumina seen: " + ((@($camera | Select-Object -First 3) | ForEach-Object { $_.Substring(15) }) -join " | ")) }
    else { Note "no 'camera:' or 'render size:' line: the run had no Dynamic Resolution / Lumina below 100% (the root CLAUDE.md asks for one when installed)" }

    Step "Cities_Data\output_log.txt"
    $outLog = Join-Path $game "Cities_Data\output_log.txt"
    if (-not (Test-Path $outLog)) { Stop-Release "no $outLog" }
    else {
        $o = @(Get-Content $outLog)
        # An exception's message line ("NullReferenceException: ..."), not a stack frame naming a type with the word in it;
        # its stack runs to the next blank line or the next timestamped log line ("341,087ms | ...": 2026-12-10, a
        # thread's exception printed with no blank line after it ran into Light and Shade's own log lines and was
        # counted as ours).
        $exc = @(); $ours = @()
        for ($i = 0; $i -lt $o.Count; $i++) {
            if ($o[$i] -notmatch '^\s' -and $o[$i] -cmatch '\w*Exception\b' -and $o[$i] -notmatch '^\(Filename') {
                $exc += $o[$i]
                $j = $i + 1; while ($j -lt $o.Count -and $j -lt $i + 40 -and $o[$j].Trim() -and $o[$j] -notmatch '^\d[\d,.]*ms \| ') { $j++ }
                if (($o[$i..($j - 1)] -join "`n") -match 'RealLight') { $ours += $o[$i] }
            }
        }
        $depth = @($o | Where-Object { $_ -match 'Dimensions of color surface does not match' })
        $shader = @($o | Where-Object { $_ -match "(?i)shader.*(not supported|unsupported|error)" -and $_ -match '(?i)reallight' })
        $repO = @($o | Where-Object { $_.Trim() -and $_ -notmatch '^\s*(at |\(Filename)' } | Group-Object | Where-Object { $_.Count -gt [Math]::Max(200, $limit) } | Sort-Object Count -Descending)
        Ok ("{0} lines: {1} exception line(s) ({2} with RealLight in the stack), {3} depth-size warning(s), {4} RealLight shader message(s), {5} line(s) repeating over {6} times" -f $o.Count, $exc.Count, $ours.Count, $depth.Count, $shader.Count, $repO.Count, [Math]::Max(200, $limit))
        if ($ours.Count -gt 0) { $ours | Select-Object -First 5 | ForEach-Object { Write-Host "         $_" }; Stop-Release "exceptions with RealLight in their stack" }
        if ($depth.Count -gt 0) { Stop-Release "Unity's 'Dimensions of color surface does not match' warning ($($depth.Count)): the 11-27 fix (CLAUDE.md)" }
        if ($shader.Count -gt 0) { $shader | Select-Object -First 5 | ForEach-Object { Write-Host "         $_" }; Stop-Release "a RealLight shader message" }
        foreach ($r in ($repO | Select-Object -First 5)) { Write-Host ("         x{0}  {1}" -f $r.Count, $r.Name.Substring(0, [Math]::Min(150, $r.Name.Length))) }
        if (@($repO | Where-Object { $_.Name -match '(?i)reallight' }).Count -gt 0) { Stop-Release "a RealLight line repeating in output_log.txt" }
        elseif ($repO.Count -gt 0) { Note "lines repeating, none of them Light and Shade's: other mods' (read them)" }
        if ($exc.Count -gt $ours.Count) { Note "$($exc.Count - $ours.Count) exception line(s) without RealLight in the stack: other mods' (read them)" }
    }

    Step "Crash folders since the session started"
    $crashes = @(Get-ChildItem $game -Directory | Where-Object { $_.Name -match '^\d{4}-\d\d-\d\d_\d{6}$' -and $_.CreationTime -ge $sessionStart })
    if ($crashes.Count -gt 0) { Stop-Release ("crash folder(s): " + (($crashes | ForEach-Object { $_.Name }) -join ", ")) } else { Ok "none" }

    Write-Host ""
    if ($problems -gt 0) { Write-Host "The logs have $problems problem(s) above: do not upload this build." -ForegroundColor Red; exit 1 }
    Write-Host "The logs are clean. Upload it now (Content Manager -> Mods -> Light and Shade -> Share)." -ForegroundColor Green
    Write-Host "After the upload, the public copy of the source:"
    Write-Host "  powershell -NoProfile -ExecutionPolicy Bypass -File tools\publish-source.ps1 -Push"
    exit 0
}

if ($DryRun) { Write-Host "DRY RUN: every check runs, nothing is staged (the build IS deployed: the tests need it)." -ForegroundColor Yellow }

# ---- 1. Is the release ready? -------------------------------------------------------------------------------------

Step "The game is closed"
if (GameRunning) { Stop-Release "Cities: Skylines is running. Close it: the build deploys, and a running game holds the DLL." } else { Ok "not running" }

Step "The git tree is committed"
$dirty = @(git -C $root status --porcelain)
if ($dirty.Count -gt 0) { Stop-Release "$($dirty.Count) uncommitted change(s). Commit first, so the tag can point at what was uploaded." }
else { Ok ("clean, at " + (git -C $root rev-parse --short HEAD)) }

# -CompilersPassedAt: checked here, at the start, so a run that cannot skip them stops before hours of tests.
$skipCompilers = $false
if ($CompilersPassedAt) {
    Step "The bundles are byte for byte what they were at $CompilersPassedAt (-CompilersPassedAt: Metal and AMD passed there)"
    $passedAt = ("" + (git -C $root rev-parse --verify --quiet "$CompilersPassedAt^{commit}")).Trim()
    if (-not $passedAt) { Stop-Release "-CompilersPassedAt $CompilersPassedAt is not a commit here" }
    else {
        git -C $root merge-base --is-ancestor $passedAt HEAD
        if ($LASTEXITCODE -ne 0) { Stop-Release "-CompilersPassedAt $CompilersPassedAt is not an ancestor of HEAD" }
        else {
            $changedBundles = @(git -C $root diff --name-only $passedAt HEAD -- "RealLight/Resources/*.bundle")
            $shippedThen = @(git -C $root ls-tree --name-only $passedAt -- "RealLight/Resources/" | Where-Object { $_ -match '\.bundle$' })
            $shippedNow = @(Get-ChildItem (Join-Path $root "RealLight\Resources") -Filter *.bundle | ForEach-Object { "RealLight/Resources/" + $_.Name })
            $added = @($shippedNow | Where-Object { $shippedThen -notcontains $_ })
            if ($changedBundles.Count -gt 0 -or $added.Count -gt 0) {
                Stop-Release ("bundles changed since ${CompilersPassedAt}: " + (@($changedBundles + $added) -join ", ") + " -- run without -CompilersPassedAt")
            } else {
                $skipCompilers = $true
                Ok ("$($shippedNow.Count) bundles unchanged since " + $passedAt.Substring(0, 12) + ": Apple's and AMD's compiler steps will be skipped")
            }
        }
    }
}

Step "The ModsLibCS1 submodule is committed, pinned and pushed"
$sub = Join-Path $root "ModsLibCS1"
if (-not (Test-Path (Join-Path $sub "ModsLibCS1.props"))) { Stop-Release "ModsLibCS1 is missing: git submodule update --init" }
else {
    $subDirty = @(git -C $sub status --porcelain)
    $pinned = ((git -C $root ls-tree HEAD ModsLibCS1) -split "\s+")[2]
    $subHead = (git -C $sub rev-parse HEAD).Trim()
    if ($subDirty.Count -gt 0) { Stop-Release "ModsLibCS1 has $($subDirty.Count) uncommitted change(s)" }
    elseif ($subHead -ne $pinned) { Stop-Release "ModsLibCS1 is at $subHead but this repo pins ${pinned}: commit the submodule pointer" }
    else {
        git -C $sub fetch -q origin
        $onRemote = @(git -C $sub branch -r --contains $pinned)
        if ($onRemote.Count -eq 0) { Stop-Release "ModsLibCS1 commit $pinned is not on its remote: push it" }
        else { Ok ("pinned " + $pinned.Substring(0, 7) + ", clean, on " + $onRemote[0].Trim()) }
    }
}

Step "The version is new"
$modCs = Get-Content (Join-Path $root "RealLight\Mod.cs") -Raw
if ($modCs -notmatch 'public const string Version = "(\d+\.\d+\.\d+)"') { Stop-Release "Mod.Version not found in Mod.cs"; $version = "0.0.0" } else { $version = $Matches[1] }
$tags = @(git -C $root tag --list "v*" --sort=-v:refname)
$lastTag = if ($tags.Count -gt 0) { $tags[0] } else { "(no tag yet)" }
# 0.1.0 is the alpha and stays 0.1.0 at its release (the author's call 2026-11-26): a 0.x number is allowed here.
if ($tags -contains "v$version") { Stop-Release "Mod.Version is $version and v$version is already a tag: raise the version first (Mod.cs). A number is never reused." }
else { Ok "Mod.Version $version, last tag $lastTag" }

Step "The changelog has this version dated"
$changelog = Get-Content (Join-Path $root "CHANGELOG.md") -Raw -Encoding UTF8
# "## 0.1.0 (alpha) <em dash> 2026-12-xx". The dash from its code point: this file stays ASCII (PowerShell 5.1
# reads a script without a byte-order mark as ANSI).
$dash = [string][char]0x2014
$heading = "(?m)^## " + [regex]::Escape($version) + "( \([^)]*\))? " + $dash + " (.+)$"
if ($changelog -notmatch $heading) { Stop-Release "CHANGELOG.md has no '## $version ... -- <date>' section" }
elseif ($Matches[2] -match "unreleased") { Stop-Release "CHANGELOG.md still says '## $version ... unreleased': put the date in" }
else { Ok "## $version, dated $($Matches[2].Trim())" }

# No personal name in any tracked file, README.md and LICENSE included: since 12-05 their copyright line holds the
# author's Steam display name (as in Real Glass and Volumetric Weather). The name is read from LICENSE's copyright
# line as the file was FIRST committed, word by word, so this script never spells it; the display name (today's
# copyright line, also git's user.name) is left out of the words. Whole words only.
Step "No personal name in the repo's files"
function CopyrightName($text) { if (("" + $text) -match '(?m)^Copyright \(c\) \d{4} (.+?)\s*$') { $Matches[1] } else { "" } }
$firstLicense = @(git -C $root log --diff-filter=A --format=%H -- LICENSE) | Select-Object -Last 1
$firstName = if ($firstLicense) { CopyrightName ((git -C $root show "${firstLicense}:LICENSE") -join "`n") } else { "" }
$shownName = CopyrightName (Get-Content (Join-Path $root "LICENSE") -Raw)
$shownWords = @($shownName -split "\s+")
$words = @(((("" + (git -C $root config user.name)) + " " + $firstName) -split "\s+") | Where-Object { $_.Length -ge 3 -and $shownWords -notcontains $_ } | Select-Object -Unique | ForEach-Object { [regex]::Escape($_) })
if ($words.Count -eq 0) { Note "no name to look for (git's user.name and the first LICENSE's line are the display name): not checked" }
else {
    $hits = @(git -C $root grep -w -i -l -E ($words -join "|") -- .)
    if ($hits.Count -gt 0) { Stop-Release "the author's name is in: $($hits -join ', ')" } else { Ok "in no tracked file (README.md and LICENSE name '$shownName')" }
}
$private = @(git -C $root ls-files AGENTS.md CLAUDE.md docs | Where-Object { $_ -ne "docs/RELEASE-CHECKLIST.md" })
if ($private.Count -gt 0) { Stop-Release "tracked though local-only: $($private -join ', ')" } else { Ok "local working notes excluded" }

# Day to day only the Windows bundles are built: the Mac and Linux ones go stale, and an old Mac bundle would pass
# every check below (test-metal included) while shipping old shaders. By hash, not by date (a checkout's dates
# say nothing): build-bundle.ps1 and build-performance-bundle.ps1 record what each bundle was built from.
Step "Every bundle was built from these shader sources (.\build-bundle.ps1 and .\build-performance-bundle.ps1 -All)"
$mainHash = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot "bundle-sources.ps1")
$perfHash = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot "bundle-sources.ps1") -Performance
$fsrHash = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot "bundle-sources.ps1") -Fsr
$stampFile = Join-Path $root "RealLight\Resources\bundles-built-from.txt"
$stamps = @{}
if (Test-Path $stampFile) { foreach ($line in Get-Content $stampFile) { if ($line -match '^(\S+)\s+(\S+)') { $stamps[$Matches[1]] = $Matches[2] } } }
$present = @()
foreach ($b in $bundles) {
    $path = Join-Path $root "RealLight\Resources\$($b.File).bundle"
    $want = if ($b.Folder -eq "Performance") { $perfHash } elseif ($b.Folder -eq "Fsr") { $fsrHash } else { $mainHash }
    if (-not (Test-Path $path)) {
        if ($b.Needed) { Stop-Release "$($b.File).bundle is missing" } else { Note "$($b.File).bundle is not there: the Performance tab stands down on that platform (the author's keep-or-drop call)" }
        continue
    }
    $present += $b
    if ($want -notmatch '^[0-9a-f]{64}$' -or $stamps[$b.Stamp] -ne $want) {
        $how = if ($b.Folder -eq "Performance") { ".\build-performance-bundle.ps1 -All" } elseif ($b.Folder -eq "Fsr") { ".\build-fsr-bundle.ps1 -All" } else { ".\build-bundle.ps1" }
        Stop-Release "$($b.File).bundle was built from older sources (or never recorded): run $how, commit, run again"
    } else { Ok "$($b.File).bundle from sources $($want.Substring(0, 12))" }
}

# The shipped notices: the libraries shipped beside the DLL, the Lucide icons (the root CLAUDE.md's button rule) and
# the section on the shaders standing in for the game's own (excluded from the MIT licence and its copyright, as
# LICENSE's exception says). Those shaders (every .shader / .cginc in Ports\ but RLSurface.cginc, which is our own;
# BuildingSurface, Lamps, SkyLut; the Performance tab's PropInstance, TreeInstance and TreeBillboard) are left out
# of the public copy of the source, and GameLight.cs is published outside the MIT licence: each must be covered by
# tools\public-source-withheld.txt, the list tools\publish-source.ps1 publishes by. Its syntax is in its header;
# the few lines below read it the same way (a path, " | " columns after it ignored, "/**" a folder, "!" an exception).
Step "THIRD-PARTY-NOTICES.md names what ships with a licence; the public-source list covers every shader standing in for the game's"
$notices = Get-Content (Join-Path $root "THIRD-PARTY-NOTICES.md") -Raw -Encoding UTF8
$section = "Shaders standing in for the game" + [char]0x27 + "s own"
$unnamed = @(@("UnifiedUILib", "CitiesHarmony.API", "Lucide", $section) | Where-Object { $notices -notmatch [regex]::Escape($_) })
if ($unnamed.Count -gt 0) { Stop-Release ("not named in THIRD-PARTY-NOTICES.md: " + ($unnamed -join ", ")) } else { Ok "UnifiedUILib, CitiesHarmony.API, Lucide, the section '$section' named" }
$ports = @(Get-ChildItem (Join-Path $root "UnityProject\Assets\RealLight\Ports") -File | Where-Object { @(".shader", ".cginc") -contains $_.Extension -and $_.Name -ne "RLSurface.cginc" } | ForEach-Object { "UnityProject/Assets/RealLight/Ports/" + $_.Name })
$ports += @("UnityProject/Assets/RealLight/BuildingSurface.shader", "UnityProject/Assets/RealLight/Lamps.shader", "UnityProject/Assets/RealLight/SkyLut.shader",
    "UnityProject/Assets/Performance/Shaders/PropInstance.shader", "UnityProject/Assets/Performance/Shaders/TreeInstance.shader", "UnityProject/Assets/Performance/Shaders/TreeBillboard.shader")
$notMitFiles = @("RealLight/Lighting/GameLight.cs")
$listFile = Join-Path $root "tools\public-source-withheld.txt"
if (-not (Test-Path $listFile)) { Stop-Release "tools\public-source-withheld.txt is missing (the list of what the public source leaves out)" }
else {
    $withheldRules = @(); $notMitListed = @(); $listSection = ""
    foreach ($line in (Get-Content $listFile)) {
        $t = $line.Trim()
        if (-not $t -or $t.StartsWith("#")) { continue }
        if ($t -match '^\[(.+)\]$') { $listSection = $Matches[1]; continue }
        $p = ($t -split ' \| ')[0].Trim()
        if ($listSection -eq "withheld") { $withheldRules += $p } elseif ($listSection -eq "published-not-mit") { $notMitListed += $p }
    }
    function ListWithholds([string]$path) {
        if ($withheldRules -ccontains "!$path") { return $false }
        return @($withheldRules | Where-Object { $_ -ceq $path -or ($_.EndsWith("/**") -and $path.StartsWith($_.Substring(0, $_.Length - 2), [System.StringComparison]::Ordinal)) }).Count -gt 0
    }
    $uncovered = @($ports | Where-Object { -not (ListWithholds $_) }) + @($notMitFiles | Where-Object { $notMitListed -cnotcontains $_ -or (ListWithholds $_) })
    if ($uncovered.Count -gt 0) { Stop-Release ("not covered by tools\public-source-withheld.txt (withheld; GameLight.cs under [published-not-mit]): " + ($uncovered -join ", ")) }
    else { Ok "$($ports.Count) shaders standing in for the game's own withheld from the public source, GameLight.cs published outside MIT" }
}
# What gets pasted into the game's Share panel and dropped into its staging folder. Steam counts a line break as
# two characters and an apostrophe as five (&#39;).
Step "The Workshop pieces are there"
$preview = Join-Path $root "Workshop\PreviewImage.png"
if (-not (Test-Path $preview)) { Stop-Release "Workshop\PreviewImage.png is missing (512 x 512 PNG, under 1 MB; the author's pick)" }
else {
    $size = PngSize $preview; $bytes = (Get-Item $preview).Length
    if ($null -eq $size) { Stop-Release "Workshop\PreviewImage.png is not a PNG" }
    elseif ($size[0] -ne $size[1]) { Stop-Release "Workshop\PreviewImage.png is $($size[0]) x $($size[1]): square, 512 x 512" }
    elseif ($bytes -ge 1MB) { Stop-Release "Workshop\PreviewImage.png is $bytes bytes: under 1 MB" }
    else { Ok "PreviewImage.png $($size[0]) x $($size[1]), $([math]::Round($bytes / 1KB)) KB" }
}
$description = Join-Path $root "Workshop\Description.bbcode.txt"
if (-not (Test-Path $description)) { Stop-Release "Workshop\Description.bbcode.txt is missing" }
else {
    $text = (Get-Content $description -Raw -Encoding UTF8) -replace "`r`n", "`n"
    $steam = $text.Length + ([regex]::Matches($text, "`n")).Count + 4 * ([regex]::Matches($text, "'")).Count
    if ($steam -gt 8000) { Stop-Release "Workshop\Description.bbcode.txt is $steam of 8000 characters, Steam's way" }
    else { Ok "Description.bbcode.txt, $steam of 8000 characters Steam's way" }
    if ($text -match '(?i)\bDRAFT\b') { Stop-Release "Workshop\Description.bbcode.txt still says DRAFT" }
}
$note = Join-Path $root "Workshop\ChangeNotes\$version.bbcode.txt"
if (-not (Test-Path $note)) { Stop-Release "Workshop\ChangeNotes\$version.bbcode.txt is missing (the change note)" } else { Ok "ChangeNotes\$version.bbcode.txt" }
$shots = @(Get-ChildItem (Join-Path $root "Workshop\Screenshots") -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension -match '^\.(jpe?g|png)$' })
if ($shots.Count -eq 0) { Stop-Release "no screenshots in Workshop\Screenshots" }
else {
    $bad = @()
    foreach ($s in $shots) {
        $wh = if ($s.Extension -eq ".png") { PngSize $s.FullName } else { JpegSize $s.FullName }
        if ($null -eq $wh) { $bad += "$($s.Name) unreadable"; continue }
        if ($s.Length -ge 1MB) { $bad += "$($s.Name) $([math]::Round($s.Length / 1KB)) KB" }
        if ([Math]::Abs($wh[0] / $wh[1] - 16.0 / 9.0) -gt 0.01) { $bad += "$($s.Name) $($wh[0]) x $($wh[1]) (not 16:9)" }
    }
    $untracked = @($shots | Where-Object { -not (git -C $root ls-files -- "Workshop/Screenshots/$($_.Name)") })
    if ($bad.Count -gt 0) { Stop-Release ("screenshots: " + ($bad -join "; ") + " (the checklist: 16:9, under 1 MB each)") }
    else { Ok "$($shots.Count) screenshots, 16:9, each under 1 MB" }
    if ($shots.Count -lt 5 -or $shots.Count -gt 8) { Note "$($shots.Count) screenshots: the checklist suggests 5-8 (the author's pick)" }
    if ($untracked.Count -gt 0) { Note ("not in git: " + (($untracked | ForEach-Object { $_.Name }) -join ", ")) }
}

# ---- 2. Build ------------------------------------------------------------------------------------------------------

Step "Build the mod and deploy it into Addons\Mods\LightAndShade"
# Looked at again: a DLL swapped under a running game is the old copy loaded beside a new file.
if (GameRunning) { Write-Host "   STOP  Cities: Skylines is running: not building (it would deploy under the game)." -ForegroundColor Red; exit 1 }
$build = @(& dotnet build (Join-Path $root "RealLight\RealLight.csproj") -p:Deploy=true -nologo -v:m 2>&1 | ForEach-Object { "$_" })
if ($LASTEXITCODE -ne 0 -or ($build -match "error CS")) { $build | Where-Object { $_ -match "error" } | ForEach-Object { Write-Host "   $_" }; Stop-Release "the build failed" }
elseif (-not (Test-Path $deployedDll) -or -not (SameFile $builtDll $deployedDll)) { Stop-Release "the deployed DLL is not the one built (built = deployed)" }
else { Ok ("built and deployed, SHA-256 {0}, {1} compiler warning(s)" -f (Get-FileHash $deployedDll -Algorithm SHA256).Hash.Substring(0, 8), @($build | Where-Object { $_ -match "warning CS" }).Count) }

Step "The deployed DLL carries Mod.Version"
if (-not (Test-Path $deployedDll)) { Stop-Release "$deployedDll is not there" }
else {
    $deployedVersion = DllVersion $deployedDll
    if ((ReleaseOf $deployedVersion) -ne $version) { Stop-Release ("the deployed DLL is $deployedVersion, not " + $version + ".*") } else { Ok "$deployedVersion" }
}

# The csproj embeds a bundle only if its file exists, so a missing file gives a clean build and a stand-down on
# that platform. Read the DLL, from its bytes (Windows' application control can block a fresh DLL loaded by path).
Step "The deployed DLL embeds every resource, byte for byte"
$asm = [System.Reflection.Assembly]::ReflectionOnlyLoad([System.IO.File]::ReadAllBytes($deployedDll))
$resourceNames = @($asm.GetManifestResourceNames())
$embedded = @()
$csproj = Get-Content (Join-Path $root "RealLight\RealLight.csproj") -Raw
foreach ($m in [regex]::Matches($csproj, '<EmbeddedResource Include="([^"]+)" LogicalName="([^"]+)"')) {
    $include = $m.Groups[1].Value; $logical = $m.Groups[2].Value
    foreach ($f in @(Get-ChildItem (Join-Path $root "RealLight\$include") -File -ErrorAction SilentlyContinue)) {
        $embedded += ,@(($logical -replace '%\(Filename\)%\(Extension\)', $f.Name), $f.FullName)
    }
}
$embedded += ,@("ModsLibCS1.sheet.png", (Join-Path $root "ModsLibCS1\sprites\sheet.png"))
$embedded += ,@("ModsLibCS1.sheet.txt", (Join-Path $root "ModsLibCS1\sprites\sheet.txt"))
$embedded += ,@("ModsLibCS1.icons.png", (Join-Path $root "RealLight\Resources\PanelIcons.png"))
$embedded += ,@("ModsLibCS1.icons.txt", (Join-Path $root "RealLight\Resources\PanelIcons.txt"))
$badRes = @()
foreach ($e in $embedded) {
    if ($resourceNames -notcontains $e[0]) { $badRes += "$($e[0]) not embedded"; continue }
    $stream = $asm.GetManifestResourceStream($e[0])
    try { $inside = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash } finally { $stream.Close() }
    if ($inside -ne (Get-FileHash -LiteralPath $e[1] -Algorithm SHA256).Hash) { $badRes += "$($e[0]) differs from disk" }
}
foreach ($b in $present) { if ($resourceNames -notcontains "RealLight.Resources.$($b.File).bundle") { $badRes += "$($b.File).bundle not embedded" } }
# Guard against a regex that reads nothing from the csproj: icon, the Real Glass profile (Volumetric Weather's is made from
# its own defaults since 2026-12-09: no file), the localization files, 4 ModsLibCS1.
if ($embedded.Count -lt 7 + @($present).Count) { $badRes += "only $($embedded.Count) resources read from RealLight.csproj + ModsLibCS1 (is the regex still right?)" }
if ($badRes.Count -gt 0) { Stop-Release ($badRes -join "; ") } else { Ok "$($embedded.Count) resources, as on disk ($(($present | ForEach-Object { $_.File }) -join ', ') among them)" }

Step "Every bundle holds every shader of its list, with real code for every API of its platform"
foreach ($b in $present) {
    $builderText = Get-Content (Join-Path $root "UnityProject\Assets\Editor\$($b.Builder)") -Raw
    $names = @()
    foreach ($m in [regex]::Matches($builderText, ('"Assets/' + $b.Folder + '/([\w/]+)\.shader"'))) {
        $line = Select-String -Path (Join-Path $root "UnityProject\Assets\$($b.Folder)\$($m.Groups[1].Value).shader") -Pattern '^\s*Shader\s+"([^"]+)"' | Select-Object -First 1
        if ($line) { $names += $line.Matches[0].Groups[1].Value }
    }
    $out = Run (Join-Path $PSScriptRoot "bundle-apis.ps1") @("-Bundle", (Join-Path $root "RealLight\Resources\$($b.File).bundle"), "-Expect", $b.Platforms, "-Shaders", ($names -join ","))
    if ($script:lastExit -ne 0) { $out | Select-Object -Last 5 | ForEach-Object { Write-Host "   $_" }; Stop-Release "$($b.File).bundle failed bundle-apis.ps1" }
    else { Ok "$($b.File).bundle: $($names.Count) shaders, platforms $($b.Platforms)" }
}

Step "The deployed folder holds exactly the four shipped files"
$inFolder = @(Get-ChildItem $deployed -File | Select-Object -ExpandProperty Name)
$extra = @($inFolder | Where-Object { $shipped -notcontains $_ })
$missing = @($shipped | Where-Object { $inFolder -notcontains $_ })
if ($extra.Count -gt 0) { Stop-Release "extra file(s) in Addons\Mods\LightAndShade, which would be uploaded: $($extra -join ', ')" }
elseif ($missing.Count -gt 0) { Stop-Release "missing from Addons\Mods\LightAndShade: $($missing -join ', ')" }
else {
    $stale = @($sources.Keys | Where-Object { -not (SameFile (Join-Path $deployed $_) $sources[$_]) })
    if ($stale.Count -gt 0) { Stop-Release "not the repo's copy: $($stale -join ', ')" } else { Ok (($shipped -join ", ") + "; the libraries and notices the repo's") }
}
$subfolders = @(Get-ChildItem $deployed -Directory | Select-Object -ExpandProperty Name)
if ($subfolders.Count -gt 0) { Stop-Release "folder(s) in Addons\Mods\LightAndShade, which would be uploaded: $($subfolders -join ', ')" }
# The mod was "Real Light" (Addons\Mods\RealLight, RealLight.dll) until 2026-12-05: a copy left there is a second mod
# the game loads beside this one (both patch the same methods, both draw).
$oldFolder = Join-Path (Split-Path -Parent $deployed) "RealLight"
if (Test-Path (Join-Path $oldFolder "*.dll")) { Stop-Release "Addons\Mods\RealLight still holds the mod under its old name: the game would load both. Move it out" }

# The public copy of the source (tools\publish-source.ps1): HEAD minus the withheld files, checked file by file
# (tree, withheld paths, includes, the game's identifiers, personal data, secrets, identity) and built from a clone.
# A dry run only: it pushes nothing; the push is by hand, after the upload. Exit 0 = no problem, 1 = problems
# counted (among them: the source changed while v<version> is already a public tag: raise the version), 2 = stopped
# before its checks finished. Never prints a personal name or address (file names only).
Step "The public source: tools\publish-source.ps1, a dry run on HEAD (never -Push), its copy built"
$out = Run (Join-Path $PSScriptRoot "publish-source.ps1") @("-Ref", "HEAD", "-BeforeUpload")
$summary = (@($out | Where-Object { $_ -match '^Files published:' }) | Select-Object -First 1) -join ""
if ($script:lastExit -ne 0) {
    $out | Where-Object { $_ -match '^\s*(PROBLEM|STOP)\b' } | Select-Object -First 10 | ForEach-Object { Write-Host "   $_" }
    Stop-Release "publish-source.ps1 failed (exit $($script:lastExit)): $(if ($summary) { $summary } else { Last $out })"
} else { Ok "$summary; $((@($out | Where-Object { $_ -match '^The copy:' }) | Select-Object -First 1) -join '')" }

# ---- 3. Tests ------------------------------------------------------------------------------------------------------

Step "The offline tests"
foreach ($t in $offlineTests) {
    $out = Run (Join-Path $PSScriptRoot "test-$t.ps1") @()
    if (-not (Passed $out)) { $out | Where-Object { $_ -match '^\s*FAIL' } | Select-Object -First 8 | ForEach-Object { Write-Host "   $_" }; Stop-Release "test-$t failed ($(Last $out))" }
    else { Ok "test-$t : $(Last $out)" }
}

# Every editor test on both APIs. The Dynamic Resolution / Lumina lines are kept for their own step below.
$drLines = New-Object System.Collections.Generic.List[string]
foreach ($api in $apis) {
    Step "The Unity 5.6 editor tests on $(if ($api -eq 'GLCore') { 'OpenGL Core (what Linux draws on)' } else { 'Direct3D 11 (what Windows draws on)' })"
    foreach ($t in $unityTests) {
        $script = if ($t -eq "lamp-bench") { Join-Path $PSScriptRoot "lamp-bench.ps1" } else { Join-Path $PSScriptRoot "test-$t.ps1" }
        $out = Run $script @() $api
        $drawn = @($out | Where-Object { $_ -match 'the editor drew on' })
        foreach ($l in ($out | Where-Object { $_ -match '^(ok|FAIL)\s' -and ($_ -match '(?i)dynamic resolution|\blumina\b|two renders|twice a frame|size change|smaller.*larger|another size' -or $_ -cmatch '\bDR\b') })) { $drLines.Add("$api  $t  $l") }
        if (-not (Passed $out)) {
            $out | Where-Object { $_ -match '^\s*FAIL|CHECK FAILED' } | Select-Object -First 8 | ForEach-Object { Write-Host "   $_" }
            Stop-Release "test-$t on $api failed ($(Last $out))"
        } elseif ($api -eq "GLCore" -and $drawn.Count -eq 0 -and @("light-passes", "shade-probe", "shade-pixel", "shade-halo", "bounce", "shine", "city-height", "contact-shadows") -notcontains $t) {
            Stop-Release "test-$t on GLCore never said which device it drew on (tools\unity-api.ps1 not wired in?)"
        } else { Ok "test-$t : $(Last $out)" }
    }
}

# A release gate since 2026-11-20 (the author: "Make sure to also test Dynamic Resolution always before release,
# in Unity"), whether or not the round touched rendering: the probes of the mods' way of drawing (test-dr-camera:
# the game's camera disabled and rendered by hand into a target of another size; test-depth-binds: the binds at
# a smaller and a larger target, twice a frame, a size change) and every shader test's own DR cases, above, on
# both APIs. Their lines, here, as the numbers to report before staging.
Step "Dynamic Resolution and Lumina (the release gate's numbers, from the runs above)"
if ($drLines.Count -eq 0) { Stop-Release "no Dynamic Resolution line was seen in any test's output" }
else { foreach ($l in $drLines) { Write-Host ("   " + $l.Substring(0, [Math]::Min(230, $l.Length))) } }

Step "The stack sampler's soak (the stutter probe's native calls, Direct3D 11)"
$out = Run (Join-Path $PSScriptRoot "test-stack-sampler.ps1") @()
if (-not (Passed $out)) { Stop-Release "test-stack-sampler failed ($(Last $out))" } else { Ok "test-stack-sampler : $(Last $out)" }

Step "Apple's Metal compiler on the three mac bundles (every program and kernel, Metal 1.1 and the newest)"
if ($skipCompilers) { Ok "SKIPPED (-CompilersPassedAt $CompilersPassedAt): the bundles are the bytes that passed there" }
foreach ($which in $(if ($skipCompilers) { @() } else { @("", "-Performance", "-Fsr") })) {
    $name = if ($which -eq "-Fsr") { "reallight-fsr-mac" } elseif ($which) { "reallight-performance-mac" } else { "reallight-mac" }
    if (-not ($present | Where-Object { $_.File -eq $name })) { Note "$name.bundle not shipped: not compiled"; continue }
    $out = Run (Join-Path $PSScriptRoot "test-metal.ps1") $(if ($which) { @($which) } else { @() })
    if (-not (Passed $out)) { $out | Where-Object { $_ -match '^FAIL' } | Select-Object -First 8 | ForEach-Object { Write-Host "   $_" }; Stop-Release "test-metal on $name failed ($(Last $out))" }
    else { Ok ("$name : " + ((@($out | Where-Object { $_ -match 'Metal programs of' }) | Select-Object -First 1) -join "")) }
}

Step "AMD's compiler on the three win bundles (every Direct3D 11 program and compute, RDNA4..Vega, no spills; about an hour)"
if ($skipCompilers) { Ok "SKIPPED (-CompilersPassedAt $CompilersPassedAt): the bundles are the bytes that passed there" }
# FSR 3.1's own bundle too (2026-12-20): its compute passes are the default anti-aliasing on every Direct3D 11 card.
foreach ($which in $(if ($skipCompilers) { @() } else { @("", "-Performance", "-Fsr") })) {
    $name = if ($which -eq "-Fsr") { "reallight-fsr-win" } elseif ($which) { "reallight-performance-win" } else { "reallight-win" }
    $out = Run (Join-Path $PSScriptRoot "test-amd.ps1") $(if ($which) { @($which) } else { @() })
    if (-not (Passed $out)) { $out | Where-Object { $_ -match '^FAIL' } | Select-Object -First 8 | ForEach-Object { Write-Host "   $_" }; Stop-Release "test-amd on $name failed ($(Last $out))" }
    else { Ok ("$name : " + ((@($out | Where-Object { $_ -match 'compiled program builds' }) | Select-Object -First 1) -join "")) }
}

# ---- 4. Other mods on our methods (never stops) --------------------------------------------------------------------

Step "Other installed mods on the game methods Light and Shade patches (tools\scan-mods.ps1; read, never a stop)"
$out = Run (Join-Path $PSScriptRoot "scan-mods.ps1") @("-Dll", $deployedDll)
$out | Where-Object { $_ -notmatch '^\s+\w+\.\w+(, \w+\.\w+)+$' } | ForEach-Object { Write-Host "   $_" }
if (@($out | Where-Object { $_ -match '^FAIL' }).Count -gt 0) { Note "the scan itself failed: read above" }

# ---- 5. Stage ------------------------------------------------------------------------------------------------------

if (-not $workshopId) {
    Step "The first upload: Addons\Mods\LightAndShade is what the Share button uploads"
    Ok "nothing to copy or move: no Workshop item yet (`$workshopId is empty)"
} else {
    Step "The subscribed Workshop folder (item $workshopId)"
    if (-not (Test-Path $workshop)) { Stop-Release "$workshop does not exist: subscribe to the item (and let Steam download it) first" }
    else {
        $liveDll = Join-Path $workshop "LightAndShade.dll"
        if (Test-Path $liveDll) { Ok "holds $(DllVersion $liveDll) now" } else { Ok "exists, no DLL in it yet" }
    }
    Step "Copy the four files in and read them back"
    if ($DryRun) { Write-Host "   dry   would copy $($shipped -join ', ') -> $workshop" }
    else {
        foreach ($name in $shipped) { Copy-Item (Join-Path $deployed $name) (Join-Path $workshop $name) -Force -ErrorAction Stop }
        $bad = @($shipped | Where-Object { -not (SameFile (Join-Path $deployed $_) (Join-Path $workshop $_)) })
        if ($bad.Count -gt 0) { Stop-Release "$($bad -join ', ') differ(s) after the copy; is Steam re-verifying the folder? Try again." }
        Ok "the subscribed folder now holds $(DllVersion (Join-Path $workshop 'LightAndShade.dll')), hashes identical"
    }
    Step "Park the local Addons\Mods copy so the game loads only the subscribed one"
    if ($DryRun) { Write-Host "   dry   would move $deployed -> $parked" }
    else {
        if (Test-Path $parked) { Remove-Item $parked -Recurse -Force -ErrorAction Stop }
        Move-Item $deployed $parked -ErrorAction Stop
        Ok "moved to $parked"
    }
}

# ---- 6. What is left -----------------------------------------------------------------------------------------------

Write-Host ""
Write-Host ("Took {0:hh\:mm\:ss}." -f ((Get-Date) - $started))
if ($DryRun -and $problems -gt 0) { Write-Host "DRY RUN finished with $problems problem(s) above. A real run would have stopped at the first." -ForegroundColor Yellow; exit 1 }
if ($DryRun) { Write-Host "DRY RUN finished: every check passed. Run it without -DryRun to stage the release." -ForegroundColor Green; exit 0 }

Write-Host "Ready: $version ($deployedVersion) is built, tested and deployed in Addons\Mods\LightAndShade." -ForegroundColor Green
Write-Host ""
Write-Host "By hand, in this order (docs\RELEASE-CHECKLIST.md, sections 2-8):"
Write-Host "  0. The shaders' licence question (CLAUDE.md, NEXT / OPEN) decided: the ports ship in this DLL's bundles."
Write-Host "  1. Launch the game, load a city, a few minutes: the panel used (every tab), a resolution"
Write-Host "     change, Dynamic Resolution (or Lumina) below 100% if installed, a factor change. Quit the game."
Write-Host "  2. powershell -NoProfile -ExecutionPolicy Bypass -File tools\release.ps1 -AfterRun   (the logs; must be clean)"
Write-Host "  3. Content Manager -> Mods -> Light and Shade -> Share. Drop Workshop\PreviewImage.png into the staging folder"
Write-Host "     (the panel's folder button); title Light and Shade; description = Workshop\Description.bbcode.txt; change"
Write-Host "     note = Workshop\ChangeNotes\$version.bbcode.txt. Share, hidden at first."
Write-Host "  4. On the Steam page: Harmony (2040656402) as a required item, the screenshots, tags, Public."
Write-Host "  5. Tell Claude the item's id: it goes into this script (`$workshopId), README and CHANGELOG; then tag"
Write-Host "     v$version, push the tag, the GitHub release (pre-release)."
Write-Host "  6. The public copy of the source, once that is committed (this script never pushes it):"
Write-Host "     powershell -NoProfile -ExecutionPolicy Bypass -File tools\publish-source.ps1 -Push"
Write-Host "  Not checkable here: a Mac and a Linux run in game (a player's, if not yours); the look."
