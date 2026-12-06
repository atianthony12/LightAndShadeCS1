// Real Light's picture (step 9, 2026-10-24): the look the author had with Relight2 Lush, with no
// LUT, in the game's own tonemapper's place (RealLight's CameraTakeover puts this shader in
// ColossalFramework.ToneMapping's m_Shader, so the game's chain blits through it exactly where its
// tonemapper was; the colour LUT is off). Every constant is a GLOBAL from
// RealLight/Lighting/Picture.cs, which does the same on the CPU: a channel mixer (each row summing
// to 1), Hable's filmic form with Real Light's numbers (its white at infinity, a power of its own) on
// the luminance with the colour's ratios kept and, a share of it, on each channel, the saturation
// and the tint by level, pulled toward white past 1. What the colour LUT kept off -- the real sky,
// and the map's edge as it fades into the sky below the horizon (LutBypass.cginc, RealLight/SkyLut's
// weight) -- keeps the game's own tonemapper (its Filmic pass, as the air shows the sky through it),
// and so do the clouds and smoke over that sky through the twilight (RLLutBypassSky: by day they
// take the picture, as the city does).
Shader "RealLight/Camera"
{
    Properties
    {
        _MainTex ("", 2D) = "white" {}
    }

    SubShader
    {
        Pass
        {
            ZTest Always
            Cull Off
            ZWrite Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"
            #include "RealSky.cginc"
            #include "LutBypass.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;

            // The channel mixer, row by row, on linear RGB.
            float4 _RLCamRow0;
            float4 _RLCamRow1;
            float4 _RLCamRow2;

            // The curve: x y the numerator's y and 1 terms, z w the denominator's (y^2 + x y + y over
            // y^2 + z y + w); then x the toe (y / w of the first), y 1 / (1 - toe), z 1 / the power,
            // w the share drawn on each channel.
            float4 _RLCamCurve;
            float4 _RLCamCurve2;

            // At the levels -8 -6 -4 -2.5 -1.25 0 (stops of the screen's luminance; Picture.Knots):
            // x the saturation, y z w the tint's R G B in stops.
            float4 _RLCamKnot0;
            float4 _RLCamKnot1;
            float4 _RLCamKnot2;
            float4 _RLCamKnot3;
            float4 _RLCamKnot4;
            float4 _RLCamKnot5;

            // The game's tonemapper, as the sky keeps it: x into Hable per unit of Y' (boost x middle
            // grey / luminance), y 1 / Hable at the white point, z 1 / gamma, w 1 when on (0: the
            // colour as it is); Hable's A B C D and E F.
            float4 _RLCamGame;
            float4 _RLCamGameFilmic;
            float4 _RLCamGameFilmic2;

            // COLOURED LIGHTS (2026-11-03): x the share (the Coloured lights row), y z the purity
            // (1 - min / max) over which a colour counts as a light's own (smoothstep), w a forced
            // emitter share for the tests (< 0: found from the light). An EMITTER is a pixel brighter
            // than all the light that reached it could make a white surface: the light buffer's copy
            // (IndirectLight, while _RLLightKept) + the ambient probe's mean. Its colour is shown
            // through the curve on its brightest channel, its hue and saturation kept (Picture.
            // ShowLight): a red tail light, a green signal, a neon sign stay their colour where the
            // picture pulled them toward white. Lit surfaces, the sky and greys are untouched.
            float4 _RLCamLights;
            sampler2D _RLLightCopy;
            float _RLLightKept;
            float _RLLightLdr;
            float4 _RLAmb[9];

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 uvDepth : TEXCOORD1;
            };

            v2f vert(appdata_img v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord.xy;
                o.uvDepth = v.texcoord.xy;
                // The source flipped on Direct3D (Unity manual, "Platform-specific rendering
                // differences"): the depth texture is not.
                #if UNITY_UV_STARTS_AT_TOP
                if (_MainTex_TexelSize.y < 0)
                    o.uvDepth.y = 1.0 - o.uvDepth.y;
                #endif
                return o;
            }

            // Picture.Curve: a luminance (scene linear, after the mixer) -> the screen's.
            float Curve(float y)
            {
                float h = ((y * y + _RLCamCurve.x * y + _RLCamCurve.y) / (y * y + _RLCamCurve.z * y + _RLCamCurve.w) - _RLCamCurve2.x) * _RLCamCurve2.y;
                return saturate(pow(max(h, 0.0), _RLCamCurve2.z));
            }

            // Picture.AtLevel on all four at once: straight between the knots, held past either end.
            float4 AtLevel(float stops)
            {
                float4 v = _RLCamKnot0;
                v += (_RLCamKnot1 - _RLCamKnot0) * saturate((stops + 8.0) / 2.0);
                v += (_RLCamKnot2 - _RLCamKnot1) * saturate((stops + 6.0) / 2.0);
                v += (_RLCamKnot3 - _RLCamKnot2) * saturate((stops + 4.0) / 1.5);
                v += (_RLCamKnot4 - _RLCamKnot3) * saturate((stops + 2.5) / 1.25);
                v += (_RLCamKnot5 - _RLCamKnot4) * saturate((stops + 1.25) / 1.25);
                return v;
            }

            // A scene colour as the game's tonemapper shows it (GameTonemap.Show on the CPU).
            float3 Game(float3 c)
            {
                float a = _RLCamGameFilmic.x, b = _RLCamGameFilmic.y, cc = _RLCamGameFilmic.z, d = _RLCamGameFilmic.w;
                float e = _RLCamGameFilmic2.x, f = _RLCamGameFilmic2.y;
                float y = max(dot(c, float3(0.3239, 0.6702, 0.1228)), 1e-6);
                float x = y * _RLCamGame.x;
                float hable = (x * (a * x + cc * b) + d * e) / (x * (a * x + b) + d * f) - e / f;
                float t = pow(max(hable * _RLCamGame.y, 0.0), _RLCamGame.z);
                // The wash round a bright sun (RealSky.cginc; none unless "Sun glare" sets it).
                return lerp(c, RLSkyWash(c * (t / y), c), step(0.5, _RLCamGame.w));
            }

            float4 frag(v2f i) : SV_Target
            {
                float4 src = tex2D(_MainTex, i.uv);
                float3 c = max(src.rgb, 0.0);

                float3 m = max(float3(dot(_RLCamRow0.xyz, c), dot(_RLCamRow1.xyz, c), dot(_RLCamRow2.xyz, c)), 0.0);
                float y = dot(m, float3(0.2126, 0.7152, 0.0722));
                float shown = Curve(y);
                float3 o = m * (shown / max(y, 1e-10));
                o = lerp(o, float3(Curve(m.r), Curve(m.g), Curve(m.b)), _RLCamCurve2.w);

                float4 k = AtLevel(log2(max(shown, 1e-6)));
                o = RLSaturate(o, k.x);
                float balance = log2(dot(exp2(k.yzw), float3(0.2126, 0.7152, 0.0722)));
                o *= exp2(k.yzw - balance);

                float l = dot(o, float3(0.2126, 0.7152, 0.0722));
                float top = max(o.r, max(o.g, o.b));
                if (top > 1.0)
                    o = lerp(l + (o - l) * ((1.0 - l) / max(top - l, 1e-6)), float3(1.0, 1.0, 1.0), step(1.0, l));
                o = saturate(o) * step(1e-10, y);

                // Coloured lights: an emitter's own colour, its hue kept (Picture.ShowLight).
                float maxc = max(c.r, max(c.g, c.b));
                float purity = 1.0 - min(c.r, min(c.g, c.b)) / max(maxc, 1e-10);
                float emit = _RLCamLights.w;
                if (emit < 0.0)
                {
                    float3 light = tex2D(_RLLightCopy, i.uvDepth).rgb;
                    light = _RLLightLdr > 0.5 ? -log2(max(light, 1e-30)) : light;
                    float lumLight = dot(light + max(_RLAmb[0].rgb, 0.0), float3(0.2126, 0.7152, 0.0722));
                    float lumColour = dot(c, float3(0.2126, 0.7152, 0.0722));
                    float sky = step(0.9999, Linear01Depth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, i.uvDepth)));
                    emit = saturate((lumColour - lumLight) / max(lumColour, 1e-10)) * _RLLightKept * (1.0 - sky);
                }
                float lights = _RLCamLights.x * emit * smoothstep(_RLCamLights.y, _RLCamLights.z, purity);
                float3 shownLight = c * (Curve(maxc) / max(maxc, 1e-10));
                o = lerp(o, shownLight, saturate(lights));

                return float4(lerp(o, Game(c), RLLutBypassSky(i.uvDepth)), src.a);
            }
            ENDCG
        }
    }
}
