using System;
using System.Collections.Generic;
using ColossalFramework;
using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// Lumina (Workshop 2983036781, IL 2026-10-29) written over while Light and Shade is on and Lumina is
    /// enabled. Lumina stands its lighting down while Render It! is enabled (its CompatibilityHelper:
    /// "renderit" among the light-colour mods), so without Render It! every option it saved is live.
    /// What Lumina writes, and who wins:
    /// <list type="bullet">
    /// <item>Its light and sky colours (m_LightColor, m_AmbientColor's gradients, replaced whole),
    /// exposure and sun intensity: <see cref="DaylightInputs"/>, every frame.</item>
    /// <item>Shadow smoothing (QualitySettings.shadows), strength (the sun's Light.shadowStrength), bias
    /// (its postfix on UpdateLighting): <see cref="ShadowControl"/> and <see cref="SunShadowFollow"/>,
    /// after Refresh, every frame.</item>
    /// <item>Its fog (FogProperties, RenderProperties' volume fog, FogEffect's fields and switch) and
    /// its LUT: <see cref="FogRows"/> and <see cref="CameraTakeover"/>. Its "Disable classic fog at
    /// night" switches FogEffect from its own Update EVERY frame (on by day, off at night), so the
    /// classic fog drew by day whenever that Update ran after the game's: the fog rows are held again
    /// in LateUpdate (<see cref="GameFog.HoldAgain"/>). Its "Disable inscattering effects" writes
    /// RenderProperties' inscattering, which only FogEffect reads: off with it.</item>
    /// <item>HERE: the camera's tonemapper (its Brightness / Gamma / Contrast, CalculateTonemapping at
    /// load and on its sliders) at the scene's own (<see cref="GameTonemap.Author"/>: what Light and Shade's
    /// sky, air and moon go through); the sky's tonemapping (DayNightProperties.m_Tonemapping, at load)
    /// off, the scene's; Rayleigh and Mie (its sliders) as found; its day / night cubemap (the global
    /// _EnvironmentCubemap, set as day turns to night) the theme's (RenderProperties.m_cubemap, which
    /// the game puts there once). The sky's before Refresh reads it, the rest in LateUpdate.</item>
    /// </list>
    /// Not light, left to Lumina: dynamic resolution, the simulation speed, its rain. The values found
    /// are kept and given back; one written since by someone else (a Lumina slider) is theirs from then
    /// on, to give back in its place.
    /// </summary>
    public sealed class LuminaHold
    {
        public const string Assembly = "lumina";

        /// <summary>DayNightProperties.m_Tonemapping as the scene has it (the author's game, logs 10-02 and 10-29: the HDR_OFF sky).</summary>
        public const bool SkyTonemapping = false;

        private static readonly int IdEnvironment = Shader.PropertyToID("_EnvironmentCubemap");

        private sealed class Row
        {
            public string Name;
            public Func<object> Get;
            public Action<object> Set;
            public object Ours, Theirs;
        }

        private readonly List<Row> _sky = new List<Row>();
        private readonly List<Row> _late = new List<Row>();
        private DayNightProperties _game;
        private Camera _camera;
        private bool _skyHeld, _lateHeld, _lateCubemap;

        /// <summary>Before Refresh: the sky's tonemapping, Rayleigh, Mie.</summary>
        public void HoldSky(DayNightProperties game)
        {
            if (game == null)
                return;

            if (!_skyHeld || game != _game)
            {
                GiveBackSky();
                _skyHeld = true;
                _game = game;
                _sky.Clear();
                Add(_sky, "the sky's tonemapping", () => game.m_Tonemapping, v => game.m_Tonemapping = (bool)v, SkyTonemapping);
                Add(_sky, "Rayleigh", () => game.m_RayleighScattering, v => game.m_RayleighScattering = (float)v, game.m_RayleighScattering);
                Add(_sky, "Mie", () => game.m_MieScattering, v => game.m_MieScattering = (float)v, game.m_MieScattering);
                Take(_sky);
                Log.Msg("lumina: its sky held while Light and Shade is on -- the sky's tonemapping " + (SkyTonemapping ? "on" : "off") +
                        " (found " + _sky[0].Theirs + "), Rayleigh " + Text(_sky[1].Ours) + " and Mie " + Text(_sky[2].Ours) + " as found");
            }

            Hold(_sky);
        }

        /// <summary>LateUpdate, after every Update (Lumina's among them): the camera's tonemapper, the cubemap.</summary>
        public void HoldLate(Camera camera, bool holdCubemap)
        {
            if (camera == null)
            {
                GiveBackLate();
                return;
            }

            // holdCubemap false under the Cubemap sky (2026-12-12): the theme's cube taken once and written back every frame would
            // undo a cubemap mod's pick (Dynamic Cubemaps changes RenderProperties.m_cubemap and the global through the day).
            if (!_lateHeld || camera != _camera || holdCubemap != _lateCubemap)
            {
                GiveBackLate();
                _lateHeld = true;
                _lateCubemap = holdCubemap;
                _camera = camera;
                _late.Clear();

                GameTonemap scene = GameTonemap.Author;
                ToneMapping tone = camera.GetComponent<ToneMapping>();
                if (tone != null)
                {
                    Add(_late, "tonemapper luminance", () => tone.m_Luminance, v => tone.m_Luminance = (float)v, (float)scene.Luminance);
                    Add(_late, "tonemapper boost", () => tone.m_ToneMappingBoostFactor, v => tone.m_ToneMappingBoostFactor = (float)v, (float)scene.Boost);
                    Add(_late, "tonemapper gamma", () => tone.m_ToneMappingGamma, v => tone.m_ToneMappingGamma = (float)v, (float)scene.Gamma);
                    AddFilmic(tone, "A", f => f.A, (f, v) => f.A = v, scene.A);
                    AddFilmic(tone, "B", f => f.B, (f, v) => f.B = v, scene.B);
                    AddFilmic(tone, "C", f => f.C, (f, v) => f.C = v, scene.C);
                    AddFilmic(tone, "D", f => f.D, (f, v) => f.D = v, scene.D);
                    AddFilmic(tone, "E", f => f.E, (f, v) => f.E = v, scene.E);
                    AddFilmic(tone, "F", f => f.F, (f, v) => f.F = v, scene.F);
                    AddFilmic(tone, "W", f => f.W, (f, v) => f.W = v, scene.W);
                }

                RenderProperties render = UnityEngine.Object.FindObjectOfType<RenderProperties>();
                if (holdCubemap && render != null && render.m_cubemap != null)
                {
                    Texture theme = render.m_cubemap;
                    Add(_late, "cubemap", () => Shader.GetGlobalTexture(IdEnvironment), v => Shader.SetGlobalTexture(IdEnvironment, (Texture)v), theme);
                }

                Take(_late);
                Log.Msg("lumina: its picture held while Light and Shade is on -- the tonemapper on '" + camera.name + "' the scene's (" +
                        (tone != null ? "Filmic, luminance " + scene.Luminance.ToString("F2") + ", gamma " + scene.Gamma.ToString("F2") +
                                        ", boost " + scene.Boost.ToString("F2") + "; found " + Text(_late[0].Theirs) + " / " + Text(_late[2].Theirs) +
                                        " / " + Text(_late[1].Theirs)
                                      : "no tonemapper on it") +
                        "), the cubemap " + (!holdCubemap ? "left to the game and the cubemap mods (Cubemap sky)" : "the theme's " + (render != null && render.m_cubemap != null ? "'" + render.m_cubemap.name + "'" : "(none found: left)")) +
                        " (" + _late.Count + " values held)");
            }

            Hold(_late);
        }

        public void GiveBack()
        {
            GiveBackSky();
            GiveBackLate();
        }

        public void GiveBackSky()
        {
            if (!_skyHeld)
                return;

            _skyHeld = false;
            _game = null;
            Put(_sky);
            Log.Msg("lumina: its sky its own again");
        }

        public void GiveBackLate()
        {
            if (!_lateHeld)
                return;

            _lateHeld = false;
            _camera = null;
            Put(_late);
            Log.Msg("lumina: its tonemapper and cubemap its own again");
        }

        private void AddFilmic(ToneMapping tone, string name, Func<ToneMapping.ToneMappingParametersFilmic, float> get,
                               Action<ToneMapping.ToneMappingParametersFilmic, float> set, double ours)
        {
            Add(_late, "tonemapper " + name,
                () => tone.m_ToneMappingParamsFilmic != null ? (object)get(tone.m_ToneMappingParamsFilmic) : null,
                v =>
                {
                    if (tone.m_ToneMappingParamsFilmic != null && v != null)
                        set(tone.m_ToneMappingParamsFilmic, (float)v);
                },
                (float)ours);
        }

        private static void Add(List<Row> rows, string name, Func<object> get, Action<object> set, object ours)
        {
            rows.Add(new Row { Name = name, Get = get, Set = set, Ours = ours });
        }

        private static void Take(List<Row> rows)
        {
            foreach (Row r in rows)
                r.Theirs = r.Get();
        }

        private static void Hold(List<Row> rows)
        {
            foreach (Row r in rows)
            {
                object now = r.Get();
                if (Equals(now, r.Ours))
                    continue;

                // Not ours: as found the first time, written by someone else since otherwise.
                if (!Equals(now, r.Theirs))
                {
                    r.Theirs = now;
                    Log.Msg("lumina: " + r.Name + " set to " + Text(now) + " elsewhere (Lumina) -- kept to give back; Light and Shade's drawn");
                }

                r.Set(r.Ours);
            }
        }

        private static void Put(List<Row> rows)
        {
            foreach (Row r in rows)
            {
                if (Equals(r.Get(), r.Ours))
                    r.Set(r.Theirs);
            }

            rows.Clear();
        }

        private static string Text(object v)
        {
            if (v == null)
                return "none";
            if (v is float)
                return ((float)v).ToString("F3");
            UnityEngine.Object o = v as UnityEngine.Object;
            return o != null ? "'" + o.name + "'" : v.ToString();
        }
    }
}
