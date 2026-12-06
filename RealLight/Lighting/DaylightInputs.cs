using System;
using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// Light and Shade's light in DayNightProperties' INPUTS (<see cref="Independence"/>): the sun's and the
    /// moon's intensity, the exposure, the light's and the ambient's colour gradients -- the fields
    /// Render It!'s light rows write (and Theme Mixer's exposure). Written from a prefix of Refresh,
    /// every frame, so the game lights the frame from them (UpdateLighting); everything downstream --
    /// the follow scale, the sun's curve, the moon, the clouds' light -- then reads the light it reads
    /// today. The values found are kept and given back; one written by someone else meanwhile (a Render
    /// It! profile, Theme Mixer, the theme) is theirs from then on, to give back in its place.
    /// </summary>
    /// <remarks>
    /// The gradients are written with Gradient.SetKeys on the game's own objects (m_LightColor, and
    /// m_AmbientColor's sky / equator / ground, whose properties return the objects). Their keys are
    /// compared with ours four times a second, the numbers every frame.
    /// </remarks>
    public sealed class DaylightInputs
    {
        private bool _held;
        private DayNightProperties _game;

        private float _sun, _moon, _exposure;
        private float _wroteSun = float.NaN, _wroteMoon = float.NaN, _wroteExposure = float.NaN;

        private readonly HeldGradient _light = new HeldGradient("light", Independence.LightColour);
        private readonly HeldGradient _sky = new HeldGradient("ambient sky", Independence.SkyColour);
        private readonly HeldGradient _equator = new HeldGradient("ambient equator", Independence.EquatorColour);
        private readonly HeldGradient _ground = new HeldGradient("ambient ground", Independence.GroundColour);
        private float _nextKeys;

        public bool Held
        {
            get { return _held; }
        }

        /// <summary>The values found (or written since by someone else), for the log.</summary>
        public string Theirs
        {
            get
            {
                return "sun " + _sun.ToString("F2") + ", moon " + _moon.ToString("F2") + ", exposure " + _exposure.ToString("F3");
            }
        }

        /// <summary>Every frame before the game lights it.</summary>
        public void Hold(DayNightProperties game)
        {
            if (game == null)
                return;

            if (!_held || game != _game)
            {
                if (_held)
                    GiveBack();

                _held = true;
                _game = game;
                _sun = game.m_SunIntensity;
                _moon = game.m_MoonIntensity;
                _exposure = game.m_Exposure;
                _light.Take(game.m_LightColor);
                _sky.Take(Ambient(game, 0));
                _equator.Take(Ambient(game, 1));
                _ground.Take(Ambient(game, 2));
                _nextKeys = Time.realtimeSinceStartup + 0.25f;
                Log.Msg("light: Light and Shade's own in Render It!'s place -- sun " + Independence.SunIntensity.ToString("F2") + ", moon " +
                        Independence.MoonIntensity.ToString("F2") + ", exposure " + Independence.Exposure.ToString("F3") +
                        ", the light's and the ambient's colours (found: " + Theirs + "; " + _light.Found + ")");
            }
            else
            {
                // Someone else's write since ours is theirs now.
                if (game.m_SunIntensity != _wroteSun) Adopt(ref _sun, game.m_SunIntensity, "sun intensity");
                if (game.m_MoonIntensity != _wroteMoon) Adopt(ref _moon, game.m_MoonIntensity, "moon intensity");
                if (game.m_Exposure != _wroteExposure) Adopt(ref _exposure, game.m_Exposure, "exposure");

                float now = Time.realtimeSinceStartup;
                if (now >= _nextKeys)
                {
                    _nextKeys = now + 0.25f;
                    _light.Check(game.m_LightColor);
                    _sky.Check(Ambient(game, 0));
                    _equator.Check(Ambient(game, 1));
                    _ground.Check(Ambient(game, 2));
                }
            }

            game.m_SunIntensity = _wroteSun = Independence.SunIntensity;
            game.m_MoonIntensity = _wroteMoon = Independence.MoonIntensity;
            game.m_Exposure = _wroteExposure = Independence.Exposure;
        }

        public void GiveBack()
        {
            if (!_held)
                return;

            _held = false;
            DayNightProperties game = _game;
            _game = null;
            if (game == null)
                return;

            if (game.m_SunIntensity == _wroteSun) game.m_SunIntensity = _sun;
            if (game.m_MoonIntensity == _wroteMoon) game.m_MoonIntensity = _moon;
            if (game.m_Exposure == _wroteExposure) game.m_Exposure = _exposure;
            _light.GiveBack(game.m_LightColor);
            _sky.GiveBack(Ambient(game, 0));
            _equator.GiveBack(Ambient(game, 1));
            _ground.GiveBack(Ambient(game, 2));
            _wroteSun = _wroteMoon = _wroteExposure = float.NaN;
            Log.Msg("light: the game's own sun, moon, exposure and colours again (" + Theirs + ")");
        }

        private static void Adopt(ref float theirs, float now, string what)
        {
            if (now == theirs)
                return;
            theirs = now;
            Log.Msg("light: the " + what + " set to " + now.ToString("F3") + " elsewhere (Render It!, Theme Mixer) -- kept to give back; Light and Shade's drawn");
        }

        /// <summary>m_AmbientColor's gradient: 0 sky, 1 equator, 2 ground (null without one).</summary>
        private static Gradient Ambient(DayNightProperties game, int which)
        {
            DayNightProperties.AmbientColor a = game.m_AmbientColor;
            if (a == null)
                return null;
            return which == 0 ? a.skyColor : which == 1 ? a.equatorColor : a.groundColor;
        }

        /// <summary>One of the game's gradients with Light and Shade's keys in it, the keys found kept.</summary>
        private sealed class HeldGradient
        {
            private readonly string _name;
            private readonly GradientColorKey[] _ours;
            private readonly GradientAlphaKey[] _oursAlpha = { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) };
            private Gradient _gradient;
            private GradientColorKey[] _theirs;
            private GradientAlphaKey[] _theirsAlpha;
            private GradientMode _theirsMode;

            public HeldGradient(string name, double[][] keys)
            {
                _name = name;
                _ours = new GradientColorKey[keys.Length];
                for (int i = 0; i < keys.Length; i++)
                    _ours[i] = new GradientColorKey(new Color32((byte)keys[i][1], (byte)keys[i][2], (byte)keys[i][3], 255), (float)keys[i][0]);
            }

            /// <summary>The keys found, in a word for the log.</summary>
            public string Found
            {
                get { return _theirs == null ? _name + " gradient: none" : _name + " gradient " + _theirs.Length + " keys"; }
            }

            public void Take(Gradient g)
            {
                _gradient = g;
                if (g == null)
                {
                    _theirs = null;
                    return;
                }

                _theirs = g.colorKeys;
                _theirsAlpha = g.alphaKeys;
                _theirsMode = g.mode;
                Write();
            }

            /// <summary>Four times a second: keys not ours were written by someone else -- theirs now, ours again.</summary>
            public void Check(Gradient g)
            {
                if (g == null)
                    return;

                if (!ReferenceEquals(g, _gradient))
                {
                    // Another object in the field: it is theirs.
                    Take(g);
                    Log.Msg("light: the " + _name + " gradient replaced elsewhere -- kept to give back; Light and Shade's drawn");
                    return;
                }

                GradientColorKey[] now = g.colorKeys;
                if (Same(now, _ours) && g.mode == GradientMode.Blend)
                    return;

                // Said once per new set of keys (a mod writing the same ones every frame is not news).
                bool news = !Same(now, _theirs);
                _theirs = now;
                _theirsAlpha = g.alphaKeys;
                _theirsMode = g.mode;
                Write();
                if (news)
                    Log.Msg("light: the " + _name + " gradient set elsewhere (Render It!, Theme Mixer) -- kept to give back; Light and Shade's drawn");
            }

            public void GiveBack(Gradient g)
            {
                if (g != null && ReferenceEquals(g, _gradient) && _theirs != null && Same(g.colorKeys, _ours))
                {
                    g.SetKeys(_theirs, _theirsAlpha);
                    g.mode = _theirsMode;
                }

                _gradient = null;
                _theirs = null;
            }

            private void Write()
            {
                _gradient.SetKeys(_ours, _oursAlpha);
                _gradient.mode = GradientMode.Blend;
            }

            private static bool Same(GradientColorKey[] a, GradientColorKey[] b)
            {
                if (a == null || b == null || a.Length != b.Length)
                    return false;
                for (int i = 0; i < a.Length; i++)
                {
                    if (Math.Abs(a[i].time - b[i].time) > 1e-4f)
                        return false;
                    Color x = a[i].color, y = b[i].color;
                    if (Math.Abs(x.r - y.r) > 1e-3f || Math.Abs(x.g - y.g) > 1e-3f || Math.Abs(x.b - y.b) > 1e-3f)
                        return false;
                }

                return true;
            }
        }
    }
}
