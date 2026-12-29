using System;

namespace RealLight.Lighting
{
    /// <summary>
    /// The game's lamps (street lights, building and prop lights: LightSystem's batched light
    /// volumes, Custom/Lights/Group) as Light and Shade draws them (RealLight/Lamps). Pure.
    /// </summary>
    /// <remarks>
    /// THE GAME'S (Custom/Lights/Group, MULTI_INSTANCE, decoded 2026-10-27): each lamp adds
    /// colour x intensity x saturate(1 - d^2 / r^2) x spot x max(N.L, 0) to the light buffer
    /// (Blend One One, ZTest Less, ZWrite Off, Cull Off), r its range -- almost flat until near the
    /// edge of its reach, so a lamp washes a whole wall in one even colour (the author's 10-27 alley
    /// pair: DLSS 5 has those walls 0.7-1.3 stops darker, in gradients, and paler: #251306 ->
    /// #2E1F0E). On a snow map (SNOW_ON) that share a becomes 0.1 a + 0.9 a^3.
    /// LIGHT AND SHADE'S: the inverse square of a lamp of size <see cref="Source"/> r (Karis, "Real
    /// Shading in Unreal Engine 4", SIGGRAPH 2013: 1 / (d^2 + 1) and the window (1 - (d/r)^4)^2 that
    /// takes it to 0 at the range), x <see cref="Gain"/> so each lamp delivers the same light inside
    /// its reach as the game's (the falloff's mean over the sphere's volume kept): brighter next to
    /// the lamp, dimmer toward its edge. Its colour moved toward white of the same luminance
    /// (<see cref="Pale"/>).
    /// THE BEAM (2026-10-30, the author: a floodlight on a facade "not super realistic" against a
    /// photo of wall washers): the game's spot fades from its axis all the way to its edge
    /// (smoothstep over the cosine), so a lamp shining up a wall lights it with the cone's dim rim
    /// only -- a soft blob. A real fixture's beam is about even inside, with a short fade at its
    /// edge: where the cone meets the wall it draws a crisp V. Light and Shade's <see cref="Cone"/>: full
    /// inside an inner cone, the fade over the outer share of the angle (Spot edge), the light through
    /// the cone kept the game's (<see cref="BeamGain"/>: the centre dimmer, the beam wider).
    /// </remarks>
    public static class Lamps
    {
        /// <summary>The lamp's own size as a share of its range: the inverse square levels off inside it.</summary>
        public const double Source = 0.1;

        /// <summary>The game's falloff at d / r (its SNOW_ON shape on a winter map).</summary>
        public static double GameFalloff(double x, bool snow)
        {
            double a = Clamp01(1.0 - x * x);
            return snow ? 0.1 * a + 0.9 * a * a * a : a;
        }

        /// <summary>The inverse square with the window, before the gain: a^2 / (x^2 + a^2) x (1 - x^4)^2.</summary>
        public static double Shape(double x, double source)
        {
            double w = Clamp01(1.0 - x * x * x * x);
            return source * source / (x * x + source * source) * w * w;
        }

        /// <summary>
        /// The gain that keeps a lamp's light inside its sphere the game's: the integral of the
        /// game's falloff x x^2 (2/15) over the shape's (Simpson, 2048 steps).
        /// </summary>
        public static double Gain(double source)
        {
            const int n = 2048;
            double game = 0.0, ours = 0.0;
            for (int i = 0; i <= n; i++)
            {
                double x = (double)i / n;
                double k = i == 0 || i == n ? 1.0 : (i % 2 == 1 ? 4.0 : 2.0);
                game += k * GameFalloff(x, false) * x * x;
                ours += k * Shape(x, source) * x * x;
            }

            return ours > 0.0 ? game / ours : 1.0;
        }

        /// <summary>Light and Shade's falloff at d / r: the shape x the gain.</summary>
        public static double Falloff(double x, double source)
        {
            return Shape(x, source) * Gain(source);
        }

        /// <summary>
        /// With the range drawn <paramref name="reach"/> times the game's (Lamp reach): the inverse square
        /// of the game's range, its window at the range drawn. <paramref name="x"/> is d / the game's range.
        /// </summary>
        public static double FalloffReach(double x, double source, double reach)
        {
            double k = Math.Max(1.0, reach);
            double u = x / k;
            double w = Clamp01(1.0 - u * u * u * u);
            return source * source / (x * x + source * source) * w * w * Gain(source);
        }

        /// <summary>
        /// Spotlight shadows (Lamps.shader LampLit) for spots no wider than this half angle (degrees):
        /// floodlights and headlights, not the wide street lights that light most of the screen at night.
        /// </summary>
        public const double ShadowMostAngle = 50.0;

        /// <summary>
        /// Spotlight shadows: the most steps along the way from a surface to its lamp (one every 4 px
        /// on the screen: spaced by the way's length, 12 stepped over a 20 cm ledge 10 px tall; 32
        /// still did on a 400 px way). Vehicles' lights never (LampScale.MarkVehicles); headlights only by their own row (HeadStop).
        /// </summary>
        public const int ShadowSteps = 48;

        /// <summary>
        /// Spotlight shadows inside trees (Lamps.shader LampLit, 2026-11-15): the light a canopy takes per
        /// metre walked through it, exp(-k x metres) (Beer-Lambert through foliage, Monsi and Saeki 1953;
        /// a leaf area of about 1 m^2 per m^3 at half facing the light, rounded down: screen space counts
        /// some air behind a tree's surface as canopy). 3 m in: 30% left. Every lamp but vehicles', on a
        /// tree's own pixels only.
        /// </summary>
        public const double LeafExtinction = 0.4;

        /// <summary>
        /// Shadows from every street lamp (the row StreetLampShadows, 2026-11-19): the narrow spots' walk
        /// (Lamps.shader LampLit, the same start, stop and thickness) opened to wide spots and points, on
        /// every receiver, not vehicles'. At most this many steps (one every 4 px up to a 64 px way): the
        /// night's lamp volumes overlap, a third of the narrow spots' 48.
        /// </summary>
        public const int WideSteps = 16;

        /// <summary>Its shadow by a metre's size at the lamp on the screen (pixels a metre, on a WideLines-line screen): none under the first, all of it from the second (the shader's WIDE_FADE_FROM / FULL; 2026-11-23, by the lamp's reach in pixels until then, 24 / 64 px). At the game's field of view full within ~450 m, none past ~1.2 km.</summary>
        public const double WideFadeFrom = 1.5, WideFadeFull = 4.0;

        /// <summary>The share of the screen at each edge over which a caster it finds there fades out (no line where a caster leaves the screen).</summary>
        public const double WideEdge = 0.05;

        /// <summary>
        /// Its cull (2026-11-23, the author: "performance is too heavy"): the lamp's light at a pixel as a share of the night's
        /// shade there (LightFrame.Up / Side / Down by the receiver's normal): not walked under the first (its shadow could take
        /// under a tenth of the pixel's light), the shadow faded in to the second (the shader's WIDE_CULL_FROM / FULL). At Lamp
        /// reach 200% most of a lamp's sphere is its faint tail: a street light 8 m up gives the first at ~1.6 x its range.
        /// </summary>
        public const double WideCullFrom = 0.1, WideCullFull = 0.4;

        /// <summary>A shadow those (and its size on the screen) leave under this share of itself is not walked (2026-12-29, for speed).</summary>
        public const double WideWorth = 0.1;

        /// <summary>
        /// Every street lamp's walk (2026-12-06): a caster found within the first (metres from the lamp) casts nothing -- the lamp's own
        /// head -- all of it from the second (the shader's WIDE_FIXTURE_FROM / FULL). Until then over the walk's last fifth, which for a
        /// pole 1.2 m off an 8 m lamp was the pole's top: its shadow gone from 5 m behind it. Headlights keep the way's last fifth:
        /// with HeadStop and HeadFace it keeps their own car's body off the road ahead.
        /// </summary>
        public const double WideFixtureFrom = 0.5, WideFixtureFull = 1.0;
        /// <summary>
        /// Its penumbra (2026-11-23, the author: "the shadows artifact at times, maybe we can soften them a bit"): the radius in
        /// metres of the disc the way's end is turned over by the frame while Light and Shade's TAA averages it -- about a street
        /// light's head. A pole's shadow sharp at its foot, soft a few metres out.
        /// </summary>
        public const double WideSoft = 0.3;

        /// <summary>
        /// The same with the depth's blocks (LampDepth, 2026-12-24; the author: "shadows emitted by streetlights being grainy"): once the
        /// walk misses nothing the disc is all the grain left, in step with its size (lamp-bench, a copy of the TAA, how far a pixel
        /// strays from the true mean: 0.3 m 0.022, 0.1 m 0.009, 0.05 m 0.005; the walk by steps at 0.3 m 0.015).
        /// 2026-12-25: no way is turned over it any more (in the game its specks stayed under FSR): the shade at an edge is worked out
        /// from how much of this disc is hidden, the same every frame.
        /// </summary>
        public const double MapSoft = 0.05;

        /// <summary>The lines of the screen its 4 px steps and its fade's pixels are counted on (the shader's WIDE_LINES): 4K walks as 1080p.</summary>
        public const double WideLines = 1080.0;

        /// <summary>
        /// Shadows from headlights (the row HeadlightShadows, 2026-12-02): the street lamps' walk (Lamps.shader LampLitWide, its fade by
        /// a metre's pixels, its cull, its steps) for a vehicle's spot light that is not a tail light, on the ground inside its beam.
        /// WHERE THE GAME PUTS A HEADLIGHT (IL of LightEffect.RenderEffect and Vehicle.RenderInstance, the effect read from
        /// sharedassets11, 2026-12-02): "Small Car Light Left / Right" are aligned Forward (m_alignment 512) with m_positionIndex 0 / 1,
        /// so a car's lamp is its asset's m_lightPositions[i] plus the z of its LOD mesh's foremost point (the effect's own fallback
        /// (-0.7 / 0.7, 1.1, -0.5): 0.5 m inside the car's front). The body is all behind the lamp, but for that half metre of bumper
        /// and bonnet. The walk stops this far (m) short of the lamp (the street lamps' 0.25): clear of the front's half metre and the
        /// bonnet's slope, its steps spent on the way.
        /// </summary>
        public const double HeadStop = 1.5;

        /// <summary>
        /// A headlight's caster counts only where the surface found stands this far (m) ahead of the lamp along its beam: the car's own
        /// body (behind the lamp but for the front's half metre) never does. A second guard beside the stop: from far behind the car
        /// covers the way ahead of the lamp on the screen and the walk's thickness (1% of the distance + the step's own depth) grows
        /// past the gap. lamp-bench 2026-12-02, the lamp half a metre inside its car: the street lamps' 0.25 m stop and no test darken
        /// the road just ahead of the lamp (0.904); either guard alone keeps it (1.000); from 120 m behind the stop alone still loses
        /// 1.8% (43% of it moving), with the test none.
        /// </summary>
        public const double HeadFace = 1.0;

        /// <summary>A headlight's penumbra: the radius in metres of the disc its walk's end is turned over while the TAA averages (a headlight's lens, not a street light's head: WideSoft).</summary>
        public const double HeadSoft = 0.1;

        /// <summary>At a Spot edge of 100%: the beam fades over the outer 10% of its angle.</summary>
        public const double MostEdge = 0.9;

        /// <summary>
        /// The cosine of the beam's inner cone (full light inside it) for a spot whose cone ends at
        /// <paramref name="cosOuter"/> (the game's -_LightDir.w): the fade takes the outer 1 - MostEdge x
        /// <paramref name="edge"/> of its angle. Edge 0 (and a point lamp, cosOuter below -1): 1, the
        /// game's law -- a fade from the axis to the edge.
        /// </summary>
        public static double InnerCos(double cosOuter, double edge)
        {
            if (cosOuter < -1.0)
                return 1.0;
            double fade = 1.0 - MostEdge * Clamp01(edge);
            return Math.Cos(Math.Acos(Math.Min(1.0, cosOuter)) * (1.0 - fade));
        }

        /// <summary>
        /// What keeps a spot's light through its cone the game's: the game's beam over the solid angle,
        /// 0.5 (1 - c), over ours, 0.5 (ci - c) + (1 - ci) -- (1 - c) / (2 - ci - c); 1 at the game's law.
        /// </summary>
        public static double BeamGain(double cosOuter, double cosInner)
        {
            return (1.0 - cosOuter) / Math.Max(2.0 - cosInner - cosOuter, 1e-5);
        }

        /// <summary>
        /// The spot's share at <paramref name="cosAngle"/> off its axis (Light and Shade's beam): full inside
        /// the inner cone, smoothstepped to 0 at the outer one, x <see cref="BeamGain"/>. Without the
        /// leak (the game's, added apart).
        /// </summary>
        public static double Cone(double cosAngle, double cosOuter, double edge)
        {
            double inner = InnerCos(cosOuter, edge);
            double t = Clamp01((cosAngle - cosOuter) / Math.Max(inner - cosOuter, 1e-5));
            return t * t * (3.0 - 2.0 * t) * BeamGain(cosOuter, inner);
        }

        /// <summary>
        /// A spot's whole share at <paramref name="cosAngle"/> off its axis with its leak (the game's
        /// spotLeaking: light all round, Smooth01((1 + cos) / 2) x leak, to stand for what the fixture
        /// spills) partly taken off (Spotlight spill, <paramref name="kept"/> 1 the game's): the leak
        /// kept x <paramref name="kept"/> all round, the rest inside the beam only (its shape before the
        /// gain), so the beam is as bright as with the whole leak and only the light outside it goes.
        /// The author, 2026-10-30: the game's Flood Light Short has leak 0.5 -- just past its 40-degree
        /// beam still 41% of the light inside: no edge can show.
        /// </summary>
        public static double Spill(double cosAngle, double cosOuter, double edge, double leak, double kept)
        {
            double inner = InnerCos(cosOuter, edge);
            double t = Clamp01((cosAngle - cosOuter) / Math.Max(inner - cosOuter, 1e-5));
            double shape = t * t * (3.0 - 2.0 * t);
            double a = Clamp01((1.0 + cosAngle) * 0.5);
            double round = a * a * (3.0 - 2.0 * a);
            double k = Clamp01(kept);
            return shape * BeamGain(cosOuter, inner) + shape * (1.0 - k) * leak + round * k * leak;
        }

        /// <summary>
        /// THE WASH (Cinematic's way with lights, Settings.LightStyle; 2026-11-19, docs\cinematic\lights.md section 2): the reference's wall
        /// washers carry their light 30-35 m down a facade, about 1/d^1.2 in scene light, where a lamp grazing a Lambert wall
        /// falls as 1/d^3. THE SAME LAW AND CONSTANTS are in Lamps.shader and in Light Maker's LightCommon.cginc (LMWash);
        /// tools\test-light.ps1 reads all three and compares the numbers. For a NARROW spot (the cosine of its outer half
        /// angle >= <see cref="WashNarrow"/>: 50 degrees, not vehicles) on a WALL, on its CONE's light only (never the round
        /// leak), s the style:
        ///   g    = s (1 - smoothstep(0.5, 0.8, |n.y|)) (1 - smoothstep(F, 2F, N.L))   (walls it grazes)
        ///   f    = a^2 / (fx2 + a^2)                     (the falloff's shape, a the lamp's size share, <see cref="Source"/>)
        ///   w    = saturate(1 - (wx2 / k^2)^2), k = 1 + REACH s   (the window half as far again at s = 1)
        ///   inc  = N.L &lt; F ? F (N.L / F)^(1 - Q) : N.L   (the incidence held up on grazed walls; still 0 at N.L 0)
        ///   wash = LEVEL beam f^(1 - B) w^2 inc
        ///   cone = today + g max(wash - today, 0)      (NEVER DIMMER than today, and continuous)
        /// today: the cone's light as drawn today (beam f window^2 N.L); beam: the cone's share x the falloff's gain (in
        /// Lamps.shader the beam's cone + its shape x the spill taken x the leak, x Gain); fx2 = (d / the falloff's range)^2,
        /// wx2 = (d / the window's range)^2 (Lamp reach: the range drawn). Fitted to fin 1's SHAPE against its own 1 m value
        /// (4 / 7 / 13 m: .565 / .282 / .141) for the game's Flood Light Short (half 40, range 10, intensity 8) under Light and
        /// Shade's default rows, 0.3 m off a wall of albedo .5, through the picture: .530 / .314 / .143; 19 m .063 for .074.
        /// </summary>
        public static double Wash(double today, double beam, double fx2, double wx2, double ndl, double ny, double s, double source)
        {
            double g = s * (1.0 - SmoothStep(0.5, 0.8, Math.Abs(ny))) * (1.0 - SmoothStep(WashF, 2.0 * WashF, ndl));
            double a2 = source * source;
            double f = a2 / (fx2 + a2);
            double k = 1.0 + WashReach * s;
            double u2 = wx2 / (k * k);
            double w = Clamp01(1.0 - u2 * u2);
            double inc = ndl < WashF ? WashF * Math.Pow(Math.Max(ndl, 1e-8) / WashF, 1.0 - WashQ) : ndl;
            double wash = WashLevel * beam * Math.Pow(f, 1.0 - WashB) * w * w * inc;
            return g > 0.0 && ndl > 0.0 ? today + g * Math.Max(wash - today, 0.0) : today;
        }

        /// <summary>
        /// Whether a lamp takes the wash (Lamps.shader RLWashes, Light Maker's projector the same): a spot no wider than
        /// 50 degrees (<paramref name="cosOuter"/>, the cosine of its outer half angle, >= <see cref="WashNarrow"/>; a point
        /// lamp's is under -1), not a vehicle's; the style and Light and Shade's falloff on are the caller's.
        /// </summary>
        public static bool WashTakes(double cosOuter, bool vehicle)
        {
            return !vehicle && cosOuter >= WashNarrow;
        }

        /// <summary>The wash's constants (Lamps.shader's RL_WASH_*, Light Maker's LM_WASH_*: tools\test-light.ps1 ties them).</summary>
        public const double WashF = 0.3, WashQ = 0.9, WashB = 0.6, WashLevel = 0.08, WashReach = 0.5, WashNarrow = 0.64278761;

        private static double SmoothStep(double a, double b, double x)
        {
            double t = Clamp01((x - a) / (b - a));
            return t * t * (3.0 - 2.0 * t);
        }

        /// <summary>A lamp's colour moved toward the white of its own luminance (Rec. 709): <paramref name="colour"/> 1 the game's, 0 white.</summary>
        public static Rgb Pale(Rgb c, double colour)
        {
            double y = c.Luminance;
            return new Rgb(y + (c.R - y) * colour, y + (c.G - y) * colour, y + (c.B - y) * colour);
        }

        private static double Clamp01(double v)
        {
            return v < 0.0 ? 0.0 : (v > 1.0 ? 1.0 : v);
        }
    }
}
