# The picture bench (roadmap step 9): Light and Shade's own picture against today's -- the game's
# tonemapper, Relight2 Lush and step 7's tone -- in numbers, offline, from the plain captures.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\picture-bench.ps1
#
# Why: the look the author likes is three stages, scene light -> screen: the game's Filmic
# tonemapper (Hidden/ToneMapping, flat: its 1/2.2 power sits inside the linear chain), Relight2
# Lush (a per-channel S-curve, the big change) and "Tone by the sun" (step 7, DLSS 5's change ON a
# Lush frame, a small one). A Workshop player has no Lush. Light and Shade's picture is to take the
# first two's place with a curve of its own -- a few numbers, never Lush's table -- and keep step 7
# after it as it is.
#
# How:
# - A plain capture (Render It!'s LUT row off) holds the game's tonemapper's output, and that
#   tonemapper scales a pixel's RGB by one factor (its Filmic pass, disassembled 10-24), so each
#   pixel's SCENE light comes back exactly (Hable's curve solved as the quadratic it is). Sampled
#   every -Sub surface pixels (a quarter of the screen's size), the sky and its edge left out (the
#   sky skips the LUT today and keeps its own curve in step 9's plan), a channel at 250+ left out.
# - Today's picture of a pixel = Tone(stop's sun height, Lush(the frame as it is)): the frame IS
#   the tonemapper's output; Lush is applied as the game applies a LUT (sqrt, the 64^3 table from
#   the local Workshop .crp, trilinear, squared); the tone is the mod's own (Tone.Table from the
#   built DLL, the author's strength and colour from LightAndShade.xml). With an aligned Lush twin (the
#   same camera, Lush on) Lush(plain) is checked against the game's own Lush frame.
# - The candidate (display linear out), fitted in stages to today's Lush frame (step 7 stays
#   after it, so it is fitted to what step 7 is given). Three forms: "aces" (Picture.cs's curve:
#   exposure, contrast round 0.18, Hill's ACES fit; 2 numbers) and "hable" (Hable 2010's filmic
#   curve -- the game's own form -- with Light and Shade's numbers and its own power; 9), both on the
#   scene light in the tonemapper's place; "after" = the hable curve on the game's own
#   tonemapper's picture, in the colour LUT's place.
#   1 the tone on the luminance (Rec. 709), the colour's ratios kept: Nelder-Mead on the sRGB code
#     of the luminance, by bins of the curve's input luminance (1/16 stop) + a grey ladder at 2%.
#   2 + a share of the same curve drawn on each channel (Lush is per channel), fitted with the
#     tone again on every channel's code: ~40,000 pixels + a GAMUT LADDER (12 hues x 3
#     saturations x 6 levels through today's chain, 5%: the frames hold few saturated colours)
#     + the grey ladder.
#   3 + the colour by level: saturation round the luminance (RealSky.Saturate, the hue kept) at six
#     knots of the display luminance (-8 -6 -4 -2.5 -1.25 0 stops), least squares on the colour's
#     ratios weighted by their screen codes.
#   4 + the tint by level: each channel's shift in stops at the same knots, balanced to keep a
#     grey's luminance (as step 7's grade).
#   5 + a channel mixer before the curve (each row summing to 1: a grey kept; 6 numbers), then 3
#     and 4 fitted again.
#   Past 1 a channel is pulled toward white (Picture.Curve's way).
# - Scored on the full chain (step 7 after both), in sRGB codes, per stop and pooled by the sun's
#   height (day >= 8 deg, low -3..8, night < -3), by level and by colour family; beside it the
#   picture a player gets today without Lush (the tonemapper + step 7).
#
# Output (<RealLight bench>\picture\): summary.txt (as printed), stops.tsv, levels.tsv,
# families.tsv, greys.tsv, patches.tsv, twins.tsv, params.tsv (the candidate's numbers).

param(
    # Plain captures (Render It!'s LUT row off): names under the capture folder, or paths.
    [string[]]$Captures = @('2026-10-23 00-54-58', '2026-10-23 00-33-31', '2026-10-24 15-08-20'),
    # Their Lush twins taken with the camera untouched, '' where there is none (15-08-20's slid 115 m).
    [string[]]$LushTwins = @('2026-10-23 00-52-53', '2026-10-23 00-31-12', ''),
    [string]$Out = '',
    [string]$LushCrp = "C:\Program Files (x86)\Steam\steamapps\workshop\content\255710\1539181199\Relight2Lush.crp",
    [string]$Dll = '',
    # Step 7's sliders, 1 = 100%; below 0 = the author's from LightAndShade.xml (else 1).
    [double]$ToneStrength = -1,
    [double]$ToneColour = -1,
    # One sample every Sub surface pixels each way (the surface picture is a quarter of the screen).
    [int]$Sub = 2
)

$ErrorActionPreference = 'Stop'
if (-not $Dll) { $Dll = Join-Path $PSScriptRoot "..\RealLight\bin\Debug\LightAndShade.dll" }
if (-not $Out) { $Out = Join-Path $env:LOCALAPPDATA "RealLight bench\picture" }
New-Item -ItemType Directory -Force $Out | Out-Null
$captureRoot = Join-Path $env:LOCALAPPDATA "Colossal Order\Cities_Skylines\RealLight capture"
$inv = [System.Globalization.CultureInfo]::InvariantCulture

if ($ToneStrength -lt 0 -or $ToneColour -lt 0) {
    $xml = Join-Path $env:LOCALAPPDATA "Colossal Order\Cities_Skylines\LightAndShade.xml"
    $s = 1.0; $c = 1.0
    if (Test-Path $xml) {
        $text = Get-Content $xml -Raw
        if ($text -match '<ToneStrength>([\d.]+)</ToneStrength>') { $s = [double]::Parse($Matches[1], $inv) / 100.0 }
        if ($text -match '<ToneColour>([\d.]+)</ToneColour>') { $c = [double]::Parse($Matches[1], $inv) / 100.0 }
        if ($text -match '<Tone>false</Tone>') { $s = 0.0; $c = 0.0 }
    }
    if ($ToneStrength -lt 0) { $ToneStrength = $s }
    if ($ToneColour -lt 0) { $ToneColour = $c }
}

$managed = "C:\Program Files (x86)\Steam\steamapps\common\Cities_Skylines\Cities_Data\Managed"
[void][System.Reflection.Assembly]::LoadFrom("$managed\UnityEngine.dll")
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Dll))
$toneType = $asm.GetType('RealLight.Lighting.Tone', $true)
$gameToneType = $asm.GetType('RealLight.Lighting.GameTonemap', $true)
$rgbType = $asm.GetType('RealLight.Lighting.Rgb', $true)

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

public sealed class BenchStop
{
    public string Capture, Label, Plain, Surface, Twin;
    public double Elevation;
    /// <summary>Step 7's table at this stop's sun height (the mod's Tone.Table).</summary>
    public float[] Tone;
    /// <summary>The plain frame's codes, R G B a sample.</summary>
    public byte[] Codes;
    public int Count, Clipped, Sky;
    /// <summary>The Lush twin against Lush(plain): samples, sum of squared code errors (RGB), sum of the luminance's error, of its size.</summary>
    public double TwinN, TwinSq, TwinLum, TwinAbs;

    public string Band
    {
        get { return Elevation >= 8.0 ? "day" : (Elevation >= -3.0 ? "low" : "night"); }
    }
}

public sealed class Look
{
    public string Form;
    public double[] P;
    public double[] Sat = { 1, 1, 1, 1, 1, 1 };
    public double[] TintR = new double[6], TintG = new double[6], TintB = new double[6];
    /// <summary>The share of the curve drawn on each channel (0 = on the luminance alone, the colour's ratios kept).</summary>
    public double Mix;
    /// <summary>A channel mixer on the scene light before the curve, row-major, each row summing to 1 (a grey kept); null = none.</summary>
    public double[] M;

    public Look Clone()
    {
        var l = (Look)MemberwiseClone();
        l.P = (double[])P.Clone(); l.Sat = (double[])Sat.Clone();
        l.TintR = (double[])TintR.Clone(); l.TintG = (double[])TintG.Clone(); l.TintB = (double[])TintB.Clone();
        l.M = M == null ? null : (double[])M.Clone();
        return l;
    }
    public double FitRms, Spread, MixRms;
}

public static class PictureBench
{
    public static readonly double[] Knots = { -8.0, -6.0, -4.0, -2.5, -1.25, 0.0 };
    public static readonly string[] HableNames = { "exposure", "A", "B", "C", "D", "E", "F", "W", "power" };

    // ---- the screen ----

    static readonly double[] Dec = BuildDec();

    static double[] BuildDec()
    {
        var t = new double[256];
        for (int i = 0; i < 256; i++)
        {
            double c = i / 255.0;
            t[i] = c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return t;
    }

    /// <summary>Display linear -> sRGB code, 0..255, not rounded.</summary>
    public static double Enc(double lin)
    {
        lin = lin < 0 ? 0 : (lin > 1 ? 1 : lin);
        return 255.0 * (lin <= 0.0031308 ? lin * 12.92 : 1.055 * Math.Pow(lin, 1.0 / 2.4) - 0.055);
    }

    /// <summary>Codes per unit of display linear light here.</summary>
    static double EncSlope(double lin)
    {
        lin = Math.Max(lin, 1e-5);
        return lin <= 0.0031308 ? 255.0 * 12.92 : 255.0 * 1.055 / 2.4 * Math.Pow(lin, 1.0 / 2.4 - 1.0);
    }

    static double Lum(double r, double g, double b) { return 0.2126 * r + 0.7152 * g + 0.0722 * b; }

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

    // ---- the game's tonemapper (GameTonemap.Author), forwards and back ----

    const double GA = 0.63, GB = 0.23, GC = 0.10, GD = 0.70, GE = 0.01, GF = 0.30, GW = 11.2;
    const double GLuminance = 0.36, GBoost = 1.15, GGamma = 2.2;
    static readonly double GExposure = GBoost * (1.03 - 2.0 / (2.0 + Math.Log10(GLuminance + 1.0))) / GLuminance;
    static readonly double GWhite = GameHable(GW);

    static double GameHable(double x) { return (x * (GA * x + GC * GB) + GD * GE) / (x * (GA * x + GB) + GD * GF) - GE / GF; }

    /// <summary>Scene light -> the game's picture, display linear (GameTonemap.Show).</summary>
    public static void Vanilla(double r, double g, double b, double[] o)
    {
        double y = Math.Max(0.3239 * r + 0.6702 * g + 0.1228 * b, 1e-6);
        double t = Math.Pow(Math.Max(0.0, GameHable(y * GExposure) / GWhite), 1.0 / GGamma);
        double k = t / y;
        o[0] = r * k; o[1] = g * k; o[2] = b * k;
    }

    /// <summary>The game's picture (display linear) -> its scene light; false past the curve's top.</summary>
    public static bool Unvanilla(double r, double g, double b, double[] o)
    {
        double t = 0.3239 * r + 0.6702 * g + 0.1228 * b;
        if (t <= 1e-9) { o[0] = 0; o[1] = 0; o[2] = 0; return true; }
        // Hable(x) = v solved: A(1 - u) x^2 + B(C - u) x + D(E - u F) = 0, u = v + E/F
        double u = Math.Pow(t, GGamma) * GWhite + GE / GF;
        double qa = GA * (1.0 - u), qb = GB * (GC - u), qc = GD * (GE - u * GF);
        if (qa <= 1e-9) return false;
        double x = (-qb + Math.Sqrt(Math.Max(0.0, qb * qb - 4.0 * qa * qc))) / (2.0 * qa);
        double k = x / GExposure / t;
        o[0] = r * k; o[1] = g * k; o[2] = b * k;
        return true;
    }

    // ---- Relight2 Lush, as the game draws a LUT (read here, never shipped) ----

    static float[] lut;
    static int lutN;

    public static int LoadLush(string crp)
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
                using (var bm = new Bitmap(ms))
                {
                    int n = bm.Height;
                    lut = new float[n * n * n * 3];
                    for (int g = 0; g < n; g++)
                    for (int bb = 0; bb < n; bb++)
                    for (int r = 0; r < n; r++)
                    {
                        Color c = bm.GetPixel(bb * n + r, g);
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

    public static void Lush(double r, double g, double b, double[] o)
    {
        int n = lutN;
        double fr = Math.Sqrt(Math.Max(0.0, Math.Min(1.0, r))) * (n - 1);
        double fg = Math.Sqrt(Math.Max(0.0, Math.Min(1.0, g))) * (n - 1);
        double fb = Math.Sqrt(Math.Max(0.0, Math.Min(1.0, b))) * (n - 1);
        int ir = Math.Min((int)fr, n - 2), ig = Math.Min((int)fg, n - 2), ib = Math.Min((int)fb, n - 2);
        double dr = fr - ir, dg = fg - ig, db = fb - ib;
        double vr = 0, vg = 0, vb = 0;
        for (int k = 0; k < 8; k++)
        {
            int a = k & 1, c = (k >> 1) & 1, e = (k >> 2) & 1;
            double w = (a == 1 ? dr : 1 - dr) * (c == 1 ? dg : 1 - dg) * (e == 1 ? db : 1 - db);
            int i = ((ir + a) + (ig + c) * n + (ib + e) * n * n) * 3;
            vr += w * lut[i]; vg += w * lut[i + 1]; vb += w * lut[i + 2];
        }
        o[0] = vr * vr; o[1] = vg * vg; o[2] = vb * vb;
    }

    // ---- step 7's tone (Tone.Apply; the table is the mod's) ----

    public static void ToneApply(float[] table, double r, double g, double b, double[] o)
    {
        const int Size = 64; const double From = -12.0, To = 0.0;
        double y = Lum(r, g, b);
        double x = Math.Max(0.0, Math.Min(1.0, (Math.Log(Math.Max(y, 1e-6), 2.0) - From) / (To - From))) * (Size - 1);
        int i = Math.Min((int)Math.Floor(x), Size - 2);
        double f = x - i;
        double sr = table[i * 4] + (table[(i + 1) * 4] - table[i * 4]) * f;
        double sg = table[i * 4 + 1] + (table[(i + 1) * 4 + 1] - table[i * 4 + 1]) * f;
        double sb = table[i * 4 + 2] + (table[(i + 1) * 4 + 2] - table[i * 4 + 2]) * f;
        o[0] = r * Math.Pow(2.0, sr); o[1] = g * Math.Pow(2.0, sg); o[2] = b * Math.Pow(2.0, sb);
    }

    // ---- the candidate: Light and Shade's picture ----

    static double AcesFit(double v) { return (v * (v + 0.0245786) - 0.000090537) / (v * (0.983729 * v + 0.4329510) + 0.238081); }

    static double Hable(double x, double[] p)
    {
        double A = p[1], B = p[2], C = p[3], D = p[4], E = p[5], F = p[6];
        return (x * (A * x + C * B) + D * E) / (x * (A * x + B) + D * F) - E / F;
    }

    static double Clamp01(double v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }

    /// <summary>Scene luminance -> display luminance (linear, 0..1).</summary>
    public static double Curve(Look l, double y)
    {
        double[] p = l.P;
        if (l.Form == "aces")
        {
            double v = p[0] * y;
            v = v > 0 ? 0.18 * Math.Pow(v / 0.18, p[1]) : 0.0;
            return Clamp01(AcesFit(v));
        }
        double h = Hable(p[0] * y, p) / Hable(p[7], p);
        return Clamp01(Math.Pow(Math.Max(0.0, h), 1.0 / p[8]));
    }

    static void HatWeights(double L, out int k0, out double w0, out int k1, out double w1)
    {
        int n = Knots.Length;
        if (L <= Knots[0]) { k0 = 0; k1 = 0; w0 = 1; w1 = 0; return; }
        if (L >= Knots[n - 1]) { k0 = n - 1; k1 = n - 1; w0 = 1; w1 = 0; return; }
        int k = 1;
        while (L > Knots[k]) k++;
        double f = (L - Knots[k - 1]) / (Knots[k] - Knots[k - 1]);
        k0 = k - 1; w0 = 1 - f; k1 = k; w1 = f;
    }

    static double Hat(double[] v, double L)
    {
        int k0, k1; double w0, w1;
        HatWeights(L, out k0, out w0, out k1, out w1);
        return v[k0] * w0 + v[k1] * w1;
    }

    /// <summary>RealSky.Saturate round luminance l.</summary>
    static void Saturate(double[] c, double l, double saturation)
    {
        double limit = double.MaxValue;
        if (c[0] < l) limit = Math.Min(limit, l / (l - c[0]));
        if (c[1] < l) limit = Math.Min(limit, l / (l - c[1]));
        if (c[2] < l) limit = Math.Min(limit, l / (l - c[2]));
        double k = Math.Max(0.0, saturation);
        if (limit <= 1.0) k = Math.Min(k, limit);
        else if (limit < double.MaxValue)
        {
            double knee = 1.0 + 0.75 * (limit - 1.0);
            if (k > knee) { double room = limit - knee; k = knee + room * (1.0 - Math.Exp(-(k - knee) / room)); }
        }
        for (int i = 0; i < 3; i++) c[i] = Math.Max(0.0, l + (c[i] - l) * k);
    }

    /// <summary>
    /// What the curve is given: the scene light, or for the form "after" the game's own tonemapper's
    /// picture of it (Light and Shade's curve then sits where the colour LUT is); then the channel mixer.
    /// </summary>
    static void Input(Look l, double r, double g, double b, double[] c)
    {
        if (l.Form == "after") Vanilla(r, g, b, c);
        else { c[0] = r; c[1] = g; c[2] = b; }
        if (l.M != null)
        {
            double[] m = l.M;
            double mr = Math.Max(0.0, m[0] * c[0] + m[1] * c[1] + m[2] * c[2]);
            double mg = Math.Max(0.0, m[3] * c[0] + m[4] * c[1] + m[5] * c[2]);
            double mb = Math.Max(0.0, m[6] * c[0] + m[7] * c[1] + m[8] * c[2]);
            c[0] = mr; c[1] = mg; c[2] = mb;
        }
    }

    /// <summary>The level (display stops) the colour and the tint are read at, as Apply reads it.</summary>
    static double LevelOf(Look l, double r, double g, double b)
    {
        var c = new double[3];
        Input(l, r, g, b, c);
        return Math.Log(Math.Max(Curve(l, Lum(c[0], c[1], c[2])), 1e-6), 2.0);
    }

    /// <summary>
    /// Scene light -> Light and Shade's picture, display linear; stage 1 the tone on the luminance, 2 + its
    /// share on each channel, 3 + the colour by level, 4 + the tint by level; white = pull past 1
    /// toward white and clamp.
    /// </summary>
    public static void Apply(Look l, int stage, double r, double g, double b, double[] o, bool white)
    {
        var c = new double[3];
        Input(l, r, g, b, c);
        r = c[0]; g = c[1]; b = c[2];
        double y = Lum(r, g, b);
        if (y <= 1e-10) { o[0] = 0; o[1] = 0; o[2] = 0; return; }
        double T = Curve(l, y), k = T / y;
        o[0] = r * k; o[1] = g * k; o[2] = b * k;
        if (stage >= 2 && l.Mix > 0)
        {
            o[0] += (Curve(l, r) - o[0]) * l.Mix;
            o[1] += (Curve(l, g) - o[1]) * l.Mix;
            o[2] += (Curve(l, b) - o[2]) * l.Mix;
        }
        double L = Math.Log(Math.Max(T, 1e-6), 2.0);
        if (stage >= 3) Saturate(o, Lum(o[0], o[1], o[2]), Hat(l.Sat, L));
        if (stage >= 4)
        {
            double tr = Hat(l.TintR, L), tg = Hat(l.TintG, L), tb = Hat(l.TintB, L);
            double bal = Math.Log(0.2126 * Math.Pow(2.0, tr) + 0.7152 * Math.Pow(2.0, tg) + 0.0722 * Math.Pow(2.0, tb), 2.0);
            o[0] *= Math.Pow(2.0, tr - bal); o[1] *= Math.Pow(2.0, tg - bal); o[2] *= Math.Pow(2.0, tb - bal);
        }
        if (!white) return;
        double max = Math.Max(o[0], Math.Max(o[1], o[2])), lo = Lum(o[0], o[1], o[2]);
        if (max > 1.0)
        {
            if (lo >= 1.0) { o[0] = 1; o[1] = 1; o[2] = 1; }
            else
            {
                double t = (1.0 - lo) / (max - lo);
                for (int i = 0; i < 3; i++) o[i] = lo + (o[i] - lo) * t;
            }
        }
        for (int i = 0; i < 3; i++) o[i] = Clamp01(o[i]);
    }

    // ---- the captures ----

    public static void Load(BenchStop s, int sub)
    {
        int sw, sh, sstride, fw, fh, fstride;
        byte[] surf = Pixels(s.Surface, out sw, out sh, out sstride);
        byte[] px = Pixels(s.Plain, out fw, out fh, out fstride);
        int scale = fw / sw;
        byte[] tw = null;
        int tstride = 0;
        if (s.Twin != null)
        {
            int tW, tH;
            tw = Pixels(s.Twin, out tW, out tH, out tstride);
            if (tW != fw || tH != fh) throw new Exception("the Lush twin differs in size: " + s.Twin);
        }

        var sky = new bool[sw * sh];
        for (int y = 0; y < sh; y++)
        for (int x = 0; x < sw; x++)
        {
            int q = y * sstride + x * 4;
            double nx = surf[q + 2] / 255.0 * 2 - 1, ny = surf[q + 1] / 255.0 * 2 - 1, nz = surf[q] / 255.0 * 2 - 1;
            sky[y * sw + x] = Math.Sqrt(nx * nx + ny * ny + nz * nz) <= 0.8;
        }

        var codes = new List<byte>();
        var v = new double[3]; var t = new double[3];
        for (int y = 1; y < sh - 1; y += sub)
        for (int x = 1; x < sw - 1; x += sub)
        {
            bool edge = false;
            for (int j = -1; j <= 1 && !edge; j++)
            for (int i = -1; i <= 1; i++)
            {
                if (sky[(y + j) * sw + x + i]) { edge = true; break; }
            }
            if (edge) { s.Sky++; continue; }

            int fx = x * scale + scale / 2, fy = y * scale + scale / 2;
            int qf = fy * fstride + fx * 4;
            byte B = px[qf], G = px[qf + 1], R = px[qf + 2];
            if (R >= 250 || G >= 250 || B >= 250) { s.Clipped++; continue; }
            codes.Add(R); codes.Add(G); codes.Add(B);

            if (tw != null)
            {
                Lush(Dec[R], Dec[G], Dec[B], t);
                int qt = fy * tstride + fx * 4;
                double dr = Enc(t[0]) - tw[qt + 2], dg = Enc(t[1]) - tw[qt + 1], db = Enc(t[2]) - tw[qt];
                double dl = Enc(Lum(t[0], t[1], t[2])) - Enc(Lum(Dec[tw[qt + 2]], Dec[tw[qt + 1]], Dec[tw[qt]]));
                s.TwinN++; s.TwinSq += dr * dr + dg * dg + db * db; s.TwinLum += dl; s.TwinAbs += Math.Abs(dl);
            }
        }
        s.Codes = codes.ToArray();
        s.Count = s.Codes.Length / 3;
    }

    public static void LoadAll(BenchStop[] stops, int sub)
    {
        var po = new ParallelOptions { MaxDegreeOfParallelism = 4 };
        Parallel.For(0, stops.Length, po, i => Load(stops[i], sub));
    }

    // ---- fitting ----

    static double[] NelderMead(Func<double[], double> f, double[] x0, double step, int iterations)
    {
        int n = x0.Length;
        var pts = new double[n + 1][];
        var val = new double[n + 1];
        pts[0] = (double[])x0.Clone(); val[0] = f(pts[0]);
        for (int i = 0; i < n; i++)
        {
            var p = (double[])x0.Clone(); p[i] += step; pts[i + 1] = p; val[i + 1] = f(p);
        }
        for (int it = 0; it < iterations; it++)
        {
            Array.Sort(val, pts);
            var c = new double[n];
            for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) c[j] += pts[i][j] / n;
            var worst = pts[n];
            var xr = new double[n];
            for (int j = 0; j < n; j++) xr[j] = c[j] + (c[j] - worst[j]);
            double fr = f(xr);
            if (fr < val[0])
            {
                var xe = new double[n];
                for (int j = 0; j < n; j++) xe[j] = c[j] + 2.0 * (c[j] - worst[j]);
                double fe = f(xe);
                if (fe < fr) { pts[n] = xe; val[n] = fe; } else { pts[n] = xr; val[n] = fr; }
            }
            else if (fr < val[n - 1]) { pts[n] = xr; val[n] = fr; }
            else
            {
                var xc = new double[n];
                bool outside = fr < val[n];
                for (int j = 0; j < n; j++) xc[j] = outside ? c[j] + 0.5 * (xr[j] - c[j]) : c[j] + 0.5 * (worst[j] - c[j]);
                double fc = f(xc);
                if (fc < Math.Min(fr, val[n])) { pts[n] = xc; val[n] = fc; }
                else
                {
                    for (int i = 1; i <= n; i++)
                    {
                        for (int j = 0; j < n; j++) pts[i][j] = pts[0][j] + 0.5 * (pts[i][j] - pts[0][j]);
                        val[i] = f(pts[i]);
                    }
                }
            }
        }
        Array.Sort(val, pts);
        return pts[0];
    }

    const double BinFrom = -16.0, BinStep = 1.0 / 16.0;
    const int Bins = 384;
    static double[] binW, binY, binC, binC2;
    static double ladderTotal;
    static double[] ladderY, ladderV, ladderC;

    /// <summary>
    /// The tone's data: today's Lush frame's luminance code by the bin of the curve's input luminance
    /// (the scene's, or for "after" the game's picture's), + the grey ladder.
    /// </summary>
    static void BinTone(BenchStop[] stops, string form)
    {
        binW = new double[Bins]; binY = new double[Bins]; binC = new double[Bins]; binC2 = new double[Bins];
        var v = new double[3]; var s = new double[3]; var t = new double[3];
        double total = 0;
        foreach (var st in stops)
        {
            for (int i = 0; i < st.Count; i++)
            {
                v[0] = Dec[st.Codes[i * 3]]; v[1] = Dec[st.Codes[i * 3 + 1]]; v[2] = Dec[st.Codes[i * 3 + 2]];
                if (!Unvanilla(v[0], v[1], v[2], s)) continue;
                double ys = form == "after" ? Lum(v[0], v[1], v[2]) : Lum(s[0], s[1], s[2]);
                Lush(v[0], v[1], v[2], t);
                double c = Enc(Lum(t[0], t[1], t[2]));
                int b = (int)Math.Floor((Math.Log(Math.Max(ys, 1e-9), 2.0) - BinFrom) / BinStep);
                b = Math.Max(0, Math.Min(Bins - 1, b));
                binW[b] += 1; binY[b] += ys; binC[b] += c; binC2[b] += c * c; total += 1;
            }
        }
        for (int b = 0; b < Bins; b++)
        {
            if (binW[b] > 0) { binY[b] /= binW[b]; binC[b] /= binW[b]; binC2[b] = binC2[b] / binW[b] - binC[b] * binC[b]; }
        }
        int n = 69;
        ladderY = new double[n]; ladderV = new double[n]; ladderC = new double[n];
        for (int i = 0; i < n; i++)
        {
            double g = Math.Pow(2.0, -12.0 + 0.25 * i);
            Vanilla(g, g, g, v); Lush(v[0], v[1], v[2], t);
            ladderY[i] = g; ladderV[i] = Lum(v[0], v[1], v[2]); ladderC[i] = Enc(Lum(t[0], t[1], t[2]));
        }
        ladderTotal = 0.02 * total;
    }

    static double ToneCost(Look l)
    {
        double sum = 0, w = 0;
        for (int b = 0; b < Bins; b++)
        {
            if (binW[b] <= 0) continue;
            double d = Enc(Curve(l, binY[b])) - binC[b];
            sum += binW[b] * d * d; w += binW[b];
        }
        double bad;
        Ladder(l, ref sum, ref w, ladderTotal, out bad);
        return sum / w + 1e4 * bad;
    }

    /// <summary>The grey ladder's share of a cost (its weight in all), and how often the curve falls back.</summary>
    static void Ladder(Look l, ref double sum, ref double w, double weight, out double bad)
    {
        double lw = weight / ladderY.Length, prev = -1;
        bad = 0;
        for (int i = 0; i < ladderY.Length; i++)
        {
            double y = Curve(l, l.Form == "after" ? ladderV[i] : ladderY[i]), d = Enc(y) - ladderC[i];
            sum += lw * d * d; w += lw;
            if (y < prev - 1e-7) bad++;
            prev = y;
        }
    }

    static double[][] subScene, subTarget;

    /// <summary>About 40,000 pixels spread over every stop: their scene light and today's Lush frame's codes.</summary>
    static void Subsample(BenchStop[] stops)
    {
        if (subScene != null) return;
        long total = stops.Sum(st => (long)st.Count);
        int every = (int)Math.Max(1, total / 40000);
        var scene = new List<double[]>(); var target = new List<double[]>();
        var v = new double[3]; var t = new double[3];
        long k = 0;
        foreach (var st in stops)
        {
            for (int i = 0; i < st.Count; i++, k++)
            {
                if (k % every != 0) continue;
                v[0] = Dec[st.Codes[i * 3]]; v[1] = Dec[st.Codes[i * 3 + 1]]; v[2] = Dec[st.Codes[i * 3 + 2]];
                var s = new double[3];
                if (!Unvanilla(v[0], v[1], v[2], s)) continue;
                Lush(v[0], v[1], v[2], t);
                scene.Add(s); target.Add(new[] { Enc(t[0]), Enc(t[1]), Enc(t[2]) });
            }
        }
        subScene = scene.ToArray(); subTarget = target.ToArray();

        // the gamut ladder: the frames hold few saturated colours, so 12 hues x 3 saturations x 6
        // levels go through today's chain too (weighted in SubCost)
        var gs = new List<double[]>(); var gt = new List<double[]>();
        for (int h = 0; h < 12; h++)
        foreach (double sat in new[] { 0.3, 0.6, 0.9 })
        foreach (double level in new[] { 0.02, 0.06, 0.15, 0.4, 0.9, 2.0 })
        {
            var c = Hsv(h * 30.0, sat);
            double y = Lum(c[0], c[1], c[2]);
            var s = new[] { c[0] * level / y, c[1] * level / y, c[2] * level / y };
            Vanilla(s[0], s[1], s[2], v); Lush(v[0], v[1], v[2], t);
            gs.Add(s); gt.Add(new[] { Enc(t[0]), Enc(t[1]), Enc(t[2]) });
        }
        gamutScene = gs.ToArray(); gamutTarget = gt.ToArray();
    }

    static double[][] gamutScene, gamutTarget;

    /// <summary>A colour of this hue (degrees) and saturation at full value, as linear ratios.</summary>
    static double[] Hsv(double h, double s)
    {
        double c = s, x = c * (1 - Math.Abs((h / 60.0) % 2 - 1)), m = 1 - c;
        double r = 0, g = 0, b = 0;
        if (h < 60) { r = c; g = x; } else if (h < 120) { r = x; g = c; } else if (h < 180) { g = c; b = x; }
        else if (h < 240) { g = x; b = c; } else if (h < 300) { r = x; b = c; } else { r = c; b = x; }
        return new[] { r + m + 1e-3, g + m + 1e-3, b + m + 1e-3 };
    }

    /// <summary>The subsample's mean squared code error (R G B) for a look at a stage, + the grey ladder at 2%.</summary>
    static double SubCost(Look look, int stage)
    {
        var S = subScene; var C = subTarget;
        double sum = 0;
        object gate = new object();
        Parallel.For(0, 8, part =>
        {
            var o = new double[3];
            double local = 0;
            for (int i = part; i < S.Length; i += 8)
            {
                Apply(look, stage, S[i][0], S[i][1], S[i][2], o, true);
                double dr = Enc(o[0]) - C[i][0], dg = Enc(o[1]) - C[i][1], db = Enc(o[2]) - C[i][2];
                local += dr * dr + dg * dg + db * db;
            }
            lock (gate) sum += local;
        });
        double w = 3.0 * S.Length, bad;
        double gw = GamutWeight * w / (3.0 * gamutScene.Length);
        var g = new double[3];
        for (int i = 0; i < gamutScene.Length; i++)
        {
            Apply(look, stage, gamutScene[i][0], gamutScene[i][1], gamutScene[i][2], g, true);
            double dr = Enc(g[0]) - gamutTarget[i][0], dg = Enc(g[1]) - gamutTarget[i][1], db = Enc(g[2]) - gamutTarget[i][2];
            sum += gw * (dr * dr + dg * dg + db * db);
        }
        w += GamutWeight * w;
        Ladder(look, ref sum, ref w, 0.02 * w, out bad);
        double c = sum / w + 1e4 * bad;
        return double.IsNaN(c) || double.IsInfinity(c) ? 1e9 : c;
    }

    /// <summary>The gamut ladder's weight in a subsample cost, as a share of the frames' pixels.</summary>
    public static double GamutWeight = 0.05;

    /// <summary>The gamut ladder alone: rms codes over R G B for a look.</summary>
    public static string GamutRms(Look look, int stage)
    {
        double sum = 0;
        var g = new double[3];
        for (int i = 0; i < gamutScene.Length; i++)
        {
            Apply(look, stage, gamutScene[i][0], gamutScene[i][1], gamutScene[i][2], g, true);
            double dr = Enc(g[0]) - gamutTarget[i][0], dg = Enc(g[1]) - gamutTarget[i][1], db = Enc(g[2]) - gamutTarget[i][2];
            sum += dr * dr + dg * dg + db * db;
        }
        return Math.Sqrt(sum / (3.0 * gamutScene.Length)).ToString("F1", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Stage 2: the tone again with its share on each channel, both at once (Nelder-Mead on every
    /// channel's code: the subsample + the gamut ladder at 5% + the grey ladder at 2%).
    /// </summary>
    public static void FitMix(Look l, BenchStop[] stops)
    {
        Subsample(stops);
        int n = l.P.Length;
        Func<double[], double> cost = z =>
        {
            var p = z.Take(n).Select(q => Math.Exp(q)).ToArray();
            double mix = z[n];
            if (mix < 0 || mix > 1) return 1e9;
            if (l.Form != "aces" && (p[8] < 0.25 || p[8] > 4.0 || Hable(p[7], p) <= 1e-6)) return 1e9;
            return SubCost(new Look { Form = l.Form, P = p, Mix = mix }, 2);
        };

        var z0 = l.P.Select(q => Math.Log(q)).Concat(new[] { 0.5 }).ToArray();
        for (int round = 0; round < 3; round++) z0 = NelderMead(cost, z0, round == 0 ? 0.2 : 0.05, n > 3 ? 1500 : 400);
        l.P = z0.Take(n).Select(q => Math.Exp(q)).ToArray();
        l.Mix = z0[n];
        l.MixRms = Math.Sqrt(cost(z0));
    }

    /// <summary>
    /// Stage 5: the channel mixer (six numbers: each row's two off-diagonal entries, the diagonal
    /// what keeps the row's sum at 1), Nelder-Mead on the subsample with stages 1-4 as they stand.
    /// </summary>
    public static void FitMatrix(Look l, BenchStop[] stops)
    {
        Subsample(stops);
        Func<double[], double[]> matrix = z => new[]
        {
            1 - z[0] - z[1], z[0], z[1],
            z[2], 1 - z[2] - z[3], z[3],
            z[4], z[5], 1 - z[4] - z[5],
        };
        var trial = l.Clone();
        Func<double[], double> cost = z =>
        {
            foreach (double q in z) if (Math.Abs(q) > 0.6) return 1e9;
            var look = trial.Clone();
            look.M = matrix(z);
            return SubCost(look, 4);
        };
        var z0 = new double[6];
        for (int round = 0; round < 3; round++) z0 = NelderMead(cost, z0, round == 0 ? 0.05 : 0.01, 1200);
        l.M = matrix(z0);
    }

    public static string SubRms(Look l, int stage) { Subsample(null); return Math.Sqrt(SubCost(l, stage)).ToString("F2", CultureInfo.InvariantCulture); }

    public static Look FitTone(string form, BenchStop[] stops)
    {
        BinTone(stops, form);
        var l = new Look { Form = form };
        Func<double[], double> cost = z =>
        {
            var p = z.Select(q => Math.Exp(q)).ToArray();
            if (form != "aces" && (p[8] < 0.25 || p[8] > 4.0 || Hable(p[7], p) <= 1e-6)) return 1e9;
            l.P = p;
            double c = ToneCost(l);
            return double.IsNaN(c) || double.IsInfinity(c) ? 1e9 : c;
        };

        var starts = new List<double[]>();
        if (form == "aces")
        {
            starts.Add(new[] { 1.0, 1.2 });
        }
        else
        {
            // the game's own shape and Hable's Uncharted 2 numbers, power 1, exposure scanned
            foreach (var shape in new[] { new[] { 0.63, 0.23, 0.10, 0.70, 0.01, 0.30, 11.2 }, new[] { 0.15, 0.50, 0.10, 0.20, 0.02, 0.30, 11.2 } })
            {
                double best = double.MaxValue, bestE = 1;
                for (double e = 0.05; e < 20; e *= 1.05)
                {
                    var p = new[] { e }.Concat(shape).Concat(new[] { 1.0 }).ToArray();
                    l.P = p;
                    double c = ToneCost(l);
                    if (c < best) { best = c; bestE = e; }
                }
                starts.Add(new[] { bestE }.Concat(shape).Concat(new[] { 1.0 }).ToArray());
            }
        }

        double bestCost = double.MaxValue;
        double[] bestZ = null;
        foreach (var p0 in starts)
        {
            var z = p0.Select(q => Math.Log(q)).ToArray();
            for (int round = 0; round < 4; round++) z = NelderMead(cost, z, round == 0 ? 0.3 : 0.1, 3000);
            double c = cost(z);
            if (c < bestCost) { bestCost = c; bestZ = z; }
        }
        l.P = bestZ.Select(q => Math.Exp(q)).ToArray();

        double sum = 0, w = 0, spread = 0;
        for (int b = 0; b < Bins; b++)
        {
            if (binW[b] <= 0) continue;
            double d = Enc(Curve(l, binY[b])) - binC[b];
            sum += binW[b] * d * d; spread += binW[b] * binC2[b]; w += binW[b];
        }
        l.FitRms = Math.Sqrt(sum / w);
        l.Spread = Math.Sqrt(spread / w);
        return l;
    }

    static double[] Solve(double[,] a, double[] b)
    {
        int n = b.Length;
        var m = (double[,])a.Clone(); var x = (double[])b.Clone();
        for (int i = 0; i < n; i++)
        {
            int piv = i;
            for (int r = i + 1; r < n; r++) if (Math.Abs(m[r, i]) > Math.Abs(m[piv, i])) piv = r;
            if (piv != i)
            {
                for (int c = 0; c < n; c++) { double tmp = m[i, c]; m[i, c] = m[piv, c]; m[piv, c] = tmp; }
                double tb = x[i]; x[i] = x[piv]; x[piv] = tb;
            }
            for (int r = i + 1; r < n; r++)
            {
                double f = m[r, i] / m[i, i];
                for (int c = i; c < n; c++) m[r, c] -= f * m[i, c];
                x[r] -= f * x[i];
            }
        }
        for (int i = n - 1; i >= 0; i--)
        {
            for (int c = i + 1; c < n; c++) x[i] -= m[i, c] * x[c];
            x[i] /= m[i, i];
        }
        return x;
    }

    static void AddHat(double[,] a, double[] b, double L, double w, double x, double y)
    {
        int k0, k1; double w0, w1;
        HatWeights(L, out k0, out w0, out k1, out w1);
        a[k0, k0] += w * x * x * w0 * w0; a[k1, k1] += w * x * x * w1 * w1;
        a[k0, k1] += w * x * x * w0 * w1; a[k1, k0] += w * x * x * w0 * w1;
        b[k0] += w * x * y * w0; b[k1] += w * x * y * w1;
    }

    static double[] Ridge(double[,] a, double[] b, double prior)
    {
        int n = b.Length;
        double trace = 0;
        for (int i = 0; i < n; i++) trace += a[i, i];
        double lambda = 1e-4 * trace / n + 1e-12;
        for (int i = 0; i < n; i++) { a[i, i] += lambda; b[i] += lambda * prior; }
        return Solve(a, b);
    }

    /// <summary>Stage 3: the saturation knots, least squares on the colour's ratios (today's Lush frame's against stage 2's), weighted by their codes.</summary>
    public static void FitColour(Look l, BenchStop[] stops)
    {
        int n = Knots.Length;
        var a = new double[n, n]; var bv = new double[n];
        var v = new double[3]; var s = new double[3]; var t = new double[3]; var o = new double[3];
        foreach (var st in stops)
        {
            for (int i = 0; i < st.Count; i++)
            {
                v[0] = Dec[st.Codes[i * 3]]; v[1] = Dec[st.Codes[i * 3 + 1]]; v[2] = Dec[st.Codes[i * 3 + 2]];
                if (!Unvanilla(v[0], v[1], v[2], s)) continue;
                double ys = Lum(s[0], s[1], s[2]);
                if (ys < 1e-6) continue;
                Lush(v[0], v[1], v[2], t);
                double yt = Lum(t[0], t[1], t[2]);
                if (yt < 1e-5) continue;
                Apply(l, 2, s[0], s[1], s[2], o, false);
                double yo = Lum(o[0], o[1], o[2]);
                if (yo < 1e-6) continue;
                double L = LevelOf(l, s[0], s[1], s[2]);
                for (int c = 0; c < 3; c++)
                {
                    double w = EncSlope(t[c]) * yt;
                    AddHat(a, bv, L, w * w, o[c] / yo - 1.0, t[c] / yt - 1.0);
                }
            }
        }
        l.Sat = Ridge(a, bv, 1.0);
    }

    /// <summary>Stage 4: each channel's shift in stops by level, the luminance's own error taken out.</summary>
    public static void FitTint(Look l, BenchStop[] stops)
    {
        int n = Knots.Length;
        var a = new double[3][,]; var bv = new double[3][];
        for (int c = 0; c < 3; c++) { a[c] = new double[n, n]; bv[c] = new double[n]; }
        var v = new double[3]; var s = new double[3]; var t = new double[3]; var o = new double[3];
        foreach (var st in stops)
        {
            for (int i = 0; i < st.Count; i++)
            {
                v[0] = Dec[st.Codes[i * 3]]; v[1] = Dec[st.Codes[i * 3 + 1]]; v[2] = Dec[st.Codes[i * 3 + 2]];
                if (!Unvanilla(v[0], v[1], v[2], s)) continue;
                double ys = Lum(s[0], s[1], s[2]);
                if (ys < 1e-6) continue;
                Lush(v[0], v[1], v[2], t);
                double yt = Lum(t[0], t[1], t[2]);
                if (yt < 1e-5) continue;
                Apply(l, 3, s[0], s[1], s[2], o, false);
                double yo = Lum(o[0], o[1], o[2]);
                if (yo < 1e-6) continue;
                double L = LevelOf(l, s[0], s[1], s[2]), lum = Math.Log(yt / yo, 2.0);
                for (int c = 0; c < 3; c++)
                {
                    if (t[c] < 1e-5 || o[c] < 1e-5) continue;
                    double d = Math.Max(-2.0, Math.Min(2.0, Math.Log(t[c] / o[c], 2.0) - lum));
                    double w = EncSlope(t[c]) * t[c] * 0.693147;
                    AddHat(a[c], bv[c], L, w * w, 1.0, d);
                }
            }
        }
        l.TintR = Ridge(a[0], bv[0], 0.0);
        l.TintG = Ridge(a[1], bv[1], 0.0);
        l.TintB = Ridge(a[2], bv[2], 0.0);
    }

    // ---- scoring ----

    public sealed class Method
    {
        public string Name;
        public Look Look;
        public int Stage;   // 0 = the game's tonemapper alone (no Lush); -1 = External
        /// <summary>A picture from outside the bench (the mod's own Picture.Apply): scene light in, display linear out.</summary>
        public Action<double, double, double, double[]> External;
    }

    sealed class Acc
    {
        public double N, Sq, Lum, LumSq, R, G, B;
        public void Add(double dr, double dg, double db, double dl)
        {
            N++; Sq += dr * dr + dg * dg + db * db; Lum += dl; LumSq += dl * dl; R += dr; G += dg; B += db;
        }
        public void Add(Acc o) { N += o.N; Sq += o.Sq; Lum += o.Lum; LumSq += o.LumSq; R += o.R; G += o.G; B += o.B; }
        public double Rms { get { return N > 0 ? Math.Sqrt(Sq / (3 * N)) : double.NaN; } }
        public double LumRms { get { return N > 0 ? Math.Sqrt(LumSq / N) : double.NaN; } }
        public double Mean(double v) { return N > 0 ? v / N : double.NaN; }
    }

    static string F(double v, string fmt) { return double.IsNaN(v) ? "-" : v.ToString(fmt, CultureInfo.InvariantCulture); }

    static string Family(double[] s, double ys)
    {
        double mx = Math.Max(s[0], Math.Max(s[1], s[2])), mn = Math.Min(s[0], Math.Min(s[1], s[2]));
        if (mx <= 1.15 * Math.Max(mn, 1e-9)) return "neutral";
        double d = mx - mn, h;
        if (mx == s[0]) h = ((s[1] - s[2]) / d) % 6; else if (mx == s[1]) h = (s[2] - s[0]) / d + 2; else h = (s[0] - s[1]) / d + 4;
        h *= 60; if (h < 0) h += 360;
        return h < 60 || h >= 300 ? "warm" : (h < 180 ? "green" : "blue");
    }

    static double SpreadOf(double[] c)
    {
        double mx = Math.Max(c[0], Math.Max(c[1], c[2])), mn = Math.Max(1e-5, Math.Min(c[0], Math.Min(c[1], c[2])));
        return Math.Log(Math.Max(mx, 1e-5) / mn, 2.0);
    }

    static void Picture(Method m, double[] v, double[] s, double[] o)
    {
        if (m.Stage == 0) { o[0] = v[0]; o[1] = v[1]; o[2] = v[2]; }
        else if (m.Stage < 0) m.External(s[0], s[1], s[2], o);
        else Apply(m.Look, m.Stage, s[0], s[1], s[2], o, true);
    }

    /// <summary>The largest difference, in screen codes, between two methods over random colours (scene light 2^-12..2^5, any hue).</summary>
    public static double Parity(Method a, Method b)
    {
        var rand = new Random(11);
        var v = new double[3]; var s = new double[3]; var oa = new double[3]; var ob = new double[3];
        double worst = 0;
        for (int i = 0; i < 20000; i++)
        {
            double level = Math.Pow(2.0, rand.NextDouble() * 17.0 - 12.0);
            s[0] = level * (0.05 + rand.NextDouble()); s[1] = level * (0.05 + rand.NextDouble()); s[2] = level * (0.05 + rand.NextDouble());
            Vanilla(s[0], s[1], s[2], v);
            Picture(a, v, s, oa); Picture(b, v, s, ob);
            for (int c = 0; c < 3; c++) worst = Math.Max(worst, Math.Abs(Enc(oa[c]) - Enc(ob[c])));
        }
        return worst;
    }

    /// <summary>Every method against today, per stop, by level and by colour family; the tables written to dir.</summary>
    public static string Score(BenchStop[] stops, Method[] methods, int best, string dir)
    {
        int nm = methods.Length;
        string[] bands = { "day", "low", "night" };
        var perStop = new Acc[stops.Length, nm];
        var levels = new Acc[3, 16, nm];
        string[] fams = { "neutral", "warm", "green", "blue" };
        var famAcc = new Acc[3, 4, 3];          // band, family, dark/mid/bright -- the best method only
        var famChroma = new double[3, 4, 3, 3]; // + n, sum of today's spread, sum of the best's

        Parallel.For(0, stops.Length, si =>
        {
            var st = stops[si];
            var acc = new Acc[nm];
            for (int m = 0; m < nm; m++) acc[m] = new Acc();
            var lv = new Acc[16, nm];
            for (int a = 0; a < 16; a++) for (int m = 0; m < nm; m++) lv[a, m] = new Acc();
            var fa = new Acc[4, 3];
            for (int a = 0; a < 4; a++) for (int b = 0; b < 3; b++) fa[a, b] = new Acc();
            var fc = new double[4, 3, 3];
            var v = new double[3]; var s = new double[3]; var t = new double[3]; var today = new double[3];
            var p = new double[3]; var o = new double[3];
            for (int i = 0; i < st.Count; i++)
            {
                v[0] = Dec[st.Codes[i * 3]]; v[1] = Dec[st.Codes[i * 3 + 1]]; v[2] = Dec[st.Codes[i * 3 + 2]];
                if (!Unvanilla(v[0], v[1], v[2], s)) continue;
                Lush(v[0], v[1], v[2], t);
                ToneApply(st.Tone, t[0], t[1], t[2], today);
                double tr = Enc(today[0]), tg = Enc(today[1]), tb = Enc(today[2]), tl = Enc(Lum(today[0], today[1], today[2]));
                // by the plain frame's level, a function of the scene alone (by today's own level the
                // means would lean with Lush's spread)
                double pl = Enc(Lum(v[0], v[1], v[2]));
                int level = Math.Min(15, (int)(pl / 16.0));
                for (int m = 0; m < nm; m++)
                {
                    Picture(methods[m], v, s, p);
                    ToneApply(st.Tone, p[0], p[1], p[2], o);
                    double dr = Enc(o[0]) - tr, dg = Enc(o[1]) - tg, db = Enc(o[2]) - tb, dl = Enc(Lum(o[0], o[1], o[2])) - tl;
                    acc[m].Add(dr, dg, db, dl);
                    lv[level, m].Add(dr, dg, db, dl);
                    if (m == best)
                    {
                        double ys = Lum(s[0], s[1], s[2]);
                        int f = Array.IndexOf(fams, Family(s, ys));
                        int tier = pl < 80 ? 0 : (pl < 150 ? 1 : 2);
                        fa[f, tier].Add(dr, dg, db, dl);
                        double ts = SpreadOf(today);
                        if (ts > 0.1) { fc[f, tier, 0]++; fc[f, tier, 1] += ts; fc[f, tier, 2] += SpreadOf(o); }
                    }
                }
            }
            int band = Array.IndexOf(bands, st.Band);
            lock (perStop)
            {
                for (int m = 0; m < nm; m++)
                {
                    perStop[si, m] = acc[m];
                    for (int a = 0; a < 16; a++)
                    {
                        if (levels[band, a, m] == null) levels[band, a, m] = new Acc();
                        levels[band, a, m].Add(lv[a, m]);
                    }
                }
                for (int a = 0; a < 4; a++)
                for (int b = 0; b < 3; b++)
                {
                    if (famAcc[band, a, b] == null) famAcc[band, a, b] = new Acc();
                    famAcc[band, a, b].Add(fa[a, b]);
                    for (int c = 0; c < 3; c++) famChroma[band, a, b, c] += fc[a, b, c];
                }
            }
        });

        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        var head = "capture\tlabel\tsunElevation\tband\tpixels\tclipped\t" + string.Join("\t", methods.Select(m => m.Name + "_rms\t" + m.Name + "_lum"));
        sb.AppendLine(head);
        for (int si = 0; si < stops.Length; si++)
        {
            var st = stops[si];
            sb.Append(st.Capture + "\t" + st.Label + "\t" + F(st.Elevation, "F2") + "\t" + st.Band + "\t" + st.Count + "\t" + st.Clipped);
            for (int m = 0; m < nm; m++) sb.Append("\t" + F(perStop[si, m].Rms, "F2") + "\t" + F(perStop[si, m].Mean(perStop[si, m].Lum), "F2"));
            sb.AppendLine();
        }
        File.WriteAllText(Path.Combine(dir, "stops.tsv"), sb.ToString());

        sb.Clear();
        sb.AppendLine("band\tplainCodes\tpixels\t" + string.Join("\t", methods.Select(m => m.Name + "_lum\t" + m.Name + "_R\t" + m.Name + "_G\t" + m.Name + "_B")));
        for (int b = 0; b < 3; b++)
        for (int a = 0; a < 16; a++)
        {
            var any = levels[b, a, 0];
            if (any == null || any.N < 200) continue;
            sb.Append(bands[b] + "\t" + (a * 16) + "-" + (a * 16 + 15) + "\t" + any.N);
            for (int m = 0; m < nm; m++)
            {
                var x = levels[b, a, m];
                sb.Append("\t" + F(x.Mean(x.Lum), "F1") + "\t" + F(x.Mean(x.R), "F1") + "\t" + F(x.Mean(x.G), "F1") + "\t" + F(x.Mean(x.B), "F1"));
            }
            sb.AppendLine();
        }
        File.WriteAllText(Path.Combine(dir, "levels.tsv"), sb.ToString());

        sb.Clear();
        sb.AppendLine("band\tfamily\ttier\tpixels\trms\tlum\tR\tG\tB\tcolourful\ttodaySpread\tbestSpread");
        string[] tiers = { "plain<80", "plain80-150", "plain>150" };
        for (int b = 0; b < 3; b++)
        for (int a = 0; a < 4; a++)
        for (int c = 0; c < 3; c++)
        {
            var x = famAcc[b, a, c];
            if (x == null || x.N < 200) continue;
            double n = famChroma[b, a, c, 0];
            sb.AppendLine(bands[b] + "\t" + fams[a] + "\t" + tiers[c] + "\t" + x.N + "\t" + F(x.Rms, "F2") + "\t" + F(x.Mean(x.Lum), "F1") + "\t" + F(x.Mean(x.R), "F1") + "\t" + F(x.Mean(x.G), "F1") + "\t" + F(x.Mean(x.B), "F1") + "\t" + n +
                "\t" + F(n > 0 ? famChroma[b, a, c, 1] / n : double.NaN, "F3") + "\t" + F(n > 0 ? famChroma[b, a, c, 2] / n : double.NaN, "F3"));
        }
        File.WriteAllText(Path.Combine(dir, "families.tsv"), sb.ToString());

        // the summary: pooled by band
        var res = new StringBuilder();
        res.AppendLine("Against today (the tonemapper + Lush + step 7), sRGB codes -- rms over R G B / mean luminance error:");
        res.AppendLine(string.Format("  {0,-14} {1,16} {2,16} {3,16}", "", "day >= 8 deg", "low -3..8", "night < -3"));
        for (int m = 0; m < nm; m++)
        {
            var line = new StringBuilder(string.Format("  {0,-14}", methods[m].Name));
            for (int b = 0; b < 3; b++)
            {
                var x = new Acc();
                for (int si = 0; si < stops.Length; si++) if (stops[si].Band == bands[b]) x.Add(perStop[si, m]);
                line.Append(string.Format(inv, " {0,8:F1} / {1,5:F1}", x.Rms, x.Mean(x.Lum)));
            }
            res.AppendLine(line.ToString());
        }
        return res.ToString();
    }

    // ---- tables of known colours ----

    public static string Greys(Method[] methods, float[] day, float[] night, string path)
    {
        var sb = new StringBuilder();
        sb.AppendLine("scene\t" + string.Join("\t", methods.Select(m => m.Name + "_day")) + "\ttoday_day\t" + string.Join("\t", methods.Select(m => m.Name + "_night")) + "\ttoday_night");
        var v = new double[3]; var t = new double[3]; var o = new double[3]; var p = new double[3];
        var shortSb = new StringBuilder();
        foreach (double g in new[] { 0.002, 0.005, 0.01, 0.02, 0.035, 0.05, 0.075, 0.1, 0.15, 0.2, 0.3, 0.4, 0.6, 0.8, 1.1, 1.5, 2.0, 3.0, 5.0, 8.0 })
        {
            var s = new[] { g, g, g };
            Vanilla(g, g, g, v);
            sb.Append(g.ToString(CultureInfo.InvariantCulture));
            foreach (var tab in new[] { day, night })
            {
                foreach (var m in methods)
                {
                    Picture(m, v, s, p); ToneApply(tab, p[0], p[1], p[2], o);
                    sb.Append("\t" + F(Enc(Lum(o[0], o[1], o[2])), "F0"));
                }
                Lush(v[0], v[1], v[2], t); ToneApply(tab, t[0], t[1], t[2], o);
                sb.Append("\t" + F(Enc(Lum(o[0], o[1], o[2])), "F0"));
            }
            sb.AppendLine();
        }
        File.WriteAllText(path, sb.ToString());
        return sb.ToString();
    }

    static string Hex(double[] c)
    {
        return "#" + string.Concat(c.Select(x => ((int)Math.Round(Enc(x))).ToString("X2")));
    }

    public static string Patches(Method[] methods, float[] day, string path)
    {
        string[] names = { "sunlit brick", "foliage", "sky blue", "pale sky", "warm sand", "shade blue", "skin", "deep red" };
        double[][] cols = {
            new[] { 0.60, 0.30, 0.18 }, new[] { 0.20, 0.32, 0.08 }, new[] { 0.25, 0.45, 0.90 }, new[] { 0.55, 0.68, 0.90 },
            new[] { 0.75, 0.55, 0.35 }, new[] { 0.30, 0.36, 0.50 }, new[] { 0.80, 0.55, 0.42 }, new[] { 0.55, 0.06, 0.05 } };
        var sb = new StringBuilder();
        sb.AppendLine("colour\tsceneY\ttoday\t" + string.Join("\t", methods.Select(m => m.Name)));
        var v = new double[3]; var t = new double[3]; var o = new double[3]; var p = new double[3];
        for (int i = 0; i < names.Length; i++)
        foreach (double lv in new[] { 0.04, 0.15, 0.5, 1.2 })
        {
            double y0 = Lum(cols[i][0], cols[i][1], cols[i][2]);
            var s = new[] { cols[i][0] * lv / y0, cols[i][1] * lv / y0, cols[i][2] * lv / y0 };
            Vanilla(s[0], s[1], s[2], v);
            Lush(v[0], v[1], v[2], t); ToneApply(day, t[0], t[1], t[2], o);
            sb.Append(names[i] + "\t" + lv.ToString(CultureInfo.InvariantCulture) + "\t" + Hex(o));
            foreach (var m in methods) { Picture(m, v, s, p); ToneApply(day, p[0], p[1], p[2], o); sb.Append("\t" + Hex(o)); }
            sb.AppendLine();
        }
        File.WriteAllText(path, sb.ToString());
        return sb.ToString();
    }
}
'@

# ---- the parity checks: the bench's copies against the mod's own code ----
[void][PictureBench]::LoadLush($LushCrp)
$author = $gameToneType.GetProperty('Author').GetValue($null)
$rand = New-Object System.Random 7
$worstShow = 0.0; $worstBack = 0.0
$o = New-Object double[] 3; $back = New-Object double[] 3
for ($i = 0; $i -lt 300; $i++) {
    $r = [math]::Pow(2.0, $rand.NextDouble() * 14.0 - 11.0); $g = $r * (0.3 + 1.4 * $rand.NextDouble()); $b = $r * (0.3 + 1.4 * $rand.NextDouble())
    $mod = $author.Show([Activator]::CreateInstance($rgbType, [object[]]@($r, $g, $b)))
    [PictureBench]::Vanilla($r, $g, $b, $o)
    $worstShow = [math]::Max($worstShow, [math]::Abs($o[0] - $mod.R) / [math]::Max(1e-9, $mod.R))
    if ([PictureBench]::Unvanilla($o[0], $o[1], $o[2], $back)) { $worstBack = [math]::Max($worstBack, [math]::Abs($back[1] - $g) / $g) }
}
$dayTable = $toneType.GetMethod('Table').Invoke($null, [object[]]@([double]51.0, [double]$ToneStrength, [double]$ToneColour))
$nightTable = $toneType.GetMethod('Table').Invoke($null, [object[]]@([double]-8.0, [double]$ToneStrength, [double]$ToneColour))
$worstTone = 0.0
for ($i = 0; $i -lt 300; $i++) {
    $r = [math]::Pow(2.0, $rand.NextDouble() * 12.0 - 12.0); $g = $r * (0.5 + $rand.NextDouble()); $b = $r * (0.5 + $rand.NextDouble())
    $mod = $toneType.GetMethod('Apply').Invoke($null, [object[]]@([Activator]::CreateInstance($rgbType, [object[]]@($r, $g, $b)), $dayTable))
    [PictureBench]::ToneApply($dayTable, $r, $g, $b, $o)
    $worstTone = [math]::Max($worstTone, [math]::Abs($o[2] - $mod.B) / [math]::Max(1e-12, $mod.B))
}
"Parity with the mod: the game's tonemapper {0:E1}, its inverse {1:E1}, step 7's tone {2:E1} (relative, worst of 300)" -f $worstShow, $worstBack, $worstTone
if ($worstShow -gt 1e-9 -or $worstBack -gt 1e-6 -or $worstTone -gt 1e-6) { throw "the bench's copies differ from the mod's code" }
"Step 7: strength {0:P0}, colour {1:P0}" -f $ToneStrength, $ToneColour

# ---- the stops ----
function Resolve-Capture([string]$name) {
    if (-not $name) { return $null }
    if ([System.IO.Path]::IsPathRooted($name)) { return $name.TrimEnd('\') }
    return Join-Path $captureRoot $name
}
function Read-Rows([string]$folder) {
    $lines = Get-Content (Join-Path $folder 'capture.tsv') | Where-Object { $_ -and $_ -notmatch '^#' }
    $head = $lines[0] -split "`t"
    $lines | Select-Object -Skip 1 | ForEach-Object {
        $f = $_ -split "`t"; $row = @{}
        for ($k = 0; $k -lt $head.Count -and $k -lt $f.Count; $k++) { $row[$head[$k]] = $f[$k] }
        $row
    } | Where-Object { $_['shot'] -eq 'a' }
}

$stops = New-Object System.Collections.Generic.List[BenchStop]
for ($c = 0; $c -lt $Captures.Count; $c++) {
    $folder = Resolve-Capture $Captures[$c]
    $twinFolder = if ($c -lt $LushTwins.Count) { Resolve-Capture $LushTwins[$c] } else { $null }
    $twinRows = @{}
    if ($twinFolder) { foreach ($t in Read-Rows $twinFolder) { $twinRows[$t['label']] = $t } }
    foreach ($row in Read-Rows $folder) {
        if (-not $row['surface']) { continue }
        $st = New-Object BenchStop
        $st.Capture = Split-Path -Leaf $folder
        $st.Label = $row['label']
        $st.Elevation = [double]::Parse($row['sunElevation'], $inv)
        $st.Plain = Join-Path $folder $row['before']
        $st.Surface = Join-Path $folder $row['surface']
        if ($twinRows.ContainsKey($st.Label)) { $st.Twin = Join-Path $twinFolder $twinRows[$st.Label]['before'] }
        $st.Tone = $toneType.GetMethod('Table').Invoke($null, [object[]]@([double]$st.Elevation, [double]$ToneStrength, [double]$ToneColour))
        $stops.Add($st)
    }
}
$all = $stops.ToArray()
$t0 = Get-Date
[PictureBench]::LoadAll($all, $Sub)
$samples = ($all | Measure-Object -Property Count -Sum).Sum
"Loaded {0} stops from {1} captures, {2:N0} samples ({3:F0} s)" -f $all.Count, $Captures.Count, $samples, ((Get-Date) - $t0).TotalSeconds

# ---- the Lush twins: the bench's Lush against the game's ----
$tw = New-Object System.Text.StringBuilder
[void]$tw.AppendLine("capture`tlabel`tsunElevation`tsamples`trmsRGB`tmeanLum`tmeanAbsLum")
$twinSummary = @{}
foreach ($st in $all | Where-Object { $_.TwinN -gt 0 }) {
    $rms = [math]::Sqrt($st.TwinSq / (3 * $st.TwinN))
    [void]$tw.AppendLine(("{0}`t{1}`t{2:F2}`t{3}`t{4:F2}`t{5:F2}`t{6:F2}" -f $st.Capture, $st.Label, $st.Elevation, $st.TwinN, $rms, ($st.TwinLum / $st.TwinN), ($st.TwinAbs / $st.TwinN)))
    if (-not $twinSummary.ContainsKey($st.Capture)) { $twinSummary[$st.Capture] = New-Object System.Collections.Generic.List[double] }
    $twinSummary[$st.Capture].Add($st.TwinAbs / $st.TwinN)
}
[System.IO.File]::WriteAllText((Join-Path $Out 'twins.tsv'), $tw.ToString())
foreach ($k in $twinSummary.Keys) {
    $v = $twinSummary[$k] | Sort-Object
    "Lush check on {0}'s twin: mean |luminance error| per stop {1:F1} .. {2:F1} codes (median {3:F1}) -- frames a minute apart, traffic moved" -f $k, $v[0], $v[-1], $v[[int]($v.Count / 2)]
}

# ---- the fits ----
$t0 = Get-Date
$looks = @{}; $lumOnly = @{}; $noMatrix = @{}
$forms = @('aces', 'hable', 'after')
foreach ($form in $forms) {
    $l = [PictureBench]::FitTone($form, $all)
    "Tone '{0}': {1:F2} codes rms on the luminance by bin (a luminance-only curve can't do better than {2:F2}: Lush's spread within a bin)" -f $form, $l.FitRms, $l.Spread
    $one = New-Object Look; $one.Form = $l.Form; $one.P = $l.P.Clone(); $lumOnly[$form] = $one
    [PictureBench]::FitMix($l, $all)
    "  with its share on each channel: {0:P0}, {1:F2} codes rms over R G B (Lush's frame, the subsample)" -f $l.Mix, $l.MixRms
    [PictureBench]::FitColour($l, $all)
    [PictureBench]::FitTint($l, $all)
    $noMatrix[$form] = $l.Clone()
    [PictureBench]::FitMatrix($l, $all)
    [PictureBench]::FitColour($l, $all)
    [PictureBench]::FitTint($l, $all)
    "  + colour and tint by level: {0} codes; + the channel mixer: {1} (the subsample + ladders); on the gamut ladder alone {2} / {3}" -f [PictureBench]::SubRms($noMatrix[$form], 4), [PictureBench]::SubRms($l, 4), [PictureBench]::GamutRms($noMatrix[$form], 4), [PictureBench]::GamutRms($l, 4)
    $looks[$form] = $l
}
"Fitted in {0:F0} s" -f ((Get-Date) - $t0).TotalSeconds

function Method([string]$name, $look, [int]$stage) { $m = New-Object 'PictureBench+Method'; $m.Name = $name; $m.Look = $look; $m.Stage = $stage; return $m }
$methods = @((Method 'noLush' $null 0))
foreach ($form in $forms) {
    $methods += (Method "$form-1" $lumOnly[$form] 1)
    $methods += (Method "$form-2" $noMatrix[$form] 2)
    $methods += (Method "$form-4" $noMatrix[$form] 4)
    $methods += (Method "$form-5" $looks[$form] 4)
}
# The mod's own picture (Picture.Apply in the built DLL), if this build has it: scored beside the
# candidates, and its largest difference from this run's hable candidate.
$modApply = $asm.GetType('RealLight.Lighting.Picture', $true).GetMethod('Apply', [Type[]]@([double], [double], [double], [double[]]))
if ($modApply) {
    $mod = Method 'mod' $null -1
    $mod.External = [Delegate]::CreateDelegate([Action[double, double, double, double[]]], $modApply)
    $methods += $mod
    "The mod's Picture against this run's hable candidate: within {0:F2} codes (20,000 random colours)" -f [PictureBench]::Parity($mod, $methods[[array]::IndexOf(@($methods | ForEach-Object { $_.Name }), 'hable-5')])
}
# the tables by level and family: the full "hable" candidate (its toe is the closest at dusk and night)
$best = [array]::IndexOf(@($methods | ForEach-Object { $_.Name }), 'hable-5')
$summary = [PictureBench]::Score($all, $methods, $best, $Out)
$greys = [PictureBench]::Greys($methods, $dayTable, $nightTable, (Join-Path $Out 'greys.tsv'))
[void][PictureBench]::Patches($methods, $dayTable, (Join-Path $Out 'patches.tsv'))

# ---- the candidate's numbers ----
$p = New-Object System.Text.StringBuilder
[void]$p.AppendLine("form`tname`tvalue")
foreach ($form in $forms) {
    $l = $looks[$form]
    $names = if ($form -eq 'aces') { @('exposure', 'contrast') } else { [PictureBench]::HableNames }
    for ($i = 0; $i -lt $l.P.Length; $i++) { [void]$p.AppendLine(("{0}`t{1}`t{2}" -f $form, $names[$i], $l.P[$i].ToString('R', $inv))) }
    [void]$p.AppendLine(("{0}`tperChannel`t{1}" -f $form, $l.Mix.ToString('R', $inv)))
    for ($i = 0; $i -lt 9; $i++) { [void]$p.AppendLine(("{0}`tmixer{1}{2}`t{3}" -f $form, 'RGB'[[int][math]::Floor($i / 3)], 'RGB'[$i % 3], $l.M[$i].ToString('R', $inv))) }
    for ($k = 0; $k -lt 6; $k++) {
        $at = [PictureBench]::Knots[$k].ToString($inv)
        [void]$p.AppendLine(("{0}`tsaturation@{1}`t{2}" -f $form, $at, $l.Sat[$k].ToString('R', $inv)))
        [void]$p.AppendLine(("{0}`ttintR@{1}`t{2}" -f $form, $at, $l.TintR[$k].ToString('R', $inv)))
        [void]$p.AppendLine(("{0}`ttintG@{1}`t{2}" -f $form, $at, $l.TintG[$k].ToString('R', $inv)))
        [void]$p.AppendLine(("{0}`ttintB@{1}`t{2}" -f $form, $at, $l.TintB[$k].ToString('R', $inv)))
    }
}
[System.IO.File]::WriteAllText((Join-Path $Out 'params.tsv'), $p.ToString())

$lines = New-Object System.Collections.Generic.List[string]
$lines.Add(("Picture bench, {0} -- {1} stops, {2:N0} samples; step 7 at {3:P0} / {4:P0}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm'), $all.Count, $samples, $ToneStrength, $ToneColour))
$lines.Add("noLush = the game's tonemapper + step 7 (a player without Lush today); <form>-1 the tone on the luminance alone, -2 + its share on each channel (the tone fitted again with it), -4 + the colour and the tint by level, -5 + the channel mixer (colour and tint fitted again).")
$lines.Add($summary)
foreach ($form in $forms) {
    $l = $looks[$form]
    $lines.Add(("{0}: {1} (luminance alone: {2}); on each channel {3:P0}" -f $form, (($l.P | ForEach-Object { $_.ToString('G4', $inv) }) -join ' '), (($lumOnly[$form].P | ForEach-Object { $_.ToString('G4', $inv) }) -join ' '), $l.Mix))
    $lines.Add(("  saturation at {0} stops: {1}" -f (([PictureBench]::Knots | ForEach-Object { $_.ToString($inv) }) -join '/'), (($l.Sat | ForEach-Object { $_.ToString('F2', $inv) }) -join ' ')))
    $lines.Add(("  mixer rows {0} | {1} | {2}" -f (($l.M[0..2] | ForEach-Object { $_.ToString('F3', $inv) }) -join ' '), (($l.M[3..5] | ForEach-Object { $_.ToString('F3', $inv) }) -join ' '), (($l.M[6..8] | ForEach-Object { $_.ToString('F3', $inv) }) -join ' ')))
    $lines.Add(("  tint R {0} | G {1} | B {2} (stops)" -f (($l.TintR | ForEach-Object { $_.ToString('F3', $inv) }) -join ' '), (($l.TintG | ForEach-Object { $_.ToString('F3', $inv) }) -join ' '), (($l.TintB | ForEach-Object { $_.ToString('F3', $inv) }) -join ' ')))
}
$lines.Add("")
$lines.Add("Greys, scene -> luminance code (day = step 7 at 51 deg, night = none):")
$lines.Add($greys)
$text = $lines -join "`r`n"
[System.IO.File]::WriteAllText((Join-Path $Out 'summary.txt'), $text)
$text
"Tables in $Out"
