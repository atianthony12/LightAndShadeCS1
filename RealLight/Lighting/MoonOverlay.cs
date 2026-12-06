using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Lighting
{
    /// <summary>
    /// Light and Shade's moon (<see cref="Moon"/>): drawn by RealLight/Sky's pass 2 from its own command
    /// buffer on the main camera, after the real sky (kept last at its event), day and night; the
    /// game's moon hidden in its skybox; the moon's light turned to where this moon stands.
    /// </summary>
    /// <remarks>
    /// The game's skybox (Hidden/DayNight/Skybox, D3D11 disassembly 2026-10-26) draws the moon where
    /// the sun is below 0.25 up: _MoonSampler (the theme's m_MoonTexture, .a its disc) along
    /// _MoonMat (the moon light's worldToLocal), the space cube x (1 - its alpha), and two coronas
    /// (_MoonInnerCorona / _MoonOuterCorona rgb / (1.05 + (1 + d.z) w)). Hidden by a clear texture and
    /// black coronas on RenderSettings.skybox, after the game wrote them in Refresh (this runs in its
    /// postfix): the stars stay. Given back by itself: the game writes them every frame.
    ///
    /// The moon's light: DayNightProperties.m_MoonLight, turned by the game (UpdateMoon) to the sun's
    /// direction only with the night sky Rotated; Fixed leaves it as the theme set it -- so its
    /// rotation is kept and put back.
    /// </remarks>
    public sealed class MoonOverlay
    {
        private static readonly int IdDir = Shader.PropertyToID("_RLMoonDir");
        private static readonly int IdRight = Shader.PropertyToID("_RLMoonRight");
        private static readonly int IdUp = Shader.PropertyToID("_RLMoonUp");
        private static readonly int IdSun = Shader.PropertyToID("_RLMoonSun");
        private static readonly int IdLight = Shader.PropertyToID("_RLMoonLight");
        private static readonly int IdParams = Shader.PropertyToID("_RLMoonParams");
        private static readonly int IdGameMoon = Shader.PropertyToID("_MoonSampler");
        private static readonly int IdGameInner = Shader.PropertyToID("_MoonInnerCorona");
        private static readonly int IdGameOuter = Shader.PropertyToID("_MoonOuterCorona");

        private readonly Material _material;
        private readonly Mesh _cube;
        private readonly CommandBuffer _buffer;
        private readonly Texture2D _clear;
        private Camera _camera;
        private CameraEvent _event;
        private bool _movedLogged;

        private Transform _light;
        private Quaternion _lightWas;
        private bool _loggedHidden;

        private MoonOverlay(Shader shader)
        {
            _material = new Material(shader) { name = "RealLightMoon", hideFlags = HideFlags.HideAndDontSave };
            _cube = SkyOverlay.Cube("RealLightMoonCube");
            _buffer = new CommandBuffer { name = "RealLight moon" };
            _buffer.DrawMesh(_cube, Matrix4x4.identity, _material, 0, 2);
            _clear = new Texture2D(1, 1, TextureFormat.RGBA32, false, true) { name = "RealLightNoMoon", hideFlags = HideFlags.HideAndDontSave };
            _clear.SetPixel(0, 0, new Color(0f, 0f, 0f, 0f));
            _clear.Apply(false);
        }

        /// <summary>Null when the sky's shader is missing or unsupported here (logged by ShaderBundle): the game's moon stays.</summary>
        public static MoonOverlay Create()
        {
            Shader shader = ShaderBundle.Get(ShaderBundle.Sky);
            return shader != null ? new MoonOverlay(shader) : null;
        }

        public bool Attached
        {
            get { return _camera != null; }
        }

        /// <summary>How far it stands from the sun now (degrees, 0 new .. 180 full), for the log.</summary>
        public double Elongation { get; private set; }

        /// <summary>Its height now (degrees), for the log.</summary>
        public double Elevation { get; private set; }

        /// <summary>Toward it now (world, unit): the stars' sky brightens round it (StarOverlay).</summary>
        public Vector3 Toward { get; private set; }

        /// <summary>A full moon's highlands' radiance at 100% now (for <see cref="Moon.Shown"/> through the sky's curve), for the log.</summary>
        public double Radiance { get; private set; }

        private double _radianceShare = double.NaN, _radianceTone = double.NaN, _radiance;

        /// <summary>On this camera (the main one), after the real sky: kept last at its event.</summary>
        public void Attach(Camera camera)
        {
            if (camera == null)
            {
                Detach();
                return;
            }

            CameraEvent at = camera.clearFlags == CameraClearFlags.Skybox ? CameraEvent.AfterSkybox : CameraEvent.BeforeImageEffectsOpaque;
            if (camera != _camera || at != _event)
            {
                Detach();
                camera.AddCommandBuffer(at, _buffer);
                _camera = camera;
                _event = at;
                Log.Msg("moon: Light and Shade's moon is drawn on '" + camera.name + "' at " + at + " -- its phase by the game's days (" +
                        Moon.SynodicDays.ToString("F2") + " a month, the first night full), the game's moon hidden, its light from where it stands (at least " +
                        Moon.LightFrom.ToString("F0") + " deg up)");
            }

            KeepLast();
        }

        public void Detach()
        {
            if (_camera == null)
                return;
            try
            {
                _camera.RemoveCommandBuffer(_event, _buffer);
            }
            catch (Exception)
            {
                // A camera destroyed with the city takes its buffers with it.
            }

            _camera = null;
            _movedLogged = false;
        }

        /// <summary>
        /// Every frame the game lights (its Refresh postfix), while the moon is Light and Shade's: where it
        /// stands, its phase and brightness on the material; the game's moon hidden; its light turned.
        /// </summary>
        /// <param name="game">The game's day and night, as it wrote this frame.</param>
        /// <param name="cycles">The game's days and nights so far (SimulationManager), fractions included.</param>
        /// <param name="tone">The camera's own tonemapper, which the sky's pixels go through under the real sky.</param>
        /// <param name="pictureShare">How much of the sky's pixels go through Light and Shade's picture instead (Moon.ShownAs).</param>
        /// <param name="brightness">The slider: 1 = a full moon's highlands shown at <see cref="Moon.Shown"/>.</param>
        /// <param name="size">The slider: 1 = <see cref="Moon.Radius"/> degrees.</param>
        /// <param name="day">0 night .. 1 day: the real sky drawn behind it (its weight), the moon then a share of that sky's light.</param>
        public void Apply(DayNightProperties game, double cycles, GameTonemap tone, double pictureShare, double brightness, double size, double day)
        {
            double e = Moon.Elongation(cycles);
            Elongation = e > 180.0 ? 360.0 - e : e;

            // The game's sun turn, e degrees behind (Moon's remarks): at e = 0 exactly the game's sun.
            Quaternion pole = Quaternion.Euler(0f, game.m_Longitude, game.m_Latitude);
            float turn = game.m_TimeOfDay * 360f / 24f - 90f - (float)e;
            Vector3 toMoon = -(pole * Quaternion.Euler(turn, 0f, 0f) * Vector3.forward).normalized;
            Elevation = Math.Asin(Mathf.Clamp(toMoon.y, -1f, 1f)) * 180.0 / Math.PI;
            Toward = toMoon;

            // The face: north toward the celestial pole (pole x right: up from the north horizon at a
            // northern latitude, the noon sun's opposite), right as seen.
            Vector3 north = pole * Vector3.right;
            Vector3 up = (north - Vector3.Dot(north, toMoon) * toMoon).normalized;
            if (up.sqrMagnitude < 0.5f)
                up = Vector3.up;
            Vector3 right = Vector3.Cross(up, toMoon).normalized;

            double radius = Moon.Radius * Math.Max(0.05, size) * Math.PI / 180.0;
            // The radiance for Moon.Shown, found again only when the curve it goes through changed.
            pictureShare = Math.Round(Math.Max(0.0, Math.Min(1.0, pictureShare)), 2);
            double toneKey = tone.On ? tone.Exposure + tone.Gamma * 7.0 + tone.W * 13.0 : -1.0;
            if (pictureShare != _radianceShare || toneKey != _radianceTone)
            {
                _radianceShare = pictureShare;
                _radianceTone = toneKey;
                _radiance = Moon.RadianceShownAs(tone, pictureShare, Moon.Shown);
            }

            Radiance = _radiance;
            Rgb light = Moon.Colour * (_radiance * Math.Max(0.0, brightness));
            double sunHeight = Math.Asin(Mathf.Clamp(game.sunDir.y, -1f, 1f)) * 180.0 / Math.PI;
            bool drawn = game.m_NightSky != DayNightProperties.NightSkyOptions.Disabled;

            _material.SetVector(IdDir, new Vector4(toMoon.x, toMoon.y, toMoon.z, (float)Math.Sin(radius)));
            _material.SetVector(IdRight, new Vector4(right.x, right.y, right.z, 0f));
            _material.SetVector(IdUp, new Vector4(up.x, up.y, up.z, 0f));
            Vector3 sun = game.sunDir.normalized;
            _material.SetVector(IdSun, new Vector4(sun.x, sun.y, sun.z, (float)Moon.EarthshineAt(e)));
            _material.SetVector(IdLight, drawn
                ? new Vector4((float)light.R, (float)light.G, (float)light.B, (float)Math.Max(0.0, Math.Min(1.0, day)))
                : Vector4.zero);
            _material.SetVector(IdParams, new Vector4((float)Moon.DayShare, drawn ? (float)Moon.HidesStars(sunHeight) : 0f, 0f, 0f));

            HideGameMoon();
            TurnLight(game, toMoon);
        }

        /// <summary>The moon's light back as it was (the theme's turn, or the game's next frame) and nothing of the skybox held.</summary>
        public void GiveBack()
        {
            if (_light != null)
            {
                try
                {
                    _light.rotation = _lightWas;
                }
                catch (Exception)
                {
                    // Gone with the city.
                }

                _light = null;
            }
        }

        public void Destroy()
        {
            Detach();
            GiveBack();
            _buffer.Release();
            UnityEngine.Object.Destroy(_material);
            UnityEngine.Object.Destroy(_cube);
            UnityEngine.Object.Destroy(_clear);
        }

        private void HideGameMoon()
        {
            Material sky = RenderSettings.skybox;
            if (sky == null || !sky.HasProperty(IdGameMoon))
                return;

            sky.SetTexture(IdGameMoon, _clear);
            sky.SetVector(IdGameInner, Vector4.zero);
            sky.SetVector(IdGameOuter, Vector4.zero);
            if (!_loggedHidden)
            {
                _loggedHidden = true;
                Log.Msg("moon: the game's moon and its coronas hidden in '" + sky.name + "' (the stars kept)");
            }
        }

        private void TurnLight(DayNightProperties game, Vector3 toMoon)
        {
            Transform light = game.m_MoonLight;
            if (light == null)
                return;

            if (light != _light)
            {
                GiveBack();
                _light = light;
                _lightWas = light.rotation;
            }

            double x, y, z;
            Moon.LightDirection(toMoon.x, toMoon.y, toMoon.z, out x, out y, out z);
            light.forward = -new Vector3((float)x, (float)y, (float)z);
        }

        /// <summary>After the real sky at the same event (SkyOverlay attaches there too): Unity only appends, so taken off and added again when anything came after.</summary>
        private void KeepLast()
        {
            try
            {
                CommandBuffer[] there = _camera.GetCommandBuffers(_event);
                if (there.Length < 2 || there[there.Length - 1].name == _buffer.name)
                    return;
                _camera.RemoveCommandBuffer(_event, _buffer);
                _camera.AddCommandBuffer(_event, _buffer);
                if (!_movedLogged)
                {
                    _movedLogged = true;
                    Log.Msg("moon: put last at " + _event + " on '" + _camera.name + "' (after " + (there.Length - 1) + " other buffer(s) there)");
                }
            }
            catch (Exception e)
            {
                Log.Warn("moon: could not keep last at " + _event + " -- " + e.Message);
            }
        }
    }
}
