// Test only (not in the bundle): stands in for the game's [ImageEffectOpaque] fog in
// HorizonShaderTest -- every pixel where nothing was drawn (the depth at the far plane) turns red, as
// the game's horizon band fills the void below the horizon with its fog colour.
Shader "Hidden/RealLightTest/Fog"
{
    Properties { _MainTex ("", 2D) = "" {} }
    SubShader
    {
        Pass
        {
            ZTest Always Cull Off ZWrite Off
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            sampler2D_float _CameraDepthTexture;
            float4 frag(v2f_img i) : SV_Target
            {
                float4 c = tex2D(_MainTex, i.uv);
                float d = Linear01Depth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, i.uv));
                return d > 0.9999 ? float4(1, 0, 0, c.a) : c;
            }
            ENDCG
        }
    }
}
