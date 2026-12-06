using System;
using System.Reflection;
using ColossalFramework;
using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// How cloudy the sky is, 0..1: Volumetric Weather's cover when its clouds are drawn (read by
    /// reflection, never written), else the game's own weather. Looked up every 2 s; read every frame.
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
