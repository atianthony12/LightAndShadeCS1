using System;
using System.Collections.Generic;
using System.Globalization;
using ColossalFramework;
using UnityEngine;

namespace RealLight.Performance
{
    /// <summary>
    /// Far roads and buildings as the game's own merged low-detail meshes, from a nearer distance than the game's. The
    /// game draws a map cell (RenderGroup, 384 m) either object by object or, past its layers' m_maxInstanceDistance
    /// (1000 m), as one ready-made mesh a layer. Leaving single roads and buildings out past a distance does not do: the cell still counts as drawn
    /// one by one, so nothing stands in for them and they vanish. So the whole cell is handed over: its bit leaves RenderGroup.m_instanceMask right after RenderGroup.Render(cameraInfo) set it, and the game
    /// does the rest (the mega groups, every manager's walk and Adaptive Roads' read that mask after it).
    /// </summary>
    /// <remarks>
    /// Read in the game's code, 2026-12-24 (tried first in a test mod of the author's):
    /// - The game only ever hands over later than we do: we clear bits, never set one.
    /// - Networks: NetSegment / NetNode.RenderInstance draw EVERY mesh of the net when any of its layers is in the mask, so
    ///   a cell's network layers go together.
    /// - Buildings: BuildingManager's first walk passes every RENDERED layer while anything in the cell is still drawn one
    ///   by one, so a handed-over building was drawn a second time by itself. Ploppable Asphalt gives its props 18 km, so
    ///   the cells holding one do that at every distance. <see cref="BuildingPart"/> stops it. The second walk
    ///   (m_buildingGrid2) draws the buildings that are not in the merged mesh (CanUseGroupMesh false).
    /// - Trees are merged past their own distance (425 m). A building's trees go with it, so a cell keeps its buildings
    ///   until its trees are merged; a road's trees are asked for by themselves (<see cref="NetMask"/>).
    /// - Lamps' light is always the merged mesh's (LightEffect sets no instance distance). Props have no merged mesh.
    /// </remarks>
    public static class FarMeshes
    {
        public const int Draw = 0, Skip = 1, Extras = 2;

        /// <summary>A kind with props reaching this far wants them kept past the handover (Ploppable Asphalt: 18000).</summary>
        private const float LongReach = 2000f;

        /// <summary>The game's own handover: past it a net without a low-detail mesh is gone in the game too.</summary>
        private const float GameReach = 1000f;

        /// <summary>A cell goes over this much past the limit and comes back at it, so a small pan does not flip it.</summary>
        private const float Buffer = 50f;

        private const int Side = 45;

        /// <summary>Set for one render loop while a full detail distance is set.</summary>
        public static bool Active { get; private set; }

        private static int _nets, _road, _building, _tree, _notify;
        private static float _netLimit, _buildingLimit;
        private static Vector3 _focus;

        // By cell. A cell not seen in this loop (_seen != _loop) is not trusted.
        private static readonly int[] _seen = new int[Side * Side];
        private static readonly int[] _left = new int[Side * Side];
        private static readonly bool[] _merged = new bool[Side * Side];
        private static readonly bool[] _netsWere = new bool[Side * Side];
        private static readonly bool[] _buildingsWere = new bool[Side * Side];
        private static int _loop;

        // By NetInfo.m_prefabDataIndex: 0 not looked at, 1 has a low-detail mesh (or draws nothing), 2 has none.
        private static byte[] _segmentLod = new byte[0], _nodeLod = new byte[0];

        // Counted since the last status.
        private static long _loops, _cells, _netCells, _buildingCells, _heldByTrees, _noMesh, _noLodDrawn, _extras;

        // ---------------------------------------------------------------- the rules (no game state: tools\test-distance.ps1)

        /// <summary>Whether a cell is past the limit.</summary>
        public static bool HandsOver(float distance, float limit, bool was)
        {
            return distance > (was ? limit : limit + Buffer);
        }

        /// <summary>
        /// The mask to draw a segment or node with; 0 = leave it out. In a cell drawn one by one: the walk's own. In a
        /// handed-over one its road is in the merged mesh, and only what is not there is asked for.
        /// </summary>
        public static int NetMask(int layerMask, int netLayers, int propLayers, int handed, int tree, int notify, bool noLod, bool longProps, bool icon)
        {
            if ((layerMask & netLayers) != 0 || (netLayers & handed) == 0)
                return layerMask;
            if (noLod)
                return layerMask | netLayers;
            int keep = (tree & propLayers) | (icon ? notify : 0) | (longProps ? propLayers : 0);
            return layerMask & keep;
        }

        /// <summary>
        /// What to draw of a building. merged: its cell's buildings are the merged mesh now. groupMesh: it is in that mesh.
        /// secondWalk: the call is the game's walk over the buildings that are not. extras: far props or a problem icon.
        /// </summary>
        public static int BuildingPart(bool merged, bool groupMesh, bool secondWalk, bool extras)
        {
            if (!merged)
                return Draw;
            if (groupMesh)
                return extras && !secondWalk ? Extras : Skip;
            return secondWalk ? Draw : Skip;
        }

        // ---------------------------------------------------------------- the render loop

        /// <summary>A city opens or closes, or the distances are switched on or off: nothing is remembered.</summary>
        public static void Reset()
        {
            Active = false;
            Array.Clear(_seen, 0, _seen.Length);
            Array.Clear(_netsWere, 0, _netsWere.Length);
            Array.Clear(_buildingsWere, 0, _buildingsWere.Length);
            _segmentLod = new byte[0];
            _nodeLod = new byte[0];
            _loop = 0;
            _loops = _cells = _netCells = _buildingCells = _heldByTrees = _noMesh = _noLodDrawn = _extras = 0;
        }

        /// <summary>DetailGate.BeginLoop, while the distances are on.</summary>
        public static void BeginLoop(DetailDistance.Limits limits, Vector3 focus)
        {
            Active = true;
            if (_nets == 0)
            {
                _road = Bit("Road");
                _nets = _road | Bit("NetBuildings") | Bit("PowerLines");
                _building = Bit("Buildings");
            }

            _tree = 1 << Singleton<TreeManager>.instance.m_treeLayer;
            _notify = 1 << Singleton<NotificationManager>.instance.m_notificationLayer;
            _netLimit = limits.Roads;
            _buildingLimit = limits.Buildings;
            _focus = focus;
            _loop++;
            _loops++;
        }

        public static void EndLoop()
        {
            Active = false;
        }

        private static int Bit(string layer)
        {
            int index = LayerMask.NameToLayer(layer);
            return index < 0 ? 0 : 1 << index;
        }

        /// <summary>Right after RenderGroup.Render(cameraInfo) said the cell is in view, before the loop reads its masks.</summary>
        public static void AfterGroup(RenderGroup group, RenderManager.CameraInfo cameraInfo)
        {
            if (!Active || cameraInfo == null)
                return;
            int cell = group.m_z * Side + group.m_x;
            int mask = group.m_instanceMask;
            _cells++;
            if ((mask & (_nets | _building)) != 0)
            {
                float nets = float.MaxValue, buildings = float.MaxValue;
                bool roadMissing = false, buildingsMissing = false;
                int guard = 0;
                for (RenderGroup.MeshLayer layer = group.m_layers; layer != null && ++guard <= 32; layer = layer.m_nextLayer)
                {
                    int bit = 1 << layer.m_layer;
                    if ((mask & bit & (_nets | _building)) == 0)
                        continue;
                    float distance = Distance(layer.m_bounds, cameraInfo.m_position);
                    bool missing = layer.m_mesh == null || layer.m_mesh.m_mesh == null;
                    if (bit == _building)
                    {
                        buildings = distance;
                        buildingsMissing = missing;
                    }
                    else
                    {
                        nets = Mathf.Min(nets, distance);
                        roadMissing |= bit == _road && missing;
                    }
                }

                if ((mask & _nets) != 0)
                {
                    bool over = HandsOver(nets, _netLimit, _netsWere[cell]);
                    if (over && roadMissing)
                    {
                        _noMesh++;
                        over = false;
                    }

                    _netsWere[cell] = over;
                    if (over)
                    {
                        mask &= ~_nets;
                        _netCells++;
                    }
                }

                if ((mask & _building) != 0)
                {
                    bool over = HandsOver(buildings, _buildingLimit, _buildingsWere[cell]);
                    if (over && buildingsMissing)
                    {
                        _noMesh++;
                        over = false;
                    }

                    if (over && (mask & _tree) != 0)
                    {
                        _heldByTrees++;
                        over = false;
                    }

                    _buildingsWere[cell] = over;
                    if (over)
                    {
                        mask &= ~_building;
                        _buildingCells++;
                    }
                }

                group.m_instanceMask = mask;
            }

            _seen[cell] = _loop;
            _left[cell] = mask;
            // The game's own handover too, except while the cell's trees are still drawn one by one.
            _merged[cell] = (group.m_layersRendered & ~mask & _building) != 0 && (mask & _tree) == 0;
        }

        /// <summary>Metres to the nearest point of the cell's objects, from the camera or, near it, from the point looked at.</summary>
        private static float Distance(Bounds bounds, Vector3 eye)
        {
            Vector3 min = bounds.min, max = bounds.max;
            float x = Outside(min.x, max.x, eye.x), y = Outside(min.y, max.y, eye.y), z = Outside(min.z, max.z, eye.z);
            float dx = Outside(min.x, max.x, _focus.x), dz = Outside(min.z, max.z, _focus.z);
            return DetailDistance.Distance(Mathf.Sqrt(x * x + y * y + z * z), Mathf.Sqrt(dx * dx + dz * dz));
        }

        private static float Outside(float min, float max, float v)
        {
            return Mathf.Max(0f, Mathf.Max(min - v, v - max));
        }

        // ---------------------------------------------------------------- the walks (DetailGate, FarBuildings)

        /// <summary>The mask to draw this segment or node with; 0 = leave it out.</summary>
        public static int Net(NetInfo info, bool asSegment, bool icon, float eye, int layerMask)
        {
            if (info == null || (layerMask & info.m_netLayers) != 0)
                return layerMask;
            bool noLod = eye <= GameReach && NoLod(info, asSegment);
            int mask = NetMask(layerMask, info.m_netLayers, info.m_propLayers, _nets, _tree, _notify, noLod, info.m_maxPropDistance > LongReach, icon);
            if (noLod && mask != layerMask)
                _noLodDrawn++;
            return mask;
        }

        /// <summary>Draw, Skip or Extras (its props and icon, not its meshes).</summary>
        public static int Building(ref Building data, ushort id, BuildingInfo info, int layerMask)
        {
            int cell = Cell(data.m_position.z) * Side + Cell(data.m_position.x);
            if (_seen[cell] != _loop || !_merged[cell] || 1 << info.m_prefabDataLayer != _building)
                return Draw;
            bool extras = info.m_maxPropDistance > LongReach || (data.m_problems.IsNotNone && (layerMask & _notify) != 0);
            int part = BuildingPart(true, info.m_buildingAI.CanUseGroupMesh(id, ref data), (layerMask & _left[cell]) == 0, extras);
            if (part == Extras)
                _extras++;
            return part;
        }

        /// <summary>The cell of a coordinate, as BuildingManager's 64 m grid and the walk over it have it.</summary>
        public static int Cell(float v)
        {
            return Mathf.Clamp((int)(v / 64f + 135f), 0, 269) / 6;
        }

        /// <summary>The net draws meshes and none of them is in the merged mesh.</summary>
        private static bool NoLod(NetInfo info, bool asSegment)
        {
            int index = info.m_prefabDataIndex;
            if (index < 0)
                return false;
            if (index >= _segmentLod.Length)
            {
                int size = Mathf.Max(index + 1, PrefabCollection<NetInfo>.PrefabCount());
                Array.Resize(ref _segmentLod, size);
                Array.Resize(ref _nodeLod, size);
            }

            byte[] known = asSegment ? _segmentLod : _nodeLod;
            if (known[index] == 0)
            {
                int meshes = 0, lods = 0;
                if (asSegment && info.m_segments != null)
                {
                    foreach (NetInfo.Segment s in info.m_segments)
                    {
                        meshes += s.m_segmentMesh != null ? 1 : 0;
                        lods += s.m_combinedLod != null ? 1 : 0;
                    }
                }
                else if (!asSegment && info.m_nodes != null)
                {
                    foreach (NetInfo.Node n in info.m_nodes)
                    {
                        meshes += n.m_nodeMesh != null ? 1 : 0;
                        lods += n.m_combinedLod != null ? 1 : 0;
                    }
                }

                known[index] = (byte)(meshes > 0 && lods == 0 ? 2 : 1);
            }

            return known[index] == 2;
        }

        // ---------------------------------------------------------------- the log

        /// <summary>How many of the city's segments have no low-detail mesh at all, and which kinds.</summary>
        public static string RoadsWithoutLowDetail()
        {
            int segments = 0, without = 0;
            var kinds = new Dictionary<string, int>();
            NetSegment[] buffer = Singleton<NetManager>.instance.m_segments.m_buffer;
            for (int i = 1; i < buffer.Length; i++)
            {
                if ((buffer[i].m_flags & NetSegment.Flags.Created) == 0)
                    continue;
                NetInfo info = buffer[i].Info;
                if (info == null)
                    continue;
                segments++;
                if (!NoLod(info, true))
                    continue;
                without++;
                int n;
                kinds.TryGetValue(info.name, out n);
                kinds[info.name] = n + 1;
            }

            var names = new List<string>();
            foreach (KeyValuePair<string, int> kv in kinds)
            {
                if (names.Count < 12)
                    names.Add(kv.Key + " x" + kv.Value);
            }

            return "far meshes: " + without + " of " + segments + " road segments have no low-detail mesh (" + kinds.Count +
                   " kinds; drawn one by one up to " + GameReach + " m" + (names.Count > 0 ? ": " + string.Join(", ", names.ToArray()) : "") + ")";
        }

        /// <summary>A frame's average since the last call.</summary>
        public static string Status()
        {
            if (_loops == 0)
                return "far meshes: no frame yet";
            Func<long, string> per = n => (n / (double)_loops).ToString("F1", CultureInfo.InvariantCulture);
            string s = "far meshes, a frame (" + _loops + " frames): cells in view " + per(_cells) + (_cells == 0 ? " (NONE SEEN: nothing is handed over)" : "") +
                       " | handed over before the game would: roads " + per(_netCells) + ", buildings " + per(_buildingCells) +
                       " | kept: buildings waiting for the cell's trees " + per(_heldByTrees) + ", no merged mesh " + per(_noMesh) +
                       " | in merged cells: roads without a low-detail mesh drawn " + per(_noLodDrawn) + ", buildings' far props or icons only " + per(_extras);
            _loops = _cells = _netCells = _buildingCells = _heldByTrees = _noMesh = _noLodDrawn = _extras = 0;
            return s;
        }
    }
}
