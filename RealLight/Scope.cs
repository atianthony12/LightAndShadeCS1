namespace RealLight
{
    /// <summary>
    /// What this version of Light and Shade draws. The rest is built, tested and kept, but held off:
    /// its rows are not in the panel (LightAndShade.xml keeps their values, unused), its code never
    /// takes anything, and the game -- with Render It! -- draws it.
    /// </summary>
    /// <remarks>
    /// The author, 2026-10-02, after the fifth run: "I can achieve a much better result with
    /// RenderIt's settings. Let's keep the sky box shader only ... For now let's just keep the Sky
    /// and Light tabs which its only purpose is to make the sky as blue as possible without being
    /// affected by rayleigh scattering, and for light its only purpose is to increase light in dark
    /// areas. For the rest, just keep them but disable them for now".
    ///
    /// So: the light in the shade (it follows the game's sun, LightFrame.FollowScale) and the real
    /// sky are Light and Shade's; the sun and the moon, the shadows, the exposure and the picture are
    /// Render It!'s (the distance haze is Light and Shade's again since 10-24, step 4; the picture since
    /// 10-24, step 9 -- its exposure, and the 10-02 picture's sliders, still held). Since step 10
    /// (10-25) what Render It! set -- the sun's and the moon's strength, the shadows, the fog, the
    /// textures, the anti-aliasing -- is Light and Shade's own at the author's look (Lighting/
    /// Independence.cs), not these: <see cref="Sun"/> is the physical sun's full takeover and
    /// <see cref="Shadows"/> the 10-02 shadow rows, both still held. Readonly fields, not consts: the
    /// code behind a false one still compiles without unreachable-code warnings, and setting one true
    /// brings its feature back.
    /// </remarks>
    public static class Scope
    {
        /// <summary>The sun's and the moon's colour and strength (Sun strength, the moon's half of the night).</summary>
        public static readonly bool Sun = false;

        /// <summary>The shadows' softness, resolution, fit and strength.</summary>
        public static readonly bool Shadows = false;

        /// <summary>
        /// The distance haze (and the game's daytime fog faded under it). Back on 2026-10-24 as step 4
        /// of the engine overhaul the author agreed ("haze, then the sky"), by channel.
        /// </summary>
        public static readonly bool Air = true;

        /// <summary>
        /// The picture: the camera's curve and colour, the colour LUT off (Lighting/Picture.cs). Back
        /// on 2026-10-24 as step 9 of the overhaul (the author: the look "needs Relight2Lush ... this
        /// mod might be published on the Workshop"): the look of Relight2 Lush, fitted, no LUT. Its
        /// exposure and the 10-02 picture's sliders (contrast, colour, white balance) stay held.
        /// </summary>
        public static readonly bool Picture = true;
    }
}
