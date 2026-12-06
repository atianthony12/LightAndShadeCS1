// The bench's read of whichever texture is bound as _CameraDepthTexture, as eye depth (UnjitterTest:
// the camera's own back after the see-through queue). Not in the mod's bundle.
Shader "Hidden/RealLightBench/DepthRead"
{
    SubShader
    {
        Pass
        {
            ZTest Always ZWrite Off Cull Off

            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D_float _CameraDepthTexture;

            float4 frag(v2f_img i) : SV_Target
            {
                return float4(LinearEyeDepth(tex2D(_CameraDepthTexture, i.uv).r), 0.0, 0.0, 1.0);
            }
            ENDCG
        }
    }
}
