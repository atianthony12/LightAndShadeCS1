using System.Collections.Generic;
using System.Text;

namespace RealLight.Performance
{
    /// <summary>What the culprit test takes away in a step. By VALUE, append only (the log names them).</summary>
    public enum TestStep
    {
        Baseline = 0,
        NoShadows = 1,
        NoVehicles = 2,
        NoCitizens = 3,
        NoProps = 4,
        NoTrees = 5,
        NoBuildings = 6,
        NoNetworks = 7,
        SimPaused = 8,
        BaselineAgain = 9,
    }

    /// <summary>One step's measurement: the frame and two of its parts, averaged a frame. PURE.</summary>
    public sealed class StepResult
    {
        public TestStep Step;
        public int Frames;
        public double FrameMs, RenderMs, CameraMs;

        public double Fps
        {
            get { return FrameMs > 0 ? 1000.0 / FrameMs : 0; }
        }
    }

    /// <summary>A finished (or stopped) culprit test. PURE.</summary>
    public sealed class TestResult
    {
        public readonly List<StepResult> Steps = new List<StepResult>();

        /// <summary>Why it stopped early, or null when every step ran.</summary>
        public string Stopped;

        /// <summary>The baseline: the two baseline steps' mean when both ran (the city drifts while it runs).</summary>
        public StepResult Baseline()
        {
            StepResult first = Find(TestStep.Baseline), again = Find(TestStep.BaselineAgain);
            if (first == null)
                return again;
            if (again == null)
                return first;

            return new StepResult
            {
                Step = TestStep.Baseline,
                Frames = first.Frames + again.Frames,
                FrameMs = (first.FrameMs + again.FrameMs) / 2,
                RenderMs = (first.RenderMs + again.RenderMs) / 2,
                CameraMs = (first.CameraMs + again.CameraMs) / 2,
            };
        }

        /// <summary>How far the two baselines are apart, as a share of their mean: the test's noise.</summary>
        public double Drift()
        {
            StepResult first = Find(TestStep.Baseline), again = Find(TestStep.BaselineAgain);
            if (first == null || again == null)
                return 0;
            double mean = (first.FrameMs + again.FrameMs) / 2;
            return mean > 0 ? System.Math.Abs(first.FrameMs - again.FrameMs) / mean : 0;
        }

        public StepResult Find(TestStep step)
        {
            foreach (StepResult r in Steps)
            {
                if (r.Step == step)
                    return r;
            }

            return null;
        }

        /// <summary>The steps that take something away, by the milliseconds a frame they saved, the most first.</summary>
        public List<StepResult> BySaving()
        {
            var list = new List<StepResult>();
            foreach (StepResult r in Steps)
            {
                if (r.Step != TestStep.Baseline && r.Step != TestStep.BaselineAgain)
                    list.Add(r);
            }

            StepResult b = Baseline();
            double baseMs = b != null ? b.FrameMs : 0;
            list.Sort((x, y) => (baseMs - y.FrameMs).CompareTo(baseMs - x.FrameMs));
            return list;
        }

        public static string Label(TestStep step)
        {
            switch (step)
            {
                case TestStep.Baseline: return "As it is";
                case TestStep.NoShadows: return "Without shadows";
                case TestStep.NoVehicles: return "Without vehicles";
                case TestStep.NoCitizens: return "Without citizens";
                case TestStep.NoProps: return "Without free props";
                case TestStep.NoTrees: return "Without trees";
                case TestStep.NoBuildings: return "Without buildings";
                case TestStep.NoNetworks: return "Without roads";
                case TestStep.SimPaused: return "Simulation paused";
                case TestStep.BaselineAgain: return "As it is, again";
            }

            return step.ToString();
        }

        public string Describe()
        {
            var sb = new StringBuilder();
            StepResult b = Baseline();
            sb.Append(Stopped != null ? "STOPPED (" + Stopped + ")" : "done").Append(", drift ").Append(Snapshot.F(Drift() * 100, 0)).Append('%');
            foreach (StepResult r in Steps)
            {
                sb.Append(" | ").Append(r.Step).Append(' ').Append(Snapshot.F(r.FrameMs, 1)).Append(" ms (").Append(Snapshot.F(r.Fps, 1))
                  .Append(" fps, render code ").Append(Snapshot.F(r.RenderMs, 1)).Append(", main camera ").Append(Snapshot.F(r.CameraMs, 1))
                  .Append(", ").Append(r.Frames).Append(" frames)");
                if (b != null && r.Step != TestStep.Baseline && r.Step != TestStep.BaselineAgain)
                    sb.Append(" saves ").Append(Snapshot.F(b.FrameMs - r.FrameMs, 1));
            }

            return sb.ToString();
        }
    }
}
