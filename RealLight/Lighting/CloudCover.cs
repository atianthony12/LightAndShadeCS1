using System;
using System.Reflection;
using ColossalFramework;
using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// How cloudy the sky is, 0..1: Volumetric Weather's cover when its clouds are drawn (read by
    /// reflection, never written), else the game's own weather. Looked up every 2 s; read every frame.
    /// And the light of its haze over the horizon, darkened on Natural's nights (<see cref="DarkenHaze"/>).
    /// </summary>
    /// <remarks>
    /// Volumetric Weather (the author's mod, ..\VolumetricClouds; its source read 2026-10-02):
    /// VolumetricClouds.Sky.CloudWeather.Coverage (static float, smoothed, what it renders with --
    /// 0.47 on a fair day by default, or its own Intensity slider); Settings.CloudsVisible and
    /// Settings.CloudShadows (BoolSetting, .value). Its clouds darken the ground through a COOKIE on
    /// the sun, never through the sun's intensity, so Light and Shade owning the sun's colour and strength
    /// does not undo them -- and with its shadows on, Light and Shade leaves the sun at full strength (the
    /// shadows do the dimming). It runs while its GameObject "VolumetricCloudsVolume" exists.
    ///
    /// The game alone: WeatherManager.m_currentCloud, and rain as Volumetric Weather reads it
    /// (CloudWeather.Overcast: rain eased out, 1 - (1 - rain)^2, or the cloud, whichever is more).
    /// </remarks>
    public sealed class CloudCover
    {
        private const string VolumeName = "VolumetricCloudsVolume";
        private const float LookInterval = 2f;

        private PropertyInfo _coverage;
        private object _cloudsVisible;
        private object _cloudShadows;
        private PropertyInfo _settingValue;
        private bool _searched;
        private float _nextLook;
        private bool _vwRunning;
        private MeshRenderer _volume;

        /// <summary>Where the cover came from, for the log: "Volumetric Weather", "the game's weather".</summary>
        public string Source { get; private set; }

        /// <summary>The clouds' shadows are drawn by Volumetric Weather.</summary>
        public bool ShadowsDrawn { get; private set; }

        public float Read()
        {
            float now = Time.realtimeSinceStartup;
            if (now >= _nextLook)
            {
                _nextLook = now + LookInterval;
                if (!_searched)
                    Find();
                // Its renderer too: its material is what CloudFade reads (ReadLayer).
                GameObject volume = _coverage != null ? GameObject.Find(VolumeName) : null;
                _vwRunning = volume != null;
                _volume = volume != null ? volume.GetComponent<MeshRenderer>() : null;
            }

            if (_vwRunning && Bool(_cloudsVisible, true))
            {
                try
                {
                    Source = "Volumetric Weather";
                    ShadowsDrawn = Bool(_cloudShadows, true);
                    return Mathf.Clamp01((float)_coverage.GetValue(null, null));
                }
                catch (Exception)
                {
                    _coverage = null;
                }
            }

            Source = "the game's weather";
            ShadowsDrawn = false;
            if (!Singleton<WeatherManager>.exists)
                return 0f;

            WeatherManager weather = Singleton<WeatherManager>.instance;
            float rain = Mathf.Clamp01(weather.m_currentRain);
            float eased = 1f - (1f - rain) * (1f - rain);
            return Mathf.Max(eased, Mathf.Clamp01(weather.m_currentCloud));
        }

        private static readonly int IdCurve = Shader.PropertyToID("_Curve");
        private static readonly int IdCloudBottom = Shader.PropertyToID("_CloudBottom");
        private static readonly int IdCloudTop = Shader.PropertyToID("_CloudTop");
        private static readonly int IdMaxDistance = Shader.PropertyToID("_MaxDistance");
        private static readonly int IdCurveFade = Shader.PropertyToID("_CurveFade");
        private static readonly int IdNightOpacity = Shader.PropertyToID("_NightOpacity");
        private static readonly int IdCloudExtent = Shader.PropertyToID("_CloudExtent");
        private static readonly int IdEdgeStart = Shader.PropertyToID("_EdgeStart");
        private static readonly int IdSkyGlowMode = Shader.PropertyToID("_SkyGlowMode");

        /// <summary>
        /// Volumetric Weather's cloud layer as the material it draws with holds it (read, never written:
        /// every value is VW's material value, not a global; VW 1.5.3), for <see cref="CloudFade"/>. False
        /// while its clouds are not drawn (after the last <see cref="Read"/>) or the material lacks one.
        /// </summary>
        public bool ReadLayer(out CloudFade.Layer layer)
        {
            layer = new CloudFade.Layer();
            if (!_vwRunning || _volume == null || !_volume.enabled || !Bool(_cloudsVisible, true))
                return false;
            Material m = _volume.sharedMaterial;
            if (m == null || !m.HasProperty(IdCloudBottom) || !m.HasProperty(IdCloudTop) || !m.HasProperty(IdMaxDistance))
                return false;

            Vector4 curveFade = m.HasProperty(IdCurveFade) ? m.GetVector(IdCurveFade) : Vector4.zero;
            layer.Curve = m.HasProperty(IdCurve) ? m.GetVector(IdCurve).x : 0f;
            layer.Bottom = m.GetFloat(IdCloudBottom);
            layer.Top = m.GetFloat(IdCloudTop);
            layer.Reach = m.GetFloat(IdMaxDistance);
            layer.CurveShare = curveFade.x;
            layer.InverseHaze = curveFade.y;
            layer.MapEdge = curveFade.w;
            layer.NightOpacity = m.HasProperty(IdNightOpacity) ? m.GetFloat(IdNightOpacity) : 0f;
            layer.Extent = m.HasProperty(IdCloudExtent) ? m.GetFloat(IdCloudExtent) : 0f;
            layer.EdgeStart = m.HasProperty(IdEdgeStart) ? m.GetFloat(IdEdgeStart) : 0f;
            layer.Paint = m.HasProperty(IdSkyGlowMode) ? m.GetVector(IdSkyGlowMode).x : 0f;
            return layer.Top > layer.Bottom && layer.Reach > 0.0;
        }

        /// <summary>
        /// 1 with the eye (world y) up at Volumetric Weather's clouds and over them, 0 from 300 m under their base down (or without
        /// clouds): what covers the ground on the picture is then cloud, not water or glass (RealLight/Tone's _RLCloudsBelow).
        /// </summary>
        public float Aloft(float eyeY)
        {
            if (!_vwRunning || _volume == null || !_volume.enabled || !Bool(_cloudsVisible, true))
                return 0f;
            Material m = _volume.sharedMaterial;
            if (m == null || !m.HasProperty(IdCloudBottom))
                return 0f;
            return Mathf.SmoothStep(0f, 1f, (eyeY - (m.GetFloat(IdCloudBottom) - 300f)) / 300f);
        }

        private static readonly int IdHorizonHaze = Shader.PropertyToID("_HorizonHaze");
        private static readonly int IdSunColor = Shader.PropertyToID("_SunColor");
        private static readonly int IdAmbientColor = Shader.PropertyToID("_AmbientColor");
        private static readonly int IdUseDepth = Shader.PropertyToID("_UseDepth");
        private bool _loggedHaze, _hazeLite;
        private Shader _hazeShader;

        /// <summary>
        /// The haze Volumetric Weather (1.7.0 on) lays over the sky at the horizon, for a camera at this height: rgb its light x its
        /// share, a the share (<see cref="Horizon.CloudVeil"/>), as its material holds it now. Zero without it: no clouds, an
        /// older version, its Simpler clouds, its Curved clouds, a camera at the clouds' height.
        /// </summary>
        public Vector4 ReadHaze(float eyeY)
        {
            if (!_vwRunning || _volume == null || !_volume.enabled || !Bool(_cloudsVisible, true))
                return Vector4.zero;
            Material m = _volume.sharedMaterial;
            Shader shader = m != null ? m.shader : null;
            if (shader == null)
                return Vector4.zero;
            if (!ReferenceEquals(shader, _hazeShader))
            {
                // Its name is a new string at every reading: once a shader.
                _hazeShader = shader;
                _hazeLite = shader.name.EndsWith("Lite", StringComparison.Ordinal);
            }

            if (_hazeLite || !m.HasProperty(IdHorizonHaze) || !m.HasProperty(IdCloudBottom) || !m.HasProperty(IdSunColor) || !m.HasProperty(IdAmbientColor) ||
                !m.HasProperty(IdUseDepth) || m.GetFloat(IdUseDepth) < 0.5f)
                return Vector4.zero;

            Vector4 haze = m.GetVector(IdHorizonHaze);
            float under = m.GetFloat(IdCloudBottom) - eyeY;
            haze.w *= HazeLeft(under);
            float share = (float)Horizon.CloudVeil(haze.x, haze.y, under);
            if (!(share > 0f))
                return Vector4.zero;

            // Its HorizonAir().
            Vector4 air = (m.GetVector(IdAmbientColor) * 2.15f + m.GetVector(IdSunColor) * 0.64f) * haze.w;
            if (!_loggedHaze)
            {
                _loggedHaze = true;
                Log.Msg("sky: Volumetric Weather's haze over the horizon (" + (share * 100f).ToString("F0") + "%, light " + air.x.ToString("F2") + " " + air.y.ToString("F2") + " " +
                        air.z.ToString("F2") + ") laid over the sea too, as far as it is blended into the sky (said once)");
            }

            return new Vector4(air.x * share, air.y * share, air.z * share, share);
        }

        private bool _darken, _hooked;
        private double _hazeCover, _hazeSun, _hazeStyle;
        private Camera _hazeCamera;
        private MeshRenderer _darkened;
        private MaterialPropertyBlock _hazeBlock;
        private bool _loggedDark;

        /// <summary>
        /// Every frame while Light and Shade draws the sky: Volumetric Weather's haze keeps <see cref="Horizon.NightHazeLeft"/> of its
        /// light. Written over its renderer (a property block, as this camera is about to cull: after its own LateUpdate), never into
        /// its material or its settings, so taking it off (<see cref="LeaveHaze"/>) leaves everything as it was.
        /// </summary>
        public void DarkenHaze(Camera camera, double cover, double sunDeg, double skyStyle)
        {
            // As from far under the clouds: the camera's height only ever gives some of it back (OnPreCull).
            if (camera == null || !_vwRunning || !(Horizon.NightHazeLeft(cover, sunDeg, skyStyle, 1e6) < 1.0))
            {
                LeaveHaze();
                return;
            }

            _darken = true;
            _hazeCamera = camera;
            _hazeCover = cover;
            _hazeSun = sunDeg;
            _hazeStyle = skyStyle;
            if (!_hooked)
            {
                _hooked = true;
                Camera.onPreCull += OnPreCull;
            }
        }

        /// <summary>The haze as Volumetric Weather lights it.</summary>
        public void LeaveHaze()
        {
            _darken = false;
            _hazeCamera = null;
            if (_hooked)
            {
                _hooked = false;
                Camera.onPreCull -= OnPreCull;
            }

            TakeOff();
        }

        private void TakeOff()
        {
            if (_darkened != null)
                _darkened.SetPropertyBlock(null);
            _darkened = null;
        }

        private float HazeLeft(float under)
        {
            return _darken ? (float)Horizon.NightHazeLeft(_hazeCover, _hazeSun, _hazeStyle, under) : 1f;
        }

        private void OnPreCull(Camera camera)
        {
            if (camera == null || !ReferenceEquals(camera, _hazeCamera))
                return;

            Material m = _volume != null ? _volume.sharedMaterial : null;
            float left = m != null && m.HasProperty(IdHorizonHaze) && m.HasProperty(IdCloudBottom)
                ? HazeLeft(m.GetFloat(IdCloudBottom) - camera.transform.position.y) : 1f;
            if (!(left < 1f))
            {
                TakeOff();
                return;
            }

            if (!ReferenceEquals(_darkened, _volume))
                TakeOff();
            if (_hazeBlock == null)
                _hazeBlock = new MaterialPropertyBlock();
            Vector4 haze = m.GetVector(IdHorizonHaze);
            haze.w *= left;
            _hazeBlock.SetVector(IdHorizonHaze, haze);
            _volume.SetPropertyBlock(_hazeBlock);
            _darkened = _volume;
            if (!_loggedDark)
            {
                _loggedDark = true;
                Log.Msg("sky: Natural's night -- Volumetric Weather's haze over the horizon keeps " + (left * 100f).ToString("F0") + "% of its light at " +
                        (_hazeCover * 100).ToString("F0") + "% cover (none up to " + (Horizon.DarkHazeTo * 100).ToString("F0") + "%, all of it from " +
                        (Horizon.HazeAsItIsFrom * 100).ToString("F0") + "%; said once)");
            }
        }

        /// <summary>The haze's line in the light's log: what it keeps of its light now.</summary>
        public string HazeLine()
        {
            return _darkened != null ? ", its horizon haze at " + (HazeLeft(1e6f) * 100f).ToString("F0") + "% of its light (Natural's night)" : "";
        }

        private void Find()
        {
            _searched = true;
            try
            {
                foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (assembly.GetName().Name != "VolumetricClouds")
                        continue;

                    Type weather = assembly.GetType("VolumetricClouds.Sky.CloudWeather", false);
                    Type settings = assembly.GetType("VolumetricClouds.Settings", false);
                    if (weather == null)
                        continue;

                    _coverage = weather.GetProperty("Coverage", BindingFlags.Public | BindingFlags.Static);
                    if (settings != null)
                    {
                        _cloudsVisible = Static(settings, "CloudsVisible");
                        _cloudShadows = Static(settings, "CloudShadows");
                        if (_cloudsVisible != null)
                            _settingValue = _cloudsVisible.GetType().GetProperty("value", BindingFlags.Public | BindingFlags.Instance);
                    }

                    Log.Msg("light: Volumetric Weather found (" + assembly.GetName().Version + "): its cloud cover " +
                            (_coverage != null ? "is read" : "CANNOT be read") + ", its clouds' and shadows' switches " +
                            (_settingValue != null ? "are read" : "cannot be read (taken as on)"));
                    return;
                }
            }
            catch (Exception e)
            {
                Log.Warn("light: could not look for Volumetric Weather: " + e.Message);
                _coverage = null;
            }
        }

        private static object Static(Type type, string property)
        {
            PropertyInfo p = type.GetProperty(property, BindingFlags.Public | BindingFlags.Static);
            return p != null ? p.GetValue(null, null) : null;
        }

        private bool Bool(object setting, bool fallback)
        {
            if (setting == null || _settingValue == null)
                return fallback;

            try
            {
                return (bool)_settingValue.GetValue(setting, null);
            }
            catch (Exception)
            {
                return fallback;
            }
        }
    }
}
