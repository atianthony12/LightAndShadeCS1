using System;

namespace RealLight.Lighting
{
    /// <summary>
    /// PURE. The violet night sky (2026-11-19): A LOOK, not a measurement -- the reference's night sky as its
    /// screenshots show it (docs\cinematic\reference.md: picture 27, Y 0.16 at about 30 degrees up, 0.19 at the
    /// horizon; picture 08, 0.11 high up; green the lowest channel, a magenta-violet), carried by the Cinematic look
    /// alone (Settings.NightSky, no row: the sky's colour is never a setting, and this is the author's one
    /// exception: "let's try the bright violet night sky just for this preset"). The physical night sky over a
    /// city is about 1/50 of a lamp-lit road; Cinematic's is 1 : 1.
    /// </summary>
    /// <remarks>
    /// THE TARGET IS ON SCREEN (display linear). Each update the three knots are solved back to the scene
    /// colour that the whole chain a sky pixel goes through shows as that knot (<see cref="Shown"/>): the night
    /// air over the sky (GlarePass: + its share of the widest level, which over a wide sky is the sky itself),
    /// the camera's two curves as the sky's pixels mix them (RealLight/Camera: Light and Shade's picture and the
    /// game's tonemapper by the real sky's weight, LutBypass), and the tone by the sun (RealLight/Tone) -- so the
    /// sky's level on screen holds as the night air comes in, as the curves hand over from -9 to -12 degrees and
    /// as the tone changes through the dusk. The same 3-channel inverse as the moon's grey one (Moon.RadianceShownAs).
    ///
    /// THE JOIN WITH THE TWILIGHT: a floor by luminance (NightSky pass of RealLight/Sky): where the real sky
    /// drawn is darker than the glow, the glow makes up the difference (its colour, the luminance a floor at
    /// gate x the glow's); where it is brighter, nothing is added -- the sunset band stays the model's to the bit.
    /// The gate is 0 with the sun up (the pass is not even attached) and whole by <see cref="GateFull"/>: away
    /// from the sun the model's horizon has already fallen under the glow at sunset (Y .089 against .19 at -1
    /// degree), and a slower gate dipped it before the glow came up.
    ///
    /// Below the horizon (past the map's edge, where nothing is drawn) the horizon's glow fades out over
    /// <see cref="BelowFade"/> (a sine): no line where it stops, and no bright void round the map from high up.
    /// </remarks>
    public static class NightSky
    {
        /// <summary>The knots' on-screen luminance at level 1 (Cinematic's), display linear Rec. 709.</summary>
        public const double HorizonY = 0.19, MidY = 0.16, HighY = 0.11;

        /// <summary>The knots' channel shares (linear r, g, b over their sum).</summary>
        public static readonly double[] HorizonShare = { 0.377, 0.223, 0.400 };
        public static readonly double[] MidShare = { 0.354, 0.215, 0.431 };
        public static readonly double[] HighShare = { 0.334, 0.212, 0.454 };

        /// <summary>Where the knots stand, the sine of the elevation: the horizon, 30 degrees, the zenith (between them straight in the sine, in scene light).</summary>
        public const double MidSine = 0.5;

        /// <summary>The sun's height (degrees) from which the glow comes in, and by which all of it is there.</summary>
        public const double GateFrom = 0.0, GateFull = -1.0;

        /// <summary>Below the horizon the glow fades out over this much of the sine (about 8 degrees).</summary>
        public const double BelowFade = 0.139;

        /// <summary>
        /// Volumetric Weather paints the share its far clouds fade by with the GAME's sky (near black at night)
        /// unless the published cloud light stands over 1 by its RealLightPaintFade (0.3; CloudVolume.cs:319,
        /// paint share = 1 - clamp01((k - 1) / 0.3) at :1878): against the violet sky that painting was a dark
        /// band along the far edge of the clouds. While the glow is drawn the published light is at least this.
        /// It also multiplies the clouds' key light and shade (CloudVolume.cs:1348-1349, 1380; not its night
        /// glow, nor its rain): +0.38 stop on those where it would have been 1 (the moon down, or overcast).
        /// </summary>
        public const double CloudLightFloor = 1.3;

        /// <summary>The scene colours of the three knots, solved for one state of the chain.</summary>
        public struct Knots
        {
            public Rgb Horizon, Mid, High;

            /// <summary>The largest relative miss of any knot's channel on screen after the solve.</summary>
            public double Miss;
        }

        /// <summary>What a sky pixel goes through between the glow and the screen.</summary>
        public struct Chain
        {
            /// <summary>The game's tonemapper's share on the sky's pixels (LutBypass: the real sky's weight; the rest Light and Shade's picture).</summary>
            public double Bypass;

            /// <summary>The night air's share added over the sky (GlarePass: 0 without it).</summary>
            public double Air;

            /// <summary>The game's tonemapper as RealLight/Camera keeps it for the sky.</summary>
            public GameTonemap Game;

            /// <summary>The tone's table on the picture (RealLight/Tone), null when none is drawn or it is all 0.</summary>
            public float[] Tone;
        }

        private static double Smooth(double t)
        {
            t = Math.Max(0.0, Math.Min(1.0, t));
            return t * t * (3.0 - 2.0 * t);
        }

        /// <summary>
        /// The glow's share by the sun's height (degrees): 0 at and over <see cref="GateFrom"/>, 1 from <see cref="GateFull"/>
        /// down, eased out (1 - (1 - t)^2: fastest as it starts). Away from the sun the model's horizon falls 0.32 stop in the
        /// first half degree under the horizon (Y .146 -> .117, tools\test-light.ps1's sweep): a smoothstep came up too late
        /// and the sky dipped that much before the glow lifted it; eased out, 0.2.
        /// </summary>
        public static double Gate(double sunDeg)
        {
            if (!(sunDeg < GateFrom))
                return 0.0;
            double t = Math.Min(1.0, (GateFrom - sunDeg) / (GateFrom - GateFull));
            return 1.0 - (1.0 - t) * (1.0 - t);
        }

        /// <summary>Drawn at all: a level, the sun under the horizon, the sky and the picture Light and Shade's.</summary>
        public static bool Wanted(double level, double sunDeg, bool skyTaken, bool pictureTaken)
        {
            return level > 0.0 && sunDeg < GateFrom && skyTaken && pictureTaken;
        }

        /// <summary>A knot's on-screen colour at this level: its luminance x level, its shares kept.</summary>
        public static Rgb Target(double y, double[] share, double level)
        {
            double l = 0.2126 * share[0] + 0.7152 * share[1] + 0.0722 * share[2];
            double k = y * Math.Max(0.0, level) / l;
            return new Rgb(share[0] * k, share[1] * k, share[2] * k);
        }

        /// <summary>
        /// A scene colour (the glow, linear, before the glare) as the screen shows it on a wide sky: the night air
        /// adds its share of the widest level (there, the sky itself), the picture and the game's tonemapper mixed by
        /// the bypass, then the tone.
        /// </summary>
        public static Rgb Shown(Rgb scene, Chain chain)
        {
            double k = 1.0 + Math.Max(0.0, chain.Air);
            var s = new Rgb(Math.Max(0.0, scene.R) * k, Math.Max(0.0, scene.G) * k, Math.Max(0.0, scene.B) * k);
            Rgb picture = Picture.Apply(s);
            Rgb game = chain.Game.Show(s);
            Rgb m = Rgb.Lerp(picture, game, Math.Max(0.0, Math.Min(1.0, chain.Bypass)));
            return chain.Tone != null ? Tone.Apply(m, chain.Tone) : m;
        }

        /// <summary>
        /// The scene colour <see cref="Shown"/> takes to <paramref name="target"/> (display linear): Newton's method
        /// on the log of each channel, the Jacobian by differences, from <paramref name="start"/> (a previous
        /// solution; zero or less: the target itself). <paramref name="miss"/>: the largest relative error left.
        /// </summary>
        public static Rgb Solve(Rgb target, Chain chain, Rgb start, out double miss)
        {
            double[] x =
            {
                Math.Log(start.R > 0.0 ? start.R : Math.Max(target.R, 1e-4)),
                Math.Log(start.G > 0.0 ? start.G : Math.Max(target.G, 1e-4)),
                Math.Log(start.B > 0.0 ? start.B : Math.Max(target.B, 1e-4)),
            };
            double[] t = { target.R, target.G, target.B };
            var j = new double[9];
            miss = double.MaxValue;
            for (int it = 0; it < 40; it++)
            {
                Rgb f = Shown(new Rgb(Math.Exp(x[0]), Math.Exp(x[1]), Math.Exp(x[2])), chain);
                double[] r = { f.R - t[0], f.G - t[1], f.B - t[2] };
                miss = 0.0;
                for (int c = 0; c < 3; c++)
                    miss = Math.Max(miss, Math.Abs(r[c]) / Math.Max(t[c], 1e-6));
                if (miss < 1e-7)
                    break;

                const double h = 1e-5;
                for (int c = 0; c < 3; c++)
                {
                    double[] y = { x[0], x[1], x[2] };
                    y[c] += h;
                    Rgb g = Shown(new Rgb(Math.Exp(y[0]), Math.Exp(y[1]), Math.Exp(y[2])), chain);
                    j[c] = (g.R - f.R) / h;
                    j[3 + c] = (g.G - f.G) / h;
                    j[6 + c] = (g.B - f.B) / h;
                }

                double[] step;
                if (!SolveThree(j, r, out step))
                    break;
                for (int c = 0; c < 3; c++)
                    x[c] -= Math.Max(-1.0, Math.Min(1.0, step[c]));
            }

            Rgb solved = new Rgb(Math.Exp(x[0]), Math.Exp(x[1]), Math.Exp(x[2]));
            Rgb shown = Shown(solved, chain);
            miss = Math.Max(Math.Abs(shown.R - t[0]) / Math.Max(t[0], 1e-6),
                   Math.Max(Math.Abs(shown.G - t[1]) / Math.Max(t[1], 1e-6), Math.Abs(shown.B - t[2]) / Math.Max(t[2], 1e-6)));
            return solved;
        }

        // A 3 x 3 system (row-major) by Cramer's rule; false when it is singular.
        private static bool SolveThree(double[] m, double[] r, out double[] x)
        {
            double a = m[0], b = m[1], c = m[2], d = m[3], e = m[4], f = m[5], g = m[6], h = m[7], i = m[8];
            double det = a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);
            x = null;
            if (Math.Abs(det) < 1e-30 || double.IsNaN(det))
                return false;
            x = new[]
            {
                ((e * i - f * h) * r[0] + (c * h - b * i) * r[1] + (b * f - c * e) * r[2]) / det,
                ((f * g - d * i) * r[0] + (a * i - c * g) * r[1] + (c * d - a * f) * r[2]) / det,
                ((d * h - e * g) * r[0] + (b * g - a * h) * r[1] + (a * e - b * d) * r[2]) / det,
            };
            return true;
        }

        /// <summary>The knots' on-screen targets at level 1: each one's luminance and channel shares.</summary>
        public sealed class Colours
        {
            public double HorizonY, MidY, HighY;
            public double[] HorizonShare, MidShare, HighShare;
        }

        /// <summary>The night's (reference pictures 27 and 08: <see cref="HorizonY"/> ..): the NightSky row's.</summary>
        public static readonly Colours NightColours = new Colours
        {
            HorizonY = HorizonY, MidY = MidY, HighY = HighY, HorizonShare = HorizonShare, MidShare = MidShare, HighShare = HighShare,
        };

        /// <summary>
        /// The blue hour's (<see cref="BlueHour"/>; the author's reference picture just after sunset, measured 2026-11-19): bluer at the
        /// horizon (Y .14, .25/.185/.565), magenta-violet higher up (about 25 degrees: Y .16, .32/.21/.47; its top band .17,
        /// .36/.21/.43, taken for the zenith).
        /// </summary>
        public static readonly Colours BlueHourColours = new Colours
        {
            HorizonY = 0.14, MidY = 0.16, HighY = 0.17,
            HorizonShare = new[] { 0.250, 0.185, 0.565 },
            MidShare = new[] { 0.320, 0.210, 0.470 },
            HighShare = new[] { 0.360, 0.210, 0.430 },
        };

        /// <summary>The three knots' scene colours at this level for this chain (warm-started from <paramref name="last"/>, if solved before), the night's colours.</summary>
        public static Knots Solve(double level, Chain chain, Knots last)
        {
            return Solve(level, chain, last, NightColours);
        }

        /// <summary>... in these colours.</summary>
        public static Knots Solve(double level, Chain chain, Knots last, Colours colours)
        {
            double m1, m2, m3;
            var k = new Knots
            {
                Horizon = Solve(Target(colours.HorizonY, colours.HorizonShare, level), chain, last.Horizon, out m1),
                Mid = Solve(Target(colours.MidY, colours.MidShare, level), chain, last.Mid, out m2),
                High = Solve(Target(colours.HighY, colours.HighShare, level), chain, last.High, out m3),
            };
            k.Miss = Math.Max(m1, Math.Max(m2, m3));
            return k;
        }

        /// <summary>The glow (scene, before the gate) along a direction whose elevation has this sine: the knots straight in the sine, the horizon's faded out below it.</summary>
        public static Rgb At(Knots k, double sine)
        {
            if (sine < 0.0)
                return k.Horizon * Smooth((sine + BelowFade) / BelowFade);
            if (sine < MidSine)
                return Rgb.Lerp(k.Horizon, k.Mid, sine / MidSine);
            return Rgb.Lerp(k.Mid, k.High, Math.Min(1.0, (sine - MidSine) / (1.0 - MidSine)));
        }

        /// <summary>
        /// What the night sky pass adds over a pixel whose drawn sky (the real sky's model x its weight) has this
        /// luminance: the glow's colour, enough to bring it up to gate x the glow's luminance, nothing over that.
        /// </summary>
        public static Rgb Added(Rgb glow, double modelLuminance, double gate)
        {
            double yg = glow.Luminance;
            if (yg <= 1e-12)
                return Rgb.Zero;
            return glow * (Math.Max(0.0, gate * yg - Math.Max(0.0, modelLuminance)) / yg);
        }

        /// <summary>The cloud light published for Volumetric Weather while the glow is drawn: the one it would get anyway (1 when none), at least <see cref="CloudLightFloor"/>.</summary>
        public static double CloudLight(double anyway)
        {
            return Math.Max(anyway, CloudLightFloor);
        }
    }
}
