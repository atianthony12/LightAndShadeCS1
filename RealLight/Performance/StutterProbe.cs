using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Threading;
using ColossalFramework;
using UnityEngine;

namespace RealLight.Performance
{
    /// <summary>
    /// What makes a frame hitch (the author, 2026-12-03: "Stuttering has gotten really bad ... thoroughly catch
    /// what is causing the stuttering, is it audio, etc. and see if the OS is actually allocating the performance
    /// CPU cores for the game"). The Performance tab's "Frame-time hitch probe" row; off by default, file lines only
    /// ("stutter:"), nothing to the Unity log.
    ///
    /// Every frame (FrameRecorder.Measure hands its parts over): a hitch is a frame at least <see cref="Ratio"/> x the
    /// median of the last <see cref="MedianFrames"/> and <see cref="ExtraMs"/> over it. Each hitch is logged with what
    /// tells the causes apart:
    ///   - the frame's parts (wait for the GPU / driver, scripts, render code, cameras, after) and the render-code
    ///     systems furthest above their own running mean;
    ///   - the main thread's CPU against the wall clock (QueryThreadCycleTime): ~100% = it computed; low = it was
    ///     blocked or descheduled (a lock, the driver, the disk, or no core to run on);
    ///   - the core the main thread ran on at the frame's start and end (P or E), and the simulation thread's steps
    ///     in that frame (count, longest, P or E);
    ///   - garbage collections, the managed heap's change and the process's page faults; per summary the managed allocation (the heap's growth over frames with no GC, every thread) and what the GCs freed;
    ///   - audio: the DSP clock's advance against the wall (a starved mixer falls behind) and the game's own audio
    ///     code on the main thread (every PlayAudioImpl, timed);
    ///   - Light and Shade's own occasional work in that frame (prop / tree compares: a camera render + a GPU read-back
    ///     each; building prop lists made; targets resized; log lines);
    ///   - whether the camera moved and whether one of the measuring tools was at work.
    /// A background thread (<see cref="StutterMachine"/>) adds once a second each core's load and parking by class, the
    /// game's and every other process's CPU, the window's focus; every 30 s the game's busiest threads (priority,
    /// ideal core, CPU sets, start module). What the OS was asked for (affinity, CPU sets, priority, EcoQoS, the
    /// power plan, Game Mode, HAGS) is logged at the start.
    /// Unity's own threads (render, jobs, FMOD's mixer) run no script, so their cores cannot be asked: their load
    /// shows in the per-core table and the thread table only. Windows only.
    /// </summary>
    public static class StutterProbe
    {
        private const double Ratio = 1.5;
        private const double ExtraMs = 20.0;
        private const int MedianFrames = 61;
        private const double WindowSeconds = 10.0;
        private const int HitchLinesPerWindow = 12;

        private static readonly double MsPerTick = 1000.0 / Stopwatch.Frequency;

        /// <summary>Light and Shade's own occasional heavy work, counted while the probe runs (any thread).</summary>
        public enum Ev
        {
            PropCompare,
            TreeCompare,
            PropList,
            Resize,
            LogLine,
            Count,
        }

        private static readonly string[] EvNames = { "prop compares", "tree compares", "prop lists", "resizes", "log lines" };

        private static readonly int[] Events = new int[(int)Ev.Count];
        private static readonly int[] EventsSeen = new int[(int)Ev.Count];
        private static readonly int[] EventsWindow = new int[(int)Ev.Count];

        private static volatile bool _on;

        /// <summary>
        /// Set when the probe (or the sampler) failed to start or a frame failed: no retry every frame (one error line,
        /// not one a frame) until the row is switched off and on again.
        /// </summary>
        private static bool _failed, _samplerFailed;

        public static bool Running
        {
            get { return _on; }
        }

        public static void Note(Ev e)
        {
            if (_on)
                Interlocked.Increment(ref Events[(int)e]);
        }

        // ---------------------------------------------------------------- cores

        private static List<StutterNative.Core> _cores = new List<StutterNative.Core>();

        /// <summary>Per logical processor (group * 64 + number): 1 = performance class, 0 = efficiency, -1 = unknown.</summary>
        private static sbyte[] _isP = new sbyte[0];

        private static bool _hybrid;

        internal static bool Hybrid
        {
            get { return _hybrid; }
        }

        /// <summary>The TSC's rate (QueryThreadCycleTime's unit), 0 until the probe first starts.</summary>
        internal static double Tsc
        {
            get { return _tscHz; }
        }

        internal static volatile uint MainThreadId;

        internal static int ClassOf(int processor)
        {
            return processor >= 0 && processor < _isP.Length ? _isP[processor] : -1;
        }

        private static string CoreName(int processor)
        {
            int c = ClassOf(processor);
            return "LP " + processor + (c == 1 ? " P" : c == 0 ? " E" : "");
        }

        // ---------------------------------------------------------------- the main thread (main thread only)

        private static readonly double[] Recent = new double[MedianFrames];
        private static readonly double[] Sorted = new double[MedianFrames];
        private static int _recentCount, _recentNext;

        private static int _earlyCore = -1;
        private static ulong _lastCycles;
        private static double _tscHz;
        private static int _lastGc;
        private static long _lastHeap, _lastFaults;
        private static double _lastDsp;
        private static long _lastDspTicks;
        private static Vector3 _lastPosition;
        private static Quaternion _lastRotation;
        private static bool _hasCamera;
        private static long _lastHitchEnd;
        private static int _hitchNumber;
        private static double[] _systemMean = new double[0];

        // The window.
        private static long _windowStart;
        private static readonly double[] WindowFrames = new double[8192];
        private static int _windowCount, _hitches, _hitchesLogged, _mainP, _mainE, _hitchMainP, _hitchMainE, _gcs, _moving, _busy;
        private static long _faults;

        /// <summary>The window's managed allocation, every thread: the heap's growth over frames with no GC (a GC frame's own is left out); the largest one frame's; freed by its GCs.</summary>
        private static long _allocWindow, _allocMaxFrame, _freedWindow;
        private static double _dspWall, _dspAdvance, _audioMs, _hitchIntervals;
        private static int _hitchIntervalCount;

        // The mixer's clock against the wall: dspTime moves in whole buffers (1024 samples at 48 kHz = 21 ms), so a
        // frame's or a window's difference swings by a buffer either way and a lost buffer hides in it. The UPPER
        // ENVELOPE of the running difference (its most in a window) only steps down when the mixer really lost time.
        private static double _audioOffset, _envelope, _envelopePrev = double.NaN;

        // ---------------------------------------------------------------- the simulation thread

        private static long _simStepStart;
        private static int _simCore = -1;
        private static int _simSteps, _simP, _simE, _simStepsWindow, _simPWindow, _simEWindow;
        private static long _simMaxTicks, _simMaxTicksWindow;
        private static int _simMaxCore = -1;
        internal static volatile uint SimThreadId;

        public static void SimStepStart()
        {
            if (!_on || !StutterNative.Available)
                return;
            _simStepStart = Stopwatch.GetTimestamp();
            _simCore = StutterNative.CurrentProcessor();
            if (SimThreadId == 0)
                SimThreadId = StutterNative.ThreadId();
        }

        public static void SimStepEnd()
        {
            if (!_on || _simStepStart == 0)
                return;
            long ticks = Stopwatch.GetTimestamp() - _simStepStart;
            _simStepStart = 0;
            int c = ClassOf(_simCore);
            Interlocked.Increment(ref _simSteps);
            if (c == 1)
                Interlocked.Increment(ref _simP);
            else if (c == 0)
                Interlocked.Increment(ref _simE);
            long seen = Interlocked.Read(ref _simMaxTicks);
            while (ticks > seen)
            {
                long was = Interlocked.CompareExchange(ref _simMaxTicks, ticks, seen);
                if (was == seen)
                {
                    _simMaxCore = _simCore;
                    break;
                }

                seen = was;
            }
        }

        // ---------------------------------------------------------------- audio on the main thread

        private static long _audioStart, _audioTicks;
        private static int _audioDepth;

        public static void AudioPrefix()
        {
            if (_audioDepth++ == 0)
                _audioStart = Stopwatch.GetTimestamp();
        }

        public static void AudioPostfix()
        {
            if (--_audioDepth == 0 && _audioStart != 0)
                _audioTicks += Stopwatch.GetTimestamp() - _audioStart;
            if (_audioDepth < 0)
                _audioDepth = 0;
        }

        // ---------------------------------------------------------------- on / off

        /// <summary>PerfController.Follow, every frame: the row's value.</summary>
        /// <summary>PerfController.Follow, every frame: the sampler row (it runs only while the probe does).</summary>
        public static void FollowSampler(bool want)
        {
            if (!want)
                _samplerFailed = false;
            want = want && _on && !_samplerFailed;
            try
            {
                if (want && !StackSampler.Running)
                {
                    StackSampler.Output = StutterMachine.Enqueue;
                    StackSampler.Start(MainThreadId);
                }
                else if (!want && StackSampler.Running)
                {
                    StackSampler.Stop();
                }

                if (want && SimThreadId != 0)
                    StackSampler.SetSimulationThread(SimThreadId);
            }
            catch (Exception e)
            {
                _samplerFailed = true;
                Log.Error("stutter: the stack sampler could not start or stop; switch its row off and on to retry.", e);
            }
        }

        public static void Follow(bool want)
        {
            if (!want)
                _failed = false;
            if (want == _on || (want && _failed))
                return;
            if (want)
                Start();
            else
                Stop("the row was switched off");
        }

        private static void Start()
        {
            if (!StutterNative.Available)
            {
                Log.Msg("stutter: the probe runs on Windows x64 only");
                return;
            }

            try
            {
                ReadCores();
                MainThreadId = StutterNative.ThreadId();
                TscHz();
                Array.Clear(Events, 0, Events.Length);
                Array.Clear(EventsSeen, 0, EventsSeen.Length);
                _recentCount = _recentNext = 0;
                _lastCycles = StutterNative.ThreadCycles();
                _lastGc = GC.CollectionCount(0);
                _lastHeap = GC.GetTotalMemory(false);
                _lastFaults = StutterNative.PageFaults();
                _lastDsp = AudioSettings.dspTime;
                _lastDspTicks = Stopwatch.GetTimestamp();
                _audioOffset = 0;
                _envelopePrev = double.NaN;
                _hasCamera = false;
                _lastHitchEnd = 0;
                _systemMean = new double[0];
                Interlocked.Exchange(ref _simSteps, 0);
                Interlocked.Exchange(ref _simMaxTicks, 0);
                StartWindow(Stopwatch.GetTimestamp());
                AudioTimer.Attach();

                _on = true;
                StutterMachine.Start(_cores);
                Log.Quiet("stutter: probe ON. A hitch = a frame >= " + Snapshot.F(Ratio, 1) + " x the median of the last " + MedianFrames + " frames and >= " +
                          Snapshot.F(ExtraMs, 0) + " ms over it; a summary every " + Snapshot.F(WindowSeconds, 0) + " s");
                Log.Quiet("stutter: " + DescribeCores());
                Log.Quiet("stutter: the OS's hand: " + StutterNative.DescribeProcess(_cores) + "; the main thread " +
                          "priority " + StutterNative.ThreadPriorityName(StutterNative.PriorityOf(new IntPtr(-2))) +
                          ", " + MainThreadThrottling());
                Log.Quiet("stutter: the machine: power plan " + StutterNative.PowerPlan() + "; Game Mode " + GameMode() + "; hardware GPU scheduling " + Hags() +
                          "; vsync " + QualitySettings.vSyncCount + ", target frame rate " + Application.targetFrameRate + "; " + SimPriority());
                Log.Quiet("stutter: audio: " + AudioConfig() + "; the game's audio code on the main thread timed in " + AudioTimer.Patched + " methods");
            }
            catch (Exception e)
            {
                _on = false;
                _failed = true;
                StutterMachine.Stop();
                Log.Error("stutter: the probe could not start; switch its row off and on to retry.", e);
            }
        }

        public static void Stop(string why)
        {
            if (!_on)
                return;
            _on = false;
            StackSampler.Stop();
            StutterMachine.Stop();
            Log.Quiet("stutter: probe OFF (" + why + ")");
        }

        private static void ReadCores()
        {
            _cores = StutterNative.ReadCores();
            int most = 0;
            foreach (StutterNative.Core c in _cores)
                most = Math.Max(most, c.Group * 64 + c.Index + 1);
            _isP = new sbyte[Math.Max(most, SystemInfo.processorCount)];
            for (int i = 0; i < _isP.Length; i++)
                _isP[i] = -1;
            int top = 0, bottom = int.MaxValue;
            foreach (StutterNative.Core c in _cores)
            {
                top = Math.Max(top, c.Efficiency);
                bottom = Math.Min(bottom, c.Efficiency);
            }

            _hybrid = top != bottom;
            foreach (StutterNative.Core c in _cores)
                _isP[c.Group * 64 + c.Index] = (sbyte)(c.Efficiency == top ? 1 : 0);
        }

        private static string DescribeCores()
        {
            if (_cores.Count == 0)
                return "cores: the CPU set table could not be read; P / E not told apart";
            var p = new List<string>();
            var e = new List<string>();
            var favoured = new List<int>();
            int parkedP = 0, parkedE = 0, topScheduling = 0;
            foreach (StutterNative.Core c in _cores)
                topScheduling = Math.Max(topScheduling, c.Scheduling);
            foreach (StutterNative.Core c in _cores)
            {
                int lp = c.Group * 64 + c.Index;
                bool isP = _isP[lp] == 1;
                (isP ? p : e).Add(lp.ToString());
                if (c.Parked)
                {
                    if (isP)
                        parkedP++;
                    else
                        parkedE++;
                }

                if (topScheduling > 0 && c.Scheduling == topScheduling)
                    favoured.Add(lp);
            }

            return "cores: " + _cores.Count + " logical, " + (_hybrid
                       ? "P (efficiency class top) " + p.Count + " [" + Ranges(p) + "], E " + e.Count + " [" + Ranges(e) + "]"
                       : "one class (not hybrid)") +
                   (favoured.Count > 0 && favoured.Count < _cores.Count ? "; the OS's favoured cores (scheduling class " + topScheduling + "): " + string.Join(",", favoured.ConvertAll(i => i.ToString()).ToArray()) : "") +
                   "; parked now: P " + parkedP + ", E " + parkedE + "; TSC " + Snapshot.F(TscHz() / 1e9, 2) + " GHz";
        }

        private static string Ranges(List<string> list)
        {
            if (list.Count == 0)
                return "";
            return list[0] + (list.Count > 1 ? "-" + list[list.Count - 1] : "");
        }

        private static string MainThreadThrottling()
        {
            return "its power throttling " + StutterNative.ThreadThrottling(new IntPtr(-2));
        }

        private static string GameMode()
        {
            int? v = StutterNative.RegistryDword(false, @"Software\Microsoft\GameBar", "AutoGameModeEnabled");
            return v == null ? "on (default, not set)" : v.Value != 0 ? "on" : "OFF";
        }

        private static string Hags()
        {
            int? v = StutterNative.RegistryDword(true, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode");
            return v == null ? "not set (the driver's default)" : v.Value == 2 ? "on" : "off";
        }

        private static string SimPriority()
        {
            try
            {
                FieldInfo f = typeof(SimulationManager).GetField("SIMULATION_PRIORITY", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                return "the simulation thread's priority (the game's SIMULATION_PRIORITY) " + (f != null ? Convert.ToString(f.GetValue(null)) : "?");
            }
            catch (Exception)
            {
                return "the simulation thread's priority ?";
            }
        }

        private static string AudioConfig()
        {
            try
            {
                AudioConfiguration c = AudioSettings.GetConfiguration();
                double bufferMs = c.sampleRate > 0 ? c.dspBufferSize * 1000.0 / c.sampleRate : 0;
                int length, buffers;
                AudioSettings.GetDSPBufferSize(out length, out buffers);
                return "mixer " + c.sampleRate + " Hz, " + c.speakerMode + ", buffer " + c.dspBufferSize + " samples (" + Snapshot.F(bufferMs, 1) + " ms) x " + buffers +
                       ", voices " + c.numRealVoices + " real / " + c.numVirtualVoices + " virtual, driver " + AudioSettings.driverCapabilities;
            }
            catch (Exception e)
            {
                return "configuration not read (" + e.Message + ")";
            }
        }

        /// <summary>The TSC's rate (QueryThreadCycleTime's unit), measured once by spinning ~30 ms on this thread.</summary>
        private static double TscHz()
        {
            if (_tscHz > 0)
                return _tscHz;
            double best = 0;
            for (int i = 0; i < 2; i++)
            {
                long t0 = Stopwatch.GetTimestamp();
                ulong c0 = StutterNative.ThreadCycles();
                while ((Stopwatch.GetTimestamp() - t0) * MsPerTick < 15.0)
                {
                }

                double seconds = (Stopwatch.GetTimestamp() - t0) * MsPerTick / 1000.0;
                best = Math.Max(best, (StutterNative.ThreadCycles() - c0) / seconds);
            }

            _tscHz = best;
            return best;
        }

        // ---------------------------------------------------------------- per frame (main thread)

        /// <summary>FrameRecorder's frame-start marker.</summary>
        public static void MarkEarly()
        {
            if (_on)
                _earlyCore = StutterNative.CurrentProcessor();
        }

        /// <summary>
        /// FrameRecorder.Measure, every frame: its parts in Stopwatch ticks (wait = -1 when the frame-start marker did
        /// not run first; then it is inside scripts).
        /// </summary>
        public static void Frame(long start, long end, long wait, long scripts, long render, long cameras, long mainCamera, long late, long after)
        {
            if (!_on)
                return;
            try
            {
                Measure(start, end, wait, scripts, render, cameras, mainCamera, late, after);
            }
            catch (Exception e)
            {
                _on = false;
                _failed = true;
                StackSampler.Stop();
                StutterMachine.Stop();
                Log.Error("stutter: a frame could not be measured; the probe stops (switch its row off and on to retry).", e);
            }
        }

        private static void Measure(long start, long end, long wait, long scripts, long render, long cameras, long mainCamera, long late, long after)
        {
            double frameMs = (end - start) * MsPerTick;
            int endCore = StutterNative.CurrentProcessor();

            ulong cycles = StutterNative.ThreadCycles();
            double cpuShare = _lastCycles != 0 && _tscHz > 0 && frameMs > 0 ? (cycles - _lastCycles) / _tscHz * 1000.0 / frameMs : -1;
            _lastCycles = cycles;

            int gc = GC.CollectionCount(0);
            int gcs = gc - _lastGc;
            _lastGc = gc;
            long heap = GC.GetTotalMemory(false);
            long heapChange = heap - _lastHeap;
            _lastHeap = heap;
            long faults = StutterNative.PageFaults();
            long faultsNow = faults - _lastFaults;
            _lastFaults = faults;

            double dsp = AudioSettings.dspTime;
            long nowTicks = Stopwatch.GetTimestamp();
            double dspMs = (dsp - _lastDsp) * 1000.0;
            double dspWallMs = (nowTicks - _lastDspTicks) * MsPerTick;
            _lastDsp = dsp;
            _lastDspTicks = nowTicks;

            double audioMs = _audioTicks * MsPerTick;
            _audioTicks = 0;
            _audioDepth = 0;

            int simSteps = Interlocked.Exchange(ref _simSteps, 0);
            int simP = Interlocked.Exchange(ref _simP, 0);
            int simE = Interlocked.Exchange(ref _simE, 0);
            long simMax = Interlocked.Exchange(ref _simMaxTicks, 0);
            int simMaxCore = _simMaxCore;

            for (int i = 0; i < Events.Length; i++)
            {
                int v = Volatile(i);
                EventsWindow[i] += v - EventsSeen[i];
            }

            bool moved = CameraMoved();
            bool busy = CulpritTest.Running || ScriptProbe.Running || InstancingTest.Running;

            // The median of the frames before this one.
            double median = Median();
            bool hitch = _recentCount >= 30 && frameMs >= median * Ratio && frameMs - median >= ExtraMs;
            Recent[_recentNext] = frameMs;
            _recentNext = (_recentNext + 1) % MedianFrames;
            if (_recentCount < MedianFrames)
                _recentCount++;

            // The window.
            if (_windowCount < WindowFrames.Length)
                WindowFrames[_windowCount++] = frameMs;
            CountCore(_earlyCore, ref _mainP, ref _mainE);
            CountCore(endCore, ref _mainP, ref _mainE);
            _gcs += gcs;
            _faults += faultsNow;
            if (gcs == 0 && heapChange > 0)
            {
                _allocWindow += heapChange;
                if (heapChange > _allocMaxFrame)
                    _allocMaxFrame = heapChange;
            }
            else if (gcs > 0 && heapChange < 0)
            {
                _freedWindow -= heapChange;
            }
            _dspWall += dspWallMs;
            _dspAdvance += dspMs;
            _audioOffset += dspMs - dspWallMs;
            if (_audioOffset > _envelope)
                _envelope = _audioOffset;
            _audioMs += audioMs;
            _simStepsWindow += simSteps;
            _simPWindow += simP;
            _simEWindow += simE;
            _simMaxTicksWindow = Math.Max(_simMaxTicksWindow, simMax);
            if (moved)
                _moving++;
            if (busy)
                _busy++;

            List<RenderProbe.Entry> entries = RenderProbe.Entries;
            if (_systemMean.Length != entries.Count)
                _systemMean = new double[entries.Count];

            if (hitch)
            {
                _hitches++;
                CountCore(_earlyCore, ref _hitchMainP, ref _hitchMainE);
                CountCore(endCore, ref _hitchMainP, ref _hitchMainE);
                double interval = _lastHitchEnd != 0 ? (end - _lastHitchEnd) * MsPerTick / 1000.0 : -1;
                if (interval > 0)
                {
                    _hitchIntervals += interval;
                    _hitchIntervalCount++;
                }

                _lastHitchEnd = end;

                if (_hitchesLogged < HitchLinesPerWindow)
                {
                    _hitchesLogged++;
                    var sb = new StringBuilder(512);
                    _hitchNumber++;
                    if (StackSampler.Running)
                        StackSampler.Hitch(_hitchNumber, start, end, frameMs);
                    sb.Append("stutter: HITCH #").Append(_hitchNumber).Append(' ').Append(Snapshot.F(frameMs, 0)).Append(" ms (median ").Append(Snapshot.F(median, 0)).Append(", x")
                      .Append(Snapshot.F(frameMs / Math.Max(0.1, median), 1)).Append(interval > 0 ? ", " + Snapshot.F(interval, 1) + " s after the last" : "").Append(')');
                    sb.Append(" | parts: wait ").Append(wait >= 0 ? Snapshot.F(wait * MsPerTick, 0) : "(in scripts)").Append(", scripts ").Append(Snapshot.F(scripts * MsPerTick, 0))
                      .Append(", render code ").Append(Snapshot.F(render * MsPerTick, 0)).Append(", cameras ").Append(Snapshot.F(cameras * MsPerTick, 0))
                      .Append(" (main ").Append(Snapshot.F(mainCamera * MsPerTick, 0)).Append("), late ").Append(Snapshot.F(late * MsPerTick, 0))
                      .Append(", after ").Append(Snapshot.F(after * MsPerTick, 0));
                    AppendSystems(sb, entries);
                    sb.Append(" | main thread: CPU ").Append(cpuShare >= 0 ? Snapshot.F(Math.Min(cpuShare, 9.99) * 100, 0) + "% of the frame" : "?")
                      .Append(cpuShare >= 0 && cpuShare < 0.7 ? " (BLOCKED or descheduled " + Snapshot.F((1 - cpuShare) * frameMs, 0) + " ms)" : "")
                      .Append(", on ").Append(CoreName(_earlyCore)).Append(" -> ").Append(CoreName(endCore));
                    sb.Append(" | sim: ").Append(simSteps).Append(" steps");
                    if (simSteps > 0)
                        sb.Append(", longest ").Append(Snapshot.F(simMax * MsPerTick, 1)).Append(" ms on ").Append(CoreName(simMaxCore)).Append(", P ").Append(simP).Append(" E ").Append(simE);
                    sb.Append(" | GC ").Append(gcs).Append(", heap ").Append(heapChange >= 0 ? "+" : "").Append(Snapshot.F(heapChange / 1048576.0, 1)).Append(" MB, page faults ").Append(faultsNow);
                    sb.Append(" | audio: dsp +").Append(Snapshot.F(dspMs, 0)).Append(" ms of ").Append(Snapshot.F(dspWallMs, 0)).Append(" wall, game audio code ")
                      .Append(Snapshot.F(audioMs, 1)).Append(" ms");
                    AppendEvents(sb);
                    sb.Append(" | camera ").Append(moved ? "MOVING" : "still");
                    if (busy)
                        sb.Append(" | a measuring tool was running");
                    sb.Append(" | machine (last second): ").Append(StutterMachine.Latest);
                    StutterMachine.Enqueue(sb.ToString());
                }
            }

            // Each system's running mean, after the hitch was judged against it.
            for (int i = 0; i < entries.Count; i++)
            {
                double ms = entries[i].Ticks * MsPerTick;
                _systemMean[i] = _systemMean[i] == 0 ? ms : _systemMean[i] * 0.95 + ms * 0.05;
            }

            for (int i = 0; i < Events.Length; i++)
                EventsSeen[i] = Volatile(i);

            if ((end - _windowStart) * MsPerTick >= WindowSeconds * 1000.0)
            {
                StutterMachine.Enqueue(Summary((end - _windowStart) * MsPerTick / 1000.0));
                StartWindow(end);
            }
        }

        private static int Volatile(int i)
        {
            return Thread.VolatileRead(ref Events[i]);
        }

        private static void CountCore(int core, ref int p, ref int e)
        {
            int c = ClassOf(core);
            if (c == 1)
                p++;
            else if (c == 0)
                e++;
        }

        private static double Median()
        {
            if (_recentCount == 0)
                return 0;
            Array.Copy(Recent, Sorted, _recentCount);
            Array.Sort(Sorted, 0, _recentCount);
            return Sorted[_recentCount / 2];
        }

        private static bool CameraMoved()
        {
            Camera camera = GameCamera.Get();
            if (camera == null)
                return false;
            Transform t = camera.transform;
            Vector3 p = t.position;
            Quaternion r = t.rotation;
            bool moved = _hasCamera && ((p - _lastPosition).sqrMagnitude > 0.25f || Quaternion.Angle(r, _lastRotation) > 0.5f);
            _lastPosition = p;
            _lastRotation = r;
            _hasCamera = true;
            return moved;
        }

        /// <summary>The three render-code systems furthest above their running mean in this frame.</summary>
        private static void AppendSystems(StringBuilder sb, List<RenderProbe.Entry> entries)
        {
            int a = -1, b = -1, c = -1;
            double da = 1.0, db = 1.0, dc = 1.0; // only systems at least 1 ms over their mean
            for (int i = 0; i < entries.Count; i++)
            {
                double d = entries[i].Ticks * MsPerTick - _systemMean[i];
                if (d > da)
                {
                    c = b; dc = db; b = a; db = da; a = i; da = d;
                }
                else if (d > db)
                {
                    c = b; dc = db; b = i; db = d;
                }
                else if (d > dc)
                {
                    c = i; dc = d;
                }
            }

            if (a < 0)
                return;
            sb.Append(" | over their mean:");
            foreach (int i in new[] { a, b, c })
            {
                if (i >= 0)
                    sb.Append(' ').Append(entries[i].Name).Append(' ').Append(Snapshot.F(entries[i].Ticks * MsPerTick, 1)).Append(" (mean ").Append(Snapshot.F(_systemMean[i], 1)).Append(')');
            }
        }

        private static void AppendEvents(StringBuilder sb)
        {
            bool any = false;
            for (int i = 0; i < Events.Length; i++)
            {
                int n = Volatile(i) - EventsSeen[i];
                if (n <= 0)
                    continue;
                sb.Append(any ? ", " : " | Light and Shade: ").Append(EvNames[i]).Append(' ').Append(n);
                any = true;
            }
        }

        private static void StartWindow(long now)
        {
            _windowStart = now;
            _windowCount = _hitches = _hitchesLogged = _mainP = _mainE = _hitchMainP = _hitchMainE = _gcs = _moving = _busy = 0;
            _faults = 0;
            _allocWindow = _allocMaxFrame = _freedWindow = 0;
            _dspWall = _dspAdvance = _audioMs = _hitchIntervals = 0;
            _envelope = double.NegativeInfinity;
            _hitchIntervalCount = 0;
            _simStepsWindow = _simPWindow = _simEWindow = 0;
            _simMaxTicksWindow = 0;
            Array.Clear(EventsWindow, 0, EventsWindow.Length);
        }

        private static string Summary(double seconds)
        {
            Array.Sort(WindowFrames, 0, _windowCount);
            var sb = new StringBuilder(512);
            sb.Append("stutter: ").Append(Snapshot.F(seconds, 0)).Append(" s, ").Append(_windowCount).Append(" frames, ms p50 ").Append(Snapshot.F(Pct(0.5), 0))
              .Append(" p95 ").Append(Snapshot.F(Pct(0.95), 0)).Append(" p99 ").Append(Snapshot.F(Pct(0.99), 0)).Append(" max ").Append(Snapshot.F(Pct(1.0), 0));
            sb.Append(" | hitches ").Append(_hitches);
            if (_hitchIntervalCount > 0)
                sb.Append(" (every ").Append(Snapshot.F(_hitchIntervals / _hitchIntervalCount, 1)).Append(" s)");
            if (_hitches > _hitchesLogged)
                sb.Append(", ").Append(_hitches - _hitchesLogged).Append(" not logged");
            sb.Append(" | main thread on P ").Append(Share(_mainP, _mainE)).Append(" (hitch frames ").Append(Share(_hitchMainP, _hitchMainE)).Append(')');
            sb.Append(", sim thread on P ").Append(Share(_simPWindow, _simEWindow)).Append(" of ").Append(_simStepsWindow).Append(" steps, longest ")
              .Append(Snapshot.F(_simMaxTicksWindow * MsPerTick, 1)).Append(" ms");
            sb.Append(" | GC ").Append(_gcs).Append(_gcs > 0 ? " (freed ~" + Snapshot.F(_freedWindow / 1048576.0, 0) + " MB)" : "").Append(", managed allocation ~")
              .Append(Snapshot.F(_allocWindow / 1048576.0, 0)).Append(" MB (").Append(Snapshot.F(_allocWindow / 1048576.0 / Math.Max(0.1, seconds), 1))
              .Append(" MB/s, every thread; GC frames left out), most in one frame ").Append(Snapshot.F(_allocMaxFrame / 1048576.0, 1)).Append(" MB, heap now ")
              .Append(Snapshot.F(GC.GetTotalMemory(false) / 1048576.0, 0)).Append(" MB, page faults ").Append(_faults);
            sb.Append(" | audio: dsp ").Append(Snapshot.F(_dspAdvance - _dspWall, 0)).Append(" ms against the wall (+- a buffer)");
            if (!double.IsNaN(_envelopePrev) && !double.IsInfinity(_envelope))
                sb.Append(", its upper envelope ").Append(Snapshot.F(_envelope - _envelopePrev, 0))
                  .Append(" ms since the last summary (a step down of a buffer or more = the mixer lost time: an audio dropout)");
            if (!double.IsInfinity(_envelope))
                _envelopePrev = _envelope;
            sb.Append(", game audio code ").Append(Snapshot.F(_audioMs / Math.Max(1, _windowCount), 2)).Append(" ms a frame");
            bool any = false;
            for (int i = 0; i < EventsWindow.Length; i++)
            {
                if (EventsWindow[i] == 0)
                    continue;
                sb.Append(any ? ", " : " | Light and Shade: ").Append(EvNames[i]).Append(' ').Append(EventsWindow[i]);
                any = true;
            }

            sb.Append(" | camera moving ").Append(Snapshot.F(_moving * 100.0 / Math.Max(1, _windowCount), 0)).Append("% of frames");
            if (_busy > 0)
                sb.Append(", a measuring tool ran in ").Append(_busy).Append(" frames");
            try
            {
                SimulationManager sim = Singleton<SimulationManager>.instance;
                sb.Append(" | sim ").Append(sim.SimulationPaused ? "paused" : "x" + sim.SelectedSimulationSpeed);
            }
            catch (Exception)
            {
            }

            return sb.ToString();
        }

        private static double Pct(double p)
        {
            if (_windowCount == 0)
                return 0;
            int i = Math.Min(_windowCount - 1, (int)Math.Ceiling(p * _windowCount) - 1);
            return WindowFrames[Math.Max(0, i)];
        }

        private static string Share(int p, int e)
        {
            if (!_hybrid)
                return "(not hybrid)";
            return p + e == 0 ? "-" : Snapshot.F(p * 100.0 / (p + e), 0) + "%";
        }

        // ---------------------------------------------------------------- the game's audio code, timed

        /// <summary>
        /// A prefix and postfix on every PlayAudioImpl the game declares (AudioManager: music, ambience; the buildings',
        /// citizens', vehicles', effects', tools', trees', disasters'): the audio work of AudioManager.LateUpdate on the
        /// main thread (LateUpdate itself is never patched: FPS Booster renames it). Patched the first time the probe
        /// starts; the hooks cost two clock reads each while the probe is off.
        /// </summary>
        private static class AudioTimer
        {
            public static int Patched;
            private static bool _tried;

            public static void Attach()
            {
                if (_tried)
                    return;
                _tried = true;
                try
                {
                    Patch();
                }
                catch (Exception e)
                {
                    Log.Warn("stutter: the game's audio code could not be timed: " + e.Message);
                }
            }

            private static void Patch()
            {
                var harmony = new HarmonyLib.Harmony("reallight.stutter");
                var prefix = new HarmonyLib.HarmonyMethod(PerfPatcher.Find(typeof(StutterProbe), "AudioPrefix"));
                var postfix = new HarmonyLib.HarmonyMethod(PerfPatcher.Find(typeof(StutterProbe), "AudioPostfix"));
                foreach (Type type in typeof(AudioManager).Assembly.GetTypes())
                {
                    if (type.IsGenericTypeDefinition || type.ContainsGenericParameters)
                        continue;
                    MethodInfo m = type.GetMethod("PlayAudioImpl", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                    if (m == null || m.IsAbstract)
                        continue;
                    harmony.Patch(m, prefix: prefix, postfix: postfix);
                    Patched++;
                }
            }
        }
    }
}
