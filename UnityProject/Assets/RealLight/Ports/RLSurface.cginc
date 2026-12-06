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
#endif
