using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using ColossalFramework;
using ColossalFramework.Math;
using UnityEngine;

namespace RealLight.Performance
{
    /// <summary>
    /// The game's free-tree loop taken off the main thread (trees step 2, 2026-10-31: the author asked
    /// for "the trees fully on the GPU"). TreeManager.EndRenderingImpl walks every tree of every
    /// visible render group on the main thread (~11-16 ms of "trees' code" in the author's tree views);
    /// this prefix replaces that walk with the same walk split over worker threads, then hands the
    /// results over on the main thread: the near trees to TreeInstancer (one instanced draw per kind
    /// and shadow part), the far ones into the game's own LOD packs (TreeInstance.RenderLod, the game's
    /// impostor material: exactly the game's look), and the burning trees' fire to the game as before.
    /// Ctrl+Shift+F9 / the panel's button switch it, each switch logging the last window (the A/B).
    /// </summary>
    /// <remarks>
    /// What the walk does per tree is the game's (IL 2026-10-31), with what the author's mods add:
    /// <list type="bullet">
    /// <item>EndRenderingImpl: RenderManager.m_renderedGroups with the tree layer in m_instanceMask; per
    /// group the 540-grid cells x*540/45 .. (x+1)*540/45-1 (z the same); each cell's list through
    /// m_treeGrid / m_nextGridTree.</item>
    /// <item>The instance RenderInstance: skip if GrowState 0 or m_flags &amp; 4; CameraInfo.Intersect(position,
    /// m_size.y x m_maxScale); Randomizer(treeID): scale = min + Int32(10000) x (max - min) x 0.0001, then
    /// brightness the same; objectIndex = DefaultColorLocation with z = -1; disableRuined false. Tree
    /// Control multiplies the scale by s_scalingData[treeID] x 0.02 (its transpiler).</item>
    /// <item>The static RenderInstance: near when the kind has no m_lodMesh1 or
    /// CheckRenderDistance(position, m_lodRenderDistance) -- ForestPainter's far-forest trees
    /// (FarTrees.Has) with 0 -- else the LOD pack: y += m_center.y x (scale - 1), colour = m_defaultColor
    /// x brightness made linear, a = the wind; packs flushed through RenderLod when full and at the end.
    /// Near: Tree Control's turn Euler(0, (x^2 + z^2) mod 359, 0) when its random rotation is on, the
    /// wind x its sway factor. ForestPainter's tints (TreeTints.TryTint) on both.</item>
    /// </list>
    /// Kinds TreeInstancer cannot instance, and info views, go the game's way (its static
    /// RenderInstance, or the whole game loop). The workers read the game's arrays as they are; the
    /// simulation thread may move a tree meanwhile, as it may under the game's own loop.
    /// </remarks>
    public static class TreeLoop
    {
        private const int GridSize = 540;
        private const int GroupResolution = 45;
        private const float ReportEverySeconds = 10f;

        public static bool Enabled { get; private set; }

        public static bool Allowed;

        private static bool _failed;

        // ---- the mods' parts, found once
        internal delegate bool TintLookup(uint treeID, out Color tint);
        internal delegate bool SizeLookup(uint treeID, out float size);
        private static bool _modsLooked;
        internal static TintLookup _tint;

        // ForestPainter's scale per tree (ObjectSizes): its hooks sit in the game's RenderInstance,
        // which this loop stands in for, so near trees and LOD packs must ask for it here.
        internal static SizeLookup _size;
        internal static Func<uint, bool> _farTree;
        internal static FieldInfo _tcScaling, _tcRandomRotation, _tcSway;

        /// <summary>Tree Control's and ForestPainter's parts (GpuTrees shares them); found once.</summary>
        internal static void FindModsOnce()
        {
            FindMods();
        }

        /// <summary>sRGB to linear in managed code (GpuTrees' table builder shares it).</summary>
        internal static float LinearOf(float c)
        {
            return Linear(c);
        }

        // ---- this frame's inputs (main thread, before the workers)
        private static RenderManager.CameraInfo _camera;
        private static TreeInstance[] _trees;
        private static uint[] _grid;
        private static int[] _groups = new int[256];
        private static int _groupCount, _nextGroup;
        private static TreeInfo[] _infos = new TreeInfo[0];
        private static bool[] _ready = new bool[0], _hasLod = new bool[0], _instanced = new bool[0];
        private static float[] _sizeY = new float[0], _lodDistance = new float[0];
        private static Vector3[] _center = new Vector3[0];
        private static Color[] _colour = new Color[0];
        private static byte[] _scaling;
        private static bool _randomRotation;
        private static float _sway;
        private static Vector3 _cameraPosition;
        private static float _shadowMetres2;
        private static bool _shadowBudget;
        private static WeatherManager _weather;
        private static Vector4 _objectIndex;

        // ---- the workers
        private static Worker[] _workers;
        private static int _pending;
        private static readonly ManualResetEvent Finished = new ManualResetEvent(false);
        private static volatile Exception _workerError;

        // ---- counted between reports
        private static int _frames;
        private static long _visited, _near, _far, _gameWay, _workTicks, _mergeTicks;
        private static float _nextReport;

        public static void Restore(bool on)
        {
            Enabled = on;
        }

        public static void SetEnabled(bool on, string why)
        {
            if (on == Enabled)
                return;

            Report();
            Snapshot last = FrameRecorder.Latest;
            if (last != null)
                Log.Msg("tree loop: before switching " + (on ? "ON" : "OFF") + ", " + TreeInstancer.Describe(last));

            Enabled = on;
            if (on)
                _failed = false;
            Log.Msg("tree loop: " + (on ? "ON" : "OFF") + " (" + why + "), " + WorkerCount() + " worker threads + the main thread");
            PerfSettings.Values.TreeLoop = on;
            PerfSettings.Save();
        }

        private static int WorkerCount()
        {
            // The cores the game leaves idle: it uses the main, render, simulation and up to 4 path threads.
            return Mathf.Clamp(Environment.ProcessorCount - 8, 1, 8);
        }

        /// <summary>TreeManager.EndRenderingImpl (static 1-argument instance method).</summary>
        public static MethodInfo Target()
        {
            return typeof(TreeManager).GetMethod("EndRenderingImpl", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly,
                null, new[] { typeof(RenderManager.CameraInfo) }, null);
        }

        // ---------------------------------------------------------------- the prefix

        /// <summary>False: the game's walk is skipped (ours ran, with the fire). True: the game's runs.</summary>
        public static bool Prefix(TreeManager __instance, RenderManager.CameraInfo cameraInfo)
        {
            // The world on the GPU, phase 1 (GpuTrees): the free trees chosen and drawn by the GPU. What
            // the game's walk did besides them (the road and building trees' packs, the fire) stays.
            if (GpuTrees.Enabled && cameraInfo != null && RenderProbe.Replaced > 0)
            {
                try
                {
                    if (Singleton<InfoManager>.instance.CurrentMode == InfoManager.InfoMode.None && GpuTrees.Frame(__instance, cameraInfo))
                    {
                        FlushPacks(cameraInfo);
                        Fire(__instance, cameraInfo);
                        return false;
                    }
                }
                catch (Exception e)
                {
                    Log.Error("tree loop: the GPU trees' hand-over failed; this frame's trees go the usual way.", e);
                }
            }

            // The near trees are drawn at the render loop's end (RenderProbe's postfix): without it, none.
            if (!Enabled || !Allowed || _failed || cameraInfo == null || RenderProbe.Replaced == 0)
                return true;

            try
            {
                if (Singleton<InfoManager>.instance.CurrentMode != InfoManager.InfoMode.None)
                    return true;
                if (!Prepare(__instance, cameraInfo))
                    return true;

                long t0 = Stopwatch.GetTimestamp();
                RunWorkers();
                long t1 = Stopwatch.GetTimestamp();
                Merge(cameraInfo);
                Fire(__instance, cameraInfo);
                long t2 = Stopwatch.GetTimestamp();

                _frames++;
                _workTicks += t1 - t0;
                _mergeTicks += t2 - t1;
                float now = Time.realtimeSinceStartup;
                if (now >= _nextReport)
                {
                    _nextReport = now + ReportEverySeconds;
                    Report();
                }

                return false;
            }
            catch (Exception e)
            {
                _failed = true;
                Log.Error("tree loop: an error; the game's own tree loop runs again until this is switched off and on.", e);
                return true;
            }
        }

        /// <summary>This frame's inputs, read on the main thread (Unity objects must not be touched by the workers).</summary>
        private static bool Prepare(TreeManager manager, RenderManager.CameraInfo cameraInfo)
        {
            FindMods();

            TreeInstance[] trees = manager.m_trees.m_buffer;
            uint[] grid = manager.m_treeGrid;
            if (trees == null || grid == null || grid.Length != GridSize * GridSize)
                return false;

            // The visible groups with trees in them.
            int layerBit = 1 << (manager.m_treeLayer & 31);
            FastList<RenderGroup> groups = Singleton<RenderManager>.instance.m_renderedGroups;
            _groupCount = 0;
            for (int i = 0; i < groups.m_size; i++)
            {
                RenderGroup g = groups.m_buffer[i];
                if ((g.m_instanceMask & layerBit) == 0)
                    continue;
                if (_groupCount * 2 + 2 > _groups.Length)
                    Array.Resize(ref _groups, _groups.Length * 2);
                _groups[_groupCount * 2] = g.m_x;
                _groups[_groupCount * 2 + 1] = g.m_z;
                _groupCount++;
            }

            // Per kind: what the workers need, as plain values.
            int kinds = PrefabCollection<TreeInfo>.PrefabCount();
            if (_infos.Length < kinds)
            {
                _infos = new TreeInfo[kinds];
                _ready = new bool[kinds];
                _hasLod = new bool[kinds];
                _instanced = new bool[kinds];
                _sizeY = new float[kinds];
                _lodDistance = new float[kinds];
                _center = new Vector3[kinds];
                _colour = new Color[kinds];
            }

            for (int i = 0; i < kinds; i++)
            {
                TreeInfo info = PrefabCollection<TreeInfo>.GetPrefab((uint)i);
                _infos[i] = info;
                bool ready = info != null && info.m_prefabInitialized && info.m_generatedInfo != null;
                _ready[i] = ready;
                if (!ready)
                    continue;
                _hasLod[i] = info.m_lodMesh1 != null;
                _instanced[i] = TreeInstancer.CanInstance(info);
                _sizeY[i] = info.m_generatedInfo.m_size.y * info.m_maxScale;
                _lodDistance[i] = info.m_lodRenderDistance;
                _center[i] = info.m_generatedInfo.m_center;
                _colour[i] = info.m_defaultColor;
            }

            _camera = cameraInfo;
            _trees = trees;
            _grid = grid;
            _cameraPosition = cameraInfo.m_position;
            _shadowBudget = ShadowBudget.Enabled && ShadowBudget.Allowed;
            _shadowMetres2 = PerfSettings.Values.TreeShadowMetres * PerfSettings.Values.TreeShadowMetres;
            _weather = Singleton<WeatherManager>.instance;
            _objectIndex = RenderManager.DefaultColorLocation;
            _objectIndex.z = -1f;

            _scaling = null;
            _randomRotation = false;
            _sway = 1f;
            try
            {
                if (_tcScaling != null)
                    _scaling = _tcScaling.GetValue(null) as byte[];
                if (_tcRandomRotation != null)
                    _randomRotation = (bool)_tcRandomRotation.GetValue(null);
                if (_tcSway != null)
                    _sway = (float)_tcSway.GetValue(null);
            }
            catch (Exception)
            {
                _scaling = null;
            }

            EnsureWorkers(kinds);
            return true;
        }

        /// <summary>Tree Control's and ForestPainter's parts, by reflection: whichever is there.</summary>
        private static void FindMods()
        {
            if (_modsLooked)
                return;
            _modsLooked = true;

            var found = new List<string>();
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                string name = a.GetName().Name;
                try
                {
                    if (name == "TreeControl")
                    {
                        Type t = a.GetType("TreeControl.Patches.TreeInstancePatches");
                        const BindingFlags any = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
                        if (t != null)
                        {
                            _tcScaling = t.GetField("s_scalingData", any);
                            _tcRandomRotation = t.GetField("s_randomRotation", any);
                            _tcSway = t.GetField("s_swayFactor", any);
                            found.Add("Tree Control (scaling " + (_tcScaling != null) + ", rotation " + (_tcRandomRotation != null) + ", sway " + (_tcSway != null) + ")");
                        }
                    }
                    else if (name == "ForestPainter")
                    {
                        Type tints = a.GetType("ForestPainter.Painting.TreeTints");
                        MethodInfo tryTint = tints != null ? tints.GetMethod("TryTint", BindingFlags.Static | BindingFlags.Public) : null;
                        if (tryTint != null)
                            _tint = (TintLookup)Delegate.CreateDelegate(typeof(TintLookup), tryTint);
                        Type far = a.GetType("ForestPainter.Painting.FarTrees");
                        MethodInfo has = far != null ? far.GetMethod("Has", BindingFlags.Static | BindingFlags.Public) : null;
                        if (has != null)
                            _farTree = (Func<uint, bool>)Delegate.CreateDelegate(typeof(Func<uint, bool>), has);
                        Type sizes = a.GetType("ForestPainter.Painting.ObjectSizes");
                        MethodInfo trySize = sizes != null ? sizes.GetMethod("TryTreeSize", BindingFlags.Static | BindingFlags.Public) : null;
                        if (trySize != null)
                            _size = (SizeLookup)Delegate.CreateDelegate(typeof(SizeLookup), trySize);
                        found.Add("ForestPainter (tints " + (_tint != null) + ", far forests " + (_farTree != null) + ", scale " + (_size != null) + ")");
                    }
                }
                catch (Exception e)
                {
                    Log.Warn("tree loop: " + name + "'s parts could not be read: " + e.Message);
                }
            }

            Log.Msg("tree loop: mods it follows: " + (found.Count > 0 ? string.Join(", ", found.ToArray()) : "none found"));
        }

        // ---------------------------------------------------------------- the workers

        /// <summary>One worker's results: per kind, near trees (two shadow parts), far trees, and those left to the game.</summary>
        private sealed class Worker
        {
            public Thread Thread;
            public readonly AutoResetEvent Go = new AutoResetEvent(false);
            public bool Main;

            public TreeInstanceData[][] Near = new TreeInstanceData[0][];
            public int[] NearCount = new int[0];
            public Vector4[][] FarLocation = new Vector4[0][];
            public Vector4[][] FarColour = new Vector4[0][];
            public int[] FarCount = new int[0];
            public readonly List<int> Touched = new List<int>();
            public bool[] IsTouched = new bool[0];
            public GameWayTree[] GameWay = new GameWayTree[64];
            public int GameWayCount;
            public long Visited;

            public void Ensure(int kinds)
            {
                int slots = kinds * 2;
                if (NearCount.Length >= slots)
                    return;
                Array.Resize(ref Near, slots);
                Array.Resize(ref NearCount, slots);
                Array.Resize(ref FarLocation, kinds);
                Array.Resize(ref FarColour, kinds);
                Array.Resize(ref FarCount, kinds);
                Array.Resize(ref IsTouched, kinds);
            }

            public void Reset()
            {
                foreach (int k in Touched)
                {
                    NearCount[k * 2] = NearCount[k * 2 + 1] = 0;
                    FarCount[k] = 0;
                    IsTouched[k] = false;
                }

                Touched.Clear();
                GameWayCount = 0;
                Visited = 0;
            }
        }

        private struct GameWayTree
        {
            public int Kind;
            public Vector3 Position;
            public float Scale, Brightness;
        }

        private static void EnsureWorkers(int kinds)
        {
            if (_workers == null)
            {
                int n = WorkerCount();
                _workers = new Worker[n + 1];
                _workers[0] = new Worker { Main = true };
                for (int i = 1; i <= n; i++)
                {
                    var w = new Worker();
                    w.Thread = new Thread(WorkerLoop) { Name = "RealLight trees " + i, IsBackground = true, Priority = System.Threading.ThreadPriority.AboveNormal };
                    _workers[i] = w;
                    w.Thread.Start(w);
                }

                Log.Msg("tree loop: " + n + " worker threads started (" + Environment.ProcessorCount + " logical processors)");
            }

            foreach (Worker w in _workers)
            {
                w.Ensure(kinds);
                w.Reset();
            }
        }

        private static void RunWorkers()
        {
            _nextGroup = 0;
            _workerError = null;
            Finished.Reset();
            _pending = _workers.Length - 1;
            for (int i = 1; i < _workers.Length; i++)
                _workers[i].Go.Set();

            Work(_workers[0]);
            if (_workers.Length > 1 && !Finished.WaitOne(2000))
                throw new TimeoutException("the tree workers took more than 2 s");
            if (_workerError != null)
                throw new Exception("a tree worker failed", _workerError);
        }

        private static void WorkerLoop(object state)
        {
            var w = (Worker)state;
            while (true)
            {
                w.Go.WaitOne();
                try
                {
                    Work(w);
                }
                catch (Exception e)
                {
                    _workerError = e;
                }

                if (Interlocked.Decrement(ref _pending) == 0)
                    Finished.Set();
            }
        }

        /// <summary>Takes groups until none are left (every worker and the main thread alike).</summary>
        private static void Work(Worker w)
        {
            while (true)
            {
                int g = Interlocked.Increment(ref _nextGroup) - 1;
                if (g >= _groupCount)
                    return;
                int gx = _groups[g * 2], gz = _groups[g * 2 + 1];
                int minX = gx * GridSize / GroupResolution, minZ = gz * GridSize / GroupResolution;
                int maxX = (gx + 1) * GridSize / GroupResolution - 1, maxZ = (gz + 1) * GridSize / GroupResolution - 1;
                for (int z = minZ; z <= maxZ; z++)
                {
                    for (int x = minX; x <= maxX; x++)
                    {
                        uint id = _grid[z * GridSize + x];
                        int guard = 0;
                        while (id != 0)
                        {
                            Tree(w, id);
                            id = _trees[id].m_nextGridTree;
                            if (++guard >= _trees.Length)
                                break;
                        }
                    }
                }
            }
        }

        /// <summary>The game's instance and static RenderInstance for one tree, results into the worker's lists.</summary>
        private static void Tree(Worker w, uint id)
        {
            w.Visited++;
            TreeInstance tree = _trees[id];
            if (tree.GrowState == 0 || (tree.m_flags & 4) != 0)
                return;
            int kind = tree.m_infoIndex;
            if (kind >= _infos.Length || !_ready[kind])
                return;

            Vector3 position = tree.Position;
            float painted = 1f;
            bool sized = _size != null && _size(id, out painted);
            if (!_camera.Intersect(position, sized ? _sizeY[kind] * painted : _sizeY[kind]))
                return;

            TreeInfo info = _infos[kind];
            var r = new Randomizer(id);
            float scale = info.m_minScale + r.Int32(10000) * (info.m_maxScale - info.m_minScale) * 0.0001f;
            float brightness = info.m_minBrightness + r.Int32(10000) * (info.m_maxBrightness - info.m_minBrightness) * 0.0001f;
            byte[] scaling = _scaling;
            if (scaling != null && id < scaling.Length)
                scale = scale * (scaling[id] * 0.02f);
            if (sized)
                scale = scale * painted;

            Color tint;
            Color colour = _colour[kind];
            if (_tint != null && _tint(id, out tint))
                colour = colour * tint;
            colour = colour * brightness;

            float lodDistance = _farTree != null && _farTree(id) ? 0f : _lodDistance[kind];
            bool near = !_hasLod[kind] || _camera.CheckRenderDistance(position, lodDistance);
            if (!w.IsTouched[kind])
            {
                w.IsTouched[kind] = true;
                w.Touched.Add(kind);
            }

            if (near)
            {
                if (!_instanced[kind])
                {
                    if (w.GameWayCount == w.GameWay.Length)
                        Array.Resize(ref w.GameWay, w.GameWay.Length * 2);
                    w.GameWay[w.GameWayCount++] = new GameWayTree { Kind = kind, Position = position, Scale = scale, Brightness = brightness };
                    return;
                }

                float sin = 0f, cos = 1f;
                if (_randomRotation)
                {
                    // Tree Control's TreeRotation, in float as it computes it.
                    float sum = (float)((float)(position.x * position.x) + (float)(position.z * position.z));
                    float degrees = (float)(sum % 359f);
                    double radians = degrees * (Math.PI / 180.0);
                    sin = (float)Math.Sin(radians);
                    cos = (float)Math.Cos(radians);
                }

                float wind = _weather.GetWindSpeed(position) * _sway;
                bool casts = !_shadowBudget || (position - _cameraPosition).sqrMagnitude <= _shadowMetres2;
                int slot = kind * 2 + (casts ? 0 : 1);
                TreeInstanceData[] list = w.Near[slot];
                int n = w.NearCount[slot];
                if (list == null || n == list.Length)
                {
                    var bigger = new TreeInstanceData[list == null ? 64 : list.Length * 2];
                    if (list != null)
                        Array.Copy(list, bigger, n);
                    w.Near[slot] = list = bigger;
                }

                list[n].Location = new Vector4(position.x, position.y, position.z, scale);
                list[n].Colour = new Vector4(Linear(colour.r), Linear(colour.g), Linear(colour.b), wind);
                list[n].Data = new Vector4(0f, sin, cos, 0f);
                w.NearCount[slot] = n + 1;
            }
            else
            {
                position.y += _center[kind].y * (scale - 1f);
                float wind = _weather.GetWindSpeed(position) * _sway;
                Vector4[] locations = w.FarLocation[kind], colours = w.FarColour[kind];
                int n = w.FarCount[kind];
                if (locations == null || n == locations.Length)
                {
                    int size = locations == null ? 64 : locations.Length * 2;
                    var l2 = new Vector4[size];
                    var c2 = new Vector4[size];
                    if (locations != null)
                    {
                        Array.Copy(locations, l2, n);
                        Array.Copy(colours, c2, n);
                    }

                    w.FarLocation[kind] = locations = l2;
                    w.FarColour[kind] = colours = c2;
                }

                locations[n] = new Vector4(position.x, position.y, position.z, scale);
                colours[n] = new Vector4(Linear(colour.r), Linear(colour.g), Linear(colour.b), wind);
                w.FarCount[kind] = n + 1;
            }
        }

        /// <summary>sRGB to linear (Color.linear's curve), in managed code: the workers must not call into Unity.</summary>
        private static float Linear(float c)
        {
            if (c <= 0.04045f)
                return c / 12.92f;
            return (float)Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        // ---------------------------------------------------------------- back on the main thread

        private static void Merge(RenderManager.CameraInfo cameraInfo)
        {
            for (int wi = 0; wi < _workers.Length; wi++)
            {
                Worker w = _workers[wi];
                _visited += w.Visited;
                foreach (int kind in w.Touched)
                {
                    TreeInfo info = _infos[kind];
                    for (int part = 0; part < 2; part++)
                    {
                        int n = w.NearCount[kind * 2 + part];
                        if (n > 0)
                        {
                            TreeInstancer.AddLoopTrees(info, info.m_prefabDataLayer, w.Near[kind * 2 + part], n, part == 0);
                            _near += n;
                            if (part == 0)
                                ShadowBudget.TreesCast += _shadowBudget ? n : 0;
                            else
                                ShadowBudget.TreesNot += n;
                        }
                    }

                    int far = w.FarCount[kind];
                    if (far > 0)
                    {
                        Pack(cameraInfo, info, w.FarLocation[kind], w.FarColour[kind], far);
                        _far += far;
                    }
                }

                // Kinds that cannot be instanced: the game's own static RenderInstance.
                for (int i = 0; i < w.GameWayCount; i++)
                {
                    GameWayTree t = w.GameWay[i];
                    TreeInstance.RenderInstance(cameraInfo, _infos[t.Kind], t.Position, t.Scale, t.Brightness, _objectIndex, false);
                }

                _gameWay += w.GameWayCount;
            }

            FlushPacks(cameraInfo);
        }

        /// <summary>What is left in every kind's LOD pack, as the game's loop ends (road and building trees too).</summary>
        private static void FlushPacks(RenderManager.CameraInfo cameraInfo)
        {
            int kinds = PrefabCollection<TreeInfo>.PrefabCount();
            for (int i = 0; i < kinds; i++)
            {
                TreeInfo info = PrefabCollection<TreeInfo>.GetPrefab((uint)i);
                if (info != null && info.m_lodCount != 0)
                    TreeInstance.RenderLod(cameraInfo, info);
            }
        }

        /// <summary>Far trees into the kind's own LOD pack, as the game's static RenderInstance fills it; full packs drawn.</summary>
        private static void Pack(RenderManager.CameraInfo cameraInfo, TreeInfo info, Vector4[] locations, Vector4[] colours, int count)
        {
            Vector4[] lodLocations = info.m_lodLocations;
            Vector4[] lodColours = info.m_lodColors;
            Vector4[] lodObjects = info.m_lodObjectIndices;
            float[] lodRuined = info.m_lodDisableRuined;
            if (lodLocations == null || lodColours == null || lodObjects == null || lodRuined == null)
                return;

            for (int i = 0; i < count; i++)
            {
                int c = info.m_lodCount;
                Vector4 l = locations[i];
                lodLocations[c] = l;
                lodColours[c] = colours[i];
                lodObjects[c] = _objectIndex;
                lodRuined[c] = 0f;
                var p = new Vector3(l.x, l.y, l.z);
                info.m_lodMin = Vector3.Min(info.m_lodMin, p);
                info.m_lodMax = Vector3.Max(info.m_lodMax, p);
                info.m_lodCount = c + 1;
                if (c + 1 == lodLocations.Length)
                    TreeInstance.RenderLod(cameraInfo, info);
            }
        }

        /// <summary>The burning trees' fire, as the game's loop ends (normal view only).</summary>
        private static void Fire(TreeManager manager, RenderManager.CameraInfo cameraInfo)
        {
            FastList<TreeManager.BurningTree> burning = manager.m_burningTrees;
            for (int i = 0; i < burning.m_size; i++)
            {
                TreeManager.BurningTree b = burning.m_buffer[i];
                if (b.m_treeIndex == 0)
                    continue;
                manager.RenderFireEffect(cameraInfo, b.m_treeIndex, ref manager.m_trees.m_buffer[b.m_treeIndex], b.m_fireIntensity * 0.003921569f,
                                         b.m_fireDamage * 0.003921569f);
            }
        }

        private static void Report()
        {
            if (_frames == 0)
                return;

            double n = _frames;
            double ms = 1000.0 / Stopwatch.Frequency;
            Log.Msg("tree loop: " + _frames + " frames, a frame: " + (_visited / n).ToString("F0") + " trees walked by " + (_workers != null ? _workers.Length : 0) +
                    " threads in " + (_workTicks * ms / n).ToString("F2") + " ms, then " + (_mergeTicks * ms / n).ToString("F2") + " ms on the main thread handing over " +
                    (_near / n).ToString("F0") + " near (instanced) + " + (_far / n).ToString("F0") + " far (the game's packs) + " + (_gameWay / n).ToString("F0") +
                    " the game's way; " + _groupCount + " groups");
            _frames = 0;
            _visited = _near = _far = _gameWay = _workTicks = _mergeTicks = 0;
        }

        public static void Clear()
        {
            Allowed = false;
            _camera = null;
            _trees = null;
            _infos = new TreeInfo[0];
            _ready = new bool[0];
        }
    }
}
