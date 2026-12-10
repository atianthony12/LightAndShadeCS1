using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealLight.Lighting
{
    /// <summary>
    /// One atmosphere's tables on the GPU (step 11c): <see cref="Atmosphere"/>'s plan drawn with
    /// RealLight/Atmosphere a little each frame (a full build at once is ~0.25 s of GPU on a fast
    /// card, ten times that on a slow one), then the finished tables read back slice by slice for
    /// the CPU (<see cref="AtmosphereSky"/>), then published as globals for the sky, the air and the
    /// reflections (RealSky.cginc). Built again when the air or the ground changes, once the change
    /// has stood still for a second (a slider being dragged); the last tables stay published meanwhile.
    /// </summary>
    /// <remarks>
    /// The engine (the editor, 2026-10-25; the game's UnityEngine 5.6.7 has the same calls): 3D
    /// float targets are drawn one slice at a time (Graphics.SetRenderTarget with a depthSlice, or a
    /// RenderTargetSetup's for several targets at once), additive blending into them is exact, tex3D
    /// at target 3.5 filters them across slices; ReadPixels on a slice reads nothing, so a slice is
    /// copied into a 2D target first. Where 3D targets or float ones are missing, none of this: the
    /// sky stays Hosek-Wilkie's.
    /// </remarks>
    public sealed class AtmosphereTables
    {
        /// <summary>Work drawn per frame: a scattering density slice weighs 8, a single or multiple scattering slice 2, the rest 1.</summary>
        private const int Budget = 16;

        /// <summary>Slices read back per frame (each a GPU stall).</summary>
        private const int ReadsPerFrame = 4;

        /// <summary>
        /// The FIRST build of a city (nothing published yet: the sky is Hosek-Wilkie's by day, the game's at dusk and night)
        /// goes by time, not by frames (2026-12-08, the author: "it's taking a few seconds and even up to a minute for the
        /// sky to turn to Light and Shade's"): the build is ~5800 units, so 16 a frame took ~380 frames, a minute at a
        /// dense city's 7 fps. Now the work 16 a frame makes at 60 fps, whatever the frame rate: ~6 s in all. A slow frame
        /// carries more (a CPU-bound game leaves the GPU idle), up to <see cref="FirstBudgetMost"/>. Rebuilds keep the
        /// frame's budget: the last tables stay published meanwhile.
        /// </summary>
        private const float FirstBudgetPerSecond = Budget * 60f;

        /// <summary>The most a frame carries in the first build (~11 ms of GPU on a fast card, ~110 on a slow one).</summary>
        private const int FirstBudgetMost = 256;

        /// <summary>The first build's read-back likewise: 4 a frame at 60 fps, more in a slow frame, up to <see cref="FirstReadsMost"/>.</summary>
        private const float FirstReadsPerSecond = ReadsPerFrame * 60f;

        private const int FirstReadsMost = 32;

        /// <summary>A frame counts at most this long toward the first build's budget (a load's hitch is not a licence).</summary>
        private const float FirstFrameMost = 0.25f;

        /// <summary>A wanted change stands this long before a build starts (seconds).</summary>
        private const float Settle = 1.0f;

        private static readonly int IdT = Shader.PropertyToID("_RLAtmoT");
        private static readonly int IdDI = Shader.PropertyToID("_RLAtmoDI");
        private static readonly int IdDR = Shader.PropertyToID("_RLAtmoDR");
        private static readonly int IdDM = Shader.PropertyToID("_RLAtmoDM");
        private static readonly int IdDMS = Shader.PropertyToID("_RLAtmoDMS");
        private static readonly int IdDD = Shader.PropertyToID("_RLAtmoDD");
        private static readonly int IdCopy = Shader.PropertyToID("_RLAtmoCopy");
        private static readonly int IdLayer = Shader.PropertyToID("_RLAtmoLayer");
        private static readonly int IdOrder = Shader.PropertyToID("_RLAtmoOrder");
        private static readonly int IdTransmittance = Shader.PropertyToID("_RLAtmoTransmittance");
        private static readonly int IdScattering = Shader.PropertyToID("_RLAtmoScattering");
        private static readonly int IdSingleMie = Shader.PropertyToID("_RLAtmoSingleMie");
        private static readonly int IdIrradiance = Shader.PropertyToID("_RLAtmoIrradiance");

        private readonly Material _material;
        private readonly Dictionary<AtmosphereTarget, RenderTexture> _targets = new Dictionary<AtmosphereTarget, RenderTexture>();

        // The published tables (kept while the next are built) and the build in hand.
        private readonly Dictionary<AtmosphereTarget, RenderTexture> _published = new Dictionary<AtmosphereTarget, RenderTexture>();
        private Atmosphere _wanted;
        private float _wantedSince;
        private Atmosphere _building;
        private int _step, _slice, _frames;
        private Stopwatch _clock;

        // Reading back: which table, which slice; the arrays filling.
        private int _readTable, _readSlice;
        private float[][] _read;
        private RenderTexture _flat;
        private Texture2D _readTexture;

        private AtmosphereTables(Shader shader)
        {
            _material = new Material(shader) { name = "RealLightAtmosphere", hideFlags = HideFlags.HideAndDontSave };
        }

        /// <summary>Null where the shader, 3D targets or float targets are missing (logged): the sky stays Hosek-Wilkie's.</summary>
        public static AtmosphereTables Create()
        {
            Shader shader = ShaderBundle.Get(ShaderBundle.Atmosphere);
            if (shader == null)
                return null;

            if (!SystemInfo.supports3DRenderTextures || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat))
            {
                Log.Warn("atmosphere: this graphics card draws no 3D or float targets (3D " + SystemInfo.supports3DRenderTextures +
                         ", float " + SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat) + "): the sky stays Hosek-Wilkie's");
                return null;
            }

            return new AtmosphereTables(shader);
        }

        /// <summary>The finished tables on the CPU; null until the first build is done.</summary>
        public AtmosphereSky Sky { get; private set; }

        public bool Ready
        {
            get { return Sky != null && _published.Count > 0 && _published[AtmosphereTarget.Scattering].IsCreated(); }
        }

        /// <summary>A build or its read-back is under way.</summary>
        public bool Building
        {
            get { return _building != null; }
        }

        /// <summary>The air and ground wanted (Atmosphere.Build of the settings), every update.</summary>
        public void Want(Atmosphere wanted)
        {
            if (_wanted == null || !_wanted.SameAs(wanted))
            {
                _wanted = wanted;
                _wantedSince = Time.realtimeSinceStartup;
            }
        }

        /// <summary>Every frame: a build started once the wanted air has stood still, a budget of it drawn, then read back, then published.</summary>
        public void Tick()
        {
            if (Sky != null && !Ready)
            {
                // The device lost the tables (a reset): build them again.
                Log.Warn("atmosphere: the tables were lost (a device reset?); building them again");
                Sky = null;
                ReleasePublished();
            }

            if (_building == null)
            {
                bool stale = Sky == null ? _wanted != null : _wanted != null && !_wanted.SameAs(Sky.Model);
                if (stale && Time.realtimeSinceStartup - _wantedSince >= (Sky == null ? 0f : Settle))
                    Begin(_wanted);
                return;
            }

            _frames++;
            int budget = Budget, reads = ReadsPerFrame;
            if (Sky == null)
            {
                float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0f, FirstFrameMost);
                budget = Mathf.Clamp(Mathf.CeilToInt(FirstBudgetPerSecond * dt), Budget, FirstBudgetMost);
                reads = Mathf.Clamp(Mathf.CeilToInt(FirstReadsPerSecond * dt), ReadsPerFrame, FirstReadsMost);
            }

            if (_read == null)
                Draw(budget);
            else
                ReadBack(reads);
        }

        private void Begin(Atmosphere atmosphere)
        {
            _building = atmosphere;
            _step = 0;
            _slice = 0;
            _frames = 0;
            _read = null;
            _clock = Stopwatch.StartNew();
            foreach (AtmosphereTarget t in Enum.GetValues(typeof(AtmosphereTarget)))
            {
                if (!_targets.ContainsKey(t) || _targets[t] == null || !_targets[t].IsCreated())
                    _targets[t] = NewTarget(t);
            }

            _material.SetTexture(IdT, _targets[AtmosphereTarget.Transmittance]);
            _material.SetTexture(IdDI, _targets[AtmosphereTarget.DeltaIrradiance]);
            _material.SetTexture(IdDR, _targets[AtmosphereTarget.DeltaRayleigh]);
            _material.SetTexture(IdDM, _targets[AtmosphereTarget.DeltaMie]);
            _material.SetTexture(IdDMS, _targets[AtmosphereTarget.DeltaRayleigh]);
            _material.SetTexture(IdDD, _targets[AtmosphereTarget.Density]);
            Log.Msg("atmosphere: building Bruneton's tables for the air of " + atmosphere.VisibilityKm.ToString("F0") + " km and " +
                    (atmosphere.Haze * 100).ToString("F0") + "% haze (aerosol depth " + atmosphere.AerosolDepth550.ToString("F3") + " at 550 nm), the ground's albedo " +
                    (atmosphere.GroundAlbedo * 100).ToString("F0") + "% -- " + atmosphere.Plan.Count + " steps, " + atmosphere.DrawCount + " draws over a few frames" +
                    (Sky == null ? " (the first: paced by time, ~" + (FirstBudgetPerSecond / 60f).ToString("F0") + " units a 60th of a second)" : ""));
        }

        // A budget of the plan; a volume's step a slice at a time.
        private void Draw(int budget)
        {
            int spent = 0;
            RenderTexture active = RenderTexture.active;
            while (spent < budget && _step < _building.Plan.Count)
            {
                AtmosphereStep s = _building.Plan[_step];
                if (_slice == 0)
                {
                    foreach (RealSky.Uniform u in _building.Uniforms(s.Set))
                        _material.SetVector(u.Name, new Vector4((float)u.X, (float)u.Y, (float)u.Z, (float)u.W));
                    _material.SetFloat(IdOrder, s.Order);
                }

                _material.SetFloat(IdLayer, _slice);
                if (s.Clear)
                {
                    foreach (AtmosphereTarget t in s.Targets)
                    {
                        if (s.Volume)
                            Graphics.SetRenderTarget(_targets[t], 0, CubemapFace.Unknown, _slice);
                        else
                            Graphics.SetRenderTarget(_targets[t]);
                        GL.Clear(false, true, new Color(0f, 0f, 0f, 0f));
                    }

                    spent += 1;
                }
                else
                {
                    if (s.Targets.Length == 1)
                    {
                        if (s.Volume)
                            Graphics.SetRenderTarget(_targets[s.Targets[0]], 0, CubemapFace.Unknown, _slice);
                        else
                            Graphics.SetRenderTarget(_targets[s.Targets[0]]);
                    }
                    else
                    {
                        var colours = new RenderBuffer[s.Targets.Length];
                        for (int i = 0; i < colours.Length; i++)
                            colours[i] = _targets[s.Targets[i]].colorBuffer;
                        Graphics.SetRenderTarget(new RenderTargetSetup(colours, _targets[s.Targets[0]].depthBuffer) { depthSlice = s.Volume ? _slice : 0 });
                    }

                    Quad(_material, s.Pass);
                    spent += s.Pass == 4 ? 8 : s.Pass == 2 || s.Pass == 7 ? 2 : 1;
                }

                if (!s.Volume || ++_slice >= Atmosphere.ScatteringDepth)
                {
                    _slice = 0;
                    _step++;
                }
            }

            RenderTexture.active = active;
            if (_step >= _building.Plan.Count)
            {
                _read = new float[4][];
                _readTable = 0;
                _readSlice = 0;
            }
        }

        // The finished tables a few slices a frame: transmittance, irradiance, scattering, single Mie.
        private static readonly AtmosphereTarget[] Finished =
        {
            AtmosphereTarget.Transmittance, AtmosphereTarget.Irradiance, AtmosphereTarget.Scattering, AtmosphereTarget.SingleMie,
        };

        private void ReadBack(int reads)
        {
            RenderTexture active = RenderTexture.active;
            for (int n = 0; n < reads && _readTable < Finished.Length; n++)
            {
                RenderTexture rt = _targets[Finished[_readTable]];
                bool volume = rt.dimension == TextureDimension.Tex3D;
                int w = rt.width, h = rt.height, d = volume ? rt.volumeDepth : 1;
                if (_read[_readTable] == null)
                    _read[_readTable] = new float[w * h * d * 3];

                if (_readTexture == null || _readTexture.width != w || _readTexture.height != h)
                {
                    if (_readTexture != null)
                        UnityEngine.Object.Destroy(_readTexture);
                    _readTexture = new Texture2D(w, h, TextureFormat.RGBAFloat, false, true) { hideFlags = HideFlags.HideAndDontSave };
                }

                if (volume)
                {
                    if (_flat == null)
                        _flat = NewFlat(w, h, "RealLightAtmosphereRead");
                    _material.SetTexture(IdCopy, rt);
                    _material.SetFloat(IdLayer, _readSlice);
                    Graphics.SetRenderTarget(_flat);
                    Quad(_material, 9);
                    RenderTexture.active = _flat;
                }
                else
                {
                    RenderTexture.active = rt;
                }

                _readTexture.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                Color[] c = _readTexture.GetPixels();
                float[] into = _read[_readTable];
                int o = _readSlice * w * h * 3;
                for (int i = 0; i < c.Length; i++, o += 3)
                {
                    into[o] = c[i].r;
                    into[o + 1] = c[i].g;
                    into[o + 2] = c[i].b;
                }

                if (++_readSlice >= d)
                {
                    _readSlice = 0;
                    _readTable++;
                }
            }

            RenderTexture.active = active;
            if (_readTable >= Finished.Length)
                Publish();
        }

        private void Publish()
        {
            ReleasePublished();
            foreach (AtmosphereTarget t in Finished)
            {
                _published[t] = _targets[t];
                _targets.Remove(t);
            }

            // The working volumes go: 48 MB until the next build.
            foreach (AtmosphereTarget t in new[] { AtmosphereTarget.DeltaRayleigh, AtmosphereTarget.DeltaMie, AtmosphereTarget.Density, AtmosphereTarget.DeltaIrradiance })
            {
                RenderTexture rt;
                if (_targets.TryGetValue(t, out rt) && rt != null)
                    rt.Release();
                _targets.Remove(t);
            }

            Shader.SetGlobalTexture(IdTransmittance, _published[AtmosphereTarget.Transmittance]);
            Shader.SetGlobalTexture(IdScattering, _published[AtmosphereTarget.Scattering]);
            Shader.SetGlobalTexture(IdSingleMie, _published[AtmosphereTarget.SingleMie]);
            Shader.SetGlobalTexture(IdIrradiance, _published[AtmosphereTarget.Irradiance]);
            foreach (RealSky.Uniform u in _building.Uniforms(Atmosphere.RgbSet))
                Shader.SetGlobalVector(u.Name, new Vector4((float)u.X, (float)u.Y, (float)u.Z, (float)u.W));

            Sky = new AtmosphereSky(_building, _read[0], _read[2], _read[3], _read[1]);
            Log.Msg("atmosphere: Bruneton's tables built and read back in " + _frames + " frames (" + _clock.Elapsed.TotalSeconds.ToString("F1") +
                    " s) -- the sun at 60 degrees XYZ " + Sky.ReferenceSun[0].ToString("F1") + " / " + Sky.ReferenceSun[1].ToString("F1") + " / " +
                    Sky.ReferenceSun[2].ToString("F1") + ", the sky's light on the level at 30 degrees " +
                    (Sky.SkyIrradiance(0.5)[1] / Sky.ReferenceSun[1]).ToString("F4") + " of it");
            _building = null;
            _read = null;
        }

        public void Destroy()
        {
            foreach (RenderTexture rt in _targets.Values)
                if (rt != null)
                    rt.Release();
            _targets.Clear();
            ReleasePublished();
            if (_flat != null)
                _flat.Release();
            if (_readTexture != null)
                UnityEngine.Object.Destroy(_readTexture);
            UnityEngine.Object.Destroy(_material);
            Sky = null;
        }

        private void ReleasePublished()
        {
            foreach (RenderTexture rt in _published.Values)
                if (rt != null)
                    rt.Release();
            _published.Clear();
        }

        private static RenderTexture NewTarget(AtmosphereTarget t)
        {
            switch (t)
            {
                case AtmosphereTarget.Transmittance:
                    return NewFlat(Atmosphere.TransmittanceWidth, Atmosphere.TransmittanceHeight, "RealLightAtmosphere" + t);
                case AtmosphereTarget.DeltaIrradiance:
                case AtmosphereTarget.Irradiance:
                    return NewFlat(Atmosphere.IrradianceWidth, Atmosphere.IrradianceHeight, "RealLightAtmosphere" + t);
                default:
                    var rt = new RenderTexture(Atmosphere.ScatteringWidth, Atmosphere.ScatteringHeight, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear)
                    {
                        name = "RealLightAtmosphere" + t, dimension = TextureDimension.Tex3D, volumeDepth = Atmosphere.ScatteringDepth,
                        filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave
                    };
                    rt.Create();
                    return rt;
            }
        }

        private static RenderTexture NewFlat(int w, int h, string name)
        {
            var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear)
            {
                name = name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave
            };
            rt.Create();
            return rt;
        }

        private static void Quad(Material m, int pass)
        {
            GL.PushMatrix();
            GL.LoadOrtho();
            m.SetPass(pass);
            GL.Begin(GL.QUADS);
            GL.Vertex3(0f, 0f, 0f);
            GL.Vertex3(0f, 1f, 0f);
            GL.Vertex3(1f, 1f, 0f);
            GL.Vertex3(1f, 0f, 0f);
            GL.End();
            GL.PopMatrix();
        }
    }
}
