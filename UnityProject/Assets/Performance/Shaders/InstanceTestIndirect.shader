// Real Light's instancing test: Graphics.DrawMeshInstancedIndirect. Each copy's place and turn
// come from a ComputeBuffer read as a StructuredBuffer, indexed by SV_InstanceID -- no Unity
// instancing macros and NO KEYWORDS, so there is no variant for a build to strip (ForestPainter's
// spike B T3 did the same in the editor; the 5.6 docs' vertex/fragment example too). Needs
// #pragma target 4.5 for StructuredBuffer (Direct3D 11, OpenGL Core 4.3+).
Shader "RealLight/Performance/InstanceTestIndirect"
{
    Properties
    {
        _Color ("Colour", Color) = (1, 0, 1, 1)
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("ZTest", Float) = 4
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }

    CGINCLUDE
    #include "UnityCG.cginc"

    float4 _Color;
    StructuredBuffer<float4> _RLPInstances;   // xyz: world position; w: turn about y, in radians

    struct appdata
    {
        float4 vertex : POSITION;
        float3 normal : NORMAL;
    };

    // The copy's world position and normal: turned about y by w (the turn
    // Matrix4x4.TRS(p, Quaternion.Euler(0, w in degrees, 0), Vector3.one) gives), then moved to p.
    void Place(appdata v, uint instance, out float3 wPos, out float3 wNormal)
    {
        float4 p = _RLPInstances[instance];
        float s, c;
        sincos(p.w, s, c);
        wPos = float3(c * v.vertex.x + s * v.vertex.z, v.vertex.y, c * v.vertex.z - s * v.vertex.x) + p.xyz;
        wNormal = float3(c * v.normal.x + s * v.normal.z, v.normal.y, c * v.normal.z - s * v.normal.x);
    }

    float4 RLPShade(float3 worldNormal)
    {
        float light = 0.55 + 0.45 * saturate(dot(normalize(worldNormal), normalize(float3(0.35, 1.0, 0.2))));
        return float4(_Color.rgb * light, 1.0);
    }

    struct v2f
    {
        float4 pos : SV_POSITION;
        float3 normal : TEXCOORD0;
    };

    v2f vert(appdata v, uint instance : SV_InstanceID)
    {
        v2f o;
        float3 wPos, wNormal;
        Place(v, instance, wPos, wNormal);
        o.pos = mul(UNITY_MATRIX_VP, float4(wPos, 1.0));
        o.normal = wNormal;
        return o;
    }

    float4 frag(v2f i) : SV_Target
    {
        return RLPShade(i.normal);
    }

    // ---- The shadow caster in world space (ForestPainter's spike helpers: Unity's
    // UnityClipSpaceShadowCasterPos and SHADOW_CASTER_FRAGMENT, without the object matrix).
    struct v2fShadow
    {
        float4 pos : SV_POSITION;
        float3 vec : TEXCOORD0;
    };

    v2fShadow vertShadow(appdata v, uint instance : SV_InstanceID)
    {
        v2fShadow o;
        float3 wPos, wNormal;
        Place(v, instance, wPos, wNormal);
    #ifdef SHADOWS_CUBE
        o.vec = wPos - _LightPositionRange.xyz;
        o.pos = mul(UNITY_MATRIX_VP, float4(wPos, 1.0));
    #else
        o.vec = 0;
        if (unity_LightShadowBias.z != 0.0)
        {
            float3 wLight = normalize(UnityWorldSpaceLightDir(wPos));
            float shadowCos = dot(wNormal, wLight);
            float shadowSine = sqrt(1.0 - shadowCos * shadowCos);
            wPos -= wNormal * (unity_LightShadowBias.z * shadowSine);
        }
        o.pos = UnityApplyLinearShadowBias(mul(UNITY_MATRIX_VP, float4(wPos, 1.0)));
    #endif
        return o;
    }

    float4 fragShadow(v2fShadow i) : SV_Target
    {
    #ifdef SHADOWS_CUBE
        return UnityEncodeCubeShadowDepth((length(i.vec) + unity_LightShadowBias.x) * _LightPositionRange.w);
    #else
        return 0;
    #endif
    }
    ENDCG

    SubShader
    {
        Tags { "Queue" = "Geometry" "RenderType" = "Opaque" }

        Pass
        {
            Name "FORWARD"
            Tags { "LightMode" = "ForwardBase" }
            ZTest [_ZTest]
            Cull [_Cull]

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            ENDCG
        }

        Pass
        {
            Name "SHADOWCASTER"
            Tags { "LightMode" = "ShadowCaster" }

            CGPROGRAM
            #pragma vertex vertShadow
            #pragma fragment fragShadow
            #pragma target 4.5
            #pragma multi_compile_shadowcaster
            ENDCG
        }
    }

    Fallback Off
}
