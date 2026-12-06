using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Text;
using ColossalFramework;
using ColossalFramework.Math;
using HarmonyLib;
using UnityEngine;

namespace RealLight.Performance
{
    /// <summary>
    /// Buildings' props worked out once per building and redrawn from that list (2026-12-02, stage 1 of "every prop on
    /// the graphics card"; the author: "Then let's do 2 stages first ... add a toggle in RealLight's Performance tab").
    ///
    /// The game's BuildingAI.RenderProps (the protected 8-argument body) does, for every prop of every building in view,
    /// every frame: a Randomizer, the district's and park's lookups, the parent building, GetVariation, the scale, GetColor,
    /// a matrix product and two virtual calls -- then PropInstance.RenderInstance or TreeInstance.RenderInstance. Only the
    /// last call changes from frame to frame. Here the rest is done once (our copy of the game's loop, without the camera's
    /// tests) and kept per building; each frame the list is replayed: the game's layer and distance tests, then the game's
    /// own RenderInstance with the live isActive and instance.m_dataVector3 (production, colour index). The batcher, the
    /// instancer, the shadow budget, the counters and other mods' patches on RenderInstance see the same calls.
    ///
    /// Only (renderFixed, renderNonfixed) = (true, true) calls (a standing building; collapsing ones split them). A whole
    /// building goes the game's way when the list cannot hold it: floating, a water-map, dynamic-colour or event-billboard
    /// prop, a prop with policy-bound variations (district or park policies change them without a refresh; Team ads also
    /// write the kind's colours), an AI overriding GetPropRenderID / GetPropColor / GetEventBillboardRect.
    /// A list is dropped when the game refreshes the building's render instance (BuildingAI.RefreshInstance: moved, upgraded,
    /// recoloured, terrain, back in view) and when its info, length or position no longer match; one kept building a frame
    /// is worked out again and compared (the audit).
    /// LOOK CHECK: the first <see cref="CompareCount"/> lists made after switching on are compared with the game's own calls
    /// for that building in that frame (its PropInstance / TreeInstance calls captured, argument by argument); any
    /// difference and it stands down for the city.
    /// </summary>
    public static class BuildingProps
    {
        private const int CompareCount = 300;
        private const int RecordsPerFrame = 256;
        private const float ReportEverySeconds = 10f;

        private const byte None = 0, Held = 1, GameWay = 2;

        /// <summary>The prefix, the postfix and the refresh hook are in.</summary>
        public static bool Hooked { get; internal set; }

        public static bool Enabled { get; private set; }

        private struct Entry
        {
            public PropInfo Prop;
            public TreeInfo Tree;
            public Vector3 Position;
            public float Scale, Angle, Brightness;
            public Color Color;
            public InstanceID Id;
            public int LayerBit;
            public bool HasEffects, ZeroZ, HeightMap;
        }

        // Per building (index = building id).
        private static Entry[][] _entries = new Entry[0][];
        private static int[] _count = new int[0];
        private static byte[] _state = new byte[0];
        private static BuildingInfo[] _info = new BuildingInfo[0];
        private static Vector3[] _at = new Vector3[0];
        private static Vector3[] _turn = new Vector3[0];
        private static int[] _length = new int[0];
        private static int _held;

        private static readonly Dictionary<BuildingInfo, bool> InfoOk = new Dictionary<BuildingInfo, bool>();
        private static readonly Dictionary<Type, bool> AiOk = new Dictionary<Type, bool>();
        private static int _kindsNo, _kindsYes;

        private static PerfController _city;
        private static bool _on;
        private static string _standDown;
        private static bool _checkedPatches;
        private static int _recordedThisFrame;
        private static int _auditId, _auditCursor;
        private static Entry[] _scratch = new Entry[64];

        // The log.
        private static int _frames;
        private static long _calls, _replayed, _walkedEntries, _recorded, _capped, _gameWayKind, _gameWayList, _refreshDrops, _guardDrops,
            _auditChecked, _auditChanged, _farOut, _ticks;
        private static float _nextReport;
        private static string _auditFirst;

        // ---------------------------------------------------------------- the frame

        /// <summary>A prefix on BuildingManager.EndRenderingImpl: this frame's switch.</summary>
        public static void BeginFrame()
        {
            try
            {
                PerfController city = PerfController.Instance;
                if (!ReferenceEquals(city, _city))
                {
                    _city = city;
                    Clear();
                }

                // A finished (or abandoned) look check's patches off first: a new city's Clear asks for it, and the
                // switch below may put them on again at once.
                if (_captureDone)
                {
                    _captureDone = false;
                    BuildingPropsHarmony.StopCapture();
                }

                bool want = Hooked && city != null && Settings.FastBuildingProps != null && Settings.FastBuildingProps.value;
                if (want != Enabled)
                    Switch(want);

                _on = false;
                if (!Enabled)
                    return;

                if (!_checkedPatches)
                {
                    _checkedPatches = true;
                    try
                    {
                        string unknown = BuildingPropsHarmony.UnknownPatches();
                        if (unknown != null)
                            StandDown("other mods patch what it skips: " + unknown);
                    }
                    catch (Exception e)
                    {
                        StandDown("the other mods' patches could not be read (" + e.Message + ")");
                    }
                }

                if (_standDown != null)
                    return;

                Size();
                _on = true;
                _frames++;
                _recordedThisFrame = 0;
                _auditId = NextAudit();

                float now = Time.realtimeSinceStartup;
                if (now >= _nextReport)
                {
                    _nextReport = now + ReportEverySeconds;
                    Report();
                }
            }
            catch (Exception e)
            {
                StandDown("error at the frame's start (" + e.GetType().Name + ": " + e.Message + ")");
            }
        }

        private static void Size()
        {
            int n = Singleton<BuildingManager>.instance.m_buildings.m_buffer.Length;
            if (_state.Length == n)
                return;
            _entries = new Entry[n][];
            _count = new int[n];
            _state = new byte[n];
            _info = new BuildingInfo[n];
            _at = new Vector3[n];
            _turn = new Vector3[n];
            _length = new int[n];
            _held = 0;
        }

        /// <summary>The next kept building, to be worked out again when the game draws it (one a frame).</summary>
        private static int NextAudit()
        {
            int n = _state.Length;
            for (int step = 0; step < 256 && n > 0; step++)
            {
                _auditCursor = (_auditCursor + 1) % n;
                if (_state[_auditCursor] == Held)
                    return _auditCursor;
            }

            return -1;
        }

        // ---------------------------------------------------------------- Harmony: BuildingAI.RenderProps (8 arguments)

        /// <summary>False: the props were drawn here from the building's list.</summary>
        public static bool Prefix(BuildingAI __instance, RenderManager.CameraInfo cameraInfo, ushort buildingID, ref Building data, int layerMask,
                                  ref RenderManager.Instance instance, bool renderFixed, bool renderNonfixed, bool isActive)
        {
            if (!_on || !renderFixed || !renderNonfixed)
                return true;

            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                BuildingInfo info = __instance.m_info;
                if (info == null || info.m_props == null || buildingID == 0 || buildingID >= _state.Length)
                    return true;
                // Finished, standing buildings only (building ones render two infos a frame through one instance).
                if ((data.m_flags & (Building.Flags.Completed | Building.Flags.Collapsed)) != Building.Flags.Completed)
                    return true;

                _calls++;
                // The game's own first test: nothing of the building's is drawn.
                if ((layerMask & info.m_treeLayers) == 0 && !cameraInfo.CheckRenderDistance(instance.m_position, info.m_maxPropDistance + 72f))
                {
                    _farOut++;
                    return false;
                }

                byte state = _state[buildingID];
                if (state != None && (!ReferenceEquals(_info[buildingID], info) || _length[buildingID] != data.Length || !Same(_at[buildingID], Translation(ref instance)) ||
                                      !Same(_turn[buildingID], Turn(ref data, ref instance))))
                {
                    Drop(buildingID);
                    _guardDrops++;
                    state = None;
                }

                if (state == GameWay)
                {
                    _gameWayList++;
                    return true;
                }

                if (state == None)
                {
                    if (!KindOk(info, __instance))
                    {
                        _gameWayKind++;
                        return true;
                    }

                    if (_recordedThisFrame >= RecordsPerFrame)
                    {
                        _capped++;
                        return true;
                    }

                    _recordedThisFrame++;
                    _recorded++;
                    int count;
                    if (!Record(info, buildingID, ref data, ref instance, ref _scratch, out count))
                    {
                        Keep(buildingID, info, ref data, ref instance, GameWay, null, 0);
                        _gameWayList++;
                        return true;
                    }

                    StutterProbe.Note(StutterProbe.Ev.PropList);
                    var list = new Entry[count];
                    Array.Copy(_scratch, list, count);
                    Keep(buildingID, info, ref data, ref instance, Held, list, count);

                    if (_compareLeft > 0 && !_capturing && BuildingPropsHarmony.Capturing)
                    {
                        // The game's way this time, its calls captured; the postfix compares them with the list.
                        _compareLeft--;
                        _capturing = true;
                        _captureId = buildingID;
                        Captured.Clear();
                        return true;
                    }
                }
                else if (buildingID == _auditId)
                {
                    _auditId = -1;
                    Audit(info, buildingID, ref data, ref instance);
                }

                if (_state[buildingID] != Held)
                    return true;

                _replayed++;
                Replay(cameraInfo, layerMask, isActive, ref instance, _entries[buildingID], _count[buildingID], null);
                return false;
            }
            catch (Exception e)
            {
                StandDown("error on building " + buildingID + " (" + e.GetType().Name + ": " + e.Message + ")");
                return true;
            }
            finally
            {
                _ticks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            }
        }

        /// <summary>After the game's RenderProps: a look check's capture is compared with the list.</summary>
        public static void Postfix(RenderManager.CameraInfo cameraInfo, ushort buildingID, int layerMask, ref RenderManager.Instance instance, bool isActive)
        {
            if (!_capturing || buildingID != _captureId)
                return;
            _capturing = false;
            try
            {
                // The capture's patches went (taken off, or another mod's unpatching): nothing to compare with.
                if (!BuildingPropsHarmony.Capturing)
                    return;

                Replayed.Clear();
                if (_state[buildingID] == Held)
                    Replay(cameraInfo, layerMask, isActive, ref instance, _entries[buildingID], _count[buildingID], Replayed);
                string diff = Differ(Captured, Replayed);
                _compared++;
                _comparedCalls += Captured.Count;
                if (diff != null)
                {
                    _compareDiffer++;
                    if (_compareFirst == null)
                        _compareFirst = "building " + buildingID + " (" + Short(_info[buildingID]) + "): " + diff;
                }

                if (_compareLeft == 0 || _compareDiffer > 0)
                    CompareDone();
            }
            catch (Exception e)
            {
                StandDown("the look check failed (" + e.GetType().Name + ": " + e.Message + ")");
            }
            finally
            {
                Captured.Clear();
                Replayed.Clear();
            }
        }

        /// <summary>BuildingAI.RefreshInstance (static) ran for a building: its list is the old instance's.</summary>
        public static void RefreshPostfix(ushort buildingID)
        {
            if (buildingID < _state.Length && _state[buildingID] != None)
            {
                Drop(buildingID);
                _refreshDrops++;
            }
        }

        private static Vector3 Translation(ref RenderManager.Instance instance)
        {
            return new Vector3(instance.m_dataMatrix1.m03, instance.m_dataMatrix1.m13, instance.m_dataMatrix1.m23);
        }

        /// <summary>What turns the list: the matrix's rotation (m00, m02) and the building's angle (Record reads both).</summary>
        private static Vector3 Turn(ref Building data, ref RenderManager.Instance instance)
        {
            return new Vector3(instance.m_dataMatrix1.m00, instance.m_dataMatrix1.m02, data.m_angle);
        }

        private static bool Same(Vector3 a, Vector3 b)
        {
            return a.x == b.x && a.y == b.y && a.z == b.z;
        }

        private static void Keep(ushort id, BuildingInfo info, ref Building data, ref RenderManager.Instance instance, byte state, Entry[] list, int count)
        {
            if (_state[id] == Held)
                _held--;
            _state[id] = state;
            _info[id] = info;
            _length[id] = data.Length;
            _at[id] = Translation(ref instance);
            _turn[id] = Turn(ref data, ref instance);
            _entries[id] = list;
            _count[id] = count;
            if (state == Held)
                _held++;
        }

        private static void Drop(ushort id)
        {
            if (_state[id] == Held)
                _held--;
            _state[id] = None;
            _entries[id] = null;
            _info[id] = null;
            _count[id] = 0;
        }

        // ---------------------------------------------------------------- the list

        /// <summary>
        /// The game's loop (BuildingAI.RenderProps, 8 arguments, renderFixed and renderNonfixed true) without the camera's tests:
        /// every prop and tree the building would draw, where and how. False: the building cannot be held as a list.
        /// </summary>
        private static bool Record(BuildingInfo info, ushort buildingID, ref Building data, ref RenderManager.Instance instance, ref Entry[] into, out int count)
        {
            count = 0;
            int length = data.Length;
            DistrictManager districts = Singleton<DistrictManager>.instance;
            byte district = districts.GetDistrict(data.m_position);
            Vector3 position = data.m_position;
            ushort parent = Building.FindParentBuilding(buildingID);
            if (parent != 0)
                position = Singleton<BuildingManager>.instance.m_buildings.m_buffer[parent].m_position;
            byte park = districts.GetPark(position);

            BuildingInfo.Prop[] props = info.m_props;
            if (into.Length < props.Length)
                into = new Entry[Math.Max(props.Length, into.Length * 2)];

            for (int i = 0; i < props.Length; i++)
            {
                BuildingInfo.Prop prop = props[i];
                var r = new Randomizer((buildingID << 6) | prop.m_index);
                if (r.Int32(100u) >= prop.m_probability || length < prop.m_requiredLength)
                    continue;

                PropInfo finalProp = prop.m_finalProp;
                TreeInfo finalTree = prop.m_finalTree;
                if (finalProp != null)
                {
                    finalProp = finalProp.GetVariation(ref r, ref districts.m_districts.m_buffer[district], park);
                    float scale = finalProp.m_minScale + r.Int32(10000u) * (finalProp.m_maxScale - finalProp.m_minScale) * 0.0001f;
                    Color color = finalProp.GetColor(ref r);
                    if (finalProp.m_requireWaterMap || finalProp.m_dynamicColor || finalProp.m_eventBillboard)
                        return false;

                    Vector3 at = instance.m_dataMatrix1.MultiplyPoint(prop.m_position);
                    bool zeroZ = false;
                    if (prop.m_fixedHeight)
                    {
                        if (info.m_requireHeightMap)
                            at.y = instance.m_extraData.GetUShort(i) * (1f / 64f);
                    }
                    else
                    {
                        if (!info.m_isFloating)
                            at.y = instance.m_extraData.GetUShort(i) * (1f / 64f);
                        zeroZ = !info.m_colorizeEverything || finalProp.m_isDecal;
                    }

                    InstanceID id = default(InstanceID);
                    if (info.m_randomEffectTiming)
                        id.SetBuildingProp(buildingID, i);
                    else
                        id.Building = buildingID;

                    into[count++] = new Entry
                    {
                        Prop = finalProp,
                        Position = at,
                        Scale = scale,
                        Angle = data.m_angle + prop.m_radAngle,
                        Color = color,
                        Id = id,
                        LayerBit = 1 << finalProp.m_prefabDataLayer,
                        HasEffects = finalProp.m_hasEffects,
                        ZeroZ = zeroZ,
                        HeightMap = finalProp.m_requireHeightMap,
                    };
                }
                else if (finalTree != null)
                {
                    finalTree = finalTree.GetVariation(ref r);
                    float scale = finalTree.m_minScale + r.Int32(10000u) * (finalTree.m_maxScale - finalTree.m_minScale) * 0.0001f;
                    float brightness = finalTree.m_minBrightness + r.Int32(10000u) * (finalTree.m_maxBrightness - finalTree.m_minBrightness) * 0.0001f;
                    Vector3 at = instance.m_dataMatrix1.MultiplyPoint(prop.m_position);
                    if (!prop.m_fixedHeight || info.m_requireHeightMap)
                        at.y = instance.m_extraData.GetUShort(i) * (1f / 64f);
                    into[count++] = new Entry
                    {
                        Tree = finalTree,
                        Position = at,
                        Scale = scale,
                        Brightness = brightness,
                        LayerBit = 1 << finalTree.m_prefabDataLayer,
                        ZeroZ = !info.m_colorizeEverything,
                    };
                }
            }

            return true;
        }

        /// <summary>The list drawn as the game's loop would draw it: its tests, then the game's own RenderInstance (or into a list for the look check).</summary>
        private static void Replay(RenderManager.CameraInfo cameraInfo, int layerMask, bool isActive, ref RenderManager.Instance instance, Entry[] list, int count,
                                   List<Call> into)
        {
            Vector4 objectIndex = instance.m_dataVector3;
            for (int i = 0; i < count; i++)
            {
                _walkedEntries++;
                if (list[i].Prop != null)
                {
                    PropInfo prop = list[i].Prop;
                    if ((layerMask & list[i].LayerBit) == 0 && !list[i].HasEffects)
                        continue;
                    if (!cameraInfo.CheckRenderDistance(list[i].Position, prop.m_maxRenderDistance))
                        continue;
                    Vector4 index = objectIndex;
                    if (list[i].ZeroZ)
                        index.z = 0f;
                    if (list[i].HeightMap)
                    {
                        if (into != null)
                            into.Add(new Call(prop, list[i].Id, list[i].Position, list[i].Scale, list[i].Angle, list[i].Color, index, isActive, instance.m_dataTexture0,
                                instance.m_dataVector1, instance.m_dataVector2));
                        else
                            PropInstance.RenderInstance(cameraInfo, prop, list[i].Id, list[i].Position, list[i].Scale, list[i].Angle, list[i].Color, index, isActive,
                                instance.m_dataTexture0, instance.m_dataVector1, instance.m_dataVector2);
                    }
                    else
                    {
                        if (into != null)
                            into.Add(new Call(prop, list[i].Id, list[i].Position, list[i].Scale, list[i].Angle, list[i].Color, index, isActive, null, Vector4.zero,
                                Vector4.zero));
                        else
                            PropInstance.RenderInstance(cameraInfo, prop, list[i].Id, list[i].Position, list[i].Scale, list[i].Angle, list[i].Color, index, isActive,
                                Vector4.zero);
                    }
                }
                else
                {
                    if ((layerMask & list[i].LayerBit) == 0)
                        continue;
                    Vector4 index = objectIndex;
                    if (list[i].ZeroZ)
                        index.z = 0f;
                    if (into != null)
                        into.Add(new Call(list[i].Tree, list[i].Position, list[i].Scale, list[i].Brightness, index));
                    else
                        TreeInstance.RenderInstance(cameraInfo, list[i].Tree, list[i].Position, list[i].Scale, list[i].Brightness, index, false);
                }
            }
        }

        /// <summary>A kept building worked out again and compared: a change no refresh announced (a mod editing m_props, ...).</summary>
        private static void Audit(BuildingInfo info, ushort buildingID, ref Building data, ref RenderManager.Instance instance)
        {
            _auditChecked++;
            int count;
            if (!Record(info, buildingID, ref data, ref instance, ref _scratch, out count))
            {
                Keep(buildingID, info, ref data, ref instance, GameWay, null, 0);
                _auditChanged++;
                if (_auditFirst == null)
                    _auditFirst = "building " + buildingID + " (" + Short(info) + ") can no longer be held as a list";
                return;
            }

            Entry[] held = _entries[buildingID];
            string diff = count != _count[buildingID] ? "count " + _count[buildingID] + " -> " + count : null;
            for (int i = 0; diff == null && i < count; i++)
            {
                if (!SameEntry(ref held[i], ref _scratch[i]))
                    diff = "entry " + i + " (" + Short(held[i].Prop != null ? (PrefabInfo)held[i].Prop : held[i].Tree) + ")";
            }

            if (diff == null)
                return;

            _auditChanged++;
            if (_auditFirst == null)
                _auditFirst = "building " + buildingID + " (" + Short(info) + "): " + diff;
            var list = new Entry[count];
            Array.Copy(_scratch, list, count);
            Keep(buildingID, info, ref data, ref instance, Held, list, count);
        }

        private static bool SameEntry(ref Entry a, ref Entry b)
        {
            return ReferenceEquals(a.Prop, b.Prop) && ReferenceEquals(a.Tree, b.Tree) && a.Position == b.Position && a.Scale == b.Scale && a.Angle == b.Angle &&
                   a.Brightness == b.Brightness && a.Color == b.Color && a.Id.RawData == b.Id.RawData && a.LayerBit == b.LayerBit && a.HasEffects == b.HasEffects &&
                   a.ZeroZ == b.ZeroZ && a.HeightMap == b.HeightMap;
        }

        // ---------------------------------------------------------------- which buildings

        private static bool KindOk(BuildingInfo info, BuildingAI ai)
        {
            bool ok;
            if (InfoOk.TryGetValue(info, out ok))
                return ok;
            ok = !info.m_isFloating && AiTypeOk(ai.GetType()) && PropsOk(info);
            InfoOk[info] = ok;
            if (ok)
                _kindsYes++;
            else
                _kindsNo++;
            return ok;
        }

        private static bool AiTypeOk(Type type)
        {
            bool ok;
            if (AiOk.TryGetValue(type, out ok))
                return ok;
            ok = DeclaredByBase(type, "GetPropRenderID") && DeclaredByBase(type, "GetPropColor") && DeclaredByBase(type, "GetEventBillboardRect") &&
                 RefreshIsTheGames(type);
            AiOk[type] = ok;
            if (!ok)
                Log.Msg("building props: " + type.Name + " draws its own way (it overrides how a prop is named, coloured or billboarded): the game's way");
            return ok;
        }

        /// <summary>
        /// The AI's virtual RefreshInstance is the game's own (BuildingAI, CommonBuildingAI, DummyBuildingAI: all reach the
        /// static one, the list's only drop hook); a mod's override might not.
        /// </summary>
        private static bool RefreshIsTheGames(Type type)
        {
            MethodInfo m = type.GetMethod("RefreshInstance", BindingFlags.Public | BindingFlags.Instance, null,
                new[]
                {
                    typeof(RenderManager.CameraInfo), typeof(ushort), typeof(Building).MakeByRefType(), typeof(int),
                    typeof(RenderManager.Instance).MakeByRefType(),
                }, null);
            return m != null && m.DeclaringType.Assembly == typeof(BuildingAI).Assembly;
        }

        private static bool DeclaredByBase(Type type, string name)
        {
            MethodInfo m = type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            return m != null && m.DeclaringType == typeof(BuildingAI);
        }

        /// <summary>No prop whose variations depend on a district's or park's policies (they change without a refresh).</summary>
        private static bool PropsOk(BuildingInfo info)
        {
            foreach (BuildingInfo.Prop prop in info.m_props)
            {
                if (prop != null && prop.m_finalProp != null && PolicyBound(prop.m_finalProp, 0))
                    return false;
            }

            return true;
        }

        private static bool PolicyBound(PropInfo p, int depth)
        {
            if (p == null || p.m_variations == null || depth > 8)
                return false;
            foreach (PropInfo.Variation v in p.m_variations)
            {
                // Any event policy: GetVariation writes the Team ads' colours on the eventPolicy alone.
                if (v.m_eventPolicy != DistrictPolicies.Event.None)
                    return true;
                if (PolicyBound(v.m_finalProp, depth + 1))
                    return true;
            }

            return false;
        }

        // ---------------------------------------------------------------- the look check

        internal struct Call
        {
            public PrefabInfo Info;
            public uint Id;
            public Vector3 Position;
            public float Scale, Angle, Brightness;
            public Color Color;
            public Vector4 ObjectIndex;
            public bool Active, Tree;
            public Texture HeightMap;
            public Vector4 HeightMapping, SurfaceMapping;

            public Call(PropInfo info, InstanceID id, Vector3 position, float scale, float angle, Color color, Vector4 objectIndex, bool active, Texture heightMap,
                        Vector4 heightMapping, Vector4 surfaceMapping)
            {
                Info = info;
                Id = id.RawData;
                Position = position;
                Scale = scale;
                Angle = angle;
                Brightness = 0f;
                Color = color;
                ObjectIndex = objectIndex;
                Active = active;
                Tree = false;
                HeightMap = heightMap;
                HeightMapping = heightMapping;
                SurfaceMapping = surfaceMapping;
            }

            public Call(TreeInfo info, Vector3 position, float scale, float brightness, Vector4 objectIndex)
            {
                Info = info;
                Id = 0;
                Position = position;
                Scale = scale;
                Angle = 0f;
                Brightness = brightness;
                Color = default(Color);
                ObjectIndex = objectIndex;
                Active = false;
                Tree = true;
                HeightMap = null;
                HeightMapping = SurfaceMapping = Vector4.zero;
            }
        }

        internal static readonly List<Call> Captured = new List<Call>();
        private static readonly List<Call> Replayed = new List<Call>();
        internal static bool _capturing;
        private static ushort _captureId;
        private static bool _captureDone;
        private static int _compareLeft, _compared, _compareDiffer;
        private static long _comparedCalls;
        private static string _compareFirst;

        /// <summary>A prefix on PropInstance.RenderInstance (the 10-argument one RenderProps calls) while a look check captures.</summary>
        public static void CaptureProp(PropInfo info, InstanceID id, Vector3 position, float scale, float angle, Color color, Vector4 objectIndex, bool active)
        {
            if (_capturing)
                Captured.Add(new Call(info, id, position, scale, angle, color, objectIndex, active, null, Vector4.zero, Vector4.zero));
        }

        /// <summary>A prefix on PropInstance.RenderInstance (the 12-argument height-map one) while a look check captures.</summary>
        public static void CaptureHeightProp(PropInfo info, InstanceID id, Vector3 position, float scale, float angle, Color color, Vector4 objectIndex, bool active,
                                             Texture heightMap, Vector4 heightMapping, Vector4 surfaceMapping)
        {
            if (_capturing)
                Captured.Add(new Call(info, id, position, scale, angle, color, objectIndex, active, heightMap, heightMapping, surfaceMapping));
        }

        /// <summary>A prefix on TreeInstance.RenderInstance (7 arguments) while a look check captures.</summary>
        public static void CaptureTree(TreeInfo info, Vector3 position, float scale, float brightness, Vector4 objectIndex)
        {
            if (_capturing)
                Captured.Add(new Call(info, position, scale, brightness, objectIndex));
        }

        private static string Differ(List<Call> game, List<Call> ours)
        {
            if (game.Count != ours.Count)
                return "the game made " + game.Count + " calls, the list " + ours.Count;
            for (int i = 0; i < game.Count; i++)
            {
                Call a = game[i], b = ours[i];
                string what = null;
                if (!ReferenceEquals(a.Info, b.Info) || a.Tree != b.Tree)
                    what = "kind " + Short(a.Info) + " vs " + Short(b.Info);
                else if (a.Id != b.Id)
                    what = "id " + a.Id + " vs " + b.Id;
                else if ((a.Position - b.Position).sqrMagnitude > 1e-6f)
                    what = "position " + a.Position.ToString("F3") + " vs " + b.Position.ToString("F3");
                else if (Mathf.Abs(a.Scale - b.Scale) > 1e-5f || Mathf.Abs(a.Angle - b.Angle) > 1e-5f || Mathf.Abs(a.Brightness - b.Brightness) > 1e-5f)
                    what = "scale/angle/brightness " + a.Scale + "/" + a.Angle + "/" + a.Brightness + " vs " + b.Scale + "/" + b.Angle + "/" + b.Brightness;
                else if (a.Color != b.Color)
                    what = "colour " + a.Color + " vs " + b.Color;
                else if ((a.ObjectIndex - b.ObjectIndex).sqrMagnitude > 1e-10f || a.Active != b.Active)
                    what = "objectIndex/active " + a.ObjectIndex + "/" + a.Active + " vs " + b.ObjectIndex + "/" + b.Active;
                else if (!ReferenceEquals(a.HeightMap, b.HeightMap) || a.HeightMapping != b.HeightMapping || a.SurfaceMapping != b.SurfaceMapping)
                    what = "height map";
                if (what != null)
                    return "call " + i + " of " + game.Count + ": " + what;
            }

            return null;
        }

        private static void CompareDone()
        {
            _compareLeft = 0;
            _captureDone = true;
            Log.Msg("building props compare: " + _compared + " buildings checked against the game's own calls (" + _comparedCalls + " calls), " + _compareDiffer +
                    " differ" + (_compareFirst != null ? "; first: " + _compareFirst : ""));
            if (_compareDiffer > 0)
                StandDown("its list differs from the game's calls");
        }

        // ---------------------------------------------------------------- switching and the log

        private static void StandDown(string why)
        {
            if (_standDown != null)
                return;
            _standDown = why;
            _on = false;
            _capturing = false;
            _captureDone = true;
            Log.Warn("building props: stands down for this city, every building's props go the game's way: " + why);
        }

        private static void Switch(bool on)
        {
            Report();
            Snapshot window = FrameRecorder.Latest;
            if (window != null)
                Log.Msg("building props: before switching " + (on ? "ON" : "OFF") + ", " + FarBuildings.Describe(window));
            Enabled = on;
            Forget();
            _standDown = null;
            _checkedPatches = false;
            _nextReport = Time.realtimeSinceStartup + ReportEverySeconds;
            _compareLeft = 0;
            _compared = _compareDiffer = 0;
            _comparedCalls = 0;
            _compareFirst = null;
            _capturing = false;
            if (on)
            {
                try
                {
                    _captureDone = false;
                    BuildingPropsHarmony.StartCapture();
                    _compareLeft = CompareCount;
                }
                catch (Exception e)
                {
                    StandDown("the look check could not start (" + e.Message + ")");
                }
            }
            else
            {
                _captureDone = true;
            }

            Log.Msg("building props: " + (on ? "ON, the first " + CompareCount + " buildings drawn the game's way to check the look" : "OFF"));
        }

        /// <summary>Every list dropped (the next frames work them out again).</summary>
        private static void Forget()
        {
            for (int i = 0; i < _state.Length; i++)
            {
                _state[i] = None;
                _entries[i] = null;
                _info[i] = null;
                _count[i] = 0;
            }

            _held = 0;
        }

        private static void Report()
        {
            if (_frames == 0)
                return;
            double n = _frames;
            double ms = _ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / n;
            long bytes = 0;
            for (int i = 0; i < _entries.Length; i++)
            {
                if (_entries[i] != null)
                    bytes += _entries[i].Length * 80L;
            }

            Log.Msg("building props: " + _frames + " frames, a frame: " + (_calls / n).ToString("F0") + " buildings' props asked for, " + (_replayed / n).ToString("F0") +
                    " drawn from their lists (" + (_walkedEntries / n).ToString("F0") + " props and trees walked), " + (_farOut / n).ToString("F0") +
                    " too far, in " + ms.ToString("F2") + " ms | the game's way: " + (_gameWayKind / n).ToString("F0") + " of kinds it must draw (" + _kindsNo +
                    " such kinds, " + _kindsYes + " not), " + (_gameWayList / n).ToString("F1") + " with a prop a list cannot hold, " + (_capped / n).ToString("F1") +
                    " over the " + RecordsPerFrame + " lists a frame | lists made " + (_recorded / n).ToString("F1") + " a frame, dropped " + (_refreshDrops / n).ToString("F1") +
                    " by a refresh + " + (_guardDrops / n).ToString("F1") + " moved; " + _held + " held (" + (bytes / 1048576.0).ToString("F1") + " MB) | audit: " +
                    _auditChecked + " checked, " + _auditChanged + " changed" + (_auditFirst != null ? " (first: " + _auditFirst + ")" : ""));
            _frames = 0;
            _calls = _replayed = _walkedEntries = _recorded = _capped = _gameWayKind = _gameWayList = _refreshDrops = _guardDrops = _auditChecked = _auditChanged =
                _farOut = _ticks = 0;
            _auditFirst = null;
        }

        /// <summary>The city has gone: every list, the per-kind answers.</summary>
        public static void Clear()
        {
            if (Enabled)
                Log.Msg("building props: the city closed");
            Enabled = false;
            _on = false;
            _capturing = false;
            _captureDone = true;
            _standDown = null;
            _checkedPatches = false;
            _entries = new Entry[0][];
            _count = new int[0];
            _state = new byte[0];
            _info = new BuildingInfo[0];
            _at = new Vector3[0];
            _turn = new Vector3[0];
            _length = new int[0];
            _held = 0;
            InfoOk.Clear();
            _kindsNo = _kindsYes = 0;
            _frames = 0;
        }

        private static string Short(PrefabInfo info)
        {
            if (info == null)
                return "?";
            string name = info.name ?? "?";
            if (name.EndsWith("_Data"))
                name = name.Substring(0, name.Length - 5);
            return name.Length > 40 ? name.Substring(0, 40) : name;
        }

        // ---------------------------------------------------------------- targets

        private static readonly Type[] Eight =
        {
            typeof(RenderManager.CameraInfo), typeof(ushort), typeof(Building).MakeByRefType(), typeof(int), typeof(RenderManager.Instance).MakeByRefType(),
            typeof(bool), typeof(bool), typeof(bool),
        };

        /// <summary>The protected 8-argument BuildingAI.RenderProps: the one body every building's props go through.</summary>
        public static MethodInfo Target()
        {
            return typeof(BuildingAI).GetMethod("RenderProps", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly, null, Eight, null);
        }

        /// <summary>BuildingAI.RefreshInstance (static): a building's render instance worked out again.</summary>
        public static MethodInfo RefreshTarget()
        {
            return typeof(BuildingAI).GetMethod("RefreshInstance", BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly, null,
                new[]
                {
                    typeof(BuildingInfo), typeof(RenderManager.CameraInfo), typeof(ushort), typeof(Building).MakeByRefType(), typeof(int),
                    typeof(RenderManager.Instance).MakeByRefType(), typeof(bool),
                }, null);
        }

        internal static MethodInfo PropCall()
        {
            return typeof(PropInstance).GetMethod("RenderInstance", BindingFlags.Public | BindingFlags.Static, null,
                new[]
                {
                    typeof(RenderManager.CameraInfo), typeof(PropInfo), typeof(InstanceID), typeof(Vector3), typeof(float), typeof(float), typeof(Color),
                    typeof(Vector4), typeof(bool), typeof(Vector4),
                }, null);
        }

        internal static MethodInfo HeightPropCall()
        {
            return typeof(PropInstance).GetMethod("RenderInstance", BindingFlags.Public | BindingFlags.Static, null,
                new[]
                {
                    typeof(RenderManager.CameraInfo), typeof(PropInfo), typeof(InstanceID), typeof(Vector3), typeof(float), typeof(float), typeof(Color),
                    typeof(Vector4), typeof(bool), typeof(Texture), typeof(Vector4), typeof(Vector4),
                }, null);
        }

        internal static MethodInfo TreeCall()
        {
            return typeof(TreeInstance).GetMethod("RenderInstance", BindingFlags.Public | BindingFlags.Static, null,
                new[] { typeof(RenderManager.CameraInfo), typeof(TreeInfo), typeof(Vector3), typeof(float), typeof(float), typeof(Vector4), typeof(bool) }, null);
        }
    }

    /// <summary>Harmony's own types only here: compiled when Harmony is there.</summary>
    internal static class BuildingPropsHarmony
    {
        private const string CaptureId = "reallight.performance.buildingprops.check";
        private static bool _capturing;

        /// <summary>The look check's prefixes are on (StartCapture ran, StopCapture not yet).</summary>
        public static bool Capturing
        {
            get { return _capturing; }
        }

        /// <summary>The look check's prefixes on the game's prop and tree calls (taken off again when it is done).</summary>
        public static void StartCapture()
        {
            if (_capturing)
                return;
            var harmony = new Harmony(CaptureId);
            MethodInfo prop = BuildingProps.PropCall(), height = BuildingProps.HeightPropCall(), tree = BuildingProps.TreeCall();
            if (prop == null || height == null || tree == null)
                throw new MissingMethodException("PropInstance/TreeInstance", "RenderInstance");
            _capturing = true;
            harmony.Patch(prop, prefix: new HarmonyMethod(PerfPatcher.Find(typeof(BuildingProps), "CaptureProp")) { priority = Priority.First });
            harmony.Patch(height, prefix: new HarmonyMethod(PerfPatcher.Find(typeof(BuildingProps), "CaptureHeightProp")) { priority = Priority.First });
            harmony.Patch(tree, prefix: new HarmonyMethod(PerfPatcher.Find(typeof(BuildingProps), "CaptureTree")) { priority = Priority.First });
        }

        public static void StopCapture()
        {
            if (!_capturing)
                return;
            _capturing = false;
            try
            {
                new Harmony(CaptureId).UnpatchAll(CaptureId);
            }
            catch (Exception e)
            {
                Log.Warn("building props: the look check's patches could not be taken off (" + e.Message + ")");
            }
        }

        /// <summary>The methods a building drawn from its list no longer goes through.</summary>
        private static IEnumerable<MethodBase> Skipped()
        {
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            yield return BuildingProps.Target();
            yield return typeof(BuildingAI).GetMethod("GetPropRenderID", all);
            yield return typeof(BuildingAI).GetMethod("GetPropColor", all);
            yield return typeof(BuildingAI).GetMethod("GetEventBillboardRect", all);
            foreach (MethodInfo m in typeof(PropInfo).GetMethods(all))
            {
                if (m.Name == "GetVariation" || m.Name == "GetColor")
                    yield return m;
            }

            foreach (MethodInfo m in typeof(TreeInfo).GetMethods(all))
            {
                if (m.Name == "GetVariation")
                    yield return m;
            }
        }

        /// <summary>Another mod's patch on a skipped method (Light and Shade's own aside): null when none.</summary>
        public static string UnknownPatches()
        {
            var found = new List<string>();
            foreach (MethodBase m in Skipped())
            {
                if (m == null)
                    return "a method of the game's building props is missing";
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
                        if (assembly == typeof(Mod).Assembly.GetName().Name)
                            continue;
                        found.Add(assembly + " (" + p.owner + ") on " + m.DeclaringType.Name + "." + m.Name);
                    }
                }
            }

            return found.Count == 0 ? null : string.Join("; ", found.ToArray());
        }
    }
}
