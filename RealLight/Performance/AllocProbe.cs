using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace RealLight.Performance
{
    /// <summary>
    /// WHO allocates the managed memory that makes the game collect (2026-12-06): every allocation the runtime reports, by
    /// its type and its thread, and a sample of the code that made it. Lines "alloc:" every <see cref="ReportSeconds"/> s.
    ///
    /// HOW: Mono's own profiler interface (mono_profiler_install_allocation, exported by the game's mono.dll) calls
    /// <see cref="OnAlloc"/> after each allocation. Two facts about Unity 5.6's Mono (Mono 2.6), both proven by
    /// tools\test-alloc-hook.ps1 in a player running the game's mono.dll:
    ///  - every allocator that reports tests a global flag first (profile_allocs, a dword in mono.dll's data); each time the
    ///    JIT picks an allocator while no profiler wants allocations, Mono ANDs the flag to 0 (mono_class_get_allocation_ftype).
    ///    In a player nobody wants them at start, so the flag is 0 long before a mod loads: the hook alone stays silent.
    ///    <see cref="Arm"/> finds the flag by a signature (each exported allocator compares one dword and then calls one
    ///    function: the same pair in at least 4 of them, the dword now 0 or 1) and sets it to 1, AFTER turning the
    ///    allocation events on (with them on, the AND keeps it 1). No signature, no write: the probe says so and stays off.
    ///  - code the JIT compiled BEFORE arming kept Mono's fast object allocator, which never reports. Arrays and
    ///    strings (made by the runtime's helpers) report anyway; plain objects AND BOXES from that code do not (proven in
    ///    the player). So arm as early as possible (the mod's start, before a city loads) and read the "seen" share each
    ///    report gives against the heap's growth.
    ///    Cost while counting: ~55-80 ns an allocation (a million objects ~28 -> ~85-108 ms in the player, gate included).
    ///
    /// The callback is managed code run on the allocating thread: it never allocates (fixed tables, Interlocked, P/Invoke
    /// of blittable arguments), or it would call itself. Once every <see cref="SampleBytes"/> bytes (byte-weighted
    /// sampling) it walks the managed stack (mono_stack_walk) into a preallocated ring; the reporting thread names
    /// types, threads and methods later, with the hook told to ignore it.
    /// Written in C# 4 with no game types: tools\test-alloc-hook.ps1 compiles this very file in the Unity 5.6 editor
    /// and in a player.
    /// </summary>
    public static class AllocProbe
    {
        public const double ReportSeconds = 10.0;
        public const long SampleBytes = 256 * 1024;
        private const int Allocations = 1 << 7; // MONO_PROFILE_ALLOCATIONS
        private const int ClassSlots = 16384;
        private const int ThreadSlots = 512;
        private const int RingSize = 8192;
        private const int Frames = 12;

        /// <summary>Where the lines go (Log.Quiet in the game, the test's file in the editor).</summary>
        public static Action<string> Output;

        /// <summary>A thread's role by its id, or null (the test's); the main thread is named without it.</summary>
        public static Func<uint, string> ThreadRole;

        private delegate void AllocFunc(IntPtr profiler, IntPtr obj, IntPtr klass);

        private delegate int WalkFunc(IntPtr method, int nativeOffset, int ilOffset, int managed, IntPtr data);

        private static AllocFunc _onAlloc; // kept: Mono holds only the native thunk
        private static IntPtr _gate;
        private static WalkFunc _onFrame;
        private static IntPtr _walkPointer;
        private static IntPtr _profiler;
        private static IntPtr _flag;
        private static bool _installed;
        private static volatile bool _counting;
        private static volatile uint _quietThread;
        private static string _armedWhen;
        private static uint _mainThread;

        // ---------------------------------------------------------------- the tables (written by the callback)

        private static readonly long[] ClassKeys = new long[ClassSlots];
        private static readonly long[] ClassCount = new long[ClassSlots];
        private static readonly long[] ClassBytes = new long[ClassSlots];
        private static readonly long[] ThreadKeys = new long[ThreadSlots];
        private static readonly long[] ThreadCount = new long[ThreadSlots];
        private static readonly long[] ThreadBytes = new long[ThreadSlots];
        private static long _count, _bytes, _lost, _sinceSample, _ringNext;

        private static readonly long[] RingClass = new long[RingSize];
        private static readonly long[] RingSeq = new long[RingSize];
        private static readonly uint[] RingThread = new uint[RingSize];
        private static readonly int[] RingDepth = new int[RingSize];
        private static readonly int[] RingWeight = new int[RingSize];
        private static readonly long[] RingFrames = new long[RingSize * Frames];

        // ---------------------------------------------------------------- the report's previous readings (reporting thread)

        private static readonly long[] ClassCountSeen = new long[ClassSlots];
        private static readonly long[] ClassBytesSeen = new long[ClassSlots];
        private static readonly long[] ThreadCountSeen = new long[ThreadSlots];
        private static readonly long[] ThreadBytesSeen = new long[ThreadSlots];
        private static long _countSeen, _bytesSeen, _lostSeen, _ringSeen;
        private static long _reportStart;
        private static long _heapAtStart;
        private static int _gcAtStart;
        private static readonly Dictionary<long, string> Names = new Dictionary<long, string>();
        private static readonly Dictionary<long, Method> Methods = new Dictionary<long, Method>();

        private sealed class Method
        {
            public string Name;
            public string Image;
            public bool Library;
            public bool Own;
        }

        public static bool Armed
        {
            get { return _installed && _flag != IntPtr.Zero; }
        }

        public static bool Counting
        {
            get { return _counting; }
        }

        // ---------------------------------------------------------------- arm, on, off

        /// <summary>
        /// Installs the hook and sets the runtime's report flag; null when armed, else why not (nothing was written).
        /// Call on the main thread, as early as possible. Safe to call again: it re-sets the flag.
        /// </summary>
        public static string Arm(string when)
        {
            if (IntPtr.Size != 8 || Environment.OSVersion.Platform != PlatformID.Win32NT)
                return "64-bit Windows only";
            try
            {
                if (_flag == IntPtr.Zero)
                {
                    string why;
                    IntPtr flag = FindFlag(out why);
                    if (flag == IntPtr.Zero)
                        return why;
                    _flag = flag;
                    _mainThread = GetCurrentThreadId();
                }

                if (!_installed)
                {
                    _onAlloc = OnAlloc;
                    _onFrame = OnFrame;
                    _walkPointer = Marshal.GetFunctionPointerForDelegate(_onFrame);
                    Warm();
                    _profiler = Marshal.AllocHGlobal(64);
                    string why;
                    IntPtr gate = MakeGate(Marshal.GetFunctionPointerForDelegate(_onAlloc), out why);
                    if (gate == IntPtr.Zero)
                    {
                        Marshal.FreeHGlobal(_profiler);
                        _profiler = IntPtr.Zero;
                        return why;
                    }

                    _gate = gate;
                    mono_profiler_install(_profiler, IntPtr.Zero);
                    mono_profiler_install_allocation(gate);
                    _installed = true;
                    _armedWhen = when;
                }

                // Events first: with them on, the JIT's AND keeps the flag at 1.
                mono_profiler_set_events(Allocations);
                _eventsOn = true;
                Marshal.WriteInt32(_flag, 1);
                return null;
            }
            catch (Exception e)
            {
                return e.GetType().Name + ": " + e.Message;
            }
        }

        /// <summary>
        /// Runs every path of the callback once on THIS thread before the runtime can call it: so the first real call
        /// (on any thread, maybe from inside the runtime's own allocations) compiles nothing. Counts into the tables,
        /// which are cleared after.
        /// </summary>
        private static void Warm()
        {
            IntPtr s = mono_string_new(mono_domain_get(), "Light and Shade allocation probe");
            IntPtr k = mono_object_get_class(s);
            uint quiet = _quietThread;
            _quietThread = 0;
            _sinceSample = SampleBytes;
            _counting = true;
            OnAlloc(IntPtr.Zero, s, k);
            _counting = false;
            _quietThread = quiet;
            Reset();
        }

        private static bool _eventsOn;

        /// <summary>Counting on (arming again if <see cref="Disarm"/> turned the events off): the tables and the report clock start from zero.</summary>
        public static void Start()
        {
            if (!Armed)
                return;
            Reset();
            if (!_eventsOn)
            {
                mono_profiler_set_events(Allocations);
                _eventsOn = true;
            }

            Marshal.WriteInt32(_flag, 1);
            _counting = true;
        }

        /// <summary>
        /// Counting off; the runtime keeps calling the hook (which returns at once), so code the JIT compiles meanwhile
        /// keeps its reporting allocators and a later <see cref="Start"/> still sees it.
        /// </summary>
        public static void Stop()
        {
            _counting = false;
        }

        /// <summary>
        /// Counting off and the runtime's calls into the hook with it (the row off): no cost left, but code the JIT
        /// compiles from now on gets the silent allocator, unseen by a later Start.
        /// </summary>
        public static void Disarm()
        {
            _counting = false;
            if (_installed && _eventsOn)
            {
                mono_profiler_set_events(0);
                _eventsOn = false;
            }
        }

        private static Thread _reporter;
        private static bool _refused;

        /// <summary>
        /// The mod's switch (its row): on = armed (once; the first time also says where the flag is), counting, and a
        /// report every <see cref="ReportSeconds"/> s from the probe's own thread, in the menu and in a city alike;
        /// off = <see cref="Disarm"/>. <paramref name="say"/> gets the arming lines.
        /// </summary>
        public static void Follow(bool want, string when, Action<string> say)
        {
            if (want)
            {
                if (_counting || _refused)
                    return;
                bool first = !_installed;
                string why = Arm(when);
                if (why != null)
                {
                    _refused = true; // said once; tried again only after the row goes off and on
                    say("alloc: not armed: " + why);
                    return;
                }

                Start();
                say("alloc: armed " + when + (first ? "; the runtime's report flag " + FoundAt + "; native threads gated on the JIT thread slot " + GateKey : " again (code compiled while it was off is unseen)") +
                    "; a report every " + F(ReportSeconds, 0) + " s");
                if (_reporter == null || !_reporter.IsAlive)
                {
                    _reporter = new Thread(Reporter) { Name = "RealLight alloc", IsBackground = true };
                    _reporter.Start();
                }
            }
            else if (_refused)
            {
                _refused = false;
            }
            else if (_eventsOn)
            {
                Disarm();
                say("alloc: off (code compiled from now on is unseen if it is switched on again)");
            }
        }

        private static void Reporter()
        {
            try
            {
                while (_counting)
                {
                    Thread.Sleep(500);
                    Tick();
                }
            }
            catch (Exception e)
            {
                Say("alloc: the report thread stopped: " + e.GetType().Name + ": " + e.Message);
            }
        }

        /// <summary>The tables, the ring and the report's readings back to zero (call with counting off or from the test).</summary>
        public static void Reset()
        {
            Array.Clear(ClassKeys, 0, ClassSlots);
            Array.Clear(ClassCount, 0, ClassSlots);
            Array.Clear(ClassBytes, 0, ClassSlots);
            Array.Clear(ThreadKeys, 0, ThreadSlots);
            Array.Clear(ThreadCount, 0, ThreadSlots);
            Array.Clear(ThreadBytes, 0, ThreadSlots);
            Array.Clear(ClassCountSeen, 0, ClassSlots);
            Array.Clear(ClassBytesSeen, 0, ClassSlots);
            Array.Clear(ThreadCountSeen, 0, ThreadSlots);
            Array.Clear(ThreadBytesSeen, 0, ThreadSlots);
            Array.Clear(RingSeq, 0, RingSize);
            _count = _bytes = _lost = _sinceSample = _ringNext = 0;
            _countSeen = _bytesSeen = _lostSeen = _ringSeen = 0;
            _reportStart = DateTime.UtcNow.Ticks;
            _heapAtStart = GC.GetTotalMemory(false);
            _gcAtStart = GC.CollectionCount(0);
        }

        // ---------------------------------------------------------------- the callback (any thread, never allocates)

        private static void OnAlloc(IntPtr profiler, IntPtr obj, IntPtr klass)
        {
            if (!_counting)
                return;
            try
            {
                Count(obj, klass);
            }
            catch (Exception)
            {
                // Never out of a runtime callback; counted, said in the report.
                Interlocked.Increment(ref _failed);
            }
        }

        private static long _failed;

        private static void Count(IntPtr obj, IntPtr klass)
        {
            uint thread = GetCurrentThreadId();
            if (thread == _quietThread)
                return;
            long size = mono_object_get_size(obj);
            Interlocked.Increment(ref _count);
            Interlocked.Add(ref _bytes, size);
            if (!Add(ClassKeys, ClassCount, ClassBytes, ClassSlots, klass.ToInt64(), size))
                Interlocked.Increment(ref _lost);
            Add(ThreadKeys, ThreadCount, ThreadBytes, ThreadSlots, (long)thread + 1, size);

            if (Interlocked.Add(ref _sinceSample, size) < SampleBytes)
                return;
            // Byte-weighted sampling: one stack each time SampleBytes have gone by, weighted by how many steps it
            // stands for (a 1 MB array = 4). The walk's callback was marshalled once in Arm: no allocation here.
            long steps = Interlocked.Exchange(ref _sinceSample, 0) / SampleBytes;
            long seq = Interlocked.Increment(ref _ringNext);
            int slot = (int)((seq - 1) & (RingSize - 1));
            RingSeq[slot] = 0;
            RingClass[slot] = klass.ToInt64();
            RingThread[slot] = thread;
            RingWeight[slot] = (int)Math.Max(1, Math.Min(steps, int.MaxValue));
            RingDepth[slot] = 0;
            mono_stack_walk(_walkPointer, new IntPtr(slot));
            RingSeq[slot] = seq;
        }

        private static int OnFrame(IntPtr method, int nativeOffset, int ilOffset, int managed, IntPtr data)
        {
            int slot = data.ToInt32();
            int depth = RingDepth[slot];
            if (depth >= Frames)
                return 1;
            if (method != IntPtr.Zero)
            {
                RingFrames[slot * Frames + depth] = method.ToInt64();
                RingDepth[slot] = depth + 1;
            }

            return 0;
        }

        /// <summary>Open addressing on a key (a class pointer, a thread id + 1); false when the table is full.</summary>
        private static bool Add(long[] keys, long[] counts, long[] bytes, int slots, long key, long size)
        {
            int i = (int)(unchecked((key >> 3) * (long)0x9E3779B97F4A7C15UL) >> 40) & (slots - 1);
            for (int probe = 0; probe < 64; probe++, i = (i + 1) & (slots - 1))
            {
                long have = keys[i];
                if (have == 0)
                    have = Interlocked.CompareExchange(ref keys[i], key, 0);
                if (have == 0 || have == key)
                {
                    Interlocked.Increment(ref counts[i]);
                    Interlocked.Add(ref bytes[i], size);
                    return true;
                }
            }

            return false;
        }

        // ---------------------------------------------------------------- the report (one thread at a time)

        /// <summary>Every frame from the controller: a report each <see cref="ReportSeconds"/> s while counting.</summary>
        public static void Tick()
        {
            if (!_counting)
                return;
            if ((DateTime.UtcNow.Ticks - _reportStart) / 1e7 < ReportSeconds)
                return;
            Report();
        }

        /// <summary>The lines since the last report, said through <see cref="Output"/>; the calling thread's own allocations are left out.</summary>
        public static void Report()
        {
            uint me = GetCurrentThreadId();
            _quietThread = me;
            try
            {
                double seconds = Math.Max(0.001, (DateTime.UtcNow.Ticks - _reportStart) / 1e7);
                long count = Interlocked.Read(ref _count) - _countSeen;
                long bytes = Interlocked.Read(ref _bytes) - _bytesSeen;
                long lost = Interlocked.Read(ref _lost) - _lostSeen;
                _countSeen += count;
                _bytesSeen += bytes;
                _lostSeen += lost;
                long heap = GC.GetTotalMemory(false);
                int gcs = GC.CollectionCount(0) - _gcAtStart;

                var head = new StringBuilder(512);
                head.Append("alloc: ").Append(F(seconds, 0)).Append(" s, the hook saw ").Append(F(bytes / 1048576.0, 1)).Append(" MB in ")
                    .Append(count).Append(" allocations (").Append(F(bytes / 1048576.0 / seconds, 1)).Append(" MB/s)");
                if (gcs == 0)
                {
                    long grew = heap - _heapAtStart;
                    head.Append("; the heap grew ").Append(F(grew / 1048576.0, 1)).Append(" MB, no GC between: the hook saw ")
                        .Append(grew > 0 ? F(100.0 * bytes / grew, 0) + "%" : "-").Append(" of it (the rest = objects from code compiled before ")
                        .Append(_armedWhen ?? "arming").Append(", or the probe's own report)");
                }
                else
                {
                    head.Append("; ").Append(gcs).Append(" GC between (no heap comparison)");
                }

                if (lost > 0)
                    head.Append("; ").Append(lost).Append(" not tabled (the type table was full)");
                long failed = Interlocked.Read(ref _failed);
                if (failed > 0)
                    head.Append("; THE CALLBACK FAILED ").Append(failed).Append(" times since arming");
                Say(head.ToString());
                Say("alloc types: " + TopClasses(14, bytes));
                Say("alloc threads: " + TopThreads(8, bytes));
                Say("alloc code (sampled every " + (SampleBytes / 1024) + " KB, ~bytes): " + TopCode(16));
            }
            catch (Exception e)
            {
                Say("alloc: the report failed: " + e.GetType().Name + ": " + e.Message);
            }
            finally
            {
                _reportStart = DateTime.UtcNow.Ticks;
                _heapAtStart = GC.GetTotalMemory(false);
                _gcAtStart = GC.CollectionCount(0);
                _quietThread = 0;
            }
        }

        private struct Row
        {
            public long Key, Count, Bytes;
        }

        private static string TopClasses(int n, long total)
        {
            var rows = Deltas(ClassKeys, ClassCount, ClassBytes, ClassCountSeen, ClassBytesSeen, ClassSlots);
            var sb = new StringBuilder(1024);
            for (int i = 0; i < rows.Count && i < n; i++)
            {
                if (i > 0)
                    sb.Append(" | ");
                sb.Append(Share(rows[i].Bytes, total)).Append(' ').Append(ClassName(new IntPtr(rows[i].Key))).Append(' ')
                  .Append(F(rows[i].Bytes / 1048576.0, 1)).Append(" MB x").Append(rows[i].Count);
            }

            return rows.Count == 0 ? "none" : sb.ToString();
        }

        private static string TopThreads(int n, long total)
        {
            var rows = Deltas(ThreadKeys, ThreadCount, ThreadBytes, ThreadCountSeen, ThreadBytesSeen, ThreadSlots);
            var sb = new StringBuilder(512);
            for (int i = 0; i < rows.Count && i < n; i++)
            {
                if (i > 0)
                    sb.Append(" | ");
                sb.Append(Share(rows[i].Bytes, total)).Append(' ').Append(ThreadLabel((uint)(rows[i].Key - 1))).Append(' ')
                  .Append(F(rows[i].Bytes / 1048576.0, 1)).Append(" MB x").Append(rows[i].Count);
            }

            return rows.Count == 0 ? "none" : sb.ToString();
        }

        /// <summary>The table's growth since the last report, largest bytes first; the readings move on.</summary>
        private static List<Row> Deltas(long[] keys, long[] counts, long[] bytes, long[] countsSeen, long[] bytesSeen, int slots)
        {
            var rows = new List<Row>();
            for (int i = 0; i < slots; i++)
            {
                if (keys[i] == 0)
                    continue;
                long c = Interlocked.Read(ref counts[i]);
                long b = Interlocked.Read(ref bytes[i]);
                long dc = c - countsSeen[i], db = b - bytesSeen[i];
                countsSeen[i] = c;
                bytesSeen[i] = b;
                if (dc > 0)
                    rows.Add(new Row { Key = keys[i], Count = dc, Bytes = db });
            }

            rows.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
            return rows;
        }

        /// <summary>The ring's new samples by type + the allocating code: "Type <- first method outside the libraries [assembly] <- the next assembly's caller".</summary>
        private static string TopCode(int n)
        {
            long next = Interlocked.Read(ref _ringNext);
            long from = Math.Max(_ringSeen, next - RingSize);
            _ringSeen = next;
            var counts = new Dictionary<string, int>();
            int samples = 0;
            for (long seq = from + 1; seq <= next; seq++)
            {
                int slot = (int)((seq - 1) & (RingSize - 1));
                if (RingSeq[slot] != seq)
                    continue; // overwritten or being written
                int weight = RingWeight[slot];
                samples += weight;
                string key = ClassName(new IntPtr(RingClass[slot])) + " <- " + Code(slot) + " on " + ThreadLabel(RingThread[slot]);
                int have;
                counts.TryGetValue(key, out have);
                counts[key] = have + weight;
            }

            if (samples == 0)
                return "no sample";
            var list = new List<KeyValuePair<string, int>>(counts);
            list.Sort((a, b) => b.Value.CompareTo(a.Value));
            var sb = new StringBuilder(2048);
            sb.Append(samples).Append(" x ").Append(SampleBytes / 1024).Append(" KB: ");
            for (int i = 0; i < list.Count && i < n; i++)
            {
                if (i > 0)
                    sb.Append(" | ");
                sb.Append(F(100.0 * list[i].Value / samples, 0)).Append("% ").Append(list[i].Key);
            }

            return sb.ToString();
        }

        /// <summary>A sample's code: the first frame outside the probe, the runtime's wrappers and the libraries, then the next frame from another assembly.</summary>
        private static string Code(int slot)
        {
            int depth = Math.Min(RingDepth[slot], Frames);
            Method first = null, library = null;
            for (int k = 0; k < depth; k++)
            {
                Method m = MethodOf(RingFrames[slot * Frames + k]);
                if (m == null || m.Own)
                    continue;
                if (m.Library)
                {
                    if (first == null && library == null)
                        library = m;
                    continue;
                }

                if (first == null)
                {
                    first = m;
                    continue;
                }

                if (m.Image != first.Image)
                    return (library != null ? library.Name + " <- " : "") + first.Name + " [" + first.Image + "] <- " + m.Name + " [" + m.Image + "]";
            }

            if (first != null)
                return (library != null ? library.Name + " <- " : "") + first.Name + " [" + first.Image + "]";
            return library != null ? library.Name + " [" + library.Image + "] (no caller outside the libraries in " + Frames + " frames)" : "(no managed frame)";
        }

        private static Method MethodOf(long pointer)
        {
            if (pointer == 0)
                return null;
            Method m;
            if (Methods.TryGetValue(pointer, out m))
                return m;
            m = new Method();
            var method = new IntPtr(pointer);
            IntPtr klass = mono_method_get_class(method);
            string name = Str(mono_method_get_name(method)) ?? "?";
            string type = klass != IntPtr.Zero ? Str(mono_class_get_name(klass)) ?? "?" : "?";
            string image = "?";
            if (klass != IntPtr.Zero)
            {
                IntPtr img = mono_class_get_image(klass);
                if (img != IntPtr.Zero)
                    image = Str(mono_image_get_name(img)) ?? "?";
            }

            m.Name = type + "." + name;
            m.Image = image;
            // The probe itself and the runtime's wrappers ("__icall_wrapper_mono_array_new_specific" on Object, ...).
            m.Own = type == "AllocProbe" || name.IndexOf("wrapper", StringComparison.Ordinal) >= 0 || type.StartsWith("<Module>");
            m.Library = image == "mscorlib" || image == "System" || image == "System.Core" || image == "System.Xml" || image == "UnityEngine" ||
                        image.StartsWith("UnityEngine.") || image.StartsWith("Mono.");
            Methods[pointer] = m;
            return m;
        }

        /// <summary>"Namespace.Type" (arrays as "Element[]"), named once and kept.</summary>
        public static string ClassName(IntPtr klass)
        {
            string name;
            if (Names.TryGetValue(klass.ToInt64(), out name))
                return name;
            if (mono_class_get_rank(klass) > 0)
            {
                name = ClassName(mono_class_get_element_class(klass)) + "[]";
            }
            else
            {
                string ns = Str(mono_class_get_namespace(klass));
                string n = Str(mono_class_get_name(klass)) ?? "?";
                string image = "";
                IntPtr img = mono_class_get_image(klass);
                if (img != IntPtr.Zero)
                    image = Str(mono_image_get_name(img)) ?? "";
                name = (string.IsNullOrEmpty(ns) ? n : ns + "." + n) +
                       (image.Length > 0 && image != "mscorlib" && image != "System" && image != "System.Core" ? " [" + image + "]" : "");
            }

            Names[klass.ToInt64()] = name;
            return name;
        }

        /// <summary>For the test: the count and bytes tabled for a type's name since the last Reset.</summary>
        public static long CountOf(string name, out long bytes)
        {
            uint me = GetCurrentThreadId();
            uint was = _quietThread;
            _quietThread = me;
            try
            {
                bytes = 0;
                long count = 0;
                for (int i = 0; i < ClassSlots; i++)
                {
                    string have = ClassKeys[i] != 0 ? ClassName(new IntPtr(ClassKeys[i])) : null;
                    if (have != null && (have == name || have.StartsWith(name + " [", StringComparison.Ordinal)))
                    {
                        count += ClassCount[i];
                        bytes += ClassBytes[i];
                    }
                }

                return count;
            }
            finally
            {
                _quietThread = was;
            }
        }

        private static void Say(string line)
        {
            Action<string> output = Output;
            if (output != null)
                output(line);
        }

        private static string ThreadLabel(uint id)
        {
            string role = ThreadRole != null ? ThreadRole(id) : id == _mainThread ? "MAIN" : null;
            return "#" + id + (string.IsNullOrEmpty(role) ? "" : " " + role);
        }

        private static string Share(long part, long total)
        {
            return total > 0 ? F(100.0 * part / total, 0) + "%" : "-";
        }

        private static string F(double v, int decimals)
        {
            return v.ToString("F" + decimals, CultureInfo.InvariantCulture);
        }

        private static string Str(IntPtr p)
        {
            return p == IntPtr.Zero ? null : Marshal.PtrToStringAnsi(p);
        }

        // ---------------------------------------------------------------- the runtime's report flag, found by signature

        private static readonly string[] Allocators =
        {
            "mono_string_new_size", "mono_array_new_specific", "mono_array_new_full", "mono_object_clone", "mono_object_new_alloc_specific",
            "mono_array_clone", "mono_value_box", "mono_object_new_specific"
        };

        /// <summary>
        /// The dword every exported allocator compares just before calling one function (the runtime's allocation report):
        /// in each allocator's first 1 KB, each "cmp dword ptr [rip+d], x" whose next 64 bytes hold a "call rel32"; the
        /// (dword, callee) pair found in the most allocators wins if it is in at least 4 and the dword reads 0 or 1.
        /// </summary>
        public static IntPtr FindFlag(out string why)
        {
            IntPtr mono = GetModuleHandle("mono.dll");
            if (mono == IntPtr.Zero)
            {
                why = "mono.dll is not loaded under that name";
                return IntPtr.Zero;
            }

            var votes = new Dictionary<string, int>();
            var where = new Dictionary<string, long>();
            int looked = 0;
            foreach (string export in Allocators)
            {
                IntPtr f = GetProcAddress(mono, export);
                if (f == IntPtr.Zero)
                    continue;
                looked++;
                var seen = new HashSet<string>();
                long start = f.ToInt64();
                for (int k = 0; k < 1024; k++)
                {
                    long at = start + k;
                    int len = 0, disp = 0;
                    byte b0 = Marshal.ReadByte(new IntPtr(at)), b1 = Marshal.ReadByte(new IntPtr(at + 1));
                    if (b0 == 0x83 && b1 == 0x3D)
                    {
                        disp = 2;
                        len = 7; // cmp dword ptr [rip+d], imm8
                    }
                    else if (b0 == 0x39 && (b1 & 0xC7) == 0x05)
                    {
                        disp = 2;
                        len = 6; // cmp dword ptr [rip+d], r32
                    }
                    else if (b0 == 0x44 && b1 == 0x39 && (Marshal.ReadByte(new IntPtr(at + 2)) & 0xC7) == 0x05)
                    {
                        disp = 3;
                        len = 7; // cmp dword ptr [rip+d], r8d..r15d
                    }

                    if (len == 0)
                        continue;
                    long target = at + len + Marshal.ReadInt32(new IntPtr(at + disp));
                    for (int j = len; j < len + 64; j++)
                    {
                        if (Marshal.ReadByte(new IntPtr(at + j)) != 0xE8)
                            continue;
                        long callee = at + j + 5 + Marshal.ReadInt32(new IntPtr(at + j + 1));
                        string key = target.ToString("X") + ">" + callee.ToString("X");
                        if (seen.Add(key))
                        {
                            int v;
                            votes.TryGetValue(key, out v);
                            votes[key] = v + 1;
                            where[key] = target;
                        }
                    }
                }
            }

            string best = null;
            int most = 0;
            foreach (KeyValuePair<string, int> kv in votes)
            {
                if (kv.Value > most)
                {
                    most = kv.Value;
                    best = kv.Key;
                }
            }

            if (best == null || most < 4)
            {
                why = "the runtime's allocation report flag was not found (" + most + " of " + looked + " allocators agree; an unknown mono.dll)";
                return IntPtr.Zero;
            }

            var flag = new IntPtr(where[best]);
            int now = Marshal.ReadInt32(flag);
            if (now != 0 && now != 1)
            {
                why = "the flag candidate reads " + now + ", not 0 or 1: left alone";
                return IntPtr.Zero;
            }

            why = "found at mono.dll+0x" + (flag.ToInt64() - mono.ToInt64()).ToString("X") + " (" + most + " of " + looked + " allocators agree, it read " + now + ")";
            FoundAt = why;
            return flag;
        }

        /// <summary>Where <see cref="FindFlag"/> found the flag, for the log.</summary>
        public static string FoundAt;

        // ---------------------------------------------------------------- the native gate in front of the callback

        /// <summary>
        /// A few bytes of machine code the runtime calls instead of the managed callback: it returns at once unless the
        /// allocating thread is attached to the runtime (its JIT slot set), then jumps to the callback's entry.
        /// WHY (found 12-06, a stack overflow in the soak): a native thread's first call into managed code goes through
        /// the entry's mono_jit_thread_attach, which ATTACHES the thread when its JIT slot is empty; attaching allocates
        /// the thread's Thread object, which calls the hook, whose entry attaches again, and so on until the stack is
        /// gone. FMOD's mixer thread (the game's MusicFilter) and every other native thread Unity sends into managed
        /// code takes that path once. The slot's key and the slot reader are read from mono_jit_thread_attach's own
        /// code ("mov ecx, [key]; call [TlsGetValue]") and checked against mono_thread_current's reader and this
        /// thread's slot; anything unexpected = no gate, no hook.
        /// </summary>
        private static IntPtr MakeGate(IntPtr managed, out string why)
        {
            IntPtr mono = GetModuleHandle("mono.dll");
            IntPtr attach = GetProcAddress(mono, "mono_jit_thread_attach");
            IntPtr current = GetProcAddress(mono, "mono_thread_current");
            if (attach == IntPtr.Zero || current == IntPtr.Zero)
            {
                why = "mono_jit_thread_attach / mono_thread_current not exported";
                return IntPtr.Zero;
            }

            long keyAt = 0, getter = 0;
            long a = attach.ToInt64();
            for (int k = 0; k < 64 && keyAt == 0; k++)
            {
                long at = a + k;
                if (Byte(at) != 0x8B || Byte(at + 1) != 0x0D)
                    continue; // mov ecx, dword ptr [rip+d]
                for (int j = 6; j < 14; j++)
                {
                    if (Byte(at + j) != 0xFF || Byte(at + j + 1) != 0x15)
                        continue; // call qword ptr [rip+d]
                    keyAt = at + 6 + Marshal.ReadInt32(new IntPtr(at + 2));
                    getter = Marshal.ReadIntPtr(new IntPtr(at + j + 6 + Marshal.ReadInt32(new IntPtr(at + j + 2)))).ToInt64();
                    break;
                }
            }

            if (keyAt == 0)
            {
                why = "the runtime's thread slot was not found in mono_jit_thread_attach (an unknown mono.dll)";
                return IntPtr.Zero;
            }

            long c = current.ToInt64();
            long currentGetter = 0;
            for (int k = 0; k < 24; k++)
            {
                if (Byte(c + k) == 0xFF && Byte(c + k + 1) == 0x25) // jmp qword ptr [rip+d]
                {
                    currentGetter = Marshal.ReadIntPtr(new IntPtr(c + k + 6 + Marshal.ReadInt32(new IntPtr(c + k + 2)))).ToInt64();
                    break;
                }
            }

            uint key = (uint)Marshal.ReadInt32(new IntPtr(keyAt));
            if (getter == 0 || getter != currentGetter || key >= 1088 || TlsGetValue(key) == IntPtr.Zero)
            {
                why = "the runtime's thread slot did not check out (key " + key + ", reader " + (getter == currentGetter ? "same" : "differs") + ")";
                return IntPtr.Zero;
            }

            var code = new List<byte>(64);
            code.AddRange(new byte[] { 0x51, 0x52, 0x41, 0x50 }); // push rcx; push rdx; push r8 (rsp 16-aligned after)
            code.AddRange(new byte[] { 0x48, 0x83, 0xEC, 0x20 }); // sub rsp, 20h (the callee's shadow space)
            code.Add(0xB9);
            code.AddRange(BitConverter.GetBytes(key)); // mov ecx, key
            code.AddRange(new byte[] { 0x48, 0xB8 });
            code.AddRange(BitConverter.GetBytes(getter)); // mov rax, TlsGetValue
            code.AddRange(new byte[] { 0xFF, 0xD0 }); // call rax
            code.AddRange(new byte[] { 0x48, 0x83, 0xC4, 0x20 }); // add rsp, 20h
            code.AddRange(new byte[] { 0x41, 0x58, 0x5A, 0x59 }); // pop r8; pop rdx; pop rcx
            code.AddRange(new byte[] { 0x48, 0x85, 0xC0 }); // test rax, rax
            code.AddRange(new byte[] { 0x74, 0x0C }); // jz +12: not attached
            code.AddRange(new byte[] { 0x48, 0xB8 });
            code.AddRange(BitConverter.GetBytes(managed.ToInt64())); // mov rax, the callback's entry
            code.AddRange(new byte[] { 0xFF, 0xE0 }); // jmp rax
            code.Add(0xC3); // ret
            byte[] bytes = code.ToArray();
            IntPtr gate = VirtualAlloc(IntPtr.Zero, new UIntPtr(4096), 0x3000, 0x40); // commit + reserve, execute/read/write
            if (gate == IntPtr.Zero)
            {
                why = "no memory for the gate";
                return IntPtr.Zero;
            }

            Marshal.Copy(bytes, 0, gate, bytes.Length);
            FlushInstructionCache(GetCurrentProcess(), gate, new UIntPtr((uint)bytes.Length));
            GateKey = key;
            why = null;
            return gate;
        }

        /// <summary>The runtime's JIT thread slot the gate reads (for the log).</summary>
        public static uint GateKey;

        private static byte Byte(long at)
        {
            return Marshal.ReadByte(new IntPtr(at));
        }

        // ---------------------------------------------------------------- the runtime's calls

        [DllImport("mono.dll")]
        private static extern void mono_profiler_install(IntPtr profiler, IntPtr shutdown);

        [DllImport("mono.dll")]
        private static extern void mono_profiler_install_allocation(IntPtr callback);

        [DllImport("kernel32.dll")]
        private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint type, uint protect);

        [DllImport("kernel32.dll")]
        private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll")]
        private static extern IntPtr TlsGetValue(uint index);

        [DllImport("mono.dll")]
        private static extern void mono_profiler_set_events(int events);

        [DllImport("mono.dll")]
        private static extern void mono_stack_walk(IntPtr callback, IntPtr data);

        [DllImport("mono.dll")]
        private static extern uint mono_object_get_size(IntPtr obj);

        [DllImport("mono.dll")]
        private static extern IntPtr mono_object_get_class(IntPtr obj);

        [DllImport("mono.dll")]
        private static extern IntPtr mono_domain_get();

        [DllImport("mono.dll", CharSet = CharSet.Ansi)]
        private static extern IntPtr mono_string_new(IntPtr domain, string text);

        [DllImport("mono.dll")]
        private static extern IntPtr mono_class_get_name(IntPtr klass);

        [DllImport("mono.dll")]
        private static extern IntPtr mono_class_get_namespace(IntPtr klass);

        [DllImport("mono.dll")]
        private static extern IntPtr mono_class_get_image(IntPtr klass);

        [DllImport("mono.dll")]
        private static extern IntPtr mono_image_get_name(IntPtr image);

        [DllImport("mono.dll")]
        private static extern int mono_class_get_rank(IntPtr klass);

        [DllImport("mono.dll")]
        private static extern IntPtr mono_class_get_element_class(IntPtr klass);

        [DllImport("mono.dll")]
        private static extern IntPtr mono_method_get_class(IntPtr method);

        [DllImport("mono.dll")]
        private static extern IntPtr mono_method_get_name(IntPtr method);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)]
        private static extern IntPtr GetModuleHandle(string name);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);
    }
}
