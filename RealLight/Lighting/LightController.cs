using System;
using System.Reflection;
using System.Threading;
using ColossalFramework;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Lighting
{
    /// <summary>
    /// The per-city component (on ModController's GameObject). Writes the frame's light over the
    /// game's from <see cref="RefreshPatch"/>, keeps the status line, and logs what it wrote next
    /// to what the game (with Render It! and Theme Mixer) had made.
    /// </summary>
    /// <remarks>
    /// What is written, each group under its own switch (Settings.TakeSun / TakeFill / TakeSky):
    /// - SUN: the sun's and the moon's Light colour and intensity (UpdateLighting set them from
    ///   m_LightColor x DayTime and m_Exposure x m_SunIntensity x DayTime);
    /// - FILL: RenderSettings.ambientSky/Equator/GroundColor (UpdateLighting set them from the
    ///   gradients through ApplyColorOffset, where Rayleigh and the wavelengths lift, tint and
    ///   zero them);
    /// - SKY: the globals _BetaR, _BetaM, _MieConst and _SkyMultiplier, which the skybox
    ///   (Hidden/DayNight/Skybox) and the fog's colour (Hidden/DayNight/Fog) both read.
    /// Never written: the sun's direction, which lights are enabled, the main light, shadow bias,
    /// the night sky's colours, the sun's size and halo shape. Nothing of those three groups is
    /// restored on the way out because nothing was taken: the game writes all of it again every
    /// frame.
    ///
    /// Taken and given back (each under its own switch, each class says how): the PICTURE
    /// (<see cref="CameraTakeover"/>: the game's tonemapper draws with Light and Shade's curve,
    /// <see cref="Picture"/> -- since step 9 the look of Relight2 Lush, fitted -- its LUT off), the AIR (<see cref="AirOverlay"/> draws the distance haze, <see cref="GameFog"/> fades
    /// the game's daytime fog and horizon band), the SHADOWS (<see cref="ShadowControl"/>). The
    /// exposure is the picture's while the picture is Light and Shade's, else the light's.
    ///
    /// Off -- and in info views (the game lights those with InfoProperties' colours) and with the
    /// Snapshot tool (an asset's pictures ship to players without the mod) -- the postfix writes
    /// nothing, everything taken is given back, and the game's own light and picture are drawn.
    ///
    /// LIGHT AND SHADE'S OWN IN RENDER IT!'S PLACE (step 10, <see cref="Independence"/>): what Render It!
    /// would set -- the sun's, the moon's and the exposure's strength and the light's colours
    /// (<see cref="DaylightInputs"/>, from the prefix), the shadows (<see cref="ShadowControl"/>, the
    /// sun's strength through <see cref="SunShadowFollow"/>), the fog (<see cref="FogRows"/>), the
    /// textures' sharpness (<see cref="TextureFiltering"/>), the anti-aliasing (<see cref="TemporalAA"/>)
    /// and its own effects stood down (<see cref="RenderItStack"/>) -- at the author's look, with
    /// Render It! or without; each group Render It!'s instead when the player chooses so.
    ///
    /// HELD OFF in this version (<see cref="Scope"/>): the physical sun and the 10-02 shadow rows,
    /// whatever their switches say, and the exposure slider (step 9's picture carries it). Under the game's sun
    /// the shade and the skies follow it (<see cref="LightFrame.FollowScale"/>), the sun itself is
    /// put on the real sun's curve and colour after that (<see cref="SunCurve"/>), and the real sky
    /// ends the game's fog's horizon band at the horizon by day (it is painted over the sky alone;
    /// below the horizon it still hides the void past the map's edge) and keeps
    /// the colour LUT off itself (<see cref="SkyLut"/>).
    /// </remarks>
    public class LightController : MonoBehaviour
    {
        public static LightController Instance { get; private set; }

        /// <summary>The panel's status line, in the player's language.</summary>
        public static string Status { get; private set; }

        private static bool _dirty = true;

        /// <summary>From every light row's hook: the settings are read again before the next frame.</summary>
        public static void SettingsChanged()
        {
            _dirty = true;
        }

        private static readonly int IdBetaR = Shader.PropertyToID("_BetaR");
        private static readonly int IdBetaM = Shader.PropertyToID("_BetaM");
        private static readonly int IdMieConst = Shader.PropertyToID("_MieConst");
        // Cinematic's way with lights (Settings.LightStyle, the look's, no row): the share, 0..1, for RealLight/Lamps' wall wash and
        // for Light Maker's shaders, which read it raw (its glows, projectors, warning lights). 0 whenever Light and Shade stands
        // aside (PublishLightStyle(0) in every give-back), unset = 0: the ONE global the style adds.
        private static readonly int IdLightStyle = Shader.PropertyToID("_RLLightStyle");
        private static readonly int IdSkyMultiplier = Shader.PropertyToID("_SkyMultiplier");
        private static readonly int IdNightHorizon = Shader.PropertyToID("_NightHorizonColor");
        private static readonly int IdNightZenith = Shader.PropertyToID("_NightZenithColor");
        private bool _loggedNightColours;
        private static readonly int IdFogParams0 = Shader.PropertyToID("_FogParams0");

        // The game's edge fog held off (its term in _FogParams0) while our horizon fades the edge.
        private bool _edgeFogHeld;

        private DaylightTable _table;
        private readonly LightParams _params = new LightParams();
        private bool _takeSun, _takeFill, _takeSky, _cubemapSky, _wantDisc, _skyAtSunset = true;

        private string _state;
        private bool _linearIntensity;
        private Rgb _gameBetaM = new Rgb(0.0036, 0.0036, 0.0036);
        private bool _readGameOnce;
        private bool _failed;

        // The last frame, ours and the game's, for the status line and the log.
        private LightFrame _frame;
        private Rgb _gameSun, _gameUp, _gameSide, _gameDown;
        private Vector3 _gameSkyMultiplier;
        private int _applied;
        private bool _firstApplied;
        private float _nextDetail;
        private float _nextStatus;

        // The clouds, and the real sky drawn over the game's.
        private readonly CloudCover _clouds = new CloudCover();
        private string _loggedCloudSource;
        private SkyOverlay _overlay;
        private SkyLut _skyLut;
        private bool _wantSkyLut;
        private double _lutBypass;

        // The sky below the horizon, the map's edge faded into it (the map's own water is Real
        // Glass's: its Water tab).
        private HorizonOverlay _horizon;
        private bool _takeBelow, _wantBelow;
        private Horizon.Look _belowLook = Horizon.Look.Haze;
        private double _edgeFade = 1000.0;
        private double _horizonSoftness = Settings.Defaults.HorizonBlend;
        private readonly Horizon.Params _belowParams = new Horizon.Params();
        private double _groundLevel = double.NaN;

        // The Cinematic look's violet night sky (NightSky, NightSkyOverlay; Settings.NightSky, no row): its level, whether
        // it is drawn, the knots last solved and the chain they were solved for, the gate, and whether the cloud light
        // published for Volumetric Weather was raised to NightSky.CloudLightFloor for it (and from what).
        private NightSkyOverlay _nightSky;
        private double _nightSkyLevel;
        // Cinematic's blue hour (Settings.BlueHour, no row; Lighting/BlueHour.cs): its strength, its weight by the sun's height now,
        // the rows it raises (Night light colour, Dusk and night tone) as set, and whether the violet sky is the blue hour's
        // (its colours, faded with the weight) rather than the NightSky row's.
        private double _blueHour, _blueWeight, _nightColourRow, _duskToneRow, _dayToneRow, _dayTone;
        private bool _nightSkyBlue, _nightSolvedBlue;
        private bool _wantNightSky;
        private NightSky.Knots _nightKnots;
        private bool _nightSolved;
        private double _nightSolvedLevel = double.NaN, _nightSolvedBypass = double.NaN, _nightSolvedAir = double.NaN;
        private float[] _nightSolvedTone;
        private double _nightGate;
        private bool _nightCloudFloor;
        private double _nightCloudAnyway = 1.0;
        private double _nightModelWeight;
        // Cinematic's sky (Settings.SkyStyle, no row; Lighting/SkyStyle.cs): its strength, this frame's grade values (the global
        // _RLSkyStyle, read by RealSky.cginc's RLSkyStyled: the sky DRAWN, never its light), and the navy night base (Sky
        // pass 5, NightBaseOverlay: right after the skybox) with its knots and the chain they were solved for.
        private static readonly int IdSkyStyle = Shader.PropertyToID("_RLSkyStyle");
        private double _skyStyle, _sunShafts, _sunGlareStrength;
        private SkyStyle.Values _skyStyleNow;
        private NightBaseOverlay _nightBase;
        private bool _wantNightBase, _baseSolved;
        private string _baseWhyNot = "off";
        private NightSky.Knots _baseKnots;
        private double _baseShare, _baseSolvedBypass = double.NaN, _baseSolvedAir = double.NaN;
        private float[] _baseSolvedTone;
        private bool _waterByRealGlass;
        private SkyLightCube _skyLightCube;
        private RealSky _realSky;
        private double _realSkyElevation = double.NaN;
        private double _realSkyTurbidity;
        private float _nextRealSky;
        private bool _wantOverlay;

        // One atmosphere (step 11c): Bruneton's tables built on the GPU, the sky drawn from them
        // once they are ("One atmosphere", Sky tab); the air and ground they were asked for.
        private AtmosphereTables _atmosphere;
        private bool _oneAtmosphere = true;
        private bool _atmosphereTwilight = true, _atmosphereShade = true;
        private double _twilightLift = 1.0;
        private CityHeight _city;
        private bool _wantCity, _citySky = true, _cityShadows = true, _shafts = true, _cityWantSky, _cityWantShadows, _citySunUp;
        private double _shaftStrength = 1.0, _cityShafts;
        // The Cinematic look's city glow dome (CityDome, CityGlowDome; SkyStyle): CityHeight kept up for its emitters (without
        // publishing, when nothing else wants the height field), the amplitude solved on screen for the base's chain.
        private readonly CityGlowDome _dome = new CityGlowDome();
        private double _domeBrightness = 1.0, _domeSpread = 0.5;
        private bool _cityPublish = true;
        private double _domeK, _domeRms, _domeScale;
        private bool _domeSolved;
        private NightSky.Chain _domeChain;
        private Vector3 _citySunDir;
        private float _cityStrength = 1f;
        private static readonly int IdFrame = Shader.PropertyToID("_RLFrame");
        private DaylightTable _shadeTable;
        private volatile DaylightTable _shadeBuilt;
        private volatile bool _shadeBusy;
        private bool _loggedAtmosphereShade;
        private double _atmosphereVisibility = double.NaN, _atmosphereHaze = double.NaN, _atmosphereGround = double.NaN;
        private bool _loggedAtmosphereSky;

        // The air, the picture, the shadows.
        private AirOverlay _air;
        private readonly GameFog _gameFog = new GameFog();
        private Camera _mainCamera; // the game's camera (GameCamera: not Camera.main, Dynamic Resolution's and Lumina's stand-in under them), looked up four times a second (its height ends the fog's horizon band)
        private Vector3 _sunDirNow; // the game's sunDir, the last frame written
        private double _cloudFadedAtSun; // CloudFade.FadedShare along the sun's line, the last frame written (0: none)
        // That share for the sun's shaders (SunCover.cginc RLSunCover; unset 0 = the cover as read).
        private static readonly int IdCloudFadedAtSun = Shader.PropertyToID("_RLCloudFadedAtSun");
        private readonly SunCheck _sunCheck = new SunCheck();
        private Camera _grainCamera; // the camera whose film grain is held (HoldGrain)
        private FilmGrainEffect _grain;
        private bool _takeAir, _wantAir;
        private double _airHaze = 1.0, _hazeColour, _airStartRow;
        private double _airVisibility, _airSigma, _airFog, _airStart;

        // Light and Shade's picture (Picture, step 9): in the main camera's tonemapper from Update while
        // wanted. Its exposure is in its curve; the exposure slider stays held (Render It!'s).
        private CameraTakeover _camera;
        private bool _takePicture, _keepLut, _wantPicture;
        private double _exposure;

        // Light and Shade's own in Render It!'s place (Independence, step 10), each group unless Render It!'s
        // is chosen for it: the light's inputs before the game lights the frame, the shadows and the
        // fog after, the textures, the anti-aliasing and Render It!'s effects stood down from Update.
        private readonly DaylightInputs _inputs = new DaylightInputs();
        private readonly ShadowControl _shadows = new ShadowControl();
        private readonly MoonShadowHold _moonShadow = new MoonShadowHold();
        private readonly TextureFiltering _textures = new TextureFiltering();
        private readonly RenderItStack _stack = new RenderItStack();
        private readonly LuminaHold _lumina = new LuminaHold();
        private TemporalAA _taa;
        private bool _ownLight = true, _ownShadows = true, _ownFog = true, _ownTextures = true, _ownAa = true, _ownEffects = true;
        private string _loggedOwn;
        private bool _loggedPictureFrame;
        private bool? _masterWas; // the master switch at the last quarter second (null before the first)

        // The sun's shadow strength by its height (SunShadows), over whatever set it.
        private readonly SunShadowFollow _sunShadows = new SunShadowFollow();
        private readonly CascadeHolder _cascades = new CascadeHolder();
        private bool _fitCascades = true;
        private bool _followShadows;
        private double _lowSunShadows = 0.7;

        // Light and Shade's lighting pass and shadow collector in Unity's place (LightPasses), held from
        // Update like the overlays.
        private LightPasses _passes;
        private bool _takePasses, _wantPasses;
        // Contact shadows in Light and Shade's collector (step 11a), their length a share of the bench's.
        private bool _contactShadows = true;
        private double _contactLength = 1.0;
        private double _softShadows = 1.0;
        // The cascades dithered into each other at each split (2026-12-02), only with Light and Shade's anti-aliasing.
        private bool _cascadeTransition;
        private double _leafGlow = 1.0;
        private double _softSunCloud = 1.0;
        private double _sunCreases;
        private double _glints, _glintRoughness = Settings.Defaults.GlintRoughness;

        // The shade by direction (AmbientProbe): the ambient mode the probe stands in for, given back.
        private bool _shadeByDirection, _probeHeld;
        private AmbientMode _modeBefore;
        private double[] _probe;
        private double _probeSunX, _probeSunZ;

        // The shade by pixel (IndirectLight): on the main camera from Update while wanted.
        private IndirectLight _indirect;
        private bool _shadeByPixel, _wantIndirect;
        private bool _bounceColour = true;
        private double _bentNormals = 1.0;
        private bool _pixelHalf;
        private bool _pixelFast;
        private bool _pixelLight;
        private double _pixelStrength = 1.0;
        private Rgb _openSky, _openGround;

        // The tone by the sun (Tone, TonePass): on the main camera from Update while wanted (not at
        // night, where its table changes nothing); the table rebuilt as the sun moves.
        private TonePass _tone;
        private bool _toneOn, _wantTone;
        private double _toneStrength = 1.0, _toneColour = 1.0, _definition = 1.0, _definitionNow, _definitionTrees, _duskTone;

        // The Quick settings' grade (Lighting/Grade.cs), drawn at the end of the tone pass: it keeps the pass on (by night too,
        // the tone switched off too) while not neutral. And their anti-aliasing switch.
        private double _gradeContrast = 1.0, _gradeGamma = 1.0, _gradeSaturation = 1.0, _gradeWarmth;
        private int _aaMode = Settings.Defaults.AntialiasingMode;
        private double _aaMotion;
        private double _fsrStrength = Settings.Defaults.FsrStrength, _fsrMotion = Settings.Defaults.FsrMotion, _fsrTrails = Settings.Defaults.FsrTrails;
        private bool _taaFilters = Settings.Defaults.TaaFilters;

        // The Quick settings' sun (Settings.SunIntensity): x the drawn sun's light, with ClearSun's share.
        private double _sunIntensity = 1.0;
        private bool _sharpen = true;
        private double _sharpenStrength = Settings.Defaults.SharpeningStrength;
        private GlarePass _glare;
        private bool _glareOn = true;
        private double _glareStrength = Settings.Defaults.GlareStrength;

        // The camera work (2026-11-06): the passes before the image effects (exposure, depth of field, motion
        // blur: LensPass), the lens's image pass and the motion's matrices (LensHost), the glare's stars and dirt.
        private LensPass _lens;
        private LensHost _lensHost;
        private readonly LensSetup _lensSetup = new LensSetup();
        private readonly LensShape _lensShape = new LensShape();
        private double _starsShare, _dirtShare;
        private int _blades;
        private double _sunDiscSize = Settings.Defaults.SunDiscSize, _sunDiscBrightness = Settings.Defaults.SunDiscBrightness;

        // The sun's own glare (Sky tab, "Sun glare"; SunGlare.cs, SunGlarePass.cs) and the sky's wash round it.
        private SunGlarePass _sunGlare;
        private bool _sunGlareOn = Settings.Defaults.SunGlare, _wantSunGlare;
        private double _sunRays = Settings.Defaults.SunRays, _sunFlare = Settings.Defaults.SunFlare;
        private MoonOverlay _moon;
        private bool _moonOn = true, _wantMoon;
        private double _moonBrightness = Settings.Defaults.MoonBrightness, _moonSize = Settings.Defaults.MoonSize;

        // Light and Shade's stars (Sky tab, "Real stars"; StarSky.cs, StarOverlay.cs): attached in Update after the real sky, before the
        // moon; their law and levels every frame the game lights.
        private StarOverlay _stars;
        private bool _starsOn = Settings.Defaults.Stars, _wantStars;
        private double _starBrightness = Settings.Defaults.StarBrightness, _lightPollution = Settings.Defaults.LightPollution,
                       _starTwinkle = Settings.Defaults.StarTwinkle, _milkyWay = Settings.Defaults.MilkyWay;
        private double _starAtLimit, _starCap, _starMilkyWay, _starBehind = double.NaN, _starShare = double.NaN, _starTone = double.NaN;
        private double _starCountLimit = double.NaN, _starCountMoon = double.NaN;
        private float _starCountAt = -1e9f;
        private int _starSeen, _starUp;
        private float[] _toneTable, _groundTable;
        private double _toneElevation = double.NaN;

        // The reflections of the real sky (Reflection, ReflectionCube): standing in for the theme's
        // cubemap on the main camera from Update while wanted; the cube's light every frame.
        private ReflectionCube _reflection;
        private bool _reflectionsOn, _wantReflection;
        private double _reflectionStrength = 1.0;
        private double _reflectionDay;
        private Rgb _reflectionCity, _reflectionGain;
        private double _reflectionWet;
        private readonly double[] _reflectionSun = new double[3];

        // Real materials (Materials, MaterialLayer): on the main camera from Update while wanted; the
        // reflection cube is drawn for it whether or not it stands in for the theme's.
        private MaterialLayer _materials;
        private bool _materialsOn, _wantMaterials;
        private PortedMaterials _ported;
        private PortCheck _portCheck;
        private bool _byPixelOn;
        private double _byPixelStrength = Settings.Defaults.MaterialPixelStrength;
        private double _relief = Settings.Defaults.MaterialRelief;
        // The relief's gates (2026-12-09, hidden settings for the author's A/B): what PortedMaterials was last given by this
        // city's controller; null until the first read, so each city pushes them once.
        private string _reliefGates;
        // Screen-space reflections (2026-12-02): the row, what the layer was given, and whether the log said it lacks the history.
        private double _screenReflections = Settings.Defaults.MaterialScreenReflections, _traceGiven;
        private bool _traceNoHistory;
        private double _nightAir = 1.0;
        private double _materialRoughness = Settings.Defaults.MaterialRoughness, _materialStrength = 1.0, _materialGlints;
        private double _materialGroundGlint, _materialGroundRoughness = Settings.Defaults.MaterialGroundRoughness, _glintSpread;
        // The back-scatter lobe (2026-12-03): the row, and the share last written to _RLGlintBack (-1: not yet).
        private double _glintBack, _glintBackGiven = -1.0;
        private Light _materialSun;

        // Sunlit detail (Sunlit, SunlitLayer): the row, and what the layer was given.
        private SunlitLayer _sunlit;
        private double _sunlitDetail = Settings.Defaults.SunlitDetail, _sunlitNow;
        private float _sunlitUntil;
        private Rgb _materialSunLight;
        private double _materialLeak, _materialDay;

        // Under the game's sun: the last scale taken while it was high enough (LightFrame.FollowScale).
        private double _sunScale = 1.0;

        // The game's sun on the real sun's curve (SunCurve): the share of it drawn, the sun the scene
        // is lit by (the game's as it is while the curve is off), the game's noon it is scaled to.
        private bool _sunCurve;
        private double _lowSun = 0.5;
        private double _sunFactor = 1.0, _clearSun = 1.0, _clearShare = 1.0;
        private Rgb _drawnSun;
        private double _gameNoonSun = double.NaN;
        private double _loggedNoonSun = double.NaN;
        private float _nextNoonSunLog;

        // What Volumetric Weather's clouds are multiplied by under the real sky (CloudLight; 1 = none).
        private double _cloudLight = 1.0;
        private double _cloudMoonShare; // the moon's share of its own ratio on the clouds now (CloudLight.MoonShare), for the log
        private double _cloudRatio = double.NaN; // the clouds' multiplier as last read from CloudLight.HoldFrom up (held below)
        private double _loggedSunScale = 1.0;
        private float _nextSunScaleLog;

        /// <summary>The real sky's opacity over the game's (RealSky.Opacity, "Sky at sunrise and sunset").</summary>
        private double DayWeight(double elevation)
        {
            return RealSky.Opacity(elevation, _skyAtSunset);
        }

        /// <summary>
        /// The table the shade's light comes from: the daylight table's, or with "The shade's light from
        /// it" (step 11c, stage 3) the same sun and one atmosphere's sky (DaylightTable.WithAtmosphere),
        /// made again on a worker thread when either table is new (~50-150 ms: the sky integrated at
        /// every height), the last one -- or the daylight table's -- kept meanwhile; logged when it changes.
        /// </summary>
        private DaylightTable ShadeTable()
        {
            AtmosphereSky atmosphere = _atmosphereShade && _takeSky ? ReadyAtmosphere() : null;
            DaylightTable table = _table;
            if (atmosphere != null)
            {
                DaylightTable built = _shadeBuilt;
                if (built != null && built.Atmosphere == atmosphere && built.Base == _table)
                    _shadeTable = built;
                else if (!_shadeBusy)
                    BuildShadeTable(_table, atmosphere);
                if (_shadeTable != null)
                    table = _shadeTable;
            }
            else
            {
                _shadeTable = null;
            }

            bool fromAtmosphere = table.Atmosphere != null;
            if (fromAtmosphere != _loggedAtmosphereShade)
            {
                _loggedAtmosphereShade = fromAtmosphere;
                if (fromAtmosphere)
                {
                    Rgb sun, sky, oldSun, oldSky;
                    var heights = new System.Text.StringBuilder();
                    foreach (double h in new[] { 60.0, 30.0, 10.0, 2.0, 0.0, -3.0, -6.0 })
                    {
                        table.Sample(h, out sun, out sky);
                        _table.Sample(h, out oldSun, out oldSky);
                        heights.Append(heights.Length > 0 ? ", " : "").Append(h.ToString("F0")).Append(" deg x")
                               .Append((oldSky.Luminance > 1e-12 ? sky.Luminance / oldSky.Luminance : 0.0).ToString("F2"));
                    }

                    Log.Msg("shade: the sky's light from one atmosphere -- the sky as drawn (Bruneton's), on the level and by direction, in the daylight table's sky " +
                            "light's place, the sun kept (its level light against the table's: " + heights + ")");
                }
                else
                {
                    Log.Msg("shade: the sky's light from the daylight table (SPCTRAL2) and the CIE clear sky by direction");
                }
            }

            return table;
        }

        /// <summary>DaylightTable.WithAtmosphere off the main thread (both tables are read only); the result picked up by ShadeTable.</summary>
        private void BuildShadeTable(DaylightTable spectral, AtmosphereSky atmosphere)
        {
            _shadeBusy = true;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    _shadeBuilt = DaylightTable.WithAtmosphere(spectral, atmosphere);
                }
                catch (Exception e)
                {
                    Log.Error("shade: the atmosphere's sky light failed; the daylight table's stays -- " + e);
                    _atmosphereShade = false;
                }
                finally
                {
                    _shadeBusy = false;
                }
            });
        }

        /// <summary>One atmosphere's finished tables, when the switch is on and they are built; else null.</summary>
        private AtmosphereSky ReadyAtmosphere()
        {
            return _oneAtmosphere && _atmosphere != null && _atmosphere.Ready ? _atmosphere.Sky : null;
        }

        /// <summary>The real sky carries the twilight down to -12 degrees (RealSky.Weight): one atmosphere's, "Its twilight" on.</summary>
        private bool Twilight(AtmosphereSky atmosphere)
        {
            return atmosphere != null && _atmosphereTwilight && _skyAtSunset;
        }

        private void Awake()
        {
            Instance = this;
        }

        private void Start()
        {
            _linearIntensity = GraphicsSettings.lightsUseLinearIntensity;
            _nextDetail = Time.realtimeSinceStartup + 5f;
            Status = Localization.Get("Status.Waiting");
            Log.Msg("light: controller started; lights' colour and intensity combine " +
                    (_linearIntensity ? "in LINEAR space (colour.linear x intensity)" : "in GAMMA space ((colour x intensity).linear)") +
                    " (GraphicsSettings.lightsUseLinearIntensity=" + _linearIntensity + ")");

            _overlay = SkyOverlay.Create();
            if (_overlay == null)
                Log.Warn("sky: no sky shader here; the game's own sky is drawn (with real air under it), the light is unaffected");

            _skyLut = SkyLut.Create();
            if (_skyLut == null)
                Log.Warn("sky: no LUT shader here; the colour LUT colours the sky as ever");

            _air = AirOverlay.Create();
            if (_air == null)
                Log.Warn("air: no air shader here; the game's own fog is drawn, the light is unaffected");

            _horizon = HorizonOverlay.Create();
            if (_horizon == null)
                Log.Warn("horizon: no horizon shader here; below the horizon and the map's edge are the game's");

            _nightSky = NightSkyOverlay.Create();
            _nightBase = NightBaseOverlay.Create();

            _skyLightCube = SkyLightCube.Create();
            if (_skyLightCube == null)
                Log.Warn("water: no sky-light cube shader here; Real Glass's water reflects the map theme's cubemap");

            _camera = CameraTakeover.Create();
            if (_camera == null)
                Log.Warn("picture: no camera shader here; the game's own picture is drawn (the exposure goes on the light)");

            _passes = LightPasses.Create();
            if (_passes == null)
                Log.Warn("passes: no lighting pass or shadow collector shader here; Unity's own draw the sun and its shadows");

            _indirect = IndirectLight.Create();
            if (_indirect == null)
                Log.Warn("shade: no shade-by-pixel shader here; the ambient probe alone lights the shade");

            _tone = TonePass.Create();
            if (_tone == null)
                Log.Warn("tone: no tone shader here; the picture as the game, the LUT and Render It! leave it");

            _reflection = ReflectionCube.Create();
            if (_reflection == null)
                Log.Warn("reflections: no reflection shader here; shiny surfaces reflect the map theme's cubemap");

            _materials = MaterialLayer.Create();
            if (_materials == null)
                Log.Warn("materials: no materials shader here; the surfaces are the game's");

            _sunlit = SunlitLayer.Create();
            if (_sunlit == null)
                Log.Warn("sunlit detail: no shader here; the sunlit surfaces as the picture's curve leaves them");

            _taa = TemporalAA.Create();
            if (_taa == null)
                Log.Warn("anti-aliasing: no TAA shader here; none of Light and Shade's (the game's options' or Render It!'s)");

            _atmosphere = AtmosphereTables.Create();
            if (_atmosphere == null)
                Log.Warn("atmosphere: none here (no shader, or the card lacks 3D float targets); the sky stays Hosek-Wilkie's");

            _city = CityHeight.Create();

            _glare = GlarePass.Create();
            if (_glare == null)
                Log.Warn("glare: no glare shader here; none of Light and Shade's");

            _sunGlare = SunGlarePass.Create();
            if (_sunGlare == null)
                Log.Warn("sun glare: no shader here; the sun has no glare of its own");

            _lens = LensPass.Create();
            _lensHost = LensHost.Create();
            if (_lens == null || _lensHost == null)
                Log.Warn("lens: no camera-work shader here; none of Light and Shade's camera effects");

            _moon = MoonOverlay.Create();
            if (_moon == null)
                Log.Warn("moon: no sky shader here; the game's moon is drawn");

            _stars = StarOverlay.Create();
            if (_stars == null)
                Log.Warn("stars: no star shader here; the game's stars are drawn");

            _lamps = LampLight.Create();
            _lampDepth = LampDepth.Create();
            _halos = HaloLight.Create();
        }

        /// <summary>
        /// The game's lamps by RealLight/Lamps (LampLight): the fade, the colour, the brightness; the
        /// game's own shader back when none of them differs from it.
        /// </summary>
        private void HoldLamps(LightFrame f)
        {
            HoldLampMaterials(f);
            // Last: the halos take back off the reach just set (HaloLight), with our lamps' shader or without it.
            if (_halos != null)
                _halos.Hold(_smallHalos);
        }

        private void HoldLampMaterials(LightFrame f)
        {
            // Cinematic's way with lights: published while the light is Light and Shade's (this path runs only then), whether or not the
            // lamps' material is held -- Light Maker's glows and warning lights need none.
            PublishLightStyle(_failed ? 0.0 : _lightStyle);
            // The vehicles' lights on the CPU (LampPatches), with either falloff; the reach only with
            // Light and Shade's, which keeps the light near a lamp where the game's would brighten it all.
            LampScale.Car = (float)Math.Max(0.0, _carLights);
            LampScale.CarDistance = (float)Math.Max(1.0, _carDistance);
            LampScale.Reach = 1f;
            LampScale.MarkVehicles = false;
            VehicleLights.On = true;
            VehicleLights.CarReach = 1f;
            VehicleLights.TailStrength = (float)Math.Max(0.0, _tailLights);
            VehicleLights.BrakeStrength = (float)Math.Max(0.0, _brakeLights);
            VehicleLights.TailRange = (float)(VehicleLamps.TailRange * Math.Max(0.1, _tailReach));
            VehicleLights.BrakeFade = (float)Math.Max(0.0, _brakeFade);
            VehicleLights.HighBeam = (float)Math.Max(0.0, _highBeams);
            VehicleLights.SetMix(_headlightVariety, _headlightWarm, _headlightLed);
            if (_lamps == null)
                return;
            if (_lampFade || _lampColour < 0.999 || _spotEdge > 0.001 || _lampShadows || _spotSpill < 0.999)
            {
                double reach = _lampFade ? Math.Max(1.0, _lampReach) : 1.0;
                double carReach = _lampFade ? Math.Max(1.0, _carReach) : 1.0;
                // Every street lamp's walk culled against the shade an up, a sideways and a down surface get now (the light buffer's units).
                _lamps.Hold(_lampFade, _lampColour, _lampBrightness, reach, carReach, _spotEdge, _lampShadows, _spotSpill, _streetLampShadows, _headlightShadows, _taa != null && _taa.Attached,
                            f.Up.Luminance, f.Side.Luminance, f.Down.Luminance);
                // Vehicles' lights told apart, and any light's range lengthened, only while our shader draws the lamps one by one:
                // the halos tell whose reach to take off by the marks (LightHalo.shader).
                LampScale.MarkVehicles = _lamps.OneByOne;
                LampScale.Reach = _lamps.OneByOne ? (float)reach : 1f;
                VehicleLights.CarReach = _lamps.OneByOne ? (float)carReach : 1f;
            }
            else
            {
                _lamps.GiveBack();
            }
        }

        private LampLight _lamps;
        private LampDepth _lampDepth;
        private HaloLight _halos;
        private bool _smallHalos = true;
        private double _lightStyle;

        /// <summary>Cinematic's sky on the sky drawn (the global _RLSkyStyle, RealSky.cginc): these values; all 0 = off, the model to the bit.</summary>
        private void PublishSkyStyle(SkyStyle.Values v)
        {
            _skyStyleNow = v;
            Shader.SetGlobalVector(IdSkyStyle, v.On ? new Vector4((float)v.W, (float)v.Yref, (float)v.R, (float)v.Tint) : Vector4.zero);
        }

        /// <summary>The light style's global (_RLLightStyle): its share, 0 to stand aside.</summary>
        private static void PublishLightStyle(double share)
        {
            Shader.SetGlobalFloat(IdLightStyle, (float)Math.Max(0.0, Math.Min(1.0, share)));
        }
        private bool _lampFade = true, _lampShadows;
        private double _streetLampShadows;
        // Headlights' shadow (2026-12-02; the row HeadlightShadows), only while Lamp shadows is on.
        private double _headlightShadows;
        private double _lampColour = 1.0, _lampBrightness = 1.0, _carLights = 1.0, _carDistance = 1.0, _lampReach = 1.0, _spotEdge, _spotSpill = 1.0;
        private bool _headlightVariety;
        private double _carReach = 1.0, _tailLights = 1.0, _brakeLights = 1.0, _tailReach = 1.0, _brakeFade, _highBeams, _headlightWarm, _headlightLed;

        /// <summary>
        /// How built up the land round the camera's focus is (CityLights), for the city's glow:
        /// read every <see cref="CityShareEvery"/> s while the glow is on, eased over a few seconds
        /// so a camera flown across the map does not pump the night's light.
        /// </summary>
        private void UpdateCityShare()
        {
            if (!(_params.CityGlow > 0.0))
            {
                _params.CityShare = 0.0;
                return;
            }

            float now = Time.realtimeSinceStartup;
            if (now >= _nextCityShare)
            {
                _nextCityShare = now + CityShareEvery;
                CameraController controller = ToolsModifierControl.cameraController;
                Camera main = GameCamera.Get();
                Vector3 focus = controller != null ? controller.m_currentPosition : main != null ? main.transform.position : Vector3.zero;
                int counted;
                _cityFloorRatio = CityLights.Read(focus.x, focus.z, out counted);
                _cityShareTarget = CityLights.Share(_cityFloorRatio);
                _cityCounted = counted;
                if (_cityShareTime < 0f)
                    _params.CityShare = _cityShareTarget;
            }

            float dt = _cityShareTime < 0f ? 0f : Mathf.Clamp(now - _cityShareTime, 0f, 1f);
            _cityShareTime = now;
            _params.CityShare += (_cityShareTarget - _params.CityShare) * (1.0 - Math.Exp(-dt / 2.0));
        }

        private const float CityShareEvery = 1f;
        private float _nextCityShare, _cityShareTime = -1f;
        private double _cityShareTarget, _cityFloorRatio;
        private int _cityCounted;

        private void OnDestroy()
        {
            CityLights.Forget();
            // The next city's lamps are baked as it loads, before its controller: cleared on the way out.
            SpotSurvey.Clear();
            VehicleLights.Forget();
            GameCamera.Forget();
            RenderSize.Forget();
            GiveBackAll();

            if (_overlay != null)
            {
                _overlay.Destroy();
                _overlay = null;
            }

            if (_air != null)
            {
                _air.Destroy();
                _air = null;
            }

            if (_horizon != null)
            {
                _horizon.Destroy();
                _horizon = null;
            }

            if (_nightSky != null)
            {
                _nightSky.Destroy();
                _nightSky = null;
            }

            if (_nightBase != null)
            {
                _nightBase.Destroy();
                _nightBase = null;
            }

            if (_skyLightCube != null)
            {
                _skyLightCube.Destroy();
                _skyLightCube = null;
            }

            if (_indirect != null)
            {
                _indirect.Destroy();
                _indirect = null;
            }

            if (_tone != null)
            {
                _tone.Destroy();
                _tone = null;
            }

            if (_reflection != null)
            {
                _reflection.Destroy();
                _reflection = null;
            }

            if (_ported != null)
            {
                if (_portCheck != null)
                    UnityEngine.Object.Destroy(_portCheck);
                _ported.Destroy();
                _ported = null;
            }

            if (_materials != null)
            {
                _materials.Destroy();
                _materials = null;
            }

            if (_sunlit != null)
            {
                _sunlit.Destroy();
                _sunlit = null;
            }

            if (_taa != null)
            {
                _taa.Destroy();
                _taa = null;
            }

            if (_atmosphere != null)
            {
                _atmosphere.Destroy();
                _atmosphere = null;
            }

            if (_city != null)
            {
                _city.Destroy();
                _city = null;
            }

            _dome.Destroy();

            if (_glare != null)
            {
                _glare.Destroy();
                _glare = null;
            }

            if (_lampDepth != null)
            {
                _lampDepth.Destroy();
                _lampDepth = null;
            }

            if (_sunGlare != null)
            {
                _sunGlare.Destroy();
                _sunGlare = null;
            }
            SunGlarePass.SetWash(0.0, 0.0);
            PublishCloudFade(0.0);

            if (_lens != null)
            {
                _lens.Destroy();
                _lens = null;
            }

            if (_lensHost != null)
            {
                _lensHost.Destroy();
                _lensHost = null;
            }

            if (_moon != null)
            {
                _moon.Destroy();
                _moon = null;
            }

            if (_stars != null)
            {
                _stars.Destroy();
                _stars = null;
            }

            _sunCheck.Destroy();

            if (Instance == this)
                Instance = null;

            Status = null;
        }

        /// <summary>
        /// From the prefix on DayNightProperties.Refresh, every frame before the game lights it: Light and
        /// Shade's own inputs in Render It!'s place while the light is on and they are Light and Shade's
        /// (<see cref="Independence"/>), else theirs back.
        /// </summary>
        public static void BeforeGameRefresh(DayNightProperties game)
        {
            LightController controller = Instance;
            if (controller == null || game == null || controller._failed)
                return;

            try
            {
                controller._refreshGame = game;
                controller._offCheck.Tick(MasterOn(), game);

                if (_dirty)
                    controller.ReadSettings();

                bool on = controller.DecideState() == "on";
                if (controller._ownLight && on)
                    controller._inputs.Hold(game);
                else
                    controller._inputs.GiveBack();

                if (on && OtherMods.LuminaOn)
                    controller._lumina.HoldSky(game);
                else
                    controller._lumina.GiveBackSky();
            }
            catch (Exception e)
            {
                controller._failed = true;
                controller.SetState("FAILED");
                Log.Error("light: writing Light and Shade's own light inputs threw; RealLight stands aside for the rest of this city (the game's own light is drawn)", e);
                controller.GiveBackAll();
            }
        }

        /// <summary>From the postfix on DayNightProperties.Refresh, every frame the game lights.</summary>
        public static void AfterGameRefresh(DayNightProperties game)
        {
            LightController controller = Instance;
            if (controller == null || game == null || controller._failed)
                return;

            try
            {
                controller.Apply(game);
            }
            catch (Exception e)
            {
                // Once, and then stand aside: the game's own light every frame is better than an
                // exception every frame.
                controller._failed = true;
                controller.SetState("FAILED");
                Log.Error("light: writing the light threw; RealLight stands aside for the rest of this city (the game's own light is drawn)", e);
                controller.GiveBackAll();
            }
        }

        /// <summary>Everything taken from the game, back: the picture, the fog, the shadows; the overlays come off.</summary>
        private void GiveBackAll()
        {
            _wantOverlay = false;
            _wantDisc = false;
            _wantAir = false;
            _wantPicture = false;
            _wantSkyLut = false;
            _wantBelow = false;
            _wantPasses = false;
            _wantIndirect = false;
            _wantTone = false;
            _wantReflection = false;
            _wantMaterials = false;
            _wantCity = false;
            _wantMoon = false;
            _wantStars = false;
            _wantNightSky = false;
            _nightCloudFloor = false;

            try
            {
                GiveBackProbe();
                LampScale.Reset();
                PublishLightStyle(0.0);
                if (_lamps != null)
                    _lamps.GiveBack();
                if (_halos != null)
                    _halos.GiveBack();
                if (_city != null)
                    _city.Release();
                if (_moon != null)
                {
                    _moon.Detach();
                    _moon.GiveBack();
                }
                if (_glare != null)
                    _glare.Detach();
                if (_lampDepth != null)
                    _lampDepth.Detach();
                if (_lens != null)
                    _lens.Detach();
                if (_lensHost != null)
                    _lensHost.Detach();
                if (_indirect != null)
                {
                    _indirect.Detach();
                    IndirectLight.BentNormals(0.0, 0);
                }
                if (_tone != null)
                    _tone.Detach();
                if (_reflection != null)
                    _reflection.Detach();
                if (_materials != null)
                    _materials.Detach();
                if (_sunlit != null)
                    _sunlit.Detach();
                if (_ported != null)
                    _ported.GiveBack();
                if (_passes != null)
                    _passes.GiveBack();
                SetGlintBack(0.0);
                if (_camera != null)
                    _camera.GiveBack();
                if (_skyLut != null)
                    _skyLut.GiveBack();
                if (_overlay != null)
                {
                    _overlay.Detach();
                    _overlay.DetachDiscOnly();
                    _overlay.DetachCubemap();
                }
                if (_sunGlare != null)
                    _sunGlare.Detach();
                SunGlarePass.SetWash(0.0, 0.0);
                PublishCloudFade(0.0);
                if (_air != null)
                    _air.Detach();
                if (_horizon != null)
                    _horizon.Detach();
                if (_nightSky != null)
                    _nightSky.Detach();
                if (_nightBase != null)
                    _nightBase.Detach();
                _wantNightBase = false;
                PublishSkyStyle(default(SkyStyle.Values));
                if (_skyLightCube != null)
                    _skyLightCube.Release();
                SkyLut.SetEdgeFade(double.NaN);
                GameAmbient.Release();
                GameAmbient.ReleaseCloudLight();
                _clouds.LeaveHaze();
                _cloudLight = 1.0;
                _gameFog.GiveBack();
                _sunShadows.GiveBack();
                _moonShadow.GiveBack();
                _cascades.GiveBack();
                _shadows.GiveBack();
                _inputs.GiveBack();
                _lumina.GiveBack();
                if (_taa != null)
                {
                    _taa.Detach();
                    _taa.GiveBackGame();
                }
                _stack.GiveBack();
                _textures.GiveBack();
            }
            catch (Exception e)
            {
                Log.Error("light: giving the game's own settings back threw", e);
            }
        }

        private void Apply(DayNightProperties game)
        {
            if (!_readGameOnce)
            {
                _readGameOnce = true;
                LogGame(game);
            }

            string state = DecideState();
            SetState(state);
            if (state != "on")
            {
                // The overlays come off and the picture and the LUT's shader go back in Update (a
                // quarter second); the fog's fields and the shadows now.
                _wantOverlay = false;
                _wantDisc = false;
                _wantAir = false;
                _wantPicture = false;
                _wantSkyLut = false;
                _wantBelow = false;
                _wantPasses = false;
                _wantIndirect = false;
                _wantTone = false;
                _wantReflection = false;
                _wantMaterials = false;
                _wantCity = false;
                _wantMoon = false;
                _wantStars = false;
                _wantNightSky = false;
                if (_moon != null)
                    _moon.GiveBack();
                LampScale.Reset();
                PublishLightStyle(0.0);
                if (_lamps != null)
                    _lamps.GiveBack();
                if (_halos != null)
                    _halos.GiveBack();
                GiveBackProbe();
                _gameFog.GiveBack();
                _sunShadows.GiveBack();
                _moonShadow.GiveBack();
                _cascades.GiveBack();

                // The shadows' quality, the textures and the anti-aliasing stay Light and Shade's own in an
                // info view or the Snapshot tool (nothing of the light): off, they go back.
                if (state == "off")
                    _shadows.GiveBack();
                GameAmbient.Release();
                GameAmbient.ReleaseCloudLight();
                _clouds.LeaveHaze();
                _cloudLight = 1.0;
                if (_skyLightCube != null)
                    _skyLightCube.Release();
                SkyLut.SetEdgeFade(double.NaN);
                return;
            }

            if (_dirty || _table == null)
                ReadSettings();

            // The exposure would be the camera's while the picture is Light and Shade's, else all of the
            // light's; held (0) while step 9's picture carries the captures' exposure in its curve.
            bool pictureOurs = _camera != null && _camera.Taken;
            _params.ExposureEv = pictureOurs ? 0.0 : _exposure;

            _params.CloudCover = _clouds.Read();
            _params.CloudShadowsDrawn = _clouds.ShadowsDrawn;
            if (_clouds.Source != _loggedCloudSource)
            {
                _loggedCloudSource = _clouds.Source;
                Log.Msg("light: the cloud cover comes from " + _clouds.Source + " (" + (_params.CloudCover * 100).ToString("F0") + "% now; " +
                        (_clouds.ShadowsDrawn ? "its cloud shadows dim the sun" : _takeSun ? "the sun is dimmed by the cover" : "the sun is the game's") + ")");
            }

            UpdateCityShare();

            // What the game (with Render It! and Theme Mixer) made of this frame, before ours.
            Light sun = game.sunLightSource;
            Light moon = game.moonLightSource;
            _gameSun = LinearOf(sun);
            Rgb sky = ColourSpace.GammaToLinear(Of(RenderSettings.ambientSkyColor));
            Rgb equator = ColourSpace.GammaToLinear(Of(RenderSettings.ambientEquatorColor));
            Rgb ground = ColourSpace.GammaToLinear(Of(RenderSettings.ambientGroundColor));
            AmbientMix.Forward(sky, equator, ground, out _gameUp, out _gameSide, out _gameDown);
            _gameSkyMultiplier = game.skyMultiplier;

            // The sun the scene is lit by: ours, or the game's (Render It!'s) -- then the shade and
            // the skies follow it, on the last scale taken while it stood high enough.
            if (_takeSun)
            {
                _params.GameSun = -1.0;
                _params.SunScale = 1.0;
            }
            else
            {
                double scale = LightFrame.FollowScale(_table, game.sunDir.y, _gameSun.Luminance);
                if (!double.IsNaN(scale))
                {
                    _sunScale = scale;

                    // Whatever the logging level, when it moves by a twentieth (a Render It! profile,
                    // its sun or exposure rows), at most every 5 s.
                    float now = Time.realtimeSinceStartup;
                    if (Math.Abs(scale / _loggedSunScale - 1.0) > 0.05 && now >= _nextSunScaleLog)
                    {
                        _loggedSunScale = scale;
                        _nextSunScaleLog = now + 5f;
                        Log.Msg("light: the shade and the sky follow the game's sun -- lum " + _gameSun.Luminance.ToString("F2") + " = x" +
                                scale.ToString("F2") + " the real sun's at " + (Math.Asin(game.sunDir.y) * 180.0 / Math.PI).ToString("F1") +
                                " deg (taken from " + LightFrame.FollowFrom.ToString("F0") + " deg up, held below)");
                    }
                }

                _params.SunScale = _sunScale;
            }

            // The game's sun on the real sun's curve and in its colour, written once the follow scale
            // has read the game's own: the shade stays on Render It!'s sun's scale, as on the bench.
            // Under a clear sky its light x the Sunlight row (the author, 10-29: "under no cloud cover
            // at all, the sun is slightly too strong"), back to all of it as the cover grows.
            _drawnSun = _takeSun ? Rgb.Zero : _gameSun;
            _sunFactor = 1.0;
            _clearShare = 1.0 + (_clearSun - 1.0) * (1.0 - Math.Max(0.0, Math.Min(1.0, _params.CloudCover)));
            if (!_takeSun && _sunCurve && _gameSun.Luminance > 1e-6 && game.m_LightColor != null)
            {
                _gameNoonSun = SunCurve.GameNoon(Of(game.m_LightColor.Evaluate(0.5f)), game.m_Exposure, game.m_SunIntensity,
                                                 game.m_Latitude, _linearIntensity).Luminance;
                _sunFactor = SunCurve.Factor(_table, game.sunDir.y, _gameSun.Luminance, SunCurve.NoonDirY(game.m_Latitude), _gameNoonSun, _lowSun);
                _drawnSun = SunCurve.Sun(_table, game.sunDir.y, _gameSun, _sunFactor, true) * (_clearShare * _sunIntensity);
                SetLight(sun, _drawnSun, moon);
                LogNoonSun(game);
            }
            else if (!_takeSun && _gameSun.Luminance > 1e-6 && Math.Abs(_clearShare * _sunIntensity - 1.0) > 1e-4)
            {
                // The Quick settings' sun intensity counts here too, so it acts with the sun's curve switched off.
                _drawnSun = _gameSun * (_clearShare * _sunIntensity);
                SetLight(sun, _drawnSun, moon);
            }

            if (!_takeSun)
                _params.GameSun = _drawnSun.Luminance;

            _sunDirNow = game.sunDir;
            Vector2 correction = game.colorCorrection;
            // The sky round the sun goes to Light and Shade's lighting pass, through the sun's shadow, only
            // while that pass draws (else the shade keeps it).
            bool aureole = _passes != null && _passes.Held && _wantPasses && !_failed;
            _params.AureoleLight = aureole ? LightFrame.AureoleShadowed : 0.0;
            // The blue hour (BlueHour, the Cinematic look's): the night light's colour raised from the row's by the sun's height.
            _blueWeight = _blueHour > 0.0 ? BlueHour.Weight(Math.Asin(Mathf.Clamp(game.sunDir.y, -1f, 1f)) * 180.0 / Math.PI) : 0.0;
            _params.NightColour = BlueHour.NightColour(_nightColourRow, _blueHour, _blueWeight);
            LightFrame f = LightFrame.Compute(ShadeTable(), _params, game.sunDir.y, _gameBetaM, correction.y);
            if (_passes != null)
            {
                double sunHeight = Math.Asin(game.sunDir.y) * 180.0 / Math.PI;
                double wide = aureole ? SunShadows.WideShare(_params.CloudCover, _softSunCloud, sunHeight) : 0.0;
                _passes.Aureole(aureole ? f.Aureole : Rgb.Zero, f.AureoleWrap, game.sunDir, wide,
                                aureole ? SunShadows.GatherShare(wide, _sunCreases, sunHeight) : 0.0);
            }

            if (_takeSun)
            {
                SetLight(sun, f.Sun);
                SetLight(moon, f.Moon);
            }

            if (_takeFill)
            {
                Color gameSky = RenderSettings.ambientSkyColor;
                Rgb cloudShade = CloudLight.ShadeColour(Of(gameSky), f.SkyUp, f.SunElevation);
                GameAmbient.Publish(new Color((float)cloudShade.R, (float)cloudShade.G, (float)cloudShade.B, gameSky.a));
                // While the probe lights the surfaces, the trilight is read by other mods only (Volumetric Weather's rain,
                // spray, fog): the night's own colours there, not the Night light colour's violet (= the same at 0).
                RenderSettings.ambientSkyColor = GammaColour(_shadeByDirection ? f.SkyAmbientSky : f.AmbientSky);
                RenderSettings.ambientEquatorColor = GammaColour(_shadeByDirection ? f.SkyAmbientEquator : f.AmbientEquator);
                RenderSettings.ambientGroundColor = GammaColour(_shadeByDirection ? f.SkyAmbientGround : f.AmbientGround);
                if (_shadeByDirection)
                    HoldProbe(f, game.sunDir);
                else
                    GiveBackProbe();

                // Only while a light is drawn: with none, Unity's light buffer has 8 bits (the bench).
                _wantIndirect = _shadeByPixel && _indirect != null && (Drawn(sun) || Drawn(moon));
                if (_wantIndirect)
                    UpdateIndirect(f, game, correction.y);

                // The glints by material divide by the probe the surfaces get.
                if (_passes != null && _passes.Held)
                    _passes.Glints((float)_glints, (float)_glintRoughness, (float)_glintSpread, 1f,
                                   _probeHeld && _probe != null ? _probe : AmbientProbe.Coefficients(f, game.sunDir.x, game.sunDir.z, 0.0));
            }
            else
            {
                GameAmbient.Release();
                GiveBackProbe();
                _wantIndirect = false;
                if (_passes != null && _passes.Held)
                    _passes.Glints((float)_glints, (float)_glintRoughness, (float)_glintSpread, 1f, null);
            }

            // The shadows Light and Shade's own in Render It!'s place (after the game's UpdateLighting: it
            // writes the sun's bias every frame); the sun's strength by its height on Light and Shade's own
            // as set, or held at it with the follow off, or the one found followed.
            if (_ownShadows)
                _shadows.Apply(sun, moon);
            else
                _shadows.GiveBack();

            // Dawn and dusk: one shadowed directional light, not two (13 ms at 4K on 10-31).
            _moonShadow.Apply(sun, moon);

            if (_followShadows || _ownShadows)
                _sunShadows.Apply(sun, f.SunElevation, _followShadows ? _lowSunShadows : 1.0, _ownShadows ? Independence.SunShadowStrength : float.NaN);
            else
                _sunShadows.GiveBack();

            // The cascades fitted to the zoom (the game sets the shadow distance; its split is never written).
            if (_fitCascades)
                _cascades.Apply(_mainCamera != null ? _mainCamera : GameCamera.Get());
            else
                _cascades.GiveBack();

            _wantPasses = _takePasses && _passes != null;

            if (_takeSky)
            {
                Shader.SetGlobalVector(IdBetaR, Vector(f.SkyBetaR));
                Shader.SetGlobalVector(IdBetaM, Vector(f.SkyBetaM));
                Shader.SetGlobalVector(IdMieConst, Vector(f.SkyMieConst));
                // The game's day dome off where one atmosphere's twilight is drawn instead (its night kept).
                double dome = RealSky.GameDome(f.SunElevation, _skyAtSunset, Twilight(ReadyAtmosphere()) && _overlay != null && _overlay.Attached);
                Shader.SetGlobalVector(IdSkyMultiplier, new Vector4((float)f.SunsetTime, (float)(f.SkyBrightness * dome), (float)f.NightTime, 0f));
            }

            UpdateSkyAndAir(game, f);
            UpdateReflection(game, f);
            UpdateMaterials(game, f);
            UpdateSunlit(game, f);
            UpdateNightAir(f);
            UpdateCity(game, f);

            _wantPicture = _takePicture && _camera != null;
            if (_wantPicture)
                CameraTakeover.SetGlobals();

            UpdateTone(f.SunElevation);
            UpdateNightSky(f);
            UpdateNightBase();
            HoldGrain();
            HoldLamps(f);
            UpdateMoon(game, f);
            UpdateStars(game, f);

            _frame = f;
            _applied++;

            if (!_firstApplied)
            {
                _firstApplied = true;
                Log.Msg("light: first frame written -- " + Describe(f));
            }
        }

        /// <summary>
        /// The game's film grain none while Light and Shade's effects are the look. FilmGrainEffect (IL,
        /// 2026-10-26): picture + (grain - 0.5) x m_Amount x m_AmountScalar after the tonemapper, the
        /// grain texture at a fresh random offset every frame; m_Amount from the options' slider
        /// (CameraController.LateUpdate), m_AmountScalar from DayNightProperties.UpdateFilmGrain (a
        /// curve by the hour, in Refresh: before this postfix). Through Light and Shade's TAA and
        /// sharpening the noise crawled -- most in the dark of dusk, the clouds too. A scalar of 0
        /// leaves the picture exactly; the game writes its own again every frame, so nothing to give
        /// back.
        /// </summary>
        private void HoldGrain()
        {
            if (!_ownEffects)
                return;
            Camera main = _mainCamera;
            if (main != _grainCamera)
            {
                _grainCamera = main;
                _grain = main != null ? main.GetComponent<FilmGrainEffect>() : null;
                if (_grain != null)
                    Log.Msg("picture: the game's film grain (amount " + _grain.m_Amount.ToString("F2") + ") held at none on '" + main.name + "'");
            }

            if (_grain != null)
                _grain.m_AmountScalar = 0f;
        }

        /// <summary>
        /// Light and Shade's moon (<see cref="Moon"/>, <see cref="MoonOverlay"/>): its place and phase by the
        /// game's days, its brightness through the camera's tonemapper (the sky's pixels' own), by day a
        /// share of the real sky behind it; attached in Update.
        /// </summary>
        private void UpdateMoon(DayNightProperties game, LightFrame f)
        {
            _wantMoon = _moonOn && _moon != null;
            if (!_wantMoon)
            {
                if (_moon != null)
                    _moon.GiveBack();
                return;
            }

            // The sky's pixels: the game's tonemapper on the real sky's weight (LutBypass), Light and Shade's
            // picture on the rest -- all of the night's -- while the picture is Light and Shade's.
            bool pictureOurs = _camera != null && _camera.Taken;
            GameTonemap tone = pictureOurs ? _camera.GameTone : GameTonemap.Author;
            double pictureShare = pictureOurs ? 1.0 - _lutBypass : 0.0;
            double day = _wantOverlay ? DayWeight(f.SunElevation) : 0.0;
            _moon.Apply(game, GameCycles(), tone, pictureShare, _moonBrightness, _moonSize, day);
        }

        /// <summary>
        /// Light and Shade's stars (<see cref="StarSky"/>, <see cref="StarOverlay"/>): with the sun down and the game's night sky on, the
        /// sky's light along each line of sight -- the twilight by the sun's height, the city's by the slider and how built up the
        /// land round the camera is, the moon's where it stands (Light and Shade's, else the game's full one opposite the sun) -- and
        /// how a star is shown through the sky's pixels' curve (the moon's: the camera's tonemapper, Light and Shade's picture on the
        /// night's share); attached in Update.
        /// </summary>
        private void UpdateStars(DayNightProperties game, LightFrame f)
        {
            _wantStars = _starsOn && _stars != null && f.SunElevation < 0.0 && game.m_NightSky != DayNightProperties.NightSkyOptions.Disabled;
            if (!_wantStars)
                return;

            var night = new StarSky.Night
            {
                Twilight = StarSky.TwilightZenith(f.SunElevation),
                Pollution = StarSky.PollutionZenith(_lightPollution, _params.CityShare),
                MoonOn = true,
            };
            // The game's moon where its light comes from (opposite the sun with the night sky Rotated, the theme's with it Fixed).
            Vector3 toMoon = _wantMoon ? _moon.Toward : game.m_MoonLight != null ? -game.m_MoonLight.forward : -game.sunDir.normalized;
            night.MoonX = toMoon.x;
            night.MoonY = toMoon.y;
            night.MoonZ = toMoon.z;
            night.MoonPhase = _wantMoon ? 180.0 - _moon.Elongation : 0.0;

            // The sky's pixels' curve (UpdateMoon's), over the game's night glow at the zenith (what a star stands against).
            bool pictureOurs = _camera != null && _camera.Taken;
            GameTonemap tone = pictureOurs ? _camera.GameTone : GameTonemap.Author;
            double pictureShare = Math.Round(pictureOurs ? 1.0 - _lutBypass : 0.0, 2);
            double toneKey = tone.On ? tone.Exposure + tone.Gamma * 7.0 + tone.W * 13.0 : -1.0;
            Vector4 h = Shader.GetGlobalVector("_NightHorizonColor"), z = Shader.GetGlobalVector("_NightZenithColor"), cc = Shader.GetGlobalVector("_ColorCorrection");
            double behind = Math.Round(SkyStyle.GameGlow(new Rgb(h.x, h.y, h.z), new Rgb(z.x, z.y, z.z), cc.x, cc.y, Shader.IsKeywordEnabled("HDR_ON"), 1.0).Luminance, 5);
            if (pictureShare != _starShare || toneKey != _starTone || behind != _starBehind)
            {
                _starShare = pictureShare;
                _starTone = toneKey;
                _starBehind = behind;
                Func<double, double> shown = r => Moon.ShownAs(tone, pictureShare, r);
                _starAtLimit = StarSky.Over(shown, behind, StarSky.AtLimit, false);
                _starCap = StarSky.CapOver(shown, behind);
                _starMilkyWay = StarSky.Over(shown, behind, StarSky.MilkyWayShown, false);
            }

            // No star through a moon: the game's (which hides nothing) by StarOverlay.GameMoonMask, Light and Shade's by its own disc (its
            // alpha hides the stars only from -10 deg down, Moon.HidesStars; the stars show from about -6).
            double mask = _wantMoon ? Moon.Radius * Math.Max(0.05, _moonSize) * 1.1 : StarOverlay.GameMoonMask;
            _stars.Apply(game, GameCycles(), night, _starAtLimit * _starBrightness, Math.Max(_starCap, _starAtLimit) * _starBrightness,
                         _starMilkyWay * _milkyWay, _starTwinkle, 1.0, mask);
        }

        /// <summary>The stars as they stand, for the log: the limit at the zenith, the sky's terms there, how many are seen.</summary>
        private string StarLine()
        {
            if (_stars == null || !_wantStars)
                return "stars: " + (_stars == null ? "no shader" : !_starsOn ? "off (the game's)" : "not drawn (the sun up or the night sky off)");
            StarSky.Night n = _stars.Night;
            double sky = StarSky.SkyAt(n, 0.0, 1.0, 0.0);
            // Counted again only when the zenith's limit or the moon moved (the walk is 36k stars): at most once a minute otherwise.
            double zenith = StarSky.LimitAt(n, 0.0, 1.0, 0.0);
            float now = Time.realtimeSinceStartup;
            bool fresh = Math.Abs(zenith - _starCountLimit) < 0.1 && Math.Abs(n.MoonY - _starCountMoon) < 0.03 && now - _starCountAt < 60f;
            int seen = _starSeen, up = _starUp;
            System.Collections.Generic.List<StarSky.Star> stars = _stars.Stars;
            if (stars != null && !fresh)
            {
                _starCountLimit = zenith;
                _starCountMoon = n.MoonY;
                _starCountAt = now;
                seen = 0;
                up = 0;
                Vector3 ax = _stars.AxisX, ay = _stars.AxisY, az = _stars.AxisZ;
                foreach (StarSky.Star s in stars)
                {
                    Vector3 w = (ax * (float)s.X + ay * (float)s.Y + az * (float)s.Z).normalized;
                    if (w.y <= 0f)
                        continue;
                    up++;
                    if (StarSky.Seen(s.Magnitude, StarSky.LimitAt(n, w.x, w.y, w.z)) >= 0.5)
                        seen++;
                }

                _starSeen = seen;
                _starUp = up;
            }

            double moonUp = Math.Asin(Math.Max(-1.0, Math.Min(1.0, n.MoonY))) * 180.0 / Math.PI;
            return "stars: " + (_stars.Attached ? "drawn" : "not attached yet") + ", " + seen + " of the " + up + " above the horizon seen (" + _stars.CatalogueStars +
                   " catalogue + " + _stars.FaintStars + " faint), limiting magnitude at the zenith " + StarSky.LimitAt(n, 0.0, 1.0, 0.0).ToString("F2") +
                   " (sky " + StarSky.MagPerArcsec2(sky).ToString("F2") + " mag/arcsec2: dark " + StarSky.Nanolamberts(StarSky.DarkSkyZenith).ToString("F0") +
                   " nL, twilight " + n.Twilight.ToString("G3") + ", city " + n.Pollution.ToString("F0") + " (pollution " + (_lightPollution * 100.0).ToString("F0") +
                   "%, built-up share " + (_params.CityShare * 100.0).ToString("F0") + "%), moon " + StarSky.MoonSky(n.MoonY, 1.0, n.MoonY, n.MoonPhase).ToString("F0") +
                   " nL, it at " + moonUp.ToString("F0") + " deg, phase angle " + n.MoonPhase.ToString("F0") + "); shown at the limit " + _starAtLimit.ToString("G3") +
                   ", the brightest " + _starCap.ToString("G3") + " (x" + _starBrightness.ToString("F2") + "), Milky Way " + _starMilkyWay.ToString("G3") +
                   " (x" + _milkyWay.ToString("F2") + "), twinkle x" + _starTwinkle.ToString("F2") + ", over the night glow " + _starBehind.ToString("F5");
        }

        /// <summary>The game's days and nights so far, fractions included: (m_currentFrameIndex + m_dayTimeOffsetFrames) / DAYTIME_FRAMES (IL), as its day time wraps.</summary>
        private static double GameCycles()
        {
            if (!Singleton<SimulationManager>.exists)
                return 0.0;
            SimulationManager sim = Singleton<SimulationManager>.instance;
            uint frames = unchecked(sim.m_currentFrameIndex + sim.m_dayTimeOffsetFrames);
            return frames / (double)SimulationManager.DAYTIME_FRAMES;
        }

        /// <summary>
        /// The real sky and the air for this sun: the sky's model rebuilt when the sun has moved a
        /// quarter of a degree or the air changed (at most four times a second), the uniforms both
        /// read every frame, the game's daytime fog faded as the air comes in, the fog's horizon band
        /// (painted over the sky alone) as either does.
        /// </summary>
        private void UpdateSkyAndAir(DayNightProperties game, LightFrame f)
        {
            bool sky = _takeSky && _overlay != null;
            bool air = _takeAir && _air != null;

            // One atmosphere's sky once its tables are built (Hosek-Wilkie's until then, and with the
            // switch off), seen from the camera's height; its twilight down to -12 degrees (stage 2):
            // the sky, the air, the LUT's bypass and the sky below the horizon on its weight, the
            // clouds' light, the reflections and the materials on the day's as before.
            AtmosphereSky atmosphere = ReadyAtmosphere();
            bool twilight = Twilight(atmosphere);
            double weight = RealSky.Weight(f.SunElevation, _skyAtSunset, twilight);
            double cover = RealSky.Cover(f.SunElevation, _skyAtSunset, twilight);
            _wantOverlay = sky && weight > 0.0;
            _wantAir = air && weight > 0.0;
            // The Cubemap sky (2026-12-12, the author: "our sun disappears with cubemaps on"): Light and Shade's sun's disc (no glare)
            // over the game's or a cubemap mod's sky, on the real sky's weight (the uniforms are set below as for the sky).
            _wantDisc = _cubemapSky && _overlay != null && weight > 0.0;

            // Volumetric Weather's clouds in the sun this sky is drawn for (GameAmbient, CloudLight):
            // the light as it now stands, whoever wrote it last -- read from CloudLight.HoldFrom up and
            // held below (as the follow scale is), on the real sky's weight: its twilight stays in
            // that scale down to -9 degrees, and so must the clouds in front of it. And the moon's own
            // (CloudLight.MoonShare): while it is up, the clouds in the light it gives the city, all
            // night, not only in the twilight's last minutes (2026-11-15).
            double sunTerm = 1.0;
            if (_wantOverlay)
            {
                Light gameSun = game.sunLightSource;
                if (f.SunElevation >= CloudLight.HoldFrom)
                {
                    _cloudRatio = gameSun != null && gameSun.enabled
                        ? CloudLight.Ratio(Of(gameSun.color), gameSun.intensity, LinearOf(gameSun), _linearIntensity)
                        : 1.0;
                }

                // None held yet (a city loaded at dusk): x1 until the sun has stood high enough once.
                sunTerm = CloudLight.Eased(double.IsNaN(_cloudRatio) ? 1.0 : _cloudRatio, weight);
            }

            Light gameMoon = sky ? game.moonLightSource : null;
            if (gameMoon != null && gameMoon.enabled)
            {
                // Light and Shade's moon where it stands (last frame's: UpdateMoon runs after this), else the
                // game's, opposite the sun.
                double moonHeight = _wantMoon ? _moon.Elevation : -f.SunElevation;
                double moonRatio = CloudLight.Ratio(Of(gameMoon.color), gameMoon.intensity, LinearOf(gameMoon), _linearIntensity);
                _cloudMoonShare = CloudLight.MoonShare(moonHeight, _params.CloudCover);
                _cloudLight = CloudLight.WithMoon(sunTerm, moonRatio, _cloudMoonShare);
            }
            else
            {
                _cloudMoonShare = 0.0;
                _cloudLight = sunTerm;
            }

            // The Cinematic look's night sky (NightSky): wanted with the sun under the horizon, the sky and the picture
            // Light and Shade's. While it is drawn the clouds' light is at least NightSky.CloudLightFloor, which turns off
            // Volumetric Weather's painting of its far clouds' fade with the game's (near-black) night sky: a dark
            // band against the violet. At level 0 none of this changes anything.
            _wantNightSky = _nightSky != null && !_failed &&
                            NightSky.Wanted(_nightSkyBlue ? _nightSkyLevel * BlueHour.Weight(f.SunElevation) : _nightSkyLevel,
                                            f.SunElevation, sky, _camera != null && _camera.Taken);
            bool publishCloud = _wantOverlay || _cloudLight > 1.0;
            _nightCloudFloor = false;
            if (_wantNightSky)
            {
                _nightCloudAnyway = publishCloud ? _cloudLight : 1.0;
                double raised = NightSky.CloudLight(_nightCloudAnyway);
                _nightCloudFloor = raised > _nightCloudAnyway;
                _cloudLight = raised;
                publishCloud = true;
            }

            _nightModelWeight = _wantOverlay ? weight : 0.0;
            if (publishCloud)
            {
                GameAmbient.PublishCloudLight(_cloudLight);
            }
            else
            {
                _cloudLight = 1.0;
                GameAmbient.ReleaseCloudLight();
            }

            // Volumetric Weather's haze over the horizon, dark on Natural's nights under an open sky (not over a night sky of
            // Light and Shade's own colour).
            if (sky && !_wantNightSky && !_failed)
                _clouds.DarkenHaze(_mainCamera, _params.CloudCover, f.SunElevation, _skyStyle);
            else
                _clouds.LeaveHaze();

            // The map theme's night glow over the horizon, no brighter than Natural's night (before the twilight's scale of it,
            // UpdateBelow, and what reads it: the stars, the night's base).
            if (sky && !_wantNightSky && !_failed)
                DarkenNightColours(f.SunElevation);

            // The game's fog: faded by day under the sky and the air, and Render It!'s fog rows Light and
            // Shade's own (step 10) unless Render It!'s are chosen.
            if (sky || air || _ownFog)
                _gameFog.Apply(air ? weight : 0.0, sky || air ? Air.BandWeight(weight, _skyStyle) : 0.0, air, _mainCamera != null ? _mainCamera.transform.position.y : double.NaN, _ownFog);
            else
                _gameFog.GiveBack();

            // The colour LUT off Light and Shade's sky, as far as the sky is drawn (the game's twilight and
            // night sky keep it), through Light and Shade's LUT shader (always since 2026-11-14: the "Keep
            // the LUT off the sky" row went). The clouds over that sky take Light and Shade's picture by day,
            // the sky's curve through the twilight (CloudLight.PictureShare).
            bool offSky = sky && _skyLut != null;
            // Under the Cubemap sky held too, with nothing kept off the LUT (the cube is the game's sky, coloured as the game colours
            // it), for the clouds' coverage it reads: the disc is drawn only through what they leave.
            _wantSkyLut = offSky || (_wantDisc && _skyLut != null);
            _lutBypass = offSky && _wantOverlay ? weight : 0.0;
            SkyLut.SetBypass(_lutBypass, offSky ? CloudLight.PictureShare(f.SunElevation) : 0.0);

            // The Cinematic look's navy night base (SkyStyle, Sky pass 5): wanted by its share of the sun's height, the sky and the
            // picture Light and Shade's (its knots are solved through the picture), on the game's own skybox in HDR.
            // Drawn AFTER the sky's pass (NightBaseOverlay.KeepAfterSky), which leaves the skybox x (1 - cover): the glow taken
            // away never more than shows (with one atmosphere's twilight the two are the same smoothstep).
            _baseShare = _skyStyle * Math.Min(SkyStyle.BaseWeight(f.SunElevation), _wantOverlay ? 1.0 - cover : 1.0);
            _baseWhyNot = !(_skyStyle > 0.0) ? "off" : _nightBase == null ? "no shader" : !(_baseShare > 0.0) ? "the sun over " + SkyStyle.BaseFrom.ToString("F0") + " deg"
                        : !sky ? "sky switch off" : _camera == null || !_camera.Taken ? "the picture not Light and Shade's" : null;
            if (_baseWhyNot == null)
                NightBaseOverlay.Fits(_mainCamera, out _baseWhyNot);
            _wantNightBase = _baseWhyNot == null && !_failed;

            if (!_wantOverlay && !_wantAir && !_wantDisc)
            {
                // No real sky drawn: no grade on it.
                PublishSkyStyle(default(SkyStyle.Values));

                // No sun of the real sky's (night): no glare of its own, no wash.
                UpdateSunGlare(game, f, 0.0);

                // The horizon and the sky-light cube need the real sky's uniforms: not without it (night).
                _wantBelow = false;
                if (_skyLightCube != null)
                    _skyLightCube.Release();
                SkyLut.SetEdgeFade(double.NaN);
                return;
            }

            double turbidity = RealSky.TurbidityFor(_params.VisibilityKm, RealSky.SkyHaze);
            float now = Time.realtimeSinceStartup;

            double altitude = _mainCamera != null ? Math.Max(0.0, Math.Min(10.0, _mainCamera.transform.position.y / 1000.0)) : 0.0;
            bool stale = _realSky == null || Math.Abs(turbidity - _realSkyTurbidity) > 1e-6 ||
                         Math.Abs(_params.GroundAlbedo - _realSky.Albedo) > 1e-6 ||
                         (Math.Abs(f.SunElevation - _realSkyElevation) > 0.25 && now >= _nextRealSky) ||
                         atmosphere != _realSky.Atmosphere || (atmosphere != null && Math.Abs(altitude - _realSky.AltitudeKm) > 0.05);
            if (stale)
            {
                _realSky = atmosphere != null
                    ? RealSky.FromAtmosphere(atmosphere, f.SunElevation, _table.WhiteXyz, altitude)
                    : RealSky.Build(f.SunElevation, turbidity, _params.GroundAlbedo, _table.WhiteXyz, f.ClearSkyLight);
                _realSkyElevation = f.SunElevation;
                _realSkyTurbidity = turbidity;
                _nextRealSky = now + 0.25f;
                if ((atmosphere != null) != _loggedAtmosphereSky)
                {
                    _loggedAtmosphereSky = atmosphere != null;
                    Log.Msg(atmosphere != null
                        ? "sky: one atmosphere -- Bruneton's scattering in place of Hosek-Wilkie's colour and the CIE clear sky's brightness, for the sky, " +
                          "the air's colour, below the horizon and the reflections (" + _realSky.AtmosphereScale.ToString("F1") + " game units a unit, seen from " +
                          (altitude * 1000).ToString("F0") + " m)"
                        : "sky: Hosek-Wilkie's colour at the CIE clear sky's brightness" + (_oneAtmosphere ? " (one atmosphere's tables not built yet)" : ""));
                }
            }

            double brightness = f.RealSkyBrightness * (atmosphere != null && twilight ? RealSky.TwilightLift(f.SunElevation, _twilightLift) : 1.0);
            SkyOverlay.SetGlobals(_realSky, game.sunDir, cover, weight, brightness, _sunDiscSize);
            // Cinematic's sky (SkyStyle): the grade on the sky drawn. Its reference from this frame's sun (the shader follows
            // _RLSunDir every frame, the model is rebuilt every quarter degree: a stale reference would come back cubed) and
            // the brightness the shader has. Only with one atmosphere's twilight.
            SkyStyle.Values style = default(SkyStyle.Values);
            if (_skyStyle > 0.0 && _wantOverlay && atmosphere != null && twilight && SkyStyle.GradeWeight(f.SunElevation) > 0.0)
            {
                double yref = SkyStyle.Reference(_realSky, new double[] { game.sunDir.x, game.sunDir.y, game.sunDir.z }, brightness);
                style = SkyStyle.Compute(_skyStyle, f.SunElevation, yref, true);
            }
            PublishSkyStyle(style);
            if (_wantOverlay || _wantDisc)
                _overlay.SetDisc(f.Sun, f.SunElevation, _sunDiscSize, _sunDiscBrightness);
            PublishCloudFade(_wantOverlay ? CloudFadeAtSun(game.sunDir) : 0.0);
            UpdateSunGlare(game, f, weight);

            if (_wantAir)
            {
                _airFog = Singleton<WeatherManager>.exists ? Singleton<WeatherManager>.instance.m_currentFog : 0.0;
                _airVisibility = Air.VisibilityInFog(_params.VisibilityKm, _airFog);
                _airSigma = Air.AerosolSigma(_airVisibility, _airHaze);
                _airStart = Air.StartInFog(_airStartRow, _airFog);
                AirOverlay.SetGlobals(_airSigma, _airHaze, weight, f, _hazeColour, _airStart);
            }

            UpdateBelow(game, f, weight);
        }

        /// <summary>
        /// The game's two night colours held to Natural's dark ones (<see cref="Horizon.NightColour"/>): globals its skybox, its fog and
        /// Volumetric Weather's far clouds read. The game writes them again every Refresh, just before this: nothing compounds,
        /// nothing to give back.
        /// </summary>
        private void DarkenNightColours(double sunDeg)
        {
            Vector4 horizon = Shader.GetGlobalVector(IdNightHorizon), zenith = Shader.GetGlobalVector(IdNightZenith);
            Rgb h = Horizon.NightColour(new Rgb(horizon.x, horizon.y, horizon.z), Horizon.DarkNightHorizon, sunDeg, _skyStyle);
            Rgb z = Horizon.NightColour(new Rgb(zenith.x, zenith.y, zenith.z), Horizon.DarkNightZenith, sunDeg, _skyStyle);
            if (!_loggedNightColours && sunDeg <= RealSky.AtmosphereNight && !(_skyStyle > 0.0))
            {
                _loggedNightColours = true;
                Log.Msg("sky: Natural's night -- the map theme's night colours, horizon " + horizon.ToString("F3") + " and zenith x 100 " + (zenith * 100f).ToString("F3") +
                        ", held to at most " + Vector(Horizon.DarkNightHorizon).ToString("F3") + " and " + Vector(Horizon.DarkNightZenith * 100.0).ToString("F3") + " (said once)");
            }
            Shader.SetGlobalVector(IdNightHorizon, new Vector4((float)h.R, (float)h.G, (float)h.B, horizon.w));
            Shader.SetGlobalVector(IdNightZenith, new Vector4((float)z.R, (float)z.G, (float)z.B, zenith.w));
        }

        /// <summary>
        /// How much of Volumetric Weather's clouds on the line from the main camera to the sun it draws
        /// faded see-through (<see cref="CloudFade"/>): 0 without its clouds or a camera.
        /// </summary>
        private double CloudFadeAtSun(Vector3 sunDir)
        {
            CloudFade.Layer layer;
            if (_mainCamera == null || !_clouds.ReadLayer(out layer))
                return 0.0;
            Vector3 eye = _mainCamera.transform.position;
            return CloudFade.FadedShare(layer, eye.x, eye.y, eye.z, sunDir.x, sunDir.y, sunDir.z);
        }

        /// <summary>The sun's disc, its lift and its glare see the cover the sun's beam meets (SunCover.cginc); 0 = the cover as read.</summary>
        private void PublishCloudFade(double faded)
        {
            _cloudFadedAtSun = faded;
            Shader.SetGlobalFloat(IdCloudFadedAtSun, (float)faded);
        }

        /// <summary>
        /// The sun's own glare and the sky's wash round it (Sky tab, "Sun glare"), with the real sky's sun: the fit's
        /// strength at every height (SunGlare.Strength) x its disc's share over the horizon x the disc's brightness
        /// against its default x the real sky's weight; where it stands is the shader's (_RLSunDir). Off: nothing set, the
        /// buffer (when attached) adds 0, the sky's curve unwashed.
        /// </summary>
        private void UpdateSunGlare(DayNightProperties game, LightFrame f, double weight)
        {
            // Not under the Cubemap sky (2026-12-12, the author, seeing the plain disc over a cloudy cube: "it actually makes sense,
            // because some cubemaps are cloudy ... the best solution to stay like this"): the disc alone, no glow, rays or shafts.
            _wantSunGlare = _sunGlareOn && _sunGlare != null && _wantOverlay && !_failed && weight > 0.0;
            double card = SunGlare.ClearCard(f);
            // The wash only while Light and Shade's picture holds the camera (RealLight/Camera shows the sky): with the
            // game's own tonemapper in its place the sky is not washed, and the haze must not be either.
            double discShare = SkyOverlay.DiscShare(f.SunElevation, _sunDiscSize);
            SunGlarePass.SetWash(_wantSunGlare && _camera != null && _camera.Taken ? card : 0.0, discShare);
            if (_sunGlare == null)
                return;
            if (!_wantSunGlare)
            {
                _sunGlare.Off();
                return;
            }

            double strength = SunGlare.Strength(discShare, weight, _sunDiscBrightness, Settings.Defaults.SunDiscBrightness);
            _sunGlare.Set(f.Sun, strength, _sunRays, _sunFlare, SkyOverlay.DiscOuter * Math.Max(0.05, _sunDiscSize));
            // The Cinematic look's wide skirt (SkyStyle, 0 otherwise) and the sun shafts (SunShafts, their own row since 2026-12-10).
            _sunGlare.SetStyle(_skyStyle * SunGlare.WideAt0, _sunShafts, f.Sun, strength);
            _sunGlareStrength = strength;
        }

        /// <summary>
        /// The sky below the horizon and the map's edge faded into it (<see cref="Horizon"/>), by day
        /// with the real sky; the haze's ground lit by the light the scene is lit by (the game's sun and
        /// our shade). The real sky's light for Real Glass's water, while it holds the water.
        /// </summary>
        private void UpdateBelow(DayNightProperties game, LightFrame f, double opacity)
        {
            // The overcast sky's light on the level, as the sky is drawn: the clear sky's x the sky's
            // brightness x the clouds' gain on it, in the clouds' colour (Horizon.UnderCloud).
            Rgb cloudLight = f.CloudColour * (f.ClearSkyLight * f.RealSkyBrightness * f.DiffuseGain);
            SkyLightCube.SetCloud(f.CloudCover, cloudLight);

            if (_skyLightCube != null)
            {
                if (WaterByRealGlass() && _wantOverlay)
                    _skyLightCube.Hold(opacity);
                // The Cubemap sky (2026-12-13): the water reflects the cube that is shown, day and night, at full weight (Real Glass
                // reads the published cube as it is, without its water light: the shown sky x the water's reflectance).
                else if (WaterByRealGlass() && _cubemapSky && _skyLightCube.CanCopy && _overlay != null && _overlay.CubemapOn)
                    _skyLightCube.Hold(1.0, true);
                else
                    _skyLightCube.Release();
            }

            _wantBelow = false;
            if (_takeBelow && _horizon != null && _wantOverlay && _mainCamera != null)
            {
                // The ground's level: the sea's (the map's lowest water; 0 without one).
                _groundLevel = 0.0;
                if (Singleton<TerrainManager>.exists && Singleton<TerrainManager>.instance.WaterSimulation != null)
                    _groundLevel = Singleton<TerrainManager>.instance.WaterSimulation.m_currentSeaLevel;

                double fog = Singleton<WeatherManager>.exists ? Singleton<WeatherManager>.instance.m_currentFog : 0.0;
                Rgb sunLight = _takeSun ? f.Sun : _drawnSun;
                Rgb up = _takeFill ? f.SkyUp : _gameUp;
                Horizon.Params p = _belowParams;
                p.Look = _belowLook;
                p.Height = Math.Max(1.0, _mainCamera.transform.position.y - _groundLevel);
                p.Ground = Horizon.Ground(_params.GroundAlbedo, sunLight, game.sunDir.y, up);
                p.AerosolSigma = Air.AerosolSigma(Air.VisibilityInFog(_params.VisibilityKm, fog), 1.0);
                p.EdgeFade = _edgeFade;
                p.Softness = _horizonSoftness;
                p.SeaLevel = _groundLevel;
                _horizon.SetUniforms(p, opacity);
                _wantBelow = true;

                // The game's night glow on the horizon (Hidden/DayNight/Skybox: _NightHorizonColor x a
                // term of the ray's length, NOT on its night multiplier -- strongest at eye level and
                // the same below it) shows through the twilight above eye level (the sky's alpha is its
                // cover, none from -4 deg), while below eye level this pass draws over it: a level line
                // at eye level, purple over orange, at about -2 to -9 deg (2026-10-29, the author's
                // 18:29). Held back as much as the real sky is drawn; the game writes it again (a
                // global) every Refresh, just before this, so the scale never compounds.
                Shader.SetGlobalVector(IdNightHorizon, Shader.GetGlobalVector(IdNightHorizon) * (float)(1.0 - Math.Max(0.0, Math.Min(1.0, opacity))));
            }

            // The LUT keeps off the faded edge as off the sky it fades into.
            SkyLut.SetEdgeFade(_wantBelow ? Math.Max(_edgeFade, 1.0) : double.NaN, _horizonSoftness, _groundLevel); // at 0 km the 1 m the horizon draws too (0 = no fade)
        }

        /// <summary>Real Glass's Water tab holds the map's water (<see cref="MapWater.HeldByRealGlass"/>); logged when it changes.</summary>
        private bool WaterByRealGlass()
        {
            bool held = MapWater.HeldByRealGlass();
            if (held != _waterByRealGlass)
            {
                _waterByRealGlass = held;
                Log.Msg(held
                    ? "water: Real Glass's Water tab holds the map's water -- the real sky's light is published for it"
                    : "water: Real Glass does not hold the map's water");
            }

            return held;
        }

        /// <summary>The master switch (Light and Shade on).</summary>
        private static bool MasterOn()
        {
            return Settings.LightEnabled == null || Settings.LightEnabled.value;
        }

        private readonly OffCheck _offCheck = new OffCheck();
        private DayNightProperties _refreshGame;

        private string DecideState()
        {
            if (Settings.LightEnabled != null && !Settings.LightEnabled.value)
                return "off";

            if (Singleton<InfoManager>.exists && Singleton<InfoManager>.instance.CurrentMode != InfoManager.InfoMode.None)
                return "info view";

            if (ToolsModifierControl.toolController != null && ToolsModifierControl.toolController.CurrentTool is SnapshotTool)
                return "Snapshot tool";

            return "on";
        }

        private void SetState(string state)
        {
            if (state == _state)
                return;

            _state = state;
            // The overlays, the picture and the ported shaders follow at the next frame's tick, not up to a quarter second
            // later (2026-12-12, a player: an info view "turns off temporarily then turns back on"): the light went at once, the
            // rest a few frames after it -- two steps on the screen, each way.
            _nextStatus = 0f;
            Log.Msg("light: " + state + (state == "on"
                ? " (sun " + Switch(Scope.Sun, Settings.TakeSun) +
                  (Scope.Sun && (Settings.TakeSun == null || Settings.TakeSun.value) ? ""
                   : Settings.SunCurve == null || Settings.SunCurve.value ? " on the real sun's curve" : " as it is") +
                  ", shade " + Switch(true, Settings.TakeFill) +
                  ", sky " + (Settings.CubemapSky != null && Settings.CubemapSky.value ? "the game's or a cubemap mod's (Cubemap sky: the game's fog and night sky too)" : Switch(true, Settings.TakeSky)) +
                  ", air " + Switch(Scope.Air, Settings.TakeAir) +
                  ", picture and exposure " + Switch(Scope.Picture, Settings.TakePicture) +
                  ", lighting pass and shadow collector " + Switch(Settings.SunPass == null || Settings.SunPass.value) +
                  "; " + OwnLine() + ")"
                : state == "off" ? " -- the game's own light and picture are drawn" : " -- the game's own light and picture while it lasts"));
        }

        // The classic fog's state under the Cubemap sky, logged when it changes (2026-12-12): since 2026-12-13 Light and Shade draws
        // the cube on the sky itself (SkyOverlay.HoldCubemap) and the classic fog should be off, as the game has it in a day/night city
        // (FogProperties.OnEnable); on (Render It!'s "Static Fog", another mod), its grey lies over the city again: this line says so.
        private int _loggedClassicFog = -1;

        private void LogClassicFog(Camera main)
        {
            if (!_cubemapSky || main == null)
            {
                _loggedClassicFog = -1;
                return;
            }
            FogEffect classic = main.GetComponent<FogEffect>();
            int now = classic == null ? 2 : classic.enabled ? 1 : 0;
            if (now == _loggedClassicFog)
                return;
            _loggedClassicFog = now;
            Log.Msg("sky: Cubemap sky -- the game's classic fog (which draws the environment cubemap as the sky) is " +
                    (now == 2 ? "not on the camera" : now == 1 ? "ON (another mod's or Render It!'s Static Fog: its grey over the city too)" : "off, as wanted (Light and Shade draws the cube on the sky)") +
                    "; the cubemap now '" + (Shader.GetGlobalTexture("_EnvironmentCubemap") != null ? Shader.GetGlobalTexture("_EnvironmentCubemap").name : "none") + "'");
        }

        private static string Switch(bool on)
        {
            return on ? "RealLight's" : "the game's";
        }

        /// <summary>A group's owner: Light and Shade's, the game's (its switch off), or the game's because this version holds it off.</summary>
        private static string Switch(bool inScope, BoolSetting take)
        {
            if (!inScope)
                return "the game's (held off in this version)";

            return Switch(take == null || take.value);
        }

        /// <summary>
        /// A winter map: its weather snows instead of raining (WeatherProperties.m_rainIsSnow, Snowfall's
        /// climate) -- the ground is snow there (<see cref="LightFrame.GroundAlbedo"/>). Logged once.
        /// </summary>
        private bool Snowy()
        {
            bool snow = false;
            try
            {
                snow = Singleton<WeatherManager>.exists && Singleton<WeatherManager>.instance.m_properties != null &&
                       Singleton<WeatherManager>.instance.m_properties.m_rainIsSnow;
            }
            catch (Exception)
            {
                // No weather (an editor): no snow.
            }

            if (!_loggedSnow)
            {
                _loggedSnow = true;
                Log.Msg(snow ? "light: a winter map -- the ground is snow (albedo " + LightFrame.SnowAlbedo.ToString("F2") + " where the slider's is less)"
                             : "light: not a winter map -- the ground as the slider sets it");
            }

            return snow;
        }

        private bool _loggedSnow;

        /// <summary>
        /// The relief's gates from their hidden settings (no row: the author edits LightAndShade.xml while playing) into
        /// PortedMaterials, at this city's first read and whenever one moved; one log line each time.
        /// </summary>
        private void TakeReliefGates()
        {
            float ownGate = (float)Value(Settings.ReliefOwnGate, Settings.Defaults.ReliefOwnGate);
            float ownFrom = (float)Value(Settings.ReliefOwnFrom, Settings.Defaults.ReliefOwnFrom);
            float ownTo = (float)Value(Settings.ReliefOwnTo, Settings.Defaults.ReliefOwnTo);
            float litGate = (float)Value(Settings.ReliefLitGate, Settings.Defaults.ReliefLitGate);
            bool debug = Settings.ReliefDebug != null ? Settings.ReliefDebug.value : Settings.Defaults.ReliefDebug;

            System.Globalization.CultureInfo ic = System.Globalization.CultureInfo.InvariantCulture;
            string line = "own normal map " + ownGate.ToString("0.00", ic) + " from tilt " + ownFrom.ToString("0.00", ic) + " to " +
                          ownTo.ToString("0.00", ic) + ", lit areas " + litGate.ToString("0.00", ic) + ", debug tint " + (debug ? "ON" : "off");
            if (line == _reliefGates)
                return;

            _reliefGates = line;
            PortedMaterials.SetReliefGates(ownGate, ownFrom, ownTo, litGate, debug);
            Log.Msg("materials: the relief's gates: " + line);
        }

        private void ReadSettings()
        {
            // The cubemap sky (2026-12-12) first, as the rows below read it: the real sky off as with Sky override off, the game's fog
            // and night sky its own.
            _cubemapSky = Settings.CubemapSky != null && Settings.CubemapSky.value;
            _dirty = false;

            // A group this version holds off (Scope) is the game's whatever its switch says. The
            // exposure is held on its own (step 9's picture carries the captures' exposure in its
            // curve; owning it is the independence plan's step 2): 0, whatever the file says.
            _exposure = 0.0;
            _params.SunStrength = Value(Settings.SunStrength, Settings.Defaults.SunStrength);
            _params.ShadeFill = Value(Settings.ShadeFill, Settings.Defaults.ShadeFill);
            _params.ShadeBlue = Value(Settings.ShadeBlue, Settings.Defaults.ShadeBlue);
            _params.GroundAlbedo = LightFrame.GroundAlbedo(Value(Settings.GroundBounce, Settings.Defaults.GroundBounce), Snowy());
            _params.VisibilityKm = Value(Settings.Visibility, Settings.Defaults.Visibility);
            _params.NightLevel = Value(Settings.NightLevel, Settings.Defaults.NightLevel);
            _params.CityGlow = Value(Settings.CityGlow, Settings.Defaults.CityGlow);
            _params.DuskLight = Value(Settings.DuskLight, Settings.Defaults.DuskLight);
            _nightColourRow = Value(Settings.NightColour, Settings.Defaults.NightColour);
            _blueHour = Math.Max(0.0, Math.Min(1.0, Value(Settings.BlueHour, Settings.Defaults.BlueHour)));
            _params.NightColour = BlueHour.NightColour(_nightColourRow, _blueHour, _blueWeight);
            _lampFade = Settings.LampFade == null || Settings.LampFade.value;
            _lampColour = Value(Settings.LampColour, Settings.Defaults.LampColour);
            _lampBrightness = Value(Settings.LampBrightness, Settings.Defaults.LampBrightness);
            _carLights = Value(Settings.CarLights, Settings.Defaults.CarLights);
            _carDistance = Value(Settings.CarLightDistance, Settings.Defaults.CarLightDistance);
            _carReach = Value(Settings.CarReach, Settings.Defaults.CarReach);
            _headlightVariety = Settings.HeadlightVariety == null ? Settings.Defaults.HeadlightVariety : Settings.HeadlightVariety.value;
            _headlightWarm = Value(Settings.HeadlightWarm, Settings.Defaults.HeadlightWarm);
            _headlightLed = Value(Settings.HeadlightLed, Settings.Defaults.HeadlightLed);
            _highBeams = Value(Settings.HighBeams, Settings.Defaults.HighBeams);
            _tailLights = Value(Settings.TailLights, Settings.Defaults.TailLights);
            _brakeLights = Value(Settings.BrakeLights, Settings.Defaults.BrakeLights);
            _brakeFade = Value(Settings.BrakeFade, Settings.Defaults.BrakeFade);
            _tailReach = Value(Settings.TailReach, Settings.Defaults.TailReach);
            _lampReach = Value(Settings.LampReach, Settings.Defaults.LampReach);
            _spotEdge = Value(Settings.SpotEdge, Settings.Defaults.SpotEdge);
            _spotSpill = Value(Settings.SpotSpill, Settings.Defaults.SpotSpill);
            _lampShadows = Settings.LampShadows == null ? Settings.Defaults.LampShadows : Settings.LampShadows.value;
            _streetLampShadows = Value(Settings.StreetLampShadows, Settings.Defaults.StreetLampShadows);
            _headlightShadows = Value(Settings.HeadlightShadows, Settings.Defaults.HeadlightShadows);
            _smallHalos = Settings.SmallHalos == null ? Settings.Defaults.SmallHalos : Settings.SmallHalos.value;
            _lightStyle = Math.Max(0.0, Math.Min(1.0, Value(Settings.LightStyle, Settings.Defaults.LightStyle)));
            _params.Canyon = Value(Settings.Buildings, Settings.Defaults.Buildings);
            _params.CloudLight = Settings.CloudLight == null || Settings.CloudLight.value;

            _takeSun = Scope.Sun && (Settings.TakeSun == null || Settings.TakeSun.value);
            _sunCurve = Settings.SunCurve == null || Settings.SunCurve.value;
            _lowSun = Value(Settings.LowSun, Settings.Defaults.LowSun);
            _clearSun = Value(Settings.ClearSun, Settings.Defaults.ClearSun);
            _takeFill = Settings.TakeFill == null || Settings.TakeFill.value;
            _shadeByDirection = Settings.ShadeByDirection == null || Settings.ShadeByDirection.value;
            _shadeByPixel = Settings.ShadeByPixel == null || Settings.ShadeByPixel.value;
            _pixelStrength = Value(Settings.ShadeByPixelStrength, Settings.Defaults.ShadeByPixelStrength);
            _bounceColour = Settings.BounceColour == null || Settings.BounceColour.value;
            _pixelHalf = Settings.ShadeByPixelSize != null && Settings.ShadeByPixelSize.value == Settings.PixelSizeHalf;
            _pixelFast = Settings.ShadeByPixelFast != null && Settings.ShadeByPixelFast.value;
            _pixelLight = Settings.ShadeByPixelSlices != null && Settings.ShadeByPixelSlices.value == Settings.PixelSlicesLight;
            _toneOn = Settings.Tone == null || Settings.Tone.value;
            _toneStrength = Value(Settings.ToneStrength, Settings.Defaults.ToneStrength);
            _toneColour = Value(Settings.ToneColour, Settings.Defaults.ToneColour);
            _gradeContrast = Math.Max(0.5, Math.Min(1.5, Value(Settings.PictureContrast, Settings.Defaults.PictureContrast)));
            _gradeGamma = Math.Max(0.5, Math.Min(2.0, Value(Settings.PictureGamma, Settings.Defaults.PictureGamma)));
            _gradeSaturation = Math.Max(0.0, Math.Min(2.0, Value(Settings.PictureSaturation, Settings.Defaults.PictureSaturation)));
            _gradeWarmth = Math.Max(-1.0, Math.Min(1.0, Value(Settings.PictureWarmth, Settings.Defaults.PictureWarmth)));
            _aaMode = Settings.AntialiasingMode != null ? Settings.AntialiasingMode.value : Settings.Defaults.AntialiasingMode;
            _taaFilters = Settings.TaaFilters != null ? Settings.TaaFilters.value : Settings.Defaults.TaaFilters;
            _aaMotion = Value(Settings.AntialiasingMotion, Settings.Defaults.AntialiasingMotion);
            _fsrStrength = Math.Max(0.0, Math.Min(1.0, Value(Settings.FsrStrength, Settings.Defaults.FsrStrength)));
            _fsrMotion = Math.Max(0.0, Math.Min(1.0, Value(Settings.FsrMotion, Settings.Defaults.FsrMotion)));
            _fsrTrails = Math.Max(0.0, Math.Min(1.0, Value(Settings.FsrTrails, Settings.Defaults.FsrTrails)));
            _sunIntensity = Math.Max(0.25, Math.Min(2.0, Value(Settings.SunIntensity, Settings.Defaults.SunIntensity)));
            _duskToneRow = Value(Settings.DuskTone, Settings.Defaults.DuskTone);
            _dayToneRow = Value(Settings.DayTone, Settings.Defaults.DayTone);
            _duskTone = BlueHour.DuskTone(_duskToneRow, _blueHour, _blueWeight);
            // The violet sky: the NightSky row's (the night's colours, all night) or, with that row at 0, the blue hour's
            // (its own colours, faded out with its weight).
            double nightSkyRow = Math.Max(0.0, Math.Min(2.0, Value(Settings.NightSky, Settings.Defaults.NightSky)));
            // Cinematic's sky (SkyStyle) takes the blue hour's violet floor out (3-10x too bright against the reference's clear twilight
            // pictures, 2026-11-20); the blue hour's light and tone stay.
            _skyStyle = Math.Max(0.0, Math.Min(1.0, Value(Settings.SkyStyle, Settings.Defaults.SkyStyle)));
            _sunShafts = Math.Max(0.0, Math.Min(SunGlare.ShaftsMost, Value(Settings.SunShafts, Settings.Defaults.SunShafts)));
            _nightSkyBlue = nightSkyRow <= 0.0 && _blueHour > 0.0 && !(_skyStyle > 0.0);
            _nightSkyLevel = _nightSkyBlue ? _blueHour : nightSkyRow;
            _definition = Value(Settings.Definition, Settings.Defaults.Definition);
            CameraTakeover.ColouredLights = Value(Settings.ColouredLights, Settings.Defaults.ColouredLights);
            _sharpen = Settings.Sharpening == null || Settings.Sharpening.value;
            _sharpenStrength = Value(Settings.SharpeningStrength, Settings.Defaults.SharpeningStrength);
            _glareOn = Settings.Glare == null || Settings.Glare.value;
            _glareStrength = Value(Settings.GlareStrength, Settings.Defaults.GlareStrength);
            ReadCamera();
            _sunDiscSize = Value(Settings.SunDiscSize, Settings.Defaults.SunDiscSize);
            _sunDiscBrightness = Value(Settings.SunDiscBrightness, Settings.Defaults.SunDiscBrightness);
            _sunGlareOn = Settings.SunGlare == null || Settings.SunGlare.value;
            _sunRays = Value(Settings.SunRays, Settings.Defaults.SunRays);
            _sunFlare = Value(Settings.SunFlare, Settings.Defaults.SunFlare);
            _moonOn = Settings.Moon == null || Settings.Moon.value;
            _moonBrightness = Value(Settings.MoonBrightness, Settings.Defaults.MoonBrightness);
            _moonSize = Value(Settings.MoonSize, Settings.Defaults.MoonSize);
            // Under a cubemap sky the game's night sky shows (a cubemap mod's night cube is its space cube): no stars hiding it.
            _starsOn = (Settings.Stars == null || Settings.Stars.value) && !_cubemapSky;
            _starBrightness = Value(Settings.StarBrightness, Settings.Defaults.StarBrightness);
            _lightPollution = Value(Settings.LightPollution, Settings.Defaults.LightPollution);
            _starTwinkle = Value(Settings.StarTwinkle, Settings.Defaults.StarTwinkle);
            _milkyWay = Value(Settings.MilkyWay, Settings.Defaults.MilkyWay);
            _toneElevation = double.NaN;
            _reflectionsOn = Settings.SkyReflections == null || Settings.SkyReflections.value;
            _reflectionStrength = Value(Settings.SkyReflectionStrength, Settings.Defaults.SkyReflectionStrength);
            _materialsOn = Settings.Materials == null || Settings.Materials.value;
            _materialRoughness = Value(Settings.MaterialRoughness, Settings.Defaults.MaterialRoughness);
            _materialStrength = Value(Settings.MaterialStrength, Settings.Defaults.MaterialStrength);
            _materialGlints = Value(Settings.MaterialGlints, Settings.Defaults.MaterialGlints);
            _materialGroundGlint = Value(Settings.MaterialGroundGlint, Settings.Defaults.MaterialGroundGlint);
            _materialGroundRoughness = Value(Settings.MaterialGroundRoughness, Settings.Defaults.MaterialGroundRoughness);
            _definitionTrees = Value(Settings.DefinitionTrees, Settings.Defaults.DefinitionTrees);
            _byPixelOn = Settings.MaterialsByPixel != null && Settings.MaterialsByPixel.value;
            _byPixelStrength = Value(Settings.MaterialPixelStrength, Settings.Defaults.MaterialPixelStrength);
            _relief = Value(Settings.MaterialRelief, Settings.Defaults.MaterialRelief);
            TakeReliefGates();
            _sunlitDetail = Value(Settings.SunlitDetail, Settings.Defaults.SunlitDetail);
            _screenReflections = Value(Settings.MaterialScreenReflections, Settings.Defaults.MaterialScreenReflections);
            _takeSky = (Settings.TakeSky == null || Settings.TakeSky.value) && !_cubemapSky;
            _skyAtSunset = Settings.SkyAtSunset == null || Settings.SkyAtSunset.value;
            _oneAtmosphere = Settings.OneAtmosphere == null || Settings.OneAtmosphere.value;
            _atmosphereTwilight = Settings.AtmosphereTwilight == null || Settings.AtmosphereTwilight.value;
            _twilightLift = Value(Settings.TwilightBrightness, Settings.Defaults.TwilightBrightness);
            _atmosphereShade = Settings.AtmosphereShade == null || Settings.AtmosphereShade.value;
            _citySky = Settings.CitySky == null || Settings.CitySky.value;
            _cityShadows = Settings.CityShadows == null || Settings.CityShadows.value;
            _shafts = Settings.CityShafts == null || Settings.CityShafts.value;
            _shaftStrength = Value(Settings.CityShaftStrength, Settings.Defaults.CityShaftStrength);
            _takeBelow = Settings.SkyBelow == null || Settings.SkyBelow.value;
            _belowLook = (Settings.SkyBelowLook != null ? Settings.SkyBelowLook.value : Settings.Defaults.SkyBelowLook) == 1 ? Horizon.Look.Sky : Horizon.Look.Haze;
            _edgeFade = 1000.0 * Value(Settings.EdgeFade, Settings.Defaults.EdgeFade);
            _horizonSoftness = Value(Settings.HorizonBlend, Settings.Defaults.HorizonBlend);

            _takeAir = Scope.Air && (Settings.TakeAir == null || Settings.TakeAir.value);
            _airHaze = Value(Settings.AirHaze, Settings.Defaults.AirHaze);
            _airStartRow = 1000.0 * Value(Settings.AirStart, Settings.Defaults.AirStart);
            // Only its warm half since the sky's look went (2026-11-14): above 0 is the sky's own colour.
            _hazeColour = Math.Min(0.0, Value(Settings.HazeColour, Settings.Defaults.HazeColour));

            _takePicture = Scope.Picture && (Settings.TakePicture == null || Settings.TakePicture.value);
            _keepLut = Settings.KeepGameLut != null && Settings.KeepGameLut.value;

            bool renderIt = OtherMods.RenderItOn;
            _ownLight = Independence.Owned(Chosen(Settings.RenderItLight), renderIt);
            _ownShadows = Independence.Owned(Chosen(Settings.RenderItShadows), renderIt);
            // Under the Cubemap sky the fog rows stay Light and Shade's, the classic fog off as the game has it (since 2026-12-13: the
            // cube is drawn on the sky by SkyOverlay.HoldCubemap).
            _ownFog = Independence.Owned(Chosen(Settings.RenderItFog), renderIt);
            _ownTextures = Independence.Owned(Chosen(Settings.RenderItTextures), renderIt);
            _ownAa = Independence.Owned(Chosen(Settings.RenderItAntialiasing), renderIt);
            _ownEffects = Independence.Owned(Chosen(Settings.RenderItEffects), renderIt);
            string own = OwnGroups();
            if (own != _loggedOwn)
            {
                _loggedOwn = own;
                Log.Msg("light: " + own);
            }

            _followShadows = Settings.SunShadows == null || Settings.SunShadows.value;
            _fitCascades = Settings.ShadowFit == null || Settings.ShadowFit.value;
            _nightAir = Value(Settings.NightAir, Settings.Defaults.NightAir);
            _takePasses = Settings.SunPass == null || Settings.SunPass.value;
            _contactShadows = Settings.ContactShadows == null || Settings.ContactShadows.value;
            _contactLength = Value(Settings.ContactShadowLength, Settings.Defaults.ContactShadowLength);
            _softShadows = Value(Settings.SoftShadows, Settings.Defaults.SoftShadows);
            _cascadeTransition = Settings.CascadeTransition != null ? Settings.CascadeTransition.value : Settings.Defaults.CascadeTransition;
            _softSunCloud = Value(Settings.SoftSunCloud, Settings.Defaults.SoftSunCloud);
            _sunCreases = Value(Settings.SunCreases, Settings.Defaults.SunCreases);
            _bentNormals = Value(Settings.BentNormals, Settings.Defaults.BentNormals);
            _leafGlow = Value(Settings.LeafGlow, Settings.Defaults.LeafGlow);
            _glints = Value(Settings.Glints, Settings.Defaults.Glints);
            _glintRoughness = Value(Settings.GlintRoughness, Settings.Defaults.GlintRoughness);
            _glintSpread = Value(Settings.GlintSpread, Settings.Defaults.GlintSpread);
            _glintBack = Math.Max(0.0, Value(Settings.GlintBack, Settings.Defaults.GlintBack));
            _lowSunShadows = Value(Settings.LowSunShadows, Settings.Defaults.LowSunShadows);

            if (_table == null || Math.Abs(_table.VisibilityKm - _params.VisibilityKm) > 1e-3 ||
                Math.Abs(_table.Albedo - _params.GroundAlbedo) > 1e-4)
            {
                float started = Time.realtimeSinceStartup;
                _table = DaylightTable.Build(_params.VisibilityKm, _params.GroundAlbedo);
                if (Log.Detailed)
                {
                    Log.Detail("light: daylight table for " + _params.VisibilityKm.ToString("F0") + " km, ground " +
                               (_params.GroundAlbedo * 100).ToString("F0") + "% built in " +
                               ((Time.realtimeSinceStartup - started) * 1000f).ToString("F1") + " ms");
                }
            }

            // A new 5 s line starts with every settings change, so each line is one setting's.
            _applied = 0;
            _nextDetail = Time.realtimeSinceStartup + 5f;
        }

        /// <summary>
        /// The game's EDGE FOG off while our horizon fades the map's edge (the author, 2026-10-03: "a
        /// shield on the map which is square"): FogProperties.Update puts m_edgeFog into _FogParams0.x
        /// every frame, and the fog effect (Hidden/DayNight/Fog) ramps its last ~1 km (from 4800 m + the
        /// edge distance to 8640) toward ITS fog colour, not the real sky -- ours fades the same edge into
        /// the sky below the horizon instead. Written over the global here, after every Update (the game's,
        /// Render It!'s, which also writes m_edgeFog), never into the field: the next frame's
        /// FogProperties.Update gives it back by itself.
        /// </summary>
        /// <summary>
        /// One atmosphere's tables: asked for the air and ground the settings give (a new Atmosphere
        /// only when one of them moved), a budget of the build drawn each frame (AtmosphereTables).
        /// Built while the switch is on, whatever the light's state (the tables outlive an info view).
        /// </summary>
        private void TickAtmosphere()
        {
            // Not with Light and Shade off (the master switch): no work of its own on the GPU.
            if (_atmosphere == null || _failed || !_oneAtmosphere || (Settings.LightEnabled != null && !Settings.LightEnabled.value))
                return;

            try
            {
                if (_params.VisibilityKm != _atmosphereVisibility || RealSky.SkyHaze != _atmosphereHaze || _params.GroundAlbedo != _atmosphereGround)
                {
                    _atmosphereVisibility = _params.VisibilityKm;
                    _atmosphereHaze = RealSky.SkyHaze;
                    _atmosphereGround = _params.GroundAlbedo;
                    _atmosphere.Want(Atmosphere.Build(_atmosphereVisibility, _atmosphereHaze, _atmosphereGround));
                }

                _atmosphere.Tick();
            }
            catch (Exception e)
            {
                Log.Error("atmosphere: failed; the sky stays Hosek-Wilkie's for this city -- " + e);
                _atmosphere.Destroy();
                _atmosphere = null;
            }
        }

        /// <summary>
        /// The city as a height field (step 11d) while any of its three uses is: the sky it hides
        /// under the shade by pixel, the shadows past the shadow distance under Light and Shade's passes,
        /// the light shafts in the air -- whose share of the air's light is the sun's: the real sun
        /// against it and the sky's light from all round (twice the level's).
        /// </summary>
        private void UpdateCity(DayNightProperties game, LightFrame f)
        {
            bool sky = _citySky && _wantIndirect;
            Light gameSun = game.sunLightSource;
            bool shadows = _cityShadows && _wantPasses && gameSun != null && gameSun.shadows != LightShadows.None;
            double sun = f.RealSun, round = 2.0 * f.ClearSkyLight;
            _cityShafts = _shafts && _wantAir && sun > 1e-6 ? _shaftStrength * sun / (sun + round) : 0.0;
            _cityPublish = sky || shadows || _cityShafts > 0.0;
            // The Cinematic look's glow dome reads the city's lit floor area from it (kept up by day too: ready at dusk).
            _wantCity = _city != null && (_cityPublish || (_skyStyle > 0.0 && _nightBase != null));
            _cityWantSky = sky;
            _cityWantShadows = shadows;
            _citySunDir = game.sunDir;
            _citySunUp = Drawn(gameSun) && game.sunDir.y > 0f;
            _cityStrength = gameSun != null ? gameSun.shadowStrength : 1f;
        }

        private void TickCity()
        {
            if (_city == null || _failed)
                return;
            try
            {
                if (_wantCity)
                {
                    Shader.SetGlobalFloat(IdFrame, LightPasses.Frame(_taa != null && _taa.Attached));
                    _city.Tick(_citySunDir, _citySunUp, _cityWantSky, _cityShafts, _cityWantShadows, _cityStrength, _cityPublish);
                }
                else
                {
                    _city.Release();
                }
            }
            catch (Exception e)
            {
                Log.Error("city: the height field failed; off for this city -- " + e);
                _city.Destroy();
                _city = null;
            }
        }

        private void LateUpdate()
        {
            if (_camera != null && !_failed)
                _camera.KeepOn();
            if (_passes != null && _passes.Held)
                _passes.Tick(_taa != null && _taa.Attached);
            if (_lens != null && _lens.Attached)
                _lens.Frame(Time.deltaTime);
            TickAtmosphere();
            TickCity();

            // After every Update (Lumina writes from its own every frame): the fog rows again, and
            // Lumina's tonemapper and cubemap.
            if (!_failed && _state == "on")
            {
                try
                {
                    _gameFog.HoldAgain();
                    if (OtherMods.LuminaOn)
                        _lumina.HoldLate(_mainCamera != null ? _mainCamera : GameCamera.Get(), !_cubemapSky);
                    else
                        _lumina.GiveBackLate();
                }
                catch (Exception e)
                {
                    _failed = true;
                    SetState("FAILED");
                    Log.Error("light: holding Lumina's options threw; RealLight stands aside for the rest of this city", e);
                    GiveBackAll();
                    return;
                }
            }
            else
            {
                _lumina.GiveBackLate();
            }

            bool hold = _wantBelow && !_failed && _horizon != null && _horizon.Attached;
            if (hold != _edgeFogHeld)
            {
                _edgeFogHeld = hold;
                Log.Msg(hold ? "fog: the game's edge fog held off while Light and Shade fades the map's edge"
                             : "fog: the game's edge fog is its own again");
            }

            if (!hold)
                return;

            try
            {
                Vector4 fog = Shader.GetGlobalVector(IdFogParams0);
                if (fog.x != 0f)
                {
                    fog.x = 0f;
                    Shader.SetGlobalVector(IdFogParams0, fog);
                }
            }
            catch (Exception e)
            {
                _failed = true;
                Log.Error("light: holding the game's edge fog off threw; RealLight stands aside for the rest of this city", e);
            }
        }

        private void Update()
        {
            float now = Time.realtimeSinceStartup;

            if (now >= _nextStatus)
            {
                _nextStatus = now + 0.25f;
                Status = StatusText();

                // The real sky's and the air's command buffers go on the main camera while they are
                // wanted (by day, the light on, their switches on) and come off otherwise; the
                // picture takes the main camera's tonemapper likewise.
                Camera main = GameCamera.Get();
                _mainCamera = main;

                // Before anything below is held: the off check reads the game as it is first.
                if (_refreshGame == null)
                    _refreshGame = FindObjectOfType<DayNightProperties>();
                if (_refreshGame != null)
                    _offCheck.Tick(MasterOn(), _refreshGame);

                if (_overlay != null)
                {
                    if (_wantOverlay && !_failed)
                        _overlay.Attach(main);
                    else if (_wantDisc && !_failed && _skyLut != null && _skyLut.CoversOn(main))
                        _overlay.AttachDiscOnly(main);
                    else
                    {
                        _overlay.Detach();
                        _overlay.DetachDiscOnly();
                    }

                    // The Cubemap sky: the cube on the sky alone, day and night, while the light is on (the classic fog off: 2026-12-13).
                    bool cubeSky = _cubemapSky && !_failed && _state == "on" && (Settings.LightEnabled == null || Settings.LightEnabled.value);
                    _overlay.HoldCubemap(cubeSky ? main : null, Singleton<RenderManager>.exists && Singleton<RenderManager>.instance.m_properties != null
                        ? Singleton<RenderManager>.instance.m_properties.m_fogHeight : 5000f);
                }

                // The Cinematic look's navy night base right after the real sky at the same event (it keeps itself after it, the
                // order the share assumes), before the moon (attached next: it keeps itself last there).
                if (_nightBase != null)
                {
                    if (_wantNightBase && (Settings.LightEnabled == null || Settings.LightEnabled.value) && _state == "on" && !_failed)
                        _nightBase.Attach(main);
                    else
                        _nightBase.Detach();
                }

                // The stars after the real sky (each tick: they keep themselves after it), before the moon (attached next: it keeps
                // itself last there, its alpha hiding the stars behind it).
                if (_stars != null)
                {
                    if (_wantStars && (Settings.LightEnabled == null || Settings.LightEnabled.value) && _state == "on" && !_failed)
                        _stars.Attach(main);
                    else
                        _stars.Detach();
                }

                // The moon after the real sky (each tick: it keeps itself last where the sky draws).
                if (_moon != null)
                {
                    if (_wantMoon && _state == "on" && !_failed)
                        _moon.Attach(main);
                    else
                        _moon.Detach();
                }

                // Light and Shade's own in Render It!'s place that is not the light (step 10): in an info
                // view or the Snapshot tool too, off with Light and Shade. Render It!'s effects stood down
                // first (its grading would make the picture stand aside); the textures once a city;
                // the anti-aliasing after the air, before the tone (each keeps its place).
                bool lightOn = (Settings.LightEnabled == null || Settings.LightEnabled.value) && !_failed;
                _stack.Hold(main, _ownAa && lightOn, _ownEffects && lightOn);
                LogClassicFog(main);

                // The Post-FX tab's two rows (2026-12-09): read on every tick, applied again when they move (at most twice a second).
                if (_ownTextures && lightOn)
                    _textures.Hold(Settings.TextureAniso != null ? Settings.TextureAniso.value : Settings.Defaults.TextureAniso,
                                   Settings.TextureMipBias != null ? Settings.TextureMipBias.value : Settings.Defaults.TextureMipBias);
                else
                    _textures.GiveBack();

                if (_air != null)
                {
                    if (_wantAir && !_failed)
                        _air.Attach(main);
                    else
                        _air.Detach();
                }

                if (_taa != null)
                {
                    // The Quick settings' anti-aliasing: ours (the game's SMAA held off by it), the game's own, or none (the
                    // SMAA held off with ours detached). One holder of the SMAA at a time: the other lets go first.
                    if (_ownAa && lightOn && Settings.AaIsTemporal(_aaMode))
                    {
                        _taa.GiveBackGame();
                        _taa.Sharpen(_sharpen, _sharpenStrength);
                        _taa.Motion(_aaMotion);
                        _taa.Smaa(_aaMode == Settings.AaSmaaTemporal || _aaMode == Settings.AaFsr);
                        _taa.UseFsr(_aaMode == Settings.AaFsr);
                        _taa.TuneFsr(_fsrStrength, _fsrMotion, _fsrTrails);
                        _taa.Filters(_taaFilters);
                        _taa.Attach(main);
                    }
                    else
                    {
                        _taa.Detach();
                        if (_ownAa && lightOn && _aaMode == Settings.AaOff)
                            _taa.HoldGameOnly(main);
                        else
                            _taa.GiveBackGame();
                    }
                }

                // The camera work (2026-11-06): the lens's image pass after the anti-aliasing, before the tone
                // (LensHost keeps it there), and the passes before the image effects (exposure, depth of field,
                // motion blur) before the glare's buffer, which keeps itself last there. Light and Shade's while its
                // effects are on: off with the light, in an info view, in the Snapshot tool, after a failure.
                bool cameraOn = _ownEffects && lightOn && _state == "on" && !_failed;
                if (_lensHost != null)
                {
                    if (cameraOn)
                        _lensHost.Attach(main, _lensShape);
                    else
                        _lensHost.Detach();
                }

                if (_lens != null)
                {
                    if (cameraOn)
                        _lens.Attach(main, _lensSetup);
                    else
                        _lens.Detach();
                }

                // The glare: Light and Shade's while its effects are (Render It!'s bloom is the other). Its stars and
                // dirt shape the glare: with no glare they have nothing to shape.
                if (_glare != null)
                {
                    if (_glareOn && _ownEffects && lightOn && _state == "on" && !_failed && _glareStrength > 0.0)
                        _glare.Attach(main, (float)_glareStrength, (float)_starsShare, _blades, (float)_dirtShare);
                    else
                        _glare.Detach();
                }

                // The street lamps' shadows by the depth's blocks: while our lamps cast any and any may be on
                // (full daylight has them off; a lamp that burns by day walks by steps).
                if (_lampDepth != null)
                    _lampDepth.Hold(main, lightOn && _state == "on" && !_failed && _lamps != null && _lamps.Any && _lampShadows &&
                                          _streetLampShadows > 0.0 &&
                                          Singleton<RenderManager>.exists && Singleton<RenderManager>.instance.lightSystem.DayLightIntensity < 1f);

                // The sun's own glare with the real sky's sun (its disc drawn, the sun up), Light and Shade's light on.
                if (_sunGlare != null)
                {
                    if (_wantSunGlare && _wantOverlay && lightOn && _state == "on" && !_failed)
                        _sunGlare.Attach(main);
                    else
                        _sunGlare.Detach();
                }

                if (_horizon != null)
                {
                    if (_wantBelow && !_failed)
                        _horizon.Attach(main);
                    else
                        _horizon.Detach();
                }

                // The Cinematic look's night sky: after the horizon at the same event (it keeps itself last there).
                if (_nightSky != null)
                {
                    if (_wantNightSky && lightOn && _state == "on" && !_failed)
                        _nightSky.Attach(main);
                    else
                        _nightSky.Detach();
                }
                if (_camera != null)
                {
                    if (_wantPicture && !_failed)
                        _camera.Hold(main, _keepLut);
                    else
                        _camera.GiveBack();
                }

                if (_skyLut != null)
                {
                    if (_wantSkyLut && !_failed)
                    {
                        _skyLut.Clouds = _clouds;
                        _skyLut.Hold(main, _wantOverlay || _wantDisc);
                    }
                    else
                        _skyLut.GiveBack();
                }

                if (_passes != null)
                {
                    if (_wantPasses && !_failed)
                    {
                        _passes.Hold();
                        _passes.Contact(_contactShadows ? (float)(LightPasses.ContactReach * _contactLength) : 0f);
                        _passes.Soft((float)_softShadows);
                        // The anti-aliasing is attached (or not) above, this same tick.
                        _passes.Transition(_cascadeTransition, _taa != null && _taa.Attached);
                        _passes.Leaves((float)_leafGlow);
                    }
                    else
                        _passes.GiveBack();
                }

                if (_indirect != null)
                {
                    if (_wantIndirect && !_failed)
                    {
                        _indirect.BounceColour(_bounceColour);
                        _indirect.HalfSize(_pixelHalf);
                        _indirect.Light(_pixelLight);
                        // The faster gather (off by default): the noise moves only while Light and Shade's TAA averages it.
                        _indirect.Fast(_pixelFast, _taa != null && _taa.Attached);
                        _indirect.Attach(main);
                        // The bent normals (step 12): the switch goes to 0 whenever the shade is not drawn, so the
                        // materials' specular occlusion falls back to Lagarde's. Variant 1 (the step times the
                        // open share) is the one the Unreal bench kept: views 0.157 -> 0.140. Variant 0 (the
                        // step alone) scored 0.250 and was cut, yet this call passed it until 2026-11-12.
                        IndirectLight.BentNormals(_indirect.Attached ? _bentNormals : 0.0, 1);
                    }
                    else
                    {
                        IndirectLight.BentNormals(0.0, 0);
                        _indirect.Detach();
                    }
                }

                if (_tone != null)
                {
                    if (_wantTone && !_failed)
                        _tone.Attach(main);
                    else
                        _tone.Detach();
                }

                if (_reflection != null)
                {
                    if (_wantReflection && !_failed)
                        _reflection.Attach(main);
                    else
                        _reflection.Detach();
                }

                if (_materials != null)
                {
                    if (_wantMaterials && !_failed)
                        _materials.Attach(main, _materialSun);
                    else
                        _materials.Detach();
                }

                // After the materials and the bounce's history are in their places (it goes behind them); it needs the light
                // buffer's copy the shade by pixel keeps.
                if (_sunlit != null)
                {
                    // Ten seconds on at strength 0 (which changes no pixel): a cloud cover to and fro over the limit must not take it off
                    // and put it on again, with every buffer moved and a line in the log, each time.
                    if (_sunlitNow > 0.0)
                        _sunlitUntil = Time.realtimeSinceStartup + 10f;
                    bool holds = _sunlitNow > 0.0 || (_sunlit.Attached && Time.realtimeSinceStartup < _sunlitUntil);
                    if (holds && _indirect != null && _indirect.Attached && !_failed)
                        _sunlit.Attach(main);
                    else
                        _sunlit.Detach();
                }

                UpdatePortedMaterials();

                // The back-scatter lobe's one global (2026-12-03): read by the lighting pass's glints and by both of the
                // layer's passes, each under its own strength row, so its owner is here and not either of them (the passes
                // set theirs only while held, the layer only past its early return): the row's share while Light and Shade
                // draws either, else 0.
                bool backDrawn = !_failed && ((_passes != null && _passes.Held) || (_materials != null && _materials.Attached));
                SetGlintBack(backDrawn ? _glintBack : 0.0);

                // The master switch turned off, everything given back above (the inputs in the
                // prefix): Render It!'s active profile applied again, whole, so its look is all its own.
                bool master = Settings.LightEnabled == null || Settings.LightEnabled.value;
                if (_masterWas.HasValue && _masterWas.Value && !master)
                {
                    string renderIt = OtherMods.ReapplyRenderIt();
                    Log.Msg("light: Light and Shade switched off -- nothing of it drawn or held" + (renderIt != null ? "; " + renderIt : ""));
                }
                _masterWas = master;

                // The sun's disc after the clouds while their coverage is read, else in the sky.
                if (_overlay != null && _overlay.Attached)
                    _overlay.DiscOverCover(_skyLut != null && _skyLut.CoversOn(main));

                // Once a city, whatever the logging level: the first frame with the picture taken,
                // in numbers (the author's game is read from the log).
                if (!_loggedPictureFrame && _frame != null && _camera != null && _camera.Taken && _state == "on")
                {
                    _loggedPictureFrame = true;
                    Log.Msg("light: first frame with Light and Shade's picture -- sun " + _frame.SunElevation.ToString("F1") + " deg | " +
                            PictureLine(_frame) + " | " + AirLine() + " | " + RealSkyLine(_frame));
                }
            }

            if (now < _nextDetail)
                return;

            if (Log.Detailed)
            {
                if (_state == "on" && _frame != null)
                {
                    Log.Detail("light: " + Describe(_frame) + " | " + _applied + " frames in 5 s");
                    if (_overlay != null && _overlay.Attached)
                        Log.Detail(_sunCheck.Measure(this, _mainCamera, _sunDirNow, _skyLut != null ? _skyLut.Cover : null, _overlay.Disc) +
                                   " | Volumetric Weather's clouds on the sun's line faded see-through " + (_cloudFadedAtSun * 100.0).ToString("F0") +
                                   "% (the sun's cover x" + (1.0 / Math.Max(1.0 - _cloudFadedAtSun, CloudFade.LeastKept)).ToString("F2") + ")");
                }
                else
                    Log.Detail("light: " + (_state ?? "not started") + " -- " + _applied + " frames written in 5 s");
            }

            // The placed spotlights round the camera's focus (SpotSurvey), when that list changes (Detailed).
            CameraController spotCamera = ToolsModifierControl.cameraController;
            if (Log.Detailed && spotCamera != null)
            {
                string spots = SpotSurvey.Line(spotCamera.m_currentPosition, _lampShadows, _streetLampShadows);
                if (spots != null)
                    Log.Detail(spots);
            }

            _applied = 0;
            _nextDetail = now + 5f;
        }

        private string StatusText()
        {
            if (_failed)
                return Localization.Get("Status.Failed");
            if (!Patcher.IsPatched)
                return Localization.Get("Status.NoHarmony");

            switch (_state)
            {
                case null:
                    return Localization.Get("Status.Waiting");
                case "off":
                    return Localization.Get("Status.Off");
                case "info view":
                    return Localization.Get("Status.InfoView");
                case "Snapshot tool":
                    return Localization.Get("Status.Snapshot");
            }

            if (_frame == null)
                return Localization.Get("Status.Waiting");

            if (_frame.SunElevation <= 0.0)
                return Localization.Get("Status.Night", _frame.SunElevation.ToString("F0"));

            return Localization.Get("Status.Day", _frame.SunElevation.ToString("F0"),
                _frame.WallContrast.ToString("F1"), GameWallContrast(_frame.SunElevation).ToString("F0"));
        }

        /// <summary>What the game's own light made of the same comparison: a sunlit wall against one in shade.</summary>
        private double GameWallContrast(double elevation)
        {
            double shade = _gameSide.Luminance;
            if (shade <= 1e-6)
                return 0.0;

            double cosH = Math.Cos(elevation * Math.PI / 180.0);
            return (_gameSun.Luminance * Math.Max(0.0, cosH) + shade) / shade;
        }

        private string MoonLine()
        {
            if (_moon == null || !_wantMoon)
                return "moon: the game's";
            return "moon: Light and Shade's " + (_moon.Attached ? "drawn" : "not drawn") + ", " + _moon.Elevation.ToString("F1") + " deg up, " +
                   _moon.Elongation.ToString("F0") + " deg from the sun (" + (Moon.Illuminated(_moon.Elongation) * 100.0).ToString("F0") + "% lit), x" +
                   _moonBrightness.ToString("F2") + " bright (full highlands " + _moon.Radiance.ToString("F2") + " = " +
                   (Moon.Shown * 100.0).ToString("F0") + "% shown), x" + _moonSize.ToString("F2") + " size";
        }

        /// <summary>One line: ours, and in brackets the game's own for the same thing.</summary>
        private string Describe(LightFrame f)
        {
            return "sun " + f.SunElevation.ToString("F1") + " deg" +
                   (f.SunElevation > 0 ? " (" + DaylightTable.SunTemperature(f.SunElevation, f.Visibility).ToString("F0") + " K)" : "") +
                   (_takeSun
                       ? " | sun " + f.Sun + " lum " + f.Sun.Luminance.ToString("F2") + " (game " + _gameSun.Luminance.ToString("F2") + ")" +
                         " moon lum " + f.Moon.Luminance.ToString("F3")
                       : " | sun the game's, lum " + _gameSun.Luminance.ToString("F2") + " (real " + f.RealSun.ToString("F2") +
                         "): the shade and the skies x" + f.SunScale.ToString("F2") + " | " + SunCurveLine()) +
                   " | shade up/side/down lum " + f.Up.Luminance.ToString("F3") + "/" + f.Side.Luminance.ToString("F3") + "/" +
                   f.Down.Luminance.ToString("F3") + " (game " + _gameUp.Luminance.ToString("F3") + "/" + _gameSide.Luminance.ToString("F3") +
                   "/" + _gameDown.Luminance.ToString("F3") + ")" +
                   " | trilight " + Hex(f.AmbientSky) + " " + Hex(f.AmbientEquator) + " " + Hex(f.AmbientGround) +
                   " | sunlit:shaded wall " + f.WallContrast.ToString("F1") + ":1 (game " + GameWallContrast(f.SunElevation).ToString("F1") + ":1)" +
                   " | shade blue/red up " + Ratio(f.Up) + " side " + Ratio(f.Side) + " (game " + Ratio(_gameUp) + " / " + Ratio(_gameSide) + ")" +
                   " | dusk light lum " + f.DuskLight.Luminance.ToString("F3") + " " + Hex(f.DuskLight) + " (" + (Math.Max(0.0, _params.DuskLight) * 100).ToString("F0") + "%)" +
                   " | city glow " + (_params.CityGlow > 0.0
                       ? "lum " + f.CityGlow.Luminance.ToString("F3") + " " + Hex(f.CityGlow) + " (built up " + (_params.CityShare * 100).ToString("F0") +
                         "%: floor-area ratio " + _cityFloorRatio.ToString("F2") + " of " + _cityCounted + " buildings within " + (3 * CityLights.Radius).ToString("F0") +
                         " m of the focus; x" + (Math.Max(0.0, _params.CityGlow) * 100).ToString("F0") + "%)"
                       : "off") +
                   " | " + (_lamps != null ? _lamps.Line(_lampFade, _lampColour, _lampBrightness, _spotEdge, _lampShadows, _spotSpill, _streetLampShadows, _headlightShadows, _lightStyle) : "lamps: no shader") +
                   " | " + (_halos != null ? _halos.Line() : "halos: no shader") +
                   " | clouds " + (f.CloudCover * 100).ToString("F0") + "% (" + _clouds.Source + (_params.CloudLight ? "" : ", not used") + ";" +
                   " overcast " + (f.OvercastShare * 100).ToString("F0") + "% of the sky light, shade fill " +
                   (f.FillUnderCloud * 100).ToString("F0") + "% under it" + _clouds.HazeLine() + ")" +
                   " buildings h/w " + _params.Canyon.ToString("F2") +
                   " | game sky: sunset " + f.SunsetTime.ToString("F2") + " (game " + _gameSkyMultiplier.x.ToString("F2") + ") brightness " +
                   f.SkyBrightness.ToString("F2") + " (game " + _gameSkyMultiplier.y.ToString("F2") + ") betaM " + f.SkyBetaM.R.ToString("F5") +
                   " | " + RealSkyLine(f) +
                   " | " + AirLine() +
                   " | " + BelowLine() +
                   " | " + MoonLine() +
                   " | " + StarLine() +
                   " | " + NightSkyLine() +
                   " | " + SkyStyleLine() +
                   " | " + PictureLine(f) +
                   " | " + SunShadowLine(f) +
                   " | " + PassesLine() +
                   " | " + ProbeLine() +
                   " | " + IndirectLine() +
                   " | " + ToneLine() +
                   " | " + ReflectionLine() +
                   " | " + MaterialLine() +
                   " | " + SunlitLine() +
                   " | switches sun " + Switch(Scope.Sun, Settings.TakeSun) + ", shade " + Switch(_takeFill) + ", sky " + Switch(_takeSky) +
                   ", air " + Switch(Scope.Air, Settings.TakeAir) + ", tone " + (_toneOn ? "on" : "off") +
                   ", picture " + Switch(Scope.Picture, Settings.TakePicture) +
                   " | " + OwnLine();
        }

        private static bool Chosen(BoolSetting setting)
        {
            return setting != null && setting.value;
        }

        /// <summary>Whose each group Render It! also sets is (Independence), in words.</summary>
        private string OwnGroups()
        {
            var ours = new System.Collections.Generic.List<string>();
            var theirs = new System.Collections.Generic.List<string>();
            (_ownLight ? ours : theirs).Add("light");
            (_ownShadows ? ours : theirs).Add("shadows");
            (_ownFog ? ours : theirs).Add("fog");
            (_ownTextures ? ours : theirs).Add("textures");
            (_ownAa ? ours : theirs).Add("anti-aliasing");
            (_ownEffects ? ours : theirs).Add("effects");
            return "Light and Shade's own in Render It!'s place (" + (OtherMods.RenderItOn ? "Render It! on" : "no Render It!") + "): " +
                   (ours.Count > 0 ? string.Join(", ", ours.ToArray()) : "nothing") +
                   (theirs.Count > 0 ? "; Render It!'s chosen for " + string.Join(", ", theirs.ToArray()) : "");
        }

        /// <summary>What Light and Shade holds of the groups Render It! also sets now.</summary>
        private string OwnLine()
        {
            return OwnGroups() + " | now: light " + (_inputs.Held ? "held (found " + _inputs.Theirs + ")" : "not held") +
                   ", shadows " + (_shadows.Taken ? "held" : "not held") +
                   ", fog " + (_gameFog.OwnRows ? "held" : "not held") +
                   ", textures " + (_textures.Held ? _textures.Count + " held" : "not held") +
                   ", anti-aliasing " + (_taa == null ? "no shader" : _taa.Attached ? "Light and Shade's on " + _taa.Where + ", " + _taa.SmaaLine + ", " + _taa.SharpenLine : _aaMode == Settings.AaOff ? "none (Quick settings)" : _aaMode == Settings.AaGame ? "the game's (Quick settings)" : "not Light and Shade's") +
                   ", camera work " + (_lens != null && _lens.Attached ? _lens.Line : "none") +
                   (_lensHost != null && _lensHost.Attached ? ", lens " + _lensShape.Describe() : "") +
                   (_starsShare > 0.0 || _dirtShare > 0.0 ? ", glare stars " + (_starsShare * 100.0).ToString("F0") + "% (" + _blades + " blades), dirt " + (_dirtShare * 100.0).ToString("F0") + "%" : "") +
                   ", Render It!'s stack " + (_stack.Held ? "stood down where ours draw" : "as it is");
        }

        /// <summary>
        /// The shade as an ambient probe by direction (AmbientProbe) in the trilight's place: Custom
        /// mode, the probe written every frame (the game sets the mode only in DayNightProperties.
        /// OnEnable, IL 10-24); the mode it stood in for given back.
        /// </summary>
        private void HoldProbe(LightFrame f, Vector3 sunDir)
        {
            if (!_probeHeld)
            {
                _modeBefore = RenderSettings.ambientMode;
                _probeHeld = true;
                Log.Msg("shade: by direction, an ambient probe in place of the trilight (was " + _modeBefore + ")");
            }

            _probe = AmbientProbe.Coefficients(f, sunDir.x, sunDir.z, 1.0);
            _probeSunX = sunDir.x;
            _probeSunZ = sunDir.z;
            var sh = new SphericalHarmonicsL2();
            for (int ch = 0; ch < 3; ch++)
            for (int i = 0; i < 9; i++)
                sh[ch, i] = (float)_probe[ch * 9 + i];
            RenderSettings.ambientMode = AmbientMode.Custom;
            RenderSettings.ambientProbe = sh;
        }

        /// <summary>
        /// The shade by pixel's light for this frame (IndirectLight.SetGlobals): the probe the
        /// surfaces get (the held one, or the trilight's own), and the open land's -- the same light
        /// with no buildings round a street, which the screen's own buildings then hide.
        /// </summary>
        private void UpdateIndirect(LightFrame f, DayNightProperties game, double skyGamma)
        {
            Vector3 sunDir = game.sunDir;
            double direction = _probeHeld ? 1.0 : 0.0;
            double[] given = _probeHeld && _probe != null ? _probe : AmbientProbe.Coefficients(f, sunDir.x, sunDir.z, 0.0);

            double canyon = _params.Canyon;
            LightFrame open;
            _params.Canyon = 0.0;
            try
            {
                open = LightFrame.Compute(ShadeTable(), _params, sunDir.y, _gameBetaM, skyGamma);
            }
            finally
            {
                _params.Canyon = canyon;
            }

            Rgb toward;
            AmbientProbe.OpenRadiance(open, direction, out _openSky, out toward, out _openGround);
            _indirect.SetGlobals(given, AmbientProbe.Coefficients(open, sunDir.x, sunDir.z, direction), _openSky, open.OvercastShare, toward, _openGround,
                                 sunDir.x, sunDir.z, LightFrame.WallColour * LightFrame.WallAlbedo, _params.GroundAlbedo, _pixelStrength);

            // The sun as it lands in the light buffer, for the faces the screen cannot show (a row's
            // sunlit face seen from behind): only with Light and Shade's lighting pass (the aureole is its).
            Light sunLight = game.sunLightSource;
            Color lit = Drawn(sunLight) ? (_linearIntensity ? sunLight.color.linear * sunLight.intensity : (sunLight.color * sunLight.intensity).linear) : Color.black;
            _indirect.SetSun(new Rgb(lit.r, lit.g, lit.b), Drawn(sunLight) ? 1f - sunLight.shadowStrength : 1f, sunDir, _passes != null && _passes.Held);
        }

        private static bool Drawn(Light light)
        {
            return light != null && light.enabled && light.intensity > 0f;
        }

        /// <summary>The shade by pixel as it stands: where, how much, the open land's sky and ground it starts from.</summary>
        private string IndirectLine()
        {
            if (_indirect == null)
                return "shade by pixel: no shader";
            if (!_indirect.Attached)
                return "shade by pixel: " + (!_shadeByPixel ? "switch off" : _wantIndirect ? "not attached yet" : "not wanted (no light drawn or the shade is the game's)");
            return "shade by pixel: on " + _indirect.Where + " at " + (_pixelStrength * 100).ToString("F0") + "%, the open land's sky / ground lum " +
                   _openSky.Luminance.ToString("F3") + " / " + _openGround.Luminance.ToString("F3") +
                   "; the bounce " + (_bounceColour ? "in the surfaces' own colour (the last frame's picture)" : "guessed (one albedo for walls, one for the ground)") +
                   "; bent normals " + (_bentNormals * 100).ToString("F0") + "%; " + _indirect.FastLine;
        }

        /// <summary>
        /// The tone by the sun for this frame: its table rebuilt when the sun has moved a fiftieth
        /// of a degree (or a setting changed), wanted while it changes anything -- by night it does
        /// not, and the pass comes off. The definition rides the same pass by day (faded out with the
        /// real sky through the twilight), the tone switched on or not. The dusk and night tone (row
        /// DuskTone, the tone switched on) rides it too, on all but the sky: at 0 it has no table at
        /// all, and the pass stays off at night as before.
        /// </summary>
        private void UpdateTone(double elevation)
        {
            _definitionNow = _definition * DayWeight(elevation);
            // The dusk tone as drawn: the row's, raised by the blue hour by the sun's height (the table below is rebuilt as the sun moves).
            double duskTone = BlueHour.DuskTone(_duskToneRow, _blueHour, _blueHour > 0.0 ? BlueHour.Weight(elevation) : 0.0);
            if (Math.Abs(duskTone - _duskTone) > 1e-6)
            {
                _duskTone = duskTone;
                _toneElevation = double.NaN;
            }
            // The day tone (Cinematic's) by the sun's height and the cloud cover: over at 8 degrees, where the dusk tone has not begun (6).
            double dayTone = _toneOn ? Tone.DayStrength(_dayToneRow, elevation, _params.CloudCover) : 0.0;
            if (Math.Abs(dayTone - _dayTone) > 0.002 || dayTone > 0.0 != _dayTone > 0.0)
            {
                _dayTone = dayTone;
                _toneElevation = double.NaN;
            }
            bool graded = !Grade.IsNeutral(_gradeContrast, _gradeGamma, _gradeSaturation, _gradeWarmth);
            if (_tone != null)
                _tone.SetGrade(_gradeContrast, _gradeGamma, _gradeSaturation, _gradeWarmth);
            if (_tone == null || (!_toneOn && _definitionNow <= 0.0 && !graded))
            {
                _wantTone = false;
                return;
            }

            if (_toneTable == null || double.IsNaN(_toneElevation) || Math.Abs(elevation - _toneElevation) > 0.02)
            {
                _toneElevation = elevation;
                _toneTable = _toneOn ? Tone.Table(elevation, _toneStrength, _toneColour) : new float[Tone.Size * 4];
                _tone.SetTable(_toneTable);
                _groundTable = _toneOn && _duskTone > 0.0 ? Tone.GroundTable(elevation, _duskTone) : null;
                if (_groundTable != null && Tone.IsIdentity(_groundTable))
                    _groundTable = null;
                bool byDay = _groundTable == null && _dayTone > 0.0;
                if (byDay)
                    _groundTable = Tone.DayTable(_dayTone);
                _tone.SetGround(_groundTable, byDay);
            }

            _tone.SetDefinition(_definitionNow, _definitionTrees);
            _wantTone = !Tone.IsIdentity(_toneTable) || _definitionNow > 0.0 || _groundTable != null || graded;
        }

        /// <summary>The tone as it stands: its contrasts round code 130 at this height and its grade.</summary>
        private string ToneLine()
        {
            if (_tone == null)
                return "tone: no shader";
            string definition = "; definition " + (_definitionNow * 100).ToString("F0") + "% (set " + (_definition * 100).ToString("F0") + "%, on trees " + (_definitionTrees * 100).ToString("F0") + "%)" +
                                "; Quick settings' grade " + Grade.Line(_gradeContrast, _gradeGamma, _gradeSaturation, _gradeWarmth);
            if (!_toneOn)
                return "tone: switch off" + definition;
            if (double.IsNaN(_toneElevation))
                return "tone: not yet";

            double dark, bright;
            Tone.Contrasts(_toneElevation, _toneStrength, out dark, out bright);
            double grade = _toneColour * Tone.Share(_toneElevation);
            return "tone: " + (_tone.Attached ? "on " + _tone.Where : _wantTone ? "not attached yet" : "none (night)") +
                   " -- dark x" + dark.ToString("F2") + " bright x" + bright.ToString("F2") + " round code 130, grade x" +
                   grade.ToString("F2") + " (strength " + (_toneStrength * 100).ToString("F0") + "%, colour " +
                   (_toneColour * 100).ToString("F0") + "%)" + definition +
                   (_duskTone > 0.0 ? "; dusk and night tone " + (_duskTone * 100).ToString("F0") + "% x" +
                                      Tone.GroundShare(_toneElevation).ToString("F2") + " (not the sky)" : "") +
                   (_dayToneRow > 0.0 ? "; day tone " + (_dayToneRow * 100).ToString("F0") + "%, drawn " + (_dayTone * 100).ToString("F0") + "% (not the sky)" : "");
        }

        /// <summary>The game's ground wetness, 0..1 (its _WeatherParams.w, what its roads and terrain reflect by); 0 with no weather (an editor).</summary>
        private static double GroundWetness()
        {
            return Singleton<WeatherManager>.exists ? Mathf.Clamp01(Singleton<WeatherManager>.instance.m_groundWetness) : 0.0;
        }
        /// <summary>
        /// The reflections of the real sky for this frame (<see cref="Reflection"/>): the shade's sky
        /// and the real sky's weight (as far as its model's uniforms are set this frame: the sky or
        /// the air drawn), the city as the light draws it, the gain; the cube re-drawn when due. With
        /// the sky the game's, the theme's cubemap stays.
        /// </summary>
        private void UpdateReflection(DayNightProperties game, LightFrame f)
        {
            _wantReflection = _reflectionsOn && _takeSky && _reflection != null;

            // Real materials reflect the same cube (whether or not it stands in for the theme's).
            if (_reflection == null || !(_wantReflection || _materialsOn))
                return;

            Rgb sunLight = _takeSun ? f.Sun : _drawnSun;
            Rgb up = _takeFill ? f.SkyUp : _gameUp;
            Rgb side = _takeFill ? f.SkySide : _gameSide;
            _reflectionDay = _wantOverlay || _wantAir ? DayWeight(f.SunElevation) : 0.0;
            _reflectionSun[0] = game.sunDir.x;
            _reflectionSun[1] = game.sunDir.y;
            _reflectionSun[2] = game.sunDir.z;
            _reflectionCity = Reflection.City(sunLight, game.sunDir.y, side);
            // Standing in, at the set brightness (a hundredth at least: the materials divide it back
            // out); for the materials alone, the cube's own.
            // Wet ground (roads and terrain reflect it only then) lies level, in more light than a wall: the gain goes over to its.
            _reflectionWet = GroundWetness();
            Rgb level = Reflection.LevelLight(up, sunLight, game.sunDir.y, _params.CloudShadowsDrawn, f.BeamGain);
            _reflectionGain = Reflection.Gain(side, level, _reflectionWet, _wantReflection ? Math.Max(_reflectionStrength, 0.01) : 1.0);
            ReflectionCube.SetGlobals(up, _reflectionDay, _reflectionCity, _reflectionGain);
            _reflection.Draw();
        }

        /// <summary>
        /// Real materials for this frame (<see cref="Materials"/>): the sun as the lighting pass draws
        /// it and the share of it its shadow strength lets into shadows, the reflection cube with its
        /// gain and the city (UpdateReflection, just before), the roughness and strength; the shade by
        /// pixel's open share read while it is attached. Wanted once the cube has been drawn, and
        /// faded out with the real sky through the twilight (RealSky.Opacity): what it reflects is the
        /// real sky; at night the cube holds the night's light as the shade has it (the night level, a
        /// look -- reflected, +0.25..+0.95 stops on dark ground at grazing, docs\step8), and the night
        /// stays as it was.
        /// </summary>
        private void UpdateNightAir(LightFrame f)
        {
            if (_glare == null || !_glare.Attached)
                return;

            // Night from 2 degrees under the horizon (the street lights on), whole from 10.
            double t = Math.Max(0.0, Math.Min(1.0, (-2.0 - f.SunElevation) / 8.0));
            float fog = 0f, rain = 0f;
            try
            {
                if (Singleton<WeatherManager>.exists)
                {
                    fog = Singleton<WeatherManager>.instance.m_currentFog;
                    rain = Singleton<WeatherManager>.instance.m_currentRain;
                }
            }
            catch (Exception)
            {
                // No weather (an editor): clear.
            }

            // The lamps' haze follows the air's (the game's fog, the Visibility row); Cinematic's dark night sky keeps a quarter
            // of the veil (SkyStyle.VeilTaken).
            double haze = Air.HazeShare(_params.VisibilityKm, fog);
            double veil = 1.0 - SkyStyle.VeilTaken * Math.Max(0.0, Math.Min(1.0, _skyStyle));
            _glare.Night((float)(t * t * (3.0 - 2.0 * t)), fog, (float)haze, rain, (float)_nightAir, (float)veil);
        }

        /// <summary>
        /// The Cinematic look's violet night sky (<see cref="NightSky"/>, a look): its three knots solved back through what a
        /// sky pixel goes through to the screen -- the night air as it now stands, the two curves by the real sky's
        /// weight, the tone's table -- again whenever any of those moved; the gate by the sun's height; the real sky's
        /// weight while its model is drawn under it (the floor is against it). Attached in Update.
        /// </summary>
        private void UpdateNightSky(LightFrame f)
        {
            if (!_wantNightSky || _nightSky == null || _camera == null)
            {
                _nightGate = 0.0;
                return;
            }

            var chain = new NightSky.Chain
            {
                Bypass = _lutBypass,
                Air = _glare != null && _glare.Attached ? _glare.NightAirShare : 0.0,
                Game = _camera.GameTone,
                Tone = _wantTone && _toneTable != null && !Tone.IsIdentity(_toneTable) ? _toneTable : null,
            };

            bool stale = !_nightSolved || _nightSolvedLevel != _nightSkyLevel || _nightSolvedBlue != _nightSkyBlue || Math.Abs(chain.Bypass - _nightSolvedBypass) > 1e-4 ||
                         Math.Abs(chain.Air - _nightSolvedAir) > 1e-4 || !ReferenceEquals(chain.Tone, _nightSolvedTone);
            if (stale)
            {
                _nightKnots = NightSky.Solve(_nightSkyLevel, chain, _nightSolved && _nightSolvedBlue == _nightSkyBlue ? _nightKnots : default(NightSky.Knots),
                                             _nightSkyBlue ? NightSky.BlueHourColours : NightSky.NightColours);
                if (_nightKnots.Miss > 1e-3 && (!_nightSolved || _nightSolvedLevel != _nightSkyLevel))
                    Log.Warn("night sky: the knots solved " + (_nightKnots.Miss * 100.0).ToString("F2") + "% off on screen (level " +
                             (_nightSkyLevel * 100.0).ToString("F0") + "%, the game's curve " + (chain.Bypass * 100.0).ToString("F0") + "% on the sky)");
                _nightSolved = true;
                _nightSolvedLevel = _nightSkyLevel;
                _nightSolvedBlue = _nightSkyBlue;
                _nightSolvedBypass = chain.Bypass;
                _nightSolvedAir = chain.Air;
                _nightSolvedTone = chain.Tone;
            }

            // The blue hour's sky fades out with its weight (gone by BlueHour.GoneBy); the NightSky row's holds all night.
            _nightGate = NightSky.Gate(f.SunElevation) * (_nightSkyBlue ? BlueHour.Weight(f.SunElevation) : 1.0);
            _nightSky.Set(_nightKnots, _nightGate, _nightModelWeight);
        }

        /// <summary>
        /// The Cinematic look's navy night base (<see cref="SkyStyle"/>, Sky pass 5): its knots solved on screen through what a sky
        /// pixel goes through (as the violet night sky's, <see cref="NightSky.Solve"/>) whenever that moved; its share by the
        /// sun's height; whether the game draws its skybox in its HDR law. Attached in Update.
        /// </summary>
        private void UpdateNightBase()
        {
            if (!_wantNightBase || _nightBase == null || _camera == null)
            {
                // By day: the next night's first panorama eases in from nothing.
                _dome.Forget();
                return;
            }

            var chain = new NightSky.Chain
            {
                Bypass = _lutBypass,
                Air = _glare != null && _glare.Attached ? _glare.NightAirShare : 0.0,
                Game = _camera.GameTone,
                Tone = _wantTone && _toneTable != null && !Tone.IsIdentity(_toneTable) ? _toneTable : null,
            };
            bool stale = !_baseSolved || Math.Abs(chain.Bypass - _baseSolvedBypass) > 1e-4 || Math.Abs(chain.Air - _baseSolvedAir) > 1e-4 ||
                         !ReferenceEquals(chain.Tone, _baseSolvedTone);
            if (stale)
            {
                _baseKnots = NightSky.Solve(1.0, chain, _baseSolved ? _baseKnots : default(NightSky.Knots), SkyStyle.NavyColours);
                if (_baseKnots.Miss > 1e-3 && !_baseSolved)
                    Log.Warn("night base: the knots solved " + (_baseKnots.Miss * 100.0).ToString("F2") + "% off on screen");
                _baseSolved = true;
                _baseSolvedBypass = chain.Bypass;
                _baseSolvedAir = chain.Air;
                _baseSolvedTone = chain.Tone;
            }

            _nightBase.Set(_baseKnots, _baseShare, Shader.IsKeywordEnabled("HDR_ON"), _nightModelWeight);

            // The city's glow dome over it (CityDome): its panorama kept up from CityHeight's emitters, its level solved on
            // screen for this chain (the reference downtown on picture 2's dome), x the base's share.
            if (stale || !_domeSolved)
            {
                _domeK = CityDome.SolveAmplitude(chain, _baseKnots, out _domeRms);
                _domeSolved = true;
            }
            _domeChain = chain;
            // The panel's "Dome brightness" and "Dome spread" (2026-11-21): 0 brightness builds nothing.
            _domeBrightness = Settings.CityDomeBrightness != null ? Math.Max(0.0, Settings.CityDomeBrightness.value) : Settings.Defaults.CityDomeBrightness;
            _domeSpread = Settings.CityDomeSpread != null ? Settings.CityDomeSpread.value : Settings.Defaults.CityDomeSpread;
            if (_city != null && _mainCamera != null && _domeBrightness > 0.0)
            {
                double sea = 0.0;
                if (Singleton<TerrainManager>.exists && Singleton<TerrainManager>.instance.WaterSimulation != null)
                    sea = Singleton<TerrainManager>.instance.WaterSimulation.m_currentSeaLevel;
                _dome.Tick(_city.EmitterArea, _city.EmitterAreaY, _city.EmitterVersion, _mainCamera.transform.position, sea, _domeSpread);
            }

            _domeScale = _dome.Ready && _domeBrightness > 0.0 ? _domeK * _baseShare * _domeBrightness : 0.0;
            _nightBase.SetDome(_dome.Old, _dome.New, _domeScale, _dome.Ease);
        }

        /// <summary>Cinematic's sky (SkyStyle) as it stands, for the log.</summary>
        private string SkyStyleLine()
        {
            if (!(_skyStyle > 0.0))
                return "Cinematic's sky: off";
            var line = new System.Text.StringBuilder("Cinematic's sky x").Append(_skyStyle.ToString("F2")).Append(": ");
            if (_skyStyleNow.On)
                line.Append("the twilight graded (weight ").Append((_skyStyleNow.W * 100.0).ToString("F0")).Append("%, the band 5 deg up toward the sun ")
                    .Append(_skyStyleNow.Yref.ToString("F4")).Append(" held at ").Append(_skyStyleNow.R.ToString("F4")).Append(", purple light ")
                    .Append((_skyStyleNow.Tint * 100.0).ToString("F0")).Append("%)");
            else
                line.Append("no grade now");
            line.Append("; navy night base ");
            if (!_wantNightBase)
                line.Append("not drawn (").Append(_baseWhyNot ?? "off").Append(")");
            else
                line.Append(_nightBase != null && _nightBase.Attached ? "drawn" : "not attached yet").Append(" at ").Append((_baseShare * 100.0).ToString("F0"))
                    .Append("%, scene at the horizon / 30 deg / zenith lum ").Append(_baseKnots.Horizon.Luminance.ToString("F4")).Append(" / ")
                    .Append(_baseKnots.Mid.Luminance.ToString("F4")).Append(" / ").Append(_baseKnots.High.Luminance.ToString("F4"))
                    .Append(" (solved within ").Append((_baseKnots.Miss * 100.0).ToString("F3")).Append("%, the skybox's ")
                    .Append(Shader.IsKeywordEnabled("HDR_ON") ? "HDR" : "LDR").Append(" law)");
            // What the base takes away: the game's night glow as its skybox draws it now (scene, before the stars' cube and the
            // moon, which stay), so a run's log says how much of the night sky was the glow.
            Vector4 h = Shader.GetGlobalVector("_NightHorizonColor"), z = Shader.GetGlobalVector("_NightZenithColor"), cc = Shader.GetGlobalVector("_ColorCorrection");
            bool hdr = Shader.IsKeywordEnabled("HDR_ON");
            Rgb gh = new Rgb(h.x, h.y, h.z), gz = new Rgb(z.x, z.y, z.z);
            line.Append("; the game's night glow (scene) at the zenith / 30 deg / horizon lum ")
                .Append(SkyStyle.GameGlow(gh, gz, cc.x, cc.y, hdr, 1.0).Luminance.ToString("F5")).Append(" / ")
                .Append(SkyStyle.GameGlow(gh, gz, cc.x, cc.y, hdr, 0.5).Luminance.ToString("F5")).Append(" / ")
                .Append(SkyStyle.GameGlow(gh, gz, cc.x, cc.y, hdr, 0.0).Luminance.ToString("F5"));
            Material skybox = RenderSettings.skybox;
            if (_wantStars)
                line.Append(", its stars hidden for Light and Shade's");
            else if (skybox != null && skybox.HasProperty("_OuterSpaceIntensity"))
                line.Append(", its stars' cube x").Append(skybox.GetFloat("_OuterSpaceIntensity").ToString("F3"));
            line.Append("; the city's glow dome ").Append(DomeLine());
            line.Append("; the sun's glare: a wide skirt ").Append((_skyStyle * SunGlare.WideAt0).ToString("F3")).Append(" of the headroom at it, e-fold ")
                .Append(SunGlare.WideScale.ToString("F2")).Append(" H; sun shafts ").Append((_sunShafts * 100.0).ToString("F0")).Append("% (")
                .Append(_sunGlare != null && _sunGlare.ShaftsBuilt ? "in the glare's buffer" : "not built").Append(_wantSunGlare ? ", the glare at strength " + _sunGlareStrength.ToString("F2") : ", the glare not drawn").Append(")");
            return line.ToString();
        }

        /// <summary>The glow dome as it stands: its emitters, its last build, what it shows on screen now.</summary>
        private string DomeLine()
        {
            double[] area = _city != null ? _city.EmitterArea : null;
            if (area == null)
                return "not built (" + (_city == null ? "no city height field" : "no buildings read yet") + ")";
            int cells = 0;
            double total = 0.0;
            foreach (double a in area)
                if (a > 0.0)
                {
                    cells++;
                    total += a;
                }

            var line = new System.Text.StringBuilder();
            line.Append(cells).Append(" cells of lit floor, ").Append((total / 1e6).ToString("F2")).Append(" km2 of floors");
            CityDome.Panorama p = _dome.Last;
            if (p == null)
                return line.Append(", no panorama yet").ToString();
            CityDome.Density dn = p.Density;
            if (dn != null)
                line.Append("; downtown only: the densest neighbourhood's floor-area ratio ").Append(dn.Peak.ToString("F2")).Append(", glowing from ")
                    .Append(dn.From.ToString("F2")).Append(" (none) to ").Append(dn.Full.ToString("F2")).Append(" (all), ").Append(dn.KeptCells).Append(" of ")
                    .Append(dn.Cells).Append(" cells, ").Append((dn.KeptShare * 100.0).ToString("F0")).Append("% of the floors x").Append(dn.Gain.ToString("F2"));
            line.Append("; panorama built ").Append((Time.realtimeSinceStartup - _dome.LastAt).ToString("F0")).Append(" s ago in ")
                .Append(p.Ms.ToString("F0")).Append(" ms from (").Append(p.EyeX.ToString("F0")).Append(", ").Append(p.EyeY.ToString("F0")).Append(", ")
                .Append(p.EyeZ.ToString("F0")).Append("), amplitude ").Append(_domeK.ToString("E3")).Append(" (picture 2's shape within ")
                .Append(_domeRms.ToString("F2")).Append(" stop) x the share ").Append((_baseShare * 100.0).ToString("F0")).Append("% x the panel's brightness ")
                .Append((_domeBrightness * 100.0).ToString("F0")).Append("% (spread ").Append((_domeSpread * 100.0).ToString("F0")).Append("%)");
            // On screen now over the base: the zenith and 10 deg up toward the brightest azimuth.
            int best = 0;
            double most = -1.0;
            int row10 = (int)Math.Round(Math.Sqrt(Math.Sin(10.0 * Math.PI / 180.0)) * (CityDome.Elevations - 1));
            for (int az = 0; az < CityDome.Azimuths; az++)
            {
                double l = p.Texels[row10 * (CityDome.Azimuths + 1) + az].Luminance;
                if (l > most)
                {
                    most = l;
                    best = az;
                }
            }

            double a10 = 2.0 * Math.PI * best / CityDome.Azimuths, c10 = Math.Cos(10.0 * Math.PI / 180.0);
            double[] zenith = { 0.0, 1.0, 0.0 }, toward = { c10 * Math.Sin(a10), Math.Sin(10.0 * Math.PI / 180.0), c10 * Math.Cos(a10) };
            if (_domeSolved)
            {
                foreach (double[] d in new[] { zenith, toward })
                {
                    Rgb b = NightSky.At(_baseKnots, d[1]);
                    double sb = NightSky.Shown(b, _domeChain).Luminance, sd = NightSky.Shown(b + _dome.At(d) * _domeScale, _domeChain).Luminance;
                    line.Append(d == zenith ? "; on screen at the zenith " : ", 10 deg up toward " + (best * 360.0 / CityDome.Azimuths).ToString("F0") + " deg ")
                        .Append(sd.ToString("F4")).Append(" (+").Append((sd - sb).ToString("F4")).Append(" over the base)");
                }
            }

            return line.ToString();
        }

        /// <summary>The night sky as it stands, for the log.</summary>
        private string NightSkyLine()
        {
            if (_nightSkyLevel <= 0.0)
                return "night sky: off";
            string level = (_nightSkyBlue ? "night sky: Cinematic's blue hour x" : "night sky: Cinematic's x") + _nightSkyLevel.ToString("F2") +
                           (_blueHour > 0.0 ? " (the blue hour " + (_blueWeight * 100.0).ToString("F0") + "% now: night light colour " +
                                              (_params.NightColour * 100.0).ToString("F0") + "%, dusk tone " + (_duskTone * 100.0).ToString("F0") + "%)" : "");
            if (!_wantNightSky && _nightSkyBlue && _frame != null && _frame.SunElevation < NightSky.GateFrom && BlueHour.Weight(_frame.SunElevation) <= 0.0)
                return level + ", not drawn (the blue hour over: the sun under " + BlueHour.GoneBy.ToString("F0") + " deg)";
            if (!_wantNightSky)
                return level + ", not drawn (" + (_nightSky == null ? "no shader" : _frame != null && _frame.SunElevation >= NightSky.GateFrom
                    ? "the sun up" : !_takeSky ? "sky switch off" : _camera == null || !_camera.Taken ? "the picture not Light and Shade's" : "off") + ")";
            return level + ", " + (_nightSky.Attached ? "drawn" : "not attached yet") + ", gate " + (_nightGate * 100.0).ToString("F0") +
                   "%, scene at the horizon / 30 deg / zenith lum " + _nightKnots.Horizon.Luminance.ToString("F3") + " / " +
                   _nightKnots.Mid.Luminance.ToString("F3") + " / " + _nightKnots.High.Luminance.ToString("F3") +
                   " (the game's curve " + (_nightSolvedBypass * 100.0).ToString("F0") + "% on the sky, night air " + (_nightSolvedAir * 100.0).ToString("F0") +
                   "%, tone " + (_nightSolvedTone != null ? "on" : "none") + ", solved within " + (_nightKnots.Miss * 100.0).ToString("F3") + "%)" +
                   ", over the model x" + _nightModelWeight.ToString("F2") +
                   (_nightCloudFloor
                       ? "; Volumetric Weather's cloud light held at x" + NightSky.CloudLightFloor.ToString("F2") + " (it would be x" + _nightCloudAnyway.ToString("F2") +
                         ": its far clouds' painting off)"
                       : "; Volumetric Weather's cloud light x" + _cloudLight.ToString("F2") + " as it is (the floor not acting)");
        }

        /// <summary>
        /// The materials by pixel: on the buildings while the row is on and the light is, given back in an
        /// info view, on snow and in the asset editor, none of which the translated shader carries.
        /// </summary>
        private static bool Row(BoolSetting setting)
        {
            return setting != null && setting.value;
        }

        private void UpdatePortedMaterials()
        {
            bool editor = Singleton<ToolManager>.exists && Singleton<ToolManager>.instance.m_properties != null &&
                          Singleton<ToolManager>.instance.m_properties.m_mode == ItemClass.Availability.AssetEditor;
            bool want = _byPixelOn && !_failed && !editor && DecideState() == "on" && !Shader.IsKeywordEnabled("SNOW_ON");
            if (want)
            {
                if (_ported == null)
                {
                    _ported = new PortedMaterials();
                    _portCheck = gameObject.AddComponent<PortCheck>();
                    _portCheck.Bind(_ported);
                }
                _ported.Want(PortedMaterials.Part.Near, true);
                _ported.Want(PortedMaterials.Part.Far, Row(Settings.MaterialsFar));
                _ported.Want(PortedMaterials.Part.Other, Row(Settings.MaterialsOther));
                _ported.Want(PortedMaterials.Part.Vehicles, Row(Settings.MaterialsVehicles));
                _ported.Want(PortedMaterials.Part.Props, Row(Settings.MaterialsProps));
                _ported.SetRelief(_relief);
            }
            else if (_ported != null)
                _ported.GiveBack();

        }

        private void UpdateMaterials(DayNightProperties game, LightFrame f)
        {
            _materialDay = DayWeight(f.SunElevation);
            bool byPixel = _ported != null && _ported.Attached;
            // With real materials off there is no layer at all, and it stays for the materials by pixel,
            // which leave what says nothing as it is.
            _wantMaterials = _materials != null && _reflection != null && _reflection.Drawn &&
                             ((_materialsOn || byPixel) && _materialDay > 0.0);
            if (byPixel)
                _ported.LayerDraws(_wantMaterials ? _byPixelStrength * _materialDay : 0.0);
            _traceGiven = 0.0;
            if (!_wantMaterials)
                return;

            _materials.SetByPixel(byPixel, _byPixelStrength * _materialDay);

            // Screen-space reflections (2026-12-02): the materials by pixel's smooth pixels, with Real materials on (the row's
            // Enabled); they read the shade by pixel's bounce history, so without it today's reflection stands (said once).
            bool history = _indirect != null && _indirect.HistoryOn;
            _traceGiven = byPixel && _materialsOn ? Math.Max(0.0, Math.Min(1.0, _screenReflections)) : 0.0;
            _materials.SetTrace(history ? _traceGiven : 0.0, _taa != null && _taa.Attached);
            bool noHistory = _traceGiven > 0.0 && !history;
            if (noHistory != _traceNoHistory)
            {
                _traceNoHistory = noHistory;
                if (noHistory)
                    Log.Msg("materials: screen-space reflections need the shade by pixel with the bounce's real colour (its history of the last " +
                            "frame's picture); without it the smooth surfaces keep the sky and the one city colour");
            }

            double dry = _materialsOn ? 1.0 : 0.0;

            Light sun = game.sunLightSource;
            _materialSun = sun;
            _materialSunLight = Drawn(sun) ? LinearOf(sun) : Rgb.Zero;
            _materialLeak = sun != null && sun.shadows != LightShadows.None ? 1.0 - sun.shadowStrength : 0.0;
            Vector3 toSun = sun != null ? -sun.transform.forward : game.sunDir;
            // The sun's highlight at the glints' share (0 by default: the sky's reflection alone).
            _materials.SetGlobals(_materialSunLight * (dry * Math.Max(0.0, Math.Min(1.0, _materialGlints))), _materialSunLight, _materialLeak, toSun,
                                  _reflection.Cube, _reflectionGain, _reflectionCity, _materialRoughness, dry * _materialStrength * _materialDay,
                                  _indirect != null && _indirect.Attached);
            // The sun's glint on roads and bare ground: its own strength, not the layer's (whose sky reflection
            // over every surface flattened dark asphalt), faded with the real sky's weight as the layer is.
            _materials.SetGround(dry * Math.Max(0.0, _materialGroundGlint) * _materialDay, _materialGroundRoughness);
        }

        /// <summary>
        /// Sunlit detail for this frame (<see cref="Sunlit"/>): its strength by the sun's height and the clouds, 0 with no sun drawn
        /// or without the shade by pixel, whose copy of the light buffer it reads.
        /// </summary>
        private void UpdateSunlit(DayNightProperties game, LightFrame f)
        {
            _sunlitNow = 0.0;
            Light sun = game.sunLightSource;
            if (_sunlit == null)
                return;
            if (!Drawn(sun))
            {
                if (_sunlit.Attached)
                    _sunlit.SetGlobals(0.0, Rgb.Zero, 0.0, Vector3.up);
                return;
            }

            _sunlitNow = Sunlit.Strength(_sunlitDetail, f.SunElevation, _params.CloudCover);
            if (_sunlitNow > 0.0 || _sunlit.Attached)
                _sunlit.SetGlobals(_sunlitNow, LinearOf(sun), sun.shadows != LightShadows.None ? 1.0 - sun.shadowStrength : 0.0, -sun.transform.forward);
        }

        private string SunlitLine()
        {
            if (_sunlit == null)
                return "sunlit detail: no shader";
            return "sunlit detail: " + (_sunlit.Attached ? "on" : "off") + ", " + (_sunlitNow * 100).ToString("F0") + "% now (set " + (_sunlitDetail * 100).ToString("F0") +
                   "%, none under a sun of " + Sunlit.LowSun.ToString("F0") + " deg or a cover of " + (Sunlit.HeavyCover * 100).ToString("F0") + "%)" +
                   (_indirect != null && _indirect.Attached ? "" : ", needs the shade by pixel");
        }

        private static readonly int IdGlintBack = Shader.PropertyToID("_RLGlintBack");

        /// <summary>
        /// _RLGlintBack (2026-12-03, Shine.Back): the back-scatter lobe added to every sun glint at this share of a
        /// dielectric's (0: none, the three shaders skip it), written each status tick, logged when it changes.
        /// </summary>
        private void SetGlintBack(double share)
        {
            float x, y;
            Shine.BackUniform(share, out x, out y);
            Shader.SetGlobalVector(IdGlintBack, new Vector4(x, y, 0f, 0f));
            if (Math.Abs(share - _glintBackGiven) < 1e-6)
                return;

            bool first = _glintBackGiven < 0.0;
            _glintBackGiven = share;
            if (first && share <= 0.0)
                return;
            Log.Msg(share > 0.0
                ? "glints: back-scatter lobe " + (share * 100).ToString("F0") + "% (rho " + x.ToString("F3") + ", roughness " +
                  Shine.BackRoughness.ToString("F2") + ") -- added to the sun's glints, seen with the sun behind the camera"
                : "glints: back-scatter lobe off");
        }

        /// <summary>
        /// Real materials as they stand: where, the roughness and strength, what the layer reflects of
        /// a uniform sky seen square on and at grazing (Materials.Albedo), the sun it lights by.
        /// </summary>
        private string MaterialLine()
        {
            if (_materials == null)
                return "materials: no shader";
            if (_ported != null && _ported.Attached)
                return "materials: by pixel on " + _ported.Line + ", relief " + (_relief * 100).ToString("F0") +
                       "%, at " + (_byPixelStrength * 100).ToString("F0") + "% x the real sky's " + _materialDay.ToString("F2") + "; the rest " + (_materialsOn ? "one material" : "as the game's") +
                       "; screen-space reflections " + (_traceGiven <= 0.0 ? "off" : (_traceGiven * 100).ToString("F0") + "% under roughness " +
                       (Materials.TraceNone * 100).ToString("F0") + "% (whole under " + (Materials.TraceSharp * 100).ToString("F0") + "%), " +
                       (_traceNoHistory ? "NOT DRAWN: no bounce history (the shade by pixel or its real colour off)" : "from the last frame's picture, up to " +
                       Materials.TraceSteps + " steps on a " + Materials.TraceLines.ToString("F0") + "-line screen, " + Materials.TraceReach.ToString("F0") + " m"));
            if (!_materialsOn)
                return "materials: switch off (the game's)";
            if (!_materials.Attached)
                return "materials: " + (_wantMaterials ? "not attached yet" : _materialDay <= 0.0 ? "none (night: the real sky is not drawn)" : "not wanted (no reflection cube drawn yet)");

            double[] table = _materials.Table(_materialRoughness);
            return "materials: real on " + _materials.Where + " -- roughness " + (_materialRoughness * 100).ToString("F0") + "%, strength " +
                   (_materialStrength * 100).ToString("F0") + "% x the real sky's " + _materialDay.ToString("F2") + "; the layer reflects " +
                   (Materials.Albedo(table, 1.0) * 100).ToString("F1") + "% of the sky seen square on, " +
                   (Materials.Albedo(table, 0.1) * 100).ToString("F1") + "% at 6 deg; the sun lum " +
                   _materialSunLight.Luminance.ToString("F2") + ", its glints " + (_materialGlints * 100).ToString("F0") +
                   "%" + (_glintBack > 0.0 ? " + back-scatter " + (_glintBack * 100).ToString("F0") + "%" : "") + ", its glint on roads and bare ground " + (_materials.GroundOn ? (_materialGroundGlint * 100).ToString("F0") + "% at roughness " +
                   (_materialGroundRoughness * 100).ToString("F0") + "%" : "off") +
                   ", its shadow letting through " + (_materialLeak * 100).ToString("F0") +
                   "% (kept out of the highlight); occlusion " + (_indirect != null && _indirect.Attached ? "from the shade by pixel" : "none (the shade by pixel off)");
        }

        /// <summary>
        /// The reflections as they stand, and the cube's luminance overhead, at the horizon across the
        /// sun and below it (the CPU's own of the shader's; the theme's Sunny cube: 0.12 / 0.50 / 0.28-0.42).
        /// </summary>
        private string ReflectionLine()
        {
            if (_reflection == null)
                return "reflections: no shader";
            if (!_reflectionsOn)
                return "reflections: switch off (the map theme's cubemap)";
            if (!_takeSky)
                return "reflections: the map theme's cubemap (the sky is the game's)";

            string cube = "";
            LightFrame f = _frame;
            if (f != null)
            {
                Rgb up = _takeFill ? f.SkyUp : _gameUp;
                double[] sunDir = _reflectionSun;
                Rgb cloudLight = f.CloudColour * (f.ClearSkyLight * f.RealSkyBrightness * f.DiffuseGain);
                double across = Math.Sqrt(sunDir[0] * sunDir[0] + sunDir[2] * sunDir[2]);
                double[] side = across > 1e-6 ? new[] { -sunDir[2] / across, 0.0, sunDir[0] / across } : new[] { 1.0, 0.0, 0.0 };
                Rgb overhead = Reflection.Along(new[] { 0.0, 1.0, 0.0 }, _realSky, sunDir, f.RealSkyBrightness, f.CloudCover, cloudLight,
                                                _reflectionDay, up, _reflectionCity, _reflectionGain, _skyStyleNow);
                Rgb horizon = Reflection.Along(side, _realSky, sunDir, f.RealSkyBrightness, f.CloudCover, cloudLight,
                                               _reflectionDay, up, _reflectionCity, _reflectionGain, _skyStyleNow);
                Rgb below = Reflection.Along(new[] { 0.0, -1.0, 0.0 }, _realSky, sunDir, f.RealSkyBrightness, f.CloudCover, cloudLight,
                                             _reflectionDay, up, _reflectionCity, _reflectionGain, _skyStyleNow);
                cube = ", the cube's lum overhead / horizon / below " + overhead.Luminance.ToString("F3") + " / " +
                       horizon.Luminance.ToString("F3") + " / " + below.Luminance.ToString("F3") + " (the Sunny theme's 0.12 / 0.50 / 0.28-0.42)";
            }

            return "reflections: " + (_reflection.Attached ? "the real sky's on " + _reflection.Where : "not attached yet") + " -- the real sky x" +
                   _reflectionDay.ToString("F2") + ", gain " + _reflectionGain.R.ToString("F3") + "/" + _reflectionGain.G.ToString("F3") + "/" +
                   _reflectionGain.B.ToString("F3") + " (" + (_reflectionStrength * 100).ToString("F0") + "%, ground " + (_reflectionWet * 100).ToString("F0") + "% wet)" + cube + _reflection.DrawsLine;
        }

        private void GiveBackProbe()
        {
            if (!_probeHeld)
                return;
            _probeHeld = false;
            RenderSettings.ambientMode = _modeBefore;
            Log.Msg("shade: the trilight back (" + _modeBefore + ")");
        }

        /// <summary>The probe's walls by the sun: facing it, across, away (luminance), against the trilight's one wall.</summary>
        private string ProbeLine()
        {
            if (!_probeHeld || _probe == null)
                return "shade by direction: " + (_shadeByDirection ? "not held" : "switch off");
            double len = Math.Sqrt(_probeSunX * _probeSunX + _probeSunZ * _probeSunZ);
            double hx = len > 1e-6 ? _probeSunX / len : 0.0, hz = len > 1e-6 ? _probeSunZ / len : 1.0;
            return "shade by direction: walls toward the sun / across / away lum " +
                   AmbientProbe.Evaluate(_probe, hx, 0.0, hz).Luminance.ToString("F3") + " / " +
                   AmbientProbe.Evaluate(_probe, -hz, 0.0, hx).Luminance.ToString("F3") + " / " +
                   AmbientProbe.Evaluate(_probe, -hx, 0.0, -hz).Luminance.ToString("F3");
        }

        /// <summary>Whose lighting pass and shadow collector draw, and the engine's shadows as they stand.</summary>
        private string PassesLine()
        {
            string whose = _passes == null ? "passes: Unity's (no shader here)"
                         : _passes.Held ? "passes: Light and Shade's" + (_contactShadows ? " with contact shadows (" + (_contactLength * 100).ToString("F0") + "% long)" : "") +
                                             ", soft shadows " + (_softShadows * 100).ToString("F0") + "%, the sun spread by cloud " + (SunShadows.WideShare(_params.CloudCover, _softSunCloud, 90.0) * 100).ToString("F0") + "% of it" +
                                             (_sunCreases > 0.0 ? ", creases in sunlight " + (_sunCreases * 100).ToString("F0") + "% (the shade by pixel hides the sun as spread)" : "") +
                                             ", light through leaves " + (_leafGlow * 100).ToString("F0") + "%" +
                                             (_glints > 0.0 ? ", glints " + (_glints * 100).ToString("F0") + "% at roughness " + (_glintRoughness * 100).ToString("F0") + "%" +
                                                              (_glintBack > 0.0 ? " + back-scatter " + (_glintBack * 100).ToString("F0") + "%" : "") : "")
                         : "passes: Unity's (" + (_takePasses ? "not taken yet" : "switch off") + ")";
            return whose + ", " + LightPasses.ShadowsLine();
        }

        /// <summary>The game's sun on the real sun's curve as drawn: its share, its colour against the game's.</summary>
        private string SunCurveLine()
        {
            if (!_sunCurve)
                return "sun's curve: switch off (the game's sun as it is)";
            if (_gameSun.Luminance <= 1e-6)
                return "sun's curve: no game sun";

            return "sun's curve: x" + _sunFactor.ToString("F2") + " the game's (at least " + (_lowSun * 100).ToString("F0") + "%; its noon lum " +
                   _gameNoonSun.ToString("F2") + "), x" + _clearShare.ToString("F2") + " under this sky (clear " + (_clearSun * 100).ToString("F0") +
                   "%), x" + _sunIntensity.ToString("F2") + " Quick settings' sun intensity = lum " + _drawnSun.Luminance.ToString("F2") + ", R/G B/G " + Chroma(_drawnSun) +
                   " (game " + Chroma(_gameSun) + ")";
        }

        /// <summary>
        /// Whatever the logging level: the game's noon the sun's curve is scaled to, the first time
        /// and when it moves by a twentieth (a Render It! profile, its sun or exposure rows), at most
        /// every 5 s.
        /// </summary>
        private void LogNoonSun(DayNightProperties game)
        {
            float now = Time.realtimeSinceStartup;
            if (!double.IsNaN(_loggedNoonSun) && (Math.Abs(_gameNoonSun / _loggedNoonSun - 1.0) <= 0.05 || now < _nextNoonSunLog))
                return;

            _loggedNoonSun = _gameNoonSun;
            _nextNoonSunLog = now + 5f;
            Log.Msg("light: the game's sun on the real sun's curve -- its noon lum " + _gameNoonSun.ToString("F2") + " (sun " +
                    (90.0 - game.m_Latitude).ToString("F1") + " deg), never under " + (_lowSun * 100).ToString("F0") +
                    "% of the game's, in the real sun's colour (held below " + SunCurve.ColourFrom.ToString("F0") + " deg); now x" +
                    _sunFactor.ToString("F2") + " at " + (Math.Asin(game.sunDir.y) * 180.0 / Math.PI).ToString("F1") + " deg");
        }

        /// <summary>The sun's shadow strength as drawn, and as set.</summary>
        private string SunShadowLine(LightFrame f)
        {
            if (!_sunShadows.Held)
                return "sun's shadows: as set (" + (_followShadows ? "no sun light" : "switch off") + ")";

            return "sun's shadows: " + (_sunShadows.Written * 100f).ToString("F0") + "% = " + (_sunShadows.Set * 100f).ToString("F0") +
                   "% as set x " + SunShadows.Share(f.SunElevation, _lowSunShadows).ToString("F2") + " at " + f.SunElevation.ToString("F1") +
                   " deg (low sun keeps " + (_lowSunShadows * 100).ToString("F0") + "%)";
        }

        /// <summary>Below the horizon as drawn: the look, the camera's height, the ground under the haze, the edge's fade; the water's sky.</summary>
        private string BelowLine()
        {
            string below;
            if (_horizon == null)
                below = "below the horizon: no shader";
            else if (!_takeBelow)
                below = "below the horizon: switch off";
            else if (!_wantBelow)
                below = "below the horizon: not drawn (" + (!_wantOverlay ? "night, or the sky off" : "no camera") + ")";
            else
            {
                Horizon.Params p = _belowParams;
                double rad = Math.PI / 180.0;
                below = "below the horizon: " + (p.Look == Horizon.Look.Sky ? "the sky carries on" : "haze over the ground") +
                        ", the camera " + p.Height.ToString("F0") + " m above the ground's level (" + _groundLevel.ToString("F1") +
                        " m; true horizon " + (Math.Asin(Horizon.DipSin(p.Height)) / rad).ToString("F2") + " deg down)";
                if (p.Look == Horizon.Look.Haze)
                    below += ", ground " + Hex(p.Ground) + " lum " + p.Ground.Luminance.ToString("F3") + ", seen through the haze " +
                             (Horizon.GroundTransmittance(p, -Math.Sin(2.0 * rad)) * 100).ToString("F0") + "% at 2 deg down / " +
                             (Horizon.GroundTransmittance(p, -Math.Sin(10.0 * rad)) * 100).ToString("F0") + "% at 10 / " +
                             (Horizon.GroundTransmittance(p, -1.0) * 100).ToString("F0") + "% straight down";
                below += ", the map's last " + p.EdgeFade.ToString("F0") + " m faded into it, the horizon's softness " + (p.Softness * 100).ToString("F0") + "%, the game's edge fog " + (_edgeFogHeld ? "held off" : "its own");
            }

            string water = _skyLightCube == null ? "water: no sky-light cube shader"
                         : _skyLightCube.Held ? "water: the real sky's light published for Real Glass's water" + _skyLightCube.DrawsLine
                         : "water: " + (_waterByRealGlass ? "Real Glass holds it, the cube not drawn (night)" : "not Real Glass's (nothing published)");
            return below + " | " + water;
        }

        /// <summary>The air as drawn: its visibility and haze, and what it leaves of a thing 2 and 10 km away at street level.</summary>
        private string AirLine()
        {
            if (!Scope.Air)
                return "air: the game's fog (held off in this version)";
            if (_air == null)
                return "air: no shader";
            if (!_wantAir)
                return "air: not drawn (" + (_takeAir ? "night" : "switch off") + ")";

            double near = Air.Transmittance(50.0, 50.0, 2000.0, _airSigma, _airHaze, _airStart);
            double far = Air.Transmittance(50.0, 50.0, 10000.0, _airSigma, _airHaze, _airStart);
            return "air: visibility " + _airVisibility.ToString("F1") + " km (weather fog " + (_airFog * 100).ToString("F0") + "%), haze " +
                   (_airSigma * 1000.0).ToString("F4") + "/km, clean air x" + _airHaze.ToString("F2") + ", " +
                   (_hazeColour < 0.0
                       ? "warmed " + (-_hazeColour * 100).ToString("F0") + "% toward 4000 K"
                       : "the sky's own colour") + ", starts at " +
                   (_airStart / 1000.0).ToString("F2") + " km; 2 km keeps " +
                   (near * 100).ToString("F0") + "%, 10 km " + (far * 100).ToString("F0") + "% on " +
                   (_air.Attached ? "the camera, after the LUT" : "no camera yet");
        }

        /// <summary>The picture: whose, its settings, and how a sunlit and a shaded wall (albedo 0.3) come out on the screen.</summary>
        private string PictureLine(LightFrame f)
        {
            if (!Scope.Picture)
                return "picture: the game's, with Render It!'s (picture and exposure held off in this version)";
            if (_camera == null)
                return "picture: no shader (the game's; exposure on the light)";
            if (!_camera.Taken)
                return "picture: the game's (" + (_takePicture ? "not taken yet / standing aside" : "switch off") + "; exposure on the light)";

            double cosH = Math.Max(0.0, Math.Cos(f.SunElevation * Math.PI / 180.0));
            Rgb sunlit = (_drawnSun * cosH + f.Side) * 0.3;
            Rgb shaded = f.Side * 0.3;
            return "picture: Light and Shade's (step 9: the look of Relight2 Lush, fitted), colour LUT " + (_keepLut ? "kept on top" : "off") +
                   ", the sky through the game's tonemapper x" + _lutBypass.ToString("F2") + "; a sunlit / shaded wall (30%) shows " +
                   Hex(Picture.Apply(sunlit)) + " / " + Hex(Picture.Apply(shaded)) + " (the game's tonemapper alone: " + GameHex(sunlit) + " / " + GameHex(shaded) + ")" +
                   "; coloured lights " + (CameraTakeover.ColouredLights * 100.0).ToString("F0") + "% (" +
                   (_indirect != null && _indirect.Attached ? "emitters found by the shade by pixel's light copy" : "NONE found: needs Shade by pixel") +
                   "; a red light at 6 HDR " + Hex(Picture.ApplyWithLights(new Rgb(6.0, 0.0, 0.0), 1.0, CameraTakeover.ColouredLights)) +
                   ", the picture alone " + Hex(Picture.Apply(new Rgb(6.0, 0.0, 0.0))) + ")";
        }

        /// <summary>A scene colour as the game's own tonemapper would show it (the one our picture took the place of).</summary>
        private string GameHex(Rgb c)
        {
            return _camera != null && _camera.Taken ? Hex(_camera.GameTone.Show(c)) : GameHex(c.Luminance);
        }

        private static string GameHex(double luminance)
        {
            double v = Picture.GameGrey(luminance);
            return Hex(new Rgb(v, v, v));
        }

        /// <summary>
        /// The real sky as drawn: its turbidity, opacity, and the colour at the
        /// zenith, 45 degrees up away from the sun, 10 and 3 degrees up side-on to it -- in the scene,
        /// and on the screen when the picture is Light and Shade's (the sky keeps the game's tonemapper).
        /// </summary>
        private string RealSkyLine(LightFrame f)
        {
            if (_overlay == null)
                return "real sky: no shader";
            if (_realSky == null || !_wantOverlay)
                return "real sky: not drawn (" + (_takeSky ? "sun " + f.SunElevation.ToString("F1") + " deg" : "switch off") + ")" +
                       (_cloudLight > 1.0 ? ", Volumetric Weather's clouds lit x" + _cloudLight.ToString("F2") + " by the moon (" + (_cloudMoonShare * 100).ToString("F0") + "% of its own light's)" : "");

            double h = f.SunElevation * Math.PI / 180.0;
            double[] sun = { Math.Cos(h), Math.Sin(h), 0.0 };
            double brightness = f.RealSkyBrightness;
            bool screen = _camera != null && _camera.Taken;
            var line = new System.Text.StringBuilder();
            line.Append("real sky (the model's own colour) T ").Append(_realSky.Turbidity.ToString("F2")).Append(" ground ").Append((_realSky.Albedo * 100).ToString("F0"))
                .Append("% opacity ").Append(DayWeight(f.SunElevation).ToString("F2"))
                .Append(" brightness x").Append(brightness.ToString("F2"))
                .Append(", LUT ").Append(_skyLut != null && _skyLut.Taken ? "off the sky x" + _lutBypass.ToString("F2") : "on the sky")
                .Append(", Volumetric Weather's clouds lit x").Append(_cloudLight.ToString("F2"))
                .Append(" (the moon's share ").Append((_cloudMoonShare * 100).ToString("F0")).Append("%)")
                .Append(", scene").Append(screen ? " -> screen" : "").Append(":");
            double[][] at = { new[] { 90.0, 0.0 }, new[] { 45.0, 180.0 }, new[] { 10.0, 90.0 }, new[] { 3.0, 90.0 } };
            string[] names = { "zenith", "45 away", "10 side", "3 side" };
            for (int i = 0; i < at.Length; i++)
            {
                double e = at[i][0] * Math.PI / 180.0, az = at[i][1] * Math.PI / 180.0;
                double[] dir = { Math.Cos(e) * Math.Cos(az), Math.Sin(e), Math.Cos(e) * Math.Sin(az) };
                Rgb c = _realSky.Colour(dir, sun) * brightness;
                line.Append(' ').Append(names[i]).Append(' ').Append(Hex(c));
                if (screen)
                    line.Append("->").Append(Hex(_camera.GameTone.Show(c)));
            }

            return line.Append(" on ").Append(_overlay.Attached ? _overlay.Where : "no camera yet").ToString();
        }

        private static string Ratio(Rgb c)
        {
            return c.R > 1e-6 ? (c.B / c.R).ToString("F2") : "-";
        }

        /// <summary>A colour as R/G and B/G (linear).</summary>
        private static string Chroma(Rgb c)
        {
            return c.G > 1e-6 ? (c.R / c.G).ToString("F2") + "/" + (c.B / c.G).ToString("F2") : "-";
        }

        /// <summary>Once per city: the game's own sky and light settings, as Theme Mixer / Render It! left them.</summary>
        private void LogGame(DayNightProperties game)
        {
            try
            {
                FieldInfo betaM = typeof(DayNightProperties).GetField("BetaM", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (betaM != null)
                {
                    Vector3 value = (Vector3)betaM.GetValue(game);
                    if (value.x > 0f && value.y > 0f && value.z > 0f)
                        _gameBetaM = new Rgb(value.x, value.y, value.z);
                }

                Vector3 waves = game.m_WaveLengths;
                Color tint = game.m_SkyTint;
                Vector2 correction = game.colorCorrection;
                Log.Msg("light: the game's sky as found -- Rayleigh " + game.m_RayleighScattering.ToString("F3") +
                        ", Mie " + game.m_MieScattering.ToString("F3") +
                        ", exposure " + game.m_Exposure.ToString("F3") +
                        ", sun intensity " + game.m_SunIntensity.ToString("F3") +
                        ", moon intensity " + game.m_MoonIntensity.ToString("F3") +
                        ", wavelengths " + waves.x.ToString("F0") + "/" + waves.y.ToString("F0") + "/" + waves.z.ToString("F0") +
                        ", sky tint " + tint.r.ToString("F2") + "/" + tint.g.ToString("F2") + "/" + tint.b.ToString("F2") +
                        ", BetaM " + _gameBetaM.R.ToString("F5") +
                        ", sun anisotropy " + game.m_SunAnisotropyFactor.ToString("F2") +
                        ", linear space " + game.m_UseLinearSpace + ", sky tone mapping " + game.m_Tonemapping +
                        " (colour correction " + correction.x.ToString("F3") + " / " + correction.y.ToString("F3") + ")" +
                        ", latitude " + game.m_Latitude.ToString("F1") +
                        ", ambient mode " + RenderSettings.ambientMode +
                        (_inputs.Held ? " (the sun, moon and exposure Light and Shade's own; found " + _inputs.Theirs + ")" : "") +
                        " | RealLight's: betaR " + LightFrame.GameBetaR + " at Rayleigh 1, sunset term with Rayleigh 1");
            }
            catch (Exception e)
            {
                Log.Warn("light: could not read the game's sky settings: " + e.Message);
            }
        }

        // ---- writing ---------------------------------------------------------------------------

        /// <summary>
        /// Gives a light this linear colour. How Unity combines a light's colour and intensity
        /// depends on GraphicsSettings.lightsUseLinearIntensity (probed in the 5.6.6 editor,
        /// 2026-10-01): off, the shader gets (colour x intensity).linear; on, colour.linear x
        /// intensity. Either way the result is the asked-for linear colour.
        /// </summary>
        private void SetLight(Light light, Rgb linear)
        {
            SetLight(light, linear, null);
        }

        /// <summary>
        /// As <see cref="SetLight(Light, Rgb)"/>, and while this light outshines <paramref name="over"/>
        /// its intensity kept above that one's (the colour scaled down to match: the same light drawn).
        /// Volumetric Weather lights its clouds by whichever of the sun and the moon has the higher
        /// Light.intensity (CloudVolume, key light), and its sunset light only while that is the sun.
        /// The colour at most 1 left the dimmed sun's intensity under the game's moon's (whose colour
        /// is the gradient's, dim) between about 1 and 2.5 degrees down -- 0.58 against 1.24 at -1.7,
        /// with the sun's light 2-3x the moon's: the moon lit the clouds, almost nothing, black against
        /// the bright twilight (the author, 2026-10-26: "very specific minutes where the volumetric
        /// clouds look completely black").
        /// </summary>
        private void SetLight(Light light, Rgb linear, Light over)
        {
            if (light == null)
                return;

            Rgb gamma;
            double intensity;
            if (_linearIntensity)
            {
                intensity = linear.Max;
                gamma = intensity > 1e-6 ? ColourSpace.LinearToGamma(linear * (1.0 / intensity)) : Rgb.Zero;
            }
            else
            {
                Rgb full = ColourSpace.LinearToGamma(linear);
                intensity = full.Max;
                gamma = intensity > 1e-6 ? full * (1.0 / intensity) : Rgb.Zero;
            }

            if (over != null && over.enabled && intensity > 1e-6 && over.intensity >= intensity && linear.Luminance > LinearOf(over).Luminance)
            {
                double above = over.intensity * 1.05 + 1e-3;
                gamma = _linearIntensity
                    ? ColourSpace.LinearToGamma(linear * (1.0 / above))
                    : ColourSpace.LinearToGamma(linear) * (1.0 / above);
                intensity = above;
            }

            light.color = new Color((float)gamma.R, (float)gamma.G, (float)gamma.B, 1f);
            light.intensity = (float)Math.Max(0.0, intensity);
        }

        /// <summary>What a light gives, linear, by the same rule.</summary>
        private Rgb LinearOf(Light light)
        {
            if (light == null || !light.enabled)
                return Rgb.Zero;

            Color c = light.color;
            double i = light.intensity;
            if (_linearIntensity)
                return ColourSpace.GammaToLinear(new Rgb(c.r, c.g, c.b)) * i;

            return ColourSpace.GammaToLinear(new Rgb(c.r * i, c.g * i, c.b * i));
        }

        private static Color GammaColour(Rgb linear)
        {
            Rgb g = ColourSpace.LinearToGamma(linear);
            return new Color((float)g.R, (float)g.G, (float)g.B, 1f);
        }

        private static Rgb Of(Color c)
        {
            return new Rgb(c.r, c.g, c.b);
        }

        private static Vector4 Vector(Rgb c)
        {
            return new Vector4((float)c.R, (float)c.G, (float)c.B, 0f);
        }

        private static string Hex(Rgb linear)
        {
            Rgb g = ColourSpace.LinearToGamma(linear);
            return "#" + Byte(g.R) + Byte(g.G) + Byte(g.B) + (g.Max > 1.0 ? "(x" + g.Max.ToString("F2") + ")" : "");
        }

        private static string Byte(double v)
        {
            double clamped = Math.Max(0.0, Math.Min(1.0, v));
            return ((int)Math.Round(clamped * 255.0)).ToString("X2");
        }

        private static double Value(FloatSetting setting, float fallback)
        {
            return setting != null ? setting.value : fallback;
        }

        /// <summary>The camera work's rows into its setups (2026-11-06): every one off or at its neutral value by default.</summary>
        private void ReadCamera()
        {
            _lensSetup.Compensation = Value(Settings.CamExposureComp, Settings.Defaults.CamExposureComp);
            _lensSetup.Adapt = Settings.CamAdapt != null && Settings.CamAdapt.value;
            _lensSetup.AimStops = Value(Settings.CamAdaptAim, Settings.Defaults.CamAdaptAim);
            _lensSetup.LimitStops = Value(Settings.CamAdaptLimit, Settings.Defaults.CamAdaptLimit);
            _lensSetup.SpeedBright = Value(Settings.CamAdaptBright, Settings.Defaults.CamAdaptBright);
            _lensSetup.SpeedDark = Value(Settings.CamAdaptDark, Settings.Defaults.CamAdaptDark);
            _lensSetup.Dof = Settings.CamDof != null && Settings.CamDof.value;
            _lensSetup.Autofocus = Settings.CamFocusAuto != null && Settings.CamFocusAuto.value;
            _lensSetup.FNumber = Value(Settings.CamFStop, Settings.Defaults.CamFStop);
            _lensSetup.SensorMm = Value(Settings.CamSensor, Settings.Defaults.CamSensor);
            _lensSetup.LensScale = Value(Settings.CamLensScale, Settings.Defaults.CamLensScale);
            _lensSetup.FocusEase = Value(Settings.CamFocusEase, Settings.Defaults.CamFocusEase);
            _lensSetup.Blades = (int)Math.Round(Value(Settings.CamBlades, Settings.Defaults.CamBlades));
            _lensSetup.Motion = Settings.CamMotion != null && Settings.CamMotion.value;
            _lensSetup.ShutterDegrees = Value(Settings.CamShutter, Settings.Defaults.CamShutter);
            _lensSetup.MotionCapPercent = Value(Settings.CamMotionCap, Settings.Defaults.CamMotionCap);
            _lensShape.Motion = _lensSetup.Motion;
            _lensShape.Vignette = Value(Settings.CamVignette, Settings.Defaults.CamVignette);
            _lensShape.Chromatic = Value(Settings.CamAberration, Settings.Defaults.CamAberration);
            _lensShape.Flare = Value(Settings.CamFlare, Settings.Defaults.CamFlare);
            _lensShape.K1 = Value(Settings.CamDistortion, Settings.Defaults.CamDistortion);
            _lensShape.K2 = 0.0;
            _lensShape.Panini = Value(Settings.CamPanini, Settings.Defaults.CamPanini);
            _starsShare = Value(Settings.CamStars, Settings.Defaults.CamStars);
            _dirtShare = Value(Settings.CamDirt, Settings.Defaults.CamDirt);
            _blades = _lensSetup.Blades;
        }
    }
}
