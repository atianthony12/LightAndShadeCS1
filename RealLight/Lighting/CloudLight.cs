using System;

namespace RealLight.Lighting
{
    /// <summary>
    /// PURE. How much brighter Volumetric Weather's clouds are lit while Light and Shade's sky is drawn
    /// (published by <see cref="GameAmbient.PublishCloudLight"/>; why: see GameAmbient).
    /// </summary>
    public static class CloudLight
    {
        /// <summary>The highest multiplier ever published: a guard against a degenerate light.</summary>
        public const double Max = 16.0;

        /// <summary>
        /// The sun a light really is over the one Volumetric Weather takes it for (colour.linear x
        /// intensity), by luminance, within [1, <see cref="Max"/>]; 1 when the game's lights combine in
        /// linear space or the light is off. <paramref name="actual"/> is the light as the game draws
        /// it (LightController.LinearOf).
        /// </summary>
        public static double Ratio(Rgb colour, double intensity, Rgb actual, bool linearIntensity)
        {
            if (linearIntensity || intensity <= 0.0)
                return 1.0;

            double assumed = ColourSpace.GammaToLinear(colour).Luminance * intensity;
            if (assumed < 1e-6 || actual.Luminance <= 0.0)
                return 1.0;

            return Math.Max(1.0, Math.Min(Max, actual.Luminance / assumed));
        }

        /// <summary>
        /// Degrees: the multiplier is read from here up and held below, as the follow scale is
        /// (LightFrame.FollowFrom): the real sky keeps that scale into its twilight, and so must the
        /// clouds in front of it. Until 2026-10-26 it was read every frame and eased by the sky's
        /// daytime opacity -- x1 just under the horizon, where the twilight sky is still drawn at the
        /// day's scale: the clouds, lit by the game's own dimming twilight, went black against it (the
        /// author: "way too black"); it is now eased by the real sky's weight (1 down to -9 degrees
        /// with one atmosphere's twilight, none by -12).
        /// </summary>
        public const double HoldFrom = 10.0;

        /// <summary>The multiplier eased in with the real sky's weight (0..1).</summary>
        public static double Eased(double ratio, double opacity)
        {
            return 1.0 + (ratio - 1.0) * Math.Max(0.0, Math.Min(1.0, opacity));
        }

        /// <summary>
        /// Degrees: the moon lights the clouds as brightly as it lights the city (its own
        /// <see cref="Ratio"/>) from <see cref="MoonUpFull"/> up, not at all from
        /// <see cref="MoonUpFrom"/> down. 2026-11-15: only the sun's ratio was published, eased out
        /// with the real sky's weight (gone by -12 degrees), so the moonlit clouds the author liked
        /// at 18:51 (x3.91, the twilight's share) fell to the game's x1 a few minutes later -- the
        /// moon unchanged, its light on the clouds a third. The moon's own light is about x3.2 its
        /// colour.linear x intensity, the same mismatch as the sun's.
        /// </summary>
        public const double MoonUpFrom = -1.0, MoonUpFull = 3.0;

        /// <summary>Volumetric Weather's cover (0..1): from <see cref="OvercastFrom"/> up the moon's share fades, none at <see cref="OvercastFull"/> (a full overcast hides the moon).</summary>
        public const double OvercastFrom = 0.75, OvercastFull = 1.0;

        /// <summary>How much of the moon's own ratio reaches the clouds: by its height over the horizon, none under a full overcast.</summary>
        public static double MoonShare(double moonElevationDeg, double cover)
        {
            return Smooth(MoonUpFrom, MoonUpFull, moonElevationDeg) * (1.0 - Smooth(OvercastFrom, OvercastFull, cover));
        }

        /// <summary>
        /// The clouds' multiplier: the sun's (held, eased by the real sky's weight) or the moon's (its
        /// own ratio on <see cref="MoonShare"/>), whichever is the larger -- no dip as the twilight sky
        /// goes and the moon takes over.
        /// </summary>
        public static double WithMoon(double sunTerm, double moonRatio, double moonShare)
        {
            return Math.Max(sunTerm, Eased(moonRatio, moonShare));
        }

        /// <summary>Degrees: the real sky's hue on the clouds' shade fades in below <see cref="HueTo"/>, all of it from <see cref="HueFrom"/> down to <see cref="HueNight"/>, gone by <see cref="HueGone"/>.</summary>
        public const double HueTo = 12.0, HueFrom = 4.0, HueNight = -12.0, HueGone = -18.0;

        /// <summary>How much of the real sky's hue the clouds' shade takes at this sun's height: the twilight band, not the day or the night.</summary>
        public static double SkyHueShare(double sunElevationDeg)
        {
            return (1.0 - Smooth(HueFrom, HueTo, sunElevationDeg)) * Smooth(HueGone, HueNight, sunElevationDeg);
        }

        /// <summary>
        /// How much of the clouds over the real sky take Light and Shade's picture, the city's curve, at this
        /// sun's height (SkyLut.SetBypass; the rest take the sky's, the game's tonemapper): all of them
        /// from <see cref="HueTo"/> up, none from <see cref="HueFrom"/> down -- the twilight band in
        /// which they take the sky's hue too. 2026-10-26: all on the sky's curve, clouds lit by the
        /// warm day's sun (R/G 1.23, B/G 0.74 at 40 degrees) came out tan and dull, a white one at a
        /// scene luminance of 2 #D0D0D0 against the picture's #F4F7F6 (the author: "too dark now during the
        /// day", in weather that "wasn't overcast, meaning the clouds should be mostly white").
        /// </summary>
        public static double PictureShare(double sunElevationDeg)
        {
            return Smooth(HueFrom, HueTo, sunElevationDeg);
        }

        /// <summary>
        /// The colour Volumetric Weather's clouds take for their shade (gamma, as RenderSettings holds
        /// it): the game's own sky ambient's brightness, in the hue of the light the real sky sheds
        /// (<paramref name="realUp"/>, Light and Shade's shade on the level; linear) on
        /// <see cref="SkyHueShare"/> of it. 2026-10-26: the ambient Light and Shade writes in Render It!'s
        /// place (step 10, its 'REAL Light' profile) has a teal-grey key at sunrise and sunset, (55, 65,
        /// 63), the game warms it -- olive: the clouds' shaded sides and the far clouds, lit mostly by
        /// it, went green-ish at twilight (Volumetric Weather's log: shade (0.162, 0.164, 0.117)).
        /// </summary>
        public static Rgb ShadeColour(Rgb gameSkyGamma, Rgb realUp, double sunElevationDeg)
        {
            double w = SkyHueShare(sunElevationDeg);
            if (w <= 0.0 || realUp.Luminance <= 1e-9)
                return gameSkyGamma;

            Rgb game = ColourSpace.GammaToLinear(gameSkyGamma);
            Rgb sky = realUp.Chroma * game.Luminance;
            Rgb mixed = game * (1.0 - w) + sky * w;
            return ColourSpace.LinearToGamma(mixed);
        }

        private static double Smooth(double from, double to, double x)
        {
            double t = Math.Max(0.0, Math.Min(1.0, (x - from) / (to - from)));
            return t * t * (3.0 - 2.0 * t);
        }
    }
}
