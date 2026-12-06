using System;
using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// PURE. The sun's shadow strength by its height: the strength as set (Render It!'s row) with a
    /// high sun, a share of it with a low one.
    /// </summary>
    /// <remarks>
    /// From the DLSS 5 captures (CLAUDE.md, "The DLSS 5 comparison"): DLSS 5 lightens CAST shadows on
    /// sun-facing surfaces, more with a low sun. With Render It!'s strength 0.65 (capture 2026-10-22
    /// 17-06-18) it left them alone at noon (sun 50: -0.02 stops) and still lifted them +0.30 at
    /// 07:00 (sun 19); undone through the shade's and the sun's share, that is a strength of about
    /// 0.45-0.5 there. A smoothstep in degrees between <see cref="LowFrom"/> and
    /// <see cref="HighFrom"/>; with the default 70%, 0.65 becomes 0.49 at 19 degrees, 0.57 at 30.
    /// </remarks>
    public static class SunShadows
    {
        /// <summary>Degrees: at and below, the low sun's share.</summary>
        public const double LowFrom = 10.0;

        /// <summary>Degrees: at and above, the strength as set.</summary>
        public const double HighFrom = 45.0;

        /// <summary>Cloud cover at and below which the sun stays the sharp disc it is.</summary>
        public const double WideFrom = 0.4;

        /// <summary>
        /// The share of the sun cloud has spread into a wide light (the rest stays the sharp disc): the
        /// row at full cover, none up to <see cref="WideFrom"/>, a smoothstep between; none with the sun
        /// under the horizon (the light buffer holds the moon and the lamps then), whole from 2 degrees.
        /// Its brightness and direction stay the sun's: it only goes through a softer shadow
        /// and is hidden by what stands close (LightPasses, Indirect.shader).
        /// </summary>
        public static double WideShare(double cover, double row, double elevation)
        {
            double t = Math.Max(0.0, Math.Min(1.0, (cover - WideFrom) / (1.0 - WideFrom)));
            double day = Math.Max(0.0, Math.Min(1.0, elevation / 2.0));
            return Math.Max(0.0, Math.Min(1.0, row)) * t * t * (3.0 - 2.0 * t) * day * day * (3.0 - 2.0 * day);
        }

        /// <summary>
        /// The share of the sun the shade by pixel lets what stands close hide, as if spread like
        /// <see cref="WideShare"/>'s, under any sky (the row Creases in sunlight: a look, not physics --
        /// a clear sky's sun is a sharp disc). The larger of it and <paramref name="wide"/> (never their
        /// sum); the same cone; none with the sun under the horizon, whole from 2 degrees, as
        /// <see cref="WideShare"/>. The lighting pass's soft shadow keeps <paramref name="wide"/> alone.
        /// </summary>
        public static double GatherShare(double wide, double row, double elevation)
        {
            double day = Math.Max(0.0, Math.Min(1.0, elevation / 2.0));
            double creases = Math.Max(0.0, Math.Min(1.0, row)) * day * day * (3.0 - 2.0 * day);
            return Math.Max(Math.Max(0.0, wide), creases);
        }

        /// <summary>The share of the set strength kept at this height (degrees): <paramref name="lowShare"/> up to LowFrom, 1 from HighFrom.</summary>
        public static double Share(double elevation, double lowShare)
        {
            double t = Math.Max(0.0, Math.Min(1.0, (elevation - LowFrom) / (HighFrom - LowFrom)));
            return lowShare + (1.0 - lowShare) * t * t * (3.0 - 2.0 * t);
        }

        /// <summary>The strength to draw: the set one x <see cref="Share"/>, within 0..1.</summary>
        public static float Strength(float set, double elevation, double lowShare)
        {
            return (float)Math.Max(0.0, Math.Min(1.0, set * Share(elevation, lowShare)));
        }
    }

    /// <summary>
    /// The sun's Light.shadowStrength by <see cref="SunShadows"/>, written every frame while held.
    /// Render It! writes its row only when its profile changes (ModManager.Update calls
    /// UpdateLighting behind ProfileManager.IsActiveProfileUpdated; IL, 2026-10-22), so the light
    /// keeps whatever was written last: a value Light and Shade did not write is theirs (taken as it
    /// comes, at any time), and on the way out theirs goes back on the light. The strength followed
    /// is theirs, or -- Light and Shade's own in Render It!'s place (<see cref="Independence"/>, step 10)
    /// -- Light and Shade's.
    /// </summary>
    public sealed class SunShadowFollow
    {
        private Light _light;
        private float _set, _theirs;
        private float _written = float.NaN;

        /// <summary>The strength as set (Light and Shade's own, or Render It!'s), while held.</summary>
        public float Set
        {
            get { return _set; }
        }

        /// <summary>The strength is Light and Shade's own (not the one found on the light).</summary>
        public bool Own { get; private set; }

        /// <summary>The strength drawn this frame, while held.</summary>
        public float Written
        {
            get { return _written; }
        }

        public bool Held
        {
            get { return _light != null; }
        }

        /// <param name="lowShare">The low sun's share (1: the strength as set at every height -- held, not followed).</param>
        /// <param name="own">Light and Shade's own strength, or NaN: the one found on the light (Render It!'s).</param>
        public void Apply(Light sun, double elevation, double lowShare, float own)
        {
            if (sun == null)
                return;

            float now = sun.shadowStrength;
            bool owned = !float.IsNaN(own);
            if (sun != _light)
            {
                GiveBack();
                _light = sun;
                _theirs = now;
                _set = owned ? own : now;
                Own = owned;
                Log.Msg("shadows: the sun's " + (lowShare < 1.0 ? "follow its height -- " : "held -- ") + Percent(_set) + " as set (" +
                        (owned ? "Light and Shade's own; found " + Percent(now) : "Render It!'s") + ")" +
                        (lowShare < 1.0 ? " from " + SunShadows.HighFrom.ToString("F0") + " deg up, " + (lowShare * 100.0).ToString("F0") +
                                          "% of it from " + SunShadows.LowFrom.ToString("F0") + " deg down" : ""));
            }
            else
            {
                if (Math.Abs(now - _written) > 1e-4f && Math.Abs(now - _theirs) > 1e-4f)
                {
                    // Another writer (Render It!'s row moved, a profile switched): its value is theirs,
                    // and the set one unless Light and Shade's own is drawn.
                    _theirs = now;
                    Log.Msg("shadows: the sun's strength set to " + Percent(now) + " elsewhere (Render It!) -- " +
                            (owned ? "kept to give back; Light and Shade's " + Percent(own) + " drawn" : "followed from there"));
                }

                if (owned != Own)
                {
                    Own = owned;
                    Log.Msg("shadows: the sun's strength as set is now " + (owned ? "Light and Shade's own" : "Render It!'s") + " (" +
                            Percent(owned ? own : _theirs) + ")");
                }

                _set = owned ? own : _theirs;
            }

            float strength = SunShadows.Strength(_set, elevation, lowShare);
            if (Math.Abs(now - strength) > 1e-6f)
                sun.shadowStrength = strength;
            _written = strength;
        }

        public void GiveBack()
        {
            if (_light == null)
                return;

            _light.shadowStrength = _theirs;
            Log.Msg("shadows: the sun's strength back to " + Percent(_theirs) + " as set" + (Own ? " before Light and Shade's own" : ""));
            _light = null;
            _written = float.NaN;
            Own = false;
        }

        private static string Percent(float value)
        {
            return (value * 100f).ToString("F0") + "%";
        }
    }
}

namespace RealLight.Lighting
{
    /// <summary>
    /// The sun's four shadow cascades fitted to the zoom: zoomed in, the first cascade ends at the
    /// camera's focus (the point it orbits) instead of the game's share of the shadow distance, and
    /// the next two come in with it, so the shadow map's texels go where the player looks. Unity 5.6
    /// will not draw the sun's atlas past 4096 (the light bench, 2026-10-26: a custom resolution of
    /// 8192 or 16384 draws the same texels), so where the cascades fall is the one lever left. The
    /// game sets the shadow distance from the zoom every frame (1.9 km at the closest) and never the
    /// split (IL: no writer in the game or Render It!).
    /// </summary>
    /// <remarks>
    /// The light bench (2026-10-26, the yard of small casters seen from 35 m, contact shadows off,
    /// shadows read wrong against ray casts, three sun heights): the game's split (first cascade
    /// 134 m) loses 35% of the shadows cast from within 1 m, 92% from 1-4 m, 29% from 4-16 m; ending
    /// the first at the focus (35 m) 5.6%, 17%, 0.5%, and the penumbrae 0.384 -> 0.239 off the sun's
    /// whole disc. Ending it at half the focus or twice it did worse both ways. Views from 280 m keep
    /// the game's split (their focus lies past its first cascade): there a tighter one cost them.
    /// </remarks>
    public static class CascadeFit
    {
        /// <summary>The first cascade ends this many focus distances from the camera (at the focus).</summary>
        public const float FocusReach = 1f;

        /// <summary>Metres: the first cascade never ends nearer.</summary>
        public const float Nearest = 10f;

        /// <summary>The second and third cascades' ends come in as the first's share to these powers (the bench's fit: 35 m -> 61 and 216 m of 2 km).</summary>
        public const float SecondPower = 0.88f, ThirdPower = 0.57f;

        /// <summary>The first cascade's share moves in steps of an eighth of an octave (no change while the zoom holds still).</summary>
        public const float StepsPerOctave = 8f;

        /// <summary>
        /// The split (each cascade's end as a share of the shadow distance) for a camera this far from
        /// its focus: the game's own where its first cascade already ends at or before the focus.
        /// </summary>
        public static Vector3 Split(Vector3 game, float focus, float distance)
        {
            if (!(focus > 0f) || !(distance > 0f) || !(game.x > 0f) || game.y <= game.x || game.z <= game.y)
                return game;

            float first = Math.Max(Nearest, FocusReach * focus) / distance;
            if (first >= game.x)
                return game;

            float t = first / game.x;
            t = (float)Math.Pow(2.0, Math.Round(Math.Log(t, 2.0) * StepsPerOctave) / StepsPerOctave);
            if (t >= 1f)
                return game;

            return new Vector3(game.x * t, game.y * (float)Math.Pow(t, SecondPower), game.z * (float)Math.Pow(t, ThirdPower));
        }
    }

    /// <summary>
    /// <see cref="CascadeFit"/> on QualitySettings.shadowCascade4Split, every frame while held (four
    /// cascades only); the game's split put back on the way out. A split someone else writes meanwhile
    /// is taken as theirs.
    /// </summary>
    public sealed class CascadeHolder
    {
        private bool _held;
        private Vector3 _game;
        private Vector3 _written;
        private CameraController _controller;

        public bool Held
        {
            get { return _held; }
        }

        /// <summary>The split drawn now (the game's when not held).</summary>
        public Vector3 Written
        {
            get { return _held ? _written : QualitySettings.shadowCascade4Split; }
        }

        public void Apply(Camera camera)
        {
            if (QualitySettings.shadowCascades != 4 || camera == null)
            {
                GiveBack();
                return;
            }

            if (_controller == null)
                _controller = UnityEngine.Object.FindObjectOfType<CameraController>();
            if (_controller == null || !_controller.enabled)
            {
                GiveBack();
                return;
            }

            Vector3 now = QualitySettings.shadowCascade4Split;
            if (!_held)
            {
                _held = true;
                _game = now;
                _written = now;
                Log.Msg("shadows: the cascades follow the zoom -- the first ends at the camera's focus when nearer than the game's (its split " +
                        Text(now) + " of the shadow distance)");
            }
            else if (now != _written)
            {
                _game = now;
            }

            float focus = Vector3.Distance(camera.transform.position, _controller.m_currentPosition);
            Vector3 split = CascadeFit.Split(_game, focus, QualitySettings.shadowDistance);
            if (split != now)
                QualitySettings.shadowCascade4Split = split;
            _written = split;
        }

        public void GiveBack()
        {
            if (!_held)
                return;

            _held = false;
            if (QualitySettings.shadowCascade4Split == _written)
                QualitySettings.shadowCascade4Split = _game;
            Log.Msg("shadows: the game's cascades again (" + Text(_game) + ")");
        }

        public static string Text(Vector3 split)
        {
            return split.x.ToString("F3") + "/" + split.y.ToString("F3") + "/" + split.z.ToString("F3");
        }
    }
}
