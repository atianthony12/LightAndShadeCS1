using System;
using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// One shadowed directional light at a time: while the game's sun light is on, the moon's light
    /// casts no shadow. The game keeps BOTH lights on at dawn and dusk (DayNightProperties.UpdateLighting,
    /// IL 2026-12-01: the sun for a day share 0.24..0.76, the moon outside 0.26..0.74; the main light
    /// switches at 0.25 / 0.75), and each shadowed directional light draws the city's casters again
    /// into its own cascades. In that window the twilight outshines moonlight a thousand times or
    /// more (civil twilight hundreds of lux, a full moon a quarter of one): its shadow cannot be seen.
    /// </summary>
    /// <remarks>
    /// WHY, INFERRED, NOT MEASURED: the benchmark of 2026-10-31 found "Light and Shade's moon off" saving
    /// 13.2 ms of 153 with the sun 1.9 degrees down (under -force-gfx-jobs, then unexplained); that row
    /// gives the moon light's turn back to the game, and the caster work of a second shadowed light by
    /// its direction is the reading of it. To be confirmed: the Benchmark's moon row at dusk should
    /// fall to about 0 with this in. Light.shadows is the prefab's (the game never writes it): taken
    /// once, put back when the sun's light goes off, and by <see cref="GiveBack"/>. A value someone
    /// else writes meanwhile is theirs.
    /// </remarks>
    public sealed class MoonShadowHold
    {
        private Light _moon;
        private LightShadows _was;
        private bool _held;

        public bool Held
        {
            get { return _held; }
        }

        /// <summary>Every frame after the game's UpdateLighting (it switches the two lights on and off).</summary>
        public void Apply(Light sun, Light moon)
        {
            if (moon != _moon)
            {
                GiveBack(sun);
                _moon = moon;
            }

            if (moon == null)
                return;

            bool hold = sun != null && sun.enabled && moon.enabled;
            if (hold)
            {
                if (!_held)
                {
                    if (moon.shadows == LightShadows.None)
                        return;
                    _was = moon.shadows;
                    _held = true;
                    Log.Msg("shadows: the moon casts none while the sun's light is on too, from the sun at " + SunHeight(sun) +
                            " (one shadow pass, not two; its own " + _was + " back when the sun's light goes off)");
                }
                else if (moon.shadows != LightShadows.None)
                {
                    // Someone else turned it on meanwhile: theirs from now on.
                    _was = moon.shadows;
                }

                if (moon.shadows != LightShadows.None)
                    moon.shadows = LightShadows.None;
            }
            else if (_held)
            {
                GiveBack(sun);
                _moon = moon;
            }
        }

        public void GiveBack()
        {
            GiveBack(null);
        }

        private void GiveBack(Light sun)
        {
            if (!_held)
                return;

            _held = false;
            try
            {
                if (_moon != null && _moon.shadows == LightShadows.None)
                    _moon.shadows = _was;
                Log.Msg("shadows: the moon's own " + _was + " back" + (sun != null ? ", the sun at " + SunHeight(sun) : ""));
            }
            catch (Exception)
            {
                // Gone with the city.
            }
        }

        private static string SunHeight(Light sun)
        {
            if (sun == null)
                return "?";
            float y = -sun.transform.forward.y;
            return (Math.Asin(Mathf.Clamp(y, -1f, 1f)) * 180.0 / Math.PI).ToString("F1") + " deg";
        }
    }
}
