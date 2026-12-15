// The Cubemap sky's cube for Real Glass's water (2026-12-13, the author: "the sea becomes instantly too dark"): the environment
// cubemap (a cubemap mod's) copied as it is into RealLight/Lighting/SkyLightCube.cs's published cube, drawn face by face by
// CubeFaces (never as a camera's skybox), so the water reflects the sky that is shown (RealLight/Sky pass 6 draws that cube raw),
// read at the mip that matches the small cube (_RLCubeCopy.x) so a big cube does not alias into it. Its own shader, not a second
// pass of RealLight/SkyLightCube: a camera's skybox draws every pass of its material (the camera path where CubeFaces is untested).
Shader "RealLight/CubeCopy"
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

            samplerCUBE _EnvironmentCubemap;
            float4 _RLCubeCopy;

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
                return float4(texCUBElod(_EnvironmentCubemap, float4(i.dir, _RLCubeCopy.x)).rgb, 1.0);
            }
            ENDCG
        }
    }
}
