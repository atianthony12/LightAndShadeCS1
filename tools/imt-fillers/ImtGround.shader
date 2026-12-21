// The road under tools\test-imt-fillers.ps1's fillers: grey, legacy deferred, writing the stencil bit the game's roads and
// ground write (Ref 1, WriteMask 1) and their depth for the depth texture.
Shader "Hidden/RealLightTest/ImtGround"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        CGINCLUDE
        #include "UnityCG.cginc"
        struct v2f { float4 pos : SV_POSITION; float4 screen : TEXCOORD0; };
        v2f vert(appdata_base v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.screen = ComputeScreenPos(o.pos); return o; }
        ENDCG
        Pass
        {
            Tags { "LightMode" = "PrePassBase" }
            Stencil { Ref 1 WriteMask 1 Pass Replace }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(v2f i) : SV_Target { return float4(0.5, 1.0, 0.5, 1.0); }
            ENDCG
        }
        Pass
        {
            Tags { "LightMode" = "PrePassFinal" }
            ZWrite Off
            Stencil { Ref 1 WriteMask 1 Pass Replace }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_prepassfinal
            sampler2D _LightBuffer;
            float4 frag(v2f i) : SV_Target { return float4(tex2Dproj(_LightBuffer, UNITY_PROJ_COORD(i.screen)).rgb * 0.2, 1.0); }
            ENDCG
        }
        Pass
        {
            Tags { "LightMode" = "ShadowCaster" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 frag(v2f i) : SV_Target { return 0.0; }
            ENDCG
        }
    }
}
