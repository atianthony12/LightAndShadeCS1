using System;
using System.Collections.Generic;
using System.Text;

namespace RealLight.Performance
{
    /// <summary>
    /// The numbers in plain words: what limits the frame rate here, and what the culprit test
    /// found. PURE (tools/test-performance-verdict.ps1 runs it on made-up numbers).
    /// </summary>
    public static class Verdict
    {
        /// <summary>A frame this quick (50 fps) is not a problem to diagnose.</summary>
        public const double SmoothMs = 20.0;

        public static string ForLive(Snapshot s)
        {
            if (s == null || s.Frames == 0)
                return "Measuring...";

            var lines = new List<string>();

            if (s.FrameMs <= SmoothMs)
            {
                lines.Add("Smooth here (" + F0(s.Fps) + " fps). Look at a place where it slows down.");
            }
            else
            {
                double wait = s.WaitSplit ? s.WaitMs : 0;
                double render = s.RenderMeasured ? s.RenderMs : 0;
                double cameras = s.CamerasMs + s.AfterMs;
                double scripts = s.ScriptsMs + s.LateMs;

                if (s.WaitSplit && wait >= 0.4 * s.FrameMs)
                {
                    lines.Add("The graphics card is the limit: the CPU waits " + F0(wait) + " ms a frame for it.");
                }
                else if (render >= cameras && render >= scripts)
                {
                    lines.Add("The game's own drawing code is the limit (" + F0(render) + " of " + F0(s.FrameMs) + " ms). Biggest: " +
                              Biggest(s, 2) + ".");
                }
                else if (cameras >= scripts)
                {
                    lines.Add("Unity's drawing step is the limit (" + F0(cameras) + " of " + F0(s.FrameMs) +
                              " ms): draw calls and shadows, or waiting for the graphics card. Run the test to tell which.");
                }
                else
                {
                    lines.Add("Scripts take " + F0(scripts) + " of " + F0(s.FrameMs) + " ms" +
                              (s.WaitSplit ? "" : " (with the wait for the graphics card)") + ": a mod or the game's own updates.");
                }
            }

            if (!s.SimPaused && s.SimBusy >= 0.9)
                lines.Add("The simulation is flat out (" + F0(s.SimBusy * 100) + "% of a core): the city runs slower than its speed. " +
                          "That is apart from the frame rate.");

            return string.Join("\n", lines.ToArray());
        }

        private static string Biggest(Snapshot s, int count)
        {
            List<SystemTime> list = s.SystemsByTime();
            var names = new List<string>();
            for (int i = 0; i < list.Count && names.Count < count; i++)
            {
                if (list[i].Ms >= 0.5)
                    names.Add(list[i].Name.ToLowerInvariant() + " " + F0(list[i].Ms) + " ms");
            }

            if (s.GroupsMs >= 0.5 && names.Count < count)
                names.Add("far LOD groups " + F0(s.GroupsMs) + " ms");

            return names.Count > 0 ? string.Join(", ", names.ToArray()) : "spread thin";
        }

        /// <summary>The steps that saved real time, the most first, and what that means.</summary>
        public static string ForTest(TestResult result)
        {
            StepResult b = result != null ? result.Baseline() : null;
            if (b == null)
                return "No result yet.";

            var lines = new List<string>();
            double threshold = Math.Max(1.0, b.FrameMs * 0.05);
            List<StepResult> found = new List<StepResult>();
            foreach (StepResult r in result.BySaving())
            {
                if (b.FrameMs - r.FrameMs >= threshold)
                    found.Add(r);
            }

            if (found.Count == 0)
            {
                lines.Add("Nothing on its own makes a big difference here: the cost is spread over everything.");
            }
            else
            {
                StepResult top = found[0];
                lines.Add("Biggest: " + TestResult.Label(top.Step).ToLowerInvariant() + " saves " + F0(b.FrameMs - top.FrameMs) +
                          " ms a frame (" + F1(b.Fps) + " -> " + F1(top.Fps) + " fps). " + Meaning(top.Step) + " " + Where(b, top));
                if (found.Count > 1)
                {
                    var rest = new List<string>();
                    for (int i = 1; i < found.Count && i < 4; i++)
                        rest.Add(TestResult.Label(found[i].Step).ToLowerInvariant().Replace("without ", "") + " " + F0(b.FrameMs - found[i].FrameMs) + " ms");
                    lines.Add("Then: " + string.Join(", ", rest.ToArray()) + ".");
                }
            }

            if (result.Drift() > 0.15)
                lines.Add("The view changed while it ran (the two baselines are " + F0(result.Drift() * 100) +
                          "% apart): run it again for surer numbers.");
            if (result.Stopped != null)
                lines.Add("Stopped early: " + result.Stopped + ".");

            return string.Join("\n", lines.ToArray());
        }

        private static string Meaning(TestStep step)
        {
            switch (step)
            {
                case TestStep.NoShadows: return "Shadows draw most things a second time.";
                case TestStep.NoVehicles:
                case TestStep.NoCitizens: return "The agents themselves cost a lot here.";
                case TestStep.SimPaused: return "The simulation competes with drawing for the CPU.";
                case TestStep.NoBuildings: return "Buildings (with their props) are the main cost.";
                case TestStep.NoNetworks: return "Roads (with their props) are the main cost.";
                case TestStep.NoProps: return "Free-standing props are the main cost.";
                case TestStep.NoTrees: return "Trees are the main cost.";
            }

            return "";
        }

        /// <summary>Whether the saving came out of the game's own code or Unity's drawing step.</summary>
        private static string Where(StepResult baseline, StepResult step)
        {
            double code = baseline.RenderMs - step.RenderMs;
            double draw = baseline.CameraMs - step.CameraMs;
            if (code <= 0.5 && draw <= 0.5)
                return "";
            return code >= draw ? "Mostly in the game's own drawing code." : "Mostly in Unity's drawing step.";
        }

        private static string F0(double v)
        {
            return Snapshot.F(v, 0);
        }

        private static string F1(double v)
        {
            return Snapshot.F(v, 1);
        }
    }
}
