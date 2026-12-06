using System;

namespace RealLight.Lighting
{
    /// <summary>
    /// PURE. Light and Shade's moon (2026-10-26, the author: "can we have our own sun ... the game's moon is
    /// showing but it's too dim and we don't have enough control over it, and it doesn't do crescent
    /// etc"; chosen: a real moon, the night's light kept): where it stands and how much of it is lit,
    /// by the game's own day/night cycles; how bright the drawn one is; where its light comes from.
    /// </summary>
    /// <remarks>
    /// The game's moon (DayNightProperties, IL 2026-10-26): UpdateMoon turns its light to the sun's
    /// direction, so it stands opposite the sun -- always full -- and the skybox draws the theme's
    /// m_MoonTexture there, with two coronas. The game's sun: Quaternion.Euler(0, longitude, latitude)
    /// x Quaternion.Euler(t x 15 - 90, 0, 0), t = m_TimeOfDay -- the sun turns about the pole
    /// Euler(0, longitude, latitude) x right on the celestial equator (no seasons). The moon here is
    /// the same turn <see cref="Elongation"/> degrees behind the sun (MoonOverlay): new with the sun,
    /// full opposite it, rising later every day as the real one does (by 24 h / 29.5 a cycle).
    ///
    /// The cycles are the game's days and nights (SimulationManager: (m_currentFrameIndex +
    /// m_dayTimeOffsetFrames) / DAYTIME_FRAMES), not its calendar, which runs much faster than the sun.
    /// A city's first night (frame 0) is a full moon.
    /// </remarks>
    public static class Moon
    {
        /// <summary>Days from new moon to new moon (the mean synodic month).</summary>
        public const double SynodicDays = 29.530588853;

        /// <summary>The phase at cycle 0 (0 new, 0.5 full): a city starts under a full moon.</summary>
        public const double PhaseAtZero = 0.5;

        /// <summary>The drawn moon's angular radius at 100% (degrees; the real one 0.26, the sun's disc here 0.4-0.8).</summary>
        public const double Radius = 0.75;

        /// <summary>
        /// How a full moon's highlands are shown at 100% (display linear, 0..1, through the curve the
        /// sky's pixels go through): code ~220, where the maria (<see cref="MariaAlbedo"/> of it) still
        /// stand ~70 codes darker. 2026-10-26: 0.85 through the game's tonemapper was 8.7 -- at night
        /// the sky goes through Light and Shade's picture, which showed that as 254 / 253: "it loses the
        /// texture detail, it just becomes a lit halo".
        /// </summary>
        public const double Shown = 0.72;

        /// <summary>The maria's albedo against the highlands' (the real near side: ~0.07 against ~0.12).</summary>
        public const double MariaAlbedo = 0.6;

        /// <summary>
        /// Earthshine on the moon's dark side against its full light, at new moon (the Earth full seen
        /// from it); none at full moon. The real one is ~1e-4; here enough to show the ashen disc.
        /// </summary>
        public const double Earthshine = 0.015;

        /// <summary>By day the moon over the sky behind it, against that sky's own light (the real full moon ~2500 cd/m2 against a blue sky's ~5000).</summary>
        public const double DayShare = 0.5;

        /// <summary>The sun's height (degrees) from which, going down, the moon hides the stars behind it (all of them from <see cref="StarsHiddenTo"/>).</summary>
        public const double StarsHiddenFrom = -10.0;

        public const double StarsHiddenTo = -18.0;

        /// <summary>
        /// The least height its light comes from (degrees): with the moon low or set, its light is held
        /// there on the moon's bearing -- the night's strength kept whatever the moon does (the author's
        /// choice); its shadows then fall as from where it rises or sets.
        /// </summary>
        public const double LightFrom = 20.0;

        /// <summary>How far the moon has moved from the sun (degrees, 0..360: 0 new, 90 first quarter, 180 full) after this many of the game's day/night cycles.</summary>
        public static double Elongation(double cycles)
        {
            double phase = cycles / SynodicDays + PhaseAtZero;
            phase -= Math.Floor(phase);
            return phase * 360.0;
        }

        /// <summary>The share of the disc lit (0 new, 1 full).</summary>
        public static double Illuminated(double elongationDeg)
        {
            return 0.5 * (1.0 - Math.Cos(elongationDeg * Math.PI / 180.0));
        }

        /// <summary>The earthshine at this elongation, against the full moon's light: <see cref="Earthshine"/> at new moon, none at full.</summary>
        public static double EarthshineAt(double elongationDeg)
        {
            return Earthshine * 0.5 * (1.0 + Math.Cos(elongationDeg * Math.PI / 180.0));
        }

        /// <summary>
        /// The moon's surface brightness (against the sun-facing centre of a full moon) where its
        /// normal makes cos <paramref name="mu0"/> with the sun and cos <paramref name="mu"/> with the
        /// eye: Lommel-Seeliger, 2 mu0 / (mu0 + mu) -- a full moon as bright at its edge as at its
        /// centre, as the real one (no limb darkening, unlike a Lambert ball).
        /// </summary>
        public static double LommelSeeliger(double mu0, double mu)
        {
            return mu0 > 0.0 ? 2.0 * mu0 / Math.Max(mu0 + mu, 1e-6) : 0.0;
        }

        /// <summary>
        /// A grey's radiance as the sky's pixels show it (display linear): Light and Shade's picture
        /// (<see cref="Picture"/>) on <paramref name="pictureShare"/> of it -- the sky by night, where
        /// the real sky's weight leaves it -- the camera's own tonemapper on the rest (LutBypass: the
        /// real sky's weight; all of it while the picture is not Light and Shade's).
        /// </summary>
        public static double ShownAs(GameTonemap tone, double pictureShare, double radiance)
        {
            var grey = new Rgb(radiance, radiance, radiance);
            double game = tone.On ? tone.Show(grey).G : Math.Min(1.0, radiance);
            double share = Math.Max(0.0, Math.Min(1.0, pictureShare));
            return share > 0.0 ? share * Picture.Apply(grey).G + (1.0 - share) * game : game;
        }

        /// <summary>
        /// The radiance (linear, a grey's) shown as <paramref name="shown"/> (0..1) by
        /// <see cref="ShownAs"/>: bisected over 1e-4..1e4 in log space; the largest when it never
        /// gets there.
        /// </summary>
        public static double RadianceShownAs(GameTonemap tone, double pictureShare, double shown)
        {
            double lo = Math.Log(1e-4), hi = Math.Log(1e4);
            if (ShownAs(tone, pictureShare, Math.Exp(hi)) < shown)
                return Math.Exp(hi);

            for (int i = 0; i < 60; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (ShownAs(tone, pictureShare, Math.Exp(mid)) < shown)
                    lo = mid;
                else
                    hi = mid;
            }

            return Math.Exp(0.5 * (lo + hi));
        }

        /// <summary>The drawn moon's colour against white: halfway to the night's moonlight's (cool) chroma, at luminance 1.</summary>
        public static Rgb Colour
        {
            get
            {
                Rgb c = LightFrame.MoonColour;
                Rgb half = new Rgb(0.5 * (1.0 + c.R), 0.5 * (1.0 + c.G), 0.5 * (1.0 + c.B));
                return half * (1.0 / Math.Max(half.Luminance, 1e-6));
            }
        }

        /// <summary>How much of the stars behind the moon it hides at this sun's height (degrees): none from <see cref="StarsHiddenFrom"/> up, all from <see cref="StarsHiddenTo"/> down.</summary>
        public static double HidesStars(double sunElevationDeg)
        {
            double t = (StarsHiddenFrom - sunElevationDeg) / (StarsHiddenFrom - StarsHiddenTo);
            return Math.Max(0.0, Math.Min(1.0, t));
        }

        /// <summary>
        /// Toward where the moon's light comes from (unit, y up): the moon's own direction from
        /// <see cref="LightFrom"/> degrees up, else that height on its bearing (straight up if it
        /// stands at the zenith or nadir, where it has none).
        /// </summary>
        public static void LightDirection(double x, double y, double z, out double lx, out double ly, out double lz)
        {
            double length = Math.Sqrt(x * x + y * y + z * z);
            double least = Math.Sin(LightFrom * Math.PI / 180.0);
            if (length < 1e-9)
            {
                lx = 0.0;
                ly = 1.0;
                lz = 0.0;
                return;
            }

            x /= length;
            y /= length;
            z /= length;
            double flat = Math.Sqrt(x * x + z * z);
            if (y >= least || flat < 1e-6)
            {
                lx = flat < 1e-6 ? 0.0 : x;
                ly = flat < 1e-6 ? 1.0 : y;
                lz = flat < 1e-6 ? 0.0 : z;
                return;
            }

            double across = Math.Cos(LightFrom * Math.PI / 180.0) / flat;
            lx = x * across;
            ly = least;
            lz = z * across;
        }
    }
}
