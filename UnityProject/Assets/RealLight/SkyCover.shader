// How much of each pixel the see-through layers cover (Volumetric Weather's clouds, Volumetric
// Explosions' smoke, anything drawn "premultiplied over": Blend One OneMinusSrcAlpha), read from the
// frame's own alpha, so the colour LUT can grade them over the sky as it grades them over the city
// (RealLight/SkyLut; RealLight/Lighting/SkyLut.cs draws these passes). Before the transparent queue
// the frame's alpha o is saved (pass 0) and zeroed (pass 1); every premultiplied layer then leaves
// alpha = 1 - prod(1 - a_i), its coverage, which is copied out (pass 0) before the alpha is put back
// as a + o (1 - a) (pass 2) -- the value it would have had had it never been zeroed -- so nothing
// after sees a change. Probed in Unity 5.6 (2026-10-02): CameraTarget reads and writes the HDR
// buffer at BeforeForwardAlpha / AfterForwardAlpha (CurrentActive cannot be read there), the
// coverage lines up with the depth texture, the picture comes out unchanged.
Shader "RealLight/SkyCover"
{
    Properties
    {
        _MainTex ("", 2D) = "" {}
    }

    CGINCLUDE
    #include "UnityCG.cginc"

    sampler2D _MainTex;

    float4 CopyAlpha(v2f_img i) : SV_Target
    {
        float a = tex2D(_MainTex, i.uv).a;
        return float4(a, a, a, a);
    }

    float4 Zero(v2f_img i) : SV_Target
    {
        return float4(0.0, 0.0, 0.0, 0.0);
    }

    float4 Restore(v2f_img i) : SV_Target
    {
        return float4(0.0, 0.0, 0.0, tex2D(_MainTex, i.uv).r);
    }
    ENDCG

    SubShader
    {
        // 0: the source's alpha into every channel (a one-channel target keeps R).
        Pass
        {
            ZTest Always Cull Off ZWrite Off

            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment CopyAlpha
            #pragma target 3.5
            ENDCG
        }

        // 1: alpha := 0, the colour untouched.
        Pass
        {
            ZTest Always Cull Off ZWrite Off
            ColorMask A

            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment Zero
            #pragma target 3.5
            ENDCG
        }

        // 2: alpha := a + o (1 - a), o = the saved alpha (the source's R), the colour untouched.
        Pass
        {
            ZTest Always Cull Off ZWrite Off
            ColorMask A
            Blend Zero One, OneMinusDstAlpha One

            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment Restore
            #pragma target 3.5
            ENDCG
        }
    }

    Fallback Off
}
