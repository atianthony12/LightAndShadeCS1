using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RealLight.Performance
{
    /// <summary>
    /// What the kinds of thing in a city are, as the game's render loop draws them: each
    /// IRenderableManager falls in one (RenderProbe.CategoryOf). By VALUE, append only: the
    /// culprit test's skip mask is a bit per category.
    /// </summary>
    public enum Category
    {
        Other = 0,
        Buildings = 1,
        Props = 2,
        Trees = 3,
        Networks = 4,
        Vehicles = 5,
        Citizens = 6,
        Terrain = 7,
        Water = 8,
    }

    /// <summary>One system of the game's render loop over a window: its time and the draws the game counted for it.</summary>
    public sealed class SystemTime
    {
        public string Name;
        public Category Category;

        /// <summary>Main-thread milliseconds a frame in BeginRendering + EndRendering.</summary>
        public double Ms;

        /// <summary>The game's own DrawCallData, a frame: meshes drawn one by one, LOD meshes, LOD batches.</summary>
        public double DefaultCalls, LodCalls, BatchedCalls;
    }

    /// <summary>A camera's own render, OnPreCull to OnPostRender: Unity's culling, shadows and draw submission.</summary>
    public sealed class CameraTime
    {
        public string Name;
        public double Ms;
    }

    /// <summary>A simulation manager's step on the simulation thread (the game's ThreadProfiler).</summary>
    public sealed class SimTime
    {
        public string Name;
        public double Ms;
    }

    /// <summary>
    /// The numbers of one measuring window (about two seconds), averaged a frame. PURE: no engine
    /// types, so Verdict can be tested offline. Every time is main-thread milliseconds unless it
    /// says otherwise.
    /// </summary>
    public sealed class Snapshot
    {
        public int Frames;
        public double Seconds;
        public double FrameMs;
        public double SlowestMs;

        public double Fps
        {
            get { return FrameMs > 0 ? 1000.0 / FrameMs : 0; }
        }

        /// <summary>True when the frame-start marker ran before the game's scripts, so the wait could be split from them.</summary>
        public bool WaitSplit;

        /// <summary>Previous frame's end to this frame's first script: the GPU/driver/vsync wait (Present). 0 unless WaitSplit.</summary>
        public double WaitMs;

        /// <summary>Every Update before the game's render loop (the game's and the mods'); with WaitSplit false it holds the wait too.</summary>
        public double ScriptsMs;

        /// <summary>False when the render loop could not be patched (no Harmony): RenderMs and Systems are then empty.</summary>
        public bool RenderMeasured;

        /// <summary>RenderManager.LateUpdate: the game's own C# deciding what to draw, and handing it to Unity.</summary>
        public double RenderMs;

        /// <summary>Of RenderMs: the far LOD groups (RenderGroup / MegaRenderGroup), the light effects.</summary>
        public double GroupsMs, LightsMs;

        public readonly List<SystemTime> Systems = new List<SystemTime>();

        /// <summary>From the render loop's end to the first camera: the other LateUpdates.</summary>
        public double LateMs;

        public readonly List<CameraTime> Cameras = new List<CameraTime>();

        /// <summary>The rest of the frame after the first camera: image effects, the UI, between cameras.</summary>
        public double AfterMs;

        // The simulation thread.
        public bool SimPaused;
        public int SimSpeed;
        /// <summary>
        /// SimStepMs is the profiler's: one SimulationManager.SimulationStep call, a TICK, which runs
        /// several game frames at higher speeds (its loop's IL). SimStepsPerSecond counts game
        /// frames, SimTicksPerSecond the calls.
        /// </summary>
        public double SimStepMs, SimPeakMs, SimStepsPerSecond, SimTicksPerSecond;
        public readonly List<SimTime> SimSystems = new List<SimTime>();

        /// <summary>The near props' draws and their batching; null when they were not counted (batching off and the panel closed).</summary>
        public PropStats Props;

        /// <summary>The networks' drawing in parts (NetProbe); null unless the panel was open.</summary>
        public NetStats Roads;


        /// <summary>The networks' systems' time a frame (the game's NetManager; not Adaptive Roads' own renderable).</summary>
        public double NetworksMs
        {
            get { return CategoryMs(Category.Networks); }
        }

        /// <summary>The buildings' system's time a frame (the game's BuildingManager).</summary>
        public double BuildingsMs
        {
            get { return CategoryMs(Category.Buildings); }
        }

        private double CategoryMs(Category category)
        {
            double sum = 0;
            foreach (SystemTime s in Systems)
            {
                if (s.Category == category)
                    sum += s.Ms;
            }

            return sum;
        }

        /// <summary>How much of one core the simulation thread keeps busy, 0..1.</summary>
        public double SimBusy
        {
            get { return SimTicksPerSecond * SimStepMs / 1000.0; }
        }

        /// <summary>Sum of the cameras' own renders.</summary>
        public double CamerasMs
        {
            get
            {
                double sum = 0;
                foreach (CameraTime c in Cameras)
                    sum += c.Ms;
                return sum;
            }
        }

        /// <summary>The systems by time, the biggest first.</summary>
        public List<SystemTime> SystemsByTime()
        {
            var list = new List<SystemTime>(Systems);
            list.Sort((a, b) => b.Ms.CompareTo(a.Ms));
            return list;
        }

        /// <summary>The draws the game counted, a frame, summed over every system of one category.</summary>
        public double DrawsOf(Category category)
        {
            double sum = 0;
            foreach (SystemTime s in Systems)
            {
                if (s.Category == category)
                    sum += s.DefaultCalls + s.LodCalls + s.BatchedCalls;
            }

            return sum;
        }

        public double TotalDraws()
        {
            double sum = 0;
            foreach (SystemTime s in Systems)
                sum += s.DefaultCalls + s.LodCalls + s.BatchedCalls;
            return sum;
        }

        /// <summary>The log's line: everything, on one line, invariant numbers.</summary>
        public string Describe()
        {
            var sb = new StringBuilder();
            sb.Append(F(Fps, 1)).Append(" fps, ").Append(F(FrameMs, 1)).Append(" ms a frame (slowest ").Append(F(SlowestMs, 0))
              .Append("), ").Append(Frames).Append(" frames in ").Append(F(Seconds, 1)).Append(" s | ");
            if (WaitSplit)
                sb.Append("wait ").Append(F(WaitMs, 1)).Append(", scripts ").Append(F(ScriptsMs, 1));
            else
                sb.Append("wait+scripts ").Append(F(ScriptsMs, 1));
            sb.Append(" | render code ").Append(RenderMeasured ? F(RenderMs, 1) : "n/a");
            if (RenderMeasured)
            {
                sb.Append(" (");
                bool first = true;
                foreach (SystemTime s in SystemsByTime())
                {
                    if (s.Ms < 0.05 && s.DefaultCalls + s.LodCalls + s.BatchedCalls < 1)
                        continue;
                    if (!first)
                        sb.Append(", ");
                    first = false;
                    sb.Append(s.Name).Append(' ').Append(F(s.Ms, 2)).Append(" ms/")
                      .Append(F(s.DefaultCalls, 0)).Append('+').Append(F(s.LodCalls, 0)).Append('+').Append(F(s.BatchedCalls, 0));
                }

                sb.Append(first ? "" : ", ").Append("LOD groups ").Append(F(GroupsMs, 2)).Append(", lights ").Append(F(LightsMs, 2)).Append(')');
            }

            sb.Append(" | late ").Append(F(LateMs, 1)).Append(" | cameras");
            foreach (CameraTime c in Cameras)
                sb.Append(' ').Append(c.Name).Append('=').Append(F(c.Ms, 1));
            sb.Append(" | after ").Append(F(AfterMs, 1));
            sb.Append(" | sim ").Append(SimPaused ? "PAUSED" : "x" + SimSpeed).Append(' ').Append(F(SimStepMs, 2)).Append(" ms/step (peak ")
              .Append(F(SimPeakMs, 1)).Append("), ").Append(F(SimStepsPerSecond, 0)).Append(" frames/s in ").Append(F(SimTicksPerSecond, 0)).Append(" ticks/s, busy ").Append(F(SimBusy * 100, 0)).Append('%');
            if (SimSystems.Count > 0)
            {
                sb.Append(" (");
                for (int i = 0; i < SimSystems.Count; i++)
                    sb.Append(i > 0 ? ", " : "").Append(SimSystems[i].Name).Append(' ').Append(F(SimSystems[i].Ms, 2));
                sb.Append(')');
            }

            if (Props != null)
                sb.Append(" | props: ").Append(Props.Describe(0));
            if (Roads != null)
                sb.Append(" | ").Append(Roads.Describe(NetworksMs));

            return sb.ToString();
        }

        public static string F(double value, int decimals)
        {
            return value.ToString("F" + decimals, CultureInfo.InvariantCulture);
        }
    }
}
