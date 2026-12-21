using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using ColossalFramework;
using UnityEngine;

namespace RealLight.Performance
{
    /// <summary>
    /// Cuts every frame on the main thread into its parts and averages them over a window of
    /// about two seconds (<see cref="Snapshot"/>). The marks, in the order Unity runs a frame:
    /// the frame-start marker's Update (EarlyMarker, first of every script), the render loop's
    /// start and end (RenderProbe), each camera's OnPreCull and OnPostRender (Camera's static
    /// callbacks), and the end of the frame (a WaitForEndOfFrame coroutine). The time from one
    /// frame's end to the next one's start is Present: the wait for the graphics card, the
    /// driver or vsync.
    /// </summary>
    public class FrameRecorder : MonoBehaviour
    {
        private const float WindowSeconds = 2f;

        /// <summary>The live numbers go to the log every this many windows while the panel is open.</summary>
        private const int LogEveryWindows = 5;

        private static readonly double MsPerTick = 1000.0 / Stopwatch.Frequency;

        public static FrameRecorder Instance { get; private set; }

        /// <summary>The last full window; null until the first one is done.</summary>
        public static Snapshot Latest { get; private set; }

        /// <summary>Raised on the main thread at every frame's end: the frame, the render loop's and the main camera's milliseconds.</summary>
        public static event Action<double, double, double> FrameDone;

        private sealed class CameraSlot
        {
            public Camera Camera;
            public string Name;
            public long Start, Frame, Sum;
        }

        private readonly List<CameraSlot> _cameras = new List<CameraSlot>();
        private readonly WaitForEndOfFrame _endOfFrame = new WaitForEndOfFrame();
        private Camera _mainCamera;

        // This frame.
        private static long _early, _simUpdate;
        private long _firstPreCull, _prevEnd;

        // The window's sums.
        private int _frames;
        private long _windowStart;
        private long _sumFrame, _slowest, _sumWait, _sumScripts, _sumRender, _sumGroups, _sumLights, _sumLate, _sumAfter;
        private int _splitFrames;
        private uint _simFrameAtStart, _simTickAtStart;
        private int _windows;

        // Whether the frame-start marker really runs first ([DefaultExecutionOrder] on a type from a
        // mod's assembly): checked against the game's SimulationManager.Update every frame.
        private static int _orderChecked, _orderHeld;
        private bool _orderReported;

        /// <summary>The frame-start marker's Update.</summary>
        internal static void MarkEarly()
        {
            _early = Stopwatch.GetTimestamp();
            StutterProbe.MarkEarly();
        }

        /// <summary>SimulationManager.Update's prefix (Patcher): an ordinary game script, so the marker must come before it.</summary>
        public static void MarkSimUpdate()
        {
            _simUpdate = Stopwatch.GetTimestamp();
        }

        private void Awake()
        {
            Instance = this;
            SimSpeedTest.Clear();
        }

        private void Start()
        {
            gameObject.AddComponent<EarlyMarker>();
            Camera.onPreCull += CameraPreCull;
            Camera.onPostRender += CameraPostRender;
            StartCoroutine(EndOfFrameLoop());
            Log.Msg("recorder: started (" + (RenderProbe.Replaced > 0 ? "render loop probed, " + RenderProbe.Replaced + " calls" : "NO render loop probe") +
                    ", clock " + Stopwatch.Frequency + " ticks/s, high resolution " + Stopwatch.IsHighResolution + ")");
        }

        private void OnDestroy()
        {
            Camera.onPreCull -= CameraPreCull;
            Camera.onPostRender -= CameraPostRender;
            Latest = null;
            if (Instance == this)
                Instance = null;
        }

        // Not named OnPreCull / OnPostRender: Unity reads those names as its own messages, which take no
        // argument, and logs "Script error ... The message will be ignored" for each (2026-12-21).
        private void CameraPreCull(Camera camera)
        {
            long now = Stopwatch.GetTimestamp();
            if (_firstPreCull == 0)
                _firstPreCull = now;
            Slot(camera).Start = now;
        }

        private void CameraPostRender(Camera camera)
        {
            long now = Stopwatch.GetTimestamp();
            CameraSlot slot = Slot(camera);
            if (slot.Start != 0)
            {
                slot.Frame += now - slot.Start;
                slot.Start = 0;
            }
        }

        private CameraSlot Slot(Camera camera)
        {
            for (int i = 0; i < _cameras.Count; i++)
            {
                if (ReferenceEquals(_cameras[i].Camera, camera))
                    return _cameras[i];
            }

            var slot = new CameraSlot { Camera = camera, Name = camera != null ? camera.name : "?" };
            _cameras.Add(slot);
            return slot;
        }

        private IEnumerator EndOfFrameLoop()
        {
            while (true)
            {
                yield return _endOfFrame;

                try
                {
                    EndOfFrame();
                }
                catch (Exception e)
                {
                    Log.Error("recorder: a frame could not be measured; measuring stops in this city.", e);
                    yield break;
                }
            }
        }

        private void EndOfFrame()
        {
            long end = Stopwatch.GetTimestamp();

            string slowStep = SimProbe.TakeReport();
            if (slowStep != null)
                Log.Warn(slowStep);

            if (_prevEnd != 0)
                Measure(end);

            _prevEnd = end;
            _early = 0;
            _firstPreCull = 0;
            for (int i = 0; i < _cameras.Count; i++)
            {
                _cameras[i].Frame = 0;
                _cameras[i].Start = 0;
            }

            RenderProbe.ResetFrame();

            if (_windowStart == 0)
                StartWindow(end);
            else if ((end - _windowStart) * MsPerTick >= WindowSeconds * 1000.0 && _frames > 0)
                Publish(end);
        }

        private void Measure(long end)
        {
            long frame = end - _prevEnd;
            bool rendered = RenderProbe.RanThisFrame && RenderProbe.StartTicks > _prevEnd;
            long renderStart = rendered ? RenderProbe.StartTicks : (_firstPreCull != 0 ? _firstPreCull : end);
            long renderEnd = rendered ? RenderProbe.EndTicks : renderStart;

            bool split = _early > _prevEnd && _early < renderStart;
            long scriptsFrom = split ? _early : _prevEnd;

            if (_early != 0 && _simUpdate != 0)
            {
                _orderChecked++;
                if (_early < _simUpdate)
                    _orderHeld++;
            }

            long cameras = 0;
            CameraSlot main = null;
            for (int i = 0; i < _cameras.Count; i++)
            {
                CameraSlot slot = _cameras[i];
                cameras += slot.Frame;
                slot.Sum += slot.Frame;
                if (main == null && slot.Frame > 0 && ReferenceEquals(slot.Camera, _mainCamera))
                    main = slot;
            }

            long firstCamera = _firstPreCull != 0 ? _firstPreCull : end;
            long late = firstCamera > renderEnd ? firstCamera - renderEnd : 0;
            long after = end - Math.Max(firstCamera, renderEnd) - cameras;

            _frames++;
            _sumFrame += frame;
            if (frame > _slowest)
                _slowest = frame;
            if (split)
            {
                _splitFrames++;
                _sumWait += _early - _prevEnd;
            }

            _sumScripts += Math.Max(0, renderStart - scriptsFrom);
            _sumRender += renderEnd - renderStart;
            _sumGroups += RenderProbe.GroupsTicks;
            _sumLights += RenderProbe.LightsTicks;
            _sumLate += late;
            _sumAfter += Math.Max(0, after);

            List<RenderProbe.Entry> entries = RenderProbe.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                RenderProbe.Entry e = entries[i];
                e.SumTicks += e.Ticks;
                e.SumDefault += e.DefaultCalls;
                e.SumLod += e.LodCalls;
                e.SumBatched += e.BatchedCalls;
            }

            SimSpeedTest.Frame();

            StutterProbe.Frame(_prevEnd, end, split ? _early - _prevEnd : -1, Math.Max(0, renderStart - scriptsFrom), renderEnd - renderStart, cameras,
                               main != null ? main.Frame : cameras, late, Math.Max(0, after));

            Action<double, double, double> done = FrameDone;
            if (done != null)
                done(frame * MsPerTick, (renderEnd - renderStart) * MsPerTick, main != null ? main.Frame * MsPerTick : cameras * MsPerTick);
        }

        private void StartWindow(long now)
        {
            _windowStart = now;
            _frames = 0;
            _splitFrames = 0;
            _sumFrame = _slowest = _sumWait = _sumScripts = _sumRender = _sumGroups = _sumLights = _sumLate = _sumAfter = 0;
            foreach (CameraSlot slot in _cameras)
                slot.Sum = 0;
            foreach (RenderProbe.Entry e in RenderProbe.Entries)
                e.SumTicks = e.SumDefault = e.SumLod = e.SumBatched = 0;

            // The game's camera (GameCamera; Camera.main by tag inside it): once a window, not once a frame.
            _mainCamera = GameCamera.Get();

            try
            {
                _simFrameAtStart = Singleton<SimulationManager>.instance.m_currentFrameIndex;
                _simTickAtStart = Singleton<SimulationManager>.instance.m_currentTickIndex;
            }
            catch (Exception)
            {
                _simFrameAtStart = 0;
                _simTickAtStart = 0;
            }
        }

        private void Publish(long now)
        {
            double n = _frames;
            double seconds = (now - _windowStart) * MsPerTick / 1000.0;
            var s = new Snapshot
            {
                Frames = _frames,
                Seconds = seconds,
                FrameMs = _sumFrame * MsPerTick / n,
                SlowestMs = _slowest * MsPerTick,
                // Split only when the marker ran first in nearly every frame of the window.
                WaitSplit = _splitFrames >= _frames * 0.9,
                RenderMeasured = PerfPatcher.IsPatched && RenderProbe.Replaced > 0,
                RenderMs = _sumRender * MsPerTick / n,
                GroupsMs = _sumGroups * MsPerTick / n,
                LightsMs = _sumLights * MsPerTick / n,
                LateMs = _sumLate * MsPerTick / n,
                AfterMs = _sumAfter * MsPerTick / n,
            };

            if (s.WaitSplit)
            {
                s.WaitMs = _sumWait * MsPerTick / n;
                s.ScriptsMs = _sumScripts * MsPerTick / n;
            }
            else
            {
                // The wait and the scripts as one: the wait of the frames where it was split is in
                // _sumWait, the rest are in _sumScripts whole.
                s.ScriptsMs = (_sumScripts + _sumWait) * MsPerTick / n;
            }

            foreach (RenderProbe.Entry e in RenderProbe.Entries)
            {
                s.Systems.Add(new SystemTime
                {
                    Name = e.Name,
                    Category = e.Category,
                    Ms = e.SumTicks * MsPerTick / n,
                    DefaultCalls = e.SumDefault / n,
                    LodCalls = e.SumLod / n,
                    BatchedCalls = e.SumBatched / n,
                });
            }

            foreach (CameraSlot slot in _cameras)
            {
                if (slot.Sum > 0)
                    s.Cameras.Add(new CameraTime { Name = slot.Name, Ms = slot.Sum * MsPerTick / n });
            }

            ReadSimulation(s, seconds);
            s.Props = PropBatcher.TakeWindow();
            s.Roads = NetProbe.TakeWindow(_frames);

            Latest = s;
            _windows++;

            ReportOrder();
            SimSpeedTest.Window(s);

            if (PerfSettings.Values.LogLive && PerfSettings.PanelOpen && _windows % LogEveryWindows == 0)
                Log.Detail(s.Describe());

            StartWindow(now);
        }

        private void ReadSimulation(Snapshot s, double seconds)
        {
            try
            {
                SimulationManager sim = Singleton<SimulationManager>.instance;
                s.SimPaused = sim.SimulationPaused;
                s.SimSpeed = sim.SelectedSimulationSpeed;
                s.SimStepMs = ProfilerMs(sim.m_simulationProfiler.m_averageStepDuration);
                s.SimPeakMs = ProfilerMs(sim.m_simulationProfiler.m_peakStepDuration);
                uint frames = sim.m_currentFrameIndex - _simFrameAtStart;
                uint ticks = sim.m_currentTickIndex - _simTickAtStart;
                s.SimStepsPerSecond = seconds > 0 ? frames / seconds : 0;
                s.SimTicksPerSecond = seconds > 0 ? ticks / seconds : 0;

                ISimulationManager[] managers;
                int count;
                SimulationManager.GetManagers(out managers, out count);
                var list = new List<SimTime>();
                for (int i = 0; i < count; i++)
                {
                    ThreadProfiler p = managers[i].GetSimulationProfiler();
                    if (p == null)
                        continue;
                    list.Add(new SimTime { Name = SimName(managers[i]), Ms = ProfilerMs(p.m_averageStepDuration) });
                }

                list.Sort((a, b) => b.Ms.CompareTo(a.Ms));
                for (int i = 0; i < list.Count && i < 4; i++)
                {
                    if (list[i].Ms > 0.005)
                        s.SimSystems.Add(list[i]);
                }
            }
            catch (Exception e)
            {
                Log.Warn("recorder: the simulation's profilers could not be read: " + e.Message);
            }
        }

        /// <summary>
        /// ThreadProfiler keeps Stopwatch.ElapsedTicks / 10 (its EndStep's IL): microseconds where
        /// the clock ticks at 10 MHz, as Mono's does; converted by the real frequency to be sure.
        /// </summary>
        private static double ProfilerMs(int value)
        {
            return value * 10.0 * 1000.0 / Stopwatch.Frequency;
        }

        private static string SimName(ISimulationManager manager)
        {
            string name = manager.GetType().Name;
            return name.EndsWith("Manager") && name.Length > 7 ? name.Substring(0, name.Length - 7) : name;
        }

        private void ReportOrder()
        {
            if (_orderReported || _orderChecked < 300)
                return;

            _orderReported = true;
            double share = (double)_orderHeld / _orderChecked;
            if (share >= 0.95)
                Log.Msg("recorder: the frame-start marker runs before the game's scripts (" + Snapshot.F(share * 100, 0) +
                        "% of " + _orderChecked + " frames): the wait for the graphics card is measured on its own");
            else
                Log.Warn("recorder: the frame-start marker does NOT run first (" + Snapshot.F(share * 100, 0) + "% of " + _orderChecked +
                         " frames): the wait for the graphics card is shown together with the scripts");
        }
    }

    /// <summary>
    /// The frame-start mark: the first script Unity updates, so the time before it (since the last
    /// frame's end) is Present's -- the GPU, driver and vsync wait. The order is checked live
    /// (FrameRecorder.ReportOrder): a type loaded from a mod's assembly may not get it.
    /// </summary>
    [DefaultExecutionOrder(-32000)]
    public class EarlyMarker : MonoBehaviour
    {
        private void Update()
        {
            FrameRecorder.MarkEarly();
        }
    }
}
