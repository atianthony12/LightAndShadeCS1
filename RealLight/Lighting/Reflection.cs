using System;

namespace RealLight.Lighting
{
    /// <summary>
    /// PURE. "Reflections of the real sky" (step 6 of the overhaul, 2026-10-24): what the game's
    /// surfaces reflect, in place of the map theme's fixed daytime cubemap. <see cref="ReflectionCube"/>
    /// draws it into a cube (RealLight/SkyReflection, the same per texel) that stands in for the
    /// theme's while the main camera draws.
    /// </summary>
    /// <remarks>
    /// WHAT THE GAME DOES (the D3D11 disassembly of its shaders, 2026-10-24; Real Glass's findings of
    /// 2026-10-01 agree): one global cube, _EnvironmentCubemap = RenderProperties.m_cubemap, set ONCE
    /// when the map theme's properties load -- for Sunny "Enviroment map SE", 1024 px sRGB, a pale hazy
    /// day: overhead 0.12, 30-60 degrees 0.20, the horizon 0.50, just below it 0.65, the ground 0.28-0.42
    /// (linear luminance, decoded from sharedassets12.assets). The buildings (and their far groups),
    /// props, vehicles and citizens sample it along the view reflected about the normal, raw, with a
    /// blur of 8 (1 - s) mips and a weight of 0.2 s (albedo + 0.25), s the asset's specular map
    /// (1 - _XYSMap.b); roads and terrain only when wet. That reflection R goes into the final pass
    /// TWICE: (light buffer + SH) x (albedo + R + ...) + R + ... -- lit by the surface's own light, and
    /// once more as a glow. By day the light wins; at night the glow does: shiny things show the noon
    /// picture.
    ///
    /// WHAT LIGHT AND SHADE PUTS THERE: above the horizon the real sky as its model gives it (no look:
    /// the look is for the sky that skips the colour LUT; a reflection goes through it, as the air
    /// does), under the cloud; at night and through the twilight, as the sky fades, the sky the
    /// shade's own light comes from, brighter overhead as the CIE overcast sky is (Moon & Spencer
    /// 1942). Below the horizon the city: the walls across a street lit as the light draws them (the
    /// sun on them out of the opposite row's shadow, the shade on a wall; the street-canyon walls of
    /// <see cref="LightFrame"/>), fading into the horizon's sky over a few degrees. All of it divided
    /// by (1 + the shade on a wall), per channel: the game multiplies it by (1 + the surface's light),
    /// so a shaded wall then reflects exactly this light, x the game's own reflectance (0.2 s (albedo
    /// + 0.25): about 4% for s = 0.3, 7% for glass -- a real dielectric's). Under the author's
    /// settings (tools\test-light.ps1) that lands on the theme's own brightness by day with nothing
    /// fitted: the whole cube 0.38-0.50 against 0.34, the half below 0.31-0.36 against 0.39, overhead
    /// 0.19-0.32 against 0.12 (sun 10-51 degrees). At sunset the city below dims (0.14 at 3 degrees)
    /// and the horizon round the sun turns orange; at night the city below is 0.05 where the theme's
    /// noon picture stays 0.39, and the sky above the shade's own (0.34 overhead).
    /// </remarks>
    public static class Reflection
    {
        /// <summary>The sine of the depression over which the city fades into the horizon's sky (to 1/e): about 3 degrees.</summary>
        public const double HorizonHaze = 0.05;

        /// <summary>
        /// The cube's gain per channel: strength / (1 + the shade on a wall). The game lights the
        /// reflection by (1 + its surface's light), so a wall in the shade reflects the cube's light
        /// x strength.
        /// </summary>
        public static Rgb Gain(Rgb wallShade, double strength)
        {
            double s = Math.Max(0.0, strength);
            return new Rgb(s / (1.0 + Math.Max(0.0, wallShade.R)), s / (1.0 + Math.Max(0.0, wallShade.G)),
                           s / (1.0 + Math.Max(0.0, wallShade.B)));
        }

        /// <summary>
        /// ... and in the wet (2026-12-28, a player: "Sky override option causes roads and foliage to turn white in rain").
        /// Roads and terrain reflect the cube only when wet, and they lie level: they get more light than a wall, and the
        /// game multiplies their reflection by (1 + all of it), so the wall's gain drew a wet road up to several times as bright as
        /// the sky it mirrors. As the ground gets wet the gain goes over to 1 / (1 + the light on level ground), and a
        /// level surface reflects the cube's light x strength, as a wall does when dry. Never above the wall's; dry, the wall's
        /// exactly. Light and Shade's materials divide the gain out again, so it changes nothing in them.
        /// </summary>
        /// <param name="wallShade">The shade on a wall.</param>
        /// <param name="levelLight">The sky's light and the sun's on level ground.</param>
        /// <param name="wetness">The ground's wetness (WeatherManager.m_groundWetness), 0..1.</param>
        public static Rgb Gain(Rgb wallShade, Rgb levelLight, double wetness, double strength)
        {
            double w = wetness > 0.0 ? Math.Min(1.0, wetness) : 0.0;
            return Gain(new Rgb(Wetter(wallShade.R, levelLight.R, w), Wetter(wallShade.G, levelLight.G, w), Wetter(wallShade.B, levelLight.B, w)), strength);
        }

        private static double Wetter(double wall, double level, double wetness)
        {
            return wall + Math.Max(0.0, level - wall) * wetness;
        }

        /// <summary>
        /// The light on level ground for <see cref="Gain(Rgb, Rgb, double, double)"/>: the sky's, and the drawn sun's by its
        /// height; where the clouds' shadows are drawn (Volumetric Weather) the share of it they let through, on average.
        /// </summary>
        public static Rgb LevelLight(Rgb up, Rgb sun, double sunDirY, bool cloudShadowsDrawn, double beamGain)
        {
            double share = Math.Max(0.0, Math.Min(1.0, sunDirY)) * (cloudShadowsDrawn ? Math.Max(0.0, Math.Min(1.0, beamGain)) : 1.0);
            return new Rgb(up.R + sun.R * share, up.G + sun.G * share, up.B + sun.B * share);
        }
        /// <summary>
        /// The city below the horizon: a wall across the street (LightFrame's WallColour x WallAlbedo)
        /// lit by the sun on a wall averaged round the compass (cos h / pi) where the opposite row
        /// leaves it lit (WallSunlit), and by the shade on a wall.
        /// </summary>
        public static Rgb City(Rgb sun, double sunDirY, Rgb wallShade)
        {
            double sinH = Math.Max(-1.0, Math.Min(1.0, sunDirY));
            double onWall = sinH > 0.0 ? Math.Sqrt(1.0 - sinH * sinH) / Math.PI * LightFrame.WallSunlit : 0.0;
            Rgb c = LightFrame.WallColour * LightFrame.WallAlbedo;
            return new Rgb(c.R * (sun.R * onWall + wallShade.R), c.G * (sun.G * onWall + wallShade.G), c.B * (sun.B * onWall + wallShade.B));
        }

        /// <summary>
        /// The sky the shade's light comes from, at this height: the CIE overcast sky's shape, L(h) =
        /// 9/7 E (1 + 2 sin h) / 3, its cosine-weighted mean over the sky = E, the light an up-facing
        /// surface gets.
        /// </summary>
        public static Rgb ShadeSky(Rgb up, double sinElevation)
        {
            return up * (3.0 * (1.0 + 2.0 * Math.Max(0.0, Math.Min(1.0, sinElevation))) / 7.0);
        }

        /// <summary>
        /// The cube along a unit direction, x the gain. daySky(dir, height) is the real sky as the
        /// shader's RLSkyModelAt + RLUnderCloud give it (at the direction's own height, or 0 for the
        /// horizon below it); dayWeight how much of the real sky shows (0 at night or with it not
        /// drawn: the shade's sky alone).
        /// </summary>
        public static Rgb Along(double[] dir, Func<double[], double, Rgb> daySky, double dayWeight, Rgb up, Rgb city, Rgb gain)
        {
            double y = dir[1];
            double w = Math.Max(0.0, Math.Min(1.0, dayWeight));
            Rgb sky = Rgb.Lerp(ShadeSky(up, y), w > 0.0 ? daySky(dir, Math.Max(0.0, y)) : Rgb.Zero, w);
            Rgb horizon = Rgb.Lerp(ShadeSky(up, 0.0), w > 0.0 ? daySky(dir, 0.0) : Rgb.Zero, w);
            Rgb below = Rgb.Lerp(city, horizon, Math.Exp(Math.Min(0.0, y) / HorizonHaze));
            Rgb c = y >= 0.0 ? sky : below;
            return new Rgb(c.R * gain.R, c.G * gain.G, c.B * gain.B);
        }

        /// <summary>
        /// <see cref="Along(double[], Func{double[], double, Rgb}, double, Rgb, Rgb, Rgb)"/> with the real
        /// sky as the shader's RLSkyModelAt and RLUnderCloud give it: this model, x the
        /// sky's brightness, toward the overcast sky under this cover (<see cref="Horizon.UnderCloud"/>).
        /// A null model: the shade's sky alone.
        /// </summary>
        public static Rgb Along(double[] dir, RealSky sky, double[] sunDir, double brightness, double cover, Rgb cloudLight,
                                double dayWeight, Rgb up, Rgb city, Rgb gain)
        {
            return Along(dir, sky, sunDir, brightness, cover, cloudLight, dayWeight, up, city, gain, default(SkyStyle.Values));
        }

        /// <summary>... with the Cinematic look's sky (<see cref="SkyStyle"/>) on it as the shader's RLSkyColourAt draws it: a reflection is an image of the sky above.</summary>
        public static Rgb Along(double[] dir, RealSky sky, double[] sunDir, double brightness, double cover, Rgb cloudLight,
                                double dayWeight, Rgb up, Rgb city, Rgb gain, SkyStyle.Values style)
        {
            Func<double[], double, Rgb> daySky = (d, h) => sky == null ? Rgb.Zero
                : Horizon.UnderCloud(SkyStyle.Drawn(sky, d, sunDir, h, brightness, style), h, cover, cloudLight);
            return Along(dir, daySky, sky == null ? 0.0 : dayWeight, up, city, gain);
        }
    }
}
