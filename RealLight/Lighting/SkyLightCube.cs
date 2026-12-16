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
        private const float MaxIdleInterval = 4.0f;

        private static readonly int IdCube = Shader.PropertyToID("_RLSkyLightCube");
        private static readonly int IdWeight = Shader.PropertyToID("_RLSkyLightCubeWeight");
        private static Vector4 s_cloud;

        private readonly Material _material;
        private readonly Material _copyMaterial;
        private readonly RenderTexture _cube;
        private readonly GameObject _object;
        private readonly Camera _capture;
        private bool _held;
        private float _next;
        private bool _dirtyStateValid;
        private float _lastDrawAt;
        private Material _drawnSkybox;
        private Vector3 _drawnSunDir;
        private Vector4 _drawnCloud;

        private SkyLightCube(Shader shader)
        {
            _material = new Material(shader) { name = "RealLightSkyLightCube", hideFlags = HideFlags.HideAndDontSave };
            Shader copy = ShaderBundle.Get(ShaderBundle.CubeCopy);
            if (copy != null)
                _copyMaterial = new Material(copy) { name = "RealLightCubeCopy", hideFlags = HideFlags.HideAndDontSave };
            Shader.SetGlobalFloat(IdWeight, 0f);
            // Drawn without a camera where that is tested (CubeFaces: the same pixels, no scene culling on the main thread).
            if (CubeFaces.Tested)
            {
                _cube = CubeFaces.Make("RealLightSkyLight", Size);
                return;
            }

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

        /// <summary>
        /// Under the Cubemap sky the published cube can hold the environment cubemap itself (RealLight/CubeCopy) only where the
        /// faces are drawn without a camera, and with that shader loaded.
        /// </summary>
        public bool CanCopy
        {
            get { return _capture == null && _copyMaterial != null; }
        }

        private static readonly int IdEnvironment = Shader.PropertyToID("_EnvironmentCubemap");
        private static readonly int IdCopy = Shader.PropertyToID("_RLCubeCopy");
        private bool _copying;

        /// <summary>By day, every frame while wanted: the cube re-drawn when due, published with its weight.</summary>
        public void Hold(double weight)
        {
            Hold(weight, false);
        }

        /// <summary>
        /// As <see cref="Hold(double)"/>; with <paramref name="copy"/> (the Cubemap sky, 2026-12-13, the author: "the sea becomes
        /// instantly too dark"; only where <see cref="CanCopy"/>) the environment cubemap copied in, so Real Glass's water reflects
        /// the sky that is shown, read at the mip of its own size so a big cube does not alias into this one.
        /// </summary>
        public void Hold(double weight, bool copy)
        {
            copy &= CanCopy;
            float now = Time.realtimeSinceStartup;
            if (now >= _next || !_held || copy != _copying)
            {
                _next = now + Interval;
                if (copy)
                {
                    Texture env = Shader.GetGlobalTexture(IdEnvironment);
                    float lod = env != null ? Mathf.Max(0f, Mathf.Log((float)env.width / Size, 2f)) : 0f;
                    _copyMaterial.SetVector(IdCopy, new Vector4(lod, 0f, 0f, 0f));
                    CubeFaces.Draw(_copyMaterial, _cube);
                }
                else if (_capture != null)
                {
                    Material skybox = RenderSettings.skybox;
                    Light sun = RenderSettings.sun;
                    Vector3 sunDir = sun != null ? sun.transform.forward : Vector3.down;
                    bool clean = _held && copy == _copying && _dirtyStateValid && _cube != null && _cube.IsCreated()
                        && (now - _lastDrawAt) < MaxIdleInterval
                        && skybox == _drawnSkybox
                        && Vector3.Dot(sunDir, _drawnSunDir) >= 0.99998f
                        && (s_cloud - _drawnCloud).sqrMagnitude < 1e-6f;
                    if (!clean && _capture.RenderToCubemap(_cube))
                    {
                        _dirtyStateValid = true;
                        _lastDrawAt = now;
                        _drawnSkybox = skybox;
                        _drawnSunDir = sunDir;
                        _drawnCloud = s_cloud;
                    }
                }
                else
                    CubeFaces.Draw(_material, _cube);
            }

            if (copy != _copying && _held)
                Log.Msg(copy
                    ? "water: the cubemap sky's cube published for Real Glass's water in place of the real sky's light (the sky that is shown)"
                    : "water: the real sky's light published for Real Glass's water again");
            _copying = copy;

            Shader.SetGlobalTexture(IdCube, _cube);
            Shader.SetGlobalFloat(IdWeight, Mathf.Clamp01((float)weight));
            if (!_held)
                Log.Msg("water: " + (copy ? "the cubemap sky's cube" : "the real sky's light") + " published for Real Glass's water (_RLSkyLightCube, a " + Size +
                        " px cube re-drawn every " + Interval.ToString("F2") + " s " + (_capture != null ? "by a hidden camera" : "without a camera") + ")");
            _held = true;
        }

        private static readonly int IdCloud = Shader.PropertyToID("_RLSeaCloud");

        /// <summary>
        /// The cloud the cube's sky is under (SkyLight.cginc's global, <see cref="Horizon.UnderCloud"/>):
        /// its colour x the overcast sky's light on the level, and the cover.
        /// </summary>
        public static void SetCloud(double cover, Rgb cloudLight)
        {
            s_cloud = new Vector4((float)cloudLight.R, (float)cloudLight.G, (float)cloudLight.B, (float)cover);
            Shader.SetGlobalVector(IdCloud, s_cloud);
        }

        /// <summary>Weight 0: Real Glass's water reflects the theme's cube.</summary>
        public void Release()
        {
            Shader.SetGlobalFloat(IdWeight, 0f);
            _dirtyStateValid = false;
            if (!_held)
                return;

            _held = false;
            Log.Msg("water: the real sky's light no longer published (Real Glass's water reflects the map theme's cubemap)");
        }

        public void Destroy()
        {
            Release();
            if (_object != null)
                Object.Destroy(_object);
            _cube.Release();
            Object.Destroy(_cube);
            Object.Destroy(_material);
            if (_copyMaterial != null)
                Object.Destroy(_copyMaterial);
        }
    }
}
