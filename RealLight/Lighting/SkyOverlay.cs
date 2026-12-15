using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Lighting
{
    /// <summary>
    /// Draws the real sky (RealLight/Sky, <see cref="RealSky"/>) over the game's: one command buffer
    /// on the main camera, right after the game's skybox (CameraEvent.AfterSkybox when the camera
    /// clears with the skybox, else before the opaque image effects -- either way before the game's
    /// day-night fog, which is an [ImageEffectOpaque], so its horizon band lies over it unless
    /// <see cref="GameFog"/> ends that at the horizon, and before transparent things, Volumetric Weather's
    /// clouds among them). The mesh is a unit cube
    /// the shader places round the camera and pushes to the far plane, so the depth test leaves it
    /// only the pixels where nothing was drawn. Nothing of the game's is changed: detached, the
    /// game's sky is what shows.
    ///
    /// While <see cref="SkyLut"/> reads the see-through layers' coverage, the sun's disc is drawn
    /// apart, after them (<see cref="DiscOverCover"/>): at 25x the sun's light it showed as a white
    /// disc through a thick cloud that let 3% of the sky through (2026-10-09).
    /// </summary>
    public sealed class SkyOverlay
    {
        private static readonly int IdSunDir = Shader.PropertyToID("_RLSunDir");
        private static readonly int IdSunDisc = Shader.PropertyToID("_RLSunDisc");
        private static readonly int IdSkyParams = Shader.PropertyToID("_RLSkyParams");
        private static readonly int IdDiscOver = Shader.PropertyToID("_RLDiscOver");
        private static readonly int IdSunTop = Shader.PropertyToID("_RLSunTop");

        /// <summary>
        /// The sun's disc at 100%: its radius (inner, full; outer, gone), in degrees, and its brightness
        /// against the sun's light. The Sky tab's "Sun size" scales both radii, "Sun brightness" the
        /// brightness and the lift on the finished picture (<see cref="DiscLift"/>) together.
        /// </summary>
        public const double DiscInner = 0.4;
        public const double DiscOuter = 0.8;
        public const double DiscBrightness = 25.0;

        /// <summary>
        /// The disc drawn after the see-through layers shows through what they leave of the sky, T --
        /// the sun's own beam through a cloud, as the sky behind it -- cut to none below DiscCutFrom
        /// (smoothstep to DiscCutTo): Volumetric Weather's far clouds fade by going see-through, so a
        /// thick one far off leaves a few % (2026-10-09: a white disc in it at 25x the sun's light).
        /// Until 2026-10-26 the power 4 of T: its sky layer (cirrus, far clouds, since 1.5.0) covers
        /// much of the sky by a half or so, and that left the sun 6% -- gone.
        /// </summary>
        public const float DiscCutFrom = 0.05f;
        public const float DiscCutTo = 0.3f;

        /// <summary>
        /// After the see-through layers and SkyLut's coverage read (AfterForwardAlpha), before the
        /// image effects (the LUT, bloom) -- as the disc was before.
        /// </summary>
        private const CameraEvent DiscEvent = CameraEvent.BeforeImageEffects;

        private readonly Material _material;
        private readonly Mesh _cube;
        private readonly CommandBuffer _buffer;
        private readonly CommandBuffer _discBuffer;
        private readonly CommandBuffer _topBuffer;
        private readonly CommandBuffer _cubemapBuffer;
        private Camera _cubemapCamera;
        private CameraEvent _cubemapEvent;
        private bool _loggedNoCube;
        private Camera _camera;
        private CameraEvent _event;
        private Camera _discCamera;
        private Camera _discOnly;

        /// <summary>
        /// The sun's disc lifted on the finished picture (the sky's pass 3, after every image effect):
        /// what is there x this. Step 7's tone takes white to 231, where the bright sky and the sunlit
        /// clouds round the sun end too: the disc was drawn and not seen (the author's log,
        /// 2026-10-26: 230 at the sun and 230 three degrees off). x1.5: a sky at 230 there goes to
        /// white, its hue kept; checked in Unity 5.6 (DiscProbe: x1.5 exactly after an image effect,
        /// nothing lifted in front of the sun, the depth read the right way up).
        /// </summary>
        public const double DiscLift = 1.5;

        /// <summary>After every image effect: the tonemapper, the picture, the air, the anti-aliasing and the tone.</summary>
        private const CameraEvent TopEvent = CameraEvent.AfterImageEffects;

        private SkyOverlay(Shader shader)
        {
            _material = new Material(shader) { name = "RealLightSky", hideFlags = HideFlags.HideAndDontSave };
            _cube = Cube("RealLightSkyCube");
            _buffer = new CommandBuffer { name = "RealLight sky" };
            _buffer.DrawMesh(_cube, Matrix4x4.identity, _material, 0, 0);
            _discBuffer = new CommandBuffer { name = "RealLight sun disc" };
            _discBuffer.DrawMesh(_cube, Matrix4x4.identity, _material, 0, 1);
            _topBuffer = new CommandBuffer { name = "RealLight sun on the picture" };
            _topBuffer.DrawMesh(_cube, Matrix4x4.identity, _material, 0, 3);
            _cubemapBuffer = new CommandBuffer { name = "RealLight cubemap sky" };
            _cubemapBuffer.DrawMesh(_cube, Matrix4x4.identity, _material, 0, CubemapPass);
        }

        private const int CubemapPass = 6;
        private static readonly int IdCubemapSky = Shader.PropertyToID("_RLCubemapSky");
        private static readonly int IdEnvironment = Shader.PropertyToID("_EnvironmentCubemap");

        /// <summary>
        /// The Cubemap sky (2026-12-13, the author: "the game's fog looks awful, can we at least hide it?"): the sky's pass 6 on this
        /// camera right after its skybox, where nothing was drawn -- what the game's classic fog drew on the sky (the environment
        /// cubemap toward the fog colour below <paramref name="fogHeight"/>), with the classic fog itself left off, as the game has
        /// it: none of its grey on the city. Null, or no cube in the global: off. Every quarter second while wanted.
        /// </summary>
        public void HoldCubemap(Camera camera, float fogHeight)
        {
            Texture env = camera != null ? Shader.GetGlobalTexture(IdEnvironment) : null;
            bool cube = env != null && env.dimension == TextureDimension.Cube;
            if (camera != null && !cube)
            {
                if (!_loggedNoCube)
                {
                    _loggedNoCube = true;
                    Log.Msg("sky: Cubemap sky -- the environment cubemap global holds " + (env == null ? "nothing" : "'" + env.name + "', not a cube") +
                            "; the game's sky shows as it is (said once)");
                }

                camera = null;
            }

            _material.SetVector(IdCubemapSky, new Vector4(Mathf.Max(1f, fogHeight), 0f, 0f, 0f));
            if (camera == _cubemapCamera)
                return;

            DetachCubemap();
            if (camera == null)
                return;

            _cubemapEvent = camera.clearFlags == CameraClearFlags.Skybox ? CameraEvent.AfterSkybox : CameraEvent.BeforeImageEffectsOpaque;
            camera.AddCommandBuffer(_cubemapEvent, _cubemapBuffer);
            _cubemapCamera = camera;
            _loggedNoCube = false;
            Log.Msg("sky: Cubemap sky -- the cubemap '" + env.name + "' drawn on the sky alone on '" + camera.name + "' at " + _cubemapEvent +
                    " (toward the fog colour below the fog height " + fogHeight.ToString("F0") + " m, as the game's classic fog draws it; that fog stays off)");
        }

        public bool CubemapOn
        {
            get { return _cubemapCamera != null; }
        }

        public void DetachCubemap()
        {
            if (_cubemapCamera == null)
                return;

            try
            {
                _cubemapCamera.RemoveCommandBuffer(_cubemapEvent, _cubemapBuffer);
            }
            catch (Exception)
            {
                // A camera destroyed with the city takes its buffers with it.
            }

            _cubemapCamera = null;
            Log.Msg("sky: Cubemap sky -- the cubemap off the sky");
        }

        /// <summary>Null when the shader is missing or unsupported here (logged by ShaderBundle): the light works without it.</summary>
        public static SkyOverlay Create()
        {
            Shader shader = ShaderBundle.Get(ShaderBundle.Sky);
            return shader != null ? new SkyOverlay(shader) : null;
        }

        public bool Attached
        {
            get { return _camera != null; }
        }

        /// <summary>Where it is attached, for the log.</summary>
        public string Where
        {
            get { return _camera != null ? "'" + _camera.name + "' at " + _event : "nowhere"; }
        }

        /// <summary>On this camera (the main one); moves over if the main camera changed.</summary>
        public void Attach(Camera camera)
        {
            if (camera == null)
            {
                Detach();
                return;
            }

            if (camera == _camera)
                return;

            DetachDiscOnly();
            Detach();
            _event = camera.clearFlags == CameraClearFlags.Skybox ? CameraEvent.AfterSkybox : CameraEvent.BeforeImageEffectsOpaque;
            camera.AddCommandBuffer(_event, _buffer);
            camera.AddCommandBuffer(TopEvent, _topBuffer);
            _camera = camera;
            Log.Msg("sky: the real sky is drawn on " + Where + " (clear flags " + camera.clearFlags + ", " +
                    camera.actualRenderingPath + ", HDR " + camera.allowHDR + ", far plane " + camera.farClipPlane.ToString("F0") +
                    "; the sun's disc lifted x" + DiscLift.ToString("F1") + " on the finished picture at " + TopEvent + ")");
        }

        /// <summary>
        /// Every quarter second with the sky attached: <paramref name="covered"/> -- the see-through
        /// layers' coverage is read on the sky's camera (<see cref="SkyLut"/>) -- moves the sun's disc
        /// after them (the sky's pass 1), else back into the sky (pass 0, as before).
        /// </summary>
        public void DiscOverCover(bool covered)
        {
            Camera camera = covered ? _camera : null;
            if (camera == _discCamera)
                return;

            bool was = _discCamera != null;
            DropDisc();
            if (camera != null)
            {
                camera.AddCommandBuffer(DiscEvent, _discBuffer);
                _discCamera = camera;
                _material.SetVector(IdDiscOver, new Vector4(1f, DiscCutFrom, DiscCutTo, 0f));
                Log.Msg("sky: the sun's disc is drawn after the clouds and smoke, through what they leave of the sky (none below " +
                        (DiscCutFrom * 100f).ToString("F0") + "% left, all of it from " + (DiscCutTo * 100f).ToString("F0") + "%; on '" +
                        camera.name + "' at " + DiscEvent + ")");
            }
            else if (was)
            {
                Log.Msg("sky: the sun's disc is drawn with the sky again (no coverage of the clouds read)");
            }
        }

        private void DropDisc()
        {
            _material.SetVector(IdDiscOver, Vector4.zero);
            if (_discCamera == null)
                return;

            try
            {
                _discCamera.RemoveCommandBuffer(DiscEvent, _discBuffer);
            }
            catch (Exception)
            {
                // A camera destroyed with the city takes its buffers with it.
            }

            _discCamera = null;
        }

        /// <summary>
        /// The Cubemap sky (2026-12-12, the author: "our sun disappears with cubemaps on"): the sun's disc ALONE over the game's or a
        /// cubemap mod's sky -- pass 1 after the see-through layers, through what they leave (the caller attaches it only while their
        /// coverage is read, else it would shine through the clouds), and pass 3's lift on the finished picture; no sky. The cube is
        /// drawn before both (<see cref="HoldCubemap"/>, after the skybox). Never with <see cref="Attach"/> at once.
        /// </summary>
        public void AttachDiscOnly(Camera camera)
        {
            if (camera != null && camera == _discOnly)
                return;

            Detach();
            DetachDiscOnly();
            if (camera == null)
                return;

            camera.AddCommandBuffer(DiscEvent, _discBuffer);
            camera.AddCommandBuffer(TopEvent, _topBuffer);
            _discOnly = camera;
            _material.SetVector(IdDiscOver, new Vector4(1f, DiscCutFrom, DiscCutTo, 0f));
            Log.Msg("sky: the sun's disc alone over the cubemap sky on '" + camera.name + "' at " + DiscEvent + " (through what the clouds leave), lifted x" +
                    DiscLift.ToString("F1") + " at " + TopEvent);
        }

        public bool DiscOnly
        {
            get { return _discOnly != null; }
        }

        public void DetachDiscOnly()
        {
            if (_discOnly == null)
                return;

            _material.SetVector(IdDiscOver, Vector4.zero);
            try
            {
                _discOnly.RemoveCommandBuffer(DiscEvent, _discBuffer);
                _discOnly.RemoveCommandBuffer(TopEvent, _topBuffer);
            }
            catch (Exception)
            {
                // A camera destroyed with the city takes its buffers with it.
            }

            _discOnly = null;
            Log.Msg("sky: the sun's disc over the cubemap sky is off");
        }

        public void Detach()
        {
            DropDisc();
            if (_camera == null)
                return;

            try
            {
                _camera.RemoveCommandBuffer(_event, _buffer);
                _camera.RemoveCommandBuffer(TopEvent, _topBuffer);
            }
            catch (Exception)
            {
                // A camera destroyed with the city takes its buffers with it.
            }

            _camera = null;
            Log.Msg("sky: the real sky is off (the game's own sky shows)");
        }

        /// <summary>
        /// The real sky's uniforms (RealSky.cginc), as GLOBALS: the sky and the air (whose colour is
        /// the sky's at the horizon) both read them.
        /// </summary>
        /// <param name="sky">The model for this sun and air.</param>
        /// <param name="sunDir">Towards the sun, world space (the game's sunDir).</param>
        /// <param name="cover">How much of the game's sky it hides: 1 by day, 0 from sunset on (RealSky.Cover).</param>
        /// <param name="weight">How much of the real sky's light is drawn over what is left of the game's (RealSky.Weight).</param>
        /// <param name="brightness">On the model's physical brightness: the exposure, the sun's scale.</param>
        /// <param name="discSize">The sun's disc's size (1 = <see cref="DiscInner"/> / <see cref="DiscOuter"/>).</param>
        public static void SetGlobals(RealSky sky, Vector3 sunDir, double cover, double weight, double brightness, double discSize)
        {
            foreach (RealSky.Uniform u in sky.Uniforms(brightness))
                Shader.SetGlobalVector(u.Name, new Vector4((float)u.X, (float)u.Y, (float)u.Z, (float)u.W));

            // x: unused since the sky's look went (2026-11-14; it was the look's saturation).
            Shader.SetGlobalVector(IdSunDir, new Vector4(sunDir.x, sunDir.y, sunDir.z, (float)cover));
            Shader.SetGlobalVector(IdSkyParams, new Vector4(1f, (float)Math.Cos(DiscInner * Size(discSize) * Math.PI / 180.0), (float)weight, 0f));
        }

        /// <summary>
        /// How much of the sun's disc stands over the horizon at this height (degrees): all of it from
        /// its outer edge up, none once that has set (the sky is drawn below the horizon at twilight,
        /// "Sky at sunrise and sunset", where nothing may cover it).
        /// </summary>
        public static double DiscShare(double elevationDeg, double discSize)
        {
            double outer = DiscOuter * Size(discSize);
            return Math.Max(0.0, Math.Min(1.0, (elevationDeg + outer) / (2.0 * outer)));
        }

        private static double Size(double discSize)
        {
            return Math.Max(0.05, discSize);
        }

        /// <summary>The disc's light as last set (linear, before the sky's weight), for the log.</summary>
        public Rgb Disc { get; private set; }

        /// <summary>The sun's disc (the sky's alone).</summary>
        /// <param name="sun">The sun's light (linear, game units).</param>
        /// <param name="elevationDeg">The sun's height: the disc sets with it (<see cref="DiscShare"/>).</param>
        /// <param name="size">The Sky tab's "Sun size" (1 = <see cref="DiscInner"/> / <see cref="DiscOuter"/>; also in <see cref="SetGlobals"/>).</param>
        /// <param name="brightness">The Sky tab's "Sun brightness": the disc's light and its lift on the finished picture (0: no disc).</param>
        public void SetDisc(Rgb sun, double elevationDeg, double size, double brightness)
        {
            brightness = Math.Max(0.0, brightness);
            double share = DiscShare(elevationDeg, size);
            Rgb disc = sun * (DiscBrightness * brightness * share);
            Disc = disc;
            _material.SetVector(IdSunDisc, new Vector4((float)disc.R, (float)disc.G, (float)disc.B, (float)Math.Cos(DiscOuter * Size(size) * Math.PI / 180.0)));
            float lift = (float)((DiscLift - 1.0) * brightness * (sun.Luminance > 0.0 ? share : 0.0));
            _material.SetVector(IdSunTop, new Vector4(lift, lift, lift, 0f));
        }

        public void Destroy()
        {
            DetachCubemap();
            DetachDiscOnly();
            Detach();
            _cubemapBuffer.Release();
            _buffer.Release();
            _discBuffer.Release();
            _topBuffer.Release();
            UnityEngine.Object.Destroy(_material);
            UnityEngine.Object.Destroy(_cube);
        }

        /// <summary>A unit cube (-1..1), drawn from inside: culling is off in the shaders (the sky's and the air's).</summary>
        public static Mesh Cube(string name)
        {
            var mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
            mesh.vertices = new[]
            {
                new Vector3(-1, -1, -1), new Vector3(1, -1, -1), new Vector3(1, 1, -1), new Vector3(-1, 1, -1),
                new Vector3(-1, -1, 1), new Vector3(1, -1, 1), new Vector3(1, 1, 1), new Vector3(-1, 1, 1),
            };
            mesh.triangles = new[]
            {
                0, 2, 1, 0, 3, 2, // -z
                4, 5, 6, 4, 6, 7, // +z
                0, 1, 5, 0, 5, 4, // -y
                3, 7, 6, 3, 6, 2, // +y
                0, 4, 7, 0, 7, 3, // -x
                1, 2, 6, 1, 6, 5, // +x
            };
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
            return mesh;
        }
    }
}
