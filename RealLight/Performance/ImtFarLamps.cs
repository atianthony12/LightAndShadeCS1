using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using ColossalFramework;
using ColossalFramework.Math;
using UnityEngine;

namespace RealLight.Performance
{
    /// <summary>
    /// The street lights laid with Intersection Marking Tool, where a full detail distance keeps IMT from drawing their
    /// marking (<see cref="DetailDistance"/>). <see cref="ImtFarFillers"/> keeps the records (one per marking), says each
    /// frame which markings IMT drew, and calls in here for the rest.
    /// <para>
    /// Why they went dark as well as away: a road's own lamps have their light in the merged light mesh of their map cell,
    /// drawn at any distance. IMT's props are in no merged mesh (their group data offers the prop layer only, never the light
    /// layer), and IMT hands the game an empty InstanceID, for which LightEffect.RenderEffect sends even a batched light by
    /// itself, each frame, from inside Marking.Render. No Render, no light.
    /// </para>
    /// <para>
    /// The light: one static mesh a cell of 384 m, in the layout LightEffect.PopulateGroupData writes, sent the way
    /// RenderGroup.RenderMesh sends the game's own light layer: two draws a cell with the game's materials (so
    /// <see cref="Lighting.LampLight"/>, which swaps the shader on them, treats these as any other). A cell IMT drew any
    /// marking of this frame sends the lamps of its other markings one by one instead, as IMT does. Never twice, never not at all.
    /// The vertices are written here and not by calling PopulateGroupData: our postfix there (LightGroupPatch) notes every lamp
    /// it is told of, and these cells are made again whenever a marking changes.
    /// </para>
    /// <para>
    /// The posts: IMT's own far way (MarkingPropData.RenderInstance past its LOD distance): the prop's low-detail mesh, 16 a
    /// draw, in the packs PropManager flushes. Only while they are some pixels tall.
    /// </para>
    /// </summary>
    internal static class ImtFarLamps
    {
        /// <summary>A post is drawn while it is at least this tall on the screen (it is ~1/40 as wide: under a third of a pixel).</summary>
        public const float MinPixels = 12f;

        /// <summary>A prop without a light of its own counts as part of a street light from this height (m): posts carrying lanterns.</summary>
        public const float PostHeight = 4f;

        internal struct Lamp
        {
            public Vector3 Position;
            public float Angle, Scale;
            public Color Color;
            public Kind Kind;
        }

        /// <summary>A light the game would batch: LightEffect's own values, as its CreateEffect reads them.</summary>
        internal sealed class Batched
        {
            public int Slot;
            public LightEffect Effect;
            public bool Spot;
            public float Range, Intensity, Off, Cos;
            public Color Color;
            public Vector3 Forward;
        }

        /// <summary>A light that is not batched (it fades out by itself), called as IMT calls it.</summary>
        internal sealed class Loose
        {
            public int Slot;
            public EffectInfo Effect;
            public float Reach, Off;
        }

        internal sealed class Kind
        {
            public PropInfo Info;
            public bool Lamp;

            /// <summary>A surface on the ground (IsGround): never drawn as a post; with a light of its own, only that.</summary>
            public bool Ground;
            public float Height;
            public Batched[] Lights;
            public Loose[] Others;
            public int Count, Frame = -1;
            public Vector4 ObjectIndex;
        }

        private static readonly Dictionary<PropInfo, Kind> Kinds = new Dictionary<PropInfo, Kind>();
        private static readonly List<Kind> Touched = new List<Kind>();
        internal static readonly Lamp[] None = new Lamp[0];

        // IMT's members (ImtFarFillers.LookUp).
        private static Type _propType;
        private static object _propKey, _noLodKey;
        private static PropertyInfo _info, _items;
        private static FieldInfo _iPosition, _iAbsolute, _iAngle, _iScale, _iColor;

        // The props' packs are flushed by PropManager's EndRendering: after the networks' in the game's order, or by us.
        private static int _flushLater = -1;

        // A frame's.
        private static int _frame;
        private static float _day, _limit2, _postScale2;
        private static bool _lightLayer;

        // Counters since the last status.
        private static long _posts, _cells, _single;
        private static int _built;

        // ---------------------------------------------------------------- IMT

        public static void LookUp(Assembly imt)
        {
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            Type type = imt.GetType("IMT.Utilities.MarkingPropData", true);
            _propKey = Enum.Parse(imt.GetType("IMT.Utilities.MarkingLODType", true), "Prop");
            _noLodKey = Enum.Parse(imt.GetType("IMT.Utilities.MarkingLOD", true), "NoLOD");
            _info = ImtFarFillers.Need(ImtFar.FindProperty(type, "Info"), "MarkingPropData", "Info");
            _items = ImtFarFillers.Need(ImtFar.FindProperty(type, "Items"), "MarkingPropData", "Items");
            Type item = _items.PropertyType.GetElementType();
            _iPosition = ImtFarFillers.Need(item.GetField("position", all), item.Name, "position");
            _iAbsolute = ImtFarFillers.Need(item.GetField("absoluteAngle", all), item.Name, "absoluteAngle");
            _iAngle = ImtFarFillers.Need(item.GetField("angle", all), item.Name, "angle");
            _iScale = ImtFarFillers.Need(item.GetField("scale", all), item.Name, "scale");
            _iColor = ImtFarFillers.Need(item.GetField("color", all), item.Name, "color");
            _propType = type;
        }

        public static void Clear()
        {
            Kinds.Clear();
            Touched.Clear();
            _flushLater = -1;
            _posts = _cells = _single = 0;
            _built = 0;
        }

        /// <summary>The street lights among a marking's props. renderData: Marking.RenderData (by LOD type, then by LOD, lists of items).</summary>
        public static Lamp[] Read(object renderData)
        {
            var byType = renderData as IDictionary;
            var byLod = byType == null || !byType.Contains(_propKey) ? null : byType[_propKey] as IDictionary;
            var list = byLod == null || !byLod.Contains(_noLodKey) ? null : byLod[_noLodKey] as IList;
            if (list == null || list.Count == 0)
                return None;
            List<Lamp> lamps = null;
            foreach (object data in list)
            {
                if (data == null || data.GetType() != _propType)
                    continue;
                var info = _info.GetValue(data, null) as PropInfo;
                if (info == null)
                    continue;
                Kind kind = KindOf(info);
                if (!kind.Lamp)
                    continue;
                var items = _items.GetValue(data, null) as Array;
                if (items == null)
                    continue;
                foreach (object item in items)
                {
                    (lamps ?? (lamps = new List<Lamp>())).Add(new Lamp
                    {
                        Kind = kind,
                        Position = (Vector3)_iPosition.GetValue(item),
                        Angle = (float)_iAbsolute.GetValue(item) + (float)_iAngle.GetValue(item),
                        Scale = (float)_iScale.GetValue(item),
                        Color = ((Color)(Color32)_iColor.GetValue(item)).linear,
                    });
                }
            }

            return lamps == null ? None : lamps.ToArray();
        }

        public static void Count(Lamp[] lamps, int step)
        {
            for (int i = 0; i < lamps.Length; i++)
                lamps[i].Kind.Count += step;
        }

        /// <summary>What a marking's lamps take up, their light apart (that has the cell's own box).</summary>
        public static void Grow(Lamp[] lamps, ref Bounds bounds, ref bool any)
        {
            for (int i = 0; i < lamps.Length; i++)
            {
                float h = Mathf.Max(1f, lamps[i].Kind.Height * lamps[i].Scale);
                ImtFarFillers.Grow(ref bounds, ref any, new Bounds(lamps[i].Position + new Vector3(0f, h * 0.5f, 0f), new Vector3(h * 2f, h + 2f, h * 2f)));
            }
        }

        // ---------------------------------------------------------------- kinds

        private static Kind KindOf(PropInfo info)
        {
            Kind kind;
            if (Kinds.TryGetValue(info, out kind))
                return kind;
            kind = new Kind { Info = info, Height = info.m_generatedInfo == null ? 0f : info.m_generatedInfo.m_size.y };
            var lights = new List<Batched>();
            var others = new List<Loose>();
            if (info.m_effects != null)
            {
                int layer = Singleton<RenderManager>.instance.lightSystem.m_lightLayer;
                for (int i = 0; i < info.m_effects.Length; i++)
                {
                    EffectInfo effect = info.m_effects[i].m_effect;
                    var all = new List<LightEffect>();
                    Lights(effect, all, 0);
                    if (all.Count == 0)
                        continue;
                    bool batched = true;
                    foreach (LightEffect light in all)
                        batched &= light.m_batchedLight && light.gameObject.layer == layer;
                    if (batched)
                    {
                        foreach (LightEffect light in all)
                        {
                            Batched b = Batch(light, i);
                            if (b != null)
                                lights.Add(b);
                        }
                    }
                    else
                    {
                        // One of them is not: the whole effect as IMT calls it (its timing and its other parts with it).
                        var loose = new Loose { Slot = i, Effect = effect };
                        foreach (LightEffect light in all)
                        {
                            loose.Reach = Mathf.Max(loose.Reach, light.m_batchedLight ? float.MaxValue : light.m_fadeEndDistance);
                            loose.Off = Mathf.Max(loose.Off, OffAt(light));
                        }

                        others.Add(loose);
                    }
                }
            }

            kind.Lights = lights.ToArray();
            kind.Others = others.ToArray();
            Shader shader = info.m_material != null ? info.m_material.shader : null;
            kind.Ground = IsGround(info.m_isDecal, info.m_isMarker, shader != null ? shader.name : null);
            Bounds mesh = info.m_mesh != null ? info.m_mesh.bounds : new Bounds();
            kind.Lamp = kind.Lights.Length > 0 || kind.Others.Length > 0 ||
                        (!kind.Ground && kind.Height >= PostHeight && Stands(mesh.min.y, mesh.max.y));
            Kinds[info] = kind;
            return kind;
        }

        /// <summary>
        /// A prop painted on the ground: the game's decals and markers, and the surfaces of Ploppable Asphalt (asphalt, gravel,
        /// grass, cliff), which gives them a road's shader. Their height says nothing: that mod writes 16 m into every one of
        /// them (m_generatedInfo.m_size.y).
        /// </summary>
        internal static bool IsGround(bool decal, bool marker, string shader)
        {
            return decal || marker || (shader != null && shader.StartsWith("Custom/Net/", StringComparison.Ordinal));
        }

        /// <summary>
        /// A post stands on the ground. The same surfaces without that mod: flat, with two loose points as far under the ground
        /// as over it (4 m, 8 m, 16 m), so that the camera does not cull them.
        /// </summary>
        internal static bool Stands(float bottom, float top)
        {
            return top > 0f && bottom > -0.5f * top;
        }

        /// <summary>Every light in an effect (MultiEffect holds others).</summary>
        private static void Lights(EffectInfo effect, List<LightEffect> found, int depth)
        {
            if (effect == null || depth > 4)
                return;
            var light = effect as LightEffect;
            if (light != null)
            {
                found.Add(light);
                return;
            }

            var multi = effect as MultiEffect;
            if (multi == null || multi.m_effects == null)
                return;
            for (int i = 0; i < multi.m_effects.Length; i++)
                Lights(multi.m_effects[i].m_effect, found, depth + 1);
        }

        private static Batched Batch(LightEffect effect, int slot)
        {
            // RenderEffect draws nothing for one that wants a position the props do not give.
            Light light = effect.GetComponent<Light>();
            if (light == null || effect.m_positionIndex >= 0 || light.range <= 0f)
                return null;
            bool spot = light.type == LightType.Spot;
            Color color = light.color;
            if (effect.m_variationColors != null && effect.m_variationColors.Length != 0)
            {
                // The game's draws from the id's sequence: one for the off time, then these two.
                Randomizer r = Seed();
                r.Int32(100000u);
                Color other = effect.m_variationColors[r.Int32((uint)effect.m_variationColors.Length)];
                color = Color.Lerp(color, other, r.Int32(1000u) * 0.001f);
            }

            color = color.linear;
            color.a = spot ? effect.m_spotLeaking : 0f;
            return new Batched
            {
                Slot = slot,
                Effect = effect,
                Spot = spot,
                Range = light.range,
                Intensity = light.intensity,
                Color = color,
                Off = OffAt(effect),
                Cos = spot ? -Mathf.Cos(Mathf.Deg2Rad * light.spotAngle * 0.5f) : 100000f,
                Forward = effect.transform.forward,
            };
        }

        /// <summary>The id IMT gives its props: an empty one, so every lamp of a kind goes on at the same moment.</summary>
        private static Randomizer Seed()
        {
            InstanceID id = default(InstanceID);
            return new Randomizer(id.Index);
        }

        private static float OffAt(LightEffect effect)
        {
            return effect.m_offRange.x + Seed().Int32(100000u) * 1E-05f * (effect.m_offRange.y - effect.m_offRange.x);
        }

        // ---------------------------------------------------------------- the frame

        public static void Begin(RenderManager.CameraInfo cameraInfo, int frame, float limit, float pixelsAt1M)
        {
            LightSystem lights = Singleton<RenderManager>.instance.lightSystem;
            _frame = frame;
            _day = lights.DayLightIntensity;
            _limit2 = limit * limit;
            float scale = pixelsAt1M / MinPixels;
            _postScale2 = scale * scale;
            _lightLayer = (cameraInfo.m_layerMask & (1 << lights.m_lightLayer)) != 0;
            Touched.Clear();
        }

        /// <summary>The posts of a marking IMT did not draw.</summary>
        public static void Posts(RenderManager.CameraInfo cameraInfo, Lamp[] lamps)
        {
            Vector3 eye = cameraInfo.m_position;
            for (int i = 0; i < lamps.Length; i++)
            {
                Kind kind = lamps[i].Kind;
                if (kind.Ground)
                    continue;
                float tall = kind.Height * lamps[i].Scale;
                float d2 = (lamps[i].Position - eye).sqrMagnitude;
                if (d2 > _limit2 || d2 > tall * tall * _postScale2)
                    continue;
                PropInfo info = kind.Info;
                if (kind.Frame != _frame)
                {
                    kind.Frame = _frame;
                    kind.ObjectIndex = new Vector4(0f, 0f, Lit(info), 0f);
                    Touched.Add(kind);
                }

                if (!info.m_prefabInitialized || !info.m_hasRenderer || (cameraInfo.m_layerMask & (1 << info.m_prefabDataLayer)) == 0)
                    continue;
                _posts++;
                Vector4 index = kind.ObjectIndex;
                if (info.m_lodMaterialCombined == null || info.m_lodLocations == null)
                {
                    // No shared low-detail mesh: by itself, as IMT does (its full mesh when it has no other).
                    PropManager props = Singleton<PropManager>.instance;
                    MaterialPropertyBlock block = props.m_materialBlock;
                    block.Clear();
                    block.SetColor(props.ID_Color, lamps[i].Color.gamma);
                    block.SetVector(props.ID_ObjectIndex, index);
                    bool low = info.m_lodMesh != null && info.m_lodMaterial != null;
                    Matrix4x4 matrix = Matrix(ref lamps[i]);
                    Graphics.DrawMesh(low ? info.m_lodMesh : info.m_mesh, matrix, low ? info.m_lodMaterial : info.m_material, info.m_prefabDataLayer, null, 0, block, false, true);
                    continue;
                }

                index.w = lamps[i].Scale;
                Vector3 p = lamps[i].Position;
                int n = info.m_lodCount;
                info.m_lodLocations[n] = new Vector4(p.x, p.y, p.z, lamps[i].Angle);
                info.m_lodObjectIndices[n] = index;
                info.m_lodColors[n] = lamps[i].Color;
                info.m_lodMin = Vector3.Min(info.m_lodMin, p);
                info.m_lodMax = Vector3.Max(info.m_lodMax, p);
                if (++info.m_lodCount == info.m_lodLocations.Length)
                    PropInstance.RenderLod(cameraInfo, info);
            }
        }

        /// <summary>The glow of the prop's own texture (PropInstance.RenderInstance's objectIndex.z for the empty id).</summary>
        private static float Lit(PropInfo info)
        {
            if (info.m_illuminationOffRange.x >= 1000f && info.m_illuminationBlinkType == LightEffect.BlinkType.None)
                return 1f;
            float off = info.m_illuminationOffRange.x + Seed().Int32(100000u) * 1E-05f * (info.m_illuminationOffRange.y - info.m_illuminationOffRange.x);
            float lit = MathUtils.SmoothStep(off + 0.01f, off - 0.01f, _day);
            if (info.m_illuminationBlinkType != LightEffect.BlinkType.None)
            {
                Vector4 blink = LightEffect.GetBlinkVector(info.m_illuminationBlinkType);
                float t = off * 3.71f + Singleton<SimulationManager>.instance.m_simulationTimer / blink.w;
                t = (t - Mathf.Floor(t)) * blink.w;
                lit *= 1f - MathUtils.SmoothStep(blink.x, blink.y, t) * MathUtils.SmoothStep(blink.w, blink.z, t);
            }

            return lit;
        }

        /// <summary>A cell's lamplight: its one mesh, or lamp by lamp while IMT draws some of the cell's markings.</summary>
        public static void Light(RenderManager.CameraInfo cameraInfo, ImtFarCell cell)
        {
            if (!_lightLayer || cell.LampRecords == 0)
                return;
            if (cell.LightsDirty && _built < 2 && Time.realtimeSinceStartup >= cell.NextBuild)
            {
                Build(cell);
                _built++;
            }

            bool dark = _day < cell.Off + 0.01f;
            if (!dark || !cameraInfo.Intersect(cell.LightBounds))
                return;
            bool whole = cell.Ran != _frame && cell.Lights != null;
            if (whole)
            {
                RenderManager manager = Singleton<RenderManager>.instance;
                LightSystem lights = manager.lightSystem;
                Matrix4x4 matrix = Matrix4x4.TRS(cell.Origin, Quaternion.identity, Vector3.one);
                Material ground = manager.m_groupLayerMaterials[lights.m_lightLayer], air = lights.m_lightMaterialVolumeGroup;
                if (ground != null)
                    lights.m_lightBuffer.DrawMesh(cell.Lights, matrix, ground);
                if (air != null)
                    Graphics.DrawMesh(cell.Lights, matrix, air, lights.m_lightLayer, null, 0, null, false, false);
                _cells++;
            }

            if (whole && !cell.Loose)
                return;
            Vector3 eye = cameraInfo.m_position;
            float delta = Singleton<SimulationManager>.instance.m_simulationTimeDelta;
            for (int m = 0; m < cell.Members.Count; m++)
            {
                ImtFarFillers.Record r = cell.Members[m];
                if (r.Lamps.Length == 0 || r.Ran == _frame)
                    continue;
                for (int i = 0; i < r.Lamps.Length; i++)
                {
                    Kind kind = r.Lamps[i].Kind;
                    if (!whole)
                    {
                        for (int k = 0; k < kind.Lights.Length; k++)
                        {
                            Batched b = kind.Lights[k];
                            if (_day < b.Off + 0.01f && cameraInfo.Intersect(r.Lamps[i].Position, b.Range + 20f))
                                Send(cameraInfo, ref r.Lamps[i], b.Slot, b.Effect, delta);
                        }
                    }

                    for (int k = 0; k < kind.Others.Length; k++)
                    {
                        Loose o = kind.Others[k];
                        if (_day < o.Off + 0.01f && (o.Reach == float.MaxValue || (r.Lamps[i].Position - eye).sqrMagnitude < (o.Reach + 20f) * (o.Reach + 20f)))
                            Send(cameraInfo, ref r.Lamps[i], o.Slot, o.Effect, delta);
                    }
                }
            }
        }

        private static Matrix4x4 Matrix(ref Lamp lamp)
        {
            return Matrix4x4.TRS(lamp.Position, Quaternion.AngleAxis(lamp.Angle * Mathf.Rad2Deg, Vector3.down), new Vector3(lamp.Scale, lamp.Scale, lamp.Scale));
        }

        /// <summary>Where the game puts a prop's effect.</summary>
        private static EffectInfo.SpawnArea Area(ref Lamp lamp, int slot)
        {
            Matrix4x4 matrix = Matrix(ref lamp);
            PropInfo.Effect e = lamp.Kind.Info.m_effects[slot];
            return new EffectInfo.SpawnArea(matrix.MultiplyPoint(e.m_position), matrix.MultiplyVector(e.m_direction), 0f);
        }

        /// <summary>One light by itself, with the empty id IMT gives it.</summary>
        private static void Send(RenderManager.CameraInfo cameraInfo, ref Lamp lamp, int slot, EffectInfo effect, float delta)
        {
            effect.RenderEffect(default(InstanceID), Area(ref lamp, slot), Vector3.zero, 0f, 1f, -1f, delta, cameraInfo);
            _single++;
        }

        public static void End(RenderManager.CameraInfo cameraInfo)
        {
            _built = 0;
            if (Touched.Count == 0)
                return;
            if (_flushLater < 0)
            {
                // The game flushes the props' packs in PropManager's EndRendering. Before the networks' in its list: then ours wait a frame.
                IRenderableManager[] managers;
                int count, nets = -1, props = -1;
                RenderManager.GetManagers(out managers, out count);
                for (int i = 0; i < count; i++)
                {
                    if (managers[i] is NetManager)
                        nets = i;
                    if (managers[i] is PropManager)
                        props = i;
                }

                _flushLater = nets >= 0 && props > nets ? 1 : 0;
                Log.Msg("imt far: the game flushes the props' packs " + (_flushLater == 1 ? "after ours are added" : "before ours are added; ours are flushed here"));
            }

            if (_flushLater == 0)
            {
                foreach (Kind kind in Touched)
                {
                    if (kind.Info.m_lodCount != 0)
                        PropInstance.RenderLod(cameraInfo, kind.Info);
                }
            }
        }

        // ---------------------------------------------------------------- a cell's light mesh

        private static void Build(ImtFarCell cell)
        {
            cell.LightsDirty = false;
            cell.NextBuild = Time.realtimeSinceStartup + 2f;
            cell.Loose = false;
            cell.Off = 0f;
            var origin = new Vector3(cell.X * ImtFarCell.Size, 0f, cell.Z * ImtFarCell.Size);
            cell.Origin = origin;
            int count = 0;
            foreach (ImtFarFillers.Record r in cell.Members)
            {
                for (int i = 0; i < r.Lamps.Length; i++)
                    count += r.Lamps[i].Kind.Lights.Length;
            }

            count = Mathf.Min(count, 10000); // 6 vertices each, 65,000 a mesh
            var data = new LightMesh(count);
            var bounds = new Bounds();
            bool any = false;
            foreach (ImtFarFillers.Record r in cell.Members)
            {
                for (int i = 0; i < r.Lamps.Length; i++)
                {
                    Kind kind = r.Lamps[i].Kind;
                    foreach (Batched b in kind.Lights)
                    {
                        // RenderEffect's place and direction (not the group data's, which leaves out the effect's own offset).
                        EffectInfo.SpawnArea area = Area(ref r.Lamps[i], b.Slot);
                        Vector3 at = area.m_matrix.MultiplyPoint(b.Effect.m_position);
                        Vector3 dir = b.Spot ? area.m_matrix.MultiplyVector(b.Forward) : Vector3.forward;
                        data.Add(at, dir, b.Cos, b.Range, b.Intensity, b.Off, (float)b.Effect.m_blinkType, b.Color, origin);
                        cell.Off = Mathf.Max(cell.Off, b.Off);
                        // As far as "Lamp reach" can take it (LightGroupPatch grows the game's boxes the same).
                        ImtFarFillers.Grow(ref bounds, ref any, new Bounds(at, Vector3.one * b.Range * Lighting.LampScale.MostReach * 2f));
                    }

                    foreach (Loose o in kind.Others)
                    {
                        cell.Loose = true;
                        cell.Off = Mathf.Max(cell.Off, o.Off);
                        ImtFarFillers.Grow(ref bounds, ref any, new Bounds(r.Lamps[i].Position, Vector3.one * 200f));
                    }
                }
            }

            cell.LightBounds = bounds;
            if (data.Used == 0)
            {
                cell.DropLights();
                return;
            }

            if (cell.Lights == null)
                cell.Lights = new Mesh { name = "RealLight far lamps " + cell.X + "," + cell.Z };
            data.Fill(cell.Lights);
            cell.Lights.bounds = new Bounds(bounds.center - origin, bounds.size);
        }

        /// <summary>LightEffect.PopulateGroupData's layout (IL 2026-12-25): a hexagon a lamp, all it needs on each vertex; the shader places it.</summary>
        internal sealed class LightMesh
        {
            public readonly Vector3[] Vertices, Normals;
            public readonly Vector4[] Tangents;
            public readonly Vector2[] Uv, Uv2, Uv3;
            public readonly Color32[] Colors;
            public readonly int[] Triangles;
            public int Used;
            private readonly Vector2 _colorAt;

            public LightMesh(int lamps)
            {
                Vertices = new Vector3[lamps * 6];
                Normals = new Vector3[lamps * 6];
                Tangents = new Vector4[lamps * 6];
                Uv = new Vector2[lamps * 6];
                Uv2 = new Vector2[lamps * 6];
                Uv3 = new Vector2[lamps * 6];
                Colors = new Color32[lamps * 6];
                Triangles = new int[lamps * 12];
                _colorAt = RenderManager.DefaultColorLocation;
            }

            public void Add(Vector3 at, Vector3 dir, float cos, float range, float intensity, float off, float blink, Color color, Vector3 origin)
            {
                int v = Used * 6, t = Used * 12;
                if (v >= Vertices.Length)
                    return;
                Used++;
                Vector3 p = at - origin;
                float wide = range / Mathf.Cos(Mathf.PI / 6f), half = wide * 0.5f;
                Vertices[v] = new Vector3(p.x - half, p.y + range, p.z + range);
                Vertices[v + 1] = new Vector3(p.x + half, p.y + range, p.z + range);
                Vertices[v + 2] = new Vector3(p.x + wide, p.y, p.z + range);
                Vertices[v + 3] = new Vector3(p.x + half, p.y - range, p.z + range);
                Vertices[v + 4] = new Vector3(p.x - half, p.y - range, p.z + range);
                Vertices[v + 5] = new Vector3(p.x - wide, p.y, p.z + range);
                for (int i = v; i < v + 6; i++)
                {
                    Normals[i] = at;
                    Tangents[i] = new Vector4(dir.x, dir.y, dir.z, cos);
                    Uv[i] = new Vector2(1f / (range * range), intensity);
                    Uv2[i] = new Vector2(off, blink);
                    Uv3[i] = _colorAt;
                    Colors[i] = color;
                }

                Triangles[t] = v;
                Triangles[t + 1] = v + 1;
                Triangles[t + 2] = v + 5;
                Triangles[t + 3] = v + 5;
                Triangles[t + 4] = v + 1;
                Triangles[t + 5] = v + 2;
                Triangles[t + 6] = v + 5;
                Triangles[t + 7] = v + 2;
                Triangles[t + 8] = v + 4;
                Triangles[t + 9] = v + 4;
                Triangles[t + 10] = v + 2;
                Triangles[t + 11] = v + 3;
            }

            public void Fill(Mesh mesh)
            {
                mesh.Clear();
                mesh.vertices = Vertices;
                mesh.normals = Normals;
                mesh.tangents = Tangents;
                mesh.uv = Uv;
                mesh.uv2 = Uv2;
                mesh.uv3 = Uv3;
                mesh.colors32 = Colors;
                mesh.triangles = Triangles;
            }
        }

        // ---------------------------------------------------------------- the numbers

        public static string Status(int frames)
        {
            int lamps = 0, lit = 0, kinds = 0;
            foreach (Kind kind in Kinds.Values)
            {
                if (!kind.Lamp || kind.Count == 0)
                    continue;
                kinds++;
                lamps += kind.Count;
                if (kind.Lights.Length + kind.Others.Length > 0)
                    lit += kind.Count;
            }

            string text = lamps + " (" + lit + " with a light) of " + kinds + " kinds";
            if (frames > 0)
            {
                double n = frames;
                text += ", a frame: " + (_posts / n).ToString("F0") + " posts, " + (_cells / n).ToString("F1") + " cells of light, " + (_single / n).ToString("F0") + " lights one by one";
            }

            _posts = _cells = _single = 0;
            return text;
        }
    }

    /// <summary>384 m of map (the game's own cell size) and the markings recorded in it: looked at whole, before each marking.</summary>
    internal sealed class ImtFarCell
    {
        public const float Size = 384f;

        public int X, Z;
        public readonly List<ImtFarFillers.Record> Members = new List<ImtFarFillers.Record>();
        public Bounds Bounds;
        public bool BoundsDirty = true;

        /// <summary>The last frame IMT drew one of the members.</summary>
        public int Ran = -1;

        public int LampRecords;
        public bool LightsDirty, Loose;
        public float NextBuild, Off;
        public Mesh Lights;
        public Vector3 Origin;
        public Bounds LightBounds;

        public void Measure()
        {
            BoundsDirty = false;
            bool any = false;
            Bounds = new Bounds();
            foreach (ImtFarFillers.Record r in Members)
                ImtFarFillers.Grow(ref Bounds, ref any, r.Bounds);
        }

        public void DropLights()
        {
            if (Lights != null)
                UnityEngine.Object.Destroy(Lights);
            Lights = null;
        }
    }
}
