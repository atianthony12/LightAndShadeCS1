// Test only (ReflectionCubeTest.cs): draws the GLOBAL _EnvironmentCubemap as the game's surfaces read
// it (not declared in Properties, which would hide the global), straight up.
Shader "Hidden/RealLightTest/Environment"
{
    SubShader
    {
        Tags { "Queue" = "Geometry" "RenderType" = "Opaque" }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            samplerCUBE _EnvironmentCubemap;

            float4 vert(float4 vertex : POSITION) : SV_POSITION
            {
                return UnityObjectToClipPos(vertex);
            }

            float4 frag() : SV_Target
            {
                return float4(texCUBE(_EnvironmentCubemap, float3(0.0, 1.0, 0.0)).rgb, 1.0);
            }
            ENDCG
        }
    }
}
