using System;
using System.Collections.Generic;
using ColossalFramework;
using UnityEngine;

namespace RealLight.Lighting
{
    /// <summary>
    /// Draws the air (RealLight/Air, <see cref="Air"/>) on the picture as shown: an image effect
    /// (<see cref="AirEffect"/>) added after the main camera's own -- after the game's tonemapper
    /// and colour LUT (and Render It!'s effects), before the tone by the sun, which keeps itself
    /// last. The shader reads the camera's depth texture for the distance and rebuilds each
    /// pixel's world direction from the camera (set by the effect before its blit); its colour is
    /// the real sky's (<see cref="SkyOverlay.SetGlobals"/>, the Sky tab's look and all) through the
    /// camera's tonemapper (<see cref="GameTonemap"/>), as the sky itself is shown. The game's
    /// daytime fog and its horizon band <see cref="GameFog"/> fades out meanwhile. Nothing of the
    /// game's is changed by this class: detached, the component is gone.
    /// </summary>
    public sealed class AirOverlay
    {
        private static readonly int IdSigma = Shader.PropertyToID("_RLAirSigma");
        private static readonly int IdParams = Shader.PropertyToID("_RLAirParams");
        private static readonly int IdCloud = Shader.PropertyToID("_RLAirCloud");
        private static readonly int IdWarm = Shader.PropertyToID("_RLAirWarm");
        private static readonly int IdRayleigh = Shader.PropertyToID("_RLAirRayleigh");
        private static readonly int IdAerosol = Shader.PropertyToID("_RLAirAerosol");
        private static readonly int IdEye = Shader.PropertyToID("_RLAirEye");
        private static readonly int IdRay = Shader.PropertyToID("_RLAirRay");
        private static readonly int IdToWorld = Shader.PropertyToID("_RLAirToWorld");
        private static readonly int IdTonemap = Shader.PropertyToID("_RLAirTonemap");
        private static readonly int IdFilmic = Shader.PropertyToID("_RLAirFilmic");
        private static readonly int IdFilmic2 = Shader.PropertyToID("_RLAirFilmic2");

        private readonly Material _material;
        private AirEffect _effect;
        private Camera _camera;

        private AirOverlay(Shader shader)
        {
            _material = new Material(shader) { name = "RealLightAir", hideFlags = HideFlags.HideAndDontSave };
        }

        /// <summary>Null when the shader is missing or unsupported here (logged by ShaderBundle): then the game's fog stays.</summary>
        public static AirOverlay Create()
        {
            Shader shader = ShaderBundle.Get(ShaderBundle.Air);
            return shader != null ? new AirOverlay(shader) : null;
        }

        public bool Attached
        {
            get { return _effect != null; }
        }

        /// <summary>On this camera (the main one), after its image effects; moves over if the main camera changed.</summary>
        public void Attach(Camera camera)
        {
            if (camera == null)
            {
                Detach();
                return;
            }

            // (A component destroyed with its camera reads as null: added again.)
            if (camera == _camera && _effect != null)
            {
                // An image effect added since (a mod's) would draw over the air: the air goes back
                // after it (the tone then moves back last itself; Light and Shade's anti-aliasing keeps
                // itself after the air).
                string after = EffectAfter(camera, _effect);
                if (after == null)
                    return;

                UnityEngine.Object.Destroy(_effect);
                _effect = camera.gameObject.AddComponent<AirEffect>();
                _effect.Material = _material;
                Log.Msg("air: back after the image effects, after " + after);
                return;
            }

            Detach();

            // The depth texture the shader reads: the game's fog asks for it already; asked again
            // here in case another camera setup does not.
            camera.depthTextureMode |= DepthTextureMode.Depth;
            _effect = camera.gameObject.AddComponent<AirEffect>();
            _effect.Material = _material;
            _camera = camera;
            Log.Msg("air: the distance haze on '" + camera.name + "' after its image effects (the colour LUT among them), faded " +
                    "toward the sky as its tonemapper shows it (" + Describe(camera.GetComponent<ToneMapping>()) + "; depth texture " +
                    camera.depthTextureMode + ")");
        }

        public void Detach()
        {
            if (_camera == null && _effect == null)
                return;

            // A camera destroyed with the city takes the component with it (Unity's null).
            if (_effect != null)
                UnityEngine.Object.Destroy(_effect);

            _effect = null;
            _camera = null;
            Log.Msg("air: the distance haze is off (the game's fog shows)");
        }

        /// <summary>
        /// The first enabled image effect after the air on the camera, or null -- the tone by the sun
        /// (it keeps itself last) and Light and Shade's anti-aliasing (it belongs after the air: the air
        /// reads the jittered depth, its edge against the sky flickering frame to frame until the
        /// history smooths it) aside.
        /// </summary>
        private static string EffectAfter(Camera camera, AirEffect ours)
        {
            bool seen = false;
            foreach (MonoBehaviour b in camera.GetComponents<MonoBehaviour>())
            {
                if (b == ours)
                    seen = true;
                else if (seen && b != null && b.enabled && !(b is ToneEffect) && !(b is TaaEffect) &&
                         b.GetType().GetMethod("OnRenderImage", System.Reflection.BindingFlags.Instance |
                             System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic) != null)
                    return b.GetType().Name;
            }

            return null;
        }

        /// <param name="aerosolSigma">The haze's extinction at sea level, per metre (<see cref="Air.AerosolSigma"/>, the slider in it).</param>
        /// <param name="cleanAir">How much of the clean air: the slider (0 = none, 1 = the real air's).</param>
        /// <param name="opacity">The day weight: 1 by day, 0 from sunset on (the game's fog takes over).</param>
        /// <param name="frame">This frame's light: the clouds' cover, gain and colour grey the air's colour.</param>
        /// <param name="colourBoost">The share of the sky look's saturation the air's colour takes (1 the sky as drawn, 0 the model's colour); below 0, the model's colour toward <see cref="Air.WarmHaze"/> (-1 all of it).</param>
        /// <param name="startMetres">No air nearer than this (<see cref="Air.StartInFog"/>).</param>
        public static void SetGlobals(double aerosolSigma, double cleanAir, double opacity, LightFrame frame, double colourBoost, double startMetres)
        {
            double clean = Math.Max(0.0, cleanAir);
            Shader.SetGlobalVector(IdSigma, new Vector4((float)aerosolSigma, (float)(Air.RayleighSigma * clean),
                (float)(1.0 / Air.AerosolHeight), (float)(1.0 / Air.RayleighHeight)));
            Rgb rayleigh = Air.RayleighRgb * clean, aerosol = Air.AerosolSpectrum * aerosolSigma;
            Shader.SetGlobalVector(IdRayleigh, new Vector4((float)rayleigh.R, (float)rayleigh.G, (float)rayleigh.B, (float)Math.Max(0.0, startMetres)));
            Shader.SetGlobalVector(IdAerosol, new Vector4((float)aerosol.R, (float)aerosol.G, (float)aerosol.B, 0f));
            Shader.SetGlobalVector(IdParams, new Vector4((float)opacity, (float)frame.CloudCover, (float)frame.DiffuseGain,
                (float)Math.Max(-1.0, Math.Min(1.0, colourBoost))));
            Rgb cloud = frame.CloudColour;
            Shader.SetGlobalVector(IdCloud, new Vector4((float)cloud.R, (float)cloud.G, (float)cloud.B, 0f));
            Rgb warm = Air.WarmHaze;
            Shader.SetGlobalVector(IdWarm, new Vector4((float)warm.R, (float)warm.G, (float)warm.B, 0f));
        }

        /// <summary>
        /// The camera as this frame draws it, onto the material (AirEffect, before its blit): where
        /// it is, its view rays (the projection's scale and shift: Unity's view space looks down -z)
        /// and its tonemapper's settings.
        /// </summary>
        public static void SetCamera(Material material, Camera camera, GameTonemap t)
        {
            Matrix4x4 p = camera.projectionMatrix;
            material.SetVector(IdRay, new Vector4(1f / p.m00, 1f / p.m11, p.m02, p.m12));
            material.SetMatrix(IdToWorld, camera.cameraToWorldMatrix);
            material.SetVector(IdEye, camera.transform.position);

            material.SetVector(IdTonemap, new Vector4((float)t.Exposure, (float)(1.0 / t.White), (float)(1.0 / Math.Max(0.1, t.Gamma)), t.On ? 1f : 0f));
            material.SetVector(IdFilmic, new Vector4((float)t.A, (float)t.B, (float)t.C, (float)t.D));
            material.SetVector(IdFilmic2, new Vector4((float)t.E, (float)t.F, 0f, 0f));
        }

        /// <summary>The camera's tonemapper as the air shows its sky through it: its Filmic settings, or off.</summary>
        public static GameTonemap TonemapOf(ToneMapping tone)
        {
            return TonemapOf(tone, false);
        }

        /// <summary>
        /// The same; with <paramref name="whateverItsSwitch"/>, its Filmic settings even while it is
        /// switched off (Light and Shade's picture keeps the GAME's tonemapper on its sky, whatever the
        /// game or Render It!'s tonemapper row had it at when the picture took its place).
        /// </summary>
        public static GameTonemap TonemapOf(ToneMapping tone, bool whateverItsSwitch)
        {
            if (tone == null || (!tone.enabled && !whateverItsSwitch) || tone.m_Type != ToneMapping.ToneMappingType.Filmic)
                return new GameTonemap { On = false, Luminance = 1.0, Boost = 1.0, Gamma = 1.0, A = 1.0, B = 1.0, C = 1.0, D = 1.0, E = 0.0, F = 1.0, W = 1.0 };

            ToneMapping.ToneMappingParametersFilmic f = tone.m_ToneMappingParamsFilmic;
            return new GameTonemap
            {
                On = true, Luminance = tone.m_Luminance, Boost = tone.m_ToneMappingBoostFactor, Gamma = tone.m_ToneMappingGamma,
                A = f.A, B = f.B, C = f.C, D = f.D, E = f.E, F = f.F, W = f.W,
            };
        }

        private static string Describe(ToneMapping tone)
        {
            if (tone == null)
                return "no tonemapper: the sky as it is";
            if (!tone.enabled || tone.m_Type != ToneMapping.ToneMappingType.Filmic)
                return "its tonemapper " + tone.m_Type + (tone.enabled ? "" : ", off") + ": the sky as it is";

            ToneMapping.ToneMappingParametersFilmic f = tone.m_ToneMappingParamsFilmic;
            return "Filmic, luminance " + tone.m_Luminance.ToString("F2") + ", gamma " + tone.m_ToneMappingGamma.ToString("F2") +
                   ", boost " + tone.m_ToneMappingBoostFactor.ToString("F2") + ", A-F " + f.A.ToString("F2") + " " + f.B.ToString("F2") + " " +
                   f.C.ToString("F2") + " " + f.D.ToString("F2") + " " + f.E.ToString("F2") + " " + f.F.ToString("F2") + ", W " + f.W.ToString("F2");
        }

        public void Destroy()
        {
            Detach();
            UnityEngine.Object.Destroy(_material);
        }
    }

    /// <summary>
    /// The pass itself: the finished picture through RealLight/Air, the camera's rays and tonemapper
    /// set first. With the light shafts (CityHeight's _RLCity.z, the sun's shadow heights ready) their
    /// sunlit share first at half size (pass 1) and blurred both ways (pass 2), which the air reads.
    /// </summary>
    public sealed class AirEffect : MonoBehaviour
    {
        private static readonly int IdCity = Shader.PropertyToID("_RLCity");
        private static readonly int IdCitySun = Shader.PropertyToID("_RLCitySun");
        private static readonly int IdShaftTex = Shader.PropertyToID("_RLAirShaftTex");
        private static readonly int IdShaftSize = Shader.PropertyToID("_RLAirShaftSize");
        private static readonly int IdShaft = Shader.PropertyToID("_RLAirShaft");
        private static readonly int IdBlurDir = Shader.PropertyToID("_RLAirBlurDir");

        public Material Material;

        private Camera _camera;

        /// <summary>The light shafts' sunlit share at half the source's size, blurred; null when they are off. Release it after the air.</summary>
        private RenderTexture Shafts(RenderTexture source)
        {
            Vector4 city = Shader.GetGlobalVector(IdCity);
            if (city.x < 0.5f || city.z <= 0f || Shader.GetGlobalVector(IdCitySun).w < 0.5f)
                return null;

            int w = Math.Max(1, source.width / 2), h = Math.Max(1, source.height / 2);
            RenderTexture a = Temporary(w, h), b = Temporary(w, h);
            Graphics.Blit(source, a, Material, 1);
            Material.SetVector(IdBlurDir, new Vector4(1f / w, 0f, 0f, 0f));
            Graphics.Blit(a, b, Material, 2);
            Material.SetVector(IdBlurDir, new Vector4(0f, 1f / h, 0f, 0f));
            Graphics.Blit(b, a, Material, 2);
            RenderTexture.ReleaseTemporary(b);
            Material.SetVector(IdShaftSize, new Vector4(w, h, 1f / w, 1f / h));
            return a;
        }

        private static RenderTexture Temporary(int w, int h)
        {
            RenderTextureFormat format = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGHalf) ? RenderTextureFormat.RGHalf : RenderTextureFormat.ARGBHalf;
            RenderTexture t = RenderTexture.GetTemporary(w, h, 0, format, RenderTextureReadWrite.Linear);
            t.filterMode = FilterMode.Point;
            t.wrapMode = TextureWrapMode.Clamp;
            return t;
        }

        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            if (_camera == null)
                _camera = GetComponent<Camera>();

            if (Material == null || _camera == null)
            {
                Graphics.Blit(source, destination);
                return;
            }

            AirOverlay.SetCamera(Material, _camera, CameraTakeover.SkyThrough(GetComponent<ToneMapping>()));
            RenderTexture shafts = Shafts(source);
            Material.SetTexture(IdShaftTex, shafts);
            Material.SetVector(IdShaft, new Vector4(shafts != null ? 1f : 0f, 0f, 0f, 0f));
            Graphics.Blit(source, destination, Material, 0);
            if (shafts != null)
            {
                Material.SetTexture(IdShaftTex, null);
                RenderTexture.ReleaseTemporary(shafts);
            }
        }
    }

    /// <summary>
    /// The game's fog by day: while Light and Shade's air is drawn, its density (and its foggy weather's)
    /// x (1 - the day weight); while Light and Shade's sky or air is, its horizon band -- the strip it
    /// paints over the SKY (Hidden/DayNight/Fog: saturate(1 - y / m_HorizonHeight) for sky pixels,
    /// y the far plane's height there; m_HorizonHeight drives nothing else) -- made to end exactly
    /// at the horizon (<see cref="Air.HorizonHeight"/>, the camera's height): it still fades the void
    /// past the map's edge in below the horizon, but no longer lies over the sky above it (squeezed
    /// to a metre, as first done, it turned into a hard line across the void). FogProperties' public fields, which
    /// FogProperties.Update turns into the fog's globals every frame, as Render It!'s fog rows
    /// write them. The game's own values are kept and put back; a value someone else writes
    /// meanwhile (the theme, another mod) is taken as the new original. Its edge fog, pollution and
    /// night are left alone, but for the horizon band, off the night sky too outside Cinematic's (<see cref="Air.BandWeight"/>).
    ///
    /// Since step 10 the fog itself is Light and Shade's own as well (<see cref="Independence"/>), unless
    /// Render It!'s fog is chosen: every one of Render It!'s fog rows at the author's 'REAL Light'
    /// values (<see cref="FogRows"/>), the three above faded from those instead of from the found ones.
    /// </summary>
    public sealed class GameFog
    {
        private FogProperties _fog;
        private bool _searched;
        private bool _taken;
        private bool _loggedDensity;
        private float _density, _foggyDensity, _horizon;
        private float _wroteDensity, _wroteFoggy, _wroteHorizon;
        private readonly FogRows _rows = new FogRows();

        /// <summary>Render It!'s fog rows are Light and Shade's own now.</summary>
        public bool OwnRows
        {
            get { return _rows.Held; }
        }

        /// <param name="fogWeight">How far the fog's density fades (the air's day weight; 0 without the air).</param>
        /// <param name="bandWeight">How far its horizon band fades (<see cref="Air.BandWeight"/> under the sky or the air).</param>
        /// <param name="byAir">The air is drawn (the log says which fades).</param>
        /// <param name="cameraHeight">The main camera's world height (NaN before there is one): where the band's ramp ends.</param>
        /// <param name="own">Render It!'s fog rows at Light and Shade's own values (step 10).</param>
        public void Apply(double fogWeight, double bandWeight, bool byAir, double cameraHeight, bool own)
        {
            if (_fog == null)
            {
                if (_searched)
                    return;

                _searched = true;
                _fog = UnityEngine.Object.FindObjectOfType<FogProperties>();
                if (_fog == null)
                {
                    Log.Warn("air: no FogProperties in this scene; the game's fog is left as it is");
                    return;
                }
            }

            if (!_taken)
            {
                _taken = true;
                _loggedDensity = false;
                _density = _fog.m_FogDensity;
                _foggyDensity = _fog.m_FoggyFogDensity;
                _horizon = _fog.m_HorizonHeight;
                Log.Msg("fog: the game's horizon band ends at the horizon (by day; at night too, but for Cinematic) under Light and Shade's " + (byAir ? "air" : "sky") +
                        " (the camera's height, now " + (double.IsNaN(cameraHeight) ? "unknown" : cameraHeight.ToString("F0") + " m") +
                        ") -- horizon band " + _horizon.ToString("F0") + " m (density " + _density.ToString("F5") +
                        ", foggy weather " + _foggyDensity.ToString("F5") +
                        ", start " + _fog.m_FogStart.ToString("F0") + ", distance " + _fog.m_FogDistance.ToString("F0") +
                        ", height " + _fog.m_FogHeight.ToString("F0") + ", edge fog " + _fog.m_edgeFog + " at " +
                        _fog.m_EdgeFogDistance.ToString("F0") + ", colour decay " + _fog.m_ColorDecay.ToString("F2") +
                        ", scattering " + _fog.m_Scattering.ToString("F2") + ")");
            }
            else
            {
                // Someone else's write since ours is their new value.
                if (_fog.m_FogDensity != _wroteDensity) _density = _fog.m_FogDensity;
                if (_fog.m_FoggyFogDensity != _wroteFoggy) _foggyDensity = _fog.m_FoggyFogDensity;
                if (_fog.m_HorizonHeight != _wroteHorizon) _horizon = _fog.m_HorizonHeight;
            }

            if (own)
                _rows.Hold(_fog);
            else
                _rows.GiveBack(_fog);

            // What fades: Light and Shade's own fog, or the one found.
            float density = own ? FogRows.Density : _density;
            float foggyDensity = own ? FogRows.Density : _foggyDensity;
            float horizon = own ? FogRows.HorizonHeight : _horizon;

            if (byAir && !_loggedDensity)
            {
                _loggedDensity = true;
                Log.Msg("fog: the game's fog fades out by day under Light and Shade's air (density " + density.ToString("F5") +
                        ", foggy weather " + foggyDensity.ToString("F5") + (own ? ", Light and Shade's own" : "") + ")");
            }

            double keep = 1.0 - Math.Max(0.0, Math.Min(1.0, fogWeight));
            double band = Math.Max(0.0, Math.Min(1.0, bandWeight));
            _wroteDensity = (float)(density * keep);
            _wroteFoggy = (float)(foggyDensity * keep);
            _wroteHorizon = band <= 0.0 ? horizon : Air.HorizonHeight(horizon, band, cameraHeight);
            _fog.m_FogDensity = _wroteDensity;
            _fog.m_FoggyFogDensity = _wroteFoggy;
            _fog.m_HorizonHeight = _wroteHorizon;
        }

        /// <summary>
        /// From LateUpdate: Render It!'s fog rows written again after every Update has run (Lumina's
        /// "Disable classic fog at night" switches the classic fog from its Update every frame).
        /// </summary>
        public void HoldAgain()
        {
            if (_fog != null && _rows.Held)
                _rows.Hold(_fog);
        }

        public void GiveBack()
        {
            if (!_taken)
                return;

            _taken = false;
            if (_fog == null)
                return;

            if (_fog.m_FogDensity == _wroteDensity) _fog.m_FogDensity = _density;
            if (_fog.m_FoggyFogDensity == _wroteFoggy) _fog.m_FoggyFogDensity = _foggyDensity;
            if (_fog.m_HorizonHeight == _wroteHorizon) _fog.m_HorizonHeight = _horizon;
            _rows.GiveBack(_fog);
            Log.Msg("fog: the game's fog is its own again (density " + _density.ToString("F5") + ", horizon band " + _horizon.ToString("F0") + " m)");
        }
    }

    /// <summary>
    /// Render It!'s fog rows (its ModManager.UpdateEnvironment, IL 2026-10-24) at the author's 'REAL
    /// Light' values, as Light and Shade's own (step 10): the game's day/night fog on and the classic
    /// FogEffect off; FogProperties' height, start, distance, edge, noise, pollution, colour decay and
    /// scattering (and their foggy-weather twins), the classic effect's and RenderProperties' volume
    /// fog fields as Render It! derives them (edge fog while the edge distance is under 3800, volume
    /// fog while the distance is above 0, the volume's distance / 4.2, pollution x 8). Density and the
    /// horizon band are <see cref="GameFog"/>'s, which fades them by day from these. Every frame while
    /// held; the values found kept and put back, one written since by someone else theirs from then on.
    /// </summary>
    public sealed class FogRows
    {
        // The author's 'REAL Light' rows.
        public const float Density = 0f;
        public const float HorizonHeight = 3200f;
        private const float Height = 1450f, Start = 1950f, Distance = 5900f, EdgeDistance = 0f;
        private const float Noise = 0.459999979f, Pollution = 0f, ColourDecay = 0.429999977f, Scattering = 0f;
        private const bool ClassicFog = false, DayNightFog = true;

        private sealed class Row
        {
            public string Name;
            public Func<object> Get;
            public Action<object> Set;
            public object Ours, Theirs;
        }

        private readonly List<Row> _rows = new List<Row>();
        private bool _held;

        public bool Held
        {
            get { return _held; }
        }

        public void Hold(FogProperties fog)
        {
            if (!_held)
            {
                _held = true;
                Build(fog);
                foreach (Row r in _rows)
                    r.Theirs = r.Get();
                Log.Msg("fog: Light and Shade's own in Render It!'s place -- height " + Height.ToString("F0") + ", horizon band " + HorizonHeight.ToString("F0") +
                        ", density " + Density.ToString("F4") + ", start " + Start.ToString("F0") + ", distance " + Distance.ToString("F0") +
                        ", edge " + EdgeDistance.ToString("F0") + ", noise " + Noise.ToString("F2") + ", colour decay " + ColourDecay.ToString("F2") +
                        ", scattering " + Scattering.ToString("F2") + ", the day/night fog on, the classic one off (" + _rows.Count + " values held)");
            }

            foreach (Row r in _rows)
            {
                object now = r.Get();
                if (!Equals(now, r.Ours))
                {
                    // Not ours: as found the first time, written by someone else since otherwise.
                    if (!Equals(now, r.Theirs))
                        r.Theirs = now;
                    r.Set(r.Ours);
                }
            }
        }

        public void GiveBack(FogProperties fog)
        {
            if (!_held)
                return;

            _held = false;
            foreach (Row r in _rows)
            {
                if (Equals(r.Get(), r.Ours))
                    r.Set(r.Theirs);
            }

            _rows.Clear();
            Log.Msg("fog: the game's fog rows its own again");
        }

        private void Build(FogProperties fog)
        {
            _rows.Clear();
            if (fog != null)
            {
                Add("height", () => fog.m_FogHeight, v => fog.m_FogHeight = (float)v, Height);
                Add("start", () => fog.m_FogStart, v => fog.m_FogStart = (float)v, Start);
                Add("foggy start", () => fog.m_FoggyFogStart, v => fog.m_FoggyFogStart = (float)v, Start);
                Add("distance", () => fog.m_FogDistance, v => fog.m_FogDistance = (float)v, Distance);
                Add("edge fog", () => fog.m_edgeFog, v => fog.m_edgeFog = (bool)v, EdgeDistance < 3800f);
                Add("edge distance", () => fog.m_EdgeFogDistance, v => fog.m_EdgeFogDistance = (float)v, EdgeDistance);
                Add("noise", () => fog.m_NoiseContribution, v => fog.m_NoiseContribution = (float)v, Noise);
                Add("foggy noise", () => fog.m_FoggyNoiseContribution, v => fog.m_FoggyNoiseContribution = (float)v, Noise);
                Add("pollution", () => fog.m_PollutionAmount, v => fog.m_PollutionAmount = (float)v, Pollution);
                Add("colour decay", () => fog.m_ColorDecay, v => fog.m_ColorDecay = (float)v, ColourDecay);
                Add("scattering", () => fog.m_Scattering, v => fog.m_Scattering = (float)v, Scattering);
            }

            FogEffect classic = UnityEngine.Object.FindObjectOfType<FogEffect>();
            if (classic != null)
            {
                Add("classic fog", () => classic.enabled, v => classic.enabled = (bool)v, ClassicFog);
                Add("classic edge fog", () => classic.m_edgeFog, v => classic.m_edgeFog = (bool)v, EdgeDistance < 3800f);
                Add("classic volume fog", () => classic.m_UseVolumeFog, v => classic.m_UseVolumeFog = (bool)v, Distance > 0f);
                Add("classic height", () => classic.m_FogHeight, v => classic.m_FogHeight = (float)v, Height);
                Add("classic start", () => classic.m_3DFogStart, v => classic.m_3DFogStart = (float)v, Start);
                Add("classic distance", () => classic.m_3DFogDistance, v => classic.m_3DFogDistance = (float)v, Distance);
                Add("classic edge distance", () => classic.m_edgeFogDistance, v => classic.m_edgeFogDistance = (float)v, EdgeDistance);
            }

            DayNightFogEffect dayNight = UnityEngine.Object.FindObjectOfType<DayNightFogEffect>();
            if (dayNight != null)
                Add("day/night fog", () => dayNight.enabled, v => dayNight.enabled = (bool)v, DayNightFog);

            RenderProperties render = UnityEngine.Object.FindObjectOfType<RenderProperties>();
            if (render != null)
            {
                Add("volume fog", () => render.m_useVolumeFog, v => render.m_useVolumeFog = (bool)v, Distance > 0f);
                Add("volume height", () => render.m_fogHeight, v => render.m_fogHeight = (float)v, Height);
                Add("volume density", () => render.m_volumeFogDensity, v => render.m_volumeFogDensity = (float)v, Density);
                Add("volume start", () => render.m_volumeFogStart, v => render.m_volumeFogStart = (float)v, Start);
                Add("volume distance", () => render.m_volumeFogDistance, v => render.m_volumeFogDistance = (float)v, Distance / 4.2f);
                Add("volume edge distance", () => render.m_edgeFogDistance, v => render.m_edgeFogDistance = (float)v, EdgeDistance);
                Add("volume pollution", () => render.m_pollutionFogIntensity, v => render.m_pollutionFogIntensity = (float)v, Pollution * 8f);
            }
        }

        private void Add(string name, Func<object> get, Action<object> set, object ours)
        {
            _rows.Add(new Row { Name = name, Get = get, Set = set, Ours = ours });
        }
    }
}
