// Sunlit detail (Lighting/Sunlit.cs, SunlitLayer.cs): direct sun lands up to three stops over the shade beside it, where the
// picture's curve is nearly flat, so asphalt, plaster and white paint all came out as one cream. This takes part of the sun's
// lead over the shade back before the curve, pixel by pixel, and draws each sunlit surface's own detail stronger the flatter the
// curve is there. After the final pass, the materials and the bounce's history, before anything see-through is drawn: water, glass
// and smoke are not touched, and what is seen through them is the surface as it stands.
//
// The change is a factor on the picture, 2^F, F = h(x) x clamp(detail - base): x the stops the direct sun adds over all the rest of
// the light there. Where no direct sun lands x is 0 and the factor exactly 1: shade, cloud shadow and night keep every bit. Along
// the edge of a shadow the light's own rise is x and the most F takes is MOST of it (h' <= 1), so more sun is never darker.
//
// After local tone mapping by a base and a detail layer (Durand and Dorsey, "Fast Bilateral Filtering for the Display of
// High-Dynamic-Range Images", SIGGRAPH 2002), the base here being the light, which the renderer knows, not a blur of the picture.
Shader "RealLight/Sunlit"
{
    Properties
    {
        _MainTex ("", 2D) = "black" {}
    }

    CGINCLUDE
    #include "UnityCG.cginc"

    sampler2D _MainTex;             // the picture after the final pass
    sampler2D_float _CameraDepthTexture;
    sampler2D _CameraNormalsTexture;
    sampler2D _RLLightCopy;         // the light buffer as the lighting pass left it
    float _RLLightKept, _RLLightLdr, _RLNormalSnap;
    float4 _RLAmb[9];               // the ambient probe the surfaces get
    float4 _RLAureole, _RLAureoleDir, _RLWideSun;   // as RealLight/SunLight reads them

    float4 _RLSunlit;      // x: the strength (0 draws nothing), y: the base's share, z: the detail's gain, w: the detail's radius (share of the height)
    float4 _RLSunlitSun;   // rgb: the sun's light colour as the lighting pass has it, w: what its shadow lets through
    float4 _RLSunlitDir;   // xyz: toward the sun, w: the most of x the factor takes (Sunlit.Most)
    sampler2D _RLSunlitHalf;   // pass 0
    sampler2D _RLSunlitMap;    // pass 1
    float4 _RLSunlitColour;   // x: the colour's gain, y: the base's share where the curve is flat (_RLSunlit.y: where it is not), z: the relief's gain

    #define REC709 float3(0.2126, 0.7152, 0.0722)
    #define SH_LIGHT(c, n) (c[0].rgb + c[1].rgb * n.y + c[2].rgb * n.z + c[3].rgb * n.x + c[4].rgb * (n.x * n.y) + c[5].rgb * (n.y * n.z) + c[6].rgb * (3.0 * n.z * n.z - 1.0) + c[7].rgb * (n.x * n.z) + c[8].rgb * (n.x * n.x - n.y * n.y))

    struct v2f
    {
        float4 pos : SV_POSITION;
        float2 uv : TEXCOORD0;
    };

    struct light
    {
        float sun;       // the direct sun that lands there, its leak into the shadows not counted
        float rest;      // all the other light
        float seen;      // how much of the sun is let through, 0..1
        float most;      // the direct sun that would land there with nothing in its way
        float solid;     // how far the surface is one that shows light by scattering it: 0 metal and glass, 1 plaster
        float uprightUnknown; // unmarked facades can include panes with no roughness to identify them
        float thin;      // 1 on trees
        float beam;      // the sun on a surface square to it, its leak not counted
        float grain;     // how much of its detail is its own surface: masonry whole, smooth paint less (its detail is what it mirrors)
        float hue;       // how much of its colour is drawn fuller
        float3 tint;     // the light's colour over its luminance: what a white surface shows
        float depth;     // metres ahead; 0 on the sky
    };

    // Sunlit.Light: the light at a pixel, from the light buffer, less all that reaches a pixel in full shadow.
    light LightAt(float2 uv)
    {
        light l;
        float raw = tex2Dlod(_CameraDepthTexture, float4(uv, 0.0, 0.0)).r;
        float4 g = tex2Dlod(_CameraNormalsTexture, float4(uv, 0.0, 0.0));
        float3 n = g.rgb * 2.0 - 1.0;
        n = lerp(n, (abs(n) > 1.5 / 255.0) * n, _RLNormalSnap);
        n = normalize(n + float3(0.0, 1e-6, 0.0));

        float3 landed = tex2Dlod(_RLLightCopy, float4(uv, 0.0, 0.0)).rgb;
        landed = _RLLightLdr > 0.5 ? -log2(max(landed, 1e-30)) : landed;

        float facing = saturate(dot(n, _RLSunlitDir.xyz));
        float full = dot(_RLSunlitSun.rgb, REC709) * facing;
        float wide = saturate(_RLWideSun.x);
        float shadowed = full * lerp(saturate(_RLSunlitSun.w), 1.0, wide);
        float wrapped = saturate((dot(n, _RLAureoleDir.xyz) + _RLAureole.w) / (1.0 + max(_RLAureole.w, 0.0)));
        float round = dot(max(_RLAureole.rgb, 0.0), REC709) * wrapped * wrapped;
        l.beam = dot(_RLSunlitSun.rgb, REC709) * (1.0 - lerp(saturate(_RLSunlitSun.w), 1.0, wide));
        l.most = max(full - shadowed, 0.0);
        l.sun = clamp(dot(landed, REC709) - (shadowed + round) * 1.01 - 0.002, 0.0, l.most) * step(0.5, _RLLightKept);
        l.rest = max(dot(max(SH_LIGHT(_RLAmb, n), 0.0), REC709) + shadowed + round, 1e-3);
        // Of the sun and its aureole together: under one cloud every surface has the same share, whichever way it faces.
        l.seen = saturate(dot(landed, REC709) / max(full + round, 1e-3));
        float3 lit = max(SH_LIGHT(_RLAmb, n), 0.0) + max(_RLAureole.rgb, 0.0) * (wrapped * wrapped) + _RLSunlitSun.rgb * (facing * lerp(saturate(_RLSunlitSun.w), 1.0, max(wide, l.seen)));
        l.tint = max(lit, 1e-3) / max(dot(lit, REC709), 1e-3);

        // The material by pixel in the normals' alpha (Materials.ChannelRoughness): 1 nothing known, 0.5..1 a roughness and a kind, under 0.5 leaves.
        float k = 1.0 - g.a;
        float kind = floor(min(k, 0.4999) * 6.0);
        float own = 1.0 - 0.9 * saturate((k - kind / 6.0) / 0.16);
        float known = (g.a >= 0.5 && g.a < 0.998) ? 1.0 : 0.0;
        float scatters = smoothstep(0.2, 0.5, own) * (kind > 0.5 ? (kind > 1.5 ? 0.5 : 0.0) : 1.0);
        l.solid = lerp(1.0, scatters, known);
        l.uprightUnknown = step(0.998, g.a) * (1.0 - smoothstep(0.15, 0.55, abs(n.y)));
        l.thin = g.a < 0.5 ? 1.0 : 0.0;
        l.grain = lerp(1.0, lerp(0.5, 1.2, smoothstep(0.3, 0.9, own)), known);
        // Smooth paint is mostly its colour; leaves keep over half of it (their light and dark is left alone).
        l.hue = lerp(1.0, lerp(1.3, 1.0, smoothstep(0.3, 0.9, own)), known) * (1.0 - 0.4 * l.thin);
        l.depth = Linear01Depth(raw) < 0.9999 ? LinearEyeDepth(raw) : 0.0;
        return l;
    }

    // The normal as it is written, for the relief: no snapping, no light.
    float3 NormalAt(float2 uv)
    {
        return normalize(tex2Dlod(_CameraNormalsTexture, float4(uv, 0.0, 0.0)).rgb * 2.0 - 1.0 + float3(0.0, 1e-6, 0.0));
    }

    // No number made 0, by integer arithmetic (Materials.shader ZeroNonFinite: a select poisons OpenGL).
    float Finite(float x)
    {
        uint b = asuint(x);
        return asfloat(b & (min(0x7F800000u - (b & 0x7F800000u), 1u) * 0xFFFFFFFFu));
    }

    // What the surface would give in full sun, in stops: its colour and the shading of its normal (relief is detail too), and nothing of
    // how much sun lands on it now, so neither a shadow's edge nor a passing cloud is taken for detail.
    float Relative(float3 c, light l)
    {
        float whole = max(Finite(dot(max(c, 0.0), REC709)), 1e-4) * (l.rest + l.most) / (l.rest + l.sun);
        return log2(max(whole, 1e-5));
    }
    ENDCG

    SubShader
    {
        ZTest Always
        Cull Off
        ZWrite Off

        // 0: at half size, what each surface gives back (stops), the sun let through, the depth, how far it scatters.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.5

            float4 frag(v2f_img i) : SV_Target
            {
                light l = LightAt(i.uv);
                return float4(Relative(tex2Dlod(_MainTex, float4(i.uv, 0.0, 0.0)).rgb, l), l.seen, l.depth, l.solid * (1.0 - 0.75 * l.thin));
            }
            ENDCG
        }

        // 1: the factor.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.5

            static const float2 Ring[12] =
            {
                float2(0.8, 0.0), float2(0.4, 0.693), float2(-0.4, 0.693), float2(-0.8, 0.0), float2(-0.4, -0.693), float2(0.4, -0.693),
                float2(2.6, 1.5), float2(0.0, 3.0), float2(-2.6, 1.5), float2(-2.6, -1.5), float2(0.0, -3.0), float2(2.6, -1.5)
            };

            float4 frag(v2f_img i) : SV_Target
            {
                light l = LightAt(i.uv);
                float f = 0.0;
                float3 colour = float3(1.0, 1.0, 1.0);
                float3 c = max(tex2Dlod(_MainTex, float4(i.uv, 0.0, 0.0)).rgb, 0.0);
                UNITY_BRANCH
                if (l.sun > 0.0 && l.depth > 0.0)
                {
                    float x = log2(1.0 + l.sun / l.rest);
                    float h = x * x / (x + 0.3);

                    float lum = max(Finite(dot(c, REC709)), 1e-5);
                    float a = log2(lum / (l.rest + l.sun));
                    // A dark unmarked wall could be reflecting the sky. Ease the luminance change
                    // as apparent reflectance falls. Keep paint's luminance-neutral colour correction.
                    float diffuse = l.solid * (1.0 - 0.8 * l.uprightUnknown * (1.0 - smoothstep(-3.0, -1.5, a)));

                    // The surface round it: twelve looks, only those as near, as sunlit and about as pale.
                    float own = Relative(c, l);
                    float2 step2 = float2(_ScreenParams.y / _ScreenParams.x, 1.0) * _RLSunlit.w;
                    float sum = own, weight = 1.0;
                    for (int k = 0; k < 12; k++)
                    {
                        float4 s = tex2Dlod(_RLSunlitHalf, float4(i.uv + Ring[k] * step2, 0.0, 0.0));
                        float apart = (s.x - own) / 1.1;
                        float w = exp2(-apart * apart) * saturate(1.0 - abs(s.z - l.depth) / (0.02 * l.depth + 0.25)) * saturate(1.0 - 3.0 * abs(s.y - l.seen) / max(max(s.y, l.seen), 0.02));
                        // Not the sky, nor glass and metal: what they show is not theirs and does not follow the sun.
                        w = s.z > 0.0 ? w * s.w : 0.0;
                        sum += s.x * w;
                        weight += w;
                    }
                    float mean = sum / weight;
                    float detail = own - mean;
                    detail = detail / (1.0 + 0.7 * abs(detail));
                    // How flat the picture's curve is where this surface sits in full sun: the same however much of it lands now.
                    float level = mean;
                    float thick = 1.0 - 0.75 * l.thin;
                    float pale = smoothstep(-2.2, 1.2, level);
                    float flat = pale * thick;
                    float need = smoothstep(-0.8, 2.2, level) * thick;
                    // Sunlit.Base: less where the curve still climbs, more where it is flat; let go slowly over the four stops
                    // above what a white surface gives, so a highlight keeps its peak and its slopes stay smooth.
                    float surface = 1.0 - smoothstep(0.0, 4.0, a);
                    float base = lerp(_RLSunlit.y, _RLSunlitColour.y, flat) * surface;

                    // The relief: how much more or less of the sun the normal here turns to than the surface round it (six normals five
                    // pixels off on 1080 lines, a face past 45 degrees being another face). Paint has none; leaves turn every way and get none.
                    float3 here = NormalAt(i.uv), about = here;
                    for (int j = 0; j < 6; j++)
                    {
                        float3 near = NormalAt(i.uv + Ring[j] * step2 * 1.25);
                        about += near * smoothstep(0.7, 0.9, dot(near, here));
                    }
                    float2 turned = l.beam * saturate(float2(dot(here, _RLSunlitDir.xyz), dot(normalize(about), _RLSunlitDir.xyz)));
                    float relief = log2((l.rest + turned.x) / (l.rest + turned.y)) * (1.0 - l.thin) * surface;
                    relief = relief / (1.0 + 0.7 * abs(relief));

                    f = h * diffuse * clamp(_RLSunlit.x * (_RLSunlit.z * l.grain * need * detail + _RLSunlitColour.z * relief - base), -_RLSunlitDir.w, 0.6);

                    // The colour the surface gives the light (its own over a white's), drawn fuller where the curve pales it: a white
                    // stays the light's white.
                    float3 r = c / l.tint;
                    float m = max(dot(r, REC709), 1e-5);
                    float s = 1.0 + _RLSunlit.x * _RLSunlitColour.x * saturate(h) * pale * l.solid * surface * l.hue;
                    // Written so that s = 1 gives 1 to the bit.
                    colour = clamp(1.0 + (m - r) * (1.0 - s) / max(r, 1e-5), 0.4, 2.0);
                    float more = Finite(dot(c * (colour - 1.0), REC709));
                    colour *= 1.0 - more / max(lum + more, 1e-5);
                }
                return float4(clamp(exp2(f) * colour, 0.05, 4.0), 1.0);
            }
            ENDCG
        }

        // 2: the factor onto the picture.
        Pass
        {
            Blend DstColor Zero
            ColorMask RGB

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5

            v2f vert(float4 v : POSITION)
            {
                v2f o;
                o.pos = float4(v.xy, 0.5, 1.0);
                o.uv = v.xy * 0.5 + 0.5;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                return float4(tex2Dlod(_RLSunlitMap, float4(i.pos.xy / _ScreenParams.xy, 0.0, 0.0)).rgb, 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
