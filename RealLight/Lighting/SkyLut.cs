using System.Collections.Generic;
using System.Reflection;
using ColossalFramework;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Lighting
{
    /// <summary>
    /// The game's colour LUT on the city and not on the sky: every ColorCorrectionLut on the main
    /// camera draws with RealLight/SkyLut in place of Hidden/3DLUTColorCorrection -- the same LUT, the
    /// same two passes, but sky pixels keep their colour by <see cref="SetBypass"/> (the real sky's
    /// day weight). The author, 2026-10-02: "Would it be possible to make the sky color independent
    /// from LUT? Whenever I change LUTs the result is vastly different".
    /// </summary>
    /// <remarks>
    /// Every LUT goes through this one effect: the map theme's, the game options' and Render It!'s
    /// (its ModManager.UpdateVanillaColorCorrectionLut picks a LUT by name through the game's graphics
    /// options -- IL, 2026-10-02; its Post-processing Stack grades with its own settings, no LUT).
    ///
    /// ColossalFramework.ColorCorrectionLut (IL): CheckResources finds Hidden/3DLUTColorCorrection only
    /// while its PUBLIC m_Shader is null, then PostProcessEffect.CheckShaderAndCreateMaterial keeps its
    /// PRIVATE m_Material while that material's shader is m_Shader, else makes a new one; OnRenderImage
    /// sets _Scale, _Offset and _ClutTex on it and blits with pass 1 in linear space. So: m_Shader =
    /// ours and the old material destroyed -- the effect makes its own with ours on its next frame and
    /// sets its LUT on it as ever. Given back: m_Shader as it was, our material destroyed (the effect
    /// makes the game's again). The camera's depth texture is asked for, as the air does (the game's
    /// fog has it on already).
    /// </remarks>
    public sealed class SkyLut
    {
        private static readonly int IdBypass = Shader.PropertyToID("_RLSkyLutBypass");
        private static readonly int IdEdgeFade = Shader.PropertyToID("_RLEdgeFade");
        private static readonly int[] IdRays =
        {
            Shader.PropertyToID("_RLViewRay0"), Shader.PropertyToID("_RLViewRay1"),
            Shader.PropertyToID("_RLViewRay2"), Shader.PropertyToID("_RLViewRay3"),
        };

        private static readonly int IdCover = Shader.PropertyToID("_RLCover");
        private static readonly int IdCoverOn = Shader.PropertyToID("_RLCoverOn");
        private static readonly int IdCoverPicture = Shader.PropertyToID("_RLCoverPicture");

        private static readonly int IdCloudsBelow = Shader.PropertyToID("_RLCloudsBelow");
        private static readonly int IdVeil = Shader.PropertyToID("_RLHorizonVeil");

        /// <summary>Where the haze Volumetric Weather lays over the horizon's sky is read (<see cref="CloudCover.ReadHaze"/>); null: none.</summary>
        public CloudCover Clouds;

        private bool _raysHooked;

        // The see-through layers' coverage (RealLight/SkyCover): saved and zeroed before the
        // transparent queue, read and put back after it.
        private readonly Material _coverMaterial;
        private CommandBuffer _coverSave, _coverRead;
        private RenderTexture _savedAlpha, _cover;
        private Camera _coverCamera;
        private bool _coverRested, _coverLogged;

        private static readonly FieldInfo MaterialField =
            typeof(ColorCorrectionLut).GetField("m_Material", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private readonly Shader _shader;
        private Camera _camera;
        private readonly List<ColorCorrectionLut> _luts = new List<ColorCorrectionLut>();
        private readonly List<Shader> _gameShaders = new List<Shader>();
        private bool _loggedNone, _loggedRetake;

        private readonly Camera.CameraCallback _coverPreCull;

        private SkyLut(Shader shader, Shader cover)
        {
            _shader = shader;
            _coverPreCull = CoverPreCull;
            if (cover != null)
                _coverMaterial = new Material(cover) { name = "RealLightSkyCover", hideFlags = HideFlags.HideAndDontSave };
        }

        /// <summary>Null when the shader is missing or unsupported here (logged by ShaderBundle): the LUT colours the sky as ever.</summary>
        public static SkyLut Create()
        {
            if (MaterialField == null)
            {
                Log.Warn("sky: ColorCorrectionLut has no m_Material field in this version of the game; the LUT colours the sky as ever");
                return null;
            }

            Shader shader = ShaderBundle.Get(ShaderBundle.SkyLut);
            if (shader == null)
                return null;

            Shader cover = ShaderBundle.Get(ShaderBundle.SkyCover);
            if (cover == null)
                Log.Warn("sky: no sky-cover shader here; clouds and smoke over the sky skip the LUT (by depth alone, as before)");
            return new SkyLut(shader, cover);
        }

        /// <summary>The LUTs of a camera draw with ours now.</summary>
        public bool Taken
        {
            get { return _luts.Count > 0; }
        }

        /// <summary>The see-through layers' coverage is read on this camera (the global _RLCover is live).</summary>
        /// <summary>The see-through layers' coverage as last read (R, 0..1; null while none is read), for the log.</summary>
        public Texture Cover
        {
            get { return _coverCamera != null ? _cover : null; }
        }

        public bool CoversOn(Camera camera)
        {
            return camera != null && _coverCamera == camera && _cover != null;
        }

        /// <summary>
        /// How far the sky keeps its colour through the LUT, 0..1 (a global: 0 makes the shader the
        /// game's); and how much of what covers the sky takes Light and Shade's picture rather than the
        /// sky's curve (<see cref="CloudLight.PictureShare"/>; RealLight/Camera only: the LUT grades it
        /// as the city all the same).
        /// </summary>
        public static void SetBypass(double weight, double coverPicture)
        {
            Shader.SetGlobalFloat(IdBypass, (float)System.Math.Max(0.0, System.Math.Min(1.0, weight)));
            Shader.SetGlobalFloat(IdCoverPicture, (float)System.Math.Max(0.0, System.Math.Min(1.0, coverPicture)));
        }

        /// <summary>
        /// While Light and Shade's horizon is drawn (<see cref="HorizonOverlay"/>): how far in from the
        /// map's edge (metres) what the game drew is faded into the distance -- the LUT keeps off it by
        /// the same weight (x the bypass), as off the sky it fades into. NaN or 0: off (only the sky).
        /// The softer horizon uses <paramref name="softness"/> and <paramref name="seaLevel"/> together
        /// with the eye position from OnPreRender (see <see cref="Horizon.Params.SeaLevel"/>).
        /// </summary>
        public static void SetEdgeFade(double width, double softness = 0.0, double seaLevel = 0.0)
        {
            Shader.SetGlobalVector(IdEdgeFade, double.IsNaN(width) || width <= 0.0
                ? Vector4.zero
                : new Vector4((float)Horizon.MapHalf, (float)width, (float)System.Math.Max(0.0, softness), (float)seaLevel));
        }

        /// <summary>
        /// The camera's corner rays (to the far plane) for the shader's edge fade, just before it
        /// renders (so never a frame late); w of the first three: the camera's x, z and y.
        /// </summary>
        private void OnPreRender(Camera camera)
        {
            if (camera == null || camera != _camera)
                return;

            Vector3 eye = camera.transform.position;
            float far = camera.farClipPlane;
            Vector3 r0 = camera.ViewportToWorldPoint(new Vector3(0f, 0f, far)) - eye;
            Vector3 r1 = camera.ViewportToWorldPoint(new Vector3(1f, 0f, far)) - eye;
            Shader.SetGlobalVector(IdRays[0], new Vector4(r0.x, r0.y, r0.z, eye.x));
            Shader.SetGlobalVector(IdRays[1], new Vector4(r1.x, r1.y, r1.z, eye.z));
            Vector3 r2 = camera.ViewportToWorldPoint(new Vector3(0f, 1f, far)) - eye;
            Shader.SetGlobalVector(IdRays[2], new Vector4(r2.x, r2.y, r2.z, eye.y));
            Shader.SetGlobalVector(IdRays[3], camera.ViewportToWorldPoint(new Vector3(1f, 1f, far)) - eye);
            Shader.SetGlobalFloat(IdCloudsBelow, Clouds != null ? Clouds.Aloft(eye.y) : 0f);
            Shader.SetGlobalVector(IdVeil, Clouds != null ? Clouds.ReadHaze(eye.y) : Vector4.zero);
        }

        /// <summary>
        /// Every quarter second while wanted: the LUTs of this camera (the main one) draw with ours; the clouds' coverage
        /// read only while <paramref name="cover"/>. Its readers are Light and Shade's sky (the disc and its lift), the sun's
        /// glare and the LUT's bypass (x _RLSkyLutBypass): all off or 0 while the real sky is not drawn, so its 4 full-screen
        /// passes are taken off then (12-12, measured at night ~1 ms at 4K). Off, the frame's alpha is what it was without us,
        /// which is what the put-back pass gave anyway.
        /// </summary>
        public void Hold(Camera camera, bool cover)
        {
            if (camera == null)
            {
                GiveBack();
                return;
            }

            if (camera != _camera)
                GiveBack();

            if (_luts.Count == 0)
            {
                ColorCorrectionLut[] luts = camera.GetComponents<ColorCorrectionLut>();
                if (luts.Length == 0)
                {
                    if (!_loggedNone)
                    {
                        _loggedNone = true;
                        Log.Msg("sky: '" + camera.name + "' has no colour LUT; nothing to keep off the sky");
                    }

                    return;
                }

                int on = 0;
                foreach (ColorCorrectionLut lut in luts)
                {
                    _luts.Add(lut);
                    _gameShaders.Add(lut.m_Shader);
                    if (lut.enabled && lut.m_LUT != null)
                        on++;
                }

                _camera = camera;
                camera.depthTextureMode |= DepthTextureMode.Depth;
                if (!_raysHooked)
                {
                    _raysHooked = true;
                    Camera.onPreRender += OnPreRender;
                }

                Log.Msg("sky: the colour LUT colours the city, not the sky -- " + luts.Length + " LUT effect(s) on '" + camera.name + "' (" + on +
                        " with a LUT on) draw with " + _shader.name + " in place of " + Name(_gameShaders[0]));
            }

            for (int i = 0; i < _luts.Count; i++)
            {
                ColorCorrectionLut lut = _luts[i];
                if (lut == null || lut.m_Shader == _shader)
                    continue;

                // Someone else's shader since ours (another mod): theirs is the one to give back.
                if (lut.m_Shader != null && lut.m_Shader != _gameShaders[i])
                {
                    _gameShaders[i] = lut.m_Shader;
                    if (!_loggedRetake)
                    {
                        _loggedRetake = true;
                        Log.Warn("sky: something put another shader (" + lut.m_Shader.name + ") in the colour LUT; taken back (said once)");
                    }
                }

                lut.m_Shader = _shader;
                DropMaterial(lut);
            }

            if (cover)
            {
                if (_coverRested && (_coverCamera == null || _savedAlpha == null))
                    Log.Msg("sky: the clouds' coverage over the sky read again (Light and Shade's sky or its sun drawn)");
                _coverRested = false;
                HoldCover(camera);
            }
            else if (_coverCamera != null)
            {
                DropCover();
                _coverRested = true;
                Log.Msg("sky: the clouds' coverage over the sky not read while Light and Shade's sky and its sun are not drawn (nothing reads it then)");
            }
        }

        /// <summary>
        /// The see-through layers' coverage over the sky (RealLight/SkyCover), so clouds and smoke take
        /// the LUT over the sky as over the city (the author's screenshots, 2026-10-02 22:09 and 23:11:
        /// Volumetric Weather's clouds and Volumetric Explosions' smoke changed colour along the map's
        /// edge and the skyline -- they write no depth, and by depth alone they were "sky" there).
        /// Before the transparent queue the frame's alpha is saved and zeroed; after it, the alpha --
        /// now the coverage of everything drawn premultiplied over (both mods' clouds and smoke: Blend
        /// One OneMinusSrcAlpha) -- is copied to _RLCover and put back as a + o (1 - a), the value it
        /// had without us. Layers that write no alpha stay as before (ungraded over the sky). This
        /// relies on Volumetric Weather and Volumetric Explosions writing their alpha that way.
        /// </summary>
        private void HoldCover(Camera camera)
        {
            if (_coverMaterial == null)
                return;

            // Made once a camera; its size follows each render (CoverPreCull), not the tick's (the screen's).
            if (camera == _coverCamera && _savedAlpha != null)
                return;

            int width = Mathf.Max(1, camera.pixelWidth), height = Mathf.Max(1, camera.pixelHeight);

            bool first = !_coverLogged;
            _coverLogged = true;
            DropCover();
            RenderTextureFormat savedFormat = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RHalf) ? RenderTextureFormat.RHalf : RenderTextureFormat.ARGBHalf;
            RenderTextureFormat coverFormat = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.R8) ? RenderTextureFormat.R8 : RenderTextureFormat.ARGB32;
            _savedAlpha = new RenderTexture(width, height, 0, savedFormat, RenderTextureReadWrite.Linear) { name = "RealLightSavedAlpha", hideFlags = HideFlags.HideAndDontSave };
            _cover = new RenderTexture(width, height, 0, coverFormat, RenderTextureReadWrite.Linear) { name = "RealLightSkyCover", hideFlags = HideFlags.HideAndDontSave };
            _savedAlpha.Create();
            _cover.Create();

            // CameraTarget, not CurrentActive: at these events the HDR buffer is bound and cannot be
            // read through CurrentActive (Unity's grey stand-in comes back); through CameraTarget it
            // is read and written (probed in Unity 5.6, 2026-10-02).
            _coverSave = new CommandBuffer { name = "RealLight sky cover (save)" };
            _coverSave.Blit(BuiltinRenderTextureType.CameraTarget, _savedAlpha, _coverMaterial, 0);
            _coverSave.Blit(_savedAlpha, BuiltinRenderTextureType.CameraTarget, _coverMaterial, 1);
            // The haze Volumetric Weather lays over the empty sky at the horizon, on what was blended into that sky too.
            // (The Mac and Linux bundles have the pass from the next release's build on.)
            if (_coverMaterial.passCount > 3)
                _coverSave.Blit(_savedAlpha, BuiltinRenderTextureType.CameraTarget, _coverMaterial, 3);
            _coverRead = new CommandBuffer { name = "RealLight sky cover (read)" };
            _coverRead.Blit(BuiltinRenderTextureType.CameraTarget, _cover, _coverMaterial, 0);
            _coverRead.Blit(_savedAlpha, BuiltinRenderTextureType.CameraTarget, _coverMaterial, 2);
            camera.AddCommandBuffer(CameraEvent.BeforeForwardAlpha, _coverSave);
            camera.AddCommandBuffer(CameraEvent.AfterForwardAlpha, _coverRead);
            _coverCamera = camera;
            Camera.onPreCull -= _coverPreCull;
            Camera.onPreCull += _coverPreCull;
            Shader.SetGlobalTexture(IdCover, _cover);
            Shader.SetGlobalFloat(IdCoverOn, 1f);

            if (first)
            {
                Log.Msg("sky: clouds and smoke over the sky take the LUT as over the city -- their coverage from the frame's alpha (" + width + " x " + height +
                        ", saved " + savedFormat + ", cover " + coverFormat + "; on '" + camera.name + "' at BeforeForwardAlpha / AfterForwardAlpha)");
            }
        }

        /// <summary>
        /// As the camera begins a render: the saved alpha and the coverage at the render's size, in place (the buffers
        /// still name them). Dynamic Resolution / Lumina give the camera a target of the screen x a factor only for the
        /// render, and it may render twice a frame at two sizes (<see cref="RenderSize"/>).
        /// </summary>
        private void CoverPreCull(Camera camera)
        {
            if (camera == null || camera != _coverCamera || _savedAlpha == null || _cover == null)
                return;
            int width = Mathf.Max(1, camera.pixelWidth), height = Mathf.Max(1, camera.pixelHeight);
            bool changed = RenderSize.Fit(_savedAlpha, width, height);
            changed |= RenderSize.Fit(_cover, width, height);
            if (changed)
                RenderSize.Note("the clouds' coverage over the sky", camera, width, height);
        }

        private void DropCover()
        {
            Camera.onPreCull -= _coverPreCull;
            Shader.SetGlobalFloat(IdCoverOn, 0f);
            if (_coverCamera != null)
            {
                try
                {
                    _coverCamera.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha, _coverSave);
                    _coverCamera.RemoveCommandBuffer(CameraEvent.AfterForwardAlpha, _coverRead);
                }
                catch (System.Exception)
                {
                    // A camera destroyed with the city takes its buffers with it.
                }
            }

            if (_coverSave != null)
                _coverSave.Release();
            if (_coverRead != null)
                _coverRead.Release();
            if (_savedAlpha != null)
            {
                _savedAlpha.Release();
                Object.Destroy(_savedAlpha);
            }

            if (_cover != null)
            {
                _cover.Release();
                Object.Destroy(_cover);
            }

            _coverSave = _coverRead = null;
            _savedAlpha = _cover = null;
            _coverCamera = null;
        }

        /// <summary>The game's LUT shader as it was.</summary>
        public void GiveBack()
        {
            if (_luts.Count == 0)
                return;

            for (int i = 0; i < _luts.Count; i++)
            {
                ColorCorrectionLut lut = _luts[i];
                if (lut == null)
                    continue;

                if (lut.m_Shader == _shader)
                    lut.m_Shader = _gameShaders[i];
                DropMaterial(lut);
            }

            _luts.Clear();
            _gameShaders.Clear();
            _camera = null;
            if (_raysHooked)
            {
                _raysHooked = false;
                Camera.onPreRender -= OnPreRender;
            }

            DropCover();
            SetBypass(0.0, 0.0);
            SetEdgeFade(double.NaN);
            Log.Msg("sky: the colour LUT colours the sky again (the game's own LUT shader)");
        }

        /// <summary>The effect's material, made with the other shader: destroyed, so it makes one with its shader now.</summary>
        private static void DropMaterial(ColorCorrectionLut lut)
        {
            var material = MaterialField.GetValue(lut) as Material;
            if (material == null)
                return;

            MaterialField.SetValue(lut, null);
            Object.Destroy(material);
        }

        private static string Name(Shader shader)
        {
            return shader != null ? shader.name : "the game's (not loaded yet)";
        }
    }
}
