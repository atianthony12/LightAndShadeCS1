// The real sky as RealSky.cginc gives it (RLSkyColourAt: the model, its look) for directions handed
// in, one pixel each: tools\test-atmosphere.ps1 compares them with RealSky.ColourAt on the CPU
// (AtmosphereShaderTest). Not in the mod's bundle.
Shader "Hidden/RealLightTest/AtmoSky"
{
    CGINCLUDE
    #include "UnityCG.cginc"
    #include "../RealLight/RealSky.cginc"

    float4 _Dirs[64]; // xyz: the direction (world), w: the height it is drawn at (cos theta)

    struct v2f { float4 pos : SV_POSITION; };
    v2f vert(float4 v : POSITION) { v2f o; o.pos = UnityObjectToClipPos(v); return o; }

    float4 frag(v2f i) : SV_Target
    {
        int k = (int)i.pos.x;
        return float4(RLSkyColourAt(normalize(_Dirs[k].xyz), _Dirs[k].w), 1.0);
    }
    ENDCG

    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass { CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            ENDCG }
    }
}
