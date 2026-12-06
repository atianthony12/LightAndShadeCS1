using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using ColossalFramework;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Performance
{
    /// <summary>
    /// The game's NEAR TREES drawn with GPU instancing: every near tree of a kind in one
    /// Graphics.DrawMeshInstancedIndirect a frame, with the game's own mesh and TreeInstance.shader (a
    /// translation of the game's tree shader reading each tree from a StructuredBuffer). Step 1 of
    /// trees on the GPU (the author, 2026-10-31: "let's do both"): the game still decides each frame
    /// which trees are near; only Unity's per-draw cost goes. Ctrl+F9 / the panel's button switch it,
    /// each switch logging the last window (the A/B).
    /// </summary>
    /// <remarks>
    /// The game (IL 2026-10-31): the static TreeInstance.RenderInstance(cameraInfo, info, position,
    /// scale, brightness, objectIndex, disableRuined) draws a near tree with Graphics.DrawMesh(info.m_mesh,
    /// TRS(position, identity, scale), info.m_material, info.m_prefabDataLayer, null, 0, block {_Color =
    /// info.m_defaultColor x brightness with a = the wind at it, _ObjectIndex, _DisableRuined}). Our
    /// transpiler runs LAST (Priority.Last) and takes whichever call is there: the game's DrawMesh, or
    /// ForestPainter's TreeBatcher.DrawMesh (its transpiler puts it there with the tree's own arguments
    /// after DrawMesh's). When instancing is off, the call goes where it was going -- so OFF is what
    /// the player had before, ForestPainter's batching included.
    ///
    /// What other mods put into the call is kept: the colour and the wind come from the block as it
    /// was filled (ForestPainter's tints, Tree Control's sway factor), the turn about y from the matrix
    /// (Tree Control's random rotation; any other turn is left to the game). The block's colour is in
    /// whichever space MaterialPropertyBlock keeps it: decided from the first untinted trees (it must
    /// equal the kind's colour x brightness either as it is or made linear) and logged.
    ///
    /// The trees taken during the render loop (RenderManager.LateUpdate, between RenderProbe's prefix
    /// and postfix) are drawn at its end, one indirect draw per kind, each kind's trees uploaded to its
    /// own buffer once a frame (a buffer filled twice in a frame would hand both draws the second
    /// filling: the draws only happen when the cameras render). Main thread only.
    /// </remarks>
    public static class TreeInstancer
    {
        private const string GameTreeShader = "Custom/Trees/Default";

        /// <summary>Volumetric Weather's rebuild of it (its tree wind on): drawn with our RLP_VW_WIND variant.</summary>
        private const string VWTreeShader = "VolumetricClouds/TreesDefault";
        private const float UnusedSeconds = 60f;
        private const float ReportEverySeconds = 10f;
        private const int Votes = 32;

        private enum Way
        {
            Instanced, Shader, Other, Turned, Count,
        }

        private static readonly string[] WayNames = { "instanced", "another shader", "other mesh/material/camera", "turned other than about y" };

        private sealed class Kind
        {
            public TreeInfo Info;
            public Mesh Mesh;
            public Material Source;
            public Shader SourceShader;
            public bool VW, StaticWayKnown, Stale;
            public int CheckedFrame;
            public Way StaticWay;
            public string Name;
            public float Radius;

            /// <summary>Built (the parts' materials made): Parts[0].Material is not null.</summary>
            public Material Material
            {
                get { return Parts[0].Material; }
            }

            /// <summary>[0] the trees that cast shadows, [1] those that do not (ShadowBudget): one draw each.</summary>
            public readonly Part[] Parts = { new Part { Casts = true }, new Part { Casts = false } };
            public int Layer;
            public float LastUsed;
            public bool Listed;
        }

        private sealed class Part
        {
            public bool Casts;
            public Material Material;
            public ComputeBuffer Buffer, Args;
            public TreeInstanceData[] Data = new TreeInstanceData[64];
            public readonly uint[] ArgsData = new uint[5];
            public int Count;
            public Vector3 Min, Max;
            public float MaxScale;
        }

        private sealed class ByReference : IEqualityComparer<TreeInfo>
        {
            public bool Equals(TreeInfo a, TreeInfo b) { return ReferenceEquals(a, b); }
            public int GetHashCode(TreeInfo info) { return RuntimeHelpers.GetHashCode(info); }
        }

        /// <summary>ForestPainter's TreeBatcher.DrawMesh (or any wrapper of that shape another mod put in the call's place).</summary>
        public delegate void ForeignDraw(Mesh mesh, Matrix4x4 matrix, Material material, int layer, Camera camera, int submeshIndex, MaterialPropertyBlock properties,
                                         TreeInfo info, Vector3 position, float scale, float brightness, Vector4 objectIndex, bool disableRuined);

        private static readonly Dictionary<TreeInfo, Kind> Kinds = new Dictionary<TreeInfo, Kind>(new ByReference());
        private static readonly List<Kind> Used = new List<Kind>();
        private static TreeInfo _lastInfo;
        private static Kind _lastKind;

        private static Shader _shader;
        private static bool _shaderTried;
        private static int _idColor = -1, _idTrees;

        /// <summary>Set by the controller while a city is loaded.</summary>
        public static bool Allowed;

        private static bool _enabled, _active, _failed, _droppedLogged;
        private static ForeignDraw _foreign;
        private static string _foreignName;

        // The block's colour space: 0 not decided, 1 linear as it is, 2 to be made linear.
        private static int _colourSpace;
        private static int _votesLinear, _votesGamma;

        // Counted between reports.
        private static int _frames;
        private static long _near, _draws;
        private static readonly long[] Ways = new long[(int)Way.Count];
        private static float _nextReport;

        /// <summary>The calls the transpiler took over (expected 1).</summary>
        public static int Replaced;

        public static bool Enabled
        {
            get { return _enabled; }
        }

        /// <summary>What the transpiler found in the call's place: "Graphics.DrawMesh" or the other mod's wrapper.</summary>
        public static string Hooked
        {
            get { return _foreignName ?? (Replaced > 0 ? "Graphics.DrawMesh" : "nothing"); }
        }

        /// <summary>Restores the saved switch without logging an A/B (settings load).</summary>
        public static void Restore(bool on)
        {
            _enabled = on;

            // Already on when the city loads: the look check once the city has drawn a while.
            if (on)
                _compareAt = Time.realtimeSinceStartup + 20f;
        }

        /// <summary>On or off, live (the panel's button, the key). Logs the last window first: the A/B.</summary>
        public static void SetEnabled(bool on, string why)
        {
            if (on == _enabled)
                return;

            Report();
            Snapshot last = FrameRecorder.Latest;
            if (last != null)
                Log.Msg("trees: before switching " + (on ? "ON" : "OFF") + ", " + Describe(last));

            _enabled = on;
            if (on && _failed)
            {
                _failed = false;
                Log.Msg("trees: switched on again after an error");
            }

            Log.Msg("trees: instancing " + (on ? "ON" : "OFF") + " (" + why + "), the call taken over: " + Hooked);
            PerfSettings.Values.InstanceTrees = on;
            PerfSettings.Save();

            float now = Time.realtimeSinceStartup;
            if (on && now - _lastCompare > CompareEverySeconds)
                _compareAt = now + CompareDelaySeconds;
        }

        // ---------------------------------------------------------------- the look check (TreeCompare)

        private const float CompareDelaySeconds = 3f;
        private const float CompareEverySeconds = 60f;
        private static float _compareAt = -1f, _lastCompare = -1000f;

        /// <summary>
        /// True once, a few seconds after instancing was switched on (at most once a minute): time for
        /// TreeCompare over the kinds seen so far. InstancingTest asks every frame.
        /// </summary>
        public static bool TakeCompareRequest()
        {
            if (_compareAt < 0f || Time.realtimeSinceStartup < _compareAt)
                return false;
            _compareAt = -1f;
            _lastCompare = Time.realtimeSinceStartup;
            return true;
        }

        /// <summary>The kinds instancing has drawn this session (TreeCompare's list).</summary>
        public static List<TreeInfo> DrawnKinds()
        {
            var list = new List<TreeInfo>();
            foreach (Kind k in Kinds.Values)
            {
                if (k.StaticWay == Way.Instanced && k.Material != null && k.Info != null)
                    list.Add(k.Info);
            }

            return list;
        }

        public static Shader CompareShader
        {
            get { return GetShader(); }
        }

        /// <summary>A window's numbers that tell the A/B: the frame, the cameras, the trees' own time.</summary>
        public static string Describe(Snapshot s)
        {
            double camera = 0, trees = 0;
            foreach (CameraTime c in s.Cameras)
            {
                if (c.Name == "Main Camera")
                    camera = c.Ms;
            }

            foreach (SystemTime t in s.Systems)
            {
                if (t.Name == "Trees")
                    trees = t.Ms;
            }

            return Snapshot.F(s.Fps, 1) + " fps, " + Snapshot.F(s.FrameMs, 1) + " ms a frame (main camera " + Snapshot.F(camera, 1) + ", render code " +
                   Snapshot.F(s.RenderMs, 1) + ", trees' code " + Snapshot.F(trees, 2) + ", wait " + Snapshot.F(s.WaitMs, 1) + ", scripts " + Snapshot.F(s.ScriptsMs, 1) + ")";
        }

        // ---------------------------------------------------------------- Harmony

        /// <summary>The static 7-argument TreeInstance.RenderInstance, the one that draws.</summary>
        public static MethodInfo Target()
        {
            return typeof(TreeInstance).GetMethod("RenderInstance", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null,
                new[] { typeof(RenderManager.CameraInfo), typeof(TreeInfo), typeof(Vector3), typeof(float), typeof(float), typeof(Vector4), typeof(bool) }, null);
        }

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var list = new List<CodeInstruction>(instructions);
            MethodInfo drawMesh = typeof(Graphics).GetMethod("DrawMesh", new[]
            {
                typeof(Mesh), typeof(Matrix4x4), typeof(Material), typeof(int), typeof(Camera), typeof(int), typeof(MaterialPropertyBlock),
            });
            MethodInfo ours = typeof(TreeInstancer).GetMethod("DrawMesh", BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
            MethodInfo oursAfter = typeof(TreeInstancer).GetMethod("DrawMeshAfter", BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);

            // The method's own arguments: (cameraInfo, info, position, scale, brightness, objectIndex, disableRuined).
            ParameterInfo[] p = original.GetParameters();
            int info = Index(p, typeof(TreeInfo), null), position = Index(p, typeof(Vector3), "position"), scale = Index(p, typeof(float), "scale"),
                brightness = Index(p, typeof(float), "brightness"), objectIndex = Index(p, typeof(Vector4), "objectIndex"), ruined = Index(p, typeof(bool), "disableRuined");
            if (drawMesh == null || ours == null || oursAfter == null || !original.IsStatic || info < 0 || position < 0 || scale < 0 || brightness < 0 ||
                objectIndex < 0 || ruined < 0)
            {
                Say("trees: TreeInstance.RenderInstance left as it is (an argument or method was not found)");
                return list;
            }

            // Harmony runs this again whenever any mod patches the method: start from nothing each time.
            _foreign = null;
            _foreignName = null;
            int swapped = 0;
            for (int i = 0; i < list.Count; i++)
            {
                CodeInstruction call = list[i];
                var m = call.operand as MethodInfo;
                if ((call.opcode != OpCodes.Call && call.opcode != OpCodes.Callvirt) || m == null)
                    continue;

                if (m.MetadataToken == drawMesh.MetadataToken && m.Module == drawMesh.Module)
                {
                    // The game's call: our wrapper, after loads of the tree's own arguments.
                    var loads = new[] { LoadArg(info), LoadArg(position), LoadArg(scale), LoadArg(brightness), LoadArg(objectIndex), LoadArg(ruined) };
                    loads[0].labels.AddRange(call.labels);
                    call.labels.Clear();
                    loads[0].blocks.AddRange(call.blocks);
                    call.blocks.Clear();
                    call.opcode = OpCodes.Call;
                    call.operand = ours;
                    list.InsertRange(i, loads);
                    i += loads.Length;
                    swapped++;
                }
                else if (IsForeignDraw(m))
                {
                    // Another mod's wrapper with DrawMesh's arguments and then the tree's (ForestPainter's):
                    // ours of the same shape, which hands the tree on to it when not taking it.
                    try
                    {
                        _foreign = (ForeignDraw)Delegate.CreateDelegate(typeof(ForeignDraw), m);
                    }
                    catch (Exception e)
                    {
                        Say("trees: " + m.DeclaringType.FullName + "." + m.Name + " is in the call's place but could not be called through (" + e.Message + "); left as it is");
                        continue;
                    }

                    _foreignName = m.DeclaringType.FullName + "." + m.Name;
                    call.opcode = OpCodes.Call;
                    call.operand = oursAfter;
                    swapped++;
                }
            }

            Replaced = swapped;
            Say("trees: TreeInstance.RenderInstance: " + swapped + " draw call(s) taken over (expected 1): " + Hooked);
            return list;
        }

        /// <summary>A static void method of DrawMesh's 7 arguments then the tree's 6, not Unity's own.</summary>
        private static bool IsForeignDraw(MethodInfo m)
        {
            if (!m.IsStatic || m.ReturnType != typeof(void) || m.DeclaringType == typeof(Graphics) || m.DeclaringType == typeof(TreeInstancer))
                return false;

            Type[] want =
            {
                typeof(Mesh), typeof(Matrix4x4), typeof(Material), typeof(int), typeof(Camera), typeof(int), typeof(MaterialPropertyBlock),
                typeof(TreeInfo), typeof(Vector3), typeof(float), typeof(float), typeof(Vector4), typeof(bool),
            };
            ParameterInfo[] p = m.GetParameters();
            if (p.Length != want.Length)
                return false;
            for (int i = 0; i < want.Length; i++)
            {
                if (p[i].ParameterType != want[i])
                    return false;
            }

            return true;
        }

        private static int Index(ParameterInfo[] parameters, Type type, string name)
        {
            for (int i = 0; i < parameters.Length; i++)
            {
                if (parameters[i].ParameterType == type && (name == null || parameters[i].Name == name))
                    return i;
            }

            return -1;
        }

        /// <summary>The short forms for 0-3; ldarg.s with a byte operand, the form Harmony reads the game's in.</summary>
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

        /// <summary>A transpiler's log line, which must not fail the patch (Debug.Log throws outside the game: tools\test-performance-probe.ps1).</summary>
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

        // ---------------------------------------------------------------- the frame

        /// <summary>The render loop begins (RenderProbe's prefix).</summary>
        public static void BeginLoop()
        {
            if (Used.Count > 0)
            {
                // The last loop never reached its end (it threw): its trees are not drawn.
                foreach (Kind k in Used)
                {
                    k.Parts[0].Count = k.Parts[1].Count = 0;
                    k.Listed = false;
                }

                Used.Clear();
                if (!_droppedLogged)
                {
                    _droppedLogged = true;
                    Log.Warn("trees: a frame's render loop did not finish; its instanced trees were not drawn (logged once)");
                }
            }

            _active = _enabled && Allowed && !_failed && Replaced > 0 && GetShader() != null &&
                      Singleton<InfoManager>.instance.CurrentMode == InfoManager.InfoMode.None;
            if (!_active)
                return;

            _frames++;
            float now = Time.realtimeSinceStartup;
            if (now >= _nextReport)
            {
                _nextReport = now + ReportEverySeconds;
                Report();
                Sweep(now);
            }
        }

        /// <summary>The render loop ends (RenderProbe's postfix): every kind's trees, one draw each.</summary>
        public static void EndLoop()
        {
            if (Used.Count == 0)
            {
                _active = false;
                return;
            }

            try
            {
                float now = Time.realtimeSinceStartup;
                for (int i = 0; i < Used.Count; i++)
                    Flush(Used[i], now);
            }
            catch (Exception e)
            {
                Fail(e);
            }

            foreach (Kind k in Used)
            {
                k.Parts[0].Count = k.Parts[1].Count = 0;
                k.Listed = false;
            }

            Used.Clear();
            _active = false;
        }

        // ---------------------------------------------------------------- the wrappers

        /// <summary>Graphics.DrawMesh's place in TreeInstance.RenderInstance: the same arguments, then the tree's.</summary>
        public static void DrawMesh(Mesh mesh, Matrix4x4 matrix, Material material, int layer, Camera camera, int submeshIndex, MaterialPropertyBlock properties,
                                    TreeInfo info, Vector3 position, float scale, float brightness, Vector4 objectIndex, bool disableRuined)
        {
            if (_active && TryTake(mesh, matrix, material, layer, camera, submeshIndex, properties, info, position, scale, brightness, disableRuined))
                return;

            Graphics.DrawMesh(mesh, matrix, material, layer, camera, submeshIndex, properties);
        }

        /// <summary>Another mod's wrapper's place (ForestPainter's): the same arguments; not taken, the tree goes on to it.</summary>
        public static void DrawMeshAfter(Mesh mesh, Matrix4x4 matrix, Material material, int layer, Camera camera, int submeshIndex, MaterialPropertyBlock properties,
                                         TreeInfo info, Vector3 position, float scale, float brightness, Vector4 objectIndex, bool disableRuined)
        {
            if (_active && TryTake(mesh, matrix, material, layer, camera, submeshIndex, properties, info, position, scale, brightness, disableRuined))
                return;

            ForeignDraw foreign = _foreign;
            if (foreign != null)
                foreign(mesh, matrix, material, layer, camera, submeshIndex, properties, info, position, scale, brightness, objectIndex, disableRuined);
            else
                Graphics.DrawMesh(mesh, matrix, material, layer, camera, submeshIndex, properties);
        }

        private static bool TryTake(Mesh mesh, Matrix4x4 matrix, Material material, int layer, Camera camera, int submeshIndex, MaterialPropertyBlock properties,
                                    TreeInfo info, Vector3 position, float scale, float brightness, bool disableRuined)
        {
            try
            {
                return Take(mesh, matrix, material, layer, camera, submeshIndex, properties, info, position, scale, brightness, disableRuined);
            }
            catch (Exception e)
            {
                Fail(e);
                return false;
            }
        }

        private static bool Take(Mesh mesh, Matrix4x4 matrix, Material material, int layer, Camera camera, int submeshIndex, MaterialPropertyBlock properties,
                                 TreeInfo info, Vector3 position, float scale, float brightness, bool disableRuined)
        {
            if (info == null)
                return false;

            Kind k = KindOf(info);
            _near++;
            Way way = k.StaticWay;
            float sin = 0f, cos = 1f;
            if (way == Way.Instanced && (!ReferenceEquals(mesh, k.Mesh) || !ReferenceEquals(material, k.Source) || camera != null || submeshIndex != 0 ||
                                         properties == null || !(scale > 0f)))
                way = Way.Other;
            else if (way == Way.Instanced && !TurnOf(matrix, scale, out sin, out cos))
                way = Way.Turned;
            if (way != Way.Instanced)
            {
                Ways[(int)way]++;
                return false;
            }

            if (k.Material == null && !Build(k))
            {
                Ways[(int)Way.Shader]++;
                return false;
            }

            Vector4 block = properties.GetVector(_idColor);
            Add(k, layer, position, scale, sin, cos, Colour(info, brightness, block), block.w, disableRuined);
            Ways[(int)Way.Instanced]++;
            return true;
        }

        // ---------------------------------------------------------------- TreeLoop's way in

        /// <summary>Can this kind be drawn instanced (the game's tree shader, our shader loaded)? Main thread; builds nothing (AddLoopTrees does, when the kind has trees).</summary>
        public static bool CanInstance(TreeInfo info)
        {
            if (info == null || GetShader() == null)
                return false;
            return KindOf(info).StaticWay == Way.Instanced;
        }

        /// <summary>
        /// TreeLoop's near trees of a kind, already worked out on its worker threads: into the
        /// kind's part (casting shadows or not), drawn with the rest at the render loop's end.
        /// Main thread; <see cref="CanInstance"/> said yes for the kind.
        /// </summary>
        public static void AddLoopTrees(TreeInfo info, int layer, TreeInstanceData[] data, int count, bool casts)
        {
            if (count <= 0)
                return;
            Kind k = KindOf(info);
            if (k.Material == null && !Build(k))
                return;
            if (!k.Listed)
            {
                k.Listed = true;
                k.Layer = layer;
                Used.Add(k);
            }

            Part part = k.Parts[casts ? 0 : 1];
            int need = part.Count + count;
            if (need > part.Data.Length)
            {
                int size = part.Data.Length;
                while (size < need)
                    size *= 2;
                var bigger = new TreeInstanceData[size];
                Array.Copy(part.Data, bigger, part.Count);
                part.Data = bigger;
            }

            for (int i = 0; i < count; i++)
            {
                Vector4 l = data[i].Location;
                var position = new Vector3(l.x, l.y, l.z);
                if (part.Count == 0 && i == 0)
                {
                    part.Min = part.Max = position;
                    part.MaxScale = l.w;
                }
                else
                {
                    part.Min = Vector3.Min(part.Min, position);
                    part.Max = Vector3.Max(part.Max, position);
                    if (l.w > part.MaxScale)
                        part.MaxScale = l.w;
                }
            }

            Array.Copy(data, 0, part.Data, part.Count, count);
            part.Count = need;
            _loopTrees += count;
        }

        /// <summary>Trees TreeLoop handed in since the last report (its own report says the rest).</summary>
        private static long _loopTrees;

        /// <summary>
        /// The tree's colour, linear, from the block as the game (or a mod) filled it. Until the
        /// block's colour space is known, the kind's colour x brightness made linear (the game's own).
        /// </summary>
        private static Vector3 Colour(TreeInfo info, float brightness, Vector4 block)
        {
            if (_colourSpace == 1)
                return new Vector3(block.x, block.y, block.z);
            if (_colourSpace == 2)
            {
                Color linear = new Color(block.x, block.y, block.z, 1f).linear;
                return new Vector3(linear.r, linear.g, linear.b);
            }

            Color expected = info.m_defaultColor * brightness;
            Color expectedLinear = expected.linear;
            float asIs = Math.Abs(block.x - expected.r) + Math.Abs(block.y - expected.g) + Math.Abs(block.z - expected.b);
            float asLinear = Math.Abs(block.x - expectedLinear.r) + Math.Abs(block.y - expectedLinear.g) + Math.Abs(block.z - expectedLinear.b);
            if (asLinear < 2e-3f && asIs > 1e-2f)
                _votesLinear++;
            else if (asIs < 2e-3f && asLinear > 1e-2f)
                _votesGamma++;

            if (_votesLinear >= Votes || _votesGamma >= Votes)
            {
                _colourSpace = _votesLinear >= Votes ? 1 : 2;
                Log.Msg("trees: the block's colour is " + (_colourSpace == 1 ? "linear already" : "in gamma space, made linear") + " (" + _votesLinear +
                        " trees said linear, " + _votesGamma + " gamma)");
            }

            return new Vector3(expectedLinear.r, expectedLinear.g, expectedLinear.b);
        }

        /// <summary>
        /// The tree's turn from the game's matrix, TRS(position, turn, scale): the game's own is none,
        /// Tree Control's random rotation turns it about y. False for any other turn (left to the game).
        /// (ForestPainter's TreeBatcher.TurnOf.)
        /// </summary>
        private static bool TurnOf(Matrix4x4 m, float scale, out float sin, out float cos)
        {
            cos = m.m00 / scale;
            sin = m.m02 / scale;
            float e = 1e-3f * scale;
            return Math.Abs(m.m22 - m.m00) < e && Math.Abs(m.m20 + m.m02) < e && Math.Abs(m.m11 - scale) < e &&
                   Math.Abs(m.m01) < e && Math.Abs(m.m10) < e && Math.Abs(m.m12) < e && Math.Abs(m.m21) < e;
        }

        private static Kind KindOf(TreeInfo info)
        {
            Kind k;
            if (ReferenceEquals(info, _lastInfo))
            {
                k = _lastKind;
            }
            else if (!Kinds.TryGetValue(info, out k))
            {
                k = new Kind
                {
                    Info = info,
                    Mesh = info.m_mesh,
                    Name = info.name,
                    CheckedFrame = -1,
                };
                if (k.Mesh != null)
                {
                    Bounds b = k.Mesh.bounds;
                    k.Radius = b.extents.magnitude + b.center.magnitude;
                }

                Kinds[info] = k;
            }

            // Once a frame: has a mod swapped the kind's material or its shader since (Volumetric
            // Weather puts its own on while its tree wind is on, gives the game's back in info views)?
            int frame = Time.frameCount;
            if (k.CheckedFrame != frame)
            {
                k.CheckedFrame = frame;
                if (k.Stale && !k.Listed)
                {
                    Release(k);
                    k.Stale = false;
                }

                Material source = info.m_material;
                Shader shader = source != null ? source.shader : null;
                if (k.StaticWayKnown == false || !ReferenceEquals(source, k.Source) || !ReferenceEquals(shader, k.SourceShader))
                {
                    // Materials built from the old one: gone now, or after this frame's draw if trees are queued.
                    if (k.Material != null)
                    {
                        if (!k.Listed)
                            Release(k);
                        else
                            k.Stale = true;
                    }
                    k.Source = source;
                    k.SourceShader = shader;
                    string name = shader != null ? shader.name : null;
                    k.VW = name == VWTreeShader;
                    k.StaticWay = k.Mesh == null || (name != GameTreeShader && name != VWTreeShader) ? Way.Shader : Way.Instanced;
                    k.StaticWayKnown = true;
                }
            }

            _lastInfo = info;
            _lastKind = k;
            return k;
        }

        private static Shader GetShader()
        {
            if (!_shaderTried)
            {
                _shaderTried = true;
                _shader = PerfShaders.Get(PerfShaders.TreeInstance);
                _idColor = UnityEngine.Shader.PropertyToID("_Color");
                _idTrees = UnityEngine.Shader.PropertyToID("_RLPTrees");
                if (_shader == null)
                    Log.Warn("trees: the TreeInstance shader is missing or unsupported; trees stay the game's");
            }

            return _shader;
        }

        /// <summary>The kind's material: our shader with the game material's textures and values.</summary>
        private static bool Build(Kind k)
        {
            if (GetShader() == null)
                return false;

            // One material per part: each holds its own buffer.
            for (int p = 1; p >= 0; p--)
            {
                var m = new Material(_shader);
                m.CopyPropertiesFromMaterial(k.Source);
                m.renderQueue = k.Source.renderQueue;
                m.name = "RealLight trees " + k.Name + (k.Parts[p].Casts ? "" : " (no shadow)") + (k.VW ? " (VW wind)" : "");
                // Volumetric Weather's material (its _VWTreeSize copied above): its wind, in our variant.
                if (k.VW)
                    m.EnableKeyword("RLP_VW_WIND");
                k.Parts[p].Material = m;
            }

            return true;
        }

        private static void Add(Kind k, int layer, Vector3 position, float scale, float sin, float cos, Vector3 colour, float wind, bool disableRuined)
        {
            if (!k.Listed)
            {
                k.Listed = true;
                k.Layer = layer;
                Used.Add(k);
            }

            Part part = k.Parts[ShadowBudget.TreeCasts(position) ? 0 : 1];
            if (part.Count == 0)
            {
                part.Min = part.Max = position;
                part.MaxScale = scale;
            }
            else
            {
                part.Min = Vector3.Min(part.Min, position);
                part.Max = Vector3.Max(part.Max, position);
                if (scale > part.MaxScale)
                    part.MaxScale = scale;
            }

            if (part.Count == part.Data.Length)
            {
                var bigger = new TreeInstanceData[part.Data.Length * 2];
                Array.Copy(part.Data, bigger, part.Count);
                part.Data = bigger;
            }

            int i = part.Count++;
            part.Data[i].Location = new Vector4(position.x, position.y, position.z, scale);
            part.Data[i].Colour = new Vector4(colour.x, colour.y, colour.z, wind);
            part.Data[i].Data = new Vector4(disableRuined ? 1f : 0f, sin, cos, 0f);
        }

        private static void Flush(Kind k, float now)
        {
            for (int p = 0; p < k.Parts.Length; p++)
                Flush(k, k.Parts[p]);
            k.LastUsed = now;
        }

        private static void Flush(Kind k, Part part)
        {
            int n = part.Count;
            if (n == 0)
                return;

            // ComputeBuffer.SetData(Array) is 5.6's only form: the buffer is exactly the array's length.
            if (part.Buffer == null || part.Buffer.count != part.Data.Length)
            {
                if (part.Buffer != null)
                    part.Buffer.Release();
                part.Buffer = new ComputeBuffer(part.Data.Length, 48);
                part.Material.SetBuffer(_idTrees, part.Buffer);
            }

            if (part.Args == null)
                part.Args = new ComputeBuffer(1, 5 * sizeof(uint), ComputeBufferType.IndirectArguments);

            part.Buffer.SetData(part.Data);
            part.ArgsData[0] = k.Mesh.GetIndexCount(0);
            part.ArgsData[1] = (uint)n;
            part.ArgsData[2] = k.Mesh.GetIndexStart(0);
            part.ArgsData[3] = 0;
            part.ArgsData[4] = 0;
            part.Args.SetData(part.ArgsData);

            float reach = k.Radius * part.MaxScale;
            var bounds = new Bounds((part.Min + part.Max) * 0.5f, part.Max - part.Min + new Vector3(reach, reach, reach) * 2f);
            Graphics.DrawMeshInstancedIndirect(k.Mesh, 0, part.Material, bounds, part.Args, 0, null,
                                               part.Casts ? ShadowCastingMode.On : ShadowCastingMode.Off, true, k.Layer, null);
            _draws++;
        }

        private static void Sweep(float now)
        {
            foreach (Kind k in Kinds.Values)
            {
                if (k.Material != null && !k.Listed && now - k.LastUsed > UnusedSeconds)
                    Release(k);
            }
        }

        private static void Release(Kind k)
        {
            foreach (Part part in k.Parts)
            {
                if (part.Buffer != null)
                    part.Buffer.Release();
                if (part.Args != null)
                    part.Args.Release();
                if (part.Material != null)
                    UnityEngine.Object.Destroy(part.Material);
                part.Buffer = null;
                part.Args = null;
                part.Material = null;
                part.Data = new TreeInstanceData[64];
                part.Count = 0;
            }

            k.Listed = false;
        }

        private static void Fail(Exception e)
        {
            if (_failed)
                return;

            _failed = true;
            _active = false;
            Log.Error("trees: an error; trees are drawn as before until instancing is switched off and on.", e);
        }

        private static void Report()
        {
            if (_frames == 0)
                return;

            double n = _frames;
            int kinds = 0;
            long bytes = 0;
            foreach (Kind k in Kinds.Values)
            {
                if (k.Material == null)
                    continue;
                kinds++;
                foreach (Part part in k.Parts)
                {
                    if (part.Buffer != null)
                        bytes += part.Buffer.count * 48L;
                }
            }

            var sb = new System.Text.StringBuilder();
            sb.Append("trees: ").Append((_near / n).ToString("F0")).Append(" near a frame, instanced ").Append((Ways[(int)Way.Instanced] / n).ToString("F0"))
              .Append(" in ").Append((_draws / n).ToString("F0")).Append(" draws");
            bool any = false;
            for (int i = 1; i < (int)Way.Count; i++)
            {
                if (Ways[i] == 0)
                    continue;
                sb.Append(any ? "; " : "; left as before: ").Append(WayNames[i]).Append(' ').Append((Ways[i] / n).ToString("F0"));
                any = true;
            }

            sb.Append(" | buffers for ").Append(kinds).Append(" kinds, ").Append((bytes / 1024.0).ToString("F0")).Append(" KB | the block's colour ")
              .Append(_colourSpace == 0 ? "not decided yet" : _colourSpace == 1 ? "linear" : "gamma").Append(" | ").Append(_frames).Append(" frames");
            Log.Msg(sb.ToString());

            _frames = 0;
            _near = _draws = 0;
            Array.Clear(Ways, 0, Ways.Length);
        }

        /// <summary>The city has gone: every buffer and material with it.</summary>
        public static void Clear()
        {
            foreach (Kind k in Kinds.Values)
                Release(k);
            Kinds.Clear();
            Used.Clear();
            _lastInfo = null;
            _lastKind = null;
            _active = false;
            _droppedLogged = false;
            _compareAt = -1f;
            _lastCompare = -1000f;
        }
    }
}
