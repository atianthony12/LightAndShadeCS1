using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using ColossalFramework;
using HarmonyLib;
using UnityEngine;

namespace RealLight.Performance
{
    /// <summary>
    /// Draws the near props 16 to a call instead of one by one, with the game's own shader: the
    /// MULTI_INSTANCE variant the game already uses for its far LOD batches (PropInstance.RenderLod),
    /// fed a full-detail mesh of 16 copies made from the prop's own mesh and a copy of its own
    /// material. It also counts every near prop draw, batching on or off, and why a prop could not
    /// batch (PropStats).
    /// </summary>
    /// <remarks>
    /// The hook: a transpiler on the PropInstance.RenderInstance overloads that draw (their IL,
    /// 2026-10-17: the Quaternion and Matrix4x4 ones draw m_mesh near and m_lodMesh when the prop
    /// has no combined LOD material; the two height-map ones draw m_mesh) swaps each
    /// Graphics.DrawMesh call for <see cref="DrawMesh"/>, passing the prop, its colour and its
    /// objectIndex as well. Everything before the call runs as the game wrote it, other mods'
    /// prefixes included (LightSwitch, WarningLight, RealFlag, BellRinger).
    ///
    /// The shader (Custom/Props/Prop/Default, disassembled 2026-10-17): its multi-instance vertex
    /// programs read the copy number from vertex alpha x 16, place the copy by _PropLocation[i]
    /// (xyz, w = yaw) and _PropObjectIndex[i].w (uniform scale), take _PropColor[i] and
    /// _PropObjectIndex[i].xyz where the single programs take _Color and _ObjectIndex, map uv by
    /// _MainTex_ST as the single ones do, then apply unity_ObjectToWorld. So a batch is drawn with
    /// a translation to its anchor and the copies' positions relative to it: the batch mesh's
    /// bounds are fixed (BatchRadius around the anchor) and are never changed per draw.
    ///
    /// Batched only: that shader, no roll, no billboard, no height map, upright with an even scale
    /// (the matrix), a kind drawn 2+ times last frame, a readable mesh of at most 16,250 vertices.
    ///
    /// Decals (Custom/Props/Decal/Blend) are batched as the game batches every decal in vanilla:
    /// through its own 4/8/16-copy meshes (PropInfo.InitMeshDataDecal), world positions, an identity
    /// matrix and the meshes' bounds set before each draw (PropInstance.RenderLod's way). Only the
    /// material is ours, a copy of m_material taken when first batched, so Visibility Control's
    /// _FadeDistanceFactor comes along. Visibility Control sets a decal's lod distance to its max
    /// distance, which sends every decal down the one-by-one path (its PropInfo postfix).
    ///
    /// Only decals at scale 1 are batched (2026-12-09: resized decals vanished with batching on).
    /// The decal shader's multi-instance vertex program (88) grows each copy's box by
    /// _PropObjectIndex[i].w, but its pixel program (121) gets only the copy's centre and angle and
    /// clips the depth's position at _DecalSize / 2: the scale never reaches it, so a resized decal
    /// is cut at its unscaled size (a smaller one shows only its texture's centre, often nothing).
    /// The single program (44) projects through unity_WorldToObject, which carries the scale. So a
    /// decal at another scale (Prop Control's resize) is drawn one by one, as the game draws it
    /// (PropWay.ScaledDecal).
    ///
    /// Batches are flushed when full, when the next prop of the kind lies beyond BatchRadius, and
    /// at the render loop's end (RenderProbe's postfix); a batch of one is drawn as the game would.
    /// Main thread only.
    /// </remarks>
    public static class PropBatcher
    {
        private const string BatchShader = "Custom/Props/Prop/Default";
        private const string DecalShader = "Custom/Props/Decal/Blend";
        private const int MaxVertices = 65000;
        private const int MaxCopies = 16;

        /// <summary>How far a batch's props may lie from its first one, on each axis (metres).</summary>
        private const float BatchRadius = 64f;

        private const double BuildMsPerFrame = 3.0;
        private const float UnusedSeconds = 60f;
        private const float SweepEverySeconds = 10f;
        private const int FailuresLogged = 10;

        private static readonly double MsPerTick = 1000.0 / Stopwatch.Frequency;

        private sealed class Kind
        {
            public PropInfo Info;

            // What the facts below were read from: a change (another mod, a reload) reads them again.
            public Mesh SourceMesh;
            public Material SourceMaterial;

            /// <summary>The material's shader the batch copy was made with, checked once a frame (ShaderFrame).</summary>
            public Shader SourceShader;
            public int ShaderFrame = -1;

            public string Name, Shader;
            public PropWay StaticWay;
            public int Vertices, Indices, Tier;
            public float GameLod, ScaleLimit, Radius;

            /// <summary>A decal drawn through the game's own 16-copy decal meshes, as PropInstance.RenderLod draws it.</summary>
            public bool Decal;

            // The batch: built on first use (a decal's is only its material).
            public bool Ready;
            public Mesh Combined;
            public Material Clone;
            public long Bytes;
            public int LastUsedFrame;
            public float LastUsedTime;

            public Vector4[] Locations, ObjectIndices, Colors;
            public int Count, Layer;
            public Vector3 Anchor, Min, Max;
            public float MaxScale;
            public Matrix4x4 FirstMatrix;
            public Color FirstColor;
            public Vector4 FirstObjectIndex;
            public bool Pending;

            // Props that could batch, this frame and the last.
            public int Stamp, FrameCould, LastCould, LastStamp;

            // The window's counts.
            public int WinNear, WinBatched, WinTilted, WinLod, WinOther, WinScaled, WinVc, WinInstanced;

            /// <summary>PropInstancer can draw it: the game's prop shader, no roll, billboard, height or water map (any mesh, readable or not).</summary>
            public bool Instanceable;
        }

        private sealed class ByReference : IEqualityComparer<PropInfo>
        {
            public bool Equals(PropInfo a, PropInfo b)
            {
                return ReferenceEquals(a, b);
            }

            public int GetHashCode(PropInfo info)
            {
                return RuntimeHelpers.GetHashCode(info);
            }
        }

        private static readonly Dictionary<PropInfo, Kind> Kinds = new Dictionary<PropInfo, Kind>(new ByReference());
        private static readonly List<Kind> KindList = new List<Kind>();
        private static readonly List<Kind> Built = new List<Kind>();
        private static readonly List<Kind> PendingList = new List<Kind>();
        private static readonly List<Kind> Touched = new List<Kind>();
        private static PropInfo _lastInfo;
        private static Kind _lastKind;

        private static MaterialPropertyBlock _block;
        private static int _idColor, _idObjectIndex, _idLocation, _idPropObjectIndex, _idPropColor;

        /// <summary>The draw calls the transpiler swapped (logged; 0 = nothing is batched or counted).</summary>
        public static int Replaced;

        private static readonly Dictionary<string, int> SwapsByMethod = new Dictionary<string, int>();

        /// <summary>A city is loaded in a game (ModController): nothing is batched or counted in the editors.</summary>
        public static bool Allowed;

        private static bool _enabled;
        private static bool _failed;
        private static bool _counting;
        private static int _frame;
        private static float _now, _nextSweep;
        private static long _buildTicks;
        private static long _meshBytes;
        private static int _buildFailures;

        /// <summary>The camera of the EndRendering running now (RenderProbe.End): the distance test for Visibility Control's share.</summary>
        internal static RenderManager.CameraInfo CameraInfo;

        // The window's sums (TakeWindow).
        private static int _winFrames;
        private static long _winNear, _winBatchDraws, _winSingles, _winVc, _winIdealBatched, _winCould, _winGameDefault, _winBuildTicks;
        private static readonly long[] WinWay = new long[PropStats.WayCount];
        private static readonly long[] WinDrawer = new long[PropStats.DrawerCount];

        public static bool Enabled
        {
            get { return _enabled; }
        }

        /// <summary>Batching on or off, live (the panel's button, the key). Logs the last window's numbers first: the A/B.</summary>
        public static void SetEnabled(bool on, string why)
        {
            if (on == _enabled)
                return;

            Snapshot last = FrameRecorder.Latest;
            if (last != null && last.Props != null)
                Log.Msg("batcher: before switching " + (on ? "ON" : "OFF") + ", " + Snapshot.F(last.Fps, 1) + " fps, " + Snapshot.F(last.FrameMs, 1) +
                        " ms a frame (render code " + Snapshot.F(last.RenderMs, 1) + "), " + last.Props.Describe(30));

            _enabled = on;
            if (on && _failed)
            {
                _failed = false;
                Log.Msg("batcher: switched on again after an error");
            }

            Log.Msg("batcher: " + (on ? "ON" : "OFF") + " (" + why + ")");
            PerfSettings.Values.BatchProps = on;
            PerfSettings.Save();
        }

        /// <summary>Restores the saved switch without logging an A/B (settings load).</summary>
        public static void Restore(bool on)
        {
            _enabled = on;
        }

        // ---------------------------------------------------------------- Harmony

        /// <summary>The overloads to patch: the static RenderInstance ones that draw (they take a Quaternion, a Matrix4x4 or a Texture).</summary>
        public static List<MethodInfo> Targets()
        {
            var list = new List<MethodInfo>();
            foreach (MethodInfo m in typeof(PropInstance).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (m.Name != "RenderInstance")
                    continue;

                bool draws = false;
                foreach (ParameterInfo p in m.GetParameters())
                {
                    if (p.ParameterType == typeof(Quaternion) || p.ParameterType == typeof(Matrix4x4) || p.ParameterType == typeof(Texture))
                        draws = true;
                }

                if (draws)
                    list.Add(m);
            }

            return list;
        }

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var list = new List<CodeInstruction>(instructions);
            MethodInfo drawMesh = typeof(Graphics).GetMethod("DrawMesh", new[]
            {
                typeof(Mesh), typeof(Matrix4x4), typeof(Material), typeof(int), typeof(Camera), typeof(int), typeof(MaterialPropertyBlock),
            });
            MethodInfo wrapper = typeof(PropBatcher).GetMethod("DrawMesh", BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);

            int info = -1, color = -1, objectIndex = -1;
            ParameterInfo[] parameters = original.GetParameters();
            for (int i = 0; i < parameters.Length; i++)
            {
                if (parameters[i].ParameterType == typeof(PropInfo))
                    info = i;
                else if (parameters[i].ParameterType == typeof(Color) && parameters[i].Name == "color")
                    color = i;
                else if (parameters[i].ParameterType == typeof(Vector4) && parameters[i].Name == "objectIndex")
                    objectIndex = i;
            }

            string name = Describe(original);
            if (drawMesh == null || wrapper == null || info < 0 || color < 0 || objectIndex < 0 || !original.IsStatic)
            {
                Say("batcher: " + name + " left as it is (" + (drawMesh != null) + (wrapper != null) + " info " + info + ", color " + color +
                    ", objectIndex " + objectIndex + ")");
                return list;
            }

            int swapped = 0;
            for (int i = 0; i < list.Count; i++)
            {
                CodeInstruction call = list[i];
                if (call.opcode != OpCodes.Call && call.opcode != OpCodes.Callvirt)
                    continue;

                var m = call.operand as MethodInfo;
                if (m == null || m.MetadataToken != drawMesh.MetadataToken || m.Module != drawMesh.Module)
                    continue;

                // The prop, its colour and its objectIndex, after the call's own seven arguments.
                // objectIndex is a by-value argument the method writes its light state into
                // (ldarga + stfld z), so loading it here gives what the game hands the shader.
                var loads = new[] { LoadArg(info), LoadArg(color), LoadArg(objectIndex) };

                // A branch to the call (there is none in the IL read) would skip the loads: its labels move to them.
                loads[0].labels.AddRange(call.labels);
                call.labels.Clear();
                loads[0].blocks.AddRange(call.blocks);
                call.blocks.Clear();

                call.opcode = OpCodes.Call;
                call.operand = wrapper;
                list.InsertRange(i, loads);
                i += loads.Length;
                swapped++;
            }

            // Harmony runs every transpiler again whenever any mod patches the method: by method, not summed.
            SwapsByMethod[name] = swapped;
            Replaced = 0;
            foreach (int count in SwapsByMethod.Values)
                Replaced += count;
            Say("batcher: " + name + ": " + swapped + " DrawMesh call(s) swapped (" + Replaced + " in all)");
            return list;
        }

        /// <summary>The transpiler's log line: one that cannot fail the patch (outside Unity, Debug.Log throws; tools\test-performance-probe.ps1 patches for real).</summary>
        private static void Say(string message)
        {
            try
            {
                Log.Msg(message);
            }
            catch (Exception)
            {
            }
        }

        private static CodeInstruction LoadArg(int index)
        {
            switch (index)
            {
                case 0: return new CodeInstruction(OpCodes.Ldarg_0);
                case 1: return new CodeInstruction(OpCodes.Ldarg_1);
                case 2: return new CodeInstruction(OpCodes.Ldarg_2);
                case 3: return new CodeInstruction(OpCodes.Ldarg_3);
            }

            return new CodeInstruction(OpCodes.Ldarg_S, (byte)index);
        }

        private static string Describe(MethodBase method)
        {
            var sb = new System.Text.StringBuilder(method.Name).Append('(');
            ParameterInfo[] parameters = method.GetParameters();
            for (int i = 0; i < parameters.Length; i++)
                sb.Append(i > 0 ? ", " : "").Append(parameters[i].ParameterType.Name);
            return sb.Append(')').ToString();
        }

        // ---------------------------------------------------------------- the render loop (RenderProbe)

        internal static void BeginLoop()
        {
            // Left over from a frame whose loop threw before its end.
            if (PendingList.Count > 0)
                FlushAll();

            PropInstancer.BeginLoop();
            _counting = Allowed && Replaced > 0 && !_failed && (_enabled || PropInstancer.Active || PerfSettings.PanelOpen);
            _buildTicks = 0;
            CameraInfo = null;
        }

        internal static void EndLoop()
        {
            PropInstancer.EndLoop();
            if (!_counting)
                return;

            _counting = false;
            try
            {
                _now = Time.realtimeSinceStartup;
                FlushAll();

                for (int i = 0; i < Touched.Count; i++)
                {
                    Kind k = Touched[i];
                    _winIdealBatched += PropStats.BatchDrawsFor(k.FrameCould, k.Tier);
                    _winCould += k.FrameCould;
                    k.LastCould = k.FrameCould;
                    k.LastStamp = _frame;
                }

                Touched.Clear();
                _winFrames++;
                _winBuildTicks += _buildTicks;
                _winGameDefault += Singleton<PropManager>.instance.m_drawCallData.m_defaultCalls;
                _frame++;

                if (_now >= _nextSweep)
                {
                    _nextSweep = _now + SweepEverySeconds;
                    Sweep();
                }
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        // ---------------------------------------------------------------- the wrapper

        /// <summary>Graphics.DrawMesh's place in PropInstance.RenderInstance: the same arguments, then the prop, its colour and its objectIndex.</summary>
        public static void DrawMesh(Mesh mesh, Matrix4x4 matrix, Material material, int layer, Camera camera, int submeshIndex,
                                    MaterialPropertyBlock properties, PropInfo info, Color color, Vector4 objectIndex)
        {
            if (_counting)
            {
                try
                {
                    if (Take(mesh, ref matrix, material, layer, camera, submeshIndex, info, color, objectIndex))
                        return;
                }
                catch (Exception e)
                {
                    Fail(e);
                }
            }

            if (ShadowBudget.Enabled)
            {
                float scale = Mathf.Sqrt(matrix.m00 * matrix.m00 + matrix.m10 * matrix.m10 + matrix.m20 * matrix.m20);
                bool casts = ShadowBudget.PropCasts(SizeOf(info, scale), new Vector3(matrix.m03, matrix.m13, matrix.m23));
                Graphics.DrawMesh(mesh, matrix, material, layer, camera, submeshIndex, properties, casts, true);
                return;
            }

            Graphics.DrawMesh(mesh, matrix, material, layer, camera, submeshIndex, properties);
        }

        /// <summary>How big a prop is across, at this scale: its generated size (the game's own measure), else its mesh's bounds.</summary>
        private static float SizeOf(PropInfo info, float scale)
        {
            if (info == null)
                return float.MaxValue;
            if (info.m_generatedInfo != null)
            {
                Vector3 s = info.m_generatedInfo.m_size;
                return Mathf.Max(s.x, Mathf.Max(s.y, s.z)) * scale;
            }

            return info.m_mesh != null ? info.m_mesh.bounds.size.magnitude * scale : float.MaxValue;
        }

        /// <summary>Counts the draw and, when it can, adds it to its kind's batch. False: the caller draws it as the game would.</summary>
        private static bool Take(Mesh mesh, ref Matrix4x4 matrix, Material material, int layer, Camera camera, int submeshIndex,
                                 PropInfo info, Color color, Vector4 objectIndex)
        {
            if (info == null)
                return false;

            Kind k = KindOf(info);
            float angle = 0f, scale = 0f;
            PropWay way;

            // On the graphics card (PropInstancer): every near prop of the kind in one draw, any mesh.
            if (PropInstancer.Active && k.Instanceable && ReferenceEquals(mesh, k.SourceMesh) && camera == null && submeshIndex == 0 &&
                ReferenceEquals(material, k.SourceMaterial) && Upright(ref matrix, out angle, out scale) && scale <= k.ScaleLimit)
            {
                var at = new Vector3(matrix.m03, matrix.m13, matrix.m23);
                bool casts = !ShadowBudget.Enabled || ShadowBudget.PropCasts(SizeOf(info, scale), at);
                if (PropInstancer.Add(info, mesh, material, layer, at, angle, scale, color, objectIndex, casts))
                {
                    _winNear++;
                    k.WinNear++;
                    k.WinInstanced++;
                    WinDrawer[(int)DrawerNow()]++;
                    WinWay[(int)PropWay.Instanced]++;
                    if (CameraInfo != null && !CameraInfo.CheckRenderDistance(at, k.GameLod))
                    {
                        _winVc++;
                        k.WinVc++;
                    }

                    return true;
                }
            }
            if (!ReferenceEquals(mesh, k.SourceMesh))
                way = ReferenceEquals(mesh, info.m_lodMesh) ? PropWay.LodMesh : PropWay.Other;
            else if (k.StaticWay != PropWay.Batchable)
                way = k.StaticWay;
            else if (camera != null || submeshIndex != 0 || !ReferenceEquals(material, k.SourceMaterial))
                way = PropWay.Other;
            else if (!Upright(ref matrix, out angle, out scale))
                way = PropWay.Tilted;
            else if (scale > k.ScaleLimit && !k.Decal)
                way = PropWay.Other;
            else if (k.Decal && Math.Abs(scale - 1f) > 1e-4f)
                way = PropWay.ScaledDecal; // the batched decal program ignores the scale (remarks)
            else
                way = PropWay.Batchable;

            _winNear++;
            k.WinNear++;
            WinDrawer[(int)DrawerNow()]++;

            if (way != PropWay.LodMesh && CameraInfo != null &&
                !CameraInfo.CheckRenderDistance(new Vector3(matrix.m03, matrix.m13, matrix.m23), k.GameLod))
            {
                _winVc++;
                k.WinVc++;
            }

            if (way != PropWay.Batchable)
            {
                WinWay[(int)way]++;
                if (way == PropWay.Tilted)
                    k.WinTilted++;
                else if (way == PropWay.LodMesh)
                    k.WinLod++;
                else if (way == PropWay.Other)
                    k.WinOther++;
                else if (way == PropWay.ScaledDecal)
                    k.WinScaled++;
                return false;
            }

            if (k.Stamp != _frame)
            {
                k.Stamp = _frame;
                k.FrameCould = 0;
                Touched.Add(k);
            }

            k.FrameCould++;

            if (!_enabled)
            {
                WinWay[(int)PropWay.Batchable]++;
                return false;
            }

            if ((k.LastStamp == _frame - 1 ? k.LastCould : 0) < 2)
            {
                WinWay[(int)PropWay.Rare]++;
                return false;
            }

            if (!k.Ready && !Build(k))
            {
                WinWay[k.StaticWay == PropWay.Batchable ? (int)PropWay.Waiting : (int)k.StaticWay]++;
                return false;
            }

            Add(k, ref matrix, layer, color, objectIndex, angle, scale);
            WinWay[(int)PropWay.Batched]++;
            k.WinBatched++;
            return true;
        }

        /// <summary>
        /// Upright with an even scale, as the shader's copies are placed: x' = cos a x - sin a z,
        /// z' = sin a x + cos a z (its vertex code), which is the game's
        /// Quaternion.AngleAxis(angle, Vector3.down). The angle is read back from the matrix, so
        /// whatever built it (another mod included) is what gets drawn.
        /// </summary>
        private static bool Upright(ref Matrix4x4 m, out float angle, out float scale)
        {
            angle = 0f;
            scale = m.m11;
            if (!(scale > 1e-4f))
                return false;

            float tolerance = scale * 1e-3f;
            if (Math.Abs(m.m01) > tolerance || Math.Abs(m.m21) > tolerance || Math.Abs(m.m10) > tolerance || Math.Abs(m.m12) > tolerance)
                return false;
            if (Math.Abs(m.m22 - m.m00) > tolerance || Math.Abs(m.m02 + m.m20) > tolerance)
                return false;
            if (Math.Abs(m.m00 * m.m00 + m.m20 * m.m20 - scale * scale) > scale * tolerance * 4f)
                return false;
            if (m.m30 != 0f || m.m31 != 0f || m.m32 != 0f || m.m33 != 1f)
                return false;

            angle = Mathf.Atan2(m.m20, m.m00);
            return true;
        }

        private static PropDrawer DrawerNow()
        {
            switch (RenderProbe.Drawing)
            {
                case Category.Buildings: return PropDrawer.Buildings;
                case Category.Networks: return PropDrawer.Networks;
                case Category.Props: return PropDrawer.FreeProps;
            }

            return PropDrawer.Other;
        }

        // ---------------------------------------------------------------- batches

        private static void Add(Kind k, ref Matrix4x4 matrix, int layer, Color color, Vector4 objectIndex, float angle, float scale)
        {
            var position = new Vector3(matrix.m03, matrix.m13, matrix.m23);
            if (k.Count > 0 && (layer != k.Layer || Math.Abs(position.x - k.Anchor.x) > BatchRadius ||
                                Math.Abs(position.y - k.Anchor.y) > BatchRadius || Math.Abs(position.z - k.Anchor.z) > BatchRadius))
                Flush(k);

            if (k.Count == 0)
            {
                k.Anchor = position;
                k.Min = k.Max = position;
                k.MaxScale = scale;
                k.Layer = layer;
                k.FirstMatrix = matrix;
                k.FirstColor = color;
                k.FirstObjectIndex = objectIndex;
                if (!k.Pending)
                {
                    k.Pending = true;
                    PendingList.Add(k);
                }
            }

            int i = k.Count++;
            if (k.Decal)
            {
                // World positions and an identity matrix, as PropInstance.RenderLod hands them to the decal shader.
                k.Locations[i] = new Vector4(position.x, position.y, position.z, angle);
                k.Min = Vector3.Min(k.Min, position);
                k.Max = Vector3.Max(k.Max, position);
                k.MaxScale = Math.Max(k.MaxScale, scale);
            }
            else
            {
                k.Locations[i] = new Vector4(position.x - k.Anchor.x, position.y - k.Anchor.y, position.z - k.Anchor.z, angle);
                k.MaxScale = Math.Max(k.MaxScale, scale);
            }

            k.ObjectIndices[i] = new Vector4(objectIndex.x, objectIndex.y, objectIndex.z, scale);
            k.Colors[i] = color.linear;

            if (k.Count == k.Tier)
                Flush(k);
        }

        private static void Flush(Kind k)
        {
            int n = k.Count;
            if (n == 0)
                return;

            k.Count = 0;
            k.LastUsedFrame = _frame;
            k.LastUsedTime = _now;

            if (n == 1)
            {
                // As the game draws it: the one-by-one call with _Color and _ObjectIndex.
                _block.Clear();
                _block.SetColor(_idColor, k.FirstColor);
                _block.SetVector(_idObjectIndex, k.FirstObjectIndex);
                bool singleCasts = !ShadowBudget.Enabled || k.Decal ||
                                   ShadowBudget.PropCasts(SizeOf(k.Info, k.MaxScale), new Vector3(k.FirstMatrix.m03, k.FirstMatrix.m13, k.FirstMatrix.m23));
                Graphics.DrawMesh(k.SourceMesh, k.FirstMatrix, k.SourceMaterial, k.Layer, null, 0, _block, singleCasts, true);
                _winSingles++;
                return;
            }

            // A decal: the game's own combined mesh that holds n, as RenderLod picks it (1, 4, 8, 16 copies).
            Mesh mesh = k.Combined;
            int copies = k.Tier;
            if (k.Decal)
            {
                PropInfo info = k.Info;
                mesh = n <= 4 ? info.m_lodMeshCombined4 : n <= 8 ? info.m_lodMeshCombined8 : info.m_lodMeshCombined16;
                copies = n <= 4 ? 4 : n <= 8 ? 8 : 16;
            }

            // The copies left empty collapse to a point (scale 0): nothing is rasterised.
            for (int i = n; i < copies; i++)
            {
                k.Locations[i] = k.Locations[0];
                k.ObjectIndices[i] = Vector4.zero;
                k.Colors[i] = Vector4.zero;
            }

            _block.Clear();
            _block.SetVectorArray(_idLocation, k.Locations);
            _block.SetVectorArray(_idPropObjectIndex, k.ObjectIndices);
            _block.SetVectorArray(_idPropColor, k.Colors);

            if (k.Decal)
            {
                // The game sets these meshes' bounds right before each of its own draws too (RenderLod).
                float pad = k.Radius * k.MaxScale + 1f;
                var bounds = new Bounds();
                bounds.SetMinMax(k.Min - new Vector3(pad, pad, pad), k.Max + new Vector3(pad, pad, pad));
                mesh.bounds = bounds;
                Graphics.DrawMesh(mesh, Matrix4x4.identity, k.Clone, k.Layer, null, 0, _block);
            }
            else
            {
                Matrix4x4 at = Matrix4x4.identity;
                at.m03 = k.Anchor.x;
                at.m13 = k.Anchor.y;
                at.m23 = k.Anchor.z;
                // The batch's props lie within BatchRadius of its anchor: judged by the anchor and the biggest of them.
                bool casts = !ShadowBudget.Enabled || ShadowBudget.PropCasts(SizeOf(k.Info, k.MaxScale), k.Anchor);
                Graphics.DrawMesh(mesh, at, k.Clone, k.Layer, null, 0, _block, casts, true);
            }

            _winBatchDraws++;
        }

        private static void FlushAll()
        {
            for (int i = 0; i < PendingList.Count; i++)
            {
                Kind k = PendingList[i];
                k.Pending = false;
                Flush(k);
            }

            PendingList.Clear();
        }

        // ---------------------------------------------------------------- kinds

        private static Kind KindOf(PropInfo info)
        {
            Kind k;
            if (ReferenceEquals(info, _lastInfo))
            {
                k = _lastKind;
            }
            else if (!Kinds.TryGetValue(info, out k))
            {
                k = new Kind { Info = info, Stamp = -1, LastStamp = -2 };
                Kinds[info] = k;
                KindList.Add(k);
                Read(k);
            }

            if (!ReferenceEquals(k.SourceMesh, info.m_mesh) || !ReferenceEquals(k.SourceMaterial, info.m_material))
            {
                Release(k);
                Read(k);
            }
            else if (k.ShaderFrame != _frame && k.Ready)
            {
                // The same material with another shader since the copy was made (2026-12-01): Light and Shade's
                // ported materials swap the shader and give it back in info views, on snow and by their row
                // (PortedMaterials keeps the material object). The batch copy follows, or batched props would
                // keep the port in an info view (no info-view colours) and lose their snow. The mesh is kept.
                k.ShaderFrame = _frame;
                Material source = k.SourceMaterial;
                if (source != null && !ReferenceEquals(source.shader, k.SourceShader))
                {
                    if (k.Count > 0)
                        Flush(k);
                    if (k.Clone != null)
                        UnityEngine.Object.Destroy(k.Clone);
                    k.Clone = MultiMaterial(k);
                }
            }

            _lastInfo = info;
            _lastKind = k;
            return k;
        }

        /// <summary>The kind's fixed facts: what decides whether it can batch, and its batch's size.</summary>
        private static void Read(Kind k)
        {
            PropInfo info = k.Info;
            k.SourceMesh = info.m_mesh;
            k.SourceMaterial = info.m_material;

            // One odd asset must not stop the batcher (Take's catch would): it stays one by one.
            try
            {
                ReadFacts(k);
            }
            catch (Exception e)
            {
                k.StaticWay = PropWay.Other;
                if (_buildFailures++ < FailuresLogged)
                    Log.Warn("batcher: " + (k.Name ?? "a prop") + " could not be read (" + e.GetType().Name + ": " + e.Message + "); it is drawn one by one");
            }
        }

        private static void ReadFacts(Kind k)
        {
            PropInfo info = k.Info;
            Mesh mesh = k.SourceMesh;
            Material material = k.SourceMaterial;

            string name = info.name ?? "?";
            k.Name = name.EndsWith("_Data") ? name.Substring(0, name.Length - 5) : name;
            Shader shader = material != null ? material.shader : null;
            k.Shader = shader != null ? shader.name : "none";
            k.Vertices = mesh != null ? mesh.vertexCount : 0;
            k.Indices = mesh != null && mesh.subMeshCount > 0 ? (int)mesh.GetIndexCount(0) : 0;
            k.Tier = k.Vertices * 16 <= MaxVertices ? 16 : k.Vertices * 8 <= MaxVertices ? 8 : k.Vertices * 4 <= MaxVertices ? 4 : 0;
            k.GameLod = GameLodDistance(info);
            k.ScaleLimit = Mathf.Max(1f, info.m_maxScale) * 2f;
            k.Radius = 0f;
            if (mesh != null)
            {
                Bounds b = mesh.bounds;
                k.Radius = b.center.magnitude + b.extents.magnitude;
            }

            // A decal: the game made its 4/8/16-copy meshes from m_mesh at load (PropInfo.InitMeshDataDecal;
            // an empty one means that threw). Vanilla draws every decal through them; Visibility Control's
            // decal distance (lod = max = fade x 1.1) sends them all down the one-by-one path instead.
            k.Decal = info.m_isDecal && k.Shader == DecalShader && k.Vertices > 0 &&
                      Holds(info.m_lodMeshCombined4, k.Vertices * 4) && Holds(info.m_lodMeshCombined8, k.Vertices * 8) &&
                      Holds(info.m_lodMeshCombined16, k.Vertices * 16);
            if (k.Decal)
                k.Tier = 16;

            k.Instanceable = mesh != null && material != null && k.Shader == BatchShader && !info.m_isDecal && info.m_rollLocation == null &&
                             !info.m_eventBillboard && !info.m_requireHeightMap && !info.m_requireWaterMap && mesh.subMeshCount > 0;

            if (mesh == null || material == null)
                k.StaticWay = PropWay.Other;
            else if (k.Shader != BatchShader && !k.Decal)
                k.StaticWay = PropWay.Shader;
            else if (info.m_rollLocation != null)
                k.StaticWay = PropWay.Rolling;
            else if (info.m_eventBillboard)
                k.StaticWay = PropWay.Billboard;
            else if (info.m_requireHeightMap || info.m_requireWaterMap)
                k.StaticWay = PropWay.HeightMap;
            else if (k.Tier == 0)
                k.StaticWay = PropWay.TooManyVertices;
            else if (!k.Decal && !mesh.isReadable)
                k.StaticWay = PropWay.MeshData;
            else
                k.StaticWay = PropWay.Batchable;
        }

        private static bool Holds(Mesh mesh, int vertices)
        {
            return mesh != null && mesh.vertexCount == vertices;
        }

        /// <summary>PropInfo.RefreshLevelOfDetail's full-detail distance (its IL), before any mod's postfix and the effects.</summary>
        private static float GameLodDistance(PropInfo info)
        {
            if (info.m_isDecal || info.m_isMarker)
                return 0f;

            float area = info.m_generatedInfo != null ? info.m_generatedInfo.m_triangleArea : 0f;
            float max = area == 0f ? 1000f : Mathf.Min(1000f, Mathf.Sqrt(area) * RenderManager.LevelOfDetailFactor * 100f + 100f);
            return info.m_lodMesh != null ? max * 0.25f : max;
        }

        /// <summary>The kind's batch mesh and material, within this frame's build time and the memory budget. False: draw it one by one for now.</summary>
        private static bool Build(Kind k)
        {
            if (_buildTicks * MsPerTick >= BuildMsPerFrame)
                return false;

            // A decal draws the game's own meshes: nothing to build or hold but its material.
            long bytes = k.Decal ? 0 : k.Tier * (k.Vertices * 52L + k.Indices * 2L);
            long budget = Math.Max(16, PerfSettings.Values.BatchMemoryMB) * 1024L * 1024L;
            if (_meshBytes + bytes > budget && !Evict(_meshBytes + bytes - budget))
                return false;

            long start = Stopwatch.GetTimestamp();
            try
            {
                if (_block == null)
                {
                    _block = new MaterialPropertyBlock();
                    _idColor = Shader.PropertyToID("_Color");
                    _idObjectIndex = Shader.PropertyToID("_ObjectIndex");
                    _idLocation = Shader.PropertyToID("_PropLocation");
                    _idPropObjectIndex = Shader.PropertyToID("_PropObjectIndex");
                    _idPropColor = Shader.PropertyToID("_PropColor");
                }

                if (!k.Decal)
                    k.Combined = CombinedMesh(k);
                k.Clone = MultiMaterial(k);
                k.Ready = true;
                if (k.Locations == null)
                {
                    k.Locations = new Vector4[MaxCopies];
                    k.ObjectIndices = new Vector4[MaxCopies];
                    k.Colors = new Vector4[MaxCopies];
                }

                k.Bytes = bytes;
                _meshBytes += bytes;
                k.LastUsedFrame = _frame;
                k.LastUsedTime = Time.realtimeSinceStartup;
                Built.Add(k);
                return true;
            }
            catch (Exception e)
            {
                Release(k);
                k.StaticWay = PropWay.MeshData;
                if (_buildFailures++ < FailuresLogged)
                    Log.Warn("batcher: no batch for " + k.Name + " (" + k.Vertices + " vertices): " + e.GetType().Name + ": " + e.Message);
                return false;
            }
            finally
            {
                _buildTicks += Stopwatch.GetTimestamp() - start;
            }
        }

        /// <summary>
        /// Tier copies of the prop's own full-detail mesh (submesh 0, which is what the game draws),
        /// laid out as the game's m_lodMeshCombined16 (PropInfo.InitMeshData): vertex RGB kept (white
        /// when the mesh has none), alpha = copy x 16, uv unchanged.
        /// </summary>
        private static Mesh CombinedMesh(Kind k)
        {
            Mesh source = k.SourceMesh;
            Vector3[] vertices = source.vertices;
            Vector3[] normals = source.normals;
            Vector4[] tangents = source.tangents;
            Vector2[] uv = source.uv;
            Color32[] colors = source.colors32;
            int[] triangles = source.GetTriangles(0);

            int v = vertices.Length;
            if (v == 0 || normals.Length != v || tangents.Length != v || uv.Length != v)
                throw new InvalidOperationException("the mesh lacks normals, tangents or uv (" + normals.Length + "/" + tangents.Length + "/" + uv.Length + ")");

            int copies = k.Tier;
            var cv = new Vector3[v * copies];
            var cn = new Vector3[v * copies];
            var ct = new Vector4[v * copies];
            var cu = new Vector2[v * copies];
            var cc = new Color32[v * copies];
            var ci = new int[triangles.Length * copies];
            bool hasColors = colors.Length == v;

            for (int c = 0; c < copies; c++)
            {
                int o = c * v;
                var alpha = (byte)(c * 16);
                for (int j = 0; j < v; j++)
                {
                    cv[o + j] = vertices[j];
                    cn[o + j] = normals[j];
                    ct[o + j] = tangents[j];
                    cu[o + j] = uv[j];
                    Color32 colour = hasColors ? colors[j] : new Color32(255, 255, 255, 255);
                    colour.a = alpha;
                    cc[o + j] = colour;
                }

                int t = c * triangles.Length;
                for (int j = 0; j < triangles.Length; j++)
                    ci[t + j] = triangles[j] + o;
            }

            var mesh = new Mesh { name = "RealLight batch " + k.Name };
            mesh.vertices = cv;
            mesh.normals = cn;
            mesh.tangents = ct;
            mesh.uv = cu;
            mesh.colors32 = cc;
            mesh.triangles = ci;

            // Fixed: the batch is drawn translated to its anchor, its props within BatchRadius of it.
            float extent = BatchRadius + k.Radius * k.ScaleLimit;
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(extent, extent, extent) * 2f);
            mesh.UploadMeshData(true);
            return mesh;
        }

        /// <summary>The prop's own material with the multi-instance variant on, as PropInfo.InitMeshData makes m_lodMaterialCombined (without the atlas).</summary>
        private static Material MultiMaterial(Kind k)
        {
            Material source = k.SourceMaterial;
            k.SourceShader = source.shader;
            k.ShaderFrame = _frame;
            var material = new Material(source) { name = "RealLight batch " + k.Name };
            foreach (string keyword in source.shaderKeywords)
                material.EnableKeyword(keyword);
            material.DisableKeyword("SINGLE_INSTANCE");
            material.EnableKeyword("MULTI_INSTANCE");
            return material;
        }

        /// <summary>Frees the kinds used longest ago (not this frame or the last) until <paramref name="need"/> bytes are free.</summary>
        private static bool Evict(long need)
        {
            long freed = 0;
            while (freed < need)
            {
                Kind oldest = null;
                for (int i = 0; i < Built.Count; i++)
                {
                    Kind k = Built[i];
                    if (k.LastUsedFrame < _frame - 1 && !k.Pending && (oldest == null || k.LastUsedFrame < oldest.LastUsedFrame))
                        oldest = k;
                }

                if (oldest == null)
                    return false;

                freed += oldest.Bytes;
                Release(oldest);
            }

            return true;
        }

        private static void Sweep()
        {
            for (int i = Built.Count - 1; i >= 0; i--)
            {
                Kind k = Built[i];
                if (!k.Pending && _now - k.LastUsedTime > UnusedSeconds)
                    Release(k);
            }
        }

        private static void Release(Kind k)
        {
            if (k.Count > 0 && k.Ready)
                Flush(k);
            k.Count = 0;
            k.Ready = false;

            // Ours only: a decal's meshes are the game's.
            if (k.Combined != null)
                UnityEngine.Object.Destroy(k.Combined);
            if (k.Clone != null)
                UnityEngine.Object.Destroy(k.Clone);
            k.Combined = null;
            k.Clone = null;
            _meshBytes -= k.Bytes;
            k.Bytes = 0;
            Built.Remove(k);
        }

        private static void Fail(Exception e)
        {
            if (_failed)
                return;

            _failed = true;
            _counting = false;
            Touched.Clear();
            Log.Error("batcher: an error; near props are drawn one by one again until batching is switched off and on.", e);
            try
            {
                FlushAll();
            }
            catch (Exception)
            {
                PendingList.Clear();
            }
        }

        /// <summary>The city has gone: every batch mesh and material with it.</summary>
        public static void Clear()
        {
            Allowed = false;
            _counting = false;
            for (int i = Built.Count - 1; i >= 0; i--)
                Release(Built[i]);
            Kinds.Clear();
            KindList.Clear();
            Built.Clear();
            PendingList.Clear();
            Touched.Clear();
            _lastInfo = null;
            _lastKind = null;
            _meshBytes = 0;
            _buildFailures = 0;
            CameraInfo = null;
            ResetWindow();
        }

        // ---------------------------------------------------------------- the window

        /// <summary>This window's numbers, a frame (FrameRecorder.Publish); null when nothing was counted.</summary>
        public static PropStats TakeWindow()
        {
            if (_winFrames == 0)
            {
                ResetWindow();
                return null;
            }

            double n = _winFrames;
            var s = new PropStats
            {
                BatchingOn = _enabled && !_failed,
                InstancingOn = PropInstancer.Active,
                InstancedDraws = PropInstancer.TakeWindowDraws() / n,
                Frames = _winFrames,
                Near = _winNear / n,
                BatchDraws = _winBatchDraws / n,
                SingleFlushes = _winSingles / n,
                IdealDraws = (_winNear - _winCould + _winIdealBatched) / n,
                VcFloor = _winVc / n,
                GameDefault = _winGameDefault / n,
                KindsSeen = KindList.Count,
                KindsBuilt = Built.Count,
                MeshMB = _meshBytes / (1024.0 * 1024.0),
                BudgetMB = PerfSettings.Values.BatchMemoryMB,
                BuildMs = _winBuildTicks * MsPerTick / n,
            };

            for (int i = 0; i < PropStats.WayCount; i++)
                s.ByWay[i] = WinWay[i] / n;
            for (int i = 0; i < PropStats.DrawerCount; i++)
                s.ByDrawer[i] = WinDrawer[i] / n;

            var seen = new List<Kind>();
            foreach (Kind k in KindList)
            {
                if (k.WinNear > 0)
                    seen.Add(k);
            }

            seen.Sort((a, b) => b.WinNear.CompareTo(a.WinNear));
            for (int i = 0; i < seen.Count && i < 30; i++)
            {
                Kind k = seen[i];
                s.Top.Add(new PropTypeStats
                {
                    Name = k.Name,
                    Shader = k.Shader,
                    Vertices = k.Vertices,
                    Tier = k.Tier,
                    Way = MainWay(k),
                    Near = k.WinNear / n,
                    Batched = k.WinBatched / n,
                    Instanced = k.WinInstanced / n,
                    VcFloor = k.WinVc / n,
                    LodDistance = k.Info != null ? k.Info.m_lodRenderDistance : 0,
                    GameLodDistance = k.GameLod,
                });
            }

            foreach (Kind k in seen)
                k.WinNear = k.WinBatched = k.WinTilted = k.WinLod = k.WinOther = k.WinScaled = k.WinVc = k.WinInstanced = 0;
            ResetWindow();
            return s;
        }

        private static PropWay MainWay(Kind k)
        {
            if (k.WinInstanced * 2 > k.WinNear)
                return PropWay.Instanced;
            if (k.StaticWay != PropWay.Batchable)
                return k.StaticWay;
            if (k.WinBatched * 2 > k.WinNear)
                return PropWay.Batched;
            if (k.WinTilted * 2 > k.WinNear)
                return PropWay.Tilted;
            if (k.WinLod * 2 > k.WinNear)
                return PropWay.LodMesh;
            if (k.WinOther * 2 > k.WinNear)
                return PropWay.Other;
            if (k.WinScaled * 2 > k.WinNear)
                return PropWay.ScaledDecal;
            return PropWay.Batchable;
        }

        private static void ResetWindow()
        {
            _winFrames = 0;
            _winNear = _winBatchDraws = _winSingles = _winVc = _winIdealBatched = _winCould = _winGameDefault = _winBuildTicks = 0;
            Array.Clear(WinWay, 0, WinWay.Length);
            Array.Clear(WinDrawer, 0, WinDrawer.Length);
        }
    }
}
