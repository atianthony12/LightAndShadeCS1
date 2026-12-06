using System;
using System.Collections.Generic;

namespace RealLight.Lighting
{
    /// <summary>
    /// PURE. Light and Shade's picture (step 9 of the overhaul, 2026-10-24): how the frame's light becomes
    /// the screen's, in the game's own tonemapper's place (<see cref="CameraTakeover"/>), the colour
    /// LUT off -- the look the author had with Relight2 Lush, with no LUT. The shader (RealLight/Camera)
    /// does the same per pixel (tools\test-picture-shader.ps1 checks they agree).
    /// </summary>
    /// <remarks>
    /// THE LOOK, MEASURED (tools\picture-bench.ps1, 2026-10-24): the author's picture was the game's
    /// Filmic tonemapper (flat: its 1/2.2 power sits inside the linear chain, black lifted to 41/255),
    /// then Relight2 Lush (a per-channel S-curve: the contrast, the rich darks, the bleached and
    /// yellower highlights), then step 7's tone. That chain, worked out exactly on 4.25 million pixels
    /// of three plain captures turned back into scene light, is the target; the numbers below are Light and
    /// Shade's own, fitted to it -- nothing of Lush's table is in them or shipped. They land within
    /// 5.6 / 4.5 / 3.1 codes (rms over R G B; by day, at dusk, at night) of it, where the game's
    /// tonemapper without Lush is 32-35 off.
    ///
    /// Per pixel, in linear light (step 7's tone comes after, as it came after Lush):
    /// 1 a channel mixer, each row summing to 1 (a grey stays grey): warm colours a little toward
    ///   yellow and green ones a little toward grey, as Lush's per-channel curve takes them;
    /// 2 the curve: Hable's filmic form (John Hable, "Uncharted 2: HDR Lighting", GDC 2010 -- the
    ///   form of the game's own tonemapper) with Light and Shade's numbers, its white point at infinity
    ///   (it rolls off and never clips, so sunlit walls keep their detail) and a power of its own;
    ///   drawn on the luminance with the colour's ratios kept, and <see cref="PerChannel"/> of it on
    ///   each channel, as Lush works;
    /// 3 the colour by level: saturation round the luminance (<see cref="RealSky.Saturate"/>, the hue
    ///   kept) at six levels of the screen's luminance (<see cref="Knots"/>) -- a touch less in the
    ///   darks, two thirds of it at white;
    /// 4 the tint by level: each channel's shift in stops at the same levels, balanced to keep a
    ///   grey's luminance (warm darks, as Lush's);
    /// 5 past 1 a channel is pulled toward white, the luminance kept, and clamped.
    /// The exposure is in the curve: the game's scene as the captures' Render It! profile ('REAL
    /// Light') lit it. Owning it is the independence plan's step 2.
    ///
    /// Left as the bench found it: blue midtones (water, the far haze) stay bluer than Lush bleached
    /// them (about +16 codes of blue); greens in the midtones a little brighter; saturated reds,
    /// rare on the screen, are not where Lush put them.
    ///
    /// THE 10-02 PICTURE this replaces (ACES with a contrast of 1.23, white balance, an eye that
    /// opened in the dark) is in git history up to cf4d4cb.
    /// </remarks>
    public static class Picture
    {
        /// <summary>
        /// The curve on a luminance y: ((y^2 + Num1 y + Num0) / (y^2 + Den1 y + Den0) - t) / (1 - t),
        /// t = Num0 / Den0, to the power 1 / <see cref="Power"/> -- Hable's form with A = 1 (the
        /// exposure folded in) and W at infinity.
        /// </summary>
        public const double Num1 = 0.0610732029, Num0 = 1.32810596e-5, Den1 = 0.109503961, Den0 = 0.151120525;

        public const double Power = 0.721455457;

        /// <summary>The share of the curve drawn on each channel, the rest on the luminance (the colour's ratios kept).</summary>
        public const double PerChannel = 0.518015227;

        /// <summary>The channel mixer before the curve, row-major on linear RGB; each row sums to 1.</summary>
        public static readonly double[] Mixer =
        {
            1.18838958, -0.184942222, -0.00344736118,
            0.151428411, 0.840814299, 0.00775728949,
            -0.0312232619, 0.0309791089, 1.00024415,
        };

        /// <summary>The levels (stops of the screen's luminance after the curve) the colour and the tint are set at; held past either end.</summary>
        public static readonly double[] Knots = { -8.0, -6.0, -4.0, -2.5, -1.25, 0.0 };

        /// <summary>The saturation at each knot (1 = the curve's own).</summary>
        public static readonly double[] Saturation = { 0.92486618, 0.958132587, 0.961154436, 0.929942462, 0.879786278, 0.667170802 };

        /// <summary>Each channel's shift in stops at each knot, before the balance that keeps a grey's luminance.</summary>
        public static readonly double[] TintR = { 0.196531235, 0.0841083958, 0.103373695, 0.0453081108, -0.0294963451, -0.0297758768 };
        public static readonly double[] TintG = { -0.0532741176, -0.023697226, -0.0318216111, -0.0109643799, 0.0136567857, 0.0092996784 };
        public static readonly double[] TintB = { -0.10892445, -0.0629511678, -0.0520900333, -0.0414323973, -0.00783747237, 0.00411717445 };

        private static readonly double Toe = Num0 / Den0;

        /// <summary>The curve: a scene luminance (linear, after the mixer) -> the screen's (display linear, 0..1).</summary>
        public static double Curve(double y)
        {
            if (y <= 0.0)
                return 0.0;

            double h = ((y * y + Num1 * y + Num0) / (y * y + Den1 * y + Den0) - Toe) / (1.0 - Toe);
            return Math.Max(0.0, Math.Min(1.0, Math.Pow(Math.Max(0.0, h), 1.0 / Power)));
        }

        /// <summary>A knot table at a level (stops), straight between the knots and held past either end.</summary>
        public static double AtLevel(double[] values, double stops)
        {
            if (stops <= Knots[0])
                return values[0];

            for (int k = 1; k < Knots.Length; k++)
            {
                if (stops <= Knots[k])
                    return values[k - 1] + (values[k] - values[k - 1]) * (stops - Knots[k - 1]) / (Knots[k] - Knots[k - 1]);
            }

            return values[values.Length - 1];
        }

        /// <summary>One colour through the picture: scene linear in (r, g, b), display linear out (o, 0..1).</summary>
        public static void Apply(double r, double g, double b, double[] o)
        {
            double[] m = Mixer;
            double mr = Math.Max(0.0, m[0] * r + m[1] * g + m[2] * b);
            double mg = Math.Max(0.0, m[3] * r + m[4] * g + m[5] * b);
            double mb = Math.Max(0.0, m[6] * r + m[7] * g + m[8] * b);

            double y = 0.2126 * mr + 0.7152 * mg + 0.0722 * mb;
            if (y <= 1e-10)
            {
                o[0] = 0.0; o[1] = 0.0; o[2] = 0.0;
                return;
            }

            double shown = Curve(y), k = shown / y;
            var c = new Rgb(mr * k, mg * k, mb * k);
            c = new Rgb(
                c.R + (Curve(mr) - c.R) * PerChannel,
                c.G + (Curve(mg) - c.G) * PerChannel,
                c.B + (Curve(mb) - c.B) * PerChannel);

            double level = Math.Log(Math.Max(shown, 1e-6), 2.0);
            c = RealSky.Saturate(c, AtLevel(Saturation, level));

            double tr = AtLevel(TintR, level), tg = AtLevel(TintG, level), tb = AtLevel(TintB, level);
            double balance = Math.Log(0.2126 * Math.Pow(2.0, tr) + 0.7152 * Math.Pow(2.0, tg) + 0.0722 * Math.Pow(2.0, tb), 2.0);
            c = new Rgb(c.R * Math.Pow(2.0, tr - balance), c.G * Math.Pow(2.0, tg - balance), c.B * Math.Pow(2.0, tb - balance));

            double top = Math.Max(c.R, Math.Max(c.G, c.B)), l = c.Luminance;
            if (top > 1.0)
            {
                if (l >= 1.0)
                {
                    c = new Rgb(1.0, 1.0, 1.0);
                }
                else
                {
                    double t = (1.0 - l) / (top - l);
                    c = new Rgb(l + (c.R - l) * t, l + (c.G - l) * t, l + (c.B - l) * t);
                }
            }

            o[0] = Clamp01(c.R);
            o[1] = Clamp01(c.G);
            o[2] = Clamp01(c.B);
        }

        /// <summary>One colour through the picture: scene linear in, display linear out (0..1).</summary>
        public static Rgb Apply(Rgb scene)
        {
            var o = new double[3];
            Apply(scene.R, scene.G, scene.B, o);
            return new Rgb(o[0], o[1], o[2]);
        }

        /// <summary>
        /// COLOURED LIGHTS (2026-11-03): the purity (1 - min / max) over which an emitter's colour counts
        /// as a light's own, eased in between: a red tail light (1, 0.05, 0.02) is 0.98, a sodium lamp's
        /// orange about 0.97, a green signal 0.95; a warm window (1, 0.7, 0.4) is 0.6 and the deep blue of
        /// the sky in glass or water at most about 0.9 -- left to the picture (the curve on the
        /// brightest channel lifts a deep blue: (31, 75, 163) -> (60, 105, 185)).
        /// </summary>
        public const double LightPurityFrom = 0.88, LightPurityTo = 0.97;

        /// <summary>
        /// A light's own colour as the screen shows it: the curve on its brightest channel, the colour
        /// scaled by it -- its hue and saturation kept (a tonemap on max(R, G, B), as hue-preserving
        /// tone mapping does), never past 1. A grey gets the curve on its luminance, as the picture's.
        /// The picture pulls a bright pure red toward white (6 HDR showed (255, 231, 219)).
        /// </summary>
        public static Rgb ShowLight(Rgb scene)
        {
            double top = Math.Max(scene.R, Math.Max(scene.G, scene.B));
            if (top <= 1e-10)
                return new Rgb(0.0, 0.0, 0.0);
            double k = Curve(top) / top;
            return new Rgb(Math.Max(0.0, scene.R) * k, Math.Max(0.0, scene.G) * k, Math.Max(0.0, scene.B) * k);
        }

        /// <summary>
        /// The picture with its coloured lights (RealLight/Camera): an emitter -- emit 0..1, the share of
        /// its colour no surface lit as it is could show -- of a pure enough colour shown as
        /// <see cref="ShowLight"/>, x share (the row); everything else as <see cref="Apply(Rgb)"/>.
        /// </summary>
        public static Rgb ApplyWithLights(Rgb scene, double emit, double share)
        {
            Rgb film = Apply(scene);
            double top = Math.Max(scene.R, Math.Max(scene.G, scene.B));
            double purity = top > 1e-10 ? 1.0 - Math.Min(scene.R, Math.Min(scene.G, scene.B)) / top : 0.0;
            double t = Math.Max(0.0, Math.Min(1.0, (purity - LightPurityFrom) / (LightPurityTo - LightPurityFrom)));
            double w = Math.Max(0.0, Math.Min(1.0, share * emit * t * t * (3.0 - 2.0 * t)));
            Rgb light = ShowLight(scene);
            return new Rgb(film.R + (light.R - film.R) * w, film.G + (light.G - film.G) * w, film.B + (light.B - film.B) * w);
        }

        /// <summary>
        /// The shader's constants (RealLight/Camera), set as GLOBALS: the mixer's rows, the curve, and
        /// each knot's saturation and tint (x saturation, y z w the tint's R G B).
        /// </summary>
        public static List<RealSky.Uniform> Uniforms()
        {
            var u = new List<RealSky.Uniform>();
            double[] m = Mixer;
            for (int row = 0; row < 3; row++)
                u.Add(new RealSky.Uniform { Name = "_RLCamRow" + row, X = m[row * 3], Y = m[row * 3 + 1], Z = m[row * 3 + 2] });

            u.Add(new RealSky.Uniform { Name = "_RLCamCurve", X = Num1, Y = Num0, Z = Den1, W = Den0 });
            u.Add(new RealSky.Uniform { Name = "_RLCamCurve2", X = Toe, Y = 1.0 / (1.0 - Toe), Z = 1.0 / Power, W = PerChannel });
            for (int k = 0; k < Knots.Length; k++)
                u.Add(new RealSky.Uniform { Name = "_RLCamKnot" + k, X = Saturation[k], Y = TintR[k], Z = TintG[k], W = TintB[k] });

            return u;
        }

        /// <summary>
        /// The game's own picture of a grey (its Hidden/ToneMapping Filmic pass, D3D11 disassembly,
        /// 2026-10-02) with the author's logged parameters, display linear: for the log and the tools.
        /// </summary>
        public static double GameGrey(double scene)
        {
            const double A = 0.63, B = 0.23, C = 0.10, D = 0.70, E = 0.01, F = 0.30, W = 11.2;
            const double Luminance = 0.36, Boost = 1.15;
            double middleGrey = 1.03 - 2.0 / (2.0 + Math.Log10(Luminance + 1.0));

            // Its RGB -> "Y" row sums to 1.117 (a transposed matrix); its way back gives grey x 0.895.
            double s = 1.117061 * scene * Boost * middleGrey / Luminance;
            double y = Hable(s, A, B, C, D, E, F) / Hable(W, A, B, C, D, E, F);
            return 0.895 * Math.Pow(Math.Max(0.0, y), 1.0 / 2.2);
        }

        private static double Hable(double x, double a, double b, double c, double d, double e, double f)
        {
            return (x * (a * x + c * b) + d * e) / (x * (a * x + b) + d * f) - e / f;
        }

        private static double Clamp01(double v)
        {
            return v < 0 ? 0 : (v > 1 ? 1 : v);
        }
    }
}
