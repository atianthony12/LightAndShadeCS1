using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Performance
{
    /// <summary>
    /// The look check of the props on the graphics card: a kind goes on the graphics card only after this has
    /// drawn it both ways and found them the same (2026-12-01: in the author's city a solar water heater drew
    /// nothing this way, 0 px of 21 553, and would have vanished from the roofs). PropInstancer queues each kind
    /// the first time it would take it; until checked, and for good if it fails, the kind stays the batcher's.
    /// One kind a frame: alone in a picture of its own (a test camera on an unnamed layer, the game's legacy
    /// deferred path, a narrow perspective -- an orthographic camera falls back to forward, where the port and ours
    /// draw nothing (2026-12-02) -- a little from above), drawn the game's way (Graphics.DrawMesh with its own
    /// material and the block as the game fills it: _Color, _ObjectIndex), then ours (one instance,
    /// DrawMeshInstancedIndirect). A draw queued for a camera shows in one render only (the 5.6 editor,
    /// tools\test-prop-instance-shader.ps1), so the two pictures hold one draw each. Main thread.
    /// </summary>
    /// <remarks>
    /// Passes when the pixels covered in one picture and not the other are at most 1% of the game's, and the
    /// colour where both drew is within 8/255 on average (2/255 or more is logged as close). Ours is always the
    /// port's code; the game's material may carry the game's own shader or Light and Shade's port (same name), so a
    /// colour difference also says where the port and the game differ. Every failure is logged with the mesh's
    /// and the material's particulars; a summary every 10 s while kinds are checked.
    /// </remarks>
    public static class PropCompare
    {
        private const int Size = 256;
        private const float FieldOfView = 20f;
        private const float CoverTolerance = 0.01f;
        private const float ColourTolerance = 8f;    // mean |difference| over the shared pixels, 0..255
        private const float ColourClose = 2f;
        private const float SummaryEverySeconds = 10f;
        private const float IdleSeconds = 30f;

        private static readonly Queue<PropInfo> Waiting = new Queue<PropInfo>();
        private static readonly HashSet<PropInfo> Queued = new HashSet<PropInfo>();
        private static int _passed, _failed, _close;
        private static float _nextSummary, _lastWork;

        private static GameObject _cameraObject;
        private static Camera _camera;
        private static RenderTexture _target;
        private static Texture2D _readback;
        private static MaterialPropertyBlock _block;
        private static ComputeBuffer _data, _args;
        private static readonly Vector4[] One = new Vector4[3];
        private static readonly uint[] ArgsData = new uint[5];
        private static int _layer = 31;

        /// <summary>A kind to check (PropInstancer.Add, the first time it would take it).</summary>
        internal static void Queue(PropInfo info)
        {
            if (info == null || Queued.Contains(info))
                return;
            Queued.Add(info);
            Waiting.Enqueue(info);
        }

        /// <summary>Every frame (PerfController.Update): the next kind, while the props go on the graphics card.</summary>
        public static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            if (Waiting.Count == 0 || !PropInstancer.Active)
            {
                // Nothing to do a while: the test camera and its targets go until needed again.
                if (_camera != null && now - _lastWork > IdleSeconds)
                    FreeCamera();
                Summary(now, false);
                return;
            }

            _lastWork = now;
            PropInfo info = Waiting.Dequeue();
            Queued.Remove(info);
            try
            {
                if (_camera == null)
                    MakeCamera();
                bool passed = Compare(info);
                PropInstancer.Checked(info, passed);
            }
            catch (Exception e)
            {
                // The check itself could not run: the kind stays the batcher's for this city.
                Log.Warn("props compare: " + Name(info) + " could not be checked (" + e.GetType().Name + ": " + e.Message + "); it stays the batcher's");
                PropInstancer.Checked(info, false);
                _failed++;
            }

            Summary(now, Waiting.Count == 0);
        }

        private static void Summary(float now, bool emptied)
        {
            if (_passed + _failed == 0 || (!emptied && now < _nextSummary))
                return;

            _nextSummary = now + SummaryEverySeconds;
            Log.Msg("props compare: " + (_passed + _failed) + " kinds checked since the last line: " + _passed + " passed (" + _close +
                    " of them close in colour), " + _failed + " failed and stay the batcher's" + (Waiting.Count > 0 ? ", " + Waiting.Count + " waiting" : ""));
            _passed = _failed = _close = 0;
        }

        private static void MakeCamera()
        {
            for (int i = 31; i >= 8; i--)
            {
                if (string.IsNullOrEmpty(LayerMask.LayerToName(i)))
                {
                    _layer = i;
                    break;
                }
            }

            _target = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32) { name = "RealLight props compare" };
            _target.Create();
            _readback = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
            _cameraObject = new GameObject("RealLight props compare");
            _camera = _cameraObject.AddComponent<Camera>();
            _camera.enabled = false;
            // PERSPECTIVE (2026-12-02): an orthographic camera cannot draw the legacy deferred path in Unity 5.6, it
            // falls back to forward -- and the ported prop shader and PropInstance have no forward pass, so every
            // kind drew nothing both ways once the props carried the port (400 "failures" of 0 px vs 0 px).
            _camera.orthographic = false;
            _camera.fieldOfView = FieldOfView;
            _camera.aspect = 1f;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = Color.magenta;
            _camera.cullingMask = 1 << _layer;
            _camera.useOcclusionCulling = false;
            _camera.allowHDR = false;
            _camera.allowMSAA = false;
            _camera.renderingPath = RenderingPath.DeferredLighting;
            _camera.targetTexture = _target;
            _block = new MaterialPropertyBlock();
            _data = new ComputeBuffer(1, 48);
            _args = new ComputeBuffer(1, 5 * sizeof(uint), ComputeBufferType.IndirectArguments);
        }

        /// <summary>Both pictures of one kind; true when they are the same. A failure is logged with its particulars.</summary>
        private static bool Compare(PropInfo info)
        {
            StutterProbe.Note(StutterProbe.Ev.PropCompare);
            Mesh mesh = info.m_mesh;
            Material material = info.m_material;
            Shader shader = PerfShaders.Get(PerfShaders.PropInstance);
            if (mesh == null || material == null || shader == null)
                throw new InvalidOperationException(shader == null ? "no PropInstance shader" : "no mesh or material");

            // Side view of the prop standing at the origin, framed by its mesh's bounds, a little from above: a narrow
            // perspective from far enough that the bounds' sphere fills the picture.
            Bounds b = mesh.bounds;
            float radius = b.extents.magnitude * 1.05f + 0.01f;
            float distance = radius / Mathf.Sin(FieldOfView * 0.5f * Mathf.Deg2Rad);
            _camera.nearClipPlane = Mathf.Max(0.01f, (distance - radius) * 0.5f);
            _camera.farClipPlane = distance + radius * 2f + 1f;
            Quaternion look = Quaternion.Euler(20f, 30f, 0f);
            _camera.transform.rotation = look;
            _camera.transform.position = b.center - look * Vector3.forward * distance;
            if (_camera.actualRenderingPath != RenderingPath.DeferredLighting)
                throw new InvalidOperationException("the test camera draws " + _camera.actualRenderingPath + ", not the deferred path the props use");

            // The game's way: its call as PropInstance.RenderInstance makes it (upright, scale 1, angle 0).
            Color colour = info.m_color0;
            Vector4 index = RenderManager.DefaultColorLocation;
            _block.Clear();
            _block.SetColor("_Color", colour);
            _block.SetVector("_ObjectIndex", index);
            Graphics.DrawMesh(mesh, Matrix4x4.identity, material, _layer, _camera, 0, _block, ShadowCastingMode.Off, false);
            _camera.Render();
            Color32[] game = Read();

            // Ours: one instance at the origin, the same colour (linear, as the block keeps it), no turn, scale 1;
            // the material made as PropInstancer makes it.
            var ours = new Material(shader);
            Color32[] mine;
            try
            {
                ours.CopyPropertiesFromMaterial(material);
                ours.renderQueue = material.renderQueue;
                ours.SetFloat("_RLPPropStart", 0f);
                Color linear = colour.linear;
                One[0] = new Vector4(0f, 0f, 0f, 0f);
                One[1] = new Vector4(index.x, index.y, index.z, 1f);
                One[2] = new Vector4(linear.r, linear.g, linear.b, 0f);
                _data.SetData(One);
                ours.SetBuffer("_RLPProps", _data);
                ArgsData[0] = mesh.GetIndexCount(0);
                ArgsData[1] = 1;
                ArgsData[2] = mesh.GetIndexStart(0);
                ArgsData[3] = 0;
                ArgsData[4] = 0;
                _args.SetData(ArgsData);
                Graphics.DrawMeshInstancedIndirect(mesh, 0, ours, new Bounds(b.center, b.size + Vector3.one), _args, 0, null,
                                                   ShadowCastingMode.Off, false, _layer, _camera);
                _camera.Render();
                mine = Read();

                int gameCovered = 0, oursCovered = 0, differ = 0, shared = 0;
                double colourSum = 0;
                for (int i = 0; i < game.Length; i++)
                {
                    bool g = Covered(game[i]), m = Covered(mine[i]);
                    if (g) gameCovered++;
                    if (m) oursCovered++;
                    if (g != m)
                    {
                        differ++;
                    }
                    else if (g)
                    {
                        shared++;
                        colourSum += (Math.Abs(game[i].r - mine[i].r) + Math.Abs(game[i].g - mine[i].g) + Math.Abs(game[i].b - mine[i].b)) / 3.0;
                    }
                }

                float share = gameCovered > 0 ? (float)differ / gameCovered : (oursCovered > 0 ? 1f : 0f);
                double off = shared > 0 ? colourSum / shared : 0.0;
                bool passed = gameCovered > 0 && share <= CoverTolerance && off <= ColourTolerance;
                if (passed)
                {
                    _passed++;
                    if (off >= ColourClose)
                        _close++;
                    return true;
                }

                _failed++;
                if (gameCovered == 0)
                {
                    // Nothing to judge by: the check's picture is wrong, not the kind (the orthographic camera's 400 of 12-01).
                    Log.Msg("props compare: " + Name(info) + " NOT JUDGED, stays the batcher's: the game's way drew nothing in the check's picture either (ours " +
                            oursCovered + " px, the test camera " + _camera.actualRenderingPath + ") | " + Particulars(mesh, material, ours));
                    return false;
                }

                Log.Msg("props compare: " + Name(info) + " FAILED, stays the batcher's: the game's covers " + gameCovered + " px, ours " + oursCovered +
                        ", " + differ + " px differ (" + Mathf.RoundToInt(share * 100f) + "%), colour off by " + off.ToString("F1") + "/255 where both drew | " +
                        Particulars(mesh, material, ours));
                return false;
            }
            finally
            {
                UnityEngine.Object.Destroy(ours);
            }
        }

        /// <summary>The mesh's and the materials' facts that could tell why a kind draws differently our way.</summary>
        private static string Particulars(Mesh mesh, Material material, Material ours)
        {
            var sb = new StringBuilder();
            sb.Append("mesh '").Append(mesh.name).Append("' ").Append(mesh.vertexCount).Append(" vertices, ").Append(mesh.subMeshCount)
              .Append(" submesh(es), submesh 0: ").Append(mesh.GetIndexCount(0)).Append(" indices from ").Append(mesh.GetIndexStart(0))
              .Append(", ").Append(mesh.GetTopology(0)).Append(", readable ").Append(mesh.isReadable)
              .Append(", bounds centre ").Append(mesh.bounds.center).Append(" size ").Append(mesh.bounds.size);
            if (mesh.isReadable)
            {
                // Reading a mesh the game keeps no copy of logs an error: only when there is one.
                sb.Append(", normals ").Append(mesh.normals.Length).Append(", tangents ").Append(mesh.tangents.Length)
                  .Append(", uv ").Append(mesh.uv.Length).Append(", colours ").Append(mesh.colors32.Length);
            }

            sb.Append(" | material '").Append(material.name).Append("' on '").Append(material.shader != null ? material.shader.name : "?")
              .Append("', queue ").Append(material.renderQueue).Append(", keywords [").Append(string.Join(" ", material.shaderKeywords)).Append(']');
            foreach (string texture in new[] { "_MainTex", "_XYSMap", "_ACIMap" })
            {
                Texture a = material.HasProperty(texture) ? material.GetTexture(texture) : null;
                Texture c = ours.HasProperty(texture) ? ours.GetTexture(texture) : null;
                sb.Append(", ").Append(texture).Append(' ').Append(a != null ? a.width + "x" + a.height : "none")
                  .Append(ReferenceEquals(a, c) ? " (copied)" : " (OURS " + (c != null ? c.width + "x" + c.height : "none") + ")");
            }

            sb.Append(", _MainTex_ST ").Append(material.HasProperty("_MainTex") ? material.GetTextureScale("_MainTex") + " " + material.GetTextureOffset("_MainTex") : "-")
              .Append(" | ours supported ").Append(ours.shader != null && ours.shader.isSupported);
            return sb.ToString();
        }

        private static bool Covered(Color32 p)
        {
            return !(p.r > 245 && p.g < 10 && p.b > 245);
        }

        private static Color32[] Read()
        {
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = _target;
            _readback.ReadPixels(new Rect(0, 0, Size, Size), 0, 0, false);
            RenderTexture.active = previous;
            return _readback.GetPixels32();
        }

        private static string Name(PropInfo info)
        {
            return info != null ? info.name : "?";
        }

        private static void FreeCamera()
        {
            if (_camera != null)
                _camera.targetTexture = null;
            if (_cameraObject != null)
                UnityEngine.Object.Destroy(_cameraObject);
            _cameraObject = null;
            _camera = null;
            if (_target != null)
            {
                _target.Release();
                UnityEngine.Object.Destroy(_target);
            }

            _target = null;
            if (_readback != null)
                UnityEngine.Object.Destroy(_readback);
            _readback = null;
            if (_data != null)
                _data.Release();
            _data = null;
            if (_args != null)
                _args.Release();
            _args = null;
        }

        /// <summary>The city closes: the queue emptied (its kinds asked again next city) and the test camera freed.</summary>
        public static void Clear()
        {
            foreach (PropInfo info in Waiting)
                PropInstancer.Unchecked(info);
            Waiting.Clear();
            Queued.Clear();
            _passed = _failed = _close = 0;
            FreeCamera();
        }
    }
}
