using System;

namespace RealLight.Lighting
{
    /// <summary>
    /// PURE. Cinematic's blue hour (2026-11-19, the author with a reference picture just after sunset: "would look really good like
    /// this"): A LOOK the Cinematic look alone carries (Settings.BlueHour, no row). From sunset until the sun is
    /// <see cref="FullTo"/> down, the violet sky (<see cref="NightSky"/> in the <see cref="NightSky.BlueHourColours"/>), the
    /// night light's colour (Night light colour, <see cref="LightFrame.NightTint"/>) and the dusk tone (Dusk and night tone,
    /// <see cref="Tone.GroundTable"/>) all in full; then each fades to its row's own value by <see cref="GoneBy"/> (nautical
    /// twilight's end): the night is the rows' (Cinematic's: dark sky, Night light colour 50%, no dusk tone).
    /// </summary>
    /// <remarks>
    /// The picture (measured 2026-11-19, docs\cinematic\reference.md "Blue hour"): the sky Y 0.13-0.17 on screen, violet-blue
    /// (.25/.19/.56 at the horizon, .36/.21/.43 high up); roofs .23-.26/.18/.56-.59; trees and the unlit bridge violet
    /// (.34-.37/.23-.24/.40-.42): Night light colour at 100% gave roofs .25/.19/.56, the dusk tone the darks' violet.
    /// </remarks>
    public static class BlueHour
    {
        /// <summary>The sun's height (degrees) down to which the blue hour is whole, and by which it is gone.</summary>
        public const double FullTo = -6.0, GoneBy = -12.0;

        /// <summary>The blue hour's share by the sun's height: 1 from the horizon's top down to <see cref="FullTo"/>, a smoothstep to 0 at <see cref="GoneBy"/>.</summary>
        public static double Weight(double sunDeg)
        {
            if (double.IsNaN(sunDeg))
                return 0.0;
            double t = Math.Max(0.0, Math.Min(1.0, (sunDeg - GoneBy) / (FullTo - GoneBy)));
            return t * t * (3.0 - 2.0 * t);
        }

        /// <summary>Night light colour as drawn: the row's, raised toward 100% by the blue hour's strength x its weight.</summary>
        public static double NightColour(double row, double strength, double weight)
        {
            double r = Math.Max(0.0, Math.Min(1.0, row));
            double s = Math.Max(0.0, Math.Min(1.0, strength)) * Math.Max(0.0, Math.Min(1.0, weight));
            return r + (1.0 - r) * s;
        }

        /// <summary>The dusk and night tone as drawn: the row's plus the blue hour's strength x its weight, at most 200%.</summary>
        public static double DuskTone(double row, double strength, double weight)
        {
            double s = Math.Max(0.0, Math.Min(1.0, strength)) * Math.Max(0.0, Math.Min(1.0, weight));
            return Math.Min(2.0, Math.Max(0.0, row) + s);
        }
    }
}
