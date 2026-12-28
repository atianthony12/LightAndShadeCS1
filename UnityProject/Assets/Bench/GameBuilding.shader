// The light bench's stand-in for the game's building shader (Custom/Buildings/Building/Default,
// read off its compiled programs with tools\shaderdump.ps1 on 2026-10-24). The game draws with
// Unity's legacy deferred lighting: a first pass writes the world normal (the specular power,
// max(..., 1), lands as 1), Unity's own light shader adds the sun into _LightBuffer (linear with
// HDR, exp2(-light) without), and the final pass reads it back:
//
//   colour = (light.rgb + SH(normal)) x (diffuse + light.a x specular) + reflection + windows
//
// with SH(normal) the full L2 ambient evaluated per vertex (SHA, SHB, SHC, no max). Here the
// diffuse is one colour, the specular a constant (0: the bench reads diffuse light) and the
// reflection and windows are left out. No pass here is in the mod's bundle (BundleBuilder lists
// its shaders by name).
Shader "Hidden/RealLightBench/GameBuilding"
{
    Properties
    {
        _Color ("Diffuse", Color) = (1, 1, 1, 1)
        _SpecK ("Specular", Float) = 0
        // The normals' alpha: 1 as every game surface writes it (the specular power, max(..., 1)),
        // 0 as the game's trees do (Custom/Trees/Default and Group, dumped 2026-10-25).
        _NormalAlpha ("Normals alpha", Float) = 1
        // 2026-12-25: a bumpy surface, as the game's paving and soil write it: the normal tilted by up to this, anew every
        // 1.5 cm of the world (LampBench.RunCut).
        _Bumps ("Bumps", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" }

        Pass
        {
            Name "PREPASS"
            Tags { "LightMode" = "PrePassBase" }

            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 normal : TEXCOORD0;
                float3 world : TEXCOORD1;
            };

            float _NormalAlpha, _Bumps;

            v2f vert(appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                if (_Bumps > 0.0)
                {
                    float3 h = frac((floor(i.world / 0.015) + 0.5) * float3(0.1031, 0.1030, 0.0973));
                    h += dot(h, h.yxz + 33.33);
                    i.normal += _Bumps * (2.0 * frac((h.xxy + h.yxx) * h.zyx) - 1.0);
                }
                return float4(normalize(i.normal) * 0.5 + 0.5, _NormalAlpha);
            }
            ENDCG
        }

        Pass
        {
            Name "PREPASS"
            Tags { "LightMode" = "PrePassFinal" }
            ZWrite Off

            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile ___ UNITY_HDR_ON
            #include "UnityCG.cginc"

            sampler2D _LightBuffer;
            float4 _Color;
            float _SpecK;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 screen : TEXCOORD0;
                float3 sh : TEXCOORD1;
            };

            v2f vert(appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.screen = ComputeScreenPos(o.pos);
                o.sh = ShadeSH9(float4(UnityObjectToWorldNormal(v.normal), 1.0));
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float4 light = tex2Dproj(_LightBuffer, UNITY_PROJ_COORD(i.screen));
                #ifndef UNITY_HDR_ON
                light = -log2(light);
                #endif
                float3 diffuse = _Color.rgb + light.a * _SpecK;
                return float4((light.rgb + i.sh) * diffuse, 1.0);
            }
            ENDCG
        }

        // The game's shadow caster (the building shader's vs programs 49/84/90, 2026-10-24): Unity's
        // linear shadow bias FIVE times over, clamped to the near plane as Unity's, and NO normal
        // offset (the normal is not even read). The sun's bias is the game's formula, or Render It!'s
        // row when it is on (its postfix on UpdateLighting: 0 in 'REAL Light').
        Pass
        {
            Name "SHADOWCASTER"
            Tags { "LightMode" = "ShadowCaster" }

            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct v2f
            {
                float4 pos : SV_POSITION;
            };

            v2f vert(appdata_base v)
            {
                v2f o;
                float4 clip = UnityObjectToClipPos(v.vertex);
                #if defined(UNITY_REVERSED_Z)
                clip.z += clamp(unity_LightShadowBias.x * 5.0 / clip.w, -1.0, 0.0);
                float clamped = min(clip.z, clip.w * UNITY_NEAR_CLIP_VALUE);
                #else
                clip.z += saturate(unity_LightShadowBias.x * 5.0 / clip.w);
                float clamped = max(clip.z, clip.w * UNITY_NEAR_CLIP_VALUE);
                #endif
                clip.z = lerp(clip.z, clamped, unity_LightShadowBias.y);
                o.pos = clip;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                return 0;
            }
            ENDCG
        }
    }
}
