// tools\test-cube-faces.ps1: a skybox shader shaped like RealLight/SkyReflection and RealLight/SkyLightCube (the direction is
// the vertex position, nothing of a camera), its colour a busy function of the direction, so a face drawn the wrong way
// round or flipped cannot match.
Shader "Hidden/RealLightTest/CubeDir"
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
            struct v2f { float4 pos : SV_POSITION; float3 dir : TEXCOORD0; };
            v2f vert(float4 vertex : POSITION) { v2f o; o.pos = UnityObjectToClipPos(vertex); o.dir = vertex.xyz; return o; }
            float4 frag(v2f i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float3 c = d * 0.5 + 0.5;
                c += 0.25 * sin(d * float3(23.0, 31.0, 17.0) + d.yzx * 11.0);
                return float4(c * 1.5, 1.0);
            }
            ENDCG
        }
    }
}
