# DLSS 5's targets in the light bench's own terms: from a capture by the sun's heights (Ctrl+F10,
# labels am-08.0 .. noon .. pm-08.0), the light DLSS 5's picture implies on each kind of surface
# at each stop, as light on a white surface -- the unit tools\bench.ps1 reads -- and how far each
# of the bench's lights (game / current / real) is from it.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\bench.ps1 -HeldFrom 10.71
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\dlss5-targets.ps1 -Capture "<capture folder>"
#
# How:
# - Every pixel, at a quarter of the screen's size (the surface picture's), is classed by its
#   normal: a wall (|n.y| < 0.35) by its facing from the sun's azimuth (0, 45, 90, 135, 180
#   degrees), or up-facing (n.y > 0.85); sloped surfaces, edges (a neighbour's normal more than 12
#   degrees off, or its distance three steps off), the sky and anything past MaxDistance are left out.
# - Both frames of a stop (before = the game, after = DLSS 5; the two shots averaged) go back
#   through the game's own picture: its tonemapper on a grey (Picture.GameGrey, the mod's copy of
#   Hidden/ToneMapping) and Relight2 Lush's table (read from its local Workshop .crp, applied as
#   the game applies a LUT), inverted on the luminance. That gives each pixel's light x its
#   surface's colour, before and after; their ratio is DLSS 5's change of the LIGHT, the surface's
#   colour cancelling. Lush clips sunlit walls to white and deep shade to black; with -Plain (the
#   twin with Render It!'s LUT row off, same camera) the before is read from the twin, where only
#   the tonemapper is undone, and Lush is undone the way it treated this scene's colours (the
#   twins' pixels side by side: the median screen luminance per step of the twin's light), not
#   by its greys -- they read real colours up to half a stop off.
# - Lit or shaded: the same pixel at the other side's stop (the sun from furthest away at about the
#   same height: am <-> pm in a capture by heights) is lit by a sun from another azimuth. The ratio of its two before-values, the colour
#   cancelling, is matched against the bench's current light (its ambient by the normal's height,
#   its sun x N.L, x (1 - shadow strength) in a shadow) for lit / shaded at either stop; a pixel
#   that fits neither within a stop, or both within 0.2 stops, is left out. Where the sun cannot
#   add a tenth to the ambient (N.L <= 0, or the sun down), it is shade without a test.
# - DLSS 5's pixels in Lush's shoulder (display over 0.85, where a code's step is a big step of
#   light) are white: known only as at least the light the threshold stands for. A median is
#   taken with them at that bound and with them above everything; it stands where the two agree
#   within 0.1 stop, else there is no target.
# - The split: much of DLSS 5's change is its own tone curve -- it lifts dark tones and rolls off
#   bright ones whatever the light -- which a change of the light only imitates. Each class's
#   pixels are also counted by the level DLSS 5 was given (the Lush frame's luminance, a third of
#   a stop a step), and the cells' medians fitted as tone(level) + light(stop, class), one tone
#   curve for the whole capture (weighted least squares; also fitted on the day, the low sun and
#   the night alone, to see that one curve holds). The pair is fixed but for one constant: the
#   tone curve is 0 at -PinY (0.2, code ~124, inside the midtones it leaves alone).
# - The target for a bench probe = the bench's current light there x DLSS 5's change for the
#   probe's class (its facing, lit or in a shadow as the bench draws it): the whole change, and
#   the light's part alone (the light's target).
# - The colour, as light: the game's tonemapper keeps a pixel's colour ratios (Hidden/ToneMapping's
#   Filmic pass scales RGB by one factor), so a plain frame's ratios are the scene's; a Lush frame's
#   and DLSS 5's come back by undoing Lush (Newton on its table; checked on the downtown twins:
#   within 0.01 stop of the plain twin). DLSS 5's change of each channel over the luminance is
#   split like the luminance's: a grade by level + the light's colour per stop and class. The sun's
#   colour that implies = (a sunlit wall's light as asked - its ambient as asked) / N.L; each bench
#   light's probe colours are scored against current x the class's light colour.
#
# Output: <Out>\targets.tsv (stop, class, pixels, DLSS 5's change in stops with its quartiles, the
# colour's shift per channel on screen and as light, the lit/shade test's residual), tone.tsv (the
# tone curve by level, each part of the day's), light.tsv (the light's part per stop and class),
# grade.tsv and light-colour.tsv (the colour's two parts), score.tsv (each bench light against
# both targets), strength.tsv (the tone stop by stop: each stop's dark lift and bright roll-off as
# stops of light per stop of the level from the pin, fitted with its own light per class, beside
# the Lush frame's statistics -- the mean, spread and percentiles of its log luminance; step 7
# found the lift follows the sun's height) and tone-screen.tsv (those strengths on screen, code in
# -> code out); a summary here.

param(
    [Parameter(Mandatory = $true)][string]$Capture,
    # Its plain twin (Render It!'s LUT row off, the same camera), if there is one: the game's light
    # is then read from it (10-23 downtown: 00-52-53 Lush, 00-54-58 plain).
    [string]$Plain = '',
    # The bench's results for this capture: tools\bench.ps1 -Capture <the same folder> writes them
    # to <RealLight bench>\<the capture's name>, the default here, as are this tool's own.
    [string]$Bench = '',
    [string]$Out = '',
    [string]$LushCrp = "C:\Program Files (x86)\Steam\steamapps\workshop\content\255710\1539181199\Relight2Lush.crp",
    [string]$Dll = '',
    [double]$MaxDistance = 2000,
    [int]$MinPixels = 300,
    # The split: a cell (stop x class x level) counts from this many pixels; the tone curve is
    # pinned to 0 at this screen luminance of the Lush frame (the one constant the split can't tell).
    [int]$MinCell = 50,
    [double]$PinY = 0.2,
    # The tone stop by stop: a side (dark or bright) is fitted from this many pixels in its cells.
    [long]$MinSide = 20000
)

# (With a mandatory parameter, $PSScriptRoot is still empty while the defaults are bound.)
if (-not $Dll) { $Dll = Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) "..\RealLight\bin\Debug\LightAndShade.dll" }
$Capture = $Capture.TrimEnd('\')
$benchRoot = Join-Path $env:LOCALAPPDATA "RealLight bench"
if (-not $Bench) { $Bench = Join-Path $benchRoot (Split-Path -Leaf $Capture) }
if (-not $Out) { $Out = $Bench }
if (-not (Test-Path (Join-Path $Bench 'current.tsv'))) {
    throw "no bench results in $Bench -- run tools\bench.ps1 -Capture `"$Capture`" first"
}

$managed = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
[void][System.Reflection.Assembly]::LoadFrom("$managed\UnityEngine.dll")
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Dll))
$pictureType = $asm.GetType('RealLight.Lighting.Picture', $true)
$inv = [System.Globalization.CultureInfo]::InvariantCulture

$src = @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

public static class Dlss5Targets
{
    static readonly float[] Dec = BuildDec();

    static float[] BuildDec()
    {
        var t = new float[256];
        for (int i = 0; i < 256; i++)
        {
            double c = i / 255.0;
            t[i] = (float)(c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4));
        }
        return t;
    }

    static byte[] Pixels(string path, out int width, out int height, out int stride)
    {
        using (var b = new Bitmap(path))
        {
            width = b.Width;
            height = b.Height;
            var data = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            stride = data.Stride;
            var px = new byte[data.Stride * b.Height];
            Marshal.Copy(data.Scan0, px, 0, px.Length);
            b.UnlockBits(data);
            return px;
        }
    }

    /// <summary>Two shots' display-linear RGB, averaged, at 1/scale of the size (block means); clipped = a channel at 250+.</summary>
    public static float[] LoadPair(string a, string b, int scale, out int w, out int h, out bool[] clipped)
    {
        var paths = new[] { a, b };
        var frames = new byte[2][];
        var dims = new int[2, 3];
        Parallel.For(0, 2, k =>
        {
            int ww, hh, ss;
            frames[k] = Pixels(paths[k], out ww, out hh, out ss);
            dims[k, 0] = ww; dims[k, 1] = hh; dims[k, 2] = ss;
        });
        int fw = dims[0, 0], fh = dims[0, 1];
        if (dims[1, 0] != fw || dims[1, 1] != fh) throw new Exception("the two shots differ in size: " + a);
        w = fw / scale;
        h = fh / scale;
        var o = new float[w * h * 3];
        var clip = new bool[w * h];
        float k2 = 1f / (scale * scale * 2);
        int W = w, H = h;
        Parallel.For(0, H, y =>
        {
            for (int x = 0; x < W; x++)
            {
                float r = 0, g = 0, bl = 0;
                bool c = false;
                for (int f = 0; f < 2; f++)
                {
                    byte[] px = frames[f];
                    int stride = dims[f, 2];
                    for (int j = 0; j < scale; j++)
                    {
                        int row = (y * scale + j) * stride;
                        for (int i = 0; i < scale; i++)
                        {
                            int q = row + (x * scale + i) * 4;
                            byte B = px[q], G = px[q + 1], R = px[q + 2];
                            if (R >= 250 || G >= 250 || B >= 250) c = true;
                            r += Dec[R]; g += Dec[G]; bl += Dec[B];
                        }
                    }
                }
                int p = (y * W + x) * 3;
                o[p] = r * k2; o[p + 1] = g * k2; o[p + 2] = bl * k2;
                clip[y * W + x] = c;
            }
        });
        clipped = clip;
        return o;
    }

    /// <summary>The surface picture: unit world normals (zero for the sky) and the distance code (log2(m) / 15 x 255).</summary>
    public static float[] LoadSurface(string path, out byte[] distance, out int w, out int h)
    {
        int stride;
        byte[] px = Pixels(path, out w, out h, out stride);
        var n = new float[w * h * 3];
        distance = new byte[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int q = y * stride + x * 4, p = y * w + x;
            double nx = px[q + 2] / 255.0 * 2 - 1, ny = px[q + 1] / 255.0 * 2 - 1, nz = px[q] / 255.0 * 2 - 1;
            double len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len > 0.8)
            {
                n[p * 3] = (float)(nx / len); n[p * 3 + 1] = (float)(ny / len); n[p * 3 + 2] = (float)(nz / len);
            }
            distance[p] = px[q + 3];
        }
        return n;
    }

    // ---- Relight2 Lush, as the game applies a LUT: sqrt(linear), the table (trilinear), squared ----

    static float[] lut;
    static int lutN;

    public static int LoadLut(string crp)
    {
        byte[] a = File.ReadAllBytes(crp);
        for (int i = 0; i + 8 < a.Length; i++)
        {
            if (a[i] != 0x89 || a[i + 1] != 0x50 || a[i + 2] != 0x4E || a[i + 3] != 0x47) continue;
            for (int j = i; j + 8 < a.Length; j++)
            {
                if (a[j] != 0x49 || a[j + 1] != 0x45 || a[j + 2] != 0x4E || a[j + 3] != 0x44) continue;
                var png = new byte[j + 8 - i];
                Array.Copy(a, i, png, 0, png.Length);
                using (var ms = new MemoryStream(png))
                using (var b = new Bitmap(ms))
                {
                    int n = b.Height;
                    lut = new float[n * n * n * 3];
                    for (int g = 0; g < n; g++)
                    for (int bb = 0; bb < n; bb++)
                    for (int r = 0; r < n; r++)
                    {
                        Color c = b.GetPixel(bb * n + r, g);
                        int k = (r + g * n + bb * n * n) * 3;
                        lut[k] = c.R / 255f; lut[k + 1] = c.G / 255f; lut[k + 2] = c.B / 255f;
                    }
                    lutN = n;
                }
                return lutN;
            }
        }
        throw new Exception("no PNG in " + crp);
    }

    /// <summary>The luminance (Rec. 709, linear) the LUT pass gives a grey t (linear, after the tonemapper).</summary>
    public static double LutGrey(double t)
    {
        double u = Math.Sqrt(Math.Max(0.0, Math.Min(1.0, t)));
        int n = lutN;
        double f = u * (n - 1);
        int i0 = Math.Min((int)f, n - 2);
        double d = f - i0, vr = 0, vg = 0, vb = 0;
        for (int k = 0; k < 8; k++)
        {
            int a = k & 1, c = (k >> 1) & 1, e = (k >> 2) & 1;
            double w = (a == 1 ? d : 1 - d) * (c == 1 ? d : 1 - d) * (e == 1 ? d : 1 - d);
            int i = ((i0 + a) + (i0 + c) * n + (i0 + e) * n * n) * 3;
            vr += w * lut[i]; vg += w * lut[i + 1]; vb += w * lut[i + 2];
        }
        return 0.2126 * vr * vr + 0.7152 * vg * vg + 0.0722 * vb * vb;
    }

    // ---- Lush backwards, in colour -----------------------------------------------------------------
    // The game's tonemapper scales a pixel's RGB by one factor (Yxy with its matrix transposed both
    // ways, which cancels: Hidden/ToneMapping's Filmic pass, disassembled 10-24), so a plain frame's
    // colour ratios are the scene's. Undoing Lush (Newton on its table, in its sqrt space) gives
    // those ratios back from a Lush frame or from DLSS 5's.

    static void LutAt(double[] u, double[] o)
    {
        int n = lutN;
        double fr = Math.Max(0.0, Math.Min(1.0, u[0])) * (n - 1), fg = Math.Max(0.0, Math.Min(1.0, u[1])) * (n - 1), fb = Math.Max(0.0, Math.Min(1.0, u[2])) * (n - 1);
        int ir = Math.Min((int)fr, n - 2), ig = Math.Min((int)fg, n - 2), ib = Math.Min((int)fb, n - 2);
        double dr = fr - ir, dg = fg - ig, db = fb - ib;
        o[0] = 0; o[1] = 0; o[2] = 0;
        for (int k = 0; k < 8; k++)
        {
            int a = k & 1, c = (k >> 1) & 1, e = (k >> 2) & 1;
            double w = (a == 1 ? dr : 1 - dr) * (c == 1 ? dg : 1 - dg) * (e == 1 ? db : 1 - db);
            int i = ((ir + a) + (ig + c) * n + (ib + e) * n * n) * 3;
            o[0] += w * lut[i]; o[1] += w * lut[i + 1]; o[2] += w * lut[i + 2];
        }
    }

    /// <summary>
    /// The plain frame's display-linear RGB that Lush turns into this one; false where Lush cannot
    /// make the colour (left over 1/255 in its sqrt space) or the pixel is too dark to tell.
    /// </summary>
    public static bool Unlush(double r, double g, double b, double[] rgb)
    {
        var w = new[] { Math.Sqrt(Math.Max(0.0, Math.Min(1.0, r))), Math.Sqrt(Math.Max(0.0, Math.Min(1.0, g))), Math.Sqrt(Math.Max(0.0, Math.Min(1.0, b))) };
        var u = (double[])w.Clone();
        var f = new double[3]; var fh = new double[3]; var J = new double[9];
        double err = 1.0;
        for (int it = 0; it < 30; it++)
        {
            LutAt(u, f);
            f[0] -= w[0]; f[1] -= w[1]; f[2] -= w[2];
            err = Math.Max(Math.Abs(f[0]), Math.Max(Math.Abs(f[1]), Math.Abs(f[2])));
            if (err < 2e-5) break;
            for (int j = 0; j < 3; j++)
            {
                double save = u[j], h = save < 0.99 ? 1e-3 : -1e-3;
                u[j] = save + h;
                LutAt(u, fh);
                u[j] = save;
                for (int i = 0; i < 3; i++) J[i * 3 + j] = (fh[i] - w[i] - f[i]) / h;
            }
            double det = J[0] * (J[4] * J[8] - J[5] * J[7]) - J[1] * (J[3] * J[8] - J[5] * J[6]) + J[2] * (J[3] * J[7] - J[4] * J[6]);
            double d0 = f[0], d1 = f[1], d2 = f[2];
            if (Math.Abs(det) > 1e-9)
            {
                d0 = (f[0] * (J[4] * J[8] - J[5] * J[7]) - J[1] * (f[1] * J[8] - J[5] * f[2]) + J[2] * (f[1] * J[7] - J[4] * f[2])) / det;
                d1 = (J[0] * (f[1] * J[8] - J[5] * f[2]) - f[0] * (J[3] * J[8] - J[5] * J[6]) + J[2] * (J[3] * f[2] - f[1] * J[6])) / det;
                d2 = (J[0] * (J[4] * f[2] - f[1] * J[7]) - J[1] * (J[3] * f[2] - f[1] * J[6]) + f[0] * (J[3] * J[7] - J[4] * J[6])) / det;
            }
            double step = Math.Max(Math.Abs(d0), Math.Max(Math.Abs(d1), Math.Abs(d2)));
            double k = step > 0.2 ? 0.2 / step : 1.0;
            u[0] = Math.Max(0.0, Math.Min(1.0, u[0] - k * d0));
            u[1] = Math.Max(0.0, Math.Min(1.0, u[1] - k * d1));
            u[2] = Math.Max(0.0, Math.Min(1.0, u[2] - k * d2));
        }
        rgb[0] = u[0] * u[0]; rgb[1] = u[1] * u[1]; rgb[2] = u[2] * u[2];
        return err < 1.0 / 255.0;
    }

    // A colour as log2 of each channel over its luminance (NaN where it can't be told).
    const double YColour = 0.01;     // display: darker, a code's step is too big a step of colour
    static void Chroma(double r, double g, double b, float[] o, int p)
    {
        double y = 0.2126 * r + 0.7152 * g + 0.0722 * b;
        if (!(y > 0) || r <= 1e-5 || g <= 1e-5 || b <= 1e-5) { o[p] = o[p + 1] = o[p + 2] = float.NaN; return; }
        o[p] = (float)Math.Log(r / y, 2.0); o[p + 1] = (float)Math.Log(g / y, 2.0); o[p + 2] = (float)Math.Log(b / y, 2.0);
    }

    // The scene colour behind a Lush frame's pixels (display linear), for the usable ones.
    static float[] SceneColour(float[] d, bool[] usable, bool[] clipped, int count)
    {
        var o = new float[count * 3];
        Parallel.For(0, count, p =>
        {
            var rgb = new double[3];
            double y = 0.2126 * d[p * 3] + 0.7152 * d[p * 3 + 1] + 0.0722 * d[p * 3 + 2];
            if (!usable[p] || clipped[p] || y < YColour || !Unlush(d[p * 3], d[p * 3 + 1], d[p * 3 + 2], rgb))
                o[p * 3] = o[p * 3 + 1] = o[p * 3 + 2] = float.NaN;
            else
                Chroma(rgb[0], rgb[1], rgb[2], o, p * 3);
        });
        return o;
    }

    // The twins' check of Lush undone: its colour against the plain twin's, per channel.
    static readonly long[][] unlushCheck = { new long[1200], new long[1200], new long[1200] };
    static long unlushTried, unlushFailed;

    public static string UnlushReport()
    {
        return "Lush undone against the plain twin, log2 colour per channel R/G/B median (quartiles): " +
            string.Join(", ", new[] { 0, 1, 2 }.Select(c => F(Quantile(unlushCheck[c], 0.5)) + " (" + F(Quantile(unlushCheck[c], 0.25)) + ".." + F(Quantile(unlushCheck[c], 0.75)) + ")")) +
            "; Lush could not make " + unlushFailed + " of " + unlushTried + " usable pixels";
    }

    // ---- the whole picture on a grey, and back ---------------------------------------------------

    // Chain 0: the tonemapper and Lush on greys; 1: the tonemapper alone (a plain twin); 2: the
    // tonemapper and Lush as this scene's colours go through them, measured off the twins.
    static readonly double[][] chainX = new double[3][], chainY = new double[3][];
    static int afterChain = 0;

    // The twins' pixels: the plain one's scene luminance (log2, 0.05 steps from -12) against the
    // Lush one's screen luminance (sqrt, 512 steps).
    const int XB = 360, YB = 512;
    static readonly long[,] twin = new long[XB, YB];

    /// <summary>
    /// Chain 2 from the twins: per scene-luminance step with enough pixels, the median screen
    /// luminance Lush gave them; elsewhere the grey chain's. Returns lines comparing the two.
    /// </summary>
    public static List<string> BuildMeasuredChain(int minPixels)
    {
        var xs = new List<double>();
        var ys = new List<double>();
        var report = new List<string>();
        for (int i = 0; i < XB; i++)
        {
            double x = Math.Pow(2.0, -12.0 + (i + 0.5) * 0.05);
            long total = 0;
            for (int j = 0; j < YB; j++) total += twin[i, j];
            double y;
            if (total >= minPixels)
            {
                long run = 0;
                int j = 0;
                for (; j < YB; j++) { run += twin[i, j]; if (run * 2 >= total) break; }
                double r = (j + 0.5) / YB;
                y = r * r;
            }
            else
            {
                y = Grey(0, x);
            }
            xs.Add(x);
            ys.Add(y);
            if (total >= minPixels && i % 20 == 0)
                report.Add(x.ToString("F4") + " -> " + y.ToString("F3") + " (greys " + Grey(0, x).ToString("F3") + ", " + total + " px)");
        }
        SetChain(2, xs.ToArray(), ys.ToArray());
        afterChain = 2;
        return report;
    }

    public static int AfterChain { get { return afterChain; } }

    // A chain's screen luminance for a scene grey (interpolated in log x).
    public static double Grey(int chain, double x)
    {
        double[] cx = chainX[chain], cy = chainY[chain];
        if (x <= cx[0]) return cy[0];
        if (x >= cx[cx.Length - 1]) return cy[cy.Length - 1];
        int lo = 0, hi = cx.Length - 1;
        while (hi - lo > 1) { int mid = (lo + hi) / 2; if (cx[mid] <= x) lo = mid; else hi = mid; }
        double t = (Math.Log(x) - Math.Log(cx[lo])) / (Math.Log(cx[hi]) - Math.Log(cx[lo]));
        return cy[lo] + (cy[hi] - cy[lo]) * t;
    }

    /// <summary>Scene greys (ascending) and the screen's luminance for each; kept non-decreasing.</summary>
    public static void SetChain(int chain, double[] x, double[] y)
    {
        chainX[chain] = x;
        chainY[chain] = (double[])y.Clone();
        for (int i = 1; i < y.Length; i++) chainY[chain][i] = Math.Max(chainY[chain][i], chainY[chain][i - 1]);
    }

    /// <summary>The scene luminance the game's picture turns into this screen luminance; NaN out of its range.</summary>
    public static double SceneOf(int chain, double y)
    {
        double[] cx = chainX[chain], cy = chainY[chain];
        int n = cy.Length;
        if (!(y > cy[0]) || !(y < cy[n - 1])) return double.NaN;
        int lo = 0, hi = n - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (cy[mid] <= y) lo = mid; else hi = mid;
        }
        double span = cy[hi] - cy[lo];
        double t = span > 0 ? (y - cy[lo]) / span : 0;
        return Math.Exp(Math.Log(cx[lo]) + (Math.Log(cx[hi]) - Math.Log(cx[lo])) * t);
    }

    // The least scene luminance that gives at least this screen luminance (the chain's ends held).
    static double SceneAtLeast(int chain, double y)
    {
        double[] cx = chainX[chain], cy = chainY[chain];
        if (!(y > cy[0])) return cx[0];
        if (!(y < cy[cy.Length - 1])) return cx[cx.Length - 1];
        return SceneOf(chain, y);
    }

    // ---- the stops ---------------------------------------------------------------------------------

    public sealed class Stop
    {
        public string Label, Before0, Before1, After0, After1, Surface;
        public string Plain0, Plain1;                    // a plain twin's game frames (null: none)
        public double Elevation, Lx, Ly, Lz;
        public double Up, Side, Down, Sun, Strength;     // the bench's current light, luminance
        public int Partner = -1;
        public float[] Xb, Db;                           // scene luminance before (NaN: unusable), display RGB before
        public float[] N;                                // normals
        public bool[] Usable;
        public double[] CellMed;                         // DLSS 5's median change per class x level (Measure)
        public long[] CellN;
        public float[] Cb;                               // the scene colour before (Chroma; NaN: unusable)
        public double[][] ColMed;                        // DLSS 5's median colour change per channel, class x level
        public long[] ColN;
    }

    // The level DLSS 5 was given: the Lush frame's display luminance, a third of a stop a step from
    // 2^-9; the last step holds Lush's white.
    public const int Levels = 27;
    public static int LevelOf(double y)
    {
        int b = (int)Math.Floor((Math.Log(Math.Max(1e-9, y), 2.0) + 9.0) * 3.0);
        return b < 0 ? 0 : b >= Levels ? Levels - 1 : b;
    }
    public static double LevelY(int b) { return Math.Pow(2.0, (b + 0.5) / 3.0 - 9.0); }

    public static readonly string[] Classes =
        { "w000-lit", "w000-shade", "w045-lit", "w045-shade", "w090-lit", "w090-shade", "w135-lit", "w135-shade", "w180-lit", "w180-shade", "up-lit", "up-shade" };

    static int W, H;
    const double YMin = 0.002;       // code ~12: darker, a code's step is over a tenth of the value

    /// <summary>
    /// Pass 1: a stop's before frames and surface picture. The light before comes from the plain
    /// twin when there is one (the tonemapper alone to undo: no LUT clipping highlights to white
    /// and shadows to black); the Lush frames still give the colour DLSS 5 started from.
    /// </summary>
    public static void Prepare(Stop s, int scale, double maxDistance)
    {
        int w, h, sw, sh;
        bool[] clipped;
        s.Db = LoadPair(s.Before0, s.Before1, scale, out w, out h, out clipped);
        int chain = 0;
        float[] light = s.Db;
        bool[] clippedLush = clipped;
        if (s.Plain0 != null)
        {
            int pw, ph;
            light = LoadPair(s.Plain0, s.Plain1, scale, out pw, out ph, out clipped);
            if (pw != w || ph != h) throw new Exception("the plain twin's frames differ in size: " + s.Plain0);
            chain = 1;
        }
        byte[] dist;
        s.N = LoadSurface(s.Surface, out dist, out sw, out sh);
        if (sw != w || sh != h) throw new Exception("surface " + sw + "x" + sh + " vs frame/" + scale + " " + w + "x" + h);
        W = w; H = h;
        s.Xb = new float[w * h];
        s.Usable = new bool[w * h];
        double maxCode = Math.Log(maxDistance, 2.0) / 15.0 * 255.0;
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int p = y * w + x;
            double Y = 0.2126 * light[p * 3] + 0.7152 * light[p * 3 + 1] + 0.0722 * light[p * 3 + 2];
            s.Xb[p] = (float)(clipped[p] || Y < YMin ? double.NaN : SceneOf(chain, Y));

            bool ok = s.N[p * 3 + 1] != 0f || s.N[p * 3] != 0f || s.N[p * 3 + 2] != 0f;
            ok = ok && dist[p] <= maxCode && x > 0 && y > 0 && x < w - 1 && y < h - 1;
            for (int k = 0; k < 4 && ok; k++)
            {
                int q = k == 0 ? p - 1 : k == 1 ? p + 1 : k == 2 ? p - w : p + w;
                double dot = s.N[p * 3] * s.N[q * 3] + s.N[p * 3 + 1] * s.N[q * 3 + 1] + s.N[p * 3 + 2] * s.N[q * 3 + 2];
                if (dot < 0.978 || Math.Abs(dist[p] - dist[q]) > 3) ok = false;
            }
            s.Usable[p] = ok;

            // The twins side by side: what Lush made of this pixel's light.
            if (ok && chain == 1 && !double.IsNaN(s.Xb[p]) && !clippedLush[p])
            {
                int xi = (int)Math.Floor((Math.Log(s.Xb[p], 2.0) + 12.0) / 0.05);
                double yl = 0.2126 * s.Db[p * 3] + 0.7152 * s.Db[p * 3 + 1] + 0.0722 * s.Db[p * 3 + 2];
                int yi = (int)Math.Floor(Math.Sqrt(Math.Max(0.0, Math.Min(1.0, yl))) * YB);
                if (xi >= 0 && xi < XB) twin[xi, Math.Min(YB - 1, yi)]++;
            }
        }

        // The colour before: the plain twin's as it is (the tonemapper keeps the scene's ratios),
        // else the Lush frame's with Lush undone; with a twin, Lush undone is checked against it.
        var lushColour = SceneColour(s.Db, s.Usable, clippedLush, w * h);
        if (chain == 1)
        {
            s.Cb = new float[w * h * 3];
            for (int p = 0; p < w * h; p++)
            {
                double y = 0.2126 * light[p * 3] + 0.7152 * light[p * 3 + 1] + 0.0722 * light[p * 3 + 2];
                if (!s.Usable[p] || clipped[p] || y < YColour) { s.Cb[p * 3] = s.Cb[p * 3 + 1] = s.Cb[p * 3 + 2] = float.NaN; continue; }
                Chroma(light[p * 3], light[p * 3 + 1], light[p * 3 + 2], s.Cb, p * 3);
                double yl = 0.2126 * s.Db[p * 3] + 0.7152 * s.Db[p * 3 + 1] + 0.0722 * s.Db[p * 3 + 2];
                if (clippedLush[p] || yl < YColour) continue;
                unlushTried++;
                if (float.IsNaN(lushColour[p * 3])) { unlushFailed++; continue; }
                for (int c = 0; c < 3; c++)
                    if (!float.IsNaN(s.Cb[p * 3 + c])) unlushCheck[c][Bin(lushColour[p * 3 + c] - s.Cb[p * 3 + c])]++;
            }
        }
        else s.Cb = lushColour;
    }

    static double Ambient(Stop s, double ny)
    {
        return s.Side + (s.Up - s.Down) * 0.5 * ny + ((s.Up + s.Down) * 0.5 - s.Side) * ny * ny;
    }

    // The light a pixel gets at a stop, lit (state 0) or in a shadow (1); and whether the sun can matter.
    static double Light(Stop s, int p, int state, out bool sunMatters)
    {
        double nx = s.N[p * 3], ny = s.N[p * 3 + 1], nz = s.N[p * 3 + 2];
        double a = Ambient(s, ny), nl = Math.Max(0.0, nx * s.Lx + ny * s.Ly + nz * s.Lz), direct = s.Sun * nl;
        sunMatters = direct * s.Strength >= 0.1 * a;
        return a + direct * (state == 0 ? 1.0 : 1.0 - s.Strength);
    }

    const int Bins = 1200;            // log2 from -6 to +6 in 0.01 stops

    // DLSS 5's frame past this (display linear) sits in Lush's shoulder, where a code's step is a
    // big step of light: counted as white, not measured.
    const double YWhite = 0.85;

    // The surfaces' own colour x their occlusion: before-light over the bench's light, every stop.
    static readonly long[] albedo = new long[Bins];

    public static double EffectiveAlbedo()
    {
        return Math.Pow(2.0, Quantile(albedo, 0.5));
    }
    static int Bin(double v) { int b = (int)Math.Floor((v + 6.0) * 100.0); return b < 0 ? 0 : b >= Bins ? Bins - 1 : b; }

    static double Quantile(long[] hist, double q)
    {
        long total = 0;
        foreach (long c in hist) total += c;
        if (total == 0) return double.NaN;
        double want = q * total;
        long run = 0;
        for (int b = 0; b < Bins; b++)
        {
            run += hist[b];
            if (run >= want) return (b + 0.5) / 100.0 - 6.0;
        }
        return double.NaN;
    }

    // The median when some values are known only as at least a bound (DLSS 5's whites): taken with
    // them at their bounds and with them above everything; NaN when the two differ by over 0.1 stop.
    static double CensoredMedian(long[] measured, long[] atLeast)
    {
        long n = 0, w = 0;
        for (int b = 0; b < Bins; b++) { n += measured[b]; w += atLeast[b]; }
        double want = 0.5 * (n + w);
        if (n == 0 || want > n) return double.NaN;
        double hi = double.NaN, lo = double.NaN;
        long runHi = 0, runLo = 0;
        for (int b = 0; b < Bins && double.IsNaN(hi); b++)
        {
            runHi += measured[b];
            runLo += measured[b] + atLeast[b];
            double v = (b + 0.5) / 100.0 - 6.0;
            if (double.IsNaN(lo) && runLo >= want) lo = v;
            if (runHi >= want) hi = v;
        }
        return hi - lo > 0.1 ? double.NaN : 0.5 * (hi + lo);
    }

    static double WeightedMedian(List<double> values, List<double> weights)
    {
        if (values.Count == 0) return double.NaN;
        double[] v = values.ToArray(), w = weights.ToArray();
        Array.Sort(v, w);
        double total = 0, run = 0;
        foreach (double x in w) total += x;
        for (int i = 0; i < v.Length; i++) { run += w[i]; if (run >= 0.5 * total) return v[i]; }
        return v[v.Length - 1];
    }

    /// <summary>
    /// DLSS 5's change in two parts: a tone curve by the level it was given (shared by every stop
    /// and class of 'use') and a change of the light per stop and class -- change(stop, class,
    /// level) = tone[level] + light[stop, class] -- fitted on the cells' medians by weighted least
    /// squares. The two are fixed but for one constant: the tone is pinned to 0 at level 'pin' (the
    /// nearest level with data). Channel -1 splits the luminance's change, 0-2 a colour channel's
    /// (a grade by level + the light's colour). Returns the cells' weighted rms about their own
    /// stop and class's median (spread[0]) and about the fit (spread[1]).
    /// </summary>
    public static void Split(Stop[] stops, int[] use, int minPixels, int pin, int channel,
        out double[] tone, out double[] toneWeight, out double[,] light, out double[] spread)
    {
        Func<int, double[]> med = i => channel < 0 ? stops[i].CellMed : stops[i].ColMed[channel];
        Func<int, long[]> cnt = i => channel < 0 ? stops[i].CellN : stops[i].ColN;
        int nc = Classes.Length;
        tone = new double[Levels];
        toneWeight = new double[Levels];
        light = new double[stops.Length, nc];
        for (int i = 0; i < stops.Length; i++) for (int c = 0; c < nc; c++) light[i, c] = double.NaN;
        var v = new List<double>();
        var w = new List<double>();
        Func<int, int, int, bool> ok = (i, c, b) =>
            cnt(i)[c * Levels + b] >= minPixels && !double.IsNaN(med(i)[c * Levels + b]);

        foreach (int i in use)
        for (int c = 0; c < nc; c++)
        {
            v.Clear(); w.Clear();
            for (int b = 0; b < Levels; b++)
                if (ok(i, c, b)) { v.Add(med(i)[c * Levels + b]); w.Add(cnt(i)[c * Levels + b]); }
            light[i, c] = WeightedMedian(v, w);
        }
        var start = (double[,])light.Clone();
        // Weighted least squares by turns (the medians already hold off outliers; a median polish
        // here fitted whole levels exactly and let the light take the tone).
        for (int it = 0; it < 400; it++)
        {
            for (int b = 0; b < Levels; b++)
            {
                double sum = 0, sw = 0;
                foreach (int i in use)
                for (int c = 0; c < nc; c++)
                    if (ok(i, c, b)) { double n = cnt(i)[c * Levels + b]; sum += n * (med(i)[c * Levels + b] - light[i, c]); sw += n; }
                tone[b] = sw > 0 ? sum / sw : double.NaN;
                toneWeight[b] = sw;
            }
            foreach (int i in use)
            for (int c = 0; c < nc; c++)
            {
                double sum = 0, sw = 0;
                for (int b = 0; b < Levels; b++)
                    if (ok(i, c, b) && !double.IsNaN(tone[b])) { double n = cnt(i)[c * Levels + b]; sum += n * (med(i)[c * Levels + b] - tone[b]); sw += n; }
                light[i, c] = sw > 0 ? sum / sw : double.NaN;
            }
        }
        int p = -1;
        for (int d = 0; d < Levels && p < 0; d++)
        {
            if (pin - d >= 0 && !double.IsNaN(tone[pin - d])) p = pin - d;
            else if (pin + d < Levels && !double.IsNaN(tone[pin + d])) p = pin + d;
        }
        double shift = p >= 0 ? tone[p] : 0.0;
        for (int b = 0; b < Levels; b++) tone[b] -= shift;
        foreach (int i in use) for (int c = 0; c < nc; c++) light[i, c] += shift;

        double s0 = 0, s1 = 0, total = 0;
        foreach (int i in use)
        for (int c = 0; c < nc; c++)
        for (int b = 0; b < Levels; b++)
        {
            if (!ok(i, c, b) || double.IsNaN(tone[b]) || double.IsNaN(light[i, c])) continue;
            double m = med(i)[c * Levels + b], n = cnt(i)[c * Levels + b];
            s0 += n * (m - start[i, c]) * (m - start[i, c]);
            s1 += n * (m - tone[b] - light[i, c]) * (m - tone[b] - light[i, c]);
            total += n;
        }
        spread = new[] { Math.Sqrt(s0 / Math.Max(1.0, total)), Math.Sqrt(s1 / Math.Max(1.0, total)) };
    }

    /// <summary>Pass 2: a stop's DLSS 5 frames, every usable pixel classed and its change counted. TSV lines.</summary>
    public static List<string> Measure(Stop s, Stop partner, int scale, out string tally)
    {
        int w, h;
        bool[] clippedA;
        float[] da = LoadPair(s.After0, s.After1, scale, out w, out h, out clippedA);
        int nc = Classes.Length;
        var gain = new long[nc][]; var resid = new long[nc][]; var shR = new long[nc][]; var shG = new long[nc][]; var shB = new long[nc][];
        for (int c = 0; c < nc; c++) { gain[c] = new long[Bins]; resid[c] = new long[Bins]; shR[c] = new long[Bins]; shG[c] = new long[Bins]; shB[c] = new long[Bins]; }
        var count = new long[nc];
        var white = new long[nc];
        var whiteAtLeast = new long[nc][];
        for (int c = 0; c < nc; c++) whiteAtLeast[c] = new long[Bins];
        var cellGain = new long[nc * Levels][];
        var cellWhite = new long[nc * Levels][];
        s.CellN = new long[nc * Levels];
        // The colour: DLSS 5's scene colour against the one before, per channel over the luminance.
        var ca = SceneColour(da, s.Usable, clippedA, w * h);
        var col = new long[3][][];
        var cellCol = new long[3][][];
        for (int ch = 0; ch < 3; ch++)
        {
            col[ch] = new long[nc][];
            for (int c = 0; c < nc; c++) col[ch][c] = new long[Bins];
            cellCol[ch] = new long[nc * Levels][];
        }
        s.ColN = new long[nc * Levels];
        long seen = 0, noPartner = 0, misfit = 0, ambiguous = 0, sloped = 0, dark = 0;

        for (int p = 0; p < w * h; p++)
        {
            if (!s.Usable[p]) continue;
            seen++;
            double ny = s.N[p * 3 + 1];
            int cls;
            if (ny > 0.85) cls = 10;
            else if (Math.Abs(ny) < 0.35)
            {
                double hx = s.N[p * 3], hz = s.N[p * 3 + 2], hl = Math.Sqrt(hx * hx + hz * hz);
                double sx = s.Lx, sz = s.Lz, sl = Math.Sqrt(sx * sx + sz * sz);
                double cos = sl > 1e-6 ? (hx * sx + hz * sz) / (hl * sl) : 1.0;
                double ang = Math.Acos(Math.Max(-1.0, Math.Min(1.0, cos))) * 180.0 / Math.PI;
                cls = 2 * (int)Math.Round(ang / 45.0);
            }
            else { sloped++; continue; }

            double xb = s.Xb[p];
            double Ya = 0.2126 * da[p * 3] + 0.7152 * da[p * 3 + 1] + 0.0722 * da[p * 3 + 2];
            bool isWhite = clippedA[p] || Ya > YWhite;
            double xa = isWhite || Ya < YMin ? double.NaN : SceneOf(afterChain, Ya);
            if (double.IsNaN(xb) || (double.IsNaN(xa) && !isWhite)) { dark++; continue; }

            // Lit or in a shadow, against the other side's stop.
            bool matters, partnerMatters;
            double lit = Light(s, p, 0, out matters), shade = Light(s, p, 1, out matters);
            int state;
            double residual = double.NaN;
            double xp = partner != null ? partner.Xb[p] : double.NaN;
            if (partner != null && partner.Usable[p] && !double.IsNaN(xp))
            {
                double pLit = Light(partner, p, 0, out partnerMatters), pShade = Light(partner, p, 1, out partnerMatters);
                double obs = Math.Log(xb / xp, 2.0);
                double bestLit = double.MaxValue, bestShade = double.MaxValue, rLit = 0, rShade = 0;
                foreach (double pl in partnerMatters ? new[] { pLit, pShade } : new[] { pShade })
                {
                    double eLit = obs - Math.Log(lit / pl, 2.0), eShade = obs - Math.Log(shade / pl, 2.0);
                    if (Math.Abs(eLit) < Math.Abs(bestLit)) { bestLit = eLit; rLit = eLit; }
                    if (Math.Abs(eShade) < Math.Abs(bestShade)) { bestShade = eShade; rShade = eShade; }
                }
                if (!matters) { state = 1; residual = rShade; }
                else
                {
                    double a = Math.Abs(bestLit), b = Math.Abs(bestShade);
                    if (Math.Min(a, b) > 1.0) { misfit++; continue; }
                    if (Math.Abs(a - b) < 0.2) { ambiguous++; continue; }
                    state = a < b ? 0 : 1;
                    residual = state == 0 ? rLit : rShade;
                }
            }
            else if (!matters) state = 1;
            else { noPartner++; continue; }

            int c2 = cls == 10 ? 10 + state : cls + state;
            albedo[Bin(Math.Log(xb / (state == 0 ? lit : shade), 2.0))]++;
            double Yb = 0.2126 * s.Db[p * 3] + 0.7152 * s.Db[p * 3 + 1] + 0.0722 * s.Db[p * 3 + 2];
            int k = c2 * Levels + LevelOf(Yb);
            if (cellGain[k] == null) { cellGain[k] = new long[Bins]; cellWhite[k] = new long[Bins]; }
            s.CellN[k]++;
            if (isWhite)
            {
                // At least the light the white's threshold (or its own unclipped luminance) stands for.
                int bound = Bin(Math.Log(SceneAtLeast(afterChain, Math.Min(Ya, YWhite)) / xb, 2.0));
                white[c2]++; whiteAtLeast[c2][bound]++; cellWhite[k][bound]++;
                continue;
            }
            count[c2]++;
            double g = Math.Log(xa / xb, 2.0);
            gain[c2][Bin(g)]++;
            cellGain[k][Bin(g)]++;
            if (!float.IsNaN(ca[p * 3]) && !float.IsNaN(s.Cb[p * 3]))
            {
                s.ColN[k]++;
                for (int ch = 0; ch < 3; ch++)
                {
                    int cb = Bin(ca[p * 3 + ch] - s.Cb[p * 3 + ch]);
                    col[ch][c2][cb]++;
                    if (cellCol[ch][k] == null) cellCol[ch][k] = new long[Bins];
                    cellCol[ch][k][cb]++;
                }
            }
            if (!double.IsNaN(residual)) resid[c2][Bin(residual)]++;
            double yr = Math.Log(Ya / Yb, 2.0);
            if (s.Db[p * 3] > 1e-4 && da[p * 3] > 1e-4) shR[c2][Bin(Math.Log(da[p * 3] / s.Db[p * 3], 2.0) - yr)]++;
            if (s.Db[p * 3 + 1] > 1e-4 && da[p * 3 + 1] > 1e-4) shG[c2][Bin(Math.Log(da[p * 3 + 1] / s.Db[p * 3 + 1], 2.0) - yr)]++;
            if (s.Db[p * 3 + 2] > 1e-4 && da[p * 3 + 2] > 1e-4) shB[c2][Bin(Math.Log(da[p * 3 + 2] / s.Db[p * 3 + 2], 2.0) - yr)]++;
        }

        s.CellMed = new double[nc * Levels];
        for (int k = 0; k < nc * Levels; k++)
            s.CellMed[k] = cellGain[k] == null ? double.NaN : CensoredMedian(cellGain[k], cellWhite[k]);
        s.ColMed = new double[3][];
        for (int ch = 0; ch < 3; ch++)
        {
            s.ColMed[ch] = new double[nc * Levels];
            for (int k = 0; k < nc * Levels; k++) s.ColMed[ch][k] = cellCol[ch][k] == null ? double.NaN : Quantile(cellCol[ch][k], 0.5);
        }

        var lines = new List<string>();
        for (int c = 0; c < nc; c++)
        {
            lines.Add(string.Join("\t", new[]
            {
                s.Label, s.Elevation.ToString("F2", System.Globalization.CultureInfo.InvariantCulture), Classes[c], count[c].ToString(),
                F(CensoredMedian(gain[c], whiteAtLeast[c])), F(Quantile(gain[c], 0.25)), F(Quantile(gain[c], 0.75)),
                F(Quantile(shR[c], 0.5)), F(Quantile(shG[c], 0.5)), F(Quantile(shB[c], 0.5)), F(Quantile(resid[c], 0.5)),
                white[c].ToString(),
                F(Quantile(col[0][c], 0.5)), F(Quantile(col[1][c], 0.5)), F(Quantile(col[2][c], 0.5))
            }));
        }
        tally = "usable " + seen + ", sloped " + sloped + ", too dark or clipped " + dark + ", no other side " + noPartner +
                ", misfit " + misfit + ", ambiguous " + ambiguous;
        return lines;
    }

    /// <summary>
    /// One stop's tone on its own: its cells fitted as light[class] + dark x (stops below the pin)
    /// + bright x (stops above it), weighted least squares by turns. dark = the stops of light DLSS 5
    /// lifted this frame's tones by per stop below the pin (0: none, 0.3: a third of the way to
    /// flat), bright the same above it (negative: rolled off). Returns { dark, bright, the pixels
    /// below, the pixels above, the rms about the fit }; a side with under minSide pixels is NaN.
    /// </summary>
    public static double[] StopTone(Stop s, int minPixels, int pin, long minSide)
    {
        int nc = Classes.Length;
        Func<int, int, bool> ok = (c, b) => s.CellN[c * Levels + b] >= minPixels && !double.IsNaN(s.CellMed[c * Levels + b]);
        Func<int, double> below = b => Math.Max(0, pin - b) / 3.0;
        Func<int, double> above = b => Math.Max(0, b - pin) / 3.0;
        long nDark = 0, nBright = 0;
        for (int c = 0; c < nc; c++)
        for (int b = 0; b < Levels; b++)
        {
            if (!ok(c, b)) continue;
            if (b < pin) nDark += s.CellN[c * Levels + b];
            if (b > pin) nBright += s.CellN[c * Levels + b];
        }
        bool fitDark = nDark >= minSide, fitBright = nBright >= minSide;
        var light = new double[nc];
        double dark = 0, bright = 0;
        for (int it = 0; it < 300; it++)
        {
            for (int c = 0; c < nc; c++)
            {
                double sum = 0, sw = 0;
                for (int b = 0; b < Levels; b++)
                    if (ok(c, b)) { double n = s.CellN[c * Levels + b]; sum += n * (s.CellMed[c * Levels + b] - dark * below(b) - bright * above(b)); sw += n; }
                light[c] = sw > 0 ? sum / sw : double.NaN;
            }
            double sd = 0, wd = 0, sb = 0, wb = 0;
            for (int c = 0; c < nc; c++)
            for (int b = 0; b < Levels; b++)
            {
                if (!ok(c, b) || double.IsNaN(light[c])) continue;
                double n = s.CellN[c * Levels + b], m = s.CellMed[c * Levels + b] - light[c];
                if (b < pin) { sd += n * below(b) * m; wd += n * below(b) * below(b); }
                if (b > pin) { sb += n * above(b) * m; wb += n * above(b) * above(b); }
            }
            dark = fitDark && wd > 0 ? sd / wd : 0.0;
            bright = fitBright && wb > 0 ? sb / wb : 0.0;
        }
        double ss = 0, total = 0;
        for (int c = 0; c < nc; c++)
        for (int b = 0; b < Levels; b++)
        {
            if (!ok(c, b) || double.IsNaN(light[c])) continue;
            double n = s.CellN[c * Levels + b], r = s.CellMed[c * Levels + b] - light[c] - dark * below(b) - bright * above(b);
            ss += n * r * r; total += n;
        }
        return new[] { fitDark ? dark : double.NaN, fitBright ? bright : double.NaN, nDark, nBright, Math.Sqrt(ss / Math.Max(1.0, total)) };
    }

    /// <summary>
    /// What DLSS 5 was given, the whole Lush frame (sky and all): its display luminance's log2 --
    /// mean, standard deviation, 5th / 50th / 95th percentiles -- and the shares under code ~25
    /// (0.01) and over code ~219 (0.7).
    /// </summary>
    public static double[] FrameStats(Stop s)
    {
        int n = s.Db.Length / 3;
        var logs = new double[n];
        double sum = 0, sum2 = 0, darkShare = 0, brightShare = 0;
        for (int p = 0; p < n; p++)
        {
            double y = 0.2126 * s.Db[p * 3] + 0.7152 * s.Db[p * 3 + 1] + 0.0722 * s.Db[p * 3 + 2];
            double l = Math.Log(Math.Max(y, 1.0 / 4096.0), 2.0);
            logs[p] = l; sum += l; sum2 += l * l;
            if (y < 0.01) darkShare++;
            if (y > 0.7) brightShare++;
        }
        Array.Sort(logs);
        double mean = sum / n;
        return new[] { mean, Math.Sqrt(Math.Max(0.0, sum2 / n - mean * mean)), logs[(int)(0.05 * (n - 1))], logs[(int)(0.5 * (n - 1))], logs[(int)(0.95 * (n - 1))], darkShare / n, brightShare / n };
    }

    static string F(double v)
    {
        return double.IsNaN(v) ? "NaN" : v.ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
    }
}
'@
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition $src

# ---- the picture's chain on greys ----------------------------------------------------------------

$n = [Dlss5Targets]::LoadLut($LushCrp)
$xs = New-Object double[] 2400; $ys = New-Object double[] 2400
for ($i = 0; $i -lt 2400; $i++) {
    $x = [Math]::Pow(10.0, -5.0 + 7.0 * $i / 2399.0)                                     # 1e-5 .. 100
    $xs[$i] = $x
    $ys[$i] = [Dlss5Targets]::LutGrey($pictureType::GameGrey($x))
}
[Dlss5Targets]::SetChain(0, $xs, $ys)
$ysPlain = New-Object double[] 2400
for ($i = 0; $i -lt 2400; $i++) { $ysPlain[$i] = $pictureType::GameGrey($xs[$i]) }
[Dlss5Targets]::SetChain(1, $xs, $ysPlain)
$grey = @(0.01, 0.05, 0.18, 1.0, 4.0) | ForEach-Object { "{0} -> {1:F3} / {2:F3}" -f $_, ([Dlss5Targets]::LutGrey($pictureType::GameGrey($_))), $pictureType::GameGrey($_) }
Write-Host ("the game's picture on scene greys, screen luminance with Lush ({0}^3) / the tonemapper alone: {1}" -f $n, ($grey -join ', '))

# ---- the stops, with the bench's current light -----------------------------------------------------

$rows = Import-Csv -Delimiter "`t" -Path (Join-Path $Capture 'capture.tsv') -Header label, hour, drawnHour, sun, tod, shot, before, after, sx, sy, sz, surface |
    Where-Object { $_.label -notlike '#*' -and $_.label -ne 'label' -and $_.surface -ne $null }
if (-not $rows) { throw "no stops in $Capture" }
$benchRows = @{}
foreach ($r in (Import-Csv -Delimiter "`t" -Path (Join-Path $Bench 'current.tsv'))) { $benchRows[$r.stop] = $r }
$plainRows = @{}
if ($Plain) {
    $Plain = $Plain.TrimEnd('\')
    foreach ($r in (Import-Csv -Delimiter "`t" -Path (Join-Path $Plain 'capture.tsv') -Header label, hour, drawnHour, sun, tod, shot, before, after, sx, sy, sz, surface)) {
        if ($r.label -notlike '#*' -and $r.label -ne 'label') { $plainRows[$r.label + '|' + $r.shot] = $r }
    }
    Write-Host ("the game's light read from the plain twin '{0}'" -f (Split-Path -Leaf $Plain))
}

function Lum3($r, [string]$k) { return 0.2126 * [double]$r.($k + 'R') + 0.7152 * [double]$r.($k + 'G') + 0.0722 * [double]$r.($k + 'B') }

$stops = New-Object System.Collections.Generic.List[object]
foreach ($g in ($rows | Group-Object label)) {
    $a = $g.Group | Where-Object { $_.shot -eq 'a' } | Select-Object -First 1
    $b = $g.Group | Where-Object { $_.shot -eq 'b' } | Select-Object -First 1
    $br = $benchRows[$g.Name]
    if (-not $a -or -not $b -or -not $br) { Write-Host "skipped $($g.Name): a shot or the bench's row is missing"; continue }
    $s = New-Object Dlss5Targets+Stop
    $s.Label = $g.Name
    $s.Before0 = Join-Path $Capture $a.before; $s.Before1 = Join-Path $Capture $b.before
    $s.After0 = Join-Path $Capture $a.after; $s.After1 = Join-Path $Capture $b.after
    $s.Surface = Join-Path $Capture $a.surface
    if ($Plain) {
        $pa = $plainRows[$g.Name + '|a']; $pb = $plainRows[$g.Name + '|b']
        if (-not $pa -or -not $pb -or [Math]::Abs([double]$pa.drawnHour - [double]$a.drawnHour) -gt 0.01) { throw "the plain twin has no matching stop $($g.Name)" }
        $s.Plain0 = Join-Path $Plain $pa.before; $s.Plain1 = Join-Path $Plain $pb.before
    }
    $s.Elevation = [double]::Parse($a.sun, $inv)
    $s.Lx = [double]::Parse($a.sx, $inv); $s.Ly = [double]::Parse($a.sy, $inv); $s.Lz = [double]::Parse($a.sz, $inv)
    $s.Up = Lum3 $br 'up'; $s.Side = Lum3 $br 'side'; $s.Down = Lum3 $br 'down'; $s.Sun = Lum3 $br 'sun'
    $s.Strength = [double]$br.shadow
    $stops.Add($s)
}
# The other side: the stop whose sun comes from furthest away, at as near the same height as can
# be (a degree of height costs as much as 1/30 of the directions' cosine): the same height's other
# side in a capture by heights, the evening's nearest for a morning hour.
for ($i = 0; $i -lt $stops.Count; $i++) {
    $a = $stops[$i]; $best = [double]::MaxValue
    for ($j = 0; $j -lt $stops.Count; $j++) {
        if ($j -eq $i) { continue }
        $b = $stops[$j]
        $cost = ($a.Lx * $b.Lx + $a.Ly * $b.Ly + $a.Lz * $b.Lz) + [Math]::Abs($a.Elevation - $b.Elevation) / 30.0
        if ($cost -lt $best) { $best = $cost; $a.Partner = $j }
    }
}

$sw = [Diagnostics.Stopwatch]::StartNew()
foreach ($s in $stops) { [Dlss5Targets]::Prepare($s, 4, $MaxDistance) }
Write-Host ("{0} stops' game frames read in {1:F0} s" -f $stops.Count, $sw.Elapsed.TotalSeconds)
if ($Plain) {
    $report = [Dlss5Targets]::BuildMeasuredChain(200)
    Write-Host ("Lush as this scene's colours go through it, from the twins (scene luminance -> screen): " + ($report -join '; '))
    Write-Host ([Dlss5Targets]::UnlushReport())
}

$lines = New-Object System.Collections.Generic.List[string]
$lines.Add("stop`tsun`tclass`tpixels`tchange`tq25`tq75`tshiftR`tshiftG`tshiftB`tresidual`twhite`tcolourR`tcolourG`tcolourB")
foreach ($s in $stops) {
    $partner = if ($s.Partner -ge 0) { $stops[$s.Partner] } else { $null }
    $tally = $null
    $measured = [Dlss5Targets]::Measure($s, $partner, 4, [ref]$tally)
    foreach ($l in $measured) { $lines.Add($l) }
    Write-Host ("{0,-8} {1}" -f $s.Label, $tally)
}
[void](New-Item -ItemType Directory -Force -Path $Out)
[System.IO.File]::WriteAllLines((Join-Path $Out 'targets.tsv'), $lines)
Write-Host ("DLSS 5's frames measured in {0:F0} s; {1}" -f $sw.Elapsed.TotalSeconds, (Join-Path $Out 'targets.tsv'))

# ---- DLSS 5's change split: a tone curve by the level it was given + a change of the light --------

$stopArr = New-Object 'Dlss5Targets+Stop[]' $stops.Count
for ($i = 0; $i -lt $stops.Count; $i++) { $stopArr[$i] = $stops[$i] }
$classes = [Dlss5Targets]::Classes
$levels = [Dlss5Targets]::Levels
$pinLevel = [Dlss5Targets]::LevelOf($PinY)
function SplitOn([int[]]$use, [int]$channel = -1) {
    $tone = $null; $weight = $null; $light = $null; $spread = $null
    [Dlss5Targets]::Split($stopArr, $use, $MinCell, $pinLevel, $channel, [ref]$tone, [ref]$weight, [ref]$light, [ref]$spread)
    return @{ Tone = $tone; Weight = $weight; Light = $light; Spread = $spread; Count = $use.Count }
}
$idx = 0..($stops.Count - 1)
$sets = [ordered]@{
    'all'   = SplitOn ([int[]]$idx)
    'day'   = SplitOn ([int[]]@($idx | Where-Object { $stops[$_].Elevation -ge 10 }))
    'low'   = SplitOn ([int[]]@($idx | Where-Object { $stops[$_].Elevation -ge -3 -and $stops[$_].Elevation -lt 10 }))
    'night' = SplitOn ([int[]]@($idx | Where-Object { $stops[$_].Elevation -lt -3 }))
}
$split = $sets['all']

function Srgb([double]$y) { $y = [Math]::Max(0.0, [Math]::Min(1.0, $y)); return 255.0 * $(if ($y -le 0.0031308) { 12.92 * $y } else { 1.055 * [Math]::Pow($y, 1 / 2.4) - 0.055 }) }
# The tone curve on screen: a grey of this level in the Lush frame, its light x 2^tone, back through the picture.
function ToneOut([double]$y, [double]$t) {
    $ac = [Dlss5Targets]::AfterChain
    $x = [Dlss5Targets]::SceneOf($ac, $y)
    if ([double]::IsNaN($x) -or [double]::IsNaN($t)) { return [double]::NaN }
    return [Dlss5Targets]::Grey($ac, $x * [Math]::Pow(2.0, $t))
}
$toneLines = New-Object System.Collections.Generic.List[string]
$toneLines.Add("level`tlevelY`tcodeIn`tcodeOut`t" + (($sets.Keys | ForEach-Object { "tone_$_`tpixels_$_`tcode_$_" }) -join "`t"))
for ($b = 0; $b -lt $levels; $b++) {
    $y = [Dlss5Targets]::LevelY($b)
    $cells = @($b, $y.ToString('F5', $inv), (Srgb $y).ToString('F1', $inv), (Srgb (ToneOut $y $split.Tone[$b])).ToString('F1', $inv))
    foreach ($k in $sets.Keys) { $cells += $sets[$k].Tone[$b].ToString('F3', $inv); $cells += $sets[$k].Weight[$b].ToString('F0', $inv); $cells += (Srgb (ToneOut $y $sets[$k].Tone[$b])).ToString('F1', $inv) }
    $toneLines.Add($cells -join "`t")
}
[System.IO.File]::WriteAllLines((Join-Path $Out 'tone.tsv'), $toneLines)
$lightLines = New-Object System.Collections.Generic.List[string]
$lightLines.Add("stop`tsun`tclass`tlight`tchange")
$full = @{}
foreach ($l in $lines) { $f = $l -split "`t"; if ($f[0] -ne 'stop') { $full[$f[0] + '|' + $f[2]] = $f[4] } }
for ($i = 0; $i -lt $stops.Count; $i++) {
    for ($c = 0; $c -lt $classes.Length; $c++) {
        $lightLines.Add((@($stops[$i].Label, $stops[$i].Elevation.ToString('F2', $inv), $classes[$c], $split.Light[$i, $c].ToString('F3', $inv), $full[$stops[$i].Label + '|' + $classes[$c]]) -join "`t"))
    }
}
[System.IO.File]::WriteAllLines((Join-Path $Out 'light.tsv'), $lightLines)

Write-Host ""
Write-Host ("DLSS 5's tone curve (stops of light by the level it was given; pinned to 0 at screen luminance {0}), fitted on all stops and on each part of the day:" -f $PinY)
Write-Host (("{0,6} {1,6} | {2,8} | " -f 'code', 'out', 'stops') + (($sets.Keys | ForEach-Object { "{0,14}" -f $_ }) -join ' '))
for ($b = 0; $b -lt $levels; $b++) {
    if ($split.Weight[$b] -lt $MinCell) { continue }
    $y = [Dlss5Targets]::LevelY($b)
    $cells = foreach ($k in $sets.Keys) { if ($sets[$k].Weight[$b] -ge $MinCell) { "{0,6:F2} ({1,5:F0}k)" -f $sets[$k].Tone[$b], ($sets[$k].Weight[$b] / 1000) } else { "{0,14}" -f '-' } }
    Write-Host (("{0,6:F0} {1,6:F0} | {2,8:F2} | " -f (Srgb $y), (Srgb (ToneOut $y $split.Tone[$b])), $split.Tone[$b]) + ($cells -join ' '))
}
foreach ($k in $sets.Keys) {
    Write-Host ("{0,-6} {1,2} stops: the cells' spread about their stop and class {2:F3} stops rms, about tone + light {3:F3}" -f $k, $sets[$k].Count, $sets[$k].Spread[0], $sets[$k].Spread[1])
}

# The tone stop by stop (does its strength follow the sun, or what the frame holds?): each stop's
# dark lift and bright roll-off, beside the Lush frame it was given.
$strengthLines = New-Object System.Collections.Generic.List[string]
$strengthLines.Add("stop`tsun`tdark`tbright`tdarkPx`tbrightPx`trms`tmeanLog`tsdLog`tp05`tp50`tp95`tdarkShare`tbrightShare")
foreach ($s in $stops) {
    $t = [Dlss5Targets]::StopTone($s, $MinCell, $pinLevel, $MinSide)
    $f = [Dlss5Targets]::FrameStats($s)
    $cells = @($s.Label, $s.Elevation.ToString('F2', $inv)) + @($t | ForEach-Object { $_.ToString('F3', $inv) }) + @($f | ForEach-Object { $_.ToString('F4', $inv) })
    $strengthLines.Add($cells -join "`t")
}
[System.IO.File]::WriteAllLines((Join-Path $Out 'strength.tsv'), $strengthLines)
Write-Host "the tone stop by stop: $(Join-Path $Out 'strength.tsv')"

# Those strengths on screen: a grey of each level in the Lush frame, its light lifted by 'dark' per
# stop below the pin (or rolled off by 'bright' per stop above), back through the picture -- the
# screen's log2 change (what a pass after the LUT multiplies the luminance by) and the code out.
$darks = @(0.1, 0.2, 0.3, 0.4); $brights = @(-0.25, -0.5, -0.75)
$screenLines = New-Object System.Collections.Generic.List[string]
$screenLines.Add("level`tcodeIn`t" + ((@($darks | ForEach-Object { "d$_`tcode_d$_" }) + @($brights | ForEach-Object { "b$_`tcode_b$_" })) -join "`t"))
for ($b = 0; $b -lt $levels; $b++) {
    $y = [Dlss5Targets]::LevelY($b)
    $cells = @($b, (Srgb $y).ToString('F1', $inv))
    foreach ($k in $darks) { $o = ToneOut $y ($k * [Math]::Max(0, $pinLevel - $b) / 3.0); $cells += ([Math]::Log($o / $y, 2.0)).ToString('F4', $inv); $cells += (Srgb $o).ToString('F1', $inv) }
    foreach ($k in $brights) { $o = ToneOut $y ($k * [Math]::Max(0, $b - $pinLevel) / 3.0); $cells += ([Math]::Log($o / $y, 2.0)).ToString('F4', $inv); $cells += (Srgb $o).ToString('F1', $inv) }
    $screenLines.Add($cells -join "`t")
}
[System.IO.File]::WriteAllLines((Join-Path $Out 'tone-screen.tsv'), $screenLines)

# ---- the targets for the bench's probes, and each light's distance from them ------------------------

$t = @{}
foreach ($r in (Import-Csv -Delimiter "`t" -Path (Join-Path $Out 'targets.tsv'))) { $t[$r.stop + '|' + $r.class] = $r }

# A probe's class: its facing, and lit or in a shadow as the bench draws it (the sun able to add a
# tenth of the ambient, and the shadowed reading not under 90% of the shadowless one).
$facing = @{ 'wall000' = 'w000'; 'wall045' = 'w045'; 'wall090' = 'w090'; 'wall135' = 'w135'; 'wall180' = 'w180'; 'roof' = 'up'; 'ground-sun' = 'up';
    'ground-shade' = 'up'; 'canyon-sunward-mid' = 'w000'; 'canyon-sunward-top' = 'w000'; 'canyon-back-mid' = 'w180'; 'canyon-street' = 'up' }
$probeNormal = @{ 'wall000' = 0; 'wall045' = 45; 'wall090' = 90; 'wall135' = 135; 'wall180' = 180; 'canyon-sunward-mid' = 0; 'canyon-sunward-top' = 0; 'canyon-back-mid' = 180 }
$systems = @('game', 'current', 'real', 'proposed', 'colour') | Where-Object { Test-Path (Join-Path $Bench "$_.tsv") }
$sys = @{}
foreach ($name in $systems) { $sys[$name] = @{}; foreach ($r in (Import-Csv -Delimiter "`t" -Path (Join-Path $Bench "$name.tsv"))) { $sys[$name][$r.stop] = $r } }

# On screen: a surface of the frames' median colour (with its occlusion) under that light, through
# the game's picture (the tonemapper and Lush), as an sRGB code -- the light's change in the
# shoulder and the toe, where Lush flattens it, is small here.
$surface = [Dlss5Targets]::EffectiveAlbedo()
Write-Host ("the surfaces' median colour x occlusion (before-light over the bench's light): {0:F3}" -f $surface)
function Code([double]$light) {
    if ([double]::IsNaN($light)) { return [double]::NaN }
    $y = [Dlss5Targets]::LutGrey($pictureType::GameGrey($surface * [Math]::Max(0.0, $light)))
    $c = if ($y -le 0.0031308) { 12.92 * $y } else { 1.055 * [Math]::Pow($y, 1 / 2.4) - 0.055 }
    return 255.0 * [Math]::Min(1.0, $c)
}

$score = New-Object System.Collections.Generic.List[string]
$score.Add("stop`tsun`tprobe`tclass`ttarget`ttargetCode`tlightTarget`tlightTargetCode`t" +
    (($systems | ForEach-Object { $_ + "Stops`t" + $_ + "Codes`t" + $_ + "LightStops`t" + $_ + "LightCodes" }) -join "`t"))
$sum = @{}; $cnt = @{}
foreach ($name in $systems) { foreach ($k in '', 'dusk', 'code', 'codedusk') { foreach ($kind in '', 'light') { $sum[$name + $kind + $k] = 0.0; $cnt[$name + $kind + $k] = 0 } } }
$table = @{}
for ($si = 0; $si -lt $stops.Count; $si++) {
    $s = $stops[$si]
    $cur = $sys['current'][$s.Label]
    $e = $s.Elevation * [Math]::PI / 180
    foreach ($probe in $facing.Keys) {
        $side = 0.2126 * [double]$cur.sideR + 0.7152 * [double]$cur.sideG + 0.0722 * [double]$cur.sideB
        $upL = 0.2126 * [double]$cur.upR + 0.7152 * [double]$cur.upG + 0.0722 * [double]$cur.upB
        $sunL = 0.2126 * [double]$cur.sunR + 0.7152 * [double]$cur.sunG + 0.0722 * [double]$cur.sunB
        $nl = if ($probeNormal.ContainsKey($probe)) { [Math]::Max(0.0, [Math]::Cos($e) * [Math]::Cos($probeNormal[$probe] * [Math]::PI / 180)) } else { [Math]::Max(0.0, [Math]::Sin($e)) }
        $amb = if ($probeNormal.ContainsKey($probe)) { $side } else { $upL }
        $matters = $sunL * $nl * [double]$cur.shadow -ge 0.1 * $amb
        $shadowed = [double]$cur.$probe -lt 0.9 * [double]$cur.('flat_' + $probe)
        $class = $facing[$probe] + $(if ($matters -and -not $shadowed) { '-lit' } else { '-shade' })
        $tr = $t[$s.Label + '|' + $class]
        if (-not $tr -or [int]$tr.pixels -lt $MinPixels -or $tr.change -eq 'NaN' -or [int]$tr.white -gt [int]$tr.pixels) { continue }
        $target = [double]$cur.$probe * [Math]::Pow(2.0, [double]::Parse($tr.change, $inv))
        $targetCode = Code $target
        # The light's own target: DLSS 5's change without its tone curve.
        $lc = $split.Light[$si, [Array]::IndexOf($classes, $class)]
        $lightTarget = [double]$cur.$probe * [Math]::Pow(2.0, $lc)
        $lightCode = Code $lightTarget
        $cells = @($s.Label, $s.Elevation.ToString('F1', $inv), $probe, $class, $target.ToString('F4', $inv), $targetCode.ToString('F1', $inv),
            $lightTarget.ToString('F4', $inv), $lightCode.ToString('F1', $inv))
        $dusk = $s.Elevation -ge -3 -and $s.Elevation -le 17
        foreach ($name in $systems) {
            $v = [double]$sys[$name][$s.Label].$probe
            foreach ($kind in '', 'light') {
                $tg = if ($kind) { $lightTarget } else { $target }
                $tc = if ($kind) { $lightCode } else { $targetCode }
                if ([double]::IsNaN($tg)) { $cells += 'NaN'; $cells += 'NaN'; continue }
                $d = [Math]::Log([Math]::Max(1e-6, $v) / $tg, 2.0)
                $dc = (Code $v) - $tc
                $cells += $d.ToString('F3', $inv)
                $cells += $dc.ToString('F1', $inv)
                $sum[$name + $kind] += $d * $d; $cnt[$name + $kind]++
                $sum[$name + $kind + 'code'] += $dc * $dc; $cnt[$name + $kind + 'code']++
                if ($dusk) {
                    $sum[$name + $kind + 'dusk'] += $d * $d; $cnt[$name + $kind + 'dusk']++
                    $sum[$name + $kind + 'codedusk'] += $dc * $dc; $cnt[$name + $kind + 'codedusk']++
                }
            }
        }
        $score.Add($cells -join "`t")
        $table[$s.Label + '|' + $probe] = @{ Target = $target; LightTarget = $lightTarget; Class = $class; Pixels = [int]$tr.pixels; Change = [double]::Parse($tr.change, $inv) }
    }
}
[System.IO.File]::WriteAllLines((Join-Path $Out 'score.tsv'), $score)

Write-Host ""
Write-Host "DLSS 5's change of the light by class, stops: the light's part (the whole change with the tone curve in brackets):"
$show = @('w000-lit', 'w000-shade', 'w045-lit', 'w090-shade', 'w180-shade', 'up-lit', 'up-shade')
Write-Host (("{0,-8} {1,6} | " -f 'stop', 'sun') + (($show | ForEach-Object { "{0,15}" -f $_ }) -join ' '))
for ($si = 0; $si -lt $stops.Count; $si++) {
    $s = $stops[$si]
    $cells = foreach ($c in $show) {
        $r = $t[$s.Label + '|' + $c]
        $lc = $split.Light[$si, [Array]::IndexOf($classes, $c)]
        if ($r -and [int]$r.pixels -ge $MinPixels -and -not [double]::IsNaN($lc)) { "{0,6:F2} ({1,6})" -f $lc, $r.change } else { "{0,15}" -f '-' }
    }
    Write-Host (("{0,-8} {1,6:F1} | " -f $s.Label, $s.Elevation) + ($cells -join ' '))
}

Write-Host ""
Write-Host "the light's targets (on a white surface; the whole change's in brackets) and each light: sunward wall lit / away wall / ground in shade"
Write-Host (("{0,-8} {1,6} | {2,-36} | " -f 'stop', 'sun', 'target') + (($systems | ForEach-Object { "{0,-20}" -f $_ }) -join ' | '))
foreach ($s in $stops) {
    $tg = foreach ($p in @('wall000', 'wall180', 'ground-shade')) { $x = $table[$s.Label + '|' + $p]; if ($x) { "{0,5:F2} ({1,5:F2})" -f $x.LightTarget, $x.Target } else { "{0,13}" -f '-' } }
    $cells = foreach ($name in $systems) { ($(foreach ($p in @('wall000', 'wall180', 'ground-shade')) { "{0,6:F2}" -f [double]$sys[$name][$s.Label].$p }) -join ' ') }
    Write-Host (("{0,-8} {1,6:F1} | {2,-36} | " -f $s.Label, $s.Elevation, ($tg -join ' ')) + (($cells | ForEach-Object { "{0,-20}" -f $_ }) -join ' | '))
}

Write-Host ""
function Rms([string]$key) { return [Math]::Sqrt($sum[$key] / [Math]::Max(1, $cnt[$key])) }
foreach ($kind in 'light', '') {
    $what = if ($kind) { "the light's targets (tone curve apart)" } else { "the whole change's targets" }
    foreach ($name in $systems) {
        $key = $name + $kind
        Write-Host ("{0,-8} off {1}: {2:F2} stops / {3,4:F1} codes rms over every probe and stop; {4:F2} stops / {5,4:F1} codes from -3 to 17 degrees ({6} / {7} readings)" -f `
            $name, $what, (Rms $key), (Rms ($key + 'code')), (Rms ($key + 'dusk')), (Rms ($key + 'codedusk')), $cnt[$key], $cnt[$key + 'dusk'])
    }
}
Write-Host "tables: $(Join-Path $Out 'targets.tsv'), $(Join-Path $Out 'tone.tsv'), $(Join-Path $Out 'light.tsv'), $(Join-Path $Out 'score.tsv')"

# ---- DLSS 5's colour: a grade by level + the light's colour, and the sun's colour it implies --------

# Per channel, log2 of the channel over the luminance, scene colour (Lush undone): the same split.
$colour = @(0, 1, 2 | ForEach-Object { SplitOn ([int[]]$idx) $_ })
$gradeLines = New-Object System.Collections.Generic.List[string]
$gradeLines.Add("level`tlevelY`tcodeIn`tgradeR`tgradeG`tgradeB`tpixels")
Write-Host ""
Write-Host "DLSS 5's colour grade by the level it was given (scene colour, stops per channel over the luminance; pinned like the tone curve):"
for ($b = 0; $b -lt $levels; $b++) {
    $y = [Dlss5Targets]::LevelY($b)
    $gradeLines.Add((@($b, $y.ToString('F5', $inv), (Srgb $y).ToString('F1', $inv)) + @(0..2 | ForEach-Object { $colour[$_].Tone[$b].ToString('F3', $inv) }) + @($colour[0].Weight[$b].ToString('F0', $inv))) -join "`t")
    if ($colour[0].Weight[$b] -ge $MinCell) { Write-Host ("  code {0,4:F0}: R {1,6:F2}  G {2,6:F2}  B {3,6:F2}  ({4:F0}k px)" -f (Srgb $y), $colour[0].Tone[$b], $colour[1].Tone[$b], $colour[2].Tone[$b], ($colour[0].Weight[$b] / 1000)) }
}
[System.IO.File]::WriteAllLines((Join-Path $Out 'grade.tsv'), $gradeLines)
Write-Host ("colour spread about stop and class / about grade + light colour, stops rms: R {0:F3}/{1:F3}, G {2:F3}/{3:F3}, B {4:F3}/{5:F3}" -f `
    $colour[0].Spread[0], $colour[0].Spread[1], $colour[1].Spread[0], $colour[1].Spread[1], $colour[2].Spread[0], $colour[2].Spread[1])

$colourLines = New-Object System.Collections.Generic.List[string]
$colourLines.Add("stop`tsun`tclass`tlightR`tlightG`tlightB`twholeR`twholeG`twholeB")
for ($i = 0; $i -lt $stops.Count; $i++) {
    for ($c = 0; $c -lt $classes.Length; $c++) {
        $r = $t[$stops[$i].Label + '|' + $classes[$c]]
        $colourLines.Add((@($stops[$i].Label, $stops[$i].Elevation.ToString('F2', $inv), $classes[$c]) + @(0..2 | ForEach-Object { $colour[$_].Light[$i, $c].ToString('F3', $inv) }) + @($r.colourR, $r.colourG, $r.colourB)) -join "`t")
    }
}
[System.IO.File]::WriteAllLines((Join-Path $Out 'light-colour.tsv'), $colourLines)

Write-Host ""
Write-Host "the light's colour DLSS 5 asks for by class (stops R / G / B over the luminance, the grade apart):"
$showColour = @('w000-lit', 'w045-lit', 'w090-shade', 'w180-shade', 'up-lit', 'up-shade')
Write-Host (("{0,-8} {1,6} | " -f 'stop', 'sun') + (($showColour | ForEach-Object { "{0,17}" -f $_ }) -join ' '))
for ($si = 0; $si -lt $stops.Count; $si++) {
    $s = $stops[$si]
    $cells = foreach ($c in $showColour) {
        $ci = [Array]::IndexOf($classes, $c); $r = $t[$s.Label + '|' + $c]
        $blue = $colour[2].Light[$si, $ci]
        if ($r -and [int]$r.pixels -ge $MinPixels -and -not [double]::IsNaN($blue)) {
            "{0,5:+0.00;-0.00}/{1,5:+0.00;-0.00}/{2,5:+0.00;-0.00}" -f $colour[0].Light[$si, $ci], $colour[1].Light[$si, $ci], $colour[2].Light[$si, $ci]
        } else { "{0,17}" -f '-' }
    }
    Write-Host (("{0,-8} {1,6:F1} | " -f $s.Label, $s.Elevation) + ($cells -join ' '))
}

# The sun's colour behind it: a sunlit probe's light as DLSS 5 asks (the bench's current light x
# the class's light colour, at the light's target luminance) less its ambient as DLSS 5 asks, over
# N.L. Linear R/G and B/G, against the game's sun (Render It!'s gradient) and Light and Shade's.
function Rgb3($row, [string]$k) { return [double[]]@([double]$row.($k + 'R'), [double]$row.($k + 'G'), [double]$row.($k + 'B')) }
function Lum([double[]]$v) { return 0.2126 * $v[0] + 0.7152 * $v[1] + 0.0722 * $v[2] }
function Asked([double[]]$now, [int]$si, [string]$class) {
    $ci = [Array]::IndexOf($classes, $class)
    $row = $t[$stops[$si].Label + '|' + $class]
    if (-not $row -or [int]$row.pixels -lt $MinPixels) { return $null }
    $lum = $split.Light[$si, $ci]
    $v = [double[]]@(0..2 | ForEach-Object { $shift = $colour[$_].Light[$si, $ci]; $now[$_] * [Math]::Pow(2.0, $shift) })
    if ([double]::IsNaN($lum) -or [double]::IsNaN((Lum $v))) { return $null }
    $k = (Lum $now) * [Math]::Pow(2.0, $lum) / (Lum $v)
    return [double[]]@($v | ForEach-Object { $_ * $k })
}
# (No shade wall seen at that stop: the bench's own ambient stands in, marked '*'; at a low sun it
# is a small part of a sunlit wall's light.)
function SunAsked([double[]]$open, [double[]]$amb, [double]$nl, [int]$si, [string]$litClass, [string[]]$ambClasses) {
    if ($nl -lt 0.05) { return $null }
    $lit = Asked $open $si $litClass
    $a = $null
    foreach ($ac in $ambClasses) { if (-not $a) { $a = Asked $amb $si $ac } }
    $stand = -not $a
    if ($stand) { $a = $amb }
    if (-not $lit) { return $null }
    $sun = [double[]]@(0..2 | ForEach-Object { ($lit[$_] - $a[$_]) / $nl })
    if ($sun[1] -le 0) { return $null }
    return @{ Sun = $sun; Stand = $stand }
}
function Ratio($v) {
    if (-not $v) { return "{0,12}" -f '-' }
    if ($v -is [hashtable]) { $mark = if ($v.Stand) { '*' } else { ' ' }; $v = $v.Sun } else { $mark = ' ' }
    return "{0,5:F2} {1,5:F2}{2}" -f ($v[0] / $v[1]), ($v[2] / $v[1]), $mark
}

if ($sys.ContainsKey('real')) {
    Write-Host ""
    Write-Host "the sun's colour DLSS 5's light implies (linear R/G B/G) against the game's (Render It!'s) and Light and Shade's physical sun:"
    Write-Host ("{0,-8} {1,6} | {2,12} | {3,12} | {4,12} {5,12} {6,12} | {7}" -f 'stop', 'sun', 'game', 'physical', 'wall000', 'wall045', 'ground', 'B/G vs the game (stops, walls)')
    for ($si = 0; $si -lt $stops.Count; $si++) {
        $s = $stops[$si]
        $cur = $sys['current'][$s.Label]; $real = $sys['real'][$s.Label]
        $sunNow = Rgb3 $cur 'sun'
        if ((Lum $sunNow) -lt 1e-3) { continue }
        $side = Rgb3 $cur 'side'; $up = Rgb3 $cur 'up'
        $e = $s.Elevation * [Math]::PI / 180
        $c0 = [Math]::Cos($e); $c45 = $c0 * [Math]::Cos([Math]::PI / 4); $sn = [Math]::Sin($e)
        $w0 = SunAsked ([double[]]@(0..2 | ForEach-Object { $side[$_] + $sunNow[$_] * $c0 })) $side $c0 $si 'w000-lit' @('w090-shade', 'w180-shade')
        $w45 = SunAsked ([double[]]@(0..2 | ForEach-Object { $side[$_] + $sunNow[$_] * $c45 })) $side $c45 $si 'w045-lit' @('w090-shade', 'w180-shade')
        $gr = SunAsked ([double[]]@(0..2 | ForEach-Object { $up[$_] + $sunNow[$_] * $sn })) $up $sn $si 'up-lit' @('up-shade')
        $vs = foreach ($v in @($w0, $w45)) { if ($v) { "{0:+0.00;-0.00}" -f [Math]::Log(($v.Sun[2] / $v.Sun[1]) / ($sunNow[2] / $sunNow[1]), 2.0) } }
        Write-Host ("{0,-8} {1,6:F1} | {2} | {3} | {4} {5} {6} | {7}" -f $s.Label, $s.Elevation, (Ratio $sunNow), (Ratio (Rgb3 $real 'sun')), (Ratio $w0), (Ratio $w45), (Ratio $gr), ($vs -join ' '))
    }
}
# Each light's colour on the probes against DLSS 5's: the bench's current colour there x the
# probe's class's light colour, per channel over the luminance (the bench tables' <probe>_R/G/B).
if ($sys['current'].Values | Select-Object -First 1 | Where-Object { $_.PSObject.Properties.Name -contains 'wall000_R' }) {
    function Chroma3([double[]]$v) { $y = Lum $v; if ($y -le 1e-9 -or $v[0] -le 0 -or $v[2] -le 0) { return $null } return [double[]]@(($v[0] / $y), ($v[1] / $y), ($v[2] / $y)) }
    $csum = @{}; $ccnt = @{}
    foreach ($name in $systems) { foreach ($k in '', 'dusk') { $csum[$name + $k] = 0.0; $ccnt[$name + $k] = 0 } }
    for ($si = 0; $si -lt $stops.Count; $si++) {
        $s = $stops[$si]
        foreach ($probe in $facing.Keys) {
            $x = $table[$s.Label + '|' + $probe]
            if (-not $x) { continue }
            $ci = [Array]::IndexOf($classes, $x.Class)
            $now = Rgb3 $sys['current'][$s.Label] ($probe + '_')
            $want = Chroma3 ([double[]]@(0..2 | ForEach-Object { $shift = $colour[$_].Light[$si, $ci]; $now[$_] * [Math]::Pow(2.0, $shift) }))
            if (-not $want -or [double]::IsNaN($want[0])) { continue }
            foreach ($name in $systems) {
                $have = Chroma3 (Rgb3 $sys[$name][$s.Label] ($probe + '_'))
                if (-not $have) { continue }
                $dr = [Math]::Log($have[0] / $want[0], 2.0); $db = [Math]::Log($have[2] / $want[2], 2.0)
                $csum[$name] += $dr * $dr + $db * $db; $ccnt[$name]++
                if ($s.Elevation -ge -3 -and $s.Elevation -le 17) { $csum[$name + 'dusk'] += $dr * $dr + $db * $db; $ccnt[$name + 'dusk']++ }
            }
        }
    }
    Write-Host ""
    foreach ($name in $systems) {
        Write-Host ("{0,-8} off DLSS 5's light colour: {1:F3} stops rms (R and B over the luminance) over every probe and stop; {2:F3} from -3 to 17 degrees ({3} / {4} readings)" -f `
            $name, [Math]::Sqrt($csum[$name] / [Math]::Max(1, 2 * $ccnt[$name])), [Math]::Sqrt($csum[$name + 'dusk'] / [Math]::Max(1, 2 * $ccnt[$name + 'dusk'])), $ccnt[$name], $ccnt[$name + 'dusk'])
    }
}
Write-Host "colour tables: $(Join-Path $Out 'grade.tsv'), $(Join-Path $Out 'light-colour.tsv')"
