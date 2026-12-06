// Real Light's stars (2026-11-27; RealLight/Lighting/StarSky.cs, StarOverlay.cs). Drawn from one command buffer right after
// the real sky ("RealLight sky", whose pass leaves the skybox x (1 - its cover)), before Real Light's moon (which keeps itself
// last there: its alpha hides what lies behind it), the game's fog (an opaque image effect: its horizon band lies over the
// stars) and anything see-through (Volumetric Weather's clouds). Only where nothing was drawn (the far plane, ZTest LEqual),
// added, the frame's alpha untouched.
//
// Pass 0: the Milky Way, a cube round the camera, per pixel: its surface brightness (StarSky.MilkyWay, star clouds and the Great
// Rift added here) against the sky's own along that line (StarSky.SkyAt), shown by its contrast.
// Pass 1: the stars, a mesh of one quad per star (the game's catalogue and the fainter ones made once): each star's magnitude
// held against the limiting magnitude along its line of sight in the VERTEX shader (StarSky.LimitAt, StarSky.Peak); one
// under it collapses (nothing drawn). A seen one is a Gaussian a fixed number of render-target pixels wide (_ScreenParams: the
// target's own size, so a smaller or larger render under Dynamic Resolution draws the same star), its peak the law's.
//
// Material values (StarOverlay), none global.
Shader "RealLight/Stars"
{
    CGINCLUDE
    #include "UnityCG.cginc"

    // The catalogue's x, y and z axes in the world (StarSky.Axes turned by the game's sun turn): world = x X + y Y + z Z.
    float4 _RLStarAxisX;
    float4 _RLStarAxisY;
    float4 _RLStarAxisZ;
    // x: the twilight's zenith (nL); y: the city's light at the zenith (nL); z: the dark sky's zenith (nL); w: the extinction (mag
    // per airmass).
    float4 _RLStarSky;
    // xyz: toward the moon (world); w: its phase angle (degrees, 0 full).
    float4 _RLStarMoon;
    // x: 1 while the moon's light counts; y: the cosine inside which no star is drawn round it (its disc: Real Light's hides
    // the stars by its alpha only from -10 deg, the game's not at all; 2: none); z: the screen's height (pixels); w: the least sigma (target pixels).
    float4 _RLStarMoonMask;
    // x: a star at the limit (radiance, the slider in); y: the brightest's (StarSky.Cap); z: StarSky.Brightest; w: the Gaussian's
    // sigma on the screen (pixels): x the target's height over the screen's in the target, at least _RLStarMoonMask.w.
    float4 _RLStarLevels;
    // x: the twinkle's spread at the zenith (the slider in); y: its most; z: time (s); w: the stars' share drawn (0 .. 1: the
    // sun's gate).
    float4 _RLStarTwinkle;
    // rgb: the Milky Way at a contrast of 1 (radiance, its colour, the slider in); w: its peak against the dark zenith
    // (StarSky.MilkyWayPeak).
    float4 _RLMilkyWay;
    // The galactic frame in the catalogue's: toward the centre, toward l = 90, the north galactic pole.
    float4 _RLGalaxyCentre;
    float4 _RLGalaxyNinety;
    float4 _RLGalaxyPole;

    float Pow10(float x)
    {
        return exp2(x * 3.32192809489);
    }

    // StarSky.Airmass.
    float Airmass(float sinHeight)
    {
        float c2 = saturate(sinHeight * sinHeight);
        return rsqrt(1.0 - 0.96 * (1.0 - c2));
    }

    // StarSky.MoonSky (Krisciunas and Schaefer 1991).
    float MoonSky(float3 d, float x)
    {
        float up = smoothstep(0.0, 1.0, saturate((_RLStarMoon.y + 0.035) / 0.035));
        float rho = max(10.0, degrees(acos(clamp(dot(d, _RLStarMoon.xyz), -1.0, 1.0))));
        float c = cos(radians(rho));
        float a = abs(_RLStarMoon.w);
        float istar = Pow10(-0.4 * (3.84 + 0.026 * a + 4e-9 * a * a * a * a));
        float f = 229086.765 * (1.06 + c * c) + Pow10(6.15 - rho / 40.0);
        float xm = Airmass(max(0.0, _RLStarMoon.y));
        float k = _RLStarSky.w;
        return _RLStarMoonMask.x * up * f * istar * Pow10(-0.4 * k * xm) * (1.0 - Pow10(-0.4 * k * x));
    }

    // StarSky.SkyAt: the sky's brightness along d (nL).
    float SkyAt(float3 d, float x)
    {
        float dark = _RLStarSky.z * Pow10(-0.4 * _RLStarSky.w * (x - 1.0)) * x;
        return dark + (_RLStarSky.x + _RLStarSky.y) * x + MoonSky(d, x);
    }

    // StarSky.MagPerArcsec2 and StarSky.LimitingMagnitude.
    float LimitFor(float nanolamberts)
    {
        float s = (20.7233 - log(max(nanolamberts, 1e-6) / 34.08)) / 0.92104;
        return 7.93 - 5.0 * log10(Pow10(4.316 - s / 5.0) + 1.0);
    }

    // ---- pass 0: the Milky Way ----------------------------------------------------------------------------------------
    struct v2fSky
    {
        float4 pos : SV_POSITION;
        float3 dir : TEXCOORD0;
    };

    v2fSky vertSky(float4 vertex : POSITION)
    {
        v2fSky o;
        float3 world = _WorldSpaceCameraPos + vertex.xyz * 500.0;
        o.pos = mul(UNITY_MATRIX_VP, float4(world, 1.0));
        #if defined(UNITY_REVERSED_Z)
        o.pos.z = 1.0e-6 * o.pos.w;
        #else
        o.pos.z = 0.999999 * o.pos.w;
        #endif
        o.dir = vertex.xyz;
        return o;
    }

    float Hash3(float3 c)
    {
        return frac(sin(dot(c, float3(127.1, 311.7, 74.7))) * 43758.5453);
    }

    float Noise3(float3 x)
    {
        float3 c = floor(x);
        float3 f = x - c;
        f = f * f * (3.0 - 2.0 * f);
        float n000 = Hash3(c), n100 = Hash3(c + float3(1, 0, 0)), n010 = Hash3(c + float3(0, 1, 0)), n110 = Hash3(c + float3(1, 1, 0));
        float n001 = Hash3(c + float3(0, 0, 1)), n101 = Hash3(c + float3(1, 0, 1)), n011 = Hash3(c + float3(0, 1, 1)), n111 = Hash3(c + float3(1, 1, 1));
        return lerp(lerp(lerp(n000, n100, f.x), lerp(n010, n110, f.x), f.y), lerp(lerp(n001, n101, f.x), lerp(n011, n111, f.x), f.y), f.z);
    }

    float Fbm(float3 p)
    {
        float s = 0.0, a = 0.5;
        for (int i = 0; i < 4; i++)
        {
            s += a * Noise3(p);
            p = p * 2.03 + 17.1;
            a *= 0.5;
        }
        return s / 0.9375;
    }

    float4 fragMilkyWay(v2fSky i) : SV_Target
    {
        float3 d = normalize(i.dir);
        float4 o = float4(0.0, 0.0, 0.0, 0.0);
        [branch]
        if (d.y > -0.02 && _RLStarTwinkle.w > 0.0)
        {
            // Into the catalogue's frame (the axes are orthonormal: their transpose), then the galaxy's.
            float3 q = float3(dot(d, _RLStarAxisX.xyz), dot(d, _RLStarAxisY.xyz), dot(d, _RLStarAxisZ.xyz));
            float gx = dot(q, _RLGalaxyCentre.xyz), gy = dot(q, _RLGalaxyNinety.xyz), gz = dot(q, _RLGalaxyPole.xyz);
            float l = degrees(atan2(gy, gx));
            float b = degrees(asin(clamp(gz, -1.0, 1.0)));

            // StarSky.MilkyWay.
            float toward = exp(-(l * l) / 5000.0);
            float width = 6.0 + 6.0 * exp(-(l * l) / 800.0);
            float band = _RLMilkyWay.w * (0.25 + 0.75 * toward) * exp(-(b * b) / (2.0 * width * width));

            float x = Airmass(d.y);
            float sky = SkyAt(d, x);
            // Dimmed by the air in front of it as a star is, then shown by its contrast against the sky behind it; the star
            // clouds and the rift only where the brightest they can make (x 1.55) would show at all.
            float through = Pow10(-0.4 * _RLStarSky.w * (x - 1.0)) * _RLStarSky.z / max(sky, 1e-3);
            float shown = 0.0;
            [branch]
            if (band * 1.55 * through > 0.04 && dot(_RLMilkyWay.rgb, float3(1.0, 1.0, 1.0)) > 0.0)
            {
                // Star clouds (mottling by a fbm on the sphere) and the Great Rift: a dark lane just north of the plane from
                // Cygnus (l 80) to Sagittarius (l 0), broken up by another.
                float clouds = 0.45 + 1.1 * Fbm(q * 9.0);
                float riftAlong = smoothstep(-25.0, -5.0, l) * (1.0 - smoothstep(70.0, 90.0, l));
                float rift = riftAlong * exp(-((b - 1.5) * (b - 1.5)) / 4.5) * saturate(1.4 * Fbm(q * 14.0 + 5.3));
                float contrast = band * clouds * (1.0 - 0.8 * rift) * through;
                shown = 2.0 * contrast / (contrast + 1.0) * smoothstep(0.04, 0.2, contrast);
            }
            float horizon = smoothstep(0.0, 1.0, saturate((d.y + 0.01) / 0.04));
            o.rgb = _RLMilkyWay.rgb * (shown * horizon * _RLStarTwinkle.w);
        }
        return o;
    }

    // ---- pass 1: the stars --------------------------------------------------------------------------------------------
    struct appStar
    {
        float4 vertex : POSITION;
        float2 corner : TEXCOORD0;
        float2 star : TEXCOORD1;
        float2 colour : TEXCOORD2;
    };

    struct v2fStar
    {
        float4 pos : SV_POSITION;
        float2 u : TEXCOORD0;
        float3 rgb : TEXCOORD1;
    };

    v2fStar vertStar(appStar v)
    {
        v2fStar o;
        o.pos = float4(0.0, 0.0, -2.0, 1.0);
        o.u = float2(0.0, 0.0);
        o.rgb = float3(0.0, 0.0, 0.0);

        float3 d = normalize(v.vertex.x * _RLStarAxisX.xyz + v.vertex.y * _RLStarAxisY.xyz + v.vertex.z * _RLStarAxisZ.xyz);
        float x = Airmass(d.y);
        // StarSky.LimitAt and StarSky.Seen, StarSky.OverHorizon.
        float limit = LimitFor(SkyAt(d, x)) - _RLStarSky.w * (x - 1.0);
        float m = v.star.x;
        float seen = smoothstep(0.0, 1.0, saturate((limit + 0.25 - m) / 0.75));
        float horizon = smoothstep(0.0, 1.0, saturate((d.y + 0.01) / 0.04));
        float masked = dot(d, _RLStarMoon.xyz) > _RLStarMoonMask.y ? 0.0 : 1.0;

        // StarSky.Twinkle: three sines at unrelated rates, each star's own phase.
        float p = v.star.y * 6.2831853;
        float n = (sin(_RLStarTwinkle.z * 7.3 + p) + sin(_RLStarTwinkle.z * 11.1 + p * 2.7) + sin(_RLStarTwinkle.z * 17.9 + p * 4.6)) * 0.8165;
        float spread = min(_RLStarTwinkle.y, _RLStarTwinkle.x * pow(max(x, 1.0), 1.75));
        float twinkle = max(0.05, 1.0 + spread * n);

        float gate = seen * horizon * masked * _RLStarTwinkle.w;
        float3 world = _WorldSpaceCameraPos + d * 500.0;
        float4 c = mul(UNITY_MATRIX_VP, float4(world, 1.0));
        [branch]
        if (gate > 1e-4 && c.w > 0.0)
        {
            // StarSky.Peak: even in log from the limit to the brightest, held there.
            float t = saturate((limit - m) / max(limit - _RLStarLevels.z, 0.5));
            float peak = _RLStarLevels.x * pow(_RLStarLevels.y / max(_RLStarLevels.x, 1e-12), t);
            // The brightest a little wider (as the eye and a lens see them); past the cap they grow instead.
            float sigma = max(_RLStarMoonMask.w, _RLStarLevels.w * _ScreenParams.y / max(_RLStarMoonMask.z, 1.0))
                        * (1.0 + 0.8 * t * t) * (1.0 + 0.35 * max(0.0, _RLStarLevels.z - m));
            #if defined(UNITY_REVERSED_Z)
            c.z = 1.0e-6 * c.w;
            #else
            c.z = 0.999999 * c.w;
            #endif
            c.xy += v.corner * (3.0 * sigma) * (2.0 / _ScreenParams.xy) * c.w;
            o.pos = c;
            o.u = v.corner * 3.0;
            float2 rb = v.colour;
            float3 rgb = float3(rb.x, (1.0 - 0.2126 * rb.x - 0.0722 * rb.y) / 0.7152, rb.y);
            o.rgb = rgb * (peak * gate * twinkle);
        }
        return o;
    }

    float4 fragStar(v2fStar i) : SV_Target
    {
        float g = exp(-0.5 * dot(i.u, i.u));
        return float4(i.rgb * g, 0.0);
    }
    ENDCG

    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }

        // 0: the Milky Way, added where nothing was drawn; the frame's alpha untouched.
        Pass
        {
            ZWrite Off
            ZTest LEqual
            Cull Off
            Blend One One
            ColorMask RGB

            CGPROGRAM
            #pragma vertex vertSky
            #pragma fragment fragMilkyWay
            #pragma target 3.5
            ENDCG
        }

        // 1: the stars, added where nothing was drawn; the frame's alpha untouched.
        Pass
        {
            ZWrite Off
            ZTest LEqual
            Cull Off
            Blend One One
            ColorMask RGB

            CGPROGRAM
            #pragma vertex vertStar
            #pragma fragment fragStar
            #pragma target 3.5
            ENDCG
        }
    }
}
