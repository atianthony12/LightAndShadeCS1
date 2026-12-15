// The sun's own glare (2026-11-14; RealLight/Lighting/SunGlare.cs, SunGlarePass.cs): the glow, the rays and
// the lens's ghosts of the sun alone, drawn from where the sun is and how much of it is seen -- no threshold
// on the picture, so lamps, windows and the night are left as they are. Added to the FINISHED picture
// (display linear, CameraEvent.AfterImageEffects, after the tonemappers, the anti-aliasing and the tone): a
// grey on the sky's curve ends at 0.909 and the tone takes it to 0.833, so the white round the sun and its
// glow could not be reached by anything added before them. SunGlare.Added on the CPU is the same function
// (tools\test-sun-glare.ps1 compares them).
//
// Pass 0 (into a 1 x 1 target): the share of the sun's disc seen -- VisibilitySamples points over it on a
// sunflower spiral (Vogel 1979), each the sky's (the depth at the far plane) through what the clouds and
// smoke leave of it, as the sun's disc is drawn (Sky.shader's `through`), none off the frame; the mean,
// EASED over the share kept from the frames before (a 1 x 1 target the pass owns): this frame's by
// _RLSunGlareView.z = 1 - exp(-dt / 0.1 s), all of it when the pass starts again; a kept value that is no
// number is dropped. Pass 2 copies it into the kept target. Pass 1: the glare onto the picture x that share by
// the screen blend (picture + e x (1 - picture), e a share of the way to white, 0..1 per channel; the PDF
// blend modes' "Screen"): its constants are shares of the headroom the reference left, so the clipped core
// comes out its size over any sky; alpha untouched.
//
// The Cinematic look (2026-11-20): a wide skirt in pass 1 (_RLSunGlareWide, SunGlare.Wide). The sun shafts (2026-12-10, a
// row of their own, SunShafts; first built 11-20 for the Cinematic look and held): light through what hides the sun
// (passes 3-8, only in the buffer while SunShafts is on: SunGlarePass.Build): a quarter-size mask of the sky seen round the
// sun, kept over the renders before it (passes 7, 8: the mask's history, turned with the camera; without it two TAA frames
// half a pixel apart differed 11%), a radial blur toward the sun in two passes, screened onto the picture in its colour.
//
// Positions: the screen's (0..1, v up), as ComputeScreenPos gives them and as the depth texture is read. The
// SUN'S PLACE comes from the same matrices and ComputeScreenPos as the pixels' (the vertex stage projects
// the global _RLSunDir, as the disc's lift on the finished picture, Sky.shader pass 3, finds the sun): the
// glare cannot land mirrored whatever the target. Sizes in frame heights: p = ((u - 0.5) x aspect, v - 0.5).
// The ghosts lie at k x the sun's p, on the line through the frame's centre (measured in the reference
// picture; ghosts as images of the aperture: Hullin, Eisemann, Seidel, Lee 2011); a sun at the centre puts
// them on it.
Shader "RealLight/SunGlare"
{
    CGINCLUDE
    #include "UnityCG.cginc"
    #include "SunCover.cginc"

    sampler2D_float _CameraDepthTexture;
    sampler2D _RLCover;
    float _RLCoverOn;

    // xyz: toward the sun (world; the real sky's, SkyOverlay.SetGlobals).
    float4 _RLSunDir;
    // x: the screen's width over its height; y: the radius sampled over the disc, in frame heights; z: this
    // frame's weight over the kept share (1: the new value whole).
    float4 _RLSunGlareView;
    // rgb: the glare's colour (SunGlare.GlareColour) x the strength; w: 1 when drawn.
    float4 _RLSunGlareColour;
    // x: the rays' share, y: the flare's (ghosts); z, w: what the clouds must leave of the sky for any of
    // the sun to show, for all of it (SkyOverlay.DiscCutFrom, DiscCutTo).
    float4 _RLSunGlareRows;
    // The share seen this frame (pass 0's target) and kept from the frames before (pass 2's).
    sampler2D _RLSunGlareVis;
    sampler2D _RLSunGlareKept;

    // SunGlare.cs's constants.
    #define GLOW_AT0 2.679
    #define GLOW_SCALE 0.035
    #define RAY_COUNT 12.0
    #define RAY_ANGLE 16.5
    #define RAY_SIGMA 4.25
    #define RAY_MAIN 0.16
    #define RAY_SIDE 0.045
    #define RAY_FROM 0.03
    #define RAY_FULL 0.09
    #define RAY_FADE 0.20
    #define RAY_END 0.35
    #define PENTAGON_AT -0.135
    #define PENTAGON_SIZE 0.047
    #define PENTAGON_FILL 0.051
    #define PENTAGON_EDGE 0.003
    #define PENTAGON_SPREAD 0.03
    #define OUTLINE_AT -0.55
    #define OUTLINE_SIZE 0.125
    #define OUTLINE_HEIGHT 0.018
    #define OUTLINE_WIDTH 0.008
    #define OUTLINE_SPREAD 0.05
    #define ARC_AT 0.44
    #define ARC_SIZE 0.118
    #define ARC_HEIGHT 0.16
    #define ARC_WIDTH 0.0098
    #define ARC_SPREAD 0.06
    #define VIS_SAMPLES 32

    struct v2f
    {
        float4 pos : SV_POSITION;
        float4 screen : TEXCOORD0;
        float4 sun : TEXCOORD1;
    };

    // A unit cube round the camera, as the sky draws (SkyOverlay.Cube): every pixel of the target once; the
    // sun projected by the same matrices (the same at every vertex).
    v2f vert(float4 vertex : POSITION)
    {
        v2f o;
        float3 world = _WorldSpaceCameraPos + vertex.xyz * 500.0;
        o.pos = mul(UNITY_MATRIX_VP, float4(world, 1.0));
        #if defined(UNITY_REVERSED_Z)
        o.pos.z = 1.0e-6 * o.pos.w;
        #else
        o.pos.z = 0.999999 * o.pos.w;
        #endif
        o.screen = ComputeScreenPos(o.pos);
        o.sun = ComputeScreenPos(mul(UNITY_MATRIX_VP, float4(_WorldSpaceCameraPos + normalize(_RLSunDir.xyz + float3(0.0, 1e-9, 0.0)) * 500.0, 1.0)));
        return o;
    }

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

    // The sun on the screen (0..1, v up); w > 0 when in front of the camera.
    float2 SunUv(float4 sun)
    {
        return sun.xy / (abs(sun.w) > 1e-6 ? sun.w : 1e-6);
    }

    // The share of the sun seen at one point of the screen: the sky's, through what the see-through layers leave.
    float SeenAt(float2 uv)
    {
        float inside = step(0.0, uv.x) * step(uv.x, 1.0) * step(0.0, uv.y) * step(uv.y, 1.0);
        float2 at = saturate(uv);
        float sky = Linear01Depth(tex2Dlod(_CameraDepthTexture, float4(at, 0.0, 0.0)).r) > 0.9999 ? 1.0 : 0.0;
        float cover = _RLCoverOn > 0.5 ? RLSunCover(saturate(tex2Dlod(_RLCover, float4(at, 0.0, 0.0)).r)) : 0.0;
        float left = 1.0 - cover;
        float through = left * smoothstep(_RLSunGlareRows.z, max(_RLSunGlareRows.w, _RLSunGlareRows.z + 1e-3), left);
        return inside * sky * through;
    }

    float4 fragSeen(v2f i) : SV_Target
    {
        float seen = 0.0;
        [branch]
        if (i.sun.w > 0.0)
        {
            float2 s = SunUv(i.sun);
            float2 scale = float2(_RLSunGlareView.y / max(_RLSunGlareView.x, 1e-3), _RLSunGlareView.y);
            [loop]
            for (int k = 0; k < VIS_SAMPLES; k++)
            {
                float r = sqrt((k + 0.5) / VIS_SAMPLES);
                float a = k * 2.39996323;
                seen += SeenAt(s + float2(cos(a), sin(a)) * r * scale);
            }
            seen /= VIS_SAMPLES;
        }

        // Eased over the kept share; a kept value that is no number (or a first frame) gives this frame's whole.
        float kept = tex2Dlod(_RLSunGlareKept, float4(0.5, 0.5, 0.0, 0.0)).r;
        float w = saturate(_RLSunGlareView.z);
        float eased = Finite(float3(kept, kept, kept)) ? lerp(saturate(ZeroNonFinite(float3(kept, kept, kept)).x), seen, w) : seen;
        return float4(eased, eased, eased, 1.0);
    }

    // Pass 2: the share into the kept target (no number: none).
    float4 fragKeep(v2f i) : SV_Target
    {
        float v = tex2Dlod(_RLSunGlareVis, float4(0.5, 0.5, 0.0, 0.0)).r;
        v = saturate(KeepFinite(float3(v, v, v)).x);
        return float4(v, v, v, 1.0);
    }

    float Smooth(float a, float b, float x)
    {
        return smoothstep(a, b, x);
    }

    // A pentagon's signed distance, vertex up, circumradius `size`: its five edges' half-planes.
    float Pentagon(float2 q, float size)
    {
        float d = -1e9;
        [unroll]
        for (int k = 0; k < 5; k++)
        {
            float a = -1.57079633 + k * 1.25663706;
            d = max(d, dot(q, float2(cos(a), sin(a))));
        }
        return d - size * 0.80901699;
    }

    // The ghosts at p (sun at s) for one channel's size spread (+1 red, 0 green, -1 blue).
    float Ghosts(float2 p, float2 s, float spread)
    {
        float total = 0.0;
        float d = Pentagon(p - PENTAGON_AT * s, PENTAGON_SIZE * (1.0 + spread * PENTAGON_SPREAD));
        total += PENTAGON_FILL * (1.0 - Smooth(-PENTAGON_EDGE, PENTAGON_EDGE, d));

        d = Pentagon(p - OUTLINE_AT * s, OUTLINE_SIZE * (1.0 + spread * OUTLINE_SPREAD)) / OUTLINE_WIDTH;
        total += OUTLINE_HEIGHT * exp(-0.5 * d * d);

        float2 q = p - ARC_AT * s;
        float qr = length(q);
        d = (qr - ARC_SIZE * (1.0 + spread * ARC_SPREAD)) / ARC_WIDTH;
        float facing = dot(q, s) / (max(qr, 1e-6) * max(length(s), 1e-4));
        total += ARC_HEIGHT * exp(-0.5 * d * d) * Smooth(-0.1, 0.4, facing);
        return total;
    }

    float Rays(float2 d)
    {
        float r = length(d);
        float rays = 0.0;
        [branch]
        if (r > RAY_FROM)
        {
            float period = 360.0 / RAY_COUNT;
            float a = degrees(atan2(d.y, d.x)) - RAY_ANGLE;
            float u = a / period + 0.5;
            float index = floor(u);
            u = u - index - 0.5;
            float x = u * period / RAY_SIGMA;
            // Every third ray (four, 90 degrees apart) the strong one.
            float height = index - 3.0 * floor(index / 3.0) > 1.5 ? RAY_MAIN : RAY_SIDE;
            float envelope = Smooth(RAY_FROM, RAY_FULL, r) * (1.0 - Smooth(RAY_FADE, RAY_END, r));
            rays = height * envelope * exp(-0.5 * x * x);
        }
        return rays;
    }

// ---- The Cinematic look's wide skirt (2026-11-20; SunGlare.Wide; strength = SkyStyle) ----------------------------
    // x: the wide term's height (SunGlare.WideAt0 x SkyStyle; 0: none -- unset, the glow to the bit); y: its e-fold (H).
    float4 _RLSunGlareWide;

    // ---- The sun shafts (passes 3-8; SunGlare.Shaft*; K. Mitchell, "Volumetric Light Scattering as a Post-Process", GPU
    // Gems 3, ch. 13, 2007; the mask's history as a temporal anti-aliasing's: B. Karis, "High Quality Temporal
    // Supersampling", SIGGRAPH 2014) --------------------------------------------------------------------------------
    // x: the gain x SunShafts (0: none); y: the mask's radius round the sun (H); z: the kernel's e-fold (H); w: its reach.
    float4 _RLSunShafts;
    // rgb: the shafts' colour (the sun's at unit luminance) x the glare's strength.
    float4 _RLSunShaftsColour;
    // What the pass reads: the sky seen (pass 7), it kept (pass 8: r) and the mask from it (pass 4: g), the first blur
    // (pass 5), the second (pass 6).
    sampler2D _RLShaftSrc;
    // The mask kept from the render before (SunGlarePass's own texture, a quarter of the render's size).
    sampler2D _RLShaftHistory;
    // x: the share of the kept mask this render (0: none -- the first render, a cut, a new size); yz: this render's
    // projection _m00, _m11; w unused.
    float4 _RLShaftKeep;
    // xy: the render before's projection _m00, _m11.
    float4 _RLShaftKeepPrev;
    // xy: the sun on the screen (0..1, v up) as the camera stood before the TAA's jitter (SunGlarePass.KeepShafts, in
    // onPreCull); z: 1 when it is ahead, 0 for none given (then the sun of this render's own matrices).
    float4 _RLShaftSun;
    // The turn from this render's view to the render before's (z ahead; the camera's rotation only: the sky's mask is far).
    float4x4 _RLShaftTurn;

    #define SHAFT_TAPS 32
    #define SHAFT_MASK_TAPS 4
    #define SHAFT_EDGE 0.05
    // Past this (H) from the sun the mask is under e^-10 of its middle (SunGlare.ShaftMaskCut), and past this the shafts
    // are under a code (SunGlare.ShaftCut): nothing read there.
    #define SHAFT_MASK_CUT 0.3
    #define SHAFT_CUT 0.75

    // The sun the shafts are drawn toward: un-jittered when given (the radial blur's lines then stay put while the TAA's
    // jitter moves the raster under them: aimed at the jittered sun, two renders a pixel apart differed 10% along a row
    // through a tree, the mask kept or not), else this render's.
    float2 ShaftSunUv(v2f i)
    {
        return _RLShaftSun.z > 0.5 ? _RLShaftSun.xy : SunUv(i.sun);
    }

    // Whether the sun is ahead (the given sun's flag, else this render's w).
    bool ShaftSunAhead(v2f i)
    {
        return _RLShaftSun.z > 0.5 || i.sun.w > 0.0;
    }

    // How far inside the frame the sun is (H; <= 0: on its edge or off it, the shafts faded to none: SunGlare.ShaftEdgeFade).
    float SunInside(float2 su)
    {
        return min(min(su.x, 1.0 - su.x) * _RLSunGlareView.x, min(su.y, 1.0 - su.y));
    }

    // This pixel's distance from the sun (H).
    float FromSun(float2 uv, float2 su)
    {
        return length(float2((uv.x - su.x) * _RLSunGlareView.x, uv.y - su.y));
    }

    // Pass 3: the sky seen at a quarter size (as the glare's share is: the depth at the far plane, x what the clouds leave)
    // over the texel's 4 x 4 full-size pixels (offsets from the screen uv's own derivatives: no size read). The falloff
    // round the sun comes after it is kept (pass 7): kept with it, the falloff's steep slope made the neighbourhood clamp
    // drag a tree's history away near the sun.
    float4 fragShaftMask(v2f i) : SV_Target
    {
        float m = 0.0;
        float2 uv = i.screen.xy / i.screen.w;
        float2 du = ddx(uv);
        float2 dv = ddy(uv);
        float2 su = ShaftSunUv(i);
        [branch]
        if (_RLSunShafts.x > 0.0 && ShaftSunAhead(i) && SunInside(su) > 0.0 && FromSun(uv, su) < SHAFT_MASK_CUT + 0.05)
        {
            float seen = 0.0;
            [unroll]
            for (int a = 0; a < SHAFT_MASK_TAPS; a++)
            {
                [unroll]
                for (int b = 0; b < SHAFT_MASK_TAPS; b++)
                {
                    float2 o = ((a + 0.5) / SHAFT_MASK_TAPS - 0.5) * du + ((b + 0.5) / SHAFT_MASK_TAPS - 0.5) * dv;
                    seen += SeenAt(uv + o);
                }
            }
            m = seen / (SHAFT_MASK_TAPS * SHAFT_MASK_TAPS);
        }
        return float4(m, m, m, 1.0);
    }

    // Pass 7: the sky seen, kept: the share kept from the render before, read where this pixel's direction was then (the
    // camera's turn; the mask is the sky's, far), held inside this render's 3 x 3 neighbourhood (what moved or was uncovered
    // is not dragged along), blended in by _RLShaftKeep.x. r: the share kept (pass 8 keeps it); g: the mask, x e^-r / radius
    // round the sun (the blur's). Every value that is no number dropped (the kept texture is new and unwritten after a
    // resize: the weight is 0 then, and 0 x NaN would still be a NaN).
    float4 fragShaftKeep(v2f i) : SV_Target
    {
        float2 uv = i.screen.xy / i.screen.w;
        float2 du = ddx(uv);
        float2 dv = ddy(uv);
        float now = tex2Dlod(_RLShaftSrc, float4(uv, 0.0, 0.0)).r;
        float o = now;
        float2 su = ShaftSunUv(i);
        float r = FromSun(uv, su);
        [branch]
        if (_RLShaftKeep.x > 0.0 && ShaftSunAhead(i) && SunInside(su) > 0.0 && r < SHAFT_MASK_CUT + 0.05)
        {
            float lo = now, hi = now;
            [unroll]
            for (int a = -1; a <= 1; a++)
            {
                [unroll]
                for (int b = -1; b <= 1; b++)
                {
                    float v = tex2Dlod(_RLShaftSrc, float4(uv + a * du + b * dv, 0.0, 0.0)).r;
                    lo = min(lo, v);
                    hi = max(hi, v);
                }
            }

            float3 dir = float3((uv.x * 2.0 - 1.0) / max(_RLShaftKeep.y, 1e-6), (uv.y * 2.0 - 1.0) / max(_RLShaftKeep.z, 1e-6), 1.0);
            float3 was = mul((float3x3)_RLShaftTurn, dir);
            float2 back = float2(_RLShaftKeepPrev.x * was.x, _RLShaftKeepPrev.y * was.y) / max(was.z, 1e-4) * 0.5 + 0.5;
            float onFrame = step(1e-4, was.z) * step(0.0, back.x) * step(back.x, 1.0) * step(0.0, back.y) * step(back.y, 1.0);
            float kept = ZeroNonFinite(tex2Dlod(_RLShaftHistory, float4(saturate(back), 0.0, 0.0)).rrr).x;
            o = lerp(now, clamp(kept, lo, hi), saturate(_RLShaftKeep.x) * onFrame);
        }
        o = ZeroNonFinite(float3(o, o, o)).x;
        float m = r < SHAFT_MASK_CUT ? o * exp(-r / max(_RLSunShafts.y, 1e-6)) : 0.0;
        return float4(o, m, 0.0, 1.0);
    }

    // Pass 8: the sky seen, kept, into the history (SunGlarePass's own texture, any size: read by the screen's uv).
    float4 fragShaftCopy(v2f i) : SV_Target
    {
        float v = tex2Dlod(_RLShaftSrc, float4(i.screen.xy / i.screen.w, 0.0, 0.0)).r;
        return float4(v, v, v, 1.0);
    }

    // Passes 4 and 5: the radial blur toward the sun: SHAFT_TAPS taps of the kernel e^-t/decay at steps of `step` (H),
    // none past the sun; pass 5's step is pass 4's / SHAFT_TAPS, so the two give SHAFT_TAPS^2 taps; pass 5 x its step
    // (the integral, H).
    float ShaftBlur(v2f i, float step, float4 channel)
    {
        float2 uv = i.screen.xy / i.screen.w;
        float aspect = _RLSunGlareView.x;
        float2 su = ShaftSunUv(i);
        float2 toward = float2((su.x - uv.x) * aspect, su.y - uv.y);
        float dist = length(toward);
        float2 dir = dist > 1e-6 ? toward / max(dist, 1e-6) : float2(0.0, 0.0);
        float sum = 0.0;
        [loop]
        for (int k = 0; k < SHAFT_TAPS; k++)
        {
            float t = k * step;
            float2 at = uv + float2(dir.x / aspect, dir.y) * t;
            float v = dot(tex2Dlod(_RLShaftSrc, float4(at, 0.0, 0.0)), channel);
            sum += t <= dist ? v * exp(-t / _RLSunShafts.z) : 0.0;
        }
        return sum;
    }

    // Whether the blur and the shafts are drawn at this pixel: the shafts on, the sun ahead and inside the frame, the pixel
    // within SHAFT_CUT of it.
    bool ShaftsHere(v2f i)
    {
        float2 su = ShaftSunUv(i);
        return _RLSunShafts.x > 0.0 && ShaftSunAhead(i) && SunInside(su) > 0.0 && FromSun(i.screen.xy / i.screen.w, su) < SHAFT_CUT;
    }

    float4 fragShaftBlur1(v2f i) : SV_Target
    {
        float s = 0.0;
        [branch]
        if (ShaftsHere(i))
            s = ShaftBlur(i, _RLSunShafts.w / SHAFT_TAPS, float4(0.0, 1.0, 0.0, 0.0));
        return float4(s, s, s, 1.0);
    }

    float4 fragShaftBlur2(v2f i) : SV_Target
    {
        float s = 0.0;
        [branch]
        if (ShaftsHere(i))
        {
            float step = _RLSunShafts.w / (SHAFT_TAPS * SHAFT_TAPS);
            s = ShaftBlur(i, step, float4(1.0, 0.0, 0.0, 0.0)) * step;
        }
        return float4(s, s, s, 1.0);
    }

    // Pass 6: the shafts onto the finished picture by the screen blend, in the sun's colour, x the fade as the sun nears the
    // frame's edge. NOT x the share of the disc seen (2026-12-10): with the disc behind a trunk or a leaf the light still
    // comes through the gaps round it (the mask: the sky seen near the sun, through the clouds) -- the shafts' best case.
    float4 fragShafts(v2f i) : SV_Target
    {
        float3 o = float3(0.0, 0.0, 0.0);
        [branch]
        if (ShaftsHere(i))
        {
            float2 uv = i.screen.xy / i.screen.w;
            float fade = smoothstep(0.0, SHAFT_EDGE, SunInside(ShaftSunUv(i)));
            float s = tex2Dlod(_RLShaftSrc, float4(uv, 0.0, 0.0)).r;
            o = _RLSunShaftsColour.rgb * (_RLSunShafts.x * s * fade);
            o = saturate(KeepFinite(o));
        }
        return float4(o, 0.0);
    }

    float4 fragGlare(v2f i) : SV_Target
    {
        float3 o = float3(0.0, 0.0, 0.0);
        float seen = tex2Dlod(_RLSunGlareVis, float4(0.5, 0.5, 0.0, 0.0)).r;
        [branch]
        if (_RLSunGlareColour.w > 0.5 && seen > 0.0 && i.sun.w > 0.0)
        {
            float2 uv = i.screen.xy / i.screen.w;
            float2 su = SunUv(i.sun);
            float aspect = _RLSunGlareView.x;
            float2 p = float2((uv.x - 0.5) * aspect, uv.y - 0.5);
            float2 s = float2((su.x - 0.5) * aspect, su.y - 0.5);
            float2 d = p - s;
            float common = GLOW_AT0 * exp(-length(d) / GLOW_SCALE) + _RLSunGlareRows.x * Rays(d);
            [branch]
            if (_RLSunGlareWide.x > 0.0)
                common += _RLSunGlareWide.x * exp(-length(d) / _RLSunGlareWide.y);
            float3 ghosts = float3(Ghosts(p, s, 1.0), Ghosts(p, s, 0.0), Ghosts(p, s, -1.0));
            o = _RLSunGlareColour.rgb * (common + _RLSunGlareRows.y * ghosts) * seen;
            // A share of the way to white, each channel 0..1 (the screen blend: a channel already over 1 is
            // never taken below 1).
            o = saturate(KeepFinite(o));
        }
        return float4(o, 0.0);
    }
    ENDCG

    SubShader
    {
        ZWrite Off
        ZTest Always
        Cull Off

        // 0: the share of the sun seen, eased over the kept one, into a 1 x 1 target.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragSeen
            #pragma target 3.5
            ENDCG
        }

        // 1: the glare onto the finished picture by the screen blend: picture + e x (1 - picture).
        Pass
        {
            Blend OneMinusDstColor One
            ColorMask RGB

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragGlare
            #pragma target 3.5
            ENDCG
        }

        // 2: the share into the kept 1 x 1 target.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragKeep
            #pragma target 3.5
            ENDCG
        }

        // 3: the sky seen round the sun (the shafts' mask before its falloff), at a quarter size.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragShaftMask
            #pragma target 3.5
            ENDCG
        }

        // 4, 5: the radial blur toward the sun, two passes.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragShaftBlur1
            #pragma target 3.5
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragShaftBlur2
            #pragma target 3.5
            ENDCG
        }

        // 6: the shafts onto the finished picture by the screen blend.
        Pass
        {
            Blend OneMinusDstColor One
            ColorMask RGB

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragShafts
            #pragma target 3.5
            ENDCG
        }

        // 7: the sky seen kept over the renders before (its history, turned with the camera), and the mask from it.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragShaftKeep
            #pragma target 3.5
            ENDCG
        }

        // 8: the sky seen kept into the history texture.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragShaftCopy
            #pragma target 3.5
            ENDCG
        }
    }
}
