using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Lighting
{
    /// <summary>
    /// Draws the Cinematic look's navy night base (<see cref="SkyStyle"/>): RealLight/Sky's pass 5 from one command buffer on the
    /// main camera at CameraEvent.AfterSkybox, after the game's skybox and Light and Shade's sky ("RealLight sky", which leaves the
    /// skybox x (1 - its cover): the share is limited to that) -- before Light and Shade's moon (which keeps itself last there), the game's fog (an opaque image effect: its horizon band lies over the base as it lay over the game's
    /// glow) and anything see-through (the stars' material, Volumetric Weather's clouds). A cube round the camera at the far
    /// plane: only where nothing was drawn. Added (the glow taken away in the share, the base put in), the frame's alpha
    /// untouched. Material values but the game's own night globals the pass reads (_NightHorizonColor, _NightZenithColor,
    /// _ColorCorrection). Only on a camera that clears with the game's own skybox (Hidden/DayNight/Skybox) and renders HDR:
    /// with another skybox the glow taken away would not be the one drawn. No target, no size read: the camera's own target
    /// and depth, whatever their size.
    /// </summary>
    public sealed class NightBaseOverlay
    {
        public const string BufferName = "RealLight night base";
        public const int Pass = 5;
        public const string GameSkybox = "Hidden/DayNight/Skybox";
        public const string SkyBuffer = "RealLight sky";
        private const CameraEvent At = CameraEvent.AfterSkybox;

        private static readonly int IdHorizon = Shader.PropertyToID("_RLBaseHorizon");
        private static readonly int IdMid = Shader.PropertyToID("_RLBaseMid");
        private static readonly int IdHigh = Shader.PropertyToID("_RLBaseHigh");
        private static readonly int IdParams = Shader.PropertyToID("_RLBaseParams");
        private static readonly int IdModel = Shader.PropertyToID("_RLBaseModel");
        private static readonly int IdDomeOld = Shader.PropertyToID("_RLDomeOld");
        private static readonly int IdDomeNew = Shader.PropertyToID("_RLDomeNew");
        private static readonly int IdDome = Shader.PropertyToID("_RLDomeParams");

        // The same values as globals for what draws the sky elsewhere (RealSky.cginc's RLSkyFloorAdded: the sky below eye level,
        // the air's fade-to colour), published only while this pass is drawn, all 0 otherwise (2026-11-21).
        private static readonly int IdFloor = Shader.PropertyToID("_RLSkyFloor");
        private static readonly int IdFloorH = Shader.PropertyToID("_RLSkyFloorH");
        private static readonly int IdFloorM = Shader.PropertyToID("_RLSkyFloorM");
        private static readonly int IdFloorT = Shader.PropertyToID("_RLSkyFloorT");
        private static readonly int IdFloorDomeOld = Shader.PropertyToID("_RLSkyDomeOld");
        private static readonly int IdFloorDomeNew = Shader.PropertyToID("_RLSkyDomeNew");

        private NightSky.Knots _knots;
        private double _share, _modelWeight, _domeScale, _domeEase;
        private Texture _domeOld, _domeNew;

        private readonly Material _material;
        private readonly Mesh _cube;
        private readonly CommandBuffer _buffer;
        private Camera _camera;

        private NightBaseOverlay(Shader shader)
        {
            _material = new Material(shader) { name = "RealLightNightBase", hideFlags = HideFlags.HideAndDontSave };
            _cube = SkyOverlay.Cube("RealLightNightBaseCube");
            _buffer = new CommandBuffer { name = BufferName };
            _buffer.DrawMesh(_cube, Matrix4x4.identity, _material, 0, Pass);
        }

        /// <summary>Null when the sky's shader is missing or unsupported (logged by ShaderBundle).</summary>
        public static NightBaseOverlay Create()
        {
            Shader shader = ShaderBundle.Get(ShaderBundle.Sky);
            return shader != null ? new NightBaseOverlay(shader) : null;
        }

        public bool Attached
        {
            get { return _camera != null; }
        }

        /// <summary>Whether this camera draws what the pass takes away: the game's own skybox, cleared with, in HDR.</summary>
        public static bool Fits(Camera camera, out string why)
        {
            why = null;
            if (camera == null)
                why = "no camera";
            else if (camera.clearFlags != CameraClearFlags.Skybox)
                why = "the camera does not clear with the skybox";
            else if (!camera.allowHDR)
                why = "the camera is not HDR";
            else if (RenderSettings.skybox == null || RenderSettings.skybox.shader == null || RenderSettings.skybox.shader.name != GameSkybox)
                why = "the skybox is not the game's (" + (RenderSettings.skybox != null && RenderSettings.skybox.shader != null ? RenderSettings.skybox.shader.name : "none") + ")";
            return why == null;
        }

        public void Attach(Camera camera)
        {
            if (camera == null)
            {
                Detach();
                return;
            }

            if (camera != _camera)
            {
                Detach();
                camera.AddCommandBuffer(At, _buffer);
                _camera = camera;
                Log.Msg("night base: the Cinematic look's navy night sky is drawn on '" + camera.name + "' right after the real sky (the game's night glow " +
                        "replaced, its stars kept), before the moon, the fog and the clouds");
            }

            KeepAfterSky();
        }

        /// <summary>
        /// After the real sky's buffer (<see cref="SkyBuffer"/>) at its event: the sky's pass leaves the skybox x (1 - its cover),
        /// and the share taken away is limited to that (LightController). Unity only appends: taken off and added again when the
        /// sky's buffer came after it (a dawn: the base attached first). The moon, which keeps itself last, goes after it again.
        /// </summary>
        private void KeepAfterSky()
        {
            try
            {
                CommandBuffer[] there = _camera.GetCommandBuffers(At);
                int sky = -1, self = -1;
                for (int i = 0; i < there.Length; i++)
                {
                    if (there[i].name == SkyBuffer)
                        sky = i;
                    else if (there[i].name == BufferName)
                        self = i;
                }

                if (sky < 0 || self < 0 || self > sky)
                    return;
                _camera.RemoveCommandBuffer(At, _buffer);
                _camera.AddCommandBuffer(At, _buffer);
            }
            catch (Exception e)
            {
                Log.Warn("night base: could not keep after the real sky -- " + e.Message);
            }
        }

        public void Detach()
        {
            if (_camera == null)
                return;

            try
            {
                _camera.RemoveCommandBuffer(At, _buffer);
            }
            catch (Exception)
            {
                // A camera destroyed with the city takes its buffers with it.
            }

            _camera = null;
            ClearFloor();
            Log.Msg("night base: off (the night sky is the game's)");
        }

        /// <summary>
        /// This frame's values: the base's scene knots (<see cref="NightSky.Knots"/>), its share, the skybox's law (HDR on or
        /// off), and the real sky's weight while its model is drawn over the base (0: none; the base is a floor under it).
        /// </summary>
        public void Set(NightSky.Knots k, double share, bool hdrLaw, double modelWeight)
        {
            _material.SetVector(IdModel, new Vector4((float)Math.Max(0.0, modelWeight), 0f, 0f, 0f));
            _material.SetVector(IdHorizon, new Vector4((float)k.Horizon.R, (float)k.Horizon.G, (float)k.Horizon.B, 0f));
            _material.SetVector(IdMid, new Vector4((float)k.Mid.R, (float)k.Mid.G, (float)k.Mid.B, 0f));
            _material.SetVector(IdHigh, new Vector4((float)k.High.R, (float)k.High.G, (float)k.High.B, 0f));
            _material.SetVector(IdParams, new Vector4((float)Math.Max(0.0, Math.Min(1.0, share)), hdrLaw ? 1f : 0f, (float)NightSky.BelowFade, (float)NightSky.MidSine));
            _knots = k;
            _share = share;
            _modelWeight = modelWeight;
            PublishFloor();
        }

        /// <summary>The city's glow dome in the same pass: its two textures, its scale (amplitude x share; 0 = not read) and the newer one's share.</summary>
        public void SetDome(Texture old, Texture latest, double scale, double ease)
        {
            bool on = old != null && latest != null && scale > 0.0;
            if (on)
            {
                _material.SetTexture(IdDomeOld, old);
                _material.SetTexture(IdDomeNew, latest);
            }

            _material.SetVector(IdDome, new Vector4(on ? (float)scale : 0f, (float)Math.Max(0.0, Math.Min(1.0, ease)), 0f, 0f));
            _domeOld = on ? old : null;
            _domeNew = on ? latest : null;
            _domeScale = on ? scale : 0.0;
            _domeEase = ease;
            PublishFloor();
        }

        /// <summary>
        /// The floor's globals (RealSky.cginc's RLSkyFloorAdded) from this pass's own values, while it is drawn: the sky below eye
        /// level and the air's colour carry what this pass adds above it, so no line shows at eye level. Not drawn: all 0.
        /// </summary>
        private void PublishFloor()
        {
            double share = Attached ? Math.Max(0.0, Math.Min(1.0, _share)) : 0.0;
            if (!(share > 0.0))
            {
                ClearFloor();
                return;
            }

            bool dome = _domeOld != null && _domeNew != null && _domeScale > 0.0;
            if (dome)
            {
                Shader.SetGlobalTexture(IdFloorDomeOld, _domeOld);
                Shader.SetGlobalTexture(IdFloorDomeNew, _domeNew);
            }

            Shader.SetGlobalVector(IdFloor, new Vector4((float)share, (float)Math.Max(0.0, _modelWeight), (float)NightSky.MidSine, (float)NightSky.BelowFade));
            Shader.SetGlobalVector(IdFloorH, new Vector4((float)_knots.Horizon.R, (float)_knots.Horizon.G, (float)_knots.Horizon.B, dome ? (float)_domeScale : 0f));
            Shader.SetGlobalVector(IdFloorM, new Vector4((float)_knots.Mid.R, (float)_knots.Mid.G, (float)_knots.Mid.B, (float)Math.Max(0.0, Math.Min(1.0, _domeEase))));
            Shader.SetGlobalVector(IdFloorT, new Vector4((float)_knots.High.R, (float)_knots.High.G, (float)_knots.High.B, 0f));
        }

        /// <summary>Nothing of the floor anywhere (the pass not drawn).</summary>
        public static void ClearFloor()
        {
            Shader.SetGlobalVector(IdFloor, Vector4.zero);
            Shader.SetGlobalVector(IdFloorH, Vector4.zero);
        }

        public void Destroy()
        {
            Detach();
            _buffer.Release();
            UnityEngine.Object.Destroy(_material);
            UnityEngine.Object.Destroy(_cube);
        }
    }
}
