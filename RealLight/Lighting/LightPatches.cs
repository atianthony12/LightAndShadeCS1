using HarmonyLib;

namespace RealLight.Lighting
{
    /// <summary>
    /// The one hook: after the game's DayNightProperties.Refresh has written the frame's light --
    /// the sun and moon (UpdateLighting), the trilight ambient (UpdateLighting), the sky's
    /// globals (UpdateSkyboxMaterial -> UpdateSharedAtmosphericProperties) -- the mod writes its
    /// own over them. Render It! and Theme Mixer only ever change the INPUTS of that method
    /// (DayNightProperties' fields: Rayleigh, Mie, exposure, wavelengths, gradients; IL of both,
    /// 2026-10-01), so whatever they set, this is what is drawn, and nothing of theirs is touched.
    /// </summary>
    /// <remarks>
    /// Refresh, not Update: FPS Booster renames the game's Update methods (Real Glass's verified
    /// facts), and Refresh is what Update calls, every frame, and nothing else does. Last among
    /// postfixes: Render It!'s own (shadow bias) runs inside it, on UpdateLighting.
    /// </remarks>
    /// <remarks>
    /// Since step 10 also a prefix, last among prefixes (so nearest the method): Light and Shade's own
    /// inputs where Render It!'s rows would put theirs (<see cref="DaylightInputs"/>), so the game
    /// lights the frame from them.
    /// </remarks>
    [HarmonyPatch(typeof(DayNightProperties), "Refresh")]
    internal static class RefreshPatch
    {
        [HarmonyPriority(Priority.Last)]
        private static void Prefix(DayNightProperties __instance)
        {
            LightController.BeforeGameRefresh(__instance);
        }

        [HarmonyPriority(Priority.Last)]
        private static void Postfix(DayNightProperties __instance)
        {
            LightController.AfterGameRefresh(__instance);
        }
    }
}
