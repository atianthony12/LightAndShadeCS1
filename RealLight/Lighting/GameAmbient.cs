using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// What Volumetric Weather's clouds read from Light and Shade (its Sky/SceneAmbient.cs): the game's
    /// own trilight sky colour, as it was before Light and Shade's shade went over it, and how much brighter
    /// than the clouds' own sun Light and Shade's sky is drawn.
    /// </summary>
    /// <remarks>
    /// THE SHADE. Volumetric Weather lights its clouds' shaded side with RenderSettings.ambientSkyColor
    /// (x 0.9, against the sun x 0.25). Light and Shade's shade, made for the city's dark corners and
    /// following Render It!'s sun, runs ~20x the game's (2026-10-08 log: up 5.97 against 0.31), so the
    /// clouds' shade outshone their sunlit side and their detail went flat. While Light and Shade holds the
    /// shade it sets _RLAmbientHeld to 1 and _RLGameAmbientSky to the game's colour (gamma, as
    /// RenderSettings holds it); Volumetric Weather reads that instead. 0 on give-back.
    ///
    /// THE SKY. The game combines a light's colour and intensity before it linearises them
    /// ((colour x intensity).linear: GraphicsSettings.lightsUseLinearIntensity false), Volumetric
    /// Weather lights the clouds with colour.linear x intensity: at intensity 4.36 the sun the city
    /// is lit by is 5.89x theirs (2026-10-10). Light and Shade's sky follows the real one (2-3x white), so
    /// the clouds' shaded bases were ~8x darker than the sky behind them; it came through every thin
    /// part and flattened them -- only from under the base, only with Light and Shade's sky. While the sky
    /// is drawn _RLCloudLight = 1 + (that ratio - 1) x the sky's daytime opacity; Volumetric Weather
    /// multiplies the clouds' sun and shade by it. 0 when the sky is not drawn (it reads that as 1).
    /// THE MOON (2026-11-15): its light has the same mismatch (x3.2 at the game's 3.065): with the sky
    /// switch on, the moon's own ratio on its share (up, not under a full overcast) is published too,
    /// the larger of the two -- also at night, when the sky itself is not drawn.
    /// </remarks>
    public static class GameAmbient
    {
        private static readonly int IdHeld = Shader.PropertyToID("_RLAmbientHeld");
        private static readonly int IdSky = Shader.PropertyToID("_RLGameAmbientSky");
        private static readonly int IdCloudLight = Shader.PropertyToID("_RLCloudLight");

        public static void Publish(Color gameSky)
        {
            Shader.SetGlobalColor(IdSky, gameSky);
            Shader.SetGlobalFloat(IdHeld, 1f);
        }

        public static void Release()
        {
            Shader.SetGlobalFloat(IdHeld, 0f);
        }

        /// <summary>The clouds' multiplier (<see cref="CloudLight"/>), while Light and Shade's sky is drawn or the moon lights them.</summary>
        public static void PublishCloudLight(double multiplier)
        {
            Shader.SetGlobalFloat(IdCloudLight, (float)multiplier);
        }

        public static void ReleaseCloudLight()
        {
            Shader.SetGlobalFloat(IdCloudLight, 0f);
        }
    }
}
