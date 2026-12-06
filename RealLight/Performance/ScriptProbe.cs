using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using UnityEngine;

namespace RealLight.Performance
{
    /// <summary>
    /// Who takes the "scripts" part of the frame (~22 ms in the author's city, 2026-10-31)? For a
    /// few seconds, every per-frame Unity message of every MonoBehaviour outside Unity and .NET --
    /// the game's, its UI framework's and every mod's Update, LateUpdate, FixedUpdate and OnGUI, and
    /// FPS Booster's renamed FpsBoosterUpdate / FpsBoosterLateUpdate -- gets a Harmony prefix and
    /// finalizer that time it; then they are all taken off again and the result is logged
    /// ("scripts: ..."): each assembly's own time a frame and the methods that take most.
    /// </summary>
    /// <remarks>
    /// SELF time, not inclusive: a method that calls another timed one (base.Update(), FPS Booster
    /// calling the game's renamed Updates) is charged only for its own part. A finalizer, not a
    /// postfix, so a method that throws still closes its timer. Main thread only (other threads are
    /// not timed). Patching some thousand methods freezes the game for a few seconds, at the start and
    /// at the end; the timers themselves cost a little in every call (the calls a frame are logged,
    /// so their share can be judged).
    /// </remarks>
    public static class ScriptProbe
    {
        private const string HarmonyId = "reallight.performance.scripts";
        public const float MeasureSeconds = 8f;
        private const int MaxDepth = 64;
        private const int TopMethods = 25;

        private static readonly HashSet<string> MessageNames = new HashSet<string>
        {
            "Update", "LateUpdate", "FixedUpdate", "OnGUI", "FpsBoosterUpdate", "FpsBoosterLateUpdate",
        };

        private sealed class Timed
        {
            public string Assembly;
            public string Name;
            public long SelfTicks, Calls;
        }

        private static readonly Dictionary<IntPtr, Timed> ByMethod = new Dictionary<IntPtr, Timed>();
        private static readonly List<MethodBase> Patched = new List<MethodBase>();
        private static readonly long[] Start = new long[MaxDepth];
        private static readonly long[] Child = new long[MaxDepth];
        private static int _depth;
        private static int _mainThread = -1;
        private static bool _timing;

        public static bool Running { get; private set; }
        private static float _startedAt;
        private static int _frames;
        private static double _sumFrameMs;

        /// <summary>The last run's result, a few lines for the panel.</summary>
        public static readonly List<string> Summary = new List<string>();

        public static float Progress
        {
            get { return Running ? Mathf.Clamp01((Time.realtimeSinceStartup - _startedAt) / MeasureSeconds) : 0f; }
        }

        // ---------------------------------------------------------------- start / stop

        public static void Begin()
        {
            if (Running)
                return;

            _mainThread = Thread.CurrentThread.ManagedThreadId;
            var watch = Stopwatch.StartNew();
            int failed = 0;
            ByMethod.Clear();
            Patched.Clear();

            var harmony = new Harmony(HarmonyId);
            var prefix = new HarmonyMethod(typeof(ScriptProbe).GetMethod("Prefix", BindingFlags.Public | BindingFlags.Static)) { priority = Priority.First };
            var finalizer = new HarmonyMethod(typeof(ScriptProbe).GetMethod("Finalizer", BindingFlags.Public | BindingFlags.Static)) { priority = Priority.Last };
            string lastError = null;

            foreach (MethodInfo m in Targets())
            {
                try
                {
                    ByMethod[m.MethodHandle.Value] = new Timed { Assembly = Owner(m.DeclaringType.Assembly), Name = m.DeclaringType.FullName + "." + m.Name };
                    harmony.Patch(m, prefix: prefix, finalizer: finalizer);
                    Patched.Add(m);
                }
                catch (Exception e)
                {
                    failed++;
                    lastError = m.DeclaringType.FullName + "." + m.Name + ": " + e.Message;
                }
            }

            Running = true;
            _timing = true;
            _depth = 0;
            _frames = 0;
            _sumFrameMs = 0;
            _startedAt = Time.realtimeSinceStartup;
            FrameRecorder.FrameDone += OnFrame;
            Log.Msg("scripts: timing " + Patched.Count + " per-frame methods (" + failed + " could not be patched" + (lastError != null ? ", e.g. " + lastError : "") +
                    "), patched in " + watch.ElapsedMilliseconds + " ms; measuring " + MeasureSeconds.ToString("F0") + " s");
        }

        /// <summary>Takes every timer off. Safe to call any time (the controller's end calls it).</summary>
        public static void Stop(string why)
        {
            if (!Running)
                return;

            _timing = false;
            Running = false;
            FrameRecorder.FrameDone -= OnFrame;
            var watch = Stopwatch.StartNew();
            try
            {
                new Harmony(HarmonyId).UnpatchAll(HarmonyId);
            }
            catch (Exception e)
            {
                Log.Error("scripts: the timers could not all be taken off.", e);
            }

            Log.Msg("scripts: timers taken off in " + watch.ElapsedMilliseconds + " ms" + (why != null ? " (" + why + ")" : ""));
            Patched.Clear();
        }

        private static void OnFrame(double frameMs, double renderMs, double cameraMs)
        {
            if (!Running)
                return;

            _depth = 0;
            _frames++;
            _sumFrameMs += frameMs;
            if (Time.realtimeSinceStartup - _startedAt < MeasureSeconds)
                return;

            _timing = false;
            try
            {
                Report();
            }
            catch (Exception e)
            {
                Log.Error("scripts: the report failed.", e);
            }

            Stop(null);
        }

        // ---------------------------------------------------------------- what is timed

        /// <summary>Every per-frame Unity message declared on a MonoBehaviour outside Unity, .NET, Harmony and Light and Shade.</summary>
        private static IEnumerable<MethodInfo> Targets()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            Assembly ours = typeof(ScriptProbe).Assembly;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (a == ours || Skip(a.GetName().Name))
                    continue;

                Type[] types;
                try
                {
                    types = a.GetTypes();
                }
                catch (ReflectionTypeLoadException e)
                {
                    types = e.Types;
                }
                catch (Exception)
                {
                    continue;
                }

                foreach (Type t in types)
                {
                    if (t == null || t.ContainsGenericParameters || !typeof(MonoBehaviour).IsAssignableFrom(t))
                        continue;

                    MethodInfo[] methods;
                    try
                    {
                        methods = t.GetMethods(flags);
                    }
                    catch (Exception)
                    {
                        continue;
                    }

                    foreach (MethodInfo m in methods)
                    {
                        if (!MessageNames.Contains(m.Name) || m.IsAbstract || m.ContainsGenericParameters || m.GetParameters().Length != 0)
                            continue;
                        MethodBody body;
                        try
                        {
                            body = m.GetMethodBody();
                        }
                        catch (Exception)
                        {
                            continue;
                        }

                        if (body != null)
                            yield return m;
                    }
                }
            }
        }

        private static bool Skip(string name)
        {
            return name.StartsWith("UnityEngine", StringComparison.Ordinal) || name.StartsWith("Unity.", StringComparison.Ordinal) ||
                   name == "mscorlib" || name.StartsWith("System", StringComparison.Ordinal) || name.StartsWith("Mono.", StringComparison.Ordinal) ||
                   name.StartsWith("Boo.", StringComparison.Ordinal) || name.StartsWith("UnityScript", StringComparison.Ordinal) ||
                   name.IndexOf("Harmony", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string Owner(Assembly a)
        {
            string name = a.GetName().Name;
            if (name == "Assembly-CSharp")
                return "the game (Assembly-CSharp)";
            if (name == "ColossalManaged")
                return "the game's UI framework (ColossalManaged)";
            return name;
        }

        // ---------------------------------------------------------------- the timers

        public static void Prefix()
        {
            if (!_timing || Thread.CurrentThread.ManagedThreadId != _mainThread)
                return;
            int d = _depth++;
            if (d >= MaxDepth)
                return;
            Child[d] = 0;
            Start[d] = Stopwatch.GetTimestamp();
        }

        public static void Finalizer(MethodBase __originalMethod)
        {
            if (!_timing || Thread.CurrentThread.ManagedThreadId != _mainThread)
                return;
            long now = Stopwatch.GetTimestamp();
            int d = --_depth;
            if (d < 0)
            {
                _depth = 0;
                return;
            }

            if (d >= MaxDepth)
                return;

            long elapsed = now - Start[d];
            if (d > 0)
                Child[d - 1] += elapsed;

            Timed t;
            if (__originalMethod != null && ByMethod.TryGetValue(__originalMethod.MethodHandle.Value, out t))
            {
                t.SelfTicks += elapsed - Child[d];
                t.Calls++;
            }
        }

        // ---------------------------------------------------------------- the result

        private static void Report()
        {
            if (_frames == 0)
                return;

            double msPerTick = 1000.0 / Stopwatch.Frequency;
            double n = _frames;
            var byAssembly = new Dictionary<string, double>();
            var all = new List<Timed>();
            long calls = 0;
            double total = 0;
            foreach (Timed t in ByMethod.Values)
            {
                if (t.Calls == 0)
                    continue;
                double ms = t.SelfTicks * msPerTick / n;
                double sum;
                byAssembly.TryGetValue(t.Assembly, out sum);
                byAssembly[t.Assembly] = sum + ms;
                all.Add(t);
                calls += t.Calls;
                total += ms;
            }

            var assemblies = new List<KeyValuePair<string, double>>(byAssembly);
            assemblies.Sort((a, b) => b.Value.CompareTo(a.Value));
            all.Sort((a, b) => b.SelfTicks.CompareTo(a.SelfTicks));

            Snapshot s = FrameRecorder.Latest;
            Log.Msg("scripts: " + _frames + " frames (" + (_sumFrameMs / n).ToString("F1") + " ms each): the timed methods take " + total.ToString("F1") +
                    " ms a frame in " + (calls / n).ToString("F0") + " calls" + (s != null ? " (the panel's scripts + wait: " + (s.ScriptsMs + s.WaitMs).ToString("F1") + " ms)" : ""));

            var sb = new System.Text.StringBuilder("scripts: by assembly (own time a frame):");
            Summary.Clear();
            Summary.Add("Timed: " + total.ToString("F1") + " ms a frame in " + (calls / n).ToString("F0") + " calls");
            for (int i = 0; i < assemblies.Count; i++)
            {
                if (assemblies[i].Value < 0.05)
                    break;
                sb.Append(i == 0 ? " " : " | ").Append(assemblies[i].Key).Append(' ').Append(assemblies[i].Value.ToString("F2"));
                if (Summary.Count < 8)
                    Summary.Add(assemblies[i].Key + ": " + assemblies[i].Value.ToString("F1") + " ms");
            }

            Log.Msg(sb.ToString());

            sb = new System.Text.StringBuilder("scripts: top methods (own ms a frame, calls a frame):");
            for (int i = 0; i < all.Count && i < TopMethods; i++)
            {
                Timed t = all[i];
                sb.Append(i == 0 ? " " : " | ").Append(t.Name).Append(" [").Append(t.Assembly).Append("] ")
                  .Append((t.SelfTicks * msPerTick / n).ToString("F2")).Append(" (").Append((t.Calls / n).ToString("F0")).Append(')');
            }

            Log.Msg(sb.ToString());
        }
    }
}
