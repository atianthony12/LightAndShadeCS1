using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Lighting
{
    /// <summary>
    /// The sun's own glare on the main camera (RealLight/SunGlare; the maths in <see cref="SunGlare"/>): one
    /// command buffer at CameraEvent.AfterImageEffects, three draws of a cube round the camera, as the sky's lift
    /// on the sun is drawn (SkyOverlay's pass 3: no Blit, which comes out upside down on Direct3D at some events,
    /// and every position from the shader's own matrices, the sun's among them):
    ///   pass 0 into a 1 x 1 target the pass owns (<see cref="_now"/>): the share of the sun's disc seen this frame,
    ///          eased over the share kept from the frames before (<see cref="_kept"/>) by 1 - exp(-dt / 0.1 s);
    ///   pass 2 that share into the kept target;
    ///   pass 1 the glow, the rays and the ghosts screened onto the finished picture x that share.
    /// The ease's weight, the screen's aspect and the radius sampled are set in the camera's onPreCull, the frame they
    /// are drawn for; the share starts whole (weight 1) the first frame after attaching, after the pass was off, after
    /// a frame without it and after a camera cut. One fragment for each 1 x 1 pass, and one full-screen pass of
    /// arithmetic (nothing read but the 1 x 1 share).
    /// </summary>
    public sealed class SunGlarePass
    {
        private const CameraEvent At = CameraEvent.AfterImageEffects;

        /// <summary>A camera cut: the view turned more than this (degrees) or moved more than this (m) in one frame.</summary>
        private const float CutDegrees = 20f, CutMetres = 1000f;

        private static readonly int IdView = Shader.PropertyToID("_RLSunGlareView");
        private static readonly int IdColour = Shader.PropertyToID("_RLSunGlareColour");
        private static readonly int IdRows = Shader.PropertyToID("_RLSunGlareRows");
        private static readonly int IdVis = Shader.PropertyToID("_RLSunGlareVis");
        private static readonly int IdKept = Shader.PropertyToID("_RLSunGlareKept");
        private static readonly int IdWash = Shader.PropertyToID("_RLSkyWash");
        private static readonly int IdWide = Shader.PropertyToID("_RLSunGlareWide");
        private static readonly int IdShafts = Shader.PropertyToID("_RLSunShafts");
        private static readonly int IdShaftsColour = Shader.PropertyToID("_RLSunShaftsColour");
        private static readonly int IdShaftSrc = Shader.PropertyToID("_RLShaftSrc");
        private static readonly int IdShaftMask = Shader.PropertyToID("_RLShaftMask");
        private static readonly int IdShaftA = Shader.PropertyToID("_RLShaftA");
        private static readonly int IdShaftB = Shader.PropertyToID("_RLShaftB");
        private static readonly int IdShaftHistory = Shader.PropertyToID("_RLShaftHistory");
        private static readonly int IdShaftKeep = Shader.PropertyToID("_RLShaftKeep");
        private static readonly int IdShaftKeepPrev = Shader.PropertyToID("_RLShaftKeepPrev");
        private static readonly int IdShaftTurn = Shader.PropertyToID("_RLShaftTurn");
        private static readonly int IdShaftSun = Shader.PropertyToID("_RLShaftSun");
        private static readonly int IdSunDir = Shader.PropertyToID("_RLSunDir");

        private readonly Material _material;
        private readonly Mesh _cube;
        private readonly CommandBuffer _buffer;
        private readonly Camera.CameraCallback _preCull;
        private RenderTexture _now, _kept;
        private Camera _camera;
        private double _sampleDeg = SkyOverlay.DiscOuter;
        private bool _restart = true;
        private bool _shaftsBuilt;
        private int _lastFrame = -10;
        private Vector3 _lastForward, _lastPosition;

        // The shafts' mask kept between renders (only while the shafts are built), and the render it was kept at.
        private RenderTexture _shaftHistory;
        private bool _shaftKept;
        private Quaternion _shaftRotation;
        private Vector3 _shaftPosition;
        private Vector2 _shaftProjection;

        private SunGlarePass(Shader shader)
        {
            _material = new Material(shader) { name = "RealLightSunGlare", hideFlags = HideFlags.HideAndDontSave };
            _cube = SkyOverlay.Cube("RealLightSunGlareCube");
            _buffer = new CommandBuffer { name = "RealLight sun glare" };
            _preCull = PreCull;
            Camera.onPreCull += _preCull;
            Off();
        }

        /// <summary>Null when the shader is missing or unsupported here (logged by ShaderBundle).</summary>
        public static SunGlarePass Create()
        {
            Shader shader = ShaderBundle.Get(ShaderBundle.SunGlare);
            return shader != null ? new SunGlarePass(shader) : null;
        }

        public bool Attached
        {
            get { return _camera != null; }
        }

        public string Where
        {
            get { return _camera != null ? "'" + _camera.name + "' after its image effects" : "nowhere"; }
        }

        /// <summary>
        /// The buffer for these two 1 x 1 targets (this frame's share, the kept one): the share seen and eased into
        /// `now`, copied into `kept`, the glare onto the camera's target -- the last target bound, for any buffer after it.
        /// (SunGlareShaderTest builds the same, in the editor.)
        /// </summary>
        public static void Build(CommandBuffer buffer, Mesh cube, Material material, RenderTexture now, RenderTexture kept)
        {
            Build(buffer, cube, material, now, kept, null);
        }

        /// <summary>
        /// ... and with <paramref name="history"/> (not null) the sun shafts after the glare (SunShafts): a quarter-size mask
        /// (temporaries of -4 x -4: the camera's ACTUAL target over 4, whatever Dynamic Resolution set it to), blended with the
        /// mask kept from the render before (pass 7) and kept again (pass 8, into `history`, a texture of the buffer's own:
        /// a temporary is gone at the buffer's end), two passes of the radial blur toward the sun, screened onto the camera's
        /// target; without them the glare's three draws.
        /// </summary>
        public static void Build(CommandBuffer buffer, Mesh cube, Material material, RenderTexture now, RenderTexture kept, RenderTexture history)
        {
            buffer.Clear();
            buffer.SetGlobalTexture(IdKept, kept);
            buffer.SetRenderTarget(now);
            buffer.DrawMesh(cube, Matrix4x4.identity, material, 0, 0);
            buffer.SetGlobalTexture(IdVis, now);
            buffer.SetRenderTarget(kept);
            buffer.DrawMesh(cube, Matrix4x4.identity, material, 0, 2);
            buffer.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            buffer.DrawMesh(cube, Matrix4x4.identity, material, 0, 1);
            if (history == null)
                return;

            buffer.GetTemporaryRT(IdShaftMask, -4, -4, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            buffer.GetTemporaryRT(IdShaftA, -4, -4, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            buffer.GetTemporaryRT(IdShaftB, -4, -4, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            buffer.SetRenderTarget(IdShaftMask);
            buffer.DrawMesh(cube, Matrix4x4.identity, material, 0, 3);
            buffer.SetGlobalTexture(IdShaftSrc, IdShaftMask);
            buffer.SetGlobalTexture(IdShaftHistory, history);
            buffer.SetRenderTarget(IdShaftA);
            buffer.DrawMesh(cube, Matrix4x4.identity, material, 0, 7);
            buffer.SetGlobalTexture(IdShaftSrc, IdShaftA);
            buffer.SetRenderTarget(history);
            buffer.DrawMesh(cube, Matrix4x4.identity, material, 0, 8);
            buffer.SetRenderTarget(IdShaftB);
            buffer.DrawMesh(cube, Matrix4x4.identity, material, 0, 4);
            buffer.SetGlobalTexture(IdShaftSrc, IdShaftB);
            buffer.SetRenderTarget(IdShaftMask);
            buffer.DrawMesh(cube, Matrix4x4.identity, material, 0, 5);
            buffer.SetGlobalTexture(IdShaftSrc, IdShaftMask);
            buffer.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            buffer.DrawMesh(cube, Matrix4x4.identity, material, 0, 6);
            buffer.ReleaseTemporaryRT(IdShaftMask);
            buffer.ReleaseTemporaryRT(IdShaftA);
            buffer.ReleaseTemporaryRT(IdShaftB);
        }

        /// <summary>A 1 x 1 half-float target that keeps its value between frames.</summary>
        public static RenderTexture Share(string name)
        {
            var rt = new RenderTexture(1, 1, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                name = name,
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            rt.Create();
            return rt;
        }

        /// <summary>On this camera (the main one; none for an orthographic one: the sun has no place on its screen).</summary>
        public void Attach(Camera camera)
        {
            if (camera == null || camera.orthographic)
            {
                Detach();
                return;
            }

            if (camera == _camera)
                return;

            Detach();
            _now = Share("RealLight sun glare: the share seen");
            _kept = Share("RealLight sun glare: the share kept");
            Build(_buffer, _cube, _material, _now, _kept, _shaftsBuilt ? ShaftHistory() : null);
            camera.AddCommandBuffer(At, _buffer);
            _camera = camera;
            _restart = true;
            Log.Msg("sun glare: on " + Where + " -- the sun's glow, " + SunGlare.RayCount + " rays and its lens ghosts, screened onto the finished picture " +
                    "x the share of its disc seen (" + SunGlare.VisibilitySamples + " points, eased over " + (SunGlare.EaseTime * 1000).ToString("F0") +
                    " ms); the sky's curve washed toward white from " + GameTonemap.WashFrom.ToString("F1") + " white card(s) where a channel nears the ceiling");
        }

        public void Detach()
        {
            Off();
            if (_camera != null)
            {
                try
                {
                    _camera.RemoveCommandBuffer(At, _buffer);
                }
                catch (Exception)
                {
                    // A camera destroyed with the city takes its buffers with it.
                }

                _camera = null;
                Log.Msg("sun glare: off");
            }

            _buffer.Clear();
            Release(ref _now);
            Release(ref _kept);
            Release(ref _shaftHistory);
            _shaftKept = false;
        }

        /// <summary>The shafts' kept mask (made at the first ask; sized to the render in onPreCull).</summary>
        private RenderTexture ShaftHistory()
        {
            if (_shaftHistory == null)
            {
                _shaftHistory = new RenderTexture(16, 16, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
                {
                    name = "RealLight sun shafts: the mask kept",
                    hideFlags = HideFlags.HideAndDontSave,
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                };
                _shaftHistory.Create();
                _shaftKept = false;
            }

            return _shaftHistory;
        }

        private static void Release(ref RenderTexture rt)
        {
            if (rt == null)
                return;
            rt.Release();
            UnityEngine.Object.Destroy(rt);
            rt = null;
        }

        /// <summary>
        /// This frame's sun: its colour, the strength (<see cref="SunGlare.Strength"/>), the rows' shares, the radius
        /// sampled (degrees: the disc's outer radius) and what the clouds must leave of the sky (SkyOverlay's cut). Where
        /// it stands is the shader's: the global _RLSunDir the sky sets.
        /// </summary>
        public void Set(Rgb colour, double strength, double rays, double flare, double sampleDeg)
        {
            _sampleDeg = Math.Max(0.05, sampleDeg);
            Rgb c = SunGlare.GlareColour(colour) * Math.Max(0.0, strength);
            bool on = strength > 0.0 && !double.IsNaN(strength) && !double.IsInfinity(strength);
            Shader.SetGlobalVector(IdColour, on ? new Vector4((float)c.R, (float)c.G, (float)c.B, 1f) : Vector4.zero);
            Shader.SetGlobalVector(IdRows, new Vector4((float)Math.Max(0.0, rays), (float)Math.Max(0.0, flare), SkyOverlay.DiscCutFrom, SkyOverlay.DiscCutTo));
        }

        /// <summary>
        /// The Cinematic look's wide skirt (2026-11-20: SunGlare.WideAt0 x SkyStyle; 0 none) and the sun shafts
        /// (<paramref name="shafts"/> = SunShafts, 0..SunGlare.ShaftsMost, 0 none: the buffer then holds none of their draws
        /// and their kept mask is let go) in the sun's colour x the glare's <paramref name="strength"/>. Call after <see cref="Set"/>.
        /// </summary>
        public void SetStyle(double wide, double shafts, Rgb sun, double strength)
        {
            Shader.SetGlobalVector(IdWide, wide > 0.0 ? new Vector4((float)wide, (float)SunGlare.WideScale, 0f, 0f) : Vector4.zero);
            bool on = shafts > 0.0 && strength > 0.0 && !double.IsNaN(strength) && !double.IsInfinity(strength);
            Rgb c = SunGlare.ShaftColour(sun) * (on ? strength : 0.0);
            Shader.SetGlobalVector(IdShaftsColour, new Vector4((float)c.R, (float)c.G, (float)c.B, 0f));
            Shader.SetGlobalVector(IdShafts, on
                ? new Vector4((float)(SunGlare.ShaftGain * Math.Min(SunGlare.ShaftsMost, shafts)), (float)SunGlare.ShaftMaskRadius, (float)SunGlare.ShaftDecay, (float)SunGlare.ShaftReach)
                : Vector4.zero);
            bool build = shafts > 0.0;
            if (build != _shaftsBuilt)
            {
                _shaftsBuilt = build;
                if (!build)
                    Release(ref _shaftHistory);
                _shaftKept = false;
                if (_now != null && _kept != null)
                    Build(_buffer, _cube, _material, _now, _kept, _shaftsBuilt ? ShaftHistory() : null);
            }
        }

        /// <summary>Whether the shafts' draws are in the buffer.</summary>
        public bool ShaftsBuilt
        {
            get { return _shaftsBuilt; }
        }

        /// <summary>
        /// The sky's wash round a bright sun (RealSky.cginc's RLSkyWash, GameTonemap.Wash): a level white card's scene
        /// luminance, the white the city is shown by; 0 (or anything not a positive number) turns it off.
        /// </summary>
        public static void SetWash(double card, double sunShare)
        {
            bool on = card > 1e-9 && !double.IsInfinity(card) && sunShare > 0.0;
            Shader.SetGlobalVector(IdWash, on
                ? new Vector4((float)(1.0 / card), (float)GameTonemap.WashFrom, (float)(1.0 / Math.Log(GameTonemap.WashTo / GameTonemap.WashFrom)), (float)Math.Min(1.0, sunShare))
                : Vector4.zero);
        }

        /// <summary>Nothing drawn (the buffer, if attached, adds 0); the share seen starts whole when drawn again.</summary>
        public void Off()
        {
            Shader.SetGlobalVector(IdColour, Vector4.zero);
            Shader.SetGlobalVector(IdShafts, Vector4.zero);
            Shader.SetGlobalVector(IdWide, Vector4.zero);
            _restart = true;
        }

        public void Destroy()
        {
            Detach();
            Camera.onPreCull -= _preCull;
            _buffer.Release();
            UnityEngine.Object.Destroy(_material);
            UnityEngine.Object.Destroy(_cube);
        }

        /// <summary>The screen's aspect, the radius sampled and this frame's ease weight, for the frame this camera draws.</summary>
        private void PreCull(Camera camera)
        {
            if (camera == null || camera != _camera)
                return;

            try
            {
                Transform t = camera.transform;
                bool cut = Vector3.Angle(t.forward, _lastForward) > CutDegrees || (t.position - _lastPosition).sqrMagnitude > CutMetres * CutMetres;
                bool lost = _now == null || _kept == null || !_now.IsCreated() || !_kept.IsCreated();
                if (lost)
                {
                    if (_now != null && !_now.IsCreated())
                        _now.Create();
                    if (_kept != null && !_kept.IsCreated())
                        _kept.Create();
                }

                bool restart = _restart || lost || cut || Time.frameCount - _lastFrame > 1;
                float weight = (float)SunGlare.EaseWeight(Time.unscaledDeltaTime, restart);
                Shader.SetGlobalVector(IdView, new Vector4(camera.aspect, (float)SampleRadius(camera.fieldOfView, _sampleDeg), weight, 0f));
                if (_shaftsBuilt && _shaftHistory != null)
                    KeepShafts(camera, restart);
                _restart = false;
                _lastFrame = Time.frameCount;
                _lastForward = t.forward;
                _lastPosition = t.position;
            }
            catch (Exception e)
            {
                Shader.SetGlobalVector(IdColour, Vector4.zero);
                Log.Warn("sun glare: nothing this frame -- " + e.Message);
            }
        }

        /// <summary>
        /// The shafts' kept mask for this render: sized to a quarter of the render (Dynamic Resolution / Lumina: the
        /// camera's target here), and how much of it this render takes (none after a restart or a new size, else by the
        /// camera's move: SunGlare.ShaftKeepWeight), with the turn from this render's view to the last one's (z ahead) and
        /// both projections' scales: the shader reads the kept mask where each pixel's direction was; and the sun's place on
        /// the screen before the TAA's jitter, which the blur is aimed at.
        /// </summary>
        private void KeepShafts(Camera camera, bool restart)
        {
            int w = Math.Max(1, camera.pixelWidth / 4), h = Math.Max(1, camera.pixelHeight / 4);
            bool resized = RenderSize.Fit(_shaftHistory, w, h);
            if (resized)
                RenderSize.Note("sun shafts' kept mask", camera, w, h);
            if (!_shaftHistory.IsCreated())
            {
                _shaftHistory.Create();
                resized = true;
            }

            Transform t = camera.transform;
            Matrix4x4 p = camera.projectionMatrix;
            var projection = new Vector2(p.m00, p.m11);
            double moved = _shaftKept ? (t.position - _shaftPosition).magnitude : 0.0;
            float keep = (float)SunGlare.ShaftKeepWeight(restart || resized || !_shaftKept, moved);
            Quaternion turn = _shaftKept ? Quaternion.Inverse(_shaftRotation) * t.rotation : Quaternion.identity;
            Vector2 before = _shaftKept ? _shaftProjection : projection;
            Shader.SetGlobalVector(IdShaftKeep, new Vector4(keep, projection.x, projection.y, 0f));
            Shader.SetGlobalVector(IdShaftKeepPrev, new Vector4(before.x, before.y, 0f, 0f));
            Shader.SetGlobalMatrix(IdShaftTurn, Matrix4x4.TRS(Vector3.zero, turn, Vector3.one));
            // The sun on the screen before the TAA jitters the projection (it does so in OnPreRender, after this): the radial
            // blur's lines aimed at it stay put under the jitter.
            Vector4 d = Shader.GetGlobalVector(IdSunDir);
            Vector3 toward = new Vector3(d.x, d.y + 1e-9f, d.z);
            Vector3 v = toward.sqrMagnitude > 1e-12f ? camera.WorldToViewportPoint(t.position + toward.normalized * 500f) : Vector3.zero;
            bool ahead = v.z > 0f && !float.IsNaN(v.x) && !float.IsNaN(v.y) && Mathf.Abs(v.x) < 1e4f && Mathf.Abs(v.y) < 1e4f;
            Shader.SetGlobalVector(IdShaftSun, ahead ? new Vector4(v.x, v.y, 1f, 0f) : Vector4.zero);
            _shaftRotation = t.rotation;
            _shaftPosition = t.position;
            _shaftProjection = projection;
            _shaftKept = true;
        }

        /// <summary>The radius sampled over the disc in frame heights, for a camera this many degrees high.</summary>
        public static double SampleRadius(double fieldOfViewDeg, double sampleDeg)
        {
            return Math.Tan(sampleDeg * Math.PI / 180.0) / (2.0 * Math.Tan(0.5 * Math.Max(1.0, fieldOfViewDeg) * Math.PI / 180.0));
        }
    }
}
