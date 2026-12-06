# The light bench's scene path-traced in Unreal Engine 5.8 (UnrealBench\, Scripts\bench.py): the
# lighting reference. Each probe of the Unity bench (UnityProject\Assets\Bench\Editor\LightBench.cs)
# is a 4-degree camera 6 m off its surface; the path tracer (no denoiser, -Samples a pixel) writes
# linear EXRs, the centre half of each is read and divided by the surface's albedo: the light it gets.
# Then the same probes from the Unity bench's 'real' system at the same sun heights, both on the
# light of open level ground in the sun (ground-sun = 1), side by side.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\ue-bench.ps1 [-Render] [-Suns 10,25,51] [-Samples 1024] [-Pixel [-City]]
#
# -Render runs Unreal first (the editor opens, builds the levels, renders, quits; the first run
# compiles shaders for a long while). Without it the last render's EXRs are read.
# -Look physical (the bench's PHYSICAL settings: shade 100%, ground 15%, buildings 50%, 60 km) or
# author (the author's LightAndShade.xml).

param(
    [switch]$Render,
    [double[]]$Suns = @(10, 25, 51),
    [int]$Samples = 1024,
    [int]$Size = 32,
    [string]$Look = 'physical',
    # The shade by pixel (the Unity bench's game-like views) against Unreal at the views' points, the
    # bounce settled over -Bounce frames; -City with the city height field's hidden sky.
    [switch]$Pixel, [int]$Bounce = 12, [switch]$City,
    # ... and the facade's points (a recess under an overhang, a sign's letters off the wall).
    [switch]$Facade,
    # The material swatches (PROTOTYPE): how many stops each material adds over its matte twin, seen from
    # real cameras, with no layer, today's one material and the material by pixel, against Unreal.
    [switch]$Swatches, [string]$MatUniform = '1,0.15',
    # The albedos the shade by pixel guesses for what the screen cannot show: 'model' (the mod's 25%
    # walls) or 'scene' (the bench's own, 50%: the light held apart from the guess).
    [string]$GuessAlbedo = 'model',
    # The sun on the faces the shade by pixel cannot see (1, the mod's) or not (0).
    [int]$UnseenSun = 1,
    # The bent normal's share and variant of the shade by pixel (bench.ps1 -Bent -BentVariant); 0 = off.
    [double]$Bent = 0.0, [int]$BentVariant = 0,
    # The share of the sky round the sun drawn as its own light through the sun's shadow (bench.ps1).
    [double]$AureoleLight = [double]::NaN,
    # ... through its own soft shadow (1) or the sun's (0); default bench.ps1's (the mod's).
    [int]$AureoleSoft = -1,
    [double]$AureoleWidth = [double]::NaN, [double]$AureoleTexels = [double]::NaN,
    # The sun's full angle in Unreal (degrees; 0.5357 = the real sun's) and, on the Unity side, the sun
    # spread by cloud (bench.ps1 -WideSun -WideAngle -WideReach -WideDepth).
    [double]$SunAngle = 0.5357, [double]$WideSun = 0.0, [double]$WideAngle = 30.0, [double]$WideReach = 3.0, [double]$WideDepth = 1.5,
    # Creases in sunlight on the Unity side (bench.ps1 -SunCreases): a look, the Unreal sun stays sharp.
    [double]$SunCreases = 0.0,
    # The faster gather's depth pyramid in the shade by pixel (bench.ps1 -DepthMips -DepthMipBias).
    [switch]$DepthMips, [double]$DepthMipBias = 0.0,
    # THE SKY (2026-11-14): Unreal's SkyAtmosphere, rasterised (deferred) as a game draws it, read in
    # tools\sky-colours.ps1's directions at -SkySuns, linear (xy, over the zenith, over a level white
    # card), against that tool's last table; -SkyTone then renders the same through Unreal's own
    # tonemapper (PNG) at an exposure that puts the white card at 1.0, from the linear run's card.
    # The aerosol: the mod's sky's at its default visibility (Atmosphere.Build(100 km, RealSky.SkyHaze, 0.15)), or -SkyAerosol.
    [switch]$Sky, [switch]$SkyTone, [double[]]$SkySuns = @(60, 30, 19, 10, 5, 2, -1), [int]$SkySize = 16,
    [double]$SkyAerosol = [double]::NaN, [string]$SkyOut = (Join-Path $PSScriptRoot '..\UnrealBench\Saved\SkyOut'),
    [string]$Out = (Join-Path $PSScriptRoot '..\UnrealBench\Saved\BenchOut')
)
$ErrorActionPreference = 'Stop'
$inv = [Globalization.CultureInfo]::InvariantCulture
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$project = Join-Path $root 'UnrealBench\UnrealBench.uproject'
$editor = 'C:\Program Files\Epic Games\UE_5.8\Engine\Binaries\Win64\UnrealEditor.exe'

if ($Render -and -not $Sky) {
    $env:RL_UE_SUNS = ($Suns | ForEach-Object { $_.ToString($inv) }) -join ','
    $env:RL_UE_SAMPLES = "$Samples"
    $env:RL_UE_SIZE = "$Size"
    $env:RL_UE_OUT = [IO.Path]::GetFullPath($Out)
    $env:RL_UE_SUNANGLE = $SunAngle.ToString($inv)
    $env:RL_UE_SWATCHES = if ($Swatches) { '1' } else { '' }
    # The haze as Light and Shade's daylight table has it at 60 km (the physical look's visibility).
    $managedFirst = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
    [void][System.Reflection.Assembly]::LoadFrom("$managedFirst\UnityEngine.dll")
    $asmFirst = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes((Join-Path $root 'RealLight\bin\Debug\LightAndShade.dll')))
    $env:RL_UE_AOD = $asmFirst.GetType('RealLight.Lighting.DaylightTable', $true)::AerosolDepth550([double]60).ToString($inv)
    Write-Host "the haze: aerosol depth $($env:RL_UE_AOD) at 550 nm (the daylight table's at 60 km)"
    Write-Host "Unreal: building the bench and path-tracing it ($Samples spp, $Size px) ..."
    $script = Join-Path $root 'UnrealBench\Scripts\bench.py'
    $proc = Start-Process -FilePath $editor -ArgumentList @("`"$project`"", "-ExecutePythonScript=`"$script`"", '-unattended', '-nosplash', '-log') -PassThru -Wait
    if (-not (Test-Path (Join-Path $Out 'done.txt')) -or (Get-Content (Join-Path $Out 'done.txt')) -ne 'ok') {
        throw "Unreal's render did not finish (exit $($proc.ExitCode)); see UnrealBench\Saved\Logs\UnrealBench.log"
    }
}

# A scanline OpenEXR without compression (Movie Render Queue's 'None'), half or float channels.
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
public static class Exr
{
    static string Str(BinaryReader r) { var b = new List<byte>(); byte c; while ((c = r.ReadByte()) != 0) b.Add(c); return Encoding.ASCII.GetString(b.ToArray()); }
    static float Half(ushort h)
    {
        int s = (h >> 15) & 1, e = (h >> 10) & 31, m = h & 1023;
        float v = e == 0 ? (float)(m * Math.Pow(2, -24)) : e == 31 ? (m == 0 ? float.PositiveInfinity : float.NaN) : (float)((1 + m / 1024.0) * Math.Pow(2, e - 15));
        return s == 1 ? -v : v;
    }
    // OpenEXR's ZIP: zlib, then a byte predictor, then the bytes' two halves interleaved.
    static byte[] Unzip(byte[] packed, int length)
    {
        var t = new byte[length];
        using (var z = new System.IO.Compression.DeflateStream(new MemoryStream(packed, 2, packed.Length - 2), System.IO.Compression.CompressionMode.Decompress))
        {
            int got = 0, k;
            while (got < length && (k = z.Read(t, got, length - got)) > 0) got += k;
            if (got != length) throw new Exception("short ZIP block");
        }
        for (int i = 1; i < length; i++) t[i] = (byte)(t[i - 1] + t[i] - 128);
        var o = new byte[length]; int half = (length + 1) / 2;
        for (int i = 0; i < length; i++) o[i] = (i & 1) == 0 ? t[i / 2] : t[half + i / 2];
        return o;
    }

    // The mean R, G, B over the picture's centre (share of each side), its size and the non-finite pixels.
    public static double[] Mean(string path, double share)
    {
        using (var r = new BinaryReader(File.OpenRead(path)))
        {
            if (r.ReadInt32() != 20000630) throw new Exception("not an EXR: " + path);
            int version = r.ReadInt32();
            if ((version & 0x200) != 0 || (version & 0x1800) != 0) throw new Exception("tiled, deep or multi-part: " + path);
            var names = new List<string>(); var types = new List<int>();
            int xMin = 0, yMin = 0, xMax = -1, yMax = -1, compression = -1;
            while (true)
            {
                string name = Str(r);
                if (name.Length == 0) break;
                string type = Str(r); int size = r.ReadInt32(); long end = r.BaseStream.Position + size;
                if (name == "channels")
                {
                    while (true) { string c = Str(r); if (c.Length == 0) break; names.Add(c); types.Add(r.ReadInt32()); r.ReadBytes(4); r.ReadInt32(); r.ReadInt32(); }
                }
                else if (name == "dataWindow") { xMin = r.ReadInt32(); yMin = r.ReadInt32(); xMax = r.ReadInt32(); yMax = r.ReadInt32(); }
                else if (name == "compression") compression = r.ReadByte();
                r.BaseStream.Position = end;
            }
            // None (0), ZIPS (2: one scanline a block) or ZIP (3: sixteen) -- what Movie Render Queue writes.
            int lines = compression == 0 || compression == 2 ? 1 : compression == 3 ? 16 : -1;
            if (lines < 0) throw new Exception("compression " + compression + " not read: " + path);
            int w = xMax - xMin + 1, h = yMax - yMin + 1;
            int blocks = (h + lines - 1) / lines;
            var offsets = new long[blocks];
            for (int i = 0; i < blocks; i++) offsets[i] = r.ReadInt64();
            int[] want = new int[3]; string[] rgb = { "R", "G", "B" };
            for (int k = 0; k < 3; k++) { want[k] = -1; for (int c = 0; c < names.Count; c++) if (names[c] == rgb[k] || names[c].EndsWith("." + rgb[k])) want[k] = c; if (want[k] < 0) throw new Exception("no " + rgb[k] + " in " + path); }
            int x0 = (int)(w * (1 - share) / 2), x1 = w - x0, y0 = (int)(h * (1 - share) / 2), y1 = h - y0;
            double[] sum = new double[3]; long n = 0; int bad = 0;
            var row = new float[names.Count][];
            int lineBytes = 0; for (int c = 0; c < names.Count; c++) lineBytes += w * (types[c] == 1 ? 2 : 4);
            byte[] block = null; int blockAt = -1;
            for (int y = y0; y < y1; y++)
            {
                int bi = y / lines;
                if (bi != blockAt)
                {
                    r.BaseStream.Position = offsets[bi];
                    r.ReadInt32(); int size = r.ReadInt32();
                    byte[] packed = r.ReadBytes(size);
                    int want_ = Math.Min(lines, h - bi * lines) * lineBytes;
                    block = compression == 0 || size == want_ ? packed : Unzip(packed, want_);
                    blockAt = bi;
                }
                var br = new BinaryReader(new MemoryStream(block, (y - bi * lines) * lineBytes, lineBytes));
                for (int c = 0; c < names.Count; c++)
                {
                    row[c] = new float[w];
                    for (int x = 0; x < w; x++) row[c][x] = types[c] == 1 ? Half(br.ReadUInt16()) : types[c] == 2 ? br.ReadSingle() : br.ReadUInt32();
                }
                for (int x = x0; x < x1; x++)
                {
                    double R = row[want[0]][x], G = row[want[1]][x], B = row[want[2]][x];
                    if (double.IsNaN(R + G + B) || double.IsInfinity(R + G + B)) { bad++; continue; }
                    sum[0] += R; sum[1] += G; sum[2] += B; n++;
                }
            }
            return new double[] { sum[0] / n, sum[1] / n, sum[2] / n, w, h, bad };
        }
    }
}
'@

if ($Sky) {
    $managedSky = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
    [void][System.Reflection.Assembly]::LoadFrom("$managedSky\UnityEngine.dll")
    $asmSky = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes((Join-Path $root 'RealLight\bin\Debug\LightAndShade.dll')))
    $aod = if ([double]::IsNaN($SkyAerosol)) { $asmSky.GetType('RealLight.Lighting.Atmosphere', $true)::Build(100.0, $asmSky.GetType('RealLight.Lighting.RealSky', $true)::SkyHaze, 0.15).AerosolDepth550 } else { $SkyAerosol }
    $linearOut = [IO.Path]::GetFullPath($SkyOut); $toneOut = $linearOut + '-tone'
    $ini = Join-Path $root 'UnrealBench\Config\DefaultEngine.ini'
    function RunSky([string]$dir, [bool]$tone, [string]$bias) {
        $env:RL_UE_MODE = 'sky'; $env:RL_UE_SUNS = ($SkySuns | ForEach-Object { $_.ToString($inv) }) -join ','
        $env:RL_UE_SIZE = "$SkySize"; $env:RL_UE_OUT = $dir; $env:RL_UE_AOD = $aod.ToString($inv); $env:RL_UE_SUNANGLE = $SunAngle.ToString($inv)
        $env:RL_UE_SKY_TONE = if ($tone) { '1' } else { '' }; $env:RL_UE_SKY_BIAS = $bias
        # The editor must not leave the project's engine settings changed (the file holds uncommitted lines of its own).
        $keep = [IO.File]::ReadAllBytes($ini); $hash = (Get-FileHash $ini).Hash
        Write-Host "Unreal: the sky ($(if ($tone) { 'tonemapped PNG' } else { 'linear EXR' }), aerosol $aod at 550 nm, $SkySize px) into $dir ..."
        try {
            $proc = Start-Process -FilePath $editor -ArgumentList @("`"$project`"", "-ExecutePythonScript=`"$(Join-Path $root 'UnrealBench\Scripts\bench.py')`"", '-unattended', '-nosplash', '-log') -PassThru -Wait
        }
        finally {
            if ((Get-FileHash $ini).Hash -ne $hash) { [IO.File]::WriteAllBytes($ini, $keep); Write-Host 'DefaultEngine.ini was changed by the editor: put back' }
            Remove-Item Env:RL_UE_MODE, Env:RL_UE_SKY_TONE, Env:RL_UE_SKY_BIAS -ErrorAction SilentlyContinue
        }
        if (-not (Test-Path (Join-Path $dir 'done.txt')) -or (Get-Content (Join-Path $dir 'done.txt')) -ne 'ok') {
            throw "Unreal's sky render did not finish (exit $($proc.ExitCode)); see UnrealBench\Saved\Logs\UnrealBench.log"
        }
    }
    function Xy3([double]$r, [double]$g, [double]$b) {
        # Unreal's working colour space: linear sRGB / Rec. 709 primaries, D65 (IEC 61966-2-1 matrix).
        $x = 0.4124 * $r + 0.3576 * $g + 0.1805 * $b; $y = 0.2126 * $r + 0.7152 * $g + 0.0722 * $b; $z = 0.0193 * $r + 0.1192 * $g + 0.9505 * $b
        $s = $x + $y + $z; return @(($x / $s), ($y / $s), $y)
    }
    if ($Render) { RunSky $linearOut $false '' }
    $man = Get-Content (Join-Path $linearOut 'sky.json') -Raw | ConvertFrom-Json
    $model = @{}
    $modelCsv = Join-Path $root 'docs\inzoi\sky-colours.csv'
    if (Test-Path $modelCsv) { Import-Csv $modelCsv | Where-Object { $_.Cfg -eq 'default' } | ForEach-Object { $model["$([double]$_.Sun)|$([double]$_.El)|$([double]$_.Az)"] = $_ } }
    $rows = New-Object System.Collections.Generic.List[object]
    $card = @{}
    foreach ($lv in $man.levels) {
        $h = [double]$lv.sun
        $c = [Exr]::Mean((Join-Path $linearOut ("{0}.{1:0000}.exr" -f $lv.job, 0)), 0.5)
        $white = (0.2126 * $c[0] + 0.7152 * $c[1] + 0.0722 * $c[2]) / $man.card_albedo
        $card[$h] = $white
        $zen = $null
        Write-Host ''
        Write-Host ("sun {0} deg -- Unreal SkyAtmosphere (deferred), level white card Y {1:E3}; model = tools\sky-colours.ps1 'default' (MODEL, xyW)" -f $h, $white)
        Write-Host ("{0,-14} {1,-15} {2,6} {3,8} | {4,-15} {5,6} {6,8} | {7}" -f 'view', 'UE xy', 'Y/zen', 'sky/card', 'model xy', 'Y/zen', 'phys/crd', 'dx dy (model - UE)')
        for ($i = 1; $i -lt $lv.frames.Count; $i++) {
            $name = $lv.frames[$i]
            $m = [Exr]::Mean((Join-Path $linearOut ("{0}.{1:0000}.exr" -f $lv.job, $i)), 0.5)
            $q = Xy3 $m[0] $m[1] $m[2]
            if ($name -eq 'sky-zenith') { $zen = $q[2] }
            $el = if ($name -eq 'sky-zenith') { 90.0 } else { [double]($name -replace '^sky-(\d+)up-.*$', '$1') }
            $az = if ($name -eq 'sky-zenith') { 0.0 } else { [double]($name -replace '^.*-(\d+)az$', '$1') }
            # Unreal's horizon camera looks 0.5 deg up (its frame all sky): against the model's 0.
            $mr = $model["$h|$el|$az"]
            $mc = if ($mr) { "{0:F4} {1:F4} {2,6:F2} {3,8:F3} | {4:+0.0000;-0.0000} {5:+0.0000;-0.0000}" -f [double]$mr.xW, [double]$mr.yW, [double]$mr.YZen, [double]$mr.Phys, ([double]$mr.xW - $q[0]), ([double]$mr.yW - $q[1]) } else { '-' }
            $row = [pscustomobject]@{ Sun = $h; View = $name; xUE = $q[0]; yUE = $q[1]; YZenUE = $q[2] / $zen; CardUE = $q[2] / $white; Model = $mc }
            $rows.Add($row)
            Write-Host ("{0,-14} {1:F4} {2:F4} {3,6:F2} {4,8:F3} | {5}" -f $name, $q[0], $q[1], $row.YZenUE, $row.CardUE, $mc)
        }
    }
    $rows | Export-Csv -NoTypeInformation -Path (Join-Path $root 'docs\inzoi\ue-sky.csv') -Encoding UTF8
    if ($SkyTone) {
        # The exposure that puts the level white card at 1.0 (Unreal's manual exposure bias, EV): from the linear run.
        $bias = ($card.Keys | ForEach-Object { "{0}:{1}" -f $_.ToString($inv), (-[Math]::Log($card[$_], 2)).ToString($inv) }) -join ','
        if ($Render) { RunSky $toneOut $true $bias }
        Add-Type -AssemblyName System.Drawing
        $tman = Get-Content (Join-Path $toneOut 'sky.json') -Raw | ConvertFrom-Json
        $toneRows = New-Object System.Collections.Generic.List[object]
        foreach ($lv in $tman.levels) {
            Write-Host ''
            Write-Host ("sun {0} deg -- through Unreal's tonemapper (its defaults, bloom/vignette/grain off), exposure bias {1:F2} EV: the white card at 1.0" -f $lv.sun, $lv.bias)
            for ($i = 0; $i -lt $lv.frames.Count; $i++) {
                $bmp = New-Object System.Drawing.Bitmap (Join-Path $toneOut ("{0}.{1:0000}.png" -f $lv.job, $i))
                $r = 0.0; $g = 0.0; $b = 0.0; $n = 0
                for ($y = [int]($bmp.Height / 4); $y -lt [int](3 * $bmp.Height / 4); $y++) { for ($x = [int]($bmp.Width / 4); $x -lt [int](3 * $bmp.Width / 4); $x++) { $p = $bmp.GetPixel($x, $y); $r += $p.R; $g += $p.G; $b += $p.B; $n++ } }
                $bmp.Dispose()
                $hex = '#{0:X2}{1:X2}{2:X2}' -f [int][Math]::Round($r / $n), [int][Math]::Round($g / $n), [int][Math]::Round($b / $n)
                $toneRows.Add([pscustomobject]@{ Sun = [double]$lv.sun; View = $lv.frames[$i]; Hex = $hex; Bias = [double]$lv.bias })
                Write-Host ("{0,-14} {1}" -f $lv.frames[$i], $hex)
            }
        }
        $toneRows | Export-Csv -NoTypeInformation -Path (Join-Path $root 'docs\inzoi\ue-sky-tone.csv') -Encoding UTF8
    }
    exit 0
}

$manifest = Get-Content (Join-Path $Out 'probes.json') -Raw | ConvertFrom-Json
function Lum($c) { return 0.2126 * $c[0] + 0.7152 * $c[1] + 0.0722 * $c[2] }

# Unreal: each probe's light (its reading / its albedo).
$ue = @{}
foreach ($lv in $manifest.levels) {
    $i = 0
    foreach ($pr in $lv.probes) {
        $file = Join-Path $Out ("{0}.{1:0000}.exr" -f $lv.job, $i)
        if (-not (Test-Path $file)) { throw "missing $file" }
        $m = [Exr]::Mean($file, 0.5)
        $a = if ($pr.surface -eq 'ground') { $manifest.albedo.ground } else { $manifest.albedo.wall }
        # (ConvertFrom-Json reads 10.0 as a decimal, "10.0": the key on the double, as $Suns.)
        $ue["$([double]$lv.sun)|$($pr.name)"] = @(($m[0] / $a), ($m[1] / $a), ($m[2] / $a))
        if ($m[5] -gt 0) { Write-Host "warning: $file has $($m[5]) non-finite pixels" }
        $i++
    }
}

# The Unity bench at the same heights: Light and Shade's sun and shade as the mod draws them.
$settings = Join-Path $env:LOCALAPPDATA 'Colossal Order\Cities_Skylines\LightAndShade.xml'
if ($Look -eq 'physical') {
    $settings = Join-Path $env:TEMP 'RealLight-physical.xml'
    '<RealLight><ShadeFill>100</ShadeFill><GroundBounce>15</GroundBounce><Buildings>50</Buildings><Visibility>60</Visibility><LowSunShadows>100</LowSunShadows></RealLight>' | Set-Content $settings -Encoding UTF8
}
# Physical: no sun in a shadow (the author's look lets 20-30% through, as DLSS 5 lightens cast shadows).
$strengthArgs = if ($Look -eq 'physical') { @('-ShadowStrength', '1') } else { @() }
if (-not [double]::IsNaN($AureoleLight)) { $strengthArgs += @('-AureoleLight', $AureoleLight.ToString($inv)) }
if ($AureoleSoft -ge 0) { $strengthArgs += @('-AureoleSoft', "$AureoleSoft") }
if ($WideSun -gt 0) { $strengthArgs += @('-WideSun', $WideSun.ToString($inv), '-WideAngle', $WideAngle.ToString($inv), '-WideReach', $WideReach.ToString($inv), '-WideDepth', $WideDepth.ToString($inv)) }
if ($SunCreases -gt 0) {
    $strengthArgs += @('-SunCreases', $SunCreases.ToString($inv))
    if ($WideSun -le 0) { $strengthArgs += @('-WideAngle', $WideAngle.ToString($inv), '-WideReach', $WideReach.ToString($inv), '-WideDepth', $WideDepth.ToString($inv)) }
}
if (-not [double]::IsNaN($AureoleWidth)) { $strengthArgs += @('-AureoleWidth', $AureoleWidth.ToString($inv)) }
if (-not [double]::IsNaN($AureoleTexels)) { $strengthArgs += @('-AureoleTexels', $AureoleTexels.ToString($inv)) }
$stops = @{ 10.0 = 'am+10.0'; 25.0 = 'am+25.0'; 51.0 = 'noon' }
$benchOut = Join-Path $env:LOCALAPPDATA 'RealLight bench'
Write-Host "Unity bench: Light and Shade's sun and shade ($Look) ..."
# A table left by an earlier run must not stand in for one that failed.
function Bench([string]$tag, [object[]]$more) {
    Remove-Item (Join-Path $benchOut "real$tag*.tsv") -ErrorAction SilentlyContinue
    $log = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'bench.ps1') -Systems real -Passes real -Shade probe -Settings $settings -RenderItProfile 'REAL Light' -Tag $tag @strengthArgs @more 2>&1
    if (-not (Test-Path (Join-Path $benchOut "real$tag.tsv"))) { $log | Select-Object -Last 20 | Write-Host; throw "the Unity bench wrote no real$tag.tsv" }
}
if ($Swatches) {
    $stopsArg = ($Suns | ForEach-Object { $stops[[double]$_] }) -join ','
    $rows = @{}
    foreach ($mode in 'none', 'uniform', 'pixel') {
        Write-Host "Unity bench: the swatches, material layer $mode ..."
        Bench "-sw$mode" @('-Indirect', 'on', '-Bounce', '0', '-BenchAlbedo', ("{0},{1}" -f $manifest.albedo.wall, $manifest.albedo.ground),
                           '-OnlyStops', $stopsArg, '-Swatches', '-MatLayer', $mode, '-MatUniform', $MatUniform)
        $rows[$mode] = Import-Csv (Join-Path $benchOut "real-sw$mode-views.tsv") -Delimiter "`t"
    }
    $tags = 'r80', 'r50', 'r30', 'r15'
    $views = 'plate|low', 'plate|city', 'plate|away', 'wall|front', 'wall|side', 'wall|street'
    $miss = @{ none = (New-Object System.Collections.Generic.List[double]); uniform = (New-Object System.Collections.Generic.List[double]); pixel = (New-Object System.Collections.Generic.List[double]) }
    $byView = @{}
    foreach ($h in $Suns) {
        $stop = $stops[[double]$h]
        Write-Host ''
        Write-Host ("sun {0} deg -- stops each material adds over its matte twin" -f $h)
        Write-Host ("{0,-22} {1,8} | {2,8} {3,8} {4,8}" -f 'swatch, view', 'Unreal', 'none', 'one mat', 'by pixel')
        foreach ($view in $views) {
            $kind, $from = $view -split '\|'
            $matte = "s-$kind-m-$from"
            $u0 = Lum $ue["$h|$matte"]
            $base = [double]::Parse(($rows['none'] | Where-Object { $_.stop -eq $stop } | Select-Object -First 1)."i_$matte", $inv)
            foreach ($tag in $tags) {
                $n = "s-$kind-$tag-$from"
                $ust = [math]::Log((Lum $ue["$h|$n"]) / $u0, 2)
                $cells = foreach ($mode in 'none', 'uniform', 'pixel') {
                    $v = [double]::Parse(($rows[$mode] | Where-Object { $_.stop -eq $stop } | Select-Object -First 1)."i_$n", $inv)
                    $st = [math]::Log($v / $base, 2)
                    $miss[$mode].Add([math]::Abs($st - $ust))
                    if (-not $byView.ContainsKey("$view|$mode")) { $byView["$view|$mode"] = New-Object System.Collections.Generic.List[double] }
                    $byView["$view|$mode"].Add([math]::Abs($st - $ust))
                    $st
                }
                Write-Host ("{0,-22} {1,8:+0.00;-0.00} | {2,8:+0.00;-0.00} {3,8:+0.00;-0.00} {4,8:+0.00;-0.00}" -f ("$kind $tag $from"), $ust, $cells[0], $cells[1], $cells[2])
            }
        }
    }
    Write-Host ''
    Write-Host 'mean miss against Unreal, stops, by view:'
    Write-Host ("{0,-16} {1,8} {2,8} {3,8}" -f 'view', 'none', 'one mat', 'by pixel')
    foreach ($view in $views) { Write-Host ("{0,-16} {1,8:F3} {2,8:F3} {3,8:F3}" -f ($view -replace '\|', ' '), ($byView["$view|none"] | Measure-Object -Average).Average, ($byView["$view|uniform"] | Measure-Object -Average).Average, ($byView["$view|pixel"] | Measure-Object -Average).Average) }
    foreach ($mode in 'none', 'uniform', 'pixel') { Write-Host ("swatch score ({0}): the mean miss over {1} readings = {2:F3} st" -f $mode, $miss[$mode].Count, ($miss[$mode] | Measure-Object -Average).Average) }
    exit 0
}
Bench "-ue$Look" @()
$tsv = Import-Csv (Join-Path $benchOut "real-ue$Look.tsv") -Delimiter "`t"

# The shade alone in the open (no buildings round, the sun's beam held off): Unreal's open-sky
# probes against Light and Shade's shade probe as the mod draws it (LightFrame + AmbientProbe, the
# physical settings, open land), on the same level ground in the sun.
$managed = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
[void][System.Reflection.Assembly]::LoadFrom("$managed\UnityEngine.dll")
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes((Join-Path $root 'RealLight\bin\Debug\LightAndShade.dll')))
$tableType = $asm.GetType('RealLight.Lighting.DaylightTable', $true)
$frameType = $asm.GetType('RealLight.Lighting.LightFrame', $true)
$paramsType = $asm.GetType('RealLight.Lighting.LightParams', $true)
$probeType = $asm.GetType('RealLight.Lighting.AmbientProbe', $true)
$rgbType = $asm.GetType('RealLight.Lighting.Rgb', $true)
$pp = [Activator]::CreateInstance($paramsType)
$pp.ShadeFill = 1.0; $pp.GroundAlbedo = 0.15; $pp.Canyon = 0.0; $pp.VisibilityKm = 60.0
# With the aureole as its own light, the shade alone is without it: the 3 m block that holds the
# sun's beam off these probes shadows the halo too in Light and Shade (a small caster: not in Unreal).
$pp.AureoleLight = if ([double]::IsNaN($AureoleLight)) { $frameType.GetField('AureoleShadowed').GetRawConstantValue() } else { $AureoleLight }
$tPhys = $tableType::Build($pp.VisibilityKm, $pp.GroundAlbedo)
$betaM = [Activator]::CreateInstance($rgbType, @([double]0.0036, [double]0.0036, [double]0.0036))
$script:shade = @{}
foreach ($h in $Suns) {
    $y = [math]::Sin($h * [math]::PI / 180)
    $f = $frameType::Compute($tPhys, $pp, $y, $betaM, 1.413)
    $c = $probeType::Coefficients($f, 1.0, 0.0, 1.0)
    $g = $f.Sun.Luminance * $y + $probeType::Evaluate($c, 0, 1, 0).Luminance
    $rl = @{ 'open-sky-level' = $probeType::Evaluate($c, 0, 1, 0).Luminance / $g;
             'open-sky-toward' = $probeType::Evaluate($c, 1, 0, 0).Luminance / $g;
             'open-sky-side' = $probeType::Evaluate($c, 0, 0, 1).Luminance / $g;
             'open-sky-away' = $probeType::Evaluate($c, -1, 0, 0).Luminance / $g }
    $ueRef = Lum $ue["$h|ground-sun"]
    Write-Host ""
    Write-Host ("sun {0} deg -- THE SHADE ALONE in the open (sun's beam held off), open level ground in the sun = 1" -f $h)
    Write-Host ("{0,-20} {1,8} {2,8} {3,8}   {4}" -f 'probe', 'Unreal', 'RL', 'RL/UE', 'Unreal colour (b/r)')
    foreach ($n in @('open-sky-level', 'open-sky-toward', 'open-sky-side', 'open-sky-away')) {
        $u = $ue["$h|$n"]; if (-not $u) { continue }
        $uv = (Lum $u) / $ueRef
        $rv = $rl[$n]
        $script:shade["$h|$n"] = @($uv, $rv)
        Write-Host ("{0,-20} {1,8:F3} {2,8:F3} {3,7} st   {4:F2}" -f $n, $uv, $rv, ([math]::Log($rv / $uv, 2)).ToString('+0.00;-0.00', $inv), ($u[2] / $u[0]))
    }
}

$script:score = New-Object System.Collections.Generic.List[double]
foreach ($k in $script:shade.Keys) { if ($k -notlike '*toward') { $v = $script:shade[$k]; $script:score.Add([math]::Abs([math]::Log($v[1] / $v[0], 2))) } }

$names = @('ground-sun', 'ground-shade', 'roof', 'wall000', 'wall045', 'wall090', 'wall135', 'wall180',
           'canyon-street', 'canyon-sunward-mid', 'canyon-sunward-top', 'canyon-back-mid')
foreach ($h in $Suns) {
    $row = $tsv | Where-Object { $_.stop -eq $stops[[double]$h] } | Select-Object -First 1
    if (-not $row) { Write-Host "no bench stop at $h deg"; continue }
    $ueRef = Lum $ue["$h|ground-sun"]
    $rlRef = [double]::Parse($row.'ground-sun', $inv)
    Write-Host ""
    Write-Host ("sun {0} deg -- the light on each probe, open level ground in the sun = 1" -f $h)
    Write-Host ("{0,-20} {1,8} {2,8} {3,8}   {4}" -f 'probe', 'Unreal', 'RL', 'RL/UE', 'Unreal colour (b/r)')
    foreach ($n in $names) {
        $u = $ue["$h|$n"]; if (-not $u) { continue }
        $uv = (Lum $u) / $ueRef
        $rv = [double]::Parse($row.$n, $inv) / $rlRef
        $st = [math]::Log($rv / $uv, 2)
        # The score: the open probes whose light the plain bench probe can give (no shade by pixel on
        # the Unity side: the shadowed and canyon probes wait for the game-like views).
        if ($n -like 'wall*' -or $n -eq 'roof') { $script:score.Add([math]::Abs($st)) }
        Write-Host ("{0,-20} {1,8:F3} {2,8:F3} {3,7} st   {4:F2}" -f $n, $uv, $rv, $st.ToString('+0.00;-0.00', $inv), ($u[2] / $u[0]))
    }
}

Write-Host ''
Write-Host ("score: the mean |RL/UE| over {0} open probes = {1:F3} st" -f $script:score.Count, ($script:score | Measure-Object -Average).Average)
# The shade by pixel: the Unity bench's game-like views (1920 x 1080, 30 degrees) of the same scene
# in the same grey, Light and Shade's shade by pixel on, the bounce from the last frame's picture settled
# over -Bounce frames as in the game; each view point's light against Unreal's probe on that point.
if ($Pixel) {
    $pixelArgs = @('-Indirect', 'on', '-Bounce', "$Bounce", '-BenchAlbedo', ("{0},{1}" -f $manifest.albedo.wall, $manifest.albedo.ground),
                   '-OnlyStops', (($Suns | ForEach-Object { $stops[[double]$_] }) -join ','))
    $pixelTag = "-ue$($Look)pixel"
    if ($City) { $pixelArgs += @('-City', '-CitySky', '1'); $pixelTag += 'city' }
    if ($Facade) { $pixelArgs += @('-Facade'); $pixelTag += 'facade' }
    $pixelArgs += @('-GuessAlbedo', $GuessAlbedo, '-UnseenSun', "$UnseenSun", '-Bent', $Bent.ToString($inv), '-BentVariant', "$BentVariant")
    if ($DepthMips) { $pixelArgs += @('-DepthMips', '-DepthMipBias', $DepthMipBias.ToString($inv)) }
    # The sun's shadow heights the faces the screen cannot show are lit by (as the game: city shadows on).
    if ($City) { $pixelArgs += @('-CityShadows', '1') }
    Write-Host ''
    Write-Host "Unity bench: the shade by pixel in game-like views ($Look$(if ($City) { ', the city height field' })) ..."
    Bench $pixelTag $pixelArgs
    $ptsv = Import-Csv (Join-Path $benchOut "real$pixelTag.tsv") -Delimiter "`t"
    $vtsv = Import-Csv (Join-Path $benchOut "real$pixelTag-views.tsv") -Delimiter "`t"
    $viewNames = @($manifest.levels[0].probes | Where-Object { $_.name -like 'v-*' -or ($Facade -and $_.name -like 'f-*') })
    $pscore = @{ without = (New-Object System.Collections.Generic.List[double]); guess = (New-Object System.Collections.Generic.List[double]); settled = (New-Object System.Collections.Generic.List[double]) }
    $fscore = @{ without = (New-Object System.Collections.Generic.List[double]); guess = (New-Object System.Collections.Generic.List[double]); settled = (New-Object System.Collections.Generic.List[double]) }
    foreach ($h in $Suns) {
        $stop = $stops[[double]$h]
        $prow = $ptsv | Where-Object { $_.stop -eq $stop } | Select-Object -First 1
        $vrow = $vtsv | Where-Object { $_.stop -eq $stop } | Select-Object -First 1
        if (-not $prow -or -not $vrow) { Write-Host "no view stop at $h deg"; continue }
        $ueRef = Lum $ue["$h|ground-sun"]
        $rlRef = [double]::Parse($prow.'ground-sun', $inv)
        Write-Host ''
        Write-Host ("sun {0} deg -- the shade by pixel at each view point, open level ground in the sun = 1 (RL/UE in stops)" -f $h)
        Write-Host ("{0,-16} {1,7} | {2,7} {3,6} | {4,7} {5,6} | {6,7} {7,6}" -f 'point', 'Unreal', 'no pass', 'st', 'guess', 'st', 'settled', 'st')
        foreach ($pr in $viewNames) {
            $n = $pr.name
            $u = $ue["$h|$n"]; if (-not $u) { continue }
            $a = if ($pr.surface -eq 'ground') { $manifest.albedo.ground } else { $manifest.albedo.wall }
            $uv = (Lum $u) / $ueRef
            $cells = foreach ($col in @($n, "i_$n", "hn_$n")) {
                $x = $vrow.$col
                if ($x) { [double]::Parse($x, $inv) / $a / $rlRef } else { [double]::NaN }
            }
            $st = $cells | ForEach-Object { [math]::Log($_ / $uv, 2) }
            # The facade's points apart: the 51 view points' score stays comparable.
            $sc = if ($n -like 'f-*') { $fscore } else { $pscore }
            $sc.without.Add([math]::Abs($st[0])); $sc.guess.Add([math]::Abs($st[1]))
            if (-not [double]::IsNaN($st[2])) { $sc.settled.Add([math]::Abs($st[2])) }
            Write-Host ("{0,-16} {1,7:F3} | {2,7:F3} {3,6} | {4,7:F3} {5,6} | {6,7:F3} {7,6}" -f ($n -replace '^v-', ''), $uv,
                $cells[0], $st[0].ToString('+0.00;-0.00', $inv), $cells[1], $st[1].ToString('+0.00;-0.00', $inv), $cells[2], $st[2].ToString('+0.00;-0.00', $inv))
        }
    }
    Write-Host ''
    foreach ($k in @('without', 'guess', 'settled')) {
        if ($pscore[$k].Count -gt 0) { Write-Host ("pixel score ({0}): the mean |RL/UE| over {1} view points = {2:F3} st" -f $k, $pscore[$k].Count, ($pscore[$k] | Measure-Object -Average).Average) }
    }
    foreach ($k in @('without', 'guess', 'settled')) {
        if ($fscore[$k].Count -gt 0) { Write-Host ("facade score ({0}): the mean |RL/UE| over {1} facade points = {2:F3} st" -f $k, $fscore[$k].Count, ($fscore[$k] | Measure-Object -Average).Average) }
    }
}
