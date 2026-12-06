using System;
using System.Collections;
using System.IO;
using RealLight.Lighting;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Capture
{
    /// <summary>
    /// The capture's third picture a shot: what each pixel IS -- the surface's world normal and its
    /// distance (RealLight/Surface, from the camera's depth texture), at a quarter of the screen's
    /// size (tools\dlss5-look.ps1 works at a quarter), as "&lt;name&gt;-surface.png". With the sun's
    /// direction in capture.tsv it says how each surface faces the sun and the camera, which is
    /// what DLSS 5's highlights seem to follow. One command buffer, attached for one frame before
    /// the opaque image effects (the depth texture is there: the air reads it at the same point),
    /// drawn into a texture of its own; the screen is never touched.
    /// </summary>
    public sealed class SurfaceShot
    {
        private static readonly int IdForward = Shader.PropertyToID("_RLSurfForward");
        private static readonly int IdRight = Shader.PropertyToID("_RLSurfRight");
        private static readonly int IdUp = Shader.PropertyToID("_RLSurfUp");
        private static readonly int IdTexel = Shader.PropertyToID("_RLSurfTexel");

        private readonly Material _material;
        private readonly Mesh _cube;

        private SurfaceShot(Shader shader)
        {
            _material = new Material(shader) { name = "RealLightSurface", hideFlags = HideFlags.HideAndDontSave };
            _cube = SkyOverlay.Cube("RealLightSurfaceCube");
        }

        /// <summary>Null when the shader is missing (logged by ShaderBundle): the capture goes on without it.</summary>
        public static SurfaceShot Create()
        {
            Shader shader = ShaderBundle.Get(ShaderBundle.Surface);
            return shader != null && shader.isSupported ? new SurfaceShot(shader) : null;
        }

        /// <summary>The camera's axes as the shader takes them: forward, right x tan(fov/2) x aspect, up x tan(fov/2).</summary>
        public static void Axes(Camera camera, out Vector3 forward, out Vector3 right, out Vector3 up)
        {
            float tan = Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            forward = camera.transform.forward;
            right = camera.transform.right * (tan * camera.aspect);
            up = camera.transform.up * tan;
        }

        /// <summary>Draws one frame's surfaces and writes them to <paramref name="path"/>; error stays null on success.</summary>
        public IEnumerator Take(Camera camera, string path, Action<string> done)
        {
            int width = Math.Max(1, camera.pixelWidth / 4), height = Math.Max(1, camera.pixelHeight / 4);
            RenderTexture target = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
            {
                name = "RealLightSurfaceShot",
                filterMode = FilterMode.Point,
            };
            target.Create();

            Vector3 forward, right, up;
            Axes(camera, out forward, out right, out up);
            CommandBuffer buffer = new CommandBuffer { name = "RealLight surface shot" };
            buffer.SetGlobalVector(IdForward, forward);
            buffer.SetGlobalVector(IdRight, right);
            buffer.SetGlobalVector(IdUp, up);
            buffer.SetGlobalVector(IdTexel, new Vector4(1f / width, 1f / height, 0f, 0f));
            buffer.SetRenderTarget(target);
            buffer.ClearRenderTarget(false, true, Color.clear);
            buffer.DrawMesh(_cube, Matrix4x4.identity, _material, 0, 0);
            buffer.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);

            camera.depthTextureMode |= DepthTextureMode.Depth;
            camera.AddCommandBuffer(CameraEvent.BeforeImageEffectsOpaque, buffer);
            yield return new WaitForEndOfFrame();

            string error = null;
            try
            {
                camera.RemoveCommandBuffer(CameraEvent.BeforeImageEffectsOpaque, buffer);

                RenderTexture active = RenderTexture.active;
                RenderTexture.active = target;
                Texture2D read = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
                read.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                read.Apply(false);
                RenderTexture.active = active;

                File.WriteAllBytes(path, read.EncodeToPNG());
                UnityEngine.Object.Destroy(read);
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                buffer.Release();
                target.Release();
                UnityEngine.Object.Destroy(target);
            }

            done(error);
        }

        public void Destroy()
        {
            UnityEngine.Object.Destroy(_material);
            UnityEngine.Object.Destroy(_cube);
        }
    }
}
