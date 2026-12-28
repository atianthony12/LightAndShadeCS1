using System;

namespace RealLight.Lighting
{
    /// <summary>
    /// Unity 5.6's own colour conversions, as the engine applies them to light and ambient
    /// colours in linear colour space (probed in the 5.6.6 editor, 2026-10-01): the sRGB curve up
    /// to 1, a plain 2.2 power above it. Pure, so the offline tests use the same numbers the
    /// engine does (Mathf.GammaToLinearSpace matched both branches to 5 decimals).
    /// </summary>
    public static class ColourSpace
    {
        public static double GammaToLinear(double v)
        {
            if (v <= 0.04045) return v / 12.92;
            if (v < 1.0) return Math.Pow((v + 0.055) / 1.055, 2.4);
            return Math.Pow(v, 2.2);
        }

        public static double LinearToGamma(double v)
        {
            if (v <= 0.0) return 0.0;
            if (v <= 0.0031308) return v * 12.92;
            if (v < 1.0) return 1.055 * Math.Pow(v, 1.0 / 2.4) - 0.055;
            return Math.Pow(v, 1.0 / 2.2);
        }

        public static Rgb LinearToGamma(Rgb c)
        {
            return new Rgb(LinearToGamma(c.R), LinearToGamma(c.G), LinearToGamma(c.B));
        }

        public static Rgb GammaToLinear(Rgb c)
        {
            return new Rgb(GammaToLinear(c.R), GammaToLinear(c.G), GammaToLinear(c.B));
        }
    }

    /// <summary>
    /// How Unity 5.6 turns the three trilight colours (sky, equator, ground; linear) into the
    /// ambient a surface gets, read off ShadeSH9 in the 5.6.6 editor (2026-10-01): one colour at
    /// 0.5 and the other two black, for an up, a sideways and a down normal. A wall does NOT get
    /// the equator colour: it gets 82% of it and 9% of each of the other two; the top and the
    /// bottom get theirs with 6% of the equator taken off and 6% of the opposite one added.
    /// Solved the other way round here, so the light a surface ends up with is the one asked for.
    /// </summary>
    public static class AmbientMix
    {
        public const double Cross = 0.05882;   // up from ground, down from sky (+); up/down from equator (-)
        public const double Side = 0.08825;    // a wall from the sky and from the ground
        public const double Middle = 0.82354;  // a wall from the equator

        /// <summary>What an up, a sideways and a down surface get from these trilight colours.</summary>
        public static void Forward(Rgb sky, Rgb equator, Rgb ground, out Rgb up, out Rgb side, out Rgb down)
        {
            up = sky + equator * -Cross + ground * Cross;
            side = sky * Side + equator * Middle + ground * Side;
            down = sky * Cross + equator * -Cross + ground;
        }

        /// <summary>
        /// The trilight colours that give these three surfaces their light. A colour the solution
        /// would make negative is held at 0 (the surfaces then get a little more than asked).
        /// </summary>
        public static void Solve(Rgb up, Rgb side, Rgb down, out Rgb sky, out Rgb equator, out Rgb ground)
        {
            double sr, er, gr, sg, eg, gg, sb, eb, gb;
            SolveChannel(up.R, side.R, down.R, out sr, out er, out gr);
            SolveChannel(up.G, side.G, down.G, out sg, out eg, out gg);
            SolveChannel(up.B, side.B, down.B, out sb, out eb, out gb);
            sky = new Rgb(sr, sg, sb);
            equator = new Rgb(er, eg, eb);
            ground = new Rgb(gr, gg, gb);
        }

        private static void SolveChannel(double u, double w, double d, out double s, out double e, out double g)
        {
            // [ 1      -C    C ] [s]   [u]
            // [ S       M    S ] [e] = [w]
            // [ C      -C    1 ] [g]   [d]
            double a11 = 1, a12 = -Cross, a13 = Cross;
            double a21 = Side, a22 = Middle, a23 = Side;
            double a31 = Cross, a32 = -Cross, a33 = 1;

            double det = a11 * (a22 * a33 - a23 * a32) - a12 * (a21 * a33 - a23 * a31) + a13 * (a21 * a32 - a22 * a31);
            s = (u * (a22 * a33 - a23 * a32) - a12 * (w * a33 - a23 * d) + a13 * (w * a32 - a22 * d)) / det;
            e = (a11 * (w * a33 - a23 * d) - u * (a21 * a33 - a23 * a31) + a13 * (a21 * d - w * a31)) / det;
            g = (a11 * (a22 * d - w * a32) - a12 * (a21 * d - w * a31) + u * (a21 * a32 - a22 * a31)) / det;

            s = Math.Max(0, s);
            e = Math.Max(0, e);
            g = Math.Max(0, g);
        }
    }

    /// <summary>The settings the light is made from, in their own units. Pure.</summary>
    public sealed class LightParams
    {
        // The defaults are Settings.Defaults' (tools\test-settings.ps1 checks them field by field):
        // the author's own since 2026-10-25, a new install's look. 1 is still the real light's.

        /// <summary>Stops (EV) on every light together: sun, moon, ambient, sky.</summary>
        public double ExposureEv;

        /// <summary>The sun alone, 1 = real daylight at <see cref="LightFrame.ReferenceSun"/>.</summary>
        public double SunStrength = 1.0;

        /// <summary>The ambient (sky + ground light), 1 = what the real sky and ground give.</summary>
        public double ShadeFill = 1.0;

        /// <summary>The blue of the sky's light by day (0..1): 1 the real sky's colour, 0 neutral at its luminance (<see cref="LightFrame.ShadeBlueFull"/>).</summary>
        public double ShadeBlue = 0.5;

        /// <summary>How much light the ground reflects (0..1): a city is 0.10-0.20.</summary>
        public double GroundAlbedo = 0.15;

        /// <summary>Kilometres: the haze of the air.</summary>
        public double VisibilityKm = 100.0;

        /// <summary>The moon and the night's ambient, 1 = the mod's night.</summary>
        public double NightLevel = 8.6;

        /// <summary>The city's own light at night, 1 = <see cref="LightFrame.CityGlowSky"/> under a wholly built city (on the night's scale).</summary>
        public double CityGlow = 1.0;

        /// <summary>The light on the ground from a low sun to the end of the twilight, 1 = <see cref="LightFrame.DuskSky"/> (on the day's scale).</summary>
        public double DuskLight = 1.0;

        /// <summary>0..1: the night floor's and the city glow's colour toward <see cref="LightFrame.NightViolet"/> (<see cref="LightFrame.NightTint"/>), 0 their own.</summary>
        public double NightColour;

        /// <summary>Clouds change the light: brighter, greyer shade (Kasten & Czeplak 1980).</summary>
        public bool CloudLight = true;

        /// <summary>
        /// The buildings round a street, as its height-to-width ratio (0 = open country, 1 = a street
        /// as wide as its buildings are tall): how much of the light in the shade comes off other walls.
        /// </summary>
        public double Canyon = 2.0;

        /// <summary>
        /// The share of the aureole (the bright sky round the sun) drawn as its own light through the
        /// sun's shadow (Light and Shade's lighting pass, <see cref="LightFrame.Aureole"/>) and taken out of
        /// the shade, 0..1. Only while that pass draws: else the shade keeps it, as before.
        /// </summary>
        public double AureoleLight;

        // ---- per frame, from the game (not settings) ----

        /// <summary>The sky's cloud cover, 0..1 (Volumetric Weather's, else the game's weather).</summary>
        public double CloudCover;

        /// <summary>How built up the land round the camera's focus is, 0 open country .. 1 a city's heart (<see cref="CityLights.Share"/>).</summary>
        public double CityShare;

        /// <summary>
        /// The clouds' shadows are drawn by someone else (Volumetric Weather's cookie on the sun): the
        /// sun is then left at full strength, the shadows do the dimming.
        /// </summary>
        public bool CloudShadowsDrawn;

        /// <summary>
        /// The luminance of the sun the game drew this frame, when the sun is not Light and Shade's;
        /// negative when it is. What a sunlit wall is lit by, for the wall's contrast.
        /// </summary>
        public double GameSun = -1.0;

        /// <summary>
        /// The light in the shade and the skies on this scale: 1 under Light and Shade's sun; under the
        /// game's, its sun over the real one (<see cref="LightFrame.FollowScale"/>, the last one taken
        /// while the sun was high enough), so they keep the real sky's ratio to the sun on screen.
        /// </summary>
        public double SunScale = 1.0;
    }

    /// <summary>
    /// One frame's light: everything the mod writes over the game's own, from the sun's height and
    /// the settings. Pure (tools/test-light.ps1).
    /// </summary>
    public sealed class LightFrame
    {
        /// <summary>
        /// The sun's luminance, on a surface facing it, at the reference height (60 degrees) and
        /// 100%: the author's game before the mod (sun (4.11 2.97 1.77) linear, 2026-09-30 log), so
        /// the picture's exposure stays where the author's camera is set.
        /// </summary>
        public const double ReferenceSun = 3.13;

        /// <summary>The night at 100%: the moon (on a surface facing it) and the ambient on level ground.</summary>
        public const double NightMoon = 0.08;
        public const double NightSky = 0.035;

        /// <summary>Moonlight and the night sky's light, cool as the eye sees them at night.</summary>
        public static readonly Rgb MoonColour = new Rgb(0.78, 0.86, 1.0).Chroma;
        public static readonly Rgb NightSkyColour = new Rgb(0.60, 0.74, 1.0).Chroma;

        /// <summary>
        /// THE CITY'S GLOW: a city's lamps and windows light the air and the cloud base above it, and
        /// its lit streets the walls round them -- the night light of a city is its own, not the sky's
        /// (Kyba, Ruhtz, Fischer, Hoelker, "Cloud coverage acts as an amplifier for ecological light
        /// pollution in urban ecosystems", PLoS ONE 6, 2011: Berlin's overcast sky up to ten times its
        /// clear one; on the ground, less). On level ground under a wholly built city's clear sky
        /// (<see cref="LightParams.CityShare"/> 1), the night sky's own light again, on the night's
        /// scale (NightLevel); under cloud x (1 + <see cref="CityGlowCloud"/> c). Sized on the author's
        /// 10-27 pair (RL vs DLSS 5, 21:44, cloud 64%, NightLevel 860%): DLSS 5 lifts the city's darks
        /// 1.5-3.2 stops on screen, a near-constant warm light; this gives +1.5 stops of light there.
        /// </summary>
        public const double CityGlowSky = NightSky;

        public const double CityGlowCloud = 2.0;

        /// <summary>
        /// The glow's colour: warm white, sodium and warm LED lamps off the city's walls (the pair's
        /// added light over the surfaces' own colour about 1 : 0.9 : 0.6).
        /// </summary>
        public static readonly Rgb CityGlowColour = new Rgb(1.0, 0.78, 0.50).Chroma;

        /// <summary>
        /// "Night light colour" at 100% (<see cref="NightTint"/>): the colour the night floor and the
        /// city's glow take, magenta-violet with green the lowest channel (Cinematic's night: its unlit roofs
        /// .26/.19/.55 on screen, docs\cinematic\reference.md), at luminance 1. A look, not a measurement:
        /// fitted so that a downtown roof reads that on screen through Light and Shade's picture.
        /// </summary>
        public static readonly Rgb NightViolet = new Rgb(1.35, 1.05, 2.4).Chroma;

        /// <summary>The lit streets throw the glow up at least this share of it (lamp pools on pavement).</summary>
        public const double CityGlowStreet = 0.3;

        /// <summary>The sun's height (degrees) the glow starts at as the lamps come on, and where it is whole (civil twilight's end).</summary>
        public const double CityGlowFrom = 2.0;
        public const double CityGlowFull = -6.0;

        /// <summary>
        /// THE DUSK'S LIGHT (the author, 2026-11-05: "the sky is pretty bright, but on the ground
        /// there's zero light whatsoever, as if it's pitch dark at night"). The sky's own light falls
        /// through the night's floor about 1.5 degrees above the horizon, so from there down the
        /// ground had midnight's light under a sky still lit. Measured on the author's two pictures
        /// (the sun just under the horizon): ground code 2-5 under clouds of code 130-180, 7-8 stops
        /// on the screen where a ground under that sky is 2-3. It is not a wrong number: those clouds
        /// are 0.2-0.39 of scene light, about the floor; the dark comes from the picture's toe (0.05
        /// shows at code 24), the sky being on the game's gentler curve. So this is a chosen light,
        /// the floor while over the night's own, on the DAY's scale (fill: the day's light going,
        /// unlike the night's own). In real units; x the author's 6.8 about +1 stop at -2 degrees,
        /// level light 0.30 -> 0.66, a 30% wall code 53 -> 105 under a sky of 130-180. Dimmed by the
        /// sky's global light under cloud (Kasten and Czeplak: to a quarter under full overcast, which
        /// has no lit cloud base to light the city, and so under the night's floor there).
        /// </summary>
        public const double DuskSky = 0.147;

        /// <summary>The sun's height (degrees): all of the dusk's light from the first down, none by the second.</summary>
        public const double DuskFull = 2.0, DuskEnd = -9.0;

        /// <summary>
        /// Its colour: the sky's where the sky is clear, this under the sunset's clouds (the pictures'
        /// clouds are 1 : 0.35 : 0.26, softened: a light from the whole dome, grey clouds in it).
        /// </summary>
        public static readonly Rgb DuskCloudColour = new Rgb(1.0, 0.74, 0.62).Chroma;

        /// <summary>The sun's height (degrees): the dusk's light is wholly the night's blue by the first, its own colour from the second.</summary>
        public const double DuskBlueTo = -6.0, DuskBlueFrom = -1.0;

        /// <summary>The sun's height (degrees) from which <see cref="LightParams.ShadeBlue"/> takes all it is set to (none at the horizon).</summary>
        public const double ShadeBlueFull = 10.0;

        /// <summary>
        /// The walls round a street: how much light they throw back (concrete, brick, stone, glass:
        /// 0.2-0.35) and its colour, a warm grey.
        /// </summary>
        public const double WallAlbedo = 0.25;
        public static readonly Rgb WallColour = new Rgb(1.0, 0.97, 0.92).Chroma;

        /// <summary>Of the sun-facing walls in a street, the share out of the opposite buildings' shadow.</summary>
        public const double WallSunlit = 0.6;

        /// <summary>
        /// The ground on a winter map (step 10): snow, 0.8 (fresh snow 0.8-0.9 in the visible; Wiscombe
        /// &amp; Warren 1980) -- the game paints it on the terrain and the roofs there. The slider's
        /// ground (a city's 0.10-0.20, up to 0.40) made the shade from below and the reflections' city
        /// half come out too dark on it.
        /// </summary>
        public const double SnowAlbedo = 0.8;

        /// <summary>The ground's albedo: the slider's, or snow's on a winter map when that is more.</summary>
        public static double GroundAlbedo(double set, bool snow)
        {
            return snow ? Math.Max(set, SnowAlbedo) : set;
        }

        /// <summary>The game's Rayleigh coefficients for its own wavelengths 680 / 550 / 440 nm, per km.</summary>
        public static readonly Rgb GameBetaR = new Rgb(BetaR(680), BetaR(550), BetaR(440));

        /// <summary>
        /// The game's sun is compared with the real one from this height up. Lower, the game's stays
        /// near its noon strength while the real sun fades fast (a fifth of it at 5 degrees), so the
        /// comparison would only measure the game's gradient: the last one from up here is kept.
        /// </summary>
        public const double FollowFrom = 10.0;

        /// <summary>The scale is held within three stops of the real light either way.</summary>
        public const double FollowLimit = 8.0;

        // ---- inputs, for the log ----
        public double SunElevation;
        public double Visibility;
        public double CloudCover;

        /// <summary>The clear sky's light on level ground (game units, before the sliders): what the real sky must shed.</summary>
        public double ClearSkyLight;

        /// <summary>
        /// The real light on level ground (game units: the sun and the sky under this cloud cover, the
        /// night's floor under it), before any slider: what an eye would adapt to (the 10-02
        /// picture's did).
        /// </summary>
        public double Illuminance;

        /// <summary>The clouds: the sky light's gain on the clear sky's and the colour they add (for the air's colour).</summary>
        public double DiffuseGain = 1.0;

        /// <summary>The share of the clear sky's sun that comes through this cloud cover (1 clear, 0 overcast).</summary>
        public double BeamGain = 1.0;
        public Rgb CloudColour = new Rgb(1, 1, 1).Chroma;

        /// <summary>
        /// The clouds' share of the sky's light on level ground (luminance, 0 clear .. 1 overcast):
        /// the part that comes as the overcast sky's (<see cref="OvercastWall"/>), brighter overhead.
        /// </summary>
        public double OvercastShare;

        /// <summary>The shade slider as it stands under this cover (<see cref="LightParams.ShadeFill"/> with the sun, 1 without).</summary>
        public double FillUnderCloud = 1.0;

        /// <summary>
        /// A wall's light from the CIE overcast sky (Moon and Spencer 1942, CIE S 011 type 1:
        /// L = Lz (1 + 2 sin h) / 3) over a uniform sky's of the same light on level ground:
        /// (3 pi + 8) / (7 pi), the wall's 0.396 of the level light where a uniform sky gives it half.
        /// </summary>
        public static readonly double OvercastWall = (3.0 * Math.PI + 8.0) / (7.0 * Math.PI);

        /// <summary>
        /// The share of the aureole the lighting pass draws through the sun's shadow while it can
        /// (<see cref="LightParams.AureoleLight"/>); the rest stays in the shade. Fitted on the Unreal
        /// bench (tools\ue-bench.ps1 -Pixel -City, 10-27): the mean miss over 51 view points 0.337 stop
        /// with none, 0.233 at 50%, 0.215 at 75%, 0.243 at all of it -- the CIE halo is tens of
        /// degrees wide, and its far part shines past a caster that hides the sun.
        /// </summary>
        public const double AureoleShadowed = 0.75;

        /// <summary>The scale the shade and the skies were drawn on (<see cref="LightParams.SunScale"/>).</summary>
        public double SunScale = 1.0;

        /// <summary>The luminance of the sun that lights the scene: ours, or the game's when the sun is the game's.</summary>
        public double SunLight;

        /// <summary>The real sun's luminance at this height, clear, at 100% (game units), for the log.</summary>
        public double RealSun;

        // ---- what is written (linear) ----
        public Rgb Sun;
        public Rgb Moon;

        /// <summary>
        /// Up and Side as what draws the SKY takes them (Volumetric Weather's cloud shade, the ground
        /// below the horizon, the reflections' sky): the night floor and the glow in their own colours
        /// whatever <see cref="LightParams.NightColour"/> says (the sky's colour is not a setting). = Up /
        /// Side at 0.
        /// </summary>
        public Rgb SkyUp, SkySide;

        /// <summary>The city's glow on level ground (<see cref="CityGlowSky"/>), before the day's light hides it; in Up/Side/Down.</summary>
        public Rgb CityGlow;

        /// <summary>The dusk's light on level ground (<see cref="DuskSky"/>), before the day's light hides it; in Up/Side/Down.</summary>
        public Rgb DuskLight;

        /// <summary>The light an up, a sideways and a down surface get.</summary>
        public Rgb Up, Side, Down;

        /// <summary>The trilight colours (linear) that give them that.</summary>
        public Rgb AmbientSky, AmbientEquator, AmbientGround;

        /// <summary>
        /// ... and the trilight of <see cref="SkyUp"/> / <see cref="SkySide"/> (the night's own colours whatever
        /// <see cref="LightParams.NightColour"/> says) = the Ambient* ones at 0. RenderSettings gets these while the probe
        /// lights the surfaces (shade by direction): then only other mods read the trilight -- Volumetric Weather's rain
        /// curtains, spray and fog -- and they turned violet under the Cinematic look (the author, 2026-11-19).
        /// </summary>
        public Rgb SkyAmbientSky, SkyAmbientEquator, SkyAmbientGround;

        /// <summary>
        /// The shade by direction (<see cref="AmbientProbe"/>), what Up/Side/Down average away round
        /// the compass. In the sun's frame (u = the normal toward the sun's side, level; v = across;
        /// y = up), a surface gets Up/Side/Down's light + ShadeToward u + ShadeAlong (u^2 - v^2) +
        /// ShadeTilt u y: a wall facing the sun Side + ShadeToward + ShadeAlong, one facing away
        /// Side - ShadeToward + ShadeAlong; up and down as before.
        /// </summary>
        public Rgb ShadeToward, ShadeAlong, ShadeTilt;

        /// <summary>
        /// The aureole as its own light (<see cref="LightParams.AureoleLight"/>): on a surface square to
        /// the sun, falling off as AmbientProbe.AureoleWrap(cos, <see cref="AureoleWrap"/>), through the
        /// sun's shadow; Up and Side are without it. Zero when not drawn.
        /// </summary>
        public Rgb Aureole;
        public double AureoleWrap;

        /// <summary>The sky shader's globals.</summary>
        public Rgb SkyBetaR, SkyBetaM, SkyMieConst;
        public double SunsetTime, DayTime, NightTime, SkyBrightness;

        /// <summary>Light and Shade's own sky (RealSky, the SkyOverlay) on this brightness: the exposure and the sun's scale.</summary>
        public double RealSkyBrightness;

        /// <summary>
        /// The game's Rayleigh coefficient per km for a wavelength in nm, exactly as
        /// DayNightProperties.get_BetaR computes it (IL, 2026-10-01).
        /// </summary>
        public static double BetaR(double nm)
        {
            double l = nm * 1e-9;
            double numerator = 8.0 * Math.Pow(3.14159, 3) * Math.Pow(0.00060019, 2) * 6.105;
            return 1000.0 * numerator / (7.635e25 * Math.Pow(l, 4) * 5.755);
        }

        /// <summary>
        /// The game's sun-height terms (DayNightProperties.get_uMuS / DayTime / NightTime /
        /// SunsetTime, IL 2026-10-01) -- SunsetTime with the Rayleigh scattering of real air (1),
        /// not the slider's: the game divides by its fourth power, so Rayleigh 1.88 kept its sky in
        /// the sunset formula all day.
        /// </summary>
        public static void SunTerms(double sunDirY, out double dayTime, out double nightTime, out double sunsetTime)
        {
            double uMuS = Math.Atan(Math.Max(sunDirY, -0.1975) * 5.35) / 1.1 + 0.739;
            dayTime = Clamp01(uMuS);
            nightTime = 1.0 - dayTime;
            sunsetTime = Clamp01((uMuS - 1.0) * 1.5);
        }

        /// <summary>
        /// The game's sun (Render It!'s) over the real one at this height, both on a surface facing
        /// the sun, the real one clear (the game's own is never dimmed by cloud): the scale the light
        /// in the shade and the skies take while the sun is the game's, so a sunlit wall keeps the
        /// real ratio to one in shade whatever Render It!'s sun and exposure are -- the darkened
        /// shade the author raised Rayleigh against (CLAUDE.md, the brief). NaN below
        /// <see cref="FollowFrom"/> degrees or with the game's sun off: the caller keeps the last one.
        /// </summary>
        public static double FollowScale(DaylightTable table, double sunDirY, double gameSun)
        {
            double h = Math.Asin(Math.Max(-1.0, Math.Min(1.0, sunDirY))) * 180.0 / Math.PI;
            if (h < FollowFrom || !(gameSun > 1e-4))
                return double.NaN;

            Rgb sun, sky;
            table.Sample(h, out sun, out sky);
            double real = sun.Luminance * ReferenceSun;
            if (real <= 1e-6)
                return double.NaN;

            return Math.Max(1.0 / FollowLimit, Math.Min(FollowLimit, gameSun / real));
        }

        /// <param name="sunDirY">The game's sunDir.y: the sine of the sun's height.</param>
        /// <param name="gameBetaM">The game's own Mie coefficient (DayNightProperties.BetaM), per km.</param>
        /// <param name="skyGamma">The sky shader's output power (colorCorrection.y): 1.413 with its tone mapping, 2 or 1 without.</param>
        public static LightFrame Compute(DaylightTable table, LightParams p, double sunDirY, Rgb gameBetaM, double skyGamma)
        {
            var f = new LightFrame();
            double h = Math.Asin(Math.Max(-1.0, Math.Min(1.0, sunDirY))) * 180.0 / Math.PI;
            f.SunElevation = h;
            f.Visibility = table.VisibilityKm;

            double exposure = Math.Pow(2.0, p.ExposureEv);

            Rgb sun, sky;
            table.Sample(h, out sun, out sky);

            // THE SHADE'S BLUE (LightParams.ShadeBlue): the sky's light toward neutral at the same
            // luminance by day, none from the horizon down (the twilight's blue is the twilight's).
            // DLSS 5 white-balances the shade (the author's park pair, 2026-10-27: dark tones B/R
            // 0.81 where Light and Shade's real sky gave 1.16); the drawn sky is untouched.
            double neutral = (1.0 - Clamp01(p.ShadeBlue)) * Smooth(0.0, ShadeBlueFull, h);
            if (neutral > 0.0)
            {
                double y = sky.Luminance;
                sky = Rgb.Lerp(sky, new Rgb(y, y, y), neutral);
            }

            double sinH = Math.Max(0.0, Math.Sin(h * Math.PI / 180.0));
            double cosH = Math.Max(0.0, Math.Cos(h * Math.PI / 180.0));
            f.ClearSkyLight = sky.Luminance * ReferenceSun;

            // CLOUDS (Kasten & Czeplak, "Solar and terrestrial radiation dependent on the amount and
            // type of cloud", Solar Energy 24, 1980): the global light G(c) = G0 (1 - 0.75 c^3.4) and
            // its diffuse share 0.3 + 0.7 c^2 -- relative to their clear sky's 0.3, so this model's
            // clear sky stays as it is at c = 0. Broken cloud sheds more light into the shade than a
            // clear sky (sunlit cloud sides), and what the clouds add is NEUTRAL (overcast daylight
            // is 6500-7000 K): white with a fifth of the sun's colour. The clear patches keep the
            // blue sky's share, (1 - c).
            double c = p.CloudLight ? Clamp01(p.CloudCover) : 0.0;
            f.CloudCover = c;
            double global = 1.0 - 0.75 * Math.Pow(c, 3.4);
            double diffuseShare = 0.3 + 0.7 * c * c;
            double diffuseGain = global * diffuseShare / 0.3;
            double beamGain = global * (1.0 - diffuseShare) / 0.7;

            Rgb cloudColour = (sun.Chroma * 0.2 + new Rgb(1, 1, 1).Chroma * 0.8).Chroma;
            f.DiffuseGain = diffuseGain;
            f.BeamGain = beamGain;
            f.CloudColour = cloudColour;
            double clearLight = sky.Luminance;
            double cloudLight = Math.Max(0.0, clearLight * diffuseGain - clearLight * (1.0 - c));
            Rgb skyLight = sky * (1.0 - c) + cloudColour * cloudLight;
            // What the clouds add is not a uniform sky: overcast is three times as bright overhead as
            // at the horizon, so a wall gets less of it than of a clear sky's (OvercastWall).
            Rgb wallSkyLight = sky * (1.0 - c) + cloudColour * (cloudLight * OvercastWall);
            f.OvercastShare = skyLight.Luminance > 1e-12 ? Clamp01(cloudLight * cloudColour.Luminance / skyLight.Luminance) : 0.0;

            // The sun: real daylight through the air, scaled to the game's. Under cloud, dimmed by
            // the beam's share -- unless the clouds' shadows are drawn (Volumetric Weather's cookie):
            // then the shadows do the dimming and the gaps keep the full sun.
            double sunCloud = p.CloudShadowsDrawn ? 1.0 : beamGain;
            f.Sun = sun * (ReferenceSun * p.SunStrength * exposure * sunCloud);
            f.SunLight = p.GameSun >= 0.0 ? p.GameSun : f.Sun.Luminance;
            f.RealSun = sun.Luminance * ReferenceSun;

            // Under the game's sun, the shade and the skies on its scale (SunScale); 1 under ours.
            double scale = p.SunScale > 0.0 ? p.SunScale : 1.0;
            f.SunScale = scale;

            // What the eye adapts to: the real light under this cover, whoever draws the clouds' shadows.
            f.Illuminance = Math.Max(NightSky, ReferenceSun * (sun.Luminance * sinH * beamGain + skyLight.Luminance));

            // The ambient, from the REAL sun (the sun slider is the sun alone):
            // - the ground's light (down) is what the sunlit ground and the sky throw up, x its albedo;
            // - BUILDINGS ROUND A STREET (the urban-canyon view factors of an infinite street of
            //   height-to-width h, Hottel's crossed strings as in Oke, "Boundary Layer Climates", 1987):
            //   a wall sees the opposite wall F_ww = (sqrt(1 + h^2) - 1) / h of its view and the sky and
            //   the street half of the rest each; the street sees F_gs = sqrt(1 + h^2) - h of the sky.
            //   The walls it sees throw back WallAlbedo of their own light (the sun on the walls facing
            //   it, out of the opposite buildings' shadow, plus the open air's light on a wall). Up-facing
            //   surfaces are half roofs (all sky), half streets. h = 0: open country, the plain sky and
            //   ground (a wall half of each).
            Rgb sunGround = sun * (sinH * beamGain);
            Rgb down = (sunGround + skyLight) * (table.Albedo * ReferenceSun);
            Rgb skyUp = skyLight * ReferenceSun;
            Rgb skyWall = wallSkyLight * ReferenceSun;

            double hw = Math.Max(0.0, p.Canyon);
            double fWall = hw > 1e-4 ? (Math.Sqrt(1.0 + hw * hw) - 1.0) / hw : 0.0;
            double fWallSky = (1.0 - fWall) * 0.5;
            double fStreetSky = Math.Sqrt(1.0 + hw * hw) - hw;
            double upSky = 0.5 + 0.5 * fStreetSky;

            Rgb openWall = skyWall * 0.5 + down * 0.5;
            double wallLit = (sun * (beamGain * ReferenceSun)).Luminance * cosH / Math.PI * WallSunlit + openWall.Luminance;
            Rgb wallLight = WallColour * (wallLit * WallAlbedo);

            // THE AUREOLE AS ITS OWN LIGHT (LightParams.AureoleLight): the clear sky's halo round the
            // sun, in the sun's colour (aerosols scatter the sun forward), drawn by the lighting pass
            // through the sun's shadow, so the surface's own sky gives it up (the walls across a
            // street keep it: they stand in the open air's light). Faded in over the first two
            // degrees, where the drawn sun comes up.
            Rgb aureole = Rgb.Zero;
            double wrap = 0.0;
            double aureoleShare = Clamp01(p.AureoleLight) * Clamp01((h - 0.5) / 1.5);
            if (aureoleShare > 0.0)
            {
                double facing;
                AmbientProbe.AureoleLight(h, RealSky.TurbidityFor(p.VisibilityKm, RealSky.SkyHaze), out facing, out wrap);
                aureole = sun.Chroma * (sky.Luminance * (1.0 - c) * ReferenceSun * facing * aureoleShare);
            }
            double onWall = 0.0;
            for (int k = 0; k < 64; k++)
                onWall += AmbientProbe.AureoleWrap(cosH * Math.Cos((k + 0.5) / 64.0 * 2.0 * Math.PI), wrap) / 64.0;
            Rgb ownUp = Without(skyUp, aureole * AmbientProbe.AureoleWrap(sinH, wrap));
            Rgb ownWall = Without(skyWall, aureole * onWall);
            f.AureoleWrap = wrap;

            Rgb up = ownUp * upSky + wallLight * (1.0 - upSky);
            Rgb side = ownWall * fWallSky + down * fWallSky + wallLight * fWall;

            // THE SHADE BY DIRECTION, what the three above average away round the compass:
            // - the sky: the clear part's brightness by direction (the CIE clear sky the drawn sky
            //   follows, brighter round the sun; AmbientProbe.SkyLobes), through the share of the sky
            //   a wall sees between the buildings;
            // - the walls across a street: a wall facing phi from the sun sees one facing psi = phi + 180,
            //   lit over min(1, tan h / (h/w cos psi)) of its height (the receiving wall's own row
            //   shades the rest: the street's profile angle), so taking min(cos h cos psi, sin h / (h/w))
            //   of the sun. Its mean is in wallLight above (as WallSunlit); its first two harmonics
            //   light the walls facing away from the sun (cos psi = -cos phi) and along its line.
            //   One atmosphere's sky (step 11c, stage 3: a table WithAtmosphere) by channel and at any
            //   height of the sun, the twilight's glow on the side it set included.
            Rgb toward, along, tilt;
            if (table.Atmosphere != null)
            {
                table.SkyLobes(h, out toward, out along, out tilt);
            }
            else
            {
                double t, a, l;
                AmbientProbe.SkyLobes(h, RealSky.TurbidityFor(p.VisibilityKm, RealSky.SkyHaze), out t, out a, out l);
                toward = new Rgb(t, t, t);
                along = new Rgb(a, a, a);
                tilt = new Rgb(l, l, l);
            }

            Rgb clearSky = sky * ((1.0 - c) * ReferenceSun * (1.0 - fWall));
            double first, second;
            AmbientProbe.SunlitWalls(sinH, cosH, hw, out first, out second);
            Rgb sunlitWalls = WallColour * (fWall * WallAlbedo * (sun * (beamGain * ReferenceSun)).Luminance);

            double dayTime, nightTime, sunsetTime;
            SunTerms(sunDirY, out dayTime, out nightTime, out sunsetTime);
            f.DayTime = dayTime;
            f.NightTime = nightTime;
            f.SunsetTime = sunsetTime;

            // The night: a dim sky that is the floor the dusk falls to -- it makes up only what the
            // day's light no longer gives, so the evening only ever gets darker -- and the moon,
            // faded in as the game fades its own night in.
            // The shade slider lifts the shade against the SUN. Under cloud the sun goes and the sky's
            // light is all there is: lifted there, the whole city rises against the clouds (the 10-26
            // overcast pair: walls a stop over DLSS 5's, the clouds the same). So the lift fades with
            // the sun's beam: the set fill in clear air, the real light (1) under overcast.
            f.FillUnderCloud = 1.0 + (p.ShadeFill - 1.0) * beamGain;
            double fill = f.FillUnderCloud * exposure * scale;
            // The city's glow (CityGlowSky) is part of that floor, its lamps on from sunset: none with
            // the sun CityGlowFrom degrees up, all of it CityGlowFull down (else an overcast day, its
            // light under the glow's, took it).
            double lampsOn = 1.0 - Smooth(CityGlowFull, CityGlowFrom, h);
            // Night light colour (the row, 0 = their own colours, the old values exactly): the floor's
            // and the glow's colour toward NightViolet, each at its own luminance (NightTint).
            double violet = Clamp01(p.NightColour);
            Rgb glowColour = violet > 0.0 ? NightTint(CityGlowColour, violet) : CityGlowColour;
            Rgb floorColour = violet > 0.0 ? NightTint(NightSkyColour, violet) : NightSkyColour;
            double glowLevel = CityGlowSky * Math.Max(0.0, p.CityGlow) * Clamp01(p.CityShare) * (1.0 + CityGlowCloud * c) * lampsOn * p.NightLevel * exposure;
            double floorLevel = NightSky * p.NightLevel * exposure;
            Rgb glowUp = glowColour * glowLevel;
            Rgb glowDown = glowUp * Math.Max(CityGlowStreet, table.Albedo);
            f.CityGlow = glowUp;
            Rgb nightUp = floorColour * floorLevel;
            // The dusk's light raises that floor where it is over the night's own (what it adds is
            // never negative, so the two meet with no step): it shows only once the day's light has
            // fallen under it, and the evening still only ever gets darker.
            double duskOver = DuskSky * Smooth(DuskEnd, DuskFull, h) * Math.Max(0.0, p.DuskLight) * global * fill - nightUp.Luminance;
            Rgb duskUp = Rgb.Zero;
            if (duskOver > 0.0)
            {
                Rgb own = Rgb.Lerp(sky.Chroma, DuskCloudColour, Math.Sqrt(c));
                duskUp = Rgb.Lerp(NightSkyColour, own, Smooth(DuskBlueTo, DuskBlueFrom, h)).Chroma * duskOver;
            }

            f.DuskLight = duskUp;
            f.Moon = MoonColour * (NightMoon * nightTime * p.NightLevel * exposure);

            WithFloor(up, down, side, fill, table.Albedo, nightUp + duskUp, glowUp, glowDown, out f.Up, out f.Down, out f.Side);

            // What draws the sky (Volumetric Weather's cloud shade, the ground below the horizon, the
            // reflections' sky) keeps the night's own colours: the same floor in them (at 0, the same values).
            if (violet > 0.0)
            {
                Rgb skyGlowUp = CityGlowColour * glowLevel;
                Rgb skyDown;
                WithFloor(up, down, side, fill, table.Albedo, NightSkyColour * floorLevel + duskUp, skyGlowUp,
                          skyGlowUp * Math.Max(CityGlowStreet, table.Albedo), out f.SkyUp, out skyDown, out f.SkySide);
                AmbientMix.Solve(f.SkyUp, f.SkySide, skyDown, out f.SkyAmbientSky, out f.SkyAmbientEquator, out f.SkyAmbientGround);
            }
            else
            {
                f.SkyUp = f.Up;
                f.SkySide = f.Side;
            }

            f.ShadeToward = (clearSky.Times(toward) + sunlitWalls * -first) * fill;
            f.ShadeAlong = (clearSky.Times(along) + sunlitWalls * second) * fill;
            f.ShadeTilt = clearSky.Times(tilt) * fill;
            f.Aureole = aureole * fill;

            AmbientMix.Solve(f.Up, f.Side, f.Down, out f.AmbientSky, out f.AmbientEquator, out f.AmbientGround);
            if (!(violet > 0.0))
            {
                f.SkyAmbientSky = f.AmbientSky;
                f.SkyAmbientEquator = f.AmbientEquator;
                f.SkyAmbientGround = f.AmbientGround;
            }

            // The GAME's sky (what shows where Light and Shade's own sky does not: at twilight and night,
            // in the fog's horizon band, in Real Glass's reflections): real air (Rayleigh 1 at the
            // game's own wavelengths), its haze from the visibility relative to the game's own at
            // 30 km, its brightness through the shader's output power so that 200% means twice as
            // bright on screen. Both
            // skies on the sun's scale, so they meet at the same brightness as the sun sets.
            f.SkyBetaR = GameBetaR;

            double haze = DaylightTable.AerosolDepth550(p.VisibilityKm) / DaylightTable.AerosolDepth550(30.0);
            f.SkyBetaM = gameBetaM * haze;

            // The game's mieConst formula (IL): (1, betaR.x / betaR.y, betaR.x / betaR.z) x betaM.x x
            // its Mie scattering -- the haze above in place of that last factor.
            f.SkyMieConst = new Rgb(1.0, f.SkyBetaR.R / f.SkyBetaR.G, f.SkyBetaR.R / f.SkyBetaR.B) * f.SkyBetaM.R;

            double gamma = skyGamma > 0.1 ? skyGamma : 1.0;
            // The model's own ratio of sky to sun (2026-11-14: its brightness row, 85% by default, went).
            f.RealSkyBrightness = Math.Max(0.0, exposure * scale);
            f.SkyBrightness = 4.0 * dayTime * Math.Pow(f.RealSkyBrightness, 1.0 / gamma);

            return f;
        }

        /// <summary>
        /// The night's floor under the day's light (the old Compute's lines, as they were): the floor
        /// (<paramref name="nightUp"/>: the night sky's light and the dusk's) and the city's glow make
        /// up only what the day's light no longer gives, by the up light's luminance.
        /// </summary>
        private static void WithFloor(Rgb up, Rgb down, Rgb side, double fill, double albedo, Rgb nightUp, Rgb glowUp, Rgb glowDown,
                                      out Rgb outUp, out Rgb outDown, out Rgb outSide)
        {
            Rgb nightDown = nightUp * Math.Max(0.1, albedo) + glowDown;
            nightUp = nightUp + glowUp;
            Rgb nightSide = nightUp * 0.5 + nightDown * 0.5;
            double dayUp = up.Luminance * fill;
            double floorUp = nightUp.Luminance;
            double missing = floorUp > 1e-9 ? 1.0 - Math.Min(1.0, dayUp / floorUp) : 0.0;

            outUp = up * fill + nightUp * missing;
            outDown = down * fill + nightDown * missing;
            outSide = side * fill + nightSide * missing;
        }

        /// <summary>
        /// A night colour (luminance 1) at <paramref name="share"/> (0..1) of the way to
        /// <see cref="NightViolet"/>, at luminance 1 again: the level the light is given stays what it
        /// was, only its colour moves (Rec. 709's weights, <see cref="Rgb.Luminance"/>: the floor's own
        /// test -- what the day no longer gives -- reads the light by them, so the night still meets
        /// the dusk where it did).
        /// </summary>
        public static Rgb NightTint(Rgb colour, double share)
        {
            double s = Clamp01(share);
            return Rgb.Lerp(colour.Chroma, NightViolet, s).Chroma;
        }

        /// <summary>A sunlit wall facing the sun against one in shade (whoever's sun), for the log and the status line.</summary>
        public double WallContrast
        {
            get
            {
                double cosH = Math.Cos(SunElevation * Math.PI / 180.0);
                double shade = Side.Luminance;
                if (shade <= 1e-6)
                    return 0.0;

                return (SunLight * Math.Max(0.0, cosH) + shade) / shade;
            }
        }

        private static double Clamp01(double v)
        {
            return v < 0 ? 0 : (v > 1 ? 1 : v);
        }

        private static double Smooth(double from, double to, double x)
        {
            double t = Clamp01((x - from) / (to - from));
            return t * t * (3.0 - 2.0 * t);
        }

        /// <summary>A light with a part of it taken out, by channel, never under a fifth of what it was.</summary>
        private static Rgb Without(Rgb light, Rgb part)
        {
            return new Rgb(Math.Max(light.R - part.R, 0.2 * light.R), Math.Max(light.G - part.G, 0.2 * light.G), Math.Max(light.B - part.B, 0.2 * light.B));
        }
    }
}
