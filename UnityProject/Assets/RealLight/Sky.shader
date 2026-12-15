// The real daytime sky: its colour from the Hosek-Wilkie model (SIGGRAPH 2012), its brightness from
// the CIE standard clear sky (ISO 15469), with the coefficients worked out on the CPU
// (RealLight/Lighting/RealSky.cs) for the sun's position, the air's turbidity and the ground
// (RealSky.cginc). Drawn over the game's own sky, only where the game drew sky (a
// cube round the camera pushed to the far plane, depth-tested against the scene), from a command
// buffer right after the game's skybox; faded out as the sun sets, so the game's twilight and night
// sky show again: its light x _RLSkyParams.z added over the game's sky x (1 - _RLSunDir.w) -- the
// two the same (an alpha blend, as before) but with one atmosphere's twilight (step 11c, stage 2),
// where the real sky's light carries on to -12 degrees while the game's night (its day dome off)
// shows through from -1 down. The CPU side evaluates the same formula (RealSky.Colour): the editor
// test checks the two agree.
//
// The sun's disc is 25x the sun's light: a cloud that let 3% of the sky through still showed it, a
// white disc in a thick cloud (2026-10-09: Volumetric Weather's far clouds fade by going
// see-through, and hold back only the game's own sun). So while the see-through layers' coverage
// is read (_RLCover, RealLight/SkyCover), the disc is left out of pass 0 and drawn by pass 1 after
// them, through what they leave of the sky, T (the sun's beam is dimmed as the sky behind), cut to
// none below T = _RLDiscOver.y (smoothstep to .z): the same disc where nothing covers it, dimmed
// through cirrus and Volumetric Weather's sky layer, gone behind a thick cloud. (Until 2026-10-26
// T to the power 4: the sky layer's half cover left the sun 6% -- gone.)
//
// Pass 2 is Real Light's moon (2026-10-26; RealLight/Lighting/Moon.cs, MoonOverlay.cs), drawn from
// its own command buffer after this sky, day and night: a ball lit by the sun (its phase),
// Lommel-Seeliger, the near side's maria laid out procedurally.
//
// Pass 4 is the Cinematic look's violet night sky (2026-11-19; a look, RealLight/Lighting/NightSky.cs,
// NightSkyOverlay.cs), from its own command buffer after the opaque image effects.
//
// Pass 5 is the Cinematic look's navy night base (2026-11-20; RealLight/Lighting/SkyStyle.cs, NightBaseOverlay.cs), from its
// own command buffer right after the skybox: the game's night glow replaced by a navy sky, the stars kept.
//
// Pass 6 is the Cubemap sky (2026-12-13; SkyOverlay.HoldCubemap): what the game's classic fog (Custom/PostProcess/Fog) draws
// on the SKY, and nowhere else -- the environment cubemap (a cubemap mod's) along the view ray, toward the game's fog colour
// below its fog height on the far plane (its horizon band) -- so a cubemap mod's sky shows without the classic fog's grey on
// the city (the author: "the game's fog looks awful, can we at least hide it?"). From the fog's dump: on a sky pixel its
// amount is 1 and its sky share smoothstep(saturate(y / fog height)) with y the far plane's point under the pixel, the cube
// sampled with the ray at bias 0.
Shader "RealLight/Sky"
{
    CGINCLUDE
    #include "UnityCG.cginc"
    #include "SunCover.cginc"
    #include "RealSky.cginc"

    // rgb: the sun disc's colour (linear, its brightness included); w: cos of the disc's outer radius.
    float4 _RLSunDisc;

    // x: 1 while pass 1 draws the disc (pass 0 leaves it out); y, z: what the see-through layers
    // leave of the sky below which none of the disc shows, from which all of T does. A material
    // value; unset (0) is the disc in pass 0, as before.
    float4 _RLDiscOver;

    // The see-through layers' coverage (R, 0..1), the depth texture's way up; read only while
    // _RLCoverOn is 1 (unbound, a sampler gives grey).
    sampler2D _RLCover;
    float _RLCoverOn;
    sampler2D_float _CameraDepthTexture;

    // Pass 6, the Cubemap sky: the game's globals (the classic fog reads the same), and x the game's fog height
    // (RenderProperties.m_fogHeight, the classic fog's _CameraWS.w), from SkyOverlay.
    samplerCUBE _EnvironmentCubemap;
    float4 _EnvironmentFogColor;
    float4 _RLCubemapSky;

    struct v2f
    {
        float4 pos : SV_POSITION;
        float3 dir : TEXCOORD0;
        float4 screen : TEXCOORD1;
    };

    v2f vert(float4 vertex : POSITION)
    {
        v2f o;
        // A unit cube round the camera; its corners well inside any far plane the game uses.
        float3 world = _WorldSpaceCameraPos + vertex.xyz * 500.0;
        o.pos = mul(UNITY_MATRIX_VP, float4(world, 1.0));
        // On the far plane: the depth test then passes only where nothing was drawn -- the sky.
        #if defined(UNITY_REVERSED_Z)
        o.pos.z = 1.0e-6 * o.pos.w;
        #else
        o.pos.z = 0.999999 * o.pos.w;
        #endif
        o.dir = vertex.xyz;
        o.screen = ComputeScreenPos(o.pos);
        return o;
    }

    // Pass 6: the cube along the ray, toward the fog colour below the fog height where the ray meets the far plane (the
    // classic fog's frustum-corner ray: on the far plane along the view axis).
    float4 fragCubemapSky(v2f i) : SV_Target
    {
        float3 d = normalize(i.dir);
        float3 forward = -UNITY_MATRIX_V[2].xyz;
        float y = _WorldSpaceCameraPos.y + d.y * _ProjectionParams.z / max(dot(d, forward), 1e-4);
        float s = smoothstep(0.0, 1.0, saturate(y / max(_RLCubemapSky.x, 1e-3)));
        float3 cube = texCUBEbias(_EnvironmentCubemap, float4(i.dir, 0.0)).rgb;
        return float4(lerp(_EnvironmentFogColor.rgb, cube, s), 1.0);
    }

    // The sun's disc, soft-edged, above the horizon only.
    float3 Disc(float3 d)
    {
        float cosGamma = clamp(dot(d, _RLSunDir.xyz), -1.0, 1.0);
        return _RLSunDisc.rgb * (smoothstep(_RLSunDisc.w, _RLSkyParams.y, cosGamma) * step(0.0, d.y));
    }

    float4 fragSky(v2f i) : SV_Target
    {
        float3 d = normalize(i.dir);
        float3 rgb = RLSkyColour(d);
        if (_RLDiscOver.x < 0.5)
            rgb += Disc(d);

        return float4(rgb * _RLSkyParams.z, _RLSunDir.w);
    }

    // Added after the see-through layers, only where nothing was drawn (by the depth texture: this
    // pass has no depth test of its own), weighted as pass 0's alpha weighs the sky.
    float4 fragDisc(v2f i) : SV_Target
    {
        float2 uv = i.screen.xy / i.screen.w;
        if (Linear01Depth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv)) <= 0.9999)
            return float4(0.0, 0.0, 0.0, 0.0);

        float cover = _RLCoverOn > 0.5 ? RLSunCover(saturate(tex2D(_RLCover, uv).r)) : 0.0;
        float left = 1.0 - cover;
        float through = left * smoothstep(_RLDiscOver.y, max(_RLDiscOver.z, _RLDiscOver.y + 1e-3), left);
        return float4(Disc(normalize(i.dir)) * (_RLSkyParams.z * through), 0.0);
    }

    // ---- The sun on the finished picture (pass 3) ----------------------------------------------
    // The disc reaches the picture through the tonemapper and step 7's tone, which takes white to
    // 231 (DLSS 5's soft whites): the bright sky and the sunlit clouds round the sun end there too,
    // and the disc was drawn but not seen (the author's log, 2026-10-26: 230 at the sun, 230 three
    // degrees off). After every image effect the disc's own pixels -- the sky's, through what the
    // clouds leave -- are lifted by a factor (Blend DstColor One: what is there x (1 + rgb)), so the
    // sun stands brighter than its glow, its hue kept; anything else under it barely changes.
    // rgb: the lift (x the disc's share over the horizon); unset (0) lifts nothing.
    float4 _RLSunTop;

    float4 fragTop(v2f i) : SV_Target
    {
        float2 uv = i.screen.xy / i.screen.w;
        float sky = Linear01Depth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv)) > 0.9999 ? 1.0 : 0.0;
        float cover = _RLCoverOn > 0.5 ? RLSunCover(saturate(tex2D(_RLCover, uv).r)) : 0.0;
        float left = 1.0 - cover;
        float through = left * smoothstep(_RLDiscOver.y, max(_RLDiscOver.z, _RLDiscOver.y + 1e-3), left);
        float3 d = normalize(i.dir);
        float cosGamma = clamp(dot(d, _RLSunDir.xyz), -1.0, 1.0);
        float shape = smoothstep(_RLSunDisc.w, _RLSkyParams.y, cosGamma) * step(0.0, d.y);
        return float4(_RLSunTop.rgb * (shape * through * sky * _RLSkyParams.z), 0.0);
    }

    // ---- Real Light's moon (pass 2; RealLight/Lighting/Moon.cs, MoonOverlay.cs) -----------------
    // A ball lit by the sun, seen from the camera: its phase is where the sun stands against it.
    // Material values (MoonOverlay), not globals.
    // xyz: toward the moon; w: the sine of its angular radius.
    float4 _RLMoonDir;
    // xyz: its face's right and north as seen (north: the celestial pole's way).
    float4 _RLMoonRight;
    float4 _RLMoonUp;
    // xyz: toward the sun (the light on it); w: earthshine against its full light.
    float4 _RLMoonSun;
    // rgb: a full moon's highlands at night (linear, the brightness included); w: day (0 night ..
    // 1 day: then the moon is the sky behind it x _RLMoonParams.x over that sky).
    float4 _RLMoonLight;
    // x: the day's moon against the sky behind it; y: how much of what lies behind it (the stars)
    // it hides.
    float4 _RLMoonParams;

    // A mare: 1 inside, fading out over its outer two fifths.
    float Mare(float2 p, float2 centre, float2 radii)
    {
        return 1.0 - smoothstep(0.6, 1.0, length((p - centre) / radii));
    }

    // Value noise, smooth, on a grid of cells (the highlands' and maria's mottling).
    float Hash(float2 c)
    {
        return frac(sin(dot(c, float2(127.1, 311.7))) * 43758.5453);
    }

    float ValueNoise(float2 x)
    {
        float2 c = floor(x);
        float2 f = x - c;
        f = f * f * (3.0 - 2.0 * f);
        return lerp(lerp(Hash(c), Hash(c + float2(1.0, 0.0)), f.x),
                    lerp(Hash(c + float2(0.0, 1.0)), Hash(c + float2(1.0, 1.0)), f.x), f.y);
    }

    // The near side's albedo against its highlands' (1), p on the disc (-1..1, north up, as seen from
    // the north: Crisium to the right, Procellarum to the left), the maria where the real ones lie.
    float MoonAlbedo(float2 p)
    {
        float m = 0.0;
        m = max(m, Mare(p, float2(-0.58, 0.12), float2(0.28, 0.52)));  // Oceanus Procellarum
        m = max(m, Mare(p, float2(-0.26, 0.46), float2(0.27, 0.22)));  // Mare Imbrium
        m = max(m, Mare(p, float2(0.20, 0.42), float2(0.15, 0.14)));   // Mare Serenitatis
        m = max(m, Mare(p, float2(0.31, 0.16), float2(0.19, 0.15)));   // Mare Tranquillitatis
        m = max(m, Mare(p, float2(0.68, 0.30), float2(0.10, 0.09)));   // Mare Crisium
        m = max(m, Mare(p, float2(0.55, -0.10), float2(0.12, 0.16)));  // Mare Fecunditatis
        m = max(m, Mare(p, float2(0.38, -0.27), float2(0.08, 0.08)));  // Mare Nectaris
        m = max(m, Mare(p, float2(-0.20, -0.36), float2(0.16, 0.12))); // Mare Nubium
        m = max(m, Mare(p, float2(-0.50, -0.40), float2(0.08, 0.08))); // Mare Humorum
        m = max(m, Mare(p, float2(0.02, 0.76), float2(0.42, 0.06)));   // Mare Frigoris
        m = max(m, Mare(p, float2(0.05, 0.10), float2(0.08, 0.07)));   // Sinus Medii
        float a = lerp(1.0, 0.6, m);

        // The bright young craters: Tycho and Copernicus, Kepler and Aristarchus.
        a += 0.45 * (1.0 - smoothstep(0.0, 0.05, length(p - float2(-0.13, -0.70))));
        a += 0.30 * (1.0 - smoothstep(0.0, 0.04, length(p - float2(-0.36, 0.14))));
        a += 0.25 * (1.0 - smoothstep(0.0, 0.03, length(p - float2(-0.52, 0.12))));
        a += 0.35 * (1.0 - smoothstep(0.0, 0.03, length(p - float2(-0.62, 0.38))));

        return a * (0.9 + 0.1 * ValueNoise(p * 7.0 + 3.0));
    }

    // The moon over the sky, only where nothing was drawn (the sky pass's depth test) and above the
    // horizon; premultiplied: its light added, alpha what it hides of what lies behind it (the stars
    // at night; by day and at twilight the sky's light lies in front of it, nothing hidden).
    float4 fragMoon(v2f i) : SV_Target
    {
        float3 d = normalize(i.dir);
        float2 p = float2(dot(d, _RLMoonRight.xyz), dot(d, _RLMoonUp.xyz)) / max(_RLMoonDir.w, 1e-5);
        float r = length(p);
        float facing = dot(d, _RLMoonDir.xyz);
        float cover = saturate((1.0 - r) / max(fwidth(r), 1e-4)) * step(0.0, facing) * smoothstep(0.0, 0.004, d.y);

        float4 o = float4(0.0, 0.0, 0.0, 0.0);
        [branch]
        if (cover > 0.0)
        {
            float mu = sqrt(saturate(1.0 - r * r));
            float3 n = p.x * _RLMoonRight.xyz + p.y * _RLMoonUp.xyz - mu * _RLMoonDir.xyz;
            float mu0 = dot(n, _RLMoonSun.xyz);
            float lit = mu0 > 0.0 ? 2.0 * mu0 / max(mu0 + mu, 1e-4) : 0.0;
            float3 light = _RLMoonLight.rgb;

            [branch]
            if (_RLMoonLight.w > 0.0)
            {
                // By day: the sky behind it, the model's (the Cinematic look's drawn sky, RLSkyStyled, leaves the moon
                // as it was), x the day's share.
                float sky = dot(RLSkyModelAt(_RLMoonDir.xyz, _RLMoonDir.y) * _RLSkyParams.z, float3(0.2126, 0.7152, 0.0722));
                float night = max(dot(light, float3(0.2126, 0.7152, 0.0722)), 1e-6);
                light *= lerp(1.0, _RLMoonParams.x * sky / night, _RLMoonLight.w);
            }

            o.rgb = light * (MoonAlbedo(p) * (lit + _RLMoonSun.w) * cover);
            o.a = cover * _RLMoonParams.y;
        }

        return o;
    }

    // ---- The violet night sky (pass 4; RealLight/Lighting/NightSky.cs, NightSkyOverlay.cs) -------
    // A LOOK, not a measurement: Cinematic's night sky (docs\cinematic\reference.md), the Cinematic look's alone. Drawn
    // after the opaque image effects (the game's fog, the sky below the horizon), before anything
    // see-through; only where nothing was drawn (the depth texture at the far plane), added, the frame's
    // alpha untouched. A floor by luminance: where the real sky drawn (its model x its weight) is darker
    // than the glow x the gate, the glow's colour makes up the difference; where it is brighter, nothing.
    // Material values (NightSkyOverlay), none of them global; the pass is attached only while it is wanted.
    // rgb: the glow's scene colour at the horizon, at 30 degrees (sine _RLNightParams.w) and at the zenith.
    float4 _RLNightHorizon;
    float4 _RLNightMid;
    float4 _RLNightHigh;
    // x: the gate (0 with the sun up .. 1); y: the real sky's weight while its model is drawn under this
    // (0: none, the model not read); z: below the horizon, the sine over which the horizon's glow fades
    // out; w: the middle knot's sine.
    float4 _RLNightParams;

    // NightSky.At: the knots straight in the sine of the elevation, the horizon's faded out below it.
    float3 NightGlow(float sine)
    {
        float3 glow;
        if (sine < 0.0)
            glow = _RLNightHorizon.rgb * smoothstep(-_RLNightParams.z, 0.0, sine);
        else if (sine < _RLNightParams.w)
            glow = lerp(_RLNightHorizon.rgb, _RLNightMid.rgb, sine / _RLNightParams.w);
        else
            glow = lerp(_RLNightMid.rgb, _RLNightHigh.rgb, saturate((sine - _RLNightParams.w) / (1.0 - _RLNightParams.w)));
        return glow;
    }

    float4 fragNight(v2f i) : SV_Target
    {
        float2 uv = i.screen.xy / i.screen.w;
        float4 o = float4(0.0, 0.0, 0.0, 0.0);
        [branch]
        if (Linear01Depth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv)) > 0.9999)
        {
            float3 d = normalize(i.dir);
            float3 glow = NightGlow(d.y);
            float3 lum = float3(0.2126, 0.7152, 0.0722);
            float yg = dot(glow, lum);
            float ym = 0.0;
            [branch]
            if (_RLNightParams.y > 0.0)
                ym = dot(RLSkyColour(d), lum) * _RLNightParams.y;
            float add = yg > 1e-12 ? max(_RLNightParams.x * yg - max(ym, 0.0), 0.0) / max(yg, 1e-12) : 0.0;
            o.rgb = glow * add;
        }
        return o;
    }

    // ---- The navy night base (pass 5; RealLight/Lighting/SkyStyle.cs, NightBaseOverlay.cs) -------------------
    // A LOOK (the Cinematic look's, 2026-11-20): the game's night glow -- its skybox's _NightHorizonColor x x (2 - x),
    // x = _NightZenithColor x 8 / max(y + 0.06, 0.06), through its output curve (_ColorCorrection.xy, HDR on: (cz L)^cw,
    // off: (cz (1 - e^-L))^cw) -- computed here from the same globals and replaced by the base's knots in the share
    // _RLBaseParams.x: added a x (base - glow), Blend One One on the HDR target (negative channels take the glow away).
    // What else the skybox draws (its stars' cube, a game moon) keeps its increment over the glow. Right after the
    // skybox, only where nothing was drawn (the cube at the far plane, as pass 0); the frame's alpha untouched.
    // Material values (NightBaseOverlay) but the game's three globals.
    float4 _NightHorizonColor;
    float4 _NightZenithColor;
    float4 _ColorCorrection;
    // rgb: the base's scene colour at the horizon, at 30 degrees (sine _RLBaseParams.w) and at the zenith.
    float4 _RLBaseHorizon;
    float4 _RLBaseMid;
    float4 _RLBaseHigh;
    // x: the share (0 .. 1); y: 1 the skybox's HDR law, 0 its LDR one; z: under the horizon, the sine over which the
    // base hands back to the game's glow; w: the middle knot's sine.
    float4 _RLBaseParams;

    // SkyStyle.GameGlow.
    float3 GameGlow(float y)
    {
        float k = 8.0 / max(y + 0.06, 0.06);
        float3 x = k * _NightZenithColor.rgb;
        float3 l = max(_NightHorizonColor.rgb * x * (2.0 - x), 0.0);
        float3 v = _RLBaseParams.y > 0.5 ? _ColorCorrection.x * l : _ColorCorrection.x * (1.0 - exp(-l));
        return v > 0.0 ? exp2(_ColorCorrection.y * log2(max(v, 1e-30))) : float3(0.0, 0.0, 0.0);
    }

    // SkyStyle.BaseAt: the knots straight in the sine above the horizon; under it back to the game's glow.
    float3 NightBase(float sine, float3 game)
    {
        float3 b;
        if (sine < 0.0)
            b = lerp(game, _RLBaseHorizon.rgb, smoothstep(-_RLBaseParams.z, 0.0, sine));
        else if (sine < _RLBaseParams.w)
            b = lerp(_RLBaseHorizon.rgb, _RLBaseMid.rgb, sine / _RLBaseParams.w);
        else
            b = lerp(_RLBaseMid.rgb, _RLBaseHigh.rgb, saturate((sine - _RLBaseParams.w) / (1.0 - _RLBaseParams.w)));
        return b;
    }

    // x: the real sky's weight while its model is drawn over the base (pass 0), 0: none (the model not read).
    float4 _RLBaseModel;

    // The city's glow dome (2026-11-20; RealLight/Lighting/CityDome.cs, CityGlowDome.cs): a panorama (65 x 16: 64 azimuths
    // and the first again, rows by sqrt(sine) from the horizon up), the previous and the latest, read bilinear.
    // x: the scale (its amplitude x the share; 0: off -- the textures not read, unbound they read grey); y: the latest's
    // share (the ease from the previous).
    sampler2D _RLDomeOld;
    sampler2D _RLDomeNew;
    float4 _RLDomeParams;

    // CityDome.Sample: u by atan2(x, z) over the texel centres, v by sqrt(sine); under the horizon the horizon's row
    // faded out over the base's own below-horizon sine (_RLBaseParams.z).
    float3 CityGlow(float3 d)
    {
        float u = frac(atan2(d.x, d.z) / 6.28318530718);
        float4 uv = float4((u * 64.0 + 0.5) / 65.0, (sqrt(saturate(d.y)) * 15.0 + 0.5) / 16.0, 0.0, 0.0);
        float3 c = lerp(tex2Dlod(_RLDomeOld, uv).rgb, tex2Dlod(_RLDomeNew, uv).rgb, saturate(_RLDomeParams.y));
        return c * (d.y < 0.0 ? smoothstep(-_RLBaseParams.z, 0.0, d.y) : 1.0);
    }

    // SkyStyle.BaseAdded: the base a floor by luminance under the sky drawn over it (the twilight's graded model x its
    // weight): where that is brighter, nothing of the base, only the glow taken away; at night the base whole.
    float4 fragNightBase(v2f i) : SV_Target
    {
        float3 d = normalize(i.dir);
        float3 lum = float3(0.2126, 0.7152, 0.0722);
        float3 game = GameGlow(d.y);
        float3 b = NightBase(d.y, game);
        float ym = 0.0;
        [branch]
        if (_RLBaseModel.x > 0.0)
            ym = max(dot(RLSkyColour(d), lum), 0.0) * _RLBaseModel.x;
        float yb = dot(b, lum);
        float fill = yb > 1e-12 ? max(1.0 - ym / max(yb, 1e-12), 0.0) : 0.0;
        float3 o = saturate(_RLBaseParams.x) * (b * fill - game);
        [branch]
        if (_RLDomeParams.x > 0.0)
            o += _RLDomeParams.x * CityGlow(d);
        return float4(RLStyleFinite(o), 0.0);
    }
    ENDCG

    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }

        // 0: the sky (and the disc, unless pass 1 draws it).
        Pass
        {
            ZWrite Off
            ZTest LEqual
            Cull Off
            Blend One OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragSky
            #pragma target 3.5
            ENDCG
        }

        // 1: the disc through the see-through layers, added; the frame's alpha untouched.
        Pass
        {
            ZWrite Off
            ZTest Always
            Cull Off
            Blend One One
            ColorMask RGB

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragDisc
            #pragma target 3.5
            ENDCG
        }

        // 2: Real Light's moon, over the sky (and the real sky's day and twilight) where nothing was drawn.
        Pass
        {
            ZWrite Off
            ZTest LEqual
            Cull Off
            Blend One OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragMoon
            #pragma target 3.5
            ENDCG
        }

        // 3: the sun's disc lifted on the finished picture, after every image effect.
        Pass
        {
            ZWrite Off
            ZTest Always
            Cull Off
            Blend DstColor One
            ColorMask RGB

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragTop
            #pragma target 3.5
            ENDCG
        }

        // 4: the violet night sky (the Cinematic look's), added where nothing was drawn; the frame's alpha untouched.
        Pass
        {
            ZWrite Off
            // Both masks: the depth buffer (the cube at the far plane, as pass 0: what is drawn forward is not in
            // the deferred depth texture -- an Unlit wall got the glow in NightSkyShaderTest) and the depth texture.
            ZTest LEqual
            Cull Off
            Blend One One
            ColorMask RGB

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragNight
            #pragma target 3.5
            ENDCG
        }

        // 5: the navy night base (the Cinematic look's), added right after the skybox where nothing was drawn; the frame's
        // alpha untouched.
        Pass
        {
            ZWrite Off
            ZTest LEqual
            Cull Off
            Blend One One
            ColorMask RGB

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragNightBase
            #pragma target 3.5
            ENDCG
        }

        // 6: the Cubemap sky, written where nothing was drawn (the classic fog's value there); the frame's alpha untouched.
        Pass
        {
            ZWrite Off
            ZTest LEqual
            Cull Off
            Blend Off
            ColorMask RGB

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragCubemapSky
            #pragma target 3.5
            ENDCG
        }
    }
}
