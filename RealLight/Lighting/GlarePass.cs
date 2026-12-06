using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Lighting
{
    /// <summary>
    /// Glare (step 11e, RealLight/Glare): a few per cent of all the light spread over a wide point
    /// spread, on the camera's HDR picture before any image effect -- the game's tonemapper, Real
    /// Light's picture, the LUT and the air all come after, so it is the scene's light that spreads,
    /// before any curve. One command buffer at CameraEvent.BeforeImageEffects, the last there (after
    /// the sun's disc, which the sky draws at that event): <see cref="Levels"/> levels down from half
    /// size, each mixed with the one below on the way up by <see cref="Scatter"/>, the widest the
    /// last; then picture = lerp(picture, glare, strength). Every level is a normalised blur, so the
    /// picture's light is moved, not made (tools\test-glare-shader.ps1: the sum kept).
    /// </summary>
    public sealed class GlarePass
    {
        /// <summary>The pyramid's levels below the picture (half size first): at 2560 x 1440 the last is 40 x 22 texels.</summary>
        public const int Levels = 6;

        /// <summary>How much of each level's light is the wider one's (Unity HDRP's bloom default 0.7): the spread's tail.</summary>
        public const float Scatter = 0.7f;

        private const CameraEvent At = CameraEvent.BeforeImageEffects;

        private static readonly int IdTexel = Shader.PropertyToID("_RLGlareTexel");
        private static readonly int IdLow = Shader.PropertyToID("_RLGlareLow");
        private static readonly int IdGlare = Shader.PropertyToID("_RLGlare");
        private static readonly int IdWide = Shader.PropertyToID("_RLGlareWide");
        private static readonly int IdWideSize = Shader.PropertyToID("_RLGlareWideSize");
        private static readonly int IdNightAir = Shader.PropertyToID("_RLNightAir");
        private static readonly int IdStar = Shader.PropertyToID("_RLStar");
        private static readonly int IdDirt = Shader.PropertyToID("_RLDirt");
        private static readonly int IdDirtParams = Shader.PropertyToID("_RLDirtParams");
        private static readonly int IdStreak = Shader.PropertyToID("_RLGlareStreak");
        private static Texture2D _dirtMap;

        /// <summary>
        /// The night air: the share of the city's light (the widest level) the air over it scatters back
        /// over the sky at night, clear. A look, not a measurement: a lit city's glow over the dark
        /// sky, the colour its lamps give it.
        /// </summary>
        public const float NightAirStrength = 0.12f;

        /// <summary>The night air: metres over which a surface's veil reaches 63% (the far city hazed, the near one clear).</summary>
        public const float NightAirReach = 2500f;

        /// <summary>The night air in fog and rain: x (1 + this x fog + this x rain).</summary>
        public const float FogAir = 2f, RainAir = 1f;

        /// <summary>
        /// The lamps' halos at night: the glare's strength x (1 + these: clear, x the air's haze, x rain). The haze
        /// (Air.HazeShare: the game's fog and the Visibility row, 0 in the clearest air) took the fog's place on
        /// 2026-11-22 (the author, with the night reference pictures: "the haze around the lights ... especially when on hazy
        /// days"): the same 1.5 at no fog and at the thickest, a lower Visibility row now hazes them too.
        /// </summary>
        public const float NightHalo = 0.5f, HazeHalo = 1.5f, RainHalo = 1f;

        private readonly Material _material;
        private readonly CommandBuffer _buffer;
        private Camera _camera;
        private int _width, _height;
        private float _strength;
        private float _halo = 1f;
        private float _loggedNight = -1f;
        private bool _movedLogged;
        private float _stars, _dirt;
        private int _blades;
        private bool _streaks, _streakLogged, _dirtLogged;

        private readonly Camera.CameraCallback _preCull;

        private GlarePass(Shader shader)
        {
            _material = new Material(shader) { name = "RealLightGlare", hideFlags = HideFlags.HideAndDontSave };
            _buffer = new CommandBuffer { name = "RealLight glare" };
            _preCull = PreCull;
            Camera.onPreCull += _preCull;
        }

        /// <summary>
        /// As the camera begins a render: the pyramid made again, in place, when the render's size is not the one it
        /// was made for (Dynamic Resolution / Lumina give the camera a target of the screen x a factor only for the
        /// render, and it may render twice a frame at two sizes: <see cref="RenderSize"/>).
        /// </summary>
        private void PreCull(Camera camera)
        {
            if (camera == null || camera != _camera)
                return;
            int width = Math.Max(1, camera.pixelWidth), height = Math.Max(1, camera.pixelHeight);
            if (width == _width && height == _height)
                return;
            Build(width, height, _streaks);
            RenderSize.Note("the glare", camera, width, height);
        }

        /// <summary>Null when the shader is missing or unsupported here (logged by ShaderBundle).</summary>
        public static GlarePass Create()
        {
            Shader shader = ShaderBundle.Get(ShaderBundle.Glare);
            return shader != null ? new GlarePass(shader) : null;
        }

        public bool Attached
        {
            get { return _camera != null; }
        }

        public string Where
        {
            get { return _camera != null ? "'" + _camera.name + "' before its image effects" : "nowhere"; }
        }

        /// <summary>The night air's share of the widest level added over the sky, as last set (<see cref="Night"/>; 0 by day or off).</summary>
        public float NightAirShare { get; private set; }

        /// <summary>
        /// On this camera at this strength (0..1); made again when its size or its streaks change; kept last at its
        /// event. The stars (0..1 share, a streak pair per aperture blade: 2 or more) and the dirt (0..1 share) shape
        /// the glare, each a normalised mix: the light kept (2026-11-06).
        /// </summary>
        public void Attach(Camera camera, float strength, float stars = 0f, int blades = 0, float dirt = 0f)
        {
            _strength = Mathf.Clamp01(strength);
            _stars = Mathf.Clamp01(stars);
            _blades = Math.Max(0, blades);
            _dirt = Mathf.Clamp01(dirt);
            bool streaks = _stars > 0f && _blades >= 2;
            Shader.SetGlobalVector(IdGlare, new Vector4(Scatter, Mathf.Clamp01(_strength * _halo), 0f, 0f));
            Shader.SetGlobalVector(IdStar, new Vector4(streaks ? _stars : 0f, _blades, 0f, 0f));
            Shader.SetGlobalVector(IdDirtParams, new Vector4(_dirt > 0f && DirtTexture != null ? _dirt : 0f, 0f, 0f, 0f));
            if (_dirt > 0f && DirtTexture != null)
                Shader.SetGlobalTexture(IdDirt, DirtTexture);
            if (streaks != _streakLogged || (_dirt > 0f) != _dirtLogged)
            {
                _streakLogged = streaks;
                _dirtLogged = _dirt > 0f;
                Log.Msg("glare: " + (streaks ? "star streaks " + (_stars * 100f).ToString("F0") + "% (" + _blades + " lines, the blades)" : "no star streaks") +
                        "; " + (_dirt > 0f ? "lens dirt " + (_dirt * 100f).ToString("F0") + "%" : "no lens dirt"));
            }

            if (camera == null)
            {
                Detach();
                return;
            }

            // The size is the render's, taken as it begins (PreCull): on the tick the camera reports the screen's.
            if (camera != _camera || streaks != _streaks)
            {
                bool moved = camera != _camera;
                Detach();
                if (!camera.allowHDR)
                    Log.Warn("glare: '" + camera.name + "' draws without HDR -- the glare spreads the clipped picture");
                Build(!moved && _width > 0 ? _width : Math.Max(1, camera.pixelWidth), !moved && _height > 0 ? _height : Math.Max(1, camera.pixelHeight), streaks);
                camera.AddCommandBuffer(At, _buffer);
                _camera = camera;
                if (moved)
                    Log.Msg("glare: on " + Where + " -- " + (_strength * 100f).ToString("F0") + "% of the light spread over " + Levels +
                            " levels from half size (" + Math.Max(1, _width >> Levels) + " x " + Math.Max(1, _height >> Levels) +
                            " the widest), each " + (Scatter * 100f).ToString("F0") + "% the wider one's; energy kept, no threshold");
            }

            KeepLast();
        }

        /// <summary>
        /// Every frame: the night (0 by day, 1 from 10 degrees under the horizon), the game's fog, the air's haze
        /// (Air.HazeShare) and the rain (0..1), the setting (0 off) and the share of the veil kept (1; less under Cinematic's
        /// sky, SkyStyle.VeilTaken): the lamps' halos and the city's glow in the air.
        /// </summary>
        public void Night(float night, float fog, float haze, float rain, float setting, float veil)
        {
            float n = Mathf.Clamp01(night) * Mathf.Max(0f, setting);
            fog = Mathf.Clamp01(fog);
            haze = Mathf.Clamp01(haze);
            rain = Mathf.Clamp01(rain);
            _halo = HaloFactor(n, haze, rain);
            float air = NightAirStrength * n * (1f + FogAir * fog + RainAir * rain) * Mathf.Clamp01(veil);
            NightAirShare = air;
            Shader.SetGlobalVector(IdGlare, new Vector4(Scatter, Mathf.Clamp01(_strength * _halo), 0f, 0f));
            Shader.SetGlobalVector(IdNightAir, new Vector4(air, NightAirReach, 0f, 0f));

            float logged = Mathf.Round(air * 100f) / 100f + 1000f * Mathf.Round(_halo * 20f);
            if (Math.Abs(logged - _loggedNight) > 1e-4f)
            {
                _loggedNight = logged;
                Log.Msg(air > 0f || _halo > 1f
                    ? "glare: the night air -- the city's glow " + (air * 100f).ToString("F0") + "% over the sky" +
                      (veil < 1f ? " (" + (Mathf.Clamp01(veil) * 100f).ToString("F0") + "% of it under Cinematic's sky)" : "") +
                      ", the lamps' halos x" + _halo.ToString("F2") + " (fog " + (fog * 100f).ToString("F0") + "%, haze " + (haze * 100f).ToString("F0") +
                      "%, rain " + (rain * 100f).ToString("F0") + "%)"
                    : "glare: no night air (day, or off)");
            }
        }

        /// <summary>PURE. The lamps' halos: the glare's strength x this (n: the night x the Night air row; haze, rain 0..1).</summary>
        public static float HaloFactor(float n, float haze, float rain)
        {
            return 1f + n * (NightHalo + HazeHalo * Mathf.Clamp01(haze) + RainHalo * Mathf.Clamp01(rain));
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
        }

        public void Destroy()
        {
            Camera.onPreCull -= _preCull;
            Detach();
            _buffer.Release();
            UnityEngine.Object.Destroy(_material);
        }

        /// <summary>
        /// The lens dirt (2026-11-06): a procedural smudge pattern of mean 1 (LensMath.Dirt), made once, 256 texels,
        /// the whole picture over it once. Null where the card lacks single-channel float textures.
        /// </summary>
        public static Texture2D DirtTexture
        {
            get
            {
                if (_dirtMap == null && SystemInfo.SupportsTextureFormat(TextureFormat.RFloat))
                {
                    const int size = 256;
                    float[] field = LensMath.Dirt(size, 7);
                    var colours = new Color[size * size];
                    for (int i = 0; i < colours.Length; i++)
                        colours[i] = new Color(field[i], 0f, 0f, 1f);
                    _dirtMap = new Texture2D(size, size, TextureFormat.RFloat, false, true)
                    {
                        name = "RealLight lens dirt",
                        hideFlags = HideFlags.HideAndDontSave,
                        wrapMode = TextureWrapMode.Clamp,
                        filterMode = FilterMode.Bilinear,
                    };
                    _dirtMap.SetPixels(colours);
                    _dirtMap.Apply(false, true);
                }

                return _dirtMap;
            }
        }

        /// <summary>The pyramid for a picture this size: down from the camera's target, up, onto it (and the stars' streaks, when on).</summary>
        private void Build(int width, int height, bool stars)
        {
            _width = width;
            _height = height;
            _streaks = stars;
            _buffer.Clear();
            var down = new int[Levels];
            var up = new int[Levels];
            var w = new int[Levels];
            var h = new int[Levels];
            for (int i = 0; i < Levels; i++)
            {
                w[i] = Math.Max(1, width >> (i + 1));
                h[i] = Math.Max(1, height >> (i + 1));
                down[i] = Shader.PropertyToID("_RLGlareDown" + i);
                up[i] = Shader.PropertyToID("_RLGlareUp" + i);
                _buffer.GetTemporaryRT(down[i], w[i], h[i], 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            }

            _buffer.SetGlobalVector(IdTexel, new Vector4(1f / width, 1f / height, 0f, 0f));
            _buffer.Blit(BuiltinRenderTextureType.CameraTarget, down[0], _material, 0);
            for (int i = 1; i < Levels; i++)
            {
                _buffer.SetGlobalVector(IdTexel, new Vector4(1f / w[i - 1], 1f / h[i - 1], 0f, 0f));
                _buffer.Blit(down[i - 1], down[i], _material, 0);
            }

            // Up: each level mixed with the wider one (the widest is its own), into its own target.
            int below = down[Levels - 1];
            for (int i = Levels - 2; i >= 0; i--)
            {
                _buffer.GetTemporaryRT(up[i], w[i], h[i], 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
                _buffer.SetGlobalTexture(IdLow, below);
                _buffer.SetGlobalVector(IdTexel, new Vector4(1f / w[i + 1], 1f / h[i + 1], 0f, 0f));
                _buffer.Blit(down[i], up[i], _material, 1);
                below = up[i];
            }

            _buffer.SetGlobalTexture(IdWide, down[Levels - 1]);
            _buffer.SetGlobalVector(IdWideSize, new Vector4(w[Levels - 1], h[Levels - 1], 0f, 0f));

            // The stars (when on): the quarter-size level's streaks, a normalised spread of its own, read by the composite.
            int streak = Shader.PropertyToID("_RLGlareStreakTemp");
            if (stars)
            {
                _buffer.GetTemporaryRT(streak, w[1], h[1], 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
                _buffer.SetGlobalVector(IdTexel, new Vector4(1f / w[1], 1f / h[1], 0f, 0f));
                _buffer.Blit(up[1], streak, _material, 3);
                _buffer.SetGlobalTexture(IdStreak, streak);
            }

            _buffer.Blit(below, BuiltinRenderTextureType.CameraTarget, _material, 2);
            if (stars)
                _buffer.ReleaseTemporaryRT(streak);
            for (int i = 0; i < Levels; i++)
            {
                _buffer.ReleaseTemporaryRT(down[i]);
                if (i < Levels - 1)
                    _buffer.ReleaseTemporaryRT(up[i]);
            }
        }

        /// <summary>
        /// Last of the camera's buffers before its image effects: the sky draws the sun's disc there
        /// (SkyOverlay, while the clouds' coverage is read), the brightest thing to spread. Unity only
        /// appends: taken off and added again when anything came after.
        /// </summary>
        private void KeepLast()
        {
            if (_camera == null)
                return;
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
                    Log.Msg("glare: put last before the image effects on '" + _camera.name + "' (after " + (there.Length - 1) + " other buffer(s) there)");
                }
            }
            catch (Exception e)
            {
                Log.Warn("glare: could not keep last before the image effects -- " + e.Message);
            }
        }
    }
}
