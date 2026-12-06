using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using ColossalFramework;
using ColossalFramework.Math;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Performance
{
    /// <summary>
    /// Phase 1 of the world on the GPU (docs\GPU-WORLD-PLAN.md; the author, 2026-11-01: "Let's do everything
    /// on the GPU"): every free tree of the city in GPU buffers, chosen each frame by a compute shader
    /// (GpuTreeCull: the game's own frustum, distance and LOD tests per tree) and drawn with one indirect
    /// draw per kind, way (near mesh / billboard) and shadow part. The game's tree walk does not run; no
    /// per-tree code runs on the CPU in a frame at all. Ctrl+Alt+F9 / the panel's button switch it (it
    /// takes over from the tree loop while on), each switch logging the last window (the A/B).
    /// </summary>
    /// <remarks>
    /// - THE TABLE: built on a thread of its own every <see cref="RebuildEverySeconds"/> from
    ///   TreeManager.m_trees, per tree what the game works out in a frame -- scale and brightness
    ///   (Randomizer), Tree Control's scaling, turn and sway, ForestPainter's tint and far-forest flag, its
    ///   own wind (WeatherManager.GetWindSpeed) -- in chunks of <see cref="ChunkSize"/>; a chunk goes to the
    ///   GPU again only when its checksum changed (an edit; Move It and anarchy mods write m_trees
    ///   directly, so nothing relies on hooks). Kinds that cannot be instanced are listed for the CPU and
    ///   drawn the game's way each frame.
    /// - EACH FRAME (TreeManager.EndRenderingImpl's place, the camera known): the visible render groups and
    ///   the kinds' LOD distances uploaded; Clear, Count per chunk, Scan, Scatter per chunk; then per kind
    ///   present in a visible group (a bitset per group, from the table) up to three indirect draws. The
    ///   visible buffer holds every tree of the table, so it can never overflow.
    /// - What the game's walk did besides its trees is kept: the road and building trees' LOD packs are
    ///   flushed, the burning trees' fire drawn (TreeLoop.Prefix does both).
    /// </remarks>
    public static class GpuTrees
    {
        private const int ChunkSize = 65536;
        private const int GroupResolution = 45;
        private const int GroupCount = GroupResolution * GroupResolution;
        private const int CellResolution = 540;
        private const float CellSize = 32f;
        private const float RebuildEverySeconds = 1f;
        private const float ReportEverySeconds = 10f;
        private const int RecordStride = 48;

        public static bool Enabled { get; private set; }

        public static bool Allowed;

        private static bool _failed, _resourcesFailed;

        // ---- GPU resources
        private static ComputeShader _cs;
        private static int _kClear, _kCount, _kScan, _kScatter;
        private static Shader _nearShader, _billboardShader;
        private static ComputeBuffer _kinds, _kindMeshes, _groupVisible, _counts, _cursor, _offsets, _args, _visible;
        private static readonly List<ComputeBuffer> Chunks = new List<ComputeBuffer>();
        private static readonly List<uint> ChunkHashes = new List<uint>();
        private static int _kindCapacity, _visibleCapacity;
        private static Vector4[] _kindData = new Vector4[0];
        private static uint[] _kindMeshData = new uint[0];
        private static readonly uint[] GroupVisibleData = new uint[GroupCount];
        private static readonly Vector4[] Planes = new Vector4[6];
        private static readonly float[] PlaneFloats = new float[24];
        private static MaterialPropertyBlock _block;
        private static int _idVisible, _idOffsets, _idSlot;

        // ---- per kind, main thread
        private sealed class KindDraw
        {
            public Material Near, Billboard;
            public Material NearSource, BillboardSource;
            public Shader NearSourceShader, BillboardSourceShader;
        }

        private static KindDraw[] _draws = new KindDraw[0];

        // ---- the table (built on its thread, published whole)
        // Tables are KEPT AND REFILLED, never made per build (12-06: the allocation probe found the rebuild every second
        // made ~8 new 3 MB chunks = ~23 MB/s, half of the game's garbage and so half of its GC stutters). A table holds its
        // chunks (made once, as many as the city needs); the arrays below are CAPACITIES: only the first ChunkCount count.
        // A chunk's tail past its count holds an older build's records: the cull reads id < _ChunkCount only.
        private sealed class Table
        {
            public TreeRecordData[][] Chunks = new TreeRecordData[0][];
            public int ChunkCount;
            public int[] ChunkCounts = new int[0];
            public uint[] ChunkHashes = new uint[0];
            public int Records;
            public ulong[] GroupKinds;
            public int KindWords;
            public int KindCount;
            public uint[] Fallback = new uint[256];
            public int FallbackCount;
            public long BuildTicks;
        }

        /// <summary>One tree in the table (GpuTreeCull's TreeRecord, 48 bytes).</summary>
        public struct TreeRecordData
        {
            public Vector4 Position;
            public Vector4 Colour;
            public Vector4 Extra;
        }

        private sealed class Snapshot
        {
            public TreeInstance[] Trees;
            public int Kinds;
            public bool[] Ready, Instanced;
            public Color[] Colour;
            public float[] MinScale, MaxScale, MinBrightness, MaxBrightness;
            public byte[] Scaling;
            public bool RandomRotation;
            public float Sway;
            public WeatherManager Weather;
            public Table Into;
            public int Generation;
        }

        private static volatile Table _published;
        private static Table _current;
        // The tables refilled in turn (main thread picks one that is neither _current nor _published); the snapshot
        // reused (a request is made only while no build runs). Both dropped at the city's end, with the generation
        // moved on so a build still running for the old city is never published to the next.
        private static Table[] _tables = new Table[3];
        private static Snapshot _snapshot;
        private static volatile int _generation;
        private static Thread _builder;
        private static readonly AutoResetEvent BuildNow = new AutoResetEvent(false);
        private static volatile Snapshot _request;
        private static volatile bool _building;
        private static volatile Exception _buildError;
        private static float _nextRebuild;

        // ---- counted between reports
        private static int _frames, _uploads;
        private static long _frameTicks, _drawCalls, _visibleKinds, _fallbackDrawn;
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
            RealLight.Performance.Snapshot window = FrameRecorder.Latest;
            if (window != null)
                Log.Msg("gpu trees: before switching " + (on ? "ON" : "OFF") + ", " + TreeInstancer.Describe(window));
            Enabled = on;
            if (on)
                _failed = false;
            Log.Msg("gpu trees: " + (on ? "ON" : "OFF") + " (" + why + ")" + (_current != null ? ", table " + _current.Records + " trees in " + Chunks.Count + " chunks" : ", the table not built yet"));
            PerfSettings.Values.GpuTrees = on;
            PerfSettings.Save();
        }

        /// <summary>True when this frame's trees can be drawn from the GPU: on, the resources made, a table uploaded.</summary>
        public static bool Ready
        {
            get { return Enabled && Allowed && !_failed && !_resourcesFailed && _current != null && RenderProbe.Replaced > 0; }
        }

        // ---------------------------------------------------------------- each frame

        /// <summary>
        /// Every frame from TreeLoop's prefix (whatever is on): the table kept up to date while this is on.
        /// Returns true when the trees were drawn here (the caller then skips the game's walk).
        /// </summary>
        public static bool Frame(TreeManager manager, RenderManager.CameraInfo cameraInfo)
        {
            if (!Enabled || !Allowed || _failed)
                return false;

            try
            {
                if (!EnsureResources())
                    return false;

                KeepTableFresh(manager);
                if (_current == null)
                    return false;

                long t0 = Stopwatch.GetTimestamp();
                int kinds = PrefabCollection<TreeInfo>.PrefabCount();
                if (kinds > _current.KindCount)
                    kinds = _current.KindCount;
                UploadKinds(kinds);
                int visibleKinds = UploadGroups(manager, kinds);
                Dispatch(cameraInfo, kinds);
                Draw(cameraInfo, kinds);
                DrawFallback(cameraInfo);
                _frameTicks += Stopwatch.GetTimestamp() - t0;
                _visibleKinds += visibleKinds;
                _frames++;

                float now = Time.realtimeSinceStartup;
                if (now >= _nextReport)
                {
                    _nextReport = now + ReportEverySeconds;
                    Report();
                }

                return true;
            }
            catch (Exception e)
            {
                _failed = true;
                Log.Error("gpu trees: an error; the trees go back to the tree loop / the game until this is switched off and on.", e);
                return false;
            }
        }

        private static bool EnsureResources()
        {
            if (_cs != null)
                return true;
            if (_resourcesFailed)
                return false;

            if (!ComputeDrawArgs.Work(SystemInfo.graphicsDeviceType))
            {
                _resourcesFailed = true;
                Log.Warn("gpu trees: not on " + SystemInfo.graphicsDeviceType + " (a compute shader writing draw arguments crashes Unity 5.6 there); the trees stay on the tree loop / the game");
                return false;
            }

            _cs = PerfShaders.GetCompute("GpuTreeCull");
            _nearShader = PerfShaders.Get(PerfShaders.TreeInstance);
            _billboardShader = PerfShaders.Get(PerfShaders.TreeBillboard);
            if (_cs == null || _nearShader == null || _billboardShader == null)
            {
                _resourcesFailed = true;
                _cs = null;
                Log.Warn("gpu trees: the compute shader or a tree shader is missing; not available");
                return false;
            }

            _kClear = _cs.FindKernel("Clear");
            _kCount = _cs.FindKernel("Count");
            _kScan = _cs.FindKernel("Scan");
            _kScatter = _cs.FindKernel("Scatter");
            _groupVisible = new ComputeBuffer(GroupCount, 4);
            _block = new MaterialPropertyBlock();
            _idVisible = Shader.PropertyToID("_RLPVisible");
            _idOffsets = Shader.PropertyToID("_RLPOffsets");
            _idSlot = Shader.PropertyToID("_RLPSlot");
            Log.Msg("gpu trees: compute shader and tree shaders ready (kernels " + _kClear + "/" + _kCount + "/" + _kScan + "/" + _kScatter + ")");
            return true;
        }

        // ---------------------------------------------------------------- the table

        private static void KeepTableFresh(TreeManager manager)
        {
            if (_buildError != null)
            {
                Exception e = _buildError;
                _buildError = null;
                throw new Exception("the table builder failed", e);
            }

            Table t = _published;
            if (t != null && !ReferenceEquals(t, _current))
                Upload(t);

            float now = Time.realtimeSinceStartup;
            if (!_building && now >= _nextRebuild)
            {
                _nextRebuild = now + RebuildEverySeconds;
                RequestBuild(manager);
            }
        }

        /// <summary>The kinds' values and the mods' state, taken on the main thread for the builder.</summary>
        private static void RequestBuild(TreeManager manager)
        {
            TreeLoop.FindModsOnce();
            int kinds = PrefabCollection<TreeInfo>.PrefabCount();
            Snapshot s = _snapshot;
            if (s == null || s.Kinds != kinds)
            {
                _snapshot = s = new Snapshot
                {
                    Kinds = kinds,
                    Ready = new bool[kinds],
                    Instanced = new bool[kinds],
                    Colour = new Color[kinds],
                    MinScale = new float[kinds],
                    MaxScale = new float[kinds],
                    MinBrightness = new float[kinds],
                    MaxBrightness = new float[kinds],
                };
            }

            s.Trees = manager.m_trees.m_buffer;
            s.Weather = Singleton<WeatherManager>.instance;
            s.Sway = 1f;
            s.Scaling = null;
            s.RandomRotation = false;
            s.Into = Spare();
            s.Generation = _generation;

            for (int i = 0; i < kinds; i++)
            {
                TreeInfo info = PrefabCollection<TreeInfo>.GetPrefab((uint)i);
                bool ready = info != null && info.m_prefabInitialized && info.m_generatedInfo != null && info.m_mesh != null;
                s.Ready[i] = ready;
                s.Instanced[i] = false;
                if (!ready)
                    continue;
                s.Instanced[i] = TreeInstancer.CanInstance(info);
                s.Colour[i] = info.m_defaultColor;
                s.MinScale[i] = info.m_minScale;
                s.MaxScale[i] = info.m_maxScale;
                s.MinBrightness[i] = info.m_minBrightness;
                s.MaxBrightness[i] = info.m_maxBrightness;
            }

            try
            {
                if (TreeLoop._tcScaling != null)
                    s.Scaling = TreeLoop._tcScaling.GetValue(null) as byte[];
                if (TreeLoop._tcRandomRotation != null)
                    s.RandomRotation = (bool)TreeLoop._tcRandomRotation.GetValue(null);
                if (TreeLoop._tcSway != null)
                    s.Sway = (float)TreeLoop._tcSway.GetValue(null);
            }
            catch (Exception)
            {
                s.Scaling = null;
            }

            if (_builder == null)
            {
                _builder = new Thread(BuilderLoop) { Name = "RealLight tree table", IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal };
                _builder.Start();
            }

            _request = s;
            _building = true;
            BuildNow.Set();
        }

        private static void BuilderLoop()
        {
            while (true)
            {
                BuildNow.WaitOne();
                Snapshot s = _request;
                if (s == null)
                {
                    _building = false;
                    continue;
                }

                try
                {
                    long t0 = Stopwatch.GetTimestamp();
                    Table t = Build(s, s.Into);
                    t.BuildTicks = Stopwatch.GetTimestamp() - t0;
                    if (s.Generation == _generation)
                        _published = t;
                }
                catch (Exception e)
                {
                    _buildError = e;
                }

                _building = false;
            }
        }

        /// <summary>A table to fill: one neither drawn from (_current) nor waiting to be uploaded (_published). Main thread.</summary>
        private static Table Spare()
        {
            Table current = _current, published = _published;
            for (int i = 0; i < _tables.Length; i++)
            {
                if (_tables[i] == null)
                    _tables[i] = new Table();
                if (!ReferenceEquals(_tables[i], current) && !ReferenceEquals(_tables[i], published))
                    return _tables[i];
            }

            throw new InvalidOperationException("no spare tree table (three tables, at most two in use)");
        }

        /// <summary>The table refilled from the game's trees (builder thread: no Unity calls).</summary>
        private static Table Build(Snapshot s, Table t)
        {
            TreeInstance[] trees = s.Trees;
            int kindWords = (s.Kinds + 63) / 64;
            t.KindCount = s.Kinds;
            t.KindWords = kindWords;
            int groupWords = GroupCount * kindWords;
            if (t.GroupKinds == null || t.GroupKinds.Length != groupWords)
                t.GroupKinds = new ulong[groupWords];
            else
                Array.Clear(t.GroupKinds, 0, groupWords);
            t.ChunkCount = 0;
            t.Records = 0;
            t.FallbackCount = 0;

            TreeRecordData[] chunk = null;
            int n = 0;
            TreeLoop.TintLookup tint = TreeLoop._tint;
            TreeLoop.SizeLookup sizeOf = TreeLoop._size;
            Func<uint, bool> farTree = TreeLoop._farTree;

            for (uint id = 1; id < trees.Length; id++)
            {
                ushort flags = trees[id].m_flags;
                if ((flags & 1) == 0 || (flags & 4) != 0 || (flags & 3840) == 0)
                    continue;
                int kind = trees[id].m_infoIndex;
                if (kind >= s.Kinds || !s.Ready[kind])
                    continue;
                if (!s.Instanced[kind])
                {
                    if (t.FallbackCount == t.Fallback.Length)
                        Array.Resize(ref t.Fallback, t.Fallback.Length * 2);
                    t.Fallback[t.FallbackCount++] = id;
                    continue;
                }

                TreeInstance tree = trees[id];
                Vector3 position = tree.Position;
                var r = new Randomizer(id);
                float scale = s.MinScale[kind] + r.Int32(10000) * (s.MaxScale[kind] - s.MinScale[kind]) * 0.0001f;
                float brightness = s.MinBrightness[kind] + r.Int32(10000) * (s.MaxBrightness[kind] - s.MinBrightness[kind]) * 0.0001f;
                if (s.Scaling != null && id < s.Scaling.Length)
                    scale = scale * (s.Scaling[id] * 0.02f);
                float size;
                if (sizeOf != null && sizeOf(id, out size))
                    scale = scale * size;

                Color colour = s.Colour[kind];
                Color tc;
                if (tint != null && tint(id, out tc))
                    colour = colour * tc;
                colour = colour * brightness;

                float sin = 0f, cos = 1f;
                if (s.RandomRotation)
                {
                    float sum = (float)((float)(position.x * position.x) + (float)(position.z * position.z));
                    float degrees = (float)(sum % 359f);
                    double radians = degrees * (Math.PI / 180.0);
                    sin = (float)Math.Sin(radians);
                    cos = (float)Math.Cos(radians);
                }

                float wind = s.Weather.GetWindSpeed(position) * s.Sway;
                int cx = Mathf.Clamp((int)(position.x / CellSize + CellResolution * 0.5f), 0, CellResolution - 1);
                int cz = Mathf.Clamp((int)(position.z / CellSize + CellResolution * 0.5f), 0, CellResolution - 1);
                int group = (cz * GroupResolution / CellResolution) * GroupResolution + cx * GroupResolution / CellResolution;
                bool far = farTree != null && farTree(id);
                t.GroupKinds[group * kindWords + (kind >> 6)] |= 1UL << (kind & 63);

                if (chunk == null || n == ChunkSize)
                {
                    if (chunk != null)
                        t.ChunkCounts[t.ChunkCount - 1] = n;
                    chunk = NextChunk(t);
                    n = 0;
                }

                chunk[n].Position = new Vector4(position.x, position.y, position.z, scale);
                chunk[n].Colour = new Vector4(TreeLoop.LinearOf(colour.r), TreeLoop.LinearOf(colour.g), TreeLoop.LinearOf(colour.b), wind);
                chunk[n].Extra = new Vector4(kind, sin, cos, group + (far ? 4096 : 0));
                n++;
                t.Records++;
            }

            if (chunk != null)
                t.ChunkCounts[t.ChunkCount - 1] = n;

            for (int c = 0; c < t.ChunkCount; c++)
                t.ChunkHashes[c] = Hash(t.Chunks[c], t.ChunkCounts[c]);
            return t;
        }

        /// <summary>The table's next chunk: kept from an earlier build when it has one, made only when the city needs more.</summary>
        private static TreeRecordData[] NextChunk(Table t)
        {
            int c = t.ChunkCount;
            if (c == t.Chunks.Length)
            {
                int capacity = Math.Max(4, c * 2);
                Array.Resize(ref t.Chunks, capacity);
                Array.Resize(ref t.ChunkCounts, capacity);
                Array.Resize(ref t.ChunkHashes, capacity);
            }

            if (t.Chunks[c] == null)
                t.Chunks[c] = new TreeRecordData[ChunkSize];
            t.ChunkCount = c + 1;
            return t.Chunks[c];
        }

        /// <summary>FNV-1a over a chunk's records (their floats' bits): equal hash, nothing to upload.</summary>
        private static uint Hash(TreeRecordData[] records, int count)
        {
            uint h = 2166136261u;
            for (int i = 0; i < count; i++)
            {
                h = Mix(h, records[i].Position);
                h = Mix(h, records[i].Colour);
                h = Mix(h, records[i].Extra);
            }

            return (h ^ (uint)count) * 16777619u;
        }

        private static uint Mix(uint h, Vector4 v)
        {
            h = (h ^ Bits(v.x)) * 16777619u;
            h = (h ^ Bits(v.y)) * 16777619u;
            h = (h ^ Bits(v.z)) * 16777619u;
            return (h ^ Bits(v.w)) * 16777619u;
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)]
        private struct FloatBits
        {
            [System.Runtime.InteropServices.FieldOffset(0)] public float F;
            [System.Runtime.InteropServices.FieldOffset(0)] public uint U;
        }

        private static uint Bits(float f)
        {
            var b = new FloatBits { F = f };
            return b.U;
        }

        /// <summary>A newly built table to the GPU: the chunks whose checksum changed, the visible buffer sized to it.</summary>
        private static void Upload(Table t)
        {
            for (int c = 0; c < t.ChunkCount; c++)
            {
                if (c >= Chunks.Count)
                {
                    Chunks.Add(new ComputeBuffer(ChunkSize, RecordStride));
                    ChunkHashes.Add(0);
                }

                if (ChunkHashes[c] != t.ChunkHashes[c] || _current == null)
                {
                    Chunks[c].SetData(t.Chunks[c]);
                    ChunkHashes[c] = t.ChunkHashes[c];
                    _uploads++;
                }
            }

            for (int c = Chunks.Count - 1; c >= t.ChunkCount; c--)
            {
                Chunks[c].Release();
                Chunks.RemoveAt(c);
                ChunkHashes.RemoveAt(c);
            }

            int need = Math.Max(ChunkSize, t.ChunkCount * ChunkSize);
            if (_visible == null || _visibleCapacity < need)
            {
                if (_visible != null)
                    _visible.Release();
                _visible = new ComputeBuffer(need, RecordStride);
                _visibleCapacity = need;
            }

            if (_current == null)
                Log.Msg("gpu trees: first table: " + t.Records + " trees in " + t.ChunkCount + " chunks, " + t.FallbackCount + " of kinds that cannot be instanced, built in " +
                        (t.BuildTicks * 1000.0 / Stopwatch.Frequency).ToString("F0") + " ms on its thread");
            _current = t;
        }

        // ---------------------------------------------------------------- the frame on the GPU

        private static void UploadKinds(int kinds)
        {
            if (_kindCapacity < kinds)
            {
                _kindCapacity = Math.Max(kinds, 64);
                if (_kinds != null) _kinds.Release();
                if (_kindMeshes != null) _kindMeshes.Release();
                if (_counts != null) _counts.Release();
                if (_cursor != null) _cursor.Release();
                if (_offsets != null) _offsets.Release();
                if (_args != null) _args.Release();
                _kinds = new ComputeBuffer(_kindCapacity, 16);
                _kindMeshes = new ComputeBuffer(_kindCapacity, 16);
                _counts = new ComputeBuffer(_kindCapacity * 4, 4);
                _cursor = new ComputeBuffer(_kindCapacity * 4, 4);
                _offsets = new ComputeBuffer(_kindCapacity * 4, 4);
                _args = new ComputeBuffer(_kindCapacity * 4 * 5, 4, ComputeBufferType.IndirectArguments);
                _kindData = new Vector4[_kindCapacity];
                _kindMeshData = new uint[_kindCapacity * 4];
                Array.Resize(ref _draws, _kindCapacity);
            }

            for (int i = 0; i < kinds; i++)
            {
                TreeInfo info = PrefabCollection<TreeInfo>.GetPrefab((uint)i);
                if (info == null || info.m_generatedInfo == null || info.m_mesh == null)
                {
                    _kindData[i] = Vector4.zero;
                    _kindMeshData[i * 4] = _kindMeshData[i * 4 + 1] = _kindMeshData[i * 4 + 2] = _kindMeshData[i * 4 + 3] = 0;
                    continue;
                }

                Mesh lod = info.m_lodMesh1;
                bool billboard = lod != null && info.m_lodMaterial != null;
                _kindData[i] = new Vector4(info.m_lodRenderDistance, info.m_generatedInfo.m_size.y * info.m_maxScale, info.m_generatedInfo.m_center.y, billboard ? 1f : 0f);
                _kindMeshData[i * 4] = info.m_mesh.GetIndexCount(0);
                _kindMeshData[i * 4 + 1] = info.m_mesh.GetIndexStart(0);
                _kindMeshData[i * 4 + 2] = billboard ? lod.GetIndexCount(0) : 0;
                _kindMeshData[i * 4 + 3] = billboard ? lod.GetIndexStart(0) : 0;
            }

            _kinds.SetData(_kindData);
            _kindMeshes.SetData(_kindMeshData);
        }

        private static ulong[] _visibleKindBits = new ulong[16];

        /// <summary>The render groups drawn one by one this frame, and the kinds present in them (to draw).</summary>
        private static int UploadGroups(TreeManager manager, int kinds)
        {
            Array.Clear(GroupVisibleData, 0, GroupVisibleData.Length);
            Table t = _current;
            if (_visibleKindBits.Length < t.KindWords)
                _visibleKindBits = new ulong[t.KindWords];
            Array.Clear(_visibleKindBits, 0, _visibleKindBits.Length);

            int layerBit = 1 << (manager.m_treeLayer & 31);
            FastList<RenderGroup> groups = Singleton<RenderManager>.instance.m_renderedGroups;
            for (int i = 0; i < groups.m_size; i++)
            {
                RenderGroup g = groups.m_buffer[i];
                if ((g.m_instanceMask & layerBit) == 0)
                    continue;
                int index = g.m_z * GroupResolution + g.m_x;
                if (index < 0 || index >= GroupCount)
                    continue;
                GroupVisibleData[index] = 1;
                int b = index * t.KindWords;
                for (int w = 0; w < t.KindWords; w++)
                    _visibleKindBits[w] |= t.GroupKinds[b + w];
            }

            _groupVisible.SetData(GroupVisibleData);
            int count = 0;
            for (int w = 0; w < t.KindWords; w++)
            {
                ulong bits = _visibleKindBits[w];
                while (bits != 0)
                {
                    bits &= bits - 1;
                    count++;
                }
            }

            return count;
        }

        private static void Dispatch(RenderManager.CameraInfo cameraInfo, int kinds)
        {
            int slots = kinds * 4;
            _cs.SetInt("_SlotCount", slots);
            _cs.SetInt("_Capacity", _visibleCapacity);
            _cs.SetVector("_CamPos", cameraInfo.m_position);
            _cs.SetVector("_CamForward", cameraInfo.m_forward);
            _cs.SetVector("_CamBoundsMin", cameraInfo.m_bounds.min);
            _cs.SetVector("_CamBoundsMax", cameraInfo.m_bounds.max);
            _cs.SetVector("_ShadowOffset", cameraInfo.m_shadowOffset);
            SetPlane(0, cameraInfo.m_planeA);
            SetPlane(1, cameraInfo.m_planeB);
            SetPlane(2, cameraInfo.m_planeC);
            SetPlane(3, cameraInfo.m_planeD);
            SetPlane(4, cameraInfo.m_planeE);
            SetPlane(5, cameraInfo.m_planeF);
            // 5.6's ComputeShader has no SetVectorArray: a float4[6] constant is 24 floats in order.
            for (int i = 0; i < 6; i++)
            {
                PlaneFloats[i * 4] = Planes[i].x;
                PlaneFloats[i * 4 + 1] = Planes[i].y;
                PlaneFloats[i * 4 + 2] = Planes[i].z;
                PlaneFloats[i * 4 + 3] = Planes[i].w;
            }

            _cs.SetFloats("_Planes", PlaneFloats);
            bool budget = ShadowBudget.Enabled && ShadowBudget.Allowed;
            float shadow = PerfSettings.Values.TreeShadowMetres;
            _cs.SetFloat("_ShadowDistance2", budget ? shadow * shadow : 1e30f);

            _cs.SetBuffer(_kClear, "_Counts", _counts);
            _cs.Dispatch(_kClear, (slots + 63) / 64, 1, 1);

            Table t = _current;
            for (int c = 0; c < t.ChunkCount; c++)
            {
                _cs.SetInt("_ChunkCount", t.ChunkCounts[c]);
                _cs.SetBuffer(_kCount, "_Trees", Chunks[c]);
                _cs.SetBuffer(_kCount, "_Kinds", _kinds);
                _cs.SetBuffer(_kCount, "_GroupVisible", _groupVisible);
                _cs.SetBuffer(_kCount, "_Counts", _counts);
                _cs.Dispatch(_kCount, (t.ChunkCounts[c] + 63) / 64, 1, 1);
            }

            _cs.SetBuffer(_kScan, "_Counts", _counts);
            _cs.SetBuffer(_kScan, "_Cursor", _cursor);
            _cs.SetBuffer(_kScan, "_Offsets", _offsets);
            _cs.SetBuffer(_kScan, "_Args", _args);
            _cs.SetBuffer(_kScan, "_KindMeshes", _kindMeshes);
            _cs.Dispatch(_kScan, 1, 1, 1);

            for (int c = 0; c < t.ChunkCount; c++)
            {
                _cs.SetInt("_ChunkCount", t.ChunkCounts[c]);
                _cs.SetBuffer(_kScatter, "_Trees", Chunks[c]);
                _cs.SetBuffer(_kScatter, "_Kinds", _kinds);
                _cs.SetBuffer(_kScatter, "_GroupVisible", _groupVisible);
                _cs.SetBuffer(_kScatter, "_Cursor", _cursor);
                _cs.SetBuffer(_kScatter, "_Offsets", _offsets);
                _cs.SetBuffer(_kScatter, "_Args", _args);
                _cs.SetBuffer(_kScatter, "_Visible", _visible);
                _cs.Dispatch(_kScatter, (t.ChunkCounts[c] + 63) / 64, 1, 1);
            }
        }

        private static void SetPlane(int i, Plane p)
        {
            Planes[i] = new Vector4(p.normal.x, p.normal.y, p.normal.z, p.distance);
        }

        /// <summary>Per kind present in a visible group: near (shadow part and not), billboard.</summary>
        private static void Draw(RenderManager.CameraInfo cameraInfo, int kinds)
        {
            var bounds = new Bounds(cameraInfo.m_position, new Vector3(40000f, 40000f, 40000f));
            for (int w = 0; w < _current.KindWords; w++)
            {
                ulong bits = _visibleKindBits[w];
                while (bits != 0)
                {
                    int bit = LowestBit(bits);
                    bits &= bits - 1;
                    int kind = w * 64 + bit;
                    if (kind >= kinds)
                        continue;
                    TreeInfo info = PrefabCollection<TreeInfo>.GetPrefab((uint)kind);
                    if (info == null || info.m_mesh == null)
                        continue;
                    KindDraw d = MaterialsFor(kind, info);
                    if (d == null)
                        continue;

                    int layer = info.m_prefabDataLayer;
                    for (int part = 0; part < 2; part++)
                    {
                        int slot = kind * 4 + part;
                        _block.Clear();
                        _block.SetFloat(_idSlot, slot);
                        Graphics.DrawMeshInstancedIndirect(info.m_mesh, 0, d.Near, bounds, _args, slot * 5 * 4, _block,
                                                           part == 0 ? ShadowCastingMode.On : ShadowCastingMode.Off, true, layer, null);
                        _drawCalls++;
                    }

                    if (d.Billboard != null)
                    {
                        int slot = kind * 4 + 2;
                        _block.Clear();
                        _block.SetFloat(_idSlot, slot);
                        Graphics.DrawMeshInstancedIndirect(info.m_lodMesh1, 0, d.Billboard, bounds, _args, slot * 5 * 4, _block, ShadowCastingMode.On, true, layer, null);
                        _drawCalls++;
                    }
                }
            }
        }

        private static int LowestBit(ulong bits)
        {
            int n = 0;
            while ((bits & 1UL) == 0)
            {
                bits >>= 1;
                n++;
            }

            return n;
        }

        /// <summary>The kind's two materials, made again when a mod swapped the game's (Volumetric Weather's wind on / off).</summary>
        private static KindDraw MaterialsFor(int kind, TreeInfo info)
        {
            KindDraw d = _draws[kind];
            if (d == null)
                _draws[kind] = d = new KindDraw();

            Material near = info.m_material;
            Shader nearShader = near != null ? near.shader : null;
            if (d.Near == null || !ReferenceEquals(near, d.NearSource) || !ReferenceEquals(nearShader, d.NearSourceShader))
            {
                if (d.Near != null)
                    UnityEngine.Object.Destroy(d.Near);
                d.Near = null;
                d.NearSource = near;
                d.NearSourceShader = nearShader;
                if (near == null)
                    return null;
                d.Near = Make(_nearShader, near, nearShader != null && nearShader.name == "VolumetricClouds/TreesDefault", info.name + " near");
            }

            Material lod = info.m_lodMaterial;
            Shader lodShader = lod != null ? lod.shader : null;
            if (!ReferenceEquals(lod, d.BillboardSource) || !ReferenceEquals(lodShader, d.BillboardSourceShader) || (d.Billboard == null && lod != null && info.m_lodMesh1 != null))
            {
                if (d.Billboard != null)
                    UnityEngine.Object.Destroy(d.Billboard);
                d.Billboard = null;
                d.BillboardSource = lod;
                d.BillboardSourceShader = lodShader;
                if (lod != null && info.m_lodMesh1 != null)
                    d.Billboard = Make(_billboardShader, lod, lodShader != null && lodShader.name == "VolumetricClouds/TreesGroup", info.name + " billboard");
            }

            d.Near.SetBuffer(_idVisible, _visible);
            d.Near.SetBuffer(_idOffsets, _offsets);
            if (d.Billboard != null)
            {
                d.Billboard.SetBuffer(_idVisible, _visible);
                d.Billboard.SetBuffer(_idOffsets, _offsets);
            }

            return d;
        }

        private static Material Make(Shader shader, Material source, bool vw, string name)
        {
            var m = new Material(shader);
            m.CopyPropertiesFromMaterial(source);
            m.renderQueue = source.renderQueue;
            m.name = "RealLight gpu trees " + name + (vw ? " (VW wind)" : "");
            m.EnableKeyword("RLP_GPU_TABLE");
            if (vw)
                m.EnableKeyword("RLP_VW_WIND");
            return m;
        }

        /// <summary>Trees of kinds that cannot be instanced: the game's own static RenderInstance, after the game's frustum test.</summary>
        private static void DrawFallback(RenderManager.CameraInfo cameraInfo)
        {
            Table t = _current;
            if (t.FallbackCount == 0)
                return;
            TreeInstance[] trees = Singleton<TreeManager>.instance.m_trees.m_buffer;
            Vector4 objectIndex = RenderManager.DefaultColorLocation;
            objectIndex.z = -1f;
            for (int i = 0; i < t.FallbackCount; i++)
            {
                uint id = t.Fallback[i];
                if (id >= trees.Length)
                    continue;
                TreeInstance tree = trees[id];
                TreeInfo info = tree.Info;
                if (info == null || info.m_generatedInfo == null)
                    continue;
                Vector3 position = tree.Position;
                if (!cameraInfo.Intersect(position, info.m_generatedInfo.m_size.y * info.m_maxScale))
                    continue;
                var r = new Randomizer(id);
                float scale = info.m_minScale + r.Int32(10000) * (info.m_maxScale - info.m_minScale) * 0.0001f;
                float brightness = info.m_minBrightness + r.Int32(10000) * (info.m_maxBrightness - info.m_minBrightness) * 0.0001f;
                float size;
                if (TreeLoop._size != null && TreeLoop._size(id, out size))
                    scale = scale * size;
                TreeInstance.RenderInstance(cameraInfo, info, position, scale, brightness, objectIndex, false);
                _fallbackDrawn++;
            }
        }

        private static void Report()
        {
            if (_frames == 0 || _current == null)
                return;
            double n = _frames;
            Log.Msg("gpu trees: " + _frames + " frames, a frame: " + (_frameTicks * 1000.0 / Stopwatch.Frequency / n).ToString("F2") + " ms on the main thread (uploads, " +
                    "dispatches, " + (_drawCalls / n).ToString("F0") + " indirect draws for " + (_visibleKinds / n).ToString("F0") + " kinds around, " +
                    (_fallbackDrawn / n).ToString("F0") + " trees the game's way) | table " + _current.Records + " trees, " + Chunks.Count + " chunks, " + _uploads +
                    " chunk uploads since, last built in " + (_current.BuildTicks * 1000.0 / Stopwatch.Frequency).ToString("F0") + " ms on its thread");
            _frames = 0;
            _frameTicks = _drawCalls = _visibleKinds = _fallbackDrawn = 0;
            _uploads = 0;
        }

        /// <summary>The city has gone: every buffer and material.</summary>
        public static void Clear()
        {
            Allowed = false;
            foreach (ComputeBuffer b in Chunks)
                b.Release();
            Chunks.Clear();
            ChunkHashes.Clear();
            foreach (ComputeBuffer b in new[] { _kinds, _kindMeshes, _groupVisible, _counts, _cursor, _offsets, _args, _visible })
            {
                if (b != null)
                    b.Release();
            }

            _kinds = _kindMeshes = _groupVisible = _counts = _cursor = _offsets = _args = _visible = null;
            _kindCapacity = _visibleCapacity = 0;
            foreach (KindDraw d in _draws)
            {
                if (d == null)
                    continue;
                if (d.Near != null)
                    UnityEngine.Object.Destroy(d.Near);
                if (d.Billboard != null)
                    UnityEngine.Object.Destroy(d.Billboard);
            }

            _draws = new KindDraw[0];
            _generation++;
            _current = null;
            _published = null;
            _tables = new Table[3];
            _snapshot = null;
            _cs = null;
            _resourcesFailed = false;
        }
    }
}
