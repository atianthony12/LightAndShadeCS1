using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Lighting
{
    /// <summary>
    /// "Sunlit detail" (<see cref="Sunlit"/>): RealLight/Sunlit on the main camera after the final pass of its legacy deferred
    /// lighting, from the light buffer's copy the shade by pixel keeps. After "RealLight materials" (it takes the glints as they are)
    /// and "RealLight bounce history" (the bounce and the reflections on the screen keep the light as it is), before every other
    /// buffer there: Real Glass copies the picture under its panes, and a pane must show the wall as the wall round it is drawn.
    /// Off the camera whenever its strength is 0: dawn, dusk, night and heavy cloud are not touched at all.
    /// </summary>
    public sealed class SunlitLayer
    {
        private const CameraEvent Event = CameraEvent.AfterFinalPass;
        private const string Name = "RealLight sunlit";

        private static readonly int IdSunlit = Shader.PropertyToID("_RLSunlit");
        private static readonly int IdSun = Shader.PropertyToID("_RLSunlitSun");
        private static readonly int IdDir = Shader.PropertyToID("_RLSunlitDir");
        private static readonly int IdColour = Shader.PropertyToID("_RLSunlitColour");

        private readonly Material _material;
        private readonly Mesh _quad;
        private readonly CommandBuffer _buffer;
        private Camera _camera, _refused;
        private bool _noReorder;

        private SunlitLayer(Shader shader)
        {
            _material = new Material(shader) { name = "RealLightSunlit", hideFlags = HideFlags.HideAndDontSave };
            _quad = new Mesh { name = "RealLightSunlitQuad", hideFlags = HideFlags.HideAndDontSave };
            _quad.vertices = new[] { new Vector3(-1f, -1f, 0f), new Vector3(1f, -1f, 0f), new Vector3(1f, 1f, 0f), new Vector3(-1f, 1f, 0f) };
            _quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            _quad.bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
            _buffer = Build(_material, _quad);
        }

        /// <summary>Null when the shader is missing or unsupported here (logged by ShaderBundle): the sunlit surfaces as before.</summary>
        public static SunlitLayer Create()
        {
            Shader shader = ShaderBundle.Get(ShaderBundle.Sunlit);
            return shader != null ? new SunlitLayer(shader) : null;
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
                if (camera.actualRenderingPath != RenderingPath.DeferredLighting)
                {
                    if (camera != _refused)
                    {
                        _refused = camera;
                        Log.Warn("sunlit detail: needs the legacy deferred lighting's buffers; '" + camera.name + "' draws " + camera.actualRenderingPath);
                    }

                    return;
                }

                camera.AddCommandBuffer(Event, _buffer);
                _camera = camera;
                Log.Msg("sunlit detail: on '" + camera.name + "' after the final pass");
            }

            KeepPlace();
        }

        /// <summary>
        /// After Light and Shade's materials and bounce history, before all the rest there, moved as MaterialLayer.KeepFirst moves its
        /// own (every buffer off and on again: Unity only appends).
        /// </summary>
        private void KeepPlace()
        {
            if (_noReorder)
                return;

            try
            {
                CommandBuffer[] after = _camera.GetCommandBuffers(Event);
                int own = -1, last = -1, first = int.MaxValue;
                for (int i = 0; i < after.Length; i++)
                {
                    if (after[i].name == Name)
                        own = i;
                    else if (IsBefore(after[i].name))
                        last = i;
                    else if (first == int.MaxValue)
                        first = i;
                }

                if (own < 0 || (own > last && own < first))
                    return;

                _camera.RemoveCommandBuffers(Event);
                foreach (CommandBuffer buffer in after)
                {
                    if (IsBefore(buffer.name))
                        _camera.AddCommandBuffer(Event, buffer);
                }

                _camera.AddCommandBuffer(Event, _buffer);
                foreach (CommandBuffer buffer in after)
                {
                    if (buffer.name != Name && !IsBefore(buffer.name))
                        _camera.AddCommandBuffer(Event, buffer);
                }
            }
            catch (Exception e)
            {
                _noReorder = true;
                Log.Warn("sunlit detail: could not take its place after the final pass (" + e.Message + "); it stays where Unity added it");
            }
        }

        private static bool IsBefore(string name)
        {
            return name == "RealLight materials" || name == "RealLight bounce history";
        }

        public void Detach()
        {
            if (_camera == null)
                return;

            try
            {
                _camera.RemoveCommandBuffer(Event, _buffer);
            }
            catch (Exception)
            {
                // A camera destroyed with the city takes its buffers with it.
            }

            _camera = null;
            Log.Msg("sunlit detail: off");
        }

        /// <summary>This frame's strength (<see cref="Sunlit.Strength"/>), the sun as the lighting pass has it, what its shadow lets through and toward it.</summary>
        public void SetGlobals(double strength, Rgb sun, double leak, Vector3 toSun)
        {
            Shader.SetGlobalVector(IdSunlit, new Vector4((float)strength, (float)Sunlit.BaseLow, (float)Sunlit.Gain, (float)Sunlit.Radius));
            Shader.SetGlobalVector(IdSun, new Vector4((float)sun.R, (float)sun.G, (float)sun.B, Mathf.Clamp01((float)leak)));
            Shader.SetGlobalVector(IdDir, new Vector4(toSun.x, toSun.y, toSun.z, (float)Sunlit.Most));
            Shader.SetGlobalVector(IdColour, new Vector4((float)Sunlit.Colour, (float)Sunlit.BaseHigh, (float)Sunlit.Relief, 0f));
        }

        public void Destroy()
        {
            Detach();
            _buffer.Release();
            UnityEngine.Object.Destroy(_material);
            UnityEngine.Object.Destroy(_quad);
        }

        // The surfaces round each pixel at half size, the factor, the factor onto the picture. Sized by the camera (-1, -2: the target's
        // own size under Dynamic Resolution and Lumina too). SunlitTest.Layer is a copy: change both.
        private static CommandBuffer Build(Material material, Mesh quad)
        {
            int half = Shader.PropertyToID("_RLSunlitHalf"), map = Shader.PropertyToID("_RLSunlitMap");
            var cb = new CommandBuffer { name = Name };
            cb.GetTemporaryRT(half, -2, -2, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            cb.Blit(BuiltinRenderTextureType.CameraTarget, half, material, 0);
            // Half floats: 1 is held exactly (where nothing changes, nothing does) and 2 thousandths of a stop apart; the 11-bit format drew steps of 1.5%.
            cb.GetTemporaryRT(map, -1, -1, 0, FilterMode.Point, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            cb.Blit(BuiltinRenderTextureType.CameraTarget, map, material, 1);
            cb.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            cb.DrawMesh(quad, Matrix4x4.identity, material, 0, 2);
            cb.ReleaseTemporaryRT(half);
            cb.ReleaseTemporaryRT(map);
            return cb;
        }
    }
}
