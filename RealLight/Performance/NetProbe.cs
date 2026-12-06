using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace RealLight.Performance
{
    /// <summary>
    /// Breaks the networks' drawing (NetManager.EndRenderingImpl, "Roads &amp; networks") down: the
    /// nodes, the segments, inside a segment its meshes and its lanes, inside a lane the props and
    /// trees it draws, and every other mod's prefix and postfix on those methods by name
    /// (Intersection Marking Tool draws its markings from postfixes on the private
    /// NetSegment/NetNode.RenderInstance). Attached while the panel is open, removed when it closes.
    /// </summary>
    /// <remarks>
    /// Prefix (Priority.First) and postfix (Priority.Last) timers, not call-site swaps: Adaptive Roads,
    /// Network Skins and others put transpilers on these methods, and a swapped call could break
    /// theirs. A transpiled method's added work is inside its own time; their owners are logged.
    /// The game's code (IL 2026-10-17): EndRenderingImpl walks the rendered groups' grid cells, calls
    /// NetNode.RenderInstance(CameraInfo, ushort, int) on each node, then
    /// NetSegment.RenderInstance(CameraInfo, ushort, int) on each segment, then flushes every
    /// NetInfo's LOD batches. The segment's private RenderInstance calls RenderSegments (its meshes),
    /// the fences, and NetLane.RenderInstance per lane, which draws its props
    /// (PropInstance.RenderInstance) and trees (TreeInstance.RenderInstance). Each timer adds two
    /// clock reads and Harmony's call, about a tenth of a microsecond, to what it times.
    /// Main thread only.
    /// </remarks>
    public static class NetProbe
    {
        private const string HarmonyId = "reallight.performance";
        private static readonly double MsPerTick = 1000.0 / Stopwatch.Frequency;

        public const string Nodes = "Nodes";
        public const string Segments = "Segments";
        public const string Meshes = "Segment meshes";
        public const string Lanes = "Lanes";
        public const string Props = "Props on roads";
        public const string Trees = "Trees on roads";

        private enum Parent
        {
            Loop = 0,
            Node = 1,
            Segment = 2,
            Lane = 3,
        }

        private sealed class Foreign
        {
            public string Name;
            public Parent Parent;
            public long Ticks;
            public int Calls;
        }

        private static long _nodeTicks, _segmentTicks, _meshTicks, _laneTicks, _propTicks, _treeTicks;
        private static int _nodeCalls, _segmentCalls, _meshCalls, _laneCalls, _propCalls, _treeCalls;

        private static readonly Dictionary<IntPtr, Foreign> ForeignByMethod = new Dictionary<IntPtr, Foreign>();
        private static readonly List<Foreign> ForeignList = new List<Foreign>();
        private static readonly List<KeyValuePair<MethodBase, MethodInfo>> Applied = new List<KeyValuePair<MethodBase, MethodInfo>>();
        private static string _transpilers = "";

        public static bool Attached { get; private set; }

        // ---------------------------------------------------------------- attach / detach

        /// <summary>The game's methods and the part each is timed as (tools\test-performance-probe.ps1 checks each is found).</summary>
        public static List<KeyValuePair<string, MethodBase>> Targets()
        {
            var list = new List<KeyValuePair<string, MethodBase>>
            {
                new KeyValuePair<string, MethodBase>("Node", Method(typeof(NetNode), "RenderInstance", 3)),
                new KeyValuePair<string, MethodBase>("Segment", Method(typeof(NetSegment), "RenderInstance", 3)),
                new KeyValuePair<string, MethodBase>("Mesh", Method(typeof(NetSegment), "RenderSegments", -1)),
                new KeyValuePair<string, MethodBase>("Lane", Method(typeof(NetLane), "RenderInstance", -1)),
                new KeyValuePair<string, MethodBase>("Tree", Method(typeof(TreeInstance), "RenderInstance", 7)),
            };

            foreach (MethodInfo m in PropBatcher.Targets())
                list.Add(new KeyValuePair<string, MethodBase>("Prop", m));
            return list;
        }

        /// <summary>The one method of that name declared on the type (with that many parameters, unless -1); null if not exactly one.</summary>
        private static MethodBase Method(Type type, string name, int parameters)
        {
            MethodBase found = null;
            foreach (MethodInfo m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (m.Name != name || (parameters >= 0 && m.GetParameters().Length != parameters))
                    continue;
                if (found != null)
                    return null;
                found = m;
            }

            return found;
        }

        public static void Attach()
        {
            if (Attached)
                return;

            Attached = true;
            long start = Stopwatch.GetTimestamp();
            var harmony = new Harmony(HarmonyId);
            int timed = 0;
            foreach (KeyValuePair<string, MethodBase> target in Targets())
            {
                if (target.Value == null)
                {
                    Log.Warn("roads probe: " + target.Key + " method not found; not timed");
                    continue;
                }

                if (Time(harmony, target.Value, target.Key + "Prefix", target.Key + "Postfix"))
                    timed++;
            }

            int foreign = TimeOtherMods(harmony);
            ResetCounts();
            Log.Msg("roads probe: attached, " + timed + " game methods and " + foreign + " other mods' patches timed in " +
                    Snapshot.F((Stopwatch.GetTimestamp() - start) * MsPerTick, 0) + " ms" +
                    (_transpilers.Length > 0 ? "; transpilers inside them: " + _transpilers : ""));
        }

        public static void Detach()
        {
            if (!Attached)
                return;

            Attached = false;
            var harmony = new Harmony(HarmonyId);
            foreach (KeyValuePair<MethodBase, MethodInfo> pair in Applied)
            {
                try
                {
                    harmony.Unpatch(pair.Key, pair.Value);
                }
                catch (Exception e)
                {
                    Log.Warn("roads probe: a timer could not be removed from " + pair.Key.Name + ": " + e.Message);
                }
            }

            Applied.Clear();
            ForeignByMethod.Clear();
            ForeignList.Clear();
            _transpilers = "";
            Log.Msg("roads probe: detached");
        }

        private static bool Time(Harmony harmony, MethodBase original, string prefixName, string postfixName)
        {
            try
            {
                MethodInfo prefix = typeof(NetProbe).GetMethod(prefixName, BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
                MethodInfo postfix = typeof(NetProbe).GetMethod(postfixName, BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
                if (prefix == null || postfix == null)
                    throw new MissingMethodException(typeof(NetProbe).Name, prefixName + "/" + postfixName);

                harmony.Patch(original, prefix: new HarmonyMethod(prefix) { priority = Priority.First },
                              postfix: new HarmonyMethod(postfix) { priority = Priority.Last });
                Applied.Add(new KeyValuePair<MethodBase, MethodInfo>(original, prefix));
                Applied.Add(new KeyValuePair<MethodBase, MethodInfo>(original, postfix));
                return true;
            }
            catch (Exception e)
            {
                Log.Warn("roads probe: " + original.DeclaringType.Name + "." + original.Name + " could not be timed: " + e.Message);
                return false;
            }
        }

        /// <summary>Times every other mod's prefix, postfix and finalizer on the networks' render methods, by name.</summary>
        private static int TimeOtherMods(Harmony harmony)
        {
            var originals = new List<MethodBase>();
            foreach (MethodBase m in Harmony.GetAllPatchedMethods())
                originals.Add(m);

            var transpilers = new List<string>();
            var rebuild = new List<MethodBase>();
            int count = 0;
            foreach (MethodBase original in originals)
            {
                Type type = original.DeclaringType;
                Parent parent;
                if (type == typeof(NetManager)) parent = Parent.Loop;
                else if (type == typeof(NetNode)) parent = Parent.Node;
                else if (type == typeof(NetSegment)) parent = Parent.Segment;
                else if (type == typeof(NetLane)) parent = Parent.Lane;
                else continue;

                // RenderInstance, RenderSegments, RenderLod, EndRenderingImpl... but not UpdateSegmentRenderer
                // and the like (IMT patches those): they run on the simulation thread, not in the frame.
                if (original.Name.IndexOf("Render", StringComparison.Ordinal) < 0 || original.Name.IndexOf("Renderer", StringComparison.Ordinal) >= 0)
                    continue;

                Patches info = Harmony.GetPatchInfo(original);
                if (info == null)
                    continue;

                foreach (Patch p in info.Transpilers)
                {
                    if (p.owner != HarmonyId)
                        transpilers.Add(Owner(p.owner) + " on " + type.Name + "." + original.Name);
                }

                var patches = new List<Patch>(info.Prefixes);
                patches.AddRange(info.Postfixes);
                patches.AddRange(info.Finalizers);
                foreach (Patch p in patches)
                {
                    MethodInfo method = p.PatchMethod;
                    if (p.owner == HarmonyId || method == null || ForeignByMethod.ContainsKey(method.MethodHandle.Value))
                        continue;

                    var f = new Foreign
                    {
                        Name = Owner(p.owner) + " " + method.DeclaringType.Name + "." + method.Name,
                        Parent = parent,
                    };

                    ForeignByMethod[method.MethodHandle.Value] = f;
                    if (Time(harmony, method, "ForeignPrefix", "ForeignPostfix"))
                    {
                        ForeignList.Add(f);
                        count++;
                        if (!rebuild.Contains(original))
                            rebuild.Add(original);
                    }
                    else
                    {
                        ForeignByMethod.Remove(method.MethodHandle.Value);
                    }
                }
            }

            // A small patch method (IMT's are one line) may have been inlined into the patched method
            // when it was built, and then never reaches its timer: an empty postfix of ours makes
            // Harmony build each such method again, now calling the timed patch methods.
            MethodInfo empty = typeof(NetProbe).GetMethod("Rebuild", BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
            foreach (MethodBase original in rebuild)
            {
                try
                {
                    harmony.Patch(original, postfix: new HarmonyMethod(empty) { priority = Priority.Last });
                    Applied.Add(new KeyValuePair<MethodBase, MethodInfo>(original, empty));
                }
                catch (Exception e)
                {
                    Log.Warn("roads probe: " + original.DeclaringType.Name + "." + original.Name + " could not be rebuilt (" + e.Message +
                             "); a mod's patch on it may show less than it costs");
                }
            }

            _transpilers = string.Join("; ", transpilers.ToArray());
            return count;
        }

        /// <summary>Does nothing: see TimeOtherMods.</summary>
        public static void Rebuild()
        {
        }

        /// <summary>A Harmony ID as a mod's name: "boformer.adaptiveroads" -> "adaptiveroads".</summary>
        private static string Owner(string id)
        {
            if (string.IsNullOrEmpty(id))
                return "?";
            int dot = id.LastIndexOf('.');
            return dot >= 0 && dot < id.Length - 1 ? id.Substring(dot + 1) : id;
        }

        // ---------------------------------------------------------------- the timers

        public static void NodePrefix(out long __state)
        {
            __state = Stopwatch.GetTimestamp();
        }

        public static void NodePostfix(long __state)
        {
            _nodeTicks += Stopwatch.GetTimestamp() - __state;
            _nodeCalls++;
        }

        public static void SegmentPrefix(out long __state)
        {
            __state = Stopwatch.GetTimestamp();
        }

        public static void SegmentPostfix(long __state)
        {
            _segmentTicks += Stopwatch.GetTimestamp() - __state;
            _segmentCalls++;
        }

        public static void MeshPrefix(out long __state)
        {
            __state = Stopwatch.GetTimestamp();
        }

        public static void MeshPostfix(long __state)
        {
            _meshTicks += Stopwatch.GetTimestamp() - __state;
            _meshCalls++;
        }

        public static void LanePrefix(out long __state)
        {
            __state = Stopwatch.GetTimestamp();
        }

        public static void LanePostfix(long __state)
        {
            _laneTicks += Stopwatch.GetTimestamp() - __state;
            _laneCalls++;
        }

        /// <summary>Props are drawn by buildings and the props' own system too: only while the networks draw.</summary>
        public static void PropPrefix(out long __state)
        {
            __state = RenderProbe.Drawing == Category.Networks ? Stopwatch.GetTimestamp() : 0;
        }

        public static void PropPostfix(long __state)
        {
            if (__state == 0)
                return;
            _propTicks += Stopwatch.GetTimestamp() - __state;
            _propCalls++;
        }

        public static void TreePrefix(out long __state)
        {
            __state = RenderProbe.Drawing == Category.Networks ? Stopwatch.GetTimestamp() : 0;
        }

        public static void TreePostfix(long __state)
        {
            if (__state == 0)
                return;
            _treeTicks += Stopwatch.GetTimestamp() - __state;
            _treeCalls++;
        }

        public static void ForeignPrefix(out long __state)
        {
            __state = Stopwatch.GetTimestamp();
        }

        /// <summary>__originalMethod is the other mod's patch method this postfix is on.</summary>
        public static void ForeignPostfix(long __state, MethodBase __originalMethod)
        {
            Foreign f;
            if (__originalMethod != null && ForeignByMethod.TryGetValue(__originalMethod.MethodHandle.Value, out f))
            {
                f.Ticks += Stopwatch.GetTimestamp() - __state;
                f.Calls++;
            }
        }

        // ---------------------------------------------------------------- the window

        /// <summary>This window's parts, a frame (FrameRecorder.Publish); null while detached.</summary>
        public static NetStats TakeWindow(int frames)
        {
            if (!Attached || frames <= 0)
            {
                ResetCounts();
                return null;
            }

            var s = new NetStats { Transpilers = _transpilers };
            Add(s, Nodes, 0, _nodeTicks, _nodeCalls, frames);
            AddForeign(s, Parent.Node, 1, frames);
            Add(s, Segments, 0, _segmentTicks, _segmentCalls, frames);
            Add(s, Meshes, 1, _meshTicks, _meshCalls, frames);
            Add(s, Lanes, 1, _laneTicks, _laneCalls, frames);
            Add(s, Props, 2, _propTicks, _propCalls, frames);
            Add(s, Trees, 2, _treeTicks, _treeCalls, frames);
            AddForeign(s, Parent.Lane, 2, frames);
            AddForeign(s, Parent.Segment, 1, frames);
            AddForeign(s, Parent.Loop, 0, frames);
            ResetCounts();
            return s;
        }

        private static void Add(NetStats s, string name, int depth, long ticks, int calls, int frames)
        {
            s.Parts.Add(new NetPart { Name = name, Depth = depth, Ms = ticks * MsPerTick / frames, Calls = (double)calls / frames });
        }

        private static void AddForeign(NetStats s, Parent parent, int depth, int frames)
        {
            foreach (Foreign f in ForeignList)
            {
                if (f.Parent == parent && f.Calls > 0)
                    Add(s, f.Name, depth, f.Ticks, f.Calls, frames);
            }
        }

        private static void ResetCounts()
        {
            _nodeTicks = _segmentTicks = _meshTicks = _laneTicks = _propTicks = _treeTicks = 0;
            _nodeCalls = _segmentCalls = _meshCalls = _laneCalls = _propCalls = _treeCalls = 0;
            foreach (Foreign f in ForeignList)
            {
                f.Ticks = 0;
                f.Calls = 0;
            }
        }
    }
}
