// The real sky's LIGHT (RealLight/Lighting/Horizon.cs evaluates the same on the CPU): the sky's light
// cube Real Glass's water reflects (SkyLightCube.shader). GLOBALS, set every frame by RealLight's
// controller while the real sky is drawn.
#ifndef REALLIGHT_SKYLIGHT_INCLUDED
#define REALLIGHT_SKYLIGHT_INCLUDED

#include "RealSky.cginc"

// rgb: the clouds' colour x the overcast sky's light on the level (E / pi, as the sky is drawn);
// w: the cover.
float4 _RLSeaCloud;

// The sky along d as a mirror shows it (Real Glass's water reflects this cube): the sky AS DRAWN -- the model's own
// (since 2026-11-14, when its horizon-brightness look went), through the Cinematic look's RLSkyStyled when that is on
// (2026-11-20): a reflection is an image of the sky above it, not its light.
float3 RLSkyLight(float3 d)
{
    return RLSkyColour(d);
}

// Under cloud, toward the CIE standard overcast sky (Moon & Spencer 1942; CIE S 011 type 1): L(h) =
// Lz (1 + 2 sin h) / 3 with Lz = 9/7 E/pi -- a third as bright at the horizon as overhead, where the
// clear sky is brighter there.
float3 RLUnderCloud(float3 c, float sinElevation)
{
    float3 overcast = _RLSeaCloud.rgb * (3.0 * (1.0 + 2.0 * saturate(sinElevation)) / 7.0);
    return lerp(c, overcast, saturate(_RLSeaCloud.w));
}

#endif
