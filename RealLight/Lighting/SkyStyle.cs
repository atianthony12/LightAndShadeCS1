using System;

namespace RealLight.Lighting
{
    /// <summary>
    /// PURE. Cinematic's sky (2026-11-20; Settings.SkyStyle, no row, the Cinematic look's alone; four reference pictures measured,
    /// docs\cinematic\match-2026-11-20.md, design docs\cinematic\phase1-design.md). A LOOK on the sky that is DRAWN -- the sky's pass,
    /// the air's fade-to colour, the sky below the horizon (RealSky.cginc's RLSkyStyled over RLSkyModelAt) -- never on the
    /// sky's light (the shade, the probe, the reflection and sky-light cubes, the clouds' light stay the model's):
    /// <list type="bullet">
    /// <item>THE TWILIGHT (<see cref="Grade"/>): the model's own sky through a contrast curve held at a level, in scene light:
    /// the band toward the sun (Yref, the model 5 degrees up toward the sun's azimuth) held at the scene level R(h) as the sun
    /// sinks, everything darker than it cubed (deeper, bluer high up). The pictures ARE the model cubed
    /// (docs\cinematic\probes\twilight-scenegrade.txt). Since 2026-11-25 (two more pictures looking INTO the sunset,
    /// docs\cinematic\horizon1125\) the colour's own deepening fades out where the sky is as bright as the band
    /// (<see cref="ChromaFrom"/>..<see cref="ChromaFull"/>: there the cube is on the luminance alone, the colour the model's):
    /// per channel the band's red went 1.2-1.8 x white at sun -0.5..-2 and clipped into a flat red slab from 1 to 6 degrees
    /// up, where the pictures are orange (.68/.25/.07) and red only in the last degree. Darker than 0.3 x the band (the upper
    /// sky) the per-channel cube as before, to the bit. And in the first <see cref="RampTop"/> degrees over eye level each
    /// direction keeps the model's own fall to the line: the pictures' last degree has it (.48 of the band's peak; the
    /// model .49), only redder.</item>
    /// <item>THE PURPLE LIGHT (<see cref="Tinted"/>): just after sunset, the upper sky's shares x (1.28, 0.72, 1.0) at the
    /// same luminance (picture 1 over the graded model: red x1.24-1.34, green x0.68-0.78 at 10-20 degrees up).</item>
    /// <item>THE NIGHT'S BASE (<see cref="BaseAdded"/>; RealLight/Sky pass 5): the game's night glow (its skybox's
    /// _NightHorizonColor x x(2 - x) term, <see cref="GameGlow"/>) replaced by a navy sky brighter toward the horizon
    /// (picture 2's far sky), solved on screen as <see cref="NightSky"/>'s knots are; the stars and the game's moon keep
    /// their increment over the glow.</item>
    /// </list>
    /// At strength 0 every weight is 0 and nothing is set: the sky to the bit.
    /// </summary>
    public static class SkyStyle
    {
        // ---- the twilight grade ----------------------------------------------------------------------------------

        /// <summary>The grade's weight by the sun's height: none from <see cref="GradeFrom"/> up, all of it from <see cref="GradeFull"/> down (a smoothstep: no step at sunset).</summary>
        public const double GradeFrom = 2.0, GradeFull = -2.0;

        /// <summary>The reference toward the sun: this many degrees up at the sun's azimuth (the band the grade holds at R).</summary>
        public const double ReferenceElevation = 5.0;

        /// <summary>The reference's floor (scene luminance): under it (the sun near -12 degrees) the grade divides by this.</summary>
        public const double ReferenceFloor = 1e-6;

        /// <summary>
        /// The colour's deepening by the sky's brightness against the band (scene Y / Yref): the colour's ratios to its luminance
        /// raised to the full 1 + 2w at <see cref="ChromaFrom"/> and under (the upper sky, the horizon's last degree: as the
        /// per-channel cube had it), to 1 (the model's own colour) from <see cref="ChromaFull"/> up (the band: orange, not
        /// clipped red), a smoothstep between. Fitted 2026-11-25 on four pictures (docs\cinematic\horizon1125\fit.ps1: 0.1-0.3 /
        /// 1.1-1.25 score alike).
        /// </summary>
        public const double ChromaFrom = 0.3, ChromaFull = 1.1;

        /// <summary>
        /// Within this many degrees of eye level (a smoothstep in the sine) each direction keeps the MODEL's own fall from this
        /// height down to the line, under the graded value up here: the band's last degree as bright as in the pictures (the
        /// cube made it 0.5-0.8 stop darker), and no bright rim at the line away from the sun (a first version lifted every
        /// azimuth by the sunward column's fall: x1.2-2 over the sky 3 degrees up). Fitted 2026-11-25 (3 and 5 alike).
        /// </summary>
        public const double RampTop = 3.0;

        /// <summary>
        /// R, the band's scene level, by the sun's height (degrees; a monotone cubic in ln R between the knots, held past the
        /// ends). MEASURED: -1 (picture 1 fitted at -1: 1.0-1.09), -1.5 (picture 1: 0.71), -3 (picture 3, "minutes after":
        /// 0.23-0.27). DESIGNED: -2 (between), -4, and from -4 down the band falls as the model's own reference does
        /// (Yref -4 .0914, -5 .0441, -6 .0205, -8 .0042, -10 .0003 at the sky's brightness x8): no picture past "minutes after".
        /// </summary>
        public static readonly double[] LevelSun = { -1.0, -1.5, -2.0, -3.0, -4.0, -5.0, -6.0, -7.0, -8.0, -9.0, -10.0 };
        public static readonly double[] LevelR = { 1.0, 0.71, 0.50, 0.25, 0.19, 0.092, 0.044, 0.020, 0.0087, 0.0025, 0.00062 };

        // ---- the purple light ------------------------------------------------------------------------------------

        /// <summary>The purple light's shares multiplier (red, green, blue), renormalised to the same luminance.</summary>
        public static readonly double[] Tint = { 1.28, 0.72, 1.0 };

        /// <summary>The purple light by the height looked at (degrees): none at the band (<see cref="TintFrom"/> and under), all of it from <see cref="TintFull"/> (linear in the sine).</summary>
        public const double TintFrom = 3.0, TintFull = 14.0;

        /// <summary>The purple light by the sun's height: whole just after sunset (to the first knot), 0.3 "minutes after", gone by the last (a monotone cubic).</summary>
        public static readonly double[] TintSun = { -1.5, -3.5, -6.0 };
        public static readonly double[] TintShare = { 1.0, 0.3, 0.0 };

        // ---- the night's base ------------------------------------------------------------------------------------

        /// <summary>
        /// The navy base's share by the sun's height: none from <see cref="BaseFrom"/> up, all of it from <see cref="BaseFull"/>
        /// down (a smoothstep) -- with the sky pass's cover (the game's sky, and the base drawn into it, hidden down to -1 and
        /// shown whole by -4: RealSky.Cover). A floor under the twilight (<see cref="BaseAdded"/>), so it can come in early:
        /// later, the graded twilight fell under the night before the base was in (a 1.8-stop trough at the zenith, -5 deg).
        /// </summary>
        public const double BaseFrom = -1.0, BaseFull = -4.0;

        /// <summary>
        /// The navy base's knots on screen at level 1 (as NightSky's: horizon, 30 degrees, zenith; display linear Rec. 709).
        /// 2026-11-22, four more night reference pictures (docs\cinematic\night1122\reference-sky.txt; the author: "too bright ... a tiny
        /// bit warmer than ours"): MEASURED just over the skyline .0080 (picture 15) / .0092 (16) going neutral, .31/.31/.38
        /// (13), .33/.33/.35 (16), .25/.31/.44 (15, by the stadium's floodlights): .30/.32/.38; some 25-30 degrees up .0033
        /// (16), .0007-.0033 (15), .0003 (13, the JPEG's floor), navy (.21-.26/.28-.31/.43-.51): .0018 at 30 degrees.
        /// DESIGNED: the zenith, .0006, navy. The author's shots of our night (11-22, 4K) read .0074-.0079 FLAT from the
        /// skyline to the frame's top: the old knots (.0083 / .0033 / .0028, picture 2's sky far from its city) and the
        /// night air's veil over them. (Before: horizon .0083 (.25/.32/.43), 30 degrees .0033, zenith .0028.)
        /// </summary>
        public static readonly NightSky.Colours NavyColours = new NightSky.Colours
        {
            HorizonY = 0.0080, MidY = 0.0018, HighY = 0.0006,
            HorizonShare = new[] { 0.30, 0.32, 0.38 },
            MidShare = new[] { 0.24, 0.30, 0.46 },
            HighShare = new[] { 0.22, 0.29, 0.49 },
        };

        /// <summary>
        /// The night air's veil (GlarePass: the city's light the air scatters back, 12% of the widest glare level over the
        /// sky) kept under the Cinematic sky: x(1 - this x the style). Cinematic's sky some 25 degrees up reads .0006-.0033 (pictures
        /// 13-16) where our veil alone, 12% of a frame whose mean is .011-.014 on screen (more in HDR: the lamps' cores), is
        /// about .0016 or more: a quarter of the veil kept. It thins the far city's night veil as well, not only the sky's.
        /// The lamps' halos are not the veil (GlarePass.Night): they stay.
        /// </summary>
        public const double VeilTaken = 0.75;

        /// <summary>The game's skybox (Hidden/DayNight/Skybox, dumped 2026-11-20): its night glow's path, 8 / max(dir.y + 0.06, 0.06).</summary>
        public const double GlowPath = 8.0, GlowOffset = 0.06;

        // ---- weights ---------------------------------------------------------------------------------------------

        private static double Smooth(double t)
        {
            t = Math.Max(0.0, Math.Min(1.0, t));
            return t * t * (3.0 - 2.0 * t);
        }

        private static double Clamp01(double v)
        {
            return double.IsNaN(v) ? 0.0 : Math.Max(0.0, Math.Min(1.0, v));
        }

        /// <summary>The grade's share of the sun's height (0 for NaN).</summary>
        public static double GradeWeight(double sunDeg)
        {
            if (double.IsNaN(sunDeg))
                return 0.0;
            // Back-loaded (the smoothstep squared): a quarter at sun 0, so the sky has only begun to deepen while the disc is up.
            double s = Smooth((GradeFrom - sunDeg) / (GradeFrom - GradeFull));
            return s * s;
        }

        /// <summary>R by the sun's height (<see cref="LevelR"/>): ln R by a monotone cubic over the knots, held past them.</summary>
        public static double Level(double sunDeg)
        {
            var lnR = new double[LevelR.Length];
            for (int i = 0; i < lnR.Length; i++)
                lnR[i] = Math.Log(LevelR[i]);
            return Math.Exp(Monotone(LevelSun, lnR, sunDeg));
        }

        /// <summary>The purple light's share by the sun's height (before <see cref="GradeWeight"/>).</summary>
        public static double TintBySun(double sunDeg)
        {
            return Clamp01(Monotone(TintSun, TintShare, sunDeg));
        }

        /// <summary>The purple light by the sine of the height looked at.</summary>
        public static double TintByHeight(double sine)
        {
            double a = Math.Sin(TintFrom * Math.PI / 180.0), b = Math.Sin(TintFull * Math.PI / 180.0);
            return Clamp01((sine - a) / (b - a));
        }

        /// <summary>The night base's share of the sun's height (before the strength).</summary>
        public static double BaseWeight(double sunDeg)
        {
            if (double.IsNaN(sunDeg))
                return 0.0;
            return Smooth((BaseFrom - sunDeg) / (BaseFrom - BaseFull));
        }

        /// <summary>
        /// Fritsch-Carlson's monotone cubic (Fritsch and Carlson, "Monotone Piecewise Cubic Interpolation", SIAM J. Numer.
        /// Anal. 17, 1980) through the knots (x falling or rising), the end values held outside them.
        /// </summary>
        public static double Monotone(double[] xs, double[] ys, double x)
        {
            int n = xs.Length;
            if (double.IsNaN(x))
                return ys[0];
            bool falling = xs[n - 1] < xs[0];
            double first = xs[0], last = xs[n - 1];
            if (falling ? x >= first : x <= first)
                return ys[0];
            if (falling ? x <= last : x >= last)
                return ys[n - 1];

            // Secants and the tangents (zero where the secants change sign or either is flat, then limited to 3x).
            var d = new double[n - 1];
            for (int i = 0; i < n - 1; i++)
                d[i] = (ys[i + 1] - ys[i]) / (xs[i + 1] - xs[i]);
            var m = new double[n];
            m[0] = d[0];
            m[n - 1] = d[n - 2];
            for (int i = 1; i < n - 1; i++)
                m[i] = d[i - 1] * d[i] <= 0.0 ? 0.0 : 0.5 * (d[i - 1] + d[i]);
            for (int i = 0; i < n - 1; i++)
            {
                if (d[i] == 0.0)
                {
                    m[i] = 0.0;
                    m[i + 1] = 0.0;
                    continue;
                }

                double a = m[i] / d[i], b = m[i + 1] / d[i];
                double s = a * a + b * b;
                if (s > 9.0)
                {
                    double t = 3.0 / Math.Sqrt(s);
                    m[i] = t * a * d[i];
                    m[i + 1] = t * b * d[i];
                }
            }

            int k = 0;
            while (k < n - 2 && (falling ? x < xs[k + 1] : x > xs[k + 1]))
                k++;
            double hk = xs[k + 1] - xs[k];
            double u = (x - xs[k]) / hk;
            double h00 = (1.0 + 2.0 * u) * (1.0 - u) * (1.0 - u), h10 = u * (1.0 - u) * (1.0 - u);
            double h01 = u * u * (3.0 - 2.0 * u), h11 = u * u * (u - 1.0);
            return h00 * ys[k] + h10 * hk * m[k] + h01 * ys[k + 1] + h11 * hk * m[k + 1];
        }

        // ---- the values the shader gets ---------------------------------------------------------------------------

        /// <summary>The global _RLSkyStyle: x the grade's weight, y Yref, z R, w the purple light's share by the sun. All 0: off.</summary>
        public struct Values
        {
            public double W, Yref, R, Tint;

            public bool On
            {
                get { return W > 0.0; }
            }
        }

        /// <summary>
        /// This frame's values: <paramref name="strength"/> (Settings.SkyStyle) x the weights at <paramref name="sunDeg"/>, the
        /// reference <paramref name="yref"/> (<see cref="Reference"/>). <paramref name="twilight"/> false (no one atmosphere's
        /// twilight: the fitted sky, or "Its twilight" off): none. Off: all 0.
        /// </summary>
        public static Values Compute(double strength, double sunDeg, double yref, bool twilight)
        {
            double s = Clamp01(strength);
            double w = twilight ? s * GradeWeight(sunDeg) : 0.0;
            if (!(w > 0.0) || double.IsNaN(yref) || double.IsInfinity(yref))
                return default(Values);
            return new Values
            {
                W = w,
                Yref = Math.Max(ReferenceFloor, yref),
                R = Level(sunDeg),
                Tint = w * TintBySun(sunDeg),
            };
        }

        /// <summary>
        /// The reference: the sky's scene luminance (the model x <paramref name="brightness"/>, as the shader has it) looking
        /// <see cref="ReferenceElevation"/> up at the sun's azimuth. <paramref name="sunDir"/>: toward the sun (world, y up).
        /// </summary>
        public static double Reference(RealSky sky, double[] sunDir, double brightness)
        {
            return Sunward(sky, Math.Sin(ReferenceElevation * Math.PI / 180.0), sunDir, brightness);
        }

        /// <summary>
        /// The sky's scene luminance (the model x <paramref name="brightness"/>) at the height whose sine is <paramref name="sine"/>
        /// (0..1), looking toward the sun's azimuth (<see cref="Reference"/> at <see cref="ReferenceElevation"/>).
        /// <paramref name="sunDir"/>: toward the sun (world, y up). No model: NaN.
        /// </summary>
        public static double Sunward(RealSky sky, double sine, double[] sunDir, double brightness)
        {
            if (sky == null)
                return double.NaN;
            double span = Math.Sqrt(sunDir[0] * sunDir[0] + sunDir[2] * sunDir[2]);
            double ax = span > 1e-9 ? sunDir[0] / span : 1.0, az = span > 1e-9 ? sunDir[2] / span : 0.0;
            double s = Math.Max(0.0, Math.Min(1.0, sine)), cs = Math.Sqrt(1.0 - s * s);
            double[] dir = { cs * ax, s, cs * az };
            return sky.ColourAt(dir, sunDir, s).Luminance * brightness;
        }

        /// <summary>The ramp of the contrast up the sky by the height's sine (<see cref="RampTop"/>): 0 at eye level and under, 1 from the top.</summary>
        public static double Ramp(double sine)
        {
            return Smooth(Math.Max(0.0, sine) / Math.Sin(RampTop * Math.PI / 180.0));
        }

        // ---- the law (RealSky.cginc's RLSkyStyled) ----------------------------------------------------------------

        /// <summary>
        /// The grade alone, at the height whose sine is <paramref name="sine"/> (w 0 or under: the colour as it is). With
        /// p = 1 + 2w, s = smoothstep(<see cref="ChromaFrom"/>, <see cref="ChromaFull"/>, Y / Yref) and q = 1 + 2w (1 - s):
        /// sky' = Yref (R / Yref)^w (Y / Yref)^p x (Ytop / Y)^(2w (1 - ramp)) x (c / Y)^q x lerp(1, 1 / Lum((c / Y)^q), 1 - ramp (1 - s)).
        /// Where s is 0 (the sky darker than 0.3 x the band: the upper sky) and from the ramp's top up that is the per-channel
        /// cube of 2026-11-20 exactly; where s is 1 (as bright as the band) the luminance cube with the model's own colour.
        /// Ytop = <paramref name="top"/>, the model's luminance along this direction's azimuth at <see cref="RampTop"/> (read
        /// only under it; <see cref="Top"/>): in the last 3 degrees each direction keeps the model's own fall from there to the
        /// line. A grey at the reference lands on R.
        /// </summary>
        public static Rgb Grade(Rgb c, double w, double yref, double r, double sine, double top)
        {
            if (!(w > 0.0))
                return c;
            double y = Math.Max(ReferenceFloor, yref);
            double lc = Math.Max(c.Luminance, 1e-30);
            double p = 1.0 + 2.0 * w;
            double yo = y * Math.Pow(Math.Max(r, 1e-30) / y, w) * Math.Pow(lc / y, p);
            double u = Ramp(sine);
            if (u < 1.0)
                yo *= Math.Pow(Math.Max(double.IsNaN(top) ? lc : top, 1e-30) / lc, 2.0 * w * (1.0 - u));
            double s = Smooth((lc / y - ChromaFrom) / (ChromaFull - ChromaFrom));
            double q = 1.0 + 2.0 * w * (1.0 - s);
            var g = new Rgb(Math.Pow(Math.Max(c.R / lc, 1e-30), q), Math.Pow(Math.Max(c.G / lc, 1e-30), q), Math.Pow(Math.Max(c.B / lc, 1e-30), q));
            double m = 1.0 - u * (1.0 - s);
            double n = yo * (1.0 + m * (1.0 / Math.Max(g.Luminance, 1e-30) - 1.0));
            return new Rgb(Finite(g.R * n), Finite(g.G * n), Finite(g.B * n));
        }

        /// <summary>The purple light: shares x <see cref="Tint"/> by <paramref name="t"/>, the luminance kept.</summary>
        public static Rgb Tinted(Rgb c, double t)
        {
            if (!(t > 0.0))
                return c;
            var o = new Rgb(c.R * (1.0 + (Tint[0] - 1.0) * t), c.G * (1.0 + (Tint[1] - 1.0) * t), c.B * (1.0 + (Tint[2] - 1.0) * t));
            double y0 = c.Luminance, y1 = o.Luminance;
            return y1 > 1e-30 ? o * (y0 / y1) : c;
        }

        /// <summary>
        /// The sky drawn: the model's colour <paramref name="c"/> (scene, x the sky's brightness) at the height whose sine is
        /// <paramref name="sine"/>, under these values; <paramref name="top"/> the model's luminance along the same azimuth at
        /// <see cref="RampTop"/> (<see cref="Top"/>; read only within it of eye level).
        /// </summary>
        public static Rgb Styled(Rgb c, Values v, double sine, double top)
        {
            if (!v.On)
                return c;
            Rgb g = Grade(c, v.W, v.Yref, v.R, sine, top);
            return Tinted(g, v.Tint * TintByHeight(sine));
        }

        /// <summary>The model's scene luminance (x <paramref name="brightness"/>) along <paramref name="dir"/>'s azimuth at <see cref="RampTop"/> (what RLSkyStyled reads under it).</summary>
        public static double Top(RealSky sky, double[] dir, double[] sunDir, double brightness)
        {
            double span = Math.Sqrt(dir[0] * dir[0] + dir[2] * dir[2]);
            double ax = span > 1e-6 ? dir[0] / span : 1.0, az = span > 1e-6 ? dir[2] / span : 0.0;
            double s = Math.Sin(RampTop * Math.PI / 180.0), cs = Math.Cos(RampTop * Math.PI / 180.0);
            return sky.ColourAt(new[] { cs * ax, s, cs * az }, sunDir, s).Luminance * brightness;
        }

        /// <summary>The sky drawn along <paramref name="dir"/> (unit, world) at the height whose sine is <paramref name="sine"/>: the model x <paramref name="brightness"/>, styled (RealSky.cginc's RLSkyColourAt).</summary>
        public static Rgb Drawn(RealSky sky, double[] dir, double[] sunDir, double sine, double brightness, Values v)
        {
            Rgb c = sky.ColourAt(dir, sunDir, sine) * brightness;
            if (!v.On)
                return c;
            double s = Math.Max(0.0, Math.Min(1.0, sine));
            return Styled(c, v, s, Ramp(s) < 1.0 ? Top(sky, dir, sunDir, brightness) : double.NaN);
        }

        private static double Finite(double v)
        {
            return double.IsNaN(v) || double.IsInfinity(v) ? 0.0 : v;
        }

        // ---- the night's base (RealLight/Sky pass 5) --------------------------------------------------------------

        /// <summary>
        /// The game's night glow along a direction whose height (y of the unit vector) is <paramref name="dirY"/>: its skybox's
        /// _NightHorizonColor x x (2 - x), x = _NightZenithColor x 8 / max(y + 0.06, 0.06), through its output curve --
        /// HDR on: (cz L)^cw; off: (cz (1 - e^-L))^cw (_ColorCorrection.zw). The stars' cube, the moon and the day dome are
        /// left out: they keep their increment over this.
        /// </summary>
        public static Rgb GameGlow(Rgb horizon, Rgb zenith, double cz, double cw, bool hdr, double dirY)
        {
            double k = GlowPath / Math.Max(dirY + GlowOffset, GlowOffset);
            return new Rgb(GlowChannel(horizon.R, zenith.R, k, cz, cw, hdr), GlowChannel(horizon.G, zenith.G, k, cz, cw, hdr),
                           GlowChannel(horizon.B, zenith.B, k, cz, cw, hdr));
        }

        private static double GlowChannel(double h, double z, double k, double cz, double cw, bool hdr)
        {
            double x = k * z;
            double l = Math.Max(0.0, h * x * (2.0 - x));
            double v = hdr ? cz * l : cz * (1.0 - Math.Exp(-l));
            return v > 0.0 ? Math.Pow(v, cw) : 0.0;
        }

        /// <summary>The base along a direction whose height has this sine: the knots above the horizon; under it, from the horizon's knot back to the game's glow over NightSky.BelowFade.</summary>
        public static Rgb BaseAt(NightSky.Knots k, Rgb game, double sine)
        {
            if (sine >= 0.0)
                return NightSky.At(k, sine);
            return Rgb.Lerp(game, k.Horizon, Smooth((sine + NightSky.BelowFade) / NightSky.BelowFade));
        }

        /// <summary>
        /// What pass 5 adds over the game's sky: share x (the base x its fill - the game's glow); negative channels take the
        /// glow away. The base is a floor by luminance under the sky drawn over it (<paramref name="modelLuminance"/>: the
        /// twilight's graded model x its weight, 0 at night): where that is brighter nothing of the base is added (no
        /// trough where the twilight falls under the night before the base is in), only the glow is taken away.
        /// </summary>
        public static Rgb BaseAdded(NightSky.Knots k, Rgb game, double sine, double share, double modelLuminance)
        {
            Rgb b = BaseAt(k, game, sine);
            double yb = b.Luminance;
            double fill = yb > 1e-12 ? Math.Max(0.0, 1.0 - Math.Max(0.0, modelLuminance) / yb) : 0.0;
            double s = Clamp01(share);
            return new Rgb((b.R * fill - game.R) * s, (b.G * fill - game.G) * s, (b.B * fill - game.B) * s);
        }
    }
}
