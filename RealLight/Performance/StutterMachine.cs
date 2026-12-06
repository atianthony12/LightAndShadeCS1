using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;

namespace RealLight.Performance
{
    /// <summary>
    /// The stutter probe's background thread ("RealLight stutter", below normal priority): writes the probe's queued
    /// lines to the log off the main thread, and reads the machine. Once a second: each logical processor's load and
    /// whether it is parked, by class (P / E), the game's CPU and every other process's together, and whether the
    /// game's window has the focus (Windows 11 runs an unfocused game's threads at a lower QoS: the E-cores). Every
    /// 10 s a "stutter machine:" line with the busiest other processes; every 30 s the game's busiest threads.
    /// </summary>
    internal static class StutterMachine
    {
        private const int FlushMs = 250;
        private const double MachineWindowSeconds = 10.0;
        private const double ThreadWindowSeconds = 30.0;

        private static readonly object Sync = new object();
        private static readonly List<string> Pending = new List<string>();
        private static Thread _thread;
        private static volatile bool _stop;
        private static List<StutterNative.Core> _cores;

        /// <summary>The last second, one line, for a hitch line (read on the main thread).</summary>
        public static volatile string Latest = "-";

        internal static volatile uint OwnThreadId;

        public static void Enqueue(string line)
        {
            lock (Sync)
                Pending.Add(line);
        }

        public static void Start(List<StutterNative.Core> cores)
        {
            Stop();
            _cores = cores;
            _stop = false;
            Latest = "-";
            Array.Clear(Reported, 0, Reported.Length);
            _thread = new Thread(Run) { IsBackground = true, Name = "RealLight stutter", Priority = ThreadPriority.BelowNormal };
            _thread.Start();
        }

        public static void Stop()
        {
            _stop = true;
            Thread t = _thread;
            _thread = null;
            if (t != null && t.IsAlive && t != Thread.CurrentThread)
                t.Join(1000);
            Flush();
        }

        private static void Flush()
        {
            string[] lines;
            lock (Sync)
            {
                if (Pending.Count == 0)
                    return;
                lines = Pending.ToArray();
                Pending.Clear();
            }

            foreach (string line in lines)
                Log.Quiet(line);
        }

        // ---------------------------------------------------------------- the loop

        private static long[] _idle, _total, _idlePrev, _totalPrev;
        private static long _processPrev;
        private static long _samplePrev;

        // The machine window's sums.
        private static int _seconds, _focused;
        private static double _pBusy, _eBusy, _pMax, _parkedP, _parkedE, _game, _others;
        private static long _machineStart, _threadsStart;

        private static Dictionary<uint, long> _processesPrev = new Dictionary<uint, long>();
        private static Dictionary<uint, ulong> _threadsPrev = new Dictionary<uint, ulong>();
        private static List<StutterNative.Module> _modules;

        private static void Run()
        {
            try
            {
                OwnThreadId = StutterNative.ThreadId();
                int n = Math.Max(1, Environment.ProcessorCount);
                _idle = new long[n];
                _total = new long[n];
                _idlePrev = new long[n];
                _totalPrev = new long[n];
                StutterNative.ReadCoreTimes(_idlePrev, _totalPrev);
                _processPrev = StutterNative.ProcessCpu100ns();
                _samplePrev = _machineStart = _threadsStart = Stopwatch.GetTimestamp();
                ResetMachineWindow();
                _processesPrev = Index(StutterNative.Processes());
                _modules = StutterNative.Modules();
                ReadThreads(false, 0);

                int ticks = 0;
                while (!_stop)
                {
                    Thread.Sleep(FlushMs);
                    Flush();
                    if (++ticks % (1000 / FlushMs) != 0)
                        continue;

                    // Each part on its own: one that throws is reported once and the rest (and the flush of the
                    // probe's lines) carry on.
                    Guard(0, "the per-second reading", Second);
                    long now = Stopwatch.GetTimestamp();
                    double machineSeconds = (now - _machineStart) / (double)Stopwatch.Frequency;
                    if (machineSeconds >= MachineWindowSeconds)
                    {
                        Guard(1, "the machine line", () => Enqueue(MachineLine(machineSeconds)));
                        _machineStart = now;
                        ResetMachineWindow();
                    }

                    double threadSeconds = (now - _threadsStart) / (double)Stopwatch.Frequency;
                    if (threadSeconds >= ThreadWindowSeconds)
                    {
                        Guard(2, "the thread list", () => ReadThreads(true, threadSeconds));
                        _threadsStart = now;
                    }
                }
            }
            catch (Exception e)
            {
                Log.Quiet("stutter: the machine thread stopped: " + e.GetType().Name + ": " + e.Message);
            }
            finally
            {
                Flush();
            }
        }

        private static readonly bool[] Reported = new bool[3];

        private static void Guard(int part, string what, Action run)
        {
            try
            {
                run();
            }
            catch (Exception e)
            {
                if (Reported[part])
                    return;
                Reported[part] = true;
                Log.Quiet("stutter: " + what + " failed (reported once, the rest carries on): " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void ResetMachineWindow()
        {
            _seconds = _focused = 0;
            _pBusy = _eBusy = _pMax = _parkedP = _parkedE = _game = _others = 0;
        }

        /// <summary>One second: each core's load by class, parking, the game's CPU and the rest of the machine's.</summary>
        private static void Second()
        {
            long now = Stopwatch.GetTimestamp();
            double seconds = (now - _samplePrev) / (double)Stopwatch.Frequency;
            _samplePrev = now;
            if (seconds <= 0 || !StutterNative.ReadCoreTimes(_idle, _total))
                return;

            double pSum = 0, eSum = 0, pMax = 0, machine = 0;
            int pCount = 0, eCount = 0;
            for (int i = 0; i < _idle.Length; i++)
            {
                long total = _total[i] - _totalPrev[i];
                long idle = _idle[i] - _idlePrev[i];
                _totalPrev[i] = _total[i];
                _idlePrev[i] = _idle[i];
                double busy = total > 0 ? Math.Max(0, Math.Min(1, 1.0 - (double)idle / total)) : 0;
                machine += busy;
                int c = StutterProbe.ClassOf(i);
                if (c == 0)
                {
                    eSum += busy;
                    eCount++;
                }
                else
                {
                    pSum += busy;
                    pCount++;
                    pMax = Math.Max(pMax, busy);
                }
            }

            long process = StutterNative.ProcessCpu100ns();
            double game = (process - _processPrev) / 1e7 / seconds;
            _processPrev = process;
            double others = Math.Max(0, machine - game);

            int parkedP = 0, parkedE = 0;
            List<StutterNative.Core> cores = StutterNative.ReadCores();
            foreach (StutterNative.Core core in cores)
            {
                if (!core.Parked)
                    continue;
                if (StutterProbe.ClassOf(core.Group * 64 + core.Index) == 0)
                    parkedE++;
                else
                    parkedP++;
            }

            bool focus = StutterNative.Foreground();
            double p = pCount > 0 ? pSum / pCount : 0;
            double e = eCount > 0 ? eSum / eCount : 0;

            _seconds++;
            _pBusy += p;
            _eBusy += e;
            _pMax = Math.Max(_pMax, pMax);
            _parkedP += parkedP;
            _parkedE += parkedE;
            _game += game;
            _others += others;
            if (focus)
                _focused++;

            Latest = "P busy " + Pct(p) + " (busiest " + Pct(pMax) + ")" + (eCount > 0 ? ", E " + Pct(e) : "") + ", parked P " + parkedP + (eCount > 0 ? " E " + parkedE : "") +
                     ", game " + Snapshot.F(game, 1) + " cores, others " + Snapshot.F(others, 1) + (focus ? "" : ", game NOT FOCUSED");
        }

        private static string Pct(double share)
        {
            return Snapshot.F(share * 100, 0) + "%";
        }

        private static string MachineLine(double seconds)
        {
            double n = Math.Max(1, _seconds);
            var sb = new StringBuilder(512);
            sb.Append("stutter machine: ").Append(Snapshot.F(seconds, 0)).Append(" s | P cores busy ").Append(Pct(_pBusy / n)).Append(" (busiest one ").Append(Pct(_pMax)).Append(")");
            if (StutterProbe.Hybrid)
                sb.Append(", E cores ").Append(Pct(_eBusy / n));
            sb.Append(" | parked on average: P ").Append(Snapshot.F(_parkedP / n, 1));
            if (StutterProbe.Hybrid)
                sb.Append(", E ").Append(Snapshot.F(_parkedE / n, 1));
            sb.Append(" | the game ").Append(Snapshot.F(_game / n, 2)).Append(" cores, the rest of the machine ").Append(Snapshot.F(_others / n, 2)).Append(" cores");
            sb.Append(" | game focused ").Append(_focused).Append(" of ").Append(_seconds).Append(" s");

            // The busiest other processes over the window.
            Dictionary<uint, long> now = Index(StutterNative.Processes(), out Dictionary<uint, string> names);
            var busiest = new List<KeyValuePair<string, double>>();
            foreach (KeyValuePair<uint, long> pair in now)
            {
                long before;
                if (!_processesPrev.TryGetValue(pair.Key, out before))
                    continue;
                double cores = (pair.Value - before) / 1e7 / seconds;
                if (cores >= 0.03)
                    busiest.Add(new KeyValuePair<string, double>(names[pair.Key], cores));
            }

            _processesPrev = now;
            busiest.Sort((a, b) => b.Value.CompareTo(a.Value));
            sb.Append(" | busiest others:");
            if (busiest.Count == 0)
                sb.Append(" none over 3% of a core");
            for (int i = 0; i < busiest.Count && i < 6; i++)
                sb.Append(i == 0 ? " " : ", ").Append(busiest[i].Key).Append(' ').Append(Snapshot.F(busiest[i].Value, 2));
            return sb.ToString();
        }

        private static Dictionary<uint, long> Index(List<StutterNative.ProcessTime> list)
        {
            Dictionary<uint, string> names;
            return Index(list, out names);
        }

        private static Dictionary<uint, long> Index(List<StutterNative.ProcessTime> list, out Dictionary<uint, string> names)
        {
            var d = new Dictionary<uint, long>();
            names = new Dictionary<uint, string>();
            foreach (StutterNative.ProcessTime p in list)
            {
                d[p.Id] = p.Cpu100ns;
                names[p.Id] = p.Name;
            }

            return d;
        }

        // ---------------------------------------------------------------- the game's threads

        private sealed class ThreadRow
        {
            public uint Id;
            public double Cores;
            public string Text;
        }

        /// <summary>
        /// The game's threads by CPU over the last window: priority, ideal core, CPU sets, power throttling and where
        /// each started (module + offset: Unity's own threads start in Cities.exe, Mono's in mono.dll, the driver's in
        /// its DLL). The main, simulation and the probe's own threads are named.
        /// </summary>
        private static void ReadThreads(bool log, double seconds)
        {
            double tsc = StutterProbe.Tsc;
            var now = new Dictionary<uint, ulong>();
            var rows = new List<ThreadRow>();
            List<uint> ids = StutterNative.ProcessThreads();
            foreach (uint id in ids)
            {
                IntPtr handle = StutterNative.OpenThreadForQuery(id);
                if (handle == IntPtr.Zero)
                    continue;
                try
                {
                    ulong cycles = StutterNative.CyclesOf(handle);
                    now[id] = cycles;
                    ulong before;
                    if (!log || tsc <= 0 || !_threadsPrev.TryGetValue(id, out before))
                        continue;
                    double cores = (cycles - before) / tsc / seconds;
                    if (cores < 0.02)
                        continue;
                    int ideal = StutterNative.IdealOf(handle);
                    string sets = StutterNative.SelectedSetsOf(handle, _cores);
                    string description = StutterNative.DescriptionOf(handle);
                    string throttling = StutterNative.ThreadThrottling(handle);
                    var sb = new StringBuilder();
                    sb.Append(Name(id, description)).Append(' ').Append(Snapshot.F(cores, 2)).Append(" cores, ").Append(StutterNative.ThreadPriorityName(StutterNative.PriorityOf(handle)))
                      .Append(", ideal LP ").Append(ideal).Append(StutterProbe.ClassOf(ideal) == 1 ? " P" : StutterProbe.ClassOf(ideal) == 0 ? " E" : "");
                    if (sets.Length > 0)
                        sb.Append(", CPU sets ").Append(sets);
                    if (!throttling.StartsWith("OS-managed"))
                        sb.Append(", ").Append(throttling);
                    sb.Append(", from ").Append(StutterNative.Where(_modules, StutterNative.StartAddressOf(handle).ToInt64()));
                    rows.Add(new ThreadRow { Id = id, Cores = cores, Text = sb.ToString() });
                }
                finally
                {
                    StutterNative.Close(handle);
                }
            }

            _threadsPrev = now;
            if (!log)
                return;

            rows.Sort((a, b) => b.Cores.CompareTo(a.Cores));
            var line = new StringBuilder(1024);
            line.Append("stutter threads: ").Append(ids.Count).Append(" threads, ").Append(rows.Count).Append(" over 2% of a core in ").Append(Snapshot.F(seconds, 0)).Append(" s:");
            for (int i = 0; i < rows.Count && i < 12; i++)
                line.Append(i == 0 ? " " : " | ").Append(rows[i].Text);
            Enqueue(line.ToString());
        }

        private static string Name(uint id, string description)
        {
            string role = id == StutterProbe.MainThreadId ? "MAIN" : id == StutterProbe.SimThreadId ? "SIMULATION" : id == OwnThreadId ? "probe" :
                id == StackSampler.OwnThreadId ? "sampler" : "";
            string name = "#" + id;
            if (role.Length > 0)
                name += " " + role;
            if (description.Length > 0)
                name += " '" + description + "'";
            return name;
        }
    }
}
