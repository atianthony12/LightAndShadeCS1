using System;
using System.Collections;
using System.Diagnostics;
using System.Reflection;
using ColossalFramework;
using UnityEngine;

namespace RealLight.Performance
{
    /// <summary>
    /// Intersection Marking Tool's markings drawn past the game's 1000 m road limit (2026-11-01; the
    /// author: "When I zoom out IMT decorations/props/etc everything just disappears").
    /// <para>
    /// Why they go (IL / decompiled, 2026-11-01): IMT draws every marking from POSTFIXES on the private
    /// NetSegment.RenderInstance(5 args) and NetNode.RenderInstance(7 args). The game calls those only
    /// for nodes and segments in a render group whose RenderGroup.m_instanceMask is set, and
    /// RenderGroup.Render sets it only while the camera is within the layer's m_maxInstanceDistance of
    /// the group's bounds -- which NetSegment / NetNode.PopulateGroupData set to a FIXED 1000 m. Past
    /// that the roads are the group's combined mesh and IMT is never asked. IMT's lines, fillers and
    /// crosswalks add nothing to that mesh (their PopulateGroupData are empty); its props do, which
    /// raises the instance distance of their own groups only. On top, IMT's own RenderDistance
    /// (default 700, slider up to 10,000 m) cuts with CameraInfo.CheckRenderDistance (a sphere of
    /// 0.55 x the distance, centred 0.45 x ahead).
    /// </para>
    /// <para>
    /// What this does: tiny postfixes stamp each node and segment the game did draw this frame; a
    /// postfix (last) on NetManager.EndRenderingImpl then walks IMT's markings and, for each one NOT
    /// stamped, in view (the game's own bounds test and layer gate) and within IMT's RenderDistance,
    /// calls IMT's own MarkingManager.Render with the position the game would have given it (segment:
    /// the middle of its two nodes; node: its position). IMT's code does the rest (LOD0 / LOD1 by its
    /// own LOD distances), so IMT's Render Distance slider becomes the real limit. IMT's Render reads
    /// nothing of the instance but m_position and m_nextInstance (checked).
    /// </para>
    /// Alt+Shift+F9 or the panel's button switch it, each switch logging the last window (the A/B).
    /// </summary>
    public static class ImtFar
    {
        public static bool Enabled { get; private set; }

        /// <summary>A city is loaded (ModController).</summary>
        public static bool Allowed;

        /// <summary>All three patches are in: without the stamps, the far pass would draw everything twice.</summary>
        public static bool Hooked;

        /// <summary>IMT's managers and Render were found in this city.</summary>
        public static bool Found
        {
            get { return _found; }
        }

        /// <summary>IMT's own Render Distance, as last read (m).</summary>
        public static float ImtRenderDistance
        {
            get { return _distance; }
        }

        private delegate void RenderFn(RenderManager.CameraInfo cameraInfo, ushort id, ref RenderManager.Instance data);

        /// <summary>One of IMT's two managers (nodes, segments).</summary>
        private sealed class Side
        {
            public string TypeName;
            public PropertyInfo Exist, Instance, Markings;
            public MethodInfo Render;
            public object Manager;
            public RenderFn Draw;
            public ushort[] Ids = new ushort[0];
            public int Count;
        }

        private static readonly Side Nodes = new Side { TypeName = "IMT.Manager.NodeMarkingManager" };
        private static readonly Side Segments = new Side { TypeName = "IMT.Manager.SegmentMarkingManager" };

        // The render pass each node / segment was last drawn by the game in (0 = never).
        private static readonly int[] NodePass = new int[65536];
        private static readonly int[] SegmentPass = new int[65536];
        private static int _pass = 1;

        private static bool _lookedUp, _found, _warned;
        private static SavedFloat _imtRenderDistance;
        private static float _distance;
        private static float _nextRefresh;

        // The window's counts (Report / TakeCounts).
        private static int _frames;
        private static long _farSegments, _farNodes, _looked, _ticks;
        private static float _nextReport;

        public static void Restore(bool on)
        {
            Enabled = on;
        }

        public static void SetEnabled(bool on, string why)
        {
            if (on == Enabled)
                return;

            Snapshot last = FrameRecorder.Latest;
            if (last != null)
                Log.Msg("imt far: before switching " + (on ? "ON" : "OFF") + ", " + TreeInstancer.Describe(last) + " | " + TakeCounts());

            Enabled = on;
            Log.Msg("imt far: " + (on ? "ON" : "OFF") + " (" + why + "): IMT's markings past the game's 1000 m road distance " +
                    (on ? "drawn up to IMT's Render Distance (" + _distance.ToString("F0") + " m)" : "left out, as the game has it"));
            PerfSettings.Values.ImtFar = on;
            PerfSettings.Save();
        }

        /// <summary>A city has loaded: find IMT and say what is there.</summary>
        public static void Begin()
        {
            Allowed = true;
            _nextRefresh = 0f;
            _nextReport = Time.realtimeSinceStartup + 10f;
            Refresh();
            Log.Msg("imt far: " + (Enabled ? "ON" : "off") + " in this city; hooked " + Hooked + ", IMT " + (_found ? "found" : "NOT found") +
                    (_found ? ", " + Segments.Count + " segment and " + Nodes.Count + " node markings, IMT's Render Distance " + _distance.ToString("F0") + " m" : ""));
            if (_found && Enabled && _distance <= 1000f)
                Log.Msg("imt far: IMT's Render Distance is " + _distance.ToString("F0") + " m, so nothing past ~1 km shows yet: raise it in IMT's options (up to 10,000 m)");
        }

        /// <summary>The city has gone: IMT makes new managers in the next one.</summary>
        public static void Clear()
        {
            Allowed = false;
            Nodes.Manager = Segments.Manager = null;
            Nodes.Draw = Segments.Draw = null;
            Nodes.Count = Segments.Count = 0;
        }

        /// <summary>The Harmony patches were taken off: IMT is looked for (and hooked) again at the next city.</summary>
        public static void Forget()
        {
            _lookedUp = false;
        }

        // ---------------------------------------------------------------- the patches' targets

        public static MethodInfo SegmentTarget()
        {
            return Private(typeof(NetSegment), 5, "segmentID");
        }

        public static MethodInfo NodeTarget()
        {
            return Private(typeof(NetNode), 7, "nodeID");
        }

        public static MethodInfo EndTarget()
        {
            return typeof(NetManager).GetMethod("EndRenderingImpl", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly,
                null, new[] { typeof(RenderManager.CameraInfo) }, null);
        }

        /// <summary>The one private RenderInstance with this many parameters, the second named so (what IMT patches).</summary>
        private static MethodInfo Private(Type type, int count, string idName)
        {
            MethodInfo found = null;
            foreach (MethodInfo m in type.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (m.Name != "RenderInstance")
                    continue;
                ParameterInfo[] p = m.GetParameters();
                if (p.Length != count || p[1].Name != idName || p[1].ParameterType != typeof(ushort))
                    continue;
                if (found != null)
                    return null;
                found = m;
            }

            return found;
        }

        // ---------------------------------------------------------------- the patches

        /// <summary>The game drew this segment's details this pass (IMT's postfix ran or will).</summary>
        public static void SegmentPostfix(ushort segmentID)
        {
            SegmentPass[segmentID] = _pass;
        }

        public static void NodePostfix(ushort nodeID)
        {
            NodePass[nodeID] = _pass;
        }

        /// <summary>After the game's networks: the markings it did not ask IMT for.</summary>
        public static void EndPostfix(RenderManager.CameraInfo cameraInfo)
        {
            int pass = _pass;
            _pass = pass == int.MaxValue ? 1 : pass + 1;

            if (!Enabled || !Allowed || !Hooked || cameraInfo == null)
                return;

            try
            {
                Far(cameraInfo, pass);
            }
            catch (Exception e)
            {
                if (!_warned)
                {
                    _warned = true;
                    Log.Error("imt far: the far markings could not be drawn (said once).", e);
                }
            }
        }

        // ---------------------------------------------------------------- the far pass

        private static void Far(RenderManager.CameraInfo cameraInfo, int pass)
        {
            float now = Time.realtimeSinceStartup;
            if (now >= _nextRefresh)
                Refresh();
            if (!_found || _distance <= 0f)
                return;

            long start = Stopwatch.GetTimestamp();
            NetManager net = Singleton<NetManager>.instance;
            NetNode[] nodes = net.m_nodes.m_buffer;
            NetSegment[] segments = net.m_segments.m_buffer;
            int mask = cameraInfo.m_layerMask;
            float distance = _distance;
            int farSegments = 0, farNodes = 0;
            var data = new RenderManager.Instance();

            if (Segments.Draw != null)
            {
                ushort[] ids = Segments.Ids;
                for (int i = 0; i < Segments.Count; i++)
                {
                    ushort id = ids[i];
                    if (id == 0 || id >= segments.Length || SegmentPass[id] == pass)
                        continue;

                    if ((segments[id].m_flags & NetSegment.Flags.Created) == 0)
                        continue;
                    NetInfo info = segments[id].Info;
                    if (info == null || (mask & (info.m_netLayers | info.m_propLayers)) == 0 || !cameraInfo.Intersect(segments[id].m_bounds))
                        continue;

                    Vector3 position = (nodes[segments[id].m_startNode].m_position + nodes[segments[id].m_endNode].m_position) * 0.5f;
                    if (!cameraInfo.CheckRenderDistance(position, distance))
                        continue;

                    data.m_position = position;
                    data.m_nextInstance = ushort.MaxValue;
                    Segments.Draw(cameraInfo, id, ref data);
                    farSegments++;
                }
            }

            if (Nodes.Draw != null)
            {
                ushort[] ids = Nodes.Ids;
                for (int i = 0; i < Nodes.Count; i++)
                {
                    ushort id = ids[i];
                    if (id == 0 || id >= nodes.Length || NodePass[id] == pass)
                        continue;

                    NetNode.Flags flags = nodes[id].m_flags;
                    if ((flags & NetNode.Flags.Created) == 0 || (flags & (NetNode.Flags.End | NetNode.Flags.Bend | NetNode.Flags.Junction)) == 0)
                        continue;
                    NetInfo info = nodes[id].Info;
                    if (info == null || (mask & info.m_netLayers) == 0 || !cameraInfo.Intersect(nodes[id].m_bounds))
                        continue;

                    Vector3 position = nodes[id].m_position;
                    if (!cameraInfo.CheckRenderDistance(position, distance))
                        continue;

                    data.m_position = position;
                    data.m_nextInstance = ushort.MaxValue;
                    Nodes.Draw(cameraInfo, id, ref data);
                    farNodes++;
                }
            }

            _frames++;
            _farSegments += farSegments;
            _farNodes += farNodes;
            _looked += Segments.Count + Nodes.Count;
            _ticks += Stopwatch.GetTimestamp() - start;

            if (now >= _nextReport)
            {
                _nextReport = now + 10f;
                Log.Msg("imt far: " + TakeCounts());
            }
        }

        /// <summary>Once a second: IMT's managers (new ones each city), their marking ids, IMT's Render Distance.</summary>
        private static void Refresh()
        {
            _nextRefresh = Time.realtimeSinceStartup + 1f;
            if (!_lookedUp)
                LookUp();
            if (Segments.Exist == null || Nodes.Exist == null)
                return;

            bool any = Update(Segments) | Update(Nodes);
            _found = any;

            try
            {
                _distance = _imtRenderDistance != null ? _imtRenderDistance.value : 0f;
            }
            catch (Exception)
            {
                _distance = 0f;
            }
        }

        private static bool Update(Side side)
        {
            try
            {
                // Exist first: Instance would make a manager when IMT has none yet.
                if (!(bool)side.Exist.GetValue(null, null))
                {
                    side.Count = 0;
                    return false;
                }

                object manager = side.Instance.GetValue(null, null);
                if (!ReferenceEquals(manager, side.Manager))
                {
                    side.Manager = manager;
                    side.Draw = manager == null ? null : (RenderFn)Delegate.CreateDelegate(typeof(RenderFn), manager, side.Render);
                }

                var markings = side.Markings.GetValue(manager, null) as IDictionary;
                if (markings == null)
                {
                    side.Count = 0;
                    return side.Draw != null;
                }

                // The simulation thread removes markings as roads go (IMT's own render races it the
                // same way): a copy that fails keeps last second's ids.
                int count = markings.Count;
                if (side.Ids.Length < count)
                    side.Ids = new ushort[count + count / 4 + 16];
                markings.Keys.CopyTo(side.Ids, 0);
                side.Count = count;
                return side.Draw != null;
            }
            catch (Exception e)
            {
                if (!_warned)
                {
                    _warned = true;
                    Log.Warn("imt far: IMT's " + side.TypeName + " could not be read (said once): " + e.GetType().Name + " " + e.Message);
                }

                return side.Draw != null;
            }
        }

        /// <summary>IMT's types by name, once (IMT need not be there; nothing of it is referenced at build time).</summary>
        private static void LookUp()
        {
            _lookedUp = true;
            Assembly imt = null;
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name == "IntersectionMarkingTool")
                {
                    imt = assembly;
                    break;
                }
            }

            if (imt == null)
            {
                Log.Msg("imt far: Intersection Marking Tool is not loaded; nothing to draw");
                return;
            }

            PerfPatcher.HookImt(imt);

            try
            {
                Type singleton = imt.GetType("ModsCommon.SingletonManager`1", true);
                Type settings = imt.GetType("IMT.Settings", true);
                PropertyInfo distance = settings.GetProperty("RenderDistance", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                _imtRenderDistance = distance != null ? distance.GetValue(null, null) as SavedFloat : null;
                if (_imtRenderDistance == null)
                    Log.Warn("imt far: IMT.Settings.RenderDistance not found or not a SavedFloat");

                foreach (Side side in new[] { Segments, Nodes })
                {
                    Type manager = imt.GetType(side.TypeName, true);
                    Type closed = singleton.MakeGenericType(manager);
                    side.Exist = closed.GetProperty("Exist", BindingFlags.Public | BindingFlags.Static);
                    side.Instance = closed.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
                    side.Markings = FindProperty(manager, "Markings");
                    side.Render = manager.GetMethod("Render", BindingFlags.Public | BindingFlags.Instance, null,
                        new[] { typeof(RenderManager.CameraInfo), typeof(ushort), typeof(RenderManager.Instance).MakeByRefType() }, null);

                    if (side.Exist == null || side.Instance == null || side.Markings == null || side.Render == null)
                    {
                        Log.Warn("imt far: " + side.TypeName + " is not as expected (Exist " + (side.Exist != null) + ", Instance " + (side.Instance != null) +
                                 ", Markings " + (side.Markings != null) + ", Render " + (side.Render != null) + "); nothing is drawn");
                        Segments.Exist = Nodes.Exist = null;
                        return;
                    }
                }

                Log.Msg("imt far: IMT " + imt.GetName().Version + " found: its managers' Render and markings, and its Render Distance");
            }
            catch (Exception e)
            {
                Segments.Exist = Nodes.Exist = null;
                Log.Error("imt far: IMT's types could not be read; nothing is drawn.", e);
            }
        }

        /// <summary>A protected instance property declared on the type or one of its bases.</summary>
        private static PropertyInfo FindProperty(Type type, string name)
        {
            for (Type t = type; t != null; t = t.BaseType)
            {
                PropertyInfo p = t.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                if (p != null)
                    return p;
            }

            return null;
        }

        /// <summary>The window's numbers since the last call, in words.</summary>
        public static string TakeCounts()
        {
            if (_frames == 0)
                return "no frame with it on yet";

            double frames = _frames;
            string text = _frames + " frames, a frame: " + (_farSegments / frames).ToString("F0") + " segment + " + (_farNodes / frames).ToString("F0") +
                          " node markings drawn past the game's road distance (of " + (_looked / frames).ToString("F0") + " looked at) in " +
                          (_ticks * 1000.0 / Stopwatch.Frequency / frames).ToString("F2") + " ms; IMT's Render Distance " + _distance.ToString("F0") + " m";
            _frames = 0;
            _farSegments = _farNodes = _looked = _ticks = 0;
            return text;
        }
    }
}
