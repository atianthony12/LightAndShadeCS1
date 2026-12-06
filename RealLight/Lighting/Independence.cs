namespace RealLight.Lighting
{
    /// <summary>
    /// PURE. What Light and Shade holds in Render It!'s place (step 10, "independence"), and when. The
    /// values are the look Light and Shade was built and tuned under -- the author's Render It! profile
    /// 'REAL Light' (RenderItConfig.xml, 2026-10-24) and the map theme's atmosphere Theme Mixer mixed
    /// in (ThemeMixerSettings.xml: exposure 0.681 from 'Revi 4K MapTheme') -- as Light and Shade's own, so
    /// the picture is the same with Render It! uninstalled, on another of its profiles, or never
    /// installed: step 9's picture is fitted to the scene at exactly this light.
    /// </summary>
    /// <remarks>
    /// The author, 2026-10-24/25: "Independence is absolutely necessary for me, I no longer need
    /// RenderIt anyway" -- "I want this mod to be plug-and-play: the user subscribes, and bam,
    /// instantly their game looks exactly like mine, while keeping in mind that some people do prefer
    /// a different LUT, shadows, etc, which for them, RenderIt is the option". So these are not rows:
    /// they are the look, Light and Shade's by default with Render It! or without. Each group can be handed
    /// to Render It!'s profile, to adjust there (Settings.RenderItLight / Shadows / Fog / Textures /
    /// Antialiasing / Effects, off by default; the LUT's is Settings.KeepGameLut).
    ///
    /// What each value feeds (the game's IL, 2026-10-24): DayNightProperties.UpdateLighting draws the
    /// sun at m_Exposure x m_SunIntensity x DayTime in m_LightColor(t) x DayTime, the moon at
    /// m_Exposure x m_MoonIntensity x NightTime in the same gradient x NightTime, the ambient from the
    /// three ambient gradients (Light and Shade's shade draws over it; Volumetric Weather's clouds read it).
    /// The follow scale (LightFrame.FollowScale) and the sun's curve read that sun: the whole scene's
    /// brightness, and so the picture's, rests on these numbers.
    /// </remarks>
    public static class Independence
    {
        // ---- the light: DayNightProperties' inputs ---------------------------------------------

        /// <summary>m_SunIntensity: Render It!'s 'REAL Light' (the map's own: 6.0).</summary>
        public const float SunIntensity = 6.5f;

        /// <summary>m_MoonIntensity: Render It!'s 'REAL Light' (the map's own: 4.0).</summary>
        public const float MoonIntensity = 4.5f;

        /// <summary>m_Exposure: the map theme's, as Theme Mixer mixed it (Render It! skips its sky rows while Theme Mixer is on).</summary>
        public const float Exposure = 0.681000054f;

        /// <summary>m_LightColor: (time of day / 24, R, G, B 0-255) -- the game's own gradient with Render It!'s darker night keys.</summary>
        public static readonly double[][] LightColour =
        {
            new[] { 0.23, 36, 48, 58.0 }, new[] { 0.26, 245, 173, 84.0 }, new[] { 0.32, 249, 208, 144.0 }, new[] { 0.5, 252, 222, 186.0 },
            new[] { 0.68, 249, 208, 144.0 }, new[] { 0.74, 245, 173, 84.0 }, new[] { 0.77, 36, 48, 58.0 },
        };

        /// <summary>m_AmbientColor's sky gradient.</summary>
        public static readonly double[][] SkyColour =
        {
            new[] { 0.225, 30, 32, 40.0 }, new[] { 0.25, 55, 65, 63.0 }, new[] { 0.28, 165, 179, 219.0 },
            new[] { 0.72, 148, 179, 219.0 }, new[] { 0.75, 55, 65, 63.0 }, new[] { 0.775, 28, 32, 40.0 },
        };

        /// <summary>m_AmbientColor's equator gradient.</summary>
        public static readonly double[][] EquatorColour =
        {
            new[] { 0.225, 26, 25, 36.0 }, new[] { 0.25, 80, 70, 50.0 }, new[] { 0.28, 102, 138, 168.0 },
            new[] { 0.72, 139, 140, 127.0 }, new[] { 0.75, 80, 70, 50.0 }, new[] { 0.775, 20, 25, 36.0 },
        };

        /// <summary>m_AmbientColor's ground gradient.</summary>
        public static readonly double[][] GroundColour =
        {
            new[] { 0.24, 20, 20, 20.0 }, new[] { 0.27, 51, 51, 51.0 }, new[] { 0.73, 51, 51, 51.0 }, new[] { 0.76, 20, 20, 20.0 },
        };

        // ---- shadows ---------------------------------------------------------------------------

        /// <summary>The sun's shadow strength as set (Render It!'s row: SunShadows' follow takes its share of this).</summary>
        public const float SunShadowStrength = 0.799999952f;

        /// <summary>The sun's shadow bias (Render It!'s row on, at 0: Light and Shade's sun pass was tuned with it).</summary>
        public const float SunShadowBias = 0f;

        /// <summary>The moon's shadow strength (its bias stays the game's: Render It!'s row off).</summary>
        public const float MoonShadowStrength = 0.94f;

        // ---- anti-aliasing (TemporalAA): Render It!'s TAA rows ---------------------------------

        public const double TaaJitter = 1.0;
        public const double TaaStillBlend = 0.98999995;
        public const double TaaMovingBlend = 0.98999995;
        public const double TaaSharpen = 0.0;

        // ---- when ------------------------------------------------------------------------------

        /// <summary>
        /// Light and Shade holds a group: always without Render It!, and with it unless the player chose
        /// Render It!'s for it (<paramref name="renderIts"/>).
        /// </summary>
        public static bool Owned(bool renderIts, bool renderItOn)
        {
            return !(renderIts && renderItOn);
        }

        /// <summary>A gradient's keys as the pure gradient (the bench, the tests).</summary>
        public static GameGradient Gradient(double[][] keys)
        {
            var g = new GameGradient();
            foreach (double[] k in keys)
                g.Add32(k[0], (int)k[1], (int)k[2], (int)k[3]);
            return g;
        }

        /// <summary>The game's light from these inputs (GameLight's port of the game's IL) at this latitude.</summary>
        public static GameLightInputs Inputs(double latitude, double longitude)
        {
            return new GameLightInputs
            {
                Latitude = latitude, Longitude = longitude,
                Exposure = Exposure, SunIntensity = SunIntensity, MoonIntensity = MoonIntensity,
                LightColour = Gradient(LightColour),
                SkyColour = Gradient(SkyColour), EquatorColour = Gradient(EquatorColour), GroundColour = Gradient(GroundColour),
            };
        }
    }
}
