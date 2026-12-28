using System;

namespace RealLight.Lighting
{
    /// <summary>
    /// "Sunlit detail" (the row SunlitDetail; RealLight/Sunlit, <see cref="SunlitLayer"/>), the pure part: when it draws and with what
    /// numbers, and the light's law as the shader has it. Direct sun lands up to three stops over the shade beside it, where the
    /// picture's curve is nearly flat: asphalt, plaster and white paint all came out as one cream. The layer takes part of that lead
    /// back before the curve, pixel by pixel, and draws each sunlit surface's own detail and colour stronger where the curve is flat.
    /// </summary>
    /// <remarks>
    /// The numbers are set against the picture's own curve (Camera, then Tone at 45%, noon; codes measured 2026-12-27): a grey of 0.4 is
    /// drawn at 168 with 55 codes a stop, 1 at 222 with 30, 2.8 at 240 with under 7, 8 at 244 with under 2. Sunlit asphalt sits near 0.8,
    /// pale plaster at 5, white paint at 9: the base's share brings asphalt down about a stop (to where a stop shows again) and the
    /// pale ones about as much: more would take the shadows' own depth from pale walls (a sill's shadow on plaster, 0.72 tried). The gain gives
    /// the pale ones' detail back what is still lost; 4 made plaster look stained.
    /// Durand and Dorsey's base and detail (SIGGRAPH 2002), the base being the light, which the renderer knows.
    /// tools\test-sunlit.ps1.
    /// </remarks>
    public static class Sunlit
    {
        /// <summary>The share of the sun's lead (stops) taken back from a surface the curve still draws apart (asphalt).</summary>
        public const double BaseLow = 0.4;

        /// <summary>The same from a surface on the flat of the curve (white paint).</summary>
        public const double BaseHigh = 0.52;

        /// <summary>How much stronger a pale surface's detail is drawn, a stop of the sun's lead.</summary>
        public const double Gain = 1.75;

        /// <summary>How much fuller a pale surface's own colour is drawn.</summary>
        public const double Colour = 0.45;

        /// <summary>How much stronger the sun's own play on a surface's relief is drawn (from the normals alone: paint has none), a stop of the sun's lead.</summary>
        public const double Relief = 1.2;

        /// <summary>The detail's radius, a share of the picture's height (the same detail at every resolution).</summary>
        public const double Radius = 0.0045;

        /// <summary>The most of the sun's lead the layer takes: under 1, so more sun is never drawn darker.</summary>
        public const double Most = 0.75;

        /// <summary>The sun's height (degrees) up to which nothing is drawn: dawn, dusk and the golden light stay as they are.</summary>
        public const double LowSun = 8.0;

        /// <summary>The sun's height from which it is whole.</summary>
        public const double HighSun = 20.0;

        /// <summary>The cloud cover up to which it is whole (the clouds' own shadows take it off pixel by pixel).</summary>
        public const double FairCover = 0.6;

        /// <summary>The cloud cover from which nothing is drawn: an overcast day stays as it is.</summary>
        public const double HeavyCover = 0.85;

        /// <summary>The layer's strength: the row (0..2) by the sun's height and the cloud cover (0..1); exactly 0 outside them.</summary>
        public static double Strength(double row, double elevation, double cover)
        {
            if (!(row > 0.0))
                return 0.0;
            return Math.Min(2.0, row) * Smooth(LowSun, HighSun, elevation) * (1.0 - Smooth(FairCover, HeavyCover, cover));
        }

        /// <summary>The stops the direct sun adds over the rest of the light, as the factor's law takes them (slope at most 1).</summary>
        public static double Lead(double sun, double rest)
        {
            double x = Math.Log(1.0 + Math.Max(0.0, sun) / Math.Max(1e-3, rest), 2.0);
            return x * x / (x + 0.3);
        }

        /// <summary>
        /// The base's part of the factor on a plain grey surface (no detail, no colour): <paramref name="albedo"/> 0..1 in full sun
        /// <paramref name="full"/> (all the light there with nothing in the sun's way, for the place on the curve).
        /// </summary>
        public static double Factor(double strength, double sun, double rest, double albedo, double full)
        {
            double flat = Smooth(-2.2, 1.2, Math.Log(Math.Max(albedo, 1e-4) * Math.Max(full, 1e-3), 2.0));
            double share = BaseLow + (BaseHigh - BaseLow) * flat;
            return Math.Pow(2.0, -Lead(sun, rest) * Math.Min(Most, Math.Max(0.0, strength) * share));
        }

        private static double Smooth(double from, double to, double x)
        {
            double t = Math.Max(0.0, Math.Min(1.0, (x - from) / (to - from)));
            return t * t * (3.0 - 2.0 * t);
        }
    }
}
