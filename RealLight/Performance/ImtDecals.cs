using UnityEngine;

namespace RealLight.Performance
{
    /// <summary>
    /// Intersection Marking Tool's flat fillers and crosswalks kept from blinking far away (2026-12-20).
    /// </summary>
    /// <remarks>
    /// THE CAUSE (its shader Custom/Marking dumped from its bundle; tools\test-imt-fillers.ps1 draws its own material): the
    /// decal finds each pixel's place in the world from the depth and unity_CameraProjection's _11 alone, without the terms
    /// the anti-aliasing's sub-pixel jitter puts in the projection. The place is then off by up to a pixel's width THERE --
    /// metres, some kilometres away -- another way each frame. It fades out from _Size.y / 4 to _Size.y / 2 above or below
    /// its middle: 1.25 m for a line (a box 5 m tall), 0.25 m for a flat filler or crosswalk (1 m tall), so far away those
    /// alone went in some frames and came back in others. Its box made taller by what the place can be off keeps it
    /// whole; near, where that is centimetres, it is IMT's own.
    /// The sums only (Unity 5.6 compiles this file in that test); <see cref="ImtDecalPatch"/> puts them in IMT.
    /// </remarks>
    public static class ImtDecals
    {
        /// <summary>A pixel's height at 1 m in the last picture the anti-aliasing jittered (m); 0: none does, every box IMT's own.</summary>
        public static float Pixel;

        /// <summary>The most a box grows (m): its decal must not reach the road over or under its own.</summary>
        public const float MostGrowth = 8f;

        /// <summary>A pixel's height at 1 m from the camera (m), by the projection's _m11 and the render's height.</summary>
        public static float PixelAt1M(float m11, int height)
        {
            return m11 > 0f && height > 0 ? 2f / (m11 * height) : 0f;
        }

        /// <summary>
        /// The box's height for a decal <paramref name="distance"/> away and <paramref name="across"/> wide (m): IMT's, and
        /// four times what a pixel of jitter can put the height off by (the fade starts a quarter of the box from its middle).
        /// </summary>
        public static float Height(float height, float distance, float across, float pixelAt1M)
        {
            return height + Mathf.Min(4f * pixelAt1M * (distance + 0.5f * across), MostGrowth);
        }

        /// <summary>
        /// The same for a filler we draw ourselves on a road in low detail (<c>ImtFarFillers</c>): at least 3 m, as that road
        /// is not at the height of the real one to the centimetre.
        /// </summary>
        public static float FarHeight(float height, float distance, float across, float pixelAt1M)
        {
            return Mathf.Max(3f, Height(height, distance, across, pixelAt1M));
        }
    }
}
