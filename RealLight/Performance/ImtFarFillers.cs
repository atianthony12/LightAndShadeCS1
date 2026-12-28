using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using ColossalFramework;
using UnityEngine;

namespace RealLight.Performance
{
    /// <summary>
    /// Intersection Marking Tool's fillers drawn where a full detail distance (<see cref="DetailDistance"/>) keeps IMT from
    /// drawing their marking: <see cref="ImtFar"/> hides the far markings and calls in here for what stays visible. Lines,
    /// crosswalks, other props and trees end there. The street lights are <see cref="ImtFarLamps"/>'.
    /// <para>
    /// How IMT draws a filler (IL / decompiled IMT 1.15, 2026-12-14): a filler's items are in MarkingFiller.StyleData:
    /// DecalData (asphalt, solid, decal, the 2D styles: IMT's cube with the polygon in a _Points array, one draw each; a
    /// filler of more than 16 points is split in pieces of 8) and FillerMeshData (the 3D styles: a mesh drawn with IMT's
    /// FillerTexture material). LOD0 inside IMT's LOD distance and LOD1 past it, NoLOD always.
    /// </para>
    /// <para>
    /// What this does: the records (one a marking, in cells of 384 m) are walked after the networks; for each marking in view
    /// that IMT did NOT draw this frame (<see cref="Asked"/>) and within the preset's far limit, that marking's low-detail
    /// filler items are sent the way IMT sends them: the same mesh, material and block values, one draw each. A record copies
    /// the items' private fields once; the FillerMeshData objects are held, so IMT's finalizer cannot destroy their meshes.
    /// </para>
    /// <para>
    /// Kept fresh: a marking's private RenderData is replaced each time IMT recalculates it, so a record is rebuilt when that
    /// reference (or the marking) changes. A marking never drawn since the load has empty StyleData (IMT calculates only
    /// inside its Render): within the far limit it is "primed" through IMT's own manager Render with a position far past
    /// every distance test, so IMT calculates and draws nothing. Farther ones wait until the camera is nearer.
    /// </para>
    /// Tried first, and tuned by the author, in a test mod of theirs (2026-12-14 to 12-27).
    /// </summary>
    internal static class ImtFarFillers
    {
        /// <summary>A filler smaller than this on the screen (the side of a square as large) is not sent.</summary>
        private const float MinPixels = 2f;

        /// <summary>Stripe, grid and chevron fillers are many dashes each: no farther than this.</summary>
        private const float PatternDistance = 800f;

        /// <summary>The camera this far from where the markings were last gone through nearest first: once more, if some were too far then (m).</summary>
        private const float MovedOn = 500f;

        /// <summary>IMT is being made to calculate a marking: ImtFar's prefix lets the call through, and it is no drawing.</summary>
        public static bool Priming { get; private set; }

        /// <summary>This render loop's frame (ImtFar.BeginLoop).</summary>
        public static int Now;

        /// <summary>IMT's members were all found, and nothing has gone wrong in this city.</summary>
        public static bool Able
        {
            get { return _known && !_failed; }
        }

        internal sealed class Item
        {
            public Mesh Mesh;
            public Matrix4x4 Matrix;
            public Material Material;
            public MaterialPropertyBlock Block;
            public object Keep;
            public bool IsMesh, Pattern;
            public Vector3 Position;

            /// <summary>The ground it covers (m2).</summary>
            public float Area;

            /// <summary>A decal's box as IMT has it, and the height now in its block.</summary>
            public Vector4 Size;
            public float Height;
        }

        internal sealed class Record
        {
            public object Marking, Stamp;
            public Item[] Items;
            public ImtFarLamps.Lamp[] Lamps;
            public Bounds Bounds;
            public int Seen;
            public bool Node;
            public ushort Id;
            public ImtFarCell Cell;

            /// <summary>The last frame IMT's own Render ran for this marking, and the position it was given.</summary>
            public int Ran = -1;
            public Vector3 RanAt;

            /// <summary>Fillers that had no style data when the record was made (not calculated by IMT yet).</summary>
            public int Empty;
        }

        /// <summary>By reference: a marking's own Equals is IMT's business.</summary>
        private sealed class Same : IEqualityComparer<object>
        {
            bool IEqualityComparer<object>.Equals(object a, object b)
            {
                return ReferenceEquals(a, b);
            }

            int IEqualityComparer<object>.GetHashCode(object o)
            {
                return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
            }
        }

        private static readonly Dictionary<object, Record> ByMarking = new Dictionary<object, Record>(new Same());
        private static readonly Dictionary<int, ImtFarCell> Cells = new Dictionary<int, ImtFarCell>();

        private static readonly Item[] NoItems = new Item[0];

        private static bool _known, _failed, _cityRead;
        private static PropertyInfo _fillers, _styleData, _style;
        private static Func<object, object> _renderData;
        private static Func<object, bool> _needRecalc;
        private static Type _decalType, _meshType;
        private static PropertyInfo _decalLod, _meshLod, _meshDatas, _meshPosition;
        private static FieldInfo _dMaterial, _dTexture, _dPosition, _dRotation, _dColor, _dSize, _dPoints, _dEffect;
        private static FieldInfo _tMain, _tAlpha, _tTiling, _eCracks, _eCracksTiling, _eVoid, _eVoidTiling, _eTexture;
        private static FieldInfo _rMesh, _rColor, _rTexture, _mtMain, _mtTiling;
        private static int _idMain, _idAlpha, _idColor, _idSize, _idTiling, _idPoints, _idCracks, _idCracksTiling, _idVoid, _idVoidTiling, _idTexture;
        private static int _idMeshMain, _idMeshColor, _idMeshTiling;
        private static PropertyInfo _helperMesh, _helperLayer, _helperLib;
        private static object _fillerKey;

        // IMT loads these at each city's load and unloads them at its close.
        private static Mesh _decalMesh;
        private static Material _fillerMaterial;
        private static int _layer = 9;

        // The sweep: every marking nearest first, then a few a frame.
        private static int _generation, _sweepSide, _sweepIndex, _tooFar;
        private static bool _wholeDone;
        private static int[] _order;
        private static Vector3 _orderedFrom;

        // How large a pixel of the game's camera was at 1 m, in its last picture (m).
        private static bool _watching;
        private static float _pixel;
        private static int _pixelFrame;

        // Counters: what is held, and the window since the last Status.
        private static int _records, _decals, _meshes, _otherItems, _buildErrors, _emptyFillers, _frames;
        private static long _primed, _rebuilt, _drawDecals, _drawMeshes, _drawRecords, _tooSmall, _ticksDraw, _ticksKeep;

        // ---------------------------------------------------------------- on and off (ImtFar)

        /// <summary>
        /// Before IMT's Marking.Render, after every other prefix: whether IMT draws this marking. One we hold no record of
        /// (not read yet, or not readable) stays IMT's: nothing is hidden that would not be drawn here.
        /// </summary>
        public static bool Asked(object marking, Vector3 position, bool hidden)
        {
            Record r;
            if (!ByMarking.TryGetValue(marking, out r))
                return true;
            if (hidden)
                return false;
            r.Ran = Now;
            r.RanAt = position;
            if (r.Cell != null)
                r.Cell.Ran = r.Ran;
            return true;
        }

        /// <summary>The far fillers are not wanted any more: nothing is kept.</summary>
        public static void Clear()
        {
            if (_watching)
                Camera.onPreCull -= Watch;
            _watching = false;
            foreach (ImtFar.Side side in ImtFar.Both)
            {
                side.Records.Clear();
                side.Primings.Clear();
            }

            foreach (ImtFarCell cell in Cells.Values)
                cell.DropLights();
            Cells.Clear();
            ByMarking.Clear();
            ImtFarLamps.Clear();
            _records = _decals = _meshes = _otherItems = _buildErrors = _emptyFillers = _frames = 0;
            _primed = _rebuilt = _drawDecals = _drawMeshes = _drawRecords = _tooSmall = _ticksDraw = _ticksKeep = 0;
            _generation = _sweepSide = _sweepIndex = _tooFar = 0;
            _wholeDone = false;
            _order = null;
            _pixel = 0f;
        }

        /// <summary>The city closes: IMT makes new managers, markings, meshes and materials in the next one.</summary>
        public static void CityClosed()
        {
            Clear();
            _failed = _cityRead = false;
            _decalMesh = null;
            _fillerMaterial = null;
        }

        /// <summary>IMT has a new manager on this side: its records are of markings gone.</summary>
        public static void DropSide(ImtFar.Side side)
        {
            foreach (Record r in side.Records.Values)
            {
                Forget(r);
                _records--;
            }

            side.Records.Clear();
            side.Primings.Clear();
        }

        /// <summary>Records not seen in the last whole sweep are of markings gone (once a second).</summary>
        public static void DropGone()
        {
            foreach (ImtFar.Side side in ImtFar.Both)
            {
                List<ushort> gone = null;
                foreach (KeyValuePair<ushort, Record> pair in side.Records)
                {
                    if (pair.Value.Seen < _generation - 1)
                        (gone ?? (gone = new List<ushort>())).Add(pair.Key);
                }

                if (gone == null)
                    continue;
                foreach (ushort id in gone)
                {
                    Forget(side.Records[id]);
                    side.Records.Remove(id);
                    _records--;
                }
            }
        }

        // ---------------------------------------------------------------- the pass

        /// <summary>After the networks, while the far fillers are wanted. imtRange: IMT's own Render Distance.</summary>
        public static void Draw(RenderManager.CameraInfo cameraInfo, float limit, float imtRange)
        {
            // An info view: IMT draws its markings grey there; ours would be in colour. And the road layer must be wanted.
            if (_failed || (cameraInfo.m_layerMask & 0x3000000) == 0 || (cameraInfo.m_layerMask & (1 << _layer)) == 0)
                return;

            try
            {
                if (!_cityRead)
                    ReadCity();
                Frame(cameraInfo, limit, imtRange);
            }
            catch (Exception e)
            {
                _failed = true;
                Log.Error("imt far: the far fillers and street lights could not be drawn; in this city IMT draws every marking as before.", e);
            }
        }

        /// <summary>The game's camera is about to draw: the only time its size is the picture's under Dynamic Resolution and Lumina.</summary>
        private static void Watch(Camera camera)
        {
            if (camera != GameCamera.Get())
                return;
            float pixel = camera.orthographic ? 0f : ImtDecals.PixelAt1M(camera.projectionMatrix.m11, camera.pixelHeight);
            // Two pictures a frame (both of those mods at once): the coarser one's.
            _pixel = _pixelFrame == Time.frameCount ? Mathf.Max(_pixel, pixel) : pixel;
            _pixelFrame = Time.frameCount;
        }

        private static void Frame(RenderManager.CameraInfo cameraInfo, float limit, float imtRange)
        {
            if (!_watching)
            {
                _watching = true;
                Camera.onPreCull += Watch;
            }

            long t0 = Stopwatch.GetTimestamp();
            Keep(cameraInfo, limit, t0);
            long t1 = Stopwatch.GetTimestamp();
            _ticksKeep += t1 - t0;

            int frame = Now;
            float limit2 = limit * limit;
            Camera camera = cameraInfo.m_camera;
            float fov = camera != null ? camera.fieldOfView : 45f;
            // What is too small to see: by the screen's pixels, whatever size Dynamic Resolution renders at.
            float pixels = Screen.height / (2f * Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad));
            float reach = pixels / MinPixels, reach2 = reach * reach, pixelAt1M = _pixel > 0f ? _pixel : 1f / pixels;
            Vector3 eye = cameraInfo.m_position;
            ImtFarLamps.Begin(cameraInfo, frame, limit, pixels);
            NetNode[] nodes = Singleton<NetManager>.instance.m_nodes.m_buffer;
            NetSegment[] segments = Singleton<NetManager>.instance.m_segments.m_buffer;
            foreach (ImtFarCell cell in Cells.Values)
            {
                if (cell.BoundsDirty)
                    cell.Measure();
                if (cell.Bounds.SqrDistance(eye) < limit2 && cameraInfo.Intersect(cell.Bounds))
                {
                    for (int m = 0; m < cell.Members.Count; m++)
                    {
                        Record r = cell.Members[m];
                        if (!cameraInfo.Intersect(r.Bounds))
                            continue;
                        if (r.Node ? (nodes[r.Id].m_flags & NetNode.Flags.Created) == 0 : (segments[r.Id].m_flags & NetSegment.Flags.Created) == 0)
                            continue;

                        // IMT draws a marking's props whenever it draws the marking, its fillers only within its Render Distance.
                        bool ran = r.Ran == frame;
                        if (r.Items.Length > 0 && !(ran && cameraInfo.CheckRenderDistance(r.RanAt, imtRange)))
                            Fillers(r.Items, eye, limit2, reach2, pixelAt1M);
                        if (!ran && r.Lamps.Length > 0)
                            ImtFarLamps.Posts(cameraInfo, r.Lamps);
                    }
                }

                // Its own box: a lamp lights ground its marking is not on, and is seen from any distance, as the game's are.
                ImtFarLamps.Light(cameraInfo, cell);
            }

            ImtFarLamps.End(cameraInfo);
            _ticksDraw += Stopwatch.GetTimestamp() - t1;
            _frames++;
        }

        private static void Fillers(Item[] items, Vector3 eye, float limit2, float reach2, float pixelAt1M)
        {
            _drawRecords++;
            for (int i = 0; i < items.Length; i++)
            {
                Item it = items[i];
                if (it.Mesh == null || it.Material == null)
                    continue;
                float d2 = (it.Position - eye).sqrMagnitude;
                if (d2 > limit2 || (it.Pattern && d2 > PatternDistance * PatternDistance))
                    continue;
                if (d2 > it.Area * reach2)
                {
                    _tooSmall++;
                    continue;
                }

                if (it.IsMesh)
                {
                    _drawMeshes++;
                }
                else
                {
                    _drawDecals++;
                    float height = ImtDecals.FarHeight(it.Size.y, Mathf.Sqrt(d2), it.Size.x + it.Size.z, pixelAt1M);
                    if (height > it.Height * 1.2f || height < it.Height * 0.7f)
                    {
                        // The block is filled once; only the height follows the camera, in steps.
                        it.Height = height;
                        it.Block.SetVector(_idSize, new Vector4(it.Size.x, height, it.Size.z, it.Size.w));
                    }
                }

                Graphics.DrawMesh(it.Mesh, it.Matrix, it.Material, _layer, null, 0, it.Block, false, true);
            }
        }

        /// <summary>A slice of the markings a frame: a record made or remade where IMT's data changed, and a never-calculated marking primed.</summary>
        private static void Keep(RenderManager.CameraInfo cameraInfo, float limit, long start)
        {
            Vector3 eye = cameraInfo.m_position;
            if (_wholeDone && _tooFar > 0 && (eye - _orderedFrom).sqrMagnitude > MovedOn * MovedOn)
            {
                _wholeDone = false;
                _sweepSide = _sweepIndex = 0;
            }

            // Every marking (a lamp's light is seen from anywhere) at ~2 ms a frame (one priming can take longer: it is IMT's
            // own triangulation), one map cell after another, the nearest first.
            if (!_wholeDone)
            {
                if (_order == null)
                {
                    _order = Order(eye);
                    _orderedFrom = eye;
                    _tooFar = 0;
                }

                while (_sweepIndex < _order.Length)
                {
                    if (Stopwatch.GetTimestamp() - start > Stopwatch.Frequency / 500)
                        return;
                    int at = _order[_sweepIndex++];
                    KeepOne(at < 0x10000 ? ImtFar.Nodes : ImtFar.Segments, (ushort)at, cameraInfo, limit);
                }

                _order = null;
                _sweepIndex = 0;
                _wholeDone = true;
                if (_generation++ == 0)
                    Log.Msg("imt far: every marking read (" + Status() + ")");
                return;
            }

            // After that a few markings a frame, only to notice what was changed.
            const int most = 60;
            int looked = 0;
            for (int pass = 0; pass < 2 && looked < most; pass++)
            {
                ImtFar.Side side = _sweepSide == 0 ? ImtFar.Nodes : ImtFar.Segments;
                while (_sweepIndex < side.Count && looked < most)
                {
                    if (Stopwatch.GetTimestamp() - start > Stopwatch.Frequency / 1000)
                        return;
                    KeepOne(side, side.Ids[_sweepIndex++], cameraInfo, limit);
                    looked++;
                }

                if (_sweepIndex >= side.Count)
                {
                    _sweepIndex = 0;
                    _sweepSide = 1 - _sweepSide;
                    if (_sweepSide == 0)
                        _generation++; // both sides looked at once more
                }
            }
        }

        /// <summary>
        /// Every marking (a node's id, or a segment's + 0x10000) by the game's map cell of 384 m, nearest cell first. A priming
        /// makes the game build the merged meshes of the marking's cell again (IMT calls UpdateNodeRenderer /
        /// UpdateSegmentRenderer when it has calculated), on the simulation thread: in this order the primings of one frame
        /// mostly share one cell, in the dictionary's nearly every one has its own. Not measured.
        /// </summary>
        private static int[] Order(Vector3 eye)
        {
            var ids = new int[ImtFar.Nodes.Count + ImtFar.Segments.Count];
            var keys = new long[ids.Length];
            int n = 0;
            foreach (ImtFar.Side side in ImtFar.Both)
            {
                for (int i = 0; i < side.Count; i++)
                {
                    Vector3 p = PositionOf(side, side.Ids[i]);
                    int x = Mathf.Clamp((int)(p.x / 64f + 135f), 0, 269) / 6, z = Mathf.Clamp((int)(p.z / 64f + 135f), 0, 269) / 6;
                    float dx = (x - 22) * 384f - eye.x, dz = (z - 22) * 384f - eye.z;
                    keys[n] = ((long)Mathf.Sqrt(dx * dx + dz * dz) << 16) | (uint)(z * 45 + x);
                    ids[n++] = side.Node ? side.Ids[i] : side.Ids[i] + 0x10000;
                }
            }

            Array.Sort(keys, ids);
            return ids;
        }

        /// <summary>The position the game gives the instance (what IMT tests): a node's own, a segment's the middle of its nodes.</summary>
        private static Vector3 PositionOf(ImtFar.Side side, ushort id)
        {
            NetManager net = Singleton<NetManager>.instance;
            if (side.Node)
                return net.m_nodes.m_buffer[id].m_position;
            ushort a = net.m_segments.m_buffer[id].m_startNode, b = net.m_segments.m_buffer[id].m_endNode;
            return (net.m_nodes.m_buffer[a].m_position + net.m_nodes.m_buffer[b].m_position) * 0.5f;
        }

        private static void KeepOne(ImtFar.Side side, ushort id, RenderManager.CameraInfo cameraInfo, float limit)
        {
            Record r;
            side.Records.TryGetValue(id, out r);
            if (r != null)
                r.Seen = _generation;

            object marking;
            try
            {
                if (side.Dict == null || !side.Dict.Contains(id))
                    return;
                marking = side.Dict[id];
            }
            catch (Exception)
            {
                return; // the simulation thread took it away meanwhile
            }

            if (marking == null)
                return;

            bool need = _needRecalc(marking);

            // At most three primings in a row: one IMT cannot calculate (its Render logs the error) keeps its flag.
            int tries;
            side.Primings.TryGetValue(id, out tries);
            if (!need && tries != 0)
                side.Primings.Remove(id);
            if (need && tries < 3 && (PositionOf(side, id) - cameraInfo.m_position).sqrMagnitude > limit * limit)
            {
                // Too far to be worth IMT's time yet; what is held of it stays.
                if (!_wholeDone)
                    _tooFar++;
                if (r == null || ReferenceEquals(r.Marking, marking))
                    return;
            }
            else if (need && side.Draw != null && tries < 3)
            {
                side.Primings[id] = tries + 1;
                // IMT's own recalculation, with a position past every distance test of its groups (the farthest, IMT's
                // networks, is 100,000 m): it computes the style data and draws nothing.
                var far = new RenderManager.Instance
                {
                    m_position = cameraInfo.m_position + new Vector3(1e7f, 0f, 1e7f),
                    m_nextInstance = ushort.MaxValue,
                };
                Priming = true;
                try
                {
                    side.Draw(cameraInfo, id, ref far);
                }
                finally
                {
                    Priming = false;
                }

                _primed++;
            }

            object stamp = _renderData(marking);
            if (r != null && ReferenceEquals(r.Marking, marking) && ReferenceEquals(r.Stamp, stamp))
                return;

            Record made = Build(marking, stamp);
            if (made == null)
                return;
            made.Seen = _generation;
            made.Node = side.Node;
            made.Id = id;
            if (r != null)
            {
                made.Ran = r.Ran;
                made.RanAt = r.RanAt;
                Forget(r);
                _rebuilt++;
            }
            else
            {
                // There was nothing to stamp before now: taken as drawn by IMT this once, or its paint and light would be there twice.
                made.Ran = Now;
                made.RanAt = PositionOf(side, id);
                _records++;
            }

            side.Records[id] = made;
            Join(made);
        }

        // ---------------------------------------------------------------- cells

        private static void Join(Record r)
        {
            ByMarking[r.Marking] = r;
            if (r.Items.Length == 0 && r.Lamps.Length == 0)
                return;
            // In the cell of its first item, whole: two halves of a marking are drawn, and lit, by the same rule.
            Vector3 at = r.Lamps.Length > 0 ? r.Lamps[0].Position : r.Items[0].Position;
            int x = Mathf.RoundToInt(at.x / ImtFarCell.Size), z = Mathf.RoundToInt(at.z / ImtFarCell.Size), key = (z + 100) * 1000 + x + 100;
            ImtFarCell cell;
            if (!Cells.TryGetValue(key, out cell))
                Cells[key] = cell = new ImtFarCell { X = x, Z = z };
            r.Cell = cell;
            cell.Members.Add(r);
            cell.BoundsDirty = true;
            if (r.Ran > cell.Ran)
                cell.Ran = r.Ran;
            if (r.Lamps.Length > 0)
            {
                cell.LampRecords++;
                cell.LightsDirty = true;
            }
        }

        private static void Leave(Record r)
        {
            Record at;
            if (ByMarking.TryGetValue(r.Marking, out at) && ReferenceEquals(at, r))
                ByMarking.Remove(r.Marking);
            ImtFarCell cell = r.Cell;
            if (cell == null)
                return;
            r.Cell = null;
            cell.Members.Remove(r);
            cell.BoundsDirty = true;
            if (r.Lamps.Length > 0)
            {
                cell.LightsDirty = true;
                if (--cell.LampRecords == 0)
                    cell.DropLights();
            }
        }

        // ---------------------------------------------------------------- records

        private static Record Build(object marking, object stamp)
        {
            var items = new List<Item>();
            var bounds = new Bounds();
            bool any = false;
            int empty = 0;
            try
            {
                var fillers = _fillers.GetValue(marking, null) as IEnumerable;
                if (fillers != null)
                {
                    foreach (object filler in fillers)
                    {
                        if (filler == null)
                            continue;
                        bool pattern = Pattern(filler);
                        int before = items.Count;
                        var data = _styleData.GetValue(filler, null) as IList;
                        if (data == null || data.Count == 0)
                        {
                            empty++;
                            continue;
                        }

                        // Low detail: LOD1 and NoLOD; a style without LOD1 keeps its LOD0, or it would be gone.
                        bool hasLow = false;
                        foreach (object d in data)
                        {
                            int lod = Lod(d);
                            if (lod == 1 || lod == 4)
                            {
                                hasLow = true;
                                break;
                            }
                        }

                        foreach (object d in data)
                        {
                            if (d == null)
                                continue;
                            int lod = Lod(d);
                            bool take = hasLow ? lod == 1 || lod == 4 : lod == 2;
                            if (!take)
                                continue;
                            Type t = d.GetType();
                            if (t == _decalType)
                                AddDecal(d, items, ref bounds, ref any);
                            else if (t == _meshType)
                                AddMesh(d, items, ref bounds, ref any);
                            else
                                _otherItems++;
                        }

                        for (int i = before; pattern && i < items.Count; i++)
                            items[i].Pattern = true;
                    }
                }
            }
            catch (Exception e)
            {
                if (_buildErrors++ == 0)
                    Log.Warn("imt far: a marking's fillers could not be read (said once): " + e.GetType().Name + " " + e.Message);
                return null;
            }

            foreach (Item it in items)
            {
                if (it.IsMesh)
                    _meshes++;
                else
                    _decals++;
            }

            ImtFarLamps.Lamp[] lamps = ImtFarLamps.None;
            try
            {
                lamps = ImtFarLamps.Read(stamp);
            }
            catch (Exception e)
            {
                if (_buildErrors++ == 0)
                    Log.Warn("imt far: a marking's props could not be read (said once): " + e.GetType().Name + " " + e.Message);
            }

            ImtFarLamps.Count(lamps, 1);
            ImtFarLamps.Grow(lamps, ref bounds, ref any);
            _emptyFillers += empty;
            return new Record { Marking = marking, Stamp = stamp, Items = items.Count == 0 ? NoItems : items.ToArray(), Lamps = lamps, Bounds = bounds, Empty = empty };
        }

        /// <summary>A record that is replaced or whose marking is gone.</summary>
        private static void Forget(Record r)
        {
            Leave(r);
            ImtFarLamps.Count(r.Lamps, -1);
            _emptyFillers -= r.Empty;
            foreach (Item it in r.Items)
            {
                if (it.IsMesh)
                    _meshes--;
                else
                    _decals--;
            }
        }

        /// <summary>Stripe, grid and chevron: many dashes each (PatternDistance).</summary>
        private static bool Pattern(object filler)
        {
            object property = _style.GetValue(filler, null);
            if (property == null)
                return false;
            PropertyInfo value = property.GetType().GetProperty("Value", BindingFlags.Public | BindingFlags.Instance);
            object style = value != null ? value.GetValue(property, null) : null;
            if (style == null)
                return false;
            string name = style.GetType().Name;
            return name == "StripeFillerStyle" || name == "GridFillerStyle" || name == "ChevronFillerStyle";
        }

        private static int Lod(object d)
        {
            if (d == null)
                return 0;
            Type t = d.GetType();
            PropertyInfo p = t == _decalType ? _decalLod : t == _meshType ? _meshLod : null;
            if (p == null)
                return 0;
            return Convert.ToInt32(p.GetValue(d, null));
        }

        /// <summary>DecalData.Render's block, filled once.</summary>
        private static void AddDecal(object d, List<Item> items, ref Bounds bounds, ref bool any)
        {
            var material = _dMaterial.GetValue(d) as Material;
            object texture = _dTexture.GetValue(d);
            var position = (Vector3)_dPosition.GetValue(d);
            var rotation = (Quaternion)_dRotation.GetValue(d);
            var color = (Color)_dColor.GetValue(d);
            var size = (Vector4)_dSize.GetValue(d);
            var points = _dPoints.GetValue(d) as Vector4[];
            object effect = _dEffect.GetValue(d);
            if (material == null || _decalMesh == null)
                return;

            var block = new MaterialPropertyBlock();
            var main = _tMain.GetValue(texture) as Texture2D;
            var alpha = _tAlpha.GetValue(texture) as Texture2D;
            if (main != null)
                block.SetTexture(_idMain, main);
            if (alpha != null)
                block.SetTexture(_idAlpha, alpha);
            if (points != null && points.Length != 0)
                block.SetVectorArray(_idPoints, points);
            block.SetVector(_idColor, color);
            block.SetVector(_idSize, size);
            block.SetVector(_idTiling, (Vector4)_tTiling.GetValue(texture));
            block.SetFloat(_idCracks, (float)_eCracks.GetValue(effect));
            block.SetVector(_idCracksTiling, (Vector4)_eCracksTiling.GetValue(effect));
            block.SetFloat(_idVoid, (float)_eVoid.GetValue(effect));
            block.SetVector(_idVoidTiling, (Vector4)_eVoidTiling.GetValue(effect));
            block.SetFloat(_idTexture, (float)_eTexture.GetValue(effect));

            items.Add(new Item
            {
                Mesh = _decalMesh, Matrix = Matrix4x4.TRS(position, rotation, Vector3.one), Material = material, Block = block,
                Position = position, Size = size, Height = size.y, Area = Covered(points, size),
            });
            float r = Mathf.Max(size.x, size.z) * 0.75f + 1f;
            Grow(ref bounds, ref any, new Bounds(position, new Vector3(r * 2f, Mathf.Max(size.y, 2f), r * 2f)));
        }

        /// <summary>The ground a decal paints (m2): its polygon's (two corners a vector, 0..1 of the box, the last one repeated), or the whole box.</summary>
        internal static float Covered(Vector4[] points, Vector4 size)
        {
            float box = Mathf.Abs(size.x * size.z);
            if (points == null || points.Length < 2)
                return box;
            float twice = 0f;
            Vector2 last = new Vector2(points[points.Length - 1].z, points[points.Length - 1].w);
            for (int i = 0; i < points.Length; i++)
            {
                var a = new Vector2(points[i].x, points[i].y);
                var b = new Vector2(points[i].z, points[i].w);
                twice += last.x * a.y - a.x * last.y + a.x * b.y - b.x * a.y;
                last = b;
            }

            return Mathf.Abs(twice) * 0.5f * box;
        }

        /// <summary>FillerMeshData.Render's block, filled once per part; the object is held so its meshes live.</summary>
        private static void AddMesh(object d, List<Item> items, ref Bounds bounds, ref bool any)
        {
            if (_fillerMaterial == null)
                return;
            var datas = _meshDatas.GetValue(d, null) as Array;
            if (datas == null)
                return;
            var position = (Vector3)_meshPosition.GetValue(d, null);
            foreach (object part in datas)
            {
                var mesh = _rMesh.GetValue(part) as Mesh;
                if (mesh == null)
                    continue;
                object texture = _rTexture.GetValue(part);
                var block = new MaterialPropertyBlock();
                var main = _mtMain.GetValue(texture) as Texture2D;
                if (main != null)
                    block.SetTexture(_idMeshMain, main);
                block.SetVector(_idMeshColor, (Color)_rColor.GetValue(part));
                block.SetVector(_idMeshTiling, (Vector4)_mtTiling.GetValue(texture));
                var item = new Item { Mesh = mesh, Matrix = Matrix4x4.TRS(position, Quaternion.identity, Vector3.one), Material = _fillerMaterial, Block = block, Keep = d, IsMesh = true, Position = position };
                items.Add(item);

                // IMT gives its filler meshes a fixed 128 m box; the real one from the vertices (once, here).
                Vector3[] v = mesh.vertices;
                if (v.Length == 0)
                    continue;
                Vector3 min = v[0], max = v[0];
                for (int i = 1; i < v.Length; i++)
                {
                    min = Vector3.Min(min, v[i]);
                    max = Vector3.Max(max, v[i]);
                }

                item.Position = position + (min + max) * 0.5f;
                item.Area = (max.x - min.x) * (max.z - min.z) * 0.6f; // its box's; a filler covers some part of that
                var b = new Bounds();
                b.SetMinMax(position + min - Vector3.one, position + max + Vector3.one);
                Grow(ref bounds, ref any, b);
            }
        }

        internal static void Grow(ref Bounds bounds, ref bool any, Bounds b)
        {
            if (!any)
            {
                bounds = b;
                any = true;
            }
            else
            {
                bounds.Encapsulate(b);
            }
        }

        // ---------------------------------------------------------------- IMT's members, by name

        /// <summary>Once per start of the game (ImtFar.LookUp). Throws when IMT is not as expected.</summary>
        public static void LookUp(Assembly imt)
        {
            _known = false;
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            const BindingFlags statics = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            Type marking = imt.GetType("IMT.Manager.Marking", true);
            _fillers = Need(marking.GetProperty("Fillers", BindingFlags.Public | BindingFlags.Instance), "Marking", "Fillers");
            _renderData = Getter<object>(Need(ImtFar.FindProperty(marking, "RenderData"), "Marking", "RenderData"));
            _needRecalc = Getter<bool>(Need(ImtFar.FindProperty(marking, "NeedRecalculateRenderData"), "Marking", "NeedRecalculateRenderData"));
            Type filler = imt.GetType("IMT.Manager.MarkingFiller", true);
            _styleData = Need(filler.GetProperty("StyleData", BindingFlags.Public | BindingFlags.Instance), "MarkingFiller", "StyleData");
            _style = Need(filler.GetProperty("Style", BindingFlags.Public | BindingFlags.Instance), "MarkingFiller", "Style");

            _decalType = imt.GetType("IMT.Utilities.DecalData", true);
            _decalLod = Need(_decalType.GetProperty("LOD", all), "DecalData", "LOD");
            _dMaterial = Field(_decalType, "material");
            _dTexture = Field(_decalType, "textureData");
            _dPosition = Field(_decalType, "position");
            _dRotation = Field(_decalType, "rotation");
            _dColor = Field(_decalType, "color");
            _dSize = Field(_decalType, "size");
            _dPoints = Field(_decalType, "points");
            _dEffect = Field(_decalType, "effectData");
            Type texture = _dTexture.FieldType, effect = _dEffect.FieldType;
            _tMain = Field(texture, "mainTexture");
            _tAlpha = Field(texture, "alphaTexture");
            _tTiling = Field(texture, "tiling");
            _eCracks = Field(effect, "cracksDensity");
            _eCracksTiling = Field(effect, "cracksTiling");
            _eVoid = Field(effect, "voidDensity");
            _eVoidTiling = Field(effect, "voidTiling");
            _eTexture = Field(effect, "texture");
            _idMain = Id(_decalType, "mainTexId");
            _idAlpha = Id(_decalType, "alphaTexId");
            _idColor = Id(_decalType, "colorId");
            _idSize = Id(_decalType, "sizeId");
            _idTiling = Id(_decalType, "tilingId");
            _idPoints = Id(_decalType, "pointsId");
            _idCracks = Id(_decalType, "cracksDensityId");
            _idCracksTiling = Id(_decalType, "cracksTilingId");
            _idVoid = Id(_decalType, "voidDensityId");
            _idVoidTiling = Id(_decalType, "voidTilingId");
            _idTexture = Id(_decalType, "textureDensityId");

            _meshType = imt.GetType("IMT.Utilities.FillerMeshData", true);
            _meshLod = Need(_meshType.GetProperty("LOD", all), "FillerMeshData", "LOD");
            _meshDatas = Need(_meshType.GetProperty("Datas", all), "FillerMeshData", "Datas");
            _meshPosition = Need(_meshType.GetProperty("Position", all), "FillerMeshData", "Position");
            Type part = _meshDatas.PropertyType.GetElementType();
            _rMesh = Field(part, "mesh");
            _rColor = Field(part, "color");
            _rTexture = Field(part, "textureData");
            _mtMain = Field(_rTexture.FieldType, "mainTexture");
            _mtTiling = Field(_rTexture.FieldType, "tiling");
            _idMeshMain = Id(_meshType, "mainTexId");
            _idMeshColor = Id(_meshType, "colorId");
            _idMeshTiling = Id(_meshType, "tilingId");

            Type helper = imt.GetType("IMT.Utilities.RenderHelper", true);
            _helperMesh = Need(helper.GetProperty("DecalMesh", statics), "RenderHelper", "DecalMesh");
            _helperLayer = Need(helper.GetProperty("RoadLayer", statics), "RenderHelper", "RoadLayer");
            _helperLib = Need(helper.GetProperty("MaterialLib", statics), "RenderHelper", "MaterialLib");
            _fillerKey = Enum.Parse(imt.GetType("IMT.Utilities.MaterialType", true), "FillerTexture");
            ImtFarLamps.LookUp(imt);
            _known = true;
        }

        /// <summary>What IMT loads anew for each city.</summary>
        private static void ReadCity()
        {
            _decalMesh = _helperMesh.GetValue(null, null) as Mesh;
            _layer = (int)_helperLayer.GetValue(null, null);
            var lib = _helperLib.GetValue(null, null) as IDictionary;
            _fillerMaterial = lib != null && lib.Contains(_fillerKey) ? lib[_fillerKey] as Material : null;
            if (_decalMesh == null || _fillerMaterial == null)
                throw new InvalidOperationException("IMT's decal mesh (" + (_decalMesh != null) + ") or filler material (" + (_fillerMaterial != null) + ") is not loaded");
            _cityRead = true;
        }

        /// <summary>A private property read without reflection's cost (every marking is looked at every few seconds).</summary>
        internal static Func<object, T> Getter<T>(PropertyInfo property)
        {
            MethodInfo get = property.GetGetMethod(true);
            var method = new DynamicMethod("LightAndShade_" + property.Name, typeof(T), new[] { typeof(object) }, property.DeclaringType, true);
            ILGenerator il = method.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, property.DeclaringType);
            il.Emit(OpCodes.Callvirt, get);
            il.Emit(OpCodes.Ret);
            return (Func<object, T>)method.CreateDelegate(typeof(Func<object, T>));
        }

        internal static T Need<T>(T member, string type, string name) where T : class
        {
            if (member == null)
                throw new MissingMemberException(type, name);
            return member;
        }

        private static FieldInfo Field(Type type, string name)
        {
            FieldInfo f = type.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (f == null)
                throw new MissingFieldException(type.FullName, name);
            return f;
        }

        /// <summary>IMT's own property id (a private static int), so no shader name is typed twice.</summary>
        private static int Id(Type type, string name)
        {
            FieldInfo f = type.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (f == null || f.FieldType != typeof(int))
                throw new MissingFieldException(type.FullName, name);
            return (int)f.GetValue(null);
        }


        /// <summary>What is held, and the window's numbers since the last call, in words.</summary>
        public static string Status()
        {
            string text = _records + " markings held, " + _decals + " decals + " + _meshes + " filler meshes; " + _emptyFillers + " fillers without data yet, " +
                          _tooFar + " markings too far to calculate, " + _primed + " calculated for this, " + _rebuilt + " remade, " + _otherItems + " other items left out, " +
                          _buildErrors + " read errors; lamps " + ImtFarLamps.Status(_frames);
            if (_frames == 0)
                return text;
            double n = _frames, ms = 1000.0 / Stopwatch.Frequency / n;
            text += " | a frame (" + _frames + "): " + (_drawRecords / n).ToString("F0") + " markings, " + (_drawDecals / n).ToString("F0") + " decals + " +
                    (_drawMeshes / n).ToString("F0") + " meshes (" + (_tooSmall / n).ToString("F0") + " more too small to see), drawing with the lamps " +
                    (_ticksDraw * ms).ToString("F2") + " ms, upkeep " + (_ticksKeep * ms).ToString("F2") + " ms";
            _frames = 0;
            _drawDecals = _drawMeshes = _drawRecords = _tooSmall = _ticksDraw = _ticksKeep = 0;
            return text;
        }
    }
}
