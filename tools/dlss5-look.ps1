# What DLSS 5 changes in the author's game, in numbers, from Light and Shade's capture (Ctrl+F10 in a
# city: every hour of Capture\CapturePlan.cs, the same frame without ReShade's effects and with
# them, twice). No game needed:
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\dlss5-look.ps1
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\dlss5-look.ps1 -Folders '<capture folder>', ...
#
# Every capture folder (one press of Ctrl+F10) is one VIEW. For every hour of every view:
# - change      how far DLSS 5's frame is from the game's (rms, sRGB code values 0-255, the
#               frames averaged over Scale x Scale pixels in linear light first);
# - flicker     DLSS 5's frame against its own next one a second later, the scene still: what
#               nothing deterministic can reproduce (half its square is one frame's share);
# - left after a COLOUR GRADE: a 17^3 3D LUT from the game's colours to DLSS 5's, least squares
#               (Richardson iterations over trilinear splats; nodes with no pixels stay identity)
#               -- what a LUT or a tonemapper's curve could do, the same everywhere on screen:
#     this frame      fitted on this very frame (the most any grade could do here);
#     other hours     fitted on the hours either side in this view, never this one (what a grade
#                     that follows the sun would give between the hours it was made at);
#     other views     fitted on this hour in the OTHER views (what it would give in another
#                     part of the city); blank with one view;
#     all day         one grade for every frame of every view;
# - left after the grade AND LOCAL CONTRAST: log luminance scaled by a + sum b_k (L - blur_k(L)),
#               blurs of 4 to 256 px at 4K (seven, doubling) -- unsharp masks at every size,
#               together any round local tone mapping, "clarity" or screen-space darkening of
#               the corners that follows the picture's own brightness;
# - the grade in words: exposure (stops, median), contrast (slope of log luminance), colour
#               (chroma ratio), local contrast (std of L - blur_128), mean shift per channel.
# Shares: 1 - (left^2 - floor^2) / (change^2 - floor^2), squares summed over the frames.
# Writes the report to the console and to <Root>\report.txt.

param(
    [string]$Root = (Join-Path $env:LOCALAPPDATA 'Colossal Order\Cities_Skylines\RealLight capture'),
    [string[]]$Folders = @(),
    # Only these hours, by label ("1230"); with one or two frames the report also maps the
    # leftover over the screen, in numbers.
    [string[]]$Labels = @(),
    # Also write <label>-grade-only.png next to each frame: the game's frame, full size, through the
    # grade fitted on that frame -- the most a colour grade alone could show, to look at in the game's
    # own picture.
    [switch]$Export,
    # The game's frames from ANOTHER capture of the same view and hours (the camera untouched in
    # between, a setting changed -- e.g. Render It!'s ambient occlusion): how close that game
    # frame plus a grade comes to DLSS 5's frame of the first capture.
    [string]$BeforeFrom = '',
    # Instead of the report: ONE grade fitted on every frame loaded (the a shots of -Folders x
    # -Labels), written as a 32^3 lookup table, 1024 x 32 PNG (32 tiles: blue picks the tile, red
    # runs across it, green down -- ReShade LUT.fx's layout), for tools\reshade\RealLight_DLSS5Grade.fx.
    [string]$ExportLut = '',
    [int]$Scale = 4
)

$ErrorActionPreference = 'Stop'

$src = @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

public sealed class Frame
{
    public int W, H;
    public float[] R, G, B;   // sRGB, 0..1
}

public sealed class Shot
{
    public string View, Label, Folder, BeforeFile;
    public double Hour, Sun;
    public Frame Before, After;
    public double Flicker = double.NaN, Still = double.NaN;
}

public sealed class Lut
{
    public readonly int N;
    public readonly float[] R, G, B;

    public Lut(int n)
    {
        N = n;
        R = new float[n * n * n]; G = new float[n * n * n]; B = new float[n * n * n];
        for (int r = 0; r < n; r++)
            for (int g = 0; g < n; g++)
                for (int b = 0; b < n; b++)
                {
                    int i = (r * n + g) * n + b;
                    R[i] = r / (float)(n - 1); G[i] = g / (float)(n - 1); B[i] = b / (float)(n - 1);
                }
    }

    // The eight corners of c's cell and their trilinear weights.
    void Cell(float r, float g, float b, int[] idx, float[] w)
    {
        float s = N - 1;
        float fr = Math.Min(Math.Max(r, 0f), 1f) * s, fg = Math.Min(Math.Max(g, 0f), 1f) * s, fb = Math.Min(Math.Max(b, 0f), 1f) * s;
        int ir = Math.Min((int)fr, N - 2), ig = Math.Min((int)fg, N - 2), ib = Math.Min((int)fb, N - 2);
        float dr = fr - ir, dg = fg - ig, db = fb - ib;
        int k = 0;
        for (int a = 0; a < 2; a++)
            for (int c = 0; c < 2; c++)
                for (int e = 0; e < 2; e++)
                {
                    idx[k] = ((ir + a) * N + (ig + c)) * N + (ib + e);
                    w[k] = (a == 1 ? dr : 1 - dr) * (c == 1 ? dg : 1 - dg) * (e == 1 ? db : 1 - db);
                    k++;
                }
    }

    public Frame Apply(Frame f)
    {
        Frame o = new Frame { W = f.W, H = f.H, R = new float[f.R.Length], G = new float[f.R.Length], B = new float[f.R.Length] };
        int[] idx = new int[8]; float[] w = new float[8];
        for (int p = 0; p < f.R.Length; p++)
        {
            Cell(f.R[p], f.G[p], f.B[p], idx, w);
            float r = 0, g = 0, b = 0;
            for (int k = 0; k < 8; k++) { r += w[k] * R[idx[k]]; g += w[k] * G[idx[k]]; b += w[k] * B[idx[k]]; }
            o.R[p] = r; o.G[p] = g; o.B[p] = b;
        }
        return o;
    }

    // Least squares by Richardson iterations preconditioned with each node's summed weight (stable:
    // that bounds A'A's spectrum), starting from identity; then the nodes no pixel reached take
    // their neighbours' change (diffusion of node - identity), so a colour the fit never saw is
    // graded like the colours around it instead of left as it was.
    public static Lut Fit(IList<Frame> src, IList<Frame> dst, int n, int iterations)
    {
        Lut lut = new Lut(n);
        Lut identity = new Lut(n);
        int m = n * n * n;
        int[] idx = new int[8]; float[] w = new float[8];
        double[] ws = new double[m];
        for (int it = 0; it < iterations; it++)
        {
            double[] ar = new double[m], ag = new double[m], ab = new double[m];
            ws = new double[m];
            for (int f = 0; f < src.Count; f++)
            {
                Frame s = src[f], d = dst[f];
                for (int p = 0; p < s.R.Length; p++)
                {
                    lut.Cell(s.R[p], s.G[p], s.B[p], idx, w);
                    float r = 0, g = 0, b = 0;
                    for (int k = 0; k < 8; k++) { r += w[k] * lut.R[idx[k]]; g += w[k] * lut.G[idx[k]]; b += w[k] * lut.B[idx[k]]; }
                    float er = d.R[p] - r, eg = d.G[p] - g, eb = d.B[p] - b;
                    for (int k = 0; k < 8; k++)
                    {
                        int i = idx[k];
                        ar[i] += w[k] * er; ag[i] += w[k] * eg; ab[i] += w[k] * eb; ws[i] += w[k];
                    }
                }
            }
            for (int i = 0; i < m; i++)
                if (ws[i] > 1e-3)
                {
                    lut.R[i] += (float)(ar[i] / ws[i]); lut.G[i] += (float)(ag[i] / ws[i]); lut.B[i] += (float)(ab[i] / ws[i]);
                }
        }

        bool[] known = new bool[m];
        for (int i = 0; i < m; i++) known[i] = ws[i] > 1e-3;
        for (int pass = 0; pass < 4 * n; pass++)
            for (int r = 0; r < n; r++)
                for (int g = 0; g < n; g++)
                    for (int b = 0; b < n; b++)
                    {
                        int i = (r * n + g) * n + b;
                        if (known[i]) continue;
                        double sr = 0, sg = 0, sb = 0; int c = 0;
                        int[] nb = { r > 0 ? i - n * n : -1, r < n - 1 ? i + n * n : -1, g > 0 ? i - n : -1, g < n - 1 ? i + n : -1, b > 0 ? i - 1 : -1, b < n - 1 ? i + 1 : -1 };
                        foreach (int j in nb)
                        {
                            if (j < 0) continue;
                            sr += lut.R[j] - identity.R[j]; sg += lut.G[j] - identity.G[j]; sb += lut.B[j] - identity.B[j]; c++;
                        }
                        lut.R[i] = identity.R[i] + (float)(sr / c); lut.G[i] = identity.G[i] + (float)(sg / c); lut.B[i] = identity.B[i] + (float)(sb / c);
                    }
        return lut;
    }
}

// Local contrast on log luminance: L' = L_pred + a0 + sum_k (a_k min(0, d_k) + b_k max(0, d_k)),
// d_k = L_src - blur_k(L_src): what is darker than around it and what is brighter, apart -- so a
// change that only darkens (ambient occlusion's kind) is a model too, not only a symmetric clarity.
public sealed class Local
{
    public static readonly int[] Radii = { 1, 2, 4, 8, 16, 32, 64 };   // at Scale 4: 4 .. 256 px of a 4K frame
    public static readonly int Count = 2 * Radii.Length;               // [0, R) darker, [R, 2R) brighter
    public double[] A = new double[Count + 1];

    public static float[][] Features(Frame src)
    {
        float[] l = Look.LogLum(src);
        float[][] d = new float[Count][];
        for (int k = 0; k < Radii.Length; k++)
        {
            float[] b = Look.Blur(l, src.W, src.H, Radii[k]);
            float[] dark = new float[l.Length], bright = new float[l.Length];
            for (int p = 0; p < l.Length; p++)
            {
                float v = l[p] - b[p];
                dark[p] = Math.Min(0f, v); bright[p] = Math.Max(0f, v);
            }
            d[k] = dark; d[Radii.Length + k] = bright;
        }
        return d;
    }

    public static Local Fit(IList<Frame> src, IList<Frame> pred, IList<Frame> dst)
    {
        int n = Count + 1;
        double[,] m = new double[n, n]; double[] v = new double[n];
        double[] x = new double[n];
        for (int f = 0; f < src.Count; f++)
        {
            float[][] d = Features(src[f]);
            float[] lp = Look.LogLum(pred[f]), ld = Look.LogLum(dst[f]);
            for (int p = 0; p < lp.Length; p++)
            {
                double t = ld[p] - lp[p];
                x[0] = 1;
                for (int k = 0; k < Count; k++) x[k + 1] = d[k][p];
                for (int i = 0; i < n; i++) { v[i] += x[i] * t; for (int j = 0; j < n; j++) m[i, j] += x[i] * x[j]; }
            }
        }
        Local loc = new Local();
        loc.A = Look.Solve(m, v);
        return loc;
    }

    // The grade and local contrast fitted together: in turns, the local change on the graded
    // frames, then the grade on the frames with that local change divided out.
    public static Lut FitBoth(IList<Frame> src, IList<Frame> dst, int lutSize, int iterations, int rounds, out Local local)
    {
        Lut lut = Lut.Fit(src, dst, lutSize, iterations);
        local = null;
        for (int round = 0; ; round++)
        {
            List<Frame> pred = new List<Frame>();
            foreach (Frame f in src) pred.Add(lut.Apply(f));
            local = Fit(src, pred, dst);
            if (round == rounds - 1) return lut;

            List<Frame> flat = new List<Frame>();
            for (int f = 0; f < src.Count; f++) flat.Add(local.Remove(src[f], dst[f]));
            lut = Lut.Fit(src, flat, lutSize, iterations);
        }
    }

    // dst with the local change this model predicts from src divided out.
    public Frame Remove(Frame src, Frame dst)
    {
        float[][] d = Features(src);
        Frame o = new Frame { W = dst.W, H = dst.H, R = new float[dst.R.Length], G = new float[dst.R.Length], B = new float[dst.R.Length] };
        for (int p = 0; p < dst.R.Length; p++)
        {
            double e = A[0];
            for (int k = 0; k < Count; k++) e += A[k + 1] * d[k][p];
            double s = Math.Pow(2.0, -Math.Max(-4.0, Math.Min(4.0, e)));
            o.R[p] = (float)Look.Encode(Look.Decode(dst.R[p]) * s);
            o.G[p] = (float)Look.Encode(Look.Decode(dst.G[p]) * s);
            o.B[p] = (float)Look.Encode(Look.Decode(dst.B[p]) * s);
        }
        return o;
    }

    public Frame Apply(Frame src, Frame pred)
    {
        float[][] d = Features(src);
        Frame o = new Frame { W = pred.W, H = pred.H, R = new float[pred.R.Length], G = new float[pred.R.Length], B = new float[pred.R.Length] };
        for (int p = 0; p < pred.R.Length; p++)
        {
            double e = A[0];
            for (int k = 0; k < Count; k++) e += A[k + 1] * d[k][p];
            double s = Math.Pow(2.0, Math.Max(-4.0, Math.Min(4.0, e)));
            o.R[p] = (float)Look.Encode(Look.Decode(pred.R[p]) * s);
            o.G[p] = (float)Look.Encode(Look.Decode(pred.G[p]) * s);
            o.B[p] = (float)Look.Encode(Look.Decode(pred.B[p]) * s);
        }
        return o;
    }
}

public static class Look
{
    static readonly double[] ToLinear = new double[256];

    static Look()
    {
        for (int i = 0; i < 256; i++) ToLinear[i] = Decode(i / 255.0);
    }

    public static double Decode(double c)
    {
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    public static double Encode(double l)
    {
        l = Math.Max(0.0, Math.Min(1.0, l));
        return l <= 0.0031308 ? l * 12.92 : 1.055 * Math.Pow(l, 1 / 2.4) - 0.055;
    }

    // A PNG averaged over scale x scale pixels in linear light, back to sRGB.
    public static Frame Load(string path, int scale)
    {
        using (Bitmap bmp = new Bitmap(path))
        {
            int w = bmp.Width / scale, h = bmp.Height / scale;
            BitmapData data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                Frame f = new Frame { W = w, H = h, R = new float[w * h], G = new float[w * h], B = new float[w * h] };
                byte[] row = new byte[data.Stride];
                double[] ar = new double[w], ag = new double[w], ab = new double[w];
                double n = scale * scale;
                for (int y = 0; y < h * scale; y++)
                {
                    Marshal.Copy(new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride), row, 0, data.Stride);
                    for (int x = 0; x < w * scale; x++)
                    {
                        int c = x / scale;
                        ab[c] += ToLinear[row[3 * x]]; ag[c] += ToLinear[row[3 * x + 1]]; ar[c] += ToLinear[row[3 * x + 2]];
                    }
                    if ((y + 1) % scale == 0)
                    {
                        int o = (y / scale) * w;
                        for (int c = 0; c < w; c++)
                        {
                            f.R[o + c] = (float)Encode(ar[c] / n); f.G[o + c] = (float)Encode(ag[c] / n); f.B[o + c] = (float)Encode(ab[c] / n);
                            ar[c] = ag[c] = ab[c] = 0;
                        }
                    }
                }
                return f;
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }
    }

    // The full-size game frame through a grade, written as a PNG: what the grade alone would show.
    public static void Export(string beforePath, Lut lut, string outPath)
    {
        using (Bitmap bmp = new Bitmap(beforePath))
        using (Bitmap result = new Bitmap(bmp.Width, bmp.Height, PixelFormat.Format24bppRgb))
        {
            Rectangle all = new Rectangle(0, 0, bmp.Width, bmp.Height);
            BitmapData src = bmp.LockBits(all, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            BitmapData dst = result.LockBits(all, ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            try
            {
                Frame row = new Frame { W = bmp.Width, H = 1, R = new float[bmp.Width], G = new float[bmp.Width], B = new float[bmp.Width] };
                byte[] bytes = new byte[src.Stride];
                for (int y = 0; y < bmp.Height; y++)
                {
                    Marshal.Copy(new IntPtr(src.Scan0.ToInt64() + (long)y * src.Stride), bytes, 0, src.Stride);
                    for (int x = 0; x < bmp.Width; x++) { row.B[x] = bytes[3 * x] / 255f; row.G[x] = bytes[3 * x + 1] / 255f; row.R[x] = bytes[3 * x + 2] / 255f; }
                    Frame graded = lut.Apply(row);
                    for (int x = 0; x < bmp.Width; x++)
                    {
                        bytes[3 * x] = ToByte(graded.B[x]); bytes[3 * x + 1] = ToByte(graded.G[x]); bytes[3 * x + 2] = ToByte(graded.R[x]);
                    }
                    Marshal.Copy(bytes, 0, new IntPtr(dst.Scan0.ToInt64() + (long)y * dst.Stride), dst.Stride);
                }
            }
            finally
            {
                bmp.UnlockBits(src);
                result.UnlockBits(dst);
            }
            result.Save(outPath, ImageFormat.Png);
        }
    }

    static byte ToByte(float v) { return (byte)Math.Max(0, Math.Min(255, Math.Round(v * 255))); }

    // One grade over all these frames as a 32^3 table: x = blue x 32 + red, y = green.
    public static void ExportLut(List<Shot> shots, int lutSize, int iterations, string path)
    {
        List<Frame> b = new List<Frame>(), a = new List<Frame>();
        foreach (Shot s in shots) { b.Add(s.Before); a.Add(s.After); }
        Lut lut = Lut.Fit(b, a, lutSize, iterations);

        const int n = 32;
        using (Bitmap bmp = new Bitmap(n * n, n, PixelFormat.Format24bppRgb))
        {
            BitmapData data = bmp.LockBits(new Rectangle(0, 0, n * n, n), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            try
            {
                byte[] bytes = new byte[data.Stride];
                Frame row = new Frame { W = n * n, H = 1, R = new float[n * n], G = new float[n * n], B = new float[n * n] };
                for (int g = 0; g < n; g++)
                {
                    for (int x = 0; x < n * n; x++) { row.R[x] = (x % n) / (float)(n - 1); row.G[x] = g / (float)(n - 1); row.B[x] = (x / n) / (float)(n - 1); }
                    Frame graded = lut.Apply(row);
                    for (int x = 0; x < n * n; x++)
                    {
                        bytes[3 * x] = ToByte(graded.B[x]); bytes[3 * x + 1] = ToByte(graded.G[x]); bytes[3 * x + 2] = ToByte(graded.R[x]);
                    }
                    Marshal.Copy(bytes, 0, new IntPtr(data.Scan0.ToInt64() + (long)g * data.Stride), data.Stride);
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }
            bmp.Save(path, ImageFormat.Png);
        }
    }

    public static double MeanSquare(Frame a, Frame b)
    {
        double s = 0;
        for (int p = 0; p < a.R.Length; p++)
        {
            double r = a.R[p] - b.R[p], g = a.G[p] - b.G[p], bb = a.B[p] - b.B[p];
            s += r * r + g * g + bb * bb;
        }
        return s / (3.0 * a.R.Length) * 255.0 * 255.0;
    }

    public static double Rms(Frame a, Frame b) { return Math.Sqrt(MeanSquare(a, b)); }

    public static float[] LogLum(Frame f)
    {
        float[] l = new float[f.R.Length];
        for (int p = 0; p < l.Length; p++)
        {
            double y = 0.2126 * Decode(f.R[p]) + 0.7152 * Decode(f.G[p]) + 0.0722 * Decode(f.B[p]);
            l[p] = (float)(Math.Log(Math.Max(y, 1e-4)) / Math.Log(2.0));
        }
        return l;
    }

    // Three box passes each way: close to a Gaussian of sigma ~ radius.
    public static float[] Blur(float[] src, int w, int h, int radius)
    {
        float[] a = (float[])src.Clone(), b = new float[src.Length];
        for (int pass = 0; pass < 3; pass++)
        {
            BoxH(a, b, w, h, radius);
            BoxV(b, a, w, h, radius);
        }
        return a;
    }

    static void BoxH(float[] s, float[] d, int w, int h, int r)
    {
        for (int y = 0; y < h; y++)
        {
            int o = y * w;
            double sum = 0; int n = 0;
            for (int x = 0; x <= Math.Min(r, w - 1); x++) { sum += s[o + x]; n++; }
            for (int x = 0; x < w; x++)
            {
                d[o + x] = (float)(sum / n);
                int add = x + r + 1, sub = x - r;
                if (add < w) { sum += s[o + add]; n++; }
                if (sub >= 0) { sum -= s[o + sub]; n--; }
            }
        }
    }

    static void BoxV(float[] s, float[] d, int w, int h, int r)
    {
        for (int x = 0; x < w; x++)
        {
            double sum = 0; int n = 0;
            for (int y = 0; y <= Math.Min(r, h - 1); y++) { sum += s[y * w + x]; n++; }
            for (int y = 0; y < h; y++)
            {
                d[y * w + x] = (float)(sum / n);
                int add = y + r + 1, sub = y - r;
                if (add < h) { sum += s[add * w + x]; n++; }
                if (sub >= 0) { sum -= s[sub * w + x]; n--; }
            }
        }
    }

    public static double[] Solve(double[,] m, double[] v)
    {
        int n = v.Length;
        double[,] a = (double[,])m.Clone(); double[] b = (double[])v.Clone();
        for (int i = 0; i < n; i++) a[i, i] += 1e-9 * (1 + a[i, i]);
        for (int c = 0; c < n; c++)
        {
            int piv = c;
            for (int r = c + 1; r < n; r++) if (Math.Abs(a[r, c]) > Math.Abs(a[piv, c])) piv = r;
            for (int k = 0; k < n; k++) { double t = a[c, k]; a[c, k] = a[piv, k]; a[piv, k] = t; }
            { double t = b[c]; b[c] = b[piv]; b[piv] = t; }
            for (int r = c + 1; r < n; r++)
            {
                double f = a[r, c] / a[c, c];
                for (int k = c; k < n; k++) a[r, k] -= f * a[c, k];
                b[r] -= f * b[c];
            }
        }
        double[] x = new double[n];
        for (int r = n - 1; r >= 0; r--)
        {
            double s = b[r];
            for (int k = r + 1; k < n; k++) s -= a[r, k] * x[k];
            x[r] = s / a[r, r];
        }
        return x;
    }

    // ---- the grade in words --------------------------------------------------------------

    static double Median(List<double> v)
    {
        if (v.Count == 0) return double.NaN;
        v.Sort();
        return v[v.Count / 2];
    }

    public static string Describe(Frame before, Frame after)
    {
        float[] lb = LogLum(before), la = LogLum(after);
        List<double> ratio = new List<double>();
        double sx = 0, sy = 0, sxx = 0, sxy = 0; int n = 0;
        double cb = 0, ca = 0; int nc = 0;
        double dr = 0, dg = 0, db = 0;
        for (int p = 0; p < lb.Length; p++)
        {
            double yb = Math.Pow(2.0, lb[p]);
            if (yb > 0.005 && yb < 0.9)
            {
                if (p % 5 == 0) ratio.Add(la[p] - lb[p]);
                sx += lb[p]; sy += la[p]; sxx += lb[p] * lb[p]; sxy += lb[p] * la[p]; n++;
            }
            double chb = Math.Max(before.R[p], Math.Max(before.G[p], before.B[p])) - Math.Min(before.R[p], Math.Min(before.G[p], before.B[p]));
            if (chb > 0.05)
            {
                cb += chb;
                ca += Math.Max(after.R[p], Math.Max(after.G[p], after.B[p])) - Math.Min(after.R[p], Math.Min(after.G[p], after.B[p]));
                nc++;
            }
            dr += after.R[p] - before.R[p]; dg += after.G[p] - before.G[p]; db += after.B[p] - before.B[p];
        }
        double slope = n > 1 ? (n * sxy - sx * sy) / (n * sxx - sx * sx) : double.NaN;
        float[] hb = Blur(lb, before.W, before.H, Local.Radii[Local.Radii.Length - 1]);
        float[] ha = Blur(la, after.W, after.H, Local.Radii[Local.Radii.Length - 1]);
        double vb = 0, va = 0;
        for (int p = 0; p < lb.Length; p++) { vb += (lb[p] - hb[p]) * (lb[p] - hb[p]); va += (la[p] - ha[p]) * (la[p] - ha[p]); }
        int all = lb.Length;
        return string.Format(CultureInfo.InvariantCulture,
            "exposure {0:+0.00;-0.00} st | contrast x{1:F2} | colour x{2:F2} | local contrast x{3:F2} | mean shift R {4:+0.0;-0.0} G {5:+0.0;-0.0} B {6:+0.0;-0.0}",
            Median(ratio), slope, nc > 0 ? ca / cb : double.NaN, Math.Sqrt(va / Math.Max(vb, 1e-12)),
            dr / all * 255, dg / all * 255, db / all * 255);
    }

    // Where a residual lies: the game's frame by luma band (dark < 0.25 <= mid < 0.6 <= bright, sRGB)
    // and by edges (the top 10% of the log-luminance gradient) against flat ground.
    public static void Where(Frame before, Frame after, Frame pred, double[] ms, double[] count)
    {
        float[] l = LogLum(before);
        int w = before.W, h = before.H;
        float[] grad = new float[l.Length];
        List<float> sample = new List<float>();
        for (int y = 1; y < h - 1; y++)
            for (int x = 1; x < w - 1; x++)
            {
                int p = y * w + x;
                float gx = l[p + 1] - l[p - 1], gy = l[p + w] - l[p - w];
                grad[p] = (float)Math.Sqrt(gx * gx + gy * gy);
                if (p % 7 == 0) sample.Add(grad[p]);
            }
        sample.Sort();
        float edge = sample.Count > 0 ? sample[(int)(sample.Count * 0.9)] : float.MaxValue;
        for (int p = 0; p < l.Length; p++)
        {
            double luma = 0.2126 * before.R[p] + 0.7152 * before.G[p] + 0.0722 * before.B[p];
            int band = luma < 0.25 ? 0 : luma < 0.6 ? 1 : 2;
            int kind = grad[p] >= edge ? 3 : 4;
            double r = after.R[p] - pred.R[p], g = after.G[p] - pred.G[p], b = after.B[p] - pred.B[p];
            double e = (r * r + g * g + b * b) / 3.0 * 255.0 * 255.0;
            ms[band] += e; count[band]++;
            ms[kind] += e; count[kind]++;
        }
    }

    // The screen in 8 x 5 cells: the game's luma there, DLSS 5's change of it, and what is left of
    // that change after the grade and after the grade + local contrast (sRGB code values, signed:
    // + = DLSS 5 brighter than the model).
    public static string Grid(Frame before, Frame after, Frame graded, Frame local)
    {
        const int cols = 8, rows = 5;
        double[,] game = new double[rows, cols], change = new double[rows, cols], g = new double[rows, cols], l = new double[rows, cols];
        int[,] n = new int[rows, cols];
        for (int y = 0; y < before.H; y++)
            for (int x = 0; x < before.W; x++)
            {
                int p = y * before.W + x, r = y * rows / before.H, c = x * cols / before.W;
                double yb = Luma(before, p), ya = Luma(after, p);
                game[r, c] += yb; change[r, c] += ya - yb; g[r, c] += ya - Luma(graded, p); l[r, c] += ya - Luma(local, p); n[r, c]++;
            }
        StringBuilder o = new StringBuilder();
        string[] names = { "the game's luma", "DLSS 5's change", "left after the grade", "left after grade + local" };
        double[][,] tables = { game, change, g, l };
        for (int t = 0; t < 4; t++)
        {
            o.AppendLine("  " + names[t] + " (top row = top of the screen):");
            for (int r = 0; r < rows; r++)
            {
                o.Append("    ");
                for (int c = 0; c < cols; c++)
                    o.Append((tables[t][r, c] / n[r, c] * 255).ToString(t == 0 ? "0" : "+0.0;-0.0", CultureInfo.InvariantCulture).PadLeft(7));
                o.AppendLine();
            }
        }
        return o.ToString();
    }

    static double Luma(Frame f, int p) { return 0.2126 * f.R[p] + 0.7152 * f.G[p] + 0.0722 * f.B[p]; }

    // DEFINITION beyond the grade, by size. (1) Local contrast: the spread of L - blur_r(L) (log2
    // luminance) in the game's frame, the grade-only frame and DLSS 5's. (2) Its sign: the pixels
    // put in tenths by how much darker or brighter than their surroundings they are in the game
    // (L - blur_r), and what DLSS 5 does to each tenth beyond the grade (mean L_after - L_graded,
    // stops). Ambient occlusion darkens the darker-than-around tenths only; clarity / local
    // contrast darkens those AND brightens the brighter-than-around ones.
    public static string Definition(Frame before, Frame graded, Frame after, int scale)
    {
        float[] lb = LogLum(before), lg = LogLum(graded), la = LogLum(after);
        int w = before.W, h = before.H;
        StringBuilder o = new StringBuilder();
        o.AppendLine("  local contrast by size (spread of L - blur, stops): game | grade only | DLSS 5 | DLSS 5 / grade only");
        foreach (int r in Local.Radii)
        {
            float[] bb = Blur(lb, w, h, r), bg = Blur(lg, w, h, r), ba = Blur(la, w, h, r);
            double vb = 0, vg = 0, va = 0;
            for (int p = 0; p < lb.Length; p++)
            {
                vb += (lb[p] - bb[p]) * (lb[p] - bb[p]); vg += (lg[p] - bg[p]) * (lg[p] - bg[p]); va += (la[p] - ba[p]) * (la[p] - ba[p]);
            }
            o.AppendFormat(CultureInfo.InvariantCulture, "    {0,4} px   {1:F3} | {2:F3} | {3:F3} | x{4:F2}\n",
                r * scale, Math.Sqrt(vb / lb.Length), Math.Sqrt(vg / lb.Length), Math.Sqrt(va / lb.Length), Math.Sqrt(va / Math.Max(vg, 1e-12)));
        }

        o.AppendLine("  what DLSS 5 does beyond the grade (stops, mean), by how much darker (left) or brighter (right) than");
        o.AppendLine("  their surroundings the pixels are in the game -- tenths, darkest-relative first:");
        foreach (int r in new[] { 1, 4, 16 })
        {
            float[] bb = Blur(lb, w, h, r);
            int n = lb.Length;
            float[] d = new float[n];
            for (int p = 0; p < n; p++) d[p] = lb[p] - bb[p];
            float[] sorted = (float[])d.Clone();
            Array.Sort(sorted);
            double[] sum = new double[10]; int[] cnt = new int[10];
            double[] cut = new double[9];
            for (int k = 0; k < 9; k++) cut[k] = sorted[(int)((k + 1) * n / 10.0)];
            for (int p = 0; p < n; p++)
            {
                int k = 0;
                while (k < 9 && d[p] > cut[k]) k++;
                sum[k] += la[p] - lg[p]; cnt[k]++;
            }
            o.AppendFormat(CultureInfo.InvariantCulture, "    {0,4} px  ", r * scale);
            for (int k = 0; k < 10; k++)
                o.Append((sum[k] / Math.Max(1, cnt[k])).ToString("+0.00;-0.00", CultureInfo.InvariantCulture).PadLeft(7));
            o.AppendFormat(CultureInfo.InvariantCulture, "   (game: {0:+0.00;-0.00} .. {1:+0.00;-0.00} st from around)\n", sorted[n / 20], sorted[n - n / 20]);
        }
        return o.ToString();
    }

    // A residual's energy by size: fine (under ~4 px at the analysis scale), middle (4..16) and
    // broad (over 16): band-passes of the 3-pass box blur, per channel, added into e[0..2].
    public static void Sizes(Frame after, Frame pred, double[] e)
    {
        float[][] ch = new float[3][];
        for (int c = 0; c < 3; c++) ch[c] = new float[after.R.Length];
        for (int p = 0; p < after.R.Length; p++)
        {
            ch[0][p] = after.R[p] - pred.R[p]; ch[1][p] = after.G[p] - pred.G[p]; ch[2][p] = after.B[p] - pred.B[p];
        }
        foreach (float[] r in ch)
        {
            float[] b4 = Blur(r, after.W, after.H, 4), b16 = Blur(r, after.W, after.H, 16);
            for (int p = 0; p < r.Length; p++)
            {
                double fine = r[p] - b4[p], mid = b4[p] - b16[p], broad = b16[p];
                e[0] += fine * fine; e[1] += mid * mid; e[2] += broad * broad;
            }
        }
    }

    // ---- the report ----------------------------------------------------------------------

    // Mean squares summed per column; a column's share over the frames that have it.
    const int Columns = 7;   // this frame, +local, other hours, +local, other views, +local, all day
    sealed class Sums
    {
        public readonly double[] Left = new double[Columns], Change = new double[Columns], Floor = new double[Columns];
        public readonly int[] N = new int[Columns];
        public int Frames;
        public void Add(double change, double floor, double[] left)
        {
            Frames++;
            for (int k = 0; k < Columns; k++)
                if (!double.IsNaN(left[k])) { Left[k] += left[k]; Change[k] += change; Floor[k] += double.IsNaN(floor) ? 0 : floor; N[k]++; }
        }
        string Share(int k)
        {
            if (N[k] == 0) return "  - ";
            double c = Change[k] - Floor[k], l = Left[k] - Floor[k];
            if (c <= 1e-9) return "  - ";
            return string.Format(CultureInfo.InvariantCulture, "{0,3:F0}%", 100 * Math.Max(0, Math.Min(1, 1 - Math.Max(0, l) / c)));
        }
        public string Line(string name)
        {
            if (Frames == 0) return "";
            return string.Format(CultureInfo.InvariantCulture,
                "{0,-18} {1,3} frames | change {2,5:F1} floor {3,4:F1} | this frame {4} {5} | other hours {6} {7} | other views {8} {9} | all day {10}\n",
                name, Frames, Math.Sqrt(Change[0] / N[0]), Math.Sqrt(Floor[0] / N[0]),
                Share(0), Share(1), Share(2), Share(3), Share(4), Share(5), Share(6));
        }
    }

    // A grade (and local contrast) fitted on these frames, then measured on s.
    static void Elsewhere(Shot s, List<Frame> tb, List<Frame> ta, int lutSize, int iterations, out double grade, out double local)
    {
        grade = local = double.NaN;
        if (tb.Count == 0) return;
        Lut lut = Lut.Fit(tb, ta, lutSize, iterations);
        grade = MeanSquare(s.After, lut.Apply(s.Before));
        Local loc;
        Lut both = Local.FitBoth(tb, ta, lutSize, iterations, Rounds, out loc);
        local = MeanSquare(s.After, loc.Apply(s.Before, both.Apply(s.Before)));
    }

    const int Rounds = 3;

    static string Band(double sun)
    {
        if (double.IsNaN(sun)) return "?";
        if (sun < -6) return "night (sun < -6)";
        if (sun < 0) return "twilight (-6..0)";
        if (sun < 10) return "low sun (0..10)";
        if (sun < 30) return "sun 10..30";
        return "high sun (30+)";
    }

    public static string Analyse(List<Shot> shots, int lutSize, int iterations, int scale, bool export)
    {
        StringBuilder o = new StringBuilder();
        List<Frame> allB = new List<Frame>(), allA = new List<Frame>();
        foreach (Shot s in shots) { allB.Add(s.Before); allA.Add(s.After); }
        Lut day = Lut.Fit(allB, allA, lutSize, iterations);

        Sums total = new Sums();
        Dictionary<string, Sums> bands = new Dictionary<string, Sums>();
        List<string> order = new List<string>();
        double[] whereMs = new double[5], whereN = new double[5];
        double[] sizeChange = new double[3], sizeLeft = new double[3];
        string radii = string.Join(" / ", Array.ConvertAll(Local.Radii, r => (r * scale).ToString(CultureInfo.InvariantCulture))) + " px";

        o.AppendLine("rms in sRGB code values (0-255) | flicker: DLSS 5 against itself a second later | still: the game against itself");
        o.AppendLine("left after a grade fitted on: this frame | the hours either side (this view) | this hour in the other views | every frame;");
        o.AppendLine("each also with local contrast on top (+loc, blurs of " + radii + " at full size)");
        o.AppendLine("view                  hour    sun | change flicker still | this frame +loc | other hours +loc | other views +loc | all day");
        for (int i = 0; i < shots.Count; i++)
        {
            Shot s = shots[i];
            Console.WriteLine("analysing " + s.View + " " + s.Label + " (" + (i + 1) + " of " + shots.Count + ")");
            double change = MeanSquare(s.After, s.Before);
            double floor = double.IsNaN(s.Flicker) ? double.NaN : s.Flicker * s.Flicker / 2;

            Lut self = Lut.Fit(new[] { s.Before }, new[] { s.After }, lutSize, iterations);
            Frame pSelf = self.Apply(s.Before);
            if (export)
            {
                string file = s.Label + "-grade-only.png";
                Export(System.IO.Path.Combine(s.Folder, s.BeforeFile), self, System.IO.Path.Combine(s.Folder, file));
                Console.WriteLine("wrote " + file + ": the game's frame through this frame's grade, full size");
            }
            Local lSelf;
            Lut selfBoth = Local.FitBoth(new[] { s.Before }, new[] { s.After }, lutSize, iterations, Rounds, out lSelf);
            Frame pSelfLocal = lSelf.Apply(s.Before, selfBoth.Apply(s.Before));

            List<Frame> hb = new List<Frame>(), ha = new List<Frame>(), vb = new List<Frame>(), va = new List<Frame>();
            for (int j = 0; j < shots.Count; j++)
            {
                Shot t = shots[j];
                if (j == i) continue;
                if (t.View == s.View && Math.Abs(j - i) == 1) { hb.Add(t.Before); ha.Add(t.After); }
                if (t.View != s.View && t.Label == s.Label) { vb.Add(t.Before); va.Add(t.After); }
            }
            double hours, hoursLocal, views, viewsLocal;
            Elsewhere(s, hb, ha, lutSize, iterations, out hours, out hoursLocal);
            Elsewhere(s, vb, va, lutSize, iterations, out views, out viewsLocal);

            double[] left = {
                MeanSquare(s.After, pSelf), MeanSquare(s.After, pSelfLocal),
                hours, hoursLocal, views, viewsLocal, MeanSquare(s.After, day.Apply(s.Before)) };
            Where(s.Before, s.After, pSelf, whereMs, whereN);
            Sizes(s.After, s.Before, sizeChange);
            Sizes(s.After, pSelf, sizeLeft);

            o.AppendFormat(CultureInfo.InvariantCulture,
                "{0,-20} {1,5:F2} {2,6:F1} | {3,6:F1} {4,6:F1} {5,5:F1} | {6,6:F1} {7,5:F1} | {8,6:F1} {9,5:F1}      | {10,6:F1} {11,5:F1}      | {12,6:F1}\n",
                s.View.Length > 20 ? s.View.Substring(0, 20) : s.View, s.Hour, s.Sun, Math.Sqrt(change), s.Flicker, s.Still,
                Math.Sqrt(left[0]), Math.Sqrt(left[1]), Math.Sqrt(left[2]), Math.Sqrt(left[3]), Math.Sqrt(left[4]), Math.Sqrt(left[5]), Math.Sqrt(left[6]));
            o.AppendFormat(CultureInfo.InvariantCulture, "{0,-34}  {1}\n", "", Describe(s.Before, s.After));
            StringBuilder dark = new StringBuilder(), bright = new StringBuilder();
            for (int k = 0; k < Local.Radii.Length; k++)
            {
                dark.Append(k > 0 ? " " : "").Append(lSelf.A[1 + k].ToString("+0.00;-0.00", CultureInfo.InvariantCulture));
                bright.Append(k > 0 ? " " : "").Append(lSelf.A[1 + Local.Radii.Length + k].ToString("+0.00;-0.00", CultureInfo.InvariantCulture));
            }
            o.AppendFormat(CultureInfo.InvariantCulture, "{0,-34}  local contrast (this frame): {1:+0.00;-0.00} st; x L - blur at {2}, darker than around: {3} | brighter: {4}\n",
                "", lSelf.A[0], radii, dark, bright);
            if (shots.Count <= 2)
            {
                o.Append(Grid(s.Before, s.After, pSelf, pSelfLocal));
                o.Append(Definition(s.Before, pSelf, s.After, scale));
            }

            total.Add(change, floor, left);
            string band = Band(s.Sun);
            if (!bands.ContainsKey(band)) { bands[band] = new Sums(); order.Add(band); }
            bands[band].Add(change, floor, left);
        }

        o.AppendLine();
        o.AppendLine("SUMMARY: the share of DLSS 5's change reproduced (above flicker), by what the grade was fitted on, then with local contrast");
        o.Append(total.Line("every frame"));
        foreach (string b in order) o.Append(bands[b].Line(b));
        o.AppendLine();
        o.AppendLine("where the grade's leftover is (this-frame grade; rms, and the share of the leftover's energy):");
        string[] names = { "dark (luma < 0.25)", "mid (0.25..0.6)", "bright (0.6+)", "edges (top 10%)", "flat (the rest)" };
        double bandsTotal = whereMs[0] + whereMs[1] + whereMs[2];
        for (int k = 0; k < 5; k++)
            o.AppendFormat(CultureInfo.InvariantCulture, "  {0,-20} rms {1,5:F1} | {2,3:F0}% of the pixels, {3,3:F0}% of the leftover\n",
                names[k], whereN[k] > 0 ? Math.Sqrt(whereMs[k] / whereN[k]) : double.NaN,
                100 * whereN[k] / Math.Max(1, whereN[0] + whereN[1] + whereN[2]), 100 * whereMs[k] / Math.Max(1e-12, bandsTotal));

        o.AppendLine();
        o.AppendLine("by size (energy shares; full-size pixels): DLSS 5's whole change | what the this-frame grade leaves");
        string[] sizes = { "fine (under ~" + 4 * scale + " px)", "middle (" + 4 * scale + ".." + 16 * scale + " px)", "broad (over " + 16 * scale + " px)" };
        double tc = sizeChange[0] + sizeChange[1] + sizeChange[2], tl = sizeLeft[0] + sizeLeft[1] + sizeLeft[2];
        for (int k = 0; k < 3; k++)
            o.AppendFormat(CultureInfo.InvariantCulture, "  {0,-24} {1,3:F0}% | {2,3:F0}%  (of the whole change: {3,3:F0}%)\n",
                sizes[k], 100 * sizeChange[k] / Math.Max(1e-12, tc), 100 * sizeLeft[k] / Math.Max(1e-12, tl), 100 * sizeLeft[k] / Math.Max(1e-12, tc));
        return o.ToString();
    }
}
'@

Add-Type -TypeDefinition $src -ReferencedAssemblies System.Drawing -Language CSharp

if ($Folders.Count -eq 0) {
    if (-not (Test-Path -LiteralPath $Root)) { throw "no capture yet: '$Root' does not exist (Ctrl+F10 in a city first)" }
    $Folders = @(Get-ChildItem -LiteralPath $Root -Directory | Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'capture.tsv') } |
                 Sort-Object Name | ForEach-Object { $_.FullName })
}
if ($Folders.Count -eq 0) { throw "no capture folder with a capture.tsv under '$Root'" }

$shots = New-Object 'System.Collections.Generic.List[Shot]'
$sw = [Diagnostics.Stopwatch]::StartNew()
$otherBefore = @{}
if ($BeforeFrom) {
    Get-Content -LiteralPath (Join-Path $BeforeFrom 'capture.tsv') | Where-Object { $_ -and -not $_.StartsWith('#') } |
        ConvertFrom-Csv -Delimiter "`t" | ForEach-Object { $otherBefore["$($_.label)-$($_.shot)"] = Join-Path $BeforeFrom $_.before }
}
function BeforeOf($folder, $row) {
    if ($BeforeFrom) {
        $key = "$($row.label)-$($row.shot)"
        if (-not $otherBefore.ContainsKey($key)) { throw "no $key in '$BeforeFrom'" }
        return $otherBefore[$key]
    }
    return Join-Path $folder $row.before
}
foreach ($folder in $Folders) {
    $view = Split-Path $folder -Leaf
    $rows = Get-Content -LiteralPath (Join-Path $folder 'capture.tsv') | Where-Object { $_ -and -not $_.StartsWith('#') } |
            ConvertFrom-Csv -Delimiter "`t"
    foreach ($group in ($rows | Group-Object label)) {
        if ($Labels.Count -gt 0 -and $Labels -notcontains $group.Name) { continue }
        $a = $group.Group | Where-Object shot -eq 'a' | Select-Object -First 1
        $b = $group.Group | Where-Object shot -eq 'b' | Select-Object -First 1
        if (-not $a) { continue }
        $s = New-Object Shot
        $s.View = $view; $s.Label = $a.label; $s.Folder = $folder; $s.BeforeFile = (BeforeOf $folder $a)
        $s.Hour = [double]::Parse($a.hour, [Globalization.CultureInfo]::InvariantCulture)
        $s.Sun = [double]::Parse($a.sunElevation, [Globalization.CultureInfo]::InvariantCulture)
        $s.Before = [Look]::Load((BeforeOf $folder $a), $Scale)
        $s.After = [Look]::Load((Join-Path $folder $a.after), $Scale)
        if ($b -and -not $ExportLut) {
            $bAfter = [Look]::Load((Join-Path $folder $b.after), $Scale)
            $bBefore = [Look]::Load((BeforeOf $folder $b), $Scale)
            $s.Flicker = [Look]::Rms($s.After, $bAfter)
            $s.Still = [Look]::Rms($s.Before, $bBefore)
        }
        $shots.Add($s)
        Write-Host ("loaded {0} {1} ({2:F1} s)" -f $view, $s.Label, $sw.Elapsed.TotalSeconds)
    }
}

if ($ExportLut) {
    [Look]::ExportLut($shots, 17, 10, $ExportLut)
    Write-Host ("wrote {0}: one grade over {1} frames ({2:F1} s)" -f $ExportLut, $shots.Count, $sw.Elapsed.TotalSeconds)
    return
}

$views = ($Folders | ForEach-Object { "  " + $_ }) -join "`n"
$report = "DLSS 5 against the game, " + $shots.Count + " frames from " + $Folders.Count + " view(s), at 1/" + $Scale + " resolution`n" +
          $views + "`n`n" + [Look]::Analyse($shots, 17, 10, $Scale, [bool]$Export)
Write-Host ""
Write-Host $report
$out = Join-Path $Root 'report.txt'
if (Test-Path -LiteralPath $Root) { [IO.File]::WriteAllText($out, $report); Write-Host "report: $out" }
Write-Host ("{0:F1} s" -f $sw.Elapsed.TotalSeconds)
