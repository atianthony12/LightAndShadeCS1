// The real sky's light, drawn as a camera's skybox into a small cubemap
// (RealLight/Lighting/SkyLightCube.cs, Camera.RenderToCubemap) and published as the global
// _RLSkyLightCube for Real Glass's water to reflect in place of the map theme's cubemap (agreed with
// the Real Glass session, 2026-10-03). Along a direction d: the sky's light (SkyLight.cginc: without the
// sky's horizon look, toward the overcast sky under cloud) -- linear, game units, no Fresnel, no
// gain, no sun disc (Real Glass applies the water's reflectance and the light itself).
Shader "RealLight/SkyLightCube"
{
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }

        Pass
        {
            ZWrite Off
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"
            #include "SkyLight.cginc"

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 dir : TEXCOORD0;
            };

            v2f vert(float4 vertex : POSITION)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(vertex);
                o.dir = vertex.xyz;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float3 d = normalize(i.dir);
                return float4(RLUnderCloud(RLSkyLight(d), d.y), 1.0);
            }
            ENDCG
        }
    }
}
