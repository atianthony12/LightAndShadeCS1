// The softer horizon (Horizon.SoftWeight has the law and why; the CPU evaluates the same and
// tools\test-horizon-shader.ps1 checks the two agree): how far what the game drew at `to` (from the
// camera, world metres) is blended into the sky below the horizon. Read by Horizon.shader, which draws
// it, and by LutBypass.cginc, which keeps the city's curve off it by the same weight.
// eye: the camera's x and z; height: it above the sea (m); halfSide: half the map's side (m); softness: the row (0: exactly 0).
// A band under the line where the map ends, as high in the picture from any height: by the angle between the ray and
// the line to the map's edge in that azimuth. The depth holds the seabed under the game's water (its surface only where Real
// Glass puts it there, and on Metal): the line is the sea's, and over the bed's last stretch before the map's edge the
// bed's own, where what is drawn ends.
// Never further in from the map's edge than RL_SOFT_REACH metres of the sea's surface: from low over it nearly all the sea lies
// that close under the line, also what is in front of a city.
// Only what lies on the sea or just over it (RL_SOFT_LOW .. RL_SOFT_HIGH metres above its level, to none): the mountains and
// the far land keep their colours.
#ifndef REALLIGHT_HORIZON_SOFT
#define REALLIGHT_HORIZON_SOFT

#define RL_SOFT_WIDTH 0.01
#define RL_SOFT_NEAR 3000.0
#define RL_SOFT_REACH 3000.0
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

    // Under the line: the tangent of the angle from the ray down to the point up to the one to the edge at the same level.
    float square = max(dot(to.xz, to.xz), 1.0);
    float down = max(-to.y, 0.0);
    float surface = height / max(down, height);
    float bed = lerp(surface, 1.0, smoothstep(RL_SOFT_BED, 1.0, r));
    float edge = r * bed * max(down, height);
    float under = max(down - edge, 0.0) * sqrt(square) / (square + down * edge);
    float x = under / (RL_SOFT_WIDTH * max(softness, 1.0e-3));

    // None of it further in from the edge, along the ray, and less of it near the camera: on the sea's level.
    float inside = sqrt(square) * max(1.0 / max(r, 1.0e-4) - bed, 0.0);
    float reach = 1.0 - smoothstep(0.0, RL_SOFT_REACH, inside);
    float away = saturate(dot(to, to) * surface * surface / (RL_SOFT_NEAR * RL_SOFT_NEAR));
    float w = saturate((exp(-min(x * x, 80.0)) * away * away * reach - RL_SOFT_CUT) / (1.0 - RL_SOFT_CUT));
    return w * (1.0 - land) * step(1.0e-6, softness);
}

#endif
