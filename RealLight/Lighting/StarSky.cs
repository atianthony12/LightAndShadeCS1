using System;
using System.Collections.Generic;

namespace RealLight.Lighting
{
    /// <summary>
    /// PURE. Light and Shade's stars (2026-11-27, the author: "We missed a major thing: stars. Let's add our own since we control the
    /// sky shader. With sliders of course, intensity, light pollution etc."): the real sky's stars where they stand, each seen
    /// or not by the night's limiting magnitude, which the sky's own brightness sets -- the twilight, the moon, the city's light.
    /// </summary>
    /// <remarks>
    /// THE CATALOGUE is the game's own (DayNightProperties.Starfield, IL 2026-11-27): Resources "StarsData", 9110 records of six
    /// floats -- a unit vector (cos d cos a, cos d sin a, sin d), equinox B1950 by Polaris' 89.0 degrees, then a colour whose
    /// luminance (0.22, 0.707, 0.071) is the star's light: the Yale Bright Star Catalogue (Hoffleit and Warren 1991, 9110 entries,
    /// HR order: HR 2491 Sirius the brightest). Nothing of it is shipped; it is read from the game at a city's load. Its 14
    /// entries that are not stars (novae, clusters, HR 92, 95, 182 ...) all share one position and are left out. The magnitude
    /// from the luminance: V = <see cref="MagnitudeZero"/> - 2.5 log10 L (Sirius -1.46, Vega 0.03, Polaris 1.98 within 0.03).
    /// The game drew only 5.35 to the second magnitude (it dropped Sirius, Canopus, Arcturus and Alpha Centauri).
    ///
    /// THE COLOUR: the catalogue's colours are exaggerated (Betelgeuse b/r 0.014) and carry no B-V; ln(b/r) is mapped back to
    /// B-V by <see cref="ColourIndexFromHue"/> (fitted on 27 named stars), B-V to a temperature by Ballesteros (2012), the
    /// temperature to a chromaticity on the Planckian locus by Kang et al. (2002), and that to linear sRGB at luminance 1: a
    /// star's own colour, never a setting (the 11-14 rule).
    ///
    /// SEEN OR NOT: the sky's brightness along the star's line of sight, in nanolamberts, is the dark sky's
    /// (<see cref="DarkSky"/>, brightening toward the horizon as Krisciunas and Schaefer 1991 have it), the twilight's (Light and
    /// Shade's own atmosphere: <see cref="TwilightZenith"/>), the moon's (Krisciunas and Schaefer 1991) and the city's
    /// (<see cref="PollutionZenith"/>); in magnitudes per square arcsecond it gives the naked eye's limiting magnitude
    /// (<see cref="LimitingMagnitude"/>, the sky-brightness-to-NELM conversion published for the Sky Quality Meter). A star dimmed by the air in front of it
    /// (<see cref="Extinction"/> x the airmass) shows when it is brighter than that. The shader (Stars.shader) evaluates the same
    /// law per star; the editor test checks the two agree.
    /// </remarks>
    public static class StarSky
    {
        // ---- the catalogue ------------------------------------------------------------------------------------------------

        /// <summary>The game's catalogue's record count (the Yale Bright Star Catalogue's entries).</summary>
        public const int CatalogueCount = 9110;

        /// <summary>V = this - 2.5 log10(luminance): Sirius, Vega, Polaris (fitted 2026-11-27).</summary>
        public const double MagnitudeZero = 0.87;

        /// <summary>The position all 14 of the catalogue's non-stars share (raw x, y, z), within <see cref="JunkTolerance"/>.</summary>
        public static readonly double[] JunkPosition = { 0.999939, -0.01116977, -0.004852443 };

        public const double JunkTolerance = 1e-5;

        /// <summary>One star: where it stands (the catalogue's frame, unit), its V magnitude, its colour (linear sRGB at luminance 1), a twinkle phase (0..1).</summary>
        public struct Star
        {
            public double X, Y, Z, Magnitude, Phase;
            public Rgb Colour;
        }

        /// <summary>The game's catalogue (StarsData's bytes) to stars, in its order; the non-stars and any non-finite record left out.</summary>
        public static List<Star> ReadCatalogue(byte[] data)
        {
            var stars = new List<Star>(CatalogueCount);
            if (data == null)
                return stars;
            int count = Math.Min(CatalogueCount, data.Length / 24);
            for (int i = 0; i < count; i++)
            {
                double x = BitConverter.ToSingle(data, i * 24), y = BitConverter.ToSingle(data, i * 24 + 4), z = BitConverter.ToSingle(data, i * 24 + 8);
                double r = BitConverter.ToSingle(data, i * 24 + 12), g = BitConverter.ToSingle(data, i * 24 + 16), b = BitConverter.ToSingle(data, i * 24 + 20);
                if (Math.Abs(x - JunkPosition[0]) < JunkTolerance && Math.Abs(y - JunkPosition[1]) < JunkTolerance && Math.Abs(z - JunkPosition[2]) < JunkTolerance)
                    continue;
                double length = Math.Sqrt(x * x + y * y + z * z);
                double lum = 0.22 * r + 0.707 * g + 0.071 * b;
                if (!(length > 0.5 && length < 1.5) || !(lum > 0.0) || !(r > 0.0) || !(b > 0.0) || double.IsInfinity(lum))
                    continue;
                double bv = ColourIndexFromHue(Math.Log(b / r));
                stars.Add(new Star
                {
                    X = x / length, Y = y / length, Z = z / length,
                    Magnitude = MagnitudeZero - 2.5 * Math.Log10(lum),
                    Colour = ColourOf(TemperatureOf(bv)),
                    Phase = Frac(i * 0.6180339887498949),
                });
            }

            return stars;
        }

        // ln(b/r) of the catalogue's colour -> B-V: knots through the 27 named stars' medians (2026-11-27: Spica -0.23 at 0.63,
        // Rigel -0.03 at 0.97, Sirius / Vega 0.00 at 0.19-0.22, Procyon 0.42 at 0.03, Capella 0.80 at -0.30, Arcturus 1.23 at
        // -1.24, Betelgeuse / Antares 1.83-1.85 at -3.78), decreasing; held at the ends.
        private static readonly double[] HueKnots = { -3.8, -2.5, -1.2, -0.35, 0.0, 0.25, 0.5, 0.9 };
        private static readonly double[] IndexKnots = { 1.85, 1.50, 1.15, 0.75, 0.45, 0.05, -0.10, -0.15 };

        /// <summary>B-V from the catalogue's colour, ln(b/r): piecewise linear through <see cref="HueKnots"/>, held at the ends.</summary>
        public static double ColourIndexFromHue(double lnBOverR)
        {
            if (double.IsNaN(lnBOverR))
                return 0.6;
            if (lnBOverR <= HueKnots[0])
                return IndexKnots[0];
            for (int i = 1; i < HueKnots.Length; i++)
                if (lnBOverR <= HueKnots[i])
                    return IndexKnots[i - 1] + (IndexKnots[i] - IndexKnots[i - 1]) * (lnBOverR - HueKnots[i - 1]) / (HueKnots[i] - HueKnots[i - 1]);
            return IndexKnots[IndexKnots.Length - 1];
        }

        /// <summary>A star's temperature (K) from its B-V: Ballesteros (2012), 4600 (1/(0.92 BV + 1.7) + 1/(0.92 BV + 0.62)).</summary>
        public static double TemperatureOf(double bv)
        {
            bv = Math.Max(-0.4, Math.Min(2.0, bv));
            return 4600.0 * (1.0 / (0.92 * bv + 1.7) + 1.0 / (0.92 * bv + 0.62));
        }

        /// <summary>
        /// A black body's colour (linear sRGB, D65, at luminance 1): its chromaticity on the Planckian locus by Kang et al.'s cubic
        /// splines (2002; 1667-25000 K, held at the ends), to XYZ at Y 1, to sRGB; a channel under 0 held at 0.
        /// </summary>
        public static Rgb ColourOf(double kelvin)
        {
            double t = Math.Max(1667.0, Math.Min(25000.0, kelvin));
            double t2 = t * t, t3 = t2 * t;
            double x = t <= 4000.0
                ? -0.2661239e9 / t3 - 0.2343589e6 / t2 + 0.8776956e3 / t + 0.179910
                : -3.0258469e9 / t3 + 2.1070379e6 / t2 + 0.2226347e3 / t + 0.240390;
            double x2 = x * x, x3 = x2 * x;
            double y = t <= 2222.0
                ? -1.1063814 * x3 - 1.34811020 * x2 + 2.18555832 * x - 0.20219683
                : t <= 4000.0
                    ? -0.9549476 * x3 - 1.37418593 * x2 + 2.09137015 * x - 0.16748867
                    : 3.0817580 * x3 - 5.87338670 * x2 + 3.75112997 * x - 0.37001483;
            double bx = x / y, bz = (1.0 - x - y) / y;
            double r = Math.Max(0.0, 3.2406 * bx - 1.5372 - 0.4986 * bz);
            double g = Math.Max(0.0, -0.9689 * bx + 1.8758 + 0.0415 * bz);
            double b = Math.Max(0.0, 0.0557 * bx - 0.2040 + 1.0570 * bz);
            var c = new Rgb(r, g, b);
            return c * (1.0 / Math.Max(c.Luminance, 1e-9));
        }

        // ---- the fainter stars --------------------------------------------------------------------------------------------

        /// <summary>The catalogue is whole to about this magnitude; fainter stars are made (<see cref="Faint"/>) down to <see cref="FaintestMagnitude"/>.</summary>
        public const double CatalogueComplete = 6.5;

        /// <summary>The faintest drawn: past a pristine sky's limit (7.6).</summary>
        public const double FaintestMagnitude = 7.8;

        /// <summary>Stars brighter than m over the whole sky: log10 N = <see cref="CountSlope"/> m + <see cref="CountZero"/> (1.3: 19, 3: 174, 6: 4.8k, 8: 44k).</summary>
        public const double CountSlope = 0.48, CountZero = 0.8;

        public static double CountBrighterThan(double magnitude)
        {
            return Math.Pow(10.0, CountSlope * magnitude + CountZero);
        }

        /// <summary>
        /// The stars past the catalogue (<see cref="CatalogueComplete"/> to <see cref="FaintestMagnitude"/>), made once with a fixed
        /// seed: their count by <see cref="CountBrighterThan"/>, their magnitudes by its inverse, three times as many along the
        /// galactic plane as at its poles (exp(-|b| / 12 deg)), their colour index about 0.7 (sd 0.35).
        /// </summary>
        public static List<Star> Faint(int seed)
        {
            var random = new Random(seed);
            int count = (int)Math.Round(CountBrighterThan(FaintestMagnitude) - CountBrighterThan(CatalogueComplete));
            var stars = new List<Star>(count);
            double nLo = CountBrighterThan(CatalogueComplete), nHi = CountBrighterThan(FaintestMagnitude);
            double[] pole = GalacticPole, centre = GalacticCentre;
            while (stars.Count < count)
            {
                // Uniform on the sphere, kept by the plane's weight.
                double z = 2.0 * random.NextDouble() - 1.0, phi = 2.0 * Math.PI * random.NextDouble();
                double s = Math.Sqrt(Math.Max(0.0, 1.0 - z * z));
                double x = s * Math.Cos(phi), y = s * Math.Sin(phi);
                double sinB = x * pole[0] + y * pole[1] + z * pole[2];
                double b = Math.Asin(Math.Max(-1.0, Math.Min(1.0, sinB))) * 180.0 / Math.PI;
                if (random.NextDouble() * 3.0 > 1.0 + 2.0 * Math.Exp(-Math.Abs(b) / 12.0))
                    continue;
                double n = nLo + (nHi - nLo) * random.NextDouble();
                double m = (Math.Log10(n) - CountZero) / CountSlope;
                double u1 = Math.Max(1e-12, random.NextDouble()), u2 = random.NextDouble();
                double bv = 0.7 + 0.35 * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
                stars.Add(new Star { X = x, Y = y, Z = z, Magnitude = m, Colour = ColourOf(TemperatureOf(bv)), Phase = random.NextDouble() });
            }

            return stars;
        }

        // ---- the galaxy ---------------------------------------------------------------------------------------------------

        /// <summary>
        /// The galactic frame in the catalogue's (B1950): the north galactic pole at RA 192.25, Dec +27.4 and the centre at RA
        /// 265.6, Dec -28.92 (the IAU's 1958 system, Blaauw et al. 1960).
        /// </summary>
        public static readonly double[] GalacticPole = Unit(192.25, 27.4);

        public static readonly double[] GalacticCentre = Orthogonal(Unit(265.6, -28.92), GalacticPole);

        /// <summary>Toward galactic longitude 90 (Cygnus): pole x centre.</summary>
        public static readonly double[] GalacticNinety = Cross(GalacticPole, GalacticCentre);

        /// <summary>The Milky Way's surface brightness at its brightest (the Sagittarius star clouds) against the dark sky's at the zenith.</summary>
        public const double MilkyWayPeak = 1.5;

        /// <summary>
        /// The Milky Way's surface brightness against the dark sky's at the zenith (no dust lanes or star clouds: the shader adds
        /// those), at galactic longitude l and latitude b (degrees): a band of half-width 6 deg widening to 12 at the bulge,
        /// brightest toward the centre (a Gaussian of 50 deg over a floor of 0.25).
        /// </summary>
        public static double MilkyWay(double lDeg, double bDeg)
        {
            double l = lDeg - 360.0 * Math.Floor((lDeg + 180.0) / 360.0);
            double toward = Math.Exp(-(l * l) / (2.0 * 50.0 * 50.0));
            double width = 6.0 + 6.0 * Math.Exp(-(l * l) / (2.0 * 20.0 * 20.0));
            return MilkyWayPeak * (0.25 + 0.75 * toward) * Math.Exp(-(bDeg * bDeg) / (2.0 * width * width));
        }

        // ---- the sky's brightness -----------------------------------------------------------------------------------------

        /// <summary>The atmosphere's extinction in V, magnitudes per airmass (a clear site).</summary>
        public const double Extinction = 0.2;

        /// <summary>The dark sky at the zenith, V mag per square arcsecond (airglow, zodiacal light, faint stars).</summary>
        public const double DarkSkyZenith = 21.9;

        /// <summary>nanolamberts per cd/m2 (1 L = 1e4 / pi cd/m2).</summary>
        public const double NanolambertsPerNit = Math.PI * 1e5;

        /// <summary>The airmass along a line of sight sin(height) up: Krisciunas and Schaefer's (1 - 0.96 sin^2 Z)^-1/2 (5 at the horizon).</summary>
        public static double Airmass(double sinHeight)
        {
            double cos2 = Math.Max(0.0, Math.Min(1.0, sinHeight * sinHeight));
            return 1.0 / Math.Sqrt(1.0 - 0.96 * (1.0 - cos2));
        }

        /// <summary>V mag per square arcsecond to nanolamberts: 34.08 exp(20.7233 - 0.92104 V) (Krisciunas and Schaefer 1991).</summary>
        public static double Nanolamberts(double magPerArcsec2)
        {
            return 34.08 * Math.Exp(20.7233 - 0.92104 * magPerArcsec2);
        }

        /// <summary>Nanolamberts to V mag per square arcsecond (the inverse of <see cref="Nanolamberts"/>).</summary>
        public static double MagPerArcsec2(double nanolamberts)
        {
            return (20.7233 - Math.Log(Math.Max(nanolamberts, 1e-6) / 34.08)) / 0.92104;
        }

        /// <summary>The dark sky along a line of sight (nL): its zenith's x 10^(-0.4 k (X - 1)) x X (Krisciunas and Schaefer 1991).</summary>
        public static double DarkSky(double sinHeight)
        {
            double x = Airmass(sinHeight);
            return Nanolamberts(DarkSkyZenith) * Math.Pow(10.0, -0.4 * Extinction * (x - 1.0)) * x;
        }

        // The zenith's luminance over the sun's light at 60 degrees (1/sr), sun 0 .. -11 a degree apart: Light and Shade's own
        // atmosphere (Atmosphere / AtmosphereSky, visibility 100 km, haze 0, ground 0.4; tools\test-atmosphere's tables read back
        // 2026-11-27). Under -11 its tables end (a floor of 7e-9): carried on at the -10..-11 fall.
        private static readonly double[] TwilightTable =
        {
            1.510702e-3, 9.253219e-4, 4.961298e-4, 2.225781e-4, 8.113075e-5, 2.365895e-5, 5.686492e-6,
            1.469364e-6, 3.760387e-7, 1.111997e-7, 3.692876e-8, 1.806934e-8,
        };

        /// <summary>The sun's light at 60 degrees up, lux: the unit of <see cref="TwilightTable"/>.</summary>
        public const double SunLux = 1.0e5;

        /// <summary>
        /// The twilight's zenith (nL) with the sun at this height: Light and Shade's atmosphere's (<see cref="TwilightTable"/>, log
        /// interpolated), carried on under -11 at its last fall (x 0.49 a degree); held at 0 above it (no stars are drawn then).
        /// </summary>
        public static double TwilightZenith(double sunDeg)
        {
            double ratio;
            double i = -Math.Min(0.0, sunDeg);
            int last = TwilightTable.Length - 1;
            if (i >= last)
            {
                double fall = Math.Log(TwilightTable[last - 1] / TwilightTable[last]);
                ratio = TwilightTable[last] * Math.Exp(-fall * (i - last));
            }
            else
            {
                int k = (int)Math.Floor(i);
                double t = i - k;
                ratio = Math.Exp(Math.Log(TwilightTable[k]) * (1.0 - t) + Math.Log(TwilightTable[k + 1]) * t);
            }

            return ratio * SunLux * NanolambertsPerNit;
        }

        /// <summary>
        /// The moon's light scattered toward a line of sight (nL): Krisciunas and Schaefer (1991): f(rho) I* 10^(-0.4 k
        /// X(Zm)) (1 - 10^(-0.4 k X(Z))), f(rho) = 10^5.36 (1.06 + cos^2 rho) + 10^(6.15 - rho / 40), I* = 10^(-0.4 (3.84 + 0.026
        /// |alpha| + 4e-9 alpha^4)); rho held at 10 degrees and over (their fit's range); none with the moon set, fading in over
        /// its last 2 degrees.
        /// </summary>
        /// <param name="cosRho">The cosine of the angle from the moon.</param>
        /// <param name="sinHeight">The line of sight's sin(height).</param>
        /// <param name="moonSinHeight">The moon's sin(height).</param>
        /// <param name="phaseAngleDeg">0 full .. 180 new.</param>
        public static double MoonSky(double cosRho, double sinHeight, double moonSinHeight, double phaseAngleDeg)
        {
            double up = Smooth((moonSinHeight + 0.035) / 0.035);
            if (!(up > 0.0))
                return 0.0;
            double rho = Math.Max(10.0, Math.Acos(Math.Max(-1.0, Math.Min(1.0, cosRho))) * 180.0 / Math.PI);
            double c = Math.Cos(rho * Math.PI / 180.0);
            double a = Math.Abs(phaseAngleDeg);
            double istar = Math.Pow(10.0, -0.4 * (3.84 + 0.026 * a + 4e-9 * a * a * a * a));
            double f = Math.Pow(10.0, 5.36) * (1.06 + c * c) + Math.Pow(10.0, 6.15 - rho / 40.0);
            double xm = Airmass(Math.Max(0.0, moonSinHeight)), x = Airmass(sinHeight);
            return up * f * istar * Math.Pow(10.0, -0.4 * Extinction * xm) * (1.0 - Math.Pow(10.0, -0.4 * Extinction * x));
        }

        /// <summary>The "Light pollution" slider's sky at the zenith: from the dark sky's 21.9 (0) brighter by this many magnitudes at 1 (a city centre: 17.4).</summary>
        public const double PollutionRange = 4.5;

        /// <summary>
        /// The city's light at the zenith (nL) for the slider (0..1) and how built up the land round the camera is (CityLights'
        /// share, 0..1: x 0.6 bare, x 1 at its densest): the zenith brighter by <see cref="PollutionRange"/> x that magnitudes.
        /// </summary>
        public static double PollutionZenith(double pollution, double cityShare)
        {
            double p = Math.Max(0.0, Math.Min(1.0, pollution)) * (0.6 + 0.4 * Math.Max(0.0, Math.Min(1.0, cityShare)));
            return Nanolamberts(DarkSkyZenith) * (Math.Pow(10.0, 0.4 * PollutionRange * p) - 1.0);
        }

        /// <summary>The naked eye's limiting magnitude under a sky this bright (V mag/arcsec2): 7.93 - 5 log10(10^(4.316 - S / 5) + 1) (the sky-brightness-to-NELM conversion published for the Sky Quality Meter).</summary>
        public static double LimitingMagnitude(double magPerArcsec2)
        {
            return 7.93 - 5.0 * Math.Log10(Math.Pow(10.0, 4.316 - magPerArcsec2 / 5.0) + 1.0);
        }

        /// <summary>What sets the night's sky, the CPU's and the shader's (Stars.shader's _RLStarSky*).</summary>
        public struct Night
        {
            /// <summary>The twilight's and the city's light at the zenith (nL); each is x the airmass along a line of sight.</summary>
            public double Twilight, Pollution;

            /// <summary>Toward the moon (world, unit), its phase angle (0 full .. 180 new); none drawn when <see cref="MoonOn"/> is false.</summary>
            public double MoonX, MoonY, MoonZ, MoonPhase;

            public bool MoonOn;
        }

        /// <summary>The sky's brightness along a line of sight (world, unit, y up), nL.</summary>
        public static double SkyAt(Night night, double x, double y, double z)
        {
            double airmass = Airmass(y);
            double sky = DarkSky(y) + (night.Twilight + night.Pollution) * airmass;
            if (night.MoonOn)
                sky += MoonSky(x * night.MoonX + y * night.MoonY + z * night.MoonZ, y, night.MoonY, night.MoonPhase);
            return sky;
        }

        /// <summary>
        /// The limiting magnitude along a line of sight, held against a star's catalogue magnitude: the air's dimming past the
        /// zenith's taken off (the limit is reckoned in catalogue magnitudes of stars overhead, their airmass-1 dimming in it).
        /// </summary>
        public static double LimitAt(Night night, double x, double y, double z)
        {
            return LimitingMagnitude(MagPerArcsec2(SkyAt(night, x, y, z))) - Extinction * (Airmass(y) - 1.0);
        }

        /// <summary>How much of a star of magnitude m shows against a limit: none 0.25 fainter than it, all 0.5 brighter (a smoothstep).</summary>
        public static double Seen(double magnitude, double limit)
        {
            return Smooth((limit + 0.25 - magnitude) / 0.75);
        }

        /// <summary>Over the horizon: none 0.6 deg below, all 1.7 deg up.</summary>
        public static double OverHorizon(double sinHeight)
        {
            return Smooth((sinHeight + 0.01) / 0.04);
        }

        // ---- how a star is shown ------------------------------------------------------------------------------------------

        /// <summary>
        /// A star at the limit, shown this much over the sky behind it (display linear); the brightest (<see cref="Brightest"/>)
        /// at <see cref="Cap"/> (a full moon's highlands are shown at 0.72, Moon.Shown), or at <see cref="CapOfCurve"/> of the
        /// most the curve shows if that is less (the game's own tonemapper ends at 0.91).
        /// </summary>
        public const double AtLimit = 0.035, Cap = 0.8, CapOfCurve = 0.95;

        /// <summary>The magnitude shown at <see cref="Cap"/> (Sirius' class); brighter ones grow instead.</summary>
        public const double Brightest = -1.0;

        /// <summary>The Milky Way at a contrast of 1 (its light as bright as the sky's), shown this much over the sky.</summary>
        public const double MilkyWayShown = 0.12;

        /// <summary>
        /// A star's peak radiance (scene, before the brightness slider) at magnitude m against a limit: from
        /// <paramref name="atLimit"/> at the limit to <paramref name="cap"/> at <see cref="Brightest"/>, even in log between (so
        /// a magnitude is a fixed ratio whatever the limit), held at the cap above, x <see cref="Seen"/>.
        /// </summary>
        public static double Peak(double magnitude, double limit, double atLimit, double cap)
        {
            double t = Math.Max(0.0, Math.Min(1.0, (limit - magnitude) / Math.Max(limit - Brightest, 0.5)));
            return atLimit * Math.Pow(cap / Math.Max(atLimit, 1e-12), t) * Seen(magnitude, limit);
        }

        /// <summary>
        /// The radiance added over <paramref name="behind"/> that <paramref name="shown"/> (a grey's display value from its
        /// radiance) shows <paramref name="delta"/> brighter; <paramref name="absolute"/>: shown AT delta instead. Bisected in log
        /// over 1e-6..1e4; the largest when it never gets there.
        /// </summary>
        public static double Over(Func<double, double> shown, double behind, double delta, bool absolute)
        {
            behind = Math.Max(0.0, behind);
            double target = absolute ? delta : shown(behind) + delta;
            double lo = Math.Log(1e-6), hi = Math.Log(1e4);
            if (shown(behind + Math.Exp(hi)) < target)
                return Math.Exp(hi);
            if (shown(behind + Math.Exp(lo)) >= target)
                return Math.Exp(lo);
            for (int i = 0; i < 60; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (shown(behind + Math.Exp(mid)) < target)
                    lo = mid;
                else
                    hi = mid;
            }

            return Math.Exp(0.5 * (lo + hi));
        }

        /// <summary>The brightest star's radiance over <paramref name="behind"/>: shown at <see cref="Cap"/>, or <see cref="CapOfCurve"/> of the curve's most (its value at +1e4) if less -- never the bisection's 1e4.</summary>
        public static double CapOver(Func<double, double> shown, double behind)
        {
            double most = shown(Math.Max(0.0, behind) + 1e4);
            return Over(shown, behind, Math.Min(Cap, CapOfCurve * most), true);
        }

        /// <summary>
        /// Scintillation's spread at this airmass for the "Twinkle" slider (1 = as fitted): 0.08 at the zenith x X^1.75 (it grows with
        /// the airmass: Dravins et al. 1997; the exponent Light and Shade's), at most 0.6.
        /// </summary>
        public static double Twinkle(double airmass, double slider)
        {
            return Math.Max(0.0, slider) * Math.Min(0.6, 0.08 * Math.Pow(Math.Max(1.0, airmass), 1.75));
        }

        // ---- where the stars stand ----------------------------------------------------------------------------------------

        /// <summary>Days in the year the sun moves once round the sky against the stars in.</summary>
        public const double Year = 365.2422;

        /// <summary>
        /// The sun's right ascension (degrees, 0..360) after this many of the game's days: 0 (the March equinox -- the game's sun
        /// is on the celestial equator) at a city's first day, a turn a year: the stars rise four minutes earlier every night.
        /// </summary>
        public static double SunRightAscension(double cycles)
        {
            return 360.0 * Frac(cycles / Year);
        }

        /// <summary>
        /// Where the catalogue's axes go in the game's sky before its turn (the moon's frame, MoonOverlay: the celestial pole on
        /// +x, the sun at (0, 0, -1), the sky turning about +x): the sun's right ascension to (0, 0, -1), 90 degrees east of it to
        /// (0, -1, 0) (where the sun stands a quarter day earlier: what rises later is east), the pole to (1, 0, 0). Columns for x,
        /// y, z: the world's = the game's sun turn (pole x Euler(turn, 0, 0)) of each.
        /// </summary>
        public static void Axes(double sunRaDeg, out double[] x, out double[] y, out double[] z)
        {
            double a = sunRaDeg * Math.PI / 180.0;
            double s = Math.Sin(a), c = Math.Cos(a);
            x = new[] { 0.0, s, -c };
            y = new[] { 0.0, -c, -s };
            z = new[] { 1.0, 0.0, 0.0 };
        }

        // ---- helpers ------------------------------------------------------------------------------------------------------

        public static double Smooth(double t)
        {
            t = Math.Max(0.0, Math.Min(1.0, t));
            return t * t * (3.0 - 2.0 * t);
        }

        private static double Frac(double v)
        {
            return v - Math.Floor(v);
        }

        private static double[] Unit(double raDeg, double decDeg)
        {
            double a = raDeg * Math.PI / 180.0, d = decDeg * Math.PI / 180.0;
            return new[] { Math.Cos(d) * Math.Cos(a), Math.Cos(d) * Math.Sin(a), Math.Sin(d) };
        }

        private static double[] Orthogonal(double[] v, double[] n)
        {
            double k = v[0] * n[0] + v[1] * n[1] + v[2] * n[2];
            double[] o = { v[0] - k * n[0], v[1] - k * n[1], v[2] - k * n[2] };
            double l = Math.Sqrt(o[0] * o[0] + o[1] * o[1] + o[2] * o[2]);
            return new[] { o[0] / l, o[1] / l, o[2] / l };
        }

        private static double[] Cross(double[] a, double[] b)
        {
            return new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
        }
    }
}
