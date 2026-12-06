using System;
using System.Collections.Generic;
using System.Text;
using ColossalFramework;
using UnityEngine;

namespace RealLight.Performance
{
    /// <summary>
    /// What the simulation costs the frame (the author, 2026-12-02: "simulation test"): the recorder's 2-second
    /// windows sorted by the simulation's state -- paused, or its selected speed -- and summed per state. A window
    /// in which the state changed, or the camera moved or turned, is left out: only still windows at one state
    /// count. Every change of state logs the state just left and the table of every state seen in this city:
    /// "sim speed: ..." lines. Always on, cheap (two reads a frame); logs nothing until the speed changes.
    /// </summary>
    public static class SimSpeedTest
    {
        private const float MovedMetres = 1f;
        private const float TurnedDegrees = 1f;

        private sealed class Sums
        {
            public int Windows, Frames;
            public double Seconds, FrameMs, RenderMs, CameraMs, OtherCamerasMs, WaitMs, ScriptsMs, StepMs, StepsPerSecond, Busy;

            public void Add(Snapshot s, double mainCamera)
            {
                double n = s.Frames;
                Windows++;
                Frames += s.Frames;
                Seconds += s.Seconds;
                FrameMs += s.FrameMs * n;
                RenderMs += s.RenderMs * n;
                CameraMs += mainCamera * n;
                OtherCamerasMs += (s.CamerasMs - mainCamera) * n;
                WaitMs += s.WaitMs * n;
                ScriptsMs += s.ScriptsMs * n;
                StepMs += s.SimStepMs * n;
                StepsPerSecond += s.SimStepsPerSecond * n;
                Busy += s.SimBusy * n;
            }

            public string Describe()
            {
                double n = Math.Max(1, Frames);
                double frame = FrameMs / n;
                return Snapshot.F(1000.0 / Math.Max(0.001, frame), 1) + " fps, " + Snapshot.F(frame, 1) + " ms (render code " + Snapshot.F(RenderMs / n, 1) +
                       ", main camera " + Snapshot.F(CameraMs / n, 1) + ", other cameras " + Snapshot.F(OtherCamerasMs / n, 1) + ", scripts " +
                       Snapshot.F(ScriptsMs / n, 1) + ", wait " + Snapshot.F(WaitMs / n, 1) + ") | sim " + Snapshot.F(StepMs / n, 2) + " ms a step, " +
                       Snapshot.F(StepsPerSecond / n, 0) + " steps/s, its thread busy " + Snapshot.F(Busy / n * 100, 0) + "% | " + Windows + " still windows, " +
                       Snapshot.F(Seconds, 0) + " s";
            }
        }

        private static readonly Dictionary<int, Sums> ByState = new Dictionary<int, Sums>();
        private static int _state = int.MinValue, _windowState = int.MinValue;
        private static bool _windowMixed;
        private static Vector3 _windowPosition;
        private static Quaternion _windowRotation;
        private static bool _windowHasCamera;
        private static int _leftOutMoved, _leftOutMixed, _leftOutBusy;
        private static bool _windowBusy;
        private static CameraController _controller;

        /// <summary>
        /// One of the measuring tools is at work: its probes slow the frame ("the frame in parts": ~17 ms in the 12-02 14:52
        /// run) or it hides whole layers (the culprit test), so its windows say nothing about the simulation's speed. That
        /// run's table compared paused (all during the parts) with x1 and x3 (during the culprit test's steps).
        /// </summary>
        private static bool Busy()
        {
            return CulpritTest.Running || ScriptProbe.Running || InstancingTest.Running;
        }

        // Views: a speed is compared with another only at the same view (2026-12-02 run: the paused windows were taken
        // looking elsewhere, render code 4 ms against 40 at x1, and the first table set them side by side).
        private const float SameViewMetres = 3f;
        private const float SameViewDegrees = 3f;
        private const int PerView = 1000;
        private static readonly List<Vector3> ViewPositions = new List<Vector3>();
        private static readonly List<Quaternion> ViewRotations = new List<Quaternion>();
        private static int _view = -1;

        private static int ViewOf(Vector3 position, Quaternion rotation)
        {
            for (int i = 0; i < ViewPositions.Count; i++)
            {
                if ((ViewPositions[i] - position).magnitude <= SameViewMetres && Quaternion.Angle(ViewRotations[i], rotation) <= SameViewDegrees)
                    return i;
            }

            ViewPositions.Add(position);
            ViewRotations.Add(rotation);
            return ViewPositions.Count - 1;
        }

        /// <summary>A new city (the recorder's Awake): nothing carried over.</summary>
        public static void Clear()
        {
            ByState.Clear();
            ViewPositions.Clear();
            ViewRotations.Clear();
            _view = -1;
            _state = _windowState = int.MinValue;
            _windowMixed = false;
            _windowHasCamera = false;
            _windowBusy = false;
            _leftOutMoved = _leftOutMixed = _leftOutBusy = 0;
            _controller = null;
        }

        /// <summary>0 = paused, else the selected speed (1..3, more with a speed mod).</summary>
        private static int ReadState()
        {
            SimulationManager sim = Singleton<SimulationManager>.instance;
            return sim.SimulationPaused ? 0 : sim.SelectedSimulationSpeed;
        }

        private static string Name(int state)
        {
            return state == 0 ? "paused" : "x" + state;
        }

        /// <summary>Every measured frame (the recorder's Measure).</summary>
        public static void Frame()
        {
            int state;
            try
            {
                state = ReadState();
            }
            catch (Exception)
            {
                return;
            }

            if (state != _windowState)
                _windowMixed = true;

            bool busy = Busy();
            if (busy)
                _windowBusy = true;

            if (state == _state)
                return;

            int left = _state;
            _state = state;
            // The culprit test pauses the simulation for one of its steps: not the player's change, nothing to log.
            if (left == int.MinValue || busy)
                return;

            Sums sums;
            Log.Msg("sim speed: " + Name(left) + " -> " + Name(state) + " | " + Name(left) + " at this view (" + ViewName(_view) + ") so far: " +
                    (_view >= 0 && ByState.TryGetValue(_view * PerView + left, out sums)
                        ? sums.Describe()
                        : "no still window yet (hold a speed 6 s or more, the camera still)"));
            Table(_view);
        }

        /// <summary>A window is done (the recorder's Publish, before the next starts).</summary>
        public static void Window(Snapshot s)
        {
            // The game's camera (Camera.main is Dynamic Resolution's still dummy when that mod is on).
            if (_controller == null)
                _controller = UnityEngine.Object.FindObjectOfType<CameraController>();
            Transform camera = _controller != null ? _controller.transform : null;
            bool moved = false;
            if (camera != null && _windowHasCamera)
            {
                Transform t = camera;
                moved = (t.position - _windowPosition).magnitude > MovedMetres || Quaternion.Angle(t.rotation, _windowRotation) > TurnedDegrees;
            }

            if (_windowState != int.MinValue && s.Frames > 0)
            {
                if (_windowBusy || Busy())
                    _leftOutBusy++;
                else if (_windowMixed)
                    _leftOutMixed++;
                else if (moved || !_windowHasCamera)
                    _leftOutMoved++;
                else
                {
                    double main = 0;
                    foreach (CameraTime c in s.Cameras)
                    {
                        if (c.Name == "Main Camera")
                            main = c.Ms;
                    }

                    _view = ViewOf(_windowPosition, _windowRotation);
                    int key = _view * PerView + _windowState;
                    Sums sums;
                    if (!ByState.TryGetValue(key, out sums))
                        ByState[key] = sums = new Sums();
                    sums.Add(s, main);
                }
            }

            // The next window.
            try
            {
                _windowState = ReadState();
            }
            catch (Exception)
            {
                _windowState = int.MinValue;
            }

            _windowMixed = false;
            _windowBusy = false;
            _windowHasCamera = camera != null;
            if (camera != null)
            {
                _windowPosition = camera.position;
                _windowRotation = camera.rotation;
            }
        }

        private static string ViewName(int view)
        {
            if (view < 0)
                return "none yet";
            Vector3 p = ViewPositions[view];
            return "view " + (view + 1) + " at " + Snapshot.F(p.x, 0) + ", " + Snapshot.F(p.y, 0) + ", " + Snapshot.F(p.z, 0);
        }

        /// <summary>Every speed seen at this view, side by side (nothing until two are).</summary>
        private static void Table(int view)
        {
            if (view < 0)
                return;
            var states = new List<int>();
            foreach (int key in ByState.Keys)
            {
                if (key / PerView == view)
                    states.Add(key % PerView);
            }

            if (states.Count < 2)
                return;

            states.Sort();
            var line = new StringBuilder("sim speed table at ").Append(ViewName(view)).Append(" (still windows only; left out: ").Append(_leftOutMixed).Append(" with a change, ")
                .Append(_leftOutMoved).Append(" with the camera moving, ").Append(_leftOutBusy).Append(" while a measuring tool ran)");
            Sums paused;
            ByState.TryGetValue(view * PerView, out paused);
            double pausedMs = paused != null ? paused.FrameMs / Math.Max(1, paused.Frames) : 0;
            foreach (int state in states)
            {
                Sums s = ByState[view * PerView + state];
                double ms = s.FrameMs / Math.Max(1, s.Frames);
                line.Append(" | ").Append(Name(state)).Append(' ').Append(Snapshot.F(ms, 1)).Append(" ms");
                if (paused != null && state != 0)
                    line.Append(" (").Append(ms >= pausedMs ? "+" : "").Append(Snapshot.F(ms - pausedMs, 1)).Append(" over paused)");
            }

            Log.Msg(line.ToString());
        }
    }
}
