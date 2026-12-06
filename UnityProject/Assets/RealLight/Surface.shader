// What each pixel IS, for the DLSS 5 capture (RealLight/Capture/SurfaceShot.cs): the surface's
// world normal and its distance, from the camera's depth texture alone. Drawn once a shot from a
// command buffer into a render texture of its own (never the screen), as a cube round the camera
// like the air, so the screen position comes from ComputeScreenPos. Each pixel's world position is
// the camera's plus its ray x its eye depth; the ray comes from the camera's axes, passed in
// (_RLSurfForward, _RLSurfRight = right x tan(fov/2) x aspect, _RLSurfUp = up x tan(fov/2)), so a
// neighbour's position is as exact as the pixel's own. The normal is the cross product of the
// nearer neighbour on each axis (the one whose depth jumps least: no smear across a silhouette),
// turned toward the camera. Out: rgb = normal x 0.5 + 0.5, a = log2(distance in m) / 15 (1 m ..
// 32 km); the sky (nothing drawn) = (0.5, 0.5, 0.5, 1): no normal.
Shader "RealLight/Surface"
{
    SubShader
    {
        Pass
        {
            ZWrite Off
            ZTest Always
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"

            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);

            float4 _RLSurfForward;
            float4 _RLSurfRight;
            float4 _RLSurfUp;
            // xy: one texel of this target in uv.
            float4 _RLSurfTexel;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 screen : TEXCOORD0;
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
                o.screen = ComputeScreenPos(o.pos);
                return o;
            }

            // The world position at uv, relative to the camera; w = 1 where something is drawn.
            float4 At(float2 uv)
            {
                float raw = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv);
                float3 ray = _RLSurfForward.xyz + _RLSurfRight.xyz * (uv.x * 2.0 - 1.0) + _RLSurfUp.xyz * (uv.y * 2.0 - 1.0);
                return float4(ray * LinearEyeDepth(raw), Linear01Depth(raw) < 0.9999 ? 1.0 : 0.0);
            }

            float4 frag(v2f i) : SV_Target
            {
                float2 uv = i.screen.xy / i.screen.w;
                float4 p = At(uv);
                if (p.w < 0.5)
                    return float4(0.5, 0.5, 0.5, 1.0);

                // A neighbour off the picture or on the sky is never the one taken.
                float2 tx = float2(_RLSurfTexel.x, 0.0), ty = float2(0.0, _RLSurfTexel.y);
                float4 xpa = At(uv + tx), xma = At(uv - tx), ypa = At(uv + ty), yma = At(uv - ty);
                float3 xp = xpa.xyz - p.xyz, xm = p.xyz - xma.xyz;
                float3 yp = ypa.xyz - p.xyz, ym = p.xyz - yma.xyz;
                // The minus side's "not usable" as a float, never a bool negated: Unity 5.6's OpenGL translation
                // writes `!b` as `~int(b) * int(0xffffffffu)`, never 0 (GLSL's int(true) is 1) -- on OpenGL Core the
                // plus side was taken wherever usable, even where the minus side was nearer (2026-12-05).
                bool xpOk = uv.x + tx.x < 1.0 && xpa.w > 0.5, ypOk = uv.y + ty.y < 1.0 && ypa.w > 0.5;
                float xmOff = (uv.x - tx.x > 0.0 && xma.w > 0.5) ? 0.0 : 1.0;
                float ymOff = (uv.y - ty.y > 0.0 && yma.w > 0.5) ? 0.0 : 1.0;
                float3 dx = (xpOk && (xmOff > 0.5 || dot(xp, xp) < dot(xm, xm))) ? xp : xm;
                float3 dy = (ypOk && (ymOff > 0.5 || dot(yp, yp) < dot(ym, ym))) ? yp : ym;

                float3 n = normalize(cross(dy, dx));
                if (dot(n, p.xyz) > 0.0)
                    n = -n;

                float distance = length(p.xyz);
                return float4(n * 0.5 + 0.5, saturate(log2(max(distance, 1.0)) / 15.0));
            }
            ENDCG
        }
    }
}
