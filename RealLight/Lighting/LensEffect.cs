using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Lighting
{
    /// <summary>What the lens-shape and motion parts are set to (plain numbers, read by LightController).</summary>
    public sealed class LensShape
    {
        /// <summary>Motion blur needs the camera's matrices (LensCamera), not an image effect.</summary>
        public bool Motion;

        /// <summary>Vignette, chromatic aberration, flare and panini as fractions (0..1), distortion's k1 and k2.</summary>
        public double Vignette, Chromatic, Flare, K1, K2, Panini;

        /// <summary>The image effect (LensEffect) is needed: any of the lens's own parts.</summary>
        public bool Lens
        {
            get { return Vignette > 0.0 || Chromatic > 0.0 || Flare > 0.0 || K1 != 0.0 || K2 != 0.0 || Panini > 0.0; }
        }

        public bool Any
        {
            get { return Motion || Lens; }
        }

        public string Describe()
        {
            var parts = new List<string>();
            if (Motion)
                parts.Add("motion (the camera's)");
            if (Panini > 0.0)
                parts.Add("panini " + (Panini * 100.0).ToString("F0") + "%");
            if (K1 != 0.0 || K2 != 0.0)
                parts.Add("distortion " + (K1 * 100.0).ToString("F0") + "%");
            if (Chromatic > 0.0)
                parts.Add("chromatic aberration " + (Chromatic * 100.0).ToString("F0") + "%");
            if (Vignette > 0.0)
                parts.Add("vignette " + (Vignette * 100.0).ToString("F0") + "%");
            if (Flare > 0.0)
                parts.Add("lens flare " + (Flare * 100.0).ToString("F0") + "%");
            return parts.Count == 0 ? "none" : string.Join(", ", parts.ToArray());
        }
    }

    /// <summary>
    /// The camera's view-projections for the motion blur, the lens's constants (Lens.shader's globals), set
    /// in its OnPreCull. Un-jittered on purpose: the blur's velocity is the camera's motion, not TAA's sub-pixel
    /// shift, so a still camera's velocity is exactly 0. Only while the motion blur or the lens is on.
    /// </summary>
    public sealed class LensCamera : MonoBehaviour
    {
        private static readonly int IdCur = Shader.PropertyToID("_RLCurVP");
        private static readonly int IdPrev = Shader.PropertyToID("_RLPrevVP");
        private static readonly int IdCamToWorld = Shader.PropertyToID("_RLCamToWorld");
        private static readonly int IdLens = Shader.PropertyToID("_RLLens");
        private static readonly int IdLens2 = Shader.PropertyToID("_RLLens2");
        private static readonly int IdLens3 = Shader.PropertyToID("_RLLens3");

        public LensShape Shape = new LensShape();

        private Camera _camera;
        private Matrix4x4 _previous;
        private bool _hasPrevious;

        private void OnPreCull()
        {
            if (_camera == null)
                _camera = GetComponent<Camera>();
            if (_camera == null || Shape == null)
                return;

            Matrix4x4 now = ViewProjection(_camera);
            Shader.SetGlobalMatrix(IdCur, now);
            Shader.SetGlobalMatrix(IdCamToWorld, _camera.cameraToWorldMatrix);
            Shader.SetGlobalMatrix(IdPrev, _hasPrevious ? _previous : now);
            _previous = now;
            _hasPrevious = true;

            float tanV = Mathf.Tan(0.5f * Mathf.Deg2Rad * _camera.fieldOfView);
            float tanH = tanV * _camera.aspect;
            Shader.SetGlobalVector(IdLens, new Vector4((float)Shape.Vignette, (float)Shape.Chromatic, (float)Shape.Flare, 0f));
            Shader.SetGlobalVector(IdLens2, new Vector4((float)Shape.K1, (float)Shape.K2, (float)Shape.Panini, tanH));
            Shader.SetGlobalVector(IdLens3, new Vector4(tanV, 0f, 0f, 0f));
        }

        private void OnDisable()
        {
            _hasPrevious = false;
        }

        /// <summary>The view-projection of the camera's own projection, un-jittered, in the GPU's convention.</summary>
        public static Matrix4x4 ViewProjection(Camera camera)
        {
            Matrix4x4 projection = camera.orthographic
                ? Matrix4x4.Ortho(-camera.orthographicSize * camera.aspect, camera.orthographicSize * camera.aspect,
                    -camera.orthographicSize, camera.orthographicSize, camera.nearClipPlane, camera.farClipPlane)
                : Matrix4x4.Perspective(camera.fieldOfView, camera.aspect, camera.nearClipPlane, camera.farClipPlane);
            return GL.GetGPUProjectionMatrix(projection, false) * camera.worldToCameraMatrix;
        }
    }

    /// <summary>
    /// The lens's image pass (Lens.shader passes 11-13): the flare's bright parts and ghosts at quarter size,
    /// then the lens (panini, distortion, chromatic aberration, vignette, the flare added). An image effect after
    /// the anti-aliasing and before the tone (LensHost keeps it there). Off: not on the camera at all.
    /// </summary>
    public sealed class LensEffect : MonoBehaviour
    {
        private static readonly int IdTexel = Shader.PropertyToID("_RLLensTexel");
        private static readonly int IdBright = Shader.PropertyToID("_RLFlareBright");
        private static readonly int IdFlare = Shader.PropertyToID("_RLFlare");

        public Material Material;

        /// <summary>The flare on: its two passes run (else the lens alone).</summary>
        public bool FlareOn;

        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            if (Material == null)
            {
                Graphics.Blit(source, destination);
                return;
            }

            Shader.SetGlobalVector(IdTexel, new Vector4(1f / source.width, 1f / source.height, 0f, 0f));
            if (FlareOn)
            {
                int w = Mathf.Max(1, source.width / 4), h = Mathf.Max(1, source.height / 4);
                RenderTexture bright = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
                RenderTexture ghosts = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
                bright.filterMode = FilterMode.Bilinear;
                ghosts.filterMode = FilterMode.Bilinear;
                Graphics.Blit(source, bright, Material, 11);
                Shader.SetGlobalTexture(IdBright, bright);
                Graphics.Blit(bright, ghosts, Material, 12);
                Shader.SetGlobalTexture(IdFlare, ghosts);
                Graphics.Blit(source, destination, Material, 13);
                RenderTexture.ReleaseTemporary(bright);
                RenderTexture.ReleaseTemporary(ghosts);
            }
            else
            {
                Shader.SetGlobalTexture(IdFlare, Texture2D.blackTexture);
                Graphics.Blit(source, destination, Material, 13);
            }
        }
    }

    /// <summary>
    /// Puts the camera work's components on the main camera: <see cref="LensCamera"/> (matrices, constants) while
    /// motion or the lens is on, <see cref="LensEffect"/> (the image pass) while the lens is on, in its place: after
    /// the anti-aliasing and the other effects, before the tone (which keeps itself last). Off means off: the
    /// components removed and the constants zeroed.
    /// </summary>
    public sealed class LensHost
    {
        private static readonly int IdLens = Shader.PropertyToID("_RLLens");
        private static readonly int IdLens2 = Shader.PropertyToID("_RLLens2");
        private static readonly int IdLens3 = Shader.PropertyToID("_RLLens3");

        private readonly Material _material;
        private Camera _camera;
        private LensCamera _matrices;
        private LensEffect _effect;
        private string _shape = "";
        private bool _loggedOn;

        private LensHost(Shader shader)
        {
            _material = new Material(shader) { name = "RealLightLensShape", hideFlags = HideFlags.HideAndDontSave };
        }

        /// <summary>Null when the shader is missing (logged by ShaderBundle).</summary>
        public static LensHost Create()
        {
            Shader shader = ShaderBundle.Get(ShaderBundle.Lens);
            return shader != null ? new LensHost(shader) : null;
        }

        public bool Attached
        {
            get { return _camera != null; }
        }

        /// <summary>Attached (and the picture drawn through it) for the motion and the lens's parts; detached when none is on.</summary>
        public void Attach(Camera camera, LensShape shape)
        {
            if (camera == null || shape == null || !shape.Any)
            {
                Detach();
                return;
            }

            string key = (shape.Motion ? "M" : "") + (shape.Lens ? "L" : "") + (shape.Flare > 0.0 ? "F" : "");
            if (camera != _camera)
                Detach();
            _camera = camera;

            if (shape.Motion || shape.Lens)
            {
                if (_matrices == null)
                    _matrices = camera.gameObject.AddComponent<LensCamera>();
                _matrices.Shape = shape;
            }
            else if (_matrices != null)
            {
                UnityEngine.Object.Destroy(_matrices);
                _matrices = null;
            }

            if (shape.Lens)
            {
                if (_effect == null || AfterOthers(camera, _effect))
                {
                    if (_effect != null)
                        UnityEngine.Object.Destroy(_effect);
                    _effect = camera.gameObject.AddComponent<LensEffect>();
                    _effect.Material = _material;
                }

                _effect.FlareOn = shape.Flare > 0.0;
            }
            else if (_effect != null)
            {
                UnityEngine.Object.Destroy(_effect);
                _effect = null;
            }

            if (!shape.Lens)
            {
                Shader.SetGlobalVector(IdLens, Vector4.zero);
                Shader.SetGlobalVector(IdLens2, Vector4.zero);
                Shader.SetGlobalVector(IdLens3, Vector4.zero);
            }

            if (key != _shape)
            {
                _shape = key;
                Log.Msg("lens: on '" + camera.name + "' -- " + shape.Describe() + (shape.Lens ? " (after the anti-aliasing, before the tone)" : ""));
            }
            _loggedOn = true;
        }

        /// <summary>Taken off: the components removed, the constants zeroed.</summary>
        public void Detach()
        {
            if (_camera == null && _matrices == null && _effect == null)
                return;

            if (_matrices != null)
                UnityEngine.Object.Destroy(_matrices);
            if (_effect != null)
                UnityEngine.Object.Destroy(_effect);
            _matrices = null;
            _effect = null;
            Shader.SetGlobalVector(IdLens, Vector4.zero);
            Shader.SetGlobalVector(IdLens2, Vector4.zero);
            Shader.SetGlobalVector(IdLens3, Vector4.zero);
            if (_loggedOn && _shape != "")
                Log.Msg("lens: Light and Shade's camera work off");
            _camera = null;
            _shape = "";
            _loggedOn = false;
        }

        public void Destroy()
        {
            Detach();
            UnityEngine.Object.Destroy(_material);
        }

        /// <summary>True when an enabled image effect other than the tone (kept last by its own) draws after ours.</summary>
        private static bool AfterOthers(Camera camera, MonoBehaviour ours)
        {
            bool seen = false;
            foreach (MonoBehaviour b in camera.GetComponents<MonoBehaviour>())
            {
                if (b == ours)
                    seen = true;
                else if (seen && b != null && b.enabled && !(b is ToneEffect) && IsEffect(b))
                    return true;
            }

            return false;
        }

        private static bool IsEffect(MonoBehaviour b)
        {
            return b.GetType().GetMethod("OnRenderImage", System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic) != null;
        }
    }
}
