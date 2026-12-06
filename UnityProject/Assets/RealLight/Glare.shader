// Real Light's glare (step 11e, RealLight/Lighting/GlarePass.cs): a few per cent of all the light
// spread over a wide point-spread function, before any tonemapper -- the eye's and the lens's own
// scatter (Spencer, Shirley, Zimmerman, Greenberg, "Physically-Based Glare Effects for Digital
// Images", SIGGRAPH 1995: no threshold, every pixel spreads by the same function), here the
// progressive down- and up-sampling of Jimenez, "Next Generation Post Processing in Call of Duty:
// Advanced Warfare" (SIGGRAPH 2014): 13 taps down, a 3 x 3 tent up, each level mixed with the one
// below it. Every level is a normalised blur, and the picture becomes lerp(picture, glare,
// strength): the light is moved, not made -- the sun's disc, sunlit glass, lamps and lit windows at
// night, the sky round a skyline give some of theirs to what is round them.
//
// Pass 0 (down): _MainTex into a level half its size (a NaN or an infinity in it gives nothing: one
// such pixel from any shader once spread into black squares the size of the widest level). Pass 1 (up): this level mixed with the one
// below (_RLGlareLow, a tent over its texels) by the scatter. Pass 2: the glare onto the picture
// (blend: picture x (1 - strength) + glare x strength), alpha untouched. _RLGlareTexel: the texel
// size of what is read (the source going down, _RLGlareLow going up); _RLGlare x the scatter, y the
// strength (at night more, with fog and rain more again: the lamps' halos in the air).
//
// The night air (_RLNightAir.x > 0): the city's own light scattered back by the air over it -- the
// glow of a lit city on the night sky and the veil of it over the distance (light pollution: Garstang,
// "Model for Artificial Night-Sky Illumination", PASP 98, 1986, the scattered light falling off with
// distance from its source). The widest level (_RLGlareWide: the picture's light spread over a
// sixtieth of the screen and more) x x, added over the sky whole and over a surface by its distance
// (1 - exp(-d / y)): what is near stays clear. Light added, not moved: the air's own in-scatter.
// The level is read through a cubic B-spline (Sigg, Hadwiger, "Fast Third-Order Texture Filtering",
// GPU Gems 2, ch. 20, 2005: four bilinear taps; _RLGlareWideSize its size in texels): read bilinear,
// a bright lamp in one or two of its texels (64 px at 4K) showed as a soft-edged square in the sky.
Shader "RealLight/Glare"
{
    Properties
    {
        _MainTex ("", 2D) = "black" {}
    }

    CGINCLUDE
    #include "UnityCG.cginc"

    sampler2D _MainTex;
    sampler2D _RLGlareLow;
    sampler2D _RLGlareWide;
    float4 _MainTex_TexelSize;
    float4 _RLGlareTexel;
    float4 _RLGlare;
    float4 _RLNightAir;
    float4 _RLGlareWideSize;
    // Stars and dirt (Lighting/LensPass.cs's camera work, 2026-11-06): the streaks (quarter size,
    // _RLStar: x their share, y the aperture blades, one line each, both ways) and the dirt on the
    // lens (_RLDirt, mean 1 over its texture, _RLDirtParams.x its share).
    sampler2D _RLGlareStreak;
    sampler2D _RLDirt;
    float4 _RLStar;
    float4 _RLDirtParams;
    UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);

    // The most a tap may carry: the levels are half floats (65504 the largest), and a level's taps
    // sum with weights of 1, so no sum overflows into an infinity.
    #define GLARE_MOST 30000.0

    // True when no channel is a NaN or an infinity (by the bits: the compiler may fold x == x away).
    bool Finite(float3 c)
    {
        return all((asuint(c) & 0x7F800000u) != 0x7F800000u);
    }

    // Every channel that is no number (NaN, infinity) made 0, by integer arithmetic on its bits. Unity 5.6's OpenGL
    // translation writes a select as mix(0, c, b), and a NaN times 0 is a NaN: a value going into a select must be a
    // number on BOTH sides. Not by a mask made from a comparison either: the compiler folds that back into a select
    // (2026-12-05); this mask it cannot (0x7F800000 - the exponent is 0 only for no number).
    float3 ZeroNonFinite(float3 c)
    {
        uint3 m = min(0x7F800000u - (asuint(c) & 0x7F800000u), 1u) * 0xFFFFFFFFu;
        return asfloat(asuint(c) & m);
    }

    // c where every channel is a number, else 0.
    float3 KeepFinite(float3 c)
    {
        return Finite(c) ? ZeroNonFinite(c) : float3(0.0, 0.0, 0.0);
    }

    float3 Tap(sampler2D t, float2 uv, float2 offset)
    {
        return tex2Dlod(t, float4(uv + offset * _RLGlareTexel.xy, 0.0, 0.0)).rgb;
    }

    // A tap of the picture going down: a NaN or an infinity from any shader gives nothing (else every
    // level down spreads it over a wider block, and the composite turns the block black), the rest
    // within 0..GLARE_MOST.
    float3 CleanTap(sampler2D t, float2 uv, float2 offset)
    {
        return clamp(KeepFinite(Tap(t, uv, offset)), 0.0, GLARE_MOST);
    }

    // The same for a value read from a level (the stars' lines and the composite's streak tap).
    float3 Clean(float3 c)
    {
        return clamp(KeepFinite(c), 0.0, GLARE_MOST);
    }

    // Jimenez's 13 taps: four 2 x 2 boxes round the centre and the inner box, weights summing to 1.
    float4 fragDown(v2f_img i) : SV_Target
    {
        float2 uv = i.uv;
        float3 a = CleanTap(_MainTex, uv, float2(-2.0, 2.0)), b = CleanTap(_MainTex, uv, float2(0.0, 2.0)), c = CleanTap(_MainTex, uv, float2(2.0, 2.0));
        float3 d = CleanTap(_MainTex, uv, float2(-2.0, 0.0)), e = CleanTap(_MainTex, uv, float2(0.0, 0.0)), f = CleanTap(_MainTex, uv, float2(2.0, 0.0));
        float3 g = CleanTap(_MainTex, uv, float2(-2.0, -2.0)), h = CleanTap(_MainTex, uv, float2(0.0, -2.0)), k = CleanTap(_MainTex, uv, float2(2.0, -2.0));
        float3 j = CleanTap(_MainTex, uv, float2(-1.0, 1.0)), l = CleanTap(_MainTex, uv, float2(1.0, 1.0));
        float3 m = CleanTap(_MainTex, uv, float2(-1.0, -1.0)), n = CleanTap(_MainTex, uv, float2(1.0, -1.0));
        float3 sum = e * 0.125 + (a + c + g + k) * 0.03125 + (b + d + f + h) * 0.0625 + (j + l + m + n) * 0.125;
        return float4(sum, 1.0);
    }

    // The level below over a 3 x 3 tent (1 2 1 / 2 4 2 / 1 2 1, sixteenths), mixed with this level.
    float4 fragUp(v2f_img i) : SV_Target
    {
        float2 uv = i.uv;
        float3 up = Tap(_RLGlareLow, uv, float2(0.0, 0.0)) * 4.0 +
                    (Tap(_RLGlareLow, uv, float2(-1.0, 0.0)) + Tap(_RLGlareLow, uv, float2(1.0, 0.0)) +
                     Tap(_RLGlareLow, uv, float2(0.0, -1.0)) + Tap(_RLGlareLow, uv, float2(0.0, 1.0))) * 2.0 +
                    Tap(_RLGlareLow, uv, float2(-1.0, -1.0)) + Tap(_RLGlareLow, uv, float2(1.0, -1.0)) +
                    Tap(_RLGlareLow, uv, float2(-1.0, 1.0)) + Tap(_RLGlareLow, uv, float2(1.0, 1.0));
        float3 here = tex2Dlod(_MainTex, float4(uv, 0.0, 0.0)).rgb;
        return float4(lerp(here, up / 16.0, _RLGlare.x), 1.0);
    }

    // The widest level at uv through the cubic B-spline: per axis the weights of the four texels round
    // it, (1-f)^3/6, (4 - 6f^2 + 3f^3)/6, (1 + 3f + 3f^2 - 3f^3)/6, f^3/6, as two bilinear taps each.
    float3 WideTap(float2 uv)
    {
        float2 size = max(_RLGlareWideSize.xy, 1.0);
        float2 p = uv * size - 0.5;
        float2 f = frac(p);
        float2 base = p - f;
        float2 f2 = f * f, f3 = f2 * f;
        float2 w0 = (1.0 - 3.0 * f + 3.0 * f2 - f3) / 6.0;
        float2 w1 = (4.0 - 6.0 * f2 + 3.0 * f3) / 6.0;
        float2 w2 = (1.0 + 3.0 * f + 3.0 * f2 - 3.0 * f3) / 6.0;
        float2 w3 = f3 / 6.0;
        float2 g0 = w0 + w1, g1 = w2 + w3;
        float2 t0 = (base - 0.5 + w1 / g0) / size;
        float2 t1 = (base + 1.5 + w3 / g1) / size;
        return (tex2Dlod(_RLGlareWide, float4(t0.x, t0.y, 0.0, 0.0)).rgb * g0.x +
                tex2Dlod(_RLGlareWide, float4(t1.x, t0.y, 0.0, 0.0)).rgb * g1.x) * g0.y +
               (tex2Dlod(_RLGlareWide, float4(t0.x, t1.y, 0.0, 0.0)).rgb * g0.x +
                tex2Dlod(_RLGlareWide, float4(t1.x, t1.y, 0.0, 0.0)).rgb * g1.x) * g1.y;
    }

    // A glare that is no number leaves the picture as it was (strength 0; colour 0, since NaN x 0 in
    // the blend is still NaN).
    // Premultiplied: picture x (1 - strength) + glare x strength + the night air.
    // Pass 3: the stars. The quarter-size level (up[1], itself a normalised spread) along one line
    // per aperture blade through the pixel, both ways, each line an exponential blur of 12 taps a side
    // (2.5 texels apart), each normalised, the lines averaged: a normalised blur again, the light kept.
    float4 fragStreak(v2f_img i) : SV_Target
    {
        int lines = (int)max(_RLStar.y, 2.0);
        float3 sum = float3(0.0, 0.0, 0.0);
        [loop]
        for (int k = 0; k < lines; k++)
        {
            float a = k * 3.14159265 / lines;
            float2 across = float2(cos(a), sin(a)) * 2.5 * _RLGlareTexel.xy;
            float3 acc = Clean(tex2D(_MainTex, i.uv).rgb);
            float total = 1.0;
            [loop]
            for (int t = 1; t <= 12; t++)
            {
                float w = exp(-t / 6.0);
                acc += (Clean(tex2D(_MainTex, i.uv + across * t).rgb) + Clean(tex2D(_MainTex, i.uv - across * t).rgb)) * w;
                total += 2.0 * w;
            }
            sum += acc / total;
        }
        return float4(sum / lines, 1.0);
    }

    float4 fragComposite(v2f_img i) : SV_Target
    {
        float3 glare = tex2Dlod(_MainTex, float4(i.uv, 0.0, 0.0)).rgb;
        // Stars and dirt: each a share of the glare by a mix that keeps the light (both normalised, or
        // the dirt's mean 1), and 0 share leaves the glare as it was.
        glare = lerp(glare, Clean(tex2D(_RLGlareStreak, i.uv).rgb), _RLStar.x);
        if (_RLDirtParams.x > 0.0)
            glare *= lerp(1.0, tex2Dlod(_RLDirt, float4(i.uv, 0.0, 0.0)).r, _RLDirtParams.x);
        float3 air = float3(0.0, 0.0, 0.0);
        UNITY_BRANCH
        if (_RLNightAir.x > 0.0)
        {
            float2 depthUv = i.uv;
            #if UNITY_UV_STARTS_AT_TOP
            if (_MainTex_TexelSize.y < 0.0)
                depthUv.y = 1.0 - depthUv.y;
            #endif
            float raw = SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(depthUv, 0.0, 0.0));
            float veil = Linear01Depth(raw) > 0.9999 ? 1.0 : 1.0 - exp(-LinearEyeDepth(raw) / max(_RLNightAir.y, 1.0));
            air = WideTap(i.uv) * (_RLNightAir.x * veil);
        }
        // Both numbers or nothing; each side of the select a number (see ZeroNonFinite: OpenGL).
        bool ok = Finite(glare) && Finite(air);
        return ok ? float4(ZeroNonFinite(glare) * _RLGlare.y + ZeroNonFinite(air), _RLGlare.y) : float4(0.0, 0.0, 0.0, 0.0);
    }
    ENDCG

    SubShader
    {
        ZTest Always ZWrite Off Cull Off

        // 0: down.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragDown
            #pragma target 3.5
            ENDCG
        }

        // 1: up.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragUp
            #pragma target 3.5
            ENDCG
        }

        // 2: onto the picture.
        Pass
        {
            Blend One OneMinusSrcAlpha
            ColorMask RGB

            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragComposite
            #pragma target 3.5
            ENDCG
        }

        // 3: the stars (quarter size).
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragStreak
            #pragma target 3.5
            ENDCG
        }
    }
}
