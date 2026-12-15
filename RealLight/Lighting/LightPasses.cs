using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Lighting
{
    /// <summary>
    /// Light and Shade's lighting pass and shadow collector in place of Unity's own, through
    /// GraphicsSettings.SetCustomShader, while held: RealLight/SunLight for every light the engine
    /// draws onto the city (BuiltinShaderType.LegacyDeferredLighting: the game draws with Unity 5.6's
    /// legacy deferred lighting) and RealLight/SunShadows for the sun's shadow map read into the
    /// screen (ScreenSpaceShadows). Both are Unity's built-in shaders with Light and Shade's changes
    /// behind global switches, all set here; switched off they draw exactly Unity's (the light bench,
    /// tools\bench.ps1 -Passes copy, cell for cell).
    /// </summary>
    /// <remarks>
    /// What changes (the bench, 2026-10-24, the game's own caster -- Unity's depth bias x5, no normal
    /// offset -- and Render It!'s sun bias 0):
    /// - the normals' 8-bit offset taken off: a flat roof or the ground got 77% of its sunlight at a
    ///   1-degree sun (0.0135 for sin 1 = 0.0175), 92% at 3; now exact;
    /// - no acne: Unity's collector took 13-25% of the sun off an open roof below 8 degrees and
    ///   5-19% off sun-facing walls all day (noon's sunlit wall 16.1 -> 18.7); now none, and the
    ///   shadows as deep as their strength at every height. Each receiver is compared along its own
    ///   plane where the sun faces it, lifted off itself by <see cref="ShadowOffset"/> texels where
    ///   the sun grazes it (SunShadows.shader says why both).
    /// - contact shadows (step 11a, the setting ContactShadows): a short ray toward the light through
    ///   the depth buffer from each receiver the map leaves lit, for what a map a texel or more
    ///   coarse loses -- props, balconies, cornices, cars; zoomed out, whole buildings. What they
    ///   cannot give back: the far tip of a low sun's shadow, which the receiver's lift above cuts
    ///   (3 texels / tan of the sun's angle to it: a 1 m wall's 9.5 m shadow at 6 degrees ends ~3 m
    ///   short close in) -- that needs a ray as long as the shadow.
    /// - soft shadows (the setting SoftShadows, PCSS): each edge as wide as the sun makes it from its
    ///   caster's distance, down to a texel -- sharp at contact, soft further out (D3D11 only);
    /// - light through leaves (LeafGlow): the sun behind a tree's leaf comes through it;
    /// - glints by material (Glints, Lighting/Shine.cs): a GGX highlight in the light buffer's alpha,
    ///   which the game's final passes scale by each asset's own specular map.
    /// The shadow strength (Render It!'s x SunShadows' share) is applied as ever, after both.
    /// </remarks>
    public sealed class LightPasses
    {
        /// <summary>Shadow-map texels a grazed receiver is lifted along its normal (x the sine of the sun's angle to it): the 5x5 filter's reach and a half.</summary>
        public const float ShadowOffset = 3f;

        /// <summary>
        /// Contact shadows: the ray's reach toward the light, a share of the picture's height at the
        /// receiver's distance (1.5 m at 35 m, 13 m at 300 m with the game's 30-degree view). The
        /// light bench (tools\test-contact-shadows.ps1, 2026-10-25): of the shadows whose caster is
        /// under 1 m along the ray, 3-12% read lit in the yard's mid views (47-88% without), 9.5% at
        /// 35 m (40%); 1-4 m 2-11% (12-53%); 6% reached less, 4% with even steps far less.
        /// </summary>
        public const float ContactReach = 0.08f;

        /// <summary>Contact shadows: the thickness taken behind each surface the ray passes, a share of its depth (Bend Studio's 0.5%), at most 0.25 m or two pixels' footprint (SunShadows.shader RL_CONTACT_THIN, 2026-12-12).</summary>
        public const float ContactThickness = 0.005f;

        /// <summary>Contact shadows: the share of the reach a found shadow fades out over at its end (no hard cut where the ray stops).</summary>
        public const float ContactFade = 0.5f;

        /// <summary>Contact shadows: the ray's steps.</summary>
        public const float ContactSteps = 24f;

        /// <summary>Contact shadows: the steps' spacing, the k-th of n at (k/n) ^ this of the reach (dense near the receiver, where a contact shadow is).</summary>
        public const float ContactSpacing = 2f;

        /// <summary>
        /// Soft shadows (percentage-closer soft shadows, Fernando 2005): the sun's angular diameter in
        /// radians (0.53 degrees). A shadow's edge is as wide as this x its caster's distance along
        /// the light: 1 cm under a car, 19 cm from a 20 m tree, 56 cm from a 30 m roof with the sun at
        /// 30 degrees. The setting SoftShadows scales it (100% = the real sun).
        /// </summary>
        public const float SunDiameter = 0.00925f;

        /// <summary>Soft shadows: the widest the filter grows, texels of its cascade (radius); the blocker search's reach.</summary>
        public const float PenumbraMostTexels = 8f;

        /// <summary>Soft shadows: the radius (texels) Unity's 5x5 filter spans, where the disk starts as a receiver turns from the sun (grazed, the 5x5 alone).</summary>
        public const float PenumbraFrom = 2f;

        /// <summary>
        /// Soft shadows: the narrowest the disk gets (texels, radius), sharper than the 5x5 where a
        /// caster touches. The light bench (2026-10-26, edges against the sun's whole disc ray cast):
        /// with the disk down to 1 texel the tower's edges come within 0.076 of the true lit share
        /// (the 5x5's 0.080), 0.75 the same; the real sun's penumbra is mostly narrower than the 5x5.
        /// </summary>
        public const float PenumbraFloor = 1f;

        /// <summary>
        /// The cascade transition (the row CascadeTransition, 2026-12-02): the outer share of each cascade's
        /// split sphere where a receiver may take the next cascade, its chance rising 0 -> 1 across it by
        /// pixel and frame (SunShadows.shader, RLCascadeWeights). Unity blends none with split spheres, so the
        /// narrowest edge steps x3.1 at the first split and x2.1 at the second (tools\test-cascade-edges.ps1,
        /// the fitted split at a 100 m focus: 0.14 -> 0.43 -> 0.92 m); with 10% it ramps over the band (no
        /// step between edges a metre apart over x1.43; the band's mean lit share within 0.04% of the two
        /// cascades' own by their chances). On the ground that band is ~6 m at the first split, ~17 m at the second.
        /// </summary>
        public const float CascadeBand = 0.1f;

        /// <summary>
        /// The aureole's own shadow (SunShadows.shader's green): the light's width for its soft edge,
        /// 2 tan 15 degrees -- the CIE clear sky's halo (c e^(d chi), d = -3) halves 13 degrees out --
        /// so an edge spreads over half the caster's distance above the receiver.
        /// </summary>
        public const float AureoleDiameter = 0.54f;

        /// <summary>The sun spread by cloud: the half angle of its cone, degrees.</summary>
        public const float WideHalfAngle = 30f;

        /// <summary>The sun spread by cloud, in the shade by pixel: how far a surface hides it, and how deep a surface counts, in metres.</summary>
        /// <remarks>Against Unreal's path tracer with a 60-degree sun (tools\ue-bench.ps1 -SunAngle 60): mean |stops| over the 51 view
        /// points / 36 facade points 0.314 / 0.437 as a sharp sun; soft shadow alone 0.295 / 0.382; + this 0.288 / 0.351. 6 m and 3 m
        /// 0.277 / 0.395: past the blockers' own soft shadow it counts the same ledge twice.</remarks>
        public const float WideReach = 3f, WideDepth = 1.5f;

        /// <summary>The sun spread by cloud: its soft shadow's width (2 tan 30 degrees) and the most its disk and search reach (texels), at the whole share.</summary>
        public const float WideDiameter = 1.15f, WideMostTexels = 64f;

        /// <summary>The aureole's own shadow: the widest its disk grows and its blocker search's reach (texels, radius).</summary>
        public const float AureoleMostTexels = 32f;

        /// <summary>
        /// Leaves (the normals' alpha under 0.5: trees, as the shade by pixel's thin surfaces): the
        /// share of the sun a leaf facing away from it passes on, diffusely -- a leaf transmits about
        /// as much as it reflects (Jacquemoud and Ustin 2019), and the final pass multiplies it by
        /// the leaf's colour as the light it reflects.
        /// </summary>
        public const float LeafThrough = 0.4f;

        /// <summary>Leaves: the extra seen looking toward the sun through them (forward scattering), at its peak.</summary>
        public const float LeafForward = 1f;

        /// <summary>Leaves: how tight the forward lobe is (the cosine of the view to the sun's direction to this power).</summary>
        public const float LeafForwardPower = 6f;

        private static readonly int IdNormalSnap = Shader.PropertyToID("_RLNormalSnap");
        private static readonly int IdShadowPlane = Shader.PropertyToID("_RLShadowPlane");
        private static readonly int IdShadowOffset = Shader.PropertyToID("_RLShadowOffset");
        private static readonly int IdShadowDebug = Shader.PropertyToID("_RLShadowDebug");
        private static readonly int IdContact = Shader.PropertyToID("_RLContact");
        private static readonly int IdContactSteps = Shader.PropertyToID("_RLContactSteps");
        private static readonly int IdFrame = Shader.PropertyToID("_RLFrame");
        private static readonly int IdPenumbra = Shader.PropertyToID("_RLPenumbra");
        private static readonly int IdLeaf = Shader.PropertyToID("_RLLeaf");
        private static readonly int IdAureole = Shader.PropertyToID("_RLAureole");
        private static readonly int IdAureoleDir = Shader.PropertyToID("_RLAureoleDir");
        private static readonly int IdAureoleShadow = Shader.PropertyToID("_RLAureoleShadow");
        private static readonly int IdCascadeBlend = Shader.PropertyToID("_RLCascadeBlend");
        private static readonly int IdWideSun = Shader.PropertyToID("_RLWideSun");
        private static readonly int IdGatherSun = Shader.PropertyToID("_RLGatherSun");
        private static readonly int IdShine = Shader.PropertyToID("_RLShine");
        private static readonly int IdAmb = Shader.PropertyToID("_RLAmb");

        private static readonly BuiltinShaderType[] Types = { BuiltinShaderType.LegacyDeferredLighting, BuiltinShaderType.ScreenSpaceShadows };

        private readonly Shader[] _ours;
        private readonly BuiltinShaderMode[] _oldModes = new BuiltinShaderMode[2];
        private readonly Shader[] _oldShaders = new Shader[2];
        private bool _held;
        private float _contactReach = -1f;
        private float _soft = -1f;
        private int _transition = -1; // 0 off, 1 on, 2 asked for without Light and Shade's anti-aliasing
        private float _leaves = -1f;
        private float _glints = -1f, _glintRoughness = -1f, _glintSpread = -1f;
        private readonly Vector4[] _amb = new Vector4[9];

        private LightPasses(Shader light, Shader shadows)
        {
            _ours = new[] { light, shadows };
        }

        /// <summary>Null when the bundle lacks either shader (or the GPU runs neither): Unity's own passes stay.</summary>
        public static LightPasses Create()
        {
            Shader light = ShaderBundle.Get(ShaderBundle.SunLight);
            Shader shadows = ShaderBundle.Get(ShaderBundle.SunShadows);
            return light != null && shadows != null ? new LightPasses(light, shadows) : null;
        }

        public bool Held
        {
            get { return _held; }
        }

        public void Hold()
        {
            if (_held)
                return;

            for (int k = 0; k < Types.Length; k++)
            {
                _oldModes[k] = GraphicsSettings.GetShaderMode(Types[k]);
                _oldShaders[k] = GraphicsSettings.GetCustomShader(Types[k]);
            }

            Shader.SetGlobalFloat(IdNormalSnap, 1f);
            Shader.SetGlobalFloat(IdShadowPlane, 1f);
            Shader.SetGlobalFloat(IdShadowOffset, ShadowOffset);
            Shader.SetGlobalFloat(IdShadowDebug, 0f);
            for (int k = 0; k < Types.Length; k++)
            {
                GraphicsSettings.SetCustomShader(Types[k], _ours[k]);
                GraphicsSettings.SetShaderMode(Types[k], BuiltinShaderMode.UseCustom);
            }

            _held = true;
            Log.Msg("passes: Light and Shade's lighting pass and shadow collector in Unity's place (were " + Was(0) + " / " + Was(1) +
                    "): the normals' 8-bit offset off, no shadow acne (receivers along their plane, lifted " +
                    ShadowOffset.ToString("F0") + " texels where the sun grazes them) | " + ShadowsLine());
        }

        public void GiveBack()
        {
            if (!_held)
                return;

            Shader.SetGlobalVector(IdWideSun, Vector4.zero);
            Shader.SetGlobalVector(IdGatherSun, Vector4.zero);
            for (int k = 0; k < Types.Length; k++)
            {
                GraphicsSettings.SetCustomShader(Types[k], _oldShaders[k]);
                GraphicsSettings.SetShaderMode(Types[k], _oldModes[k]);
            }

            _held = false;
            _contactReach = -1f;
            _soft = -1f;
            _transition = -1;
            Shader.SetGlobalVector(IdCascadeBlend, Vector4.zero);
            _leaves = -1f;
            // Unity's own pass writes its Blinn again: the shade by pixel must not correct it.
            Shader.SetGlobalVector(IdShine, Vector4.zero);
            _glints = -1f;
            _glintRoughness = -1f;
            _glintSpread = -1f;
            Log.Msg("passes: Unity's own lighting pass and shadow collector back");
        }

        /// <summary>
        /// Contact shadows in the collector: reach a share of the picture's height (0 off), set
        /// every time (globals nothing else writes), logged when it changes.
        /// </summary>
        public void Contact(float reach)
        {
            Shader.SetGlobalVector(IdContact, new Vector4(reach, ContactThickness, ContactFade, ContactSpacing));
            Shader.SetGlobalFloat(IdContactSteps, ContactSteps);
            if (Math.Abs(reach - _contactReach) < 1e-6f)
                return;

            _contactReach = reach;
            Log.Msg(reach > 0f
                ? "passes: contact shadows on -- a ray toward the light " + (reach * 100f).ToString("F1") + "% of the picture's height long in " +
                  ContactSteps.ToString("F0") + " steps, " + (ContactThickness * 100f).ToString("F1") + "% of the depth thick (at most 0.25 m or 2 px), fading over its last " +
                  (ContactFade * 100f).ToString("F0") + "%"
                : "passes: contact shadows off");
        }

        /// <summary>
        /// Soft shadows in the collector: the light's size, a share of the real sun's (0 off: Unity's
        /// 5x5 filter alone), set every time, logged when it changes. Direct3D 11 only (the blocker
        /// search reads the map's depths); elsewhere the collector keeps the 5x5.
        /// </summary>
        public void Soft(float scale)
        {
            Shader.SetGlobalVector(IdPenumbra, new Vector4(SunDiameter * scale, PenumbraMostTexels, PenumbraFrom, PenumbraFloor));
            if (Math.Abs(scale - _soft) < 1e-6f)
                return;

            _soft = scale;
            Log.Msg(scale > 0f
                ? "passes: soft shadows on -- edges as wide as a sun " + (SunDiameter * scale * Mathf.Rad2Deg).ToString("F2") + " deg across (" +
                  (scale * 100f).ToString("F0") + "% of the real one's), up to " + PenumbraMostTexels.ToString("F0") + " texels" +
                  (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D11 ? "" : " -- NOT on " + SystemInfo.graphicsDeviceType + ": Direct3D 11 only")
                : "passes: soft shadows off");
        }

        /// <summary>
        /// The cascade transition in the collector (<see cref="CascadeBand"/>), set every time, logged when it
        /// changes. Only while Light and Shade's anti-aliasing is attached (<paramref name="averaged"/>): its pick is
        /// noise by pixel and frame that only the anti-aliasing turns into a ramp; without it the band would
        /// flicker or, still, read as a stipple worse than the line, so the hard split stays.
        /// </summary>
        public void Transition(bool on, bool averaged)
        {
            int now = on ? (averaged ? 1 : 2) : 0;
            Shader.SetGlobalVector(IdCascadeBlend, new Vector4(now == 1 ? CascadeBand : 0f, 0f, 0f, 0f));
            if (now == _transition)
                return;

            _transition = now;
            Log.Msg(now == 1
                ? "passes: cascade transition on -- in the outer " + (CascadeBand * 100f).ToString("F0") +
                  "% of each shadow cascade's sphere a pixel takes the next one by a chance rising across it, which the anti-aliasing averages"
                : now == 2
                    ? "passes: cascade transition asked for, but Light and Shade's anti-aliasing is off -- the hard split kept"
                    : "passes: cascade transition off");
        }

        /// <summary>Light through leaves in the lighting pass: a share of LeafThrough / LeafForward (0 off), set every time, logged when it changes.</summary>
        public void Leaves(float strength)
        {
            Shader.SetGlobalVector(IdLeaf, new Vector4(strength, LeafThrough, LeafForward, LeafForwardPower));
            if (Math.Abs(strength - _leaves) < 1e-6f)
                return;

            _leaves = strength;
            Log.Msg(strength > 0f
                ? "passes: light through leaves " + (strength * 100f).ToString("F0") + "% -- " + (LeafThrough * strength * 100f).ToString("F0") +
                  "% of the sun through a leaf, up to " + ((LeafThrough + LeafForward) * strength * 100f).ToString("F0") + "% looking toward it"
                : "passes: light through leaves off");
        }

        /// <summary>
        /// The sun's glints by material in the lighting pass (Shine): a share of a dielectric's
        /// highlight (0 off: Unity's own Blinn in the light buffer's alpha) at this roughness, x
        /// <paramref name="dry"/> (the share kept; the controller passes 1, all of it) -- and the
        /// probe the surfaces get (27 coefficients, Unity's order), which the pass divides by; null
        /// turns them off. Every frame while held; logged when the setting changes.
        /// </summary>
        public void Glints(float strength, float roughness, float spread, float dry, double[] probe)
        {
            bool on = strength > 0f && probe != null;
            float x, y, z, w;
            Shine.Uniform(on ? strength * Mathf.Clamp01(dry) : 0f, roughness, spread, on, out x, out y, out z, out w);
            Shader.SetGlobalVector(IdShine, new Vector4(x, y, z, w));
            if (on)
            {
                for (int i = 0; i < 9; i++)
                    _amb[i] = new Vector4((float)probe[i], (float)probe[9 + i], (float)probe[18 + i], 0f);
                Shader.SetGlobalVectorArray(IdAmb, _amb);
            }

            float shown = on ? strength : 0f;
            if (Math.Abs(shown - _glints) < 1e-6f && Math.Abs(roughness - _glintRoughness) < 1e-6f && Math.Abs(spread - _glintSpread) < 1e-6f)
                return;

            _glints = shown;
            _glintRoughness = roughness;
            _glintSpread = spread;
            Log.Msg(shown > 0f
                ? "passes: glints by material " + (shown * 100f).ToString("F0") + "% of a dielectric's at roughness " + (roughness * 100f).ToString("F0") +
                  "%, spread " + (spread * 100f).ToString("F0") + "% -- the sun's GGX highlight (that share a long tail) in the light buffer's alpha, each asset's own specular map taking its share"
                : "passes: glints by material off (Unity's own highlight in the alpha)" + (strength > 0f ? " -- no probe: Light and Shade's shade is off" : ""));
        }

        /// <summary>
        /// The sky round the sun as its own light in the lighting pass (LightFrame.Aureole: on a surface
        /// square to the sun, its falloff's wrap), from the light along <paramref name="toSun"/> only.
        /// Every frame while held.
        /// </summary>
        /// <param name="light">The aureole.</param>
        /// <param name="wrap">Its falloff's wrap.</param>
        /// <param name="toSun">Toward the sun.</param>
        /// <param name="wide">The share of the sun spread by cloud (<see cref="SunShadows.WideShare"/>): through the aureole's soft shadow, and hidden by the close surfaces in the shade by pixel.</param>
        /// <param name="gather">The share the shade by pixel hides (<see cref="SunShadows.GatherShare"/>: wide's, or the Creases in sunlight row's if larger); the lighting pass keeps <paramref name="wide"/>.</param>
        public void Aureole(Rgb light, double wrap, Vector3 toSun, double wide, double gather)
        {
            Shader.SetGlobalVector(IdAureole, new Vector4((float)light.R, (float)light.G, (float)light.B, (float)wrap));
            Shader.SetGlobalVector(IdAureoleDir, new Vector4(toSun.x, toSun.y, toSun.z, 0f));
            Shader.SetGlobalVector(IdAureoleShadow, new Vector4(light.Luminance > 0.0 || wide > 0.0 ? Mathf.Lerp(AureoleDiameter, WideDiameter, (float)wide) : 0f, Mathf.Lerp(AureoleMostTexels, WideMostTexels, (float)wide), 0f, 0f));
            Shader.SetGlobalVector(IdWideSun, new Vector4((float)wide, WideHalfAngle * Mathf.Deg2Rad, WideReach, WideDepth));
            Shader.SetGlobalVector(IdGatherSun, new Vector4((float)gather, WideHalfAngle * Mathf.Deg2Rad, WideReach, WideDepth));
        }

        /// <summary>Every frame while held: the frame (0-63) that turns the contact rays' start (the anti-aliasing averages it).</summary>
        public void Tick(bool averaged)
        {
            Shader.SetGlobalFloat(IdFrame, Frame(averaged));
        }

        /// <summary>
        /// The frame that turns every noise of Light and Shade's (the contact rays' start, the soft shadows' disc, the air's march, the
        /// lamp spots' walks): 0-63 while Light and Shade's anti-aliasing averages it, else held at 0 (2026-12-12, the author: "Do it"):
        /// with the game's anti-aliasing or none the noise turned every frame unaveraged, a shimmer along every soft shadow edge;
        /// held, a still grain. The street lamps' wide walk and the faster gather held theirs so already.
        /// </summary>
        public static float Frame(bool averaged)
        {
            return averaged ? Time.frameCount & 63 : 0f;
        }

        /// <summary>The sun's shadows as the engine draws them now: the game sets the distance from the camera's height every frame, Render It! the bias.</summary>
        public static string ShadowsLine()
        {
            string line = "shadows " + QualitySettings.shadows + " " + QualitySettings.shadowResolution + " " + QualitySettings.shadowProjection +
                          ", " + QualitySettings.shadowCascades + " cascade(s) to " + QualitySettings.shadowDistance.ToString("F0") + " m";
            DayNightProperties game = DayNightProperties.instance;
            Light sun = game != null ? game.sunLightSource : null;
            if (sun != null)
                line += ", the sun's " + sun.shadows + " bias " + sun.shadowBias.ToString("F3") + " normal " + sun.shadowNormalBias.ToString("F2") +
                        " strength " + sun.shadowStrength.ToString("F2");
            return line;
        }

        private string Was(int k)
        {
            return _oldModes[k] == BuiltinShaderMode.UseCustom && _oldShaders[k] != null ? _oldShaders[k].name : _oldModes[k].ToString();
        }
    }
}
