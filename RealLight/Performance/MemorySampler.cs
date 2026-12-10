using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace RealLight.Performance
{
    /// <summary>One reading of the game's memory and of the machine's paging.</summary>
    public struct MemorySample
    {
        public long Timestamp;          // Stopwatch.GetTimestamp()
        public long WorkingSet;         // the game's RAM (bytes)
        public long Committed;          // the game's private committed memory (RAM + pagefile)
        public long PageFaults;         // the game's page faults so far (soft and hard)
        public long FileRead;           // bytes the game read so far (files, not paging)
        public long FreeRam;            // the machine's available RAM
        public double PagedInPerSecond; // the machine's pages read from disk to resolve hard faults, a second (-1: unknown)
    }

    /// <summary>
    /// A background thread reading, once a second from the mod's start until it is disabled, the
    /// game's RAM, committed memory, page faults and file reads (psapi / kernel32) and the machine's
    /// free RAM and hard-fault reads (PDH "\Memory\Pages Input/sec"): whether a slow load is the PC
    /// paging (the author's: 22.8 GB game RAM of 32 GB, 60.8 GB committed, LSM's report 2026-10-20).
    /// Windows only; each source that fails is left at 0 / -1 and said once in the log.
    /// A ring of the last hour; read by <see cref="Between"/> on any thread.
    /// </summary>
    public static class MemorySampler
    {
        private const int Capacity = 3600;
        private const int PageSize = 4096;

        private static readonly MemorySample[] Ring = new MemorySample[Capacity];
        private static readonly object Sync = new object();
        private static int _count, _next;
        private static Thread _thread;
        private static volatile bool _stop;
        private static IntPtr _query, _pagesIn;
        private static string _problems = "";

        public static bool Running
        {
            get { return _thread != null; }
        }

        public static void Start()
        {
            if (_thread != null)
                return;

            if (Environment.OSVersion.Platform != PlatformID.Win32NT)
            {
                Log.Msg("memory: not sampled (Windows only)");
                return;
            }

            _stop = false;
            _thread = new Thread(Run) { IsBackground = true, Name = "RealLight memory", Priority = ThreadPriority.BelowNormal };
            _thread.Start();
        }

        public static void Stop()
        {
            _stop = true;
            _thread = null;
        }

        /// <summary>When Windows started the game's process (local time), or null.</summary>
        public static DateTime? ProcessStarted()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT)
                return null;

            try
            {
                long created, exit, kernel, user;
                if (GetProcessTimes(GetCurrentProcess(), out created, out exit, out kernel, out user))
                    return DateTime.FromFileTime(created);
            }
            catch (Exception)
            {
            }

            return null;
        }

        /// <summary>A sample now, on the calling thread (the PDH rate is left out: it is the thread's).</summary>
        public static MemorySample Now()
        {
            var s = new MemorySample { Timestamp = Stopwatch.GetTimestamp(), PagedInPerSecond = -1 };
            ReadProcess(ref s);
            return s;
        }

        // ---------------------------------------------------------------- reading back

        public struct Summary
        {
            public int Samples;
            public MemorySample First, Last;
            public long PeakWorkingSet, PeakCommitted, MinFreeRam;

            /// <summary>Bytes read from disk to resolve hard page faults (the whole machine), or -1.</summary>
            public double PagedIn;

            public long FileRead
            {
                get { return Last.FileRead - First.FileRead; }
            }

            public long PageFaults
            {
                get { return Last.PageFaults - First.PageFaults; }
            }
        }

        /// <summary>What the samples between two timestamps saw; Samples 0 when none.</summary>
        public static Summary Between(long from, long to)
        {
            var sum = new Summary { MinFreeRam = long.MaxValue, PagedIn = -1 };
            lock (Sync)
            {
                int start = (_next - _count + Capacity) % Capacity;
                for (int i = 0; i < _count; i++)
                {
                    MemorySample s = Ring[(start + i) % Capacity];
                    if (s.Timestamp < from || s.Timestamp > to)
                        continue;

                    if (sum.Samples == 0)
                        sum.First = s;
                    sum.Last = s;
                    sum.Samples++;
                    sum.PeakWorkingSet = Math.Max(sum.PeakWorkingSet, s.WorkingSet);
                    sum.PeakCommitted = Math.Max(sum.PeakCommitted, s.Committed);
                    if (s.FreeRam > 0)
                        sum.MinFreeRam = Math.Min(sum.MinFreeRam, s.FreeRam);
                    if (s.PagedInPerSecond >= 0)
                        sum.PagedIn = Math.Max(sum.PagedIn, 0) + s.PagedInPerSecond * PageSize; // one sample a second
                }
            }

            if (sum.MinFreeRam == long.MaxValue)
                sum.MinFreeRam = 0;
            return sum;
        }

        /// <summary>The last sample at or before a timestamp (Timestamp 0 when none).</summary>
        public static MemorySample At(long timestamp)
        {
            var found = new MemorySample();
            lock (Sync)
            {
                int start = (_next - _count + Capacity) % Capacity;
                for (int i = 0; i < _count; i++)
                {
                    MemorySample s = Ring[(start + i) % Capacity];
                    if (s.Timestamp > timestamp)
                        break;
                    found = s;
                }
            }

            return found;
        }

        public static string Gb(long bytes)
        {
            return (bytes / (1024.0 * 1024 * 1024)).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " GB";
        }

        public static string Gb(double bytes)
        {
            return Gb((long)bytes);
        }

        // ---------------------------------------------------------------- the thread

        private static void Run()
        {
            OpenPdh();
            if (_problems.Length > 0)
                Log.Warn("memory: " + _problems.TrimEnd(' ', ';'));

            while (!_stop)
            {
                var s = new MemorySample { Timestamp = Stopwatch.GetTimestamp(), PagedInPerSecond = -1 };
                ReadProcess(ref s);
                ReadPdh(ref s);
                lock (Sync)
                {
                    Ring[_next] = s;
                    _next = (_next + 1) % Capacity;
                    if (_count < Capacity)
                        _count++;
                }

                Thread.Sleep(1000);
            }
        }

        private static bool _processFailed, _ioFailed, _ramFailed;

        private static void ReadProcess(ref MemorySample s)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT)
                return;

            IntPtr process = GetCurrentProcess();
            if (!_processFailed)
            {
                try
                {
                    var c = new ProcessMemoryCountersEx { cb = (uint)Marshal.SizeOf(typeof(ProcessMemoryCountersEx)) };
                    if (GetProcessMemoryInfo(process, ref c, c.cb))
                    {
                        s.WorkingSet = (long)c.WorkingSetSize.ToUInt64();
                        s.Committed = (long)c.PrivateUsage.ToUInt64();
                        s.PageFaults = c.PageFaultCount;
                    }
                }
                catch (Exception e)
                {
                    _processFailed = true;
                    Log.Warn("memory: the game's RAM cannot be read: " + e.GetType().Name + " " + e.Message);
                }
            }

            if (!_ioFailed)
            {
                try
                {
                    IoCounters io;
                    if (GetProcessIoCounters(process, out io))
                        s.FileRead = (long)io.ReadTransferCount;
                }
                catch (Exception e)
                {
                    _ioFailed = true;
                    Log.Warn("memory: the game's file reads cannot be read: " + e.GetType().Name + " " + e.Message);
                }
            }

            if (!_ramFailed)
            {
                try
                {
                    var m = new MemoryStatusEx();
                    if (GlobalMemoryStatusEx(m))
                        s.FreeRam = (long)m.ullAvailPhys;
                }
                catch (Exception e)
                {
                    _ramFailed = true;
                    Log.Warn("memory: the PC's free RAM cannot be read: " + e.GetType().Name + " " + e.Message);
                }
            }
        }

        private static void OpenPdh()
        {
            try
            {
                uint r = PdhOpenQuery(null, IntPtr.Zero, out _query);
                if (r != 0)
                {
                    _problems += "PDH query not opened (0x" + r.ToString("X") + "): no paging numbers; ";
                    _query = IntPtr.Zero;
                    return;
                }

                r = PdhAddEnglishCounter(_query, @"\Memory\Pages Input/sec", IntPtr.Zero, out _pagesIn);
                if (r != 0)
                {
                    _problems += "PDH counter \\Memory\\Pages Input/sec not added (0x" + r.ToString("X") + "): no paging numbers; ";
                    _pagesIn = IntPtr.Zero;
                    return;
                }

                PdhCollectQueryData(_query); // a rate needs two collections: the first is the baseline
            }
            catch (Exception e)
            {
                _problems += "PDH unavailable (" + e.GetType().Name + "): no paging numbers; ";
                _query = IntPtr.Zero;
                _pagesIn = IntPtr.Zero;
            }
        }

        private static void ReadPdh(ref MemorySample s)
        {
            if (_query == IntPtr.Zero || _pagesIn == IntPtr.Zero)
                return;

            try
            {
                if (PdhCollectQueryData(_query) != 0)
                    return;
                PdhFmtCounterValue v;
                if (PdhGetFormattedCounterValue(_pagesIn, PdhFmtDouble, IntPtr.Zero, out v) == 0 && v.CStatus == 0)
                    s.PagedInPerSecond = v.DoubleValue;
            }
            catch (Exception)
            {
                _pagesIn = IntPtr.Zero;
            }
        }

        // ---------------------------------------------------------------- Win32

        [StructLayout(LayoutKind.Sequential)]
        private struct ProcessMemoryCountersEx
        {
            public uint cb;
            public uint PageFaultCount;
            public UIntPtr PeakWorkingSetSize;
            public UIntPtr WorkingSetSize;
            public UIntPtr QuotaPeakPagedPoolUsage;
            public UIntPtr QuotaPagedPoolUsage;
            public UIntPtr QuotaPeakNonPagedPoolUsage;
            public UIntPtr QuotaNonPagedPoolUsage;
            public UIntPtr PagefileUsage;
            public UIntPtr PeakPagefileUsage;
            public UIntPtr PrivateUsage;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IoCounters
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private sealed class MemoryStatusEx
        {
            public uint dwLength = (uint)Marshal.SizeOf(typeof(MemoryStatusEx));
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        // PDH_FMT_COUNTERVALUE: a DWORD status, then an 8-byte union (aligned to 8).
        [StructLayout(LayoutKind.Explicit)]
        private struct PdhFmtCounterValue
        {
            [FieldOffset(0)] public uint CStatus;
            [FieldOffset(8)] public double DoubleValue;
        }

        private const uint PdhFmtDouble = 0x00000200;

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("psapi.dll", SetLastError = true)]
        private static extern bool GetProcessMemoryInfo(IntPtr process, ref ProcessMemoryCountersEx counters, uint size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessIoCounters(IntPtr process, out IoCounters counters);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatusEx buffer);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessTimes(IntPtr process, out long creation, out long exit, out long kernel, out long user);

        [DllImport("pdh.dll", EntryPoint = "PdhOpenQueryW", CharSet = CharSet.Unicode)]
        private static extern uint PdhOpenQuery(string dataSource, IntPtr userData, out IntPtr query);

        [DllImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", CharSet = CharSet.Unicode)]
        private static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);

        [DllImport("pdh.dll")]
        private static extern uint PdhCollectQueryData(IntPtr query);

        [DllImport("pdh.dll")]
        private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out PdhFmtCounterValue value);
    }
}
