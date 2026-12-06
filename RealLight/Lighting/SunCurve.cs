using System;

namespace RealLight.Lighting
{
    /// <summary>
    /// PURE. The game's sun (Render It!'s) on the real sun's curve through the day: its strength
    /// falls from noon as the real sun's does, never under a share of its own, and its colour is
    /// the real sun's -- held below <see cref="ColourFrom"/> degrees at its colour there.
    /// </summary>
    /// <remarks>
    /// From the light bench and DLSS 5's targets with its tone curve split off (tools\bench.ps1,
    /// tools\dlss5-targets.ps1, 2026-10-24): the shade and the high sun were right, the sunlit side
    /// of a low sun about twice too bright and too warm at every height. The game's sun is still
    /// ~60% of its noon at 3 degrees (DayTime x Render It!'s gradient) where the real one is a few
    /// percent; the light DLSS 5 asks of a sunlit wall fits the real sun from 8 to 25 degrees and
    /// half the game's below. Its colour fits the real sun's from noon down to 10 degrees; lower the
    /// real one turns far too orange (R/G 2.8, B/G 0.03 at 2.7 degrees, where DLSS 5 asks 1.3-1.7
    /// / 0.38-0.50), so it is held at its 10-degree colour (1.52 / 0.41). The bench's 'colour'
    /// system draws this through the same code.
    ///
    /// The real sun goes on the game's noon scale: the share drawn is the real sun's share of its
    /// noon over the game's share of its own, so the noon sun stays the game's (Render It!'s sun
    /// intensity and exposure as the author set them) and only the curve to it is the real one's.
    /// </remarks>
    public static class SunCurve
    {
        /// <summary>Degrees: below, the sun keeps the real sun's colour at this height.</summary>
        public const double ColourFrom = 10.0;

        /// <summary>The game's sunDir.y at noon (m_TimeOfDay 12): the sun at 90 degrees less the latitude.</summary>
        public static double NoonDirY(double latitude)
        {
            return Math.Cos(latitude * Math.PI / 180.0);
        }

        /// <summary>
        /// The game's sun at noon as the shaders get it (linear): UpdateLighting's colour
        /// m_LightColor(0.5) x DayTime and intensity m_Exposure x m_SunIntensity x DayTime, combined
        /// by GraphicsSettings.lightsUseLinearIntensity.
        /// </summary>
        /// <param name="lightColour">m_LightColor.Evaluate(0.5), as stored (gamma).</param>
        public static Rgb GameNoon(Rgb lightColour, double exposure, double sunIntensity, double latitude, bool linearIntensity)
        {
            double dayTime, nightTime, sunsetTime;
            LightFrame.SunTerms(NoonDirY(latitude), out dayTime, out nightTime, out sunsetTime);
            Rgb colour = lightColour * dayTime;
            double intensity = exposure * sunIntensity * dayTime;
            return linearIntensity ? ColourSpace.GammaToLinear(colour) * intensity : ColourSpace.GammaToLinear(colour * intensity);
        }

        /// <summary>
        /// The share of the game's sun drawn at this height: the real clear sun on the game's noon
        /// scale over the game's sun, within [<paramref name="floor"/>, 1]. 1 when there is nothing
        /// to compare (no game sun, no noon).
        /// </summary>
        /// <param name="gameSun">The game's sun's luminance now (linear).</param>
        /// <param name="gameNoon">The game's sun's luminance at noon (<see cref="GameNoon"/>).</param>
        public static double Factor(DaylightTable table, double sunDirY, double gameSun, double noonDirY, double gameNoon, double floor)
        {
            double realNoon = RealSun(table, noonDirY);
            if (!(gameSun > 1e-6) || !(gameNoon > 1e-6) || realNoon <= 1e-6)
                return 1.0;

            double real = RealSun(table, sunDirY) * (gameNoon / realNoon);
            return Math.Min(1.0, Math.Max(floor, real / gameSun));
        }

        /// <summary>
        /// The sun to draw (linear): the game's x <paramref name="factor"/>, and with
        /// <paramref name="realColour"/> in the real sun's colour at max(height, <see cref="ColourFrom"/>),
        /// its luminance kept.
        /// </summary>
        public static Rgb Sun(DaylightTable table, double sunDirY, Rgb gameSun, double factor, bool realColour)
        {
            Rgb sun = gameSun * factor;
            double luminance = sun.Luminance;
            if (!realColour || luminance <= 1e-6)
                return sun;

            Rgb tint, sky;
            table.Sample(Math.Max(Elevation(sunDirY), ColourFrom), out tint, out sky);
            double t = tint.Luminance;
            return t > 1e-9 ? tint * (luminance / t) : sun;
        }

        /// <summary>The real clear sun's luminance at this height (game units, as <see cref="LightFrame.RealSun"/>).</summary>
        private static double RealSun(DaylightTable table, double sunDirY)
        {
            Rgb sun, sky;
            table.Sample(Elevation(sunDirY), out sun, out sky);
            return sun.Luminance * LightFrame.ReferenceSun;
        }

        private static double Elevation(double sunDirY)
        {
            return Math.Asin(Math.Max(-1.0, Math.Min(1.0, sunDirY))) * 180.0 / Math.PI;
        }
    }
}
