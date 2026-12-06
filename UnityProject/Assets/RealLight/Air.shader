// The air: haze that grows with distance (aerial perspective) over everything opaque, by day, in
// place of the game's daytime fog. Koschmieder's extinction from the visibility (3.912 / V), the
// clean air thinning with a scale height of 8 km and the haze with 1.2 km, integrated in closed
// form along each pixel's ray (the exponential height fog of games); BY CHANNEL (step 4, 10-24):
// the clean air at the game's own wavelengths (5.7 times as much blue as red), the haze by
// Angstrom's law, so the distance turns blue as the sky in front of it fills in.
// ON THE PICTURE AS SHOWN (10-24, RealLight/Lighting/Air.cs): an image effect after the colour LUT,
// on the display-linear picture -- each pixel x what the air lets through + the sky as the game's
// tonemapper shows it x the rest (Koschmieder's law is one of apparent luminance: the far tends to
// the horizon sky as seen). The sky's colour is the real sky's at the horizon in that direction
// (RealSky.cginc's RLSkyColourAt: the model's own since 2026-11-14), greyed under
// cloud as the light is, through the tonemapper (Hidden/ToneMapping's Filmic pass: Hable on the
// luminance Y', the colour x T(Y') / Y'). Drawn before the LUT, as first built, the LUT's S-curve
// lifted the air's light out of its crushed shadows: the far city's darks were the air's alone.
// The sky's own pixels are left alone (the real sky has its haze already). The camera (its rays,
// position and tonemapper) is set on the material by AirEffect before its blit; the air's constants
// are GLOBALS from RealLight/Lighting/AirOverlay.cs.
// LIGHT SHAFTS (step 11d): the air in the city's shadow scatters no sunlight. Along the ray, in
// SHAFT_STEPS out to SHAFT_REACH, whether the sun reaches each point by the city's height field (the
// sun's shadow height, HeightField.cginc), weighted by the share of the ray's in-scatter that point's
// stretch gives (what the air lets through to it, less to its end); the air's light loses the sun's
// share of it (_RLCity.z, CityHeight) where the sun does not reach -- darker air down a shaded
// street, shafts through gaps in a skyline. At HALF SIZE (pass 1, the start turned by the pixel and
// the frame), blurred both ways over what lies at the same depth (pass 2), read back by depth (pass
// 0): marched at full size with the TAA alone to average the steps, the noise showed as hundreds of
// pixels crawling over the picture once the haze was raised.
Shader "RealLight/Air"
{
    Properties
    {
        _MainTex ("", 2D) = "white" {}
    }

            CGINCLUDE
            #include "UnityCG.cginc"
            #include "RealSky.cginc"
            #include "HeightField.cginc"

            #define SHAFT_STEPS 16
            #define SHAFT_REACH 4000.0

            float _RLFrame;

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);

            // x: the haze's extinction at sea level (per m, 550 nm); y: the clean air's (luminance);
            // z: 1 / the haze's scale height; w: 1 / the clean air's.
            float4 _RLAirSigma;

            // rgb: the clean air's extinction at sea level by channel, and the haze's (per m).
            // _RLAirRayleigh.w: no air nearer than this to the camera (m; Air.StartInFog).
            float4 _RLAirRayleigh;
            float4 _RLAirAerosol;

            // x: opacity (the day weight); y: how far the clouds grey the air's colour (the cover);
            // z: the clouds' gain on the sky's light; w: Haze colour (0 the model's own colour, below
            // 0 toward _RLAirWarm, -1 all of it; nothing above 0 since the sky's look went).
            float4 _RLAirParams;

            // rgb: the colour the clouds add (unit luminance).
            float4 _RLAirCloud;

            // rgb: Haze colour's warm white (Air.WarmHaze, unit luminance).
            float4 _RLAirWarm;

            // The camera: its world position; its view ray at a screen position (x 1 / p00, y 1 / p11,
            // z p02, w p12 of its projection; Unity's view space looks down -z); camera to world.
            float4 _RLAirEye;
            float4 _RLAirRay;
            float4x4 _RLAirToWorld;

            // The camera's tonemapper: x into Hable per unit of Y' (boost x middle grey / luminance),
            // y 1 / Hable at the white point, z 1 / gamma, w 1 when on (0: the sky as it is);
            // Hable's A B C D and E F.
            float4 _RLAirTonemap;
            float4 _RLAirFilmic;
            float4 _RLAirFilmic2;

            // The light shafts at half size (passes 1 and 2, AirEffect): r the sunlit share, g the eye
            // depth (-1: the sky); its size (w, h, 1 / w, 1 / h); x 1 when drawn this frame. The blur's
            // step (a texel along x or y).
            sampler2D _RLAirShaftTex;
            float4 _RLAirShaftSize;
            float4 _RLAirShaft;
            float4 _RLAirBlurDir;

            // The camera's exposure (Lens.shader's, 2026-11-06): the sky's colour is shown at the same
            // gain as the picture was exposed by. _RLExposure: x compensation EV, y adaptation on, z the
            // effect on (0: the picture is the game's, the gain 1).
            sampler2D _RLExposureState;
            float4 _RLExposure;

            // The integral of exp(-y / H) along a straight path from height y0 to y1 (sea level up).
            float OpticalDepth(float y0, float y1, float distance, float inverseHeight)
            {
                y0 = max(y0, 0.0);
                y1 = max(y1, 0.0);
                float dy = y1 - y0;
                float e0 = exp(-y0 * inverseHeight);
                // The guard: the air's start leaves every pixel nearer than it a path of no length at
                // all (dy 0, distance 0), and Metal's fast math may not keep a 0 / 0 out of the select.
                float slant = distance * (e0 - exp(-y1 * inverseHeight)) / (abs(dy) < 1.0 ? 1.0 : dy * inverseHeight);
                return abs(dy) < 1.0 ? distance * e0 : slant;
            }

            // The optical depth by channel from the eye to s along d, none nearer than the start: the
            // path begins there, at the ray's height there (Air.TransmittanceRgb with its start).
            float3 AirTau(float3 d, float s)
            {
                float from = min(_RLAirRayleigh.w, s);
                float ya = _RLAirEye.y + d.y * from;
                float yb = _RLAirEye.y + d.y * s;
                return _RLAirAerosol.rgb * OpticalDepth(ya, yb, s - from, _RLAirSigma.z) +
                       _RLAirRayleigh.rgb * OpticalDepth(ya, yb, s - from, _RLAirSigma.w);
            }

            float Hable(float x)
            {
                float a = _RLAirFilmic.x, b = _RLAirFilmic.y, c = _RLAirFilmic.z, d = _RLAirFilmic.w;
                float e = _RLAirFilmic2.x, f = _RLAirFilmic2.y;
                return (x * (a * x + c * b) + d * e) / (x * (a * x + b) + d * f) - e / f;
            }

            // A scene colour as the camera's tonemapper shows it (GameTonemap.Show on the CPU).
            float3 Shown(float3 c)
            {
                float y = max(dot(c, float3(0.3239, 0.6702, 0.1228)), 1e-6);
                float t = pow(max(Hable(y * _RLAirTonemap.x) * _RLAirTonemap.y, 0.0), _RLAirTonemap.z);
                // The wash round a bright sun, as the sky's curve has it (RealSky.cginc; none unless "Sun glare" sets it).
                return _RLAirTonemap.w > 0.5 ? RLSkyWash(c * (t / y), c) : c;
            }

            // The share of the ray's in-scatter (eye to `distance` along d) that the sun reaches by the
            // city: each step's stretch weighted by what the air lets through to its start less to its end.
            float SunlitAir(float3 d, float distance, float2 pixel)
            {
                float reach = min(distance, SHAFT_REACH);
                float start = frac(52.9829189 * frac(dot(pixel + 5.588238 * _RLFrame, float2(0.06711056, 0.00583715))));
                float before = 1.0, lit = 0.0, total = 0.0;
                [loop]
                for (int j = 0; j < SHAFT_STEPS; j++)
                {
                    float s = reach * (j + 1) / SHAFT_STEPS;
                    float3 tau = AirTau(d, s);
                    float after = exp(-dot(tau, float3(0.2126, 0.7152, 0.0722)));
                    float3 at = _RLAirEye.xyz + d * (reach * (j + start) / SHAFT_STEPS);
                    lit += (before - after) * RLCityLit(at, _RLCitySun.xyz, 2.0);
                    total += before - after;
                    before = after;
                }

                // Past the reach, the rest of the ray lit.
                float3 tauEnd = AirTau(d, distance);
                float rest = max(before - exp(-dot(tauEnd, float3(0.2126, 0.7152, 0.0722))), 0.0);
                return (lit + rest) / max(total + rest, 1e-6);
            }

            // The depth texture's way up, which a flipped source does not share.
            float2 DepthUv(float2 uv)
            {
                #if UNITY_UV_STARTS_AT_TOP
                if (_MainTex_TexelSize.y < 0.0)
                    uv.y = 1.0 - uv.y;
                #endif
                return uv;
            }

            // A pixel's ray: in view space at z = -1, so the eye depth x its length is the distance.
            float3 ViewRay(float2 uv)
            {
                return float3((uv.x * 2.0 - 1.0 + _RLAirRay.z) * _RLAirRay.x, (uv.y * 2.0 - 1.0 + _RLAirRay.w) * _RLAirRay.y, -1.0);
            }

            // Pass 1: the sunlit share at half size (16 steps with a start turned by the pixel and the
            // frame: noise a pixel apart, which the blur after it averages), and the eye depth it is for.
            float4 fragShafts(v2f_img i) : SV_Target
            {
                float raw = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, DepthUv(i.uv));
                float3 ray = ViewRay(DepthUv(i.uv));
                float z = LinearEyeDepth(raw);
                float3 d = normalize(mul((float3x3)_RLAirToWorld, ray));
                bool sky = Linear01Depth(raw) > 0.9999;
                float lit = 1.0;
                [branch]
                if (!sky)
                    lit = SunlitAir(d, z * length(ray), i.pos.xy);
                return float4(lit, sky ? -1.0 : z, 0.0, 1.0);
            }

            // Pass 2: the sunlit share blurred along _RLAirBlurDir (9 taps, a Gaussian of 2 texels),
            // only over what lies at about the same depth (within 10%), never the sky.
            float4 fragShaftBlur(v2f_img i) : SV_Target
            {
                float4 c = tex2Dlod(_MainTex, float4(i.uv, 0.0, 0.0));
                float sum = c.r, weight = 1.0;
                [unroll]
                for (int k = 1; k <= 4; k++)
                {
                    float g = exp(-k * k / 8.0);
                    float4 a = tex2Dlod(_MainTex, float4(i.uv + k * _RLAirBlurDir.xy, 0.0, 0.0));
                    float4 b = tex2Dlod(_MainTex, float4(i.uv - k * _RLAirBlurDir.xy, 0.0, 0.0));
                    float wa = a.g < 0.0 ? 0.0 : g * saturate(1.0 - abs(a.g - c.g) / (0.1 * c.g));
                    float wb = b.g < 0.0 ? 0.0 : g * saturate(1.0 - abs(b.g - c.g) / (0.1 * c.g));
                    sum += a.r * wa + b.r * wb;
                    weight += wa + wb;
                }
                return c.g < 0.0 ? c : float4(sum / weight, c.g, 0.0, 1.0);
            }

            // The blurred sunlit share at a full-size pixel of eye depth z: its four half-size texels,
            // bilinear and by depth (within 10%); if none is near its depth, the nearest in depth.
            float ShaftLitAt(float2 uv, float z)
            {
                float2 p = uv * _RLAirShaftSize.xy - 0.5;
                float2 b = floor(p);
                float2 f = p - b;
                float sum = 0.0, weight = 0.0, nearest = 1.0, gap = 1e9;
                [unroll]
                for (int k = 0; k < 4; k++)
                {
                    float2 o = float2(k & 1, k >> 1);
                    float4 s = tex2Dlod(_RLAirShaftTex, float4((b + o + 0.5) * _RLAirShaftSize.zw, 0.0, 0.0));
                    float dz = s.g < 0.0 ? 1e9 : abs(s.g - z);
                    float2 bw = lerp(1.0 - f, f, o);
                    float w = bw.x * bw.y * saturate(1.0 - dz / (0.1 * z));
                    sum += s.r * w;
                    weight += w;
                    nearest = dz < gap ? s.r : nearest;
                    gap = min(gap, dz);
                }
                return weight > 1e-3 ? sum / max(weight, 1e-3) : nearest;
            }

            float4 frag(v2f_img i) : SV_Target
            {
                float4 c = tex2D(_MainTex, i.uv);
                float2 uv = DepthUv(i.uv);
                float raw = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv);
                float3 ray = ViewRay(uv);
                float distance = LinearEyeDepth(raw) * length(ray);
                float3 d = normalize(mul((float3x3)_RLAirToWorld, ray));

                float3 t = exp(-AirTau(d, distance));

                // The sky's colour along the ray, from 2 degrees up (Air.HorizonLift), as the sky is drawn:
                // the model's own (2026-11-14: the sky's look, and with it the share of its saturation
                // the air took, is gone).
                float3 a = normalize(float3(d.x, max(d.y, 0.035), d.z));
                // Below 0 (Haze colour's warm side): the model's colour toward a warm white at its own
                // luminance (Air.Warmed). RealSky.cginc's RLSkyAirColour: RLSkyColourAt(a, a.y) (the Cinematic look's sky drawn),
                // and under that look its night floor at eye level (2026-11-21, 11-25).
                float3 air = RLSkyAirColour(a);
                float lum = dot(air, float3(0.2126, 0.7152, 0.0722));
                air = lerp(air, _RLAirWarm.rgb * lum, saturate(-_RLAirParams.w));
                // The exposure gain before the curve, as the picture got it (the scene is exposed before the picture's curve).
                float gain = 1.0;
                if (_RLExposure.z > 0.5)
                {
                    float state = tex2Dlod(_RLExposureState, float4(0.5, 0.5, 0.0, 0.0)).r;
                    gain = exp2(_RLExposure.x + _RLExposure.y * state);
                }
                air = Shown(lerp(air, _RLAirCloud.rgb * (lum * _RLAirParams.z), _RLAirParams.y) * gain);

                float w = Linear01Depth(raw) > 0.9999 ? 0.0 : _RLAirParams.x;
                [branch]
                if (_RLAirShaft.x > 0.5 && w > 0.0)
                    air *= 1.0 - _RLCity.z * (1.0 - ShaftLitAt(i.uv, LinearEyeDepth(raw)));
                float3 through = lerp(1.0, t, w);
                return float4(c.rgb * through + air * (1.0 - t) * w, c.a);
            }
            ENDCG

    SubShader
    {
        ZWrite Off
        ZTest Always
        Cull Off

        // 0: the air over the picture.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.5
            ENDCG
        }

        // 1: the light shafts' sunlit share at half size.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragShafts
            #pragma target 3.5
            ENDCG
        }

        // 2: its blur, one way.
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragShaftBlur
            #pragma target 3.5
            ENDCG
        }
    }
}
