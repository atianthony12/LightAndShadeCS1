using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace RealLight.Performance
{
    /// <summary>
    /// Where the main thread (and the simulation thread) IS during a hitch: a sampling profiler. A background thread
    /// ("RealLight sampler", above normal) reads each target thread's context every <see cref="PeriodMs"/> ms WITHOUT
    /// suspending it (see <see cref="Sample"/> for why) and copies the top <see cref="StackBytes"/> bytes of its stack. When the
    /// stutter probe reports a hitch (<see cref="Hitch"/>), the samples inside that frame are named AFTER the threads
    /// run again: the leaf by module (+ the nearest export for system DLLs: ntdll's NtWaitForSingleObject = a wait),
    /// or by Mono's JIT table for managed code; the callers by scanning the copied stack for return addresses
    /// (HEURISTIC: a stale value can show up as a caller; read the counts, not one sample). Every 10 s a baseline
    /// line says where the main thread's time goes in ordinary frames.
    ///
    /// SAFETY: no thread is ever suspended, so the sampler cannot hold a lock-owner or a collector still. The sampling
    /// path (a context read, one memcpy into preallocated arrays, clock reads) is warmed on a dummy thread first. Unity's
    /// own native code is named "Cities.exe+0xSTART": the offsets resolve offline with Unity's symbol file
    /// (player_win_x64.pdb, logged once).
    /// Written in C# 4 with no game types: tools\test-stack-sampler.ps1 soaks this very file in the Unity 5.6 editor.
    /// </summary>
    public static class StackSampler
    {
        public const double PeriodMs = 4.0;
        public const int StackBytes = 4096;
        private const int RingSize = 1024; // ~4 s at 250 Hz
        private const int MaxCallers = 8;
        private const double BaselineSeconds = 10.0;

        /// <summary>The wait between ticks (ms); the editor soak's adversarial run sets 0 (no wait).</summary>
        public static double Period = PeriodMs;

        /// <summary>Where the lines go (the stutter probe's queue in the game, Debug.Log in the editor soak).</summary>
        public static Action<string> Output;

        internal static volatile uint OwnThreadId;

        private static Thread _thread;
        private static volatile bool _stop;
        private static volatile uint _mainId, _simId;

        public static bool Running
        {
            get { return _thread != null; }
        }

        public static int Samples
        {
            get { return _main != null ? _main.Written : 0; }
        }

        // ---------------------------------------------------------------- one sampled thread

        private sealed class Target
        {
            public string Name;
            public uint Id;
            public IntPtr Handle;
            public long StackBase, StackLimit;
            public IntPtr Teb;
            public readonly long[] Time = new long[RingSize];
            public readonly long[] Rip = new long[RingSize];
            public readonly long[] Rsp = new long[RingSize];
            public readonly int[] Length = new int[RingSize];
            public readonly long[] Read = new long[RingSize]; // each sample's GetThreadContext time, ticks
            public long LongestBase; // the longest read since the last baseline line
            public readonly byte[] Stack = new byte[RingSize * StackBytes];
            public int Written;
            public int Failed;
            public long HeldTicks; // time inside GetThreadContext (the APC round trip that interrupts the target)
        }

        private static Target _main, _sim;

        // The baseline: every main-thread sample's leaf, accumulated as it is taken (sampler thread only).
        private static readonly Dictionary<string, int> BaseGroups = new Dictionary<string, int>();
        private static readonly Dictionary<string, int> BaseLeaves = new Dictionary<string, int>();
        private static int _baseCount;
        private static IntPtr _contextMemory, _context;

        // ---------------------------------------------------------------- start / stop (any thread)

        /// <summary>Starts sampling the thread with this id (the game's main thread).</summary>
        public static void Start(uint mainThreadId)
        {
            Stop();
            _mainId = mainThreadId;
            _simId = 0;
            _stop = false;
            lock (HitchSync)
                Hitches.Clear();
            _thread = new Thread(Run) { IsBackground = true, Name = "RealLight sampler", Priority = ThreadPriority.AboveNormal };
            _thread.Start();
        }

        /// <summary>The simulation thread, once it is known: sampled every other tick.</summary>
        public static void SetSimulationThread(uint id)
        {
            _simId = id;
        }

        public static void Stop()
        {
            _stop = true;
            Thread t = _thread;
            _thread = null;
            if (t != null && t.IsAlive && t != Thread.CurrentThread)
                t.Join(2000);
        }

        private struct HitchWindow
        {
            public int Number;
            public long Start, End;
            public double Ms;
        }

        private static readonly object HitchSync = new object();
        private static readonly List<HitchWindow> Hitches = new List<HitchWindow>();

        /// <summary>The stutter probe found a hitch (main thread): name the samples between these Stopwatch ticks.</summary>
        public static void Hitch(int number, long start, long end, double ms)
        {
            if (_thread == null)
                return;
            lock (HitchSync)
            {
                if (Hitches.Count < 16)
                    Hitches.Add(new HitchWindow { Number = number, Start = start, End = end, Ms = ms });
            }
        }

        private static void Say(string line)
        {
            Action<string> output = Output;
            if (output != null)
                output(line);
        }

        // ---------------------------------------------------------------- the sampling thread

        private static void Run()
        {
            Target main = null, sim = null;
            IntPtr timer = IntPtr.Zero;
            try
            {
                OwnThreadId = GetCurrentThreadId();
                _contextMemory = Marshal.AllocHGlobal(ContextSize + 16);
                _context = new IntPtr((_contextMemory.ToInt64() + 15) & ~15L);
                timer = StutterNative.MakeTimer();
                _modules = StutterNative.Modules();
                BaseGroups.Clear();
                BaseLeaves.Clear();
                _baseCount = 0;
                _jit = new Dictionary<long, string>();
                _exports = new Dictionary<string, Export[]>();

                if (!WarmUp())
                {
                    Say("stutter stacks: the sampler's warm-up failed; nothing sampled");
                    return;
                }

                main = Open("main", _mainId);
                if (main == null)
                {
                    Say("stutter stacks: the main thread (#" + _mainId + ") could not be opened (error " + Marshal.GetLastWin32Error() + "); nothing sampled");
                    return;
                }

                _main = main;
                Say("stutter stacks: sampler ON, every " + F(PeriodMs, 0) + " ms, " + StackBytes + " stack bytes a sample; " + PdbLine() +
                    "; mono's JIT table " + (MonoOk() ? "readable" : "NOT readable (managed code shows as 'JIT ?')"));

                long baselineStart = Stopwatch.GetTimestamp();
                int tick = 0;
                while (!_stop)
                {
                    if (Period > 0)
                        StutterNative.Wait(timer, Period);
                    int written = main.Written;
                    Sample(main);
                    if (main.Written > written)
                    {
                        long leaf = main.Rip[written % RingSize];
                        Add(BaseGroups, Group(leaf));
                        Add(BaseLeaves, Symbolise(leaf));
                        _baseCount++;
                    }
                    if (_simId != 0 && (sim == null || sim.Id != _simId))
                    {
                        Close(sim);
                        sim = Open("simulation", _simId);
                        _sim = sim;
                    }

                    if (sim != null && (tick & 1) == 0)
                        Sample(sim);
                    tick++;

                    Report(main, sim);

                    long now = Stopwatch.GetTimestamp();
                    if ((now - baselineStart) / (double)Stopwatch.Frequency >= BaselineSeconds)
                    {
                        Say(Baseline(main, (now - baselineStart) / (double)Stopwatch.Frequency));
                        baselineStart = now;
                        _modules = StutterNative.Modules(); // a DLL loaded since
                        _exports.Clear();
                    }
                }
            }
            catch (Exception e)
            {
                Say("stutter stacks: the sampler stopped: " + e.GetType().Name + ": " + e.Message);
            }
            finally
            {
                Close(main);
                Close(sim);
                _main = _sim = null;
                StutterNative.Close(timer);
                if (_contextMemory != IntPtr.Zero)
                    Marshal.FreeHGlobal(_contextMemory);
                _contextMemory = _context = IntPtr.Zero;
                Say("stutter stacks: sampler OFF" + (main != null && main.Written > 0 ? " (the main thread held " + F(main.HeldTicks * 1e6 / Stopwatch.Frequency / main.Written, 1) +
                    " us a sample in the context read, " + main.Written + " samples)" : ""));
            }
        }

        private static Target Open(string name, uint id)
        {
            IntPtr h = OpenThread(0x0008 | 0x0040, false, id);
            if (h == IntPtr.Zero)
                return null;
            var t = new Target { Name = name, Id = id, Handle = h };
            t.Teb = StackBounds(h, out t.StackBase, out t.StackLimit);
            return t;
        }

        private static void Close(Target t)
        {
            if (t != null && t.Handle != IntPtr.Zero)
            {
                CloseHandle(t.Handle);
                t.Handle = IntPtr.Zero;
            }
        }

        /// <summary>The thread's stack range from its TEB (NT_TIB: StackBase at +8, StackLimit at +16).</summary>
        private static IntPtr StackBounds(IntPtr thread, out long stackBase, out long stackLimit)
        {
            stackBase = stackLimit = 0;
            IntPtr info = Marshal.AllocHGlobal(48);
            try
            {
                int ret;
                if (NtQueryInformationThread(thread, 0, info, 48, out ret) != 0)
                    return IntPtr.Zero;
                IntPtr teb = Marshal.ReadIntPtr(info, 8);
                if (teb == IntPtr.Zero)
                    return IntPtr.Zero;
                stackBase = Marshal.ReadInt64(teb, 8);
                stackLimit = Marshal.ReadInt64(teb, 16);
                return teb;
            }
            finally
            {
                Marshal.FreeHGlobal(info);
            }
        }

        // x64 CONTEXT: 1232 bytes, 16-byte aligned; ContextFlags at 0x30, Rsp 0x98, Rip 0xF8.
        private const int ContextSize = 1232;
        private const int ContextFlagsOffset = 0x30;
        private const int RspOffset = 0x98;
        private const int RipOffset = 0xF8;
        private const int ContextControl = 0x100001;

        /// <summary>
        /// One sample, WITHOUT suspending the thread. GetThreadContext on a running thread is served by a kernel APC the
        /// target runs itself: RIP and RSP come back as one consistent snapshot of where it was. The stack is then
        /// copied while the thread runs on, so the callers can be torn; the scan is heuristic anyway.
        /// Why no SuspendThread (2026-12-03): the sampler is a Mono thread, so a collection started by the thread it is
        /// suspending suspends the sampler in turn; each holds the other and the game freezes. The editor soak's
        /// adversarial run (tools\test-stack-sampler.ps1 -Adversarial) hung that way within 60 s with SuspendThread.
        /// Without a suspend there is no cycle: the target never waits on the sampler. The same adversarial run with this
        /// read: 120 s, 58 000 collections, 2.6 million samples, no hang (12 us a read).
        /// </summary>
        private static void Sample(Target t)
        {
            if (t.Handle == IntPtr.Zero)
                return;
            int slot = t.Written % RingSize;
            long time = Stopwatch.GetTimestamp();
            Marshal.WriteInt32(_context, ContextFlagsOffset, ContextControl);
            if (!GetThreadContext(t.Handle, _context))
            {
                t.Failed++;
                return;
            }

            // A read returns once the target takes the kernel's APC: a thread that is ready but not given a core (or
            // held in a kernel section) makes ONE LONG READ. The longest per hitch and per baseline is printed for that.
            long read = Stopwatch.GetTimestamp() - time;
            t.HeldTicks += read;
            if (read > t.LongestBase)
                t.LongestBase = read;
            long rip = Marshal.ReadInt64(_context, RipOffset);
            long rsp = Marshal.ReadInt64(_context, RspOffset);
            if (rip == 0)
            {
                t.Failed++;
                return;
            }

            // The stack between RSP and the base stays committed (a stack only grows), so the copy reads valid memory.
            long limit = t.Teb != IntPtr.Zero ? Marshal.ReadInt64(t.Teb, 16) : t.StackLimit;
            int length = 0;
            if (rsp >= limit && rsp < t.StackBase)
            {
                long room = t.StackBase - rsp;
                length = room < StackBytes ? (int)room : StackBytes;
                Marshal.Copy(new IntPtr(rsp), t.Stack, slot * StackBytes, length);
            }

            t.Read[slot] = read;
            t.Time[slot] = time;
            t.Rip[slot] = rip;
            t.Rsp[slot] = rsp;
            t.Length[slot] = length;
            t.Written++;
        }

        /// <summary>Every call on the sampling path, once, against a dummy thread of our own: JIT and P/Invoke binding done before the first real sample.</summary>
        private static bool WarmUp()
        {
            var ready = new ManualResetEvent(false);
            var done = new ManualResetEvent(false);
            uint id = 0;
            var dummy = new Thread(() =>
            {
                id = GetCurrentThreadId();
                ready.Set();
                done.WaitOne();
            }) { IsBackground = true, Name = "RealLight sampler warm-up" };
            dummy.Start();
            ready.WaitOne();
            try
            {
                Target t = Open("warm-up", id);
                if (t == null)
                    return false;
                Sample(t);
                Sample(t);
                Close(t);
                Symbolise(t.Rip[0]);
                return t.Written > 0;
            }
            finally
            {
                done.Set();
                dummy.Join(1000);
            }
        }

        // ---------------------------------------------------------------- naming (threads running again)

        private static List<StutterNative.Module> _modules;
        private static Dictionary<long, string> _jit;
        private static Dictionary<string, Export[]> _exports;
        private static IntPtr _domain;
        private static int _monoState; // 0 untried, 1 ok, -1 not available

        private static bool MonoOk()
        {
            if (_monoState == 0)
            {
                try
                {
                    _domain = mono_domain_get();
                    _monoState = _domain != IntPtr.Zero ? 1 : -1;
                }
                catch (Exception)
                {
                    _monoState = -1;
                }
            }

            return _monoState == 1;
        }

        /// <summary>A managed method's name at this address, or null when it is not JIT code.</summary>
        private static string Managed(long address)
        {
            if (!MonoOk())
                return null;
            IntPtr ji = mono_jit_info_table_find(_domain, new IntPtr(address));
            if (ji == IntPtr.Zero)
                return null;
            long start = mono_jit_info_get_code_start(ji).ToInt64();
            string name;
            if (_jit.TryGetValue(start, out name))
                return name;
            IntPtr method = mono_jit_info_get_method(ji);
            name = "?";
            if (method != IntPtr.Zero)
            {
                IntPtr text = mono_method_full_name(method, 0);
                if (text != IntPtr.Zero)
                {
                    name = Marshal.PtrToStringAnsi(text);
                    g_free(text);
                }
            }

            name = Shorten(name);
            _jit[start] = name;
            return name;
        }

        private static string Shorten(string name)
        {
            // "Namespace.Type:Method" -> "Type.Method" (the namespace is long and rarely needed).
            int colon = name.IndexOf(':');
            if (colon < 0)
                return name;
            string type = name.Substring(0, colon);
            int dot = type.LastIndexOf('.');
            return (dot >= 0 ? type.Substring(dot + 1) : type) + "." + name.Substring(colon + 1);
        }

        /// <summary>
        /// A native address: "module+0xSTART" by its function's start (the unwind table: what a symbol file names), or
        /// "module!Export" when an export starts exactly there; a leaf function without unwind data (ntdll's system-call
        /// stubs) takes the export just below it, within 0x100 bytes.
        /// </summary>
        private static string Native(long address, StutterNative.Module m)
        {
            long rva = address - m.Base;
            Export[] exports = ExportsOf(m);
            long image;
            IntPtr entry = RtlLookupFunctionEntry(address, out image, IntPtr.Zero);
            if (entry != IntPtr.Zero && image == m.Base)
            {
                long start = (uint)Marshal.ReadInt32(entry);
                int exact = Below(exports, start);
                if (exact >= 0 && exports[exact].Rva == start)
                    return m.Name + "!" + exports[exact].Name;
                return m.Name + "+0x" + start.ToString("X");
            }

            int below = Below(exports, rva);
            if (below >= 0 && rva - exports[below].Rva < 0x100)
                return m.Name + "!" + exports[below].Name;
            return m.Name + "+0x" + rva.ToString("X");
        }

        /// <summary>The last export at or below this RVA, or -1.</summary>
        private static int Below(Export[] exports, long rva)
        {
            int lo = 0, hi = exports.Length - 1, best = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (exports[mid].Rva <= rva)
                {
                    best = mid;
                    lo = mid + 1;
                }
                else
                    hi = mid - 1;
            }

            return best;
        }

        /// <summary>The leaf: managed by name, native by module and function, or "?".</summary>
        private static string Symbolise(long address)
        {
            StutterNative.Module m = StutterNative.ModuleAt(_modules, address);
            if (m != null)
                return Native(address, m);
            string managed = Managed(address);
            return managed ?? "0x" + address.ToString("X");
        }

        /// <summary>The leaf's group: the module's name, or "JIT" for managed code.</summary>
        private static string Group(long address)
        {
            StutterNative.Module m = StutterNative.ModuleAt(_modules, address);
            if (m != null)
                return m.Name;
            return Managed(address) != null ? "managed (JIT)" : "?";
        }

        /// <summary>The leaf and up to <see cref="MaxCallers"/> callers found in the copied stack (heuristic).</summary>
        private static string Chain(Target t, int slot)
        {
            var sb = new StringBuilder(256);
            string leaf = Symbolise(t.Rip[slot]);
            sb.Append(leaf);
            string last = leaf;
            int found = 0;
            int offset = slot * StackBytes;
            long low = t.Rsp[slot], high = t.Rsp[slot] + t.Length[slot];
            for (int i = 0; i + 8 <= t.Length[slot] && found < MaxCallers; i += 8)
            {
                long v = BitConverter.ToInt64(t.Stack, offset + i);
                if (v < 0x10000 || v > 0x7FFFFFFFFFFFL || (v >= low && v < high))
                    continue;
                string name = null;
                StutterNative.Module m = StutterNative.ModuleAt(_modules, v);
                if (m != null)
                {
                    long image;
                    if (RtlLookupFunctionEntry(v, out image, IntPtr.Zero) != IntPtr.Zero)
                        name = Native(v, m);
                }
                else
                {
                    name = Managed(v);
                }

                if (name == null || name == last)
                    continue;
                sb.Append(" < ").Append(name);
                last = name;
                found++;
            }

            return sb.ToString();
        }

        // ---------------------------------------------------------------- reports

        private static void Report(Target main, Target sim)
        {
            HitchWindow[] windows;
            lock (HitchSync)
            {
                if (Hitches.Count == 0)
                    return;
                windows = Hitches.ToArray();
                Hitches.Clear();
            }

            foreach (HitchWindow w in windows)
            {
                var sb = new StringBuilder(2048);
                sb.Append("stutter stacks #").Append(w.Number).Append(" (").Append(F(w.Ms, 0)).Append(" ms): ");
                Describe(sb, main, w.Start, w.End, 6, true);
                if (sim != null)
                {
                    sb.Append(" || simulation thread: ");
                    Describe(sb, sim, w.Start, w.End, 3, false);
                }

                Say(sb.ToString());
            }
        }

        /// <summary>The samples of a thread between two times: leaf groups, then the commonest chains.</summary>
        private static void Describe(StringBuilder sb, Target t, long start, long end, int chains, bool groups)
        {
            var groupCount = new Dictionary<string, int>();
            var chainCount = new Dictionary<string, int>();
            int n = 0;
            long longest = 0;
            int first = Math.Max(0, t.Written - RingSize);
            bool cut = t.Written > RingSize && t.Time[first % RingSize] > start;
            for (int k = first; k < t.Written; k++)
            {
                int slot = k % RingSize;
                if (t.Time[slot] < start || t.Time[slot] > end)
                    continue;

                n++;
                if (t.Read[slot] > longest)
                    longest = t.Read[slot];
                if (groups)
                    Add(groupCount, Group(t.Rip[slot]));
                Add(chainCount, Chain(t, slot));
            }

            sb.Append(n).Append(" samples").Append(cut ? " (the hitch started before the ring: its start is missing)" : "");
            if (n > 0)
                sb.Append(", longest read ").Append(Micro(longest));
            if (n == 0)
                return;
            if (groups)
            {
                sb.Append("; leaf: ");
                AppendTop(sb, groupCount, n, 6, ", ");
            }

            sb.Append("; top stacks (leaf < callers, heuristic): ");
            AppendTop(sb, chainCount, n, chains, " | ");
        }

        /// <summary>
        /// A read's time in us, or in ms past 1 ms: then the thread most likely could not run (no core, or held in the kernel;
        /// a held sampler reads long too: compare with the hitch's CPU share and the machine line). Few
        /// samples in a hitch window mean the same, not that the sampler failed.
        /// </summary>
        private static string Micro(long ticks)
        {
            double us = ticks * 1e6 / Stopwatch.Frequency;
            return us >= 1000 ? F(us / 1000, 1) + " ms (LONG: the thread could not take the read: no core, or in the kernel; or the sampler itself was held)" : F(us, 0) + " us";
        }

        private static string Baseline(Target main, double seconds)
        {
            int n = _baseCount;
            var sb = new StringBuilder(1024);
            sb.Append("stutter stacks baseline (main thread, all frames, last ").Append(F(seconds, 0)).Append(" s, ")
              .Append(n).Append(" samples").Append(main.Failed > 0 ? ", " + main.Failed + " failed so far" : "")
              .Append(main.Written > 0 ? ", held " + F(main.HeldTicks * 1e6 / Stopwatch.Frequency / main.Written, 1) + " us a sample, longest read " + Micro(main.LongestBase) : "")
              .Append("): ");
            main.LongestBase = 0;
            if (n == 0)
                sb.Append("none");
            else
            {
                AppendTop(sb, BaseGroups, n, 6, ", ");
                sb.Append(" | top leaves: ");
                AppendTop(sb, BaseLeaves, n, 8, ", ");
            }

            BaseGroups.Clear();
            BaseLeaves.Clear();
            _baseCount = 0;
            return sb.ToString();
        }

        private static void Add(Dictionary<string, int> d, string key)
        {
            int v;
            d.TryGetValue(key, out v);
            d[key] = v + 1;
        }

        private static void AppendTop(StringBuilder sb, Dictionary<string, int> d, int n, int most, string separator)
        {
            var list = new List<KeyValuePair<string, int>>(d);
            list.Sort((a, b) => b.Value.CompareTo(a.Value));
            for (int i = 0; i < list.Count && i < most; i++)
                sb.Append(i == 0 ? "" : separator).Append(F(list[i].Value * 100.0 / n, 0)).Append("% ").Append(list[i].Key);
        }

        private static string F(double v, int decimals)
        {
            return v.ToString("F" + decimals, CultureInfo.InvariantCulture);
        }

        // ---------------------------------------------------------------- exports and the game's symbol file

        private struct Export
        {
            public long Rva;
            public string Name;
        }

        /// <summary>A module's exports sorted by address, read from its mapped image (cached per module).</summary>
        private static Export[] ExportsOf(StutterNative.Module m)
        {
            Export[] list;
            if (_exports.TryGetValue(m.Name, out list))
                return list;
            var found = new List<Export>();
            try
            {
                IntPtr b = new IntPtr(m.Base);
                int pe = Marshal.ReadInt32(b, 0x3C);
                int optional = pe + 24;
                int dirRva = Marshal.ReadInt32(b, optional + 112);
                if (dirRva != 0)
                {
                    int count = Marshal.ReadInt32(b, dirRva + 24);
                    int functions = Marshal.ReadInt32(b, dirRva + 28);
                    int names = Marshal.ReadInt32(b, dirRva + 32);
                    int ordinals = Marshal.ReadInt32(b, dirRva + 36);
                    for (int i = 0; i < count && i < 20000; i++)
                    {
                        int nameRva = Marshal.ReadInt32(b, names + i * 4);
                        int ordinal = (ushort)Marshal.ReadInt16(b, ordinals + i * 2);
                        int rva = Marshal.ReadInt32(b, functions + ordinal * 4);
                        found.Add(new Export { Rva = rva, Name = Marshal.PtrToStringAnsi(new IntPtr(m.Base + nameRva)) });
                    }
                }
            }
            catch (Exception)
            {
                found.Clear();
            }

            found.Sort((x, y) => x.Rva.CompareTo(y.Rva));
            list = found.ToArray();
            _exports[m.Name] = list;
            return list;
        }

        /// <summary>The main module's CodeView record: the PDB that names its "+0xRVA" offsets (Unity's symbol server).</summary>
        private static string PdbLine()
        {
            try
            {
                StutterNative.Module exe = null;
                IntPtr main = GetModuleHandleW(null);
                foreach (StutterNative.Module m in _modules)
                    if (m.Base == main.ToInt64())
                        exe = m;
                if (exe == null)
                    return "the main module not found";
                IntPtr b = new IntPtr(exe.Base);
                int optional = Marshal.ReadInt32(b, 0x3C) + 24;
                int debugRva = Marshal.ReadInt32(b, optional + 112 + 6 * 8);
                int debugSize = Marshal.ReadInt32(b, optional + 112 + 6 * 8 + 4);
                for (int i = 0; i < debugSize / 28; i++)
                {
                    int entry = debugRva + i * 28;
                    if (Marshal.ReadInt32(b, entry + 12) != 2)
                        continue;
                    int record = Marshal.ReadInt32(b, entry + 20);
                    var guid = new byte[16];
                    Marshal.Copy(new IntPtr(exe.Base + record + 4), guid, 0, 16);
                    int age = Marshal.ReadInt32(b, record + 20);
                    string pdb = Marshal.PtrToStringAnsi(new IntPtr(exe.Base + record + 24));
                    return exe.Name + " symbols: " + System.IO.Path.GetFileName(pdb) + " " + new Guid(guid).ToString("N").ToUpperInvariant() + age;
                }

                return exe.Name + " has no symbol record";
            }
            catch (Exception e)
            {
                return "symbol record not read (" + e.Message + ")";
            }
        }

        // ---------------------------------------------------------------- imports

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenThread(uint access, bool inherit, uint id);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetThreadContext(IntPtr thread, IntPtr context);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandleW(string name);

        [DllImport("kernel32.dll")]
        private static extern IntPtr RtlLookupFunctionEntry(long pc, out long imageBase, IntPtr history);

        [DllImport("ntdll.dll")]
        private static extern int NtQueryInformationThread(IntPtr thread, int informationClass, IntPtr information, int length, out int returned);

        [DllImport("mono.dll")]
        private static extern IntPtr mono_domain_get();

        [DllImport("mono.dll")]
        private static extern IntPtr mono_jit_info_table_find(IntPtr domain, IntPtr address);

        [DllImport("mono.dll")]
        private static extern IntPtr mono_jit_info_get_method(IntPtr ji);

        [DllImport("mono.dll")]
        private static extern IntPtr mono_jit_info_get_code_start(IntPtr ji);

        [DllImport("mono.dll")]
        private static extern IntPtr mono_method_full_name(IntPtr method, int signature);

        [DllImport("mono.dll")]
        private static extern void g_free(IntPtr memory);
    }
}
