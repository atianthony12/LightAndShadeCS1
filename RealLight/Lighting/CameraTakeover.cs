using System;
using System.Collections.Generic;
using System.Reflection;
using ColossalFramework;
using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// The picture (<see cref="Picture"/>, RealLight/Camera) in the game's own tonemapper's place,
    /// and the game's colour LUT off -- Real Glass's verified takeover (2026-09-30, run in the
    /// author's game).
    /// </summary>
    /// <remarks>
    /// Since step 9 (2026-10-24) the picture is the look the author had with Relight2 Lush, fitted:
    /// no LUT is needed, and one on top would double its contrast (the player can keep theirs).
    /// What the LUT kept off (the real sky, and the map's edge as it fades into the sky below the
    /// horizon: RealLight/SkyLut's weight, the same globals) keeps the GAME's tonemapper here, so the
    /// sky looks as it did: the camera's own Filmic settings, read every quarter second, as globals
    /// (_RLCamGame*; the air shows its sky through the same).
    ///
    /// ColossalFramework.ToneMapping.OnRenderImage (IL): CheckResources (its public m_Shader, else
    /// Shader.Find("Hidden/Tonemapping")) -> PostProcessEffect.CheckShaderAndCreateMaterial keeps its
    /// PRIVATE m_Material while that material's shader IS m_Shader, else makes a new one -> sets its
    /// own parameters on it -> Graphics.Blit(source, destination, m_Material) with every pass. So:
    /// m_Shader = ours and m_Material = an instance of ours (made again if the game's OnDisable
    /// destroys it), and everything our shader reads is GLOBAL (_RLCam*): the frame goes through the
    /// picture exactly where the game's chain has its tonemapper (the author's camera, logged
    /// 2026-09-30: CameraController, FogEffect (off), DayNightFogEffect, Bloom, DepthOfField (off),
    /// ToneMapping, ColorCorrectionLut, ColorCorrectionLut (off), OverlayEffect, TiltShiftEffect
    /// (off), FilmGrainEffect, SMAA (off), ...). Every ColorCorrectionLut on the camera is switched
    /// off (unless the player keeps the map's LUT). Nothing in the game toggles the tonemapper or the
    /// LUTs (IL). Given back: m_Shader as it was, m_Material null (the game makes its own again),
    /// enabled states as they were.
    ///
    /// Render It!'s Post-processing Stack (PostProcessingBehaviour.profile.colorGrading.enabled):
    /// with its colour grading on, the picture is Render It!'s, and this stands aside.
    /// </remarks>
    public sealed class CameraTakeover
    {
        private static readonly int IdGame = Shader.PropertyToID("_RLCamGame");
        private static readonly int IdGameFilmic = Shader.PropertyToID("_RLCamGameFilmic");
        private static readonly int IdGameFilmic2 = Shader.PropertyToID("_RLCamGameFilmic2");

        // The picture's constants (Picture.Uniforms: fixed numbers), their ids looked up once.
        private static int[] _uniformIds;
        private static Vector4[] _uniformValues;

        private static readonly FieldInfo MaterialField =
            typeof(ToneMapping).GetField("m_Material", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private readonly Shader _shader;
        private Material _material;

        private Camera _camera;
        private ToneMapping _tone;
        private Shader _gameShader;
        private bool _gameToneEnabled;
        private readonly List<ColorCorrectionLut> _luts = new List<ColorCorrectionLut>();
        private readonly List<bool> _lutEnabled = new List<bool>();

        private bool _keptLut;
        private Camera _loggedCamera;
        private string _standingAside;
        private bool _loggedNoTone;
        private bool _loggedRetake;

        private CameraTakeover(Shader shader)
        {
            _shader = shader;
            GameTone = AirOverlay.TonemapOf(null);
        }

        /// <summary>Null when the shader is missing or unsupported here (logged by ShaderBundle): the game's picture stays.</summary>
        public static CameraTakeover Create()
        {
            if (MaterialField == null)
            {
                Log.Warn("picture: ToneMapping has no m_Material field in this version of the game; the game's picture stays");
                return null;
            }

            Shader shader = ShaderBundle.Get(ShaderBundle.Camera);
            return shader != null ? new CameraTakeover(shader) : null;
        }

        /// <summary>The picture is ours on a camera now.</summary>
        public bool Taken
        {
            get { return _tone != null; }
        }

        /// <summary>The game's tonemapper as it was before ours took its place: what the sky keeps (off: the sky as it is).</summary>
        public GameTonemap GameTone { get; private set; }

        // The tonemapper held now and what its sky keeps, for the air's effect (it shows the sky the same way).
        private static ToneMapping _held;
        private static GameTonemap _heldSky;

        /// <summary>How the sky behind this tonemapper is shown: what the picture keeps for it while held, else the tonemapper as it is.</summary>
        public static GameTonemap SkyThrough(ToneMapping tone)
        {
            return tone != null && ReferenceEquals(tone, _held) ? _heldSky : AirOverlay.TonemapOf(tone);
        }

        /// <summary>
        /// Every quarter second while the picture is wanted: takes the tonemapper of this camera (the
        /// main one) and keeps it -- and the LUTs off, unless <paramref name="keepLut"/>.
        /// </summary>
        public void Hold(Camera camera, bool keepLut)
        {
            if (camera == null)
            {
                GiveBack();
                return;
            }

            if (camera != _camera)
                GiveBack();

            if (camera != _loggedCamera)
            {
                _loggedCamera = camera;
                LogChain(camera);
            }

            // Its stack may be on a stand-in camera (Lumina's / Dynamic Resolution's Camera.main), not the game's.
            string aside = RenderItGrading(RenderItStack.Holder(camera));
            if (aside != _standingAside)
            {
                _standingAside = aside;
                if (aside != null)
                    Log.Msg("picture: " + aside + " -- Render It!'s picture is drawn, Light and Shade's stands aside");
            }

            if (aside != null)
            {
                GiveBack();
                return;
            }

            ToneMapping tone = camera.GetComponent<ToneMapping>();
            if (tone == null)
            {
                if (!_loggedNoTone)
                {
                    _loggedNoTone = true;
                    Log.Warn("picture: '" + camera.name + "' has no ToneMapping; the game's picture stays");
                }

                GiveBack();
                return;
            }

            if (_tone == null)
            {
                _tone = tone;
                _camera = camera;
                _gameShader = tone.m_Shader;
                _gameToneEnabled = tone.enabled;
                Log.Msg("picture: Light and Shade's on '" + camera.name + "' in the game's tonemapper's place (it was " + Describe(tone) + ")");
            }
            else if (tone.m_Shader != _shader && !_loggedRetake)
            {
                _loggedRetake = true;
                Log.Warn("picture: something put another shader (" + (tone.m_Shader != null ? tone.m_Shader.name : "none") +
                         ") in the tonemapper; taken back (said once)");
            }

            if (_material == null)
                _material = new Material(_shader) { name = "RealLightCamera", hideFlags = HideFlags.HideAndDontSave };

            if (tone.m_Shader != _shader)
                tone.m_Shader = _shader;
            if (!ReferenceEquals(MaterialField.GetValue(tone), _material))
                MaterialField.SetValue(tone, _material);
            if (!tone.enabled)
                tone.enabled = true;

            _keptLut = keepLut;
            if (keepLut)
                LutsBack();
            else
                LutsOff(camera);

            // What the sky keeps: the game's tonemapper, its settings as they stand, whether it was on
            // or off when the picture took its place. (Taken while Render It!'s tonemapper row had it
            // off -- a profile switched back, 2026-10-24 -- the sky went through no tonemapper at
            // all: white. The picture's curve is fitted with the sky on the game's Filmic.)
            GameTone = AirOverlay.TonemapOf(tone, true);
            if (!GameTone.On)
                GameTone = GameTonemap.Author;
            _held = tone;
            _heldSky = GameTone;
            GameTonemap t = GameTone;
            Shader.SetGlobalVector(IdGame, new Vector4((float)t.Exposure, (float)(1.0 / t.White), (float)(1.0 / Math.Max(0.1, t.Gamma)), t.On ? 1f : 0f));
            Shader.SetGlobalVector(IdGameFilmic, new Vector4((float)t.A, (float)t.B, (float)t.C, (float)t.D));
            Shader.SetGlobalVector(IdGameFilmic2, new Vector4((float)t.E, (float)t.F, 0f, 0f));
        }

        /// <summary>
        /// Every frame after every Update while the picture is held: the tonemapper on, and the LUTs
        /// off unless kept, again at once if something switched them (Render It! does on an info-view
        /// change, by its tonemapper and LUT rows: until the next quarter second the picture went
        /// without its curve -- white -- or with a LUT on top).
        /// </summary>
        public void KeepOn()
        {
            if (_tone == null)
                return;

            if (!_tone.enabled)
                _tone.enabled = true;

            if (_keptLut)
                return;

            for (int i = 0; i < _luts.Count; i++)
            {
                if (_luts[i] != null && _luts[i].enabled)
                    _luts[i].enabled = false;
            }
        }

        /// <summary>The picture's constants (globals: harmless while nothing draws with them); every frame, as the other globals.</summary>
        public static void SetGlobals()
        {
            if (_uniformIds == null)
            {
                List<RealSky.Uniform> uniforms = Picture.Uniforms();
                _uniformIds = new int[uniforms.Count];
                _uniformValues = new Vector4[uniforms.Count];
                for (int i = 0; i < uniforms.Count; i++)
                {
                    RealSky.Uniform u = uniforms[i];
                    _uniformIds[i] = Shader.PropertyToID(u.Name);
                    _uniformValues[i] = new Vector4((float)u.X, (float)u.Y, (float)u.Z, (float)u.W);
                }
            }

            for (int i = 0; i < _uniformIds.Length; i++)
                Shader.SetGlobalVector(_uniformIds[i], _uniformValues[i]);

            Shader.SetGlobalVector(IdLights, new Vector4((float)Math.Max(0.0, Math.Min(1.0, ColouredLights)), (float)Picture.LightPurityFrom,
                                                          (float)Picture.LightPurityTo, -1f));
        }

        /// <summary>The Coloured lights row, 0..1 (LightController): how much an emitter keeps its own colour (Picture.ShowLight).</summary>
        public static double ColouredLights = Settings.Defaults.ColouredLights;

        private static readonly int IdLights = Shader.PropertyToID("_RLCamLights");

        /// <summary>The game's tonemapper and LUTs as they were.</summary>
        public void GiveBack()
        {
            LutsBack();

            if (_tone != null)
            {
                ToneMapping tone = _tone;
                _tone = null;
                if (tone != null)
                {
                    tone.m_Shader = _gameShader;
                    MaterialField.SetValue(tone, null);
                    tone.enabled = _gameToneEnabled;
                }

                Log.Msg("picture: the game's own tonemapper again");
            }

            GameTone = AirOverlay.TonemapOf(null);
            _held = null;

            _camera = null;
            if (_material != null)
            {
                UnityEngine.Object.Destroy(_material);
                _material = null;
            }
        }

        private void LutsOff(Camera camera)
        {
            if (_luts.Count == 0)
            {
                ColorCorrectionLut[] luts = camera.GetComponents<ColorCorrectionLut>();
                if (luts.Length == 0)
                    return;

                int on = 0;
                foreach (ColorCorrectionLut lut in luts)
                {
                    _luts.Add(lut);
                    _lutEnabled.Add(lut.enabled);
                    if (lut.enabled)
                        on++;
                }

                Log.Msg("picture: the game's colour LUT off (" + luts.Length + " on the camera, " + on + " of them on)");
            }

            foreach (ColorCorrectionLut lut in _luts)
            {
                if (lut != null && lut.enabled)
                    lut.enabled = false;
            }
        }

        private void LutsBack()
        {
            if (_luts.Count == 0)
                return;

            for (int i = 0; i < _luts.Count; i++)
            {
                if (_luts[i] != null)
                    _luts[i].enabled = _lutEnabled[i];
            }

            _luts.Clear();
            _lutEnabled.Clear();
            Log.Msg("picture: the game's colour LUT as it was");
        }

        /// <summary>Non-null (why) when Render It!'s Post-processing Stack grades the colour on this camera.</summary>
        private static string RenderItGrading(Camera camera)
        {
            foreach (MonoBehaviour behaviour in camera.GetComponents<MonoBehaviour>())
            {
                if (behaviour == null || !behaviour.enabled || behaviour.GetType().Name != "PostProcessingBehaviour")
                    continue;

                try
                {
                    object profile = Member(behaviour, "profile");
                    object grading = profile != null ? Member(profile, "colorGrading") : null;
                    object on = grading != null ? Member(grading, "enabled") : null;
                    if (on is bool && (bool)on)
                        return "Render It!'s colour grading is on";
                }
                catch (Exception)
                {
                    // Another stack, another shape: not Render It!'s grading.
                }
            }

            return null;
        }

        private static object Member(object o, string name)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            Type t = o.GetType();
            FieldInfo f = t.GetField(name, flags);
            if (f != null)
                return f.GetValue(o);

            PropertyInfo p = t.GetProperty(name, flags);
            return p != null ? p.GetValue(o, null) : null;
        }

        /// <summary>Once per camera: its image effects in order (the picture chain).</summary>
        private static void LogChain(Camera camera)
        {
            try
            {
                var names = new List<string>();
                foreach (MonoBehaviour b in camera.GetComponents<MonoBehaviour>())
                {
                    if (b != null)
                        names.Add(b.GetType().Name + (b.enabled ? "" : " (off)"));
                }

                Log.Msg("picture: '" + camera.name + "' has, in order: " + string.Join(", ", names.ToArray()));
            }
            catch (Exception e)
            {
                Log.Warn("picture: could not list the camera's effects: " + e.Message);
            }
        }

        private static string Describe(ToneMapping tone)
        {
            var f = tone.m_ToneMappingParamsFilmic;
            return tone.m_Type + ", luminance " + tone.m_Luminance.ToString("F2") + ", gamma " + tone.m_ToneMappingGamma.ToString("F2") +
                   ", boost " + tone.m_ToneMappingBoostFactor.ToString("F2") + "; filmic A-F " + f.A.ToString("F2") + " " + f.B.ToString("F2") + " " +
                   f.C.ToString("F2") + " " + f.D.ToString("F2") + " " + f.E.ToString("F2") + " " + f.F.ToString("F2") + ", W " + f.W.ToString("F2") +
                   (tone.enabled ? "" : "; it was OFF");
        }
    }

    /// <summary>
    /// The shadows as Render It!'s rows set them (its ModManager.UpdateLighting: QualitySettings.shadows,
    /// shadowResolution, shadowProjection, the moon's Light.shadowStrength; its postfix on
    /// DayNightProperties.UpdateLighting: the sun's Light.shadowBias), at Light and Shade's own values
    /// (<see cref="Independence"/>, step 10): soft, Very High, stable fit (no swimming as the camera
    /// moves), the moon 94%, the sun's bias 0 (Light and Shade's sun pass was tuned with it). The sun's
    /// strength is <see cref="SunShadowFollow"/>'s. Held every frame while on, the values found put
    /// back after; a value someone else writes meanwhile (the game's options, a Render It! profile) is
    /// theirs from then on. The game writes the sun's bias itself every frame (UpdateLighting), so
    /// that one needs nothing back; the cascades and the distance stay the game's.
    /// </summary>
    public sealed class ShadowControl
    {
        private bool _taken;
        private ShadowQuality _quality;
        private ShadowResolution _resolution;
        private ShadowProjection _projection;
        private Light _moon;
        private float _moonStrength = float.NaN;

        public bool Taken
        {
            get { return _taken; }
        }

        /// <summary>Every frame after the game's UpdateLighting (it writes the sun's bias every frame).</summary>
        public void Apply(Light sun, Light moon)
        {
            if (!_taken)
            {
                _taken = true;
                _quality = QualitySettings.shadows;
                _resolution = QualitySettings.shadowResolution;
                _projection = QualitySettings.shadowProjection;
                Log.Msg("shadows: Light and Shade's own in Render It!'s place -- soft, Very High, stable fit, the sun's bias " +
                        Independence.SunShadowBias.ToString("F2") + ", the moon's strength " + (Independence.MoonShadowStrength * 100f).ToString("F0") +
                        "% (they were " + _quality + ", " + _resolution + ", " + _projection + ", the sun's bias " +
                        (sun != null ? sun.shadowBias.ToString("F3") : "?") + ", the moon's strength " +
                        (moon != null ? (moon.shadowStrength * 100f).ToString("F0") + "%" : "?") + "; cascades " + QualitySettings.shadowCascades +
                        " and distance stay the game's)");
            }
            else
            {
                // Written since by someone else (the game's options, a Render It! profile): theirs now.
                if (QualitySettings.shadows != ShadowQuality.All) _quality = QualitySettings.shadows;
                if (QualitySettings.shadowResolution != ShadowResolution.VeryHigh) _resolution = QualitySettings.shadowResolution;
                if (QualitySettings.shadowProjection != ShadowProjection.StableFit) _projection = QualitySettings.shadowProjection;
            }

            if (QualitySettings.shadows != ShadowQuality.All)
                QualitySettings.shadows = ShadowQuality.All;
            if (QualitySettings.shadowResolution != ShadowResolution.VeryHigh)
                QualitySettings.shadowResolution = ShadowResolution.VeryHigh;
            if (QualitySettings.shadowProjection != ShadowProjection.StableFit)
                QualitySettings.shadowProjection = ShadowProjection.StableFit;

            if (sun != null && sun.shadowBias != Independence.SunShadowBias)
                sun.shadowBias = Independence.SunShadowBias;

            if (moon != null)
            {
                if (moon != _moon)
                {
                    if (_moon != null && !float.IsNaN(_moonStrength))
                        _moon.shadowStrength = _moonStrength;
                    _moon = moon;
                    _moonStrength = moon.shadowStrength;
                }
                else if (moon.shadowStrength != Independence.MoonShadowStrength)
                {
                    _moonStrength = moon.shadowStrength;
                }

                if (moon.shadowStrength != Independence.MoonShadowStrength)
                    moon.shadowStrength = Independence.MoonShadowStrength;
            }
        }

        public void GiveBack()
        {
            if (!_taken)
                return;

            _taken = false;
            QualitySettings.shadows = _quality;
            QualitySettings.shadowResolution = _resolution;
            QualitySettings.shadowProjection = _projection;
            if (_moon != null && !float.IsNaN(_moonStrength))
                _moon.shadowStrength = _moonStrength;

            _moon = null;
            _moonStrength = float.NaN;
            Log.Msg("shadows: the game's own again (" + _quality + ", " + _resolution + ", " + _projection + ")");
        }
    }
}
