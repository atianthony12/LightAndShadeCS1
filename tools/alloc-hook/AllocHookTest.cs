// The allocation probe (RealLight\Performance\AllocProbe.cs, copied beside this file) driven the way the mod drives it,
// in the Unity 5.6 editor and in a player running the GAME's mono.dll (tools\test-alloc-hook.ps1):
//   - a SOAK first: busy managed threads (objects, strings, boxes, arrays, reflection, fresh generic code, GCs) and
//     NATIVE threads entering managed code for the first time (as FMOD's mixer thread does), the probe armed through
//     Follow in the middle of it, its own report thread running; nothing may hang, crash or throw;
//   - Arm finds the runtime's report flag by its signature (in the game's mono.dll: +0x262300) and sets it;
//   - every kind of allocation is counted exactly, by type and by thread, except plain objects and boxes made by code
//     the JIT compiled before arming (Mono's fast allocator: never reported in a player; the editor reports from start);
//   - the sampled stacks name the method that allocates and its thread, for arrays, objects, strings and boxes;
//   - Stop keeps the reporting allocators (code compiled while stopped is still seen), Disarm = nothing counted;
//   - the cost of counting.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
#if UNITY_EDITOR
using UnityEditor;
#endif
using UnityEngine;
using RealLight.Performance;

public static class AllocHookTest
{
    private sealed class Before { public long A, B; }
    private sealed class After { public long A, B; }
    private sealed class Threaded { public long A, B; }
    private sealed class Late { public long A, B; }
    private sealed class Busy { public long A, B; }
    private sealed class FromNative { public long A, B; }
    private sealed class NativeMark { public long A; }
    private sealed class Spot { public long A, B; }
    public sealed class Holder<T> { public T Value; }

    private static object _keep;

    private static void MakeBefore(int n) { for (int i = 0; i < n; i++) _keep = new Before(); }
    private static void MakeAfter(int n) { for (int i = 0; i < n; i++) _keep = new After(); }
    private static void MakeLate(int n) { for (int i = 0; i < n; i++) _keep = new Late(); }
    private static void MakeArraysBefore(int n) { for (int i = 0; i < n; i++) _keep = new byte[100]; }
    private static void MakeArraysAfter(int n) { for (int i = 0; i < n; i++) _keep = new int[25]; }
    private static void MakeStrings(int n) { for (int i = 0; i < n; i++) _keep = new string('x', 40); }
    private static void MakeBoxes(int n) { for (int i = 0; i < n; i++) _keep = (object)i; }
    private static void MakeBoxesAfter(int n) { for (int i = 0; i < n; i++) _keep = (object)(long)i; }
    private static void MakeThreaded(int n) { for (int i = 0; i < n; i++) _keep = new Threaded(); }
    private static void MakeBig(int n) { for (int i = 0; i < n; i++) _keep = new double[8192]; }

    // First called after arming: its objects are seen (the calibration's "seen" window).
    private static object HoldAfter(int n)
    {
        var held = new object[n];
        for (int i = 0; i < n; i++)
            held[i] = new After();
        return held;
    }

    // Stacks on another thread: ~12 MB each = ~48 samples.
    private static void MakeSpotObjects(int n) { for (int i = 0; i < n; i++) _keep = new Spot(); }
    private static void MakeSpotStrings(int n) { for (int i = 0; i < n; i++) _keep = new string('y', 50); }
    private static void MakeSpotBoxes(int n) { for (int i = 0; i < n; i++) _keep = (object)(ulong)i; }

    private static uint _otherThread;
    private static volatile bool _soaking;
    private static int _busyLoops, _nativeRuns, _nativeHung, _gcs;
    private static string _soakError;

    // ---------------------------------------------------------------- native threads entering managed code

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint ThreadProc(IntPtr arg);

    [DllImport("kernel32.dll")] private static extern IntPtr CreateThread(IntPtr attributes, UIntPtr stack, IntPtr start, IntPtr arg, uint flags, out uint id);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr handle, uint ms);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

    private static ThreadProc _nativeEntry;
    private static IntPtr _nativeEntryPointer;

    private static uint NativeEntry(IntPtr arg)
    {
        try
        {
            for (int i = 0; i < 2000; i++)
                _keep = i % 3 == 0 ? (object)new FromNative() : i % 3 == 1 ? (object)new string('n', 20) : new NativeMark[4]; // an array: counted even though this code was compiled before arming
            Interlocked.Increment(ref _nativeRuns);
        }
        catch (Exception e)
        {
            _soakError = "native thread: " + e;
        }

        return 0;
    }

    private static void NativeSpawner()
    {
        try
        {
            while (_soaking)
            {
                uint id;
                IntPtr h = CreateThread(IntPtr.Zero, UIntPtr.Zero, _nativeEntryPointer, IntPtr.Zero, 0, out id);
                if (h == IntPtr.Zero)
                {
                    _soakError = "CreateThread failed";
                    return;
                }

                if (WaitForSingleObject(h, 20000) != 0)
                    Interlocked.Increment(ref _nativeHung);
                CloseHandle(h);
                Thread.Sleep(50);
            }
        }
        catch (Exception e)
        {
            _soakError = "spawner: " + e;
        }
    }

    private static readonly Type[] Args = { typeof(int), typeof(string), typeof(byte), typeof(double), typeof(Busy), typeof(long), typeof(char), typeof(float) };

    private static void Busy1(object seed)
    {
        var rng = new System.Random((int)seed);
        try
        {
            int round = 0;
            while (_soaking)
            {
                var list = new List<object>();
                for (int i = 0; i < 2000; i++)
                {
                    switch (i % 5)
                    {
                        case 0: list.Add(new Busy()); break;
                        case 1: list.Add("s" + i); break;
                        case 2: list.Add((object)(short)i); break;
                        case 3: list.Add(new float[rng.Next(1, 64)]); break;
                        default: list.Add(new Dictionary<int, string> { { i, "v" } }); break;
                    }
                }

                // Reflection and fresh generic code: the JIT compiles while the hook is (being) armed.
                Type t = typeof(Holder<>).MakeGenericType(Args[round % Args.Length]);
                if (round < 40)
                    t = typeof(Holder<>).MakeGenericType(typeof(Holder<>).MakeGenericType(Args[round % Args.Length]));
                _keep = Activator.CreateInstance(t);
                _keep = t.GetFields();
                _keep = typeof(AllocHookTest).GetMethods();
                if (rng.Next(20) == 0)
                {
                    GC.Collect();
                    Interlocked.Increment(ref _gcs);
                }

                round++;
                Interlocked.Increment(ref _busyLoops);
            }
        }
        catch (Exception e)
        {
            _soakError = "busy thread: " + e;
        }
    }

    // ---------------------------------------------------------------- the run

    public static void Run()
    {
        var sb = new StringBuilder();
        Say(sb, "start");
        try
        {
            // Compiled now, before arming: the game's hot code is compiled before the probe starts.
            MakeBefore(10);
            MakeArraysBefore(10);
            MakeBoxes(10);
            _nativeEntry = NativeEntry;
            _nativeEntryPointer = Marshal.GetFunctionPointerForDelegate(_nativeEntry);

            uint main = GetCurrentThreadId();
            AllocProbe.ThreadRole = id => id == main ? "MAIN" : id == _otherThread ? "OTHER" : null;
            var reports = new List<string>();
            AllocProbe.Output = line => { lock (reports) reports.Add(line); };

            // The soak: armed through Follow (as the mod does) while 4 busy threads and the native spawner run.
            _soaking = true;
            var threads = new List<Thread>();
            for (int i = 0; i < 4; i++)
            {
                var t = new Thread(Busy1);
                t.Start(i + 1);
                threads.Add(t);
            }

            var spawner = new Thread(NativeSpawner);
            spawner.Start();
            threads.Add(spawner);
            Thread.Sleep(3000);
            var said = new List<string>();
            AllocProbe.Follow(true, "in the soak", said.Add);
            foreach (string line in said)
                Say(sb, "follow " + line);
            int soakSeconds = 45;
            for (int s = 0; s < soakSeconds; s++)
            {
                Thread.Sleep(1000);
                if (_soakError != null)
                    break;
            }

            long markBytes;
            long marks = AllocProbe.CountOf("NativeMark", out markBytes);
            _soaking = false;
            foreach (Thread t in threads)
                if (!t.Join(30000))
                    Say(sb, "SOAK a thread did not finish");
            lock (reports)
            {
                Say(sb, "soak: " + soakSeconds + " s, busy loops " + _busyLoops + ", native threads run " + _nativeRuns + ", native threads hung " + _nativeHung +
                        ", GCs asked " + _gcs + ", reports " + reports.Count + ", native threads' arrays counted " + marks + (_soakError != null ? "; SOAK ERROR " + _soakError : ""));
                foreach (string line in reports)
                    if (line.StartsWith("alloc code") || line.StartsWith("alloc: "))
                        Say(sb, "soak report " + line);
                reports.Clear();
            }

            // The report thread stops with counting; the cases read the tables themselves.
            AllocProbe.Stop();
            Thread.Sleep(1000);
            AllocProbe.Start();
            Say(sb, "arm: " + (AllocProbe.Armed ? "armed" : "NOT ARMED") + "; flag " + AllocProbe.FoundAt);

            Case(sb, "objects compiled before", () => MakeBefore(10000), "Before");
            Case(sb, "objects compiled after", () => MakeAfter(10000), "After");
            Case(sb, "byte arrays compiled before", () => MakeArraysBefore(10000), "System.Byte[]");
            Case(sb, "int arrays compiled after", () => MakeArraysAfter(10000), "System.Int32[]");
            Case(sb, "strings", () => MakeStrings(10000), "System.String");
            Case(sb, "boxes compiled before", () => MakeBoxes(10000), "System.Int32");
            Case(sb, "boxes compiled after", () => MakeBoxesAfter(10000), "System.Int64");
            Case(sb, "another thread, compiled after", () =>
            {
                var t = new Thread(() => { _otherThread = GetCurrentThreadId(); MakeThreaded(10000); });
                t.Start();
                t.Join();
            }, "Threaded");

            // Stacks: arrays on this thread; objects, strings and boxes on another.
            AllocProbe.Report();
            reports.Clear();
            MakeBig(400);
            var other = new Thread(() =>
            {
                _otherThread = GetCurrentThreadId();
                MakeSpotObjects(400000);
                MakeSpotStrings(100000);
                MakeSpotBoxes(500000);
            });
            other.Start();
            other.Join();
            AllocProbe.Report();
            foreach (string line in reports)
                Say(sb, "report " + line);

            // Stop keeps the reporting allocators: a method compiled while stopped is seen after Start.
            AllocProbe.Stop();
            MakeLate(10);
            AllocProbe.Start();
            Case(sb, "compiled while stopped", () => MakeLate(10000), "Late");

            // The coverage figure, calibrated: a report window with no GC in it, 40 MB of objects (code compiled after
            // arming, so all seen) + their 10 MB holder; what share of the heap's growth does the hook claim? A big held
            // block first, so the heap has room and the window stays GC-free (tried a few times).
            var hold = new List<byte[]>();
            for (int i = 0; i < 300; i++)
                hold.Add(new byte[1 << 20]);
            // Twice: objects made inline here (Run was compiled before arming: unseen in a player, only their holder
            // array is), then by HoldAfter (compiled after: all seen).
            for (int pass = 0; pass < 2; pass++)
            {
                string calibration = null;
                for (int attempt = 0; attempt < 6 && calibration == null; attempt++)
                {
                    AllocProbe.Report();
                    reports.Clear();
                    object made;
                    if (pass == 0)
                    {
                        var held = new object[1250000];
                        for (int i = 0; i < held.Length; i++)
                            held[i] = new After();
                        made = held;
                    }
                    else
                    {
                        made = HoldAfter(1250000);
                    }

                    AllocProbe.Report();
                    foreach (string line in reports)
                        if (line.StartsWith("alloc: ") && line.Contains("no GC between"))
                            calibration = line;
                    _keep = made;
                    reports.Clear();
                }

                Say(sb, (pass == 0 ? "calibration unseen: " : "calibration seen: ") + (calibration ?? "every window had a GC"));
            }

            _keep = hold;

            // Disarm (the row off): nothing counted.
            said.Clear();
            AllocProbe.Follow(false, "the test", said.Add);
            long bytes;
            long had = AllocProbe.CountOf("After", out bytes);
            MakeAfter(10000);
            Say(sb, "disarmed: After counted " + (AllocProbe.CountOf("After", out bytes) - had) + " more for 10000 objects; " + string.Join(" ", said.ToArray()));

            // The cost: a million objects disarmed, then counting.
            var w = System.Diagnostics.Stopwatch.StartNew();
            MakeAfter(1000000);
            double off = w.Elapsed.TotalMilliseconds;
            AllocProbe.Start();
            w = System.Diagnostics.Stopwatch.StartNew();
            MakeAfter(1000000);
            double on = w.Elapsed.TotalMilliseconds;
            AllocProbe.Disarm();
            Say(sb, "cost: a million objects " + off.ToString("F1") + " ms disarmed, " + on.ToString("F1") + " ms counting");
            Say(sb, "runtime " + Application.unityVersion + (Application.isEditor ? " editor" : " player"));
        }
        catch (Exception e)
        {
            Say(sb, "EXCEPTION " + e);
        }

        File.WriteAllText(Here("alloc-hook-output.txt"), sb.ToString());
#if UNITY_EDITOR
        EditorApplication.Exit(0);
#else
        Application.Quit();
#endif
    }

    private static string Here(string file)
    {
        return Application.isEditor ? Path.Combine(Directory.GetCurrentDirectory(), file) : Path.Combine(Path.GetDirectoryName(Application.dataPath), file);
    }

    private static void Say(StringBuilder sb, string line)
    {
        sb.AppendLine(line);
        Debug.Log("alloc-hook: " + line);
        try { File.AppendAllText(Here("alloc-hook-progress.txt"), line + Environment.NewLine); } catch (Exception) { }
    }

    private static void Case(StringBuilder sb, string label, Action body, string name)
    {
        AllocProbe.Reset();
        body();
        long bytes;
        long count = AllocProbe.CountOf(name, out bytes);
        Say(sb, "case " + label + ": " + name + " count " + count + " bytes " + bytes);
    }
}
