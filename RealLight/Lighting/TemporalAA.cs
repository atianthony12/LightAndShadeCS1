using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Lighting
{
    /// <summary>
    /// Light and Shade's anti-aliasing on the main camera (RealLight/Taa, step 10): temporal, as Render It!
    /// draws it through Unity's Post-processing Stack v1 (TaaComponent, PostProcessingBehaviour: MIT,
    /// (c) 2014-2017 Unity Technologies), with the author's settings (<see cref="Independence"/>).
    /// An image effect (<see cref="TaaEffect"/>) added after the camera's own -- after the picture and
    /// the air, before the tone, which keeps itself last. After the air, not before it as Render It!'s
    /// stack drew it: the air reads the jittered depth with a hard test for the sky, so its edge
    /// against the sky changed frame to frame after the history had smoothed it (a peer session's
    /// finding, 2026-10-25); the tone is colour alone. Each frame before culling the projection is moved by a sub-pixel of a Halton (2, 3)
    /// sequence of 8; after rendering it is the camera's own again; the picture is then solved
    /// against the history. While it is on, the game's SMAA is held off (it would smooth what the
    /// history then smooths again). Nothing of the game's is changed otherwise: detached, the
    /// component is gone and the SMAA as it was. The picture it gives (not its history) is then
    /// sharpened by AMD's contrast adaptive sharpening (FidelityFX CAS, the shader's pass 2), the
    /// setting Sharpening: the history's softness taken back where the contrast allows.
    /// The see-through queue is drawn un-jittered (see TaaEffect), the depth texture with the jitter:
    /// for that queue alone the depth texture is un-jittered too (<see cref="DepthUnjitter"/>).
    /// 0.1.3 (2026-12-13): the Quick settings' "SMAA + Temporal" (<see cref="Smaa"/>, the default) runs SMAA 1x (Jimenez et
    /// al.'s SMAA 2.8, the shader's passes 7-9) on each jittered frame and gives its picture to the solver: smoother edges where
    /// the history is thrown away (a car, which has no motion vectors here, a fast turn) and a calmer stipple, for a softer
    /// still picture (tools\test-taa-shader.ps1). Not the game's own "SMAA" component: that is an older, much smaller filter
    /// that sizes itself from the screen (wrong under Dynamic Resolution / Lumina) and copies the picture through 8-bit
    /// targets. And the solver reads its history by Catmull-Rom (<see cref="Filters"/>): sharper in motion, the same still.
    /// </summary>
    public sealed class TemporalAA
    {
        private static readonly int IdDepth = Shader.PropertyToID("_CameraDepthTexture");
        private static readonly int IdUnjittered = Shader.PropertyToID("_RLDepthUnjittered");

        /// <summary>
        /// The camera's depth texture is put back after the see-through queue by naming it
        /// (BuiltinRenderTextureType.Depth) on Direct3D 11 only, as it always was. Elsewhere it is copied
        /// before the queue (Taa pass 6) into a RenderTexture of our own (<see cref="_depthCopy"/>, fitted to
        /// each render in TaaEffect.OnPreCull) and that bound back. On OpenGL Core a global set in a command
        /// buffer to BuiltinRenderTextureType.Depth, OR to a temporary another buffer made, is IGNORED: the
        /// un-jittered copy stayed bound past the queue (the depth read after it 250..1200 x off; with a
        /// RenderTexture object 0). Unity 5.6 editor, tools	est-depth-unjitter.ps1, 2026-12-05. Metal never
        /// tried. The copy: one RFloat read and write a frame, and a picture-sized RFloat kept.
        /// </summary>
        public static bool RestoresByCopy(GraphicsDeviceType device)
        {
            return device != GraphicsDeviceType.Direct3D11;
        }
        /// <summary>CAS's negative lobe at its strongest (AMD's sharpness 1: -1/5); its default (sharpness 0, -1/8) is 62.5% of it.</summary>
        public const double StrongestLobe = 0.2;

        private readonly Material _material;
        private TaaEffect _effect;
        private Camera _camera;
        private bool _loggedUnsupported;
        private float _sharpenPeak;

        // The game's SMAA (ColossalFramework's) on this camera, held off while ours draws.
        private MonoBehaviour _smaa;
        private bool _smaaWasOn;

        // The same, held off with ours detached: the Quick settings' anti-aliasing "Off" (HoldGameOnly / GiveBackGame).
        private MonoBehaviour _gameSmaa;
        private bool _gameSmaaWasOn;
        private Camera _gameHeldOn;

        private float _movingBlend = (float)Independence.TaaMovingBlend;

        // SMAA before the solver (the Quick settings' "SMAA + Temporal") and the solver's filters (the hidden TaaFilters).
        private bool _smaaOn;
        private bool _filters = true;

        // FSR 3.1 in the solver's place (the Quick settings' "SMAA + FSR 3.1"), and said once where it cannot run.
        private bool _fsrOn, _loggedNoFsr;

        // FSR's three sliders, 0..1; the middle, the middle and 0 are AMD's own FSR.
        private double _fsrStrength = 0.5, _fsrMotion = 0.5, _fsrTrails;
        private readonly Texture2D _smaaArea, _smaaSearch;

        /// <summary>The camera asked for motion vectors before ours did (another effect's): left on when ours goes.</summary>
        private bool _motionWasOn;

        /// <summary>
        /// The depth un-jittered for the see-through queue (RealLight/Taa passes 3-5): before it
        /// (CameraEvent.BeforeForwardAlpha) the camera's depth read where the un-jittered see-through
        /// draws read it (TaaEffect sets the shift each frame) into a texture of its own, bound as
        /// _CameraDepthTexture AND written into the depth buffer; after it (AfterForwardAlpha) the
        /// camera's own depth texture bound again (off Direct3D 11 a copy of it, RestoresByCopy), written back
        /// into the depth buffer, the copies freed.
        /// Workshop 2722988384's lit interiors are additive soft planes a few centimetres in front of the
        /// facade (Custom/Particles/Additive (Soft)): faded by the depth texture behind them, and tested
        /// against the depth buffer. Read or tested a sub-pixel off on a slanted facade, that depth is
        /// centimetres to tens of centimetres off and the windows flickered: the texture far off (the
        /// fade), the buffer close up (the depth test: the texture alone left it, the author 10-30).
        /// tools\test-depth-unjitter.ps1 (2026-10-30), frame-to-frame spread of such a plane: 120 m off
        /// 100% / 63% (the two slopes) -> 0.25% / 0.24%, 25 m off with the plane 2 cm out 196% / 89% ->
        /// 0.12% / 0.08% (the texture alone 128% there), as steady as a jittered queue with the queue's
        /// far lamp glows left un-jittered. Unity binds its own depth texture again as the queue ends.
        /// </summary>
        private readonly CommandBuffer _depthUnjitter;
        private readonly CommandBuffer _depthBack;

        /// <summary>The camera's own depth copied before the queue and bound back after it, off Direct3D 11 (<see cref="RestoresByCopy"/>); null on it.</summary>
        private readonly RenderTexture _depthCopy;

        /// <summary>The whole target in clip space, for the depth buffer's writes (RealLight/Taa's VertClip).</summary>
        private readonly Mesh _clipQuad;

        private TemporalAA(Shader shader)
        {
            _material = new Material(shader) { name = "RealLightTaa", hideFlags = HideFlags.HideAndDontSave };

            _clipQuad = new Mesh { name = "RealLight clip quad", hideFlags = HideFlags.HideAndDontSave };
            _clipQuad.vertices = new[] { new Vector3(-1f, -1f, 0f), new Vector3(1f, -1f, 0f), new Vector3(-1f, 1f, 0f), new Vector3(1f, 1f, 0f) };
            _clipQuad.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            _clipQuad.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);

            if (RestoresByCopy(SystemInfo.graphicsDeviceType) && DepthUnjitter)
                _depthCopy = new RenderTexture(Screen.width, Screen.height, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear)
                {
                    name = "RealLight depth jittered copy",
                    filterMode = FilterMode.Point,
                    hideFlags = HideFlags.HideAndDontSave,
                };

            _depthUnjitter = new CommandBuffer { name = "RealLight depth un-jittered" };
            if (_depthCopy != null)
                _depthUnjitter.Blit(BuiltinRenderTextureType.CameraTarget, _depthCopy, _material, 6);

            _depthUnjitter.GetTemporaryRT(IdUnjittered, -1, -1, 0, FilterMode.Point, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
            _depthUnjitter.Blit(BuiltinRenderTextureType.CameraTarget, IdUnjittered, _material, 3);
            _depthUnjitter.SetGlobalTexture(IdDepth, IdUnjittered);
            // Back to the picture (the see-through queue draws into it) and the copy into its depth buffer.
            _depthUnjitter.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            _depthUnjitter.DrawMesh(_clipQuad, Matrix4x4.identity, _material, 0, 4);
            _depthBack = new CommandBuffer { name = "RealLight depth back" };
            _depthBack.SetGlobalTexture(IdDepth, _depthCopy != null ? new RenderTargetIdentifier(_depthCopy) : new RenderTargetIdentifier(BuiltinRenderTextureType.Depth));
            _depthBack.DrawMesh(_clipQuad, Matrix4x4.identity, _material, 0, 5);
            _depthBack.ReleaseTemporaryRT(IdUnjittered);

            SmaaTextures(out _smaaArea, out _smaaSearch);
        }

        /// <summary>
        /// SMAA's two lookup textures (Jimenez et al., MIT; tools\make-smaa-textures.ps1) from the DLL's raw bytes: the area
        /// (160 x 560, its R and G) filtered bilinear as SMAA reads it, the search (64 x 16, R) point. RGBA32, linear, no mips.
        /// Both null if a resource is missing (SMAA then stands down: <see cref="SmaaReady"/>).
        /// </summary>
        private static void SmaaTextures(out Texture2D area, out Texture2D search)
        {
            area = Lookup("RealLight.Resources.SmaaArea.bytes", 160, 560, 2, FilterMode.Bilinear, "RealLight SMAA area");
            search = Lookup("RealLight.Resources.SmaaSearch.bytes", 64, 16, 1, FilterMode.Point, "RealLight SMAA search");
            if (area == null || search == null)
            {
                Log.Warn("anti-aliasing: SMAA's lookup textures are missing from the DLL; SMAA + Temporal draws the temporal alone");
                if (area != null)
                    UnityEngine.Object.Destroy(area);
                if (search != null)
                    UnityEngine.Object.Destroy(search);
                area = search = null;
            }
        }

        private static Texture2D Lookup(string resource, int width, int height, int channels, FilterMode filter, string name)
        {
            byte[] raw;
            using (System.IO.Stream stream = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
            {
                if (stream == null)
                    return null;
                raw = new byte[stream.Length];
                int read = 0;
                while (read < raw.Length)
                {
                    int n = stream.Read(raw, read, raw.Length - read);
                    if (n <= 0)
                        break;
                    read += n;
                }

                if (read != width * height * channels)
                    return null;
            }

            var rgba = new byte[width * height * 4];
            for (int i = 0; i < width * height; i++)
            {
                rgba[i * 4] = raw[i * channels];
                rgba[i * 4 + 1] = channels > 1 ? raw[i * channels + 1] : (byte)0;
                rgba[i * 4 + 3] = 255;
            }

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, true)
            {
                name = name,
                filterMode = filter,
                wrapMode = TextureWrapMode.Clamp,
                anisoLevel = 0,
                hideFlags = HideFlags.HideAndDontSave,
            };
            texture.LoadRawTextureData(rgba);
            texture.Apply(false, true);
            return texture;
        }

        /// <summary>SMAA can draw: its lookup textures were made.</summary>
        /// <summary>
        /// SMAA's lookup textures are there and the shader has its passes: a bundle built before 0.1.3 (the Mac and Linux ones
        /// until the release builds every platform) has 7, and a Blit to a pass it lacks draws nothing.
        /// </summary>
        private bool SmaaReady
        {
            get { return _smaaArea != null && _smaaSearch != null && _material != null && _material.passCount > TaaEffect.SmaaBlendPass; }
        }

        /// <summary>The settings this holds handed to a new pass.</summary>
        private void Configure(TaaEffect effect)
        {
            effect.Material = _material;
            effect.DepthCopy = _depthCopy;
            effect.SharpenPeak = _sharpenPeak;
            effect.MovingBlend = _movingBlend;
            effect.Smaa = _smaaOn && SmaaReady;
            effect.SmaaArea = _smaaArea;
            effect.SmaaSearch = _smaaSearch;
            effect.Filters = _filters;
            effect.FsrOn = _fsrOn;
            effect.FsrStrength = _fsrStrength;
            effect.FsrMotion = _fsrMotion;
            effect.FsrTrails = _fsrTrails;
        }

        /// <summary>
        /// The Quick settings' "SMAA + Temporal" (true) or "Temporal" (false): SMAA 1x on each frame before the solver, at the
        /// render's size (Dynamic Resolution / Lumina's too), the picture's own format kept.
        /// </summary>
        public void Smaa(bool on)
        {
            if (on != _smaaOn)
                Log.Msg(on ? "anti-aliasing: SMAA (Jimenez et al.'s SMAA 1x, high preset) on each frame before the temporal solve" +
                             (SmaaReady ? "" : " -- NOT drawn: its lookup textures are missing or the shader bundle has no SMAA passes")
                           : "anti-aliasing: temporal alone (no SMAA before it)");
            _smaaOn = on;
            if (_effect != null)
                _effect.Smaa = on && SmaaReady;
        }

        /// <summary>The solver's filter (the hidden TaaFilters): the history by Catmull-Rom, or PPv1's bilinear read.</summary>
        public void Filters(bool on)
        {
            if (on != _filters)
                Log.Msg(on ? "anti-aliasing: the solver's history read by Catmull-Rom"
                           : "anti-aliasing: the solver's history read bilinear as PPv1's (TaaFilters off)");
            _filters = on;
            if (_effect != null)
                _effect.Filters = on;
        }

        /// <summary>
        /// FSR 3.1's upscaler at the render's own size ("Native AA") in place of the temporal solver (2026-12-20, the author: "SMAA +
        /// TAA is not enough on its own. Can we try FSR?"); docs/PLAN-fsr.md. Where it cannot run
        /// (<see cref="FsrShaders.Offered"/>) the solver draws.
        /// </summary>
        public void UseFsr(bool on)
        {
            bool can = on && FsrShaders.Offered;
            if (on && !can && !_loggedNoFsr)
            {
                _loggedNoFsr = true;
                Log.Msg("anti-aliasing: FSR 3.1 needs compute shaders on Direct3D 11 (Windows), OpenGL 4.3 (Linux) or Metal (Mac) (here " + SystemInfo.graphicsDeviceVersion + "): SMAA + temporal drawn instead");
            }

            if (can != _fsrOn)
                Log.Msg(can ? "anti-aliasing: AMD FSR 3.1 in the temporal solver's place, at the render's own size" : "anti-aliasing: FSR 3.1 off");
            _fsrOn = can;
            if (_effect != null)
                _effect.FsrOn = can;
        }

        /// <summary>
        /// FSR's sliders (2026-12-20, the author: "Can we give more control though, like intensity, sliders, etc.?"), each 0..1: how long
        /// it blends frames, how clear it keeps the picture in motion (both AMD's own at 0.5), how much it shortens trails (none at 0).
        /// </summary>
        public void TuneFsr(double strength, double motion, double trails)
        {
            if (strength != _fsrStrength || motion != _fsrMotion || trails != _fsrTrails)
                Log.Msg("anti-aliasing: FSR 3.1 tuned -- " + FsrTuning(strength, motion, trails));
            _fsrStrength = strength;
            _fsrMotion = motion;
            _fsrTrails = trails;
            if (_effect == null)
                return;
            _effect.FsrStrength = strength;
            _effect.FsrMotion = motion;
            _effect.FsrTrails = trails;
        }

        private static string FsrTuning(double strength, double motion, double trails)
        {
            return "strength " + strength.ToString("P0") + " (a new frame x" + Fsr.NewFrameAt(strength).ToString("F2") + " AMD's weight), clarity in motion " +
                   motion.ToString("P0") + " (history kept at " + Fsr.MotionFloorAt(motion).ToString("F2") + ", AMD's 0.15), trail removal " + trails.ToString("P0");
        }

        /// <summary>For the log: SMAA before the solver or not, and the filters.</summary>
        public string SmaaLine
        {
            get { return _fsrOn ? (_smaaOn && SmaaReady ? "SMAA + FSR 3.1" : "FSR 3.1") + ", " + FsrTuning(_fsrStrength, _fsrMotion, _fsrTrails) + (_effect != null && _effect.FsrFailed != null ? " STOOD DOWN (" + _effect.FsrFailed + "), the temporal solver drawn" : "") :
                         (_smaaOn && SmaaReady ? "SMAA + temporal" : "temporal alone") + (_filters ? ", history by Catmull-Rom" : ", history bilinear (PPv1)"); }
        }

        /// <summary>The depth un-jittered for the see-through queue is drawn (RFloat at the picture's size, a read of four texels a pixel).</summary>
        public static bool DepthUnjitter
        {
            get { return SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RFloat); }
        }

        /// <summary>Null when the shader is missing or unsupported here (logged by ShaderBundle): no anti-aliasing of Light and Shade's.</summary>
        public static TemporalAA Create()
        {
            Shader shader = ShaderBundle.Get(ShaderBundle.Taa);
            return shader != null ? new TemporalAA(shader) : null;
        }

        /// <summary>The engine can draw it: motion vectors and two targets at once (PPv1's own test).</summary>
        public static bool Supported
        {
            get { return SystemInfo.supportsMotionVectors && SystemInfo.supportedRenderTargetCount >= 2; }
        }

        public bool Attached
        {
            get { return _effect != null; }
        }

        /// <summary>Where it is attached, for the log.</summary>
        public string Where
        {
            get { return _effect != null && _camera != null ? "'" + _camera.name + "'" : "nowhere"; }
        }

        /// <summary>On this camera (the main one), after its image effects; moves over if the main camera changed.</summary>
        public void Attach(Camera camera)
        {
            if (camera == null || !Supported)
            {
                if (camera != null && !_loggedUnsupported)
                {
                    _loggedUnsupported = true;
                    Log.Warn("anti-aliasing: this graphics card gives no motion vectors or not two targets at once; Light and Shade's anti-aliasing stays off");
                }

                Detach();
                return;
            }

            if (camera == _camera && _effect != null)
            {
                HoldSmaa();

                // An image effect added since (the air at sunrise, a mod's) would draw over the
                // smoothed picture -- its edges jittered again: back after it (the history starts
                // again from this frame; the tone moves back last itself).
                string after = EffectAfter(camera, _effect);
                if (after == null)
                    return;

                UnityEngine.Object.Destroy(_effect);
                _effect = camera.gameObject.AddComponent<TaaEffect>();
                Configure(_effect);
                Log.Msg("anti-aliasing: back after the image effects, after " + after);
                return;
            }

            Detach();
            _camera = camera;
            _motionWasOn = (camera.depthTextureMode & DepthTextureMode.MotionVectors) != 0;
            camera.depthTextureMode |= DepthTextureMode.Depth | DepthTextureMode.MotionVectors;
            _effect = camera.gameObject.AddComponent<TaaEffect>();
            Configure(_effect);
            if (DepthUnjitter)
            {
                camera.AddCommandBuffer(CameraEvent.BeforeForwardAlpha, _depthUnjitter);
                camera.AddCommandBuffer(CameraEvent.AfterForwardAlpha, _depthBack);
            }
            HoldSmaa();
            Log.Msg("anti-aliasing: Light and Shade's (temporal: jitter " + Independence.TaaJitter.ToString("F2") + ", blending " +
                    Independence.TaaStillBlend.ToString("F2") + " still / " + Independence.TaaMovingBlend.ToString("F2") + " moving, sharpen " +
                    Independence.TaaSharpen.ToString("F2") + ") on '" + camera.name + "' after its image effects (" + Effects(camera) + ")" +
                    (_smaa != null ? "; the game's SMAA held off (it was " + (_smaaWasOn ? "on" : "off") + ")" : "") + "; " + SmaaLine + "; its picture " + SharpenLine +
                    (DepthUnjitter ? "; the depth texture and buffer un-jittered for the see-through queue (BeforeForwardAlpha / AfterForwardAlpha)" +
                     (_depthCopy != null ? ", the camera's depth bound back from a copy (" + SystemInfo.graphicsDeviceType + ")" : "") : "; no RFloat here: the see-through queue reads the jittered depth"));
        }

        /// <summary>The picture sharpened after the anti-aliasing or not; the strength a share of CAS's strongest lobe (0.625: AMD's default).</summary>
        public void Sharpen(bool on, double strength)
        {
            float peak = on ? -(float)StrongestLobe * Mathf.Clamp01((float)strength) : 0f;
            if (peak != _sharpenPeak)
                Log.Msg(peak < 0f
                    ? "anti-aliasing: its picture sharpened -- AMD's contrast adaptive sharpening (FidelityFX CAS) at " + (strength * 100).ToString("F0") +
                      "% of its strongest lobe (" + peak.ToString("F3") + "; AMD's default 63%, -0.125), its history left soft"
                    : "anti-aliasing: its picture not sharpened");
            _sharpenPeak = peak;
            if (_effect != null)
                _effect.SharpenPeak = peak;
        }

        /// <summary>
        /// The Quick settings' "clearer in motion" (0..1, Settings.AntialiasingMotion): the history's blend while the picture moves,
        /// from Independence.TaaMovingBlend (0, as before) down to Settings.TaaClearestMovingBlend (1). The still blend is kept.
        /// </summary>
        public void Motion(double clarity)
        {
            double c = System.Math.Max(0.0, System.Math.Min(1.0, clarity));
            float blend = (float)(Independence.TaaMovingBlend + (Settings.TaaClearestMovingBlend - Independence.TaaMovingBlend) * c);
            if (Mathf.Abs(blend - _movingBlend) > 1e-5f)
                Log.Msg("anti-aliasing: its history blend while moving " + blend.ToString("F3") + " (still " + Independence.TaaStillBlend.ToString("F3") +
                        "; Quick settings' clearer in motion " + (c * 100).ToString("F0") + "%)");
            _movingBlend = blend;
            if (_effect != null)
                _effect.MovingBlend = blend;
        }

        /// <summary>
        /// The Quick settings' anti-aliasing "Off": the game's SMAA held off with ours detached (call <see cref="Detach"/> first:
        /// one holder of the SMAA at a time). <see cref="GiveBackGame"/> puts it as it was.
        /// </summary>
        public void HoldGameOnly(Camera camera)
        {
            if (camera == null)
            {
                GiveBackGame();
                return;
            }

            if (_gameHeldOn != camera)
            {
                GiveBackGame();
                _gameHeldOn = camera;
                _gameSmaa = null;
                foreach (MonoBehaviour b in camera.GetComponents<MonoBehaviour>())
                {
                    if (b != null && b.GetType().Name == "SMAA")
                    {
                        _gameSmaa = b;
                        _gameSmaaWasOn = b.enabled;
                        break;
                    }
                }

                Log.Msg("anti-aliasing: none (Quick settings): " + (_gameSmaa == null ? "the camera has no SMAA" :
                        "the game's SMAA held off (it was " + (_gameSmaaWasOn ? "on" : "off") + ")"));
            }

            if (_gameSmaa != null && _gameSmaa.enabled)
            {
                // The game's options switched it on since: on again when we let go.
                _gameSmaaWasOn = true;
                _gameSmaa.enabled = false;
            }
        }

        /// <summary>The game's SMAA as it was before <see cref="HoldGameOnly"/>; nothing when not held.</summary>
        public void GiveBackGame()
        {
            if (_gameHeldOn == null && _gameSmaa == null)
                return;

            if (_gameSmaa != null && _gameSmaaWasOn)
                _gameSmaa.enabled = true;
            Log.Msg("anti-aliasing: no longer none" + (_gameSmaa != null && _gameSmaaWasOn ? " (the game's SMAA on again)" : ""));
            _gameSmaa = null;
            _gameSmaaWasOn = false;
            _gameHeldOn = null;
        }

        /// <summary>For the log: the sharpening as it stands.</summary>
        public string SharpenLine
        {
            get { return _sharpenPeak < 0f ? "sharpened (CAS lobe " + _sharpenPeak.ToString("F3") + ")" : "not sharpened"; }
        }

        public void Detach()
        {
            if (_camera == null && _effect == null)
                return;

            // A camera destroyed with the city takes the component with it (Unity's null). Disabled
            // first: Destroy waits for the frame's end, and its OnPreCull would ask for the motion
            // vectors again on the way.
            if (_effect != null)
            {
                _effect.enabled = false;
                UnityEngine.Object.Destroy(_effect);
            }

            if (_smaa != null && _smaaWasOn)
                _smaa.enabled = true;

            if (_camera != null)
            {
                _camera.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha, _depthUnjitter);
                _camera.RemoveCommandBuffer(CameraEvent.AfterForwardAlpha, _depthBack);
            }

            // The motion vectors are a pass of their own every frame: off again unless the camera
            // had them before (its depth texture stays: the game's own effects read it).
            bool motionOff = _camera != null && !_motionWasOn && (_camera.depthTextureMode & DepthTextureMode.MotionVectors) != 0;
            if (motionOff)
                _camera.depthTextureMode &= ~DepthTextureMode.MotionVectors;

            _smaa = null;
            _effect = null;
            _camera = null;
            Log.Msg("anti-aliasing: Light and Shade's off" + (_smaaWasOn ? " (the game's SMAA on again)" : "") +
                    (motionOff ? "; the camera's motion vectors off again" : ""));
            _smaaWasOn = false;
        }

        public void Destroy()
        {
            Detach();
            GiveBackGame();
            _depthUnjitter.Release();
            _depthBack.Release();
            if (_depthCopy != null)
            {
                _depthCopy.Release();
                UnityEngine.Object.Destroy(_depthCopy);
            }

            UnityEngine.Object.Destroy(_clipQuad);
            UnityEngine.Object.Destroy(_material);
            if (_smaaArea != null)
                UnityEngine.Object.Destroy(_smaaArea);
            if (_smaaSearch != null)
                UnityEngine.Object.Destroy(_smaaSearch);
        }

        private void HoldSmaa()
        {
            if (_smaa == null)
            {
                foreach (MonoBehaviour b in _camera.GetComponents<MonoBehaviour>())
                {
                    if (b != null && b.GetType().Name == "SMAA")
                    {
                        _smaa = b;
                        _smaaWasOn = b.enabled;
                        break;
                    }
                }
            }

            if (_smaa != null && _smaa.enabled)
            {
                // The game's options switched it on since: on again when ours goes.
                _smaaWasOn = true;
                _smaa.enabled = false;
            }
        }

        /// <summary>The first enabled image effect after ours on the camera, the tone by the sun aside (it keeps itself last), or null.</summary>
        private static string EffectAfter(Camera camera, TaaEffect ours)
        {
            bool seen = false;
            foreach (MonoBehaviour b in camera.GetComponents<MonoBehaviour>())
            {
                if (b == ours)
                    seen = true;
                // The lens (LensEffect) comes after the anti-aliasing on purpose: it is not one that moves it.
                else if (seen && b != null && b.enabled && !(b is ToneEffect) && !(b is LensEffect) && IsEffect(b))
                    return b.GetType().Name;
            }

            return null;
        }

        private static bool IsEffect(MonoBehaviour b)
        {
            return b.GetType().GetMethod("OnRenderImage", System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic) != null;
        }

        /// <summary>The camera's image effects in their order (the behaviours with an OnRenderImage), enabled or not.</summary>
        private static string Effects(Camera camera)
        {
            var names = new List<string>();
            foreach (MonoBehaviour b in camera.GetComponents<MonoBehaviour>())
            {
                if (b != null && IsEffect(b))
                    names.Add(b.GetType().Name + (b.enabled ? "" : " (off)"));
            }

            return string.Join(", ", names.ToArray());
        }
    }

    /// <summary>
    /// The pass itself (PPv1's TaaComponent, as PostProcessingBehaviour drives it): the jitter before
    /// culling, the camera's own projection back after rendering, the picture solved against the
    /// history in between.
    /// </summary>
    public sealed class TaaEffect : MonoBehaviour
    {
        private static readonly int IdJitter = Shader.PropertyToID("_Jitter");
        private static readonly int IdSharpen = Shader.PropertyToID("_SharpenParameters");
        private static readonly int IdBlend = Shader.PropertyToID("_FinalBlendParameters");
        private static readonly int IdHistory = Shader.PropertyToID("_HistoryTex");
        private static readonly int IdMainTex = Shader.PropertyToID("_MainTex");
        private static readonly int IdSharpenPeak = Shader.PropertyToID("_RLSharpenPeak");
        private static readonly int IdDepthUnjitter = Shader.PropertyToID("_RLDepthUnjitter");
        private static readonly int IdOwn = Shader.PropertyToID("_RLTaaOwn");
        private static readonly int IdOwnPrev = Shader.PropertyToID("_RLTaaOwnPrev");
        private static readonly int IdReproject = Shader.PropertyToID("_RLTaaReproject");
        private static readonly int IdCars = Shader.PropertyToID("_RLCars");
        private static readonly int IdCarDepth = Shader.PropertyToID("_RLCarDepth");
        private static readonly int IdCarView = Shader.PropertyToID("_RLCarView");
        private static readonly int IdCarViewBefore = Shader.PropertyToID("_RLCarViewBefore");
        private static readonly int IdCarProj = Shader.PropertyToID("_RLCarProj");
        private static readonly int IdCarSize = Shader.PropertyToID("_RLCarSize");
        private static readonly int IdFilters = Shader.PropertyToID("_RLTaaFilters");
        private static readonly int IdSmaaMetrics = Shader.PropertyToID("_SmaaMetrics");
        private static readonly int IdSmaaArea = Shader.PropertyToID("_SmaaArea");
        private static readonly int IdSmaaSearch = Shader.PropertyToID("_SmaaSearch");
        private static readonly int IdSmaaBlend = Shader.PropertyToID("_SmaaBlend");

        /// <summary>The shader's passes for SMAA: the edges, the blending weights, the blend.</summary>
        public const int SmaaEdgesPass = 7, SmaaWeightsPass = 8, SmaaBlendPass = 9;

        // The last render's camera, for the camera's own motion (OwnMotion).
        private Matrix4x4 _lastView;
        private Vector2 _lastProj;
        private bool _lastValid;
        private bool _loggedOwn;

        // PPv1's: 8 samples of the Halton (2, 3) sequence; the motion's weight in the blend.
        private const int SampleCount = 8;
        private const float MotionAmplification = 100f * 60f;

        public Material Material;

        /// <summary>TemporalAA's copy of the camera's depth (off Direct3D 11), at this render's size; null on Direct3D 11.</summary>
        public RenderTexture DepthCopy;

        /// <summary>CAS's negative lobe for the picture (pass 2), below 0; 0: not sharpened (the pass skipped).</summary>
        public float SharpenPeak;

        /// <summary>The history's blend while the picture moves (Quick settings' "clearer in motion"); Independence's by default.</summary>
        public float MovingBlend = (float)Independence.TaaMovingBlend;

        /// <summary>SMAA 1x on the frame before the solver (passes 7-9), with its lookup textures.</summary>
        public bool Smaa;
        public Texture2D SmaaArea, SmaaSearch;

        /// <summary>The solver's filter: the history read by Catmull-Rom; false = PPv1's bilinear read.</summary>
        public bool Filters = true;

        /// <summary>FSR 3.1 in the solver's place.</summary>
        public bool FsrOn;

        /// <summary>FSR's sliders (TemporalAA.TuneFsr), 0..1.</summary>
        public double FsrStrength = 0.5, FsrMotion = 0.5, FsrTrails;

        /// <summary>Why FSR gave up in this city, or null.</summary>
        public string FsrFailed { get; private set; }

        // FSR, what it reads beside the picture, what it writes; this render's jitter as it wants it.
        private Fsr _fsr;
        private FsrCheck _fsrCheck; // off Direct3D 11
        private bool _fsrChecked;
        private Material _fsrInputs;
        private RenderTexture _fsrMotion, _fsrDepth, _fsrOutput;
        private Vector2 _fsrJitter;
        private bool _fsrNow;
        private int _fsrResized;
        private Vector4 _own, _ownPrev;

        // The moving vehicles' motion (VehicleMotion): the boxes, the frame last drawn, this render's camera and the one before it.
        private ComputeBuffer _cars;
        private int _carsFrame = -1;
        private Matrix4x4 _viewNow, _viewBefore;
        private Vector2 _projNow, _projBefore;
        private Vector3 _eyeNow, _eyeBefore;
        private bool _beforeValid;
        private Matrix4x4 _reproject = Matrix4x4.identity;

        private readonly RenderBuffer[] _targets = new RenderBuffer[2];
        private Camera _camera;
        private RenderTexture _history;
        private int _sample;
        private bool _jittered;

        private void OnPreCull()
        {
            if (_camera == null)
                _camera = GetComponent<Camera>();
            if (_camera == null || Material == null)
                return;

            // Motion vectors arrive a frame after they are asked for; asked every frame, as PPv1 does.
            _camera.depthTextureMode |= DepthTextureMode.Depth | DepthTextureMode.MotionVectors;
        }

        /// <summary>
        /// The jitter AFTER the culling (2026-12-09; PPv1 jitters in OnPreCull, as this did): Unity fits the sun's shadow
        /// cascades to the camera during the culling, and fitted to the jittered one they moved by a shadow texel in 2 of
        /// the 8 jitter steps -- every shadow flickered with the game paused and the camera still (the author's clips: spots
        /// in the shade changing twice every 8 frames; gone in game with the jitter off, and with it here).
        /// </summary>
        private void OnPreRender()
        {
            if (_camera == null || Material == null)
                return;

            // FSR's own jitter is centred on the pixel, and it is told where the PICTURE went: the opposite of the projection's offset.
            _fsrNow = FsrOn && FsrFailed == null && !_camera.orthographic;
            if (!_fsrNow)
                ReleaseFsr();
            if (!FsrOn)
            {
                // Chosen again later, it tries again.
                FsrFailed = null;
                _fsrResized = 0;
            }

            _fsrJitter = Fsr.JitterAt(_sample, SampleCount);
            Vector2 jitter = _fsrNow ? -_fsrJitter
                : new Vector2(Halton(_sample & 1023, 2), Halton(_sample & 1023, 3)) * (float)Independence.TaaJitter;
            if (++_sample >= SampleCount)
                _sample = 0;

            _camera.nonJitteredProjectionMatrix = _camera.projectionMatrix;
            Performance.ImtDecals.Pixel = _camera.orthographic ? 0f : Performance.ImtDecals.PixelAt1M(_camera.projectionMatrix.m11, _camera.pixelHeight);
            OwnMotion(_camera.projectionMatrix);
            _camera.projectionMatrix = _camera.orthographic ? Orthographic(_camera, jitter) : Perspective(_camera, jitter);
            // Transparents NOT jittered (PPv1's). Tried jittered on 2026-10-29 for Workshop 2722988384's
            // flickering windows (its lit interiors are additive particles behind the glass): every far
            // lamp's glow sprite is smaller than a pixel, so jittered it hit a pixel in some frames and
            // missed in others, and the history made each hit a flash fading out -- distant street
            // lights "lighting up then dimming" (the author, the same evening). Still they stay.
            _camera.useJitteredProjectionMatrixForTransparentRendering = false;
            _jittered = true;

            jitter.x /= _camera.pixelWidth;
            jitter.y /= _camera.pixelHeight;
            Material.SetVector(IdJitter, jitter);
            // The depth for the see-through queue read back by the jitter (TemporalAA.DepthUnjitter):
            // drawn jittered, the depth at uv is the un-jittered one at uv + jitter.
            Shader.SetGlobalVector(IdDepthUnjitter, new Vector4(-jitter.x, -jitter.y, _camera.pixelWidth, _camera.pixelHeight));
            if (DepthCopy != null && RenderSize.Fit(DepthCopy, _camera.pixelWidth, _camera.pixelHeight))
                RenderSize.Note("depth copy", _camera, _camera.pixelWidth, _camera.pixelHeight);
        }

        /// <summary>
        /// The camera's own motion in place of Unity's motion vectors while the camera is DISABLED and
        /// rendered by hand (Dynamic Resolution, Lumina's dynamic resolution / SSAA: GameCamera). Unity
        /// moves a camera's previous matrices on only for enabled cameras: under those mods its vectors
        /// stay stale (-0.6, -58.6 px of 320 x 180 with the camera still, every frame; the Unity 5.6
        /// editor in play mode, Editor/MotionVectorProbe.cs, 2026-12-03), so the history was read from
        /// elsewhere, clipped away every frame, and the raw jitter shown sharpened: the whole picture
        /// flickered (the author, 2026-12-03). The shader works the motion out from the depth and the
        /// last render's camera (an earlier render this frame when both mods run: no motion between).
        /// Called each render with the un-jittered projection.
        /// </summary>
        private void OwnMotion(Matrix4x4 projection)
        {
            Transform t = _camera.transform;
            Matrix4x4 view = Matrix4x4.TRS(t.position, t.rotation, Vector3.one).inverse; // z ahead
            var proj = new Vector2(projection.m00, projection.m11);
            bool own = !_camera.enabled && !_camera.orthographic;
            if (own && _lastValid)
            {
                _reproject = _lastView * view.inverse;
                _own = new Vector4(1f, proj.x, proj.y, 0f);
                _ownPrev = new Vector4(_lastProj.x, _lastProj.y, 0f, 0f);
                Material.SetMatrix(IdReproject, _reproject);
                Material.SetVector(IdOwnPrev, _ownPrev);
            }
            else
            {
                _own = Vector4.zero;
            }

            Material.SetVector(IdOwn, _own);

            if (own != _loggedOwn)
            {
                _loggedOwn = own;
                Log.Msg(own
                    ? "anti-aliasing: '" + _camera.name + "' is rendered by another mod (Dynamic Resolution or Lumina): its history follows the camera's own motion " +
                      "(from the depth and the last render), Unity's motion vectors being stale for a camera drawn that way"
                    : "anti-aliasing: '" + _camera.name + "' draws itself again: its history follows Unity's motion vectors");
            }

            _beforeValid = _lastValid;
            _viewBefore = _lastView;
            _projBefore = _lastProj;
            _eyeBefore = _eyeNow;
            _viewNow = view;
            _projNow = proj;
            _eyeNow = t.position;
            _lastView = view;
            _lastProj = proj;
            _lastValid = true;
        }

        private void OnPostRender()
        {
            if (_jittered && _camera != null)
            {
                _camera.ResetProjectionMatrix();
                _jittered = false;
            }
        }

        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            if (Material == null || _camera == null)
            {
                Graphics.Blit(source, destination);
                return;
            }

            // SMAA on this (jittered) frame first; the solver then takes SMAA's picture as the frame.
            RenderTexture smoothed = Smaa && SmaaArea != null && SmaaSearch != null ? SmaaFrame(Material, source, SmaaArea, SmaaSearch) : null;
            RenderTexture frame = smoothed != null ? smoothed : source;
            if (_fsrNow && RunFsr(frame, destination))
            {
                if (smoothed != null)
                    RenderTexture.ReleaseTemporary(smoothed);
                return;
            }

            Material.SetVector(IdFilters, Filters ? new Vector4(1f, 0f, 0f, 0f) : Vector4.zero);

            if (_history == null || _history.width != source.width || _history.height != source.height)
            {
                if (_history != null)
                    RenderTexture.ReleaseTemporary(_history);

                _history = RenderTexture.GetTemporary(source.width, source.height, 0, source.format);
                _history.name = "RealLight TAA history";
                Graphics.Blit(frame, _history, Material, 1);
            }

            Material.SetVector(IdSharpen, new Vector4((float)Independence.TaaSharpen, 0f, 0f, 0f));
            // The shader clamps the weight between the two, so a moving blend above the still one would read as the still one.
            float still = (float)Independence.TaaStillBlend;
            Material.SetVector(IdBlend, new Vector4(still, Mathf.Min(MovingBlend, still), MotionAmplification, 0f));
            Material.SetTexture(IdMainTex, frame);
            Material.SetTexture(IdHistory, _history);

            // PPv1 writes the picture and the next history in one pass, two targets; the picture to a
            // texture of its own first when there is no destination texture (the screen) or when it
            // is sharpened on its way there (the history never is: CAS's ring would build up in it).
            bool sharpen = SharpenPeak < 0f;
            RenderTexture next = RenderTexture.GetTemporary(source.width, source.height, 0, source.format);
            next.name = "RealLight TAA history";
            RenderTexture output = destination != null && !sharpen ? destination : RenderTexture.GetTemporary(source.width, source.height, 0, source.format);

            _targets[0] = output.colorBuffer;
            _targets[1] = next.colorBuffer;
            Graphics.SetRenderTarget(_targets, source.depthBuffer);
            DrawQuad(Material, 0);

            if (sharpen)
            {
                Material.SetFloat(IdSharpenPeak, SharpenPeak);
                Graphics.Blit(output, destination, Material, 2);
                RenderTexture.ReleaseTemporary(output);
            }
            else if (destination == null)
            {
                Graphics.Blit(output, (RenderTexture)null);
                RenderTexture.ReleaseTemporary(output);
            }

            RenderTexture.ReleaseTemporary(_history);
            _history = next;
            if (smoothed != null)
                RenderTexture.ReleaseTemporary(smoothed);
        }

        /// <summary>
        /// The frame through FSR and, sharpened or not, on its way. False: it failed or stood down, and the solver draws from now on.
        /// </summary>
        private bool RunFsr(RenderTexture frame, RenderTexture destination)
        {
            int w = frame.width, h = frame.height;
            try
            {
                if (_fsr == null)
                {
                    Shader inputs = FsrShaders.Inputs;
                    if (inputs == null)
                        throw new System.InvalidOperationException("its input shader is missing or not supported by this graphics card");
                    _fsr = new Fsr(FsrShaders.Get, false);
                    _fsrCheck = Fsr.Portable ? new FsrCheck() : null;
                    _fsrChecked = false;
                    VehicleMotion.Wanted = true;
                    _fsrInputs = new Material(inputs) { name = "RealLightFsrInputs", hideFlags = HideFlags.HideAndDontSave };
                }

                // Two mods rendering the camera at two sizes a frame would have some 600 MB (at 4K) made again each time: the solver, then.
                bool fits = _fsrOutput != null && _fsrOutput.width == w && _fsrOutput.height == h &&
                            _fsrOutput.IsCreated() && _fsrMotion.IsCreated() && _fsrDepth.IsCreated();
                _fsrResized = fits ? Mathf.Max(0, _fsrResized - 1) : _fsrResized + 60;
                if (_fsrResized > 600)
                    throw new System.InvalidOperationException("the render's size keeps changing");
                if (!fits)
                {
                    DropFsrTextures();
                    _fsrMotion = FsrTexture("motion in", w, h, RenderTextureFormat.RGHalf, false);
                    _fsrDepth = FsrTexture("depth in", w, h, RenderTextureFormat.RFloat, false);
                    _fsrOutput = FsrTexture("picture", w, h, RenderTextureFormat.ARGBHalf, true);
                    RenderSize.Note("FSR 3.1", _camera, w, h);
                }

                if (_history != null)
                    RenderTexture.ReleaseTemporary(_history);
                _history = null;

                _fsrInputs.SetVector(IdOwn, _own);
                _fsrInputs.SetVector(IdOwnPrev, _ownPrev);
                _fsrInputs.SetMatrix(IdReproject, _reproject);
                _targets[0] = _fsrMotion.colorBuffer;
                _targets[1] = _fsrDepth.colorBuffer;
                Graphics.SetRenderTarget(_targets, _fsrMotion.depthBuffer);
                DrawQuad(_fsrInputs, 0);
                CarMotion(w, h);

                var f = new Fsr.Frame
                {
                    Color = frame,
                    Depth = _fsrDepth,
                    Motion = _fsrMotion,
                    Output = _fsrOutput,
                    Reset = !fits,
                    Jitter = _fsrJitter,
                    Near = _camera.nearClipPlane,
                    Far = _camera.farClipPlane,
                    FieldOfView = _camera.fieldOfView,
                    Seconds = Time.unscaledDeltaTime,
                };
                _fsr.NewFrame = Fsr.NewFrameAt(FsrStrength);
                _fsr.MotionFloor = Fsr.MotionFloorAt(FsrMotion);
                _fsr.Narrow = (float)FsrTrails;
                _fsr.Run(ref f);

                if (_fsrCheck != null)
                {
                    if (!fits)
                        _fsrCheck.Restart();
                    if (!_fsrCheck.Good(frame, _fsrOutput))
                        throw new System.InvalidOperationException("its picture is not the frame's (" + _fsrCheck.Off.ToString("P0") + " off)");
                    if (!_fsrChecked && _fsrCheck.Off >= 0f && _fsrCheck.Off <= FsrCheck.Most)
                    {
                        _fsrChecked = true;
                        Log.Msg("anti-aliasing: FSR 3.1's picture checked against the frame: " + _fsrCheck.Off.ToString("P1") + " off, as it should be (" + SystemInfo.graphicsDeviceVersion + ")");
                    }
                }
            }
            catch (System.Exception e)
            {
                FsrFailed = e.Message;
                _fsrNow = false;
                // A failure inside Fsr.Run can leave the motion target or a compute scratch texture
                // bound. Unity warns if ReleaseFsr releases the active target. The solver draws next.
                RenderTexture.active = destination;
                ReleaseFsr();
                Log.Warn("anti-aliasing: FSR 3.1 stands down until it is chosen again or the next city -- " + e.Message + "; the temporal solver draws");
                return false;
            }

            if (SharpenPeak < 0f)
            {
                Material.SetFloat(IdSharpenPeak, SharpenPeak);
                Graphics.Blit(_fsrOutput, destination, Material, 2);
            }
            else
            {
                Graphics.Blit(_fsrOutput, destination);
            }

            return true;
        }

        /// <summary>
        /// The moving vehicles' own motion over the camera's (<see cref="VehicleMotion"/>): one draw call, a box each. A second render
        /// of the same frame (Dynamic Resolution and Lumina together) has the first one's cars where they were: none.
        /// </summary>
        private void CarMotion(int w, int h)
        {
            bool fresh = VehicleMotion.Frame != _carsFrame;
            _carsFrame = VehicleMotion.Frame;
            int count = VehicleMotion.Count;
            if (!fresh || count == 0 || !_beforeValid)
                return;

            VehicleMotion.Box[] boxes = VehicleMotion.From(_eyeNow, _eyeBefore);
            if (_cars == null || _cars.count < boxes.Length)
            {
                if (_cars != null)
                    _cars.Release();
                _cars = new ComputeBuffer(boxes.Length, VehicleMotion.Stride);
            }

            _cars.SetData(boxes);
            _fsrInputs.SetBuffer(IdCars, _cars);
            _fsrInputs.SetTexture(IdCarDepth, _fsrDepth);
            _fsrInputs.SetMatrix(IdCarView, _viewNow);
            _fsrInputs.SetMatrix(IdCarViewBefore, _viewBefore);
            _fsrInputs.SetVector(IdCarProj, new Vector4(_projNow.x, _projNow.y, _projBefore.x, _projBefore.y));
            _fsrInputs.SetVector(IdCarSize, new Vector4(w, h, 1f / w, 1f / h));
            Graphics.SetRenderTarget(_fsrMotion);
            _fsrInputs.SetPass(1);
            Graphics.DrawProcedural(MeshTopology.Triangles, 36, count);
        }

        private static RenderTexture FsrTexture(string name, int w, int h, RenderTextureFormat format, bool written)
        {
            var t = new RenderTexture(w, h, 0, format, RenderTextureReadWrite.Linear)
            {
                name = "RealLight FSR " + name,
                enableRandomWrite = written,
                filterMode = written ? FilterMode.Bilinear : FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            // Not made (the graphics card's memory full): FSR stands down (RunFsr's catch), the solver draws.
            if (!t.Create())
            {
                DestroyImmediate(t);
                throw new System.InvalidOperationException("its texture '" + name + "' (" + w + " x " + h + ") could not be made");
            }

            return t;
        }

        private void DropFsrTextures()
        {
            foreach (RenderTexture t in new[] { _fsrMotion, _fsrDepth, _fsrOutput })
            {
                if (t == null)
                    continue;
                t.Release();
                Destroy(t);
            }

            _fsrMotion = _fsrDepth = _fsrOutput = null;
        }

        private void ReleaseFsr()
        {
            if (_fsr == null && _fsrInputs == null)
                return;
            if (_fsr != null)
                _fsr.Release();
            _fsr = null;
            if (_fsrCheck != null)
                _fsrCheck.Release();
            _fsrCheck = null;
            DropFsrTextures();
            if (_cars != null)
                _cars.Release();
            _cars = null;
            VehicleMotion.Wanted = false;
            if (_fsrInputs != null)
                Destroy(_fsrInputs);
            _fsrInputs = null;
        }

        /// <summary>
        /// SMAA 1x (Jimenez et al. 2012, SMAA 2.8's three passes) on a frame at its own size (the render's: Dynamic Resolution's
        /// and Lumina's too, never the screen's): the edges and the blending weights in 8-bit linear targets, the blend into
        /// the frame's own format (values over 1 kept). Returns a temporary the caller releases.
        /// </summary>
        public static RenderTexture SmaaFrame(Material material, RenderTexture source, Texture2D area, Texture2D search)
        {
            int w = source.width, h = source.height;
            material.SetVector(IdSmaaMetrics, new Vector4(1f / w, 1f / h, w, h));
            material.SetTexture(IdSmaaArea, area);
            material.SetTexture(IdSmaaSearch, search);

            RenderTexture edges = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            edges.filterMode = FilterMode.Bilinear;
            edges.name = "RealLight SMAA edges";
            Graphics.Blit(source, edges, material, SmaaEdgesPass);

            RenderTexture weights = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            weights.filterMode = FilterMode.Bilinear;
            weights.name = "RealLight SMAA weights";
            Graphics.Blit(edges, weights, material, SmaaWeightsPass);
            RenderTexture.ReleaseTemporary(edges);

            RenderTexture smoothed = RenderTexture.GetTemporary(w, h, 0, source.format);
            smoothed.filterMode = FilterMode.Bilinear;
            smoothed.name = "RealLight SMAA picture";
            material.SetTexture(IdSmaaBlend, weights);
            Graphics.Blit(source, smoothed, material, SmaaBlendPass);
            RenderTexture.ReleaseTemporary(weights);
            return smoothed;
        }

        private void OnDisable()
        {
            if (_jittered && _camera != null)
                _camera.ResetProjectionMatrix();
            _jittered = false;
            Performance.ImtDecals.Pixel = 0f;

            if (_camera != null)
                _camera.useJitteredProjectionMatrixForTransparentRendering = true;

            if (_history != null)
                RenderTexture.ReleaseTemporary(_history);
            _history = null;
            ReleaseFsr();
            _fsrResized = 0;
            _sample = 0;
            _lastValid = false;
        }

        /// <summary>PPv1's GraphicsUtils.Blit: a full-screen quad into whatever targets are set.</summary>
        private static void DrawQuad(Material material, int pass)
        {
            GL.PushMatrix();
            GL.LoadOrtho();
            material.SetPass(pass);
            GL.Begin(GL.TRIANGLE_STRIP);
            GL.TexCoord2(0f, 0f); GL.Vertex3(0f, 0f, 0.1f);
            GL.TexCoord2(1f, 0f); GL.Vertex3(1f, 0f, 0.1f);
            GL.TexCoord2(0f, 1f); GL.Vertex3(0f, 1f, 0.1f);
            GL.TexCoord2(1f, 1f); GL.Vertex3(1f, 1f, 0.1f);
            GL.End();
            GL.PopMatrix();
        }

        private static float Halton(int index, int radix)
        {
            float result = 0f;
            float fraction = 1f / radix;
            while (index > 0)
            {
                result += (index % radix) * fraction;
                index /= radix;
                fraction /= radix;
            }

            return result;
        }

        /// <summary>PPv1's (after Playdead's): the camera's frustum moved by the jitter, in pixels.</summary>
        private static Matrix4x4 Perspective(Camera camera, Vector2 offset)
        {
            float vertical = Mathf.Tan(0.5f * Mathf.Deg2Rad * camera.fieldOfView);
            float horizontal = vertical * camera.aspect;
            float near = camera.nearClipPlane, far = camera.farClipPlane;

            offset.x *= horizontal / (0.5f * camera.pixelWidth);
            offset.y *= vertical / (0.5f * camera.pixelHeight);

            float left = (offset.x - horizontal) * near;
            float right = (offset.x + horizontal) * near;
            float top = (offset.y + vertical) * near;
            float bottom = (offset.y - vertical) * near;

            var m = new Matrix4x4();
            m[0, 0] = 2f * near / (right - left);
            m[0, 2] = (right + left) / (right - left);
            m[1, 1] = 2f * near / (top - bottom);
            m[1, 2] = (top + bottom) / (top - bottom);
            m[2, 2] = -(far + near) / (far - near);
            m[2, 3] = -(2f * far * near) / (far - near);
            m[3, 2] = -1f;
            return m;
        }

        private static Matrix4x4 Orthographic(Camera camera, Vector2 offset)
        {
            float vertical = camera.orthographicSize;
            float horizontal = vertical * camera.aspect;
            offset.x *= horizontal / (0.5f * camera.pixelWidth);
            offset.y *= vertical / (0.5f * camera.pixelHeight);
            return Matrix4x4.Ortho(offset.x - horizontal, offset.x + horizontal, offset.y - vertical, offset.y + vertical,
                                   camera.nearClipPlane, camera.farClipPlane);
        }
    }
}
