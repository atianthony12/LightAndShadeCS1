using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Lighting
{
    /// <summary>
    /// Tone by the sun on the main camera (RealLight/Tone, <see cref="Tone"/>): an image effect added
    /// last to the camera's own, so it draws the finished picture after the game's tonemapper and
    /// colour LUT (and Render It!'s effects, when they were there first). Nothing of the game's is
    /// changed: detached, the component is gone.
    /// </summary>
    public sealed class TonePass
    {
        private static readonly int IdRange = Shader.PropertyToID("_RLToneRange");
        private static readonly int IdTable = Shader.PropertyToID("_RLToneTable");
        private static readonly int IdDefinition = Shader.PropertyToID("_RLDefinition");
        private static readonly int IdDefinitionTrees = Shader.PropertyToID("_RLDefTrees");
        private static readonly int IdThin = Shader.PropertyToID("_RLDefThin");
        private static readonly int IdThinSize = Shader.PropertyToID("_RLDefThinSize");
        private static readonly int IdGroundTable = Shader.PropertyToID("_RLGroundTable");
        private static readonly int IdGroundTone = Shader.PropertyToID("_RLGroundTone");
        private static readonly int IdToneKeep = Shader.PropertyToID("_RLToneKeep");
        private static readonly int IdGrade = Shader.PropertyToID("_RLGrade");
        private static readonly int IdGradeWarm = Shader.PropertyToID("_RLGradeWarm");

        // Before the final pass, for the definition: there the normals' alpha is known good (the shade by pixel reads it).
        private const CameraEvent ThinEvent = CameraEvent.BeforeFinalPass;
        private const int ThinPass = 3;

        private readonly Material _material;
        private readonly Vector4[] _table = new Vector4[Tone.Size];
        private readonly Vector4[] _ground = new Vector4[Tone.Size];
        private bool _identity;
        private ToneEffect _effect;
        private Camera _camera;
        private bool _defined;
        private RenderTexture _thin;
        private CommandBuffer _thinBuffer;

        private TonePass(Shader shader)
        {
            _material = new Material(shader) { name = "RealLightTone", hideFlags = HideFlags.HideAndDontSave };
            _material.SetVector(IdRange, new Vector4((float)Tone.From, (float)(1.0 / (Tone.To - Tone.From)), Tone.Size - 1, 0f));
            _material.SetVectorArray(IdTable, _table);
            _material.SetVector(IdDefinition, Vector4.zero);
            _material.SetVectorArray(IdGroundTable, _ground);
            _material.SetFloat(IdGroundTone, 0f);
            _material.SetVector(IdGrade, new Vector4(1f, 1f, 1f, 0f));
            _material.SetVector(IdGradeWarm, new Vector4(1f, 1f, 1f, 0f));
            _preCull = PreCull;
            Camera.onPreCull += _preCull;
        }

        private readonly Camera.CameraCallback _preCull;

        /// <summary>
        /// As the camera begins a render: the trees-apart mask at a quarter of the render's size (Dynamic Resolution /
        /// Lumina give the camera a target of the screen x a factor only for the render: <see cref="RenderSize"/>).
        /// </summary>
        private void PreCull(Camera camera)
        {
            if (camera != null && camera == _camera && _thin != null)
                KeepThin();
        }

        /// <summary>Null when the shader is missing or unsupported here (logged by ShaderBundle): the picture as it is.</summary>
        public static TonePass Create()
        {
            Shader shader = ShaderBundle.Get(ShaderBundle.Tone);
            return shader != null ? new TonePass(shader) : null;
        }

        public bool Attached
        {
            get { return _effect != null; }
        }

        /// <summary>Where it is attached, for the log.</summary>
        public string Where
        {
            get { return _effect != null && _camera != null ? "'" + _camera.name + "'" : "nowhere"; }
        }

        /// <summary>On this camera (the main one), last of its image effects; moves over if the main camera changed.</summary>
        public void Attach(Camera camera)
        {
            if (camera == null)
            {
                Detach();
                return;
            }

            if (camera == _camera && _effect != null)
            {
                // Made if missing; its size follows each render (PreCull), not the tick's (the screen's).
                if (_thin == null)
                    KeepThin();

                // Another image effect added since (a mod's, later in the load) would draw after the
                // tone: the tone goes back to the end.
                string after = EffectAfter(camera, _effect);
                if (after == null)
                    return;

                UnityEngine.Object.Destroy(_effect);
                _effect = camera.gameObject.AddComponent<ToneEffect>();
                _effect.Material = _material;
                _effect.Defined = _defined;
                Log.Msg("tone: back to the last of the image effects, after " + after);
                return;
            }

            Detach();
            _effect = camera.gameObject.AddComponent<ToneEffect>();
            _effect.Material = _material;
            _effect.Defined = _defined;
            _camera = camera;
            // The definition leaves the sky out by the depth.
            camera.depthTextureMode |= DepthTextureMode.Depth;
            KeepThin();
            Log.Msg("tone: by the sun on " + Where + ", the last of its image effects (" + Effects(camera) + ")");
        }

        public void Detach()
        {
            if (_camera == null && _effect == null)
                return;

            DropThin();

            // A camera destroyed with the city takes the component with it (Unity's null).
            if (_effect != null)
                UnityEngine.Object.Destroy(_effect);

            _effect = null;
            _camera = null;
            Log.Msg("tone: off (the picture as the game, the LUT and Render It! leave it)");
        }

        /// <summary>Trees and grass's share of each block, drawn before the final pass, at a quarter of the camera's size.</summary>
        private void KeepThin()
        {
            int w = Mathf.Max(1, _camera.pixelWidth / 4), h = Mathf.Max(1, _camera.pixelHeight / 4);
            if (_thin != null)
            {
                // Resized in place: the buffer still names it.
                if (RenderSize.Fit(_thin, w, h))
                {
                    _material.SetVector(IdThinSize, new Vector4(1f / (w * 4), 1f / (h * 4), 0f, 0f));
                    RenderSize.Note("the definition's trees-apart mask (a quarter of the picture)", _camera, w, h);
                }

                return;
            }

            DropThin();
            RenderTextureFormat format = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.R8) ? RenderTextureFormat.R8 : RenderTextureFormat.ARGB32;
            _thin = new RenderTexture(w, h, 0, format, RenderTextureReadWrite.Linear) { name = "RealLightDefinitionThin", filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            _thin.Create();
            _material.SetTexture(IdThin, _thin);
            _material.SetVector(IdThinSize, new Vector4(1f / (w * 4), 1f / (h * 4), 0f, 0f));
            _thinBuffer = new CommandBuffer { name = "RealLight definition, trees apart" };
            _thinBuffer.Blit(Texture2D.blackTexture, _thin, _material, ThinPass);
            _camera.AddCommandBuffer(ThinEvent, _thinBuffer);
        }

        private void DropThin()
        {
            if (_thinBuffer != null)
            {
                if (_camera != null)
                    _camera.RemoveCommandBuffer(ThinEvent, _thinBuffer);
                _thinBuffer.Release();
                _thinBuffer = null;
            }

            if (_thin != null)
            {
                _thin.Release();
                UnityEngine.Object.Destroy(_thin);
                _thin = null;
            }

            _material.SetTexture(IdThin, Texture2D.blackTexture);
        }

        /// <summary>This frame's table (<see cref="Tone.Table"/>).</summary>
        public void SetTable(float[] table)
        {
            for (int i = 0; i < Tone.Size; i++)
                _table[i] = new Vector4(table[i * 4], table[i * 4 + 1], table[i * 4 + 2], table[i * 4 + 3]);

            _material.SetVectorArray(IdTable, _table);
            _identity = Tone.IsIdentity(table);
        }

        /// <summary>
        /// This frame's dusk and night tone (<see cref="Tone.GroundTable"/>), drawn on everything but
        /// the sky; null: none (the shader skips it whole).
        /// <paramref name="day"/>: the day tone (<see cref="Tone.DayTable"/>), which strong colours, near-whites and what is hazed
        /// into the sky do not take.
        /// </summary>
        public void SetGround(float[] table, bool day = false)
        {
            // Under the dusk and night tone with the tone's own table all 0 (the night) the shader passes the
            // colour through to the bit, the sky included; without it, as before (Toned on every pixel).
            _material.SetFloat(IdToneKeep, table != null && _identity ? 1f : 0f);
            if (table == null)
            {
                _material.SetFloat(IdGroundTone, 0f);
                return;
            }

            for (int i = 0; i < Tone.Size; i++)
                _ground[i] = new Vector4(table[i * 4], table[i * 4 + 1], table[i * 4 + 2], table[i * 4 + 3]);

            _material.SetVectorArray(IdGroundTable, _ground);
            _material.SetFloat(IdGroundTone, day ? 2f : 1f);
        }

        /// <summary>
        /// This frame's definition (<see cref="Definition"/>) at a strength, 1 = DLSS 5's; 0 draws none;
        /// <paramref name="trees"/> the share of its deepening that trees and grass keep.
        /// </summary>
        public void SetDefinition(double strength, double trees)
        {
            _defined = strength > 0.0;
            _material.SetFloat(IdDefinitionTrees, (float)trees);
            _material.SetVector(IdDefinition, new Vector4((float)(Definition.Dark * strength), (float)(Definition.Bright * strength),
                                                          (float)(Definition.Lift * strength), _defined ? 1f : 0f));
            if (_effect != null)
                _effect.Defined = _defined;
        }

        /// <summary>
        /// The Quick settings' grade (<see cref="Grade"/>), the last step of pass 0: _RLGrade = (contrast, 1 / gamma, saturation,
        /// 1 while drawn), _RLGradeWarm = the white balance's gains. Neutral: not drawn (the flag 0), the picture to the bit.
        /// </summary>
        public void SetGrade(double contrast, double gamma, double saturation, double warmth)
        {
            bool on = !Grade.IsNeutral(contrast, gamma, saturation, warmth);
            Rgb warm = Grade.WarmthGains(warmth);
            _material.SetVector(IdGrade, new Vector4((float)contrast, (float)(1.0 / gamma), (float)saturation, on ? 1f : 0f));
            _material.SetVector(IdGradeWarm, new Vector4((float)warm.R, (float)warm.G, (float)warm.B, 0f));
        }

        public void Destroy()
        {
            Camera.onPreCull -= _preCull;
            Detach();
            UnityEngine.Object.Destroy(_material);
        }

        /// <summary>The camera's image effects in their order (the behaviours with an OnRenderImage), enabled or not.</summary>
        private static string Effects(Camera camera)
        {
            var names = new List<string>();
            foreach (MonoBehaviour b in camera.GetComponents<MonoBehaviour>())
            {
                if (IsEffect(b))
                    names.Add(b.GetType().Name + (b.enabled ? "" : " (off)"));
            }

            return string.Join(", ", names.ToArray());
        }

        /// <summary>The first enabled image effect after ours on the camera, or null.</summary>
        private static string EffectAfter(Camera camera, ToneEffect ours)
        {
            bool seen = false;
            foreach (MonoBehaviour b in camera.GetComponents<MonoBehaviour>())
            {
                if (b == ours)
                    seen = true;
                else if (seen && b != null && b.enabled && IsEffect(b))
                    return b.GetType().Name;
            }

            return null;
        }

        private static readonly Dictionary<System.Type, bool> EffectTypes = new Dictionary<System.Type, bool>();

        private static bool IsEffect(MonoBehaviour b)
        {
            if (b == null)
                return false;

            System.Type type = b.GetType();
            bool effect;
            if (!EffectTypes.TryGetValue(type, out effect))
            {
                effect = type.GetMethod("OnRenderImage", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) != null;
                EffectTypes[type] = effect;
            }

            return effect;
        }
    }

    /// <summary>
    /// The pass itself: the finished picture through RealLight/Tone -- with the definition, its 4 x 4
    /// blocks first at a quarter size (pass 1), then those blurred one way and the other (pass 2).
    /// </summary>
    public sealed class ToneEffect : MonoBehaviour
    {
        private static readonly int IdBlur = Shader.PropertyToID("_RLDefBlur");
        private static readonly int IdBlurDir = Shader.PropertyToID("_RLDefBlurDir");
        private static readonly int IdNear = Shader.PropertyToID("_RLDefNear");
        private static readonly int IdMean = Shader.PropertyToID("_RLDefMean");

        public Material Material;
        public bool Defined;

        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            if (Material == null)
            {
                Graphics.Blit(source, destination);
                return;
            }

            if (!Defined)
            {
                Graphics.Blit(source, destination, Material, 0);
                return;
            }

            int w = Mathf.Max(1, source.width / 4), h = Mathf.Max(1, source.height / 4);
            // The blocks with their mean depth in b, carried through the blur (2026-12-06, Definition.DepthSigma /
            // AroundSigma): four channels in all three (RGHalf before).
            RenderTexture near = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            RenderTexture across = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            RenderTexture mean = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            near.filterMode = FilterMode.Bilinear;
            across.filterMode = FilterMode.Bilinear;
            mean.filterMode = FilterMode.Bilinear;

            float sigma, step;
            int taps;
            Definition.Blur(source.height, out sigma, out taps, out step);
            Material.SetVector(IdBlur, new Vector4(sigma, taps, step, 0f));
            Graphics.Blit(source, near, Material, 1);
            Material.SetVector(IdBlurDir, new Vector4(1f, 0f, 0f, 0f));
            Graphics.Blit(near, across, Material, 2);
            Material.SetVector(IdBlurDir, new Vector4(0f, 1f, 0f, 0f));
            Graphics.Blit(across, mean, Material, 2);
            Material.SetTexture(IdNear, near);
            Material.SetTexture(IdMean, mean);
            Graphics.Blit(source, destination, Material, 0);
            RenderTexture.ReleaseTemporary(mean);
            RenderTexture.ReleaseTemporary(across);
            RenderTexture.ReleaseTemporary(near);
        }
    }
}
