using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace RealLight.Performance
{
    /// <summary>
    /// The Windows calls the stutter probe (<see cref="StutterProbe"/>, <see cref="StackSampler"/>) is built on:
    /// where a thread runs (the core and its efficiency class), what the OS gave the process (affinity, CPU sets,
    /// priority, power throttling, the power plan), each core's load and parking, the process's threads and the
    /// machine's other processes. Windows x64 only (<see cref="Available"/>); every call is guarded by its caller.
    /// Layouts checked on the author's i7-14700KF 2026-12-03: SYSTEM_CPU_SET_INFORMATION 32 bytes, 28 entries,
    /// EfficiencyClass 1 on LPs 0-15 (P), 0 on 16-27 (E), SchedulingClass 2 on LPs 8-11 (the favoured cores).
    /// </summary>
    internal static class StutterNative
    {
        public static readonly bool Available = Environment.OSVersion.Platform == PlatformID.Win32NT && IntPtr.Size == 8;

        // ---------------------------------------------------------------- cores

        public sealed class Core
        {
            public int Group, Index, CoreIndex, LastLevelCache, Efficiency, Scheduling;
            public uint Id;
            public bool Parked, Allocated;
        }

        /// <summary>Every logical processor (GetSystemCpuSetInformation), or an empty list.</summary>
        public static List<Core> ReadCores()
        {
            var list = new List<Core>();
            uint need;
            GetSystemCpuSetInformation(IntPtr.Zero, 0, out need, IntPtr.Zero, 0);
            if (need == 0)
                return list;
            IntPtr buffer = Marshal.AllocHGlobal((int)need);
            try
            {
                uint got;
                if (!GetSystemCpuSetInformation(buffer, need, out got, IntPtr.Zero, 0))
                    return list;
                int offset = 0;
                while (offset + 24 <= got)
                {
                    int size = Marshal.ReadInt32(buffer, offset);
                    if (size <= 0)
                        break;
                    if (Marshal.ReadInt32(buffer, offset + 4) == 0)
                    {
                        byte flags = Marshal.ReadByte(buffer, offset + 19);
                        list.Add(new Core
                        {
                            Id = (uint)Marshal.ReadInt32(buffer, offset + 8),
                            Group = Marshal.ReadInt16(buffer, offset + 12),
                            Index = Marshal.ReadByte(buffer, offset + 14),
                            CoreIndex = Marshal.ReadByte(buffer, offset + 15),
                            LastLevelCache = Marshal.ReadByte(buffer, offset + 16),
                            Efficiency = Marshal.ReadByte(buffer, offset + 18),
                            Parked = (flags & 1) != 0,
                            Allocated = (flags & 2) != 0,
                            Scheduling = Marshal.ReadByte(buffer, offset + 20),
                        });
                    }

                    offset += size;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }

            return list;
        }

        /// <summary>The calling thread's logical processor as group * 64 + number.</summary>
        public static int CurrentProcessor()
        {
            uint pn;
            GetCurrentProcessorNumberEx(out pn);
            return (int)(pn & 0xFFFF) * 64 + (int)((pn >> 16) & 0xFF);
        }

        public static ulong ThreadCycles()
        {
            ulong cycles;
            return QueryThreadCycleTime(GetCurrentThread(), out cycles) ? cycles : 0;
        }

        public static uint ThreadId()
        {
            return GetCurrentThreadId();
        }

        // ---------------------------------------------------------------- per-core load

        /// <summary>Each logical processor's idle and total (kernel + user) time so far, 100 ns.</summary>
        public static bool ReadCoreTimes(long[] idle, long[] total)
        {
            int n = idle.Length;
            IntPtr buffer = Marshal.AllocHGlobal(48 * n);
            try
            {
                int ret;
                if (NtQuerySystemInformation(8, buffer, 48 * n, out ret) != 0)
                    return false;
                int got = Math.Min(n, ret / 48);
                for (int i = 0; i < got; i++)
                {
                    idle[i] = Marshal.ReadInt64(buffer, i * 48);
                    total[i] = Marshal.ReadInt64(buffer, i * 48 + 8) + Marshal.ReadInt64(buffer, i * 48 + 16);
                }

                return true;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        // ---------------------------------------------------------------- the process

        public static long ProcessCpu100ns()
        {
            long creation, exit, kernel, user;
            return GetProcessTimes(GetCurrentProcess(), out creation, out exit, out kernel, out user) ? kernel + user : 0;
        }

        public static long PageFaults()
        {
            var c = new ProcessMemoryCounters { cb = (uint)Marshal.SizeOf(typeof(ProcessMemoryCounters)) };
            return GetProcessMemoryInfo(GetCurrentProcess(), ref c, c.cb) ? c.PageFaultCount : 0;
        }

        public static bool Foreground()
        {
            IntPtr window = GetForegroundWindow();
            if (window == IntPtr.Zero)
                return false;
            uint pid;
            GetWindowThreadProcessId(window, out pid);
            return pid == GetCurrentProcessId();
        }

        /// <summary>The OS's hand on the process, one line: affinity, CPU sets, priority class, power throttling.</summary>
        public static string DescribeProcess(List<Core> cores)
        {
            var sb = new StringBuilder();
            IntPtr process = GetCurrentProcess();
            try
            {
                UIntPtr mask, system;
                if (GetProcessAffinityMask(process, out mask, out system))
                    sb.Append("affinity 0x").Append(mask.ToUInt64().ToString("X")).Append(mask.ToUInt64() == system.ToUInt64() ? " (all)" : " of 0x" + system.ToUInt64().ToString("X") + " (LIMITED)");
            }
            catch (Exception)
            {
                sb.Append("affinity ?");
            }

            sb.Append(", default CPU sets ").Append(ProcessCpuSets(process, cores));
            sb.Append(", priority class ").Append(PriorityClassName(GetPriorityClass(process)));
            sb.Append(", power throttling ").Append(ProcessThrottling(process));
            return sb.ToString();
        }

        private static string ProcessCpuSets(IntPtr process, List<Core> cores)
        {
            try
            {
                var ids = new uint[256];
                uint count;
                if (!GetProcessDefaultCpuSets(process, ids, (uint)ids.Length, out count))
                    return "?";
                return count == 0 ? "none (all cores)" : DescribeSets(ids, (int)count, cores);
            }
            catch (EntryPointNotFoundException)
            {
                return "(no API)";
            }
        }

        public static string DescribeSets(uint[] ids, int count, List<Core> cores)
        {
            int p = 0, e = 0;
            for (int i = 0; i < count; i++)
            {
                Core c = cores.Find(x => x.Id == ids[i]);
                if (c != null && c.Efficiency > 0)
                    p++;
                else
                    e++;
            }

            return count + " sets (" + p + " P, " + e + " E)";
        }

        private static string ProcessThrottling(IntPtr process)
        {
            try
            {
                var state = new PowerThrottlingState { Version = 1 };
                if (!GetProcessInformation(process, 4, ref state, (uint)Marshal.SizeOf(typeof(PowerThrottlingState))))
                    return "? (error " + Marshal.GetLastWin32Error() + ")";
                return ThrottlingText(state);
            }
            catch (EntryPointNotFoundException)
            {
                return "(no API)";
            }
        }

        public static string ThreadThrottling(IntPtr thread)
        {
            try
            {
                var state = new PowerThrottlingState { Version = 1 };
                if (!GetThreadInformation(thread, 3, ref state, (uint)Marshal.SizeOf(typeof(PowerThrottlingState))))
                    return "?";
                return ThrottlingText(state);
            }
            catch (EntryPointNotFoundException)
            {
                return "(no API)";
            }
        }

        private static string ThrottlingText(PowerThrottlingState s)
        {
            // Bit 0: execution speed (EcoQoS: the E-cores and low clocks). ControlMask 0 = the OS decides by itself
            // (foreground / visible windows get High QoS); a set control bit = someone asked explicitly.
            if ((s.ControlMask & 1) == 0)
                return "OS-managed (no explicit EcoQoS)";
            return (s.StateMask & 1) != 0 ? "EcoQoS FORCED ON (E-cores, low clocks)" : "EcoQoS explicitly off";
        }

        public static string PriorityClassName(uint c)
        {
            switch (c)
            {
                case 0x20: return "Normal";
                case 0x40: return "Idle";
                case 0x80: return "High";
                case 0x100: return "Realtime";
                case 0x4000: return "BelowNormal";
                case 0x8000: return "AboveNormal";
                default: return "0x" + c.ToString("X");
            }
        }

        public static string ThreadPriorityName(int p)
        {
            switch (p)
            {
                case -15: return "Idle";
                case -2: return "Lowest";
                case -1: return "BelowNormal";
                case 0: return "Normal";
                case 1: return "AboveNormal";
                case 2: return "Highest";
                case 15: return "TimeCritical";
                default: return p.ToString();
            }
        }

        /// <summary>A thread of this process by id, opened for queries (close with <see cref="Close"/>), or zero.</summary>
        public static IntPtr OpenThreadForQuery(uint id)
        {
            return OpenThread(0x0040 | 0x0800, false, id);
        }

        public static void Close(IntPtr handle)
        {
            if (handle != IntPtr.Zero)
                CloseHandle(handle);
        }

        public static ulong CyclesOf(IntPtr thread)
        {
            ulong cycles;
            return QueryThreadCycleTime(thread, out cycles) ? cycles : 0;
        }

        public static int PriorityOf(IntPtr thread)
        {
            return GetThreadPriority(thread);
        }

        public static int IdealOf(IntPtr thread)
        {
            try
            {
                uint pn;
                return GetThreadIdealProcessorEx(thread, out pn) ? (int)(pn & 0xFFFF) * 64 + (int)((pn >> 16) & 0xFF) : -1;
            }
            catch (EntryPointNotFoundException)
            {
                return -1;
            }
        }

        public static string SelectedSetsOf(IntPtr thread, List<Core> cores)
        {
            try
            {
                var ids = new uint[256];
                uint count;
                if (!GetThreadSelectedCpuSets(thread, ids, (uint)ids.Length, out count))
                    return "?";
                return count == 0 ? "" : DescribeSets(ids, (int)count, cores);
            }
            catch (EntryPointNotFoundException)
            {
                return "";
            }
        }

        public static string DescriptionOf(IntPtr thread)
        {
            try
            {
                IntPtr text;
                if (GetThreadDescription(thread, out text) < 0 || text == IntPtr.Zero)
                    return "";
                string s = Marshal.PtrToStringUni(text);
                LocalFree(text);
                return s ?? "";
            }
            catch (EntryPointNotFoundException)
            {
                return "";
            }
        }

        public static IntPtr StartAddressOf(IntPtr thread)
        {
            IntPtr address;
            int ret;
            return NtQueryInformationThread(thread, 9, out address, IntPtr.Size, out ret) == 0 ? address : IntPtr.Zero;
        }

        /// <summary>This process's thread ids (Toolhelp).</summary>
        public static List<uint> ProcessThreads()
        {
            var ids = new List<uint>();
            IntPtr snap = CreateToolhelp32Snapshot(4, 0);
            if (snap == IntPtr.Zero || snap == new IntPtr(-1))
                return ids;
            try
            {
                uint me = GetCurrentProcessId();
                var entry = new ThreadEntry32 { dwSize = (uint)Marshal.SizeOf(typeof(ThreadEntry32)) };
                if (!Thread32First(snap, ref entry))
                    return ids;
                do
                {
                    if (entry.th32OwnerProcessID == me)
                        ids.Add(entry.th32ThreadID);
                    entry.dwSize = (uint)Marshal.SizeOf(typeof(ThreadEntry32));
                } while (Thread32Next(snap, ref entry));
            }
            finally
            {
                CloseHandle(snap);
            }

            return ids;
        }

        // ---------------------------------------------------------------- modules

        public sealed class Module
        {
            public long Base, End;
            public string Name;
        }

        /// <summary>The process's loaded modules, sorted by base address.</summary>
        public static List<Module> Modules()
        {
            var list = new List<Module>();
            IntPtr process = GetCurrentProcess();
            var handles = new IntPtr[2048];
            uint needed;
            if (!EnumProcessModules(process, handles, (uint)(handles.Length * IntPtr.Size), out needed))
                return list;
            int count = Math.Min(handles.Length, (int)(needed / IntPtr.Size));
            var name = new StringBuilder(260);
            for (int i = 0; i < count; i++)
            {
                ModuleInfo info;
                if (!GetModuleInformation(process, handles[i], out info, (uint)Marshal.SizeOf(typeof(ModuleInfo))))
                    continue;
                name.Length = 0;
                GetModuleBaseNameW(process, handles[i], name, (uint)name.Capacity);
                list.Add(new Module { Base = info.BaseOfDll.ToInt64(), End = info.BaseOfDll.ToInt64() + info.SizeOfImage, Name = name.ToString() });
            }

            list.Sort((a, b) => a.Base.CompareTo(b.Base));
            return list;
        }

        /// <summary>The module holding an address, or null (JIT code, the heap).</summary>
        public static Module ModuleAt(List<Module> modules, long address)
        {
            if (modules == null)
                return null;
            int lo = 0, hi = modules.Count - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                Module m = modules[mid];
                if (address < m.Base)
                    hi = mid - 1;
                else if (address >= m.End)
                    lo = mid + 1;
                else
                    return m;
            }

            return null;
        }

        /// <summary>"module+0xOFFSET", or the bare address.</summary>
        public static string Where(List<Module> modules, long address)
        {
            if (address == 0)
                return "?";
            Module m = ModuleAt(modules, address);
            return m != null ? m.Name + "+0x" + (address - m.Base).ToString("X") : "0x" + address.ToString("X");
        }

        // ---------------------------------------------------------------- other processes

        public struct ProcessTime
        {
            public uint Id;
            public string Name;
            public long Cpu100ns;
        }

        /// <summary>Every process the user may query (protected ones left out), with its CPU time so far.</summary>
        public static List<ProcessTime> Processes()
        {
            var list = new List<ProcessTime>();
            IntPtr snap = CreateToolhelp32Snapshot(2, 0);
            if (snap == IntPtr.Zero || snap == new IntPtr(-1))
                return list;
            // PROCESSENTRY32W read by offset (x64): dwSize 0, th32ProcessID 8, szExeFile 44 (260 WCHARs), size 568.
            const int Size = 568;
            IntPtr entry = Marshal.AllocHGlobal(Size);
            try
            {
                uint me = GetCurrentProcessId();
                Marshal.WriteInt32(entry, 0, Size);
                if (!Process32FirstW(snap, entry))
                    return list;
                do
                {
                    uint id = (uint)Marshal.ReadInt32(entry, 8);
                    if (id != 0 && id != me)
                    {
                        IntPtr handle = OpenProcess(0x1000, false, id);
                        if (handle != IntPtr.Zero)
                        {
                            long creation, exit, kernel, user;
                            if (GetProcessTimes(handle, out creation, out exit, out kernel, out user))
                                list.Add(new ProcessTime { Id = id, Name = Marshal.PtrToStringUni(new IntPtr(entry.ToInt64() + 44)), Cpu100ns = kernel + user });
                            CloseHandle(handle);
                        }
                    }

                    Marshal.WriteInt32(entry, 0, Size);
                } while (Process32NextW(snap, entry));
            }
            finally
            {
                Marshal.FreeHGlobal(entry);
                CloseHandle(snap);
            }

            return list;
        }

        // ---------------------------------------------------------------- the machine's settings

        public static string PowerPlan()
        {
            var sb = new StringBuilder();
            try
            {
                IntPtr guidPtr;
                if (PowerGetActiveScheme(IntPtr.Zero, out guidPtr) == 0)
                {
                    var guid = (Guid)Marshal.PtrToStructure(guidPtr, typeof(Guid));
                    LocalFree(guidPtr);
                    var buffer = new byte[512];
                    uint size = (uint)buffer.Length;
                    string name = PowerReadFriendlyName(IntPtr.Zero, ref guid, IntPtr.Zero, IntPtr.Zero, buffer, ref size) == 0
                        ? Encoding.Unicode.GetString(buffer, 0, (int)Math.Max(0, size - 2))
                        : guid.ToString();
                    sb.Append(name);
                }
            }
            catch (Exception)
            {
                sb.Append("?");
            }

            try
            {
                Guid overlay;
                if (PowerGetEffectiveOverlayScheme(out overlay) == 0)
                    sb.Append(", power mode ").Append(OverlayName(overlay));
            }
            catch (Exception)
            {
                // Windows 10 1709+ only.
            }

            return sb.ToString();
        }

        private static string OverlayName(Guid g)
        {
            string s = g.ToString().ToLowerInvariant();
            if (s == "961cc777-2547-4f9d-8174-7d86181b8a7a") return "Best power efficiency";
            if (s == "00000000-0000-0000-0000-000000000000") return "Balanced";
            if (s == "3af9b8d9-7c97-431d-ad78-34a8bfea439f") return "Better performance";
            if (s == "ded574b5-45a0-4f42-8737-46345c09c238") return "Best performance";
            return s;
        }

        /// <summary>A registry DWORD, or null.</summary>
        public static int? RegistryDword(bool machine, string key, string name)
        {
            try
            {
                using (Microsoft.Win32.RegistryKey k = (machine ? Microsoft.Win32.Registry.LocalMachine : Microsoft.Win32.Registry.CurrentUser).OpenSubKey(key))
                {
                    object v = k != null ? k.GetValue(name) : null;
                    return v is int ? (int?)(int)v : null;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        // ---------------------------------------------------------------- timers

        /// <summary>A high-resolution waitable timer (Windows 10 1803+) or zero: a 1 ms wait without raising the system timer's rate.</summary>
        public static IntPtr MakeTimer()
        {
            try
            {
                return CreateWaitableTimerExW(IntPtr.Zero, null, 0x2, 0x1F0003);
            }
            catch (Exception)
            {
                return IntPtr.Zero;
            }
        }

        public static void Wait(IntPtr timer, double ms)
        {
            if (timer == IntPtr.Zero)
            {
                System.Threading.Thread.Sleep(Math.Max(1, (int)ms));
                return;
            }

            long due = -(long)(ms * 10000.0);
            if (SetWaitableTimer(timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false))
                WaitForSingleObject(timer, 1000);
            else
                System.Threading.Thread.Sleep(Math.Max(1, (int)ms));
        }

        // ---------------------------------------------------------------- imports

        [StructLayout(LayoutKind.Sequential)]
        private struct PowerThrottlingState
        {
            public uint Version, ControlMask, StateMask;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ProcessMemoryCounters
        {
            public uint cb, PageFaultCount;
            public UIntPtr PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage, QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ThreadEntry32
        {
            public uint dwSize, cntUsage, th32ThreadID, th32OwnerProcessID;
            public int tpBasePri, tpDeltaPri;
            public uint dwFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ModuleInfo
        {
            public IntPtr BaseOfDll;
            public uint SizeOfImage;
            public IntPtr EntryPoint;
        }

        [DllImport("psapi.dll", SetLastError = true)]
        private static extern bool EnumProcessModules(IntPtr process, [Out] IntPtr[] modules, uint size, out uint needed);

        [DllImport("psapi.dll", SetLastError = true)]
        private static extern bool GetModuleInformation(IntPtr process, IntPtr module, out ModuleInfo info, uint size);

        [DllImport("psapi.dll", CharSet = CharSet.Unicode)]
        private static extern uint GetModuleBaseNameW(IntPtr process, IntPtr module, StringBuilder name, uint size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetSystemCpuSetInformation(IntPtr information, uint length, out uint returned, IntPtr process, uint flags);

        [DllImport("kernel32.dll")]
        private static extern void GetCurrentProcessorNumberEx(out uint number);

        [DllImport("kernel32.dll")]
        private static extern bool QueryThreadCycleTime(IntPtr thread, out ulong cycles);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentThread();

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentProcessId();

        [DllImport("ntdll.dll")]
        private static extern int NtQuerySystemInformation(int informationClass, IntPtr buffer, int length, out int returned);

        [DllImport("ntdll.dll")]
        private static extern int NtQueryInformationThread(IntPtr thread, int informationClass, out IntPtr information, int length, out int returned);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessTimes(IntPtr process, out long creation, out long exit, out long kernel, out long user);

        [DllImport("psapi.dll", SetLastError = true)]
        private static extern bool GetProcessMemoryInfo(IntPtr process, ref ProcessMemoryCounters counters, uint size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessAffinityMask(IntPtr process, out UIntPtr processMask, out UIntPtr systemMask);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessDefaultCpuSets(IntPtr process, uint[] ids, uint count, out uint required);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetThreadSelectedCpuSets(IntPtr thread, uint[] ids, uint count, out uint required);

        [DllImport("kernel32.dll")]
        private static extern uint GetPriorityClass(IntPtr process);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessInformation(IntPtr process, int informationClass, ref PowerThrottlingState information, uint size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetThreadInformation(IntPtr thread, int informationClass, ref PowerThrottlingState information, uint size);

        [DllImport("kernel32.dll")]
        private static extern int GetThreadPriority(IntPtr thread);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetThreadIdealProcessorEx(IntPtr thread, out uint number);

        [DllImport("kernel32.dll")]
        private static extern int GetThreadDescription(IntPtr thread, out IntPtr description);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr memory);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenThread(uint access, bool inherit, uint id);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, uint id);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint process);

        [DllImport("kernel32.dll")]
        private static extern bool Thread32First(IntPtr snapshot, ref ThreadEntry32 entry);

        [DllImport("kernel32.dll")]
        private static extern bool Thread32Next(IntPtr snapshot, ref ThreadEntry32 entry);

        [DllImport("kernel32.dll")]
        private static extern bool Process32FirstW(IntPtr snapshot, IntPtr entry);

        [DllImport("kernel32.dll")]
        private static extern bool Process32NextW(IntPtr snapshot, IntPtr entry);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

        [DllImport("powrprof.dll")]
        private static extern uint PowerGetActiveScheme(IntPtr rootPowerKey, out IntPtr scheme);

        [DllImport("powrprof.dll")]
        private static extern uint PowerReadFriendlyName(IntPtr rootPowerKey, ref Guid scheme, IntPtr subGroup, IntPtr setting, byte[] buffer, ref uint size);

        [DllImport("powrprof.dll")]
        private static extern uint PowerGetEffectiveOverlayScheme(out Guid overlay);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateWaitableTimerExW(IntPtr attributes, string name, uint flags, uint access);

        [DllImport("kernel32.dll")]
        private static extern bool SetWaitableTimer(IntPtr timer, ref long due, int period, IntPtr routine, IntPtr argument, bool resume);

        [DllImport("kernel32.dll")]
        private static extern uint WaitForSingleObject(IntPtr handle, uint ms);
    }
}
