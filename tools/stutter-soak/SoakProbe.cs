using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection.Emit;
using System.Threading;
using RealLight.Performance;
using UnityEngine;

/// <summary>
/// The stutter probe's soak in the Unity 5.6 editor (tools\test-stack-sampler.ps1 copies this file with
/// RealLight\Performance\StutterNative.cs and StackSampler.cs into Assets\Editor\StutterSoak and removes them after):
///   1. every StutterNative call once, under Unity's Mono (its marshalling is not .NET's);
///   2. the audio calls the probe makes (AudioSettings.dspTime, GetConfiguration, GetDSPBufferSize);
///   3. the sampler against THIS main thread while it allocates, JIT-compiles DynamicMethods and collects garbage
///      hard, with a second "simulation" thread doing the same: it must never hang (the runner kills Unity after a
///      timeout), name a known managed spin and a known sleep, and cost the main thread little.
/// Lines go to Assets\..\stutter-soak-output.txt.
/// </summary>
public static class SoakProbe
{
    private static readonly List<string> Out = new List<string>();
    private static readonly object Sync = new object();

    private static void Say(string line)
    {
        lock (Sync)
            Out.Add(line);
    }

    /// <summary>
    /// The adversarial run: this main thread and a second one call GC.Collect() back to back while the sampler
    /// reads this one with NO wait between ticks, for -soakSeconds (default 90). With SuspendThread (the first design) a
    /// collection started by the thread being suspended froze both, each suspended by the other: this run hung within
    /// 60 s. The sampler now never suspends; a hang here would mean a new deadlock.
    /// </summary>
    public static void RunAdversarial()
    {
        try
        {
            int seconds = 90;
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == "-soakSeconds")
                    seconds = int.Parse(args[i + 1]);

            var other = new Thread(() =>
            {
                while (!_simStop)
                {
                    GC.Collect();
                    Thread.Sleep(2);
                }
            }) { IsBackground = true, Name = "soak collector" };
            other.Start();

            StackSampler.Output = Say;
            StackSampler.Period = 0;
            StackSampler.Start(StutterNative.ThreadId());
            var sw = Stopwatch.StartNew();
            int gcs = GC.CollectionCount(0);
            long loops = 0;
            while (sw.Elapsed.TotalSeconds < seconds)
            {
                // A collection started BY the sampled thread, then 1 ms of work for the sampler to read.
                GC.Collect();
                Spin(1);
                loops++;
            }

            Say("adversarial " + sw.Elapsed.TotalSeconds.ToString("F0") + " s, collections " + (GC.CollectionCount(0) - gcs) + ", samples " + StackSampler.Samples +
                " (" + (StackSampler.Samples / sw.Elapsed.TotalSeconds).ToString("F0") + "/s), main loops " + loops);
            StackSampler.Stop();
            _simStop = true;
            other.Join(2000);
            Say("done");
        }
        catch (Exception e)
        {
            Say("EXCEPTION " + e);
        }

        lock (Sync)
            File.WriteAllLines(Path.Combine(Path.GetDirectoryName(Application.dataPath), "stutter-soak-output.txt"), Out.ToArray());
        EditorExit();
    }

    public static void Run()
    {
        try
        {
            Natives();
            Audio();
            Sampler();
        }
        catch (Exception e)
        {
            Say("EXCEPTION " + e);
        }

        lock (Sync)
            File.WriteAllLines(Path.Combine(Path.GetDirectoryName(Application.dataPath), "stutter-soak-output.txt"), Out.ToArray());
        EditorExit();
    }

    private static void EditorExit()
    {
        UnityEditor.EditorApplication.Exit(0);
    }

    private static void Natives()
    {
        Say("available " + StutterNative.Available);
        List<StutterNative.Core> cores = StutterNative.ReadCores();
        int top = 0;
        foreach (StutterNative.Core c in cores)
            top = Math.Max(top, c.Efficiency);
        int p = 0, parked = 0, favoured = 0;
        foreach (StutterNative.Core c in cores)
        {
            if (c.Efficiency == top)
                p++;
            if (c.Parked)
                parked++;
            if (c.Scheduling == 2)
                favoured++;
        }

        Say("cores " + cores.Count + " p " + p + " parked " + parked + " favoured " + favoured + " processorCount " + SystemInfo.processorCount);
        Say("current " + StutterNative.CurrentProcessor() + " cycles " + (StutterNative.ThreadCycles() > 0) + " faults " + (StutterNative.PageFaults() > 0) +
            " cpu " + (StutterNative.ProcessCpu100ns() > 0) + " foreground " + StutterNative.Foreground());
        var idle = new long[Environment.ProcessorCount];
        var total = new long[Environment.ProcessorCount];
        Say("coretimes " + StutterNative.ReadCoreTimes(idle, total) + " lp0 total>idle " + (total[0] >= idle[0] && total[0] > 0));
        Say("process " + StutterNative.DescribeProcess(cores));
        Say("power " + StutterNative.PowerPlan());
        Say("gamemode " + StutterNative.RegistryDword(false, @"Software\Microsoft\GameBar", "AutoGameModeEnabled") + " hags " +
            StutterNative.RegistryDword(true, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode"));
        List<StutterNative.ProcessTime> processes = StutterNative.Processes();
        int named = 0;
        foreach (StutterNative.ProcessTime pt in processes)
            if (!string.IsNullOrEmpty(pt.Name) && pt.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                named++;
        Say("processes " + processes.Count + " named " + named);
        List<StutterNative.Module> modules = StutterNative.Modules();
        bool mono = false;
        foreach (StutterNative.Module m in modules)
            if (m.Name.Equals("mono.dll", StringComparison.OrdinalIgnoreCase))
                mono = true;
        Say("modules " + modules.Count + " mono " + mono);
        List<uint> threads = StutterNative.ProcessThreads();
        uint me = StutterNative.ThreadId();
        Say("threads " + threads.Count + " me listed " + threads.Contains(me));
        IntPtr h = StutterNative.OpenThreadForQuery(me);
        Say("thread open " + (h != IntPtr.Zero) + " cycles " + (StutterNative.CyclesOf(h) > 0) + " priority " + StutterNative.PriorityOf(h) + " ideal " + StutterNative.IdealOf(h) +
            " sets '" + StutterNative.SelectedSetsOf(h, cores) + "' description '" + StutterNative.DescriptionOf(h) + "' start " + StutterNative.Where(modules, StutterNative.StartAddressOf(h).ToInt64()) +
            " throttling " + StutterNative.ThreadThrottling(h));
        StutterNative.Close(h);
        IntPtr timer = StutterNative.MakeTimer();
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 50; i++)
            StutterNative.Wait(timer, 1.0);
        Say("timer " + (timer != IntPtr.Zero) + " 50 waits of 1 ms took " + sw.Elapsed.TotalMilliseconds.ToString("F0") + " ms");
        StutterNative.Close(timer);
    }

    private static void Audio()
    {
        double a = AudioSettings.dspTime;
        Thread.Sleep(200);
        double b = AudioSettings.dspTime;
        AudioConfiguration c = AudioSettings.GetConfiguration();
        int length, buffers;
        AudioSettings.GetDSPBufferSize(out length, out buffers);
        Say("audio dsp " + a.ToString("F3") + " -> " + b.ToString("F3") + " config " + c.sampleRate + " Hz buffer " + c.dspBufferSize + " x " + buffers + " driver " + AudioSettings.driverCapabilities);
    }

    // ---------------------------------------------------------------- the sampler soak

    private static volatile bool _simStop;
    private static int _jitted, _sink;

    private static void Sampler()
    {
        // The sampler's cost to the main thread: its spin rate unsampled, then sampled, nothing else running.
        StackSampler.Output = Say;
        double before = SpinRate(1500);
        StackSampler.Start(StutterNative.ThreadId());
        Thread.Sleep(300);
        double during = SpinRate(1500);
        double after = 0;
        StackSampler.Stop();
        after = SpinRate(1500);
        Say("cost spin rate unsampled " + before.ToString("F0") + " sampled " + during.ToString("F0") + " unsampled again " + after.ToString("F0") + " slower " +
            ((1 - during / ((before + after) / 2)) * 100).ToString("F1") + "%");

        uint simId = 0;
        var simReady = new ManualResetEvent(false);
        var sim = new Thread(() =>
        {
            simId = StutterNative.ThreadId();
            simReady.Set();
            while (!_simStop)
                Churn(200);
        }) { IsBackground = true, Name = "soak simulation" };
        sim.Start();
        simReady.WaitOne();

        StackSampler.Start(StutterNative.ThreadId());
        StackSampler.SetSimulationThread(simId);
        Thread.Sleep(300);

        var total = Stopwatch.StartNew();
        int gcs = GC.CollectionCount(0);
        int hitch = 0;
        while (total.Elapsed.TotalSeconds < 20)
        {
            // Hard churn: allocation, JIT, collections.
            long s0 = Stopwatch.GetTimestamp();
            Churn(400);
            GC.Collect();
            StackSampler.Hitch(++hitch, s0, Stopwatch.GetTimestamp(), 0);

            // A known sleep: the leaf must be the kernel's wait.
            long s1 = Stopwatch.GetTimestamp();
            Thread.Sleep(150);
            StackSampler.Hitch(++hitch, s1, Stopwatch.GetTimestamp(), 150);
            Say("window " + hitch + " sleep");

            // A known managed spin: the leaf must be SoakProbe.Spin.
            long s2 = Stopwatch.GetTimestamp();
            Spin(150);
            StackSampler.Hitch(++hitch, s2, Stopwatch.GetTimestamp(), 150);
            Say("window " + hitch + " spin");
            Thread.Sleep(30);
        }

        Thread.Sleep(500);
        Say("soak " + total.Elapsed.TotalSeconds.ToString("F0") + " s, collections " + (GC.CollectionCount(0) - gcs) + ", methods jitted " + _jitted + ", samples " + StackSampler.Samples);
        StackSampler.Stop();
        _simStop = true;
        sim.Join(2000);
        Say("done");
    }

    private static double SpinRate(int ms)
    {
        var sw = Stopwatch.StartNew();
        long n = 0;
        while (sw.ElapsedMilliseconds < ms)
        {
            for (int i = 0; i < 10000; i++)
                _sink += i * 7;
            n++;
        }

        return n / sw.Elapsed.TotalSeconds;
    }

    private static void Spin(int ms)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            for (int i = 0; i < 1000; i++)
                _sink += i * 3;
        }
    }

    /// <summary>Allocates and JIT-compiles for this long.</summary>
    private static void Churn(int ms)
    {
        var sw = Stopwatch.StartNew();
        var keep = new List<object>();
        while (sw.ElapsedMilliseconds < ms)
        {
            for (int i = 0; i < 200; i++)
                keep.Add(new byte[64 + (i & 255)]);
            keep.Add(string.Concat("x", keep.Count.ToString(), "y"));
            if (keep.Count > 20000)
                keep.Clear();

            var dm = new DynamicMethod("soak" + Interlocked.Increment(ref _jitted), typeof(int), new[] { typeof(int) }, typeof(SoakProbe).Module);
            ILGenerator il = dm.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldc_I4, _jitted);
            il.Emit(OpCodes.Add);
            il.Emit(OpCodes.Ret);
            var f = (Func<int, int>)dm.CreateDelegate(typeof(Func<int, int>));
            _sink += f(1);
        }
    }
}
