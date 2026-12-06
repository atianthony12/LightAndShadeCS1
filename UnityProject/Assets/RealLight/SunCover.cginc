// The cover the sun's beam meets, from the see-through layers' cover the frame holds (_RLCover,
// RealLight/SkyCover): Volumetric Weather draws a far cloud faded into the distance by letting the sky
// behind through a share of it (its haze in front, or its soft end), and that share never lets the
// sun's beam through the cloud (2026-11-15, the author: at sunset with curved clouds the sun showed in
// front of them). The share along the sun's line is worked out on the CPU (RealLight/Lighting/
// CloudFade.cs, from VW's material) and the cover divided by what is left of it, at most x 4
// (CloudFade.LeastKept). Read by Sky.shader passes 1 and 3 and SunGlare.shader only: the picture's
// grading keeps the cover as read (the faded share IS sky in the picture). Unset (0): the cover as read.
#ifndef RL_SUN_COVER
#define RL_SUN_COVER

float _RLCloudFadedAtSun;

float RLSunCover(float cover)
{
    return saturate(cover / max(1.0 - saturate(_RLCloudFadedAtSun), 0.25));
}

#endif
