using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Lighting
{
    /// <summary>
    /// "Reflections of the real sky" (<see cref="Reflection"/>): a <see cref="Size"/> px cube of what
    /// the game's surfaces reflect, re-drawn every <see cref="Interval"/> s (RealLight/SkyReflection as
    /// the skybox of a hidden forward camera, Camera.RenderToCubemap; box-filtered mips, which the
    /// game's blur by mip bias reads as it reads the theme's), put in the global _EnvironmentCubemap's
    /// place ONLY while the main camera draws (Camera.onPreCull to Camera.onPostRender): every other
    /// camera, and every script between frames -- Real Glass's water and glass read the global as "the
    /// theme's cube" -- sees whatever held it before (the game's, or another mod's: Cubemap Replacer
    /// writes the same global), taken afresh each frame.
    /// </summary>
    public sealed class ReflectionCube
    {
        public const int Size = 128;
        public const float Interval = 0.25f;

        private static readonly int IdEnvironment = Shader.PropertyToID("_EnvironmentCubemap");
        private static readonly int IdSky = Shader.PropertyToID("_RLReflSky");
        private static readonly int IdCity = Shader.PropertyToID("_RLReflCity");
        private static readonly int IdGain = Shader.PropertyToID("_RLReflGain");

        private readonly Material _material;
        private readonly RenderTexture _cube;
        private readonly GameObject _object;
        private readonly Camera _capture;
        private readonly Camera.CameraCallback _preCull;
        private readonly Camera.CameraCallback _postRender;

        private Camera _camera;
        private Texture _theirs;
        private bool _swapped, _drawn, _failed;
        private float _next;
        private readonly CubeInputs _inputs;

        private ReflectionCube(Shader shader)
        {
            _material = new Material(shader) { name = "RealLightSkyReflection", hideFlags = HideFlags.HideAndDontSave };
            // Drawn without a camera where that is tested (CubeFaces: the same pixels, no scene culling on the main thread).
            if (CubeFaces.Tested)
            {
                _cube = CubeFaces.Make("RealLightSkyReflection", Size);
                _preCull = PreCull;
                _postRender = PostRender;
                Camera.onPreCull += _preCull;
                Camera.onPostRender += _postRender;
                return;
            }

            _cube = new RenderTexture(Size, Size, 16, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                name = "RealLightSkyReflection",
                hideFlags = HideFlags.HideAndDontSave,
                dimension = TextureDimension.Cube,
                useMipMap = true,
                autoGenerateMips = true,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
            };
            _cube.Create();
            _inputs = new CubeInputs(CubeInputs.Reflection);

            _object = new GameObject("RealLightSkyReflectionCamera") { hideFlags = HideFlags.HideAndDontSave };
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

            _preCull = PreCull;
            _postRender = PostRender;
            Camera.onPreCull += _preCull;
            Camera.onPostRender += _postRender;
        }

        /// <summary>Null when the shader is missing or unsupported here (logged by ShaderBundle): the theme's cube as ever.</summary>
        public static ReflectionCube Create()
        {
            Shader shader = ShaderBundle.Get(ShaderBundle.SkyReflection);
            return shader != null ? new ReflectionCube(shader) : null;
        }

        public bool Attached
        {
            get { return _camera != null; }
        }

        /// <summary>The cube as last drawn (radiance x the gain), for Light and Shade's materials to read directly.</summary>
        public Texture Cube
        {
            get { return _cube; }
        }

        /// <summary>Drawn at least once.</summary>
        public bool Drawn
        {
            get { return _drawn; }
        }

        /// <summary>For the log: how often a hidden camera really drew it (empty without one).</summary>
        public string DrawsLine
        {
            get { return _inputs != null ? "; its cube " + _inputs.Line : ""; }
        }

        /// <summary>Where it stands in, for the log.</summary>
        public string Where
        {
            get { return _camera != null ? "'" + _camera.name + "'" : "nowhere"; }
        }

        /// <summary>This frame's light (<see cref="Reflection"/>): the shade's sky and the real sky's weight, the city, the gain.</summary>
        public static void SetGlobals(Rgb up, double dayWeight, Rgb city, Rgb gain)
        {
            Shader.SetGlobalVector(IdSky, new Vector4((float)up.R, (float)up.G, (float)up.B, Mathf.Clamp01((float)dayWeight)));
            Shader.SetGlobalVector(IdCity, new Vector4((float)city.R, (float)city.G, (float)city.B, 0f));
            Shader.SetGlobalVector(IdGain, new Vector4((float)gain.R, (float)gain.G, (float)gain.B, 0f));
        }

        /// <summary>The cube re-drawn when due (the globals as they stand); by a hidden camera only if they changed (<see cref="CubeInputs"/>).</summary>
        public void Draw()
        {
            float now = Time.realtimeSinceStartup;
            if (_drawn && now < _next)
                return;

            _next = now + Interval;
            if (_capture == null)
            {
                _drawn = CubeFaces.Draw(_material, _cube) || _drawn;
                return;
            }

            if (_inputs.Same(now) && _drawn && _cube.IsCreated())
                return;

            if (_capture.RenderToCubemap(_cube))
            {
                _drawn = true;
                _inputs.Drawn(now);
            }
        }

        /// <summary>Stands in on this camera (the main one) from its next frame; moves over if the main camera changed.</summary>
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
            _camera = camera;
            Log.Msg("reflections: the real sky in the game's reflections on " + Where + " (a " + Size + " px cube re-drawn every " +
                    Interval.ToString("F2") + " s " + (_capture != null ? "by a hidden camera, when the sky has changed" : "without a camera") + ", in the map theme's cubemap's place while the camera draws; the theme's was '" +
                    Name(Shader.GetGlobalTexture(IdEnvironment)) + "')");
        }

        public void Detach()
        {
            if (_swapped)
                GiveBack();

            if (_camera == null)
                return;

            _camera = null;
            Log.Msg("reflections: the map theme's cubemap again");
        }

        public void Destroy()
        {
            Detach();
            Camera.onPreCull -= _preCull;
            Camera.onPostRender -= _postRender;
            if (_object != null)
                UnityEngine.Object.Destroy(_object);
            _cube.Release();
            UnityEngine.Object.Destroy(_cube);
            UnityEngine.Object.Destroy(_material);
        }

        private void PreCull(Camera camera)
        {
            if (_failed || !_drawn || camera == null || camera != _camera)
                return;

            try
            {
                // A frame whose end never came (the camera stopped mid-way) left ours there: what was
                // theirs stays the one taken before it.
                Texture now = Shader.GetGlobalTexture(IdEnvironment);
                if (now != _cube)
                    _theirs = now;
                Shader.SetGlobalTexture(IdEnvironment, _cube);
                _swapped = true;
            }
            catch (Exception e)
            {
                _failed = true;
                Log.Error("reflections: standing in for the theme's cubemap threw; the theme's is drawn for the rest of this city", e);
            }
        }

        private void PostRender(Camera camera)
        {
            if (!_swapped || camera != _camera)
                return;

            GiveBack();
        }

        private void GiveBack()
        {
            _swapped = false;
            try
            {
                Shader.SetGlobalTexture(IdEnvironment, _theirs);
            }
            catch (Exception e)
            {
                _failed = true;
                Log.Error("reflections: giving the theme's cubemap back threw", e);
            }
        }

        private static string Name(Texture t)
        {
            return t == null ? "none" : t.name + " " + t.width + " px";
        }
    }
}
