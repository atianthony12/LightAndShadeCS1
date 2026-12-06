using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// Whether Real Glass holds the map's water. Light and Shade does not touch the game's water (the
    /// author, 2026-10-03: "let's move everything related to water, incl. color, etc."): its colour,
    /// reflection and the city reflected in it are Real Glass's Water tab; Light and Shade only publishes
    /// the real sky's light for it (<see cref="SkyLightCube"/>) while it does.
    /// </summary>
    /// <remarks>
    /// Real Glass, while its Water tab holds the water, sets the global _RGWaterHeld to 1 (0 on
    /// give-back) -- agreed between the two projects' sessions, 2026-10-03.
    /// </remarks>
    public static class MapWater
    {
        private static readonly int IdRealGlassHeld = Shader.PropertyToID("_RGWaterHeld");

        /// <summary>Real Glass's Water tab holds the game's water.</summary>
        public static bool HeldByRealGlass()
        {
            return Shader.GetGlobalFloat(IdRealGlassHeld) > 0.5f;
        }
    }
}
