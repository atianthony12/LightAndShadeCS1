// Volumetric Weather's tree wind, COPIED from its Trees.cginc (repo VolumetricClouds,
// UnityProject/Assets/VolumetricClouds/Trees.cginc, 2026-10-30) so Real Light's instanced trees move
// as VW's own tree shader moves them while its "trees move in the wind" is on. VW itself is not
// changed: its Sky/TreeWind.cs sets the _VWTree* globals each frame and its TreeShaders.cs puts
// _VWTreeSize on each tree material, which TreeInstancer copies (CopyPropertiesFromMaterial).
// KEEP IN STEP WITH VW: when VW's wind maths change, copy them again (VWWindPoint and what it calls).
//
// The lean (Sousa, GPU Gems 3 ch. 16, the main bending), value-noise gusts drifting downwind, each
// tree's own sway in whole cycles of VW's clock, branches and leaves weighted by the vertex colour's
// alpha; every per-tree number from the tree's x, z and size. See VW's file for the full notes.
#ifndef RLP_VW_WIND_INCLUDED
#define RLP_VW_WIND_INCLUDED

float4 _VWTreeWind;    // x 1 = VW's wind, y the lean (radians), z the gust strength, w the flutter (m)
float4 _VWTreeWindDir; // xyz the way the wind blows (world, level, unit), w the clock 0..1
float4 _VWTreeGust;    // xy the gust field's drift (m), z 1 / its cell (m), w the sway's share of the lean
float4 _VWTreeClock;   // x the clock's period (s), y the share across the wind, z the branches' swing
float _VWTreeSize;     // the tree's size (m in its mesh), per material (VW's TreeShaders)

#define VW_GUST_TILE 128.0

uint2 VWPcg2d(uint2 v)
{
    v = v * 1664525u + 1013904223u;
    v.x += v.y * 1664525u;
    v.y += v.x * 1664525u;
    v = v ^ (v >> 16u);
    v.x += v.y * 1664525u;
    v.y += v.x * 1664525u;
    v = v ^ (v >> 16u);
    return v;
}

float VWHash(float2 cell)
{
    return (float)(VWPcg2d((uint2)cell).x >> 8u) * (1.0 / 16777216.0);
}

float VWValueNoise(float2 p, float tile)
{
    float2 i = floor(p);
    float2 f = p - i;
    float2 u = f * f * (3.0 - 2.0 * f);
    float2 i0 = i - tile * floor(i / tile);
    float2 i1 = i0 + 1.0;
    i1 = i1 >= tile ? i1 - tile : i1;
    float a = VWHash(i0);
    float b = VWHash(float2(i1.x, i0.y));
    float c = VWHash(float2(i0.x, i1.y));
    float d = VWHash(i1);
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

float VWGust(float2 xz)
{
    float2 p = (xz - _VWTreeGust.xy) * _VWTreeGust.z;
    float g = 0.65 * VWValueNoise(p, VW_GUST_TILE) + 0.35 * VWValueNoise(p * 2.5, VW_GUST_TILE * 2.5);
    return smoothstep(0.3, 0.75, g);
}

float2 VWPlacePhase(float2 xz)
{
    float2 turns = frac(float2(0.0113000 * xz.x - 0.0148014 * xz.y, 0.0084352 * xz.y + 0.0138465 * xz.x));
    float2 s = sin(6.2831853 * turns);
    return float2(
        frac(0.137 * xz.x + 0.211 * xz.y + 1.7 * s.x),
        frac(0.173 * xz.x - 0.119 * xz.y + 1.3 * s.y));
}

float VWSinTurns(float turns)
{
    return sin(6.2831853 * frac(turns));
}

// VW's wind on world point p of a tree whose base is b (see VW's Trees.cginc).
float3 VWWindPoint(float3 p, float3 b, float2 place, float height, float speed, float flutter, float3 n)
{
    // Wind covers the whole map uses open-ground wind even in sheltered areas.
    speed = _VWTreeClock.w > 0.5 ? 1.0 : speed;
    float H = max(height, 1.0);
    float k = clamp(speed, 0.0, 2.0) * pow(clamp(H * (1.0 / 12.0), 0.3, 1.0), 0.75);
    float gust = VWGust(place);
    float lean = _VWTreeWind.y * k;
    float mean = lean * max(0.0, 1.0 + _VWTreeWind.z * (2.0 * gust - 1.0));
    float stir = 0.5 + gust;

    float2 phase = VWPlacePhase(place);
    float clock = _VWTreeWindDir.w;
    float f0 = clamp(1.2 * rsqrt(H), 0.2, 0.9);
    float c = max(1.0, round(f0 * _VWTreeClock.x));
    float sway = 0.6 * VWSinTurns(c * clock + phase.x)
               + 0.3 * VWSinTurns(round(c * 1.618) * clock + phase.y)
               + 0.35 * VWSinTurns(max(1.0, round(c * 0.41)) * clock + phase.x + phase.y);
    float across = 0.7 * VWSinTurns(max(1.0, round(c * 0.87)) * clock + phase.y)
                 + 0.3 * VWSinTurns(round(c * 2.13) * clock + phase.x);

    float3 dir = _VWTreeWindDir.xyz;
    float3 side = float3(-dir.z, 0.0, dir.x);
    float3 r = p - b;
    float h = max(r.y, 0.0);
    float along = mean + lean * _VWTreeGust.w * stir * sway;
    float aside = lean * _VWTreeClock.y * stir * across;
    float3 bent = r + (dir * along + side * aside) * (h * h / H);
    bent *= sqrt(dot(r, r) / max(dot(bent, bent), 1e-8));

    float limb = flutter * saturate(h / (0.3 * H)) * (0.4 + 0.6 * saturate(length(r.xz) / (0.3 * H)));
    float spot = dot(r, float3(0.23, 0.17, 0.29));
    float b1 = VWSinTurns(round(c * 2.6) * clock + spot + phase.x);
    float b2 = VWSinTurns(round(c * 3.7) * clock + spot * 1.3 + phase.y);
    float b3 = VWSinTurns(round(c * 3.1) * clock - spot * 0.8 + phase.x + phase.y);
    bent += (dir * (0.3 + 0.5 * b1) + float3(0.0, 0.45 * b2, 0.0) + side * (0.35 * b3)) * (_VWTreeClock.z * H * k * stir * limb);

    float cl = max(1.0, round(clamp(f0 * 6.0, 1.8, 3.6) * _VWTreeClock.x));
    float leaf = dot(r, float3(0.61, 0.83, 0.47));
    float l1 = VWSinTurns(cl * clock + leaf + phase.x);
    float l2 = VWSinTurns(round(cl * 1.43) * clock + leaf * 0.7 + phase.y);
    float l3 = VWSinTurns(round(cl * 1.19) * clock - leaf * 1.3 + phase.x);
    bent += (n * l1 + side * (0.7 * l2) + float3(0.0, 0.5 * l3, 0.0) + dir * (0.25 + 0.35 * l2)) * (_VWTreeWind.w * flutter * k * (0.4 + 0.8 * gust));
    return b + bent;
}

#endif
