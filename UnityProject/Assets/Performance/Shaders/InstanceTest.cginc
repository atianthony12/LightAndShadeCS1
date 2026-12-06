// Real Light's instancing test (Profiling/InstancingTest.cs, InstancingGpuCheck.cs): one plain
// colour, shaded by a fixed light so a copy reads as a solid shape. Shared by InstanceTest.shader
// and InstanceTestBare.shader, which differ only in their names (and in what the bundle holds
// beside them: see PerformanceBundleBuilder.cs).
//
// Instancing as Unity 5.6 spells it (Editor\Data\CGIncludes\UnityInstancing.cginc):
// #pragma multi_compile_instancing in every pass (in the .shader), UNITY_VERTEX_INPUT_INSTANCE_ID
// in the vertex input, UNITY_SETUP_INSTANCE_ID(v) first in the vertex shader, which redefines
// unity_ObjectToWorld / unity_WorldToObject as per-instance arrays in the INSTANCING_ON variant.
// The variant without it (Graphics.DrawMesh) reads the one object matrix as usual.
#ifndef RLP_INSTANCE_TEST_INCLUDED
#define RLP_INSTANCE_TEST_INCLUDED

#include "UnityCG.cginc"

float4 _Color;

struct appdata
{
    float4 vertex : POSITION;
    float3 normal : NORMAL;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

// The colour lit from a fixed direction: 55% in shade, 100% facing it.
float4 RLPShade(float3 worldNormal)
{
    float light = 0.55 + 0.45 * saturate(dot(normalize(worldNormal), normalize(float3(0.35, 1.0, 0.2))));
    return float4(_Color.rgb * light, 1.0);
}

// ---- The forward pass: drawn in every rendering path (legacy deferred draws a shader that has
// no Prepass passes in its forward pass, after the lighting).
struct v2f
{
    float4 pos : SV_POSITION;
    float3 normal : TEXCOORD0;
};

v2f vert(appdata v)
{
    UNITY_SETUP_INSTANCE_ID(v);
    v2f o;
    o.pos = UnityObjectToClipPos(v.vertex.xyz);
    o.normal = UnityObjectToWorldNormal(v.normal);
    return o;
}

float4 frag(v2f i) : SV_Target
{
    return RLPShade(i.normal);
}

// ---- The shadow caster: Unity's own macros (they read v.vertex, v.normal and unity_ObjectToWorld,
// which UNITY_SETUP_INSTANCE_ID has made the instance's).
struct v2fShadow
{
    V2F_SHADOW_CASTER;
};

v2fShadow vertShadow(appdata v)
{
    UNITY_SETUP_INSTANCE_ID(v);
    v2fShadow o;
    TRANSFER_SHADOW_CASTER_NORMALOFFSET(o)
    return o;
}

float4 fragShadow(v2fShadow i) : SV_Target
{
    SHADOW_CASTER_FRAGMENT(i)
}

#endif
