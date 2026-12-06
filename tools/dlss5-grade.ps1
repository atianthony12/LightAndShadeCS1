# DLSS 5's colour by the screen's level, measured pixel by pixel for Tone by the sun's grade
# (RealLight\Lighting\Tone.cs, step 7):
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\dlss5-grade.ps1 [-MinSun 13] [-Step 3]
#
# Each capture's surfaces (the sky left out by the surface picture), by day, as the game showed them
# with Lush (before) and as DLSS 5 made them (after) -- the frame Light and Shade's own picture now
# matches, and what DLSS 5 did to it. A pixel's tint is each channel over the luminance, in stops
# (log2 c / Y, display-linear, Rec. 709 weights); by the pixel's level before (display stops from
# Tone's pivot, a third of a stop a bin) the tint after is fitted as a + k x the tint before, k one
# for the three channels: a is what a grey becomes, k how much of a colour's own tint is kept
# (1 = all, the grade before 2026-10-25 was a alone). Each capture weighs the same; pixels with a
# channel near 0 or 255 in either frame are left out (clipped: no tint to read).
#
# Why (2026-10-25): the grade fitted on 10-24 by level alone put blue on every white (+0.15 stops,
# red -0.15) -- DLSS 5 pulling Lush's many warm whites toward neutral, averaged; on its own frames
# DLSS 5 leaves a neutral white neutral and takes about half the blue out of a bluish shade.

param(
    [string[]]$Captures = @('2026-10-22 22-29-29', '2026-10-23 00-31-12', '2026-10-23 00-52-53', '2026-10-24 15-03-27'),
    [double]$MinSun = 13.0,
    [int]$Step = 3,
    [string]$Root = (Join-Path $env:LOCALAPPDATA "Colossal Order\Cities_Skylines\RealLight capture")
)

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public static class GradePairs
{
    // Per bin: n, then per channel (r, g, b) the sums of tb, ta, tb^2, tb ta, ta^2 (16 values).
    public const int Stride = 16;

    // Per level bin and tint bin (the pixel's blue over red before, tb - tr, from TintFrom in steps of
    // TintStep): n, then per channel the sums of tb and ta (7 values).
    public const int TintBins = 24, CellStride = 7;
    public const double TintFrom = -1.2, TintStep = 0.1;

    static byte[] Pixels(string path, out int width, out int height)
    {
        using (var bmp = new Bitmap(path))
        {
            width = bmp.Width; height = bmp.Height;
            var data = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var bytes = new byte[data.Stride * height];
            Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            int stride = data.Stride;
            bmp.UnlockBits(data);
            if (stride != width * 4) throw new Exception("unexpected stride");
            return bytes;
        }
    }

    // The normal equations m (n x n, row by row) x = v, by Gauss-Jordan with partial pivoting.
    public static double[] Solve(double[] m, double[] v)
    {
        int n = v.Length;
        var a = new double[n, n + 1];
        for (int i = 0; i < n; i++) { for (int j = 0; j < n; j++) a[i, j] = m[i * n + j]; a[i, n] = v[i]; }
        for (int c = 0; c < n; c++)
        {
            int p = c;
            for (int r = c + 1; r < n; r++) if (Math.Abs(a[r, c]) > Math.Abs(a[p, c])) p = r;
            for (int j = 0; j <= n; j++) { double t = a[c, j]; a[c, j] = a[p, j]; a[p, j] = t; }
            for (int r = 0; r < n; r++)
            {
                if (r == c) continue;
                double f = a[r, c] / a[c, c];
                for (int j = c; j <= n; j++) a[r, j] -= f * a[c, j];
            }
        }
        var x = new double[n];
        for (int i = 0; i < n; i++) x[i] = a[i, n] / a[i, i];
        return x;
    }

    static double Linear(int code)
    {
        double v = code / 255.0;
        return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    }

    public static void Accumulate(string before, string after, string surface, double[] stats, double[] cells, int bins, double from, double width, double pivot, int step)
    {
        int w, h, w2, h2, ws, hs;
        byte[] b = Pixels(before, out w, out h);
        byte[] a = Pixels(after, out w2, out h2);
        byte[] s = Pixels(surface, out ws, out hs);
        if (w != w2 || h != h2) throw new Exception("before and after differ in size");
        var lin = new double[256];
        for (int i = 0; i < 256; i++) lin[i] = Linear(i);
        double kx = (double)ws / w, ky = (double)hs / h;
        for (int y = 0; y < h; y += step)
        {
            for (int x = 0; x < w; x += step)
            {
                int si = ((int)(y * ky) * ws + (int)(x * kx)) * 4;
                if (s[si + 3] == 0) continue;
                int i = (y * w + x) * 4;
                int bb = b[i], bg = b[i + 1], br = b[i + 2], ab = a[i], ag = a[i + 1], ar = a[i + 2];
                if (br <= 3 || bg <= 3 || bb <= 3 || br >= 252 || bg >= 252 || bb >= 252) continue;
                if (ar <= 3 || ag <= 3 || ab <= 3 || ar >= 252 || ag >= 252 || ab >= 252) continue;
                double r0 = lin[br], g0 = lin[bg], b0 = lin[bb], r1 = lin[ar], g1 = lin[ag], b1 = lin[ab];
                double y0 = 0.2126 * r0 + 0.7152 * g0 + 0.0722 * b0, y1 = 0.2126 * r1 + 0.7152 * g1 + 0.0722 * b1;
                int bin = (int)Math.Floor((Math.Log(y0, 2.0) - pivot - from) / width);
                if (bin < 0 || bin >= bins) continue;
                double[] tb = { Math.Log(r0 / y0, 2.0), Math.Log(g0 / y0, 2.0), Math.Log(b0 / y0, 2.0) };
                double[] ta = { Math.Log(r1 / y1, 2.0), Math.Log(g1 / y1, 2.0), Math.Log(b1 / y1, 2.0) };
                int o = bin * Stride;
                stats[o] += 1.0;
                for (int c = 0; c < 3; c++)
                {
                    int p = o + 1 + c * 5;
                    stats[p] += tb[c]; stats[p + 1] += ta[c]; stats[p + 2] += tb[c] * tb[c]; stats[p + 3] += tb[c] * ta[c]; stats[p + 4] += ta[c] * ta[c];
                }

                int t = (int)Math.Floor((tb[2] - tb[0] - TintFrom) / TintStep);
                if (t >= 0 && t < TintBins)
                {
                    int q = (bin * TintBins + t) * CellStride;
                    cells[q] += 1.0;
                    for (int c = 0; c < 3; c++) { cells[q + 1 + c] += tb[c]; cells[q + 4 + c] += ta[c]; }
                }
            }
        }
    }
}
'@

$pivot = 20.5 / 3.0 - 9.0
$from = -7.0; $width = 1.0 / 3.0; $bins = 28
$perCapture = @{}; $perCell = @{}
foreach ($name in $Captures) {
    $dir = Join-Path $Root $name
    $rows = Get-Content (Join-Path $dir 'capture.tsv') | Where-Object { $_ -notlike '#*' } | ConvertFrom-Csv -Delimiter "`t"
    $stats = New-Object double[] ($bins * [GradePairs]::Stride)
    $cells = New-Object double[] ($bins * [GradePairs]::TintBins * [GradePairs]::CellStride)
    $used = 0
    foreach ($r in $rows) {
        if ([double]$r.sunElevation -lt $MinSun -or -not $r.surface) { continue }
        [GradePairs]::Accumulate((Join-Path $dir $r.before), (Join-Path $dir $r.after), (Join-Path $dir $r.surface), $stats, $cells, $bins, $from, $width, $pivot, $Step)
        $used++
    }
    $perCapture[$name] = $stats
    $perCell[$name] = $cells
    Write-Host ("{0}: {1} stops from {2} degrees" -f $name, $used, $MinSun)
}

# Per bin and capture: k pooled over the channels, a per channel; then the captures averaged (each
# with at least 300 pixels in the bin), their spread printed.
function Fit($s, [int]$bin) {
    $o = $bin * [GradePairs]::Stride; $n = $s[$o]
    if ($n -lt 300) { return $null }
    $cov = 0.0; $var = 0.0; $m = @()
    for ($c = 0; $c -lt 3; $c++) {
        $p = $o + 1 + $c * 5
        $mb = $s[$p] / $n; $ma = $s[$p + 1] / $n
        $var += $s[$p + 2] / $n - $mb * $mb; $cov += $s[$p + 3] / $n - $mb * $ma
        $m += , @($mb, $ma, ($s[$p + 2] / $n - $mb * $mb), ($s[$p + 3] / $n - $mb * $ma))
    }
    $k = $cov / $var
    return [pscustomobject]@{ N = $n; K = $k; A = @(($m[0][1] - $k * $m[0][0]), ($m[1][1] - $k * $m[1][0]), ($m[2][1] - $k * $m[2][0])); KC = @(($m[0][3] / $m[0][2]), ($m[1][3] / $m[1][2]), ($m[2][3] / $m[2][2])) }
}

Write-Host ""
Write-Host "  level (stops from the pivot, code) | k (captures: mean, low..high) | a r / g / b (stops) | k per channel r / g / b | pixels"
$out = New-Object System.Collections.Generic.List[string]
$out.Add("u`tcode`tk`tkLow`tkHigh`taR`taG`taB`tkR`tkG`tkB`tcaptures`tpixels")
for ($i = 0; $i -lt $bins; $i++) {
    $u = $from + ($i + 0.5) * $width
    $y = [Math]::Pow(2.0, $u + $pivot); $code = if ($y -le 0.0031308) { 255 * 12.92 * $y } else { 255 * (1.055 * [Math]::Pow($y, 1 / 2.4) - 0.055) }
    $fits = @($Captures | ForEach-Object { Fit $perCapture[$_] $i } | Where-Object { $_ })
    if ($fits.Count -eq 0) { continue }
    $k = ($fits | ForEach-Object { $_.K } | Measure-Object -Average -Minimum -Maximum)
    $a = 0..2 | ForEach-Object { $c = $_; ($fits | ForEach-Object { $_.A[$c] } | Measure-Object -Average).Average }
    $kc = 0..2 | ForEach-Object { $c = $_; ($fits | ForEach-Object { $_.KC[$c] } | Measure-Object -Average).Average }
    $n = ($fits | ForEach-Object { $_.N } | Measure-Object -Sum).Sum
    Write-Host ("  {0,5:F2} ({1,3:F0}) | {2:F2} ({3:F2}..{4:F2}) | {5,6:F3} {6,6:F3} {7,6:F3} | {8:F2} {9:F2} {10:F2} | {11} captures, {12:N0}" -f $u, $code, $k.Average, $k.Minimum, $k.Maximum, $a[0], $a[1], $a[2], $kc[0], $kc[1], $kc[2], $fits.Count, $n)
    $out.Add(("{0:F4}`t{1:F1}`t{2:F4}`t{3:F4}`t{4:F4}`t{5:F4}`t{6:F4}`t{7:F4}`t{8:F4}`t{9:F4}`t{10:F4}`t{11}`t{12}" -f $u, $code, $k.Average, $k.Minimum, $k.Maximum, $a[0], $a[1], $a[2], $kc[0], $kc[1], $kc[2], $fits.Count, $n))
}
$file = Join-Path $env:TEMP "dlss5-grade.tsv"
[System.IO.File]::WriteAllLines($file, $out)
Write-Host "written: $file"

# The shape by tint: per level (a stop: three bins) and the pixel's blue over red before (tb - tr),
# the mean after, each capture with at least 200 pixels in the cell weighing the same.
$tb = [GradePairs]::TintBins; $cs = [GradePairs]::CellStride
$cellOut = New-Object System.Collections.Generic.List[string]
$cellOut.Add("u`tcode`td`tbR`tbG`tbB`taR`taG`taB`tcaptures`tpixels")
for ($g = 0; $g -lt $bins; $g += 3) {
    $u = $from + ($g + 1.5) * $width
    $y = [Math]::Pow(2.0, $u + $pivot); $code = if ($y -le 0.0031308) { 255 * 12.92 * $y } else { 255 * (1.055 * [Math]::Pow($y, 1 / 2.4) - 0.055) }
    $line = "  {0,5:F2} ({1,3:F0}):" -f $u, $code
    for ($t = 0; $t -lt $tb; $t++) {
        $sum = New-Object double[] 6; $caps = 0; $pix = 0
        foreach ($name in $Captures) {
            $cl = $perCell[$name]; $n = 0.0; $s = New-Object double[] 6
            for ($i = $g; $i -lt [Math]::Min($g + 3, $bins); $i++) {
                $q = ($i * $tb + $t) * $cs; $n += $cl[$q]
                for ($c = 0; $c -lt 6; $c++) { $s[$c] += $cl[$q + 1 + $c] }
            }
            if ($n -lt 200) { continue }
            for ($c = 0; $c -lt 6; $c++) { $sum[$c] += $s[$c] / $n }
            $caps++; $pix += $n
        }
        if ($caps -lt 2) { continue }
        for ($c = 0; $c -lt 6; $c++) { $sum[$c] /= $caps }
        $d = [GradePairs]::TintFrom + ($t + 0.5) * [GradePairs]::TintStep
        $line += " {0:+0.0;-0.0}>{1:+0.00;-0.00}" -f ($sum[2] - $sum[0]), ($sum[5] - $sum[3])
        $cellOut.Add(("{0:F4}`t{1:F1}`t{2:F2}`t{3:F4}`t{4:F4}`t{5:F4}`t{6:F4}`t{7:F4}`t{8:F4}`t{9}`t{10}" -f $u, $code, $d, $sum[0], $sum[1], $sum[2], $sum[3], $sum[4], $sum[5], $caps, $pix))
    }
    Write-Host $line
}
$cellFile = Join-Path $env:TEMP "dlss5-grade-cells.tsv"
[System.IO.File]::WriteAllLines($cellFile, $cellOut)
Write-Host "  (blue over red before > after, stops; tint cells of 0.1 stop)"
Write-Host "written: $cellFile"

# The grade's knots: per level, a line through the cells -- every cell within +-0.8 stops of blue over
# red weighing the same (so the tints a scene happens to hold many of do not lean on it), k pooled
# over the channels, a per channel. Tone.cs takes these.
$cellRows = $cellOut | Select-Object -Skip 1 | ForEach-Object { $f = $_.Split("`t"); [pscustomobject]@{ U = [double]$f[0]; D = [double]$f[2]; B = @([double]$f[3], [double]$f[4], [double]$f[5]); A = @([double]$f[6], [double]$f[7], [double]$f[8]) } }
$knots = @()
foreach ($level in ($cellRows | Group-Object U)) {
    $cl = @($level.Group | Where-Object { [Math]::Abs($_.D) -le 0.8 })
    if ($cl.Count -lt 6) { continue }
    $cov = 0.0; $var = 0.0; $mb = @(0.0, 0.0, 0.0); $ma = @(0.0, 0.0, 0.0)
    for ($c = 0; $c -lt 3; $c++) { $mb[$c] = ($cl | ForEach-Object { $_.B[$c] } | Measure-Object -Average).Average; $ma[$c] = ($cl | ForEach-Object { $_.A[$c] } | Measure-Object -Average).Average }
    foreach ($x in $cl) { for ($c = 0; $c -lt 3; $c++) { $cov += ($x.B[$c] - $mb[$c]) * ($x.A[$c] - $ma[$c]); $var += ($x.B[$c] - $mb[$c]) * ($x.B[$c] - $mb[$c]) } }
    $k = $cov / $var
    $a = 0..2 | ForEach-Object { $ma[$_] - $k * $mb[$_] }
    $rms = [Math]::Sqrt((($cl | ForEach-Object { $x = $_; (0..2 | ForEach-Object { $e = $x.A[$_] - $a[$_] - $k * $x.B[$_]; $e * $e } | Measure-Object -Sum).Sum }) | Measure-Object -Sum).Sum / (3 * $cl.Count))
    $knots += [pscustomobject]@{ U = [double]$level.Name; K = $k; A = $a; Cells = $cl.Count; Rms = $rms }
}
Write-Host ""
Write-Host "  level  |   k   | a r / g / b (stops) | cells, rms of the line (stops)"
foreach ($kn in $knots) { Write-Host ("  {0,5:F2}  | {1:F3} | {2,6:F3} {3,6:F3} {4,6:F3} | {5}, {6:F3}" -f $kn.U, $kn.K, $kn.A[0], $kn.A[1], $kn.A[2], $kn.Cells, $kn.Rms) }

# The same with a share kept for warm tints (blue under red) and one for blue tints, a grey's tint
# shared: the cells within +-1.2 stops, solved by least squares (five unknowns: a r/g/b, k warm, k blue).
# Printed only (2026-10-25): the captures disagree there -- downtown's and the reference's bluish
# shade loses half its blue at codes 50-130, the hilltop's and view 1's teal darks (hills, water)
# keep or gain it -- so a grade over the whole picture takes the one share kept between them.
$sided = @()
foreach ($level in ($cellRows | Group-Object U)) {
    $cl = @($level.Group | Where-Object { [Math]::Abs($_.D) -le 1.2 })
    if (@($cl | Where-Object { $_.D -lt 0 }).Count -lt 3 -or @($cl | Where-Object { $_.D -gt 0 }).Count -lt 3) { continue }
    $m = New-Object double[] 25; $v = New-Object double[] 5
    foreach ($x in $cl) {
        $side = if ($x.D -lt 0) { 3 } else { 4 }
        for ($c = 0; $c -lt 3; $c++) {
            # The row: a_c x 1 + k_side x B_c = A_c.
            $row = New-Object double[] 5; $row[$c] = 1.0; $row[$side] = $x.B[$c]
            for ($i = 0; $i -lt 5; $i++) { $v[$i] += $row[$i] * $x.A[$c]; for ($j = 0; $j -lt 5; $j++) { $m[$i * 5 + $j] += $row[$i] * $row[$j] } }
        }
    }
    $s = [GradePairs]::Solve($m, $v)
    $rms = [Math]::Sqrt((($cl | ForEach-Object { $x = $_; $k = if ($x.D -lt 0) { $s[3] } else { $s[4] }; (0..2 | ForEach-Object { $e = $x.A[$_] - $s[$_] - $k * $x.B[$_]; $e * $e } | Measure-Object -Sum).Sum }) | Measure-Object -Sum).Sum / (3 * $cl.Count))
    $sided += [pscustomobject]@{ U = [double]$level.Name; A = @($s[0], $s[1], $s[2]); KW = $s[3]; KB = $s[4]; Cells = $cl.Count; Rms = $rms }
}
Write-Host ""
Write-Host "  two shares: level | k warm | k blue | a r / g / b (stops) | cells, rms (stops)"
foreach ($kn in $sided) { Write-Host ("  {0,5:F2} | {1:F3} | {2:F3} | {3,6:F3} {4,6:F3} {5,6:F3} | {6}, {7:F3}" -f $kn.U, $kn.KW, $kn.KB, $kn.A[0], $kn.A[1], $kn.A[2], $kn.Cells, $kn.Rms) }

Write-Host ""
Write-Host ("  GradeAt = {{ {0} }}" -f (($knots | ForEach-Object { $_.U.ToString('0.##', [System.Globalization.CultureInfo]::InvariantCulture) }) -join ', '))
foreach ($c in 0, 1, 2) { Write-Host ("  Grade{0} = {{ {1} }}" -f @('R', 'G', 'B')[$c], (($knots | ForEach-Object { $_.A[$c].ToString('0.000', [System.Globalization.CultureInfo]::InvariantCulture) }) -join ', ')) }
Write-Host ("  GradeK = {{ {0} }}" -f (($knots | ForEach-Object { $_.K.ToString('0.000', [System.Globalization.CultureInfo]::InvariantCulture) }) -join ', '))
