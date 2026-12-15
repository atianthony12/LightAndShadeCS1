// SMAA 1x for RealLight/Taa's passes 7-9 (Lighting/TemporalAA.cs, TaaEffect.SmaaFrame; 2026-12-13): Jimenez et al.'s SMAA 2.8
// (Smaa.cginc, verbatim, MIT) through its custom-language hooks, at the high preset (threshold 0.1, 16 search steps, 8
// diagonal, corner rounding 25). Every read is tex2Dlod (no gradients inside its loops and branches; the same reads on
// Direct3D 11, OpenGL Core and Metal). SMAA_RT_METRICS = the frame's own size, set per render (Dynamic Resolution's and
// Lumina's render too). The area texture (R, G) is filtered bilinear, the search texture point: TemporalAA.SmaaTextures.
#ifndef RL_SMAA_UNITY_INCLUDED
#define RL_SMAA_UNITY_INCLUDED

float4 _SmaaMetrics; // 1 / width, 1 / height, width, height of the frame
sampler2D _SmaaArea;
sampler2D _SmaaSearch;
sampler2D _SmaaBlend;

#define SMAA_RT_METRICS _SmaaMetrics
#define SMAA_CUSTOM_SL 1
#define SMAA_PRESET_HIGH 1
#define SMAATexture2D(tex) sampler2D tex
#define SMAATexturePass2D(tex) tex
#define SMAASampleLevelZero(tex, coord) tex2Dlod(tex, float4(coord, 0.0, 0.0))
#define SMAASampleLevelZeroPoint(tex, coord) tex2Dlod(tex, float4(coord, 0.0, 0.0))
#define SMAASampleLevelZeroOffset(tex, coord, offset) tex2Dlod(tex, float4((coord) + (offset) * SMAA_RT_METRICS.xy, 0.0, 0.0))
#define SMAASample(tex, coord) tex2Dlod(tex, float4(coord, 0.0, 0.0))
#define SMAASamplePoint(tex, coord) tex2Dlod(tex, float4(coord, 0.0, 0.0))
#define SMAASampleOffset(tex, coord, offset) tex2Dlod(tex, float4((coord) + (offset) * SMAA_RT_METRICS.xy, 0.0, 0.0))
#define SMAA_FLATTEN UNITY_FLATTEN
#define SMAA_BRANCH UNITY_BRANCH
#define SMAA_AREATEX_SELECT(sample) sample.rg
#define SMAA_SEARCHTEX_SELECT(sample) sample.r

#include "Smaa.cginc"

struct SmaaV2F
{
    float4 pos : SV_POSITION;
    float2 uv : TEXCOORD0;
    float2 pixcoord : TEXCOORD1;
    float4 offset0 : TEXCOORD2;
    float4 offset1 : TEXCOORD3;
    float4 offset2 : TEXCOORD4;
};

struct SmaaInput
{
    float4 vertex : POSITION;
    float4 texcoord : TEXCOORD0;
};

// A value that is not finite (a NaN or an infinity anywhere upstream) read as 0, by its bits (an integer mask: a comparison
// would be folded back into a select, which OpenGL's mix() keeps the NaN of).
float4 SmaaFinite(float4 v)
{
    uint4 bits = asuint(v);
    uint4 keep = min(0x7F800000u - (bits & 0x7F800000u), 1u) * 0xFFFFFFFFu;
    return asfloat(bits & keep);
}

// The luma SMAA compares, on a display-like scale: the picture here is linear (after Light and Shade's picture curve, before
// the tone), SMAA's threshold is meant for gamma-encoded values; the square root is close to that.
float SmaaLuma(float2 uv)
{
    float3 c = max(SmaaFinite(tex2Dlod(_MainTex, float4(uv, 0.0, 0.0))).rgb, 0.0);
    return sqrt(dot(c, float3(0.2126, 0.7152, 0.0722)));
}

SmaaV2F VertSmaaEdges(SmaaInput v)
{
    SmaaV2F o = (SmaaV2F)0;
    o.pos = UnityObjectToClipPos(v.vertex);
    o.uv = v.texcoord.xy;
    float4 offset[3];
    SMAAEdgeDetectionVS(o.uv, offset);
    o.offset0 = offset[0];
    o.offset1 = offset[1];
    o.offset2 = offset[2];
    return o;
}

// Pass 7: SMAA's luma edge detection (SMAALumaEdgeDetectionPS, step for step) on SmaaLuma; a pixel with no edge writes 0
// (SMAA discards it, which would need the target cleared first).
float4 FragSmaaEdges(SmaaV2F i) : SV_Target
{
    float2 threshold = float2(SMAA_THRESHOLD, SMAA_THRESHOLD);
    float L = SmaaLuma(i.uv);
    float Lleft = SmaaLuma(i.offset0.xy);
    float Ltop = SmaaLuma(i.offset0.zw);
    float4 delta;
    delta.xy = abs(L - float2(Lleft, Ltop));
    float2 edges = step(threshold, delta.xy);

    float Lright = SmaaLuma(i.offset1.xy);
    float Lbottom = SmaaLuma(i.offset1.zw);
    delta.zw = abs(L - float2(Lright, Lbottom));
    float2 maxDelta = max(delta.xy, delta.zw);

    float Lleftleft = SmaaLuma(i.offset2.xy);
    float Ltoptop = SmaaLuma(i.offset2.zw);
    delta.zw = abs(float2(Lleft, Ltop) - float2(Lleftleft, Ltoptop));
    maxDelta = max(maxDelta.xy, delta.zw);
    float finalDelta = max(maxDelta.x, maxDelta.y);

    edges.xy *= step(finalDelta, SMAA_LOCAL_CONTRAST_ADAPTATION_FACTOR * delta.xy);
    return float4(edges, 0.0, 0.0);
}

SmaaV2F VertSmaaWeights(SmaaInput v)
{
    SmaaV2F o = (SmaaV2F)0;
    o.pos = UnityObjectToClipPos(v.vertex);
    o.uv = v.texcoord.xy;
    float4 offset[3];
    float2 pixcoord;
    SMAABlendingWeightCalculationVS(o.uv, pixcoord, offset);
    o.pixcoord = pixcoord;
    o.offset0 = offset[0];
    o.offset1 = offset[1];
    o.offset2 = offset[2];
    return o;
}

// Pass 8: SMAA's blending weights from the edges (_MainTex here: TaaEffect blits the edges in), SMAA 1x (no subsample offsets).
float4 FragSmaaWeights(SmaaV2F i) : SV_Target
{
    float4 offset[3];
    offset[0] = i.offset0;
    offset[1] = i.offset1;
    offset[2] = i.offset2;
    return SMAABlendingWeightCalculationPS(i.uv, i.pixcoord, offset, _MainTex, _SmaaArea, _SmaaSearch, float4(0.0, 0.0, 0.0, 0.0));
}

SmaaV2F VertSmaaBlend(SmaaInput v)
{
    SmaaV2F o = (SmaaV2F)0;
    o.pos = UnityObjectToClipPos(v.vertex);
    o.uv = v.texcoord.xy;
    float4 offset;
    SMAANeighborhoodBlendingVS(o.uv, offset);
    o.offset0 = offset;
    return o;
}

// Pass 9: SMAA's neighbourhood blending of the frame (_MainTex) by the weights; nothing not finite and nothing below 0 out
// (the solver's history feeds back on it).
float4 FragSmaaBlend(SmaaV2F i) : SV_Target
{
    return max(SmaaFinite(SMAANeighborhoodBlendingPS(i.uv, i.offset0, _MainTex, _SmaaBlend)), 0.0);
}

#endif
