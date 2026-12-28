using System;
using System.Reflection;
using HarmonyLib;

namespace RealLight.Performance
{
    /// <summary>
    /// Adaptive Roads' "AntiFlickering" patch froze whole frames (found 2026-12-27: 170 ms of a 290 ms frame for one junction).
    /// It lifts a junction's mesh a little by the order of its segments, and counts them with Index(segmentIndex, nodeID), one
    /// step for each number under segmentIndex. But its transpiler passes the address of an argument that is a reference
    /// already (Ldarga on "ref RenderManager.Instance data"), so segmentIndex is read from whatever lies on the stack there:
    /// a leftover decimal number read as a whole one is tens of millions of steps, several times for each such junction in view.
    /// </summary>
    /// <remarks>
    /// What lies there depends on which methods stand between the junction and the game's walk, and <see cref="DetailGate"/>
    /// is one of them: without this our own hook can bring the freeze out. A node has 8 segments and NetNode.GetSegment gives 0
    /// past them, so counting to 8 gives the very number counting further would: nothing drawn changes.
    /// </remarks>
    public static class AdaptiveRoadsGuard
    {
        /// <summary>A node's segments: NetNode.GetSegment is 0 from here on.</summary>
        public const int Segments = 8;

        private static bool _lookedUp;

        /// <summary>Once, in the first city: every mod is loaded by then.</summary>
        public static void LookUp(string harmonyId)
        {
            if (_lookedUp)
                return;
            _lookedUp = true;
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name == "AdaptiveRoads")
                    Hook(new Harmony(harmonyId), assembly);
            }
        }

        public static void Forget()
        {
            _lookedUp = false;
        }

        /// <summary>True = the count is capped now.</summary>
        public static bool Hook(Harmony harmony, Assembly adaptiveRoads)
        {
            try
            {
                MethodInfo index = Target(adaptiveRoads);
                if (index == null)
                {
                    Log.Msg("adaptive roads: its AntiFlickering count is not the one known to freeze frames; left as it is");
                    return false;
                }

                harmony.Patch(index, prefix: new HarmonyMethod(PerfPatcher.Find(typeof(AdaptiveRoadsGuard), "IndexPrefix")));
                Log.Msg("adaptive roads: its AntiFlickering count stops at a junction's " + Segments + " segments (it could run for millions of steps and freeze frames)");
                return true;
            }
            catch (Exception e)
            {
                Log.Error("adaptive roads: its AntiFlickering count could not be capped; frames may freeze near junctions of its roads.", e);
                return false;
            }
        }

        /// <summary>RenderInstance.Index(int segmentIndex, ushort nodeID), or null when it is not there as known.</summary>
        public static MethodInfo Target(Assembly adaptiveRoads)
        {
            Type patch = adaptiveRoads.GetType("AdaptiveRoads.Patches.Node.AntiFlickering.RenderInstance", false);
            MethodInfo index = patch == null ? null : patch.GetMethod("Index", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                null, new[] { typeof(int), typeof(ushort) }, null);
            return index != null && index.ReturnType == typeof(int) && index.GetParameters()[0].Name == "segmentIndex" ? index : null;
        }

        public static void IndexPrefix(ref int segmentIndex)
        {
            if (segmentIndex > Segments)
                segmentIndex = Segments;
        }
    }
}
