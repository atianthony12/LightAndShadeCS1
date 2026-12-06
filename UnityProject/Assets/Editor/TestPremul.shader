// Test only (not in the bundle): a see-through layer drawn as Volumetric Weather's clouds and
// Volumetric Explosions' smoke are -- premultiplied "over" (Blend One OneMinusSrcAlpha), writing its
// coverage into the frame's alpha. SkyLutShaderTest's coverage case.
Shader "Hidden/RealLightTest/Premul"
{
    Properties { _Colour ("", Color) = (1, 0.2, 0.1, 0.6) }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" }
        Pass
        {
            ZWrite Off Cull Off
            Blend One OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 _Colour;
            float4 vert(float4 v : POSITION) : SV_POSITION { return UnityObjectToClipPos(v); }
            float4 frag() : SV_Target { return float4(_Colour.rgb * _Colour.a, _Colour.a); }
            ENDCG
        }
    }
}
