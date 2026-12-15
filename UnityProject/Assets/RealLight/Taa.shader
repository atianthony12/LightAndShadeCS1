// Real Light's anti-aliasing (RealLight/Lighting/TemporalAA.cs): temporal anti-aliasing, the one
// Render It! draws through Unity's Post-processing Stack v1 -- its TAA.shader / TAA.cginc
// (Unity-Technologies/PostProcessing, branch v1, MIT, (c) 2014-2017 Unity Technologies; adapted from
// Playdead's TAA, github.com/playdeadgames/temporal) with Common.cginc's few helpers inlined, one
// subshader at target 3.5, and the AABB clip written with one return (an early return blocks this
// project's bundle). Pass 0: the solver -- this frame un-jittered and sharpened, the history
// re-projected along the motion vectors (the nearest of five depths' vector), clipped to the
// neighbourhood's box and blended in, into two targets: the picture and the next history. Pass 1:
// the history started from this frame, its motion share cleared. Pass 2: the solver's picture
// sharpened (not the history) -- AMD's contrast adaptive sharpening, FidelityFX CAS 1.20190610
// (github.com/GPUOpen-Effects/FidelityFX-CAS, ffx_cas.h, MIT, (c) 2017-2019 Advanced Micro Devices,
// Inc.), its sharpen-only CasFilter ported as AMD ships it by default: the five-tap cross, the
// green channel's weight for all three, exact rcp and sqrt (CAS_GO_SLOWER's). Pass 3 (Real Light's
// own): the depth texture un-jittered for the see-through queue (TemporalAA.cs, DepthUnjitter) --
// the scene's depth drawn with the jitter, read where the un-jittered see-through draws read it
// (_RLDepthUnjitter.xy, uv), so a soft particle's fade compares like with like: raw depth is affine
// in the screen on a plane, so the four texels' bilinear is exact there; where they are not one
// surface (their eye depths more than 2% apart) the nearest of them. Passes 4 and 5: that copy into
// the depth buffer for the queue's depth test, and the camera's own depth back after it. Pass 6: the
// jittered depth copied (OpenGL). Passes 7-9 (2026-12-13, "SMAA + Temporal"): SMAA 1x on the frame before
// the solver -- Jimenez et al.'s SMAA 2.8 (Smaa.cginc, MIT) through SmaaUnity.cginc: the edges, the
// blending weights, the blend; the solver then takes SMAA's picture as its frame. And the solver's filter
// (_RLTaaFilters.x; 0 = PPv1's read, as before): the history read by Catmull-Rom from 5 bilinear taps
// (Jimenez 2016, Karis 2014) -- the box and the blend unchanged. Nothing that is not finite is kept.
Shader "RealLight/Taa"
{
    Properties
    {
        _MainTex ("", 2D) = "black" {}
    }

    CGINCLUDE
    #include "UnityCG.cginc"

    sampler2D _MainTex;
    float4 _MainTex_TexelSize;

    sampler2D _HistoryTex;
    sampler2D _CameraMotionVectorsTexture;
    sampler2D _CameraDepthTexture;
    float4 _CameraDepthTexture_TexelSize;

    // This frame's jitter in uv; sharpen (x); blending when still (x) and moving (y), the motion's
    // amplification (z).
    float2 _Jitter;
    float4 _RLDepthUnjitter; // xy: the shift in uv, zw: the picture's size (the depth texture's when Unity gives none)
    float4 _SharpenParameters;
    float4 _FinalBlendParameters;

    // The camera's own motion in place of Unity's vectors (TemporalAA.cs, OwnMotion): x 1 when on,
    // yz this render's projection _m00, _m11; _RLTaaOwnPrev.xy the last render's; _RLTaaReproject this
    // render's view space (x right, y up, z ahead) to the last render's. On while the camera is
    // DISABLED and rendered by hand (Dynamic Resolution, Lumina): Unity never moves such a camera's
    // previous matrices on, so its motion vectors stay stale (-0.6, -58.6 px of 320 x 180 with the
    // camera still: Editor/MotionVectorProbe.cs, play mode, 2026-12-03) and the history landed elsewhere.
    float4 _RLTaaOwn;
    float4 _RLTaaOwnPrev;
    float4x4 _RLTaaReproject;

    // The solver's filter (TaaEffect.Filters): x > 0.5 the history read by Catmull-Rom. 0: PPv1's bilinear read, bit
    // for bit. (A 3 x 3 Gaussian rebuild of the frame was tried too, 2026-12-13: softer when still at every width.)
    float4 _RLTaaFilters;

    struct Attributes
    {
        float4 vertex : POSITION;
        float4 texcoord : TEXCOORD0;
    };

    struct Varyings
    {
        float4 pos : SV_POSITION;
        float2 uv : TEXCOORD0;
    };

    struct VaryingsSolver
    {
        float4 vertex : SV_POSITION;
        float4 uv : TEXCOORD0; // xy: _MainTex's uv, zw: the history's
    };

    struct OutputSolver
    {
        float4 destination : SV_Target0;
        float4 history : SV_Target1;
    };

    float Max3(float3 x) { return max(x.x, max(x.y, x.z)); }

    // Into and out of a range where bright pixels weigh as dim ones (Karis), alpha kept.
    float4 FastToneMap(float4 c) { return float4(c.rgb / (Max3(c.rgb) + 1.0), c.a); }
    float4 FastToneUnmap(float4 c) { return float4(c.rgb / (1.0 - Max3(c.rgb)), c.a); }

    Varyings VertDefault(Attributes v)
    {
        Varyings o;
        o.pos = UnityObjectToClipPos(v.vertex);
        o.uv = v.texcoord.xy;
        return o;
    }

    VaryingsSolver VertSolver(Attributes input)
    {
        VaryingsSolver output;
        output.vertex = UnityObjectToClipPos(input.vertex);
        output.uv = input.texcoord.xyxy;
    #if UNITY_UV_STARTS_AT_TOP
        if (_MainTex_TexelSize.y < 0)
            output.uv.y = 1.0 - input.texcoord.y;
    #endif
        return output;
    }

    // The uv of the nearest of the pixel and its four diagonal neighbours (its motion vector is used:
    // edges keep the foreground's motion).
    float2 GetClosestFragment(float2 uv)
    {
        float2 k = _CameraDepthTexture_TexelSize.xy;
        float4 neighborhood = float4(
            SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv - k),
            SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv + float2(k.x, -k.y)),
            SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv + float2(-k.x, k.y)),
            SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv + k));

    #if defined(UNITY_REVERSED_Z)
        #define RL_COMPARE_DEPTH(a, b) step(b, a)
    #else
        #define RL_COMPARE_DEPTH(a, b) step(a, b)
    #endif

        float3 result = float3(0.0, 0.0, SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv));
        result = lerp(result, float3(-1.0, -1.0, neighborhood.x), RL_COMPARE_DEPTH(neighborhood.x, result.z));
        result = lerp(result, float3( 1.0, -1.0, neighborhood.y), RL_COMPARE_DEPTH(neighborhood.y, result.z));
        result = lerp(result, float3(-1.0,  1.0, neighborhood.z), RL_COMPARE_DEPTH(neighborhood.z, result.z));
        result = lerp(result, float3( 1.0,  1.0, neighborhood.w), RL_COMPARE_DEPTH(neighborhood.w, result.z));
        return uv + result.xy * k;
    }

    // The history clipped toward the box's centre where it lies outside it (Playdead's).
    float4 ClipToAABB(float4 color, float p, float3 minimum, float3 maximum)
    {
        float3 center = 0.5 * (maximum + minimum);
        float3 extents = 0.5 * (maximum - minimum);
        float4 offset = color - float4(center, p);
        float3 repeat = abs(offset.xyz / extents);
        float outside = max(repeat.x, max(repeat.y, repeat.z));
        return outside > 1.0 ? float4(center, p) + offset / max(outside, 1.0) : color;
    }

    // The camera's motion at this point (uv now - uv in the last render), from its depth and the two
    // renders' cameras: what Unity's vectors hold for still surfaces. (Moving things ride along as
    // still ones; the neighbourhood's box clips what they leave behind.)
    float2 OwnMotion(float2 uv)
    {
        float depth = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv));
        float3 v = float3((uv * 2.0 - 1.0) / _RLTaaOwn.yz * depth, depth);
        float3 pv = mul(_RLTaaReproject, float4(v, 1.0)).xyz;
        float2 uvp = _RLTaaOwnPrev.xy * pv.xy / max(pv.z, 1e-4) * 0.5 + 0.5;
        return uv - uvp;
    }

    // A value that is not finite read as 0, by its bits (the integer mask: OpenGL's mix() keeps a NaN through a select).
    float4 TaaFinite(float4 v)
    {
        uint4 bits = asuint(v);
        uint4 keep = min(0x7F800000u - (bits & 0x7F800000u), 1u) * 0xFFFFFFFFu;
        return asfloat(bits & keep);
    }

    float4 HistoryTap(float2 uv)
    {
        float2 k = _MainTex_TexelSize.xy;
        return TaaFinite(tex2Dlod(_HistoryTex, float4(clamp(uv, 0.5 * k, 1.0 - 0.5 * k), 0.0, 0.0)));
    }

    // The history at uv by Catmull-Rom: its 4 x 4 texels as 5 bilinear taps (the corners' small weights left out, the sum
    // renormalised). Bilinear re-blurs the history every frame the camera moves; still, both read the texel itself.
    // Catmull-Rom overshoots: nothing below 0 kept (the box clip then holds it to this frame's neighbourhood).
    float4 HistoryCatmullRom(float2 uv)
    {
        float2 size = _MainTex_TexelSize.zw;
        float2 k = _MainTex_TexelSize.xy;
        float2 pos = uv * size;
        float2 t1 = floor(pos - 0.5) + 0.5;
        float2 f = pos - t1;
        float2 w0 = f * (-0.5 + f * (1.0 - 0.5 * f));
        float2 w1 = 1.0 + f * f * (-2.5 + 1.5 * f);
        float2 w2 = f * (0.5 + f * (2.0 - 1.5 * f));
        float2 w3 = f * f * (-0.5 + 0.5 * f);
        float2 w12 = w1 + w2;
        float2 t0 = (t1 - 1.0) * k;
        float2 t3 = (t1 + 2.0) * k;
        float2 t12 = (t1 + w2 / max(w12, 1e-6)) * k;

        float a = w12.x * w0.y, b = w0.x * w12.y, c = w12.x * w12.y, d = w3.x * w12.y, e = w12.x * w3.y;
        float4 sum = HistoryTap(float2(t12.x, t0.y)) * a
                   + HistoryTap(float2(t0.x, t12.y)) * b
                   + HistoryTap(t12) * c
                   + HistoryTap(float2(t3.x, t12.y)) * d
                   + HistoryTap(float2(t12.x, t3.y)) * e;
        float4 h = sum / max(a + b + c + d + e, 1e-6);
        return float4(max(h.rgb, 0.0), saturate(h.a));
    }

    OutputSolver FragSolver(VaryingsSolver input)
    {
        // (w: the bench's check without the motion vectors.)
        float2 closest = GetClosestFragment(input.uv.zw);
        float2 unity = tex2D(_CameraMotionVectorsTexture, closest).xy;
        float2 motion = (_RLTaaOwn.x > 0.5 ? OwnMotion(closest) : unity) * (1.0 - _FinalBlendParameters.w);

        float2 k = _MainTex_TexelSize.xy;
        float2 uv = input.uv.xy;
    #if UNITY_UV_STARTS_AT_TOP
        uv -= _MainTex_TexelSize.y < 0 ? _Jitter * float2(1.0, -1.0) : _Jitter;
    #else
        uv -= _Jitter;
    #endif

        float4 color = tex2D(_MainTex, uv);
        float4 topLeft = tex2D(_MainTex, uv - k * 0.5);
        float4 bottomRight = tex2D(_MainTex, uv + k * 0.5);
        float4 corners = 4.0 * (topLeft + bottomRight) - 2.0 * color;

        // Sharpen.
        color += (color - (corners * 0.166667)) * 2.718282 * _SharpenParameters.x;
        color = max(0.0, color);

        float4 average = FastToneMap((corners + color) * 0.142857);
        topLeft = FastToneMap(topLeft);
        bottomRight = FastToneMap(bottomRight);
        color = FastToneMap(color);

        float4 history = tex2D(_HistoryTex, input.uv.zw - motion);
        UNITY_BRANCH
        if (_RLTaaFilters.x > 0.5)
            history = HistoryCatmullRom(input.uv.zw - motion);

        float2 luma = float2(Luminance(average.rgb), Luminance(color.rgb));
        float nudge = 4.0 * abs(luma.x - luma.y);
        float4 minimum = min(bottomRight, topLeft) - nudge;
        float4 maximum = max(topLeft, bottomRight) + nudge;

        history = FastToneMap(history);

        history = ClipToAABB(history, history.a, minimum.xyz, maximum.xyz);

        // The pixel's motion, kept in the history's alpha.
        color.a = saturate(smoothstep(0.002 * _MainTex_TexelSize.z, 0.0035 * _MainTex_TexelSize.z, length(motion)));

        float weight = clamp(lerp(_FinalBlendParameters.x, _FinalBlendParameters.y, length(motion) * _FinalBlendParameters.z),
                             _FinalBlendParameters.y, _FinalBlendParameters.x);
        color = FastToneUnmap(lerp(color, history, weight));
        // Nothing that is not finite goes out or back into the history (a NaN from anywhere in the game stayed in it for
        // good before 0.1.3, and Catmull-Rom's wider reads would spread it); the identity on every finite value.
        color = TaaFinite(color);

        OutputSolver output;
        output.destination = color;
        color.a *= 0.85;
        output.history = color;
        return output;
    }

    float4 FragAlphaClear(Varyings input) : SV_Target
    {
        return float4(tex2D(_MainTex, input.uv).rgb, 0.0);
    }

    // CAS's negative lobe at full sharpening: -1/8 (AMD's sharpness 0, its default) to -1/5 (1).
    float _RLSharpenPeak;

    float4 Tap(float2 uv)
    {
        float2 inset = 0.5 * _MainTex_TexelSize.xy;
        return tex2Dlod(_MainTex, float4(clamp(uv, inset, 1.0 - inset), 0.0, 0.0));
    }

    // CAS (AMD's CasFilter, no scaling): the cross's soft minimum distance to the signal's limits
    // (0 and 1: it wants a picture after tonemapping) over its maximum, shaped by a square root,
    // sets the negative lobe; the cross is weighed by it, the centre by 1. Where CAS sharpens
    // nothing (its amount 0: also wherever the cross passes 1) the pixel is left as it was, not
    // clamped to 1; alpha is kept. Each channel is held to 0..max(1, its own value), not 0..1: CAS's
    // amount is read on green alone, so a channel over 1 beside a green under it (the sky round a
    // low sun: red 1.3, green 0.99) was clipped to 1 where it sharpened and kept whole where green
    // reached 1 -- a hard step in red along that contour (2026-11-15: an arc round the setting sun).
    // Within 0..1 this is exactly the clamp it was.
    float4 FragSharpen(Varyings input) : SV_Target
    {
        float2 k = _MainTex_TexelSize.xy;
        float4 e = Tap(input.uv);
        float3 b = Tap(input.uv + float2(0.0, -k.y)).rgb;
        float3 d = Tap(input.uv + float2(-k.x, 0.0)).rgb;
        float3 f = Tap(input.uv + float2(k.x, 0.0)).rgb;
        float3 h = Tap(input.uv + float2(0.0, k.y)).rgb;

        float mn = min(min(min(d.g, e.g), f.g), min(b.g, h.g));
        float mx = max(max(max(d.g, e.g), f.g), max(b.g, h.g));
        float amp = sqrt(saturate(min(mn, 1.0 - mx) / max(mx, 1e-6)));
        float w = amp * _RLSharpenPeak;
        float3 c = clamp(((b + d + f + h) * w + e.rgb) / (1.0 + 4.0 * w), 0.0, max(e.rgb, 1.0));
        return float4(amp > 0.0 ? c : e.rgb, e.a);
    }

    // The raw depth at uv + the shift: bilinear over the four texels round it, or the nearest of them
    // across an edge.
    float4 FragUnjitterDepth(Varyings i) : SV_Target
    {
        // The depth texture's own size (Unity's), else the picture's.
        float2 size = max(_CameraDepthTexture_TexelSize.z > 0.0 ? _CameraDepthTexture_TexelSize.zw : _RLDepthUnjitter.zw, 1.0);
        float2 t = (i.uv + _RLDepthUnjitter.xy) * size - 0.5;
        float2 f = frac(t);
        float2 base = (t - f + 0.5) / size;
        float2 k = 1.0 / size;
        float d00 = tex2Dlod(_CameraDepthTexture, float4(base, 0.0, 0.0)).r;
        float d10 = tex2Dlod(_CameraDepthTexture, float4(base + float2(k.x, 0.0), 0.0, 0.0)).r;
        float d01 = tex2Dlod(_CameraDepthTexture, float4(base + float2(0.0, k.y), 0.0, 0.0)).r;
        float d11 = tex2Dlod(_CameraDepthTexture, float4(base + k, 0.0, 0.0)).r;
        float e00 = LinearEyeDepth(d00), e10 = LinearEyeDepth(d10), e01 = LinearEyeDepth(d01), e11 = LinearEyeDepth(d11);
        float near = min(min(e00, e10), min(e01, e11)), far = max(max(e00, e10), max(e01, e11));
        float smooth = lerp(lerp(d00, d10, f.x), lerp(d01, d11, f.x), f.y);
        float2 r = step(0.5, f);
        float nearest = lerp(lerp(d00, d10, r.x), lerp(d01, d11, r.x), r.y);
        return float4(far - near <= 0.02 * near ? smooth : nearest, 0.0, 0.0, 0.0);
    }

    // Passes 4 and 5: a depth texture into the depth buffer bound, pixel for pixel (a quad given in
    // clip space; the pixel's own centre read, which needs no flip: the texture and the target were
    // both drawn the same way up). 4: the un-jittered copy (pass 3's), before the see-through queue;
    // 5: the camera's own depth texture, the jittered depth back after it.
    sampler2D _RLDepthUnjittered;

    struct VaryingsClip
    {
        float4 pos : SV_POSITION;
    };

    struct DepthOut
    {
        float4 color : SV_Target;
        float depth : SV_Depth;
    };

    VaryingsClip VertClip(Attributes v)
    {
        VaryingsClip o;
        o.pos = float4(v.vertex.xy, 0.5, 1.0);
        return o;
    }

    DepthOut DepthFrom(sampler2D source, float4 pos)
    {
        DepthOut o;
        o.color = 0.0;
        o.depth = tex2Dlod(source, float4(pos.xy / max(_RLDepthUnjitter.zw, 1.0), 0.0, 0.0)).r;
        return o;
    }

    DepthOut FragWriteUnjittered(VaryingsClip i)
    {
        return DepthFrom(_RLDepthUnjittered, i.pos);
    }

    DepthOut FragWriteJittered(VaryingsClip i)
    {
        return DepthFrom(_CameraDepthTexture, i.pos);
    }

    // Pass 6: the camera's own (jittered) depth texture copied as it is, read as pass 3 reads it, into
    // a texture of Real Light's that is bound back as _CameraDepthTexture after the see-through queue.
    // Needed where BuiltinRenderTextureType.Depth does not name the camera's depth texture again
    // (OpenGL Core, 2026-12-05: the depth read after the queue 250..1200 x off; Direct3D 11 is fine).
    float4 FragCopyDepth(Varyings i) : SV_Target
    {
        return float4(tex2Dlod(_CameraDepthTexture, float4(i.uv, 0.0, 0.0)).r, 0.0, 0.0, 0.0);
    }
    ENDCG

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        // 0: the solver.
        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex VertSolver
            #pragma fragment FragSolver
            ENDCG
        }

        // 1: the history started from this frame.
        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex VertDefault
            #pragma fragment FragAlphaClear
            ENDCG
        }

        // 2: the picture sharpened (CAS).
        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex VertDefault
            #pragma fragment FragSharpen
            ENDCG
        }

        // 3: the depth texture un-jittered for the see-through queue.
        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex VertDefault
            #pragma fragment FragUnjitterDepth
            ENDCG
        }

        // 4: the un-jittered depth into the depth buffer, for the see-through queue's depth test.
        Pass
        {
            ZWrite On ColorMask 0

            CGPROGRAM
            #pragma target 3.5
            #pragma vertex VertClip
            #pragma fragment FragWriteUnjittered
            ENDCG
        }

        // 5: the camera's own (jittered) depth back into the depth buffer after the queue.
        Pass
        {
            ZWrite On ColorMask 0

            CGPROGRAM
            #pragma target 3.5
            #pragma vertex VertClip
            #pragma fragment FragWriteJittered
            ENDCG
        }

        // 6: the camera's own depth texture copied, to bind back after the queue (see FragCopyDepth).
        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex VertDefault
            #pragma fragment FragCopyDepth
            ENDCG
        }

        // 7: SMAA's edges (SmaaUnity.cginc).
        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex VertSmaaEdges
            #pragma fragment FragSmaaEdges
            #include "SmaaUnity.cginc"
            ENDCG
        }

        // 8: SMAA's blending weights.
        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex VertSmaaWeights
            #pragma fragment FragSmaaWeights
            #include "SmaaUnity.cginc"
            ENDCG
        }

        // 9: SMAA's blend of the frame.
        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex VertSmaaBlend
            #pragma fragment FragSmaaBlend
            #include "SmaaUnity.cginc"
            ENDCG
        }
    }
}
