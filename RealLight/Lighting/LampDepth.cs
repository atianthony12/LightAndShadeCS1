using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Lighting
{
    /// <summary>
    /// What stands in each small block of the picture (RealLight/LampDepth), for the street lamps' shadows
    /// (Lamps.shader LampLitMap, 2026-12-24): drawn from the camera's depth before its lights, on the game's camera, only while
    /// a street lamp's shadow is wanted (headlights' go by steps still). From there to the end of the lights (the game draws its lamps at AfterLighting) the lamps' shader
    /// has its keyword, set and taken back by the buffers themselves: no other camera's render, whenever it runs, sees this one's
    /// blocks. Without it (another graphics API, an older card, a bundle without the shader, by day) it walks as before (LampLitWide).
    /// </summary>
    /// <remarks>
    /// Direct3D 11 at shader model 5 only: the four pixels of a quad share a way through derivatives of one pixel each, which no
    /// other API here promises. The size is the render's, taken as it begins (<see cref="RenderSize"/>): Dynamic Resolution and
    /// Lumina render at another size than the screen's, at two sizes a frame with both on.
    /// tools\lamp-bench.ps1 draws it by a copy of <see cref="Build"/> (LampBench.BuildMap): change both.
    /// </remarks>
    public sealed class LampDepth
    {
        /// <summary>The keyword of Lamps.shader's first SubShader.</summary>
        public const string Keyword = "RL_LAMP_MAP";

        /// <summary>A render of more lines than this has blocks of 8 pixels, else 4: a pole as many blocks wide at 4K as at 1080 lines.</summary>
        public const int FineLines = 1620;

        private const CameraEvent At = CameraEvent.BeforeLighting;
        private const CameraEvent Done = CameraEvent.BeforeFinalPass;

        private static readonly int IdMap = Shader.PropertyToID("_RLLampDepthMap");
        private static readonly int IdUse = Shader.PropertyToID("_RLLampDepth");
        private static readonly int IdBlock = Shader.PropertyToID("_RLLampBlock");
        private static readonly int IdSource = Shader.PropertyToID("_RLLampDepthSrc");
        private static readonly int IdSize = Shader.PropertyToID("_RLLampDepthSize");
        private static readonly int IdSizes = Shader.PropertyToID("_RLLampDepthSizes");
        private static readonly int IdOne = Shader.PropertyToID("_RLLampDepth1");
        private static readonly int IdTwo = Shader.PropertyToID("_RLLampDepth2");

        private readonly Material _material;
        private readonly Mesh _quad;
        private readonly RenderTexture _map;
        private readonly CommandBuffer _buffer, _off;
        private readonly Camera.CameraCallback _preCull;
        private Camera _camera;
        private int _width, _height;

        private LampDepth(Shader shader)
        {
            _material = new Material(shader) { name = "RealLightLampDepth", hideFlags = HideFlags.HideAndDontSave };
            _quad = new Mesh
            {
                name = "RealLight lamp depth",
                hideFlags = HideFlags.HideAndDontSave,
                vertices = new[] { new Vector3(-1f, -1f, 0f), new Vector3(-1f, 1f, 0f), new Vector3(1f, 1f, 0f), new Vector3(1f, -1f, 0f) },
                triangles = new[] { 0, 1, 2, 0, 2, 3 },
            };
            _map = new RenderTexture(16, 16, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear)
            {
                name = "RealLight lamp depth",
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Point,
            };
            _buffer = new CommandBuffer { name = "RealLight lamp depth" };
            _off = new CommandBuffer { name = "RealLight lamp depth off" };
            _off.DisableShaderKeyword(Keyword);
            _preCull = PreCull;
            Camera.onPreCull += _preCull;
            Shader.DisableKeyword(Keyword);
        }

        /// <summary>Null where it cannot be (logged): the lamps' shadows then walk as before.</summary>
        public static LampDepth Create()
        {
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11 || SystemInfo.graphicsShaderLevel < 50 ||
                !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat))
            {
                Log.Msg("lamps: shadows by steps (their depth blocks need Direct3D 11 at shader model 5; here " + SystemInfo.graphicsDeviceType + ", " + SystemInfo.graphicsShaderLevel + ")");
                return null;
            }

            Shader shader = ShaderBundle.Get(ShaderBundle.LampDepth);
            return shader != null ? new LampDepth(shader) : null;
        }

        /// <summary>True while the blocks are drawn (for the detail line).</summary>
        public static bool Drawn { get; private set; }

        /// <summary>Every tick: on this camera while <paramref name="wanted"/>.</summary>
        public void Hold(Camera camera, bool wanted)
        {
            if (!wanted || camera == null)
            {
                Detach();
                return;
            }

            if (camera == _camera)
                return;
            Detach();
            camera.AddCommandBuffer(At, _buffer);
            camera.AddCommandBuffer(Done, _off);
            _camera = camera;
            Drawn = true;
            _width = _height = 0;
            Log.Msg("lamps: shadows by the depth's blocks on '" + camera.name + "'");
        }

        private void PreCull(Camera camera)
        {
            if (camera == null || camera != _camera)
                return;
            int width = Math.Max(1, camera.pixelWidth), height = Math.Max(1, camera.pixelHeight);
            if (width != _width || height != _height || !_map.IsCreated())
            {
                Build(width, height);
                RenderSize.Note("the lamps' shadows", camera, width, height);
            }
        }

        private void Build(int width, int height)
        {
            _width = width;
            _height = height;
            int block = height > FineLines ? 8 : 4;
            int w1 = (width + block - 1) / block, h1 = (height + block - 1) / block;
            int w2 = (w1 + 3) / 4, h2 = (h1 + 3) / 4;
            RenderSize.Fit(_map, w1 + w2, h1);
            if (!_map.IsCreated())
                _map.Create();

            _buffer.Clear();
            _buffer.GetTemporaryRT(IdOne, w1, h1, 0, FilterMode.Point, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            _buffer.GetTemporaryRT(IdTwo, w2, h2, 0, FilterMode.Point, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            _buffer.SetGlobalFloat(IdBlock, block);
            _buffer.SetGlobalVector(IdSize, new Vector4(width, height, 0f, 0f));
            _buffer.SetRenderTarget(IdOne);
            _buffer.DrawMesh(_quad, Matrix4x4.identity, _material, 0, 0);
            _buffer.SetGlobalTexture(IdSource, IdOne);
            _buffer.SetGlobalVector(IdSize, new Vector4(w1, h1, 0f, 0f));
            _buffer.SetRenderTarget(IdTwo);
            _buffer.DrawMesh(_quad, Matrix4x4.identity, _material, 0, 1);
            _buffer.SetGlobalTexture(IdOne, IdOne);
            _buffer.SetGlobalTexture(IdTwo, IdTwo);
            _buffer.SetGlobalVector(IdSizes, new Vector4(w1, h1, w2, h2));
            _buffer.SetRenderTarget(_map);
            _buffer.DrawMesh(_quad, Matrix4x4.identity, _material, 0, 2);
            _buffer.ReleaseTemporaryRT(IdOne);
            _buffer.ReleaseTemporaryRT(IdTwo);
            _buffer.SetGlobalTexture(IdMap, _map);
            _buffer.SetGlobalVector(IdUse, new Vector4(block, w1, 0f, 0f));
            _buffer.EnableShaderKeyword(Keyword);
        }

        public void Detach()
        {
            if (_camera == null)
                return;
            try
            {
                _camera.RemoveCommandBuffer(At, _buffer);
                _camera.RemoveCommandBuffer(Done, _off);
            }
            catch (Exception)
            {
                // A camera destroyed with the city takes its buffers with it.
            }

            _camera = null;
            Drawn = false;
            Shader.DisableKeyword(Keyword);
        }

        public void Destroy()
        {
            Camera.onPreCull -= _preCull;
            Detach();
            Shader.DisableKeyword(Keyword);
            _buffer.Release();
            _off.Release();
            _map.Release();
            UnityEngine.Object.Destroy(_map);
            UnityEngine.Object.Destroy(_quad);
            UnityEngine.Object.Destroy(_material);
        }
    }
}
