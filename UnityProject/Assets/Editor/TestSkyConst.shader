// Test only (not in the bundle): a skybox of one colour (_Const, linear, set as a vector), in the game's skybox's place
// under RealLight/Sky's pass 5 (SkyStyleShaderTest: the night base adds base - glow over what the skybox drew).
Shader "Hidden/RealLightTest/SkyConst"
{
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }
        Pass
        {
            ZWrite Off Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 _Const;
            float4 vert(float4 v : POSITION) : SV_POSITION { return UnityObjectToClipPos(v); }
            float4 frag() : SV_Target { return float4(_Const.rgb, 1.0); }
            ENDCG
        }
    }
}
