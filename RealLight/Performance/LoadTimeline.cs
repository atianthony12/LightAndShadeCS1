using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using ColossalFramework;

namespace RealLight.Performance
{
    /// <summary>
    /// Where a city's load goes (the author, 2026-11-03: loading takes too long; LSM's report: 2:47,
    /// of which custom assets only 0:26). Logged as "load ..." lines:
    /// <list type="number">
    /// <item>when the load ends (LoadingManager.m_loadingComplete, then 2 s for LSM's own end): its
    /// length from LoadingManager.LoadLevel; the game's five LoadingProfilers read and nested
    /// (<see cref="LoadEvents"/>): the load coroutine's steps (main), the scenes, every manager's
    /// read / after-read / UpdateData / LateUpdateData (simulation), the custom content passes; with the
    /// RAM and paging (<see cref="MemorySampler"/>) at each long step's end; then every mod's load hooks,
    /// the main thread's loading jobs and the simulation's queued actions (<see cref="LoadProbe"/>,
    /// <see cref="SimProbe"/>), by time;</item>
    /// <item>after the load, once the simulation has run 600 frames (or after 20 minutes): how long
    /// that took, the slow steps (the author's freeze after pressing play: 82 s, 68 s, 22 s in the
    /// sixth run) and the actions that ran in them.</item>
    /// </list>
    /// The hooks call in from the main and simulation threads; everything shared is under a lock.
    /// </summary>
    public static class LoadTimeline
    {
        private const int Idle = 0, Loading = 1, After = 2;
        private const int AfterFrames = 600;
        private const double AfterTimeoutMinutes = 20;
        private static readonly double TicksPerMs = Stopwatch.Frequency / 1000.0;

        private sealed class Stat
        {
            public string Name;
            public int Count;
            public long Ticks, MaxTicks;
        }

        private static readonly object Sync = new object();
        private static volatile int _phase = Idle;
        private static long _loadStart, _completeSeen, _loadEnd, _modEnabled;
        private static DateTime _modEnabledClock;
        private static uint _afterFrame;
        private static Dictionary<string, Stat> _mods = new Dictionary<string, Stat>();
        private static Dictionary<string, Stat> _jobs = new Dictionary<string, Stat>();
        private static Dictionary<string, Stat> _actions = new Dictionary<string, Stat>();
        private static List<string> _slowSteps = new List<string>();
        private static readonly Dictionary<Type, string> JobNames = new Dictionary<Type, string>();

        /// <summary>Mod.OnEnabled: the clock for "the game started N s before".</summary>
        public static void ModEnabled()
        {
            _modEnabled = Stopwatch.GetTimestamp();
            _modEnabledClock = DateTime.Now;
            MemorySampler.Start();
        }

        // ---------------------------------------------------------------- from the hooks

        /// <summary>LoadingManager.LoadLevel's prefix (main thread): a load starts.</summary>
        public static void Begin()
        {
            try
            {
                lock (Sync)
                {
                    _phase = Loading;
                    _loadStart = Stopwatch.GetTimestamp();
                    _completeSeen = 0;
                    _loadEnd = 0;
                    _mods = new Dictionary<string, Stat>();
                    _jobs = new Dictionary<string, Stat>();
                    _actions = new Dictionary<string, Stat>();
                    _slowSteps = new List<string>();
                }

                MemorySample now = MemorySampler.Now();
                Log.Msg("load: a city starts loading | game RAM " + MemorySampler.Gb(now.WorkingSet) + ", committed " +
                        MemorySampler.Gb(now.Committed) + ", PC free RAM " + MemorySampler.Gb(now.FreeRam));
            }
            catch (Exception e)
            {
                Log.Warn("load: timeline start failed: " + e.Message);
            }
        }

        public static void OnModHook(string hook, object extension, long ticks)
        {
            if (_phase == Idle)
                return;

            Type t = extension.GetType();
            string assembly = t.Assembly.GetName().Name;
            Add(_mods, hook + "\n" + t.Name + (assembly == t.Name ? "" : " [" + assembly + "]"), ticks);
        }

        public static void OnMainJob(IEnumerator job, long ticks)
        {
            if (_phase != Loading)
                return;

            string name;
            Type t = job.GetType();
            lock (JobNames)
            {
                if (!JobNames.TryGetValue(t, out name))
                {
                    Type owner = t.DeclaringType ?? t;
                    string member = t.Name;
                    if (member.Length > 1 && member[0] == '<' && member.IndexOf('>') > 1)
                        member = member.Substring(1, member.IndexOf('>') - 1);
                    string assembly = owner.Assembly.GetName().Name;
                    name = owner.Name + (t.DeclaringType != null ? "." + member : "") + (assembly == "Assembly-CSharp" ? "" : " [" + assembly + "]");
                    JobNames[t] = name;
                }
            }

            Add(_jobs, name, ticks);
        }

        /// <summary>Every queued simulation action (SimProbe, simulation thread).</summary>
        public static void OnAction(string name, long ticks)
        {
            if (_phase == Idle)
                return;

            Add(_actions, name, ticks);
        }

        /// <summary>A simulation step over a second (SimProbe's line, simulation thread).</summary>
        public static void OnSlowStep(string report)
        {
            if (_phase == Idle)
                return;

            lock (Sync)
            {
                if (_slowSteps.Count < 30)
                    _slowSteps.Add(DateTime.Now.ToString("HH:mm:ss") + " " + report);
            }
        }

        private static void Add(Dictionary<string, Stat> stats, string name, long ticks)
        {
            lock (Sync)
            {
                Stat s;
                if (!stats.TryGetValue(name, out s))
                {
                    s = new Stat { Name = name };
                    stats[name] = s;
                }

                s.Count++;
                s.Ticks += ticks;
                if (ticks > s.MaxTicks)
                    s.MaxTicks = ticks;
            }
        }

        // ---------------------------------------------------------------- the main thread, every frame in a city

        /// <summary>ModController.Update.</summary>
        public static void Tick()
        {
            try
            {
                if (_phase == Loading)
                {
                    LoadingManager loading = Singleton<LoadingManager>.instance;
                    if (loading == null || !loading.m_loadingComplete)
                        return;

                    long now = Stopwatch.GetTimestamp();
                    if (_completeSeen == 0)
                    {
                        _completeSeen = now;
                        return;
                    }

                    // 2 s more: LSM Revisited's coroutine finishes its own work after the game's end.
                    if (now - _completeSeen < 2 * Stopwatch.Frequency)
                        return;

                    _loadEnd = _completeSeen;
                    WriteLoad();
                    _afterFrame = Singleton<SimulationManager>.instance.m_currentFrameIndex;
                    lock (Sync)
                    {
                        _actions = new Dictionary<string, Stat>();
                        _mods = new Dictionary<string, Stat>();
                        _slowSteps = new List<string>();
                        _phase = After;
                    }
                }
                else if (_phase == After)
                {
                    uint frames = Singleton<SimulationManager>.instance.m_currentFrameIndex - _afterFrame;
                    double minutes = (Stopwatch.GetTimestamp() - _loadEnd) / (double)Stopwatch.Frequency / 60.0;
                    if (frames < AfterFrames && minutes < AfterTimeoutMinutes)
                        return;

                    WriteAfter(frames);
                    _phase = Idle;
                }
            }
            catch (Exception e)
            {
                _phase = Idle;
                Log.Error("load: the timeline failed", e);
            }
        }

        /// <summary>The city closed before the timeline was written: start over at the next load.</summary>
        public static void Abandon()
        {
            if (_phase == After)
                WriteAfter(Singleton<SimulationManager>.instance.m_currentFrameIndex - _afterFrame);
            _phase = Idle;
        }

        // ---------------------------------------------------------------- the log

        private static readonly FieldInfo EventsField = typeof(LoadingProfiler).GetField("m_events", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo WatchField = typeof(LoadingProfiler).GetField("m_stopwatch", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static void WriteLoad()
        {
            LoadingManager lm = Singleton<LoadingManager>.instance;
            long end = _loadEnd;

            // Without our LoadLevel prefix (Harmony late or failed), the main profiler's Reset is the start.
            long start = _loadStart;
            if (start == 0)
                start = ProfilerOrigin(lm.m_loadingProfilerMain);

            string city = "?";
            try
            {
                city = Singleton<SimulationManager>.instance.m_metaData.m_CityName;
            }
            catch (Exception)
            {
            }

            Log.Msg("load: '" + city + "' loaded in " + LoadEvents.Seconds(ToMs(end - start)) + " (from LoadingManager.LoadLevel to the game's loading-complete flag" +
                    (_loadStart == 0 ? "; start taken from the game's profiler: our LoadLevel hook did not run" : "") + ")");

            DateTime? started = MemorySampler.ProcessStarted();
            if (started.HasValue && _modEnabled != 0)
            {
                DateTime loadStartClock = DateTime.Now.AddMilliseconds(-ToMs(Stopwatch.GetTimestamp() - start));
                Log.Msg("load: the game started " + started.Value.ToString("HH:mm:ss") + "; Light and Shade enabled " +
                        LoadEvents.Seconds((long)(_modEnabledClock - started.Value).TotalMilliseconds) + " later (the mods' DLLs, the asset scan); this load started " +
                        LoadEvents.Seconds((long)(loadStartClock - started.Value).TotalMilliseconds) + " after the game started");
            }

            MemorySampler.Summary mem = MemorySampler.Between(start, end);
            if (mem.Samples > 0)
            {
                Log.Msg("load memory: game RAM " + MemorySampler.Gb(mem.First.WorkingSet) + " at the start, peak " + MemorySampler.Gb(mem.PeakWorkingSet) +
                        ", " + MemorySampler.Gb(mem.Last.WorkingSet) + " at the end | committed peak " + MemorySampler.Gb(mem.PeakCommitted) +
                        " | PC free RAM lowest " + MemorySampler.Gb(mem.MinFreeRam) +
                        " | PAGED IN from disk (whole PC) " + (mem.PagedIn >= 0 ? MemorySampler.Gb(mem.PagedIn) : "unknown") +
                        " | files read " + MemorySampler.Gb(mem.FileRead) + " | page faults " + (mem.PageFaults / 1000000.0).ToString("F1") + " M");
            }
            else
            {
                Log.Msg("load memory: no samples (" + (MemorySampler.Running ? "none in the load's time" : "the sampler is not running") + ")");
            }

            WriteProfiler("main", lm.m_loadingProfilerMain, start, 200, 40);
            WriteProfiler("scenes", lm.m_loadingProfilerScenes, start, 200, 25);
            WriteProfiler("simulation", lm.m_loadingProfilerSimulation, start, 200, 60);
            WriteProfiler("custom content", lm.m_loadingProfilerCustomContent, start, 200, 25);

            lock (Sync)
            {
                WriteMods(_mods);
                WriteStats("load main-thread jobs (QueueLoadingAction, by type)", _jobs, 12, 50);
                WriteStats("load simulation actions (by what queued them)", _actions, 12, 50);
                foreach (string step in _slowSteps)
                    Log.Msg("load slow step: " + step);
            }
        }

        private static void WriteAfter(uint frames)
        {
            long now = Stopwatch.GetTimestamp();
            Log.Msg("after the load: " + (frames >= AfterFrames
                        ? "the simulation ran " + AfterFrames + " frames " + LoadEvents.Seconds(ToMs(now - _loadEnd)) + " after the load ended"
                        : "only " + frames + " simulation frames in " + LoadEvents.Seconds(ToMs(now - _loadEnd)) + " (paused, or still frozen)"));

            MemorySampler.Summary mem = MemorySampler.Between(_loadEnd, now);
            if (mem.Samples > 0)
            {
                Log.Msg("after the load memory: game RAM peak " + MemorySampler.Gb(mem.PeakWorkingSet) + ", committed peak " + MemorySampler.Gb(mem.PeakCommitted) +
                        " | PC free RAM lowest " + MemorySampler.Gb(mem.MinFreeRam) +
                        " | PAGED IN from disk (whole PC) " + (mem.PagedIn >= 0 ? MemorySampler.Gb(mem.PagedIn) : "unknown") +
                        " | files read " + MemorySampler.Gb(mem.FileRead));
            }

            lock (Sync)
            {
                foreach (string step in _slowSteps)
                    Log.Msg("after the load slow step: " + step);
                if (_slowSteps.Count == 0)
                    Log.Msg("after the load: no simulation step took over a second");
                WriteStats("after the load simulation actions", _actions, 12, 50);
                WriteMods(_mods);
            }
        }

        private static void WriteProfiler(string title, LoadingProfiler profiler, long loadStart, long minMs, int maxLines)
        {
            if (profiler == null || EventsField == null)
                return;

            try
            {
                var list = EventsField.GetValue(profiler) as FastList<LoadingProfiler.Event>;
                if (list == null)
                    return;

                int size = list.m_size;
                var events = new List<LoadEvent>(size);
                for (int i = 0; i < size; i++)
                {
                    LoadingProfiler.Event e = list.m_buffer[i];
                    events.Add(new LoadEvent((int)e.m_type, e.m_name, e.m_time));
                }

                List<LoadSpan> spans = LoadEvents.Pair(events);
                long origin = ProfilerOrigin(profiler);
                long originMs = ToMs(loadStart - origin); // the load's start on this profiler's clock

                Func<LoadSpan, string> extra = s =>
                {
                    if (s.Ms < 2000)
                        return null;
                    long spanStart = origin + (long)(s.StartMs * TicksPerMs);
                    long spanEnd = origin + (long)(s.EndMs * TicksPerMs);
                    MemorySampler.Summary m = MemorySampler.Between(spanStart, spanEnd);
                    if (m.Samples == 0)
                        return null;
                    return "RAM " + MemorySampler.Gb(m.Last.WorkingSet) + " at its end" +
                           (m.PagedIn >= 0 ? ", paged in " + MemorySampler.Gb(m.PagedIn) : "") + ", files read " + MemorySampler.Gb(m.FileRead);
                };

                List<string> lines = LoadEvents.Format(spans, originMs, minMs, maxLines, extra);
                Log.Msg("load " + title + ": " + spans.Count + " steps" + (lines.Count == 0 ? ", none of " + LoadEvents.Seconds(minMs) + " or more" : "") +
                        (spans.Count > 0 ? "; longest outermost: " + LoadEvents.Longest(spans, 0, 5, minMs) : ""));
                foreach (string line in lines)
                    Log.Msg("load " + title + ":   " + line);
            }
            catch (Exception e)
            {
                Log.Warn("load " + title + ": the profiler could not be read: " + e.GetType().Name + " " + e.Message);
            }
        }

        private static void WriteMods(Dictionary<string, Stat> mods)
        {
            var byHook = new Dictionary<string, Dictionary<string, Stat>>();
            foreach (KeyValuePair<string, Stat> pair in mods)
            {
                int cut = pair.Key.IndexOf('\n');
                string hook = pair.Key.Substring(0, cut);
                Dictionary<string, Stat> one;
                if (!byHook.TryGetValue(hook, out one))
                {
                    one = new Dictionary<string, Stat>();
                    byHook[hook] = one;
                }

                one[pair.Key.Substring(cut + 1)] = new Stat { Name = pair.Key.Substring(cut + 1), Count = pair.Value.Count, Ticks = pair.Value.Ticks, MaxTicks = pair.Value.MaxTicks };
            }

            foreach (KeyValuePair<string, Dictionary<string, Stat>> hook in byHook)
                WriteStats((_phase == After ? "after the load" : "load") + " mods' " + hook.Key, hook.Value, 15, 20);
        }

        private static void WriteStats(string title, Dictionary<string, Stat> stats, int count, long minMs)
        {
            var list = new List<Stat>(stats.Values);
            if (list.Count == 0)
                return;

            list.Sort((a, b) => b.Ticks.CompareTo(a.Ticks));
            long total = 0;
            foreach (Stat s in list)
                total += s.Ticks;

            var sb = new StringBuilder();
            sb.Append(title).Append(": ").Append(list.Count).Append(" in all, ").Append(LoadEvents.Seconds(ToMs(total))).Append(" | ");
            int shown = 0;
            foreach (Stat s in list)
            {
                if (shown >= count || ToMs(s.Ticks) < minMs)
                    break;
                sb.Append(shown > 0 ? "; " : "").Append(s.Name).Append(' ').Append(LoadEvents.Seconds(ToMs(s.Ticks)));
                if (s.Count > 1)
                    sb.Append(" (x").Append(s.Count).Append(", longest ").Append(LoadEvents.Seconds(ToMs(s.MaxTicks))).Append(')');
                shown++;
            }

            if (shown == 0)
                sb.Append("none of " + LoadEvents.Seconds(minMs) + " or more");
            Log.Msg(sb.ToString());
        }

        /// <summary>The Stopwatch timestamp of the profiler's last Reset (its events' 0 ms).</summary>
        private static long ProfilerOrigin(LoadingProfiler profiler)
        {
            var watch = WatchField != null ? WatchField.GetValue(profiler) as Stopwatch : null;
            if (watch == null)
                return Stopwatch.GetTimestamp();
            return Stopwatch.GetTimestamp() - watch.ElapsedTicks;
        }

        private static long ToMs(long ticks)
        {
            return (long)(ticks / TicksPerMs);
        }
    }
}
