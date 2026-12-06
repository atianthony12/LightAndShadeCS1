using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Lighting
{
    /// <summary>
    /// Draws the violet night sky (<see cref="NightSky"/>, a look the Cinematic look alone carries): RealLight/Sky's
    /// pass 4 from one command buffer on the main camera at CameraEvent.AfterImageEffectsOpaque, after
    /// "RealLight horizon" -- after the game's fog (its horizon band, which at night lies over the sky at its own
    /// height) and the sky below the horizon, before anything see-through (Volumetric Weather's clouds and the
    /// game's stars composite over it). A cube round the camera; the depth texture says where nothing was drawn
    /// (the sky, at the far plane); added there, the frame's alpha untouched (SkyCover reads the clouds' cover from
    /// it). Material values only: no global. Attached only while the glow is wanted (the sun under the horizon,
    /// the look's level over 0): detached, nothing of it runs.
    /// </summary>
    public sealed class NightSkyOverlay
    {
        public const string BufferName = "RealLight night sky";
        public const int Pass = 4;
        private const CameraEvent At = CameraEvent.AfterImageEffectsOpaque;

        private static readonly int IdHorizon = Shader.PropertyToID("_RLNightHorizon");
        private static readonly int IdMid = Shader.PropertyToID("_RLNightMid");
        private static readonly int IdHigh = Shader.PropertyToID("_RLNightHigh");
        private static readonly int IdParams = Shader.PropertyToID("_RLNightParams");

        private readonly Material _material;
        private readonly Mesh _cube;
        private readonly CommandBuffer _buffer;
        private Camera _camera;
        private bool _movedLogged;

        private NightSkyOverlay(Shader shader)
        {
            _material = new Material(shader) { name = "RealLightNightSky", hideFlags = HideFlags.HideAndDontSave };
            _cube = SkyOverlay.Cube("RealLightNightSkyCube");
            _buffer = new CommandBuffer { name = BufferName };
            _buffer.DrawMesh(_cube, Matrix4x4.identity, _material, 0, Pass);
        }

        /// <summary>Null when the sky's shader is missing or unsupported (logged by ShaderBundle), or has no night sky pass.</summary>
        public static NightSkyOverlay Create()
        {
            Shader shader = ShaderBundle.Get(ShaderBundle.Sky);
            return shader != null ? new NightSkyOverlay(shader) : null;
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

            if (camera != _camera)
            {
                Detach();
                camera.depthTextureMode |= DepthTextureMode.Depth;
                camera.AddCommandBuffer(At, _buffer);
                _camera = camera;
                Log.Msg("night sky: the Cinematic look's violet night sky is drawn on '" + camera.name + "' after the opaque image effects " +
                        "(the game's fog, the sky below the horizon), before the clouds, the stars and the picture");
            }

            KeepLast();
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
            _movedLogged = false;
            Log.Msg("night sky: off (the night sky is the game's)");
        }

        /// <summary>
        /// This frame's values: the knots' scene colours (<see cref="NightSky.Knots"/>), the gate, and the real
        /// sky's weight while its model is drawn under it (0: none, the pass reads no model).
        /// </summary>
        public void Set(NightSky.Knots k, double gate, double modelWeight)
        {
            _material.SetVector(IdHorizon, new Vector4((float)k.Horizon.R, (float)k.Horizon.G, (float)k.Horizon.B, 0f));
            _material.SetVector(IdMid, new Vector4((float)k.Mid.R, (float)k.Mid.G, (float)k.Mid.B, 0f));
            _material.SetVector(IdHigh, new Vector4((float)k.High.R, (float)k.High.G, (float)k.High.B, 0f));
            _material.SetVector(IdParams, new Vector4((float)gate, (float)Math.Max(0.0, modelWeight), (float)NightSky.BelowFade, (float)NightSky.MidSine));
        }

        /// <summary>Last at its event (after the sky below the horizon): Unity only appends, so taken off and added again when anything came after.</summary>
        private void KeepLast()
        {
            try
            {
                CommandBuffer[] there = _camera.GetCommandBuffers(At);
                if (there.Length < 2 || there[there.Length - 1].name == _buffer.name)
                    return;
                _camera.RemoveCommandBuffer(At, _buffer);
                _camera.AddCommandBuffer(At, _buffer);
                if (!_movedLogged)
                {
                    _movedLogged = true;
                    Log.Msg("night sky: put last at " + At + " on '" + _camera.name + "' (after " + (there.Length - 1) + " other buffer(s) there)");
                }
            }
            catch (Exception e)
            {
                Log.Warn("night sky: could not keep last after the opaque image effects -- " + e.Message);
            }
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
