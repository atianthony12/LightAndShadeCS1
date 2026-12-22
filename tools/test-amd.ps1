# Builds every shader Light and Shade ships for AMD's graphics chips with AMD's own shader compiler, so a
# shader AMD's driver would choke on is caught before an upload, not by a player (Volumetric
# Weather's check, 2026-10-07, then Real Glass's, adapted to this mod's bundle):
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\test-amd.ps1
#   ... -Rga D:\Tools\RGA\rga.exe -Targets gfx1100 -Dx11Targets @()     # another RGA folder, one chip
#   ... -Performance                                                     # the Performance tab's bundle (2026-12-04)
#   ... -Fsr                                                             # FSR 3.1's bundle (2026-12-20)
#   ... -Only Horizon,Camera,SkyLut,Tone                                  # selected main shaders for an audit
#
# -Performance: reallight-performance-win.bundle, its shaders from PerformanceBundleBuilder.cs's list, AND its
# compute shaders (GpuTreeCull.compute): their Direct3D 11 programs sit in the bundle as whole DXBC containers
# (compute = program type 5 in the SHEX chunk), each built for every chip -- Direct3D 12 with --cs-blob and a
# root signature with UAVs, and Direct3D 11 with --dxbc. FAIL when the list names a compute shader and the bundle
# holds no compute program. The release runs both (tools\release.ps1).
#
# -Fsr (2026-12-20): reallight-fsr-win.bundle, FsrBundleBuilder.cs's list (Assets/Fsr: RealLight/FsrInputs and the seven
# compute passes of AMD's FSR 3.1), by the same two routes. The two more passes of the Mac's and Linux's bundles
# (the builder's MoreFiles) are not in this one: test-metal.ps1 -Fsr compiles the Mac's.
#
# A RELEASE CHECK, on the Windows bundle (RealLight\Resources\reallight-win.bundle, the one the day's
# builds write): it checks the bytes that bundle holds, so it is as current as the last
# .\build-bundle.ps1 -Only win.
#
# Needs Radeon GPU Analyzer (free, MIT, github.com/GPUOpen-Tools/radeon_gpu_analyzer), which runs on
# any GPU: by default it is looked for in Documents\Projects\RGA, or set $env:RL_RGA (or $env:RG_RGA,
# Real Glass's). Used in place; nothing of it ships with the mod.
#
# Every chip gets the EXACT bytes in the shipped Windows bundle (the Direct3D 11 programs, pulled out
# by shaderdump.ps1 -Raw), not a recompile, by one of two routes:
#   -Targets (RDNA3 and newer): RGA's Direct3D 12 mode with the AMD driver compiler it bundles
#     (--offline, amdxc64.dll), which takes compiled DXBC but only for RDNA3+. A pipeline needs both
#     stages, so each pixel program is paired with a vertex program of its shader that links to it.
#     The pipeline state here is wide on purpose (POSITION, NORMAL, TANGENT, COLOR, TEXCOORD0-7 in;
#     eight half-float targets out; 128 textures, 14 constant buffers, 16 samplers), so a program
#     fails for its own sake, not this file's. A program that fails there is reported with whether
#     the Direct3D 11 route built it (then suspect the pipeline state before the shader).
#   -Dx11Targets (RDNA2 and older): RGA's Direct3D 11 mode -- the game's own API -- with --dxbc, one
#     program at a time.
#
# The shaders: BundleBuilder.cs's one list (the file build-bundle.ps1 reads), each name from its
# file's own Shader "..." line (the ports under Ports\ and BuildingSurface carry the game's names),
# checked both ways against the shaders the bundle's own table of contents holds -- never a hand list.
#
# FAIL when a program does not compile for a chip, when it spills registers to scratch memory (the
# classic way a big shader becomes far slower on one vendor than another), when a shader of the list
# has no Direct3D 11 programs in the bundle, or when the bundle holds a shader the list does not. The
# table also prints registers and size, to compare with earlier releases.
#
# Chips: gfx900 = Vega (RX Vega 56/64, Radeon VII), gfx1010 = RX 5000 (RDNA1), gfx1030 = RX 6000
# (RDNA2), gfx1100 = RX 7000 (RDNA3), gfx1201 = RX 9000 (RDNA4). `rga -s dx12 --offline -l` and
# `rga -s dx11 -l` list what each route can take. Polaris (RX 400/500) is in neither list.
# What it cannot see: a player's exact driver build (RGA bundles its own copy of AMD's compiler),
# Direct3D 11 on RDNA3+ itself (Direct3D 12 there: same compiler, another front door), and anything
# at run time (hangs, wrong pixels).

param(
    [string]$Rga = $(if ($env:RL_RGA) { $env:RL_RGA } elseif ($env:RG_RGA) { $env:RG_RGA } else { Join-Path $env:USERPROFILE "Documents\Projects\RGA\rga.exe" }),
    [string]$Bundle = "",
    [switch]$Performance,
    [switch]$Fsr,
    [string]$Only = "",
    [string[]]$Targets = @("gfx1100", "gfx1201"),
    [string[]]$Dx11Targets = @("gfx1030", "gfx1010", "gfx900"),
    [string]$OutDir = (Join-Path $env:TEMP "rl_amdcheck"),
    # One compile takes 1-3 s; RGA fed a damaged program can run for good instead of failing
    # (2026-10-20: a truncated pixel program, 8 GB and climbing after two minutes).
    [int]$CallSeconds = 120
)

$ErrorActionPreference = "Continue"
$root = Split-Path -Parent $PSScriptRoot
$fails = 0
function Fail([string]$text) { Write-Host "FAIL $text"; $script:fails++ }

# A comma-joined list is one token when the script is run with -File, so split either way.
$Targets = @($Targets | ForEach-Object { $_ -split "," } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$Dx11Targets = @($Dx11Targets | ForEach-Object { $_ -split "," } | ForEach-Object { $_.Trim() } | Where-Object { $_ })

if (-not $Bundle) { $Bundle = Join-Path $root ("RealLight\Resources\" + $(if ($Fsr) { "reallight-fsr-win.bundle" } elseif ($Performance) { "reallight-performance-win.bundle" } else { "reallight-win.bundle" })) }
# The list's file and the asset folder its shaders sit in (the bundle's table of contents names them by it).
$builderName = if ($Fsr) { "FsrBundleBuilder.cs" } elseif ($Performance) { "PerformanceBundleBuilder.cs" } else { "BundleBuilder.cs" }
$folder = if ($Fsr) { "Fsr" } elseif ($Performance) { "Performance" } else { "RealLight" }

if (Test-Path $Rga -PathType Container) { $Rga = Join-Path $Rga "rga.exe" }
if (-not (Test-Path $Rga)) {
    Write-Host "FAIL rga.exe not found at $Rga -- install Radeon GPU Analyzer there, or pass -Rga / set RL_RGA"
    exit 1
}
if (-not (Test-Path $Bundle)) { Write-Host "FAIL no bundle at $Bundle"; exit 1 }
$bundleItem = Get-Item $Bundle
Write-Host ("bundle: {0} ({1} bytes, written {2:yyyy-MM-dd HH:mm})" -f $bundleItem.FullName, $bundleItem.Length, $bundleItem.LastWriteTime)

# Every run in its own folder: nothing is ever deleted.
$run = Join-Path $OutDir (Get-Date -Format "yyyyMMdd-HHmmss")
$dxbc = Join-Path $run "dxbc"
$isa = Join-Path $run "isa"
New-Item -ItemType Directory -Force $dxbc, $isa | Out-Null

# The shaders: BundleBuilder.cs's list; each file's Shader "..." line gives the name stored in the
# bundle; its asset path (lower case) is what the bundle's table of contents lists.
$builder = Join-Path $root "UnityProject\Assets\Editor\$builderName"
$builderText = Get-Content $builder -Raw
if ($Fsr) { $builderText = ($builderText -split 'string\[\] MoreFiles')[0] } # the Windows bundle's files alone
$files = @([regex]::Matches($builderText, ('"Assets/' + $folder + '/([\w/]+)\.shader"')) | ForEach-Object { $_.Groups[1].Value })
$computes = @([regex]::Matches($builderText, ('"Assets/' + $folder + '/([\w/]+)\.compute"')) | ForEach-Object { $_.Groups[1].Value })
if ($Fsr -and ($Performance -or $computes.Count -ne 7)) {
    Write-Host "FAIL -Fsr expects the seven passes in FsrBundleBuilder.cs and cannot be combined with -Performance"
    exit 1
}
if ($files.Count -eq 0) { Write-Host "FAIL no shader names found in $builder"; exit 1 }
$listed = @{}
foreach ($f in $files) {
    $m = Select-String -Path (Join-Path $root "UnityProject\Assets\$folder\$f.shader") -Pattern '^\s*Shader\s+"([^"]+)"' | Select-Object -First 1
    if (-not $m) { Fail "$f.shader has no Shader `"...`" line"; continue }
    $listed[("assets/$folder/$f.shader").ToLowerInvariant()] = @($m.Matches[0].Groups[1].Value, $f)
}

# Both ways against the bundle's own table of contents (its m_Container asset paths).
$raw = [IO.File]::ReadAllBytes($Bundle)
$text = [Text.Encoding]::ASCII.GetString($raw)
foreach ($compute in $computes) {
    if (-not $text.Contains(("assets/$folder/$compute.compute").ToLowerInvariant())) {
        Fail "$compute.compute is missing from the bundle"
    }
}
$inBundle = @([regex]::Matches($text, ('assets/' + $folder.ToLowerInvariant() + '/[A-Za-z0-9_/]+\.shader')) | ForEach-Object { $_.Value.ToLowerInvariant() } | Sort-Object -Unique)
foreach ($path in $inBundle) { if (-not $listed.ContainsKey($path)) { Fail "$path is in the bundle but not in $builderName's list" } }

if ($Only) {
    $selected = @($Only -split ',' | ForEach-Object { $_.Trim() })
    if ($Fsr -or $Performance -or @($selected | Where-Object { $files -notcontains $_ }).Count) {
        Write-Host "FAIL -Only requires file names from the main bundle's list, without extensions"
        exit 1
    }
    Write-Host "Partial audit of $Only. The release requires the full run."
}
$shaders = @()
foreach ($path in ($listed.Keys | Sort-Object)) {
    if ($Only -and $selected -notcontains $listed[$path][1]) { continue }
    $name = $listed[$path][0]
    if ($inBundle -notcontains $path) { Fail "$name ($path) is not in this bundle (built before the shader was added: a stale bundle?)"; continue }
    # A child process each: shaderdump compiles a C# type, which can be added once per session.
    $out = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot "shaderdump.ps1") -Name $name -AssetFile $Bundle -OutDir $dxbc -Raw
    $safe = $name.Replace('/', '_')
    $ps = @(Get-ChildItem $dxbc -Filter "$safe.*.ps.dxbc")
    $vs = @(Get-ChildItem $dxbc -Filter "$safe.*.vs.dxbc")
    $other = @(Get-ChildItem $dxbc -Filter "$safe.*.xx.dxbc")
    if ($ps.Count -eq 0 -or $vs.Count -eq 0) { Fail "$name`: no Direct3D 11 programs found in the bundle ($(@($out)[-1]))"; continue }
    if ($other.Count -gt 0) { Fail "$name`: $($other.Count) program(s) neither vertex nor pixel (a stage this test does not build)" }
    $shaders += [pscustomobject]@{ Name = $name; Short = ($listed[$path][1] -replace '/', '_'); Ps = $ps; Vs = $vs }
}
$programCount = ($shaders | ForEach-Object { $_.Ps.Count + $_.Vs.Count } | Measure-Object -Sum).Sum
Write-Host ("{0} shaders in $builderName's list, {1} in the bundle, {2} with {3} Direct3D 11 programs to build" -f $listed.Count, $inBundle.Count, $shaders.Count, $programCount)

# The compute shaders: their DXBC containers lie whole in the bundle (read 2026-12-04: 4 in
# reallight-performance-win.bundle). A container is taken when its chunk table holds a SHEX/SHDR chunk whose
# version token says compute (type 5), and its size stays inside the file.
$computePrograms = @()
if ($computes.Count -gt 0) {
    for ($at = $text.IndexOf("DXBC", [StringComparison]::Ordinal); $at -ge 0; $at = $text.IndexOf("DXBC", $at + 1, [StringComparison]::Ordinal)) {
        if ($at + 32 -gt $raw.Length) { break }
        $size = [BitConverter]::ToUInt32($raw, $at + 24)
        $chunks = [BitConverter]::ToUInt32($raw, $at + 28)
        if ($size -lt 32 -or $at + $size -gt $raw.Length -or $chunks -lt 1 -or $chunks -gt 16) { continue }
        $type = -1
        for ($c = 0; $c -lt $chunks; $c++) {
            $co = [BitConverter]::ToUInt32($raw, $at + 32 + 4 * $c)
            if ($co + 12 -gt $size) { $type = -1; break }
            $tag = $text.Substring($at + $co, 4)
            if ($tag -eq "SHEX" -or $tag -eq "SHDR") { $type = [BitConverter]::ToUInt32($raw, $at + $co + 8) -shr 16 }
        }
        if ($type -ne 5) { continue }
        $file = Join-Path $dxbc ("compute.{0}.cs.dxbc" -f $computePrograms.Count)
        $slice = New-Object byte[] $size
        [Array]::Copy($raw, $at, $slice, 0, $size)
        [IO.File]::WriteAllBytes($file, $slice)
        $computePrograms += Get-Item $file
    }
    if ($computePrograms.Count -lt $computes.Count) { Fail "$builderName lists $($computes.Count) compute shaders but the bundle holds only $($computePrograms.Count) compute programs" }
    Write-Host ("{0} compute shader(s) in the list, {1} Direct3D 11 compute programs in the bundle" -f $computes.Count, $computePrograms.Count)
}

# A pipeline description wide enough for every vertex program's inputs (extra elements are allowed),
# eight of the HDR targets the game renders to (the shade by pixel and the atmosphere write several at
# once), and a root signature with room for every constant buffer, texture and sampler Direct3D 11
# allows a stage (14 constant buffers, 128 textures, 16 samplers).
$gpso = Join-Path $run "state.gpso"
$elements = New-Object System.Collections.Generic.List[string]
$offset = 0
foreach ($e in @(@("POSITION", 0), @("NORMAL", 0), @("TANGENT", 0), @("COLOR", 0), @("TEXCOORD", 0), @("TEXCOORD", 1), @("TEXCOORD", 2), @("TEXCOORD", 3),
                  @("TEXCOORD", 4), @("TEXCOORD", 5), @("TEXCOORD", 6), @("TEXCOORD", 7))) {
    $elements.Add(('{{ "{0}", {1}, DXGI_FORMAT_R32G32B32A32_FLOAT, 0, {2}, D3D12_INPUT_CLASSIFICATION_PER_VERTEX_DATA, 0 }}' -f $e[0], $e[1], $offset))
    $offset += 16
}
@(
    "# schemaVersion", "1.0", "",
    "# InputLayoutNumElements", "$($elements.Count)", "",
    "# InputLayout", ($elements -join ",`r`n"), "",
    "# PrimitiveTopologyType", "D3D12_PRIMITIVE_TOPOLOGY_TYPE_TRIANGLE", "",
    "# NumRenderTargets", "8", "",
    "# RTVFormats", ("{ " + ((1..8 | ForEach-Object { "DXGI_FORMAT_R16G16B16A16_FLOAT" }) -join ", ") + " }")
) | Set-Content -Path $gpso -Encoding ascii

$rootSig = Join-Path $run "rootsig.hlsl"
'#define RS "RootFlags(ALLOW_INPUT_ASSEMBLER_INPUT_LAYOUT), DescriptorTable(CBV(b0, numDescriptors = 14), SRV(t0, numDescriptors = 128)), DescriptorTable(Sampler(s0, numDescriptors = 16))"' |
    Set-Content -Path $rootSig -Encoding ascii

function Measure-Isa([string]$file) {
    $lines = Get-Content $file
    return [pscustomobject]@{
        Spills = @($lines | Where-Object { $_ -match 'scratch_(load|store)' }).Count
        Size   = @($lines | Where-Object { $_ -match '^\s+(s_|v_|image_|buffer_|global_|scratch_|exp|ds_)' }).Count
    }
}

function ProgramName($file) { return ($file.Name -replace '\.dxbc$', '') }

# One RGA run, its output as text; "TIMEOUT ..." when it has not finished in $CallSeconds (then it
# is killed with everything it started).
function Invoke-Rga([string[]]$arguments) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $Rga
    $psi.Arguments = ($arguments | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }) -join ' '
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $process = [System.Diagnostics.Process]::Start($psi)
    # Both pipes read as they fill: a full pipe would stall RGA.
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    if (-not $process.WaitForExit($CallSeconds * 1000)) {
        & taskkill.exe /T /F /PID $process.Id 2>&1 | Out-Null
        $process.WaitForExit(10000) | Out-Null
        return "TIMEOUT: AMD's compiler had not finished after $CallSeconds s"
    }
    $process.WaitForExit()
    return $stdout.Result + $stderr.Result
}

$rows = New-Object System.Collections.Generic.List[object]
$dx12Failed = New-Object System.Collections.Generic.List[object]
$dx11Built = @{}

# The Direct3D 12 route: one pipeline. "ok" when both programs compiled (their numbers in $rows),
# "no" when they did not, "timeout" when RGA had to be stopped (already a FAIL: not retried).
function Build([string]$target, $shader, $p, $v) {
    $tag = "{0}.{1}+{2}" -f $shader.Short, ($p.Name -split '\.')[-3], ($v.Name -split '\.')[-3]
    $log = Invoke-Rga @("-s", "dx12", "--offline", "-c", $target, "--vs-blob", $v.FullName, "--ps-blob", $p.FullName,
        "--gpso", $gpso, "--rs-hlsl", $rootSig, "--rs-macro", "RS", "--isa", (Join-Path $isa "$tag.isa"), "-a", (Join-Path $isa "$tag.csv"))
    if ($log -like "TIMEOUT*") { Fail "$target $tag`: $log"; return "timeout" }
    $pixelIsa = Join-Path $isa "$($target)_$($tag)_pixel.isa"
    $vertIsa = Join-Path $isa "$($target)_$($tag)_vert.isa"
    if (-not (Test-Path $pixelIsa) -or -not (Test-Path $vertIsa)) { return "no" }
    foreach ($stage in @(@($p, $pixelIsa, "pixel"), @($v, $vertIsa, "vert"))) {
        $m = Measure-Isa $stage[1]
        $csv = Join-Path $isa "$($target)_$($tag)_$($stage[2]).csv"
        $st = if (Test-Path $csv) { Import-Csv $csv | Select-Object -First 1 } else { $null }
        $rows.Add([pscustomobject]@{ Chip = $target; Program = (ProgramName $stage[0])
            Size = $m.Size; VGPRs = $st.USED_VGPRs; SGPRs = $st.USED_SGPRs; Spills = $m.Spills })
    }
    return "ok"
}

foreach ($target in $Targets) {
    foreach ($s in $shaders) {
        $doneVs = @{}
        foreach ($p in $s.Ps) {
            $result = "no"
            foreach ($v in $s.Vs) {
                $result = Build $target $s $p $v
                if ($result -eq "ok") { $doneVs[$v.Name] = $true }
                if ($result -ne "no") { break }
            }
            if ($result -eq "no") { $dx12Failed.Add([pscustomobject]@{ Chip = $target; Program = $p; Text = "did not compile with any vertex program of $($s.Name)" }) }
        }
        foreach ($v in $s.Vs) {
            if ($doneVs[$v.Name]) { continue }
            $result = "no"
            foreach ($p in $s.Ps) { $result = Build $target $s $p $v; if ($result -ne "no") { break } }
            if ($result -eq "no") { $dx12Failed.Add([pscustomobject]@{ Chip = $target; Program = $v; Text = "did not compile with any pixel program of $($s.Name)" }) }
        }
    }
}

# The compute programs on the Direct3D 12 route: one each, a root signature with UAVs (the culling writes
# its lists into RWStructuredBuffers) and no input layout. RGA names its listing <chip>_<tag>_comp*.isa.
if ($computePrograms.Count -gt 0) {
    $rootSigCs = Join-Path $run "rootsig-cs.hlsl"
    '#define RS "DescriptorTable(CBV(b0, numDescriptors = 14), SRV(t0, numDescriptors = 128), UAV(u0, numDescriptors = 8)), DescriptorTable(Sampler(s0, numDescriptors = 16))"' |
        Set-Content -Path $rootSigCs -Encoding ascii
    foreach ($target in $Targets) {
        foreach ($c in $computePrograms) {
            $tag = ProgramName $c
            $log = Invoke-Rga @("-s", "dx12", "--offline", "-c", $target, "--cs-blob", $c.FullName,
                "--rs-hlsl", $rootSigCs, "--rs-macro", "RS", "--isa", (Join-Path $isa "$tag.isa"), "-a", (Join-Path $isa "$tag.csv"))
            if ($log -like "TIMEOUT*") { Fail "$target $($c.Name): $log"; continue }
            $isaFile = @(Get-ChildItem $isa -Filter "$($target)_$($tag)_comp*.isa")
            if ($isaFile.Count -eq 0) { $dx12Failed.Add([pscustomobject]@{ Chip = $target; Program = $c; Text = "did not compile: " + (($log -split "`n" | Where-Object { $_ -match 'error' } | Select-Object -First 1) -join '') }); continue }
            $m = Measure-Isa $isaFile[0].FullName
            $csvFile = @(Get-ChildItem $isa -Filter "$($target)_$($tag)_comp*.csv")
            $st = if ($csvFile.Count) { Import-Csv $csvFile[0].FullName | Select-Object -First 1 } else { $null }
            $rows.Add([pscustomobject]@{ Chip = $target; Program = $tag; Size = $m.Size; VGPRs = $st.USED_VGPRs; SGPRs = $st.USED_SGPRs; Spills = $m.Spills })
        }
    }
}

# The Direct3D 11 route: each program alone, its stage read from its own bytes. RGA names the
# listing <chip>_<the --isa file's name>.isa and the statistics all_<the -a file's name>.csv.
foreach ($target in $Dx11Targets) {
    foreach ($s in @($shaders) + @([pscustomobject]@{ Name = "compute"; Ps = $computePrograms; Vs = @() })) {
        foreach ($p in @($s.Ps) + @($s.Vs)) {
            $tag = "dx11.$target." + (ProgramName $p)
            $log = Invoke-Rga @("-s", "dx11", "-c", $target, "--dxbc", "--isa", (Join-Path $isa "$tag.isa"), "-a", (Join-Path $isa "$tag.csv"), $p.FullName)
            $isaFile = Join-Path $isa "$($target)_$tag.isa"
            if ($log -like "TIMEOUT*") { Fail "$target $($p.Name): $log"; continue }
            if ($log -notmatch "Building for $target\.\.\. succeeded" -or -not (Test-Path $isaFile)) {
                $why = ($log -split "`n" | Where-Object { $_ -match 'error' } | Select-Object -First 1)
                Fail "$target $($p.Name): did not compile $why"
                continue
            }
            $dx11Built[$p.Name] = $true
            $m = Measure-Isa $isaFile
            $csv = Join-Path $isa "all_$tag.csv"
            $st = if (Test-Path $csv) { Import-Csv $csv | Select-Object -First 1 } else { $null }
            $spills = $m.Spills
            if ($st -and $st.SCRATCH_MEM -match '^\d+$' -and [int]$st.SCRATCH_MEM -gt 0) { $spills = [math]::Max($spills, [int]$st.SCRATCH_MEM) }
            $rows.Add([pscustomobject]@{ Chip = "$target (dx11)"; Program = (ProgramName $p); Size = $m.Size; VGPRs = $st.USED_VGPRs; SGPRs = $st.USED_SGPRs; Spills = $spills })
        }
    }
}

# The Direct3D 12 route's failures, each with what the Direct3D 11 route made of the same bytes.
foreach ($f in $dx12Failed) {
    $note = if ($Dx11Targets.Count -eq 0) { "(the Direct3D 11 route not run)" }
            elseif ($dx11Built[$f.Program.Name]) { "(the Direct3D 11 route BUILT it: suspect this file's pipeline state first)" }
            else { "(the Direct3D 11 route did not build it either)" }
    Fail "$($f.Chip) $($f.Program.Name): $($f.Text) $note"
}

# A program can appear twice (built with two partners); one line each is enough.
$unique = @($rows | Sort-Object Chip, Program -Unique)
$unique | Format-Table -AutoSize | Out-String -Width 200 | Write-Host
foreach ($r in $unique) { if ($r.Spills -gt 0) { Fail "$($r.Chip) $($r.Program): $($r.Spills) scratch (spill) instructions" } }

Write-Host "ISA listings: $isa"
$chips = @($Targets) + @($Dx11Targets | ForEach-Object { "$_ (Direct3D 11)" })
Write-Host ("{0} compiled program builds on {1} (AMD's compiler, the bytes in {2})" -f $unique.Count, ($chips -join ", "), $bundleItem.Name)
if ($fails -gt 0) { Write-Host "$fails failure(s)"; exit 1 }
if ($Only) { Write-Host "Selected shaders only, no spills" } else { Write-Host "pass: no spills" }
