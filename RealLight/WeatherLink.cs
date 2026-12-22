namespace RealLight
{
    /// <summary>
    /// What Volumetric Weather asks at a city's load (its 1.7, by name through reflection: never rename the class or the
    /// property): is this mod set to draw its own sky? Its mod defaults then hold the look tuned for that sky. A Light and Shade
    /// without this (0.1.4 and older) makes a profile there itself, out of those defaults, so it must read as absent.
    /// </summary>
    public static class WeatherLink
    {
        /// <summary>The settings only: the hour and the weather say nothing here, and a switch turned later counts at the next load.</summary>
        public static bool SkyDrawn
        {
            get
            {
                // Null before the settings were read (the mod not started): nothing is drawn.
                return Settings.LightEnabled != null && Settings.LightEnabled.value && Settings.TakeSky != null && Settings.TakeSky.value &&
                       (Settings.CubemapSky == null || !Settings.CubemapSky.value);
            }
        }
    }
}
