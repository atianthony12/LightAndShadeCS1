// Test only (ReflectionCubeTest.cs): a skybox writing its own direction, so a cube rendered with it
// tells which direction each texel of another cube rendered the same way holds.
Shader "Hidden/RealLightTest/CubeDirection"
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
            #include "UnityCG.cginc"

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
                return float4(normalize(i.dir), 1.0);
            }
            ENDCG
        }
    }
}
