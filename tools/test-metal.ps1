# Compiles every Metal program Light and Shade ships with Apple's own Metal compiler, so a shader the Mac
# would refuse is caught before an upload, not by a player (Real Glass's check, after its 2026-10-22
# release broke on every Mac: "Shader 'RealGlass/Glass' is not supported on this GPU/graphics API
# (Metal, 'Apple M1')"):
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-metal.ps1
#   ... -Bundle <another mac bundle> -Std macos-metal1.1         # another build, one version
#   ... -Performance                                              # the Performance tab's bundle (2026-12-04)
#
#   ... -Fsr                                                      # FSR 3.1's bundle (2026-12-22)
#
# -Fsr: reallight-fsr-mac.bundle by FsrBundleBuilder.cs's list, its compute passes as -Performance's below. More is asked of them,
# as what compiles here can still be wrong there: no texture read and written in one pass (an older Mac has that for 32-bit
# formats alone), one kernel a compute shader.
#
# -Performance: reallight-performance-mac.bundle, its shaders from PerformanceBundleBuilder.cs's list, AND its
# compute shaders (GpuTreeCull.compute: GpuTrees' culling, on a Mac when supportsComputeShaders): their Metal
# kernels sit in the bundle as plain text ([uint32, changes with each build][uint32 length = text + 13][the text, NUL-ended],
# entry point computeMain), each compiled like a shader's program. FAIL when the list names a compute shader and
# the bundle holds no kernel. The release runs both (tools\release.ps1).
#
# A RELEASE CHECK: it reads RealLight\Resources\reallight-mac.bundle, which only a Mac build writes
# (.\build-bundle.ps1 with every platform; day to day only the Windows bundle is built). Run against a
# Mac bundle older than the shaders, it proves the tool works and checks THAT bundle's code: it says
# nothing about whether today's shaders compile on Metal, and every shader the old bundle lacks FAILS
# (as it must: a shipped bundle without one is a stand-down on the Mac).
#
# Needs Apple's Metal Developer Tools for Windows (behind an Apple account sign-in at
# developer.apple.com/download/all: "Metal Developer Tools for Windows"; Apple's own licence, used in
# place here, nothing of it redistributed), which runs on any GPU: by default it is looked for in
# Program Files\Metal Developer Tools, or set $env:RL_METAL (or $env:RG_METAL, Real Glass's) to
# metal.exe. Its installer's PATH step can fail ("unable to add to PATH"); nothing here needs the PATH.
#
# Why it can see what the Mac sees: Unity 5.6 ships Metal as SOURCE (HLSLcc's translation of each
# program, the text in the bundle's Metal blob), and the Mac compiles it when the shader loads, with
# the system's Metal compiler -- the front end metal.exe is. A program it refuses makes Unity call
# the whole shader unsupported, and Light and Shade stands down (or, for a ported game shader, the port is
# not used). This cuts every program out of the mac bundle (bundle-apis.ps1 -DumpDir: the exact
# bytes) and compiles each at every -Std language version: the oldest the Mac has (Metal 1.1, macOS
# 10.11) and the newest this compiler knows (a current Mac compiles at its newest).
#
# The shaders: BundleBuilder.cs's one list (the file build-bundle.ps1 reads), each name from its
# file's own Shader "..." line (the ports under Ports\ and BuildingSurface carry the game's names),
# checked both ways against the shaders the bundle's own table of contents holds -- never a hand list.
#
# FAIL when a program does not compile at a version, a shader of the list is missing from the bundle
# or has no Metal programs, or the bundle holds a shader the list does not. Warnings are counted, not
# failed (HLSLcc's code is full of unused variables). The table also prints each program's textures,
# samplers and buffers against Metal's limits (16 samplers a function, Unity 5.6 giving every texture
# its own: Real Glass's CHANGELOG 1.1.3).
# What it cannot see: the GPU's own back-end compile when a pipeline is made, and anything at run
# time (wrong pixels; the HLSLcc "not" that is never false is bundle-apis.ps1's to find).

param(
    [string]$Metal = $(if ($env:RL_METAL) { $env:RL_METAL } elseif ($env:RG_METAL) { $env:RG_METAL } else { Join-Path $env:ProgramFiles "Metal Developer Tools\bin\metal.exe" }),
    [string]$Bundle = "",
    [switch]$Performance,
    [switch]$Fsr,
    [string[]]$Std = @("macos-metal1.1", "metal4.0"),
    [string]$OutDir = (Join-Path $env:TEMP "rl_metalcheck"),
    [int]$CallSeconds = 120
)

$ErrorActionPreference = "Continue"
$root = Split-Path -Parent $PSScriptRoot
$fails = 0
function Fail([string]$text) { Write-Host "FAIL $text"; $script:fails++ }

# A comma-joined list is one token when the script is run with -File, so split either way.
$Std = @($Std | ForEach-Object { $_ -split "," } | ForEach-Object { $_.Trim() } | Where-Object { $_ })

if (-not $Bundle) { $Bundle = Join-Path $root ("RealLight\Resources\" + $(if ($Fsr) { "reallight-fsr-mac.bundle" } elseif ($Performance) { "reallight-performance-mac.bundle" } else { "reallight-mac.bundle" })) }
# The list's file and the asset folder its shaders sit in (the bundle's table of contents names them by it).
$builderName = if ($Fsr) { "FsrBundleBuilder.cs" } elseif ($Performance) { "PerformanceBundleBuilder.cs" } else { "BundleBuilder.cs" }
$folder = if ($Fsr) { "Fsr" } elseif ($Performance) { "Performance" } else { "RealLight" }

if (Test-Path $Metal -PathType Container) { $Metal = Join-Path $Metal "metal.exe" }
if (-not (Test-Path $Metal)) {
    Write-Host "FAIL metal.exe not found at $Metal -- install Apple's Metal Developer Tools for Windows there, or pass -Metal / set RL_METAL"
    exit 1
}
if (-not (Test-Path $Bundle)) { Write-Host "FAIL no bundle at $Bundle"; exit 1 }
$bundleItem = Get-Item $Bundle
Write-Host ("bundle: {0} ({1} bytes, written {2:yyyy-MM-dd HH:mm})" -f $bundleItem.FullName, $bundleItem.Length, $bundleItem.LastWriteTime)

# Every run in its own folder: nothing is ever deleted.
$run = Join-Path $OutDir (Get-Date -Format "yyyyMMdd-HHmmss")
$blobs = Join-Path $run "blobs"
$src = Join-Path $run "metal"
$air = Join-Path $run "air"
New-Item -ItemType Directory -Force $blobs, $src, $air | Out-Null

# The shaders: BundleBuilder.cs's list; each file's Shader "..." line gives the name stored in the
# bundle; its asset path (lower case) is what the bundle's table of contents lists.
$builder = Join-Path $root "UnityProject\Assets\Editor\$builderName"
$builderText = Get-Content $builder -Raw
$files = @([regex]::Matches($builderText, ('"Assets/' + $folder + '/([\w/]+)\.shader"')) | ForEach-Object { $_.Groups[1].Value })
$computes = @([regex]::Matches($builderText, ('"Assets/' + $folder + '/([\w/]+)\.compute"')) | ForEach-Object { $_.Groups[1].Value })
if ($files.Count -eq 0) { Write-Host "FAIL no shader names found in $builder"; exit 1 }
$listed = @{}
foreach ($f in $files) {
    $m = Select-String -Path (Join-Path $root "UnityProject\Assets\$folder\$f.shader") -Pattern '^\s*Shader\s+"([^"]+)"' | Select-Object -First 1
    if (-not $m) { Fail "$f.shader has no Shader `"...`" line"; continue }
    $listed[("assets/$folder/$f.shader").ToLowerInvariant()] = $m.Matches[0].Groups[1].Value
}

# Both ways against the bundle's own table of contents (its m_Container asset paths).
$text = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($Bundle))
$inBundle = @([regex]::Matches($text, ('assets/' + $folder.ToLowerInvariant() + '/[A-Za-z0-9_/]+\.shader')) | ForEach-Object { $_.Value.ToLowerInvariant() } | Sort-Object -Unique)
foreach ($path in $inBundle) { if (-not $listed.ContainsKey($path)) { Fail "$path is in the bundle but not in $builderName's list" } }
$names = @()
foreach ($path in ($listed.Keys | Sort-Object)) {
    if ($inBundle -notcontains $path) { Fail "$($listed[$path]) ($path) is not in this bundle (built before the shader was added: a stale bundle?)"; continue }
    $names += $listed[$path]
}
Write-Host ("{0} shaders in $builderName's list, {1} in the bundle, {2} checked" -f $listed.Count, $inBundle.Count, $names.Count)

# The blobs, decompressed. bundle-apis' own checks (empty blobs, the HLSLcc "not", sampler slots)
# run in build-bundle.ps1 already: here only its dump is wanted, so its exit code is not ours.
if ($names.Count -gt 0) {
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot "bundle-apis.ps1") -Bundle $Bundle -Shaders ($names -join ",") -DumpDir $blobs | Out-Null
}

# One program per "#include <metal_stdlib>" in a blob. Its text is not always NUL-terminated (the
# next record's bytes can follow at once), so it is cut by its length: each program is
# [uint32 length][uint32 16]["xlatMtlMain\0"][the text], the length counted from the 16 (Unity 5.6,
# read by Real Glass 2026-10-22). The stage from its entry point (HLSLcc names every one xlatMtlMain).
$programs = New-Object System.Collections.Generic.List[object]
foreach ($name in $names) {
    $safe = $name.Replace('/', '_')
    $blob = Join-Path $blobs "$safe-Metal.bin"
    if (-not (Test-Path $blob)) { Fail "$name`: no Metal blob in $Bundle"; continue }
    $bytes = [IO.File]::ReadAllBytes($blob)
    $code = [Text.Encoding]::ASCII.GetString($bytes)
    $k = 0
    for ($at = $code.IndexOf("#include <metal_stdlib>", [StringComparison]::Ordinal); $at -ge 0; $at = $code.IndexOf("#include <metal_stdlib>", $end, [StringComparison]::Ordinal)) {
        $end = $at + 1
        if ($at -lt 20 -or $code.Substring($at - 12, 12) -ne "xlatMtlMain`0" -or [BitConverter]::ToUInt32($bytes, $at - 16) -ne 16) {
            Fail "$name`: a Metal program at byte $at without the record layout this test reads (another Unity version?)"
            continue
        }
        $end = $at + [BitConverter]::ToUInt32($bytes, $at - 20) - 16
        if ($end -le $at -or $end -gt $bytes.Length) { Fail "$name`: a Metal program at byte $at whose length runs past its blob"; $end = $at + 1; continue }
        $program = $code.Substring($at, $end - $at)
        $stage = if ($program -match '(?m)^(vertex|fragment|kernel)\s+\S+\s+xlatMtlMain') { $Matches[1] } else { "unknown" }
        $file = Join-Path $src ("{0}.{1}.{2}.metal" -f $safe, $k, $stage)
        $slice = New-Object byte[] ($end - $at)
        [Array]::Copy($bytes, $at, $slice, 0, $slice.Length)
        [IO.File]::WriteAllBytes($file, $slice)
        $slots = { param($kind) @([regex]::Matches($program, "\[\[\s*$kind\s*\((\d+)\)\s*\]\]") | ForEach-Object { [int]$_.Groups[1].Value }) }
        $programs.Add([pscustomobject]@{ Shader = $name; Index = $k; Stage = $stage; File = $file
            Textures = @(& $slots "texture").Count; Samplers = @(& $slots "sampler").Count
            TopSampler = (@(& $slots "sampler") + @(-1) | Measure-Object -Maximum).Maximum
            Buffers = @(& $slots "buffer").Count })
        $k++
    }
    if ($k -eq 0) { Fail "$name`: its Metal blob holds no program (an EMPTY blob: the compiler produced nothing for Metal)" }
}

# The compute shaders' kernels: plain text in the bundle, each [uint32][uint32 length = text + 13] then the text up
# to its NUL (read 2026-12-04 in reallight-performance-mac.bundle: 4 kernels). The first uint32 is NOT a marker: it
# changed between two builds of the same sources (0x7D8AD74A, then 0x224BD74A; a hash?). A kernel is found by its
# entry point (kernel void computeMain) and its length field is checked, so a changed layout fails rather than passes.
if ($computes.Count -gt 0) {
    $raw = [IO.File]::ReadAllBytes($Bundle)
    $kernels = 0
    for ($at = $text.IndexOf("#include <metal_stdlib>", [StringComparison]::Ordinal); $at -ge 0; $at = $text.IndexOf("#include <metal_stdlib>", $at + 1, [StringComparison]::Ordinal)) {
        if ($at -lt 8) { continue }
        $end = $text.IndexOf([char]0, $at)
        if ($end -lt 0) { Fail "a Metal kernel at byte $at with no end"; continue }
        $program = $text.Substring($at, $end - $at)
        if ($program -notmatch '(?m)^kernel\s+void\s+computeMain') { continue }
        if ([BitConverter]::ToUInt32($raw, $at - 4) -ne $program.Length + 13) { Fail "a Metal kernel at byte $at whose length field is not its text's (another Unity version?)"; continue }
        if ($Fsr -and $program -match "access::read_write") { Fail "FSR kernel $kernels reads and writes one texture (an older Mac cannot)" }
        $file = Join-Path $src ("compute.{0}.kernel.metal" -f $kernels)
        [IO.File]::WriteAllText($file, $program, [Text.Encoding]::ASCII)
        $slots = { param($kind) @([regex]::Matches($program, "\[\[\s*$kind\s*\((\d+)\)\s*\]\]") | ForEach-Object { [int]$_.Groups[1].Value }) }
        $programs.Add([pscustomobject]@{ Shader = "compute " + ($computes -join ", "); Index = $kernels; Stage = "kernel"; File = $file
            Textures = @(& $slots "texture").Count; Samplers = @(& $slots "sampler").Count
            TopSampler = (@(& $slots "sampler") + @(-1) | Measure-Object -Maximum).Maximum
            Buffers = @(& $slots "buffer").Count })
        $kernels++
    }
    if ($Fsr -and $kernels -ne $computes.Count) { Fail "$kernels Metal kernels for $($computes.Count) compute shaders" }
    if ($kernels -eq 0) { Fail ("$builderName lists " + ($computes -join ", ") + ".compute but the bundle holds no Metal kernel") }
    Write-Host ("{0} compute shader(s) in the list, {1} Metal kernels in the bundle" -f $computes.Count, $kernels)
}

# One metal.exe run, its output as text; "TIMEOUT ..." when it has not finished in $CallSeconds.
function Invoke-Metal([string[]]$arguments) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $Metal
    $psi.Arguments = ($arguments | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }) -join ' '
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $process = [System.Diagnostics.Process]::Start($psi)
    # Both pipes read as they fill: a full pipe would stall the compiler.
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    if (-not $process.WaitForExit($CallSeconds * 1000)) {
        & taskkill.exe /T /F /PID $process.Id 2>&1 | Out-Null
        $process.WaitForExit(10000) | Out-Null
        return [pscustomobject]@{ Exit = -1; Text = "TIMEOUT: Apple's compiler had not finished after $CallSeconds s" }
    }
    $process.WaitForExit()
    return [pscustomobject]@{ Exit = $process.ExitCode; Text = $stdout.Result + $stderr.Result }
}

$rows = New-Object System.Collections.Generic.List[object]
foreach ($p in $programs) {
    $row = [ordered]@{ Shader = $p.Shader.Replace("RealLight/", ""); Program = "$($p.Index) $($p.Stage)"
        Textures = $p.Textures; Samplers = "$($p.Samplers) (top $($p.TopSampler))"; Buffers = $p.Buffers }
    if ($p.TopSampler -ge 16) { Fail ("{0} program {1} ({2}): sampler slot {3}, past Metal's 16" -f $p.Shader, $p.Index, $p.Stage, $p.TopSampler) }
    foreach ($s in $Std) {
        $out = Join-Path $air ("{0}.{1}.air" -f [IO.Path]::GetFileNameWithoutExtension($p.File), $s)
        $r = Invoke-Metal @("-std=$s", "-c", $p.File, "-o", $out)
        $warnings = @([regex]::Matches($r.Text, '(?m): warning: ')).Count
        if ($r.Exit -ne 0 -or -not (Test-Path $out)) {
            $errors = @($r.Text -split "`n" | Where-Object { $_ -match 'error' } | ForEach-Object { ($_ -replace '^.*?\.metal:', '').Trim() })
            Fail ("{0} program {1} ({2}) at {3}: {4}" -f $p.Shader, $p.Index, $p.Stage, $s, $(if ($errors.Count) { $errors[0] } else { $r.Text.Trim() }))
            foreach ($e in @($errors | Select-Object -Skip 1 -First 4)) { Write-Host "     $e" }
            $row[$s] = "FAILED"
        }
        else { $row[$s] = "ok" + $(if ($warnings) { " ($warnings warnings)" } else { "" }) }
    }
    $rows.Add([pscustomobject]$row)
}

$rows | Format-Table -AutoSize | Out-String -Width 200 | Write-Host
Write-Host "Metal sources and compiled AIR: $run"
Write-Host ("{0} Metal programs of {1} shaders compiled at {2} (Apple's compiler, the text in {3})" -f $programs.Count, $names.Count, ($Std -join ", "), $bundleItem.Name)
if ($fails -gt 0) { Write-Host "$fails failure(s)"; exit 1 }
Write-Host "pass"
