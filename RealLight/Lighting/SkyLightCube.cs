using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Lighting
{
    /// <summary>
    /// The real sky's light as a global cubemap, for Real Glass's water to reflect (the author,
    /// 2026-10-03, after the water controls moved to Real Glass: the water should reflect the real sky
    /// again). Real Glass is the public mod and must work without Light and Shade, so the hand-over is two
    /// globals only, agreed with the Real Glass session:
    /// - _RLSkyLightCube: a <see cref="Size"/> px ARGBHalf cube with mips, linear, game units: along a
    ///   direction, the sky's light under the cloud (<see cref="Horizon.SkyLightAlong"/>), no Fresnel, no
    ///   gain, no sun disc; re-drawn every <see cref="Interval"/> s (RealLight/SkyLightCube as the
    ///   skybox of a hidden forward camera, Camera.RenderToCubemap).
    /// - _RLSkyLightCubeWeight: 0..1, the real sky's day weight; 0 whenever the cube is not drawn.
    ///   Real Glass lerps the theme's cube to ours by it.
    /// Drawn only while Real Glass holds the water (<see cref="MapWater.HeldByRealGlass"/>).
    /// </summary>
    public sealed class SkyLightCube
    {
        public const int Size = 64;
        public const float Interval = 0.25f;

        private static readonly int IdCube = Shader.PropertyToID("_RLSkyLightCube");
        private static readonly int IdWeight = Shader.PropertyToID("_RLSkyLightCubeWeight");

        private readonly Material _material;
        private readonly RenderTexture _cube;
        private readonly GameObject _object;
        private readonly Camera _capture;
        private bool _held;
        private float _next;

        private SkyLightCube(Shader shader)
        {
            _material = new Material(shader) { name = "RealLightSkyLightCube", hideFlags = HideFlags.HideAndDontSave };
            _cube = new RenderTexture(Size, Size, 16, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                name = "RealLightSkyLight",
                hideFlags = HideFlags.HideAndDontSave,
                dimension = TextureDimension.Cube,
                useMipMap = true,
                autoGenerateMips = true,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
            };
            _cube.Create();

            _object = new GameObject("RealLightSkyLightCamera") { hideFlags = HideFlags.HideAndDontSave };
            _capture = _object.AddComponent<Camera>();
            _capture.enabled = false;
            _capture.clearFlags = CameraClearFlags.Skybox;
            _capture.cullingMask = 0;
            _capture.allowHDR = true;
            _capture.allowMSAA = false;
            _capture.renderingPath = RenderingPath.Forward;
            _capture.useOcclusionCulling = false;
            _capture.nearClipPlane = 0.3f;
            _capture.farClipPlane = 1000f;
            _object.AddComponent<Skybox>().material = _material;
            Shader.SetGlobalFloat(IdWeight, 0f);
        }

        /// <summary>Null when the shader is missing or unsupported here (logged by ShaderBundle): Real Glass's water keeps the theme's cube.</summary>
        public static SkyLightCube Create()
        {
            Shader shader = ShaderBundle.Get(ShaderBundle.SkyLightCube);
            return shader != null ? new SkyLightCube(shader) : null;
        }

        public bool Held
        {
            get { return _held; }
        }

        /// <summary>By day, every frame while wanted: the cube re-drawn when due, published with its weight.</summary>
        public void Hold(double weight)
        {
            float now = Time.realtimeSinceStartup;
            if (now >= _next || !_held)
            {
                _next = now + Interval;
                _capture.RenderToCubemap(_cube);
            }

            Shader.SetGlobalTexture(IdCube, _cube);
            Shader.SetGlobalFloat(IdWeight, Mathf.Clamp01((float)weight));
            if (!_held)
                Log.Msg("water: the real sky's light published for Real Glass's water (_RLSkyLightCube, a " + Size + " px cube re-drawn every " +
                        Interval.ToString("F2") + " s)");
            _held = true;
        }

        private static readonly int IdCloud = Shader.PropertyToID("_RLSeaCloud");

        /// <summary>
        /// The cloud the cube's sky is under (SkyLight.cginc's global, <see cref="Horizon.UnderCloud"/>):
        /// its colour x the overcast sky's light on the level, and the cover.
        /// </summary>
        public static void SetCloud(double cover, Rgb cloudLight)
        {
            Shader.SetGlobalVector(IdCloud, new Vector4((float)cloudLight.R, (float)cloudLight.G, (float)cloudLight.B, (float)cover));
        }

        /// <summary>Weight 0: Real Glass's water reflects the theme's cube.</summary>
        public void Release()
        {
            Shader.SetGlobalFloat(IdWeight, 0f);
            if (!_held)
                return;

            _held = false;
            Log.Msg("water: the real sky's light no longer published (Real Glass's water reflects the map theme's cubemap)");
        }

        public void Destroy()
        {
            Release();
            Object.Destroy(_object);
            _cube.Release();
            Object.Destroy(_cube);
            Object.Destroy(_material);
        }
    }
}
