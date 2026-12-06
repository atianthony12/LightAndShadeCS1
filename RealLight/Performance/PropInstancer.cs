using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ColossalFramework;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Performance
{
    /// <summary>
    /// The near props on the graphics card (2026-12-01, the author: "Let's do 5"): every near prop of a kind
    /// in ONE Graphics.DrawMeshInstancedIndirect a frame (two with the shadow budget: casters and not), with
    /// the prop's own mesh and RealLight/Performance/PropInstance (the game's prop shader as Light and Shade's port
    /// translated it, each prop from a StructuredBuffer). PropBatcher's wrapper hands it the props it takes;
    /// what it does not take goes on to the batcher as before (decals: their own shader, batched the game's way).
    /// </summary>
    /// <remarks>
    /// What it lifts over the batcher: no 16-copy batch mesh to build or hold (no readable mesh needed: the
    /// vanilla props uploaded without a CPU copy were drawn one by one; no vertex limit; no memory budget), and
    /// a kind is one draw however many there are. Taken: the game's shader (Custom/Props/Prop/Default, the
    /// same name the port keeps), the prop's own mesh and material, no camera, submesh 0, upright with an even
    /// scale (PropBatcher.Upright), no rolling texture, no event billboard, no height or water map. The per-prop
    /// C# of the game (BuildingAI.RenderProps and the rest) still runs: this takes only the draw.
    /// Info views, snow and the editors stay the game's (no info-view or snow variants). Main thread only.
    /// </remarks>
    public static class PropInstancer
    {
        private const float UnusedSeconds = 60f;
        private const float ReportEverySeconds = 10f;

        /// <summary>One prop: what MULTI_INSTANCE takes from its arrays (PropDefault.cginc's RLPProp, 48 bytes).</summary>
        private struct PropRecord
        {
            public Vector4 Location;     // xyz world position, w yaw (radians)
            public Vector4 ObjectIndex;  // xyz the object index, w scale
            public Vector4 Colour;       // rgb linear
        }

        private sealed class Part
        {
            public bool Casts;
            public PropRecord[] Data = new PropRecord[16];
            public int Count;
            public Vector3 Min, Max;
            public float MaxScale;
            public Material Material;
            public ComputeBuffer Buffer, Args;
            public readonly uint[] ArgsData = new uint[5];
        }

        private sealed class Kind
        {
            public PropInfo Info;
            public Mesh Mesh;
            public Material Source;
            public string Name;
            public float Radius;
            public int Layer;
            public bool Listed, Built, Failed;
            public float LastUsed;

            /// <summary>
            /// The look check (PropCompare): a kind goes on the graphics card only once it has passed. Until then,
            /// and for good when it fails, its props stay the batcher's (2026-12-01: a solar water heater drew
            /// nothing this way in the author's city). Kept when the kind's buffers are freed; cleared when its
            /// mesh or material changes.
            /// </summary>
            public CheckState Check;
            public readonly Part[] Parts = { new Part { Casts = true }, new Part { Casts = false } };
        }

        internal enum CheckState
        {
            NotChecked,
            Waiting,
            Passed,
            Failed,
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
        private static readonly List<Kind> Used = new List<Kind>();
        private static PropInfo _lastInfo;
        private static Kind _lastKind;

        private static Shader _shader;
        private static bool _shaderTried;
        private static int _idProps, _idStart;

        /// <summary>Set by the controller while a city is loaded.</summary>
        public static bool Allowed;

        private static bool _enabled, _active, _failed;

        // Counted between reports.
        private static int _frames;
        private static long _props, _draws, _kinds;
        private static long _winDraws;
        private static float _nextReport;

        public static bool Enabled
        {
            get { return _enabled; }
        }

        /// <summary>Taking props this frame (on, allowed, the shader there, the normal view).</summary>
        public static bool Active
        {
            get { return _active; }
        }

        public static void Restore(bool on)
        {
            _enabled = on;
        }

        /// <summary>On or off, live (the Performance tab). Logs the last window first: the A/B.</summary>
        public static void SetEnabled(bool on, string why)
        {
            if (on == _enabled)
                return;

            Report();
            Snapshot last = FrameRecorder.Latest;
            if (last != null)
                Log.Msg("props instanced: before switching " + (on ? "ON" : "OFF") + ", " + Snapshot.F(last.Fps, 1) + " fps, " +
                        Snapshot.F(last.FrameMs, 1) + " ms a frame (render code " + Snapshot.F(last.RenderMs, 1) + ")" +
                        (last.Props != null ? ", " + last.Props.Describe(0) : ""));

            _enabled = on;
            if (on && _failed)
            {
                _failed = false;
                Log.Msg("props instanced: switched on again after an error");
            }

            Log.Msg("props instanced: " + (on ? "ON" : "OFF") + " (" + why + ")");
            PerfSettings.Values.InstanceProps = on;
            PerfSettings.Save();
        }

        // ---------------------------------------------------------------- the render loop (PropBatcher's)

        /// <summary>The render loop starts (PropBatcher.BeginLoop): whether props are taken this frame.</summary>
        internal static void BeginLoop()
        {
            if (Used.Count > 0)
            {
                // Left over from a loop that threw before its end: dropped, not drawn twice.
                foreach (Kind k in Used)
                {
                    k.Listed = false;
                    k.Parts[0].Count = k.Parts[1].Count = 0;
                }

                Used.Clear();
            }

            // Not on snow either: the game's prop shader has SNOW_ON variants, the port (and so ours) none
            // (LightController gives the ported materials back on snow the same way).
            _active = _enabled && Allowed && !_failed && GetShader() != null &&
                      Singleton<InfoManager>.instance.CurrentMode == InfoManager.InfoMode.None && !Shader.IsKeywordEnabled("SNOW_ON");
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

        /// <summary>
        /// A prop PropBatcher's wrapper found it can take (its checks passed). False: the caller draws it its
        /// own way (a layer other than the kind's this frame, the kind's material could not be built).
        /// </summary>
        internal static bool Add(PropInfo info, Mesh mesh, Material material, int layer, Vector3 position, float angle, float scale,
                                 Color colour, Vector4 objectIndex, bool casts)
        {
            Kind k = KindOf(info, mesh, material);
            if (k.Failed)
                return false;
            if (k.Check != CheckState.Passed)
            {
                // Not checked yet: the batcher draws it meanwhile, the look check takes it (one kind a frame).
                if (k.Check == CheckState.NotChecked)
                {
                    k.Check = CheckState.Waiting;
                    PropCompare.Queue(info);
                }

                return false;
            }

            if (!k.Built && !Build(k))
                return false;

            if (!k.Listed)
            {
                k.Listed = true;
                k.Layer = layer;
                Used.Add(k);
            }
            else if (layer != k.Layer)
            {
                return false;
            }

            Part part = k.Parts[casts ? 0 : 1];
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
                var bigger = new PropRecord[part.Data.Length * 2];
                Array.Copy(part.Data, bigger, part.Count);
                part.Data = bigger;
            }

            Color linear = colour.linear;
            int i = part.Count++;
            part.Data[i].Location = new Vector4(position.x, position.y, position.z, angle);
            part.Data[i].ObjectIndex = new Vector4(objectIndex.x, objectIndex.y, objectIndex.z, scale);
            part.Data[i].Colour = new Vector4(linear.r, linear.g, linear.b, 0f);
            _props++;
            return true;
        }

        /// <summary>The render loop ends (PropBatcher.EndLoop): every kind's props, one draw a part.</summary>
        internal static void EndLoop()
        {
            if (Used.Count == 0)
                return;

            float now = Time.realtimeSinceStartup;
            try
            {
                foreach (Kind k in Used)
                {
                    k.Listed = false;
                    k.LastUsed = now;
                    for (int p = 0; p < k.Parts.Length; p++)
                        Flush(k, k.Parts[p]);
                }

                _kinds += Used.Count;
            }
            catch (Exception e)
            {
                _failed = true;
                Log.Error("props instanced: drawing failed; the props are the batcher's again until switched on", e);
            }
            finally
            {
                foreach (Kind k in Used)
                    k.Parts[0].Count = k.Parts[1].Count = 0;
                Used.Clear();
            }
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
                part.Material.SetBuffer(_idProps, part.Buffer);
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

            float reach = k.Radius * part.MaxScale + 1f;
            var bounds = new Bounds((part.Min + part.Max) * 0.5f, part.Max - part.Min + new Vector3(reach, reach, reach) * 2f);
            Graphics.DrawMeshInstancedIndirect(k.Mesh, 0, part.Material, bounds, part.Args, 0, null,
                                               part.Casts ? ShadowCastingMode.On : ShadowCastingMode.Off, true, k.Layer, null);
            _draws++;
            _winDraws++;
        }

        /// <summary>The draws since the last call (PropBatcher.TakeWindow's window).</summary>
        internal static long TakeWindowDraws()
        {
            long n = _winDraws;
            _winDraws = 0;
            return n;
        }

        // ---------------------------------------------------------------- kinds

        private static Kind KindOf(PropInfo info, Mesh mesh, Material material)
        {
            Kind k;
            if (ReferenceEquals(info, _lastInfo))
            {
                k = _lastKind;
            }
            else if (!Kinds.TryGetValue(info, out k))
            {
                k = new Kind { Info = info };
                Kinds[info] = k;
            }

            // Another mesh or material than the kind was built for (another mod, a reload): built again.
            if (!ReferenceEquals(k.Mesh, mesh) || !ReferenceEquals(k.Source, material))
            {
                Release(k);
                k.Mesh = mesh;
                k.Source = material;
                k.Failed = false;
                k.Check = CheckState.NotChecked;
                string name = info.name ?? "?";
                k.Name = name.EndsWith("_Data") ? name.Substring(0, name.Length - 5) : name;
                Bounds b = mesh.bounds;
                k.Radius = b.center.magnitude + b.extents.magnitude;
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
                if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsInstancing)
                {
                    Log.Warn("props instanced: this graphics card cannot (compute buffers " + SystemInfo.supportsComputeShaders +
                             ", instancing " + SystemInfo.supportsInstancing + "); props stay the batcher's");
                    return null;
                }

                _shader = PerfShaders.Get(PerfShaders.PropInstance);
                _idProps = Shader.PropertyToID("_RLPProps");
                _idStart = Shader.PropertyToID("_RLPPropStart");
                if (_shader == null)
                    Log.Warn("props instanced: the PropInstance shader is missing or unsupported; props stay the batcher's");
                else
                    Log.Msg("props instanced: shader ready (" + _shader.name + ")");
            }

            return _shader;
        }

        /// <summary>The kind's materials: our shader with the game material's textures and values, one a part (each holds its buffer).</summary>
        private static bool Build(Kind k)
        {
            try
            {
                for (int p = 0; p < k.Parts.Length; p++)
                {
                    var m = new Material(_shader);
                    m.CopyPropertiesFromMaterial(k.Source);
                    m.renderQueue = k.Source.renderQueue;
                    m.SetFloat(_idStart, 0f);
                    m.name = "RealLight props " + k.Name + (k.Parts[p].Casts ? "" : " (no shadow)");
                    k.Parts[p].Material = m;
                }

                k.Built = true;
                return true;
            }
            catch (Exception e)
            {
                Release(k);
                k.Failed = true;
                Log.Warn("props instanced: no material for " + k.Name + " (" + e.GetType().Name + ": " + e.Message + "); it stays the batcher's");
                return false;
            }
        }

        private static void Sweep(float now)
        {
            foreach (Kind k in Kinds.Values)
            {
                if (k.Built && !k.Listed && now - k.LastUsed > UnusedSeconds)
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
                part.Count = 0;
                if (part.Data.Length > 1024)
                    part.Data = new PropRecord[16];
            }

            k.Built = false;
        }

        /// <summary>The look check's answer for a kind (PropCompare): passed, it goes on the graphics card from the next frame.</summary>
        internal static void Checked(PropInfo info, bool passed)
        {
            Kind k;
            if (info != null && Kinds.TryGetValue(info, out k) && k.Check == CheckState.Waiting)
                k.Check = passed ? CheckState.Passed : CheckState.Failed;
        }

        /// <summary>A kind the check could not finish (it left the queue): asked again when next drawn.</summary>
        internal static void Unchecked(PropInfo info)
        {
            Kind k;
            if (info != null && Kinds.TryGetValue(info, out k) && k.Check == CheckState.Waiting)
                k.Check = CheckState.NotChecked;
        }

        /// <summary>The kinds by check state, for the report.</summary>
        private static void CountChecks(out int passed, out int failed, out int waiting)
        {
            passed = failed = waiting = 0;
            foreach (Kind k in Kinds.Values)
            {
                if (k.Check == CheckState.Passed) passed++;
                else if (k.Check == CheckState.Failed) failed++;
                else if (k.Check == CheckState.Waiting) waiting++;
            }
        }

        /// <summary>The city closes: every buffer and material freed.</summary>
        public static void Clear()
        {
            foreach (Kind k in Kinds.Values)
                Release(k);
            Kinds.Clear();
            Used.Clear();
            _lastInfo = null;
            _lastKind = null;
            _active = false;
        }

        private static void Report()
        {
            if (_frames == 0)
                return;

            int built = 0;
            foreach (Kind k in Kinds.Values)
            {
                if (k.Built)
                    built++;
            }

            int passed, failed, waiting;
            CountChecks(out passed, out failed, out waiting);
            Log.Msg("props instanced: " + Snapshot.F((double)_props / _frames, 0) + " near props a frame on the graphics card in " +
                    Snapshot.F((double)_draws / _frames, 0) + " draws (" + Snapshot.F((double)_kinds / _frames, 0) + " kinds) | " +
                    built + " kinds' materials held | look check: " + passed + " kinds passed, " + failed + " failed (left to the batcher), " +
                    waiting + " waiting | " + _frames + " frames");
            _frames = 0;
            _props = _draws = _kinds = 0;
        }
    }
}
