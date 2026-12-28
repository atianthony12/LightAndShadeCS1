using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using ColossalFramework;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Lighting
{
    /// <summary>
    /// Light and Shade off means the game untouched (the author, 2026-10-29: "When Light and Shade is disabled,
    /// it should not affect the game's graphics at all"). This checks it in the game: everything Light and
    /// Shade writes or could leave behind -- the main camera's effects and their fields, its command
    /// buffers, the sun's and the moon's shadows and buffers, the quality and render settings, the
    /// built-in shaders, DayNightProperties' / FogProperties' / RenderProperties' fields, the lamps'
    /// material, the globals other mods read, every texture's filtering -- is read before Light and Shade
    /// first comes on in a city, and again 3 and 6 s after it is switched off; what is not as it was
    /// (and holds still between the two later reads) is logged, one line each.
    /// </summary>
    /// <remarks>
    /// While Light and Shade has not yet been on, the reading is taken again every 5 s (a Render It!
    /// profile chosen meanwhile is the game as it is); a value that moves between those readings, or
    /// between the two after the switch, follows the clock or the camera and is left out. A Render
    /// It! profile or a game option changed while Light and Shade was on shows here too: it is the
    /// game's own change, not Light and Shade's.
    /// </remarks>
    public sealed class OffCheck
    {
        private const float BaselineEvery = 5f, FirstAfter = 3f, SecondAfter = 6f;

        /// <summary>Values that follow the clock, the zoom or the camera, whatever Light and Shade does.</summary>
        private static readonly HashSet<string> Moving = new HashSet<string>
        {
            "DayNightProperties.m_TimeOfDay",
            "camera FilmGrainEffect#1.m_AmountScalar",
            "QualitySettings.shadowDistance",
        };

        /// <summary>Camera components whose fields are the camera's place, not its look.</summary>
        private static readonly HashSet<string> PlaceOnly = new HashSet<string> { "CameraController", "CinematicCameraController", "FrameGrab" };

        private Reading _before, _first;
        private readonly HashSet<string> _volatile = new HashSet<string>();
        private bool _everOn, _on;
        private float _nextBaseline, _offAt = -1f;

        /// <summary>
        /// Every frame before the game lights it, and before each quarter second's holds: the reading
        /// kept while Light and Shade has never been on, frozen as it comes on, compared after it goes off.
        /// </summary>
        public void Tick(bool lightOn, DayNightProperties game)
        {
            float now = Time.realtimeSinceStartup;
            try
            {
                if (lightOn)
                {
                    if (!_on)
                    {
                        _on = true;
                        if (!_everOn)
                        {
                            _everOn = true;
                            Reading full = Reading.Take(game, true);
                            if (_before != null)
                                MarkMoving(_before, full);
                            _before = full;
                            Log.Msg("off check: the game as it is before Light and Shade kept (" + _before.Values.Count + " values, " + _before.Filters.Count +
                                    " textures' filtering) -- compared again 3 s after Light and Shade is switched off");
                        }
                    }

                    _offAt = -1f;
                    _first = null;
                    return;
                }

                if (!_everOn)
                {
                    if (now >= _nextBaseline)
                    {
                        _nextBaseline = now + BaselineEvery;
                        Reading reading = Reading.Take(game, false);
                        if (_before != null)
                            MarkMoving(_before, reading);
                        _before = reading;
                    }

                    return;
                }

                if (!_on)
                    return;

                if (_offAt < 0f)
                {
                    _offAt = now;
                    return;
                }

                if (_first == null && now - _offAt >= FirstAfter)
                {
                    _first = Reading.Take(game, false);
                    return;
                }

                if (_first != null && now - _offAt >= SecondAfter)
                {
                    Reading second = Reading.Take(game, true);
                    MarkMoving(_first, second);
                    Report(_before, second);
                    _on = false;
                    _first = null;
                    _offAt = -1f;
                }
            }
            catch (Exception e)
            {
                // A check, never a reason to stop the light: said once, then off for the city.
                _everOn = true;
                _on = false;
                _offAt = -1f;
                Log.Error("off check: reading the game's settings threw; not checked in this city", e);
            }
        }

        private void MarkMoving(Reading a, Reading b)
        {
            foreach (KeyValuePair<string, string> v in a.Values)
            {
                string other;
                if (b.Values.TryGetValue(v.Key, out other) && other != v.Value)
                    _volatile.Add(v.Key);
            }
        }

        private void Report(Reading before, Reading now)
        {
            var keys = new SortedDictionary<string, bool>(StringComparer.Ordinal);
            foreach (string k in before.Values.Keys)
                keys[k] = true;
            foreach (string k in now.Values.Keys)
                keys[k] = true;

            var lines = new List<string>();
            int compared = 0;
            foreach (string k in keys.Keys)
            {
                if (_volatile.Contains(k) || Moving.Contains(k))
                    continue;
                compared++;
                string a, b;
                if (!before.Values.TryGetValue(k, out a))
                    a = "(none)";
                if (!now.Values.TryGetValue(k, out b))
                    b = "(none)";
                if (a != b)
                    lines.Add(k + ": " + a + " -> " + b);
            }

            int filters = 0, filtersDiffer = 0;
            var filterExamples = new List<string>();
            foreach (KeyValuePair<int, string> f in now.Filters)
            {
                string was;
                if (!before.Filters.TryGetValue(f.Key, out was))
                    continue;
                filters++;
                if (was == f.Value)
                    continue;
                filtersDiffer++;
                if (filterExamples.Count < 5)
                {
                    string name;
                    now.FilterNames.TryGetValue(f.Key, out name);
                    filterExamples.Add("'" + name + "' " + was + " -> " + f.Value);
                }
            }

            if (filtersDiffer > 0)
                lines.Add("textures: " + filtersDiffer + " of " + filters + " filtered otherwise (aniso / mip bias), e.g. " + string.Join("; ", filterExamples.ToArray()));

            if (lines.Count == 0)
            {
                Log.Msg("off check: Light and Shade off -- the game as it was before Light and Shade came on (" + compared + " values and " + filters +
                        " textures' filtering the same; " + _volatile.Count + " that follow the clock or the camera left out)");
                return;
            }

            Log.Warn("off check: Light and Shade off -- " + lines.Count + " thing(s) not as before Light and Shade came on (of " + compared + " values and " + filters +
                     " textures; a Render It! profile or a game option changed meanwhile shows here too):");
            foreach (string line in lines)
                Log.Msg("off check:   " + line);
        }

        /// <summary>One reading of the game's render state: "where.what" -> its value as text; every texture's filtering apart.</summary>
        private sealed class Reading
        {
            public readonly Dictionary<string, string> Values = new Dictionary<string, string>();
            public readonly Dictionary<int, string> Filters = new Dictionary<int, string>();
            public readonly Dictionary<int, string> FilterNames = new Dictionary<int, string>();

            public static Reading Take(DayNightProperties game, bool textures)
            {
                var r = new Reading();
                r.Settings();
                Camera camera = GameCamera.Get();
                if (camera != null)
                    r.CameraState(camera);
                if (game != null)
                {
                    r.Fields("DayNightProperties", game);
                    DayNightProperties.AmbientColor ambient = game.m_AmbientColor;
                    if (ambient != null)
                    {
                        r.Values["DayNightProperties.m_AmbientColor.sky"] = Text(ambient.skyColor);
                        r.Values["DayNightProperties.m_AmbientColor.equator"] = Text(ambient.equatorColor);
                        r.Values["DayNightProperties.m_AmbientColor.ground"] = Text(ambient.groundColor);
                    }

                    r.LightState("sun", game.sunLightSource);
                    r.LightState("moon", game.moonLightSource);
                }

                r.Fields("FogProperties", UnityEngine.Object.FindObjectOfType<FogProperties>());
                r.Fields("RenderProperties", UnityEngine.Object.FindObjectOfType<RenderProperties>());
                if (Singleton<RenderManager>.exists && Singleton<RenderManager>.instance.lightSystem != null)
                {
                    LightSystem lights = Singleton<RenderManager>.instance.lightSystem;
                    r.Values["lamps material"] = Text(lights.m_lightMaterial);
                    // With the shader's own number: Light and Shade's halo shader has the game's name (HaloLight).
                    r.Values["lamps volume material"] = Halo(lights.m_lightMaterialVolume);
                    r.Values["lamps group volume material"] = Halo(lights.m_lightMaterialVolumeGroup);
                }

                if (textures)
                    r.TextureFilters();
                return r;
            }

            private void Settings()
            {
                Values["QualitySettings.shadows"] = QualitySettings.shadows.ToString();
                Values["QualitySettings.shadowResolution"] = QualitySettings.shadowResolution.ToString();
                Values["QualitySettings.shadowProjection"] = QualitySettings.shadowProjection.ToString();
                Values["QualitySettings.shadowCascades"] = QualitySettings.shadowCascades.ToString();
                Values["QualitySettings.shadowCascade2Split"] = Text(QualitySettings.shadowCascade2Split);
                Values["QualitySettings.shadowCascade4Split"] = Text(QualitySettings.shadowCascade4Split);
                Values["QualitySettings.shadowDistance"] = Text(QualitySettings.shadowDistance);
                Values["QualitySettings.shadowNearPlaneOffset"] = Text(QualitySettings.shadowNearPlaneOffset);
                Values["QualitySettings.anisotropicFiltering"] = QualitySettings.anisotropicFiltering.ToString();
                Values["QualitySettings.masterTextureLimit"] = QualitySettings.masterTextureLimit.ToString();
                Values["QualitySettings.lodBias"] = Text(QualitySettings.lodBias);
                Values["QualitySettings.pixelLightCount"] = QualitySettings.pixelLightCount.ToString();
                Values["QualitySettings.antiAliasing"] = QualitySettings.antiAliasing.ToString();

                Values["RenderSettings.ambientMode"] = RenderSettings.ambientMode.ToString();
                Values["RenderSettings.ambientIntensity"] = Text(RenderSettings.ambientIntensity);
                Values["RenderSettings.reflectionIntensity"] = Text(RenderSettings.reflectionIntensity);
                Values["RenderSettings.defaultReflectionMode"] = RenderSettings.defaultReflectionMode.ToString();
                Values["RenderSettings.customReflection"] = Text(RenderSettings.customReflection);
                Values["RenderSettings.fog"] = RenderSettings.fog.ToString();
                Values["RenderSettings.skybox"] = Text(RenderSettings.skybox);
                Material sky = RenderSettings.skybox;
                if (sky != null && sky.HasProperty("_MoonSampler"))
                    Values["skybox _MoonSampler"] = Text(sky.GetTexture("_MoonSampler"));

                Values["GraphicsSettings.lightsUseLinearIntensity"] = GraphicsSettings.lightsUseLinearIntensity.ToString();
                foreach (BuiltinShaderType t in Enum.GetValues(typeof(BuiltinShaderType)))
                {
                    try
                    {
                        Values["GraphicsSettings " + t] = GraphicsSettings.GetShaderMode(t) + " " + Text(GraphicsSettings.GetCustomShader(t));
                    }
                    catch (Exception)
                    {
                        // Not every type takes a custom shader on every platform.
                    }
                }

                // The globals other mods read from Light and Shade (Real Glass's water, Volumetric Weather's clouds)
                // and the game's edge fog Light and Shade writes over.
                Values["global _RLSkyLightCubeWeight"] = Text(Shader.GetGlobalFloat("_RLSkyLightCubeWeight"));
                Values["global _RLAmbientHeld"] = Text(Shader.GetGlobalFloat("_RLAmbientHeld"));
                Values["global _RLCloudLight"] = Text(Shader.GetGlobalFloat("_RLCloudLight"));
                Values["global _FogParams0.x"] = Text(Shader.GetGlobalVector("_FogParams0").x);
            }

            private void CameraState(Camera camera)
            {
                Values["camera fieldOfView"] = Text(camera.fieldOfView);
                Values["camera depthTextureMode"] = camera.depthTextureMode.ToString();
                Values["camera allowHDR"] = camera.allowHDR.ToString();
                Values["camera renderingPath"] = camera.renderingPath.ToString();
                Values["camera clearFlags"] = camera.clearFlags.ToString();
                Values["camera useJitteredProjectionMatrixForTransparentRendering"] = camera.useJitteredProjectionMatrixForTransparentRendering.ToString();

                foreach (CameraEvent e in Enum.GetValues(typeof(CameraEvent)))
                {
                    string names = Buffers(camera.GetCommandBuffers(e));
                    if (names != null)
                        Values["camera buffers at " + e] = names;
                }

                var seen = new Dictionary<string, int>();
                var order = new List<string>();
                foreach (Component c in camera.GetComponents<Component>())
                {
                    if (c == null)
                        continue;
                    string type = c.GetType().Name;
                    int n;
                    seen.TryGetValue(type, out n);
                    seen[type] = ++n;
                    string key = "camera " + type + "#" + n;
                    var b = c as Behaviour;
                    Values[key] = b != null ? (b.enabled ? "on" : "off") : "present";
                    order.Add(type);
                    if (PlaceOnly.Contains(type) || c is Transform || c is Camera)
                        continue;
                    Fields(key, c);
                    if (type == "PostProcessingBehaviour")
                        StackModels(key, c);
                }

                Values["camera components in order"] = string.Join(", ", order.ToArray());
            }

            private void LightState(string which, Light light)
            {
                if (light == null)
                    return;
                string k = which + " light ";
                Values[k + "shadows"] = light.shadows.ToString();
                Values[k + "shadowStrength"] = Text(light.shadowStrength);
                Values[k + "shadowBias"] = Text(light.shadowBias);
                Values[k + "shadowNormalBias"] = Text(light.shadowNormalBias);
                Values[k + "shadowNearPlane"] = Text(light.shadowNearPlane);
                Values[k + "shadowResolution"] = light.shadowResolution.ToString();
                Values[k + "shadowCustomResolution"] = light.shadowCustomResolution.ToString();
                Values[k + "renderMode"] = light.renderMode.ToString();
                Values[k + "cullingMask"] = light.cullingMask.ToString();
                Values[k + "cookie"] = Text(light.cookie);
                foreach (LightEvent e in Enum.GetValues(typeof(LightEvent)))
                {
                    string names = Buffers(light.GetCommandBuffers(e));
                    if (names != null)
                        Values[k + "buffers at " + e] = names;
                }
            }

            /// <summary>Render It!'s Post-processing Stack v1: each of its profile's models on or off.</summary>
            private void StackModels(string key, Component stack)
            {
                const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                FieldInfo f = stack.GetType().GetField("profile", any);
                object profile = f != null ? f.GetValue(stack) : null;
                if (profile == null)
                    return;
                foreach (FieldInfo m in profile.GetType().GetFields(any))
                {
                    object model = m.GetValue(profile);
                    PropertyInfo enabled = model != null ? model.GetType().GetProperty("enabled", any) : null;
                    if (enabled != null && enabled.PropertyType == typeof(bool))
                        Values[key + " profile." + m.Name + ".enabled"] = enabled.GetValue(model, null).ToString();
                }
            }

            /// <summary>Every public field whose value reads as text: numbers, switches, colours, vectors, gradients, curves, assets' names.</summary>
            private void Fields(string key, object o)
            {
                if (o == null || (o is UnityEngine.Object && (UnityEngine.Object)o == null))
                    return;
                foreach (FieldInfo f in o.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public))
                {
                    string text;
                    try
                    {
                        text = Text(f.GetValue(o));
                    }
                    catch (Exception)
                    {
                        continue;
                    }

                    if (text != null)
                        Values[key + "." + f.Name] = text;
                }
            }

            private void TextureFilters()
            {
                foreach (Texture t in Resources.FindObjectsOfTypeAll<Texture>())
                {
                    if (t == null)
                        continue;
                    int id = t.GetInstanceID();
                    Filters[id] = t.anisoLevel + " / " + t.mipMapBias.ToString("R", CultureInfo.InvariantCulture);
                    FilterNames[id] = t.name;
                }
            }

            private static string Buffers(CommandBuffer[] buffers)
            {
                if (buffers == null || buffers.Length == 0)
                    return null;
                var names = new string[buffers.Length];
                for (int i = 0; i < buffers.Length; i++)
                    names[i] = "'" + buffers[i].name + "'";
                return string.Join(", ", names);
            }

            private static string Halo(Material m)
            {
                return Text(m) + (m != null && m.shader != null ? " #" + m.shader.GetInstanceID() : "");
            }

            private static string Text(float v)
            {
                return v.ToString("R", CultureInfo.InvariantCulture);
            }

            private static string Text(Vector3 v)
            {
                return Text(v.x) + " " + Text(v.y) + " " + Text(v.z);
            }

            private static string Text(object v)
            {
                if (v == null)
                    return "null";
                if (v is float)
                    return Text((float)v);
                if (v is double)
                    return ((double)v).ToString("R", CultureInfo.InvariantCulture);
                if (v is bool || v is int || v is uint || v is long || v is short || v is byte || v is string || v is Enum)
                    return Convert.ToString(v, CultureInfo.InvariantCulture);
                if (v is Color)
                {
                    Color c = (Color)v;
                    return Text(c.r) + " " + Text(c.g) + " " + Text(c.b) + " " + Text(c.a);
                }

                if (v is Color32)
                {
                    Color32 c = (Color32)v;
                    return c.r + " " + c.g + " " + c.b + " " + c.a;
                }

                if (v is Vector2)
                    return Text(((Vector2)v).x) + " " + Text(((Vector2)v).y);
                if (v is Vector3)
                    return Text((Vector3)v);
                if (v is Vector4)
                {
                    Vector4 q = (Vector4)v;
                    return Text(q.x) + " " + Text(q.y) + " " + Text(q.z) + " " + Text(q.w);
                }

                var gradient = v as Gradient;
                if (gradient != null)
                {
                    var sb = new StringBuilder(gradient.mode.ToString());
                    foreach (GradientColorKey k in gradient.colorKeys)
                        sb.Append(" ").Append(Text(k.time)).Append(":").Append(Text(k.color.r)).Append(",").Append(Text(k.color.g)).Append(",").Append(Text(k.color.b));
                    return sb.ToString();
                }

                var curve = v as AnimationCurve;
                if (curve != null)
                {
                    var sb = new StringBuilder("curve");
                    foreach (Keyframe k in curve.keys)
                        sb.Append(" ").Append(Text(k.time)).Append(":").Append(Text(k.value));
                    return sb.ToString();
                }

                var asset = v as UnityEngine.Object;
                if (!ReferenceEquals(asset, null))
                {
                    if (asset == null)
                        return "null";
                    var material = asset as Material;
                    return material != null ? "'" + material.name + "' (" + (material.shader != null ? material.shader.name : "no shader") + ")" : "'" + asset.name + "'";
                }

                return null;
            }
        }
    }
}
