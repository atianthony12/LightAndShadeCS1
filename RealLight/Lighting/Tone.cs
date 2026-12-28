using System;

namespace RealLight.Lighting
{
    /// <summary>
    /// PURE. "Tone by the sun" (step 7 of the overhaul, 2026-10-24): DLSS 5's tone, measured, drawn
    /// on the finished picture after the colour LUT (<see cref="TonePass"/>, RealLight/Tone). What
    /// DLSS 5 does to the picture apart from the light (tools\dlss5-targets.ps1 splits its change
    /// into a tone by the level it was given and a change of the light per stop and surface; the
    /// light is Light and Shade's own since steps 0-3) is a curve on the screen's luminance and a
    /// split-tone grade:
    /// - two contrasts in display stops round code 130 (the level the split pins the tone to), one
    ///   for the dark tones and one for the bright ones, the day's (the sun 12 degrees up and more):
    ///   0.92 / 0.86, the shade lifted a little (code 41 -> 45), the whites rolled off (code 242 ->
    ///   ~222; the reference capture 228, the downtown one 212).
    /// - the grade, by the screen's level: what a grey becomes, and how much of a colour's own tint
    ///   (each channel over the luminance, in stops) is kept -- the tint after = the grey's + k x the
    ///   tint before, every pixel keeping the tone's luminance. DLSS 5 by day (tools\dlss5-grade.ps1,
    ///   four captures, pixel by pixel): the dark tones warmer and paler (codes 40-80: red +0.1, blue
    ///   -0.1..-0.2 stops; near black yellower, a third of the tint kept), the midtones and the bright
    ///   ones nearly neutral with 80% and 72% of their tint (a white stays white, a bluish surface
    ///   loses a fifth of its blue, a warm one of its warmth). The grade before 2026-10-25 was the grey
    ///   alone, fitted by level over every pixel: DLSS 5 pulling Lush's many warm whites toward neutral
    ///   read as "cooler brights" (blue +0.15, red -0.15) and put blue on every white -- the author:
    ///   the game "still being kind of blue-ish"; on DLSS 5's own frames a neutral white stays neutral.
    /// The same down to the horizon: DLSS 5's low sun lifts the dark tones hard (its split: 0.3 light
    /// stops per stop below the midtones at 2 degrees and under, 0.45 / 0.65 drawn as contrasts, code
    /// 41 -> ~80), built first and taken out the same night -- the author: sunrise and sunset "too
    /// flat ... like the vanilla LUT almost" (2026-10-24). Fading out over the twilight; at night (6
    /// degrees down) nothing: Light and Shade's night is liked as it is ("even better than DLSS 5"). Below
    /// code 7, the analysis' lowest level, the change is held, so the darkest tones run to black in
    /// a straight line rather than on a power's endless slope.
    /// </summary>
    public static class Tone
    {
        /// <summary>The screen's luminance the tone leaves alone, in stops (code 130: the split's pin, its level 20).</summary>
        public static readonly double PivotStops = 20.5 / 3.0 - 9.0;

        /// <summary>Below this (code 7, the split's level 0) the change no longer grows, in stops.</summary>
        public static readonly double ToeStops = 0.5 / 3.0 - 9.0;

        /// <summary>The dark and the bright tones' contrast (display stops out per stop in, round the pivot): the day's.</summary>
        public const double Dark = 0.92, Bright = 0.86;

        /// <summary>Degrees: no tone at and below the first (the night), all of it from the second.</summary>
        public const double NightTo = -6.0, TwilightFrom = -1.0;

        /// <summary>The dark and the bright tones' contrasts meet over this many stops round the pivot.</summary>
        public const double Blend = 1.0;

        /// <summary>The shader's table: this many entries, evenly over the screen's luminance from From to To stops.</summary>
        public const int Size = 64;

        public const double From = -12.0, To = 0.0;

        // The grade's knots (tools\dlss5-grade.ps1, 2026-10-25: the reference capture 2026-10-22
        // 22-29-29, the hilltop 2026-10-23 00-31-12, downtown 00-52-53 and view 1 2026-10-24 15-03-27,
        // the sun from 13 degrees): display stops from the pivot (the pixel's level before), a grey's
        // tint after per channel in stops, and the share of a colour's own tint kept. Held past either end.
        private static readonly double[] GradeAt = { -6.5, -5.5, -4.5, -3.5, -2.5, -1.5, -0.5, 0.5, 1.5, 2.5 };
        private static readonly double[] GradeR = { -0.127, -0.111, -0.055, 0.074, 0.113, 0.082, 0.020, 0.010, -0.023, -0.019 };
        private static readonly double[] GradeG = { 0.070, 0.052, 0.033, -0.002, -0.019, -0.021, -0.003, -0.003, 0.004, 0.005 };
        private static readonly double[] GradeB = { -0.664, -0.473, -0.384, -0.287, -0.191, -0.078, -0.065, -0.009, 0.010, 0.011 };
        private static readonly double[] GradeK = { 0.353, 0.546, 0.656, 0.847, 1.006, 1.115, 0.909, 0.805, 0.793, 0.721 };

        /// <summary>A tint (stops over the luminance) is held to this before the grade scales it: a channel at 0 has none to read.</summary>
        public const double TintLimit = 8.0;

        /// <summary>How much of the tone at this height (degrees): 0 at and below NightTo, 1 from TwilightFrom.</summary>
        public static double Share(double elevationDeg)
        {
            return Smooth(NightTo, TwilightFrom, elevationDeg);
        }

        /// <summary>The dark and the bright tones' contrasts at this height; strength 0 = 1 (none), 2 = twice the change.</summary>
        public static void Contrasts(double elevationDeg, double strength, out double dark, out double bright)
        {
            double share = Share(elevationDeg);
            dark = Math.Max(0.05, 1.0 - strength * (1.0 - Dark) * share);
            bright = Math.Max(0.05, 1.0 - strength * (1.0 - Bright) * share);
        }

        /// <summary>
        /// The change of a grey at this screen luminance (stops), each channel in stops: the tone
        /// (the contrasts round the pivot, held below the toe) plus the grade's grey x gradeWeight,
        /// its three shifts balanced so that a grey keeps the tone's luminance; and keep - 1, the share
        /// of a colour's own tint the grade keeps (x gradeWeight) less one.
        /// </summary>
        public static void Change(double stops, double dark, double bright, double gradeWeight, out double r, out double g, out double b, out double keep)
        {
            double u = Math.Max(stops, ToeStops) - PivotStops;
            double c = dark + (bright - dark) * Smooth(-0.5 * Blend, 0.5 * Blend, u);
            double tone = (c - 1.0) * u;

            double gr = gradeWeight * Knot(GradeR, u), gg = gradeWeight * Knot(GradeG, u), gb = gradeWeight * Knot(GradeB, u);
            double balance = Math.Log(0.2126 * Math.Pow(2.0, gr) + 0.7152 * Math.Pow(2.0, gg) + 0.0722 * Math.Pow(2.0, gb), 2.0);
            r = tone + gr - balance;
            g = tone + gg - balance;
            b = tone + gb - balance;
            keep = gradeWeight * (Knot(GradeK, u) - 1.0);
        }

        /// <summary>
        /// The shader's table for this height (degrees) and the two sliders: Size entries of a grey's
        /// change in stops and the tint kept less one (r, g, b, keep - 1), evenly over the screen's
        /// luminance From..To stops.
        /// </summary>
        public static float[] Table(double elevationDeg, double strength, double colour)
        {
            double dark, bright;
            Contrasts(elevationDeg, strength, out dark, out bright);
            double gradeWeight = colour * Share(elevationDeg);
            var table = new float[Size * 4];
            for (int i = 0; i < Size; i++)
            {
                double r, g, b, keep;
                Change(From + (To - From) * i / (Size - 1), dark, bright, gradeWeight, out r, out g, out b, out keep);
                table[i * 4] = (float)r;
                table[i * 4 + 1] = (float)g;
                table[i * 4 + 2] = (float)b;
                table[i * 4 + 3] = (float)keep;
            }

            return table;
        }

        /// <summary>True when the table changes nothing (the night, or both sliders at 0).</summary>
        public static bool IsIdentity(float[] table)
        {
            foreach (float v in table)
            {
                if (v != 0f)
                    return false;
            }

            return true;
        }

        /// <summary>
        /// A display-linear colour through the table, as RealLight/Tone draws it: each channel x 2^(a
        /// grey's change + (keep - 1) x its own tint), then the whole at the luminance the tone gives
        /// a grey of the same luminance.
        /// </summary>
        public static Rgb Apply(Rgb c, float[] table)
        {
            double y = 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;
            double x = Math.Max(0.0, Math.Min(1.0, (Math.Log(Math.Max(y, 1e-6), 2.0) - From) / (To - From))) * (Size - 1);
            int i = Math.Min((int)Math.Floor(x), Size - 2);
            double f = x - i;
            double r = table[i * 4] + (table[(i + 1) * 4] - table[i * 4]) * f;
            double g = table[i * 4 + 1] + (table[(i + 1) * 4 + 1] - table[i * 4 + 1]) * f;
            double b = table[i * 4 + 2] + (table[(i + 1) * 4 + 2] - table[i * 4 + 2]) * f;
            double keep = table[i * 4 + 3] + (table[(i + 1) * 4 + 3] - table[i * 4 + 3]) * f;

            double ly = Math.Max(y, 1e-7);
            var o = new Rgb(c.R * Math.Pow(2.0, r + keep * Tint(c.R, ly)), c.G * Math.Pow(2.0, g + keep * Tint(c.G, ly)), c.B * Math.Pow(2.0, b + keep * Tint(c.B, ly)));
            double have = o.Luminance;
            double want = y * (0.2126 * Math.Pow(2.0, r) + 0.7152 * Math.Pow(2.0, g) + 0.0722 * Math.Pow(2.0, b));
            return have > 1e-12 ? o * (want / have) : o;
        }

        // ---- the dusk and night tone (the row DuskTone, 2026-11-19) ----------------------------------
        //
        // Cinematic's split tone from sunset on (docs\cinematic\reference.md: the mean colour of the darkest
        // 10%, the middle 10% and the brightest 10% of its pictures), on everything but the sky, in the
        // existing grade's form: a grey's tint after per channel (stops, balanced so that a grey keeps
        // its luminance) and the share of a pixel's own tint kept. Three phases by the sun's height --
        // the sunset, the dusk, the night -- and three levels of the screen's luminance. In the sunset
        // and the dusk a grey lands on the picture's colour; at night the darks and mids only pull
        // toward theirs (a pixel already there stays: tint after = (1 - keep) x target + keep x tint
        // before), so the Night light colour that already put an unlit roof on the violet does not
        // double up; the highlights (lamp pools, lit windows, coloured lights) keep most of their own.

        /// <summary>The dusk and night tone's levels, display stops of the screen's luminance: the darks, the mids, the highlights (held past either end).</summary>
        public const double GroundDark = -6.5, GroundMid = -3.5, GroundHigh = -1.0;

        /// <summary>Degrees: none of it with the sun at the first, all of it from the second down.</summary>
        public const double GroundFrom = 6.0, GroundFull = 2.0;

        /// <summary>Degrees: the sunset's colours into the dusk's between the first two, the dusk's into the night's between the last two.</summary>
        public const double SunsetUntil = -1.0, DuskFrom = -3.0, DuskUntil = -5.0, NightFrom = -7.0;

        // Channel shares (r, g, b over their sum) by level (dark, mid, high), the share of a pixel's own
        // tint kept, and whether a level only pulls toward its colour (night's darks and mids).
        private static readonly double[][] SunsetShares = { new[] { 0.43, 0.32, 0.26 }, new[] { 0.39, 0.29, 0.32 }, new[] { 0.40, 0.33, 0.27 } };
        private static readonly double[] SunsetKeep = { 0.5, 0.6, 0.8 };
        private static readonly double[][] DuskShares = { new[] { 0.30, 0.29, 0.41 }, new[] { 0.30, 0.29, 0.41 }, new[] { 0.43, 0.33, 0.24 } };
        private static readonly double[] DuskKeep = { 0.5, 0.6, 0.8 };
        private static readonly double[][] NightShares = { new[] { 0.30, 0.21, 0.49 }, new[] { 0.34, 0.22, 0.44 }, new[] { 0.43, 0.31, 0.26 } };
        private static readonly double[] NightKeep = { 0.5, 0.8, 0.9 };
        private static readonly bool[] NightPulls = { true, true, false };

        /// <summary>How much of the dusk and night tone at this height (degrees): 0 at and above GroundFrom, 1 from GroundFull down.</summary>
        public static double GroundShare(double elevationDeg)
        {
            return 1.0 - Smooth(GroundFull, GroundFrom, elevationDeg);
        }

        /// <summary>The tint (stops over the luminance, Rec. 709) of a colour with these channel shares.</summary>
        public static double[] TintOf(double[] shares)
        {
            double y = 0.2126 * shares[0] + 0.7152 * shares[1] + 0.0722 * shares[2];
            return new[] { Math.Log(shares[0] / y, 2.0), Math.Log(shares[1] / y, 2.0), Math.Log(shares[2] / y, 2.0) };
        }

        /// <summary>A phase's grey tint after (stops) and tint kept at one level.</summary>
        private static void Phase(double[][] shares, double[] keep, bool[] pulls, int level, out double[] tint, out double kept)
        {
            kept = keep[level];
            tint = TintOf(shares[level]);
            if (pulls != null && pulls[level])
            {
                for (int c = 0; c < 3; c++)
                    tint[c] *= 1.0 - kept;
            }
        }

        /// <summary>At one level, the three phases blended by the sun's height (degrees).</summary>
        private static void AtLevel(double elevationDeg, int level, out double[] tint, out double kept)
        {
            double[] s, d, n;
            double ks, kd, kn;
            Phase(SunsetShares, SunsetKeep, null, level, out s, out ks);
            Phase(DuskShares, DuskKeep, null, level, out d, out kd);
            Phase(NightShares, NightKeep, NightPulls, level, out n, out kn);
            double toDusk = 1.0 - Smooth(DuskFrom, SunsetUntil, elevationDeg);
            double toNight = 1.0 - Smooth(NightFrom, DuskUntil, elevationDeg);
            tint = new double[3];
            for (int c = 0; c < 3; c++)
                tint[c] = (s[c] + (d[c] - s[c]) * toDusk) * (1.0 - toNight) + n[c] * toNight;
            kept = (ks + (kd - ks) * toDusk) * (1.0 - toNight) + kn * toNight;
        }

        /// <summary>
        /// The dusk and night tone at a screen luminance (stops) and height (degrees) at a strength (the
        /// row, 1 = as fitted): a grey's change per channel in stops (balanced: a grey keeps its
        /// luminance) and keep - 1, the share of a pixel's own tint kept less one -- the form of
        /// <see cref="Change"/>'s grade. Strength 0 or a sun at GroundFrom and up: all 0.
        /// </summary>
        public static void GroundChange(double stops, double elevationDeg, double strength, out double r, out double g, out double b, out double keep)
        {
            double w = Math.Max(0.0, strength) * GroundShare(elevationDeg);
            r = g = b = keep = 0.0;
            if (w <= 0.0)
                return;

            double[] lo, hi;
            double klo, khi, t;
            if (stops <= GroundMid)
            {
                AtLevel(elevationDeg, 0, out lo, out klo);
                AtLevel(elevationDeg, 1, out hi, out khi);
                t = Math.Max(0.0, Math.Min(1.0, (stops - GroundDark) / (GroundMid - GroundDark)));
            }
            else
            {
                AtLevel(elevationDeg, 1, out lo, out klo);
                AtLevel(elevationDeg, 2, out hi, out khi);
                t = Math.Max(0.0, Math.Min(1.0, (stops - GroundMid) / (GroundHigh - GroundMid)));
            }

            double gr = w * (lo[0] + (hi[0] - lo[0]) * t), gg = w * (lo[1] + (hi[1] - lo[1]) * t), gb = w * (lo[2] + (hi[2] - lo[2]) * t);
            double balance = Math.Log(0.2126 * Math.Pow(2.0, gr) + 0.7152 * Math.Pow(2.0, gg) + 0.0722 * Math.Pow(2.0, gb), 2.0);
            r = gr - balance;
            g = gg - balance;
            b = gb - balance;
            keep = Math.Max(-1.0, w * (klo + (khi - klo) * t - 1.0));
        }

        /// <summary>
        /// The dusk and night tone's table for this height (degrees) and strength, as <see cref="Table"/>'s
        /// (Size entries over From..To stops of the screen's luminance), drawn by RealLight/Tone after the
        /// tone on everything but the sky. All 0 (<see cref="IsIdentity"/>) by day or at strength 0.
        /// </summary>
        public static float[] GroundTable(double elevationDeg, double strength)
        {
            var table = new float[Size * 4];
            for (int i = 0; i < Size; i++)
            {
                double r, g, b, keep;
                GroundChange(From + (To - From) * i / (Size - 1), elevationDeg, strength, out r, out g, out b, out keep);
                table[i * 4] = (float)r;
                table[i * 4 + 1] = (float)g;
                table[i * 4 + 2] = (float)b;
                table[i * 4 + 3] = (float)keep;
            }

            return table;
        }

        // ---- the day tone (the row DayTone, 2026-12-27) ----------------------------------------------
        //
        // Cinematic by day, on everything but the sky, over the same light and materials as Natural: a trace of lavender in the
        // darker midtones (a shaded street), warm ivory in the bright ones (sunlit stone), blacks and whites neutral, and the
        // midtones' colours a little further apart. Each level balanced to a grey's own luminance, so nothing gets lighter or
        // darker. What is cool of itself is not warmed (DayCool: a window full of sky, blue paint, white in the shade): the warm and
        // the cool stand further apart instead. Strong colours keep themselves (DayPure: a sign, a car, foliage half), and so does what stands near the top
        // of the screen's range (DayPeak: a white stays white, no channel clips).

        // By the screen's code (sRGB, of the luminance): a grey's shift per channel (stops) and how much more of its own tint is kept.
        private static readonly double[] DayAt = { 0, 32, 72, 120, 165, 210, 235, 246, 255 };
        private static readonly double[] DayR = { 0, 0, 0.03, 0.05, 0.065, 0.065, 0.03, 0.012, 0 };
        private static readonly double[] DayG = { 0, -0.04, -0.07, -0.04, 0.005, 0, 0, 0, 0 };
        private static readonly double[] DayB = { 0, 0.20, 0.31, 0.16, -0.09, -0.16, -0.075, -0.02, 0 };
        private static readonly double[] DayKeep = { 0, 0, 0.06, 0.12, 0.12, 0.04, 0, 0, 0 };

        /// <summary>Degrees: none of the day tone up to the first (dusk, dawn and the golden light are the look's own), all of it from the second.</summary>
        public const double DayFrom = 8.0, DayFull = 20.0;

        /// <summary>Cloud cover (0..1): the day tone whole up to the first, <see cref="DayOvercast"/> of it from the second.</summary>
        public const double DayFairCover = 0.6, DayHeavyCover = 0.85, DayOvercast = 0.25;

        /// <summary>A colour's purity ((most - least) / most) from which it starts to keep itself, and from which it does whole.</summary>
        public const double DayPureFrom = 0.35, DayPureTo = 0.85;

        /// <summary>How much bluer than red (over the brightest channel) a colour is by which none of the warmth reaches it.</summary>
        public const double DayCool = 0.15;

        /// <summary>The brightest channel (display linear) from which the day tone lets go, and by which it has.</summary>
        public const double DayPeakFrom = 0.90, DayPeakTo = 1.0;

        /// <summary>The day tone's strength: the row (0..2) by the sun's height (degrees) and the cloud cover (0..1).</summary>
        public static double DayStrength(double row, double elevationDeg, double cover)
        {
            if (!(row > 0.0))
                return 0.0;
            return Math.Min(2.0, row) * Smooth(DayFrom, DayFull, elevationDeg) * (1.0 - (1.0 - DayOvercast) * Smooth(DayFairCover, DayHeavyCover, cover));
        }

        /// <summary>The day tone's table at a strength, in <see cref="GroundTable"/>'s form; all 0 at strength 0.</summary>
        public static float[] DayTable(double strength)
        {
            var table = new float[Size * 4];
            if (!(strength > 0.0))
                return table;
            for (int i = 0; i < Size; i++)
            {
                double y = Math.Pow(2.0, From + (To - From) * i / (Size - 1));
                double code = 255.0 * (y <= 0.0031308 ? 12.92 * y : 1.055 * Math.Pow(y, 1.0 / 2.4) - 0.055);
                double r = strength * At(DayAt, DayR, code), g = strength * At(DayAt, DayG, code), b = strength * At(DayAt, DayB, code);
                double balance = Math.Log(0.2126 * Math.Pow(2.0, r) + 0.7152 * Math.Pow(2.0, g) + 0.0722 * Math.Pow(2.0, b), 2.0);
                table[i * 4] = (float)(r - balance);
                table[i * 4 + 1] = (float)(g - balance);
                table[i * 4 + 2] = (float)(b - balance);
                table[i * 4 + 3] = (float)(strength * At(DayAt, DayKeep, code));
            }

            return table;
        }

        /// <summary>How much of the day tone a display-linear colour takes: 1 but for strong colours and near the top of the range.</summary>
        public static double DayTakes(Rgb c)
        {
            double most = Math.Max(c.R, Math.Max(c.G, c.B)), least = Math.Min(c.R, Math.Min(c.G, c.B));
            double pure = (most - least) / Math.Max(most, 1e-5);
            return (1.0 - Smooth(DayPureFrom, DayPureTo, pure)) * (1.0 - Smooth(DayPeakFrom, DayPeakTo, most));
        }

        /// <summary>A display-linear colour through the day tone, as RealLight/Tone draws it.</summary>
        public static Rgb ApplyDay(Rgb c, float[] table)
        {
            double y = c.Luminance, r, g, b, keep;
            Look(y, table, out r, out g, out b, out keep);
            double most = Math.Max(c.R, Math.Max(c.G, c.B));
            double left = 1.0 - Smooth(0.0, DayCool, (c.B - c.R) / Math.Max(most, 1e-5)) * Math.Max(0.0, Math.Min(1.0, (r - b) / 0.1));
            double ly = Math.Max(y, 1e-7);
            var o = new Rgb(c.R * Math.Pow(2.0, r * left + keep * Tint(c.R, ly)), c.G * Math.Pow(2.0, g * left + keep * Tint(c.G, ly)), c.B * Math.Pow(2.0, b * left + keep * Tint(c.B, ly)));
            o = o.Luminance > 1e-12 ? o * (y / o.Luminance) : o;
            double w = DayTakes(c);
            return new Rgb(c.R + (o.R - c.R) * w, c.G + (o.G - c.G) * w, c.B + (o.B - c.B) * w);
        }

        private static double At(double[] at, double[] values, double x)
        {
            for (int k = 1; k < at.Length; k++)
            {
                if (x <= at[k])
                    return values[k - 1] + (values[k] - values[k - 1]) * (x - at[k - 1]) / (at[k] - at[k - 1]);
            }

            return values[values.Length - 1];
        }

        /// <summary>The table at a luminance, linear between its entries.</summary>
        private static void Look(double y, float[] table, out double r, out double g, out double b, out double keep)
        {
            double x = Math.Max(0.0, Math.Min(1.0, (Math.Log(Math.Max(y, 1e-6), 2.0) - From) / (To - From))) * (Size - 1);
            int i = Math.Min((int)Math.Floor(x), Size - 2);
            double f = x - i;
            r = table[i * 4] + (table[(i + 1) * 4] - table[i * 4]) * f;
            g = table[i * 4 + 1] + (table[(i + 1) * 4 + 1] - table[i * 4 + 1]) * f;
            b = table[i * 4 + 2] + (table[(i + 1) * 4 + 2] - table[i * 4 + 2]) * f;
            keep = table[i * 4 + 3] + (table[(i + 1) * 4 + 3] - table[i * 4 + 3]) * f;
        }

        private static double Tint(double channel, double y)
        {
            return Math.Max(-TintLimit, Math.Min(TintLimit, Math.Log(Math.Max(channel, 1e-7) / y, 2.0)));
        }

        private static double Knot(double[] values, double u)
        {
            if (u <= GradeAt[0])
                return values[0];

            for (int k = 1; k < GradeAt.Length; k++)
            {
                if (u <= GradeAt[k])
                    return values[k - 1] + (values[k] - values[k - 1]) * (u - GradeAt[k - 1]) / (GradeAt[k] - GradeAt[k - 1]);
            }

            return values[values.Length - 1];
        }

        private static double Smooth(double a, double b, double x)
        {
            double t = Math.Max(0.0, Math.Min(1.0, (x - a) / (b - a)));
            return t * t * (3.0 - 2.0 * t);
        }
    }
}
