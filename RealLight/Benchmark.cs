using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using ColossalFramework.UI;
using RealLight.Lighting;
using RealLight.UI;
using UnityEngine;

namespace RealLight
{
    /// <summary>
    /// What each of Light and Shade's heavier features costs on THIS machine, on one parked view: the
    /// frame time with the player's settings, then with each feature switched off alone, then with
    /// all of them off, then with Light and Shade off, then the settings again. The numbers behind the
    /// performance presets. Started from the options page ("Run the benchmark"); it waits for the
    /// options to close, counts down, and runs hands off for about five minutes.
    /// </summary>
    /// <remarks>
    /// Each step switches its rows exactly as the panel does (the row's value, then its own hook),
    /// lets the change settle, then times every frame (Time.unscaledDeltaTime). The settings file is
    /// not written while it runs (<see cref="SettingsXml.Held"/>): a crash leaves the player's file as
    /// it was. The simulation is paused for it (the light and the city stand still) and given back.
    /// Drift (the GPU warming, the city's streaming) is taken out by measuring the player's settings
    /// first and last and reading each step against the line between them.
    ///
    /// It stops, giving everything back, when a dialog opens, the game loses focus or the city
    /// unloads. The result goes to LightAndShade.log and to "LightAndShade benchmark &lt;date&gt;.txt" next to it.
    /// </remarks>
    public sealed class Benchmark : MonoBehaviour
    {
        private const float StartDelay = 5f;
        private const float Settle = 4f;
        private const float Measure = 8f;

        /// <summary>A step: rows switched OFF together (and a choice set). Empty = the player's settings as they are.</summary>
        private sealed class Step
        {
            public string Label;
            public BoolSetting[] Off;
            // Rows switched ON (a trial that is off by default): its 'saves' is then what turning it on saves.
            public BoolSetting[] On = new BoolSetting[0];
            public IntSetting Int;
            public int IntValue;
            // A float row set to this (a look's strength that is 0 by default: 'saves' < 0 = what it costs).
            public FloatSetting Float;
            public float FloatValue;

            // What it measured.
            public bool Skipped;
            public string Note;
            public List<float> Frames = new List<float>();
            public float Start;
        }

        private static Benchmark _running;

        private readonly List<Step> _steps = new List<Step>();
        private readonly Dictionary<BoolSetting, bool> _was = new Dictionary<BoolSetting, bool>();
        private readonly Dictionary<IntSetting, int> _wasInt = new Dictionary<IntSetting, int>();
        private readonly Dictionary<FloatSetting, float> _wasFloat = new Dictionary<FloatSetting, float>();
        private int _index = -1;
        private float _stepSince;
        private float _waitSince = -1f;
        private bool _measuring;
        private bool _pausedWas;
        private bool _taken;
        private bool _focused = true;
        private bool _done;
        private Vector3 _cameraAt;
        private string _stopped;
        private GUIStyle _style;

        public static bool IsRunning
        {
            get { return _running != null; }
        }

        /// <summary>From the options page's button.</summary>
        public static void Run()
        {
            if (_running != null)
            {
                Log.Msg("benchmark: already running");
                return;
            }

            if (LightController.Instance == null)
            {
                Log.Msg("benchmark: not started -- no city is loaded");
                Notice(Localization.Get("Benchmark.NoCity"));
                return;
            }

            GameObject go = new GameObject("RealLightBenchmark");
            _running = go.AddComponent<Benchmark>();
            Log.Msg("benchmark: asked for; it starts " + StartDelay.ToString("F0", CultureInfo.InvariantCulture) +
                    " s after the options close");
        }

        private void Awake()
        {
            Add("Your settings", new BoolSetting[0]);
            Add("Corner shade off", Settings.ShadeByPixel);
            _steps.Add(new Step
            {
                // Half by default since 2026-11-15: this step sets FULL ('saves' < 0 = what full size costs).
                Label = "Corner shade at full resolution", Off = new BoolSetting[0],
                Int = Settings.ShadeByPixelSize, IntValue = Settings.PixelSizeFull,
            });
            // Off by default: this step turns it ON. 'saves' > 0 = faster with it on.
            _steps.Add(new Step { Label = "Faster corner shade ON (trial, default off)", Off = new BoolSetting[0], On = new[] { Settings.ShadeByPixelFast } });
            // 0 by default (Cinematic sets it): this step sets 100% while Lamp shadows is on; 'saves' < 0 = what it costs.
            _steps.Add(new Step { Label = "Shadows from every street lamp at 100% (default 0)", Off = new BoolSetting[0], Float = Settings.StreetLampShadows, FloatValue = 1f });
            // 0 by default (2026-12-02): this step sets 100% while Lamp shadows is on; 'saves' < 0 = what it costs.
            _steps.Add(new Step { Label = "Headlights' shadows at 100% (default 0)", Off = new BoolSetting[0], Float = Settings.HeadlightShadows, FloatValue = 1f });
            Add("Colored bounce light off", Settings.BounceColour);
            Add("Off-screen buildings shade off", Settings.CitySky);
            Add("Distant shadows off", Settings.CityShadows);
            Add("Light shafts off", Settings.CityShafts);
            Add("The city's height field off (those three)", Settings.CitySky, Settings.CityShadows, Settings.CityShafts);
            Add("Contact shadows off", Settings.ContactShadows);
            Add("Clean sunlight off", Settings.SunPass);
            Add("Real materials off", Settings.Materials);
            Add("Detailed materials off", Settings.MaterialsByPixel);
            Add("Real sky in reflections off", Settings.SkyReflections);
            Add("Physical atmosphere off", Settings.OneAtmosphere);
            Add("Real moon off", Settings.Moon);
            Add("Light and Shade's haze off", Settings.TakeAir);
            Add("Glare off", Settings.Glare);
            Add("Sun glare off", Settings.SunGlare);
            _steps.Add(new Step { Label = "Sun shafts off (the Cinematic look's)", Off = new BoolSetting[0], Float = Settings.SunShafts, FloatValue = 0f });
            Add("Sharpening off", Settings.Sharpening);
            Add("Tone follows the sun off", Settings.Tone);
            Add("Light and Shade's picture off", Settings.TakePicture);
            // UI/Presets.cs's Low: what it switches off.
            Add("The Low preset", Settings.ShadeByPixel, Settings.ContactShadows, Settings.LampShadows, Settings.CityShadows,
                Settings.CityShafts, Settings.Glare, Settings.Materials, Settings.MaterialsByPixel);
            Add("All of the above off", Settings.ShadeByPixel, Settings.BounceColour, Settings.CitySky, Settings.CityShadows,
                Settings.CityShafts, Settings.ContactShadows, Settings.SunPass, Settings.Materials, Settings.SkyReflections,
                Settings.OneAtmosphere, Settings.Moon, Settings.TakeAir, Settings.Glare, Settings.Sharpening, Settings.Tone,
                Settings.TakePicture);
            Add("Light and Shade off", Settings.LightEnabled);
            Add("Your settings again", new BoolSetting[0]);
        }

        private void Add(string label, params BoolSetting[] off)
        {
            _steps.Add(new Step { Label = label, Off = off });
        }

        private void OnApplicationFocus(bool focus)
        {
            _focused = focus;
        }

        private void Update()
        {
            if (_done)
                return;

            try
            {
                Tick();
            }
            catch (Exception e)
            {
                Log.Error("benchmark: stopped by an error; your settings are given back", e);
                Finish("an error: " + e.Message);
            }
        }

        private void Tick()
        {
            float now = Time.realtimeSinceStartup;

            if (LightController.Instance == null)
            {
                Finish("the city unloaded");
                return;
            }

            // Waiting for the options page (a modal) to close, then the countdown.
            if (_index < 0)
            {
                if (UIView.HasModalInput() || !_focused)
                {
                    _waitSince = -1f;
                    return;
                }

                if (_waitSince < 0f)
                    _waitSince = now;

                if (now - _waitSince < StartDelay)
                    return;

                Begin();
                Next(now);
                return;
            }

            if (UIView.HasModalInput())
            {
                Finish("a dialog opened (Esc?)");
                return;
            }

            if (!_focused)
            {
                Finish("another window came to the front");
                return;
            }

            Step step = _steps[_index];
            if (!_measuring)
            {
                if (now - _stepSince >= Settle)
                {
                    _measuring = true;
                    _stepSince = now;
                }
                return;
            }

            step.Frames.Add(Time.unscaledDeltaTime);
            if (now - _stepSince >= Measure)
            {
                Camera main = GameCamera.Get();
                if (main != null && (main.transform.position - _cameraAt).sqrMagnitude > 1f)
                    step.Note = "the camera moved";

                Next(now);
            }
        }

        /// <summary>The settings remembered, the file held, the simulation paused.</summary>
        private void Begin()
        {
            foreach (Step s in _steps)
            {
                foreach (BoolSetting b in s.Off)
                {
                    if (b != null && !_was.ContainsKey(b))
                        _was[b] = b.value;
                }

                foreach (BoolSetting b in s.On)
                {
                    if (b != null && !_was.ContainsKey(b))
                        _was[b] = b.value;
                }

                if (s.Int != null && !_wasInt.ContainsKey(s.Int))
                    _wasInt[s.Int] = s.Int.value;

                if (s.Float != null && !_wasFloat.ContainsKey(s.Float))
                    _wasFloat[s.Float] = s.Float.value;
            }

            SettingsXml.Held = true;
            SimulationManager sim = SimulationManager.instance;
            _pausedWas = sim.SimulationPaused;
            sim.SimulationPaused = true;
            _taken = true;

            Camera main = GameCamera.Get();
            _cameraAt = main != null ? main.transform.position : Vector3.zero;

            Log.Msg("benchmark: started -- " + _steps.Count + " steps of " + Settle.ToString("F0", CultureInfo.InvariantCulture) +
                    " s settling + " + Measure.ToString("F0", CultureInfo.InvariantCulture) + " s timed; simulation paused (was " +
                    (_pausedWas ? "paused" : "running") + "), the settings file held");
        }

        /// <summary>Puts the last step's rows back and switches the next one's off.</summary>
        private void Next(float now)
        {
            if (_index >= 0)
                Restore();

            while (true)
            {
                _index++;
                if (_index >= _steps.Count)
                {
                    Finish(null);
                    return;
                }

                Step step = _steps[_index];
                step.Skipped = !SwitchOff(step);
                if (!step.Skipped)
                    break;

                step.Note = step.Float != null ? "already at that value, or Lamp shadows off" : (step.On.Length > 0 ? "already on in your settings" : "already off in your settings");
            }

            _measuring = false;
            _stepSince = now;
            _steps[_index].Start = now;
            Log.Msg("benchmark: step " + (_index + 1) + "/" + _steps.Count + " -- " + _steps[_index].Label);
        }

        /// <summary>False when every row of the step is off already (nothing to measure).</summary>
        private bool SwitchOff(Step step)
        {
            if (step.Off.Length == 0 && step.On.Length == 0 && step.Int == null && step.Float == null)
                return true;

            bool any = false;
            if (step.Int != null && step.Int.value != step.IntValue && (Settings.ShadeByPixel == null || Settings.ShadeByPixel.value))
            {
                SetInt(step.Int, step.IntValue);
                any = true;
            }

            if (step.Float != null && Math.Abs(step.Float.value - step.FloatValue) > 1e-4f && (Settings.LampShadows == null || Settings.LampShadows.value))
            {
                SetFloat(step.Float, step.FloatValue);
                any = true;
            }

            foreach (BoolSetting b in step.Off)
            {
                if (b == null || !_was[b])
                    continue;

                Set(b, false);
                any = true;
            }

            foreach (BoolSetting b in step.On)
            {
                if (b == null || _was[b] || (Settings.ShadeByPixel != null && !Settings.ShadeByPixel.value))
                    continue;

                Set(b, true);
                any = true;
            }

            return any;
        }

        private void Restore()
        {
            foreach (KeyValuePair<BoolSetting, bool> kv in _was)
            {
                if (kv.Key.value != kv.Value)
                    Set(kv.Key, kv.Value);
            }

            foreach (KeyValuePair<IntSetting, int> kv in _wasInt)
            {
                if (kv.Key.value != kv.Value)
                    SetInt(kv.Key, kv.Value);
            }

            foreach (KeyValuePair<FloatSetting, float> kv in _wasFloat)
            {
                if (kv.Key.value != kv.Value)
                    SetFloat(kv.Key, kv.Value);
            }
        }

        private static void SetFloat(FloatSetting setting, float value)
        {
            setting.value = value;
            foreach (Row row in SettingsCatalog.Rows)
            {
                if (row.Float == setting && row.AfterChange != null)
                {
                    row.AfterChange();
                    break;
                }
            }

            LightController.SettingsChanged();
        }

        private static void SetInt(IntSetting setting, int value)
        {
            setting.value = value;
            foreach (Row row in SettingsCatalog.Rows)
            {
                if (row.Int == setting && row.AfterChange != null)
                {
                    row.AfterChange();
                    break;
                }
            }

            LightController.SettingsChanged();
        }

        /// <summary>As the panel switches it: the value, then the row's own hook.</summary>
        private static void Set(BoolSetting setting, bool value)
        {
            setting.value = value;
            foreach (Row row in SettingsCatalog.Rows)
            {
                if (row.Bool == setting && row.AfterChange != null)
                {
                    row.AfterChange();
                    break;
                }
            }

            LightController.SettingsChanged();
        }

        private void Finish(string stoppedBy)
        {
            if (_done)
                return;

            _done = true;
            _stopped = stoppedBy;

            try
            {
                Restore();
                if (_taken)
                    SimulationManager.instance.SimulationPaused = _pausedWas;
            }
            catch (Exception e)
            {
                Log.Warn("benchmark: giving back failed: " + e.Message);
            }
            finally
            {
                SettingsXml.Held = false;
                SettingsCatalog.RefreshAllUIs();
            }

            if (_index >= 0)
                Report();
            else
                Log.Msg("benchmark: stopped before it started (" + stoppedBy + ")");

            _running = null;
            Destroy(gameObject);
        }

        private void OnDestroy()
        {
            // The city unloaded under it (its GameObject goes with the scene).
            if (!_done)
                Finish("the city unloaded");
        }

        private void Report()
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            Step first = _steps[0];
            Step last = _steps[_steps.Count - 1];
            float firstMs = Mean(first), lastMs = Mean(last);

            StringBuilder text = new StringBuilder();
            text.AppendLine("Light and Shade benchmark, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", inv) + ", Light and Shade " + Mod.Version);
            text.AppendLine(Screen.width + "x" + Screen.height + (Screen.fullScreen ? " fullscreen" : " windowed") +
                            ", GPU '" + SystemInfo.graphicsDeviceName + "' " + SystemInfo.graphicsMemorySize + " MB, " +
                            SystemInfo.graphicsDeviceVersion + ", CPU '" + SystemInfo.processorType + "' x" + SystemInfo.processorCount);
            text.AppendLine("Vsync " + QualitySettings.vSyncCount + ", frame cap " + Application.targetFrameRate +
                            ", shadows " + QualitySettings.shadows + " " + QualitySettings.shadowResolution + " " +
                            QualitySettings.shadowDistance.ToString("F0", inv) + " m");
            text.AppendLine(View());
            if (_stopped != null)
                text.AppendLine("STOPPED EARLY: " + _stopped + ". The steps it reached are below.");
            text.AppendLine("Each step: " + Settle.ToString("F0", inv) + " s to settle, then every frame of " +
                            Measure.ToString("F0", inv) + " s timed. 'Saves' = your settings' frame time (the line between the first and" +
                            " the last step) minus the step's: what the switched-off rows cost. A step marked ON turns a trial that is" +
                            " off by default on instead: its 'saves' is what turning it on saves (negative: slower with it on).");
            text.AppendLine();
            text.AppendLine(string.Format(inv, "{0,-44} {1,9} {2,6} {3,10} {4,9} {5,7}", "Step", "frame", "fps", "slowest 5%", "saves", "frames"));

            for (int i = 0; i < _steps.Count; i++)
            {
                Step s = _steps[i];
                if (s.Frames.Count == 0)
                {
                    text.AppendLine(string.Format(inv, "{0,-44} {1}", s.Label, s.Skipped ? "skipped" : "not reached") +
                                    (s.Note != null ? " (" + s.Note + ")" : ""));
                    continue;
                }

                float ms = Mean(s);
                string saves = "";
                if (i > 0 && i < _steps.Count - 1 && firstMs > 0f)
                {
                    float own = Baseline(s, first, last, firstMs, lastMs);
                    saves = (own - ms).ToString("+0.0;-0.0", inv) + " ms";
                }

                text.AppendLine(string.Format(inv, "{0,-44} {1,6:F1} ms {2,6:F1} {3,7:F1} ms {4,9} {5,7}", s.Label, ms, 1000f / ms,
                                              Slowest(s), saves, s.Frames.Count) + (s.Note != null ? "  (" + s.Note + ")" : ""));
            }

            string report = text.ToString();
            foreach (string line in report.Split('\n'))
            {
                if (line.Trim().Length > 0)
                    Log.Msg("benchmark: " + line.TrimEnd('\r'));
            }

            string file = null;
            try
            {
                file = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Log.Path),
                                              "LightAndShade benchmark " + DateTime.Now.ToString("yyyy-MM-dd HH-mm", inv) + ".txt");
                File.WriteAllText(file, report);
                Log.Msg("benchmark: saved to " + file);
            }
            catch (Exception e)
            {
                Log.Warn("benchmark: could not save the table: " + e.Message);
                file = null;
            }

            Notice(Localization.Get(_stopped == null ? "Benchmark.Done" : "Benchmark.Stopped", file ?? Log.Path, _stopped ?? ""));
        }

        /// <summary>The player's settings at the step's time: the line between the first and the last measurement.</summary>
        private static float Baseline(Step s, Step first, Step last, float firstMs, float lastMs)
        {
            if (last.Frames.Count == 0 || last.Start <= first.Start)
                return firstMs;

            float t = Mathf.Clamp01((s.Start - first.Start) / (last.Start - first.Start));
            return Mathf.Lerp(firstMs, lastMs, t);
        }

        private static float Mean(Step s)
        {
            if (s.Frames.Count == 0)
                return 0f;

            double sum = 0;
            foreach (float f in s.Frames)
                sum += f;

            return (float)(sum / s.Frames.Count * 1000.0);
        }

        /// <summary>The mean of the slowest 5% of the frames (the stutter a player feels).</summary>
        private static float Slowest(Step s)
        {
            List<float> sorted = new List<float>(s.Frames);
            sorted.Sort();
            int n = Math.Max(1, sorted.Count / 20);
            double sum = 0;
            for (int i = sorted.Count - n; i < sorted.Count; i++)
                sum += sorted[i];

            return (float)(sum / n * 1000.0);
        }

        private static string View()
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            string view = "View:";
            try
            {
                CameraController cam = FindObjectOfType<CameraController>();
                if (cam != null)
                    view += " camera distance " + cam.m_currentSize.ToString("F0", inv) + ", angle " +
                            cam.m_currentAngle.y.ToString("F0", inv) + " deg, focus height " +
                            cam.m_currentPosition.y.ToString("F0", inv) + " m;";

                Camera main = GameCamera.Get();
                if (main != null)
                    view += " camera at " + main.transform.position.y.ToString("F0", inv) + " m, fov " +
                            main.fieldOfView.ToString("F1", inv) + ";";

                DayNightProperties day = DayNightProperties.instance;
                if (day != null)
                    view += " the sun " + (Mathf.Asin(Mathf.Clamp(day.sunDir.y, -1f, 1f)) * Mathf.Rad2Deg).ToString("F1", inv) + " deg up;";

                view += " " + BuildingManager.instance.m_buildingCount + " buildings in the city";
            }
            catch (Exception e)
            {
                view += " (" + e.Message + ")";
            }

            return view;
        }

        private static void Notice(string message)
        {
            try
            {
                ExceptionPanel panel = UIView.library.ShowModal<ExceptionPanel>("ExceptionPanel");
                panel.SetMessage(Mod.DisplayName, message, false);
            }
            catch (Exception e)
            {
                Log.Warn("benchmark: could not show its message: " + e.Message);
            }
        }

        private void OnGUI()
        {
            if (_done)
                return;

            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.box) { fontSize = 16, alignment = TextAnchor.MiddleLeft };
                _style.normal.textColor = Color.white;
            }

            string line;
            if (_index < 0)
                line = Localization.Get("Benchmark.Waiting");
            else
                line = Localization.Get("Benchmark.Running", _index + 1, _steps.Count, _steps[_index].Label);

            GUI.Box(new Rect(16f, 16f, 520f, 32f), " " + line, _style);
        }
    }
}
