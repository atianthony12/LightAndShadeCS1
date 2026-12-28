using System;
using ColossalFramework;
using UnityEngine;

namespace RealLight
{
    /// <summary>
    /// Persisted options, kept in LightAndShade.xml next to the log (see <see cref="SettingsXml"/>),
    /// where a player can read and edit them.
    /// </summary>
    /// <remarks>
    /// Every default is a named constant in <see cref="Defaults"/> and nowhere else: the
    /// constructors below read them, and <see cref="UI.SettingsCatalog"/> carries the same constant
    /// on every row, which is what lets "Reset all settings to defaults" exist at all. A setting
    /// does NOT remember its default -- the constructor's value is only what it holds until the
    /// file is read -- so the catalog is the only thing that can put a default back.
    ///
    /// The first argument of each constructor is the setting's NAME in the file. When what a
    /// setting means changes, give it a new name. Percent rows are stored as fractions (47% is
    /// 0.47f) and written as the slider shows them (47).
    ///
    /// ONE SLIDER, ONE THING (the author's brief, 2026-10-01: every slider of Render It! and Theme
    /// Mixer moved several things at once). Each row here changes one of the things the mod
    /// writes -- the sun, the light in the shade, the sky, the air, the picture, the shadows --
    /// except two on purpose: Exposure (the whole picture; with the picture handed back to the
    /// game, all of the light together, so its balance holds) and Visibility (the air, which
    /// changes the low sun's colour, the share of sky light, the sky's haze and the distance haze
    /// together, as real air does).
    /// </remarks>
    public static class Settings
    {
        /// <summary>
        /// The keys' home in the game's settings system: registered with dontSave, so it is never
        /// written and there is no file to load. The keys stay SavedInputKeys because Unified UI
        /// takes one; LightAndShade.xml is where they are kept. NO DOT in this name (Real Glass's note).
        /// </summary>
        private const string InMemory = "RealLightHotkey";

        // ---- the mod itself (options page) ---------------------------------------------------

        /// <summary>0: the game's own language. Otherwise one of <see cref="Localization.LanguageCodes"/>, counted from 1.</summary>
        public static IntSetting Language { get; private set; }

        /// <summary>Opens and closes the in-game panel. F10 by default.</summary>
        public static SavedInputKey PanelKey { get; private set; }

        /// <summary>Turns the mod's light on and off, to compare with the game's. Shift+F10 by default.</summary>
        public static SavedInputKey ToggleKey { get; private set; }

        /// <summary>
        /// THE PANELS' LOOK (ModsLibCS1.UI.Skin), stored by VALUE (append only): 0 See-through, 1
        /// Game blue, 2 Vanilla (the panel as it was), 3 Frosted, the default -- Volumetric Weather's
        /// and Real Glass's row. The F10 panel, the camera popup and the HUD button wear it.
        /// </summary>
        public static IntSetting PanelSkin { get; private set; }

        /// <summary>
        /// The F10 panel's open groups, by their Group names, comma-separated; every other group is
        /// folded (Real Glass's accordions). Kept so the panel opens as it was left.
        /// </summary>
        public static TextSetting PanelOpenGroups { get; private set; }

        /// <summary>Puts the panel's button in Unified UI's bar (when that is there), else on the HUD.</summary>
        public static BoolSetting UseUnifiedUI { get; private set; }

        /// <summary>Writes every periodic line to the log (the 5 s light line among them).</summary>
        public static BoolSetting DetailedLogging { get; private set; }

        /// <summary>
        /// Light and Shade has picked its "RealLight" profile in Real Glass / Volumetric Weather (SisterProfiles.cs; the author,
        /// 2026-12-02: "Light and Shade does it"): once, never again after the player picks another. No row; Reset all KEEPS them.
        /// WeatherProfileOf012 (2026-12-09): Volumetric Weather's "Light and Shade" is 0.1.2's ("(new defaults)" + the look rows),
        /// made new or made again once over whatever 0.1.0 / 0.1.1 / the player left there (SisterProfiles.UpdateWeather).
        /// It replaces 0.1.1's WeatherProfileLean (retired).
        /// WeatherProfileSplit (2026-12-15): that profile has Volumetric Weather 1.7's cloud light for Light and Shade's sky, or
        /// is not to have it (removed, or the player's own brightness); false until such a version is there (SisterProfiles.UpdateSplit).
        /// </summary>
        public static BoolSetting RealGlassProfileSet { get; private set; }
        public static BoolSetting WeatherProfileSet { get; private set; }
        public static BoolSetting WeatherProfileOf012 { get; private set; }
        public static BoolSetting WeatherProfileSplit { get; private set; }

        /// <summary>
        /// The file was written by 0.1.2 or later, whose Natural is the author's "RL 1" (the author, 2026-12-08). A file
        /// without it is older: a player still on the old Natural, every look row untouched, moves to the new one once
        /// (UI/LookPresets.cs MoveToNewNatural, SettingsXml's load). True for a new file. No row; Reset all sets it true.
        /// </summary>
        public static BoolSetting NaturalOf012 { get; private set; }

        /// <summary>A file from 0.1.3 or later (Natural with the sun shafts at 50%; Cinematic on Natural's base, 2026-12-12). No row.</summary>
        public static BoolSetting NaturalOf013 { get; private set; }

        /// <summary>A file from 0.1.4 or later (Cinematic's night, 2026-12-20; the anti-aliasing moves by <see cref="FsrForAll"/>). No row.</summary>
        public static BoolSetting NaturalOf014 { get; private set; }

        /// <summary>A file from 0.1.4 or later: every player moved to SMAA + FSR 3.1 once (2026-12-21, SettingsXml's load). No row.</summary>
        public static BoolSetting FsrForAll { get; private set; }


        /// <summary>
        /// The picked profile (UI/Profiles.cs, 0.1.2, the author: "it should behave how profiles behave in VW/RealGlass"):
        /// a built-in one's id ("(natural)", "(cinematic)"), a file's name in "LightAndShade presets", or empty for none
        /// ("(unsaved profile)"). No row of its own: the Presets tab's profile bar sets it.
        /// </summary>
        public static TextSetting Profile { get; private set; }

        /// <summary>Where the mod's own button sits when it is not in Unified UI.</summary>
        public static FloatSetting HudButtonX { get; private set; }
        public static FloatSetting HudButtonY { get; private set; }

        /// <summary>The camera popup's field of view (the C key, Zoom/): kept with the popup closed too.</summary>
        public static FloatSetting CameraFieldOfView { get; private set; }

        /// <summary>The camera popup's zoom: saved, but drawn only while the popup is open.</summary>
        public static FloatSetting CameraZoom { get; private set; }

        /// <summary>Camera tab: on, the field of view is <see cref="CameraFieldOfView"/> (30 degrees unless the C popup set
        /// another); off, the game's own.</summary>
        public static BoolSetting RealisticCamera { get; private set; }

        /// <summary>Camera tab (the author, 2026-12-05: off by default): the C key and its zoom popup, and no camera
        /// collision while it is on (Zoom/ZoomController.cs).</summary>
        public static BoolSetting ZoomPopup { get; private set; }

        /// <summary>No row, set in the file: the author's DLSS 5 comparison capture (Ctrl+F10, Capture/LookCapture.cs).</summary>
        public static BoolSetting LookCapture { get; private set; }

        /// <summary>
        /// No row, set in the file (2026-12-09, the author's live A/B while playing: the file is read again within a second):
        /// the relief's gates (Lighting/PortedMaterials.cs SetReliefGates; RLReliefGate in Ports\RLSurface.cginc). How much
        /// an asset's own normal map turns the relief off (0..1), the own normal's tilt where that starts and where it is
        /// complete, how much a lit area turns it off (0..1), and a magenta tint on what the gates took away. No look,
        /// profile or tier holds them (no panel page: LookPresets.Owns / MyPresets.Covers leave them out); Reset all puts
        /// back the defaults (PortedMaterials' own). Retire them (SettingsXml.Retired) once the author has picked values.
        /// </summary>
        public static FloatSetting ReliefOwnGate { get; private set; }
        public static FloatSetting ReliefOwnFrom { get; private set; }
        public static FloatSetting ReliefOwnTo { get; private set; }
        public static FloatSetting ReliefLitGate { get; private set; }
        public static BoolSetting ReliefDebug { get; private set; }

        // ---- panel -> Light ------------------------------------------------------------------

        /// <summary>The master switch: off, the game's own light (and whatever Render It! or Theme Mixer make of it) is back the next frame.</summary>
        public static BoolSetting LightEnabled { get; private set; }

        /// <summary>
        /// The quality preset last matched (UI/Presets.cs): <see cref="PresetLow"/>, Medium, High, Ultra or Custom.
        /// Picking one sets the rows it covers; changing one of them by hand makes it Custom.
        /// </summary>
        public static IntSetting Performance { get; private set; }

        public const int PresetLow = 0, PresetHigh = 2, PresetCustom = 3;

        /// <summary>
        /// 2026-12-09: the tiers between Low and High and above High, stored by VALUE after the others (1 is the retired
        /// Medium: never reused). Shown Low, Medium, High, Ultra, Custom.
        /// </summary>
        public const int PresetMedium = 4, PresetUltra = 5;

        /// <summary>
        /// Retired 2026-11-15 (number kept, never reused): Medium, the shade by pixel at half size,
        /// became High when the full-size High went. A file holding it reads Custom until a preset matches.
        /// </summary>
        public const int PresetMediumRetired = 1;

        /// <summary>
        /// The look preset last matched (UI/LookPresets.cs), stored by VALUE (append only; a new look
        /// takes the next number and is listed before Custom). Picking one sets the shade, the sky, the
        /// haze, the tone and the glare; changing one of them by hand makes it Custom.
        /// </summary>
        public static IntSetting Look { get; private set; }

        /// <remarks>
        /// Vivid (1), Soft (2), Cinematic (3, Dramatic until 2026-11-15) and Real (4) RETIRED 2026-11-22 (the author kept two
        /// looks; the second named Cinematic 2026-11-23, number 8: LookCinematic): numbers kept, never reused; a file holding one reads as the look
        /// its rows match, else Custom, its rows as written (LookPresets.FromRetired).
        /// </remarks>
        public const int LookNatural = 0, LookVivid = 1, LookSoft = 2, LookCinematicRetired = 3, LookReal = 4, LookCustom = 5;

        /// <summary>
        /// The look last picked or matched, never Custom (2026-12-02, the author: the resets "just reset the values to
        /// the selected preset (which by default is Natural)"): a row's reset icon puts back this look's value
        /// (UI/LookPresets.cs ResetTarget). Kept while <see cref="Look"/> reads Custom. No row.
        /// </summary>
        public static IntSetting LookBase { get; private set; }

        /// <summary>The same for the Quality tier (UI/Presets.cs ResetTarget): Low, Medium, High or Ultra, never Custom. No row.</summary>
        public static IntSetting PerformanceBase { get; private set; }

        /// <summary>
        /// Retired 2026-10-29 (numbers kept, never reused): Reference (6) became Real once the
        /// defaults took its ground and low-sun shadows; Signature (7), the author's settings of that
        /// morning, became the defaults (Natural). A file holding either reads Custom until a look matches.
        /// </summary>
        public const int LookReference = 6, LookSignature = 7;

        /// <summary>
        /// Cinematic (2026-11-19, the author asked for a new look; named Cinematic 2026-11-23): the next free number after the
        /// retired ones, listed after Real and before Custom.
        /// </summary>
        public const int LookCinematic = 8;

        // 9 was Natural Sunlit (2026-12-27, never released): Natural with the sunlit surfaces' detail, which is Natural itself since
        // 2026-12-28. Never reused. (Were the old Natural to come back as a look of its own: Natural with SunlitDetail 0.)

        // Step 10 (Lighting/Independence.cs): everything Render It! would set is Light and Shade's own by
        // default, with Render It! or without -- plug and play, the author's look. Each of these hands
        // one group to Render It!'s profile instead (only while Render It! is installed and enabled).

        /// <summary>Render It!'s sun, moon and exposure strengths and the light's colours, not Light and Shade's own.</summary>
        public static BoolSetting RenderItLight { get; private set; }

        /// <summary>Render It!'s shadows (quality, resolution, fit, strengths, bias).</summary>
        public static BoolSetting RenderItShadows { get; private set; }

        /// <summary>Render It!'s fog rows.</summary>
        public static BoolSetting RenderItFog { get; private set; }

        /// <summary>Render It!'s texture sharpness (anisotropic level, mip bias).</summary>
        public static BoolSetting RenderItTextures { get; private set; }

        /// <summary>Render It!'s anti-aliasing (its TAA or FXAA, or the game's), not Light and Shade's TAA.</summary>
        public static BoolSetting RenderItAntialiasing { get; private set; }

        /// <summary>Render It!'s effects: its AO, bloom and colour grading, and the game's bloom, as its profile has them.</summary>
        public static BoolSetting RenderItEffects { get; private set; }

        /// <summary>
        /// Stops on the whole picture (the camera's), 0 = the reference. With the picture handed back
        /// to the game: on all of the light together instead (sun, moon, ambient and sky).
        /// </summary>
        public static FloatSetting Exposure { get; private set; }

        /// <summary>The game's sun (Render It!'s) on the real sun's curve and in its colour (Lighting/SunCurve.cs).</summary>
        public static BoolSetting SunCurve { get; private set; }

        /// <summary>0.25..1: the least share of the game's sun the curve leaves (at sunrise and sunset).</summary>
        public static FloatSetting LowSun { get; private set; }

        /// <summary>0.5..1.5: the sun's light under a clear sky, 1 = the game's (on its curve); toward 1 as the cloud cover grows. The shade keeps its own.</summary>
        public static FloatSetting ClearSun { get; private set; }

        /// <summary>The sun is the mod's: its colour and strength from the real air by its height.</summary>
        public static BoolSetting TakeSun { get; private set; }

        /// <summary>The sun alone, 1 = real daylight (the game's noon sun at 60 degrees).</summary>
        public static FloatSetting SunStrength { get; private set; }

        /// <summary>The ambient (the light in the shade) is the mod's: the sky's and the ground's light.</summary>
        public static BoolSetting TakeFill { get; private set; }

        /// <summary>The light in the shade, 1 = what the real sky and ground give.</summary>
        public static FloatSetting ShadeFill { get; private set; }

        /// <summary>0..1: the blue of the sky's light in the shade by day, 1 = the real sky's own colour, 0 = neutral at its brightness.</summary>
        public static FloatSetting ShadeBlue { get; private set; }

        /// <summary>The shade by direction (an ambient probe): brighter from the sun's side of the sky, warm off sunlit walls.</summary>
        public static BoolSetting ShadeByDirection { get; private set; }

        /// <summary>The shade by pixel: what the surfaces round each point hide of its sky, and their light in its place (Lighting/IndirectLight.cs).</summary>
        public static BoolSetting ShadeByPixel { get; private set; }

        /// <summary>0..1: how much of the shade by pixel is drawn (0 = the probe alone).</summary>
        public static FloatSetting ShadeByPixelStrength { get; private set; }

        /// <summary>The shade by pixel's gather in full (<see cref="PixelSizeFull"/>) or at half size each way: a quarter of the cost, brought back to every pixel by its depth.</summary>
        public static IntSetting ShadeByPixelSize { get; private set; }

        public const int PixelSizeFull = 0, PixelSizeHalf = 1;

        /// <summary>The shade by pixel's slices round the view: <see cref="PixelSlicesAll"/>, or <see cref="PixelSlicesLight"/> (the lighter gather, half its rays; the Medium tier, 2026-12-23).</summary>
        public static IntSetting ShadeByPixelSlices { get; private set; }

        public const int PixelSlicesAll = 4, PixelSlicesLight = 2;

        /// <summary>The shade by pixel's bounce in each surface's own colour, from the last frame's picture (step 11b); off: one albedo guessed for walls and one for the ground.</summary>
        public static BoolSetting BounceColour { get; private set; }

        /// <summary>The shade by pixel's faster gather: far steps read a depth pyramid, the noise moves under Light and Shade's TAA (Lighting/IndirectLight.cs); a trial, off by default.</summary>
        public static BoolSetting ShadeByPixelFast { get; private set; }

        /// <summary>The bent normal's share of the shade by pixel's change: the ambient along the open sky's mean direction, and the specular cone (Jimenez et al. 2016); 0 off.</summary>
        public static FloatSetting BentNormals { get; private set; }

        /// <summary>The sky the city's height field hides beyond what the screen shows (step 11d): streets seen from above, the far rows.</summary>
        public static BoolSetting CitySky { get; private set; }

        /// <summary>0..0.4: how much sunlight the ground throws back into the shade (a city: 0.10-0.20).</summary>
        public static FloatSetting GroundBounce { get; private set; }

        /// <summary>
        /// 0..2: the buildings round a street, as their height over the street's width (0.5 = a street
        /// twice as wide as its buildings are tall). Walls in shade see less sky and more walls.
        /// </summary>
        public static FloatSetting Buildings { get; private set; }

        /// <summary>Real materials: every surface reflects the sky and the sun as a real dielectric does (Lighting/Materials.cs).</summary>
        public static BoolSetting Materials { get; private set; }

        /// <summary>0..1: the surfaces' roughness (perceptual; CS1's assets carry none): lower, a sharper, stronger sheen toward grazing.</summary>
        public static FloatSetting MaterialRoughness { get; private set; }

        /// <summary>0..2: how much of the layer is drawn, 1 = the real one.</summary>
        public static FloatSetting MaterialStrength { get; private set; }

        /// <summary>0..1: the sun's own highlight in the layer, 1 = a flat surface's (GGX); 0 = the sky's reflection alone.</summary>
        public static FloatSetting MaterialGlints { get; private set; }

        /// <summary>0..2: the sun's glint on roads and bare ground (the pixels the game's terrain and network shaders mark in the stencil), apart from the layer's sky reflection; 1 = a real dielectric's (GGX, F0 0.04).</summary>
        public static FloatSetting MaterialGroundGlint { get; private set; }

        /// <summary>0.3..1: that glint's roughness (asphalt about 0.6).</summary>
        public static FloatSetting MaterialGroundRoughness { get; private set; }

        /// <summary>Near buildings say what each surface is: its own roughness, windows smoother than walls (Lighting/PortedMaterials.cs).</summary>
        public static BoolSetting MaterialsByPixel { get; private set; }

        /// <summary>0..2: their reflection and highlight, 1 = the real one.</summary>
        public static FloatSetting MaterialPixelStrength { get; private set; }

        /// <summary>0..3: relief from each asset's own texture, 1 = PortedMaterials.ReliefTilt; needs the materials by pixel.</summary>
        public static FloatSetting MaterialRelief { get; private set; }

        /// <summary>
        /// 0..1: smooth surfaces that say what they are (the materials by pixel) reflect the city the screen shows along
        /// their mirror ray -- the last frame's picture, the shade by pixel's bounce history (Lighting/MaterialLayer.cs,
        /// Materials.shader Trace); 0 none: the sky cube and the one city colour, as before. Needs the bounce's colour.
        /// </summary>
        public static FloatSetting MaterialScreenReflections { get; private set; }

        /// <summary>Materials by pixel on buildings at a distance (LOD and render groups).</summary>
        public static BoolSetting MaterialsFar { get; private set; }

        /// <summary>Materials by pixel on the other building shaders (fences, floating, animated, ...).</summary>
        public static BoolSetting MaterialsOther { get; private set; }

        /// <summary>Materials by pixel on vehicles.</summary>
        public static BoolSetting MaterialsVehicles { get; private set; }

        /// <summary>Materials by pixel on props.</summary>
        public static BoolSetting MaterialsProps { get; private set; }

        /// <summary>Kilometres: how far one sees through the air.</summary>
        public static FloatSetting Visibility { get; private set; }

        /// <summary>Clouds change the light (Volumetric Weather's, else the game's weather): brighter, greyer shade.</summary>
        public static BoolSetting CloudLight { get; private set; }

        /// <summary>The moon and the light of the night sky, 1 = the mod's night.</summary>
        public static FloatSetting NightLevel { get; private set; }

        /// <summary>0..3: the light on the ground from a low sun to the end of the twilight, a share of LightFrame.DuskSky.</summary>
        public static FloatSetting DuskLight { get; private set; }

        /// <summary>0..3: the city's own light at night (its glow off the sky and the lit streets), a share of LightFrame.CityGlowSky.</summary>
        public static FloatSetting CityGlow { get; private set; }

        /// <summary>0..1: the night floor's and the city glow's colour toward a magenta-violet, each at its own brightness (LightFrame.NightTint); 0 their own.</summary>
        public static FloatSetting NightColour { get; private set; }

        /// <summary>
        /// 0..2: the violet night sky (Lighting/NightSky.cs), a look the Cinematic look alone carries (no row shows it;
        /// 2026-11-19, the author's one exception to "the sky's colour is never a setting"): the on-screen level of
        /// Cinematic's night sky x this; 0 none (nothing drawn, nothing published).
        /// </summary>
        public static FloatSetting NightSky { get; private set; }

        /// <summary>
        /// 0..1: Cinematic's blue hour (Lighting/BlueHour.cs), a look the Cinematic look alone carries (no row shows it; 2026-11-19, the
        /// author's reference picture just after sunset): from sunset to 6 degrees down the violet sky in the blue hour's colours, Night
        /// light colour and Dusk and night tone raised by this, fading to the rows' own by 12 degrees down. 0 none.
        /// </summary>
        public static FloatSetting BlueHour { get; private set; }

        /// <summary>
        /// 0..1: Cinematic's sky (Lighting/SkyStyle.cs), a look the Cinematic look alone carries (no row shows it; 2026-11-20, four Cinematic
        /// pictures measured, docs\cinematic\match-2026-11-20.md): the twilight sky DRAWN through a contrast curve held at a level
        /// toward the sun (the sky's light untouched), the purple light just after sunset, and a navy night sky brighter toward
        /// the horizon in place of the game's night glow. With it the blue hour draws no violet sky floor. 0 = the sky as before.
        /// </summary>
        public static FloatSetting SkyStyle { get; private set; }

        /// <summary>
        /// 0..2: the sun shafts (2026-11-20 for the Cinematic look, held; the Sky tab's row since 2026-12-10, Lighting/SunGlare.cs,
        /// the sun's glare pass): the sun's light streaming through what hides it (trees, buildings, the clouds' gaps), a radial
        /// blur toward the sun (Mitchell 2007), its mask kept over the renders. Only with the Sun glare row on and the sun in
        /// the frame, never at night. 0 = none; 1 = picture 4's fit.
        /// </summary>
        public static FloatSetting SunShafts { get; private set; }

        /// <summary>
        /// 0..1: Cinematic's way with lights (2026-11-19, docs\cinematic\lights.md), a look the Cinematic look alone carries (no row shows
        /// it): narrow spots wash the walls they graze further down (Lamps.Wash), and the global _RLLightStyle tells Light Maker
        /// (its glows, projectors and warning lights) to take the same style. 0 = every light as before.
        /// </summary>
        public static FloatSetting LightStyle { get; private set; }

        /// <summary>The game's lamps fade with distance as real light does (Lighting/Lamps.cs; off: the game's flat falloff).</summary>
        public static BoolSetting LampFade { get; private set; }

        /// <summary>0..1: the lamps' colour kept (1 the game's, 0 white of the same brightness).</summary>
        public static FloatSetting LampColour { get; private set; }

        /// <summary>0..2: the lamps' light with the fade, 1 = the game's light inside each lamp's reach.</summary>
        public static FloatSetting LampBrightness { get; private set; }

        /// <summary>0..3: the vehicles' lights (head and tail lights, sirens) over the other lamps', 1 = the game's.</summary>
        public static FloatSetting CarLights { get; private set; }

        /// <summary>1..4: how far the vehicles' lights are seen, 1 = the game's (their fade; from dusk to dawn the distance vehicles with lights are drawn at).</summary>
        public static FloatSetting CarLightDistance { get; private set; }

        /// <summary>Headlights' reach, as Lamp reach is the other lamps' (1 = the game's range).</summary>
        public static FloatSetting CarReach { get; private set; }

        /// <summary>Each car its own headlights (off: the game's colour on all).</summary>
        public static BoolSetting HeadlightVariety { get; private set; }

        /// <summary>The share of cars with warm (halogen) headlights.</summary>
        public static FloatSetting HeadlightWarm { get; private set; }

        /// <summary>The share of cars with LED headlights; the rest xenon.</summary>
        public static FloatSetting HeadlightLed { get; private set; }

        /// <summary>A high beam's extra range over the headlight's (0 = no high beams).</summary>
        public static FloatSetting HighBeams { get; private set; }

        /// <summary>A tail light's strength.</summary>
        public static FloatSetting TailLights { get; private set; }

        /// <summary>A full brake light's strength.</summary>
        public static FloatSetting BrakeLights { get; private set; }

        /// <summary>The seconds a brake light takes to come on (0 = at once, as the game).</summary>
        public static FloatSetting BrakeFade { get; private set; }

        /// <summary>A tail light's reach, x its 5 m.</summary>
        public static FloatSetting TailReach { get; private set; }

        /// <summary>1..3: how far every lamp reaches, 1 = the game's range; the light near it unchanged (with the fade).</summary>
        public static FloatSetting LampReach { get; private set; }

        /// <summary>0..1: how crisp a spotlight's beam is, 0 = the game's (a fade from its axis to its edge; Lamps.Cone).</summary>
        public static FloatSetting SpotEdge { get; private set; }

        /// <summary>0..1: the share of a narrow spotlight's leak (the game's light all round it) kept outside its beam, 1 = the game's (Lamps.Spill).</summary>
        public static FloatSetting SpotSpill { get; private set; }

        /// <summary>Narrow spotlights' shadows from the depth buffer: a ledge or a sill cuts the beam (Lamps.shader LampLit).</summary>
        public static BoolSetting LampShadows { get; private set; }

        /// <summary>0..1: the shadow every other lamp but vehicles' casts (wide spots and points: Lamps.shader's walk opened to them), while LampShadows is on; 0 none.</summary>
        public static FloatSetting StreetLampShadows { get; private set; }

        /// <summary>0..1: the shadow a vehicle's headlight casts (Lamps.shader's street-lamp walk, the car's own body kept out: Lamps.HeadStop / HeadFace), while LampShadows is on; 0 none.</summary>
        public static FloatSetting HeadlightShadows { get; private set; }

        /// <summary>The halos round lamps and vehicles' lights small and crisp, as Volumetric Weather draws them; off = the game's (Lighting/HaloLight.cs). Nothing while that mod draws them.</summary>
        public static BoolSetting SmallHalos { get; private set; }

        /// <summary>Light and Shade's lighting pass and shadow collector in Unity's place: no acne, flat surfaces lit exactly (Lighting/LightPasses.cs).</summary>
        public static BoolSetting SunPass { get; private set; }

        /// <summary>Contact shadows in Light and Shade's shadow collector: what the shadow map loses where small things touch (Lighting/LightPasses.cs, step 11a).</summary>
        public static BoolSetting ContactShadows { get; private set; }

        /// <summary>0.25..2: the contact shadows' reach, a share of LightPasses.ContactReach.</summary>
        public static FloatSetting ContactShadowLength { get; private set; }

        /// <summary>0..4: the light's size for soft shadows, a share of the real sun's (LightPasses.SunDiameter); 0 the 5x5 filter alone.</summary>
        public static FloatSetting SoftShadows { get; private set; }

        /// <summary>0..3: light through leaves in the lighting pass, a share of LightPasses.LeafThrough / LeafForward.</summary>
        public static FloatSetting LeafGlow { get; private set; }

        /// <summary>0..1: how much of the sun cloud spreads into a wide light at full cover (Lighting/SunShadows.cs, WideShare).</summary>
        public static FloatSetting SoftSunCloud { get; private set; }

        /// <summary>0..1: under any sky, the share of the sun the shade by pixel lets close surfaces hide, as if cloud had spread it (Lighting/SunShadows.cs, GatherShare); a look, 0 off.</summary>
        public static FloatSetting SunCreases { get; private set; }

        /// <summary>0..4: the sun's glints by material in the lighting pass (Lighting/Shine.cs), a share of a dielectric's; 0 off (Unity's own highlight).</summary>
        public static FloatSetting Glints { get; private set; }

        /// <summary>0.2..1: the glints' roughness (one for every material: the game keeps none).</summary>
        public static FloatSetting GlintRoughness { get; private set; }

        /// <summary>0..1: the share of the glints' lobe given to a long tail (Burley 2012's GTR, gamma 1), so glints show away from the mirror angle too; 0 = GGX alone.</summary>
        public static FloatSetting GlintSpread { get; private set; }

        /// <summary>0..4: the back-scatter lobe added to every sun glint (Lighting/Shine.cs, Back: shine with the sun behind the camera), a share of a dielectric's 4%; 0 off.</summary>
        public static FloatSetting GlintBack { get; private set; }

        /// <summary>The sun's shadow cascades fitted to the zoom: the first ends at the camera's focus (Lighting/SunShadows.cs, CascadeFit).</summary>
        public static BoolSetting ShadowFit { get; private set; }

        /// <summary>The sun's shadow cascades dithered into each other at each split, for Light and Shade's anti-aliasing to average (Lighting/LightPasses.cs, Transition).</summary>
        public static BoolSetting CascadeTransition { get; private set; }

        /// <summary>0..3: the night air -- the city's glow on the sky and the lamps' halos (Lighting/GlarePass.cs, Night).</summary>
        public static FloatSetting NightAir { get; private set; }

        /// <summary>Past the shadow distance, the city's own shadows from its height field (step 11d).</summary>
        public static BoolSetting CityShadows { get; private set; }

        /// <summary>The sun's shadow strength by its height: as set (Render It!'s) with a high sun, lighter with a low one (Lighting/SunShadows.cs).</summary>
        public static BoolSetting SunShadows { get; private set; }

        /// <summary>0.3..1: the share of the set strength a low sun (10 degrees and down) keeps.</summary>
        public static FloatSetting LowSunShadows { get; private set; }

        /// <summary>Shadows as Render It! set them: soft, stable, this strength and resolution. Off: the game's.</summary>
        public static BoolSetting TakeShadows { get; private set; }

        /// <summary>0..1: how dark a shadow is against the light in the shade (1: the shade's light alone, real).</summary>
        public static FloatSetting ShadowStrength { get; private set; }

        /// <summary>0..3: Low, Medium, High, Very High (Unity's ShadowResolution).</summary>
        public static IntSetting ShadowQuality { get; private set; }

        // ---- panel -> Sky --------------------------------------------------------------------

        /// <summary>
        /// The sky is the mod's: a real sky (Preetham 1999) drawn over the game's by day, and the
        /// game's own sky (twilight, night, the fog's colour) with real air under it.
        /// </summary>
        public static BoolSetting TakeSky { get; private set; }

        /// <summary>
        /// The sky is the game's or a cubemap mod's (2026-12-12, a player with Dynamic Cubemaps; the author: "allow users to fallback to
        /// cubemaps"): the real sky off as with <see cref="TakeSky"/> off, AND the environment cubemap drawn on the sky alone by the Sky
        /// shader's pass 6 (SkyOverlay.HoldCubemap: what the game's classic fog Custom/PostProcess/Fog draws there, the one shader that
        /// shows a cubemap as the sky; the classic fog itself stays off since 2026-12-13, the author: "the game's fog looks awful"), AND
        /// Real Glass's water handed that cube (SkyLightCube + RealLight/CubeCopy; the author: "the sea becomes instantly too dark"), AND no stars of
        /// Light and Shade's, AND its sun's disc drawn over it (no glare: a cube may be cloudy). The light, the shade and the air stay
        /// Light and Shade's. Only on the Atmosphere tab, with a tooltip (2026-12-13; "(not recommended)" left the label 2026-12-15). No look or profile holds it
        /// (MyPresets.Covers): picking Natural leaves it as it is.
        /// </summary>
        public static BoolSetting CubemapSky { get; private set; }

        /// <summary>The sky from one atmosphere: Bruneton's precomputed scattering (Lighting/Atmosphere*.cs), off: Hosek-Wilkie's colour at the CIE clear sky's brightness.</summary>
        public static BoolSetting OneAtmosphere { get; private set; }

        /// <summary>One atmosphere's twilight: its sky down to 12 degrees below the horizon, the game's night (its day dome off) showing through from -1 (off: into the game's twilight by -3).</summary>
        public static BoolSetting AtmosphereTwilight { get; private set; }

        /// <summary>The twilight sky's brightness over the physical one, from 3 degrees below the horizon down (1 = 100%).</summary>
        public static FloatSetting TwilightBrightness { get; private set; }

        /// <summary>The shade's sky light from one atmosphere: its irradiance and its sky by direction in the daylight table's sky light's place.</summary>
        public static BoolSetting AtmosphereShade { get; private set; }

        /// <summary>Light and Shade's sky in full down to sunrise and sunset, into the game's twilight over the next 3 degrees (off: from 6 degrees up only).</summary>
        public static BoolSetting SkyAtSunset { get; private set; }

        /// <summary>The sky goes on below the horizon and the map's edge fades into it (Lighting/Horizon.cs).</summary>
        public static BoolSetting SkyBelow { get; private set; }

        /// <summary>What lies below the horizon: 0 a ground under the haze, 1 the sky carried on (Horizon.Look).</summary>
        public static IntSetting SkyBelowLook { get; private set; }

        /// <summary>How far in from the map's edge it fades into the distance, km.</summary>
        public static FloatSetting EdgeFade { get; private set; }

        /// <summary>The softer horizon ("Horizon softness"): how wide the band under the horizon is in which the sea goes over into the sky, 1 = Horizon.SoftWidth; 0 = none. (Until 0.1.5 HorizonSoftness, a strength; SettingsXml.)</summary>
        public static FloatSetting HorizonBlend { get; private set; }

        /// <summary>The game's shiny surfaces reflect the real sky and the city as lit, not the map theme's fixed daytime cubemap (Lighting/Reflection.cs).</summary>
        public static BoolSetting SkyReflections { get; private set; }

        /// <summary>The reflections' brightness, 1 = a wall in the shade reflects the sky's own light (x the game's reflectance).</summary>
        public static FloatSetting SkyReflectionStrength { get; private set; }

        /// <summary>The air is the mod's: haze that grows with distance, by day, in place of the game's fog and its horizon band.</summary>
        public static BoolSetting TakeAir { get; private set; }

        /// <summary>The distance haze, 1 = the visibility's own.</summary>
        public static FloatSetting AirHaze { get; private set; }

        /// <summary>Kilometres from the camera with no haze: dark things near it stay dark (Air.Transmittance). 0 = from the camera.</summary>
        public static FloatSetting AirStart { get; private set; }

        /// <summary>-1..0: the haze warmed toward 4000 K (Air.WarmHaze); 0 = the real sky's colour.</summary>
        public static FloatSetting HazeColour { get; private set; }

        /// <summary>Light shafts (step 11d): the air in the city's shadow scatters no sunlight, by its height field.</summary>
        public static BoolSetting CityShafts { get; private set; }

        /// <summary>How much of the sun's share of the air's light the shadowed air loses (1 = all of it).</summary>
        public static FloatSetting CityShaftStrength { get; private set; }

        /// <summary>The sun's disc in the real sky, 1 = SkyOverlay.DiscInner / DiscOuter degrees across its radius.</summary>
        public static FloatSetting SunDiscSize { get; private set; }

        /// <summary>The sun's disc's brightness, 1 = 25x the sun's light and lifted x1.5 on the finished picture (0: no disc).</summary>
        public static FloatSetting SunDiscBrightness { get; private set; }

        /// <summary>The sun's own glare (Lighting/SunGlare.cs): its glow, rays and lens ghosts on the finished picture, and the sky's curve washed toward white round it.</summary>
        public static BoolSetting SunGlare { get; private set; }

        // The Performance tab (Performance/, 2026-11-22): the game drawn with fewer calls. Each one
        // is its feature's switch, read and written through Performance/PerfSettings.cs.

        // Since 2026-12-27 the tab has one switch a kind of thing, FasterProps / FasterTrees / FasterBuildings; the parts below
        // each are rows without a UI (Performance/PerfSettings.cs, PartsOf).

        /// <summary>The tab's switch over BatchProps and InstanceProps.</summary>
        public static BoolSetting FasterProps { get; private set; }

        /// <summary>The tab's switch over InstanceTrees, GpuTrees and TreeLoop.</summary>
        public static BoolSetting FasterTrees { get; private set; }

        /// <summary>The tab's switch over FastBuildings and FastBuildingProps.</summary>
        public static BoolSetting FasterBuildings { get; private set; }

        /// <summary>Near props drawn 16 to a call (Performance/PropBatcher.cs).</summary>
        public static BoolSetting BatchProps { get; private set; }

        /// <summary>Near trees drawn with GPU instancing (Performance/TreeInstancer.cs).</summary>
        public static BoolSetting InstanceTrees { get; private set; }

        /// <summary>Near props drawn on the graphics card, one draw a kind (Performance/PropInstancer.cs; 2026-12-01).</summary>
        public static BoolSetting InstanceProps { get; private set; }

        /// <summary>Small and far props and far trees cast no shadow; two sun cascades (Performance/ShadowBudget.cs).</summary>
        public static BoolSetting ShadowBudget { get; private set; }

        /// <summary>The sun's shadow cascades at most: 0 = Game default, else 2 (Performance/ShadowBudget.cs; 2026-12-28).</summary>
        public static IntSetting ShadowCascades { get; private set; }

        /// <summary>The free trees' walk spread over worker threads (Performance/TreeLoop.cs).</summary>
        public static BoolSetting TreeLoop { get; private set; }

        /// <summary>The free trees chosen and drawn by the graphics card (Performance/GpuTrees.cs).</summary>
        public static BoolSetting GpuTrees { get; private set; }

        /// <summary>The Performance tab's Full detail distance: the preset the three distances below make (Performance/DetailDistance.cs; 2026-12-27).</summary>
        public static IntSetting DetailDistance { get; private set; }

        /// <summary>Metres buildings, roads and Intersection Marking Tool's markings are drawn in full detail.</summary>
        public static FloatSetting DetailBuildings { get; private set; }

        public static FloatSetting DetailRoads { get; private set; }

        public static FloatSetting DetailMarkings { get; private set; }

        /// <summary>
        /// With a Full detail distance set, Intersection Marking Tool's fillers and street lights go on past it in low detail
        /// (Performance/ImtFar.cs, ImtFarFillers.cs). Nothing at Game default since 2026-12-27.
        /// </summary>
        public static BoolSetting FarMarkings { get; private set; }

        /// <summary>Far buildings skip the game's per-building work, same picture (Performance/FarBuildings.cs; 2026-12-02).</summary>
        public static BoolSetting FastBuildings { get; private set; }

        /// <summary>Buildings' props worked out once per building and redrawn from that list (Performance/BuildingProps.cs; 2026-12-02).</summary>
        public static BoolSetting FastBuildingProps { get; private set; }

        /// <summary>The allocation probe: who allocates the managed memory that makes the game collect (Performance/AllocProbe.cs; 2026-12-06). Armed at the mod's start when on.</summary>
        public static BoolSetting AllocProbe { get; private set; }

        /// <summary>The sun glare's rays, 1 = as fitted to the reference.</summary>
        public static FloatSetting SunRays { get; private set; }

        /// <summary>The sun glare's lens ghosts, 1 = as fitted to the reference.</summary>
        public static FloatSetting SunFlare { get; private set; }

        /// <summary>Light and Shade's moon (Lighting/Moon.cs, MoonOverlay.cs): its phases and place by the game's days, its light from where it stands; the game's hidden.</summary>
        public static BoolSetting Moon { get; private set; }

        /// <summary>The moon's brightness, 1 = a full moon's highlands just short of white.</summary>
        public static FloatSetting MoonBrightness { get; private set; }

        /// <summary>The moon's size, 1 = Lighting.Moon.Radius degrees across its radius.</summary>
        public static FloatSetting MoonSize { get; private set; }

        /// <summary>Light and Shade's stars (Lighting/StarSky.cs, StarOverlay.cs): the game's own catalogue where the real sky has them, each seen by the night's limiting magnitude, and the Milky Way; the game's hidden. The author, 2026-11-27.</summary>
        public static BoolSetting Stars { get; private set; }

        /// <summary>The stars' brightness on screen, 1 = a star at the limit just seen (StarSky.AtLimit), the brightest near white (StarSky.Cap).</summary>
        public static FloatSetting StarBrightness { get; private set; }

        /// <summary>0..1: the city's light in the night sky, 0 = a dark site (21.9 mag/arcsec2 at the zenith), 1 = a city centre (StarSky.PollutionRange brighter); x 0.6..1 by how built up the land round the camera is.</summary>
        public static FloatSetting LightPollution { get; private set; }

        /// <summary>The stars' twinkle, 1 = StarSky.Twinkle as fitted (more toward the horizon).</summary>
        public static FloatSetting StarTwinkle { get; private set; }

        /// <summary>The Milky Way's brightness, 1 = StarSky.MilkyWayShown at a contrast of 1; it shows only under a dark enough sky.</summary>
        public static FloatSetting MilkyWay { get; private set; }

        /// <summary>0..2: the Cinematic look's city glow dome at night (Lighting/CityDome.cs), x its solved level; 0 = none (not built). The author, 2026-11-21: "can i change the settings in the mod panel?". Not part of any look.</summary>
        public static FloatSetting CityDomeBrightness { get; private set; }

        /// <summary>0..1: how much of the city the dome rises over (CityDome.DenseEnds): 0.5 = the 11-21 law (from 40% of the densest neighbourhood's floor-area ratio to 85%), lower the densest blocks only, 1 nearly every lit area. Not part of any look.</summary>
        public static FloatSetting CityDomeSpread { get; private set; }

        // ---- panel -> Picture ----------------------------------------------------------------

        /// <summary>DLSS 5's tone on the finished picture, by the sun's height (Lighting/Tone.cs): the shade lifted, the whites rolled off.</summary>
        public static BoolSetting Tone { get; private set; }

        /// <summary>0..2: how much of the tone's change of contrast is drawn (1 = DLSS 5's as measured).</summary>
        public static FloatSetting ToneStrength { get; private set; }

        /// <summary>0..2: how much of its grade (warmer dark tones, cooler bright ones) is drawn.</summary>
        public static FloatSetting ToneColour { get; private set; }

        /// <summary>0..2: from sunset on, a split tone on everything but the sky -- violet darks under warm lights (Tone.GroundTable); 0 none.</summary>
        public static FloatSetting DuskTone { get; private set; }

        /// <summary>0..2: by day, a split tone on everything but the sky -- lavender darker midtones, ivory bright ones (Tone.DayTable); 0 none.</summary>
        public static FloatSetting DayTone { get; private set; }

        /// <summary>0..2: the sunlit surfaces' own texture and colour kept off the flat top of the picture's curve (Lighting/Sunlit.cs); 0 the picture before 0.1.6.</summary>
        public static FloatSetting SunlitDetail { get; private set; }

        /// <summary>0..2: DLSS 5's definition by day, the small dark places deepened against their surroundings (Lighting/Definition.cs; 1 = as measured).</summary>
        public static FloatSetting Definition { get; private set; }

        /// <summary>0..1: the share of the definition's deepening that trees and grass keep (the normals' alpha; Lighting/Definition.cs).</summary>
        public static FloatSetting DefinitionTrees { get; private set; }

        /// <summary>0..1: how much an emitting pixel (brighter than its light could make it) keeps its own colour through the picture (Picture.ShowLight).</summary>
        public static FloatSetting ColouredLights { get; private set; }

        /// <summary>
        /// The Quick settings (the first tab, 2026-12-09): the player's own grade on the finished picture (Lighting/Grade.cs,
        /// the end of the tone pass), 1 / 1 / 1 / 0 = none. Contrast and saturation 0..2 (x), gamma 0.5..2 (above 1 brighter),
        /// warmth -1..1 (cold..warm). NEW names: the held 10-02 rows Contrast / Saturation default 1.23 / 1.25 and may sit in old
        /// files. A look's rows, so the profiles hold them (MyPresets.Covers takes the Quick settings tab's rows too, the author
        /// 12-09): Natural and Cinematic set them neutral.
        /// </summary>
        public static FloatSetting PictureContrast { get; private set; }
        public static FloatSetting PictureGamma { get; private set; }
        public static FloatSetting PictureSaturation { get; private set; }
        public static FloatSetting PictureWarmth { get; private set; }

        /// <summary>
        /// Quick settings (2026-12-09, the author: "more customization for the anti aliasing"): which anti-aliasing, stored by
        /// value: <see cref="AaTemporal"/> Light and Shade's (Lighting/TemporalAA.cs, the game's SMAA held off), <see cref="AaGame"/>
        /// the game's own (its SMAA as its options set it), <see cref="AaOff"/> none (the SMAA held off too). Render It!'s
        /// anti-aliasing (RenderItAntialiasing) still wins when chosen. Replaces 12-09's bool "Antialiasing" (SettingsXml reads it:
        /// false = the game's). <see cref="AaSmaaTemporal"/> (2026-12-13, the author: "an option for SMAA+TAA ... that would be the
        /// default"): Light and Shade's temporal with SMAA 1x on each frame before it (TemporalAA.Smaa); 0.1.3's default.
        /// <see cref="AaFsr"/> (2026-12-20, the author: "let's make SMAA + FSR the default"): AMD's FSR 3.1 in the solver's place, SMAA
        /// before it (TemporalAA.UseFsr); the default since 0.1.4. Where it cannot run (FsrShaders.Offered) SMAA + Temporal draws.
        /// </summary>
        public static IntSetting AntialiasingMode { get; private set; }

        public const int AaTemporal = 0, AaGame = 1, AaOff = 2, AaSmaaTemporal = 3, AaFsr = 4;

        /// <summary>Any of Light and Shade's own modes over time (SMAA + Temporal, Temporal, SMAA + FSR 3.1).</summary>
        public static bool AaIsTemporal(int mode)
        {
            return mode == AaTemporal || mode == AaSmaaTemporal || mode == AaFsr;
        }

        /// <summary>
        /// Hidden (no row, 2026-12-13): the temporal solver's filter (TemporalAA.Filters: the history read by Catmull-Rom);
        /// false = PPv1's bilinear read as before 0.1.3. For the author's live A/B; retire it (SettingsXml.Retired) once judged.
        /// </summary>
        public static BoolSetting TaaFilters { get; private set; }

        /// <summary>
        /// 0..1: the temporal anti-aliasing's history blend while the picture moves, from Independence.TaaMovingBlend (0.99, 0 =
        /// as before: the steadiest, the most smear when the camera moves) down to <see cref="TaaClearestMovingBlend"/> (1).
        /// The still blend stays Independence.TaaStillBlend (TaaEffect: weight = lerp(still, moving, motion x 6000), clamped).
        /// </summary>
        public static FloatSetting AntialiasingMotion { get; private set; }

        public const double TaaClearestMovingBlend = 0.85;

        /// <summary>
        /// FSR 3.1's sliders (Lighting/Fsr.cs), 0..1, drawn only while FSR is chosen. Strength: how long it blends frames (more =
        /// calmer, less = fewer trails); Motion: how clear it keeps a moving picture (less = steadier). 0.5 = AMD's own, both.
        /// </summary>
        public static FloatSetting FsrStrength { get; private set; }
        public static FloatSetting FsrMotion { get; private set; }

        /// <summary>0..1: the trails behind what moves by itself (cars) shortened, at the price of calm; 0 = AMD's own.</summary>
        public static FloatSetting FsrTrails { get; private set; }

        /// <summary>
        /// Quick settings (2026-12-09, the author: "a quick Sun intensity setting ... a quick all-in-one slider"): 0.25..2, the
        /// sun's light (not its disc, glare or the shade) x this on top of every other sun row, by day and under any sky
        /// (LightController, where ClearSun's share is applied). A NEW name: SunStrength is held (Scope.Sun) but still read.
        /// </summary>
        public static FloatSetting SunIntensity { get; private set; }

        /// <summary>Light and Shade's anti-aliasing's picture sharpened by AMD's contrast adaptive sharpening (Lighting/TemporalAA.cs).</summary>
        public static BoolSetting Sharpening { get; private set; }

        /// <summary>0..1: its strength, a share of CAS's strongest lobe (0.625 = AMD's default).</summary>
        public static FloatSetting SharpeningStrength { get; private set; }

        /// <summary>
        /// The textures' anisotropic filtering (Lighting/TextureFiltering.cs, 2026-12-09): 1 (off), 2, 4, 8 or 16. Each
        /// category takes the lower of its own level (props 8, citizens and vehicles 4, the rest 16) and this one, so 16
        /// is the levels as they were. The quality tier sets it (UI/Presets.cs). Acts only while Light and Shade holds
        /// the textures, and only with the game's own anisotropic filtering option on.
        /// </summary>
        public static IntSetting TextureAniso { get; private set; }

        /// <summary>
        /// The mip bias of the buildings', networks', props' and trees' textures (2026-12-09, a player asked for a sharper
        /// one): -1.5..+0.5, below 0 sharper. Citizens and vehicles take it +0.5; every other texture keeps +0.2.
        /// A look's row (Post-FX tab): the profiles hold it.
        /// </summary>
        public static FloatSetting TextureMipBias { get; private set; }

        /// <summary>Glare (step 11e, Lighting/GlarePass.cs): a few per cent of the light spread wide, before any tonemapper.</summary>
        public static BoolSetting Glare { get; private set; }

        /// <summary>0..1: the share of the light the glare spreads.</summary>
        public static FloatSetting GlareStrength { get; private set; }

        // The camera work (Lighting/LensPass.cs, LensEffect.cs, Lens.shader; 2026-11-06): every row off by default.
        // Exposure: compensation in stops, eye adaptation (its aim, limit, speeds for a brighter and a darker picture).
        public static FloatSetting CamExposureComp { get; private set; }
        public static BoolSetting CamAdapt { get; private set; }
        public static FloatSetting CamAdaptAim { get; private set; }
        public static FloatSetting CamAdaptLimit { get; private set; }
        public static FloatSetting CamAdaptBright { get; private set; }
        public static FloatSetting CamAdaptDark { get; private set; }
        // Depth of field: on, the centre's autofocus, the f-stop, the sensor's height (mm), the lens scale, the focus ease (s), the aperture's blades (0 round).
        public static BoolSetting CamDof { get; private set; }
        public static BoolSetting CamFocusAuto { get; private set; }
        public static FloatSetting CamFStop { get; private set; }
        public static FloatSetting CamSensor { get; private set; }
        public static FloatSetting CamLensScale { get; private set; }
        public static FloatSetting CamFocusEase { get; private set; }
        public static FloatSetting CamBlades { get; private set; }
        // Motion blur: on, the shutter angle (degrees), the cap (% of the picture's height).
        public static BoolSetting CamMotion { get; private set; }
        public static FloatSetting CamShutter { get; private set; }
        public static FloatSetting CamMotionCap { get; private set; }
        // The glare's stars (the aperture's lines, 0..1) and the lens dirt (0..1); the flare, vignette, chromatic
        // aberration, distortion (k1) and panini (0..1 each).
        public static FloatSetting CamStars { get; private set; }
        public static FloatSetting CamDirt { get; private set; }
        public static FloatSetting CamFlare { get; private set; }
        public static FloatSetting CamVignette { get; private set; }
        public static FloatSetting CamAberration { get; private set; }
        public static FloatSetting CamDistortion { get; private set; }
        public static FloatSetting CamPanini { get; private set; }

        /// <summary>The picture is the mod's: its curve in the game's tonemapper's place, the colour LUT off.</summary>
        public static BoolSetting TakePicture { get; private set; }

        /// <summary>Contrast round middle grey, 1 = the curve alone; 1.23 = the game's tonemapper with Relight2 Average.</summary>
        public static FloatSetting Contrast { get; private set; }

        /// <summary>1 = the light's own colour.</summary>
        public static FloatSetting Saturation { get; private set; }

        /// <summary>-100..100, as Render It!'s: + warmer.</summary>
        public static FloatSetting Temperature { get; private set; }

        /// <summary>-100..100, as Render It!'s: + magenta, - green.</summary>
        public static FloatSetting Tint { get; private set; }

        /// <summary>Keeps the map's colour LUT (the game's options) on after the picture.</summary>
        public static BoolSetting KeepGameLut { get; private set; }

        /// <summary>
        /// Every default, in one place. A new one reaches only new installs and a Reset: a player's
        /// file already lists every row.
        /// 2026-11-15 (the author: "save all of my current settings as the default"): every shown row
        /// is the author's LightAndShade.xml of that morning -- the shade by pixel at half size, real
        /// materials and materials by pixel (every part) on, no haze (from 10 km),
        /// definition on trees, the moon 300% / 65%, the lamps and vehicle lights as tuned, the
        /// camera tab's numbers. Held rows and housekeeping (logging, zoom, open headings) not taken.
        /// 2026-11-23 (the author: "Save my current settings as the Natural preset"): again, from their LightAndShade.xml of
        /// 11:47 -- every street lamp's shadow 100%, creases in sunlight 100%, light through leaves 300%, glints by
        /// material 70% at roughness 20%, sun rays 150%, the moon 100%, and the camera tab's depth of field (f/13.9, 16.5 mm,
        /// blur x13, focus 1.6 s, 8 blades; DOF itself still off). The same rows left out (held: shadow strength, contrast,
        /// colour, warmth; housekeeping: logging, zoom, open headings).
        /// </summary>
        public static class Defaults
        {
            // ---- housekeeping ----
            public const int Language = 0;

            /// <summary>The panels' look (ModsLibCS1.UI.Skin); Frosted glass as in Volumetric Weather and Real Glass until the alpha.</summary>
            public const int PanelSkin = 3; // Frosted glass, the alpha's only look (2026-12-02; Vanilla for a few hours that day): no row, unused (UI/PanelLook.cs)

            /// <summary>A new install starts on the built-in Natural profile (UI/Profiles.cs).</summary>
            public const string Profile = "(natural)";

            /// <summary>Each tab's first group open (the Quick settings and Unlock tabs have none).</summary>
            public const string PanelOpenGroups = "Sun,SunDisc,Tone,Exposure";
            public const bool UseUnifiedUI = true;
            public const bool DetailedLogging = false;

            /// <summary>Under the sister mods' buttons: Volumetric Weather 60, Volumetric Explosions 100, RealFlag 140, Real Glass 180, WarningLight 220.</summary>
            public const float HudButtonX = 10f;
            public const float HudButtonY = 260f;

            /// <summary>Degrees, vertical; the game's own is 33.7. 30 = a ~46 mm lens, real scale (Groundwork's 50 horizontal at 16:9).</summary>
            public const float CameraFieldOfView = 30f;

            /// <summary>The magnification, 1..100 (Zoom.CameraZoom.MaxZoom).</summary>
            public const float CameraZoom = 1f;

            /// <summary>The 30-degree field of view by default.</summary>
            public const bool RealisticCamera = true;

            /// <summary>The C key and its popup are opt-in (the author, 2026-12-05).</summary>
            public const bool ZoomPopup = false;

            public const bool LookCapture = false;

            /// <summary>The relief's gates as PortedMaterials ships them (1, 0.15, 0.45, 1, no tint).</summary>
            public const float ReliefOwnGate = Lighting.PortedMaterials.ReliefOwnStrength;
            public const float ReliefOwnFrom = Lighting.PortedMaterials.ReliefOwnFrom;
            public const float ReliefOwnTo = Lighting.PortedMaterials.ReliefOwnTo;
            public const float ReliefLitGate = Lighting.PortedMaterials.ReliefLitStrength;
            public const bool ReliefDebug = false;

            // ---- Light ---- (real daylight: the numbers in Lighting/Daylight.cs and LightFrame.cs)
            public const bool LightEnabled = true;

            /// <summary>
            /// The author, 2026-10-25: "I want this mod to be plug-and-play: the user subscribes, and
            /// bam, instantly their game looks exactly like mine, while keeping in mind that some people
            /// do prefer a different LUT, shadows, etc, which for them, RenderIt is the option" -- the
            /// options "off by default, meaning our mod takes control of all of it".
            /// </summary>
            public const bool RenderItLight = false;
            public const bool RenderItShadows = false;
            public const bool RenderItFog = false;
            public const bool RenderItTextures = false;
            public const bool RenderItAntialiasing = false;
            public const bool RenderItEffects = false;
            public const float Exposure = 0f;

            /// <summary>
            /// The light bench, 2026-10-24: DLSS 5's light asks for the real sun's curve and colour
            /// on Render It!'s noon sun, never under half of it (Lighting/SunCurve.cs). The author:
            /// "Let's go".
            /// </summary>
            public const bool SunCurve = true;
            public const float LowSun = 0.5f;

            /// <summary>
            /// The author, 2026-10-29: "Under no cloud cover at all, the sun is slightly too strong" --
            /// the light alone (the disc has its own row), the shade on its own scale.
            /// </summary>
            public const float ClearSun = 0.9f;
            public const bool TakeSun = true;
            /// <summary>
            /// Held (Scope.Sun off), yet still read by the sun's DISC (f.Sun = ... x SunStrength into
            /// SkyOverlay.SetDisc; the light takes the game's sun, the glare normalises its colour): 200%
            /// since 2026-11-15, the author's file, so a fresh install's disc is theirs ("match mine for
            /// now"). The light model's own default stays 1 (LightParams; test-settings skips this pair).
            /// </summary>
            public const float SunStrength = 2f;
            public const bool TakeFill = true;

            /// <summary>
            /// The author's own (2026-10-25: "save my current settings as default" -- plug and play, every
            /// subscriber's game the author's), as are every default below marked "the author's". Again
            /// 2026-10-29 ("Save my current settings as the default preset"): their LightAndShade.xml of that
            /// evening, every look, night, lamp, sun disc, moon and picture row; the rows Performance
            /// covers (shade by pixel's size, real materials) stay High's.
            /// </summary>
            public const float ShadeFill = 1f;

            /// <summary>
            /// The author, 2026-10-29: "During the day, there's still a kind of blueish filter". Their
            /// park pair (2026-10-27 13:18, RL vs DLSS 5, linear B/R of the dark tones): RL 1.16 near
            /// the camera, DLSS 5 0.81 -- half a stop bluer before any haze. Half the sky's blue kept.
            /// </summary>
            public const float ShadeBlue = 0.5f;

            /// <summary>
            /// Step 2 of the engine overhaul the author agreed on 2026-10-24 ("a directional ambient
            /// probe"; Lighting/AmbientProbe.cs).
            /// </summary>
            public const bool ShadeByDirection = true;

            /// <summary>
            /// Step 3 of the engine overhaul (2026-10-24, "AO + one bounce"; Lighting/IndirectLight.cs):
            /// on and in full, as the light bench draws it.
            /// </summary>
            public const bool ShadeByPixel = true;
            public const float ShadeByPixelStrength = 1f;

            /// <summary>
            /// Half (2026-11-15, the author: full size "takes a huge toll on performance ... there isn't a
            /// lot of difference"): a quarter of the gather. The benchmark of 2026-10-26 (4K): 5.4 ms in full.
            /// </summary>
            public const int ShadeByPixelSize = PixelSizeHalf;

            /// <summary>Four slices, as before the row (2026-12-23); the Medium tier two (UI/Presets.cs).</summary>
            public const int ShadeByPixelSlices = PixelSlicesAll;

            /// <summary>High: every feature, the shade by pixel at half size (Medium until 2026-11-15, when the full-size High went).</summary>
            public const int Performance = PresetHigh;

            /// <summary>Natural: the author's look, the defaults below (the author, 2026-10-26: "What we have now is Natural").</summary>
            public const int Look = LookNatural;
            public const int LookBase = LookNatural;
            public const int PerformanceBase = PresetHigh;

            /// <summary>Step 11b (the author, 2026-10-25: "Let's do 11b now").</summary>
            public const bool BounceColour = true;

            /// <summary>2026-11-12: off until the author had measured it in game; on since 0.1.2 (the author, 2026-12-09).</summary>
            public const bool ShadeByPixelFast = true;

            /// <summary>The bent normals (step 12, 2026-11-06): on, the score against Unreal's path tracer (tools\ue-bench.ps1 -Pixel -City) improves (0.157 -> 0.140 st over 51 view points, facade equal).</summary>
            public const float BentNormals = 1f;

            /// <summary>Step 11d (the author, 2026-10-25: "Let's do: 11c both stages, 11d, and 11e. We'll adjust the defaults later").</summary>
            public const bool CitySky = true;
            public const bool CityShadows = true;
            public const bool CityShafts = true;
            public const float CityShaftStrength = 1f;

            /// <summary>The author, 2026-10-26 ("Can we also control the sun's size and brightness?").</summary>
            public const float SunDiscSize = 0.85f;
            public const float SunDiscBrightness = 3f;

            /// <summary>The author, 2026-11-14 (two inZoi pictures: "let's try to match this look 1:1"): on, at the fit.</summary>
            public const bool SunGlare = true;

            /// <summary>The Performance tab, 2026-11-22: every switch on, as the author ran them.</summary>
            public const bool FasterProps = true;
            public const bool FasterTrees = true;
            public const bool FasterBuildings = true;
            public const bool BatchProps = true;
            public const bool InstanceTrees = true;
            public const bool InstanceProps = true;
            /// <summary>OFF since 0.1.2 (the author, 2026-12-09: "it really brings down the shadow quality"): its two
            /// cascades stretch the near cascade's texels over the whole shadow distance.</summary>
            public const bool ShadowBudget = false;
            /// <summary>The player's own count: nothing changed (2026-12-28).</summary>
            public const int ShadowCascades = 0;
            public const bool TreeLoop = true;
            public const bool GpuTrees = true;
            public const bool FarMarkings = true;

            /// <summary>The game's own distances (DetailDistance.GameDefault, GameReach): off until the reports are in (the author, 2026-12-27).</summary>
            public const int DetailDistance = 0;
            public const float DetailBuildings = 1000f;
            public const float DetailRoads = 1000f;
            public const float DetailMarkings = 1000f;

            /// <summary>2026-12-02: off until the author's first run with it; on since 0.1.2 (the author, 2026-12-09: "let's try them on by default").</summary>
            public const bool FastBuildings = true;

            /// <summary>2026-12-02: off until the author's first run with it; on since 0.1.2 (the author, 2026-12-09: "let's try them on by default").</summary>
            public const bool FastBuildingProps = true;

            /// <summary>2026-12-06: a probe, off until asked for.</summary>
            public const bool AllocProbe = false;

            public const float SunRays = 1.5f;
            public const float SunFlare = 1f;

            /// <summary>The author, 2026-10-26 ("can we have our own sun ... maybe having our own moon would help?"; a real moon, the night's light kept).</summary>
            public const bool Moon = true;
            public const float MoonBrightness = 1f;
            public const float MoonSize = 0.65f;

            /// <summary>The author, 2026-11-27 ("We missed a major thing: stars ... With sliders of course, intensity, light pollution etc.").</summary>
            public const bool Stars = true;
            /// <summary>175% since 0.1.2 (2026-12-08, the author's "RL 1" made Natural).</summary>
            public const float StarBrightness = 1.75f;
            public const float LightPollution = 0.4f;
            public const float StarTwinkle = 1f;
            public const float MilkyWay = 1f;

            /// <summary>The dome as the 11-21 build drew it: its level solved on picture 2, the city's spread at the middle.</summary>
            public const float CityDomeBrightness = 1f;
            public const float CityDomeSpread = 0.5f;

            /// <summary>The author's: a city's (10-20%), the light bench's against Unreal (was 40%, the slider's top).</summary>
            public const float GroundBounce = 0.15f;

            /// <summary>The author's: streets half as wide as their buildings are tall, downtown (was 0.5, a mixed city).</summary>
            public const float Buildings = 2f;

            /// <summary>
            /// Step 8 of the engine overhaul (2026-10-25, "Materials"; Lighting/Materials.cs): on. Built at
            /// roughness 70% and the real layer in full; the author's after the first run, "love it":
            /// the roughest (the layer reflects 1.2% of the sky seen square on, 5.3% at 6 degrees) at
            /// 45% -- one roughness for the whole city, as no asset carries its own. Off by default
            /// 2026-10-27 to 2026-11-15 (the author: "affecting performance a lot and it doesn't make a big
            /// difference").
            /// </summary>
            public const bool Materials = true;
            public const float MaterialRoughness = 1f;
            public const float MaterialStrength = 0.15f;

            /// <summary>
            /// The sun's highlight off (2026-10-25, docs\step8\layer-numbers.ps1): GGX puts +2.6 stops on
            /// sunlit ground seen low toward a 25-degree sun, +4.3 at 10, +5.5 at 2 (the forward peak
            /// at grazing both ways); DLSS 5, in the one capture that looks into the sun (view 1's
            /// mornings), makes that ground 0.2-0.5 stops DARKER than Light and Shade's light. Real ground
            /// (grass, soil, roof tiles, props) hides its lit sides from a viewer facing the sun; one
            /// microfacet roughness for every pixel cannot. The author's since 2026-10-29: 55%.
            /// </summary>
            public const float MaterialGlints = 0.55f;

            /// <summary>
            /// The author, 2026-11-23: "glint is very good, let's ... make it more obvious, even when the sun or moon
            /// aren't low". Dry roads and terrain carry no specular map (s = 0: the game's final pass shows no glint
            /// of any strength there), so their glint is the layer's own, on the stencil bit the game's ground writes.
            /// Flat 10% asphalt at roughness 0.6, a real dielectric: about x0.6-2 its diffuse looking toward a 50-degree
            /// sun, x0.1-0.2 away from it.
            /// 0.1.2 (2026-12-08, the author's "RL 1" made Natural): 15% at roughness 50% (were 100% at 60%).
            /// </summary>
            public const float MaterialGroundGlint = 0.15f;
            public const float MaterialGroundRoughness = 0.5f;

            /// <summary>Off until 2026-11-15, when it became the author's default: it moves the buildings onto a copy of the game's shader.</summary>
            public const bool MaterialsByPixel = true;

            /// <summary>The real strength: what was held against Unreal's path tracer (0.065 stops).</summary>
            public const float MaterialPixelStrength = 1f;

            /// <summary>The author's by eye (2026-11-06): PortedMaterials.ReliefTilt is 300% of the first value.</summary>
            public const float MaterialRelief = 1f;

            /// <summary>2026-12-02: off until the author had seen it in game; on (100%) since 0.1.2 (the author, 2026-12-09).</summary>
            public const float MaterialScreenReflections = 1f;

            /// <summary>Each on since 2026-11-15 (the author's settings); off until then.</summary>
            public const bool MaterialsPart = true;

            /// <summary>The author's: the clearest air (was 60 km, Preetham's turbidity 2.3, a clear day).</summary>
            public const float Visibility = 100f;
            public const bool CloudLight = true;

            /// <summary>The author's night (was 100%, the mod's own; 1100% "even better than DLSS5"; 860% since 2026-10-29).</summary>
            public const float NightLevel = 8.6f;

            /// <summary>
            /// The author, 2026-11-05: "the sky is pretty bright, but on the ground there's zero light
            /// whatsoever ... The ambient light at these times should be brighter" -- about +1 stop at
            /// 2 degrees under the horizon; the level designed from the pictures, not yet seen.
            /// </summary>
            public const float DuskLight = 1f;

            /// <summary>
            /// The author, 2026-10-27: "let's add ambient lighting around cities and high density
            /// lights" -- DLSS 5's night pair lifts the city's darks 1.5-3 stops in a warm light; the
            /// glow's own level, not yet seen.
            /// </summary>
            public const float CityGlow = 1f;

            /// <summary>Off: the night's own colours (the Cinematic look sets it, 2026-11-19).</summary>
            public const float NightColour = 0f;

            /// <summary>Off: the night sky is the game's (the Cinematic look sets it, 2026-11-19).</summary>
            public const float NightSky = 0f;

            /// <summary>Off: no blue hour (the Cinematic look sets it, 2026-11-19).</summary>
            public const float BlueHour = 0f;

            /// <summary>Off: the sky as before (the Cinematic look sets it, 2026-11-20).</summary>
            public const float SkyStyle = 0f;

            /// <summary>Half (the author, 2026-12-10: "Sun shafts by default should be 50% (incl. the Natural profile)").</summary>
            public const float SunShafts = 0.5f;

            /// <summary>Off: every light as before (the Cinematic look sets it, 2026-11-19).</summary>
            public const float LightStyle = 0f;

            /// <summary>
            /// The author, 2026-10-27: "look at how streetlights affect buildings ... the lights are
            /// 'diluted' just like they are in real life" -- the inverse square (Lamps), the game's
            /// light per lamp kept, paler (the alley pair: #251306 -> #2E1F0E). The author's since
            /// 2026-10-29: the game's colour, 130% bright, three times the reach and the cars' light; since
            /// 2026-11-15 (their settings): 65% bright, twice the reach, the cars' light four times.
            /// </summary>
            public const bool LampFade = true;
            public const float LampColour = 1f;
            public const float LampBrightness = 0.65f;
            public const float CarLights = 4f;
            public const float LampReach = 2f;

            /// <summary>
            /// The author, 2026-10-30: vehicles' lights "super limited ... to a few hundred meters" (each
            /// light's own fade, then the vehicle's draw distance). Four times the game's (the author's, 2026-11-15; was three).
            /// </summary>
            public const float CarLightDistance = 4f;

            /// <summary>
            /// The author, 2026-11-05: "the reach should be changeable too". Three times the game's (what
            /// Lamp reach gave headlights until they had their own row) until 2026-11-15; the author's 330% since.
            /// </summary>
            public const float CarReach = 3.3f;

            /// <summary>
            /// The author, 2026-11-05: "random like they are in real life by % ... some cars have
            /// yellow/warm lights, others LEDs". 45% halogen, 30% LED, the rest xenon, designed; the author's
            /// 65% / 35% since 2026-11-15.
            /// </summary>
            public const bool HeadlightVariety = true;
            public const float HeadlightWarm = 0.65f;
            public const float HeadlightLed = 0.35f;

            /// <summary>
            /// The author, 2026-11-05: "if no car is in front in a non-lit area, the car turns on high
            /// beams". 100%: twice the range, which is four times the light. The author's 120% since 2026-11-15.
            /// </summary>
            public const float HighBeams = 1.2f;

            /// <summary>
            /// The author, 2026-11-05: tail lights "are not super bright", "just a glow/beam on the back of
            /// the car". The brake five times the tail, as a real lamp's two filaments; the fade a
            /// filament's. Designed at 30% / 150% / 0.25 s / 100%; the author's 245% / 390% / 0.6 s / 110% since 2026-11-15.
            /// </summary>
            public const float TailLights = 2.45f;
            public const float BrakeLights = 3.9f;
            public const float BrakeFade = 0.6f;
            public const float TailReach = 1.1f;

            /// <summary>
            /// The author, 2026-10-30: a floodlight on a facade "not super realistic" beside a photo of
            /// wall washers (a crisp V up the wall). 75%: full light over the inner two thirds of the
            /// cone's angle, the fade over its outer third. Designed; the author's 80% since 2026-11-15.
            /// </summary>
            public const float SpotEdge = 0.8f;

            /// <summary>
            /// The author, 2026-10-30 ("Let's try it"): the game's Flood Light Short spills half its light
            /// all round (leak 0.5), 41% of the beam's light just past its rim. 25%: a quarter of that
            /// spill kept outside the beam, the beam as bright as before. Run: "Perfect".
            /// </summary>
            public const float SpotSpill = 0.25f;

            /// <summary>The author, 2026-10-30: "Yes let's do the fix" (a beam through a ledge). Off in the Low preset.</summary>
            public const bool LampShadows = true;

            /// <summary>On, full (2026-11-23: the author's settings made the defaults, Natural; "it's made a huge difference at night").</summary>
            public const float StreetLampShadows = 1f;

            /// <summary>2026-12-02: off until the author had seen it in game; on since 0.1.2 (the author, 2026-12-09).</summary>
            public const float HeadlightShadows = 1f;

            /// <summary>The author, 2026-12-27: Volumetric Weather's halos for players without it.</summary>
            public const bool SmallHalos = true;

            /// <summary>
            /// The author, 2026-10-22: "yes do try the sun shadow strength". DLSS 5 left Render It!'s
            /// 0.65 alone at noon and lightened it at 07:00 to about 0.45-0.5 (SunShadows' remarks).
            /// </summary>
            public const bool SunShadows = true;
            public const float LowSunShadows = 1f;

            /// <summary>
            /// The author, 2026-10-24: "my hope from us running our own Unity version was to overhaul the
            /// lighting system" -- step 1, the engine's own passes (the light bench's numbers in
            /// Lighting/LightPasses.cs).
            /// </summary>
            public const bool SunPass = true;

            /// <summary>Step 11a (the author, 2026-10-25: "Let's start 11a"); the reach the light bench chose (LightPasses).</summary>
            public const bool ContactShadows = true;
            public const float ContactShadowLength = 1f;

            /// <summary>The author, 2026-10-26: "let's do the PCSS, and leaves glowing" -- the real sun's size and the leaves' own share, not yet seen.</summary>
            public const float SoftShadows = 1f;
            public const float LeafGlow = 3f;
            public const float SoftSunCloud = 1f;

            /// <summary>
            /// 2026-11-12: off. DLSS 5 darkens creases on sunlit walls by 1-1.8 stops, which a clear sky's sharp
            /// sun does not (Unreal's path tracer scores it worse); a look for whoever wants it.
            /// </summary>
            public const float SunCreases = 1f;

            /// <summary>
            /// The author, 2026-10-28: "wire glints" -- opt-in. The light bench: from the city's cameras a
            /// few hundredths of a stop; close in toward a low sun +1 st at roughness 0.5 (+3 at 0.3).
            /// </summary>
            public const float Glints = 0.7f;
            public const float GlintRoughness = 0.2f;

            /// <summary>2026-11-23: half the lobe to the long tail, so windows and metal catch a high sun off the mirror angle.</summary>
            public const float GlintSpread = 0.5f;

            /// <summary>
            /// 2026-12-03: off until the author had seen it in game; 50% from 2026-12-08 ("RL 1" made Natural); OFF again 2026-12-09
            /// (the author, of glints with the sun behind the camera: "it should be off by default").
            /// </summary>
            public const float GlintBack = 0f;

            /// <summary>The light bench's cascades by the zoom (2026-10-26): close in, most small shadows the map lost come back.</summary>
            public const bool ShadowFit = true;

            /// <summary>2026-12-02: off until the author had seen it in game; on since 0.1.2 (the author, 2026-12-09).</summary>
            public const bool CascadeTransition = true;

            public const float NightAir = 1f;

            /// <summary>The author's Render It! profile: soft, Very High, stable fit; strength 100% (real: see ShadowControl).</summary>
            public const bool TakeShadows = true;
            public const float ShadowStrength = 1f;
            public const int ShadowQuality = 3;

            // ---- Sky ----
            public const bool TakeSky = true;
            public const bool CubemapSky = false;

            /// <summary>Step 11c (the author, 2026-10-25: "Let's go with your recommendation").</summary>
            public const bool OneAtmosphere = true;

            /// <summary>Step 11c, stages 2 and 3 (the author, 2026-10-25: "We'll adjust the defaults later"): the physical twilight and shade.</summary>
            public const bool AtmosphereTwilight = true;
            public const float TwilightBrightness = 1f;
            public const bool AtmosphereShade = true;

            /// <summary>
            /// Step 4 of the engine overhaul (10-24, "then the sky"): from 0 to 6 degrees the screen
            /// showed the game's yellow dome through Light and Shade's fading sky (docs PLAN-dusk-light v2).
            /// </summary>
            public const bool SkyAtSunset = true;

            /// <summary>
            /// The author, 2026-10-03, after the endless sea: "extend the sky shader to way below the
            /// map" -- "let's try both, haze and the sky continuing down". The fade: the game's own
            /// edge fog ramps over its last ~1 km (Hidden/DayNight/Fog: from 4800 + its 2800 m to 8640).
            /// The author's (2026-10-25): the sky carrying on, the last quarter of a km faded.
            /// </summary>
            public const bool SkyBelow = true;
            public const int SkyBelowLook = 1;
            public const float EdgeFade = 0.25f;

            /// <summary>The author, 2026-12-20, with a CS2 sea: "the horizon is too sharp ... like a linear gradient, can we try to make ours the same?" (Horizon.SoftWeight).</summary>
            public const float HorizonBlend = 1f;

            /// <summary>Step 6 of the engine overhaul (10-24): the theme's cube is a noon picture, at night too.</summary>
            public const bool SkyReflections = true;
            public const float SkyReflectionStrength = 1f;
            public const bool TakeAir = true;

            /// <summary>The author's (10-24, after the haze moved after the LUT: "some days don't have haze at all": none; 95% since 2026-10-29; none again since 2026-11-15, their settings: so Light shafts show nothing by default).</summary>
            public const float AirHaze = 0f;

            /// <summary>
            /// The author, 2026-11-04 (a CS2 harbour's dark water beside ours): from a city camera the
            /// air began at the lens and laid ~4% of the horizon's light over everything at 1.2 km. 2 km
            /// until 2026-11-15; the author's 10 km since.
            /// </summary>
            public const float AirStart = 10f;

            /// <summary>
            /// 2026-10-29 (the daytime blue): the same park pair's dark tones turn bluer with distance,
            /// RL 1.16 -> 2.06 B/R from the foreground to the skyline, DLSS 5 0.81 -> 1.29 -- the air
            /// took the sky look's 215% x the horizon's 175% saturation. The real sky's colour. Below 0%
            /// (the author, 2026-10-29: "should also allow warm haze"): toward a 4000 K white, -100%
            /// all of it (Air.WarmHaze). 2026-11-14: the sky's look is gone, so the row is its warm
            /// half only (-100..0%): above 0 there was nothing left to take.
            /// </summary>
            public const float HazeColour = 0f;

            // ---- Picture ---- (Lighting/Tone.cs; held: Lighting/Picture.cs)
            public const bool Tone = true;

            /// <summary>The author's (2026-10-25: DLSS 5's tone at 70%, its grade at half; 45% / 45% since 2026-10-29).</summary>
            public const float ToneStrength = 0.45f;
            public const float ToneColour = 0.45f;

            /// <summary>Off: no tone from sunset on, as before (the Cinematic look sets it, 2026-11-19).</summary>
            public const float DuskTone = 0f;

            /// <summary>Off: Natural's day as it is (the Cinematic look sets it, 2026-12-27).</summary>
            public const float DayTone = 0f;

            /// <summary>Whole, in both looks (the author, 2026-12-28); 0 is the daylight of 0.1.5 and before.</summary>
            public const float SunlitDetail = 1f;

            /// <summary>2026-10-27 (the author: "See how defined it looks"): DLSS 5's, as fitted to their pair; the author's 60% since 2026-10-29.</summary>
            public const float Definition = 0.6f;
            public const float DefinitionTrees = 1f;

            /// <summary>2026-11-03 (the author: warning lights "pinkish/diluted"): a red light red, a green one green -- the picture had pulled them toward white.</summary>
            public const float ColouredLights = 1f;

            /// <summary>Quick settings (2026-12-09): the player's grade, none by default; the anti-aliasing on (as before).</summary>
            public const float PictureContrast = 1f;
            public const float PictureGamma = 1f;
            public const float PictureSaturation = 1f;
            public const float PictureWarmth = 0f;
            public const int AntialiasingMode = AaFsr;
            public const bool TaaFilters = true;
            public const float AntialiasingMotion = 0f;
            public const float FsrStrength = 0.5f;
            public const float FsrMotion = 0.5f;
            public const float FsrTrails = 0f;
            public const float SunIntensity = 1f;

            /// <summary>The author, 2026-10-25 ("sharpening first"); AMD's default lobe (its sharpness 0) was 62.5%, the author's 55%.</summary>
            public const bool Sharpening = true;
            public const float SharpeningStrength = 0.55f;

            /// <summary>2026-12-09: the levels and the bias the textures had before these rows (the author's 'REAL Light' profile).</summary>
            public const int TextureAniso = 16;
            public const float TextureMipBias = -0.5f;

            /// <summary>Step 11e (the author, 2026-10-25: "We'll adjust the defaults later"): 4%, Call of Duty's bloom's order.</summary>
            public const bool Glare = true;
            public const float GlareStrength = 0.04f;
            public const bool TakePicture = true;

            // The camera work: all off (the game's camera as it is), and the numbers a turned-on row starts from.
            public const float CamExposureComp = 0f;
            public const bool CamAdapt = false;
            public const float CamAdaptAim = 0.1f;
            public const float CamAdaptLimit = 3f;
            public const float CamAdaptBright = 3f;
            public const float CamAdaptDark = 1f;
            public const bool CamDof = false;
            public const bool CamFocusAuto = true;
            public const float CamFStop = 13.9f;
            public const float CamSensor = 16.5f;
            public const float CamLensScale = 13f;
            public const float CamFocusEase = 1.6f;
            public const float CamBlades = 8f;
            public const bool CamMotion = false;
            public const float CamShutter = 45f;
            public const float CamMotionCap = 0.7f;
            public const float CamStars = 0f;
            public const float CamDirt = 0f;
            public const float CamFlare = 0f;
            public const float CamVignette = 0f;
            public const float CamAberration = 0f;
            public const float CamDistortion = 0f;
            public const float CamPanini = 0f;

            /// <summary>The game's tonemapper with Relight2 Average, calculated: Picture.RelightContrast.</summary>
            public const float Contrast = 1.23f;
            /// <summary>
            /// A camera's colour, not a colorimeter's (2026-10-02, the fifth run): the author's reference
            /// photograph averages saturation 0.62 below the sky against the game's 0.20; camera picture
            /// styles add 20-40%. Hue kept, never off the screen's colours (RealSky.Saturate).
            /// </summary>
            public const float Saturation = 1.25f;
            public const float Temperature = 0f;
            public const float Tint = 0f;
            public const bool KeepGameLut = false;
        }

        private static bool _initialised;

        /// <summary>True once every setting exists (the file is read straight after).</summary>
        public static bool IsInitialised
        {
            get { return _initialised; }
        }

        /// <summary>
        /// Constructs every setting with its default, then reads LightAndShade.xml over them. Called
        /// from Mod.OnEnabled, and defensively from everything that needs a setting before that
        /// could have run.
        /// </summary>
        public static void Init()
        {
            if (_initialised)
                return;

            try
            {
                if (GameSettings.FindSettingsFileByName(InMemory) == null)
                    GameSettings.AddSettingsFile(new SettingsFile { fileName = InMemory, dontSave = true });

                // In catalog order (UI/SettingsCatalog.cs), which is also the file's order.
                LightEnabled = new BoolSetting("LightEnabled", Defaults.LightEnabled);
                SunCurve = new BoolSetting("SunCurve", Defaults.SunCurve);
                LowSun = new FloatSetting("LowSun", Defaults.LowSun);
                ClearSun = new FloatSetting("ClearSun", Defaults.ClearSun);
                TakeSun = new BoolSetting("TakeSun", Defaults.TakeSun);
                SunStrength = new FloatSetting("SunStrength", Defaults.SunStrength);
                TakeFill = new BoolSetting("TakeFill", Defaults.TakeFill);
                ShadeFill = new FloatSetting("ShadeFill", Defaults.ShadeFill);
                ShadeBlue = new FloatSetting("ShadeBlue", Defaults.ShadeBlue);
                ShadeByDirection = new BoolSetting("ShadeByDirection", Defaults.ShadeByDirection);
                ShadeByPixel = new BoolSetting("ShadeByPixel", Defaults.ShadeByPixel);
                ShadeByPixelStrength = new FloatSetting("ShadeByPixelStrength", Defaults.ShadeByPixelStrength);
                ShadeByPixelSize = new IntSetting("ShadeByPixelSize", Defaults.ShadeByPixelSize);
                ShadeByPixelSlices = new IntSetting("ShadeByPixelSlices", Defaults.ShadeByPixelSlices);
                Performance = new IntSetting("Performance", Defaults.Performance);
                Look = new IntSetting("Look", Defaults.Look);
                LookBase = new IntSetting("LookBase", Defaults.LookBase);
                PerformanceBase = new IntSetting("PerformanceBase", Defaults.PerformanceBase);
                BounceColour = new BoolSetting("BounceColour", Defaults.BounceColour);
                ShadeByPixelFast = new BoolSetting("ShadeByPixelFast", Defaults.ShadeByPixelFast);
                BentNormals = new FloatSetting("BentNormals", Defaults.BentNormals);
                CitySky = new BoolSetting("CitySky", Defaults.CitySky);
                CityShadows = new BoolSetting("CityShadows", Defaults.CityShadows);
                CityShafts = new BoolSetting("CityShafts", Defaults.CityShafts);
                CityShaftStrength = new FloatSetting("CityShaftStrength", Defaults.CityShaftStrength);
                SunDiscSize = new FloatSetting("SunDiscSize", Defaults.SunDiscSize);
                SunDiscBrightness = new FloatSetting("SunDiscBrightness", Defaults.SunDiscBrightness);
                SunGlare = new BoolSetting("SunGlare", Defaults.SunGlare);
                FasterProps = new BoolSetting("FasterProps", Defaults.FasterProps);
                FasterTrees = new BoolSetting("FasterTrees", Defaults.FasterTrees);
                FasterBuildings = new BoolSetting("FasterBuildings", Defaults.FasterBuildings);
                BatchProps = new BoolSetting("BatchProps", Defaults.BatchProps);
                InstanceTrees = new BoolSetting("InstanceTrees", Defaults.InstanceTrees);
                InstanceProps = new BoolSetting("InstanceProps", Defaults.InstanceProps);
                ShadowBudget = new BoolSetting("ShadowBudget", Defaults.ShadowBudget);
                ShadowCascades = new IntSetting("ShadowCascades", Defaults.ShadowCascades);
                TreeLoop = new BoolSetting("TreeLoop", Defaults.TreeLoop);
                GpuTrees = new BoolSetting("GpuTrees", Defaults.GpuTrees);
                FarMarkings = new BoolSetting("FarMarkings", Defaults.FarMarkings);
                DetailDistance = new IntSetting("DetailDistance", Defaults.DetailDistance);
                DetailBuildings = new FloatSetting("DetailBuildings", Defaults.DetailBuildings);
                DetailRoads = new FloatSetting("DetailRoads", Defaults.DetailRoads);
                DetailMarkings = new FloatSetting("DetailMarkings", Defaults.DetailMarkings);
                FastBuildings = new BoolSetting("FastBuildings", Defaults.FastBuildings);
                FastBuildingProps = new BoolSetting("FastBuildingProps", Defaults.FastBuildingProps);
                AllocProbe = new BoolSetting("AllocProbe", Defaults.AllocProbe);
                SunRays = new FloatSetting("SunRays", Defaults.SunRays);
                SunFlare = new FloatSetting("SunFlare", Defaults.SunFlare);
                Moon = new BoolSetting("Moon", Defaults.Moon);
                MoonBrightness = new FloatSetting("MoonBrightness", Defaults.MoonBrightness);
                MoonSize = new FloatSetting("MoonSize", Defaults.MoonSize);
                Stars = new BoolSetting("Stars", Defaults.Stars);
                StarBrightness = new FloatSetting("StarBrightness", Defaults.StarBrightness);
                LightPollution = new FloatSetting("LightPollution", Defaults.LightPollution);
                StarTwinkle = new FloatSetting("StarTwinkle", Defaults.StarTwinkle);
                MilkyWay = new FloatSetting("MilkyWay", Defaults.MilkyWay);
                CityDomeBrightness = new FloatSetting("CityDomeBrightness", Defaults.CityDomeBrightness);
                CityDomeSpread = new FloatSetting("CityDomeSpread", Defaults.CityDomeSpread);
                GroundBounce = new FloatSetting("GroundBounce", Defaults.GroundBounce);
                Buildings = new FloatSetting("Buildings", Defaults.Buildings);
                Materials = new BoolSetting("Materials", Defaults.Materials);
                MaterialRoughness = new FloatSetting("MaterialRoughness", Defaults.MaterialRoughness);
                MaterialStrength = new FloatSetting("MaterialStrength", Defaults.MaterialStrength);
                MaterialGlints = new FloatSetting("MaterialGlints", Defaults.MaterialGlints);
                MaterialGroundGlint = new FloatSetting("MaterialGroundGlint", Defaults.MaterialGroundGlint);
                MaterialGroundRoughness = new FloatSetting("MaterialGroundRoughness", Defaults.MaterialGroundRoughness);
                MaterialsByPixel = new BoolSetting("MaterialsByPixel", Defaults.MaterialsByPixel);
                MaterialPixelStrength = new FloatSetting("MaterialPixelStrength", Defaults.MaterialPixelStrength);
                MaterialRelief = new FloatSetting("MaterialRelief", Defaults.MaterialRelief);
                MaterialScreenReflections = new FloatSetting("MaterialScreenReflections", Defaults.MaterialScreenReflections);
                MaterialsFar = new BoolSetting("MaterialsFar", Defaults.MaterialsPart);
                MaterialsOther = new BoolSetting("MaterialsOther", Defaults.MaterialsPart);
                MaterialsVehicles = new BoolSetting("MaterialsVehicles", Defaults.MaterialsPart);
                MaterialsProps = new BoolSetting("MaterialsProps", Defaults.MaterialsPart);
                Visibility = new FloatSetting("Visibility", Defaults.Visibility);
                CloudLight = new BoolSetting("CloudLight", Defaults.CloudLight);
                NightLevel = new FloatSetting("NightLevel", Defaults.NightLevel);
                DuskLight = new FloatSetting("DuskLight", Defaults.DuskLight);
                CityGlow = new FloatSetting("CityGlow", Defaults.CityGlow);
                NightColour = new FloatSetting("NightColour", Defaults.NightColour);
                NightSky = new FloatSetting("NightSky", Defaults.NightSky);
                BlueHour = new FloatSetting("BlueHour", Defaults.BlueHour);
                SkyStyle = new FloatSetting("SkyStyle", Defaults.SkyStyle);
                SunShafts = new FloatSetting("SunShafts", Defaults.SunShafts);
                LightStyle = new FloatSetting("LightStyle", Defaults.LightStyle);
                LampFade = new BoolSetting("LampFade", Defaults.LampFade);
                LampColour = new FloatSetting("LampColour", Defaults.LampColour);
                LampBrightness = new FloatSetting("LampBrightness", Defaults.LampBrightness);
                CarLights = new FloatSetting("CarLights", Defaults.CarLights);
                CarLightDistance = new FloatSetting("CarLightDistance", Defaults.CarLightDistance);
                CarReach = new FloatSetting("CarReach", Defaults.CarReach);
                HeadlightVariety = new BoolSetting("HeadlightVariety", Defaults.HeadlightVariety);
                HeadlightWarm = new FloatSetting("HeadlightWarm", Defaults.HeadlightWarm);
                HeadlightLed = new FloatSetting("HeadlightLed", Defaults.HeadlightLed);
                HighBeams = new FloatSetting("HighBeams", Defaults.HighBeams);
                TailLights = new FloatSetting("TailLights", Defaults.TailLights);
                BrakeLights = new FloatSetting("BrakeLights", Defaults.BrakeLights);
                BrakeFade = new FloatSetting("BrakeFade", Defaults.BrakeFade);
                TailReach = new FloatSetting("TailReach", Defaults.TailReach);
                LampReach = new FloatSetting("LampReach", Defaults.LampReach);
                SpotEdge = new FloatSetting("SpotEdge", Defaults.SpotEdge);
                SpotSpill = new FloatSetting("SpotSpill", Defaults.SpotSpill);
                LampShadows = new BoolSetting("LampShadows", Defaults.LampShadows);
                StreetLampShadows = new FloatSetting("StreetLampShadows", Defaults.StreetLampShadows);
                HeadlightShadows = new FloatSetting("HeadlightShadows", Defaults.HeadlightShadows);
                SmallHalos = new BoolSetting("SmallHalos", Defaults.SmallHalos);
                SunPass = new BoolSetting("SunPass", Defaults.SunPass);
                ContactShadows = new BoolSetting("ContactShadows", Defaults.ContactShadows);
                ContactShadowLength = new FloatSetting("ContactShadowLength", Defaults.ContactShadowLength);
                SoftShadows = new FloatSetting("SoftShadows", Defaults.SoftShadows);
                LeafGlow = new FloatSetting("LeafGlow", Defaults.LeafGlow);
                SoftSunCloud = new FloatSetting("SoftSunCloud", Defaults.SoftSunCloud);
                SunCreases = new FloatSetting("SunCreases", Defaults.SunCreases);
                Glints = new FloatSetting("Glints", Defaults.Glints);
                GlintRoughness = new FloatSetting("GlintRoughness", Defaults.GlintRoughness);
                GlintSpread = new FloatSetting("GlintSpread", Defaults.GlintSpread);
                GlintBack = new FloatSetting("GlintBack", Defaults.GlintBack);
                ShadowFit = new BoolSetting("ShadowFit", Defaults.ShadowFit);
                CascadeTransition = new BoolSetting("CascadeTransition", Defaults.CascadeTransition);
                NightAir = new FloatSetting("NightAir", Defaults.NightAir);
                SunShadows = new BoolSetting("SunShadows", Defaults.SunShadows);
                LowSunShadows = new FloatSetting("LowSunShadows", Defaults.LowSunShadows);
                TakeShadows = new BoolSetting("TakeShadows", Defaults.TakeShadows);
                ShadowStrength = new FloatSetting("ShadowStrength", Defaults.ShadowStrength);
                ShadowQuality = new IntSetting("ShadowQuality", Defaults.ShadowQuality);

                TakeSky = new BoolSetting("TakeSky", Defaults.TakeSky);
                CubemapSky = new BoolSetting("CubemapSky", Defaults.CubemapSky);
                SkyAtSunset = new BoolSetting("SkyAtSunset", Defaults.SkyAtSunset);
                OneAtmosphere = new BoolSetting("OneAtmosphere", Defaults.OneAtmosphere);
                AtmosphereTwilight = new BoolSetting("AtmosphereTwilight", Defaults.AtmosphereTwilight);
                TwilightBrightness = new FloatSetting("TwilightBrightness", Defaults.TwilightBrightness);
                AtmosphereShade = new BoolSetting("AtmosphereShade", Defaults.AtmosphereShade);
                SkyBelow = new BoolSetting("SkyBelow", Defaults.SkyBelow);
                SkyBelowLook = new IntSetting("SkyBelowLook", Defaults.SkyBelowLook);
                EdgeFade = new FloatSetting("EdgeFade", Defaults.EdgeFade);
                HorizonBlend = new FloatSetting("HorizonBlend", Defaults.HorizonBlend);
                SkyReflections = new BoolSetting("SkyReflections", Defaults.SkyReflections);
                SkyReflectionStrength = new FloatSetting("SkyReflectionStrength", Defaults.SkyReflectionStrength);
                TakeAir = new BoolSetting("TakeAir", Defaults.TakeAir);
                AirHaze = new FloatSetting("AirHaze", Defaults.AirHaze);
                AirStart = new FloatSetting("AirStart", Defaults.AirStart);
                HazeColour = new FloatSetting("HazeColour", Defaults.HazeColour);

                Tone = new BoolSetting("Tone", Defaults.Tone);
                ToneStrength = new FloatSetting("ToneStrength", Defaults.ToneStrength);
                ToneColour = new FloatSetting("ToneColour", Defaults.ToneColour);
                DuskTone = new FloatSetting("DuskTone", Defaults.DuskTone);
                DayTone = new FloatSetting("DayTone", Defaults.DayTone);
                SunlitDetail = new FloatSetting("SunlitDetail", Defaults.SunlitDetail);
                Definition = new FloatSetting("Definition", Defaults.Definition);
                DefinitionTrees = new FloatSetting("DefinitionTrees", Defaults.DefinitionTrees);
                ColouredLights = new FloatSetting("ColouredLights", Defaults.ColouredLights);
                PictureContrast = new FloatSetting("PictureContrast", Defaults.PictureContrast);
                PictureGamma = new FloatSetting("PictureGamma", Defaults.PictureGamma);
                PictureSaturation = new FloatSetting("PictureSaturation", Defaults.PictureSaturation);
                PictureWarmth = new FloatSetting("PictureWarmth", Defaults.PictureWarmth);
                AntialiasingMode = new IntSetting("AntialiasingMode", Defaults.AntialiasingMode);
                TaaFilters = new BoolSetting("TaaFilters", Defaults.TaaFilters);
                AntialiasingMotion = new FloatSetting("AntialiasingMotion", Defaults.AntialiasingMotion);
                FsrStrength = new FloatSetting("FsrStrength", Defaults.FsrStrength);
                FsrMotion = new FloatSetting("FsrMotion", Defaults.FsrMotion);
                FsrTrails = new FloatSetting("FsrTrails", Defaults.FsrTrails);
                SunIntensity = new FloatSetting("SunIntensity", Defaults.SunIntensity);
                Sharpening = new BoolSetting("Sharpening", Defaults.Sharpening);
                SharpeningStrength = new FloatSetting("SharpeningStrength", Defaults.SharpeningStrength);
                TextureAniso = new IntSetting("TextureAniso", Defaults.TextureAniso);
                TextureMipBias = new FloatSetting("TextureMipBias", Defaults.TextureMipBias);
                Glare = new BoolSetting("Glare", Defaults.Glare);
                GlareStrength = new FloatSetting("GlareStrength", Defaults.GlareStrength);
                CamExposureComp = new FloatSetting("CamExposureComp", Defaults.CamExposureComp);
                CamAdapt = new BoolSetting("CamAdapt", Defaults.CamAdapt);
                CamAdaptAim = new FloatSetting("CamAdaptAim", Defaults.CamAdaptAim);
                CamAdaptLimit = new FloatSetting("CamAdaptLimit", Defaults.CamAdaptLimit);
                CamAdaptBright = new FloatSetting("CamAdaptBright", Defaults.CamAdaptBright);
                CamAdaptDark = new FloatSetting("CamAdaptDark", Defaults.CamAdaptDark);
                CamDof = new BoolSetting("CamDof", Defaults.CamDof);
                CamFocusAuto = new BoolSetting("CamFocusAuto", Defaults.CamFocusAuto);
                CamFStop = new FloatSetting("CamFStop", Defaults.CamFStop);
                CamSensor = new FloatSetting("CamSensor", Defaults.CamSensor);
                CamLensScale = new FloatSetting("CamLensScale", Defaults.CamLensScale);
                CamFocusEase = new FloatSetting("CamFocusEase", Defaults.CamFocusEase);
                CamBlades = new FloatSetting("CamBlades", Defaults.CamBlades);
                CamMotion = new BoolSetting("CamMotion", Defaults.CamMotion);
                CamShutter = new FloatSetting("CamShutter", Defaults.CamShutter);
                CamMotionCap = new FloatSetting("CamMotionCap", Defaults.CamMotionCap);
                CamStars = new FloatSetting("CamStars", Defaults.CamStars);
                CamDirt = new FloatSetting("CamDirt", Defaults.CamDirt);
                CamFlare = new FloatSetting("CamFlare", Defaults.CamFlare);
                CamVignette = new FloatSetting("CamVignette", Defaults.CamVignette);
                CamAberration = new FloatSetting("CamAberration", Defaults.CamAberration);
                CamDistortion = new FloatSetting("CamDistortion", Defaults.CamDistortion);
                CamPanini = new FloatSetting("CamPanini", Defaults.CamPanini);
                TakePicture = new BoolSetting("TakePicture", Defaults.TakePicture);
                Exposure = new FloatSetting("Exposure", Defaults.Exposure);
                Contrast = new FloatSetting("Contrast", Defaults.Contrast);
                Saturation = new FloatSetting("Saturation", Defaults.Saturation);
                Temperature = new FloatSetting("Temperature", Defaults.Temperature);
                Tint = new FloatSetting("Tint", Defaults.Tint);
                KeepGameLut = new BoolSetting("KeepGameLut", Defaults.KeepGameLut);
                RenderItLight = new BoolSetting("RenderItLight", Defaults.RenderItLight);
                RenderItShadows = new BoolSetting("RenderItShadows", Defaults.RenderItShadows);
                RenderItFog = new BoolSetting("RenderItFog", Defaults.RenderItFog);
                RenderItTextures = new BoolSetting("RenderItTextures", Defaults.RenderItTextures);
                RenderItAntialiasing = new BoolSetting("RenderItAntialiasing", Defaults.RenderItAntialiasing);
                RenderItEffects = new BoolSetting("RenderItEffects", Defaults.RenderItEffects);

                Language = new IntSetting("Language", Defaults.Language);
                PanelKey = new SavedInputKey("PanelKey", InMemory, DefaultPanelKey, false);
                ToggleKey = new SavedInputKey("ToggleKey", InMemory, DefaultToggleKey, false);
                PanelSkin = new IntSetting("PanelSkin", Defaults.PanelSkin);
                PanelOpenGroups = new TextSetting("PanelOpenGroups", Defaults.PanelOpenGroups);
                UseUnifiedUI = new BoolSetting("UseUnifiedUI", Defaults.UseUnifiedUI);
                DetailedLogging = new BoolSetting("DetailedLogging", Defaults.DetailedLogging);
                RealGlassProfileSet = new BoolSetting("RealGlassProfileSet", false);
                WeatherProfileSet = new BoolSetting("WeatherProfileSet", false);
                WeatherProfileOf012 = new BoolSetting("WeatherProfileOf012", false);
                WeatherProfileSplit = new BoolSetting("WeatherProfileSplit", false);
                NaturalOf012 = new BoolSetting("NaturalOf012", true);
                NaturalOf013 = new BoolSetting("NaturalOf013", true);
                NaturalOf014 = new BoolSetting("NaturalOf014", true);
                FsrForAll = new BoolSetting("FsrForAll", true);
                Profile = new TextSetting("Profile", Defaults.Profile);

                HudButtonX = new FloatSetting("HudButtonX", Defaults.HudButtonX);
                HudButtonY = new FloatSetting("HudButtonY", Defaults.HudButtonY);
                CameraFieldOfView = new FloatSetting("CameraFieldOfView", Defaults.CameraFieldOfView);
                CameraZoom = new FloatSetting("CameraZoom", Defaults.CameraZoom);
                RealisticCamera = new BoolSetting("RealisticCamera", Defaults.RealisticCamera);
                ZoomPopup = new BoolSetting("ZoomPopup", Defaults.ZoomPopup);
                LookCapture = new BoolSetting("LookCapture", Defaults.LookCapture);
                ReliefOwnGate = new FloatSetting("ReliefOwnGate", Defaults.ReliefOwnGate);
                ReliefOwnFrom = new FloatSetting("ReliefOwnFrom", Defaults.ReliefOwnFrom);
                ReliefOwnTo = new FloatSetting("ReliefOwnTo", Defaults.ReliefOwnTo);
                ReliefLitGate = new FloatSetting("ReliefLitGate", Defaults.ReliefLitGate);
                ReliefDebug = new BoolSetting("ReliefDebug", Defaults.ReliefDebug);

                // Before the file is read: reading it walks the catalog, and building the catalog
                // calls Init.
                _initialised = true;
            }
            catch (Exception e)
            {
                Debug.LogError("[RealLight] Could not initialise settings.");
                Debug.LogException(e);
                return;
            }

            SettingsXml.Load();
        }

        /// <summary>
        /// F10: free in the game (its default keys use F1, F7 and F12 only) and among the mods
        /// installed here (WarningLight's scan, 2026-10-01: Missile Disaster F9, FreeFill F5, ModTools
        /// F7, the sister mods F2, F3, F4, F6 and F8). A property because SavedInputKey.Encode is a
        /// method, so it cannot be a const.
        /// </summary>
        public static int DefaultPanelKey
        {
            get { return SavedInputKey.Encode(KeyCode.F10, false, false, false); }
        }

        /// <summary>Shift+F10: the panel's key with Shift, for comparing the mod's light with the game's.</summary>
        public static int DefaultToggleKey
        {
            get { return SavedInputKey.Encode(KeyCode.F10, false, true, false); }
        }
    }
}
