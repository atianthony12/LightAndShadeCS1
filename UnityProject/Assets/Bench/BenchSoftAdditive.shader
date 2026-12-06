// The bench's stand-in for the game's Custom/Particles/Additive (Soft) (read off its compiled
// SOFTPARTICLES_ON programs with tools\shaderdump.ps1 on 2026-10-30): the colour x its alpha x the
// soft fade saturate(_InvFade x (the scene's eye depth from _CameraDepthTexture at this pixel's
// screen position - its own eye depth)), added (Blend One One), in the see-through queue -- what
// Workshop 2722988384 draws as its lit interiors just behind its glass. Not in the mod's bundle.
Shader "Hidden/RealLightBench/SoftAdditive"
{
    Properties
    {
        _Color ("Colour", Color) = (1, 1, 1, 1)
        _InvFade ("Soft fade", Float) = 1
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }

        Pass
        {
            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull Off

            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float4 _Color;
            float _InvFade;
            sampler2D_float _CameraDepthTexture;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 screen : TEXCOORD0;
            };

            // COMPUTE_EYEDEPTH reads v.vertex.
            v2f vert(appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.screen = ComputeScreenPos(o.pos);
                COMPUTE_EYEDEPTH(o.screen.z);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float scene = LinearEyeDepth(tex2Dproj(_CameraDepthTexture, UNITY_PROJ_COORD(i.screen)).r);
                float fade = saturate(_InvFade * (scene - i.screen.z));
                return float4(_Color.rgb * (_Color.a * fade), _Color.a * fade);
            }
            ENDCG
        }
    }
}
