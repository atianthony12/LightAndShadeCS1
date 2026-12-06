// Real Light's camera work (RealLight/Lighting/LensPass.cs, RealLight/Lighting/LensEffect.cs): the
// physical camera's effects, as UE5 and HDRP do them, from published techniques only (credited in
// README.md and THIRD-PARTY-NOTICES.md). Every pass is one job; the C# decides which run.
//
// Exposure (BeforeImageEffects, scene-linear): the picture's geometric mean luminance (a 2 x 2
// average chain down to one texel of log2 luminance, as UE's average-luminance eye adaptation and
// Lottes, "Advanced Techniques and Optimization of HDR Color Pipelines", GDC 2016), eased into a
// state texel with a speed for the picture getting brighter and one for darker, limited in stops;
// the scene x 2^(compensation + state). Passes 0-6.
//
// Depth of field (BeforeImageEffects): the thin lens's circle of confusion (Potmesil and Chakravarty,
// "A Lens and Aperture Camera Model for Synthetic Image Generation", SIGGRAPH 1981), per pixel as a
// signed radius in the alpha (pass 7). Pass 8 gathers at half size over a golden-angle disc of 32
// taps, stretched onto the stop's polygon (N aperture blades), each tap counted where its own circle
// reaches the centre: scatter as gather, near and far apart (McIntosh, Riecken, Sheffer, "Scatter as a
// Gather", 2011; Jimenez, "Next Generation Post Processing in Call of Duty: Advanced Warfare",
// SIGGRAPH 2014, the base). A bright tap weighs by its light, so the bright spots stay bright as
// discs. Pass 9 puts the sharp picture back where it is in focus.
//
// Motion blur (BeforeImageEffects): each pixel's velocity from its depth and the camera's previous
// view-projection (McGuire, Hennessy, Bukowski, Osman, "A Reconstruction Filter for Plausible Motion
// Blur", I3D 2012: the velocity over the shutter, reconstructed per pixel; the paper's tile maximum is
// left out). Pass 10: 16 taps along the segment, the start turned per pixel and frame (interleaved
// gradient noise, Jimenez 2014). A still camera's velocity is exactly 0. Moving things have no
// motion vectors in this game: they blur with the camera only.
//
// The lens (after TAA, before the tone; RealLight/Lighting/LensEffect.cs): flare ghosts and a halo
// from the picture's bright parts at quarter size (Chapman, "Pseudo lens flare", 2013; UE's
// image-based lens flare: passes 11 and 12), then one pass (13): the panini projection (Sharpless,
// "Panini projection", 2010, as UE and HDRP ship it: d = 0 is the rectilinear picture, the horizontal
// edge fitted to the picture's), Brown-Conrady radial distortion (Brown 1966), chromatic aberration
// (five radial taps weighted by three bands), the natural vignette (cos^4 of the field angle, exact
// for a rectilinear lens), the flare added.
//
// Passes (one per subshader pass; ShaderCheck counts them):
//  0 log2 luminance (half size)      7 circle of confusion (full size, signed radius in alpha)
//  1 2 x 2 average                   8 depth of field gather (half size)
//  2 exposure target and ease        9 depth of field composite
//  3 centre depth (1 texel)         10 motion blur
//  4 focus ease (1 texel)           11 flare: the bright parts (quarter size)
//  5 copy (1 texel)                 12 flare: ghosts and halo (quarter size)
//  6 exposure applied               13 the lens
//
// Globals: _RLLensTexel (1 / the source's size, set before each pass), _RLAdapt (x aim EV, y limit,
// z speed up, w speed down; pass 4 uses w as its factor), _RLExposure (x compensation EV, y adaptation
// on, z the whole exposure on: Air reads it too), _RLExposureState / _RLFocusState (1 texel),
// _RLDof (x focal length m, y f-number, z sensor height m, w lens scale), _RLDofFocus (x focus m,
// y autofocus on, z picture height px, w cap px), _RLDofShape (x blades, y turn in radians),
// _RLMotion (x shutter as a share of a frame, y cap px, z on), _RLPrevVP / _RLCurVP (the camera's
// view-projection, previous and now, un-jittered), _RLLens (x vignette, y chromatic aberration,
// z flare, w unused), _RLLens2 (x k1, y k2, z panini d, w tan of the horizontal half field),
// _RLLens3 (x tan of the vertical half field), _RLCamToWorld (the camera's pose, for the motion's world point),
// _RLFlareBright (the bright parts, quarter size, for the ghosts).
Shader "RealLight/Lens"
{
    Properties
    {
        _MainTex ("", 2D) = "black" {}
    }

    CGINCLUDE
    #include "UnityCG.cginc"

    sampler2D _MainTex;
    sampler2D _RLExposureState;
    sampler2D _RLFocusState;
    sampler2D _RLCoc;
    sampler2D _RLBlur;
    sampler2D _RLFlare;
    sampler2D _RLFlareBright;
    UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
    float4 _MainTex_TexelSize;
    float4 _RLLensTexel;
    float4 _RLAdapt;
    float4 _RLFocusEase;
    float4 _RLExposure;
    float4 _RLDof;
    float4 _RLDofFocus;
    float4 _RLDofShape;
    float4 _RLMotion;
    float4x4 _RLPrevVP;
    float4x4 _RLCurVP;
    float4x4 _RLCamToWorld;
    float4 _RLLens;
    float4 _RLLens2;
    float4 _RLLens3;

    // The most a tap may carry (the levels are half floats).
    #define LENS_MOST 30000.0
    #define DOF_TAPS 32
    #define MOTION_TAPS 16
    #define LENS_PI 3.14159265

    float Lum(float3 c)
    {
        return dot(c, float3(0.2126, 0.7152, 0.0722));
    }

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

    float3 Clean(float3 c)
    {
        return clamp(KeepFinite(c), 0.0, LENS_MOST);
    }

    // The uv kept inside the picture by a texel (taps off the edge read the edge, not a wrap).
    float2 Inside(float2 uv)
    {
        return clamp(uv, _MainTex_TexelSize.xy * 0.5, 1.0 - _MainTex_TexelSize.xy * 0.5);
    }

    float2 DepthUv(float2 uv)
    {
        #if UNITY_UV_STARTS_AT_TOP
        if (_MainTex_TexelSize.y < 0.0)
            uv.y = 1.0 - uv.y;
        #endif
        return uv;
    }

    // Interleaved gradient noise (Jimenez 2014): the motion taps' start, per pixel and frame.
    float IGN(float2 p)
    {
        return frac(52.9829189 * frac(dot(p, float2(0.06711056, 0.00583715))));
    }

    // The exposure multiplier: 2^(compensation + the adapted state when adaptation is on).
    float ExposureMul()
    {
        float state = tex2Dlod(_RLExposureState, float4(0.5, 0.5, 0.0, 0.0)).r;
        return exp2(_RLExposure.x + _RLExposure.y * state);
    }

    // Pass 0: the luminance's log2 at half size (a NaN or an infinity counts as black).
    float4 fragLogLum(v2f_img i) : SV_Target
    {
        float3 c = Clean(tex2D(_MainTex, i.uv).rgb);
        return float4(log2(max(Lum(c), 1e-4)), 0.0, 0.0, 1.0);
    }

    // Pass 1: the mean of a 2 x 2 block (the texel size is the source's).
    float4 fragAverage(v2f_img i) : SV_Target
    {
        float2 k = _RLLensTexel.xy * 0.5;
        float s = tex2D(_MainTex, i.uv + float2(-k.x, -k.y)).r + tex2D(_MainTex, i.uv + float2(k.x, -k.y)).r +
                  tex2D(_MainTex, i.uv + float2(-k.x, k.y)).r + tex2D(_MainTex, i.uv + float2(k.x, k.y)).r;
        return float4(s * 0.25, 0.0, 0.0, 1.0);
    }

    // Pass 2: the exposure's target (the aim less the picture's mean log2, limited) eased from the
    // state; the speed for the picture getting brighter (target below the state) is _RLAdapt.z.
    float4 fragExposure(v2f_img i) : SV_Target
    {
        float mean = tex2D(_MainTex, float2(0.5, 0.5)).r;
        float prev = tex2D(_RLExposureState, float2(0.5, 0.5)).r;
        float target = clamp(_RLAdapt.x - mean, -_RLAdapt.y, _RLAdapt.y);
        float k = target < prev ? _RLAdapt.z : _RLAdapt.w;
        return float4(prev + (target - prev) * k, 0.0, 0.0, 1.0);
    }

    // Pass 3: the eye depth at the centre of the picture (metres; the sky a far value).
    float4 fragCentreDepth(v2f_img i) : SV_Target
    {
        float raw = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, float2(0.5, 0.5));
        return float4(clamp(LinearEyeDepth(raw), 0.5, 5000.0), 0.0, 0.0, 1.0);
    }

    // Pass 4: the focus eased toward this frame's centre depth by the factor _RLFocusEase.x.
    float4 fragFocusEase(v2f_img i) : SV_Target
    {
        float target = tex2D(_MainTex, float2(0.5, 0.5)).r;
        float prev = tex2D(_RLFocusState, float2(0.5, 0.5)).r;
        return float4(prev + (target - prev) * _RLFocusEase.x, 0.0, 0.0, 1.0);
    }

    // Pass 5: a texel copied (the states are written from temporaries).
    float4 fragCopy(v2f_img i) : SV_Target
    {
        return float4(tex2D(_MainTex, float2(0.5, 0.5)).r, 0.0, 0.0, 1.0);
    }

    // Pass 6: the scene x the exposure multiplier, alpha kept.
    float4 fragApply(v2f_img i) : SV_Target
    {
        float4 c = tex2D(_MainTex, i.uv);
        return float4(c.rgb * ExposureMul(), c.a);
    }

    // The focus distance (metres): the set one, or the centre's when autofocus is on.
    float FocusDistance()
    {
        float centre = tex2Dlod(_RLFocusState, float4(0.5, 0.5, 0.0, 0.0)).r;
        return lerp(_RLDofFocus.x, centre, _RLDofFocus.y);
    }

    // Pass 7: the scene, and in its alpha the signed circle of confusion's radius in pixels (negative
    // in front of the focus, positive behind). Thin lens: the diameter on the sensor is
    // c = f^2 |d - S| / (N (S - f) d) (aperture f/N), scaled to pixels by the picture's height over the
    // sensor's and the lens scale; the radius is half of it.
    float4 fragCoc(v2f_img i) : SV_Target
    {
        float2 uv = DepthUv(i.uv);
        float raw = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv);
        float d = max(LinearEyeDepth(raw), 1e-3);
        float s = max(FocusDistance(), 1e-3);
        float f = _RLDof.x, n = _RLDof.y, h = _RLDof.z;
        float c = f * f * abs(d - s) / (n * max(s - f, 1e-4) * d);
        float radius = min(0.5 * c / max(h, 1e-6) * _RLDofFocus.z * _RLDof.w, _RLDofFocus.w);
        float side = d < s ? -1.0 : 1.0;
        float4 scene = tex2D(_MainTex, i.uv);
        return float4(Clean(scene.rgb), side * radius);
    }

    // The stop's radius scale in direction a: a regular polygon of the blades' count, its corners
    // turned by the rotation, the disc stretched onto it radially. 1 for a round stop (blades < 3).
    float PolygonScale(float a)
    {
        float blades = _RLDofShape.x;
        float sector = 2.0 * LENS_PI / max(blades, 3.0);
        float m = a - sector * floor(a / sector) - 0.5 * sector;
        return lerp(1.0, cos(0.5 * sector) / cos(m), step(3.0, blades));
    }

    // Pass 8: the gather at half size. A golden-angle disc of taps, stretched onto the polygon, each
    // counted where its own circle reaches the centre; weights 1 + its light: the bright spots.
    float4 fragDofGather(v2f_img i) : SV_Target
    {
        float4 centre = tex2D(_RLCoc, i.uv);
        float radius = abs(centre.a);
        float weight = 1.0 + Lum(centre.rgb);
        float3 sum = centre.rgb * weight;
        [loop]
        for (int t = 0; t < DOF_TAPS; t++)
        {
            float r = sqrt((t + 0.5) / DOF_TAPS);
            float a = t * 2.39996323 + _RLDofShape.y;
            float2 offset = float2(cos(a), sin(a)) * r * PolygonScale(a) * radius;
            float reach = length(offset);
            float4 tap = tex2D(_RLCoc, Inside(i.uv + offset * _RLLensTexel.xy));
            float3 c = Clean(tap.rgb);
            float covers = step(reach - 0.5, abs(tap.a));
            float w = covers * (1.0 + Lum(c));
            sum += c * w;
            weight += w;
        }
        return float4(sum / max(weight, 1e-6), centre.a);
    }

    // Pass 9: the sharp picture where it is in focus, the gather where it is not.
    float4 fragDofComposite(v2f_img i) : SV_Target
    {
        float4 c = tex2D(_RLCoc, i.uv);
        float3 blur = tex2D(_RLBlur, i.uv).rgb;
        float share = smoothstep(0.5, 1.5, abs(c.a));
        return float4(lerp(c.rgb, blur, share), 1.0);
    }

    // The world point of a pixel at its raw depth: the camera's own inverse projection and
    // camera-to-world (as rendered, jitter included, so the depth and the point agree).
    // Built from the eye depth and the camera's own field (_RLLens2.w, _RLLens3.x: the tan of the half field), and
    // the camera's pose (_RLCamToWorld, set by LensCamera), not Unity's inverse projection: the same as the
    // velocity's matrices, so the two agree with each other whatever the target.
    float3 WorldAt(float2 uv, float raw)
    {
        float e = LinearEyeDepth(raw);
        // Camera.cameraToWorldMatrix looks down -z (unity_CameraToWorld does not).
        float3 view = float3((uv.x * 2.0 - 1.0) * _RLLens2.w * e, (uv.y * 2.0 - 1.0) * _RLLens3.x * e, -e);
        return mul(_RLCamToWorld, float4(view, 1.0)).xyz;
    }

    // The uv a world point lands on under a view-projection (the same convention in both matrices,
    // so their difference is the camera's motion; the sign of y is the convention's, and symmetric
    // taps do not care).
    float2 UvOf(float4x4 vp, float3 w)
    {
        float ydir = 1.0;
        #if UNITY_UV_STARTS_AT_TOP
        ydir = -1.0;
        #endif
        float4 p = mul(vp, float4(w, 1.0));
        float2 ndc = p.xy / p.w;
        return float2(ndc.x * 0.5 + 0.5, (ndc.y * ydir) * 0.5 + 0.5);
    }

    // Pass 10: the blur along the pixel's velocity (the camera's motion only), 16 taps across the
    // shutter. Sky: no velocity.
    float4 fragMotion(v2f_img i) : SV_Target
    {
        float4 c = tex2D(_MainTex, i.uv);
        float2 uv = DepthUv(i.uv);
        float raw = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv);
        bool sky = Linear01Depth(raw) > 0.9999;
        float3 w = WorldAt(uv, raw);
        float2 velocity = UvOf(_RLCurVP, w) - UvOf(_RLPrevVP, w);
        velocity = (sky ? float2(0.0, 0.0) : velocity) * _RLMotion.x;
        float lengthPx = length(velocity / max(_MainTex_TexelSize.xy, 1e-6));
        velocity *= min(1.0, _RLMotion.y / max(lengthPx, 1e-6));
        float start = IGN(i.pos.xy);
        float3 sum = float3(0.0, 0.0, 0.0);
        [loop]
        for (int t = 0; t < MOTION_TAPS; t++)
        {
            float s = (t + start) / MOTION_TAPS - 0.5;
            sum += Clean(tex2D(_MainTex, Inside(i.uv + velocity * s)).rgb);
        }
        float3 blurred = sum / MOTION_TAPS;
        return float4(lerp(c.rgb, blurred, _RLMotion.z), c.a);
    }

    // Pass 11: the picture's light above 1 (a soft knee of a tenth), at quarter size from four taps.
    float4 fragFlareBright(v2f_img i) : SV_Target
    {
        float2 k = _RLLensTexel.xy * 0.5;
        float3 s = Clean(tex2D(_MainTex, i.uv + float2(-k.x, -k.y)).rgb) + Clean(tex2D(_MainTex, i.uv + float2(k.x, -k.y)).rgb) +
                   Clean(tex2D(_MainTex, i.uv + float2(-k.x, k.y)).rgb) + Clean(tex2D(_MainTex, i.uv + float2(k.x, k.y)).rgb);
        s *= 0.25;
        float knee = smoothstep(0.9, 1.0, Lum(s));
        return float4(s * knee, 1.0);
    }

    // The bright parts at a point given in normalised screen coordinates (-1..1, the centre 0), zero
    // off the picture.
    float3 BrightAt(float2 pn)
    {
        float2 uv = pn * 0.5 + 0.5;
        float inside = step(0.0, uv.x) * step(uv.x, 1.0) * step(0.0, uv.y) * step(uv.y, 1.0);
        return tex2D(_RLFlareBright, Inside(uv)).rgb * inside;
    }

    // Pass 12: ghosts (the picture point-mirrored through the centre at four scales, each tinted,
    // fading toward the edge) and a halo: the light on a ring of radius 0.62 in the pixel's direction,
    // a band round it.
    float4 fragFlareGhosts(v2f_img i) : SV_Target
    {
        float2 pn = i.uv * 2.0 - 1.0;
        float aspect = _RLLens2.w / max(_RLLens3.x, 1e-6);
        float2 pa = float2(pn.x * aspect, pn.y);
        float edge = 1.0 - smoothstep(0.55, 1.0, length(pa));

        float3 ghosts = BrightAt(pn / -0.45) * float3(1.0, 0.7, 0.45) +
                        BrightAt(pn / -0.8) * float3(0.6, 0.85, 1.0) * 0.75 +
                        BrightAt(pn / -1.25) * float3(0.9, 1.0, 0.6) * 0.55 +
                        BrightAt(pn / -1.9) * float3(0.5, 0.7, 1.0) * 0.35;

        float r = length(pa);
        float2 dir = r > 1e-5 ? pa / max(r, 1e-5) : float2(0.0, 1.0);
        float2 ringAt = float2(dir.x / aspect, dir.y) * 0.62;
        float band = exp(-pow((r - 0.62) / 0.09, 2.0));
        float3 halo = BrightAt(ringAt) * band * float3(0.9, 0.95, 1.0) * 0.6;

        return float4(ghosts * edge + halo, 1.0);
    }

    // The panini projection's inverse: the output point q (the tan plane: x up to the horizontal tan,
    // y up to the vertical) to the rectilinear point it shows. The edge fitted to the picture's: the
    // output's horizontal edge is the source's edge.
    float2 PaniniSource(float2 q, float d, float tanH)
    {
        float edgeLambda = atan(tanH);
        float edgeX = (d + 1.0) * sin(edgeLambda) / (d + cos(edgeLambda));
        float fit = tanH / max(edgeX, 1e-6);
        float x = q.x / fit;
        float y = q.y / fit;
        float rr = sqrt((d + 1.0) * (d + 1.0) + x * x);
        float alpha = atan2(x, d + 1.0);
        float lambda = alpha + asin(clamp(x * d / rr, -1.0, 1.0));
        float tanPhi = y * (d + cos(lambda)) / (d + 1.0);
        return float2(tan(lambda), tanPhi / max(cos(lambda), 1e-6));
    }

    // Pass 13: the lens. The panini projection, then the radial distortion (normalised to the
    // picture's half height, so the circles are round), the chromatic aberration (five taps: the
    // red, green and blue bands' weights), the vignette, the flare.
    float4 fragLens(v2f_img i) : SV_Target
    {
        float tanH = _RLLens2.w, tanV = _RLLens3.x;
        float2 q = float2((i.uv.x * 2.0 - 1.0) * tanH, (i.uv.y * 2.0 - 1.0) * tanV);
        float2 src = q;
        float d = _RLLens2.z;
        if (d > 0.0)
            src = PaniniSource(q, d, tanH);
        float2 n = src / tanV;
        float rr2 = dot(n, n);
        float distort = 1.0 + _RLLens2.x * rr2 + _RLLens2.y * rr2 * rr2;
        src = src * distort;
        float2 uv = src / float2(tanH, tanV) * 0.5 + 0.5;

        float3 c = tex2D(_MainTex, Inside(uv)).rgb;
        float ca = _RLLens.y;
        if (ca > 0.0)
        {
            float3 sum = float3(0.0, 0.0, 0.0);
            float3 wsum = float3(0.0, 0.0, 0.0);
            float radius = saturate(length(src / float2(tanH, tanV)));
            [unroll]
            for (int j = 0; j < 5; j++)
            {
                float u = j * 0.25;
                float s = 1.0 + ca * radius * (u * 2.0 - 1.0);
                float2 at = Inside((uv - 0.5) * s + 0.5);
                float3 w = saturate(float3(1.0 - abs(u - 1.0) * 2.5, 1.0 - abs(u - 0.5) * 2.5, 1.0 - abs(u) * 2.5));
                sum += tex2D(_MainTex, at).rgb * w;
                wsum += w;
            }
            c = sum / max(wsum, 1e-6);
        }

        // cos^4 of the field angle: tan^2 = q.x^2 + q.y^2 on the rectilinear plane.
        float vignette = 1.0 / pow(1.0 + dot(q, q), 2.0);
        c *= lerp(1.0, vignette, _RLLens.x);
        c += tex2D(_RLFlare, i.uv).rgb * _RLLens.z;
        return float4(Clean(c), 1.0);
    }
    ENDCG

    SubShader
    {
        ZTest Always ZWrite Off Cull Off

        // 0: log2 luminance.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragLogLum
            #pragma target 3.5
            ENDCG
        }

        // 1: 2 x 2 average.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragAverage
            #pragma target 3.5
            ENDCG
        }

        // 2: exposure target and ease.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragExposure
            #pragma target 3.5
            ENDCG
        }

        // 3: centre depth.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragCentreDepth
            #pragma target 3.5
            ENDCG
        }

        // 4: focus ease.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragFocusEase
            #pragma target 3.5
            ENDCG
        }

        // 5: copy.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragCopy
            #pragma target 3.5
            ENDCG
        }

        // 6: exposure applied.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragApply
            #pragma target 3.5
            ENDCG
        }

        // 7: circle of confusion.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragCoc
            #pragma target 3.5
            ENDCG
        }

        // 8: depth of field gather.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragDofGather
            #pragma target 3.5
            ENDCG
        }

        // 9: depth of field composite.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragDofComposite
            #pragma target 3.5
            ENDCG
        }

        // 10: motion blur.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragMotion
            #pragma target 3.5
            ENDCG
        }

        // 11: flare's bright parts.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragFlareBright
            #pragma target 3.5
            ENDCG
        }

        // 12: flare ghosts and halo.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragFlareGhosts
            #pragma target 3.5
            ENDCG
        }

        // 13: the lens.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragLens
            #pragma target 3.5
            ENDCG
        }
    }
}
