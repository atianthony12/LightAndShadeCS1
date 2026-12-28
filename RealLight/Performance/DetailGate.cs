using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace RealLight.Performance
{
    /// <summary>
    /// Where <see cref="DetailDistance"/> meets the game: at the calls its walks make for each building, road segment and node,
    /// in the render loop. What a handed-over cell's merged mesh holds is left out there (<see cref="FarMeshes"/>), which also
    /// spares every other mod's work on that object. With "Game default" each hook only calls through.
    /// </summary>
    /// <remarks>
    /// The buildings' two walks go through <see cref="FarBuildings.Render"/>, which asks here first; the networks' walk
    /// (NetManager.EndRenderingImpl, one call for the segments, one for the nodes) through <see cref="Segment"/> and
    /// <see cref="Node"/>. Those also remember how far away the road being drawn is: Intersection Marking Tool draws its
    /// markings from inside the call, and <see cref="ImtFar"/> leaves the far ones out (<see cref="HidesMarking"/>).
    /// </remarks>
    public static class DetailGate
    {
        private const float ReportEverySeconds = 30f;

        /// <summary>The patches are in (PerfPatcher).</summary>
        public static bool Patched;

        // The networks' walk's calls swapped (1 + 1 expected).
        private static int _segmentCalls, _nodeCalls;

        private static bool _was, _cityOpen, _censusSaid;
        private static DetailDistance.Limits _limits;
        private static Vector3 _eye, _focus;
        private static float _nextReport;

        // The road being drawn through us now, and how far away it counts as.
        private static bool _inRoad;
        private static float _roadDistance;

        // The building being drawn is in its cell's merged mesh: only its props and icon are wanted.
        private static bool _meshesMerged;

        /// <summary>Everything the distances need was found.</summary>
        public static bool Hooked
        {
            get { return Patched && RenderLoop.Hooked && _segmentCalls == 1 && _nodeCalls == 1 && FarBuildings.Replaced == 2; }
        }

        /// <summary>For the log, when something was not.</summary>
        public static string Calls()
        {
            return "calls found in the game's walks: segments " + _segmentCalls + ", nodes " + _nodeCalls + ", buildings " + FarBuildings.Replaced +
                   " (1, 1 and 2 expected), the render loop hooked " + RenderLoop.Hooked;
        }

        // ---------------------------------------------------------------- the city and the render loop

        public static void CityOpened()
        {
            _cityOpen = true;
            _was = _censusSaid = false;
            PerfPatcher.HookAdaptiveRoads();
            FarMeshes.Reset();
            Log.Msg("detail distance: " + (Hooked ? DetailDistance.Describe() : "not hooked, the game's own distances"));
        }

        public static void CityClosed()
        {
            _cityOpen = false;
            EndLoop();
            FarMeshes.Reset();
        }

        /// <summary>Before the game's render loop: this frame's distances, and where they are measured from.</summary>
        public static void BeginLoop()
        {
            EndLoop();
            Camera camera = _cityOpen && DetailDistance.On ? GameCamera.Get() : null;
            bool on = camera != null;
            if (on != _was)
            {
                _was = on;
                FarMeshes.Reset();
                _nextReport = Time.realtimeSinceStartup + ReportEverySeconds;
                if (on && !_censusSaid)
                {
                    _censusSaid = true;
                    Log.Msg(FarMeshes.RoadsWithoutLowDetail());
                }
            }

            ImtFar.BeginLoop(on);
            if (!on)
                return;

            _limits = DetailDistance.Set;
            _eye = camera.transform.position;
            CameraController controller = GameCamera.Controller;
            _focus = controller == null ? _eye : controller.m_currentPosition;
            FarMeshes.BeginLoop(_limits, _focus);
        }

        public static void EndLoop()
        {
            _inRoad = false;
            _meshesMerged = false;
            ImtFar.EndLoop();
            if (!FarMeshes.Active)
                return;
            FarMeshes.EndLoop();
            if (Time.realtimeSinceStartup < _nextReport)
                return;
            _nextReport = Time.realtimeSinceStartup + ReportEverySeconds;
            Log.Msg(FarMeshes.Status());
        }

        // ---------------------------------------------------------------- the walks

        /// <summary>
        /// A building of the walks (FarBuildings.Render), while the distances are on. True = nothing more to do: it is in its
        /// cell's merged mesh, and what is not in there (props seen from afar, a problem icon) has been drawn.
        /// </summary>
        public static bool TakesBuilding(ref Building data, RenderManager.CameraInfo cameraInfo, ushort id, int layerMask)
        {
            if ((data.m_flags & (global::Building.Flags.Created | global::Building.Flags.Deleted | global::Building.Flags.Hidden)) != global::Building.Flags.Created)
                return false;
            BuildingInfo info = data.Info;
            if (info == null)
                return false;
            int part = FarMeshes.Building(ref data, id, info, layerMask);
            if (part == FarMeshes.Draw)
                return false;
            if (part == FarMeshes.Skip)
                return true;

            _meshesMerged = true;
            try
            {
                data.RenderInstance(cameraInfo, id, layerMask);
            }
            finally
            {
                _meshesMerged = false;
            }

            return true;
        }

        /// <summary>In place of NetSegment.RenderInstance(cameraInfo, segmentID, layerMask) in the networks' walk.</summary>
        public static void Segment(ref NetSegment data, RenderManager.CameraInfo cameraInfo, ushort id, int layerMask)
        {
            if (FarMeshes.Active && data.m_flags != NetSegment.Flags.None &&
                !EnterRoad(data.Info, true, data.m_problems.IsNotNone, data.m_bounds, ref layerMask))
                return;
            try
            {
                data.RenderInstance(cameraInfo, id, layerMask);
            }
            finally
            {
                _inRoad = false;
            }
        }

        /// <summary>In place of NetNode.RenderInstance(cameraInfo, nodeID, layerMask) in the networks' walk.</summary>
        public static void Node(ref NetNode data, RenderManager.CameraInfo cameraInfo, ushort id, int layerMask)
        {
            if (FarMeshes.Active && data.m_flags != NetNode.Flags.None &&
                !EnterRoad(data.Info, (data.m_flags & NetNode.Flags.Bend) != 0, data.m_problems.IsNotNone, data.m_bounds, ref layerMask))
                return;
            try
            {
                data.RenderInstance(cameraInfo, id, layerMask);
            }
            finally
            {
                _inRoad = false;
            }
        }

        /// <summary>
        /// False = leave the segment or node out. Never for its distance alone, only once its cell's merged mesh draws it;
        /// layerMask is then what is not in there.
        /// </summary>
        private static bool EnterRoad(NetInfo info, bool asSegment, bool icon, Bounds bounds, ref int layerMask)
        {
            float eye = Mathf.Sqrt(bounds.SqrDistance(_eye));
            if (info != null)
            {
                layerMask = FarMeshes.Net(info, asSegment, icon, eye, layerMask);
                if (layerMask == 0)
                    return false;
            }

            _roadDistance = DetailDistance.Distance(eye, Mathf.Sqrt(bounds.SqrDistance(_focus)));
            _inRoad = true;
            return true;
        }

        /// <summary>
        /// Past the distance markings are drawn at: by the road being drawn now, or by the marking's own place when it is asked
        /// for apart from the walk.
        /// </summary>
        public static bool HidesMarking(Vector3 position)
        {
            return FarMeshes.Active && _limits.HidesMarking(_inRoad ? _roadDistance
                : DetailDistance.Distance(Vector3.Distance(position, _eye), Vector3.Distance(position, _focus)));
        }

        // ---------------------------------------------------------------- the patches

        /// <summary>RenderGroup.Render(CameraInfo), only called by the render loop: the cell's masks are set, not read yet.</summary>
        public static void GroupPostfix(RenderGroup __instance, RenderManager.CameraInfo cameraInfo, bool __result)
        {
            if (__result && FarMeshes.Active)
                FarMeshes.AfterGroup(__instance, cameraInfo);
        }

        /// <summary>BuildingAI.RenderMeshes: not for a building that is in its cell's merged mesh.</summary>
        public static bool MeshesPrefix()
        {
            return !_meshesMerged;
        }

        public static MethodInfo GroupTarget()
        {
            MethodInfo m = typeof(RenderGroup).GetMethod("Render", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly,
                null, new[] { typeof(RenderManager.CameraInfo) }, null);
            return m != null && m.ReturnType == typeof(bool) && m.GetParameters()[0].Name == "cameraInfo" ? m : null;
        }

        public static MethodInfo MeshesTarget()
        {
            return typeof(BuildingAI).GetMethod("RenderMeshes", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly, null,
                new[] { typeof(RenderManager.CameraInfo), typeof(ushort), typeof(Building).MakeByRefType(), typeof(int), typeof(RenderManager.Instance).MakeByRefType() }, null);
        }

        /// <summary>NetManager.EndRenderingImpl: the walk's call for a segment and for a node, each swapped for ours (same stack).</summary>
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var list = new List<CodeInstruction>(instructions);
            _segmentCalls = Swap(list, typeof(NetSegment), "Segment");
            _nodeCalls = Swap(list, typeof(NetNode), "Node");
            return list;
        }

        private static int Swap(List<CodeInstruction> list, System.Type type, string ours)
        {
            MethodInfo game = type.GetMethod("RenderInstance", BindingFlags.Public | BindingFlags.Instance, null,
                new[] { typeof(RenderManager.CameraInfo), typeof(ushort), typeof(int) }, null);
            int n = 0;
            foreach (CodeInstruction c in list)
            {
                if (game == null || (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) || !Equals(c.operand, game))
                    continue;
                c.opcode = OpCodes.Call;
                c.operand = PerfPatcher.Find(typeof(DetailGate), ours);
                n++;
            }

            return n;
        }
    }
}
