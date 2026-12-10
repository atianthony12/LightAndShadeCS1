// What every ported game shader says in the normals' alpha for RealLight/Materials. The channel's law is
// Materials.ChannelRoughness: below 0.5 thin, 1 says nothing; between them three bands of a sixth each, from 1
// down: a dielectric, bare metal, lacquer over paint, and in each band roughness 1 down to 0.1.
#ifndef RL_SURFACE_INCLUDED
#define RL_SURFACE_INCLUDED

float _RLBuildingChannel, _RLBuildingReflection;

// The game's mask 0..1 as a roughness: walls, roofs and props no smoother than RLWallRoughness, only what
// the mask marks as glass (from 0.7, Real Glass's threshold) goes smoother. The mask says how much a surface
// shines, not how flat it is, and a roof is one plane to the mesh where the real one is hundreds of curved
// tiles: at the mirror angle a smooth plane takes the whole sun at once and goes white (2026-11-06, the castle's
// roof at +5 stops, roughness 0.2). At 0.55 that peak is +0.8 stops on a mid albedo.
#define RLWallRoughness 0.55

// kind 0 dielectric, 1 metal, 2 lacquer.
float RLChannel(float kind, float roughness)
{
    return 1.0 - kind / 6.0 - (1.0 - roughness) / 0.9 * 0.16;
}

float RLChannelMask(float mask)
{
    float m = saturate(mask);
    float roughness = lerp(1.0 - (1.0 - RLWallRoughness) * saturate(m / 0.7), 0.2, smoothstep(0.7, 0.9, m));
    return RLChannel(0.0, roughness);
}

// Props: what the mask marks as glass on a building is, on a prop, nearly always bare metal: poles, rails, signs' frames.
float RLChannelProp(float mask)
{
    float m = saturate(mask);
    return m >= 0.7 ? RLChannel(1.0, lerp(0.55, 0.3, smoothstep(0.7, 0.9, m))) : RLChannelMask(m);
}

// A vehicle's paint is lacquer over colour: half the mask is already the clear coat's polish (roughness 0.15).
// From 0.8 a window (the game's and Real Glass's rule), a plain smooth dielectric.
float RLChannelPaint(float mask)
{
    float m = saturate(mask);
    float roughness = 1.0 - 0.85 * sqrt(saturate(m * 2.0));
    return m >= 0.8 ? RLChannel(0.0, 0.12) : roughness < 0.4 ? RLChannel(2.0, roughness) : RLChannel(0.0, roughness);
}

// The relief's two gates (the near buildings' Relief, a height guessed from the asset's own colour). Two kinds of
// asset went wrong with it: those whose own normal map already carries the detail got it twice (theirs + our
// guess), and lit signs and lettering read as relief. Each gate takes back part of the relief's share:
//   x: how much an asset's own normal turns ours off (0 none, 1 all), by the tilt that normal already has:
//      none from y, all from z (the length of its tangent-space xy, read from the XYS map);
//   w: how much a lit area turns it off (0 none, 1 all): the ACI map's illumination (its blue), none at 0.05,
//      all from 0.3. Its blue lights a pixel in both of the game's ways: under 0.48 a steady glow, over it a
//      window lit at night.
// Globals only, set by PortedMaterials.SetReliefGates: NEVER in a shader's Properties block (those stay the game's,
// default for default). Unset they read 0: no gate, the relief exactly as it was without them. The tilt thresholds
// are a first guess: a flat map's compression noise is ~0.02-0.04, a strong map 0.3-0.6.
float4 _RLReliefGates;
// Over 0.5 (and the relief on): the final pass tints in magenta what the gates took away (RLReliefDebugTint).
float _RLReliefDebug;

// 0 at from, 1 at to, smooth between. smoothstep's own 0 / 0 when to = from (unset globals) would be NaN, and on
// OpenGL NaN x 0 stays NaN: the divisor is held off 0, so x = 0 keeps the gate at exactly 1.
float RLRamp(float from, float to, float t)
{
    float x = saturate((t - from) / max(to - from, 1e-4));
    return x * x * (3.0 - 2.0 * x);
}

// The share of the relief the gates keep, 0..1. ownTilt: the length of the asset's own normal xy as the surface
// wears it (after the game takes it off the window panes, which get no relief anyway); lit: the ACI map's blue.
float RLReliefGate(float ownTilt, float lit)
{
    float own = 1.0 - _RLReliefGates.x * RLRamp(_RLReliefGates.y, _RLReliefGates.z, ownTilt);
    float glow = 1.0 - _RLReliefGates.w * RLRamp(0.05, 0.3, lit);
    return own * glow;
}

// The debug tint, for the final pass behind a branch on _RLReliefDebug: the albedo pulled toward magenta by the
// relief the gates took away, share x (1 - gate). Full magenta (80% of the way) = a surface that would have had the
// whole relief and the gates took all of it; no tint = relief kept in full, or none to begin with (glass, window
// panes, what is not built yet). In between: part taken.
float3 RLReliefDebugTint(float3 albedo, float share, float gate)
{
    float removed = saturate(share * (1.0 - gate));
    return lerp(albedo, float3(1.0, 0.0, 1.0), 0.8 * removed);
}
#endif
