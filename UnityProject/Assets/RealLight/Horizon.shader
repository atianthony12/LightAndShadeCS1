// The sky below the horizon and the map's edge fading into it (RealLight/Lighting/Horizon.cs has the
// model and its sources; the CPU evaluates the same formulas and the editor test checks the two
// agree). Drawn from a command buffer AFTER the opaque image effects -- so the game's fog, whose
// horizon band fills everything below the horizon with its own colour, lies under it -- and before
// anything transparent (Volumetric Weather's clouds) and the colour LUT, which draw over it. A cube
// round the camera (each pixel gets its world direction), the depth test off; the camera's depth
// texture tells what the game drew:
//   - nothing, below the horizon: the colour below the horizon (Beyond), fully;
//   - nothing, above it: left alone (the real sky is there already);
//   - something, in the map's last _RLHorizonGeom.z metres before its edge (or past it): faded into
//     Beyond along the same ray, so the edge and what lies past it meet without a line.
//   - and before that, the sea (not the land) blended into it in a band under the line (HorizonSoft.cginc, _RLHorizonLook.z: the
//     row "Horizon softness", 2026-12-20), so the horizon is a gradient, not a line.
// All x the day weight (the real sky's opacity).
Shader "RealLight/Horizon"
{
    CGINCLUDE
    #include "UnityCG.cginc"
    #include "RealSky.cginc"
    #include "HorizonSoft.cginc"

    UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);

    // x: height at Refresh (for older bundles only); y: half the map's side; z: the edge's fade (m in
    // from the edge); w: the Earth's radius.
    float4 _RLHorizonGeom;

    // x: the look (0 a ground under the haze, 1 the sky carried on); y: opacity (the day weight). z: the softness (0: none);
    // w: sea level (world y). The camera may have moved since Refresh set the uniforms.
    float4 _RLHorizonLook;

    // rgb: the ground's light (Horizon.Ground).
    float4 _RLHorizonGround;

    // As the air's _RLAirSigma: the haze's and the clean air's extinction at sea level (per m),
    // 1 / their scale heights.
    float4 _RLHorizonAir;

    struct v2f
    {
        float4 pos : SV_POSITION;
        float3 dir : TEXCOORD0;
        float4 screen : TEXCOORD1;
    };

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
        o.dir = vertex.xyz;
        o.screen = ComputeScreenPos(o.pos);
        return o;
    }

    // Air.OpticalDepth: a straight ray from height y0 to y1 over this distance, exponential air.
    float OpticalDepth(float y0, float y1, float distance, float inverseHeight)
    {
        y0 = max(y0, 0.0);
        y1 = max(y1, 0.0);
        float dy = y1 - y0;
        float e0 = exp(-y0 * inverseHeight);
        float slant = distance * (e0 - exp(-y1 * inverseHeight)) / (dy * inverseHeight);
        return abs(dy) < 1.0 ? distance * e0 : slant;
    }

    // Horizon.Colour: what lies along d past the map.
    float3 Beyond(float3 d, float h)
    {
        // Above the horizon the sky; below it the sky carried on (its height mirrored), or -- the
        // haze's look -- the horizon's colour in this azimuth (the sky's height clamped at 0).
        bool carried = _RLHorizonLook.x > 0.5;
        float sine = d.y >= 0.0 ? d.y : (carried ? -d.y : 0.0);
        float3 sky = RLSkyColourAt(d, sine);
        // The Cinematic look's navy floor and city glow as pass 5 puts them over the sky above eye level (RealSky.cginc's
        // RLSkyFloorAdded; 0 unless that pass is drawn): no line at eye level (2026-11-21).
        sky += RLSkyFloorAdded(sky, sine, d);
        float transmittance = 0.0;
        if (d.y < 0.0 && !carried)
        {
            float R = _RLHorizonGeom.w;
            float k = h + R;
            float c = h * (h + 2.0 * R);
            float dip = sqrt(c) / k;
            if (-d.y > dip)
            {
                float t = c / (-k * d.y + sqrt(max(0.0, k * k * d.y * d.y - c)));
                float tau = _RLHorizonAir.x * OpticalDepth(h, 0.0, t, _RLHorizonAir.z) + _RLHorizonAir.y * OpticalDepth(h, 0.0, t, _RLHorizonAir.w);
                // Eased in past the true horizon (Horizon.GroundEase): the straight ray's haze leaves
                // ~2% of the ground there, which would draw a line.
                transmittance = exp(-tau) * min(1.0, (-d.y - dip) / 0.005);
            }
        }

        return _RLHorizonGround.rgb * transmittance + sky * (1.0 - transmittance);
    }
    ENDCG

    SubShader
    {
        // Premultiplied; the target's alpha is left as it was.
        Pass
        {
            ZWrite Off
            ZTest Always
            Cull Off
            Blend One OneMinusSrcAlpha, Zero One

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5

            float4 frag(v2f i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float2 uv = i.screen.xy / i.screen.w;
                float raw = SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(uv, 0.0, 0.0));

                float height = max(_WorldSpaceCameraPos.y - _RLHorizonLook.w, 1.0);
                float w;
                if (Linear01Depth(raw) > 0.9999)
                {
                    // Nothing drawn: above the horizon the real sky is there already.
                    if (d.y >= 0.0)
                        return float4(0.0, 0.0, 0.0, 0.0);
                    w = 1.0;
                }
                else
                {
                    // Something drawn: how near the map's edge it stands.
                    float3 forward = -normalize(UNITY_MATRIX_V[2].xyz);
                    float distance = LinearEyeDepth(raw) / max(dot(d, forward), 1e-3);
                    float2 p = _WorldSpaceCameraPos.xz + d.xz * distance;
                    float outside = max(abs(p.x), abs(p.y)) - _RLHorizonGeom.y;
                    w = smoothstep(-max(1.0, _RLHorizonGeom.z), 0.0, outside);
                    w += (1.0 - w) * RLHorizonSoft(_WorldSpaceCameraPos.xz, height, d * distance, _RLHorizonGeom.y, _RLHorizonLook.z);
                }

                float a = w * _RLHorizonLook.y;
                if (a <= 0.0)
                    return float4(0.0, 0.0, 0.0, 0.0);

                return float4(Beyond(d, height) * a, a);
            }
            ENDCG
        }
    }
}
