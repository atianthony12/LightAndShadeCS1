using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Lighting
{
    /// <summary>
    /// The shade by pixel (RealLight/Indirect): what the surfaces round each point hide of its sky,
    /// and the light they throw onto it in its place -- dark corners and one bounce. One command
    /// buffer on the main camera before the final pass of its legacy deferred lighting: the light
    /// buffer copied, the gather (horizon-based, after GTAO), a depth- and normal-aware blur both
    /// ways, the light buffer written again with the change. Every surface shader of the game
    /// finishes with (light buffer + ambient(vertex normal)) x albedo, so roads, terrain, trees,
    /// props, vehicles and buildings all take it, per pixel; forward-drawn things (water, glass,
    /// particles) keep the ambient probe. Nothing of the game's is changed: detached, the probe alone.
    /// </summary>
    /// <remarks>
    /// Checked on the light bench (tools\test-shade-pixel.ps1, 2026-10-24): a command buffer at
    /// BeforeFinalPass reaches every surface exactly through the light buffer (negative changes too),
    /// reads the normals and depth there, and rebuilds the world position from Unity's own camera
    /// matrices. The pass starts from the open land's probe (no buildings round a street): the
    /// screen's own buildings hide the sky, in place of "Buildings"' canyon average, which the probe
    /// keeps for what is drawn without the light buffer.
    ///
    /// The bounce's real colour (step 11b, the setting BounceColour): a second buffer after the final
    /// pass keeps the picture just drawn at half size with its depth (the history); the next frame's
    /// gather finds each surface it meets there again through this frame's camera (recorded at its
    /// onPreCull) and takes its light -- the real albedo's, the game's reflections and lit windows,
    /// the shade by pixel's own change (further bounces) -- in place of the guess, which stands
    /// wherever the last frame did not see that surface. The light bench (tools\test-bounce.ps1,
    /// 2026-10-25): with the guessed albedos the first frame reads as the guess (within 0.1%), the
    /// further bounces settle by the third frame, a last frame's camera 15 m to the side reads as a
    /// still one, and a brick-red row puts its red into the street as its light and albedo say
    /// (R:G:B of the change within 4% of the physics).
    ///
    /// The visibility bitmask (step 11b): a surface the gather meets hides the sky only as deep behind
    /// it as it is -- Thickness for what the game draws solid, ThinThickness for what it marks thin
    /// in the normals' alpha (trees 0, grass and wires their coverage). The bench
    /// (tools\test-shade-halo.ps1): the ground 10/20/35 m behind a tree 5.3/0.6/0.6% hidden (truth
    /// 3.6/0.6/0.1%; solid, 63/85/37%), every building probe as before.
    /// </remarks>
    public sealed class IndirectLight
    {
        /// <summary>A surface is found again in the last frame's picture where its depth there is within this share.</summary>
        public const double HistoryTolerance = 0.05;
        /// <summary>How far round a point the surfaces that hide its sky are looked for, in metres.</summary>
        public const double Reach = 50.0;

        /// <summary>At most this share of the picture's height on screen (close in, the reach shrinks).</summary>
        public const double ReachScreen = 0.25;

        /// <summary>A surface hides the sky only this far over the point's own plane (sine): the depth's noise does not.</summary>
        public const double Rise = 0.05;

        /// <summary>How deep behind what the screen shows a solid surface is taken to be, in metres along the view (the visibility bitmask): infinite, as a roof hides the wall under it.</summary>
        public const double Thickness = 1e6;

        /// <summary>... and a thin one, which the game's trees, grass and wires mark in the normals' alpha: the sky passes behind it.</summary>
        public const double ThinThickness = 5.0;

        /// <summary>
        /// ... and a solid one standing over 1 m above the city's height field (the terrain and the buildings: a sign, a
        /// gantry, a bridge's deck, an elevated road, a prop), which has nothing solid under it: the street below sees
        /// the sky past it. Infinite there (until 2026-11-19), the road under a sign or a bridge lost the sky on every
        /// slice crossing it and read black under a bright shade (the author's run of the Cinematic look). Read only
        /// while the height field is published, on its near map (Indirect.shader SolidDepth); elsewhere solid.
        /// </summary>
        public const double OverhangDepth = 3.0;

        private static readonly int IdAmb = Shader.PropertyToID("_RLAmb");
        private static readonly int IdBase = Shader.PropertyToID("_RLBase");
        private static readonly int IdSkyRadiance = Shader.PropertyToID("_RLSkyRadiance");
        private static readonly int IdSkyToward = Shader.PropertyToID("_RLSkyToward");
        private static readonly int IdGroundRadiance = Shader.PropertyToID("_RLGroundRadiance");
        private static readonly int IdSunLevel = Shader.PropertyToID("_RLSunLevel");
        private static readonly int IdIndirect = Shader.PropertyToID("_RLIndirect");
        private static readonly int IdWallAlbedo = Shader.PropertyToID("_RLWallAlbedo");
        private static readonly int IdGroundAlbedo = Shader.PropertyToID("_RLGroundAlbedo");
        private static readonly int IdSunLight = Shader.PropertyToID("_RLSunLight");
        private static readonly int IdSunToward = Shader.PropertyToID("_RLSunToward");
        private static readonly int IdLightLdr = Shader.PropertyToID("_RLLightLdr");
        private static readonly int IdIndirectDebug = Shader.PropertyToID("_RLIndirectDebug");
        private static readonly int IdBounceHistory = Shader.PropertyToID("_RLBounceHistory");
        private static readonly int IdHistorySize = Shader.PropertyToID("_RLHistorySize");
        private static readonly int IdPrevWorldToView = Shader.PropertyToID("_RLPrevWorldToView");
        private static readonly int IdPrevProj = Shader.PropertyToID("_RLPrevProj");
        private static readonly int IdBounce = Shader.PropertyToID("_RLBounce");
        private static readonly int IdThickness = Shader.PropertyToID("_RLThickness");
        private static readonly int IdFullSize = Shader.PropertyToID("_RLFullSize");
        private static readonly int IdGatherSize = Shader.PropertyToID("_RLGatherSize");
        private static readonly int IdBent = Shader.PropertyToID("_RLBent");

        private const CameraEvent Event = CameraEvent.BeforeFinalPass;
        private const CameraEvent HistoryEvent = CameraEvent.AfterFinalPass;

        private readonly Material _material;
        private readonly Mesh _quad;

        // The buffer, built for one picture size and one gather size (rebuilt when either changes:
        // the gather at half size each way is the Performance presets' Medium).
        private CommandBuffer _buffer;
        private RenderTexture _lightCopy;
        private int _builtWidth, _builtHeight;
        private bool _builtHalf;
        private bool _half;
        private bool _builtFast;
        private bool _fast;
        private bool _builtLight;
        private bool _light, _lightRefused;
        private bool _moveNoise;
        private readonly Vector4[] _amb = new Vector4[9];
        private readonly Vector4[] _base = new Vector4[9];
        private readonly Camera.CameraCallback _preCull;
        private Camera _camera;
        private Camera _refused;

        // The bounce's history: the texture, the buffer that writes it (rebuilt with its size), the
        // camera it was drawn with and the frame.
        private bool _bounceColour = true;
        private RenderTexture _history;
        private CommandBuffer _historyBuffer;
        private bool _historyAttached;
        private Matrix4x4 _lastWorldToView;
        private Vector4 _lastProj;
        private int _lastFrame = -10;

        private IndirectLight(Shader shader)
        {
            _material = new Material(shader) { name = "RealLightIndirect", hideFlags = HideFlags.HideAndDontSave };
            _quad = new Mesh { name = "RealLightIndirectQuad", hideFlags = HideFlags.HideAndDontSave };
            _quad.vertices = new[] { new Vector3(-1f, -1f, 0f), new Vector3(1f, -1f, 0f), new Vector3(1f, 1f, 0f), new Vector3(-1f, 1f, 0f) };
            _quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            _quad.bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
            Shader.SetGlobalFloat(IdIndirectDebug, 0f);
            Shader.SetGlobalVector(IdBounce, Vector4.zero);
            _preCull = PreCull;
            Camera.onPreCull += _preCull;
        }

        /// <summary>Null when the shader is missing or unsupported here (logged by ShaderBundle): the probe alone.</summary>
        public static IndirectLight Create()
        {
            Shader shader = ShaderBundle.Get(ShaderBundle.Indirect);
            return shader != null ? new IndirectLight(shader) : null;
        }

        public bool Attached
        {
            get { return _camera != null; }
        }

        /// <summary>Where it is attached, for the log.</summary>
        public string Where
        {
            get
            {
                return _camera != null
                    ? "'" + _camera.name + "' (" + (_camera.allowHDR ? "HDR" : "no HDR") + ", " + (_half ? "half size" : "full size") + (_light ? ", half the rays" : "") + ")"
                    : "nowhere";
            }
        }

        /// <summary>The gather and its blur at half size each way (a quarter of the points) or in full.</summary>
        public void HalfSize(bool half)
        {
            if (half != _half)
                Log.Msg(half ? "shade: by pixel at half size -- the gather on a quarter of the pixels, brought back to each by its depth"
                             : "shade: by pixel in full -- the gather on every pixel");
            _half = half;
        }

        /// <summary>The gather's pass, and the lighter gather's (2 slices and 4 of the city's directions for 4 and 8).</summary>
        public const int GatherPass = 0, LightPass = 6;

        /// <summary>
        /// The lighter gather (ShadeByPixelSlices 2, the Medium tier): half the rays, the rest the same. A bundle built before
        /// it (the Mac's and Linux's until the release builds them) has no such pass: the full gather there, said once.
        /// </summary>
        public void Light(bool light)
        {
            if (light && _material.passCount <= LightPass)
            {
                if (!_lightRefused)
                    Log.Warn("shade: by pixel -- this shader bundle has no lighter gather; the full one drawn");
                _lightRefused = true;
                light = false;
            }

            if (light != _light)
                Log.Msg(light ? "shade: by pixel with half the rays -- 2 slices for 4, 4 of the city's directions for 8"
                              : "shade: by pixel with all its rays -- 4 slices, 8 of the city's directions");
            _light = light;
        }

        /// <summary>
        /// The faster gather (ShadeByPixelFast, off by default): the far steps read the depth pyramid, and the
        /// noise moves by frame while <paramref name="noiseMoves"/> (Light and Shade's anti-aliasing runs and
        /// averages it; else it stays put, as without the row).
        /// </summary>
        public void Fast(bool on, bool noiseMoves)
        {
            if (on && !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RFloat))
                on = false;
            if (on != _fast)
                Log.Msg(on ? "shade: by pixel, the faster gather on -- far steps read a depth pyramid of " + DepthMipLevels + " levels" +
                             ", the noise turned by frame while Light and Shade's anti-aliasing runs"
                           : "shade: by pixel, the faster gather off");
            _fast = on;
            _moveNoise = on && noiseMoves;
        }

        /// <summary>For the 5 s detail line.</summary>
        public string FastLine
        {
            get { return _builtFast ? "faster gather on (depth pyramid " + DepthMipLevels + " levels, noise " + (_moveNoise ? "moving" : "still") + ")" : "faster gather off"; }
        }

        /// <summary>On this camera (the main one) while it draws with legacy deferred lighting; moves over if the main camera changed.</summary>
        public void Attach(Camera camera)
        {
            if (camera == null)
            {
                Detach();
                return;
            }

            if (camera == _camera)
                return;

            Detach();
            if (camera.actualRenderingPath != RenderingPath.DeferredLighting)
            {
                if (camera != _refused)
                {
                    _refused = camera;
                    Log.Warn("shade: by pixel needs the legacy deferred lighting's light buffer; '" + camera.name + "' draws " +
                             camera.actualRenderingPath + " (the probe alone)");
                }

                return;
            }

            Rebuild(camera);
            camera.AddCommandBuffer(Event, _buffer);
            _camera = camera;
            Log.Msg("shade: by pixel on " + Where + " before its final pass -- the surfaces within " + Reach.ToString("F0") +
                    " m (at most " + (ReachScreen * 100).ToString("F0") + "% of the picture) hide the open land's sky and give their light in its place; trees, grass and wires " +
                    ThinThickness.ToString("F0") + " m deep, what stands over 1 m above the city's terrain and buildings (signs, bridges, props) " +
                    OverhangDepth.ToString("F0") + " m, the rest solid");
        }

        public void Detach()
        {
            if (_camera == null)
                return;

            DetachHistory();
            try
            {
                _camera.RemoveCommandBuffer(Event, _buffer);
            }
            catch (Exception)
            {
                // A camera destroyed with the city takes its buffers with it.
            }

            _camera = null;
            Log.Msg("shade: by pixel off (the probe alone)");
        }

        /// <summary>The buffer for this camera's size and the gather's size, built again if either changed.</summary>
        private void Rebuild(Camera camera)
        {
            int width = Math.Max(1, camera.pixelWidth), height = Math.Max(1, camera.pixelHeight);
            if (_buffer != null && width == _builtWidth && height == _builtHeight && _half == _builtHalf && _fast == _builtFast && _light == _builtLight)
                return;

            if (_buffer != null)
                _buffer.Release();

            // The light buffer's copy: a texture of our own (not a temporary one), so what reads it
            // after the final pass -- the material layer's metal and lacquer, the picture's coloured lights (image effects) --
            // always finds this frame's.
            // Resized in place when the render's size changes (Dynamic Resolution / Lumina: RenderSize).
            if (_lightCopy != null)
                RenderSize.Fit(_lightCopy, width, height);
            else
            {
                _lightCopy = new RenderTexture(width, height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
                {
                    name = "RealLight light buffer copy",
                    filterMode = FilterMode.Point,
                    useMipMap = false,
                };
                _lightCopy.Create();
            }

            int gatherWidth = _half ? Math.Max(1, (width + 1) / 2) : width;
            int gatherHeight = _half ? Math.Max(1, (height + 1) / 2) : height;
            _buffer = Build(_material, _quad, width, height, gatherWidth, gatherHeight, _lightCopy, _fast, _light);
            _builtWidth = width;
            _builtHeight = height;
            _builtHalf = _half;
            _builtFast = _fast;
            _builtLight = _light;
            Shader.SetGlobalVector(IdFullSize, new Vector4(width, height, 1f / width, 1f / height));
            Shader.SetGlobalVector(IdGatherSize, new Vector4(gatherWidth, gatherHeight, 1f / gatherWidth, 1f / gatherHeight));
        }

        /// <summary>The bounce's real colour on or off (its history kept after the final pass, read by the next frame's gather).</summary>
        public void BounceColour(bool on)
        {
            if (on != _bounceColour)
                Log.Msg(on ? "shade: the bounce's real colour on -- the surfaces' own light from the last frame's picture where it saw them, the guess elsewhere"
                           : "shade: the bounce's real colour off -- the guess alone (a wall's or the ground's albedo x its light)");
            _bounceColour = on;
            if (!on)
                DetachHistory();
        }

        /// <summary>
        /// The bounce's history is kept (attached, its colour on): what the material layer's screen-space reflections read
        /// (2026-12-02). Whether a render may read it is _RLBounce.x, set at that render's onPreCull.
        /// </summary>
        public bool HistoryOn
        {
            get { return _camera != null && _bounceColour; }
        }

        /// <summary>
        /// Before the main camera draws: the history matches it (its size, the buffer on it), the
        /// last frame's camera and whether its picture is there to read (the frame just before, the
        /// same size), then this frame's camera kept for the next.
        /// </summary>
        private void PreCull(Camera camera)
        {
            // The light copy is vouched for only by this frame's buffer (it sets 1 as it draws): the
            // material layer's metal and lacquer and the picture's coloured lights read it after the final pass.
            if (camera != null && camera.CompareTag("MainCamera"))
                Shader.SetGlobalFloat(LightKept, 0f);

            if (camera != _camera || camera == null)
                return;

            // The picture's size or the gather's changed: the buffer swapped for one built for them.
            if (Math.Max(1, camera.pixelWidth) != _builtWidth || Math.Max(1, camera.pixelHeight) != _builtHeight || _half != _builtHalf || _fast != _builtFast || _light != _builtLight)
            {
                camera.RemoveCommandBuffer(Event, _buffer);
                Rebuild(camera);
                camera.AddCommandBuffer(Event, _buffer);
                RenderSize.Note("the shade by pixel", camera, _builtWidth, _builtHeight);
            }

            int gatherWidth = _builtHalf ? Math.Max(1, (_builtWidth + 1) / 2) : _builtWidth;
            int gatherHeight = _builtHalf ? Math.Max(1, (_builtHeight + 1) / 2) : _builtHeight;
            Shader.SetGlobalVector(IdFullSize, new Vector4(_builtWidth, _builtHeight, 1f / _builtWidth, 1f / _builtHeight));
            Shader.SetGlobalVector(IdGatherSize, new Vector4(gatherWidth, gatherHeight, 1f / gatherWidth, 1f / gatherHeight));
            Shader.SetGlobalVector(IdDepthMips, new Vector4(_builtFast ? 1f : 0f, 0f, DepthMipOffset, DepthMipLevels));
            Shader.SetGlobalFloat(IdNoiseFrame, _builtFast && _moveNoise ? Time.frameCount & 63 : 0f);

            int frame = Time.frameCount;
            bool valid = false;
            if (_bounceColour)
            {
                int width = Math.Max(1, camera.pixelWidth / 2), height = Math.Max(1, camera.pixelHeight / 2);
                if (_history == null)
                {
                    DetachHistory();
                    if (_historyBuffer != null)
                        _historyBuffer.Release();
                    _history = new RenderTexture(width, height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
                    {
                        name = "RealLightBounceHistory", filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave
                    };
                    _history.Create();
                    _historyBuffer = BuildHistory(_material, _quad, _history);
                    Log.Msg("shade: the bounce's history " + width + " x " + height + " (half the picture) after the final pass of " + Where);
                }
                else if (RenderSize.Fit(_history, width, height))
                {
                    // Another size (Dynamic Resolution / Lumina, a resized window): resized in place; its buffer
                    // (a temporary of the history's size) made again for it; what it held is not this picture's,
                    // so not read this render.
                    DetachHistory();   // attached again below, the new buffer
                    if (_historyBuffer != null)
                        _historyBuffer.Release();
                    _historyBuffer = BuildHistory(_material, _quad, _history);
                    RenderSize.Note("the bounce's history (half the picture)", camera, width, height);
                }
                else
                {
                    // The frame before, or an earlier render of this frame at this size (both mods at once:
                    // the camera renders twice a frame).
                    valid = _historyAttached && (_lastFrame == frame - 1 || _lastFrame == frame);
                }

                if (!_historyAttached)
                {
                    camera.AddCommandBuffer(HistoryEvent, _historyBuffer);
                    _historyAttached = true;
                }

                Shader.SetGlobalTexture(IdBounceHistory, _history);
                Shader.SetGlobalVector(IdHistorySize, new Vector4(width, height, 1f / width, 1f / height));
                Shader.SetGlobalMatrix(IdPrevWorldToView, _lastWorldToView);
                Shader.SetGlobalVector(IdPrevProj, _lastProj);
            }

            Shader.SetGlobalVector(IdBounce, new Vector4(valid ? 1f : 0f, (float)HistoryTolerance, 0f, 0f));
            Transform t = camera.transform;
            _lastWorldToView = Matrix4x4.TRS(t.position, t.rotation, Vector3.one).inverse;
            Matrix4x4 proj = camera.projectionMatrix;
            _lastProj = new Vector4(proj.m00, proj.m11, 0f, 0f);
            _lastFrame = frame;
        }

        private void DetachHistory()
        {
            if (!_historyAttached)
                return;

            try
            {
                if (_camera != null)
                    _camera.RemoveCommandBuffer(HistoryEvent, _historyBuffer);
            }
            catch (Exception)
            {
                // A camera destroyed with the city takes its buffers with it.
            }

            _historyAttached = false;
            Shader.SetGlobalVector(IdBounce, Vector4.zero);
        }

        /// <summary>
        /// This frame's light, as globals: the probe the surfaces get (Unity's coefficient order),
        /// the open land's probe and its sky (uniform part, rise toward the sun) and ground as
        /// radiance (AmbientProbe.OpenRadiance) with the overcast's share of that sky
        /// (LightFrame.OvercastShare), the sun's level direction (the game's sunDir x, z), the albedos
        /// the light round a point is thrown back with, and the share drawn.
        /// </summary>
        public void SetGlobals(double[] given, double[] open, Rgb sky, double overcast, Rgb toward, Rgb ground, double sunX, double sunZ,
                               Rgb wallAlbedo, double groundAlbedo, double strength)
        {
            for (int i = 0; i < 9; i++)
            {
                _amb[i] = new Vector4((float)given[i], (float)given[9 + i], (float)given[18 + i], 0f);
                _base[i] = new Vector4((float)open[i], (float)open[9 + i], (float)open[18 + i], 0f);
            }

            Shader.SetGlobalVectorArray(IdAmb, _amb);
            Shader.SetGlobalVectorArray(IdBase, _base);
            Vector4 skyRadiance = Vector(sky);
            skyRadiance.w = (float)Math.Max(0.0, Math.Min(1.0, overcast));
            Shader.SetGlobalVector(IdSkyRadiance, skyRadiance);
            Shader.SetGlobalVector(IdSkyToward, Vector(toward));
            Shader.SetGlobalVector(IdGroundRadiance, Vector(ground));
            double len = Math.Sqrt(sunX * sunX + sunZ * sunZ);
            Shader.SetGlobalVector(IdSunLevel, len > 1e-6 ? new Vector4((float)(sunX / len), (float)(sunZ / len), 0f, 0f) : Vector4.zero);
            Shader.SetGlobalVector(IdIndirect, new Vector4((float)Reach, (float)ReachScreen, (float)Rise, (float)Math.Max(0.0, Math.Min(1.0, strength))));
            Shader.SetGlobalVector(IdThickness, new Vector4((float)Thickness, (float)ThinThickness, (float)OverhangDepth, 0f));
            Shader.SetGlobalVector(IdWallAlbedo, Vector(wallAlbedo));
            Shader.SetGlobalVector(IdGroundAlbedo, new Vector4((float)groundAlbedo, (float)groundAlbedo, (float)groundAlbedo, 0f));
            Shader.SetGlobalFloat(IdLightLdr, _camera != null && !_camera.allowHDR ? 1f : 0f);
        }

        /// <summary>
        /// The sun for the faces the screen cannot show (Indirect.shader UnseenSun): its light as it
        /// lands in the light buffer on a surface square to it, what a shadow lets through, toward it;
        /// <paramref name="on"/> false leaves those faces the shade alone.
        /// </summary>
        public void SetSun(Rgb light, float leak, Vector3 toSun, bool on)
        {
            Shader.SetGlobalVector(IdSunLight, new Vector4((float)light.R, (float)light.G, (float)light.B, leak));
            Shader.SetGlobalVector(IdSunToward, new Vector4(toSun.x, toSun.y, toSun.z, on ? 1f : 0f));
        }

        /// <summary>
        /// The bent normal's share of the shade by pixel's change (0 off: the gather takes no bent normal, the
        /// specular occlusion is Lagarde's). <paramref name="variant"/> 0: the probe's step from the normal to the
        /// bent normal; 1: the same times the open share (the bench's variants, Indirect.shader _RLBent).
        /// </summary>
        public static void BentNormals(double share, int variant)
        {
            Shader.SetGlobalVector(IdBent, new Vector4((float)Math.Max(0.0, Math.Min(1.0, share)), variant, 0f, 0f));
        }

        public void Destroy()
        {
            Detach();
            Camera.onPreCull -= _preCull;
            Shader.SetGlobalFloat(LightKept, 0f);
            if (_buffer != null)
                _buffer.Release();
            if (_historyBuffer != null)
                _historyBuffer.Release();
            if (_history != null)
                UnityEngine.Object.Destroy(_history);
            if (_lightCopy != null)
                UnityEngine.Object.Destroy(_lightCopy);
            UnityEngine.Object.Destroy(_material);
            UnityEngine.Object.Destroy(_quad);
        }

        // The picture just drawn copied at half size, then it and its depth ahead into the history
        // (the shader's pass 3) for the next frame's gather.
        private static CommandBuffer BuildHistory(Material material, Mesh quad, RenderTexture history)
        {
            int half = Shader.PropertyToID("_RLColourHalf");
            var cb = new CommandBuffer { name = "RealLight bounce history" };
            cb.GetTemporaryRT(half, history.width, history.height, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            cb.Blit(BuiltinRenderTextureType.CameraTarget, half);
            cb.SetRenderTarget(history);
            cb.DrawMesh(quad, Matrix4x4.identity, material, 0, 3);
            cb.ReleaseTemporaryRT(half);
            return cb;
        }

        // The light buffer copied, the gather, the blur across then up (at the gather's size), the light
        // buffer written again. Unity releases a temporary texture not released by hand when the camera
        // is done (its docs; the editor, 2026-10-25: still readable after the final pass).
        public static CommandBuffer Build(Material material, Mesh quad, int width, int height, int gatherWidth, int gatherHeight, RenderTexture lightCopy, bool pyramid, bool light)
        {
            int copy = Shader.PropertyToID("_RLLightCopy"), a = Shader.PropertyToID("_RLIndirectA"), b = Shader.PropertyToID("_RLIndirectB");
            int raw = Shader.PropertyToID("_RLIndirectRaw"), blurDir = Shader.PropertyToID("_RLBlurDir");
            int bentA = Shader.PropertyToID("_RLBentA"), bentB = Shader.PropertyToID("_RLBentB"), bentRaw = Shader.PropertyToID("_RLBentRaw");
            var cb = new CommandBuffer { name = "RealLight shade by pixel" };
            // The depth pyramid for the gather's far steps (ShadeByPixelFast): each level its own temporary
            // texture, as the glare's pyramid, drawn from the one before (the first from the depth and the
            // normals' alpha).
            if (pyramid)
                DepthPyramid(cb, material, quad, width, height);
            cb.GetTemporaryRT(a, gatherWidth, gatherHeight, 0, FilterMode.Point, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            cb.GetTemporaryRT(b, gatherWidth, gatherHeight, 0, FilterMode.Point, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            cb.GetTemporaryRT(bentA, gatherWidth, gatherHeight, 0, FilterMode.Point, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            cb.GetTemporaryRT(bentB, gatherWidth, gatherHeight, 0, FilterMode.Point, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            // The light buffer into a texture of IndirectLight's own (kept for the frame: the material layer
            // reads each pixel's light from it for its metal and lacquer colour, and the picture its emitters).
            // MaterialLayer and CameraTakeover zero the flag each frame.
            cb.Blit(BuiltinRenderTextureType.PrepassLight, lightCopy);
            cb.SetGlobalTexture(copy, lightCopy);
            cb.SetGlobalFloat(LightKept, 1f);
            // The gather writes the change and open share (a) and the bent normal (bentA) at once. The depth named is
            // the first target's own (it has none: nothing is bound), NEVER BuiltinRenderTextureType.None: Unity 5.6
            // warns "Dimensions of color surface does not match dimensions of depth surface" on every bind naming
            // None, whatever the targets' size (the editor, 2026-11-27, tools\test-depth-binds.ps1; the game's log
            // had it ~once a frame, 49 449 times in one session). The same pixels either way.
            cb.SetRenderTarget(new RenderTargetIdentifier[] { a, bentA }, a);
            cb.DrawMesh(quad, Matrix4x4.identity, material, 0, light ? LightPass : GatherPass);
            cb.SetGlobalTexture(raw, a);
            cb.SetGlobalTexture(bentRaw, bentA);
            cb.SetGlobalVector(blurDir, new Vector4(1f, 0f, 0f, 0f));
            cb.SetRenderTarget(new RenderTargetIdentifier[] { b, bentB }, b);
            cb.DrawMesh(quad, Matrix4x4.identity, material, 0, 1);
            cb.SetGlobalTexture(raw, b);
            cb.SetGlobalTexture(bentRaw, bentB);
            cb.SetGlobalVector(blurDir, new Vector4(0f, 1f, 0f, 0f));
            cb.SetRenderTarget(new RenderTargetIdentifier[] { a, bentA }, a);
            cb.DrawMesh(quad, Matrix4x4.identity, material, 0, 1);
            cb.SetGlobalTexture(raw, a);
            cb.SetGlobalTexture(bentRaw, bentA);
            cb.SetRenderTarget(BuiltinRenderTextureType.PrepassLight);
            cb.DrawMesh(quad, Matrix4x4.identity, material, 0, 2);
            cb.ReleaseTemporaryRT(b);
            cb.ReleaseTemporaryRT(bentB);
            if (pyramid)
                for (int k = 0; k < DepthMipIds.Length; k++)
                    cb.ReleaseTemporaryRT(DepthMipIds[k]);
            // The result (_RLIndirectRaw) is kept to the camera's end, where Unity releases it: the
            // materials' layer reads its open share after the final pass (MaterialLayer). The bent normal
            // (_RLBentRaw) likewise, for the specular occlusion.
            return cb;
        }

        /// <summary>The depth pyramid's levels (half, quarter, eighth, sixteenth of the picture each way).</summary>
        public const int DepthMipLevels = 4;

        /// <summary>
        /// The pyramid's level for a step: log2 of its distance from the pixel in pixels less this (the role of
        /// XeGTAO's "depth MIP sampling offset"; the value is this mod's): under ~18 pixels the full-size depth.
        /// </summary>
        public const float DepthMipOffset = 3.15f;

        private static readonly int[] DepthMipIds =
        {
            Shader.PropertyToID("_RLDepthMip1"), Shader.PropertyToID("_RLDepthMip2"), Shader.PropertyToID("_RLDepthMip3"), Shader.PropertyToID("_RLDepthMip4"),
        };

        private static readonly int IdDepthMips = Shader.PropertyToID("_RLDepthMips");
        private static readonly int IdNoiseFrame = Shader.PropertyToID("_RLNoiseFrame");

        /// <summary>
        /// The depth pyramid into the buffer: RFloat levels of the depth ahead (metres; negative where every
        /// pixel the texel covers is thin), the first from the camera's depth and normals (Indirect.shader
        /// pass 4), each further from the one before (pass 5).
        /// </summary>
        private static void DepthPyramid(CommandBuffer cb, Material material, Mesh quad, int width, int height)
        {
            int src = Shader.PropertyToID("_RLDepthMipSrc"), dst = Shader.PropertyToID("_RLDepthMipDst");
            int w = width, h = height;
            for (int k = 0; k < DepthMipIds.Length; k++)
            {
                w = Math.Max(1, (w + 1) / 2);
                h = Math.Max(1, (h + 1) / 2);
                cb.GetTemporaryRT(DepthMipIds[k], w, h, 0, FilterMode.Point, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
                if (k > 0)
                    cb.SetGlobalTexture(src, DepthMipIds[k - 1]);
                cb.SetGlobalVector(dst, new Vector4(w, h, 1f / w, 1f / h));
                cb.SetRenderTarget(DepthMipIds[k]);
                cb.DrawMesh(quad, Matrix4x4.identity, material, 0, k == 0 ? 4 : 5);
                cb.SetGlobalTexture(DepthMipIds[k], DepthMipIds[k]);
            }
        }

        /// <summary>1 while this frame's _RLLightCopy is there (set by the buffer, zeroed by MaterialLayer each frame).</summary>
        public static readonly int LightKept = Shader.PropertyToID("_RLLightKept");

        private static Vector4 Vector(Rgb c)
        {
            return new Vector4((float)c.R, (float)c.G, (float)c.B, 0f);
        }
    }
}
