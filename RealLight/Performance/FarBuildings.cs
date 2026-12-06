using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using ColossalFramework;
using HarmonyLib;
using UnityEngine;

namespace RealLight.Performance
{
    /// <summary>
    /// Buildings, step 1 (the author, 2026-12-02: "let's start with buildings ... one option in the Performance
    /// tab"): a FAR building -- past its kind's near-mesh distance, so the game would only queue it into its
    /// kind's LOD pack -- no longer goes through the game's per-building work. The game's walk
    /// (BuildingManager.EndRenderingImpl) calls <see cref="Render"/> in place of Building.RenderInstance; for a
    /// plain, finished building far away it does what the game's code does for it, in the game's own order and
    /// arithmetic, and nothing else: the garbage bins (the game's call: Garbage Bin Manager's prefix still runs),
    /// the building's per-frame state (fire damage, abandoned, production), the LOD pack (the game's own
    /// Building.RenderLod draws it, so Real Glass's middle-distance glass is still drawn), the props and trees on
    /// it (the game's RenderProps call). The picture is the game's; only the calls in between are gone:
    /// CommonBuildingAI.RenderInstance, BuildingAI.RenderInstance / RenderMeshes / RenderMesh and the other mods'
    /// prefixes and postfixes on those (Masterplan's, Real Glass's near-only postfix).
    /// </summary>
    /// <remarks>
    /// The game's code read from the IL (2026-12-02):
    /// - Building.RenderInstance(cameraInfo, id, layerMask): (m_flags &amp; Created|Deleted|Hidden) == Created; the
    ///   kind's layer in the mask; CameraInfo.Intersect(m_position + (0, (m_size.y - m_baseHeight) / 2, 0),
    ///   m_renderSize + m_baseHeight / 2); RenderManager.RequireInstance(id, 1, out index); then the private
    ///   overload: m_dirty -> the AI's RefreshInstance; the AI's RenderInstance; the problem icon.
    /// - CommonBuildingAI.RenderInstance, finished and not burned down (flags &amp; Completed|BurnedDown ==
    ///   Completed): RenderGarbageBins unless m_hideGarbageBins; m_dataVector0.x = max(0, (lerp of the frames'
    ///   fire damage - 127) / 128), .z = abandoned; m_dataVector3.w = the frames' production state; then
    ///   BuildingAI.RenderInstance = RenderMeshes + RenderProps(.., true, true); then the fire, when burning.
    /// - BuildingAI.RenderMeshes: m_rendered = true; RenderMesh for m_mesh; then the sub-meshes by flags.
    /// - BuildingAI.RenderMesh, far (!CheckRenderDistance(instance.m_position, m_minLodDistance)), no height or
    ///   water map: m_lodLocations/States/ObjectIndices/Colors[m_lodCount] = m_dataMatrix1 / m_dataVector0 /
    ///   m_dataVector3 / m_dataColor0.linear, m_lodMin/Max grown by m_position, ++m_lodCount, RenderLod when full.
    /// Anything else goes the game's way, whole: near buildings, sub-meshes, height and water maps, an override
    /// renderer, burning, collapsed, under construction, a problem icon, a dirty instance, an info view, a kind
    /// whose AI overrides those methods, a building Masterplan reshapes, and everything while another mod we do
    /// not know patches one of the methods skipped.
    /// </remarks>
    public static class FarBuildings
    {
        private const float ReportEverySeconds = 10f;
        private const uint CreatedDeletedHidden = 134217731u;
        private const uint Completed = 65536u;
        private const uint CompletedOrBurned = 4259840u;
        private const uint Abandoned = 262144u;

        /// <summary>Calls swapped in BuildingManager.EndRenderingImpl (2: the two grids).</summary>
        public static int Replaced;

        public static bool Enabled { get; private set; }

        // This frame's decisions, made once at the walk's start.
        private static bool _skipping;
        private static bool _infoView;
        private static object[] _reshaped;
        private static float _nextReshapeRead;
        private static FieldInfo _reshapeEntries;
        private static bool _reshapeLooked;
        private static string _standDown;
        private static bool _checkedPatches;
        private static PerfController _city;

        // Per kind (BuildingInfo.m_prefabDataIndex): 0 not decided, 1 can skip, -1 cannot.
        private static sbyte[] _kind = new sbyte[0];

        // Counted between reports.
        private static int _frames;
        private static long _walked, _skipped, _near, _kindNo, _state, _icon, _dirty, _reshapedKept, _infoKept, _skipTicks;
        private static float _nextReport;
        private static int _kindsNo, _kindsYes;

        // ---------------------------------------------------------------- the walk

        /// <summary>Put at the start of BuildingManager.EndRenderingImpl by the transpiler: this frame's switches.</summary>
        public static void BeginFrame()
        {
            // A new city (its controller is new): the per-kind answers were the last city's prefab indices.
            PerfController city = PerfController.Instance;
            if (!ReferenceEquals(city, _city))
            {
                _city = city;
                Clear();
            }

            bool want = Settings.FastBuildings != null && Settings.FastBuildings.value && city != null && Replaced > 0;
            if (want != Enabled)
                Switch(want);

            _skipping = false;
            if (!Enabled)
                return;

            if (!_checkedPatches)
            {
                _checkedPatches = true;
                try
                {
                    _standDown = FarBuildingsHarmony.UnknownPatches();
                }
                catch (Exception e)
                {
                    _standDown = "the other mods' patches could not be read (" + e.Message + ")";
                }

                if (_standDown != null)
                    Log.Warn("far buildings: stands down, every building goes the game's way: " + _standDown);
            }

            if (_standDown != null)
                return;

            float now = Time.realtimeSinceStartup;
            if (now >= _nextReshapeRead)
            {
                _nextReshapeRead = now + 1f;
                ReadReshaped();
            }

            InfoManager infos = Singleton<InfoManager>.instance;
            _infoView = infos != null && infos.CurrentMode != InfoManager.InfoMode.None;
            _skipping = true;
            _frames++;

            if (now >= _nextReport)
            {
                _nextReport = now + ReportEverySeconds;
                Report();
            }
        }

        /// <summary>
        /// In place of Building.RenderInstance(cameraInfo, buildingID, layerMask) in the walk: the game's call when
        /// off; when on, the game's own first steps, then a far plain building done here and the rest the game's way.
        /// </summary>
        public static void Render(ref Building data, RenderManager.CameraInfo cameraInfo, ushort buildingID, int layerMask)
        {
            if (!_skipping)
            {
                data.RenderInstance(cameraInfo, buildingID, layerMask);
                return;
            }

            // Building.RenderInstance(3 args), as the game has it.
            uint flags = (uint)data.m_flags;
            if ((flags & CreatedDeletedHidden) != 1u)
                return;
            BuildingInfo info = data.Info;
            if (info == null || (layerMask & (1 << info.m_prefabDataLayer)) == 0)
                return;
            Vector3 position = data.m_position;
            float radius = info.m_renderSize + data.m_baseHeight * 0.5f;
            position.y += (info.m_size.y - data.m_baseHeight) * 0.5f;
            if (!cameraInfo.Intersect(position, radius))
                return;
            RenderManager render = Singleton<RenderManager>.instance;
            uint index;
            if (!render.RequireInstance(buildingID, 1u, out index))
                return;

            _walked++;
            if (!CanSkip(ref data, flags, cameraInfo, buildingID, info, ref render.m_instances[index]))
            {
                // The game's call: it does the steps above again (cheap) and everything else.
                data.RenderInstance(cameraInfo, buildingID, layerMask);
                return;
            }

            if (_compareLeft > 0)
            {
                // The look check: the game draws this one, and the entry it queued must be the one Skip would have.
                _compareLeft--;
                Compare(ref data, flags, cameraInfo, buildingID, layerMask, info, ref render.m_instances[index]);
                return;
            }

            long t0 = Stopwatch.GetTimestamp();
            Skip(ref data, flags, cameraInfo, buildingID, layerMask, info, ref render.m_instances[index]);
            _skipTicks += Stopwatch.GetTimestamp() - t0;
            _skipped++;
        }

        private static bool CanSkip(ref Building data, uint flags, RenderManager.CameraInfo cameraInfo, ushort buildingID, BuildingInfo info,
                                    ref RenderManager.Instance instance)
        {
            if (_infoView)
            {
                _infoKept++;
                return false;
            }

            if (!KindCanSkip(info))
            {
                _kindNo++;
                return false;
            }

            if ((flags & CompletedOrBurned) != Completed || data.m_fireIntensity != 0)
            {
                _state++;
                return false;
            }

            if (data.m_problems.IsNotNone)
            {
                _icon++;
                return false;
            }

            if (instance.m_dirty)
            {
                _dirty++;
                return false;
            }

            object[] reshaped = _reshaped;
            if (reshaped != null && buildingID < reshaped.Length && reshaped[buildingID] != null)
            {
                _reshapedKept++;
                return false;
            }

            if (cameraInfo.CheckRenderDistance(instance.m_position, info.m_minLodDistance))
            {
                _near++;
                return false;
            }

            return true;
        }

        /// <summary>The game's code for a far, finished building (CommonBuildingAI.RenderInstance's branch), in its order.</summary>
        private static void Skip(ref Building data, uint flags, RenderManager.CameraInfo cameraInfo, ushort buildingID, int layerMask, BuildingInfo info,
                                 ref RenderManager.Instance instance)
        {
            var ai = (CommonBuildingAI)info.m_buildingAI;
            if (!ai.m_hideGarbageBins)
                ai.RenderGarbageBins(cameraInfo, buildingID, ref data, layerMask, ref instance);

            States(ref data, flags, buildingID, ref instance, out instance.m_dataVector0.x, out instance.m_dataVector0.z, out instance.m_dataVector3.w);

            // BuildingAI.RenderMeshes -> RenderMesh, the far branch (no height or water map, no sub-mesh: CanSkip).
            BuildingInfo mine = ai.m_info;
            mine.m_rendered = true;
            int n = mine.m_lodCount;
            mine.m_lodLocations[n] = instance.m_dataMatrix1;
            mine.m_lodStates[n] = instance.m_dataVector0;
            mine.m_lodObjectIndices[n] = instance.m_dataVector3;
            mine.m_lodColors[n] = instance.m_dataColor0.linear;
            mine.m_lodMin = Vector3.Min(mine.m_lodMin, instance.m_position);
            mine.m_lodMax = Vector3.Max(mine.m_lodMax, instance.m_position);
            mine.m_lodCount = n + 1;
            if (n + 1 == mine.m_lodLocations.Length)
                Building.RenderLod(cameraInfo, mine);

            ai.RenderProps(cameraInfo, buildingID, ref data, layerMask, ref instance, true, true);
        }

        /// <summary>CommonBuildingAI.RenderInstance's state values: fire damage (vector0.x), abandoned (vector0.z), production (vector3.w).</summary>
        private static void States(ref Building data, uint flags, ushort buildingID, ref RenderManager.Instance instance, out float fire, out float abandoned,
                                   out float production)
        {
            SimulationManager sim = Singleton<SimulationManager>.instance;
            uint offset = (uint)(buildingID << 8) / 49152u;
            uint frame = sim.m_referenceFrameIndex - offset;
            float t = ((frame & 255u) + sim.m_referenceTimer) * 0.00390625f;
            Building.Frame before = data.GetFrameData(frame - 512u);
            Building.Frame after = data.GetFrameData(frame - 256u);
            fire = Mathf.Max(0f, (Mathf.Lerp(before.m_fireDamage, after.m_fireDamage, t) - 127f) * 0.0078125f);
            abandoned = (flags & Abandoned) != 0 ? 1f : 0f;
            if (after.m_productionState < before.m_productionState)
            {
                production = Mathf.Lerp(before.m_productionState, after.m_productionState + 256f, t) * 0.00390625f;
                if (production >= 1f)
                    production -= 1f;
            }
            else
            {
                production = Mathf.Lerp(before.m_productionState, after.m_productionState, t) * 0.00390625f;
            }
        }

        // ---------------------------------------------------------------- the look check

        /// <summary>How many skippable buildings the game still draws for the check, after a load or switching on.</summary>
        private const int CompareCount = 300;
        private static int _compareLeft;
        private static int _compared, _comparedFlushed, _compareDiffer;
        private static string _compareFirst;

        /// <summary>
        /// A skippable building drawn the game's way; the entry the game queued in the kind's LOD pack is compared with what Skip
        /// would have queued. Any difference: the switch stands down for the city (every building the game's way).
        /// </summary>
        private static void Compare(ref Building data, uint flags, RenderManager.CameraInfo cameraInfo, ushort buildingID, int layerMask, BuildingInfo info,
                                    ref RenderManager.Instance instance)
        {
            BuildingInfo mine = ((CommonBuildingAI)info.m_buildingAI).m_info;
            float fire, abandoned, production;
            States(ref data, flags, buildingID, ref instance, out fire, out abandoned, out production);
            Vector4 state = instance.m_dataVector0;
            state.x = fire;
            state.z = abandoned;
            Vector4 objectIndex = instance.m_dataVector3;
            objectIndex.w = production;
            Matrix4x4 location = instance.m_dataMatrix1;
            Vector4 colour = instance.m_dataColor0.linear;
            int n = mine.m_lodCount;

            data.RenderInstance(cameraInfo, buildingID, layerMask);

            if (mine.m_lodCount != n + 1)
            {
                // The pack was full and drawn (count back to 0): nothing left to read.
                _comparedFlushed++;
                return;
            }

            _compared++;
            string field = null;
            if (!Near(mine.m_lodStates[n], state)) field = "state " + mine.m_lodStates[n] + " vs " + state;
            else if (!Near(mine.m_lodObjectIndices[n], objectIndex)) field = "object index " + mine.m_lodObjectIndices[n] + " vs " + objectIndex;
            else if (mine.m_lodLocations[n] != location) field = "location";
            else if (!Near(mine.m_lodColors[n], colour)) field = "colour " + mine.m_lodColors[n] + " vs " + colour;

            if (field != null)
            {
                _compareDiffer++;
                if (_compareFirst == null)
                    _compareFirst = info.name + ": " + field;
            }

            if (_compareLeft == 0)
                CompareDone();
        }

        private static bool Near(Vector4 a, Vector4 b)
        {
            return Mathf.Abs(a.x - b.x) <= 1e-5f && Mathf.Abs(a.y - b.y) <= 1e-5f && Mathf.Abs(a.z - b.z) <= 1e-5f && Mathf.Abs(a.w - b.w) <= 1e-5f;
        }

        private static void CompareDone()
        {
            Log.Msg("far buildings compare: " + _compared + " buildings checked against the game's LOD entry (" + _comparedFlushed +
                    " more fell on a full pack), " + _compareDiffer + " differ" + (_compareFirst != null ? ", first " + _compareFirst : ""));
            if (_compareDiffer > 0)
            {
                _skipping = false;
                _standDown = "the look check found " + _compareDiffer + " buildings queued differently from the game (" + _compareFirst + ")";
                Log.Warn("far buildings: stands down, every building goes the game's way: " + _standDown);
            }
        }

        /// <summary>A kind whose drawing the game does as read above, decided once.</summary>
        private static bool KindCanSkip(BuildingInfo info)
        {
            int i = info.m_prefabDataIndex;
            if (i < 0)
                return false;
            if (i >= _kind.Length)
                Array.Resize(ref _kind, Math.Max(i + 1, _kind.Length * 2 + 64));
            sbyte k = _kind[i];
            if (k == 0)
            {
                k = Decide(info) ? (sbyte)1 : (sbyte)-1;
                _kind[i] = k;
                if (k > 0)
                    _kindsYes++;
                else
                    _kindsNo++;
            }

            return k > 0;
        }

        private static readonly Dictionary<Type, bool> AiOk = new Dictionary<Type, bool>();

        private static bool Decide(BuildingInfo info)
        {
            BuildingAI ai = info.m_buildingAI;
            if (!(ai is CommonBuildingAI) || !ReferenceEquals(ai.m_info, info))
                return false;
            if (info.m_mesh == null || info.m_overrideMainRenderer != null || info.m_requireHeightMap || info.m_requireWaterMap)
                return false;
            if (info.m_subMeshes != null && info.m_subMeshes.Length != 0)
                return false;
            if (info.m_lodLocations == null || info.m_lodLocations.Length == 0 || info.m_lodStates == null || info.m_lodObjectIndices == null ||
                info.m_lodColors == null || info.m_lodStates.Length < info.m_lodLocations.Length || info.m_lodObjectIndices.Length < info.m_lodLocations.Length ||
                info.m_lodColors.Length < info.m_lodLocations.Length)
                return false;

            Type type = ai.GetType();
            bool ok;
            if (!AiOk.TryGetValue(type, out ok))
            {
                ok = DeclaredBy(type, "RenderInstance", typeof(CommonBuildingAI)) && DeclaredBy(type, "RenderMeshes", typeof(BuildingAI));
                AiOk[type] = ok;
            }

            return ok;
        }

        private static bool DeclaredBy(Type type, string name, Type expected)
        {
            MethodInfo m = type.GetMethod(name, BindingFlags.Public | BindingFlags.Instance, null,
                new[] { typeof(RenderManager.CameraInfo), typeof(ushort), typeof(Building).MakeByRefType(), typeof(int), typeof(RenderManager.Instance).MakeByRefType() },
                null);
            return m != null && m.DeclaringType == expected;
        }

        /// <summary>Masterplan's reshaped buildings (its ReshapeStore.Entries, by building), read about once a second; none without it.</summary>
        private static void ReadReshaped()
        {
            try
            {
                if (!_reshapeLooked)
                {
                    _reshapeLooked = true;
                    foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        Type t = a.GetType("Masterplan.Reshape.ReshapeStore", false);
                        if (t == null)
                            continue;
                        _reshapeEntries = t.GetField("Entries", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                        Log.Msg("far buildings: Masterplan " + (_reshapeEntries != null ? "found: its reshaped buildings go the game's way" : "found, but not its store: every building of it goes the game's way"));
                        break;
                    }
                }

                _reshaped = _reshapeEntries != null ? _reshapeEntries.GetValue(null) as object[] : null;
                if (_reshapeEntries == null && _reshapeLooked && MasterplanWithoutStore())
                    _reshaped = AllBuildings;
            }
            catch (Exception e)
            {
                _reshaped = AllBuildings;
                Log.Warn("far buildings: Masterplan's store could not be read, every building goes the game's way: " + e.Message);
            }
        }

        private static readonly object[] AllBuildings = MakeAll();

        private static object[] MakeAll()
        {
            var all = new object[49152];
            object mark = new object();
            for (int i = 0; i < all.Length; i++)
                all[i] = mark;
            return all;
        }

        private static bool _masterplanWithoutStore, _masterplanChecked;

        private static bool MasterplanWithoutStore()
        {
            if (_masterplanChecked)
                return _masterplanWithoutStore;
            _masterplanChecked = true;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (a.GetName().Name == "Masterplan")
                    _masterplanWithoutStore = true;
            }

            return _masterplanWithoutStore;
        }

        // ---------------------------------------------------------------- switching and the log

        private static void Switch(bool on)
        {
            Report();
            Snapshot window = FrameRecorder.Latest;
            if (window != null)
                Log.Msg("far buildings: before switching " + (on ? "ON" : "OFF") + ", " + Describe(window));
            Enabled = on;
            _checkedPatches = false;
            _standDown = null;
            _frames = 0;
            _walked = _skipped = _near = _kindNo = _state = _icon = _dirty = _reshapedKept = _infoKept = _skipTicks = 0;
            _nextReport = Time.realtimeSinceStartup + ReportEverySeconds;
            _compareLeft = on ? CompareCount : 0;
            _compared = _comparedFlushed = _compareDiffer = 0;
            _compareFirst = null;
            Log.Msg("far buildings: " + (on ? "ON" : "OFF") + " (" + Replaced + " calls in the walk swapped)" +
                    (on ? ", the first " + CompareCount + " far buildings drawn the game's way to check the look" : ""));
        }

        /// <summary>The window's numbers the A/B is read by, the buildings' draws among them (they must not change).</summary>
        public static string Describe(Snapshot s)
        {
            double camera = 0;
            foreach (CameraTime c in s.Cameras)
            {
                if (c.Name == "Main Camera")
                    camera = c.Ms;
            }

            string buildings = "buildings not timed";
            foreach (SystemTime t in s.Systems)
            {
                if (t.Name == "Buildings")
                    buildings = "buildings' code " + Snapshot.F(t.Ms, 2) + " ms, their draws " + Snapshot.F(t.DefaultCalls, 0) + " near + " + Snapshot.F(t.LodCalls, 0) +
                                " LOD packs holding " + Snapshot.F(t.BatchedCalls, 0);
            }

            return Snapshot.F(s.Fps, 1) + " fps, " + Snapshot.F(s.FrameMs, 1) + " ms a frame (main camera " + Snapshot.F(camera, 1) + ", render code " +
                   Snapshot.F(s.RenderMs, 1) + ", " + buildings + ", wait " + Snapshot.F(s.WaitMs, 1) + ", scripts " + Snapshot.F(s.ScriptsMs, 1) + ")";
        }

        private static void Report()
        {
            if (_frames == 0)
                return;
            double n = _frames;
            Log.Msg("far buildings: " + _frames + " frames, a frame: " + (_walked / n).ToString("F0") + " buildings in view, " + (_skipped / n).ToString("F0") +
                    " far ones done here in " + (_skipTicks * 1000.0 / Stopwatch.Frequency / n).ToString("F2") + " ms | the game's way: " + (_near / n).ToString("F0") +
                    " near, " + (_kindNo / n).ToString("F0") + " of kinds it must draw (" + _kindsNo + " such kinds, " + _kindsYes + " not), " +
                    (_state / n).ToString("F0") + " unfinished/burning, " + (_icon / n).ToString("F0") + " with a problem icon, " + (_dirty / n).ToString("F0") +
                    " refreshing, " + (_reshapedKept / n).ToString("F0") + " reshaped, " + (_infoKept / n).ToString("F0") + " in an info view");
            _frames = 0;
            _walked = _skipped = _near = _kindNo = _state = _icon = _dirty = _reshapedKept = _infoKept = _skipTicks = 0;
        }

        /// <summary>The city has gone: the per-kind answers (prefab indices are the next city's), Masterplan's store read again.</summary>
        public static void Clear()
        {
            _kind = new sbyte[0];
            _kindsNo = _kindsYes = 0;
            _reshaped = null;
            _nextReshapeRead = 0f;
            _checkedPatches = false;
            _standDown = null;
            if (Enabled)
                Log.Msg("far buildings: the city closed");
            Enabled = false;
            _skipping = false;
        }

        // ---------------------------------------------------------------- Harmony

        /// <summary>BuildingManager.EndRenderingImpl: the walk.</summary>
        public static MethodInfo Target()
        {
            return typeof(BuildingManager).GetMethod("EndRenderingImpl", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly,
                null, new[] { typeof(RenderManager.CameraInfo) }, null);
        }

        /// <summary>The public Building.RenderInstance(CameraInfo, ushort, int): the walk's call.</summary>
        public static MethodInfo GameCall()
        {
            return typeof(Building).GetMethod("RenderInstance", BindingFlags.Public | BindingFlags.Instance, null,
                new[] { typeof(RenderManager.CameraInfo), typeof(ushort), typeof(int) }, null);
        }

        /// <summary>BeginFrame first, then every call of the walk to Building.RenderInstance swapped for <see cref="Render"/> (same stack).</summary>
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo game = GameCall();
            MethodInfo ours = typeof(FarBuildings).GetMethod("Render", BindingFlags.Public | BindingFlags.Static);
            MethodInfo begin = typeof(FarBuildings).GetMethod("BeginFrame", BindingFlags.Public | BindingFlags.Static);
            var list = new List<CodeInstruction>(instructions);
            int swapped = 0;
            if (game != null && ours != null)
            {
                foreach (CodeInstruction c in list)
                {
                    if ((c.opcode == OpCodes.Call || c.opcode == OpCodes.Callvirt) && c.operand is MethodInfo && (MethodInfo)c.operand == game)
                    {
                        c.opcode = OpCodes.Call;
                        c.operand = ours;
                        swapped++;
                    }
                }
            }

            Replaced = swapped;
            if (swapped > 0 && begin != null)
                list.Insert(0, new CodeInstruction(OpCodes.Call, begin));
            return list;
        }
    }

    /// <summary>Harmony's own types only here: compiled when Harmony is there.</summary>
    internal static class FarBuildingsHarmony
    {
        /// <summary>The methods a skipped building no longer goes through.</summary>
        private static IEnumerable<MethodBase> Skipped()
        {
            Type[] five = { typeof(RenderManager.CameraInfo), typeof(ushort), typeof(Building).MakeByRefType(), typeof(int), typeof(RenderManager.Instance).MakeByRefType() };
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            yield return typeof(Building).GetMethod("RenderInstance", all, null,
                new[] { typeof(RenderManager.CameraInfo), typeof(ushort), typeof(int), typeof(BuildingInfo), typeof(RenderManager.Instance).MakeByRefType() }, null);
            yield return typeof(Building).GetMethod("RenderInstance", all, null, new[] { typeof(RenderManager.CameraInfo), typeof(ushort), typeof(int) }, null);
            yield return typeof(CommonBuildingAI).GetMethod("RenderInstance", all, null, five, null);
            yield return typeof(BuildingAI).GetMethod("RenderInstance", all, null, five, null);
            yield return typeof(BuildingAI).GetMethod("RenderMeshes", all, null, five, null);
            yield return typeof(BuildingAI).GetMethod("RenderMesh", all, null,
                new[] { typeof(RenderManager.CameraInfo), typeof(ushort), typeof(Building).MakeByRefType(), typeof(BuildingInfo), typeof(RenderManager.Instance).MakeByRefType() }, null);
        }

        /// <summary>
        /// Another mod's patch on a skipped method, other than the ones read (Masterplan: reshaped buildings go the game's
        /// way; Real Glass: near-only there, its middle distance is on RenderLod, still called; Light and Shade's own): null when none.
        /// </summary>
        public static string UnknownPatches()
        {
            var found = new List<string>();
            var allowed = new HashSet<string> { typeof(Mod).Assembly.GetName().Name, "RealGlass", "Masterplan" };
            foreach (MethodBase m in Skipped())
            {
                if (m == null)
                    return "a method of the game's building drawing is missing";
                Patches info = Harmony.GetPatchInfo(m);
                if (info == null)
                    continue;
                foreach (ReadOnlyCollection<Patch> group in new[] { info.Prefixes, info.Postfixes, info.Transpilers, info.Finalizers })
                {
                    if (group == null)
                        continue;
                    foreach (Patch p in group)
                    {
                        string assembly = p.PatchMethod != null ? p.PatchMethod.DeclaringType.Assembly.GetName().Name : "?";
                        if (allowed.Contains(assembly))
                            continue;
                        found.Add(assembly + " (" + p.owner + ") on " + m.DeclaringType.Name + "." + m.Name);
                    }
                }
            }

            return found.Count == 0 ? null : string.Join("; ", found.ToArray());
        }
    }
}
