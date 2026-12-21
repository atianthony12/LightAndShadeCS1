using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Lighting
{
    /// <summary>
    /// Draws the sky below the horizon and fades the map's edge into it (RealLight/Horizon,
    /// <see cref="Horizon"/>): one command buffer on the main camera at
    /// CameraEvent.AfterImageEffectsOpaque -- after the game's [ImageEffectOpaque] fog (its horizon
    /// band fills the void below the horizon with fog colour: this goes over it), before anything
    /// transparent (Volumetric Weather's clouds stay in front) and before the colour LUT (SkyLut
    /// keeps it off what this draws, as off the sky). Probed in the Unity 5.6 editor (2026-10-02,
    /// legacy deferred HDR): a buffer there draws after an opaque image effect and before a later
    /// one, with or without an opaque effect on the camera, and reads the depth texture.
    /// </summary>
    public sealed class HorizonOverlay
    {
        private static readonly int IdGeom = Shader.PropertyToID("_RLHorizonGeom");
        private static readonly int IdLook = Shader.PropertyToID("_RLHorizonLook");
        private static readonly int IdGround = Shader.PropertyToID("_RLHorizonGround");
        private static readonly int IdAir = Shader.PropertyToID("_RLHorizonAir");

        // For Volumetric Weather: 1 while the sky is carried on below the horizon, so what lies past the
        // map's edge is sky and its Curved clouds go on down to it. Global, read on its side; unset 0.
        private static readonly int IdSkyBelow = Shader.PropertyToID("_RLSkyBelow");

        private readonly Material _material;
        private readonly Mesh _cube;
        private readonly CommandBuffer _buffer;
        private Camera _camera;

        private HorizonOverlay(Shader shader)
        {
            _material = new Material(shader) { name = "RealLightHorizon", hideFlags = HideFlags.HideAndDontSave };
            _cube = SkyOverlay.Cube("RealLightHorizonCube");
            _buffer = new CommandBuffer { name = "RealLight horizon" };
            _buffer.DrawMesh(_cube, Matrix4x4.identity, _material, 0, 0);
        }

        /// <summary>Null when the shader is missing or unsupported here (logged by ShaderBundle): the void stays the game's fog.</summary>
        public static HorizonOverlay Create()
        {
            Shader shader = ShaderBundle.Get(ShaderBundle.Horizon);
            return shader != null ? new HorizonOverlay(shader) : null;
        }

        public bool Attached
        {
            get { return _camera != null; }
        }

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
            camera.depthTextureMode |= DepthTextureMode.Depth;
            camera.AddCommandBuffer(CameraEvent.AfterImageEffectsOpaque, _buffer);
            _camera = camera;
            Log.Msg("horizon: the sky below the horizon is drawn on '" + camera.name +
                    "' after the opaque image effects (the game's fog), before the clouds and the LUT; the map's edge fades into it");
        }

        public void Detach()
        {
            Shader.SetGlobalFloat(IdSkyBelow, 0f);
            if (_camera == null)
                return;

            try
            {
                _camera.RemoveCommandBuffer(CameraEvent.AfterImageEffectsOpaque, _buffer);
            }
            catch (Exception)
            {
                // A camera destroyed with the city takes its buffers with it.
            }

            _camera = null;
            Log.Msg("horizon: off (below the horizon and the map's edge are the game's)");
        }

        /// <summary>This frame's uniforms (the sky's own are the globals SkyOverlay sets).</summary>
        /// <param name="p">The look, the camera's height, the ground, the air, the edge's fade.</param>
        /// <param name="opacity">The day weight (as the real sky's).</param>
        public void SetUniforms(Horizon.Params p, double opacity)
        {
            _material.SetVector(IdGeom, new Vector4((float)p.Height, (float)Horizon.MapHalf, (float)p.EdgeFade, (float)Horizon.EarthRadius));
            _material.SetVector(IdLook, new Vector4(p.Look == Horizon.Look.Sky ? 1f : 0f, (float)opacity, (float)Math.Max(0.0, p.Softness), (float)p.SeaLevel));
            _material.SetVector(IdGround, new Vector4((float)p.Ground.R, (float)p.Ground.G, (float)p.Ground.B, 0f));
            _material.SetVector(IdAir, new Vector4((float)p.AerosolSigma, (float)Air.RayleighSigma,
                (float)(1.0 / Air.AerosolHeight), (float)(1.0 / Air.RayleighHeight)));

            // The haze's look has a ground down there: the clouds stop at its horizon.
            Shader.SetGlobalFloat(IdSkyBelow, Attached && p.Look == Horizon.Look.Sky ? 1f : 0f);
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
