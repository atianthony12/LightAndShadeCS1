// The softer horizon (Horizon.Softness has the model and its source; the CPU evaluates the same and
// tools\test-horizon-shader.ps1 checks the two agree): how far what the game drew at `to` (from the
// camera, world metres) is hazed into the sky below the horizon. Read by Horizon.shader, which draws
// it, and by LutBypass.cginc, which keeps the city's curve off it by the same weight.
// eye: the camera's x and z; height: it above the sea (m); halfSide: half the map's side (m); softness: the row (0: exactly 0).
// The depth holds the seabed under the game's water (its surface only where Real Glass puts it there, and on Metal): what
// lies under the sea's level is taken where the ray meets that level, so the bed's relief does not show in the haze; over
// the bed's last stretch before the map's edge the bed itself, all sky at its edge, where what is drawn ends.
// Only what lies on the sea or just over it (RL_SOFT_LOW .. RL_SOFT_HIGH metres above its level, to none): the mountains and
// the far land keep their colours.
#ifndef REALLIGHT_HORIZON_SOFT
#define REALLIGHT_HORIZON_SOFT

#define RL_SOFT_STRENGTH 1.0
#define RL_SOFT_NEAR 3000.0
#define RL_SOFT_STEEP 0.1
#define RL_SOFT_CUT 0.005
#define RL_SOFT_BED 0.85
#define RL_SOFT_LOW 2.0
#define RL_SOFT_HIGH 15.0

float RLHorizonSoft(float2 eye, float height, float3 to, float halfSide, float softness)
{
    float land = smoothstep(RL_SOFT_LOW, RL_SOFT_HIGH, height + to.y);

    // How far along its line to the map's edge the point stands (1: on it).
    float2 room = max(halfSide - eye * (to.xz >= 0.0 ? 1.0 : -1.0), 1.0);
    float2 share = abs(to.xz) / room;
    float r = saturate(max(share.x, share.y));
    float surface = height / max(-to.y, height);
    r *= lerp(surface, 1.0, smoothstep(RL_SOFT_BED, 1.0, r));
    to *= surface;

    float square = max(dot(to, to), 1.0);
    float away = saturate(square / (RL_SOFT_NEAR * RL_SOFT_NEAR));
    away *= away;
    float down = max(-to.y, 0.0);
    float level = 1.0 / (1.0 + down * down / (square * RL_SOFT_STEEP * RL_SOFT_STEEP));
    float tau = RL_SOFT_STRENGTH * max(softness, 0.0) * r * r * r * r / max(1.0 - r, 1.0e-5) * away * level;
    return saturate((1.0 - exp(-tau) - RL_SOFT_CUT) / (1.0 - RL_SOFT_CUT)) * (1.0 - land);
}

#endif
