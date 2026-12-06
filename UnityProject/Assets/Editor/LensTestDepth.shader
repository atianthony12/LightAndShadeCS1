// The lens test's depth (LensShaderTest.cs): the scene drawn with this as the replacement shader writes its raw
// depth (the fragment's z in 0..1, as the depth buffer holds it) into red, and that picture is bound as the
// camera's depth texture for the passes that read it.
Shader "RealLight/Test/Depth"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Cull Off
        ZWrite On
        ZTest LEqual

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"

            struct v2f
            {
                float4 pos : SV_POSITION;
            };

            v2f vert(appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                return float4(i.pos.z, 0.0, 0.0, 1.0);
            }
            ENDCG
        }
    }
}
