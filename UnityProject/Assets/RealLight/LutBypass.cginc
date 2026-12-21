// What keeps its colour through the colour LUT (RealLight/SkyLut) and through Real Light's picture
// (RealLight/Camera, which keeps the game's own tonemapper there): the sky, found by the depth at the
// far plane as the game's fog and Real Light's air find it, by the global _RLSkyLutBypass (the real
// sky's day weight; 0 leaves both shaders their own everywhere); while Real Light's horizon is drawn
// (_RLEdgeFade), what the game drew in the map's last metres before its edge, as far as it is faded
// into the sky below the horizon (Horizon.shader) -- its world position from the depth and
// _RLViewRay0-3, the camera's four corner rays (SkyLut.cs, every frame; the first two's w the
// camera's x and z); and not what the see-through layers cover over the sky (_RLCover: clouds,
// smoke -- RealLight/SkyCover reads it from the frame's alpha), graded as they are over the city.
#ifndef REALLIGHT_LUT_BYPASS
#define REALLIGHT_LUT_BYPASS

#include "HorizonSoft.cginc"

sampler2D_float _CameraDepthTexture;
float _RLSkyLutBypass;

// The camera's corner rays (world, to the far plane): bottom-left, bottom-right, top-left,
// top-right of the screen; w of the first three: the camera's x, z and y.
float4 _RLViewRay0;
float4 _RLViewRay1;
float4 _RLViewRay2;
float4 _RLViewRay3;

// x: half the map's side; y: how far in from its edge what was drawn is faded into the distance
// (0: off -- only the sky keeps its colour). z: the softer horizon (HorizonSoft.cginc; 0: none); w: the sea's level (world y).
float4 _RLEdgeFade;

// The see-through layers' coverage (R, 0..1), the depth texture's way up; read only while
// _RLCoverOn is 1 (unbound, a sampler gives grey).
sampler2D _RLCover;
float _RLCoverOn;

// How much of what covers the sky takes Real Light's picture, the city's curve, in RealLight/Camera
// (0..1, CloudLight.PictureShare by the sun's height); the rest takes the sky's, the game's
// tonemapper. All of it by day: the game's tonemapper keeps a colour's ratios exactly and ends in a
// hard white, so clouds lit by the warm sun stayed tan and dull (the author, 2026-10-26: "too dark
// now during the day", and brighter in Volumetric Weather they "lose any and all detail"); none
// through the twilight: there the picture's toe and per-channel shoulder on the clouds, against the
// game's tonemapper on the sky behind them, made a dim cloud at 0.02 code 7 against 61 ("way too
// black" after sunset) and a sunlit orange one peach-yellow against deep orange before it.
float _RLCoverPicture;

// The see-through layers' coverage at this pixel (0 while none is read).
float RLCoverAt(float2 uvDepth)
{
    return _RLCoverOn > 0.5 ? saturate(tex2D(_RLCover, uvDepth).r) : 0.0;
}

// How far what was drawn at this pixel is faded into the distance, as Horizon.shader fades it: by the map's
// edge and by the softer horizon (nothing while the edge fade is off). depth: its Linear01Depth.
float RLEdgeFaded(float2 uvDepth, float depth)
{
    float w = 0.0;
    [branch]
    if (_RLEdgeFade.y > 0.0)
    {
        // The far-plane ray x Linear01Depth: the point drawn (the corner rays' interpolation is
        // linear on the far plane, as the depth is along the view axis).
        float3 to = lerp(lerp(_RLViewRay0.xyz, _RLViewRay1.xyz, uvDepth.x), lerp(_RLViewRay2.xyz, _RLViewRay3.xyz, uvDepth.x), uvDepth.y) * depth;
        float2 eye = float2(_RLViewRay0.w, _RLViewRay1.w);
        float2 p = eye + to.xz;
        w = smoothstep(-_RLEdgeFade.y, 0.0, max(abs(p.x), abs(p.y)) - _RLEdgeFade.x);
        w += (1.0 - w) * RLHorizonSoft(eye, max(_RLViewRay2.w - _RLEdgeFade.w, 1.0), to, _RLEdgeFade.x, _RLEdgeFade.z);
    }
    return w;
}

// How far this pixel keeps its colour in RealLight/Camera: as RLLutBypass, but what covers the sky
// only on the share _RLCoverPicture leaves to the picture -- the rest of it takes the sky's curve.
float RLLutBypassSky(float2 uvDepth)
{
    float depth = Linear01Depth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uvDepth));
    float w = depth <= 0.9999 ? RLEdgeFaded(uvDepth, depth) : 1.0;

    return _RLSkyLutBypass * w * (1.0 - RLCoverAt(uvDepth) * saturate(_RLCoverPicture));
}

// How far this pixel keeps its colour: the bypass on the sky; on what was drawn, by how far it is
// faded into the distance at the map's edge (nothing while the edge fade is off).
float RLLutBypass(float2 uvDepth)
{
    float depth = Linear01Depth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uvDepth));
    float w = depth <= 0.9999 ? RLEdgeFaded(uvDepth, depth) : 1.0;

    return _RLSkyLutBypass * w * (1.0 - RLCoverAt(uvDepth));
}

#endif
